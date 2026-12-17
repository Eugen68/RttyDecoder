namespace HamSdr.Tests;

public class IqRecorderTests
{
    private static string TempDir()
    {
        string d = Path.Combine(Path.GetTempPath(), "iqrec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void InregistrareaSeCitesteInapoiCuCentrulSiEsantioanele()
    {
        string dir = TempDir();
        string path = Path.Combine(dir, IqRecorder.FileName(new DateTime(2026, 12, 14, 10, 15, 0, DateTimeKind.Utc), 14_080_000, 48000));
        Assert.EndsWith("IQ_20261214_101500Z_14080000Hz_48k.wav", path);
        var block = new float[2 * 960];
        using (var rec = new IqRecorder(path, 48000, 14_080_000))
        {
            for (int b = 0; b < 150; b++)   // 3 s
            {
                for (int i = 0; i < 960; i++)
                {
                    double t = (b * 960 + i) / 48000.0;
                    block[2 * i] = (float)(0.5 * Math.Cos(2 * Math.PI * 1000 * t));
                    block[2 * i + 1] = (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * t));
                }
                rec.Write(block, 960);
            }
        }
        using var r = WavIqReader.Open(path);
        Assert.Equal(48000, r.SampleRate);
        Assert.Equal(150 * 960, r.Pairs);
        Assert.Equal(14_080_000, r.CenterHz);
        var back = new float[2 * 960];
        for (int b = 0; b < 150; b++)
        {
            Assert.Equal(960, r.Read(back, 960));
            if (b != 149) continue;
            for (int i = 0; i < 960; i++)
            {
                double t = (b * 960 + i) / 48000.0;
                Assert.Equal(0.5 * Math.Cos(2 * Math.PI * 1000 * t), back[2 * i], 3);
                Assert.Equal(0.5 * Math.Sin(2 * Math.PI * 1000 * t), back[2 * i + 1], 3);
            }
        }
        r.Dispose();
        Assert.Equal(14_080_000, WavIqReader.CenterOf(path));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void FisierulIntreruptBruscRamaneCitibil()
    {
        // antetul se rescrie la 2 s: o pana de curent pierde cel mult ultimele secunde, nu tot fisierul
        string dir = TempDir();
        string path = Path.Combine(dir, "IQ_test.wav");
        var rec = new IqRecorder(path, 6400, 7_040_000);
        var block = new float[2 * 128];
        for (int b = 0; b < 250; b++) rec.Write(block, 128);   // 5 s
        SpinWait.SpinUntil(() => rec.Pairs == 250 * 128, 5000);
        Thread.Sleep(200);
        byte[] copy;
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            copy = new byte[f.Length];
            f.ReadExactly(copy);
        }
        rec.Dispose();
        string snapshot = Path.Combine(dir, "snapshot.wav");
        File.WriteAllBytes(snapshot, copy);
        using var r = WavIqReader.Open(snapshot);
        Assert.Equal(7_040_000, r.CenterHz);
        Assert.True(r.Pairs >= 4 * 6400, $"doar {r.Pairs} perechi in antet");
        r.Dispose();
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData("IQ_20261214_101500Z_14080000Hz_96k.wav", 14_080_000L)]
    [InlineData("HDSDR_20261214_101500Z_14080kHz_RF.wav", 14_080_000L)]
    [InlineData("HDSDR_20261214_101500Z_7025kHz_RF.wav", 7_025_000L)]
    [InlineData("HDSDR_20261214_101500Z_3580kHz_RF.wav", 3_580_000L)]
    [InlineData("HDSDR_20261214_101500Z_1838kHz_RF.wav", 1_838_000L)]
    [InlineData("IQ_20261214_101500Z_7025000Hz_96k.wav", 7_025_000L)]
    [InlineData("ton_440Hz.wav", null)]
    [InlineData("fisier.wav", null)]
    public void CentrulDinNumeCandNuAreAuxi(string name, long? hz)
    {
        string dir = TempDir();
        string path = Path.Combine(dir, name);
        WavIqReader.Write(path, new float[2 * 64], 64, 6400);
        Assert.Equal(hz, WavIqReader.CenterOf(path));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void SemnalPesteScalaSeTaieNuSeIntoarce()
    {
        string dir = TempDir();
        string path = Path.Combine(dir, "IQ_clip.wav");
        using (var rec = new IqRecorder(path, 6400, 14_000_000)) rec.Write([1.5f, -1.5f, 0.99f, -1f], 2);
        using var r = WavIqReader.Open(path);
        var back = new float[4];
        Assert.Equal(2, r.Read(back, 2));
        Assert.True(back[0] > 0.99f && back[1] <= -1f && back[2] > 0.98f && back[3] <= -1f, string.Join(" ", back));
        r.Dispose();
        Directory.Delete(dir, true);
    }
}
