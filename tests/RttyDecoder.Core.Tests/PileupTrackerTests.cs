using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Core.Tests;

/// <summary>Modul Pile Up: 599-urile apelantilor arata unde asculta DX-ul in split.</summary>
public class PileupTrackerTests
{
    private const long Dx = 14_083_085;
    private static readonly DateTime T0 = new(2026, 2, 14, 0, 0, 0, DateTimeKind.Utc);

    private static DateTime At(double seconds) => T0.AddSeconds(seconds);

    /// <summary>Un 599 la fiecare 25 s, la frecventele date (Hz deasupra DX-ului).</summary>
    private static PileupTracker Feed(params double[] upHz)
    {
        var t = new PileupTracker(Dx, "3Y0K", T0);
        for (int i = 0; i < upHz.Length; i++) Assert.True(t.Report(Dx + (long)upHz[i], At(10 + 25 * i), $"C{i}"));
        return t;
    }

    private static DateTime After(int reports) => At(10 + 25 * (reports - 1) + 1);

    [Theory]
    [InlineData("599", true)]
    [InlineData("579", true)]
    [InlineData("5NN", true)]
    [InlineData("TOO", true)]     // FIGS pierdut: 5 = T, 9 = O
    [InlineData("5995", true)]
    [InlineData("509", false)]
    [InlineData("599599", false)]
    [InlineData("TOP", false)]
    public void FormeleRaportului(string word, bool report) => Assert.Equal(report, PileupTracker.IsReport(word));

    [Fact]
    public void IntaiCautaPeToataZona()
    {
        var t = new PileupTracker(Dx, "3Y0K", T0);
        var (lo, hi) = t.Window(At(5));
        Assert.Equal(Dx - 200, lo);
        Assert.Equal(Dx + 5000, hi);
        Assert.True(t.Contains(Dx, At(5)));
        Assert.True(t.Contains(Dx + 4900, At(5)));
        Assert.False(t.Contains(Dx + 5200, At(5)));
        Assert.False(t.Contains(Dx - 400, At(5)));
        Assert.False(t.State(At(5)).Narrow);
    }

    [Fact]
    public void DxulSiCeiDinAfaraZoneiNuSuntApelanti()
    {
        var t = new PileupTracker(Dx, "3Y0K", T0);
        Assert.False(t.Report(Dx + 50, At(1)));       // DX-ul da el 599
        Assert.False(t.Report(Dx - 1000, At(2)));     // sub DX
        Assert.False(t.Report(Dx + 7000, At(3)));     // prea sus
        Assert.False(t.Report(Dx + 2500, At(3), "3Y0K"));   // indicativul DX-ului, chiar decodat mai sus
        Assert.True(t.Report(Dx + 2000, At(4)));
        Assert.False(t.Report(Dx + 2030, At(6)));     // acelasi 599 inca o data
        Assert.True(t.Report(Dx + 2030, At(30)));     // alt QSO pe aceeasi frecventa
        Assert.Equal(2, t.State(At(31)).Reports.Count);
    }

    [Fact]
    public void DupaTreiApelantiFereastraSeStrange()
    {
        var t = Feed(2000, 2050);
        Assert.False(t.State(After(2)).Narrow);
        t.Report(Dx + 1980, At(60));
        var s = t.State(At(61));
        Assert.True(s.Narrow);
        Assert.Equal(PileupPattern.Fixed, s.Pattern);
        Assert.True(s.HighHz - s.LowHz >= PileupTracker.MinWidthHz);
        Assert.True(s.HighHz - s.LowHz < 1500);
        Assert.True(t.Contains(Dx + 2000, At(61)));
        Assert.False(t.Contains(Dx + 4000, At(61)));
        Assert.True(t.Contains(Dx, At(61)));          // DX-ul mereu
        Assert.Equal(Dx + 1980, s.NextHz);
    }

    [Fact]
    public void Fara599TimpDe60sCautaDinNouPeToataZona()
    {
        // DX lent (un QSO la 40 s): 2 QSO-uri ratate ar fi 90 s, dar se revine cel tarziu dupa 60 s
        var t = new PileupTracker(Dx, "3Y0K", T0);
        foreach (var (sec, up) in new[] { (10.0, 2000), (50.0, 2050), (90.0, 1980) }) t.Report(Dx + up, At(sec));
        Assert.True(t.State(At(91)).Narrow);
        Assert.True(t.State(At(90 + 59)).Narrow);
        var s = t.State(At(90 + 61));
        Assert.False(s.Narrow);
        Assert.Equal((Dx - 200, Dx + 5000), (s.LowHz, s.HighHz));
        // apelantii se numara de la capat
        t.Report(Dx + 3000, At(160));
        t.Report(Dx + 3010, At(185));
        Assert.False(t.State(At(186)).Narrow);
        t.Report(Dx + 2990, At(210));
        Assert.True(t.State(At(211)).Narrow);
    }

