using System.Diagnostics;

namespace RttyDecoder.Audio;

/// <summary>
/// Preia IQ-ul de pe firul placii de sunet (care nu are voie sa intarzie: bufferul WASAPI e scurt) si il da mai
/// departe pe un fir al lui, in blocuri de ~20 ms. Skimmer-ul, receptorul SDR, decodorul si inregistrarea lucreaza
/// pe firul acesta; o pauza a lor (GC, disc) nu mai pierde date din cablu, doar le intarzie.
/// Tot aici se vede ce vine stricat din cablu: liniste exacta (I = Q = 0) in mijlocul semnalului si date lipsa.
/// </summary>
public sealed class IqHandoff : IDisposable
{
    /// <summary>Cat IQ se tine in asteptare (s); peste, blocurile noi se pierd (si se spune).</summary>
    public const double CapacitySeconds = 2;

    /// <summary>Liniste exacta mai lunga decat atat (ms) e un gol al sursei; mult mai lunga e o pauza / oprire.</summary>
    public const int MinGapMs = 10, MaxGapMs = 3000;

    private readonly int _rate, _ch;
    private readonly string _label;
    private readonly Action<float[], int, int> _deliver;
    private readonly Action<string> _log;
    private readonly float[] _ring;
    private int _head, _count;   // perechi
    private readonly object _lock = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
    private volatile bool _stop;

    private long _zeroRun;
    private bool _seenSignal;
    private readonly Stopwatch _clock = new();
    private long _received;
    private double _baseDeficit = double.NaN;
    private long _lastCheck;

    public IqHandoff(int rate, Action<float[], int, int> deliver, Action<string> log, int channels = 2, string label = "IQ")
    {
        _rate = rate;
        _ch = channels;
        _label = label;
        _deliver = deliver;
        _log = log;
        _ring = new float[_ch * (int)(rate * CapacitySeconds)];
        _thread = new Thread(Run) { IsBackground = true, Name = label, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Goluri de liniste exacta venite din cablu.</summary>
    public int SilentGaps { get; private set; }

    /// <summary>De cate ori au lipsit date (cablul / placa a pierdut, sau firul nostru nu a tinut pasul).</summary>
    public int Losses { get; private set; }

    /// <summary>Pe firul placii: IQ intercalat, <paramref name="pairs"/> perechi.</summary>
    public void Write(ReadOnlySpan<float> iq, int pairs)
    {
        WatchSilence(iq, pairs);
        WatchClock(pairs);
        int dropped = 0;
        lock (_lock)
        {
            int cap = _ring.Length / _ch;
            int free = cap - _count;
            if (pairs > free) { dropped = pairs - free; pairs = free; }
            int tail = (_head + _count) % cap;
            int first = Math.Min(pairs, cap - tail);
            iq[..(_ch * first)].CopyTo(_ring.AsSpan(_ch * tail));
            if (pairs > first) iq.Slice(_ch * first, _ch * (pairs - first)).CopyTo(_ring);
            _count += pairs;
        }
        if (dropped > 0)
        {
            Losses++;
            Say($"{_label}: {1000.0 * dropped / _rate:0} ms pierdute - prelucrarea nu tine pasul cu sursa.");
        }
        _signal.Set();
    }

    private void WatchSilence(ReadOnlySpan<float> iq, int pairs)
    {
        for (int k = 0; k < pairs; k++)
        {
            bool zero = true;
            for (int c = 0; c < _ch; c++) zero &= iq[_ch * k + c] == 0f;
            if (zero) { _zeroRun++; continue; }
            if (_zeroRun > 0 && _seenSignal)
            {
                double ms = 1000.0 * _zeroRun / _rate;
                if (ms >= MinGapMs && ms <= MaxGapMs)
                {
                    SilentGaps++;
                    Say($"{_label}: {ms:0} ms de liniste exacta din cablu (sursa / cablul a sarit date).");
                }
            }
            _zeroRun = 0;
            _seenSignal = true;
        }
    }

    /// <summary>Esantioanele primite fata de ceas: daca raman in urma brusc cu peste 30 ms, au lipsit date.</summary>
    private void WatchClock(int pairs)
    {
        if (!_clock.IsRunning) { _clock.Start(); _received = pairs; return; }
        _received += pairs;
        long now = _clock.ElapsedMilliseconds;
        if (now - _lastCheck < 1000) return;
        _lastCheck = now;
        double deficit = now / 1000.0 - (double)_received / _rate;   // s: cat a ramas in urma ceasului
        if (double.IsNaN(_baseDeficit) || deficit < _baseDeficit) { _baseDeficit = deficit; return; }
        if (deficit - _baseDeficit > 0.03)
        {
            Losses++;
            Say($"{_label}: ~{1000 * (deficit - _baseDeficit):0} ms lipsa de la sursa (placa, cablul sau receptorul a pierdut date).");
            _baseDeficit = deficit;
        }
        else _baseDeficit += (deficit - _baseDeficit) * 0.01;   // ceasurile difera putin: urmareste lent
    }

    private void Say(string text)
    {
        try { _log($"{DateTime.Now:HH:mm:ss} {text}"); } catch { }
    }

    private void Run()
    {
        int block = Math.Max(64, _rate / 50);
        var buf = new float[_ch * block];
        while (!_stop)
        {
            int n;
            lock (_lock)
            {
                n = Math.Min(block, _count);
                if (n > 0)
                {
                    int cap = _ring.Length / _ch;
                    int first = Math.Min(n, cap - _head);
                    _ring.AsSpan(_ch * _head, _ch * first).CopyTo(buf);
                    if (n > first) _ring.AsSpan(0, _ch * (n - first)).CopyTo(buf.AsSpan(_ch * first));
                    _head = (_head + n) % cap;
                    _count -= n;
                }
            }
            if (n == 0) { _signal.WaitOne(100); continue; }
            try { _deliver(buf, n, _rate); } catch { /* un bloc stricat nu opreste sursa */ }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _signal.Set();
        if (_thread != Thread.CurrentThread) _thread.Join(1000);
        _signal.Dispose();
    }
}
