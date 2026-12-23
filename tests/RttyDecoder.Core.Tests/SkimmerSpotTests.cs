using System.Net.Sockets;
using System.Text;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Core.Tests;

/// <summary>Spoturile skimmer-ului pentru loggere: formatul DX cluster, repetarile, serverul telnet.</summary>
public class SkimmerSpotTests
{
    private static readonly DateTime T0 = new(2026, 12, 13, 13, 49, 30, DateTimeKind.Utc);

    [Fact]
    public void RandulDxCluster()
    {
        string line = SkimmerSpotServer.Format("YO9VA-#", new SkimmerSpot("W1AW", 14_083_270, 25.4, true, T0));
        Assert.Equal("DX de YO9VA-#:   14083.3  W1AW" + new string(' ', 9) + "RTTY 25 dB 45 BPS CQ" + new string(' ', 11) + "1349Z", line);
        // coloanele obisnuite: frecventa terminata la 24, indicativul de la 26, ora de la 70
        Assert.Equal(24, line.IndexOf("14083.3", StringComparison.Ordinal) + "14083.3".Length);
        Assert.Equal(26, line.IndexOf("W1AW", StringComparison.Ordinal));
        Assert.Equal(70, line.IndexOf("1349Z", StringComparison.Ordinal));
        Assert.DoesNotContain(" CQ", SkimmerSpotServer.Format("YO9VA-#", new SkimmerSpot("W1AW", 14_083_270, 25, false, T0))[26..]);
    }

    private static string ReadUntil(System.Net.Sockets.NetworkStream s, string text, int ms = 5000)
    {
        var sb = new System.Text.StringBuilder();
        var buf = new byte[4096];
        s.ReadTimeout = ms;
        while (!sb.ToString().Contains(text)) sb.Append(System.Text.Encoding.ASCII.GetString(buf, 0, s.Read(buf)));
        return sb.ToString();
    }

    [Fact]
    public void ClientulPrimesteSpoturile()
    {
        using var server = new SkimmerSpotServer("YO9VA-#", 0);
        server.Start();
        using var c = new System.Net.Sockets.TcpClient("127.0.0.1", server.Port);
        var s = c.GetStream();
        ReadUntil(s, "call:");
        s.Write("K1ABC\r\n"u8);
        ReadUntil(s, "K1ABC de YO9VA-# >");
        server.Send(new SkimmerSpot("DL1XYZ", 14_085_000, 21, true, new DateTime(2026, 12, 23, 12, 34, 0, DateTimeKind.Utc)));
        Assert.Contains("DL1XYZ", ReadUntil(s, "1234Z"));
        s.Write("BYE\r\n"u8);
        Assert.Contains("73!", ReadUntil(s, "73!"));
    }