    [Fact]
    public void DupaDouaQsoUriRatateCautaDinNouPeToataZona()
    {
        // un 599 la fiecare 20 s: dupa 2 QSO-uri fara 599 (2,25 x 20 = 45 s) inapoi la zona toata
        var t = new PileupTracker(Dx, "3Y0K", T0);
        foreach (var (s, up) in new[] { (10.0, 2000), (30.0, 2300), (50.0, 2600) }) t.Report(Dx + up, At(s));
        Assert.True(t.State(At(50 + 44)).Narrow);
        Assert.False(t.State(At(50 + 46)).Narrow);
        // ritm rar (QSO la 40 s): tot dupa cel mult 60 s
        Assert.Equal(PileupTracker.ResetSeconds, PileupTracker.ResetAfter(new[]
            { new PileupReport(Dx + 2000, At(0), ""), new PileupReport(Dx + 2000, At(40), ""), new PileupReport(Dx + 2000, At(80), "") }));
        // ritm foarte des: cel putin 30 s
        Assert.Equal(PileupTracker.MinResetSeconds, PileupTracker.ResetAfter(new[]
            { new PileupReport(Dx + 2000, At(0), ""), new PileupReport(Dx + 2000, At(8), ""), new PileupReport(Dx + 2000, At(16), "") }));
    }

    [Fact]
    public void UrcaCuUnPas()
    {
        var t = Feed(1500, 1800, 2100, 2400);
        var s = t.State(After(4));
        Assert.Equal(PileupPattern.StepUp, s.Pattern);
        Assert.Equal(300, s.StepHz);
        Assert.Equal(Dx + 2700, s.NextHz);
        Assert.True(s.HighHz >= Dx + 2700 + 300);     // loc in directia in care merge
        Assert.True(t.Contains(Dx + 2700, After(4)));
    }

    [Fact]
    public void UrcaSiSareInapoiJosRamaneUrca()
    {
        var t = Feed(3300, 3600, 3900, 1100, 1400);
        var s = t.State(After(5));
        Assert.Equal(PileupPattern.StepUp, s.Pattern);
        Assert.Equal(Dx + 1700, s.NextHz);
    }

    [Fact]
    public void DupaOIntoarcereVazutaFereastraPrindeSiCapatulDeJos()
    {
        // a urcat pana la 3900, a sarit la 1100, urca din nou: aproape de 3900 fereastra cuprinde si 1100
        var t = Feed(3300, 3600, 3900, 1100, 1400, 1700, 2000, 2300, 2600, 2900, 3200, 3500, 3800);
        var s = t.State(After(13));
        Assert.Equal(PileupPattern.StepUp, s.Pattern);
        Assert.True(t.Contains(Dx + 4100, After(13)));
        Assert.True(t.Contains(Dx + 1100, After(13)));
        // la mijlocul urcarii, nu
        var mid = Feed(3300, 3600, 3900, 1100, 1400, 1700, 2000);
        Assert.False(mid.Contains(Dx + 3900, After(7)));   // 1100...2000, urmatorul 2300: fereastra ~600...3100
        Assert.False(mid.Contains(Dx + 400, After(7)));
    }

    [Fact]
    public void CoboaraCuUnPas()
    {
        var t = Feed(3600, 3300, 3000);
        var s = t.State(After(3));
        Assert.Equal(PileupPattern.StepDown, s.Pattern);
        Assert.Equal(Dx + 2700, s.NextHz);
        Assert.True(s.LowHz <= Dx + 2700 - 300);
    }

    [Fact]
    public void ZigZagSeIntoarceLaCapete()
    {
        var t = Feed(1000, 1300, 1600, 1900, 1600, 1300);
        var s = t.State(After(6));
        Assert.Equal(PileupPattern.ZigZag, s.Pattern);
        Assert.Equal(Dx + 1000, s.NextHz);
        // la capatul de jos vazut: se intoarce
        t.Report(Dx + 1000, After(6).AddSeconds(24));
        Assert.Equal(Dx + 1300, t.State(After(7)).NextHz);
    }

