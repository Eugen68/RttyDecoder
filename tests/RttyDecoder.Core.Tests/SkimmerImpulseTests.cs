using RttyDecoder.Core.Skimmer;
using static RttyDecoder.Core.Tests.SkimmerTests;

namespace RttyDecoder.Core.Tests;

/// <summary>Descarcarile (QRN) in spectrul skimmer-ului.</summary>
public class SkimmerImpulseTests
{
    /// <summary>Descarcari: rafale de zgomot de 1,5 ms, cu amplitudinea <paramref name="amp"/>, la fiecare <paramref name="every"/> s.</summary>
    private static int AddImpulses(float[] iq, double every, double amp, long seed)
    {
        var rnd = new JavaRandom(seed);
        int len = Rate * 3 / 2000, count = 0;
        for (double t = 0.37; t * Rate + len < iq.Length / 2; t += every, count++)
        {
            int at = (int)(t * Rate);
            for (int k = 0; k < len; k++)
            {
                double env = amp * Math.Exp(-3.0 * k / len);
                iq[2 * (at + k)] += (float)(env * rnd.NextGaussian());
                iq[2 * (at + k) + 1] += (float)(env * rnd.NextGaussian());
            }
        }
        return count;
    }

    /// <summary>
    /// QRN: o descarcare la 0,3 s ridica tot spectrul mediat; fara blanker statia slaba pierde zeci de dB de SNR
    /// (zgomotul local e ridicat de impulsuri). Cadrele cu descarcari nu intra in medie, deci SNR-ul ramane.
    /// </summary>
    [Fact]
    public void DescarcarileNuRidicaZgomotulDinSpectru()
    {
        var stations = new[] { new Station(7_100, "RYRYRYRYRY CQ TEST DE YO9VA YO9VA K", 0.01) };
        var clean = Generate(8, stations, 0.01, 3);
        var noisy = (float[])clean.Clone();
        int impulses = AddImpulses(noisy, 0.3, 1.0, 5);

        double Snr(float[] iq, bool blanker, out long blanked)
        {
            var sk = new RttySkimmer(Rate, null) { ImpulseBlanker = blanker };
            sk.SetCenter(Center);
            Run(sk, iq);
            blanked = sk.BlankedFrames;
            return sk.Stations.Select(s => s.SnrDb).DefaultIfEmpty(double.NaN).Max();
        }
        double reference = Snr(clean, true, out long none);
        double off = Snr(noisy, false, out _);
        double on = Snr(noisy, true, out long blanked);
        Assert.Equal(0, none);
        Assert.InRange(blanked, impulses * 8 / 10, 2 * impulses + 2);   // ferestrele FFT se suprapun: un impuls in 1-2 cadre
        Assert.False(double.IsNaN(on), "statia trebuie gasita si cu descarcari");
        Assert.True(on >= reference - 2, $"cu blanker {on:0.0} dB, fara descarcari {reference:0.0} dB");
        Assert.True(double.IsNaN(off) || off < on - 3, $"fara blanker {off:0.0} dB, cu blanker {on:0.0} dB");
    }

    /// <summary>Zgomotul creste si ramane (castigul receptorului, banda care se deschide): nu e o descarcare.</summary>
    [Fact]
    public void ZgomotulCareCresteNuEBlocatPentruTotdeauna()
    {
        var iq = Generate(6, Array.Empty<Station>(), 0.01, 7);
        var rnd = new JavaRandom(9);
        for (int i = iq.Length / 2; i < iq.Length; i++) iq[i] += (float)(0.04 * rnd.NextGaussian());   // +12 dB la jumatate
        var sk = new RttySkimmer(Rate, null);
        sk.SetCenter(Center);
        Run(sk, iq);
        Assert.InRange(sk.BlankedFrames, 1, 14);
    }
}
