using System.Globalization;
using System.Text;

namespace RttyDecoder.Core.Logging;

/// <summary>
/// Jurnalul emulatorului CAT: ce comenzi trimite programul de log (N1MM) pe portul emulat si ce i-am raspuns.
/// Ca sa ramana mic, o comanda care se repeta (citirile periodice) se scrie doar prima data, cand raspunsul se
/// schimba si o data pe minut; la inchidere, un rezumat cu numarul fiecarei comenzi. Comenzile necunoscute
/// (raspuns "?;") si cele neaplicate se scriu mereu, cu "!" in fata: ele spun ce mai trebuie emulat.
/// </summary>
public sealed class CatJournal : IDisposable
{
    private readonly TextWriter _w;
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();
    private readonly Dictionary<string, (string Line, DateTime At)> _last = new();
    private readonly SortedDictionary<string, (int Count, bool Known)> _counts = new(StringComparer.Ordinal);
    private bool _disposed;
    private DateTime? _lastAny;

    public CatJournal(TextWriter writer, Func<DateTime>? utcNow = null)
    {
        _w = SafeTextWriter.Wrap(writer);
        _now = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>Fisierul (null daca jurnalul scrie in alta parte).</summary>
    public string? Path { get; private init; }

    /// <summary>Cat timp nu se rescrie o comanda repetata cu acelasi raspuns.</summary>
    public TimeSpan RepeatEvery { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>De la cat timp fara comenzi se noteaza pauza.</summary>
    public TimeSpan Gap { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Jurnal nou in <paramref name="folder"/>: Cat_yyyyMMdd_HHmmssZ.txt (UTF-8).</summary>
    public static CatJournal Create(string folder, DateTime utc)
    {
        Directory.CreateDirectory(folder);
        string name = $"Cat_{utc:yyyyMMdd_HHmmss}Z";
        string path = System.IO.Path.Combine(folder, name + ".txt");
        for (int n = 2; File.Exists(path); n++) path = System.IO.Path.Combine(folder, $"{name}_{n}.txt");
        var w = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
        {
            AutoFlush = true,
        };
        return new CatJournal(w) { Path = path };
    }

    public void Header(string info)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _w.WriteLine($"# Jurnal RttyDecoder emulator CAT (FTDX10), pornit {_now():yyyy-MM-dd HH:mm:ss} UTC");
            foreach (var l in info.Split('\n')) _w.WriteLine("# " + l.TrimEnd('\r'));
            _w.WriteLine("# Coloane: ora UTC | comanda primita -> raspunsul nostru (- = niciunul) | nota");
            _w.WriteLine("# \"# statia:\" = ce raporteaza statia reala (la fiecare schimbare), ca sa se vada cine a ramas in urma.");
            _w.WriteLine("# \"!\" = comanda necunoscuta (\"?;\") sau neaplicata. Citirile repetate apar doar cand raspunsul se schimba.");
            _w.WriteLine("#");
        }
    }

    /// <summary>O linie libera (pornire, oprire, eroare).</summary>
    public void Note(string text)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _w.WriteLine($"{_now():HH:mm:ss.fff}  # {text}");
        }
    }

    /// <summary>Un schimb: comanda (fara ';'), raspunsul (null = niciunul), daca e emulata, nota.</summary>
    public void Exchange(DateTime utc, string command, string? reply, bool known, string? note)
    {
        lock (_lock)
        {
            if (_disposed) return;
            string key = Key(command);
            _counts[key] = (_counts.TryGetValue(key, out var c) ? c.Count + 1 : 1, known);
            // o pauza lunga intre comenzi: programul a asteptat ceva (de obicei un raspuns pe care nu l-a primit sau acceptat)
            if (_lastAny is { } prev && utc - prev >= Gap)
                _w.WriteLine($"{utc:HH:mm:ss.fff}  # pauza {(utc - prev).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s fara comenzi");
            _lastAny = utc;
            string line = $"{(known ? " " : "!")} {command};  ->  {reply ?? "-"}" + (note != null ? "  | " + note : "");
            // setarile (fara raspuns) si necunoscutele se scriu mereu; citirile doar la schimbare sau o data pe minut
            bool always = !known || reply == null;
            if (!always && _last.TryGetValue(command, out var last) && last.Line == line && utc - last.At < RepeatEvery) return;
            _last[command] = (line, utc);
            _w.WriteLine($"{utc:HH:mm:ss.fff} {line}");
        }
    }

    /// <summary>"FA" pentru "FA" si "FA014080000"; "MD0" pentru "MD0" si "MD0C" (comanda fara parametri).</summary>
    internal static string Key(string command) =>
        command.Length > 2 && command[..2] is "MD" or "AG" ? command[..Math.Min(3, command.Length)] : command[..Math.Min(2, command.Length)];

    /// <summary>Rezumatul: de cate ori a venit fiecare comanda.</summary>
    public string Summary()
    {
        lock (_lock)
        {
            return string.Join(", ", _counts.Select(kv =>
                (kv.Value.Known ? "" : "!") + kv.Key + " x" + kv.Value.Count.ToString(CultureInfo.InvariantCulture)));
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _w.WriteLine($"{_now():HH:mm:ss.fff}  # oprit. Comenzi primite: {(_counts.Count == 0 ? "niciuna" : Summary())}");
            _disposed = true;
            _w.Dispose();
        }
    }
}
