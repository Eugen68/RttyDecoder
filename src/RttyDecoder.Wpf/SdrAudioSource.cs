using RttyDecoder.Audio;
using RttyDecoder.Core.Skimmer;
using RttyDecoder.Wpf.Skimmer;

namespace RttyDecoder.Wpf;

/// <summary>
/// Audio pentru decodor din IQ-ul skimmer-ului (RSP1A pe iesirea RF a statiei): un al doilea receptor SSB, ca
/// audio-ul unei statii. Cu statia conectata urmeaza VFO-ul, in modul statiei (Mark-ul si Space-ul cad pe aceleasi
/// tonuri ca in audio-ul statiei); fara statie urmeaza statia aleasa in skimmer (QSY), in LSB.
/// </summary>
/// <remarks>
/// <paramref name="tuning"/> da, la fiecare bloc, dreapta RF = A + sign * audio (din frecventa si modul statiei);
/// null (nici statie, nici QSY din skimmer): liniste, ceasul audio merge mai departe. Fara skimmer pornit nu vine nimic.
/// </remarks>
public sealed class SdrAudioSource(Func<(double RfAtZeroAudio, int Sign)?> tuning) : IAudioSource
{
    public const string DeviceId = "skimmer-iq";

    public static AudioDevice Device { get; } = new(DeviceId, "SDR: receptor din skimmer", false);

    private IqAudioOut? _out;
    private float[] _audio = Array.Empty<float>();
    private bool _running;

    public string Name => "SDR (receptor din skimmer)";

    public int SampleRate => _out?.AudioRate ?? 8000;

    /// <summary>Vine IQ (skimmer-ul e pornit).</summary>
    public bool Receiving => Environment.TickCount64 - _lastIq < 1000;
    private long _lastIq = long.MinValue / 2;

    /// <summary>Statia e conectata si banda audio e in IQ.</summary>
    public bool Tuned => _out?.IsTuned == true;

    /// <summary>
    /// Cat timp (ms) se pastreaza ultima frecventa cand ea lipseste (statia nu raspunde scurt la CAT): fara asta,
    /// fiecare tacere de o clipa a statiei ar fi o tacere a receptorului.
    /// </summary>
    public const int HoldTuningMs = 5000;

    /// <summary><see cref="HoldTuningMs"/>; testele il scurteaza.</summary>
    internal int HoldMs { get; set; } = HoldTuningMs;

    private volatile int _agc;
    /// <summary>AGC-ul receptorului (se aplica din mers).</summary>
    /// <summary>Filtrul ingust: mijlocul Mark/Space al decodorului (audio, Hz), sau null = banda intreaga.</summary>
    public Func<double?>? NarrowCenter { get; set; }

    public RttyDecoder.Core.Skimmer.SdrAgcMode Agc
    {
        get => (RttyDecoder.Core.Skimmer.SdrAgcMode)_agc;
        set => _agc = (int)value;
    }

    private (double RfAtZeroAudio, int Sign)? _held;
    private long _heldAt;
    private bool _silent = true;

    /// <summary>De cate ori receptorul a ramas fara frecventa (dupa <see cref="HoldTuningMs"/>) si a dat liniste.</summary>
    public int SilentGaps { get; private set; }

    /// <summary>De cate ori banda audio a iesit din IQ (frecventa prea aproape de marginea lui) si a dat liniste.</summary>
    public int OutsideGaps { get; private set; }
    private bool _outside;

    /// <summary>Receptorul a ramas fara frecventa si da liniste (pe firul IQ-ului).</summary>
    public event Action? WentSilent;

    /// <summary>
    /// Audio-ul iesit a cazut cu peste <see cref="DropoutDb"/> fata de ultimele 2 s, desi semnalul din banda nu a
    /// cazut la fel (deci nu e o pauza intre emisii): cauza si durata (ms), pe firul IQ-ului, la sfarsitul caderii.
    /// </summary>
    public event Action<string, int>? Dropout;

    /// <summary>Cat trebuie sa scada audio-ul (dB) ca sa fie cadere.</summary>
    public const double DropoutDb = 12;

    private readonly double[] _winPost = new double[40], _winPre = new double[40], _winIq = new double[40];
    private int _winAt, _winSeen, _winN;
    private double _sumPost, _sumPre, _sumIq;
    private long _iqPairs;
    private string? _dipCause;
    private int _dipWindows;
    private long _prevIqAt;
    private int _maxIqDelayMs;

    /// <summary>Banda audio a iesit din IQ si receptorul da liniste (pe firul IQ-ului).</summary>
    public event Action? WentOutside;

    public event Action<float[], int, int>? SamplesAvailable;
    public event Action<Exception?>? Stopped;

    public void Start()
    {
        if (_running) return;
        _running = true;
        SkimmerIqTap.Iq += OnIq;
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        SkimmerIqTap.Iq -= OnIq;
        Stopped?.Invoke(null);
    }

