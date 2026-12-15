using RttyDecoder.Audio;
using Xunit;

namespace RttyDecoder.Core.Tests;

public class IqHandoffTests
{
    private static float[] Noise(int pairs, Random rnd)
    {
        var iq = new float[2 * pairs];
        for (int i = 0; i < iq.Length; i++) iq[i] = (float)(rnd.NextDouble() - 0.5) * 0.01f;
        return iq;
    }

    [Fact]
    public void ConsumatorulLentNuOpresteFirulPlacii()
    {
        // consumatorul sta 200 ms (GC, disc): firul placii scrie mai departe fara sa astepte, nimic nu se pierde
        const int rate = 48000;
        var got = new List<float>();
        var block = new ManualResetEventSlim(false);
        using var h = new IqHandoff(rate, (iq, pairs, r) =>
        {
            block.Wait(2000);
            lock (got) got.AddRange(iq.AsSpan(0, 2 * pairs).ToArray());
        }, _ => { });
        var rnd = new Random(1);
        var sent = new List<float>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int b = 0; b < 20; b++)   // 200 ms in blocuri de 10 ms
        {
            var iq = Noise(rate / 100, rnd);
            sent.AddRange(iq);
            h.Write(iq, rate / 100);
        }
        Assert.True(sw.ElapsedMilliseconds < 100, $"scrierea a asteptat {sw.ElapsedMilliseconds} ms");
        block.Set();
        for (int i = 0; i < 100 && got.Count < sent.Count; i++) Thread.Sleep(20);
        lock (got) Assert.Equal(sent, got);
        Assert.Equal(0, h.Losses);
    }

    [Fact]
    public void LinisteaExactaDinCabluSeSpune()
    {
        // zgomot, 50 ms de zero exact (cablul a sarit), zgomot: un gol; pauza lunga (simulatorul oprit) nu se numara
        const int rate = 48000;
        var log = new List<string>();
        using var h = new IqHandoff(rate, (_, _, _) => { }, t => { lock (log) log.Add(t); });
        var rnd = new Random(2);
        h.Write(Noise(rate / 10, rnd), rate / 10);
        h.Write(new float[2 * rate / 20], rate / 20);
        h.Write(Noise(rate / 10, rnd), rate / 10);
        for (int k = 0; k < 10; k++) { h.Write(new float[rate], rate / 2); Thread.Sleep(20); }   // 5 s
        h.Write(Noise(rate / 10, rnd), rate / 10);
        Assert.Equal(1, h.SilentGaps);
        Assert.Single(log);
        Assert.Contains("50 ms de liniste exacta", log[0]);
    }

    [Fact]
    public void PreaMultInAsteptareSePierdeSiSeSpune()
    {
        const int rate = 6400;
        var log = new List<string>();
        var block = new ManualResetEventSlim(false);
        using var h = new IqHandoff(rate, (_, _, _) => block.Wait(5000), t => { lock (log) log.Add(t); });
        var rnd = new Random(3);
        for (int b = 0; b < 30; b++) h.Write(Noise(rate / 10, rnd), rate / 10);   // 3 s, cat incap 2 s
        block.Set();
        Assert.True(h.Losses >= 1);
        lock (log) Assert.Contains(log, t => t.Contains("pierdute"));
    }
}
