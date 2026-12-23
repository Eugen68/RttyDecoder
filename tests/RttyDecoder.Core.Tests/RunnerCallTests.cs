using System.Text.RegularExpressions;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Core.Tests;

/// <summary>Indicativul statiei care cheama: CQ ... X, TU X CQ (candidat), cei care raspund nu conteaza.</summary>
public class RunnerCallTests
{
    private static readonly HashSet<string> Known = ["IC8FKB", "OK2SLS", "DF8XC", "W1AW", "N4PAN", "HF3A", "K4NMR", "K7CB", "W3A", "M2G", "OK1WG", "LY2SA", "OL8R"];

    private static CallWord? Recognize(string w) =>
        Regex.IsMatch(w, "^[A-Z0-9]{1,3}[0-9][A-Z]{1,4}$") ? new CallWord(w, Known.Contains(w)) : null;

    private static RunnerCall Run(params string[] texts)
    {
        var r = new RunnerCall();
        foreach (var t in texts) r.Update(t, Recognize);
        return r;
    }

    [Theory]
    [InlineData("CQ TEST DE IC8FKB IC8FKB K")]
    [InlineData("CQ DE IC8FKB")]
    [InlineData("CQ TEST IC8FKB")]
    [InlineData("CQ IC8FKB")]
    [InlineData("CQ CQ BARTG TEST IC8FKB")]
    public void CqApoiPrimulIndicativ(string text)
    {
        var r = Run(text);
        Assert.Equal("IC8FKB", r.Call);
        Assert.Equal(RunnerCallLevel.Confirmed, r.Level);   // cunoscut: sigur de la primul CQ
    }

    [Fact]
    public void NecunoscutulAsteaptaAlDoileaCq()
    {
        var r = Run("CQ TEST DE YO2XYZ YO2XYZ");
        Assert.Equal("YO2XYZ", r.Call);
        Assert.Equal(RunnerCallLevel.Unconfirmed, r.Level);
        r.Update("CQ TEST DE YO2XYZ YO2XYZ\nDL1ABC DL1ABC\nCQ TEST YO2XYZ", Recognize);
        Assert.Equal(RunnerCallLevel.Confirmed, r.Level);
    }

    [Fact]
    public void TuDaDoarCandidatPanaLaCq()
    {
        var r = Run("599 15 15\nTU YO2XYZ TEST");
        Assert.Equal("YO2XYZ", r.Call);
        Assert.Equal(RunnerCallLevel.Candidate, r.Level);
        // CQ dupa TU cu acelasi indicativ: sigur direct, chiar necunoscut
        r.Update("599 15 15\nTU YO2XYZ TEST\nCQ TEST YO2XYZ", Recognize);
        Assert.Equal(RunnerCallLevel.Confirmed, r.Level);
    }

    [Theory]
    [InlineData("TU YO2XYZ CQ")]
    [InlineData("TU YO2XYZ YO2XYZ TEST")]
    [InlineData("TU DL1ABC YO2XYZ TEST")]      // cel lucrat intre TU si statie
    [InlineData("QSL TU YO2XYZ TEST")]
    public void FormeleTu(string text)
    {
        var r = Run(text);
        Assert.Equal("YO2XYZ", r.Call);
        Assert.Equal(RunnerCallLevel.Candidate, r.Level);
    }

    [Fact]
    public void CqLaSfarsitDupaIndicativNuIaCorespondentul()
    {
        // fara pauza intre "TU IC8FKB CQ" si cel care raspunde: N4PAN nu e statia
        var r = Run("TU IC8FKB CQ N4PAN N4PAN");
        Assert.Equal("IC8FKB", r.Call);
        Assert.Equal(RunnerCallLevel.Candidate, r.Level);
    }

    [Fact]
    public void CeiCareRaspundNuSchimbaRandul()
    {
        var r = Run("CQ TEST DE OK2SLS OK2SLS K\nDE AE5T AE5T K\nAE5T TU 599 039 039 OK2SLS\nTU 599 018 018 AE5T\n" +
                    "TU AE5T OK2SLS TEST\nDE PW2D PW2D K\nPW2D PW2D PW2D\nPW2D 599 040 040");
        Assert.Equal("OK2SLS", r.Call);
        Assert.Equal(RunnerCallLevel.Confirmed, r.Level);
    }