    public void Dispose()
    {
        _running = false;
        SkimmerIqTap.Iq -= OnIq;
    }

    private void OnIq(float[] iq, int pairs, int rate, long centerHz, bool mirror)
    {
        if (!_running || rate < 6400) return;
        long arrived = Environment.TickCount64;
        if (_prevIqAt > 0) _maxIqDelayMs = (int)Math.Max(_maxIqDelayMs, arrived - _prevIqAt);
        _prevIqAt = arrived;
        _lastIq = arrived;
        if (_out == null || _out.IqRate != rate) _out = new IqAudioOut(rate);   // alta rata: alt filtru
        _out.Agc = Agc;
        _out.NarrowCenterAudioHz = NarrowCenter?.Invoke() ?? double.NaN;
        long now = Environment.TickCount64;
        var t = tuning();
        if (t != null) { _held = t; _heldAt = now; }
        else if (_held != null && now - _heldAt <= HoldMs) t = _held;   // o clipa fara statie: ramane acordat
        if (t is { } tt)
        {
            _out.Tune(tt.RfAtZeroAudio, tt.Sign);
            _silent = false;
        }
        else
        {
            _out.Untune();
            if (!_silent)
            {
                _silent = true;
                SilentGaps++;
                try { WentSilent?.Invoke(); } catch { }
            }
        }
        int max = pairs / Math.Max(1, rate / _out.AudioRate) + 2;
        if (_audio.Length < max) _audio = new float[max];
        int n = _out.Process(iq.AsSpan(0, 2 * pairs), pairs, centerHz, mirror, _audio);
        bool outside = _out.IsTuned && !_out.LastInside;
        if (outside && !_outside)
        {
            OutsideGaps++;
            try { WentOutside?.Invoke(); } catch { }
        }
        _outside = outside;
        Watch(iq.AsSpan(0, 2 * pairs), pairs, n);
        if (n > 0) SamplesAvailable?.Invoke(_audio, n, _out.AudioRate);
    }

    /// <summary>Ferestre de 50 ms: iesirea, banda inainte de AGC si tot IQ-ul; o cadere doar a iesirii e a lantului.</summary>
    private void Watch(ReadOnlySpan<float> iq, int pairs, int n)
    {
        if (_out == null) return;
        double post = 0;
        for (int k = 0; k < n; k++) post += (double)_audio[k] * _audio[k];
        double piq = 0;
        for (int k = 0; k < 2 * pairs; k++) piq += (double)iq[k] * iq[k];
        _sumPost += post; _sumPre += _out.LastPreSum; _sumIq += piq; _winN += n; _iqPairs += pairs;
        if (_winN < _out.AudioRate / 20) return;
        double wPost = _sumPost / _winN, wPre = _sumPre / _winN, wIq = _sumIq / Math.Max(1, _iqPairs);
        _sumPost = _sumPre = _sumIq = 0; _winN = 0; _iqPairs = 0;
        string? cause = null;
        if (_winSeen >= 20)
        {
            double mPost = Median(_winPost), mPre = Median(_winPre), mIq = Median(_winIq);
            double dPost = Db(wPost, mPost);
            if (dPost < -DropoutDb)
            {
                if (!_out.IsTuned) cause = "receptorul fara frecventa";
                else if (!_out.LastInside) cause = "frecventa in afara benzii IQ";
                else if (Db(wIq, mIq) < -20) cause = "IQ-ul venit de la skimmer a cazut";   // in pauze ramane zgomotul benzii
                else if (Db(wPre, mPre) > dPost + 8)
                    cause = $"AGC (castig {20 * Math.Log10(Math.Max(_out.LastGain, 1e-9)):0} dB)";
                // altfel a scazut si semnalul din banda: pauza intre emisii, nu e cadere
            }
        }
        if (cause != null)
        {
            _dipCause ??= cause;
            _dipWindows++;
        }
        else
        {
            if (_dipCause != null)
            {
                string c = _dipCause;
                int ms = _dipWindows * 50, delay = _maxIqDelayMs;
                if (delay > 300) c += $"; IQ intarziat pana la {delay} ms";
                try { Dropout?.Invoke(c, ms); } catch { }
            }
            _dipCause = null; _dipWindows = 0;
            _maxIqDelayMs = 0;
            // fereastra de referinta: doar cele fara cadere
            _winPost[_winAt] = wPost; _winPre[_winAt] = wPre; _winIq[_winAt] = wIq;
            _winAt = (_winAt + 1) % _winPost.Length;
            _winSeen++;
        }
    }

    private double Median(double[] w)
    {
        int seen = Math.Min(_winSeen, w.Length);
        var copy = new double[seen];
        Array.Copy(w, copy, seen);
        Array.Sort(copy);
        return copy[seen / 2];
    }

    private static double Db(double a, double b) => 10 * Math.Log10(Math.Max(a, 1e-30) / Math.Max(b, 1e-30));
}
