using HamCallsign;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Indicativul unei statii din skimmer, din textul ei decodat. Textul unei statii contine si indicativele celor
/// cu care lucreaza ("YO9VA DE W1AW", "DL1ABC 599 012"), deci nu e de ajuns primul indicativ gasit:
/// <list type="bullet">
/// <item>dupa DE, sau imediat dupa CQ / TEST: indicativul celui care emite;</item>
/// <item>repetat imediat ("W1AW W1AW"): cum isi da indicativul cel care cheama;</item>
/// <item>urmat de un raport (599, 5NN): e corespondentul, nu statia;</item>
/// <item>cunoscut (MASTER.SCP / LoTW) inainte de cel doar cu forma de indicativ; propriul indicativ niciodata.</item>
/// </list>
/// </summary>
public static class SkimmerCalls
{
    /// <summary>Scor peste care indicativul e considerat sigur (nu se mai schimba cu unul mai slab).</summary>
    public const int Sure = 5;

    public readonly record struct Pick(CallsignMatch Match, int Score);

    private static readonly char[] Separators = [' ', '\r', '\n', '\t'];

    public static string[] Words(string text) =>
        text.ToUpperInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Cel mai probabil indicativ al statiei care emite, sau null.</summary>
    public static Pick? Best(string text, Func<string, CallsignMatch?> recognize)
    {
        var words = Words(text);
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
            string prev = i > 0 ? words[i - 1] : "";
            if (prev == "DE") score += 4;
            if (prev is "CQ" or "TEST") score += 3;
            if (prev == w || (i + 1 < words.Length && words[i + 1] == w)) score += 2;
            if (i + 1 < words.Length && IsReport(words[i + 1])) score -= 3;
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

    /// <summary>Statia cheama CQ (in ultimele <paramref name="tail"/> caractere): "CQ" ca un cuvant.</summary>
    public static bool IsCalling(string text, int tail = 160)
    {
        if (text.Length > tail) text = text[^tail..];
        foreach (var w in Words(text)) if (w == "CQ") return true;
        return false;
    }

    private static bool IsReport(string w) =>
        w is "599" or "5NN" or "59" or "579" or "589" or "569" || w.StartsWith("599", StringComparison.Ordinal) || w.StartsWith("5NN", StringComparison.Ordinal);
}
