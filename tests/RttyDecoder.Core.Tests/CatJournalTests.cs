using RttyDecoder.Core.Logging;

namespace RttyDecoder.Core.Tests;

public class CatJournalTests
{
    private static readonly DateTime T0 = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CitirileRepetateApar_DoarLaSchimbare()
    {
        var w = new StringWriter();
        var j = new CatJournal(w, () => T0);
        for (int i = 0; i < 5; i++) j.Exchange(T0.AddMilliseconds(i * 200), "FA", "FA014080000;", true, null);
        j.Exchange(T0.AddSeconds(2), "FA", "FA014081000;", true, null);          // raspuns schimbat
        j.Exchange(T0.AddSeconds(3), "FA014082000", null, true, null);           // setare: mereu
        j.Exchange(T0.AddSeconds(4), "KY", "?;", false, null);                   // necunoscuta: mereu
        j.Exchange(T0.AddSeconds(5), "KY", "?;", false, null);
        j.Exchange(T0.AddSeconds(5.5), "AG0", "AG0128;", true, null);
        j.Exchange(T0.AddSeconds(6), "AG0", "AG0128;", true, null);             // citire cu cifra: tot o singura data
        j.Exchange(T0.AddSeconds(70), "FA", "FA014081000;", true, null);         // o data pe minut (si pauza)
        j.Dispose();
        var lines = w.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(9, lines.Length);
        Assert.Contains("# pauza 64.0 s fara comenzi", lines[6]);
        Assert.Equal("12:00:00.000   FA;  ->  FA014080000;", lines[0].TrimEnd('\r'));
        Assert.Contains("FA014082000;  ->  -", lines[2]);
        Assert.StartsWith("12:00:04.000 ! KY;  ->  ?;", lines[3]);
        Assert.Contains("AG0 x2, FA x8, !KY x2", lines[^1]);
    }

    [Theory]
    [InlineData("FA014080000", "FA")]
    [InlineData("MD0C", "MD0")]
    [InlineData("MD0", "MD0")]
    [InlineData("AG0128", "AG0")]
    [InlineData("ID", "ID")]
    [InlineData("X", "X")]
    public void Cheia(string cmd, string key) => Assert.Equal(key, CatJournal.Key(cmd));

    [Fact]
    public void SetariCatEmulator()
    {
        var s = new LoggerSettings { CatEmulatorPort = " com21 " };
        Assert.False(s.CatEmulatorOn);
        s.Normalize();
        Assert.Equal("COM21", s.CatEmulatorPort);
    }
}
