using RttyDecoder.Core.DeepRtty;

namespace RttyDecoder.Core.Tests;

/// <summary>Accelerarile DeepRTTY: spectrograma vectoriala si ferestrele sarite (fara emisie).</summary>
public class DeepRttySpeedTests
{
    /// <summary>STFT-ul direct, in double, pe tot cadrul de 256 (ca inainte de optimizare), apoi aceeasi normalizare.</summary>
    private static float[] Reference(float[] audio)
    {
        const int pad = DeepRttyConst.FftLength / 2;
        var p = new double[audio.Length + 2 * pad];
        for (int i = 0; i < pad; i++)
        {
            p[i] = audio[pad - i];
            p[pad + audio.Length + i] = audio[audio.Length - 2 - i];
        }
        for (int i = 0; i < audio.Length; i++) p[pad + i] = audio[i];
        var w = new double[DeepRttyConst.FftLength];
        int off = (DeepRttyConst.FftLength - DeepRttyConst.WinLength) / 2;
        for (int i = 0; i < DeepRttyConst.WinLength; i++) w[off + i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / DeepRttyConst.WinLength);
        int bins = DeepRttyConst.Bins;
        int frames = (p.Length - DeepRttyConst.FftLength) / DeepRttyConst.HopLength + 1;
        var mag = new double[frames * bins];
        for (int t = 0; t < frames; t++)
            for (int b = 0; b < bins; b++)
            {
                int k = DeepRttyConst.StartBin + b;
                double re = 0, im = 0;
                for (int n = 0; n < DeepRttyConst.FftLength; n++)
                {
                    double v = p[t * DeepRttyConst.HopLength + n] * w[n];
                    re += v * Math.Cos(2 * Math.PI * k * n / DeepRttyConst.FftLength);
                    im -= v * Math.Sin(2 * Math.PI * k * n / DeepRttyConst.FftLength);
                }
                mag[t * bins + b] = Math.Sqrt(re * re + im * im);
            }
        // normalizarea, cu sortari complete (selectia din implementare trebuie sa dea acelasi rang)
        int rank = (int)Math.Floor(DeepRttyConst.NoiseLevelQuantile * (bins - 1));
        var levels = new double[frames];
        for (int t = 0; t < frames; t++) levels[t] = mag.Skip(t * bins).Take(bins).OrderBy(x => x).ElementAt(rank);
        double reference = levels.OrderBy(x => x).ElementAt((int)Math.Floor(DeepRttyConst.SilentFrameReferenceQuantile * (frames - 1)));
        double active = reference * DeepRttyConst.SilentFrameRelativeLevel;
        var src = new List<double>();
        for (int t = 0; t < frames; t++)
            if (levels[t] >= active) src.AddRange(mag.Skip(t * bins).Take(bins));
        src.Sort();
        double q25 = src[(int)Math.Floor(DeepRttyConst.NoiseLevelQuantile * (src.Count - 1))];
        double noise = Math.Max(Math.Max(q25 / DeepRttyConst.NoiseLevelRayleighFactor, mag.Max() * DeepRttyConst.NoiseLevelMinRelativeToPeak), DeepRttyConst.NoiseLevelMin);
        return mag.Select(m => (float)Math.Log(1.0 + m / noise)).ToArray();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void SpectrogramaVectorialaEgalaCuStftDirect(int seed, bool silentHalf)
    {
        var rnd = new Random(seed);
        var audio = new float[DeepRttyConst.Window];
        for (int i = 0; i < audio.Length; i++)
        {
            double tone = Math.Sin(2 * Math.PI * (i / 70 % 2 == 0 ? 715 : 885) * i / DeepRttyConst.SampleRate);
            audio[i] = silentHalf && i < audio.Length / 2 ? 0f : (float)(0.3 * tone + 0.2 * (rnd.NextDouble() - 0.5));
        }
        var got = DeepRttySpectrogram.Compute(audio)!.Value;
        var want = Reference(audio);
        Assert.Equal(want.Length, got.Data.Length);
        for (int i = 0; i < want.Length; i++) Assert.True(Math.Abs(want[i] - got.Data[i]) < 1e-4, $"{i}: {want[i]} vs {got.Data[i]}");
    }

    private static CtcToken T(long sample, int index) => new(sample, index, 0.9f);

    [Fact]
    public void FereastraSaritaConfirmaCeDinainteSiNuDubleaza()
    {
        const long win = 1000, guard = 100;
        var m = new OverlapMerger(guard, 30);
        Assert.Empty(m.Push(0, win, new[] { T(200, 1), T(850, 2), T(950, 3) }));
        // fereastra [500, 1500) fara emisie: din cea dinainte se confirma ce e in partea ei sigura (pana la 900)
        var c = m.Skip();
        Assert.Equal(new long[] { 200, 850 }, c.Select(t => t.Sample));
        // a doua sarita: nimic nou
        Assert.Empty(m.Skip());
        // urmatoarea e crezuta singura, de la marginea ei sigura si numai dupa ce s-a confirmat deja
        Assert.Empty(m.Push(1000, win, new[] { T(1050, 4), T(1300, 5), T(1700, 6) }));
        var d = m.Push(1500, win, new[] { T(1700, 6), T(2300, 7) });
        Assert.Equal(new long[] { 1300, 1700 }, d.Select(t => t.Sample));
        Assert.DoesNotContain(d, t => t.Sample == 1050);   // in marginea nesigura a ferestrei de dupa gol
    }

    [Fact]
    public void FaraFerestreSariteImbinareaRamaneAceeasi()
    {
        const long win = 1000, guard = 100;
        var a = new OverlapMerger(guard, 30);
        var b = new OverlapMerger(guard, 30);
        var windows = new[]
        {
            (0L, new[] { T(200, 1), T(600, 2), T(850, 3) }),
            (500L, new[] { T(610, 2), T(845, 3), T(1200, 4) }),
            (1000L, new[] { T(1205, 4), T(1400, 5) }),
        };
        var ra = windows.SelectMany(w => a.Push(w.Item1, win, w.Item2)).ToList();
        var rb = windows.SelectMany(w => b.Push(w.Item1, win, w.Item2)).ToList();
        Assert.Equal(ra, rb);
        Assert.Equal(new[] { 1, 2, 3 }, ra.Select(t => t.Index).Take(3));
    }

    [Fact]
    public void StreamulSareFerestreleRefuzateDePoarta()
    {
        int calls = 0;
        RttyInference inference = (x, d) =>
        {
            calls++;
            return (new float[401 * 33], new long[] { 1, 401, 33 });
        };
        var deep = new DeepRttyStream(inference) { Gate = (a, b) => a >= 3 * DeepRttyConst.Window };
        var audio = new float[DeepRttyConst.SampleRate];
        for (int i = 0; i < 40; i++) deep.Push(audio, audio.Length);
        Assert.True(deep.SkippedWindows > 0);
        Assert.True(calls > 0);
        Assert.Equal(deep.SkippedWindows, (3 * DeepRttyConst.Window + DeepRttyConst.Hop - 1) / DeepRttyConst.Hop);
    }
}
