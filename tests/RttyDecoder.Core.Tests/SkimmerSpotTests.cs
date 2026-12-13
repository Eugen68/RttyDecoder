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
