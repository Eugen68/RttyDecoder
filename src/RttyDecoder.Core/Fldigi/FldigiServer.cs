using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RttyDecoder.Core.Fldigi;

/// <summary>Un apel primit: metoda, parametrii si raspunsul pe scurt (pentru jurnal).</summary>
public readonly record struct FldigiExchange(DateTime Utc, string Client, string Method, string Args, string Reply, bool Handled, bool Fault);

/// <summary>
/// Serverul XML-RPC (HTTP POST, ca xmlrpc-c din fldigi) pe portul fldigi (7362). Fiecare client pe conexiunea
/// lui; mai multi clienti deodata (N1MM si alt program).
/// </summary>
public sealed class FldigiServer : IDisposable
{
    private readonly FldigiApi _api;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<TcpClient> _clients = new();

    /// <summary>Cel mai mare corp de cerere acceptat (text.add_tx cu un macro lung are cativa KB).</summary>
    public const int MaxBody = 1 << 20;

    public event Action<FldigiExchange>? Exchanged;
    public event Action<string>? ClientChanged;

    public FldigiServer(FldigiApi api, int port, bool network = false)
    {
        _api = api;
        _listener = new TcpListener(network ? IPAddress.Any : IPAddress.Loopback, port);
        _listener.Start();   // portul ocupat (fldigi pornit?) -> SocketException catre apelant
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoop();
    }

    public int Port { get; }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try
            {
                c = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch
            {
                return;
            }
            lock (_clients) _clients.Add(c);
            _ = Serve(c);
        }
    }

    private async Task Serve(TcpClient client)
    {
        string who = client.Client.RemoteEndPoint?.ToString() ?? "?";
        ClientChanged?.Invoke("conectat " + who);
        try
        {
            using var _ = client;
            var s = client.GetStream();
            var buf = new MemoryStream();
            var chunk = new byte[8192];
            while (!_stop.IsCancellationRequested)
            {
                // antetul HTTP
                int headerEnd;
                while ((headerEnd = IndexOf(buf, "\r\n\r\n"u8)) < 0)
                {
                    int n = await s.ReadAsync(chunk, _stop.Token);
                    if (n == 0) return;
                    buf.Write(chunk, 0, n);
                    if (buf.Length > 1 << 20) return;
                }
                var data = buf.ToArray();
                string head = Encoding.ASCII.GetString(data, 0, headerEnd);
                int length = 0;
                bool close = false;
                foreach (var line in head.Split("\r\n"))
                {
                    int c = line.IndexOf(':');
                    if (c < 0) continue;
                    string name = line[..c].Trim(), value = line[(c + 1)..].Trim();
                    if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out length);
                    if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase) && value.Equals("close", StringComparison.OrdinalIgnoreCase)) close = true;
                }
                if (head.StartsWith("HTTP/1.0", StringComparison.Ordinal) || head.Contains(" HTTP/1.0", StringComparison.Ordinal)) close = true;
                if (length is < 0 or > MaxBody) return;   // un apel XML-RPC are cativa KB
                int bodyStart = headerEnd + 4;
                while (data.Length - bodyStart < length)
                {
                    int n = await s.ReadAsync(chunk, _stop.Token);
                    if (n == 0) return;
                    buf.Write(chunk, 0, n);
                    data = buf.ToArray();
                }
                string body = Encoding.UTF8.GetString(data, bodyStart, length);
                buf.SetLength(0);
                buf.Write(data, bodyStart + length, data.Length - bodyStart - length);   // cererea urmatoare, daca a venit deja

                string reply = Handle(who, body);
                var bytes = Encoding.UTF8.GetBytes(reply);
                var header = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nServer: RttyDecoder fldigi\r\nContent-Type: text/xml\r\nContent-Length: " +
                    bytes.Length.ToString(CultureInfo.InvariantCulture) + "\r\n" + (close ? "Connection: close\r\n" : "") + "\r\n");
                await s.WriteAsync(header, _stop.Token);
                await s.WriteAsync(bytes, _stop.Token);
                if (close) return;
            }
        }
        catch
        {
            // clientul a inchis conexiunea
        }
        finally
        {
            lock (_clients) _clients.Remove(client);
            ClientChanged?.Invoke("deconectat " + who);
        }
    }

    /// <summary>Un corp de cerere XML-RPC -> raspunsul XML (si un rand in jurnal).</summary>
    internal string Handle(string who, string body)
    {
        string method = "?", args = "", reply;
        FldigiExchange x;
        try
        {
            var call = XmlRpc.ParseCall(body);
            method = call.Method;
            args = string.Join(", ", call.Params.Select(Short));
            object? result = _api.Call(call.Method, call.Params, out bool handled);
            reply = XmlRpc.Response(result);
            x = new FldigiExchange(DateTime.UtcNow, who, method, args, Short(result), handled, false);
        }
        catch (XmlRpcFault f)
        {
            reply = XmlRpc.Fault(f.Code, f.Message);
            x = new FldigiExchange(DateTime.UtcNow, who, method, args, "fault " + f.Message, false, true);
        }
        catch (Exception e)
        {
            reply = XmlRpc.Fault(-32603, e.Message);
            x = new FldigiExchange(DateTime.UtcNow, who, method, args, "eroare " + e.Message, false, true);
        }
        // jurnalul nu schimba raspunsul: o comanda executata (main.tx) nu devine fault din cauza discului
        try { Exchanged?.Invoke(x); } catch { /* jurnalul se descurca singur */ }
        return reply;
    }

    /// <summary>Valoarea pe scurt: textele intre ghilimele, cu \n vizibil; base64 decodat; listele numarate.</summary>
    internal static string Short(object? v)
    {
        static string Text(string s)
        {
            s = s.Replace("\r", "\\r").Replace("\n", "\\n");
            return "\"" + (s.Length > 80 ? s[..80] + "..." : s) + "\"";
        }
        return v switch
        {
            null => "-",
            string s => Text(s),
            byte[] b => "bytes " + Text(Encoding.UTF8.GetString(b)),
            bool b => b ? "true" : "false",
            double d => d.ToString("0.###", CultureInfo.InvariantCulture),
            IDictionary<string, object?> m => "{" + string.Join(", ", m.Take(4).Select(kv => kv.Key + "=" + Short(kv.Value))) + (m.Count > 4 ? ", ..." : "") + "}",
            System.Collections.ICollection c => "[" + c.Count + "]",
            _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
        };
    }

    private static int IndexOf(MemoryStream ms, ReadOnlySpan<byte> pattern) =>
        ms.GetBuffer().AsSpan(0, (int)ms.Length).IndexOf(pattern);

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch { }
        lock (_clients)
        {
            foreach (var c in _clients) try { c.Close(); } catch { }
            _clients.Clear();
        }
        _stop.Dispose();
    }
}
