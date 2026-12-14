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

    /// <summary>50 de statii in 6 kHz (IQ 6400 Hz, 20 s din al doilea fisier de proba): doua statii tari cu cate un ton
    /// de o parte si de alta a granitei unui bloc de zgomot faceau o pereche falsa care bloca patru statii reale.</summary>
    private static readonly double[] Centers50 =
    [
        -2991.44, -2858.72, -2761.22, -2660.88, -2536.49, -2406.47, -2324.81, -2200.69, -2110.22, -1997.57, -1875.79,
        -1788.65, -1670.54, -1589.46, -1466.35, -1374.60, -1171.37, -1063.83, -964.18, -845.39, -752.13, -607.59, -516.39,
        -373.86, -247.59, -116.28, -6.21, 93.65, 218.64, 355.32, 477.87, 607.63, 703.18, 817.34, 906.52, 1033.23, 1152.17,
        1276.97, 1402.61, 1531.83, 1635.54, 1765.30, 1883.83, 1980.94, 2262.06, 2401.00, 2525.30, 2614.12, 2833.48, 2928.00,
    ];

    private static (int Real, int Phantom, string Seen) Run(string file, double[] centers)
    {
        var (iq, rate) = ReadWav(Path.Combine(AppContext.BaseDirectory, "samples", file));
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
        return (centers.Count(c => found.Any(f => Math.Abs(f - c) <= 30)), found.Count(f => !centers.Any(c => Math.Abs(f - c) <= 30)), seen);
    }

    [Fact]
    public void DouazeciSiCinciDeStatiiInDoarTreiKiloherti()
    {
        var (real, phantom, seen) = Run("skimmer-dense25-6400hz-iq.wav", Centers);
        Assert.True(real >= 22, $"{real} din 25 gasite: {seen}");
        Assert.True(phantom == 0, $"{phantom} statii false: {seen}");
    }

    [Fact]
    public void CincizeciDeStatiiInSaseKiloherti()
    {
        // 4 statii au un ton in ultimii 5% de la marginile benzii (filtrul receptorului) si una un ton pe centru
        var (real, phantom, seen) = Run("skimmer-dense50-6400hz-iq.wav", Centers50);
        Assert.True(real >= 37, $"{real} din 50 gasite: {seen}");
        Assert.True(phantom == 0, $"{phantom} statii false: {seen}");
    }
}
