using RttyDecoder.Core.Skimmer;
using Xunit;

namespace RttyDecoder.Core.Tests;

public class IqAudioOutTests
{
    private const long Center = 14_080_000;

    /// <summary>Un ton complex pe <paramref name="rfHz"/> (IQ primit pe <see cref="Center"/>).</summary>
    private static float[] Tone(int rate, double rfHz, double seconds, float amp = 0.01f, bool mirror = false)
    {
        int n = (int)(rate * seconds);
        var iq = new float[2 * n];
        double f = rfHz - Center;
        for (int k = 0; k < n; k++)
        {
            double ph = 2 * Math.PI * f * k / rate;
            float i = (float)(amp * Math.Cos(ph)), q = (float)(amp * Math.Sin(ph));
            if (mirror) (i, q) = (q, i);
            iq[2 * k] = i; iq[2 * k + 1] = q;
        }
        return iq;
    }

    private static float[] Run(IqAudioOut o, float[] iq, bool mirror = false)
    {
        var all = new List<float>();
        int block = o.IqRate / 50;
        var buf = new float[block / 1 + 16];
        for (int p = 0; p < iq.Length / 2; p += block)
        {
            int pairs = Math.Min(block, iq.Length / 2 - p);
            int c = o.Process(iq.AsSpan(2 * p), pairs, Center, mirror, buf);
            all.AddRange(buf.AsSpan(0, c).ToArray());
        }
        return all.ToArray();
    }

    /// <summary>Puterea pe o frecventa (Goertzel), pe a doua jumatate (dupa AGC si filtru).</summary>
    private static double Power(float[] x, int rate, double hz)
    {
        int start = x.Length / 2;
        double w = 2 * Math.PI * hz / rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (int i = start; i < x.Length; i++) { double s = x[i] + c * s1 - s2; s2 = s1; s1 = s; }
        return (s1 * s1 + s2 * s2 - c * s1 * s2) / Math.Pow(x.Length - start, 2);
    }

    private static double Db(double a, double b) => 10 * Math.Log10(a / Math.Max(b, 1e-30));

    [Theory]
    [InlineData(96000)]
    [InlineData(192000)]
    [InlineData(6400)]
    public void RttyLMarkulCadePe2125(int rate)
    {
        // RTTY-L, afisajul pe 14083.000 = Mark-ul unei statii acolo; decodorul cu Mark pe 2125 Hz
        long dial = 14_081_000;
        var o = new IqAudioOut(rate);
        Assert.InRange(o.AudioRate, 6400, 8000);
        o.Tune(dial + 2125, -1);   // RF = dial + (2125 - audio)
        var mark = Run(o, Tone(rate, dial, 2));
        Assert.True(Db(Power(mark, o.AudioRate, 2125), Power(mark, o.AudioRate, 2295)) > 30);
        var space = Run(new IqAudioOut(rate).Also(x => x.Tune(dial + 2125, -1)), Tone(rate, dial - 170, 2));
        Assert.True(Db(Power(space, o.AudioRate, 2295), Power(space, o.AudioRate, 2125)) > 30);
        // AGC: nivelul la decodor nu depinde de cat de tare e statia
        double rms = Math.Sqrt(mark[(mark.Length / 2)..].Average(v => v * v));
        Assert.InRange(rms, 0.05, 0.2);
    }

