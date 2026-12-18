using System.Text;
using System.Xml.Linq;
using RttyDecoder.Core.Logging;

namespace RttyDecoder.Core.Tests;

/// <summary>Statia mea si legatura cu programul de log (Log4OM).</summary>
public class LoggingTests
{
    private static MyStation Yo9va() => new() { Grid = "kn35", Qth = "Bacău", Name = "Eugen", CqZone = 20, ItuZone = 28, County = "bc" };

    [Fact]
    public void VariabileleStatieiInMacro()
    {
        string text = Yo9va().Expand("TU {NAME} {QTH} {GRID} {CQZ} {ITUZ} {JUD} {MYCALL}", out var missing);
        Assert.Equal("TU EUGEN BACĂU KN35 20 28 BC {MYCALL}", text);   // {MYCALL} ramane pentru decodor
        Assert.Empty(missing);

        text = new MyStation().Expand("5NN {CQZ} {cqz}", out missing);
        Assert.Equal("5NN {CQZ} {cqz}", text);
        Assert.Single(missing);
        Assert.Contains("{CQZ}", missing[0]);
        Assert.Null(new MyStation().Value("EXCHANGE"));
        Assert.Equal("05", new MyStation { CqZone = 5 }.Value("cqz"));
    }

    [Fact]
    public void CampurileAdifAleStatiei()
    {
        var f = Yo9va().AdifFields().ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal("KN35", f["MY_GRIDSQUARE"]);
        Assert.Equal("Bacău", f["MY_CITY"]);
        Assert.Equal("Eugen", f["MY_NAME"]);
        Assert.Equal("20", f["MY_CQ_ZONE"]);
        Assert.Equal("28", f["MY_ITU_ZONE"]);
        Assert.Equal("BC", f["MY_CNTY"]);
        Assert.Empty(new MyStation().AdifFields());
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("KN35", true)]
    [InlineData("kn35dq", true)]
    [InlineData("KN35DQ12", true)]
    [InlineData("KN3", false)]
    [InlineData("KZ35", false)]
    [InlineData("KN35DZ", false)]
    [InlineData("KN35D", false)]
    public void Locatorul(string grid, bool ok) => Assert.Equal(ok, MyStation.IsGrid(grid));

    [Fact]
    public void Log4OmRemoteControl()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var set = XElement.Parse(Log4OmRemote.Message(" yo9va ", id));
        Assert.Equal("RemoteControlRequest", set.Name.LocalName);
        Assert.Equal("0F8FAD5B-D9CB-469F-A165-70867728950E", set.Element("MessageId")!.Value);
        Assert.Equal("SetCallsign", set.Element("RemoteControlMessage")!.Value);
        Assert.Equal("YO9VA", set.Element("Callsign")!.Value);

