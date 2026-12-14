using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Core.Tests;

/// <summary>
/// Banda de concurs foarte plina: 25 de statii in 2,9 kHz (IQ 6400 Hz, 20 s din fisierul de proba al lui YO9VA),
/// mijloacele la 80-130 Hz, tonuri vecine la 25 Hz, QSB. Mark-ul unei statii cu Space-ul vecinei fac perechi false.
/// </summary>
public class SkimmerDenseBandTests
{
    /// <summary>Mijloacele perechilor (Hz fata de centru), din raportul generatorului.</summary>
    private static readonly double[] Centers =
    [
        -1391.50, -1288.21, -1162.79, -1019.48, -938.14, -822.92, -735.71, -609.42, -465.06, -329.33, -219.46, -129.34,
        -20.95, 75.23, 174.19, 282.56, 373.27, 570.96, 665.54, 862.26, 946.76, 1058.49, 1165.15, 1281.55, 1362.31,
    ];

    private static (float[] Iq, int Rate) ReadWav(string path)
    {
        var b = File.ReadAllBytes(path);
        int rate = BitConverter.ToInt32(b, 24);
        int pos = 12;
        while (System.Text.Encoding.ASCII.GetString(b, pos, 4) != "data") pos += 8 + BitConverter.ToInt32(b, pos + 4);
        int len = BitConverter.ToInt32(b, pos + 4) / 2;
        var iq = new float[len];
        for (int i = 0; i < len; i++) iq[i] = BitConverter.ToInt16(b, pos + 8 + 2 * i) / 32768f;
        return (iq, rate);
    }

    [Fact]
    public void DouazeciSiCinciDeStatiiInDoarTreiKiloherti()
    {
        var (iq, rate) = ReadWav(Path.Combine(AppContext.BaseDirectory, "samples", "skimmer-dense25-6400hz-iq.wav"));
        var sk = new RttySkimmer(rate, null);
        sk.SetCenter(14_080_000);
        int block = rate / 50;
        var buf = new float[2 * block];
        for (int p = 0; p + block <= iq.Length / 2; p += block)
        {
            Array.Copy(iq, 2 * p, buf, 0, 2 * block);
            sk.Process(buf, block);
        }
        var found = sk.Stations.Select(s => s.OffsetHz).ToList();
        string seen = string.Join(" ", found.OrderBy(x => x).Select(x => x.ToString("0")));
        int real = Centers.Count(c => found.Any(f => Math.Abs(f - c) <= 30));
        int phantom = found.Count(f => !Centers.Any(c => Math.Abs(f - c) <= 30));
        Assert.True(real >= 22, $"{real} din 25 gasite: {seen}");
        Assert.True(phantom == 0, $"{phantom} statii false: {seen}");
    }
}
