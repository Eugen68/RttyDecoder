using System.Globalization;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace RttyDecoder.Core.Fldigi;

/// <summary>Un apel XML-RPC: metoda si parametrii (string, int, double, bool, byte[], object?[], Dictionary).</summary>
public sealed record XmlRpcCall(string Method, IReadOnlyList<object?> Params);

/// <summary>Eroare XML-RPC (fault): metoda necunoscuta, parametri gresiti.</summary>
public sealed class XmlRpcFault(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>XML-RPC minimal (specificatia de la xmlrpc.com), cat ii trebuie unui server compatibil fldigi.</summary>
public static class XmlRpc
{
    public static XmlRpcCall ParseCall(string xml)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (Exception e)
        {
            throw new XmlRpcFault(-32700, "XML invalid: " + e.Message);
        }
        var root = doc.Root;
        if (root?.Name.LocalName != "methodCall") throw new XmlRpcFault(-32600, "lipseste methodCall");
        string method = root.Element("methodName")?.Value.Trim() ?? throw new XmlRpcFault(-32600, "lipseste methodName");
        var ps = root.Element("params")?.Elements("param").Select(p => p.Element("value") is { } v ? Value(v) : null).ToList()
                 ?? new List<object?>();
        return new XmlRpcCall(method, ps);
    }

    private static object? Value(XElement v)
    {
        var t = v.Elements().FirstOrDefault();
        if (t == null) return v.Value;   // fara tip: string
        string s = t.Value;
        switch (t.Name.LocalName)
        {
            case "string": return s;
            case "i4":
            case "int": return int.Parse(s.Trim(), CultureInfo.InvariantCulture);
            case "i8": return long.Parse(s.Trim(), CultureInfo.InvariantCulture);
            case "double": return double.Parse(s.Trim(), CultureInfo.InvariantCulture);
            case "boolean": return s.Trim() is "1" or "true";
            case "base64": return s.Trim().Length == 0 ? Array.Empty<byte>() : Convert.FromBase64String(s.Trim());
            case "nil": return null;
            case "dateTime.iso8601": return s.Trim();
            case "array":
                return t.Element("data")?.Elements("value").Select(Value).ToArray() ?? Array.Empty<object?>();
            case "struct":
                return t.Elements("member").ToDictionary(m => m.Element("name")?.Value ?? "", m => m.Element("value") is { } mv ? Value(mv) : null);
            default: throw new XmlRpcFault(-32602, "tip necunoscut: " + t.Name.LocalName);
        }
    }

    public static string Response(object? result)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\"?>\n<methodResponse><params><param>");
        Write(sb, result);
        sb.Append("</param></params></methodResponse>\n");
        return sb.ToString();
    }

    public static string Fault(int code, string message)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\"?>\n<methodResponse><fault><value><struct>");
        sb.Append("<member><name>faultCode</name><value><int>").Append(code.ToString(CultureInfo.InvariantCulture)).Append("</int></value></member>");
        sb.Append("<member><name>faultString</name><value><string>").Append(SecurityElement.Escape(message)).Append("</string></value></member>");
        sb.Append("</struct></value></fault></methodResponse>\n");
        return sb.ToString();
    }

    /// <summary>
    /// Stringurile ies fara &lt;string&gt;, ca la fldigi (unii clienti citesc textul din &lt;value&gt; asa cum e);
    /// e tot XML-RPC valid: o valoare fara tip e string.
    /// </summary>
    private static void Write(StringBuilder sb, object? v)
    {
        sb.Append("<value>");
        switch (v)
        {
            case null: break;
            case string s: sb.Append(SecurityElement.Escape(s)); break;
            case bool b: sb.Append("<boolean>").Append(b ? '1' : '0').Append("</boolean>"); break;
            case int i: sb.Append("<i4>").Append(i.ToString(CultureInfo.InvariantCulture)).Append("</i4>"); break;
            case long l: sb.Append("<i4>").Append(((int)Math.Clamp(l, int.MinValue, int.MaxValue)).ToString(CultureInfo.InvariantCulture)).Append("</i4>"); break;
            case double d: sb.Append("<double>").Append(d.ToString("R", CultureInfo.InvariantCulture)).Append("</double>"); break;
            case byte[] bytes: sb.Append("<base64>").Append(Convert.ToBase64String(bytes)).Append("</base64>"); break;
            case IDictionary<string, object?> map:
                sb.Append("<struct>");
                foreach (var (k, mv) in map)
                {
                    sb.Append("<member><name>").Append(SecurityElement.Escape(k)).Append("</name>");
                    Write(sb, mv);
                    sb.Append("</member>");
                }
                sb.Append("</struct>");
                break;
            case System.Collections.IEnumerable list:
                sb.Append("<array><data>");
                foreach (var item in list) Write(sb, item);
                sb.Append("</data></array>");
                break;
            default: sb.Append(SecurityElement.Escape(Convert.ToString(v, CultureInfo.InvariantCulture))); break;
        }
        sb.Append("</value>");
    }
}
