using RttyDecoder.Core.Logging;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace RttyDecoder.Core.Skimmer;

/// <summary>
/// Jurnalul skimmer-ului: un fisier text cu tot ce se intampla cu statiile (gasite, confirmate, indicativ, in pauza,
/// revenite, scoase si de ce) si cu receptia (pornire, centru, QSY, oprire), cate un rand, cu ora UTC si timpul IQ.
/// </summary>
/// <remarks>Scrie de pe orice fir; fiecare rand ajunge imediat in fisier (un program oprit brusc il lasa intreg).</remarks>
public sealed class SkimmerJournal : IDisposable
{
    private readonly TextWriter _w;
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<int, string> _calls = new();
    private readonly Func<DateTime> _now;
    private RttySkimmer? _skimmer;
    private bool _disposed;

    public SkimmerJournal(TextWriter writer, Func<DateTime>? utcNow = null)
    {
        _w = SafeTextWriter.Wrap(writer);
        _now = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>Fisierul (null daca jurnalul scrie in alta parte).</summary>
    public string? Path { get; private init; }

    /// <summary>Randuri scrise.</summary>
    public int Lines { get; private set; }

    /// <summary>Jurnal nou in <paramref name="folder"/>: Skimmer_yyyyMMdd_HHmmssZ.txt (UTF-8).</summary>
    public static SkimmerJournal Create(string folder, DateTime utc)
    {
        Directory.CreateDirectory(folder);
        string path = System.IO.Path.Combine(folder, FileName(utc));
        for (int n = 2; File.Exists(path); n++)
            path = System.IO.Path.Combine(folder, System.IO.Path.GetFileNameWithoutExtension(FileName(utc)) + $"_{n}.txt");
        var w = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
        {
            AutoFlush = true,
        };
        return new SkimmerJournal(w) { Path = path };
    }

    public static string FileName(DateTime utc) => $"Skimmer_{utc:yyyyMMdd_HHmmss}Z.txt";

    /// <summary>Capul fisierului: ce inseamna coloanele, plus <paramref name="info"/> (sursa, centrul, setarile).</summary>
    public void Header(string info)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _w.WriteLine($"# Jurnal RttyDecoder Skimmer, pornit {_now():yyyy-MM-dd HH:mm:ss} UTC");
            foreach (var l in info.Split('\n')) _w.WriteLine("# " + l.TrimEnd('\r'));
            _w.WriteLine("# Coloane: ora UTC | timp IQ (mm:ss de la pornire; la WAV, pozitia in fisier) | eveniment | #statie | Mark kHz | dB | indicativ | detalii");
            _w.WriteLine("# Evenimente: GASITA (pereche noua), CONFIRMATA (RTTY), RESPINSA (nu e RTTY), INDICATIV, PAUZA, REVINE, SCOASA,");
            _w.WriteLine("#   DECODOARE (procesorul), START, STOP, CENTRU, QSY, RIG, IQ, CLEAR, STARE (rezumat pe minut).");
            _w.WriteLine("#   La PAUZA si SCOASA, dupa \"|\" vine ultimul text decodat.");
            _w.WriteLine("#");
        }
    }

    /// <summary>Scrie evenimentele lui <paramref name="skimmer"/> (si nu mai scrie pe ale celui de dinainte).</summary>
    public void Attach(RttySkimmer? skimmer)
    {
        if (_skimmer != null) _skimmer.Event -= OnEvent;
        _skimmer = skimmer;
        if (skimmer != null) skimmer.Event += OnEvent;
    }

    private void OnEvent(SkimmerEvent e) => Station(e);

    /// <summary>Un eveniment al skimmer-ului.</summary>
    public void Station(SkimmerEvent e)
    {
        string kind = e.Kind switch
        {
            SkimmerEventKind.Found => "GASITA",
            SkimmerEventKind.Verified => "CONFIRMATA",
            SkimmerEventKind.Rejected => "RESPINSA",
            SkimmerEventKind.Idle => "PAUZA",
            SkimmerEventKind.Back => "REVINE",
            SkimmerEventKind.Removed => "SCOASA",
            SkimmerEventKind.DecoderLimit => "DECODOARE",
            _ => e.Kind.ToString().ToUpperInvariant(),
        };
        if (e.Kind == SkimmerEventKind.DecoderLimit) { Write(e.Seconds, kind, e.Reason); return; }
        string call = _calls.TryGetValue(e.Id, out var c) ? c : e.Call ?? "";
        var sb = new StringBuilder();
        sb.Append(StationColumns(e.Id, e.MarkHz, e.SnrDb, call));
        sb.Append(e.Reason);
        if (e.Kind is SkimmerEventKind.Removed or SkimmerEventKind.Idle)
        {
            sb.Append(CultureInfo.InvariantCulture, $"; {e.Chars} car.");
            if (!e.Verified) sb.Append(", neconfirmata");
        }
        if (!string.IsNullOrEmpty(e.Text)) sb.Append(" | ").Append(OneLine(e.Text, 160));
        Write(e.Seconds, kind, sb.ToString());
        if (e.Kind is SkimmerEventKind.Removed or SkimmerEventKind.Rejected) _calls.TryRemove(e.Id, out _);
    }

    /// <summary>Indicativul recunoscut al unei statii (scrie doar cand se schimba).</summary>
    public void Call(double seconds, int id, long markHz, double snrDb, string call)
    {
        if (call.Length == 0) return;
        string? old = _calls.TryGetValue(id, out var c) ? c : null;
        if (old == call) return;
        _calls[id] = call;
        Write(seconds, "INDICATIV", StationColumns(id, markHz, snrDb, call) + (old == null ? "" : $"era {old}"));
    }

    /// <summary>Un eveniment al receptiei (START, QSY, CENTRU...).</summary>
    public void Note(double seconds, string kind, string details) => Write(seconds, kind, details);

    private static string StationColumns(int id, long markHz, double snrDb, string call) =>
        string.Format(CultureInfo.InvariantCulture, "#{0,-5} {1,10:F2} {2,4:+0;-0} dB  {3,-10} ", id, markHz / 1000.0, snrDb, call);

    private void Write(double seconds, string kind, string details)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        string line = string.Format(CultureInfo.InvariantCulture, "{0:HH:mm:ss}  {1:00}:{2:00}.{3}  {4,-10} {5}",
            _now(), (int)t.TotalMinutes, t.Seconds, t.Milliseconds / 100, kind, details);
        lock (_lock)
        {
            if (_disposed) return;
            try { _w.WriteLine(line); Lines++; } catch (IOException) { }
        }
    }

    /// <summary>Textul pe un rand (fara spatii duble), cel mult <paramref name="max"/> caractere de la sfarsit.</summary>
    public static string OneLine(string text, int max)
    {
        var s = text.Replace('\r', ' ').Replace('\n', ' ');
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        s = s.Trim();
        return s.Length <= max ? s : "…" + s[^max..];
    }

    public void Dispose()
    {
        Attach(null);
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            try { _w.Dispose(); } catch (IOException) { }
        }
    }
}
