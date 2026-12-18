namespace RttyDecoder.Core.Skimmer;

/// <summary>
/// Un cuvant decodat care seamana cu indicativul propriu: DX-ul (semnal la limita) a scris YO9UA sau YO9VAE in loc de
/// YO9VA - ori el a receptionat gresit, ori noi decodam gresit. Oricum, probabil te cheama pe tine.
/// </summary>
public static class CallLikeness
{
    /// <summary>
    /// Exact indicativul propriu, sau cu o litera schimbata, lipsa sau in plus (doua la indicativele de 8 caractere
    /// sau mai lungi). Fara diferenta intre litere mari si mici; cuvintele sub 3 caractere nu conteaza.
    /// </summary>
    public static bool Near(string word, string myCall)
    {
        if (word.Length < 3 || myCall.Length < 3) return false;
        int max = myCall.Length >= 8 ? 2 : 1;
        if (Math.Abs(word.Length - myCall.Length) > max) return false;
        return Distance(word.ToUpperInvariant(), myCall.ToUpperInvariant(), max) <= max;
    }

    /// <summary>Distanta Levenshtein, oprita devreme peste <paramref name="max"/>.</summary>
    private static int Distance(string a, string b, int max)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int best = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                best = Math.Min(best, cur[j]);
            }
            if (best > max) return max + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
