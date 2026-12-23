using System.Net.Http;
using System.Text;
using System.Xml.Linq;
using RttyDecoder.Core.Fldigi;

namespace RttyDecoder.Core.Tests;

/// <summary>Serverul compatibil fldigi (XML-RPC) pentru N1MM Logger+.</summary>
public class FldigiServerTests
{
    private sealed class Host : IFldigiHost
    {
        public int CarrierHz { get; set; } = 2210;
        public void SetCarrier(int hz) => CarrierHz = hz;
        public bool Reverse { get; set; }
        public void SetReverse(bool on) => Reverse = on;
        public bool Afc { get; set; }
        public void SetAfc(bool on) => Afc = on;
        public bool Squelch { get; set; } = true;
        public void SetSquelch(bool on) => Squelch = on;
        public double DialHz { get; set; } = 14_085_000;
        public bool IsTransmitting { get; set; }
        public List<string> Log { get; } = new();
        public void StartTx() { IsTransmitting = true; Log.Add("start"); }
        public void SendTx(string text) => Log.Add("send " + text);
        public void EndTxWhenSent() => Log.Add("end");
        public void StopTx() { IsTransmitting = false; Log.Add("stop"); }
    }

    private static string Call(string method, params string[] typedParams) =>
        "<?xml version=\"1.0\"?><methodCall><methodName>" + method + "</methodName><params>" +
        string.Concat(typedParams.Select(p => "<param><value>" + p + "</value></param>")) + "</params></methodCall>";

    private static object? Result(string response)
    {
        var v = XDocument.Parse(response).Root!.Element("params")!.Element("param")!.Element("value")!;
        var t = v.Elements().FirstOrDefault();
        if (t == null) return v.Value;
        return t.Name.LocalName switch
        {
            "i4" or "int" => int.Parse(t.Value),
            "boolean" => t.Value == "1",
            "double" => double.Parse(t.Value, System.Globalization.CultureInfo.InvariantCulture),
            "base64" => Encoding.UTF8.GetString(Convert.FromBase64String(t.Value)),
            "array" => t.Element("data")!.Elements("value").Count(),
            _ => t.Value,
        };
    }

    [Fact]
    public void ParsareTipuri()
    {
        var c = XmlRpc.ParseCall(Call("x.y", "<i4>5</i4>", "<double>2.5</double>", "<boolean>1</boolean>", "abc", "<string>d&amp;e</string>",
            "<base64>" + Convert.ToBase64String("hi"u8.ToArray()) + "</base64>", "<array><data><value>a</value><value><int>2</int></value></data></array>"));
        Assert.Equal("x.y", c.Method);
        Assert.Equal(5, c.Params[0]);
        Assert.Equal(2.5, c.Params[1]);
        Assert.Equal(true, c.Params[2]);
        Assert.Equal("abc", c.Params[3]);
        Assert.Equal("d&e", c.Params[4]);
        Assert.Equal("hi"u8.ToArray(), (byte[])c.Params[5]!);
        Assert.Equal(2, ((object?[])c.Params[6]!).Length);
    }

    [Fact]
    public void TextulReceptionatPePozitiiSiDeLaUltimaCitire()
    {
        var api = new FldigiApi(new Host());
        api.AppendRx("CQ TEST ");
        api.AppendRx("YO9VA");
        Assert.Equal(13, api.Call("text.get_rx_length", [], out _));
        Assert.Equal("TEST", Encoding.UTF8.GetString((byte[])api.Call("text.get_rx", [3, 4], out _)!));
        Assert.Equal("YO9VA", Encoding.UTF8.GetString((byte[])api.Call("text.get_rx", [8, 100], out _)!));
        Assert.Equal("CQ TEST YO9VA", Encoding.UTF8.GetString((byte[])api.Call("rx.get_data", [], out _)!));
        Assert.Empty((byte[])api.Call("rx.get_data", [], out _)!);
        api.AppendRx(" K");
        Assert.Equal(" K", Encoding.UTF8.GetString((byte[])api.Call("rx.get_data", [], out _)!));
    }

