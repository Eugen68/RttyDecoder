using System.Runtime.Versioning;
using HamSdr;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace RttyDecoder.Audio;

/// <summary>
/// IQ de la o intrare audio stereo (cablu virtual VAC / VB-Cable de la SDRuno, HDSDR, SDR Console..., sau o placa
/// de sunet cu un receptor IQ): canalul stang = I, dreptul = Q. Rata e cea din Windows a dispozitivului (de obicei
/// 48, 96 sau 192 kHz - Proprietati &gt; Avansat). Frecventa centrala nu se poate citi din audio: o da utilizatorul
/// (centrul / LO-ul din programul SDR).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WasapiIqSource : IIqSource
{
    private readonly MMDevice _device;
    private readonly WasapiCapture _capture;
    private readonly Func<byte[], int, int, Span<float>, int> _convert;
    private readonly int _channels;
    private float[] _interleaved = Array.Empty<float>();
    private float[] _iq = Array.Empty<float>();
    private readonly IqHandoff _handoff;

    /// <summary>Bufferul placii (ms): destul cat o pauza scurta a programului sa nu piarda date din cablu.</summary>
    public const int CaptureBufferMs = 100;

    public WasapiIqSource(string? deviceId, long centerHz)
    {
        using var en = new MMDeviceEnumerator();
        _device = deviceId != null ? en.GetDevice(deviceId) : en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        try
        {
            _capture = new WasapiCapture(_device, true, CaptureBufferMs);
            var fmt = _capture.WaveFormat;
            _channels = fmt.Channels;
            if (_channels < 2)
                throw new InvalidOperationException($"{_device.FriendlyName} are un singur canal - IQ cere stereo (I stanga, Q dreapta).");
            _convert = WasapiInputSource.Converter(fmt);
            SampleRate = fmt.SampleRate;
        }
        catch
        {
            _capture?.Dispose();
            _device.Dispose();
            throw;
        }
        Name = _device.FriendlyName;
        CenterHz = centerHz;
        // firul placii doar copiaza; skimmer-ul, receptorul SDR si decodorul lucreaza pe firul IQ-ului
        _handoff = new IqHandoff(SampleRate, (iq, pairs, rate) => Iq?.Invoke(iq, pairs, rate), text => Log?.Invoke(text));
        _capture.DataAvailable += OnData;
        _capture.RecordingStopped += (_, e) => { if (e.Exception != null) Log?.Invoke("Intrarea IQ s-a oprit: " + e.Exception.Message); };
    }

    public string Name { get; }
    public int SampleRate { get; }
    public long CenterHz { get; }

    public event Action<float[], int, int>? Iq;
    public event Action<string>? Log;

    /// <summary>Intrarile audio active (cablurile virtuale apar aici ca "CABLE Output", "Line 1" ...).</summary>
    public static IReadOnlyList<AudioDevice> ListDevices() => WasapiInputSource.ListDevices();

    public void Start() => _capture.StartRecording();

    public void Stop()
    {
        try { _capture.StopRecording(); } catch { /* deja oprita */ }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded == 0) return;
        if (_interleaved.Length < e.BytesRecorded) _interleaved = new float[e.BytesRecorded];
        int n = _convert(e.Buffer, 0, e.BytesRecorded, _interleaved);
        int frames = n / _channels;
        if (_iq.Length < 2 * frames) _iq = new float[2 * frames];
        for (int f = 0; f < frames; f++)
        {
            _iq[2 * f] = _interleaved[f * _channels];
            _iq[2 * f + 1] = _interleaved[f * _channels + 1];
        }
        _handoff.Write(_iq.AsSpan(0, 2 * frames), frames);
    }

    public void Dispose()
    {
        Stop();
        _capture.Dispose();
        _handoff.Dispose();
        _device.Dispose();
    }
}
