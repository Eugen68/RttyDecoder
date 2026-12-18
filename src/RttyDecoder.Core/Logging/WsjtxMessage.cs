using System.Buffers.Binary;
using System.Text;

namespace RttyDecoder.Core.Logging;

/// <summary>
/// Mesajele UDP ale protocolului WSJT-X (NetworkMessage, folosit si de JTDX / MSHV), pe care loggerele (Log4OM:
/// conexiunea JT_MESSAGE) le primesc. Serializare Qt QDataStream, big-endian: numarul magic, schema, tipul
/// mesajului, id-ul programului (QByteArray UTF-8), apoi campurile.
/// </summary>
public static class WsjtxMessage
{
    public const uint Magic = 0xADBCCBDA;
    public const uint Schema = 2;
    public const string ProgramId = "RttyDecoder";

    /// <summary>Tipurile folosite aici.</summary>
    public enum Kind : uint { Heartbeat = 0, LoggedAdif = 12 }

    /// <summary>"Logged ADIF" (tipul 12): textul ADIF al unui QSO (antet + o inregistrare).</summary>
    public static byte[] LoggedAdif(string adif) => Build(Kind.LoggedAdif, w => w.Utf8(adif));

    /// <summary>Heartbeat (tipul 0): schema maxima, versiunea si reviziunea.</summary>
    public static byte[] Heartbeat(string version) => Build(Kind.Heartbeat, w => { w.U32(Schema); w.Utf8(version); w.Utf8(""); });

    private static byte[] Build(Kind kind, Action<Writer> body)
    {
        var w = new Writer();
        w.U32(Magic);
        w.U32(Schema);
        w.U32((uint)kind);
        w.Utf8(ProgramId);
        body(w);
        return w.ToArray();
    }

    /// <summary>Citeste antetul unui mesaj (pentru teste si verificari): tipul, id-ul si pozitia de dupa antet.</summary>
    public static (Kind Kind, string Id, int Offset) ReadHeader(byte[] data)
    {
        if (data.Length < 16 || BinaryPrimitives.ReadUInt32BigEndian(data) != Magic) throw new InvalidDataException("Nu e un mesaj WSJT-X.");
        var kind = (Kind)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));
        int offset = 12;
        string id = ReadUtf8(data, ref offset) ?? "";
        return (kind, id, offset);
    }

    /// <summary>Un QByteArray UTF-8: lungimea (0xFFFFFFFF = null), apoi octetii.</summary>
    public static string? ReadUtf8(byte[] data, ref int offset)
    {
        uint length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
        offset += 4;
        if (length == uint.MaxValue) return null;
        string s = Encoding.UTF8.GetString(data, offset, (int)length);
        offset += (int)length;
        return s;
    }

    private sealed class Writer
    {
        private readonly MemoryStream _ms = new();

        public void U32(uint v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, v);
            _ms.Write(b);
        }

        public void Utf8(string? s)
        {
            if (s == null) { U32(uint.MaxValue); return; }
            byte[] b = Encoding.UTF8.GetBytes(s);
            U32((uint)b.Length);
            _ms.Write(b);
        }

        public byte[] ToArray() => _ms.ToArray();
    }
}
