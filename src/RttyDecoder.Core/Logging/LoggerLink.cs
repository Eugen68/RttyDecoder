using System.Net.Sockets;
using System.Text;

namespace RttyDecoder.Core.Logging;

/// <summary>
/// Trimite programului de log ce trebuie, dupa <see cref="LoggerSettings"/>: la Log4OM indicativul corespondentului
/// (Remote Control) si QSO-urile logate (WSJT-X "Logged ADIF" sau ADIF text). Totul prin UDP, fara sa astepte
/// raspuns; o eroare de retea nu opreste nimic (se vede in <see cref="LastError"/>).
/// </summary>
public sealed class LoggerLink
{
    private readonly Func<string, int, byte[], Task> _send;
    private string _lastCall = "";

    /// <param name="send">Trimiterea UDP (adresa, port, octeti); implicit un UdpClient (testele o inlocuiesc).</param>
    public LoggerLink(Func<string, int, byte[], Task>? send = null) => _send = send ?? SendUdpAsync;

    public LoggerSettings Settings { get; set; } = new();

    /// <summary>Ultima eroare de trimitere (null daca a mers).</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Indicativul corespondentului (click pe el, sau golit dupa QSO). La Log4OM: in fereastra de intrare, doar cand
    /// se schimba. True daca s-a trimis ceva.
    /// </summary>
    public bool CallsignChanged(string call)
    {
        call = (call ?? "").Trim().ToUpperInvariant();
        var s = Settings;
        if (s.Kind != LoggerKind.Log4Om || !s.Log4OmCallOn || call == _lastCall) return false;
        _lastCall = call;
        Fire(s.Log4OmHost, s.Log4OmCallPort, Encoding.UTF8.GetBytes(Log4OmRemote.Message(call)));
        return true;
    }

    /// <summary>Un QSO logat (textul ADIF: antet + inregistrare). True daca s-a trimis.</summary>
    public bool QsoLogged(string adif)
    {
        var s = Settings;
        if (s.Kind != LoggerKind.Log4Om || !s.Log4OmQsoOn || string.IsNullOrWhiteSpace(adif)) return false;
        byte[] data = s.Log4OmFormat == Log4OmQsoFormat.Wsjtx ? WsjtxMessage.LoggedAdif(adif) : Encoding.UTF8.GetBytes(adif);
        Fire(s.Log4OmHost, s.Log4OmQsoPort, data);
        return true;
    }

    private readonly object _gate = new();
    private Task _pending = Task.CompletedTask;

    /// <summary>Se termina cand au plecat toate mesajele trimise pana acum (pentru teste si la inchidere).</summary>
    public Task Flush()
    {
        lock (_gate) return _pending;
    }

    private void Fire(string host, int port, byte[] data)
    {
        var task = Task.Run(async () =>
        {
            try { await _send(host, port, data).ConfigureAwait(false); LastError = null; }
            catch (Exception e) { LastError = $"{host}:{port} - {e.Message}"; }
        });
        lock (_gate) _pending = Task.WhenAll(_pending, task);
    }

    private static async Task SendUdpAsync(string host, int port, byte[] data)
    {
        using var udp = new UdpClient();
        await udp.SendAsync(data, data.Length, host, port).ConfigureAwait(false);
    }
}
