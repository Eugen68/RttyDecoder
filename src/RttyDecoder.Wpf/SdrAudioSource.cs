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
        _lastIq = Environment.TickCount64;
        if (_out == null || _out.IqRate != rate) _out = new IqAudioOut(rate);   // alta rata: alt filtru
        _out.Agc = Agc;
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
        if (n > 0) SamplesAvailable?.Invoke(_audio, n, _out.AudioRate);
    }
}