    [Fact]
    public void AltRunIaLoculDoarSigur()
    {
        var r = Run("CQ TEST DF8XC");
        // un CQ citit o data, necunoscut: nu muta un indicativ sigur
        r.Update("CQ TEST DF8XC\nCQ TEST YO2XYZ", Recognize);
        Assert.Equal("DF8XC", r.Call);
        // al doilea CQ cu el: ia locul
        r.Update("CQ TEST DF8XC\nCQ TEST YO2XYZ\nCQ TEST YO2XYZ", Recognize);
        Assert.Equal("YO2XYZ", r.Call);
        Assert.Equal(RunnerCallLevel.Confirmed, r.Level);
        // unul cunoscut: imediat
        r.Update("CQ TEST W1AW", Recognize);
        Assert.Equal("W1AW", r.Call);
    }

    /// <summary>Din inregistrarea de 20 m (OK DX): "CQ" citit din zgomot inaintea corespondentilor, HF3A inca pe frecventa.</summary>
    [Fact]
    public void CqDinZgomotInainteaCorespondentuluiNuMutaStatia()
    {
        string run = "CQ CQ RTTY OKDX HF3A HF3A K\nTU HF3A CQ\nCQ CQ RTTY OKDX HF3A HF3A K\n";
        var r = Run(run, run + "CQ K7CB K\nCQ 15 K4NMR");
        Assert.Equal("HF3A", r.Call);
        // si citit de la zero, tot textul odata
        Assert.Equal("HF3A", Run(run + "CQ K7CB K\nCQ 15 K4NMR").Call);
        // "CQ CQ W3A HF3A" (HF3A cu inceputul stricat, apoi intreg): o singura chemare, nu doua
        Assert.Equal("HF3A", Run(run, run + "CQ CQ W3A HF3A").Call);
    }

    /// <summary>Din inregistrarea de 40 m: "CQ OK M2G M2G", apoi "CQ OK1WG" o data, cu M2G auzit in jur.</summary>
    [Fact]
    public void CqCititODataNuMutaStatiaAuzita()
    {
        string run = "CQ OK M2G M2G\nOK1WG\nOK1WG 599 06\nTU M2G TEST\n";
        var r = Run(run, run + "CQ OK1WG\nM2G M2G");
        Assert.Equal("M2G", r.Call);
    }

    /// <summary>Din inregistrarea de 20 m: LY2SA a trecut pe alta frecventa, iar pe a ei cheama OL8R.</summary>
    [Fact]
    public void StatiaMutataPeAltRandLasaLoculUneiChemari()
    {
        string run = "CQ TEST LY2SA LY2SA\nON4DN 599 15\nTU LY2SA CQ\n";
        var r = new RunnerCall();
        r.Update(run, Recognize, _ => false);
        r.Update(run + "CQ OL8R TEST", Recognize, c => c == "LY2SA");
        Assert.Equal("OL8R", r.Call);
        // nemutata: ramane
        r = new RunnerCall();
        r.Update(run, Recognize, _ => false);
        r.Update(run + "CQ OL8R TEST", Recognize, _ => false);
        Assert.Equal("LY2SA", r.Call);
    }

    [Fact]
    public void StatiaNouaCareChemaCorectIaLocul()
    {
        string run = "CQ OK M2G M2G\nOK1WG\nTU M2G TEST\n";
        // "CQ X X", cu M2G inca in text
        Assert.Equal("W1AW", Run(run, run + "CQ TEST W1AW W1AW").Call);
        // doua chemari
        Assert.Equal("W1AW", Run(run, run + "CQ TEST W1AW\nCQ TEST W1AW").Call);
        // M2G nu mai apare de mult: o chemare ajunge
        string gone = run + string.Concat(Enumerable.Repeat("DL1ABC 599 15 15\n", 12));
        Assert.Equal("W1AW", Run(run, gone + "CQ TEST W1AW").Call);
    }