        var clear = XElement.Parse(Log4OmRemote.Message(""));
        Assert.Equal("ClearUI", clear.Element("RemoteControlMessage")!.Value);
        Assert.Null(clear.Element("Callsign"));
        Assert.Equal("A&<B", XElement.Parse(Log4OmRemote.Message("a&<b")).Element("Callsign")!.Value);   // XML corect
    }

    [Fact]
    public void WsjtxLoggedAdif()
    {
        const string adif = "<ADIF_VER:5>3.1.8<EOH>\r\n<CALL:5>DL1AB<MODE:4>RTTY<EOR>\r\n";
        byte[] data = WsjtxMessage.LoggedAdif(adif);
        Assert.Equal(new byte[] { 0xAD, 0xBC, 0xCB, 0xDA, 0, 0, 0, 2, 0, 0, 0, 12 }, data[..12]);
        var (kind, id, offset) = WsjtxMessage.ReadHeader(data);
        Assert.Equal(WsjtxMessage.Kind.LoggedAdif, kind);
        Assert.Equal("RttyDecoder", id);
        Assert.Equal(adif, WsjtxMessage.ReadUtf8(data, ref offset));
        Assert.Equal(data.Length, offset);
        Assert.Throws<InvalidDataException>(() => WsjtxMessage.ReadHeader(new byte[20]));
    }

    private sealed record Sent(string Host, int Port, byte[] Data);

    private static (LoggerLink Link, List<Sent> Sent) Link(LoggerSettings settings)
    {
        var sent = new List<Sent>();
        var link = new LoggerLink((h, p, d) => { lock (sent) sent.Add(new(h, p, d)); return Task.CompletedTask; }) { Settings = settings };
        return (link, sent);
    }

    private static List<Sent> Wait(LoggerLink link, List<Sent> sent)
    {
        Assert.True(link.Flush().Wait(TimeSpan.FromSeconds(30)));
        lock (sent) return sent.ToList();
    }

    [Fact]
    public void Log4OmPrimesteIndicativulSiQsoUl()
    {
        var (link, sent) = Link(new LoggerSettings { Log4OmHost = "10.0.0.5" });
        Assert.True(link.CallsignChanged("dl1ab"));
        Assert.False(link.CallsignChanged("DL1AB"));                 // acelasi: nu se mai trimite
        Assert.True(link.QsoLogged("<CALL:5>DL1AB<EOR>"));
        var all = Wait(link, sent);
        Assert.Equal(2, all.Count);
        var call = all.Single(s => s.Port == LoggerSettings.Log4OmRemoteDefaultPort);
        Assert.Equal("10.0.0.5", call.Host);
        Assert.Contains("<Callsign>DL1AB</Callsign>", Encoding.UTF8.GetString(call.Data));
        var qso = all.Single(s => s.Port == LoggerSettings.Log4OmQsoDefaultPort);
        Assert.Equal(WsjtxMessage.Kind.LoggedAdif, WsjtxMessage.ReadHeader(qso.Data).Kind);

        link.Settings = new LoggerSettings { Log4OmFormat = Log4OmQsoFormat.Adif, Log4OmQsoPort = 2333 };
        Assert.True(link.QsoLogged("<CALL:5>DL1AB<EOR>"));
        var adif = Wait(link, sent).Last();
        Assert.Equal(2333, adif.Port);
        Assert.Equal("<CALL:5>DL1AB<EOR>", Encoding.UTF8.GetString(adif.Data));
    }

    [Fact]
    public void FaraLog4OmNuPleacaNimic()
    {
        foreach (var settings in new[]
                 {
                     new LoggerSettings { Log4OmOn = false },                                  // Log4OM oprit (N1MM: inca nimic)
                     new LoggerSettings { Log4OmCallOn = false, Log4OmQsoOn = false },
                 })
        {
            var (link, sent) = Link(settings);
            Assert.False(link.CallsignChanged("DL1AB"));
            Assert.False(link.QsoLogged("<CALL:5>DL1AB<EOR>"));
            Assert.Empty(Wait(link, sent));
        }
    }

    [Fact]
    public void EroareaDeReteaNuOpresteNimic()
    {
        var link = new LoggerLink((_, _, _) => throw new System.Net.Sockets.SocketException(10051)) { Settings = new() };
        Assert.True(link.CallsignChanged("DL1AB"));
        Assert.True(link.Flush().Wait(TimeSpan.FromSeconds(30)));
        Assert.StartsWith("127.0.0.1:2241", link.LastError);
    }

    [Fact]
    public void AmandouaLoggerelePornteImplicit()
    {
        var s = new LoggerSettings();
        Assert.True(s.Log4OmOn);
        Assert.True(s.N1mmOn);
        // setarile vechi ("Kind": "Log4Om") se citesc fara eroare: amandoua pornite
        var old = System.Text.Json.JsonSerializer.Deserialize<LoggerSettings>("{\"Kind\":\"Log4Om\",\"Log4OmQsoPort\":2238}")!;
        Assert.True(old.Log4OmOn && old.N1mmOn);
        Assert.Equal(2238, old.Log4OmQsoPort);
    }

    [Fact]
    public void PorturileGresiteRevinLaImplicit()
    {
        var s = new LoggerSettings { Log4OmHost = " ", Log4OmQsoPort = 0, Log4OmCallPort = 70000, N1mmPort = -1 };
        s.Normalize();
        Assert.Equal(("127.0.0.1", 2237, 2241, 7362), (s.Log4OmHost, s.Log4OmQsoPort, s.Log4OmCallPort, s.N1mmPort));
    }
}
