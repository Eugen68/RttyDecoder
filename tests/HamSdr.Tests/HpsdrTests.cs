using System.Net;

namespace HamSdr.Tests;

public class HpsdrTests
{
    [Theory]
    [InlineData(48000, 0)]
    [InlineData(96000, 1)]
    [InlineData(192000, 2)]
    [InlineData(384000, 3)]
    [InlineData(1_000_000, 3)]
    public void RataDeEsantionare(int rate, int code)
    {
        Assert.Equal(code, HpsdrIqSource.RateCode(rate));
        Assert.Equal(48000 << code, new HpsdrIqSource(rate, 14_080_000, "127.0.0.1").SampleRate);
    }

    [Fact]
    public void CentrulDatLaCreareSeVedeInainteDePornire()
    {
        var s = new HpsdrIqSource(96000, 7_040_000, "127.0.0.1");
        Assert.Equal(7_040_000, s.CenterHz);
        s.Tune(7_050_000);
        Assert.Equal(7_050_000, s.CenterHz);
    }

    [Fact]
    public void PachetulEp2CuFrecventaSiNiciodataMox()
    {
        // si daca cineva ar da un cuvant cu bitul MOX aprins, in pachet ramane stins
        var p = HpsdrIqSource.Ep2Packet(0x01020304, HpsdrIqSource.ConfigWord(2), [0x05, 0, 0, 0, 0]);
        Assert.Equal(1032, p.Length);
        Assert.Equal(new byte[] { 0xEF, 0xFE, 0x01, 0x02, 1, 2, 3, 4 }, p[..8]);
        Assert.Equal(new byte[] { 0x7F, 0x7F, 0x7F, 0x00, 0x02, 0x00, 0x00, 0x04 }, p[8..16]);
        Assert.Equal(0x04, p[520 + 3]);   // 0x05 fara MOX
        Assert.Equal(new byte[] { 0x04, 0x00, 0xD6, 0x14, 0xB0 }, HpsdrIqSource.Rx1FreqWord(14_030_000));   // 0x00D614B0
    }

    [Fact]
    public void RaspunsulTrxDuo()
    {
        // raspunsul adevarat al TRX-duo (fventuri v0.7.0, "SDR receiver compatible with HPSDR")
        byte[] r = Convert.FromHexString("effe02002632f01b5a1901525f504954415941080000000000000000000000000000000000000000" + new string('0', 40));
        var d = HpsdrIqSource.ParseDiscovery(r, IPAddress.Parse("192.168.1.100"))!;
        Assert.Equal("00:26:32:F0:1B:5A", d.Mac);
        Assert.Equal(25, d.CodeVersion);
        Assert.Equal(1, d.BoardId);
        Assert.False(d.Busy);
        Assert.Equal("TRX-duo / Red Pitaya 192.168.1.100", d.Name);
        Assert.Null(HpsdrIqSource.ParseDiscovery(new byte[] { 0xEF, 0xFE, 0x01, 0, 0, 0, 0, 0, 0, 0, 0 }, IPAddress.Loopback));
    }

    [Fact]
    public void PachetulEp6CuQInversatSiSaturatie()
    {
        var p = new byte[1032];
        p[0] = 0xEF; p[1] = 0xFE; p[2] = 0x01; p[3] = 0x06; p[7] = 9;
        for (int f = 0; f < 2; f++)
        {
            int o = 8 + 512 * f;
            p[o] = p[o + 1] = p[o + 2] = 0x7F;
            p[o + 3] = 0x00; p[o + 4] = (byte)(f == 1 ? 0x01 : 0x00);   // saturat in al doilea bloc
            for (int s = 0; s < 63; s++)
            {
                int b = o + 8 + 8 * s;
                // I = +0,5 (0x400000), Q = -0,25 (0xE00000)
                p[b] = 0x40;
                p[b + 3] = 0xE0;
            }
        }
        var dest = new float[2 * 126];
        int n = HpsdrIqSource.ParseEp6(p, dest, out uint seq, out bool ovl);
        Assert.Equal(126, n);
        Assert.Equal(9u, seq);
        Assert.True(ovl);
        Assert.Equal(0.5f, dest[0], 5);
        Assert.Equal(0.25f, dest[1], 5);      // Q inversat: spectrul nu iese in oglinda
        Assert.Equal(0.5f, dest[250], 5);
        Assert.Equal(0, HpsdrIqSource.ParseEp6(new byte[64], dest, out _, out _));
    }

    [Fact]
    public void Protocolul2CautareaTrxDuo()
    {
        // raspunsul adevarat al TRX-duo cu "SDR receiver compatible with HPSDR Protocol 2"
        var r = new byte[60];
        Convert.FromHexString("0000000002002632f01b5a03270100000000000008010000").CopyTo(r, 0);
        var d = HpsdrIqSource.ParseDiscovery2(r, IPAddress.Parse("192.168.1.100"));
        Assert.NotNull(d);
        Assert.Equal(2, d!.Protocol);
        Assert.Equal("00:26:32:F0:1B:5A", d.Mac);
        Assert.Equal("TRX-duo / Red Pitaya", d.Kind);
        Assert.Equal("TRX-duo / Red Pitaya 192.168.1.100 (P2)", d.Name);
        Assert.False(d.Busy);
        Assert.Null(HpsdrIqSource.ParseDiscovery(r, IPAddress.Loopback));
        Assert.Equal(0x02, HpsdrIqSource.DiscoveryPacket2()[4]);
    }