    [Fact]
    public void AleatorFaraPredictie()
    {
        var t = Feed(1200, 3500, 1900, 3900, 1100);
        var s = t.State(After(5));
        Assert.Equal(PileupPattern.Random, s.Pattern);
        Assert.Null(s.NextHz);
        Assert.True(s.Narrow);
        Assert.True(t.Contains(Dx + 3000, After(5)));  // fereastra acopera zona vazuta
    }

    [Fact]
    public void ResetPornesteDeLaCapat()
    {
        var t = Feed(2000, 2050, 1980);
        t.Reset(At(70));
        var s = t.State(At(71));
        Assert.False(s.Narrow);
        Assert.Empty(s.Reports);
        Assert.Equal(PileupPattern.Unknown, s.Pattern);
    }

    /// <summary>
    /// Ca in generatorul de concurs (scenariul DX in split): DX-ul urca 300 Hz pe QSO in UP 1-4, mai asculta uneori
    /// de doua ori pe aceeasi frecventa; dupa primele trei QSO-uri fereastra stransa contine aproape mereu
    /// frecventa urmatorului QSO.
    /// </summary>
    [Fact]
    public void UrmaresteUnDxCareUrca()
    {
        var rnd = new Random(3);
        var t = new PileupTracker(Dx, "3Y0K", T0);
        double pos = 1200, time = 5;
        int inside = 0, total = 0;
        for (int q = 0; q < 40; q++)
        {
            long caller = Dx + (long)(pos + rnd.Next(-40, 41));
            if (q >= 3) { total++; if (t.Contains(caller, At(time))) inside++; }
            Assert.True(t.Report(caller, At(time)));
            time += 20 + rnd.Next(0, 8);
            if (rnd.NextDouble() < 0.3) continue;          // aceeasi frecventa inca o data
            pos += 300;
            if (pos > 4000) pos = 1000 + rnd.Next(0, 300);  // inapoi jos
        }
        Assert.True(inside >= 0.8 * total, $"{inside}/{total}");
    }

    [Fact]
    public void UndeSaEmiti()
    {
        var empty = new PileupTracker(Dx, "3Y0K", T0);
        Assert.Null(empty.State(At(5)).SuggestHz);                     // nimeni n-a dat 599: nu se stie

        var fixedDx = Feed(1800, 1810, 1795);                          // fix: putin alaturi de gramada
        Assert.Equal(Dx + 1795 + (long)PileupTracker.BesideHz, fixedDx.State(After(3)).SuggestHz);

        var up = Feed(1000, 1300, 1600);                               // urca: unde va asculta la urmatorul QSO
        var s = up.State(After(3));
        Assert.Equal(s.NextHz, s.SuggestHz);
        Assert.Equal(Dx + 1900, s.SuggestHz);

        var random = Feed(1200, 3500, 1900, 3900, 1100);               // aleator: unde a ascultat ultima oara
        s = random.State(After(5));
        Assert.Equal(PileupPattern.Random, s.Pattern);
        Assert.Equal(Dx + 1100, s.SuggestHz);
    }
}

/// <summary>Indicativul propriu scris gresit de DX (sau decodat gresit de noi).</summary>
public class CallLikenessTests
{
    [Theory]
    [InlineData("YO9VA", true)]
    [InlineData("yo9va", true)]
    [InlineData("YO9UA", true)]      // o litera schimbata
    [InlineData("YO9VAE", true)]     // una in plus
    [InlineData("O9VA", true)]       // una lipsa
    [InlineData("YO8VA", true)]
    [InlineData("YO9UB", false)]     // doua schimbate
    [InlineData("YO9", false)]
    [InlineData("599", false)]
    [InlineData("DL2LDE", false)]
    [InlineData("VA", false)]
    public void SeamanaCuYo9va(string word, bool near) => Assert.Equal(near, CallLikeness.Near(word, "YO9VA"));

    [Fact]
    public void IndicativeLungiAcceptaDouaGreseli()
    {
        Assert.True(CallLikeness.Near("YO9VA/P", "YO9VA/QRP"));        // 9 caractere: doua
        Assert.False(CallLikeness.Near("YO9UB/P", "YO9VA/QRP"));
        Assert.False(CallLikeness.Near("YO9VA", ""));
    }
}