    [Fact]
    public void EmisiaCaLaFldigi()
    {
        var host = new Host();
        var api = new FldigiApi(host);
        // N1MM: textul intai, apoi main.tx; "^r" = inapoi pe RX dupa text
        api.Call("text.add_tx", ["CQ TEST YO9VA YO9VA ^r"], out _);
        Assert.Empty(host.Log);
        api.Call("main.tx", [], out _);
        Assert.Equal(["start", "send CQ TEST YO9VA YO9VA ", "end"], host.Log);
        Assert.Equal("TX", api.Call("main.get_trx_state", [], out _));
        // in emisie textul pleaca direct
        host.Log.Clear();
        api.Call("text.add_tx", ["599 001"], out _);
        Assert.Equal(["send 599 001"], host.Log);
        api.Call("main.abort", [], out _);
        Assert.Equal("RX", api.Call("main.get_trx_state", [], out _));
    }

    [Fact]
    public void TonulSiReverse()
    {
        var host = new Host();
        var api = new FldigiApi(host);
        Assert.Equal(2210, api.Call("modem.get_carrier", [], out _));
        Assert.Equal(2210, api.Call("modem.set_carrier", [1500], out _));
        Assert.Equal(1500, host.CarrierHz);
        Assert.Equal(true, api.Call("main.toggle_reverse", [], out _));
        Assert.True(host.Reverse);
        Assert.Equal("RTTY", api.Call("modem.get_name", [], out _));
    }

    [Fact]
    public void ToateMetodeleFldigiRaspund()
    {
        var api = new FldigiApi(new Host());
        Assert.True(FldigiApi.Methods.Count >= 160, FldigiApi.Methods.Count.ToString());
        foreach (var (name, (sig, _)) in FldigiApi.Methods)
        {
            object?[] args = sig[(sig.IndexOf(':') + 1)..] switch
            {
                "i" => [1], "ii" => [0, 1], "d" => [1.0], "b" => [true], "s" => ["x"], "si" => ["x", 1], "A" => [new object?[] { "USB" }], "6" => ["x"u8.ToArray()],
                _ => [],
            };
            var r = api.Call(name, args, out _);
            string xml = XmlRpc.Response(r);
            Assert.NotNull(XDocument.Parse(xml));
        }
        Assert.Throws<XmlRpcFault>(() => api.Call("nu.exista", [], out _));
    }

    [Fact]
    public async Task PrinHttpCaUnClient()
    {
        var host = new Host();
        var api = new FldigiApi(host);
        using var server = new FldigiServer(api, 0);
        var seen = new List<FldigiExchange>();
        server.Exchanged += x => { lock (seen) seen.Add(x); };
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/RPC2") };
        async Task<object?> Post(string body)
        {
            var r = await http.PostAsync("", new StringContent(body, Encoding.UTF8, "text/xml"));
            r.EnsureSuccessStatusCode();
            return Result(await r.Content.ReadAsStringAsync());
        }
        Assert.Equal("fldigi", await Post(Call("fldigi.name")));
        Assert.Equal("RTTY", await Post(Call("modem.get_name")));
        api.AppendRx("TU 5NN");
        Assert.Equal(6, await Post(Call("text.get_rx_length")));
        Assert.Equal("TU 5NN", await Post(Call("text.get_rx", "<i4>0</i4>", "<i4>6</i4>")));
        await Post(Call("text.add_tx", "<string>TEST &amp; ^r</string>"));
        await Post(Call("main.tx"));
        Assert.Equal(["start", "send TEST & ", "end"], host.Log);
        var fault = await http.PostAsync("", new StringContent(Call("nu.exista"), Encoding.UTF8, "text/xml"));
        Assert.Contains("faultCode", await fault.Content.ReadAsStringAsync());
        lock (seen)
        {
            Assert.Contains(seen, x => x.Method == "nu.exista" && x.Fault);
            Assert.Contains(seen, x => x.Method == "text.add_tx" && x.Handled);
        }
    }

    [Fact]
    public void Jurnal()
    {
        var w = new StringWriter();
        var j = new FldigiJournal(w);
        var t = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 5; i++) j.Exchange(new FldigiExchange(t.AddSeconds(i), "c", "main.get_trx_state", "", "\"RX\"", true, false));
        j.Exchange(new FldigiExchange(t.AddSeconds(6), "c", "main.get_trx_state", "", "\"TX\"", true, false));
        j.Exchange(new FldigiExchange(t.AddSeconds(7), "c", "main.tune", "", "-", false, false));
        j.Exchange(new FldigiExchange(t.AddSeconds(8), "c", "x.y", "", "fault", false, true));
        j.Dispose();
        string s = w.ToString();
        Assert.Equal(2, s.Split('\n').Count(l => l.Contains("main.get_trx_state()")));
        Assert.Contains("~ main.tune()", s);
        Assert.Contains("! x.y()", s);
        Assert.Contains("main.get_trx_state x6", s);
    }
}
