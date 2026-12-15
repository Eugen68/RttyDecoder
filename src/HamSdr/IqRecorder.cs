// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace HamSdr;

/// <summary>
/// Inregistreaza IQ intr-un WAV stereo PCM 16 bit (I stanga, Q dreapta), cu un chunk "auxi" (ca HDSDR / SDRuno: ora
/// si frecventa centrala), deci fisierul se deschide cu frecventa corecta si in acele programe. Scrie pe un fir
/// propriu: firul receptorului doar copiaza blocul, discul (sau un antivirus) nu-l opreste niciodata. Antetul se
/// rescrie la cateva secunde, deci si un fisier intrerupt brusc (pana de curent) ramane citibil.
/// </summary>
public sealed class IqRecorder : IDisposable
{
    private readonly BlockingCollection<float[]> _queue = new(boundedCapacity: 2000);
    private readonly Thread _thread;
    private readonly FileStream _file;
    private readonly DateTime _startUtc;
    private long _pairs, _dropped;
    private Exception? _error;

    /// <summary>Cat de des se rescrie antetul (secunde de IQ).</summary>
    public const double HeaderEverySeconds = 2;

    public IqRecorder(string path, int sampleRate, long centerHz)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        Path = path;
        SampleRate = sampleRate;
        CenterHz = centerHz;
        _startUtc = DateTime.UtcNow;
        _file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
        WriteHeader(DateTime.UtcNow);
        _thread = new Thread(Run) { IsBackground = true, Name = "IQ recorder" };
        _thread.Start();
    }

    public string Path { get; }
    public int SampleRate { get; }
    public long CenterHz { get; }

    /// <summary>Perechi IQ scrise.</summary>
    public long Pairs => Interlocked.Read(ref _pairs);

    /// <summary>Secunde de IQ scrise.</summary>
    public double Seconds => Pairs / (double)SampleRate;

    /// <summary>Marimea fisierului (octeti).</summary>
    public long Bytes => HeaderBytes + Pairs * 4;

    /// <summary>Blocuri pierdute pentru ca discul nu a tinut pasul (coada plina).</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>Eroarea de scriere (disc plin...), dupa care inregistrarea s-a oprit; null daca merge.</summary>
    public Exception? Error => Volatile.Read(ref _error);

    /// <summary>Copiaza blocul (I, Q intercalate) si se intoarce imediat.</summary>
    public void Write(float[] iq, int pairs)
    {
        if (pairs <= 0 || _queue.IsAddingCompleted || Error != null) return;
        var copy = new float[2 * pairs];
        Array.Copy(iq, copy, 2 * pairs);
        try { if (!_queue.TryAdd(copy)) Interlocked.Increment(ref _dropped); }
        catch (InvalidOperationException) { }   // oprit intre timp
    }

    private void Run()
    {
        var bytes = new byte[0];
        long nextHeader = (long)(HeaderEverySeconds * SampleRate);
        try
        {
            foreach (var block in _queue.GetConsumingEnumerable())
            {
                if (bytes.Length < block.Length * 2) bytes = new byte[block.Length * 2];
                for (int i = 0; i < block.Length; i++)
                {
                    float v = block[i] * 32768f;
                    short s = v >= 32767f ? short.MaxValue : v <= -32768f ? short.MinValue : (short)MathF.Round(v);
                    bytes[2 * i] = (byte)s;
                    bytes[2 * i + 1] = (byte)(s >> 8);
                }
                _file.Write(bytes, 0, block.Length * 2);
                long pairs = Interlocked.Add(ref _pairs, block.Length / 2);
                if (pairs >= nextHeader)
                {
                    nextHeader = pairs + (long)(HeaderEverySeconds * SampleRate);
                    UpdateHeader(DateTime.UtcNow);
                }
            }
            UpdateHeader(DateTime.UtcNow);
        }
        catch (Exception e)
        {
            Volatile.Write(ref _error, e);
            _queue.CompleteAdding();
        }
    }

    // ------------------------------------------------------------------
    // Antetul: RIFF, fmt (PCM 16 bit stereo), auxi, data
    // ------------------------------------------------------------------

    /// <summary>"auxi" ca la SpectraVue / HDSDR: doua SYSTEMTIME, apoi frecventa centrala si rata (DWORD).</summary>
    internal const int AuxiBytes = 68;
    internal const int HeaderBytes = 12 + 24 + 8 + AuxiBytes + 8;

    private void WriteHeader(DateTime stopUtc)
    {
        var h = new byte[HeaderBytes];
        using (var w = new BinaryWriter(new MemoryStream(h)))
        {
            long data = Pairs * 4;
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write((uint)Math.Min(uint.MaxValue, HeaderBytes - 8 + data));
            w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt "));
            w.Write(16);
            w.Write((ushort)1); w.Write((ushort)2);   // PCM, stereo
            w.Write(SampleRate); w.Write(SampleRate * 4);
            w.Write((ushort)4); w.Write((ushort)16);
            w.Write(Encoding.ASCII.GetBytes("auxi"));
            w.Write(AuxiBytes);
            WriteSystemTime(w, _startUtc);
            WriteSystemTime(w, stopUtc);
            w.Write((uint)Math.Clamp(CenterHz, 0, uint.MaxValue));   // CenterFreq
            w.Write((uint)SampleRate);                              // ADFrequency
            w.Write(0u);                                            // IFFrequency
            w.Write((uint)SampleRate);                              // Bandwidth
            w.Write(0u);                                            // IQOffset
            for (int i = 0; i < 4; i++) w.Write(0u);                // Unused
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write((uint)Math.Min(uint.MaxValue, data));
        }
        _file.Position = 0;
        _file.Write(h, 0, h.Length);
    }

    private void UpdateHeader(DateTime stopUtc)
    {
        long end = _file.Position;
        WriteHeader(stopUtc);
        _file.Position = Math.Max(end, HeaderBytes);
        _file.Flush(flushToDisk: false);
    }

    private static void WriteSystemTime(BinaryWriter w, DateTime t)
    {
        w.Write((ushort)t.Year); w.Write((ushort)t.Month); w.Write((ushort)t.DayOfWeek); w.Write((ushort)t.Day);
        w.Write((ushort)t.Hour); w.Write((ushort)t.Minute); w.Write((ushort)t.Second); w.Write((ushort)t.Millisecond);
    }

    /// <summary>Numele fisierului: IQ_20261214_101500Z_14080000Hz_96k.wav (ora UTC, centrul, rata).</summary>
    public static string FileName(DateTime utc, long centerHz, int sampleRate) =>
        string.Create(CultureInfo.InvariantCulture, $"IQ_{utc:yyyyMMdd_HHmmss}Z_{centerHz}Hz_{sampleRate / 1000}k.wav");

    /// <summary>Opreste: scrie tot ce e in coada si inchide fisierul.</summary>
    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join(10_000);
        try { _file.Dispose(); } catch (IOException) { }
    }
}
