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

    /// <summary>
    /// Ferestrele DeepRTTY ale tuturor statiilor cad in acelasi bloc, oricand a aparut statia: un bloc asteapta cea mai
    /// lenta inferenta din el, deci inferentele imprastiate pe blocuri mergeau practic pe un singur nucleu (CPU 1% pe
    /// 8 nuclee si totusi "procesorul nu tine pasul"). Un model fals noteaza blocul in care a fost chemat.
    /// </summary>
    [Fact]
    public void InferenteleTuturorStatiilorCadInAcelasiBloc()
    {
        var (iq, rate) = ReadWav(Path.Combine(AppContext.BaseDirectory, "samples", "skimmer-dense50-6400hz-iq.wav"));
        int current = 0;
        var calls = new List<int>();
        var sk = new RttySkimmer(rate, (input, dims) => { lock (calls) calls.Add(current); return null; });
        sk.SetCenter(14_080_000);
        var added = new List<int>();
        sk.StationAdded += _ => added.Add(current);
        int block = rate / 50;
        var buf = new float[2 * block];
        for (int p = 0; p + block <= iq.Length / 2; p += block, current++)
        {
            Array.Copy(iq, 2 * p, buf, 0, 2 * block);
            sk.Process(buf, block);
        }
        const int from = 10 * 50;   // dupa primele 10 s (blocuri de 20 ms)
        var late = calls.Where(b => b >= from).ToList();
        int blocks = late.Distinct().Count();
        int hops = (current - from) * 64 / sk.DeepHop + 1;   // 64 de esantioane DeepRTTY pe bloc
        int adds = added.Count(b => b >= from - 50);
        Assert.True(late.Count >= 60, $"doar {late.Count} inferente");
        Assert.True(blocks <= hops + adds, $"{late.Count} inferente in {blocks} blocuri ({hops} pasi, {adds} statii noi)");
    }

    /// <summary>
    /// O statie care tace nu dispare din lista: trece in pauza (decodorul eliberat, textul pastrat) si, cand emite din
    /// nou pe aceeasi frecventa, continua pe acelasi rand. 20 s de banda plina, 15 s de liniste, apoi aceleasi 10 s.
    /// </summary>
    [Fact]
    public void StatiaCareTaceRamaneInPauzaSiRevine()
    {
        var (iq, rate) = ReadWav(Path.Combine(AppContext.BaseDirectory, "samples", "skimmer-dense50-6400hz-iq.wav"));
        var model = RttyDecoder.Core.DeepRtty.DeepRttyModel.LoadEmbedded();
        using var sk = new RttySkimmer(rate, model.RunConcurrent) { IdleAfterSeconds = 3 };
        sk.SetCenter(14_080_000);
        var removed = new HashSet<int>();
        sk.StationRemoved += st => removed.Add(st.Id);
        int block = rate / 50;
        var buf = new float[2 * block];
        var rnd = new Random(7);
        void Play(int pairs, bool silence)
        {
            for (int p = 0; p + block <= pairs; p += block)
            {
                if (silence) for (int i = 0; i < buf.Length; i++) buf[i] = (float)(rnd.NextDouble() - 0.5) * 0.03f;   // zgomotul benzii, fara statii
                else Array.Copy(iq, 2 * p, buf, 0, 2 * block);
                sk.Process(buf, block);
            }
        }
        Play(iq.Length / 2, false);
        var before = sk.Stations.Where(s => s.Verified && s.CharCount > 0).ToDictionary(s => s.Id, s => s.CharCount);
        Assert.True(before.Count >= 30, $"doar {before.Count} statii cu text");

        Play(15 * rate, true);   // media spectrului (~1,5 s) coboara cele ~25 dB in ~8 s, apoi 3 s nevazute
        var idle = sk.Stations.Where(s => s.Idle).ToList();
        Assert.True(idle.Count >= before.Count - 3, $"{idle.Count} in pauza din {before.Count}; scoase {before.Keys.Count(removed.Contains)}, active {string.Join(" ", sk.Stations.Where(s => !s.Idle).Select(s => $"{s.OffsetHz:0}/{s.CharCount}"))}");
        Assert.All(idle, s => { Assert.False(s.Decoding); Assert.NotEmpty(s.Text); });
        Assert.Equal(idle.Count, sk.IdleCount);
        Assert.DoesNotContain(idle, s => removed.Contains(s.Id));

        Play(10 * rate, false);
        var back = idle.Where(s => !s.Idle && sk.Stations.Contains(s) && s.CharCount > before.GetValueOrDefault(s.Id)).ToList();
        Assert.True(back.Count >= idle.Count * 2 / 3, $"doar {back.Count} din {idle.Count} au revenit pe acelasi rand");
    }

    /// <summary>
    /// 50 de statii cu ferestre de emisie si QRN (20 s din al treilea fisier de proba), 7 dintre ele cu shift inversat
    /// (Mark sub Space). Cu DeepRTTY: cele inversate care emit destul in primele 20 s se decodeaza (polaritatea gasita
    /// singura), iar nicio statie normala nu e inversata.
    /// </summary>
    [Fact]
    public void ShiftulInversatSeGasesteSingur()
    {
        var (iq, rate) = ReadWav(Path.Combine(AppContext.BaseDirectory, "samples", "skimmer-qrn50-inverted-6400hz-iq.wav"));
        var model = RttyDecoder.Core.DeepRtty.DeepRttyModel.LoadEmbedded();
        using var sk = new RttySkimmer(rate, model.RunConcurrent);
        sk.SetCenter(14_080_000);
        var all = new List<SkimmerStation>();
        sk.StationAdded += all.Add;
        int block = rate / 50;
        var buf = new float[2 * block];
        for (int p = 0; p + block <= iq.Length / 2; p += block)
        {
            Array.Copy(iq, 2 * p, buf, 0, 2 * block);
            sk.Process(buf, block);
        }
        double[] inverted = [-2396.19, -2073.05, -1608.81, -925.22, -393.75, -31.66, 2324.81];
        foreach (var (center, call) in new[] { (-2396.19, "VE3DX"), (-393.75, "YO3DX") })
        {
            var st = all.FirstOrDefault(s => Math.Abs(s.OffsetHz - center) <= 30);
            Assert.True(st != null, $"{call} negasita");
            Assert.True(st!.Inverted, $"{call} neinversata: {st.Text}");
            Assert.Contains($"DE {call} {call}", st.Text);
        }
        var wrong = all.Where(s => s.Inverted && !inverted.Any(c => Math.Abs(s.OffsetHz - c) <= 30)).ToList();
        Assert.True(wrong.Count == 0, "inversate gresit: " + string.Join(", ", wrong.Select(s => s.OffsetHz.ToString("0"))));
    }

    [Theory]
    [InlineData("JA1RTTY", "JA1RTTH", true)]
    [InlineData("HA5K", "HA5KK", true)]
    [InlineData("YO3DX", "YO8DX", false)]   // alta cifra: alta statie
    [InlineData("HA5K", "HA5UHA", false)]
    [InlineData("OM3M", "OM3M", true)]
    public void IndicativCuOLiteraGresita(string a, string b, bool same) => Assert.Equal(same, RttySkimmer.OneEdit(a, b));

    [Fact]
    public void TextulDeConcursSeRecunoaste()
    {
        Assert.True(RttySkimmer.TextQuality("CQ TEST DE YO3DX YO3DX CQ") > 0.9);
        Assert.True(RttySkimmer.TextQuality("RVGCCCWRCCCHRVCCCGCCCW RCCCHRV GCCWRVGCCCQ") < 0.1);
        Assert.Equal("YO3DX", RttySkimmer.MainCall("CQ TEST DE YO3DX YO3DX CQ UR5W"));
        Assert.Null(RttySkimmer.MainCall("UR5W TU 599 DE I2K K"));
    }
}
