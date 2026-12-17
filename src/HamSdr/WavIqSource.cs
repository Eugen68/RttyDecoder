// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.

using System.Diagnostics;

namespace HamSdr;

/// <summary>
/// IQ dintr-un fisier WAV stereo (I pe stanga, Q pe dreapta), PCM 16 bit sau float 32: inregistrari HDSDR, SDR
/// Console, SDRuno, inregistrarile skimmer-ului (<see cref="IqRecorder"/>) sau fisiere de test. Centrul RF il da cine
/// deschide fisierul (<see cref="WavIqReader.CenterOf"/> il gaseste in chunk-ul "auxi" sau in nume). Citeste pe un fir propriu, in timp real sau cat de repede poate.
/// </summary>
public sealed class WavIqSource : IIqSource
{
    private readonly string _path;
    private readonly bool _realTime;
    private Thread? _thread;
    private volatile bool _stop;

    /// <summary>Blocurile trimise: 20 ms.</summary>
    public const double BlockSeconds = 0.02;

    public WavIqSource(string path, long centerHz, bool realTime = true)
    {
        _path = path;
        _realTime = realTime;
        CenterHz = centerHz;
        using var r = WavIqReader.Open(path);
        SampleRate = r.SampleRate;
        Name = Path.GetFileName(path);
    }

    public string Name { get; }
    public int SampleRate { get; }
    public long CenterHz { get; }

    public event Action<float[], int, int>? Iq;
    public event Action<string>? Log;

    /// <summary>Fisierul s-a terminat (pe firul sursei).</summary>
    public event Action? Finished;

    public void Start()
    {
        if (_thread != null) return;
        _stop = false;
        _thread = new Thread(Run) { IsBackground = true, Name = "WAV IQ" };
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        var t = _thread;
        if (t != null && t != Thread.CurrentThread) t.Join(2000);
        _thread = null;
    }

    private void Run()
    {
        try
        {
            using var r = WavIqReader.Open(_path);
            int block = Math.Max(1, (int)(SampleRate * BlockSeconds));
            var buf = new float[2 * block];
            var clock = Stopwatch.StartNew();
            long sent = 0;
            int n;
            while (!_stop && (n = r.Read(buf, block)) > 0)
            {
                Iq?.Invoke(buf, n, SampleRate);
                sent += n;
                if (_realTime)
                {
                    double ahead = (double)sent / SampleRate - clock.Elapsed.TotalSeconds;
                    if (ahead > 0) Thread.Sleep(TimeSpan.FromSeconds(ahead));
                }
            }
        }
        catch (Exception e) { try { Log?.Invoke("WAV IQ: " + e.Message); } catch { } }
        if (!_stop) try { Finished?.Invoke(); } catch { }
    }

    public void Dispose() => Stop();
}

/// <summary>Citeste un WAV IQ stereo (PCM 16 bit sau float 32) in perechi I, Q float.</summary>
public sealed class WavIqReader : IDisposable
{
    private readonly BinaryReader _r;
    private long _left;   // octeti de date ramasi
    private readonly bool _float;

    public int SampleRate { get; }
    /// <summary>Numarul de perechi IQ din fisier.</summary>
    public long Pairs { get; }

    /// <summary>Frecventa centrala din chunk-ul "auxi" (HDSDR, SDRuno, inregistrarile skimmer-ului), sau null.</summary>
    public long? CenterHz { get; }

    private WavIqReader(BinaryReader r, int rate, bool isFloat, long dataBytes, long? centerHz)
    {
        _r = r; SampleRate = rate; _float = isFloat; _left = dataBytes; CenterHz = centerHz;
        Pairs = dataBytes / (isFloat ? 8 : 4);
    }

