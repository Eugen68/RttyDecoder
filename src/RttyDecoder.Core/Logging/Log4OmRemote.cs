using System.Security;

namespace RttyDecoder.Core.Logging;

/// <summary>
/// Log4OM 2, "Remote Control" (interfata v1.1): mesaje XML prin UDP (portul 2241 implicit). <c>SetCallsign</c> pune
/// indicativul in fereastra de intrare a Log4OM (cu nume, QTH si "lucrat inainte"), ca si cum l-ai scrie acolo;
/// <c>ClearUI</c> o goleste. Log4OM le ignora daca indicativul l-a scris operatorul de mana.
/// (Dupa codul YO9VA din CWKey.)
/// </summary>
public static class Log4OmRemote
{
    /// <summary>Mesajul XML: <c>SetCallsign</c> cu indicativul, sau <c>ClearUI</c> daca e gol.</summary>
    public static string Message(string call, Guid? id = null)
    {
        call = call.Trim().ToUpperInvariant();
        string messageId = (id ?? Guid.NewGuid()).ToString().ToUpperInvariant();
        return call.Length == 0
            ? $"<RemoteControlRequest><MessageId>{messageId}</MessageId><RemoteControlMessage>ClearUI</RemoteControlMessage></RemoteControlRequest>"
            : $"<RemoteControlRequest><MessageId>{messageId}</MessageId><RemoteControlMessage>SetCallsign</RemoteControlMessage><Callsign>{SecurityElement.Escape(call)}</Callsign></RemoteControlRequest>";
    }
}
