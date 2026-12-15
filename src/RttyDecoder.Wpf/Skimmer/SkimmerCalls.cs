using HamCallsign;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Indicativul unei statii din skimmer, din textul ei decodat. Textul unei statii contine si indicativele celor
/// cu care lucreaza ("YO9VA DE W1AW", "DL1ABC 599 012"), deci nu e de ajuns primul indicativ gasit:
/// <list type="bullet">
/// <item>langa CQ / TEST / QRZ ("CQ TEST DE W1AW W1AW", "TEST W1AW W1AW TEST", "TU W1AW QRZ?"): cel care face run;</item>
/// <item>dupa DE sau repetat fara CQ in jur ("DE DL1ABC DL1ABC K"): asa cheama si un corespondent, deci conteaza putin;</item>
/// <item>urmat de un raport (599, 5NN) sau de TU ("DL1ABC TU 599 012"): e corespondentul, nu statia;</item>
/// <item>cunoscut (MASTER.SCP / LoTW) inainte de cel doar cu forma de indicativ; propriul indicativ niciodata.</item>
/// </list>
/// </summary>
public static class SkimmerCalls
{
    /// <summary>Scor peste care indicativul e considerat sigur (nu se mai schimba cu unul mai slab).</summary>
    public const int Sure = 25;

    /// <summary>Scorul unei aparitii langa CQ / TEST / QRZ (sau cu scor negativ) se inmulteste cu atat...</summary>
    private const int CqWeight = 5;
    /// <summary>
    /// ...iar al uneia fara CQ in jur, cu atat: intr-un pile-up corespondentii isi repeta indicativul de multe ori
    /// ("DE PW2D PW2D K", "PW2D PW2D PW2D"), dar fara CQ; repetarile lor nu trebuie sa intreaca run-ul.
    /// </summary>
    private const int PlainWeight = 2;

    public readonly record struct Pick(CallsignMatch Match, int Score);

    private static readonly char[] Separators = [' ', '\r', '\n', '\t'];

    public static string[] Words(string text) =>
        text.ToUpperInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Cuvintele si emisia fiecaruia: emisiile se despart prin CR / LF (macro-urile de concurs incep cu ele). Fara
    /// granita "TU I4DZ CQ" s-ar lipi de "SP5TWA SP5TWA" de dupa, si CQ-ul run-ului ar parea al corespondentului.
    /// </summary>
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

