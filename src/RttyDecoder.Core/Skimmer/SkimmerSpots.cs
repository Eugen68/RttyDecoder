using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RttyDecoder.Core.Skimmer;

/// <summary>Un spot de la skimmer: indicativul, frecventa Mark-ului, cat e peste zgomot, daca cheama CQ.</summary>
public sealed record SkimmerSpot(string Call, long MarkHz, double SnrDb, bool Cq, DateTime Utc);

/// <summary>
/// Cand se trimite un spot: o data pentru fiecare indicativ pe o frecventa, apoi din nou doar dupa
/// <see cref="RepeatAfter"/>, sau daca s-a mutat mai mult de <see cref="MoveHz"/>.
/// </summary>
public sealed class SpotThrottle
{
    public TimeSpan RepeatAfter { get; init; } = TimeSpan.FromMinutes(10);
    public double MoveHz { get; init; } = 300;

    private readonly Dictionary<string, (long MarkHz, DateTime Utc)> _last = new(StringComparer.OrdinalIgnoreCase);

    public bool ShouldSpot(SkimmerSpot spot)
    {
        if (_last.TryGetValue(spot.Call, out var last)
            && Math.Abs(last.MarkHz - spot.MarkHz) <= MoveHz && spot.Utc - last.Utc < RepeatAfter) return false;
        _last[spot.Call] = (spot.MarkHz, spot.Utc);
        if (_last.Count > 5000)
            foreach (var old in _last.Where(p => spot.Utc - p.Value.Utc > RepeatAfter).Select(p => p.Key).ToList()) _last.Remove(old);
        return true;
    }

    public void Clear() => _last.Clear();
}

/// <summary>
/// Server de spoturi in formatul DX cluster (telnet), pentru loggere (N1MM Logger+, DXLog, Win-Test, Log4OM):
/// <c>DX de YO9VA-#:  14083.3  W1AW         RTTY 25 dB 45 BPS CQ          1349Z</c>.
/// Clientul isi da indicativul la conectare; "bye" sau "quit" inchide legatura. Scris de la zero (MIT).
/// </summary>
public sealed class SkimmerSpotServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly ConcurrentDictionary<int, Client> _clients = new();
    private readonly CancellationTokenSource _stop = new();
    private int _nextId;

    private sealed class Client(TcpClient tcp)
    {
        public TcpClient Tcp { get; } = tcp;
        public NetworkStream Stream { get; } = tcp.GetStream();
        public string Call { get; set; } = "";
        public bool LoggedIn { get; set; }
        public readonly object WriteLock = new();
    }

    /// <param name="spotter">Cine semneaza spoturile (de obicei indicativul propriu + "-#", ca la skimmere).</param>
    /// <param name="port">Portul TCP (7300 implicit, ca la alte skimmere).</param>
    /// <param name="anyAddress">Fals: doar de pe acest calculator (127.0.0.1); adevarat: si din retea.</param>
    public SkimmerSpotServer(string spotter, int port = 7300, bool anyAddress = false)
    {
        Spotter = string.IsNullOrWhiteSpace(spotter) ? "SKIMMER-#" : spotter.Trim().ToUpperInvariant();
        _listener = new TcpListener(anyAddress ? IPAddress.Any : IPAddress.Loopback, port);
    }

    public string Spotter { get; }

    /// <summary>Portul pe care asculta (si cand s-a cerut 0 = oricare liber).</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int ClientCount => _clients.Count(c => c.Value.LoggedIn);

    /// <summary>Spoturi trimise de la pornire.</summary>
    public long SpotCount => Interlocked.Read(ref _spotCount);
    private long _spotCount;

    public event Action<string>? Log;

    public void Start()
    {
        _listener.Start();
        _ = AcceptLoop();
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient tcp;
            try { tcp = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) { return; }   // oprit
            tcp.NoDelay = true;
            var client = new Client(tcp);
            int id = Interlocked.Increment(ref _nextId);
            _clients[id] = client;
            _ = Serve(id, client);
        }
    }

    private async Task Serve(int id, Client c)
    {
        try
        {
            Write(c, "RTTY Skimmer YO9VA - RTTY Decoder\r\nPlease enter your call: ");
            var reader = new StreamReader(c.Stream, Encoding.ASCII);
            while (!_stop.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(_stop.Token);
                if (line == null) break;
                line = Clean(line);
                if (!c.LoggedIn)
                {
                    if (line.Length == 0) { Write(c, "Please enter your call: "); continue; }
                    c.Call = line.Split(' ')[0].ToUpperInvariant();
                    c.LoggedIn = true;
                    Write(c, $"Hello {c.Call}, this is {Spotter}. RTTY spots from the skimmer.\r\n{Prompt(c)}");
                    Log?.Invoke($"Spoturi: {c.Call} conectat ({c.Tcp.Client.RemoteEndPoint}).");
                    continue;
                }
                string cmd = line.ToUpperInvariant();
                if (cmd is "BYE" or "QUIT" or "EXIT" or "B" or "Q") { Write(c, "73!\r\n"); break; }
                // comenzile de cluster (SET/..., SH/DX) nu au sens aici: doar promptul
                Write(c, Prompt(c));
            }
        }
        catch (Exception) { /* legatura picata */ }
        finally
        {
            _clients.TryRemove(id, out _);
            try { c.Tcp.Close(); } catch { }
            if (c.LoggedIn) Log?.Invoke($"Spoturi: {c.Call} deconectat.");
        }
    }

    private string Prompt(Client c) => $"{c.Call} de {Spotter} >\r\n";

    private static string Clean(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (char ch in s) if (ch >= ' ' && ch < 127) b.Append(ch);
        return b.ToString().Trim();
    }

    private void Write(Client c, string text)
    {
        byte[] data = Encoding.ASCII.GetBytes(text);
        lock (c.WriteLock) c.Stream.Write(data, 0, data.Length);
    }

    /// <summary>Spotul la toti clientii conectati (un client care nu mai raspunde e deconectat).</summary>
    public void Send(SkimmerSpot spot)
    {
        string line = Format(Spotter, spot) + "\r\n";
        foreach (var (id, c) in _clients)
        {
            if (!c.LoggedIn) continue;
            try { Write(c, line); }
            catch (Exception)
            {
                _clients.TryRemove(id, out _);
                try { c.Tcp.Close(); } catch { }
            }
        }
        Interlocked.Increment(ref _spotCount);
    }

    /// <summary>
    /// Randul DX cluster: "DX de " + spotter + ":", frecventa kHz (x.1) terminata la coloana 24,
    /// indicativul pe 12, comentariul pe 30, ora "HHmmZ" la coloana 70.
    /// </summary>
    public static string Format(string spotter, SkimmerSpot spot)
    {
        string head = ("DX de " + spotter + ":").PadRight(16);
        string khz = (spot.MarkHz / 1000.0).ToString("0.0", CultureInfo.InvariantCulture).PadLeft(8);
        string comment = $"RTTY {Math.Round(spot.SnrDb):0} dB 45 BPS{(spot.Cq ? " CQ" : "")}";
        if (comment.Length > 30) comment = comment[..30];
        string call = spot.Call.Length > 12 ? spot.Call[..12] : spot.Call;
        return $"{head}{khz}  {call,-12} {comment,-30} {spot.Utc:HHmm}Z";
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch { }
        foreach (var (_, c) in _clients) try { c.Tcp.Close(); } catch { }
        _clients.Clear();
    }
}
