using System.Globalization;

namespace RttyDecoder.Core.Logging;

/// <summary>
/// Datele statiei proprii (Setari > Statia mea si loggere): in macro-uri ({GRID}, {QTH}, {NAME}, {CQZ}, {ITUZ},
/// {JUD}) si in QSO-urile trimise logger-ului (MY_GRIDSQUARE, MY_CITY, MY_NAME, MY_CQ_ZONE, MY_ITU_ZONE, MY_CNTY).
/// Indicativul propriu e separat (<c>MyCall</c>), ca pana acum.
/// </summary>
public sealed class MyStation
{
    /// <summary>Locatorul Maidenhead (KN35, KN35DQ).</summary>
    public string Grid { get; set; } = "";

    /// <summary>Localitatea.</summary>
    public string Qth { get; set; } = "";

    /// <summary>Numele operatorului.</summary>
    public string Name { get; set; } = "";

    /// <summary>Zona CQ (1-40); 0 = necompletata.</summary>
    public int CqZone { get; set; }

    /// <summary>Zona ITU (1-90); 0 = necompletata.</summary>
    public int ItuZone { get; set; }

    /// <summary>Judetul (prescurtarea din concursurile YO: BC, IS, B...).</summary>
    public string County { get; set; } = "";

    /// <summary>Variabilele de macro ale statiei si ce inseamna (pentru ajutor si tooltip-uri).</summary>
    public static readonly IReadOnlyList<(string Token, string Meaning)> Tokens =
    [
        ("{GRID}", "locatorul"), ("{QTH}", "localitatea"), ("{NAME}", "numele operatorului"),
        ("{CQZ}", "zona CQ"), ("{ITUZ}", "zona ITU"), ("{JUD}", "judetul"),
    ];

    /// <summary>Valoarea unei variabile (fara acolade, litere mari); null daca nu e a statiei.</summary>
    public string? Value(string key) => key.ToUpperInvariant() switch
    {
        "GRID" => Grid.Trim().ToUpperInvariant(),
        "QTH" => Qth.Trim().ToUpperInvariant(),
        "NAME" => Name.Trim().ToUpperInvariant(),
        "CQZ" => CqZone > 0 ? CqZone.ToString("D2", CultureInfo.InvariantCulture) : "",
        "ITUZ" => ItuZone > 0 ? ItuZone.ToString("D2", CultureInfo.InvariantCulture) : "",
        "JUD" => County.Trim().ToUpperInvariant(),
        _ => null,
    };

    /// <summary>Inlocuieste variabilele statiei in <paramref name="text"/>; <paramref name="missing"/>: cele necompletate.</summary>
    public string Expand(string text, out List<string> missing)
    {
        missing = [];
        foreach (var (token, meaning) in Tokens)
        {
            if (!text.Contains(token, StringComparison.OrdinalIgnoreCase)) continue;
            string value = Value(token[1..^1])!;
            if (value.Length == 0) { missing.Add($"{token}: {meaning}"); continue; }
            text = text.Replace(token, value, StringComparison.OrdinalIgnoreCase);
        }
        return text;
    }

    /// <summary>Campurile ADIF ale statiei proprii (doar cele completate).</summary>
    public IEnumerable<(string Key, string Value)> AdifFields()
    {
        if (Grid.Trim().Length > 0) yield return ("MY_GRIDSQUARE", Grid.Trim().ToUpperInvariant());
        if (Qth.Trim().Length > 0) yield return ("MY_CITY", Qth.Trim());
        if (Name.Trim().Length > 0) yield return ("MY_NAME", Name.Trim());
        if (CqZone > 0) yield return ("MY_CQ_ZONE", CqZone.ToString(CultureInfo.InvariantCulture));
        if (ItuZone > 0) yield return ("MY_ITU_ZONE", ItuZone.ToString(CultureInfo.InvariantCulture));
        if (County.Trim().Length > 0) yield return ("MY_CNTY", County.Trim().ToUpperInvariant());
    }

    /// <summary>Locator valid: 4, 6 sau 8 caractere (AA00, AA00aa, AA00aa00); gol e si el valid.</summary>
    public static bool IsGrid(string grid)
    {
        string g = grid.Trim().ToUpperInvariant();
        if (g.Length == 0) return true;
        if (g.Length is not (4 or 6 or 8)) return false;
        bool ok = g[0] is >= 'A' and <= 'R' && g[1] is >= 'A' and <= 'R' && char.IsAsciiDigit(g[2]) && char.IsAsciiDigit(g[3]);
        if (g.Length >= 6) ok &= g[4] is >= 'A' and <= 'X' && g[5] is >= 'A' and <= 'X';
        if (g.Length == 8) ok &= char.IsAsciiDigit(g[6]) && char.IsAsciiDigit(g[7]);
        return ok;
    }

    public MyStation Clone() => (MyStation)MemberwiseClone();
}
