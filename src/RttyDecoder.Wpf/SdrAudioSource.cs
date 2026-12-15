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

    public static AudioDevice Device { get; } = new(DeviceId, "SDR: receptor din skimmer (urmeaza VFO-ul / statia aleasa)", false);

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
        if (tuning() is { } t) _out.Tune(t.RfAtZeroAudio, t.Sign);
        else _out.Untune();
        int max = pairs / Math.Max(1, rate / _out.AudioRate) + 2;
        if (_audio.Length < max) _audio = new float[max];
        int n = _out.Process(iq.AsSpan(0, 2 * pairs), pairs, centerHz, mirror, _audio);
        if (n > 0) SamplesAvailable?.Invoke(_audio, n, _out.AudioRate);
    }
}
