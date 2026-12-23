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
/// doua ori): un CQ citit gresit o data nu muta randul. Cat timp X inca se aude (in ~25 s de text), si un Y cunoscut
/// trebuie dat de doua ori ("CQ Y Y", doua chemari sau TU Y CQ inainte): un "CQ" citit din zgomot inaintea unui
/// corespondent nu muta randul. Daca X se aude acum pe alt rand din banda (a facut QSY), o chemare ajunge.</item>
/// <item>Indicativul de pe rand nu mai apare deloc in ultimele ~25 s de text (<see cref="StaleTail"/>): statia a
/// plecat si alta tine frecventa; atunci ultimul candidat (TU) sau ultimul CQ ii ia locul, oricat de sigur era.</item>
/// <item>CQ-ul se recunoaste si stricat de zgomot ("CQCT X", "CQ1I X", "Q TEST X"), iar intre el si indicativ pot sta si
/// 1-3 cuvinte scurte stricate.</item>
/// <item>Fara nimic de mai sus: un indicativ dat de cel putin 3 ori in ultimul minut (nu ca al celui lucrat) si pe niciun
/// alt rand din banda e candidat gri; pleaca daca apare si pe alt rand (era un corespondent).</item>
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

    /// <param name="Pos">Pozitia cuvantului (indicativul) in text.</param>
    /// <param name="Repeated">"CQ X X": indicativul dat de doua ori in aceeasi chemare.</param>
    private readonly record struct Event(Kind Kind, CallWord Word, int Pos, bool Repeated = false);

    /// <summary>
    /// Cate cuvinte (~25 s de RTTY) inaintea unui CQ conteaza ca "statia de pe rand inca se aude": atunci un alt indicativ
    /// o inlocuieste doar dat de doua ori (in chemare sau in doua chemari).
    /// </summary>
    public const int HeardWords = 30;

    /// <summary>
    /// Cat de la sfarsitul textului (~25 s de RTTY) trebuie sa mai apara indicativul ca statia sa fie tot acolo: un
    /// run tine frecventa si isi da indicativul la fiecare QSO.
    /// </summary>
    public const int StaleTail = 150;

    /// <summary>Cat text (~50 s) fara indicativ si fara altul in loc pana randul ramane fara indicativ.</summary>
    public const int GoneTail = 300;

    /// <summary>Cat text (~1 minut) se numara aparitiile indicativului pentru candidatul "doar al randului".</summary>
    public const int RepeatTail = 360;

    /// <summary>De cate ori trebuie sa apara indicativul (nu ca al celui lucrat) pentru candidatul "doar al randului".</summary>
    public const int MinRepeats = 3;

    /// <summary>Candidatul vine din repetari (nu din TU X CQ): pleaca daca indicativul apare si pe alt rand.</summary>
    public bool FromRepeats { get; private set; }

    /// <summary>
    /// Reciteste textul statiei; true daca s-a schimbat indicativul sau nivelul lui. <paramref name="elsewhere"/>: indicativul
    /// apare si in textul recent al altei statii din banda (un corespondent raspunde mai multor statii; cel care cheama
    /// isi da indicativul doar pe frecventa lui); null = fara candidatul "doar al randului".
    /// </summary>
    public bool Update(string text, Func<string, CallWord?> recognize, Func<string, bool>? elsewhere = null)
    {
        bool changed = Apply(text, recognize, elsewhere);
        if (changed) FromRepeats = false;
        if (elsewhere == null) return changed;
        // candidatul din repetari, auzit acum si pe alt rand: era un corespondent
        if (FromRepeats && Level == RunnerCallLevel.Candidate && elsewhere(Call)) { Reset(); changed = true; }
        if (Level == RunnerCallLevel.None && Repeated(text, recognize, elsewhere) is { } w)
        {
            Call = w.Call;
            Known = w.Known;
            Level = RunnerCallLevel.Candidate;
            FromRepeats = true;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Indicativul dat de cel putin <see cref="MinRepeats"/> ori in ultimul minut, nu ca al celui lucrat (urmat de raport,
    /// dupa DE) si pe niciun alt rand; null daca nu e unul singur clar.
    /// </summary>
    private static CallWord? Repeated(string text, Func<string, CallWord?> recognize, Func<string, bool> elsewhere)
    {
        if (text.Length > RepeatTail) text = text[^RepeatTail..];
        var (words, _) = Tokens(text);
        var count = new Dictionary<string, (CallWord Word, int N)>(StringComparer.Ordinal);
        for (int i = 0; i < words.Length; i++)
        {
            if (CallAt(words, i, recognize) is not { } x) continue;
            if (i > 0 && words[i - 1] == "DE") continue;                                   // DE DL1ABC: asa cheama corespondentul
            if (i + 1 < words.Length && PileupTracker.IsReport(words[i + 1])) continue;    // DL1ABC 599: cel lucrat
            count[x.Call] = (x, count.TryGetValue(x.Call, out var c) ? c.N + 1 : 1);
        }
        var best = count.Values.Where(c => c.N >= MinRepeats).OrderByDescending(c => c.N).ToList();
        if (best.Count == 0 || best.Count > 1 && best[1].N == best[0].N) return null;
        return elsewhere(best[0].Word.Call) ? null : best[0].Word;
    }

    private bool Apply(string text, Func<string, CallWord?> recognize, Func<string, bool>? elsewhere)
    {
        var (words, _) = Tokens(text);
        var events = Events(text, recognize);
        // statia de pe rand se aude acum pe alt rand: a facut QSY, nu mai tine frecventa asta
        bool Moved(string c) => elsewhere != null && c.Length > 0 && elsewhere(c);
        var (call, known, level, pending) = Fold(events, words, Moved);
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
            // statia sigura inca se aude: un CQ citit o data (din zgomot, inaintea unui corespondent) n-o muta
            if (Level == RunnerCallLevel.Confirmed && !Strong(events, call) && !Moved(Call)) return false;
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
        FromRepeats = false;
        Call = "";
        Known = false;
        Level = RunnerCallLevel.None;
    }

    /// <summary>Rezultatul regulilor pe evenimentele din text, in ordine, pornind de la zero.</summary>
    private static (string Call, bool Known, RunnerCallLevel Level, CallWord? Pending) Fold(List<Event> events, string[] words, Func<string, bool> moved)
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
                // si unul sigur, cat timp statia de pe rand inca se aude (aici, nu mutata pe alt rand), trebuie dat de doua ori
                if (level == RunnerCallLevel.Confirmed && x != call && Heard(words, call, e.Pos) && !moved(call) && !e.Repeated && !SeenTwice(events, e)) continue;
                call = x;
                cqs = 1;
            }
            known = e.Word.Known;
            level = known || cqs >= 2 || tu.Contains(x) ? RunnerCallLevel.Confirmed : RunnerCallLevel.Unconfirmed;
            if (pending?.Call == call) pending = null;
        }
        return (call, known, level, pending);
    }

    /// <summary>Indicativul apare in cele <see cref="HeardWords"/> cuvinte dinaintea pozitiei sau oriunde dupa ea.</summary>
    private static bool Heard(string[] words, string call, int pos)
    {
        for (int i = Math.Max(0, pos - HeardWords); i < words.Length; i++)
            if (i != pos && words[i] == call) return true;
        return false;
    }

    /// <summary>"CQ X X", doua chemari "CQ ... X" sau "TU X CQ" urmat de "CQ ... X", in text.</summary>
    private static bool Strong(List<Event> events, string call) =>
        events.Any(e => e.Kind == Kind.Cq && e.Word.Call == call && e.Repeated) ||
        events.Any(e => e.Kind == Kind.Tu && e.Word.Call == call) ||
        events.Count(e => e.Kind == Kind.Cq && e.Word.Call == call) >= 2;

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
        CallWord? Call(int i) => CallAt(words, i, recognize);
        bool Same(int i, int j) => j >= 0 && j < words.Length && seg[j] == seg[i];
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            // CQ / TEST dupa un indicativ ("TU X CQ", "TEST X X CQ"): sfarsitul emisiei, nu o chemare cu indicativ dupa
            var before = i > 0 && Same(i, i - 1) ? Call(i - 1) : null;
            if (before == null && IsCq(words, seg, i, recognize))
            {
                // dupa CQ: cuvinte fara cifre (TEST, DE, numele concursului) sau stricate de zgomot, apoi indicativul
                int j = i + 1, fillers = 0;
                while (Same(i, j) && fillers < MaxFillers && Call(j) == null && Filler(words[j])) { j++; fillers++; }
                // "CQ CQ X": acelasi X din ambele CQ-uri e o singura chemare
                if (Same(i, j) && Call(j) is { } x && (events.Count == 0 || events[^1].Pos != j))
                    events.Add(new Event(Kind.Cq, x, j, Same(i, j + 1) && Call(j + 1) is { } y && y.Call == x.Call));
            }
            else if (w is "CQ" or "TEST" && before is { } x)
            {
                // "TU X CQ", "TU X X TEST", "TU DL1ABC X TEST", "QSL TU X TEST": indicativul dinaintea CQ / TEST-ului,
                // cu TU mai devreme in aceeasi emisie (cel dintre TU si el e cel lucrat)
                int k = i - 1;
                if (Same(i, k - 1) && words[k - 1] == words[k]) k--;
                for (int j = k - 1; j >= 0 && j >= k - 3 && Same(i, j); j--)
                    if (words[j] == "TU") { events.Add(new Event(Kind.Tu, x, i - 1)); break; }
            }
        }
        return events;
    }

    /// <summary>
    /// CQ, si stricat de zgomot: "CQCT", "CQ1I" (CQ lipit de 1-2 caractere), "Q TEST" / "C TEST" (o litera pierduta, cu
    /// TEST dupa ea).
    /// </summary>
    private static bool IsCq(string[] words, int[] seg, int i, Func<string, CallWord?> recognize)
    {
        string w = words[i];
        if (w == "CQ") return true;
        // CQ e si prefixul Portugaliei: "CQ1I" e CQ stricat daca nu e un indicativ cunoscut (CQ7A din MASTER.SCP ramane)
        if (w.Length is 3 or 4 && w.StartsWith("CQ", StringComparison.Ordinal) && CallAt(words, i, recognize) is not { Known: true }) return true;
        return w is "Q" or "C" && i + 1 < words.Length && seg[i + 1] == seg[i] && IsTest(words[i + 1]);
    }

    private static bool IsTest(string w) => w is "TEST" or "TES" or "TST" or "EST";

    /// <summary>Intre CQ si indicativ: un cuvant fara cifre sau unul scurt stricat ("D-3", "1I").</summary>
    private static bool Filler(string w) => !PileupTracker.IsReport(w) && (!w.Any(char.IsDigit) || w.Length <= 3);

    /// <summary>Cuvantul <paramref name="i"/> ca indicativ (cu litere si cifre), sau null.</summary>
    private static CallWord? CallAt(string[] words, int i, Func<string, CallWord?> recognize)
    {
        if (i < 0 || i >= words.Length) return null;
        string w = words[i];
        if (w.Length < 3 || !w.Any(char.IsDigit) || !w.Any(char.IsLetter)) return null;
        try { return recognize(w); }
        catch (Exception) { return null; }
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