    /// <summary>Un client care nu mai citeste (N1MM blocat) nu blocheaza cine trimite spoturile (firul ferestrei).</summary>
    [Fact]
    public void ClientulCareNuCitesteNuBlocheazaTrimiterea()
    {
        using var server = new SkimmerSpotServer("YO9VA-#", 0);
        server.Start();
        using var c = new System.Net.Sockets.TcpClient { ReceiveBufferSize = 4096 };
        c.Connect("127.0.0.1", server.Port);
        c.GetStream().Write("K1ABC\r\n"u8);
        // logarea trece prin firele comune; pe CI, cu testele in paralel, poate dura cateva secunde
        var until = DateTime.UtcNow.AddSeconds(30);
        while (server.ClientCount == 0 && DateTime.UtcNow < until) Thread.Sleep(10);
        Assert.Equal(1, server.ClientCount);
        var spot = new SkimmerSpot("DL1XYZ", 14_085_000, 21, true, DateTime.UtcNow);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 200_000; i++) server.Send(spot);
        // inainte, Send se bloca de tot dupa cateva zeci de mii de spoturi; acum doar pune in coada
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), sw.Elapsed.ToString());
        Assert.Equal(0, server.ClientCount);   // deconectat cand coada s-a umplut
    }

    [Fact]
    public void AcelasiIndicativDoarOdataLaZeceMinute()
    {
        var t = new SpotThrottle();
        Assert.True(t.ShouldSpot(new("W1AW", 14_083_270, 20, true, T0)));
        Assert.False(t.ShouldSpot(new("W1AW", 14_083_300, 20, true, T0.AddMinutes(3))));
        // mutat pe alta frecventa: spot nou
        Assert.True(t.ShouldSpot(new("W1AW", 14_085_000, 20, true, T0.AddMinutes(4))));
        Assert.False(t.ShouldSpot(new("W1AW", 14_085_000, 20, true, T0.AddMinutes(13))));
        Assert.True(t.ShouldSpot(new("W1AW", 14_085_000, 20, true, T0.AddMinutes(14.5))));
        Assert.True(t.ShouldSpot(new("K1TTT", 14_085_000, 20, true, T0.AddMinutes(14.5))));
    }

    private static async Task<string> ReadUntil(NetworkStream s, string text, StringBuilder acc)
    {
        var buf = new byte[1024];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!acc.ToString().Contains(text, StringComparison.Ordinal))
        {
            int n = await s.ReadAsync(buf, cts.Token);
            if (n == 0) break;
            acc.Append(Encoding.ASCII.GetString(buf, 0, n));
        }
        return acc.ToString();
    }

    [Fact]
    public async Task LoggerulPrimesteSpoturile()
    {
        using var server = new SkimmerSpotServer("YO9VA-#", port: 0);
        server.Start();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", server.Port);
        var s = tcp.GetStream();
        var text = new StringBuilder();
        await ReadUntil(s, "call:", text);
        await s.WriteAsync(Encoding.ASCII.GetBytes("yo3abc\r\n"));
        Assert.Contains("Hello YO3ABC", await ReadUntil(s, "YO3ABC de YO9VA-# >", text));
        for (int i = 0; i < 100 && server.ClientCount == 0; i++) await Task.Delay(20);
        Assert.Equal(1, server.ClientCount);
        server.Send(new SkimmerSpot("W1AW", 14_083_270, 25, true, T0));
        Assert.Contains("DX de YO9VA-#:   14083.3  W1AW", await ReadUntil(s, "1349Z", text));
        await s.WriteAsync(Encoding.ASCII.GetBytes("bye\r\n"));
        await ReadUntil(s, "73!", text);
        for (int i = 0; i < 100 && server.ClientCount > 0; i++) await Task.Delay(20);
        Assert.Equal(0, server.ClientCount);
        Assert.Equal(1, server.SpotCount);
    }

    [Fact]
    public async Task FaraIndicativNuPrimesteSpoturi()
    {
        using var server = new SkimmerSpotServer("YO9VA-#", port: 0);
        server.Start();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", server.Port);
        var s = tcp.GetStream();
        var text = new StringBuilder();
        await ReadUntil(s, "call:", text);
        server.Send(new SkimmerSpot("W1AW", 14_083_270, 25, true, T0));
        await s.WriteAsync(Encoding.ASCII.GetBytes("k1abc\r\n"));
        string got = await ReadUntil(s, "K1ABC de YO9VA-# >", text);
        Assert.DoesNotContain("W1AW", got);
    }
}

/// <summary>Segmentele RTTY in care cauta skimmer-ul.</summary>
public class RttyBandPlanTests
{
    [Theory]
    [InlineData(14_083_270, true)]
    [InlineData(14_074_000, false)]   // FT8
    [InlineData(14_100_000, false)]   // balize
    [InlineData(3_575_000, true)]     // concurs
    [InlineData(7_050_000, true)]
    [InlineData(7_070_000, false)]
    [InlineData(7_090_000, true)]
    [InlineData(21_140_000, true)]
    [InlineData(21_150_000, false)]
    [InlineData(28_150_000, true)]
    [InlineData(10_145_000, true)]
    [InlineData(1_835_000, false)]    // fereastra DX CW
    public void Segmente(long mark, bool rtty) => Assert.Equal(rtty, RttyBandPlan.Contains(mark));

    [Fact]
    public void SkimmerulCautaDoarInSegmente()
    {
        // doua statii RTTY: una pe 14.071 (in afara segmentului), una pe 14.083
        var iq = SkimmerTests.Generate(6, new[] { new SkimmerTests.Station(-9_085, "CQ CQ TEST DE YO9VA YO9VA TEST CQ CQ TEST DE YO9VA YO9VA", 0.05),
                                                   new SkimmerTests.Station(3_185, "CQ CQ TEST DE YO9VA YO9VA TEST CQ CQ TEST DE YO9VA YO9VA", 0.05) }, 0.01, 4);
        var sk = new RttySkimmer(SkimmerTests.Rate, null) { Allowed = RttyBandPlan.Contains };
        sk.SetCenter(SkimmerTests.Center);
        SkimmerTests.Run(sk, iq);
        var st = Assert.Single(sk.Stations);
        Assert.InRange(st.MarkHz, 14_083_270 - 10, 14_083_270 + 10);
        Assert.Contains(RttyBandPlan.Within(14_056_000, 14_104_000), s => s.Band == "20m");
    }
}