    /// <summary>Cel mai probabil indicativ al statiei care emite, sau null.</summary>
    public static Pick? Best(string text, Func<string, CallsignMatch?> recognize)
    {
        var (words, seg) = Tokens(text);
        var scores = new Dictionary<string, (CallsignMatch Match, int Score, int Last)>(StringComparer.Ordinal);
        for (int i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.Length < 3 || w is "CQ" or "DE" or "TEST" or "QRZ" or "TU" or "599" or "5NN") continue;
            CallsignMatch? m;
            try { m = recognize(w); }
            catch (Exception) { continue; }
            if (m == null || m.Status == CallsignStatus.Own) continue;
            // un cuvant mult mai lung decat indicativul (zgomot lipit) nu se ia in seama
            if (m.Length < w.Length - 2) continue;
            int score = 1 + (m.Status == CallsignStatus.Known ? 2 : 0);
            string prev = i > 0 ? words[i - 1] : "", next = i + 1 < words.Length ? words[i + 1] : "";
            // CQ / TEST / QRZ in aceeasi emisie (cateva cuvinte in jur): statia care face run
            bool cq = false;
            for (int k = Math.Max(0, i - 2); k < Math.Min(words.Length, i + 2) && !cq; k++) cq = seg[k] == seg[i] && IsCq(words[k]);
            if (prev == "DE") score += cq ? 4 : 1;   // "DE DL1ABC DL1ABC K" fara CQ: si un corespondent cheama asa
            if (IsCq(prev)) score += 3;
            if (IsCq(next)) score += 3;              // TEST W1AW W1AW TEST, TU W1AW CQ, TU W1AW QRZ?
            if ((prev == w || next == w) && cq) score += 2;
            if (IsReport(next) || next == "TU" && prev != "DE") score -= 3;   // "DL1ABC TU 599": corespondentul
            score *= cq || score <= 0 ? CqWeight : PlainWeight;
            string key = m.Callsign.Full;
            if (scores.TryGetValue(key, out var old)) scores[key] = (m, old.Score + score, i);
            else scores[key] = (m, score, i);
        }
        Pick? best = null;
        int bestLast = -1;
        foreach (var (m, score, last) in scores.Values)
        {
            if (score <= 0) continue;
            if (best is not { } b || score > b.Score || score == b.Score && last > bestLast)
            {
                best = new Pick(m, score);
                bestLast = last;
            }
        }
        return best;
    }

    /// <summary>Cat de la sfarsitul textului se cauta un run nou pe aceeasi frecventa (~25 s de RTTY).</summary>
    public const int HandoverTail = 150;

    /// <summary>
    /// Alt run pe frecventa: in ultimele <see cref="HandoverTail"/> caractere, cel mai nou indicativ dat ca run
    /// ("CQ TEST DE X", "TEST X X TEST", "TU X QRZ?", in aceeasi emisie) nu e <paramref name="current"/>, iar
    /// <paramref name="current"/> nu mai apare asa dupa el. Indicativul vechi are scor mare din tot textul (minute de
    /// run), deci fara asta ar ramane pana iese din text. Noul trebuie sa fie cunoscut (MASTER.SCP / LoTW) sau dat
    /// asa de doua ori, si tot el sa fie cel mai probabil in coada textului. Null: ramane cum e.
    /// </summary>
    public static Pick? Handover(string text, string current, Func<string, CallsignMatch?> recognize)
    {
        if (text.Length > HandoverTail) text = text[^HandoverTail..];
        var (words, seg) = Tokens(text);
        var last = new Dictionary<string, (CallsignMatch Match, int Last, int Count)>(StringComparer.Ordinal);
        for (int i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.Length < 3 || w is "CQ" or "DE" or "TEST" or "QRZ" or "TU" or "599" or "5NN" || !IsRunner(words, seg, i)) continue;
            CallsignMatch? m;
            try { m = recognize(w); }
            catch (Exception) { continue; }
            if (m == null || m.Status == CallsignStatus.Own || m.Length < w.Length - 2) continue;
            string key = m.Callsign.Full;
            last[key] = (m, i, last.TryGetValue(key, out var o) ? o.Count + 1 : 1);
        }
        string? newest = null;
        int newestAt = -1;
        foreach (var (key, v) in last)
            if ((v.Match.Status == CallsignStatus.Known || v.Count >= 2) && v.Last > newestAt) { newest = key; newestAt = v.Last; }
        if (newest == null || newest == current) return null;
        if (last.TryGetValue(current, out var cur) && cur.Last > newestAt) return null;
        return Best(text, recognize) is { } tail && tail.Match.Callsign.Full == newest ? tail : null;
    }

    /// <summary>Indicativul dat ca run, in aceeasi emisie: X CQ / X TEST / X QRZ?, CQ X, TEST X, CQ TEST DE X, CQ X X.</summary>
    private static bool IsRunner(string[] words, int[] seg, int i)
    {
        bool Same(int j) => j >= 0 && j < words.Length && seg[j] == seg[i];
        string prev = i > 0 ? words[i - 1] : "", next = i + 1 < words.Length ? words[i + 1] : "";
        if (Same(i + 1) && IsCq(next)) return true;
        if (Same(i - 1) && prev is "CQ" or "TEST") return true;
        if (Same(i - 1) && prev == "DE")
            for (int j = Math.Max(0, i - 3); j < i - 1; j++) if (Same(j) && words[j] is "CQ" or "TEST") return true;
        if (Same(i - 1) && prev == words[i] && Same(i - 2) &&
            (words[i - 2] is "CQ" or "TEST" || words[i - 2] == "DE" && Same(i - 3) && words[i - 3] is "CQ" or "TEST")) return true;
        return false;
    }

    /// <summary>Statia cheama CQ (in ultimele <paramref name="tail"/> caractere): "CQ" ca un cuvant.</summary>
    public static bool IsCalling(string text, int tail = 160)
    {
        if (text.Length > tail) text = text[^tail..];
        foreach (var w in Words(text)) if (w == "CQ") return true;
        return false;
    }

    private static bool IsCq(string w) => w is "CQ" or "TEST" or "QRZ" or "QRZ?";

    private static bool IsReport(string w) =>
        w is "599" or "5NN" or "59" or "579" or "589" or "569" || w.StartsWith("599", StringComparison.Ordinal) || w.StartsWith("5NN", StringComparison.Ordinal);
}