    [Fact]
    public void PocnituraNuOpresteReceptorul()
    {
        // un ton constant si, la 2 s, o pocnitura de 5 ms cu 40 dB peste el (QRN): nivelul revine imediat
        const int rate = 96000;
        long dial = 14_081_000;
        var o = new IqAudioOut(rate);
        o.Tune(dial + 2125, -1);
        var iq = Tone(rate, dial, 4);
        var rnd = new Random(7);
        for (int k = 2 * rate; k < 2 * rate + rate / 200; k++)
        {
            iq[2 * k] += (float)(rnd.NextDouble() - 0.5) * 2f;
            iq[2 * k + 1] += (float)(rnd.NextDouble() - 0.5) * 2f;
        }
        var y = Run(o, iq);
        int ar = o.AudioRate;
        double Rms(double from, double to) => Math.Sqrt(y[(int)(from * ar)..(int)(to * ar)].Average(v => (double)v * v));
        double before = Rms(1.5, 1.95);
        Assert.InRange(before, 0.05, 0.2);
        // 100 ms dupa pocnitura semnalul se aude ca inainte (cel mult 3 dB mai incet), nu tace secunde
        Assert.True(20 * Math.Log10(Rms(2.1, 2.3) / before) > -3, $"{Rms(2.1, 2.3)} fata de {before}");
        Assert.True(20 * Math.Log10(Rms(3.0, 3.5) / before) > -1);
    }

    [Fact]
    public void StatiaTareNouaAjungeRepedeLaNivel()
    {
        // linistea (zgomot slab), apoi o statie cu 40 dB mai tare: in 0,3 s AGC-ul a adus-o la nivel
        const int rate = 96000;
        long dial = 14_081_000;
        var o = new IqAudioOut(rate);
        o.Tune(dial + 2125, -1);
        var iq = Tone(rate, dial, 3, amp: 0.0001f);
        var tare = Tone(rate, dial, 3, amp: 0.01f);
        for (int k = rate; k < 3 * rate; k++) { iq[2 * k] = tare[2 * k]; iq[2 * k + 1] = tare[2 * k + 1]; }
        var y = Run(o, iq);
        int ar = o.AudioRate;
        double rms = Math.Sqrt(y[(int)(1.3 * ar)..(int)(1.6 * ar)].Average(v => (double)v * v));
        Assert.InRange(rms, 0.05, 0.2);
    }

    [Theory]
    [InlineData(96000)]
    [InlineData(48000)]
    public void DoarStatiaTaieVecinaSiPastreazaMarkSiSpace(int rate)
    {
        // RTTY-L, Mark pe 2125 / Space pe 2295 (mijloc 2210); o vecina de 20 dB mai tare pe 1600 Hz audio
        long dial = 14_081_000;
        IqAudioOut Make(bool narrow)
        {
            var o = new IqAudioOut(rate) { Agc = SdrAgcMode.Oprit };
            o.Tune(dial + 2125, -1);
            if (narrow) o.NarrowCenterAudioHz = 2210;
            return o;
        }
        var mark = Tone(rate, dial, 3, amp: 0.001f);
        var space = Tone(rate, dial - 170, 3, amp: 0.001f);
        var vecina = Tone(rate, dial + 2125 - 1600, 3, amp: 0.01f);
        var iq = new float[mark.Length];
        for (int k = 0; k < iq.Length; k++) iq[k] = mark[k] + space[k] + vecina[k];
        var lat = Run(Make(false), iq);
        var ingust = Run(Make(true), iq);
        int ar = Make(false).AudioRate;
        // banda intreaga: vecina e cu ~20 dB peste Mark
        Assert.True(Db(Power(lat, ar, 1600), Power(lat, ar, 2125)) > 15, $"lat {Db(Power(lat, ar, 1600), Power(lat, ar, 2125)):F1} dB");
        // doar statia: vecina taiata, Mark si Space raman (si la acelasi nivel intre ele)
        Assert.True(Db(Power(ingust, ar, 2125), Power(ingust, ar, 1600)) > 30, $"{Db(Power(ingust, ar, 2125), Power(ingust, ar, 1600)):F1} dB");
        Assert.True(Math.Abs(Db(Power(ingust, ar, 2125), Power(ingust, ar, 2295))) < 1, $"mark/space {Db(Power(ingust, ar, 2125), Power(ingust, ar, 2295)):F1} dB");
        // oprit din nou: banda intreaga
        var o2 = Make(true); o2.NarrowCenterAudioHz = double.NaN;
        Assert.True(double.IsNaN(o2.NarrowCenterAudioHz));
    }

