namespace RttyDecoder.Core.Skimmer;

/// <summary>Cat de sigur e indicativul statiei care cheama (cea care tine frecventa).</summary>
public enum RunnerCallLevel
{
    /// <summary>Niciun indicativ.</summary>
    None,
    /// <summary>Doar din "TU X CQ" / "TU X TEST": gri, asteapta un CQ.</summary>
    Candidate,
    /// <summary>Un singur "CQ ... X", X necunoscut (nu e in MASTER.SCP): galben, asteapta al doilea CQ.</summary>
    Unconfirmed,
    /// <summary>"CQ ... X" cu X cunoscut, de doua ori, sau dupa "TU X CQ": sigur (se spoteaza).</summary>
    Confirmed,
}

/// <summary>Un cuvant recunoscut ca indicativ: forma completa si daca e cunoscut (MASTER.SCP / LoTW).</summary>
public readonly record struct CallWord(string Call, bool Known);

/// <summary>
/// Indicativul statiei care cheama, dupa reguli fixe - pe frecventa ei se aud si cei care ii raspund, iar
/// indicativele lor nu au voie sa ia locul ei:
/// <list type="number">
/// <item>"CQ ... X" in aceeasi emisie (intre ele doar cuvinte fara cifre: TEST, DE, DX, CQ, numele concursului):
/// X e statia. Cunoscut: sigur; necunoscut: nesigur pana la al doilea CQ cu X. Un CQ dupa un indicativ
/// ("TU X CQ") e sfarsitul emisiei: cel de dupa el e un corespondent, nu se ia.</item>
/// <item>"TU X CQ" / "TU X TEST" (si "TU DL1ABC X TEST", cu cel lucrat intre ele): X e doar candidat (gri) si
/// asteapta un CQ; "CQ ... X" dupa el il confirma direct.</item>
/// <item>"CQ ... Y" dupa X: Y ia locul lui X. Un X deja sigur se schimba doar cu un Y sigur (cunoscut sau dat de
/// doua ori): un CQ citit gresit o data nu muta randul.</item>
/// <item>Indicativul de pe rand nu mai apare deloc in ultimele ~25 s de text (<see cref="StaleTail"/>): statia a
/// plecat si alta tine frecventa; atunci ultimul candidat (TU) sau ultimul CQ ii ia locul, oricat de sigur era.</item>
/// <item>Orice alt indicativ din text (corespondentii, schimburile) nu schimba nimic.</item>
/// </list>
/// Textul statiei se reciteste intreg la fiecare schimbare (e scurtat la inceput); ce s-a stabilit ramane, chiar daca
/// CQ-ul care l-a stabilit a iesit din text.
/// </summary>
public sealed class RunnerCall
{
    public string Call { get; private set; } = "";
    public bool Known { get; private set; }
    public RunnerCallLevel Level { get; private set; }

    private enum Kind { Cq, Tu }

    private readonly record struct Event(Kind Kind, CallWord Word);

    /// <summary>
    /// Cat de la sfarsitul textului (~25 s de RTTY) trebuie sa mai apara indicativul ca statia sa fie tot acolo: un
    /// run tine frecventa si isi da indicativul la fiecare QSO.
    /// </summary>
    public const int StaleTail = 150;

    /// <summary>Cat text (~50 s) fara indicativ si fara altul in loc pana randul ramane fara indicativ.</summary>
    public const int GoneTail = 300;

    /// <summary>Reciteste textul statiei; true daca s-a schimbat indicativul sau nivelul lui.</summary>
    public bool Update(string text, Func<string, CallWord?> recognize)
    {
        var (call, known, level, pending) = Fold(Events(text, recognize));
        // indicativul de pe rand nu mai apare deloc in textul recent: statia a plecat, alta tine acum frecventa
        bool stale = Call.Length > 0 && !InTail(text, Call, StaleTail);
        if (stale && call == Call && pending is { } z) { call = z.Call; known = z.Known; level = RunnerCallLevel.Candidate; }
        // ~50 s fara el si fara nimeni in loc: randul ramane fara indicativ (mai bine gol decat al altei statii)
        if (stale && call == Call && text.Length >= GoneTail && !InTail(text, Call, GoneTail))
        {
            Reset();
            return true;
        }
        if (level == RunnerCallLevel.None) return false;   // nimic in textul de acum: ramane ce era
        if (call == Call)
        {
            if (level <= Level && known == Known) return false;
            Level = (RunnerCallLevel)Math.Max((int)level, (int)Level);
            Known |= known;
            return true;
        }
        // alt indicativ: un candidat (TU) nu schimba un indicativ dat cu CQ, iar unul sigur doar unul sigur - cat timp
        // statia de pe rand mai e acolo
        if (!stale)
        {
            if (Level >= RunnerCallLevel.Unconfirmed && level == RunnerCallLevel.Candidate) return false;
            if (Level == RunnerCallLevel.Confirmed && level != RunnerCallLevel.Confirmed) return false;
        }
        Call = call;
        Known = known;
        Level = level;
        return true;
    }