    [Fact]
    public void Protocolul2ComenziFaraPtt()
    {
        var hp = HpsdrIqSource.HighPriority2(true, 14_030_000);
        Assert.Equal(1444, hp.Length);
        Assert.Equal(0x01, hp[4]);   // pornire, PTT stins
        uint pw = (uint)(hp[9] << 24 | hp[10] << 16 | hp[11] << 8 | hp[12]);
        Assert.InRange(pw * HpsdrIqSource.P2Clock / 4294967296.0, 14_029_999.9, 14_030_000.1);
        Assert.Equal(0x00, HpsdrIqSource.HighPriority2(false, 14_030_000)[4]);
        var ddc = HpsdrIqSource.Ddc2(192000);
        Assert.Equal(0x01, ddc[7]);
        Assert.Equal(192, ddc[18] << 8 | ddc[19]);
        Assert.Equal(24, ddc[22]);
    }

    [Fact]
    public void Protocolul2IqCuQInversat()
    {
        var p = new byte[16 + 6 * 238];
        p[3] = 7; p[13] = 24; p[15] = 238;
        p[16] = 0x40; p[19] = 0x20;   // primul esantion: I = 0,5, Q = 0,25
        var dest = new float[2 * 238];
        int n = HpsdrIqSource.ParseIq2(p, dest, out uint seq);
        Assert.Equal(238, n);
        Assert.Equal(7u, seq);
        Assert.Equal(0.5f, dest[0], 5);
        Assert.Equal(-0.25f, dest[1], 5);
    }

    /// <summary>
    /// Un TRX-duo simulat pe 127.0.0.1 (protocolul 1): raspunde la cautare, primeste setarile si porneste IQ-ul. Sursa
    /// il gaseste, ii da frecventa din setari si livreaza esantioanele; la oprire placa primeste "stop".
    /// </summary>
    [Fact]
    public async Task SursaVorbesteCuUnTrxDuoSimulat()
    {
        using var dev = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, HpsdrIqSource.Port));
        long tunedHz = 0;
        bool started = false, stopped = false;
        var cts = new CancellationTokenSource();
        var fake = Task.Run(() =>
        {
            byte[] disc = Convert.FromHexString("effe02002632f01b5a1901525f504954415941080000000000000000000000000000000000000000" + new string('0', 40));
            uint seq = 0;
            while (!cts.IsCancellationRequested)
            {
                IPEndPoint? from = null;
                byte[] p;
                try { p = dev.Receive(ref from); } catch { break; }
                if (p.Length == 63 && p[2] == 0x02) dev.Send(disc, disc.Length, from);
                else if (p.Length == 64 && p[2] == 0x04) { if (p[3] == 1) started = true; else stopped = true; }
                else if (p.Length == 1032 && p[3] == 0x02)
                {
                    for (int f = 0; f < 2; f++)
                    {
                        int o = 8 + 512 * f;
                        if (p[o + 3] == 0x04) Interlocked.Exchange(ref tunedHz, (long)((uint)(p[o + 4] << 24 | p[o + 5] << 16 | p[o + 6] << 8 | p[o + 7])));
                    }
                    if (!started) continue;
                    var iq = new byte[1032];
                    iq[0] = 0xEF; iq[1] = 0xFE; iq[2] = 0x01; iq[3] = 0x06;
                    iq[4] = (byte)(seq >> 24); iq[5] = (byte)(seq >> 16); iq[6] = (byte)(seq >> 8); iq[7] = (byte)seq;
                    seq++;
                    for (int f = 0; f < 2; f++) { int o = 8 + 512 * f; iq[o] = iq[o + 1] = iq[o + 2] = 0x7F; iq[o + 8] = 0x20; }
                    dev.Send(iq, iq.Length, from);
                }
            }
        });
        int pairs = 0, rate = 0;
        using (var src = new HpsdrIqSource(96000, 14_080_000, "127.0.0.1"))
        {
            src.Iq += (_, n, r) => { Interlocked.Add(ref pairs, n); rate = r; };
            src.Start();
            Assert.Equal("TRX-duo / Red Pitaya 127.0.0.1", src.Name);
            Assert.Equal(1, src.Protocol);
            var until = DateTime.UtcNow.AddSeconds(5);
            while (Volatile.Read(ref pairs) < 126 * 4 && DateTime.UtcNow < until) Thread.Sleep(20);
            Assert.True(pairs >= 126 * 4, $"perechi primite: {pairs}");
            Assert.Equal(96000, rate);
            Assert.Equal(14_080_000, Interlocked.Read(ref tunedHz));
            src.Tune(14_090_000);
            until = DateTime.UtcNow.AddSeconds(2);
            while (Interlocked.Read(ref tunedHz) != 14_090_000 && DateTime.UtcNow < until) Thread.Sleep(20);
            Assert.Equal(14_090_000, Interlocked.Read(ref tunedHz));
            Assert.True(started);
        }
        Thread.Sleep(200);
        Assert.True(stopped);
        cts.Cancel();
        dev.Close();
        await fake.WaitAsync(TimeSpan.FromSeconds(2));
    }
}
