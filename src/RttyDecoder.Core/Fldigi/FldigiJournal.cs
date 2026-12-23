using System.Text;

using RttyDecoder.Core.Logging;

namespace RttyDecoder.Core.Fldigi;

/// <summary>
/// Jurnalul serverului fldigi: ce metode cheama programul de log (N1MM) si ce i-am raspuns
/// (Jurnal\Fldigi_yyyyMMdd_HHmmssZ.txt). Citirile repetate (text.get_rx_length, main.get_trx_state...) se scriu
/// doar cand se schimba raspunsul sau o data pe minut; la oprire, cate apeluri a avut fiecare metoda. Metodele
/// doar acceptate (valoare neutra) au "~" in fata, cele necunoscute (fault) "!": ele spun ce mai trebuie facut.
/// </summary>
public sealed class FldigiJournal : IDisposable
{
    private readonly TextWriter _w;
    private readonly object _lock = new();
    private readonly Dictionary<string, (string Line, DateTime At)> _last = new();
    private readonly SortedDictionary<string, (int Count, char Mark)> _counts = new(StringComparer.Ordinal);
    private bool _disposed;

    public FldigiJournal(TextWriter writer) => _w = SafeTextWriter.Wrap(writer);

    public string? Path { get; private init; }

    public static FldigiJournal Create(string folder, DateTime utc)
    {
        Directory.CreateDirectory(folder);
        string name = $"Fldigi_{utc:yyyyMMdd_HHmmss}Z";
        string path = System.IO.Path.Combine(folder, name + ".txt");
        for (int n = 2; File.Exists(path); n++) path = System.IO.Path.Combine(folder, $"{name}_{n}.txt");
        var w = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
        return new FldigiJournal(w) { Path = path };
    }

    public void Header(string info)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _w.WriteLine($"# Jurnal RttyDecoder server fldigi (XML-RPC), pornit {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
            foreach (var l in info.Split('\n')) _w.WriteLine("# " + l.TrimEnd('\r'));
            _w.WriteLine("# Coloane: ora UTC | metoda(parametri) -> raspunsul nostru");
            _w.WriteLine("# \"~\" = metoda doar acceptata (raspuns neutru), \"!\" = necunoscuta (fault). Citirile repetate apar doar la schimbare.");
            _w.WriteLine("#");
        }
    }

    public void Note(string text)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _w.WriteLine($"{DateTime.UtcNow:HH:mm:ss.fff}  # {text}");
        }
    }

    public void Exchange(FldigiExchange x)
    {
        lock (_lock)
        {
            if (_disposed) return;
            char mark = x.Fault ? '!' : x.Handled ? ' ' : '~';
            _counts[x.Method] = (_counts.TryGetValue(x.Method, out var c) ? c.Count + 1 : 1, mark);
            string line = $"{mark} {x.Method}({x.Args})  ->  {x.Reply}";
            bool poll = x.Args.Length == 0 && !x.Fault && !x.Method.Contains(".set_", StringComparison.Ordinal)
                        && x.Method is not ("main.tx" or "main.rx" or "main.abort" or "text.clear_rx" or "text.clear_tx" or "log.clear");
            string key = x.Client + " " + x.Method;
            if (poll && _last.TryGetValue(key, out var last) && last.Line == line && x.Utc - last.At < TimeSpan.FromMinutes(1)) return;
            _last[key] = (line, x.Utc);
            _w.WriteLine($"{x.Utc:HH:mm:ss.fff} {line}");
        }
    }

    public string Summary()
    {
        lock (_lock) return string.Join(", ", _counts.Select(kv => (kv.Value.Mark == ' ' ? "" : kv.Value.Mark.ToString()) + kv.Key + " x" + kv.Value.Count));
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _w.WriteLine($"{DateTime.UtcNow:HH:mm:ss.fff}  # oprit. Apeluri: {(_counts.Count == 0 ? "niciunul" : Summary())}");
            _disposed = true;
            _w.Dispose();
        }
    }
}
