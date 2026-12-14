using RttyDecoder.Core.Baudot;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Core.Tests;

/// <summary>Verificarea ca o pereche de tonuri chiar e RTTY (nu FT8, CW, purtatoare), pe canalul unei statii.</summary>
public class RttyVerifierTests
{
    private const int Fs = ChannelMixer.OutRate;

    private static float[] Noise(int n, double sigma, int seed)
    {
        var r = new JavaRandom(seed);
        var x = new float[n];
        for (int i = 0; i < n; i++) x[i] = (float)(sigma * r.NextGaussian());
        return x;
    }

    /// <summary>RTTY 45,45 Bd pe 715 / 885 Hz (faza continua), textul repetat.</summary>
    internal static float[] Rtty(double seconds, string text, double amp, double sigma, int seed = 1)
    {
        var bits = new List<bool>();
        var codec = new BaudotCodec();
        int need = (int)(seconds * 45.45 * 2) + 20;
        while (bits.Count < need)
            foreach (char ch in text)
                foreach (int c in codec.Encode(ch))
                {
                    bits.Add(false); bits.Add(false);
                    for (int b = 0; b < 5; b++) { bool m = ((c >> b) & 1) == 1; bits.Add(m); bits.Add(m); }
                    bits.Add(true); bits.Add(true); bits.Add(true);
                }
        int n = (int)(seconds * Fs);
        var x = Noise(n, sigma, seed);
        double ph = 0, half = Fs / 45.45 / 2;
        for (int i = 0; i < n; i++)
        {
            ph += 2 * Math.PI * (bits[(int)(i / half)] ? 715 : 885) / Fs;
            x[i] += (float)(amp * Math.Sin(ph));
        }
        return x;
    }

    /// <summary>FT8: 8 tonuri la 6,25 Hz, simboluri de 160 ms, incepand de la <paramref name="baseHz"/>.</summary>
    internal static void AddFt8(float[] x, double baseHz, double amp, int seed)
    {
        var r = new Random(seed);
        double ph = 0;
        int sym = (int)(0.16 * Fs), tone = 0;
        for (int i = 0; i < x.Length; i++)
        {
            if (i % sym == 0) tone = r.Next(8);
            ph += 2 * Math.PI * (baseHz + 6.25 * tone) / Fs;
            x[i] += (float)(amp * Math.Sin(ph));
        }
    }

    /// <summary>CW 22 WPM (punct 55 ms) cu elemente aleatoare.</summary>
    internal static void AddCw(float[] x, double hz, double amp, int seed)
    {
        var r = new Random(seed);
        int dit = (int)(0.055 * Fs), i = 0;
        while (i < x.Length)
        {
            int len = (r.Next(2) == 0 ? 1 : 3) * dit;
            for (int k = 0; k < len && i < x.Length; k++, i++) x[i] += (float)(amp * Math.Sin(2 * Math.PI * hz * i / Fs));
            i += (r.Next(4) == 0 ? 3 : 1) * dit;
        }
    }

    private static RttyVerifier Run(float[] x)
    {
        var v = new RttyVerifier();
        v.Push(x);
        return v;
    }

    [Theory]
    [InlineData("CQ TEST DE YO9VA YO9VA ", 0.1)]
    [InlineData("RYRYRYRYRYRY ", 0.1)]
    [InlineData("CQ TEST DE YO9VA YO9VA ", 0.012)]   // slab: ~5 dB peste zgomot intr-un bloc de 80 Hz
    public void RttyEsteRtty(string text, double amp)
    {
        var v = Run(Rtty(6, text, amp, 0.01));
        Assert.True(v.Verdict == RttyVerdict.Rtty, v.Last.ToString());
    }

    [Fact]
    public void Ft8PeUnTonNuEsteRtty()
    {
        var x = Noise(12 * Fs, 0.01, 2);
        AddFt8(x, 700, 0.1, 3);
        AddFt8(x, 885, 0.02, 4);   // altul mai slab pe celalalt "ton"
        Assert.Equal(RttyVerdict.NotRtty, Run(x).Verdict);
    }

    [Fact]
    public void DouaFt8LaFel_DeTariNuSuntRtty()
    {
        var x = Noise(12 * Fs, 0.01, 2);
        AddFt8(x, 700, 0.1, 3);
        AddFt8(x, 870, 0.1, 5);
        Assert.Equal(RttyVerdict.NotRtty, Run(x).Verdict);
    }

    [Fact]
    public void CwNuEsteRtty()
    {
        var x = Noise(12 * Fs, 0.01, 2);
        AddCw(x, 715, 0.1, 6);
        AddCw(x, 885, 0.08, 7);
        var v = Run(x);
        Assert.True(v.Verdict == RttyVerdict.NotRtty, v.Last.ToString());
    }

    [Fact]
    public void DouaPurtatoareNuSuntRtty()
    {
        var x = Noise(12 * Fs, 0.01, 2);
        for (int i = 0; i < x.Length; i++) x[i] += (float)(0.1 * Math.Sin(2 * Math.PI * 715 * i / Fs) + 0.03 * Math.Sin(2 * Math.PI * 885 * i / Fs));
        Assert.Equal(RttyVerdict.NotRtty, Run(x).Verdict);
    }

    [Fact]
    public void ZgomotulNuEsteRtty()
    {
        Assert.NotEqual(RttyVerdict.Rtty, Run(Noise(12 * Fs, 0.01, 9)).Verdict);
    }

    /// <summary>
    /// Banda aglomerata: vecinii (mai tari) cad pe frecventele zgomotului de sub si de peste pereche si il ridica;
    /// statia mai slaba dintre ei tot RTTY e (anvelopa ei e constanta), nu CW cu pauze.
    /// </summary>
    [Theory]
    [InlineData(0.6)]
    [InlineData(0.8)]
    public void VeciniiPeFrecventeleZgomotuluiNuFacPauze(double neighbour)
    {
        var x = Rtty(12, "CQ TEST DE K1RTTY K1RTTY ", 0.1, 0.002);
        for (int i = 0; i < x.Length; i++)
        {
            // vecinii manipulati si ei: tonul lor se aprinde si se stinge in ritmul bitilor
            bool a = (i / 70 % 3) != 0, b = (i / 70 % 2) == 0;
            x[i] += (float)(0.1 * neighbour * ((a ? Math.Sin(2 * Math.PI * 545 * i / Fs) : 0) + (b ? Math.Sin(2 * Math.PI * 1055 * i / Fs) : 0)));
        }
        Assert.Equal(RttyVerdict.Rtty, Run(x).Verdict);
    }
}
