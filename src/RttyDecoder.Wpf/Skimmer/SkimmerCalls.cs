using HamCallsign;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Cuvintele textului unei statii din skimmer si recunoasterea indicativelor din ele. Regulile dupa care se alege
/// indicativul statiei care cheama sunt in <see cref="RunnerCall"/>.
/// </summary>
public static class SkimmerCalls
{
    private static readonly char[] Separators = [' ', '\r', '\n', '\t'];

    public static string[] Words(string text) =>
        text.ToUpperInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Cuvantul ca indicativ pentru <see cref="RunnerCall"/>: null daca nu e indicativ, e indicativul propriu sau e
    /// mult mai lung decat indicativul gasit in el (zgomot lipit).
    /// </summary>
    public static CallWord? Word(string w, Func<string, CallsignMatch?> recognize)
    {
        var m = recognize(w);
        if (m == null || m.Status == CallsignStatus.Own || m.Length < w.Length - 2) return null;
        return new CallWord(m.Callsign.Full, m.Status == CallsignStatus.Known);
    }

    /// <summary>Statia cheama CQ (in ultimele <paramref name="tail"/> caractere): "CQ" ca un cuvant.</summary>
    public static bool IsCalling(string text, int tail = 160)
    {
        if (text.Length > tail) text = text[^tail..];
        foreach (var w in Words(text)) if (w == "CQ") return true;
        return false;
    }
}