    [Fact]
    public void UnTuStrainNuSchimbaIndicativulDatCuCq()
    {
        var r = Run("CQ TEST DF8XC", "CQ TEST DF8XC\nTU YO2XYZ TEST");
        Assert.Equal("DF8XC", r.Call);
        // un candidat se inlocuieste cu alt candidat (alt TU)
        r = Run("TU YO2XYZ TEST", "TU YO2XYZ TEST\nTU YO3ABC CQ");
        Assert.Equal("YO3ABC", r.Call);
        Assert.Equal(RunnerCallLevel.Candidate, r.Level);
    }

    [Fact]
    public void RamaneSigurDupaCeCqIeseDinText()
    {
        var r = Run("CQ TEST YO2XYZ\nCQ TEST YO2XYZ", "DL1ABC 599 15\nTU");
        Assert.Equal("YO2XYZ", r.Call);
        Assert.Equal(RunnerCallLevel.Confirmed, r.Level);
        // si unul nesigur nu coboara cand textul il pierde
        r = Run("CQ TEST YO2XYZ\nCQ TEST YO2XYZ", "CQ TEST YO2XYZ");
        Assert.Equal(RunnerCallLevel.Confirmed, r.Level);
    }

    [Fact]
    public void StatiaPlecataLasaLoculCeleiNoi()
    {
        string old = "CQ TEST DF8XC\nDL1ABC DL1ABC\nTU DL1ABC DF8XC TEST\n";
        var r = Run(old);
        Assert.Equal("DF8XC", r.Call);
        // alta statie pe frecventa, fara CQ decodat: doar TU ... YO2XYZ TEST; DF8XC nu mai apare
        string now = old + string.Concat(Enumerable.Repeat("OK1AB OK1AB\nOK1AB 599 012 012\nTU OK1AB YO2XYZ TEST\n", 6));
        r.Update(now, Recognize);
        Assert.Equal("YO2XYZ", r.Call);
        Assert.Equal(RunnerCallLevel.Candidate, r.Level);
        // cat timp DF8XC mai apare in coada, ramane
        r = Run(old, old + "OK1AB OK1AB\nTU OK1AB YO2XYZ TEST\nTU DF8XC TEST");
        Assert.Equal("DF8XC", r.Call);
    }

    [Theory]
    [InlineData("CQCT IC8FKB IC8FKB")]          // CQ lipit de zgomot
    [InlineData("CQ1I IC8FKB")]
    [InlineData("Q TEST IC8FKB")]               // C-ul pierdut
    [InlineData("CQ TEST OK D-3 IC8FKB")]       // cuvant scurt stricat intre CQ si indicativ
    public void CqStricatDeZgomot(string text) => Assert.Equal("IC8FKB", Run(text).Call);

    [Fact]
    public void RepetatDoarPeRandulAstaECandidat()
    {
        string text = "DL1ABC DL1ABC\nYO2XYZ YO2XYZ\nDL1ABC 599 012\nTU YO2XYZ\nOK1AB 599 013\nYO2XYZ K";
        var r = new RunnerCall();
        r.Update(text, Recognize, _ => false);
        Assert.Equal("YO2XYZ", r.Call);                // DL1ABC urmat de raport nu se numara
        Assert.Equal(RunnerCallLevel.Candidate, r.Level);
        Assert.True(r.FromRepeats);
        // auzit si pe alta frecventa: era un corespondent
        r.Update(text + " ", Recognize, c => c == "YO2XYZ");
        Assert.Equal("", r.Call);
        // fara verificarea benzii (null) nu exista candidat din repetari
        Assert.Equal("", Run(text).Call);
        // un CQ il trece pe regula CQ (necunoscut: nesigur pana la al doilea)
        r = new RunnerCall();
        r.Update(text, Recognize, _ => false);
        r.Update(text + "\nCQ TEST YO2XYZ", Recognize, _ => false);
        Assert.Equal(RunnerCallLevel.Unconfirmed, r.Level);
        Assert.False(r.FromRepeats);
    }

    [Theory]
    [InlineData("CQ 599 YO2XYZ")]           // intre CQ si indicativ doar cuvinte fara cifre
    [InlineData("CQ TEST\nYO2XYZ")]          // alta emisie
    [InlineData("DE YO2XYZ YO2XYZ K")]       // fara CQ: si cel care raspunde cheama asa
    [InlineData("YO2XYZ 599 15 15 TU")]
    public void FaraRegulaFaraIndicativ(string text) => Assert.Equal("", Run(text).Call);
}
