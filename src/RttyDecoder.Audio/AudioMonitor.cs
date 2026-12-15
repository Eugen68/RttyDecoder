using System.Runtime.Versioning;
using NAudio.Wave;

namespace RttyDecoder.Audio;

/// <summary>
/// Monitorizare: reda in difuzoare semnalul primit de decodor (acelasi audio mono, de la placa de
/// sunet, din fisier sau de la receptorul SDR). Se alimenteaza de pe firul sursei cu <see cref="Write"/>; redarea
/// porneste la primul bloc (cand se stie rata) si se refa daca rata se schimba.
///
/// Intre sursa si placa de iesire e un buffer adaptiv (<see cref="JitterBuffer"/>): sursele vin in blocuri
/// (WAV si SDR: 20 ms, cu sacadari de ceas de pana la ~15 ms), iar ceasul intrarii nu e al placii de iesire.
/// Redarea porneste dupa <see cref="TargetMs"/> de rezerva, viteza se ajusteaza fin (cel mult
/// <see cref="MaxRateAdjust"/>, inaudibil) ca rezerva sa ramana in jurul tintei, iar la gol sunetul se stinge
/// lin si revine lin - fara pocnituri. Doar peste <see cref="MaxBufferMs"/> (sursa blocata, apoi o rafala) bufferul
/// se aduce inapoi la tinta.
/// </summary>
public sealed class AudioMonitor : IDisposable
{
    /// <summary>Rezerva tinta la pornire (ms): cat asteapta redarea inainte sa inceapa.</summary>
    public const int TargetMs = 150;

    /// <summary>Dupa fiecare gol rezerva creste cu atat (ms), pana la <see cref="MaxTargetMs"/>.</summary>
    public const int TargetStepMs = 100;

    /// <summary>Rezerva cea mai mare (ms) la care poate ajunge dupa goluri.</summary>
    public const int MaxTargetMs = 600;

    /// <summary>Cat poate trece audio-ul in asteptare peste rezerva (ms) inainte sa fie adus inapoi la ea.</summary>
    public const int MaxBufferMs = 450;

    /// <summary>Cat se poate abate viteza de redare ca sa tina rezerva (0,005 = 0,5%).</summary>
    public const double MaxRateAdjust = 0.005;

    private Func<IWavePlayer> _playerFactory;
    private readonly object _lock = new();
    private IWavePlayer? _player;
    private JitterBuffer? _buffer;
    private int _rate;
    private volatile bool _enabled;
    private volatile float _volume = 0.5f;

    /// <param name="playerFactory">Iesirea audio; implicit placa de iesire implicita (WaveOut).</param>
    public AudioMonitor(Func<IWavePlayer>? playerFactory = null)
    {
        _playerFactory = playerFactory ?? DefaultPlayer;
    }

    [SupportedOSPlatform("windows")]
    private static IWavePlayer CreateWaveOut() => new WaveOutEvent { DesiredLatency = 300, NumberOfBuffers = 3 };   // bucati de 100 ms: un fir intarziat de procesor nu mai face goluri

    private static IWavePlayer DefaultPlayer() =>
        OperatingSystem.IsWindows() ? CreateWaveOut() : throw new PlatformNotSupportedException("Monitorizarea audio merge doar pe Windows.");

    /// <summary>
    /// Alta iesire audio (alta placa / alt cablu); null = placa implicita. Redarea porneste pe noua iesire la
    /// urmatorul bloc, daca monitorizarea e pornita.
    /// </summary>
    public void SetPlayer(Func<IWavePlayer>? playerFactory)
    {
        lock (_lock)
        {
            _playerFactory = playerFactory ?? DefaultPlayer;
            ClosePlayer();
        }
    }

    /// <summary>Redarea s-a oprit din cauza unei erori (placa de iesire lipsa / deconectata). Pe firul sursei sau al redarii.</summary>
    public event Action<Exception>? Failed;

    /// <summary>Monitorizarea e pornita (blocurile primite se redau).</summary>
    public bool IsEnabled => _enabled;

