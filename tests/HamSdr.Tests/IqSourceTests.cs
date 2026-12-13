namespace HamSdr.Tests;

public class IqSourceTests
{
    [Theory]
    // VFO in banda, departe de centru: centrul ramane (lista skimmer-ului nu se pierde)
    [InlineData(14_100_000, 14_080_000, 96_000, 14_100_000)]
    // VFO aproape de centru (sub 3 kHz): se reacordeaza, VFO-ul la un sfert de banda sub centru
    [InlineData(14_100_000, 14_098_500, 96_000, 14_122_000)]
    // VFO iesit din 80 % din banda: se reacordeaza
    [InlineData(14_100_000, 14_050_000, 96_000, 14_074_000)]
    // fara centru inca
    [InlineData(0, 7_040_000, 192_000, 7_088_000)]
    public void CentrulUrmaresteVfoul(long current, long vfo, int rate, long expected)
    {
        Assert.Equal(expected, SdrFollow.FollowCenter(current, vfo, rate));
    }

    [Fact]
    public void FaraVfoCentrulRamane()
    {
        Assert.Equal(14_100_000, SdrFollow.FollowCenter(14_100_000, 0, 96_000));
    }

    [Fact]
    public void WavIqSeCitesteInapoi()
    {
        string path = Path.Combine(Path.GetTempPath(), "hamsdr-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            int pairs = 4800;
            var iq = new float[2 * pairs];
            for (int i = 0; i < pairs; i++) { iq[2 * i] = MathF.Cos(i * 0.1f) * 0.5f; iq[2 * i + 1] = MathF.Sin(i * 0.1f) * 0.5f; }
            WavIqReader.Write(path, iq, pairs, 96_000);
            using (var r = WavIqReader.Open(path))
            {
                Assert.Equal(96_000, r.SampleRate);
                Assert.Equal(pairs, r.Pairs);
                var back = new float[2 * pairs];
                Assert.Equal(pairs, r.Read(back, pairs + 10));
                Assert.Equal(iq, back);
            }

            // sursa, cat de repede poate: toate perechile, in blocuri de 20 ms
            using var src = new WavIqSource(path, 14_080_000, realTime: false);
            int got = 0;
            var done = new ManualResetEventSlim();
            src.Iq += (_, n, rate) => { Assert.Equal(96_000, rate); got += n; };
            src.Finished += done.Set;
            src.Start();
            Assert.True(done.Wait(5000));
            Assert.Equal(pairs, got);
            Assert.Equal(14_080_000, src.CenterHz);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DecimatorulPastreazaTonulDinBandaSiTaieAliasul()
    {
        // ton la +10 kHz si ton la +40 kHz, la 96 kHz: dupa /2 (48 kHz) primul ramane, al doilea (peste 24 kHz) dispare
        int n = 9600;
        double Level(double hz)
        {
            var d = new HalfbandDecimator();
            var iq = new float[2 * n];
            for (int i = 0; i < n; i++) { double p = 2 * Math.PI * hz * i / 96_000; iq[2 * i] = (float)Math.Cos(p); iq[2 * i + 1] = (float)Math.Sin(p); }
            int m = d.Process(iq, n);
            double s = 0;
            for (int i = m / 2; i < m; i++) s += iq[2 * i] * iq[2 * i] + iq[2 * i + 1] * iq[2 * i + 1];
            return s / (m - m / 2);
        }
        Assert.InRange(Level(10_000), 0.95, 1.05);
        Assert.True(Level(40_000) < 1e-3, Level(40_000).ToString());
    }
}