    /// <summary>
    /// Frecventa centrala a unei inregistrari: din chunk-ul "auxi", altfel din nume ("_14080000Hz", HDSDR "_14080kHz",
    /// si pe benzile joase "_7025kHz", "_1838kHz"), sau null (atunci o da utilizatorul).
    /// </summary>
    public static long? CenterOf(string path)
    {
        try
        {
            using var r = Open(path);
            if (r.CenterHz is > 0) return r.CenterHz;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return CenterFromName(path);
    }

    /// <summary>Cea mai joasa frecventa centrala luata din nume (Hz): sub ea "_440Hz" e un ton, nu o frecventa RF.</summary>
    public const long MinNameCenterHz = 10_000;

    /// <summary>
    /// Frecventa centrala din numele fisierului: "_14080000Hz" sau "_14080kHz" / "_7025kHz" (HDSDR). Cifrele nu au un
    /// minim (pe 160 m kHz-ii au 4 cifre); rezultatul trebuie sa fie cel putin <see cref="MinNameCenterHz"/>.
    /// </summary>
    public static long? CenterFromName(string path)
    {
        var m = System.Text.RegularExpressions.Regex.Match(System.IO.Path.GetFileNameWithoutExtension(path), @"_(\d{1,10})(k?)Hz(?:_|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success || !long.TryParse(m.Groups[1].Value, out long hz)) return null;
        if (m.Groups[2].Length > 0) hz *= 1000;
        return hz >= MinNameCenterHz ? hz : null;
    }

    public static WavIqReader Open(string path)
    {
        var r = new BinaryReader(File.OpenRead(path));
        try
        {
            if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("Nu e un fisier WAV (RIFF).");
            r.ReadUInt32();
            if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("Nu e un fisier WAV (WAVE).");
            int channels = 0, rate = 0, bits = 0, format = 0;
            long? center = null;
            while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
            {
                string id = new(r.ReadChars(4));
                long size = r.ReadUInt32();
                long next = r.BaseStream.Position + size + (size & 1);
                if (id == "fmt ")
                {
                    format = r.ReadUInt16();
                    channels = r.ReadUInt16();
                    rate = r.ReadInt32();
                    r.ReadInt32(); r.ReadUInt16();
                    bits = r.ReadUInt16();
                    // WAVE_FORMAT_EXTENSIBLE: formatul adevarat e in primii doi octeti ai GUID-ului
                    if (format == 0xFFFE && size >= 26) { r.ReadUInt16(); r.ReadUInt32(); format = r.ReadUInt16(); }
                }
                else if (id == "auxi" && size >= 36)
                {
                    r.ReadBytes(32);   // ora de start si de stop (SYSTEMTIME)
                    uint hz = r.ReadUInt32();
                    if (hz > 0) center = hz;
                }
                else if (id == "data")
                {
                    if (channels != 2) throw new InvalidDataException($"IQ inseamna stereo (I si Q); fisierul are {channels} canale.");
                    bool isFloat = format == 3 && bits == 32;
                    if (!isFloat && !(format == 1 && bits == 16))
                        throw new InvalidDataException($"Format WAV nesuportat pentru IQ ({format}, {bits} biti): doar PCM 16 bit sau float 32.");
                    return new WavIqReader(r, rate, isFloat, Math.Min(size, r.BaseStream.Length - r.BaseStream.Position), center);
                }
                r.BaseStream.Position = next;
            }
            throw new InvalidDataException("Fisierul WAV nu are date.");
        }
        catch
        {
            r.Dispose();
            throw;
        }
    }

    /// <summary>Citeste cel mult <paramref name="maxPairs"/> perechi in <paramref name="iq"/> (I, Q intercalate); intoarce cate.</summary>
    public int Read(float[] iq, int maxPairs)
    {
        int bytesPerPair = _float ? 8 : 4;
        int n = (int)Math.Min(maxPairs, _left / bytesPerPair);
        for (int i = 0; i < n; i++)
        {
            if (_float) { iq[2 * i] = _r.ReadSingle(); iq[2 * i + 1] = _r.ReadSingle(); }
            else { iq[2 * i] = _r.ReadInt16() / 32768f; iq[2 * i + 1] = _r.ReadInt16() / 32768f; }
        }
        _left -= (long)n * bytesPerPair;
        return n;
    }

    /// <summary>Scrie un WAV IQ stereo float 32 (pentru teste si inregistrari).</summary>
    public static void Write(string path, float[] iq, int pairs, int rate)
    {
        using var w = new BinaryWriter(File.Create(path));
        int data = pairs * 8;
        w.Write("RIFF".ToCharArray()); w.Write(36 + data); w.Write("WAVE".ToCharArray());
        w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((ushort)3); w.Write((ushort)2);
        w.Write(rate); w.Write(rate * 8); w.Write((ushort)8); w.Write((ushort)32);
        w.Write("data".ToCharArray()); w.Write(data);
        for (int i = 0; i < 2 * pairs; i++) w.Write(iq[i]);
    }

    public void Dispose() => _r.Dispose();
}