    private static bool InTail(string text, string call, int tail)
    {
        if (text.Length > tail) text = text[^tail..];
        foreach (var w in text.ToUpperInvariant().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            if (w == call) return true;
        return false;
    }

    public void Reset()
    {
        Call = "";
        Known = false;
        Level = RunnerCallLevel.None;
    }

    /// <summary>Rezultatul regulilor pe evenimentele din text, in ordine, pornind de la zero.</summary>
    private static (string Call, bool Known, RunnerCallLevel Level, CallWord? Pending) Fold(List<Event> events)
    {
        string call = "";
        bool known = false;
        var level = RunnerCallLevel.None;
        int cqs = 0;
        var tu = new HashSet<string>(StringComparer.Ordinal);
        CallWord? pending = null;   // ultimul "TU X CQ" cu alt X decat cel stabilit (folosit daca acela a plecat)
        foreach (var e in events)
        {
            string x = e.Word.Call;
            if (e.Kind == Kind.Tu)
            {
                tu.Add(x);
                pending = x == call ? null : e.Word;
                if (level <= RunnerCallLevel.Candidate) { call = x; known = e.Word.Known; level = RunnerCallLevel.Candidate; pending = null; }
                continue;
            }
            if (x == call && level >= RunnerCallLevel.Unconfirmed) cqs++;
            else
            {
                // un sigur se schimba doar cu un sigur: Y necunoscut si dat o data nu inlocuieste
                bool sure = e.Word.Known || tu.Contains(x);
                if (level == RunnerCallLevel.Confirmed && x != call && !sure && !SeenTwice(events, e)) continue;
                call = x;
                cqs = 1;
            }
            known = e.Word.Known;
            level = known || cqs >= 2 || tu.Contains(x) ? RunnerCallLevel.Confirmed : RunnerCallLevel.Unconfirmed;
            if (pending?.Call == call) pending = null;
        }
        return (call, known, level, pending);
    }

    /// <summary>Acelasi "CQ ... X" mai apare dupa <paramref name="e"/> (al doilea CQ il face sigur).</summary>
    private static bool SeenTwice(List<Event> events, Event e)
    {
        int at = events.IndexOf(e);
        for (int k = at + 1; k < events.Count; k++)
            if (events[k].Kind == Kind.Cq && events[k].Word.Call == e.Word.Call) return true;
        return false;
    }

    /// <summary>Cate cuvinte fara cifre pot sta intre CQ si indicativ (TEST DE, WW DE, BARTG TEST DE).</summary>
    public const int MaxFillers = 3;

    /// <summary>"CQ ... X" si "TU X CQ / TEST", in ordine, fiecare doar in interiorul unei emisii.</summary>
    private static List<Event> Events(string text, Func<string, CallWord?> recognize)
    {
        var (words, seg) = Tokens(text);
        var events = new List<Event>();
        CallWord? Call(int i)
        {
            if (i < 0 || i >= words.Length) return null;
            string w = words[i];
            if (w.Length < 3 || !w.Any(char.IsDigit) || !w.Any(char.IsLetter)) return null;
            try { return recognize(w); }
            catch (Exception) { return null; }
        }
        bool Same(int i, int j) => j >= 0 && j < words.Length && seg[j] == seg[i];
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            // CQ / TEST dupa un indicativ ("TU X CQ", "TEST X X CQ"): sfarsitul emisiei, nu o chemare cu indicativ dupa
            var before = i > 0 && Same(i, i - 1) ? Call(i - 1) : null;
            if (w == "CQ" && before == null)
            {
                int j = i + 1, fillers = 0;
                while (Same(i, j) && !words[j].Any(char.IsDigit) && fillers < MaxFillers) { j++; fillers++; }
                if (Same(i, j) && Call(j) is { } x) events.Add(new Event(Kind.Cq, x));
            }
            else if (w is "CQ" or "TEST" && before is { } x)
            {
                // "TU X CQ", "TU X X TEST", "TU DL1ABC X TEST", "QSL TU X TEST": indicativul dinaintea CQ / TEST-ului,
                // cu TU mai devreme in aceeasi emisie (cel dintre TU si el e cel lucrat)
                int k = i - 1;
                if (Same(i, k - 1) && words[k - 1] == words[k]) k--;
                for (int j = k - 1; j >= 0 && j >= k - 3 && Same(i, j); j--)
                    if (words[j] == "TU") { events.Add(new Event(Kind.Tu, x)); break; }
            }
        }
        return events;
    }

    private static readonly char[] Separators = [' ', '\t'];

    /// <summary>Cuvintele si emisia fiecaruia: emisiile se despart prin CR / LF (si pauzele, vezi skimmer-ul).</summary>
    private static (string[] Words, int[] Segment) Tokens(string text)
    {
        var words = new List<string>();
        var seg = new List<int>();
        int k = 0;
        foreach (var line in text.ToUpperInvariant().Split('\r', '\n'))
        {
            bool any = false;
            foreach (var w in line.Split(Separators, StringSplitOptions.RemoveEmptyEntries)) { words.Add(w); seg.Add(k); any = true; }
            if (any) k++;
        }
        return (words.ToArray(), seg.ToArray());
    }
}
