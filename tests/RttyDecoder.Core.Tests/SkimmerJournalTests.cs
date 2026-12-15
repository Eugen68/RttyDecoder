using RttyDecoder.Core.Skimmer;
using Xunit;

namespace RttyDecoder.Core.Tests;

public class SkimmerJournalTests
{
    private static (SkimmerJournal J, StringWriter W) Make()
    {
        var w = new StringWriter();
        return (new SkimmerJournal(w, () => new DateTime(2026, 12, 15, 10, 20, 30, DateTimeKind.Utc)), w);
    }

    private static string[] Lines(StringWriter w) => w.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    [Fact]
    public void RandulAreOraTimpulFrecventaSiIndicativul()
    {
        var (j, w) = Make();
        j.Station(new SkimmerEvent(SkimmerEventKind.Found, 75.25, 7, 14_085_870, 23.4, false, 0, null, "pereche noua", null));
        j.Call(80, 7, 14_085_870, 24, "DL1ABC");
        j.Call(81, 7, 14_085_870, 24, "DL1ABC");   // acelasi indicativ: nimic nou
        j.Station(new SkimmerEvent(SkimmerEventKind.Removed, 3725.9, 7, 14_085_870, 9, true, 120, "DL1AB", "in pauza peste 180 s",
            "CQ  TEST\nDE DL1ABC  DL1ABC K"));
        var l = Lines(w);
        Assert.Equal(3, l.Length);
        Assert.Equal("10:20:30  01:15.2  GASITA     #7       14085.87  +23 dB             pereche noua", l[0]);
        Assert.Equal("10:20:30  01:20.0  INDICATIV  #7       14085.87  +24 dB  DL1ABC     ", l[1]);
        // indicativul recunoscut (nu cel ghicit din text), textul pe un rand
        Assert.Equal("10:20:30  62:05.9  SCOASA     #7       14085.87   +9 dB  DL1ABC     in pauza peste 180 s; 120 car. | CQ TEST DE DL1ABC DL1ABC K", l[2]);
    }

    [Fact]
    public void IndicativulSchimbatSeScrieCuCelVechi()
    {
        var (j, w) = Make();
        j.Call(1, 3, 7_045_000, 10, "YO9VB");
        j.Call(9, 3, 7_045_000, 10, "YO9VA");
        Assert.EndsWith("YO9VA      era YO9VB", Lines(w)[1]);
    }

    [Fact]
    public void ScrieEvenimenteleSkimmeruluiSiNuMaiScrieDupaInchidere()
    {
        var (j, w) = Make();
        var sk = new RttySkimmer(48000, null);
        j.Attach(sk);
        sk.SetCenter(14_080_000);
        j.Note(sk.Seconds, "START", "test");
        j.Dispose();
        j.Note(1, "STOP", "dupa inchidere");
        Assert.Single(Lines(w));
        sk.Dispose();
    }

    [Fact]
    public void FisierulNouNuSuprascrie()
    {
        string dir = Path.Combine(Path.GetTempPath(), "jurnal-" + Guid.NewGuid().ToString("N"));
        var t = new DateTime(2026, 12, 15, 10, 20, 30, DateTimeKind.Utc);
        using (var a = SkimmerJournal.Create(dir, t)) a.Note(0, "START", "a");
        using (var b = SkimmerJournal.Create(dir, t)) b.Note(0, "START", "b");
        var files = Directory.GetFiles(dir).Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "Skimmer_20261215_102030Z.txt", "Skimmer_20261215_102030Z_2.txt" }, files);
        Directory.Delete(dir, true);
    }
}