    [Fact]
    public void AgcOpritStatiaTareNuInmoaieCeaSlaba()
    {
        // zgomot + o statie slaba; la 2 s apare in banda una cu 20 dB mai tare si emite 6 s: cu AGC oprit cea slaba nu scade
        const int rate = 96000;
        long dial = 14_081_000;
        var o = new IqAudioOut(rate) { Agc = SdrAgcMode.Oprit };
        o.Tune(dial + 2125, -1);
        var iq = Tone(rate, dial, 8, amp: 0.001f);
        var rnd = new Random(3);
        for (int k = 0; k < iq.Length; k++) iq[k] += (float)(rnd.NextDouble() - 0.5) * 0.002f;
        var tare = Tone(rate, dial + 2125 - 1000, 8, amp: 0.01f);   // pe 1000 Hz audio
        for (int k = 2 * rate; k < 8 * rate; k++) { iq[2 * k] += tare[2 * k]; iq[2 * k + 1] += tare[2 * k + 1]; }
        var y = Run(o, iq);
        int ar = o.AudioRate;
        Assert.All(y, v => Assert.InRange(v, -IqAudioOut.LimitLevel, IqAudioOut.LimitLevel));
        double Slaba(double from, double to)
        {
            var seg = y[(int)(from * ar)..(int)(to * ar)];
            return Power(seg.Concat(seg).ToArray(), ar, 2125);
        }
        double inainte = Slaba(1.0, 1.9), dupa = Slaba(6.0, 7.9);
        Assert.True(Db(inainte, 1e-12) > -60, $"slaba {inainte}");
        Assert.True(Math.Abs(Db(dupa, inainte)) < 3, $"{Db(dupa, inainte):F1} dB");
    }

    [Fact]
    public void UsbSiSpectrulInversat()
    {
        const int rate = 96000;
        var o = new IqAudioOut(rate);
        o.Tune(14_090_000, +1);   // USB pe 14090.000: 14091.000 se aude pe 1000 Hz
        var a = Run(o, Tone(rate, 14_091_000, 2, mirror: true), mirror: true);
        Assert.True(Db(Power(a, o.AudioRate, 1000), Power(a, o.AudioRate, 1300)) > 30);
    }

    [Theory]
    [InlineData(14_095_000.0)]   // 5 kHz audio: peste Nyquist-ul audio, s-ar intoarce pe 3 kHz
    [InlineData(14_089_700.0)]   // -300 Hz audio: banda cealalta, s-ar intoarce pe 300 Hz
    [InlineData(14_086_000.0)]   // banda laterala opusa, departe
    public void CeleDinAfaraBenziiAudioNuSeIntorcInBanda(double strongRf)
    {
        const int rate = 96000;
        var o = new IqAudioOut(rate);
        o.Tune(14_090_000, +1);
        // unul tare in afara benzii (40 dB peste) si unul slab in banda, pe 2000 Hz: cel slab trebuie sa domine
        var iq = Tone(rate, strongRf, 2, amp: 0.01f).Zip(Tone(rate, 14_092_000, 2, amp: 0.0001f), (x, y) => x + y).ToArray();
        var a = Run(o, iq);
        double weak = Power(a, o.AudioRate, 2000);
        foreach (double f in new[] { 300.0, 1000, 3000, 3200 }) Assert.True(Db(weak, Power(a, o.AudioRate, f)) > 15, $"{f} Hz");
    }

    [Fact]
    public void FaraAcordSauInAfaraIqLiniste()
    {
        const int rate = 96000;
        var o = new IqAudioOut(rate);
        var a = Run(o, Tone(rate, 14_081_000, 0.5));
        Assert.Equal(rate / 2 / (rate / o.AudioRate), a.Length);   // ceasul merge: acelasi numar de esantioane
        Assert.All(a, v => Assert.Equal(0f, v));
        o.Tune(14_200_000, -1);   // departe de banda IQ
        Assert.All(Run(o, Tone(rate, 14_081_000, 0.5)), v => Assert.Equal(0f, v));
    }
}

internal static class AlsoExt
{
    public static T Also<T>(this T x, Action<T> a) { a(x); return x; }
}