    /// <summary>Volumul, 0..1 (se aplica pe esantioane, inainte de redare).</summary>
    public float Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0f, 1f);
    }

    /// <summary>De cate ori bufferul a trecut de <see cref="MaxBufferMs"/> si a fost adus la tinta (diagnostic/teste).</summary>
    public int BufferResets => _buffer?.Resets ?? 0;

    /// <summary>De cate ori s-a golit bufferul (sursa a intarziat), cu stingere lina (diagnostic/teste).</summary>
    public int Underruns => _buffer?.Underruns ?? 0;

    /// <summary>Audio in asteptare acum (ms).</summary>
    public double BufferedMs => _buffer?.BufferedMs ?? 0;

    /// <summary>Rezerva tinta de acum (ms): <see cref="TargetMs"/>, crescuta dupa goluri.</summary>
    public double CurrentTargetMs => _buffer?.CurrentTargetMs ?? TargetMs;

    /// <summary>Sursa a intarziat si bufferul s-a golit (pe firul redarii). Rezerva a crescut deja.</summary>
    public event Action? Underrun;

    public void Start() => _enabled = true;

    public void Stop()
    {
        _enabled = false;
        lock (_lock) ClosePlayer();
    }

    /// <summary>Firul sursei: un bloc mono (valori +-1) la rata data. Ignorat daca monitorizarea e oprita.</summary>
    public void Write(float[] samples, int count, int sampleRate)
    {
        if (!_enabled || count <= 0) return;
        Exception? eroare = null;
        lock (_lock)
        {
            if (!_enabled) return;
            try
            {
                if (_buffer == null || _rate != sampleRate) OpenPlayer(sampleRate);
                _buffer!.Write(samples, count, _volume);
            }
            catch (Exception e)
            {
                _enabled = false;
                ClosePlayer();
                eroare = e;
            }
        }
        if (eroare != null) Failed?.Invoke(eroare);
    }

    private void OpenPlayer(int sampleRate)
    {
        ClosePlayer();
        var buffer = new JitterBuffer(sampleRate);
        buffer.Underrun += () => Underrun?.Invoke();
        var player = _playerFactory();
        try
        {
            player.Init(buffer);
            player.PlaybackStopped += OnPlaybackStopped;
            player.Play();
        }
        catch
        {
            player.Dispose();
            throw;
        }
        _player = player;
        _buffer = buffer;
        _rate = sampleRate;
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception == null) return;
        _enabled = false;
        lock (_lock)
        {
            if (ReferenceEquals(sender, _player)) ClosePlayer();
        }
        Failed?.Invoke(e.Exception);
    }

    private void ClosePlayer()
    {
        var p = _player;
        _player = null;
        _buffer = null;
        _rate = 0;
        if (p == null) return;
        p.PlaybackStopped -= OnPlaybackStopped;
        try
        {
            p.Stop();
        }
        catch
        {
            // deja oprit
        }
        p.Dispose();
    }

    public void Dispose() => Stop();

    /// <summary>
    /// Bufferul dintre sursa si placa de iesire (16 biti mono): asteapta rezerva, ajusteaza fin viteza dupa cat e in
    /// asteptare (interpolare liniara, cel mult <see cref="MaxRateAdjust"/>), la gol se stinge lin, mareste rezerva
    /// (sursa are sacadari mai mari decat se credea) si revine lin.
    /// Placa citeste mereu (liniste cand nu e nimic), deci redarea nu se opreste.
    /// </summary>
    internal sealed class JitterBuffer : IWaveProvider
    {
        private readonly object _lock = new();
        private readonly float[] _ring;
        private readonly int _rate, _fade, _step, _maxTarget;
        private int _target, _max;
        private int _head, _count;      // primul esantion necitit si cate sunt
        private double _frac;           // pozitia fractionara intre _head si _head + 1
        private bool _playing;
        private float _gain;            // 0..1: intrarea si iesirea din liniste, lina
        private float _last;            // ultimul esantion redat (stins lin la gol)

        public JitterBuffer(int sampleRate)
        {
            _rate = sampleRate;
            _ring = new float[Math.Max(16, sampleRate * 2)];
            _target = Math.Max(1, sampleRate * TargetMs / 1000);
            _step = Math.Max(1, sampleRate * TargetStepMs / 1000);
            _maxTarget = Math.Max(_target, sampleRate * MaxTargetMs / 1000);
            _max = _target + Math.Max(1, sampleRate * MaxBufferMs / 1000);
            _fade = Math.Max(1, sampleRate / 200);   // 5 ms
            WaveFormat = new WaveFormat(sampleRate, 16, 1);
        }

        public WaveFormat WaveFormat { get; }

        public int Resets { get; private set; }
        public int Underruns { get; private set; }

        public double BufferedMs { get { lock (_lock) return _count * 1000.0 / _rate; } }

        public double CurrentTargetMs { get { lock (_lock) return _target * 1000.0 / _rate; } }

        public event Action? Underrun;

        public void Write(float[] samples, int count, float volume)
        {
            lock (_lock)
            {
                for (int i = 0; i < count; i++)
                {
                    if (_count == _ring.Length) { _head = (_head + 1) % _ring.Length; _count--; }   // plin: cel mai vechi iese
                    _ring[(_head + _count) % _ring.Length] = samples[i] * volume;
                    _count++;
                }
                if (_count > _max)
                {
                    // sursa a trimis o rafala (dupa o blocare): inapoi la tinta, cu o intrare lina
                    int drop = _count - _target;
                    _head = (_head + drop) % _ring.Length;
                    _count -= drop;
                    _gain = 0;
                    Resets++;
                }
            }
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            int n = count / 2;
            bool gol = false;
            lock (_lock)
            {
                if (!_playing && _count >= _target) { _playing = true; _gain = 0; }
                // viteza: rezerva peste tinta -> putin mai repede, sub tinta -> putin mai incet
                double ratio = 1 + Math.Clamp((double)(_count - _target) / _target * MaxRateAdjust, -MaxRateAdjust, MaxRateAdjust);
                float step = 1f / _fade;
                for (int i = 0; i < n; i++)
                {
                    float v;
                    if (_playing && _count >= 2)
                    {
                        float a = _ring[_head], b = _ring[(_head + 1) % _ring.Length];
                        v = a + (b - a) * (float)_frac;
                        _frac += ratio;
                        while (_frac >= 1 && _count > 1)
                        {
                            _frac -= 1;
                            _head = (_head + 1) % _ring.Length;
                            _count--;
                        }
                        if (_gain < 1) _gain = Math.Min(1, _gain + step);
                        v *= _gain;
                        _last = v;
                    }
                    else
                    {
                        if (_playing)
                        {
                            // gol: sursa a intarziat; se asteapta din nou rezerva
                            _playing = false;
                            Underruns++;
                            gol = true;
                            int grown = Math.Min(_maxTarget, _target + _step);
                            _max += grown - _target;
                            _target = grown;
                        }
                        _last *= 1 - step;   // stingere lina (~5 ms) din ultimul esantion, nu salt la 0
                        if (Math.Abs(_last) < 1e-4f) _last = 0;
                        v = _last;
                    }
                    short s = (short)Math.Round(Math.Clamp(v, -1f, 1f) * 32767f);
                    buffer[offset + 2 * i] = (byte)s;
                    buffer[offset + 2 * i + 1] = (byte)(s >> 8);
                }
            }
            if (gol) try { Underrun?.Invoke(); } catch { }
            return n * 2;
        }
    }
}
