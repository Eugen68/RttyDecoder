using HamContest;
using HamContest.Udc;

namespace RttyDecoder.Wpf.Contest;

/// <summary>
/// Campurile primite pe care le cere definitia UDC: ce se vede in formular (EntryWindowInfo, plus campurile
/// obligatorii din verificarile schimbului) si unde merge un cuvant preluat din text.
/// </summary>
public sealed partial class ContestViewModel
{
    /// <summary>Un camp primit din formular.</summary>
    internal enum ReceivedField { Report, Serial, Exchange, Name, Misc, Section, Grid, Comment }

    private IReadOnlyList<ReceivedField>? _fields;

    /// <summary>
    /// Campurile primite ale concursului, in ordinea din fereastra N1MM (EntryWindowInfo), apoi cele obligatorii
    /// care lipsesc de acolo. Null = fara sesiune sau definitie fara EntryWindowInfo (se arata tot).
    /// </summary>
    internal IReadOnlyList<ReceivedField>? Fields => _fields;

    internal static IReadOnlyList<ReceivedField>? FieldsOf(UdcContestRules rules, StationInfo own)
    {
        // fara EntryWindowInfo definitia nu spune ce camp arata N1MM: se arata tot, ca pana acum
        if (rules.EntryFields.IsEmpty) return null;
        var list = new List<ReceivedField>();
        void Add(ReceivedField f) { if (!list.Contains(f)) list.Add(f); }
        foreach (var f in rules.EntryFields)
            if (FromName(f.Name) is { } field) Add(field);
        // campurile obligatorii: o legatura cu schimbul primit gol arata ce cere definitia
        var probe = new Qso
        {
            Time = DateTimeOffset.UtcNow, FrequencyHz = 14_080_000, Mode = ContactMode.RTTY, Station = new("K1ABC"),
            Sent = new() { Serial = rules.UsesSerialNumbers ? 1 : null },
            Received = new() { Report = "" },
        };
        try
        {
            foreach (var issue in rules.Validate(probe, own))
                if (FromName(issue.Field) is { } field) Add(field);
        }
        catch (Exception) { /* definitia nu se poate verifica fara date reale: raman campurile din fereastra */ }
        if (rules.UsesSerialNumbers) Add(ReceivedField.Serial);
        return list.Count == 0 ? null : list;
    }

    private static ReceivedField? FromName(string name) => name.ToUpperInvariant() switch
    {
        "RCVTEXT" => ReceivedField.Report,
        "RCVNRTEXT" => ReceivedField.Serial,
        "EXCHANGE1TEXT" => ReceivedField.Exchange,
        "NAMETEXT" => ReceivedField.Name,
        "MISCTEXT" => ReceivedField.Misc,
        "SECTTEXT" or "SECTION" => ReceivedField.Section,
        "GRIDSQUARETEXT" or "RECEIVED.GRID" => ReceivedField.Grid,
        "COMMENTTEXT" => ReceivedField.Comment,
        _ => null,
    };

    private void UpdateFields()
    {
        _fields = _session?.Rules is UdcContestRules rules ? FieldsOf(rules, _session.OwnStation) : null;
        NotifyFields();
    }

    private void NotifyFields()
    {
        foreach (string p in new[] { nameof(ShowReport), nameof(ShowSerial), nameof(ShowExchange), nameof(ShowName), nameof(ShowMisc),
                     nameof(ShowSection), nameof(ShowGrid), nameof(ShowComment), nameof(ShowWpx), nameof(ShowExtra) })
            OnPropertyChanged(p);
    }

    // un camp se vede daca il cere definitia sau daca are deja ceva (QSO corectat dintr-un jurnal mai vechi)
    private bool Shows(ReceivedField field, string value) => _fields == null || _fields.Contains(field) || value.Trim().Length != 0;

    public bool ShowReport => Shows(ReceivedField.Report, Entry.Report);
    public bool ShowSerial => Shows(ReceivedField.Serial, Entry.Serial);
    public bool ShowExchange => Shows(ReceivedField.Exchange, Entry.Exchange);
    public bool ShowName => Shows(ReceivedField.Name, Entry.Name);
    public bool ShowMisc => Shows(ReceivedField.Misc, Entry.Misc);
    public bool ShowSection => Shows(ReceivedField.Section, Entry.Section);
    public bool ShowGrid => Shows(ReceivedField.Grid, Entry.Grid);
    public bool ShowComment => Shows(ReceivedField.Comment, Entry.Comment);

    /// <summary>
    /// Prefixul WPX: doar la concursurile cu prefix in definitie. Nu dupa valoare: la selectarea unui indicativ
    /// prefixul se completeaza singur, deci ar aparea mereu.
    /// </summary>
    public bool ShowWpx => _fields == null
        || _definition?.Text.Contains("WPX", StringComparison.OrdinalIgnoreCase) == true
        || _definition?.Text.Contains("Prefix", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Randul cu schimbul suplimentar are macar un camp de aratat.</summary>
    public bool ShowExtra => ShowName || ShowMisc || ShowSection || ShowGrid || ShowComment || ShowWpx;

    /// <summary>RST primit, de forma 5x9 (599, 579, 589...) sau 5NN.</summary>
    internal static bool IsReport(string w) =>
        w == "5NN" || w.Length == 3 && w[0] == '5' && w[2] == '9' && w[1] is >= '1' and <= '9';

    private static bool LooksLikeGrid(string w) =>
        w.Length is 4 or 6 && char.IsLetter(w[0]) && char.IsLetter(w[1]) && char.IsDigit(w[2]) && char.IsDigit(w[3])
        && (w.Length == 4 || char.IsLetter(w[4]) && char.IsLetter(w[5]));

    private string Value(ReceivedField f) => f switch
    {
        ReceivedField.Report => Entry.Report, ReceivedField.Serial => Entry.Serial, ReceivedField.Exchange => Entry.Exchange,
        ReceivedField.Name => Entry.Name, ReceivedField.Misc => Entry.Misc, ReceivedField.Section => Entry.Section,
        ReceivedField.Grid => Entry.Grid, _ => Entry.Comment,
    };

    private void SetValue(ReceivedField f, string v)
    {
        switch (f)
        {
            case ReceivedField.Report: Entry.Report = v; break;
            case ReceivedField.Serial: Entry.Serial = v; break;
            case ReceivedField.Exchange: Entry.Exchange = v; break;
            case ReceivedField.Name: Entry.Name = v; break;
            case ReceivedField.Misc: Entry.Misc = v; break;
            case ReceivedField.Section: Entry.Section = v; break;
            case ReceivedField.Grid: Entry.Grid = v; break;
            default: Entry.Comment = v; break;
        }
    }

    private static string Label(ReceivedField f) => f switch
    {
        ReceivedField.Report => "RST", ReceivedField.Serial => "Nr.", ReceivedField.Exchange => "schimb", ReceivedField.Name => "nume",
        ReceivedField.Misc => "Misc", ReceivedField.Section => "sectiune", ReceivedField.Grid => "locator", _ => "comentariu",
    };

    /// <summary>Unde se muta cursorul dupa raport: Nr. (daca sunt seriale si e gol), apoi primul camp gol al concursului.</summary>
    internal ReceivedField ReceivedFocus()
    {
        if (ReceivesSerial && Entry.Serial.Trim().Length == 0) return ReceivedField.Serial;
        foreach (var f in _fields ?? new[] { ReceivedField.Exchange })
            if (f is not (ReceivedField.Report or ReceivedField.Serial) && Value(f).Trim().Length == 0) return f;
        return _fields?.FirstOrDefault(f => f is not (ReceivedField.Report or ReceivedField.Serial), ReceivedField.Exchange) ?? ReceivedField.Exchange;
    }

    /// <summary>
    /// Campul in care merge un cuvant preluat din text (nu RST, nu numar cu seriale): primul camp gol din
    /// campurile concursului; locatorul merge in Locator daca concursul il cere. Toate pline: primul, inlocuit.
    /// </summary>
    internal ReceivedField GrabTarget(string w)
    {
        var text = (_fields ?? new[] { ReceivedField.Exchange })
            .Where(f => f is not (ReceivedField.Report or ReceivedField.Serial or ReceivedField.Comment)).ToList();
        if (text.Count == 0) return ReceivedField.Exchange;
        if (LooksLikeGrid(w) && text.Contains(ReceivedField.Grid)) return ReceivedField.Grid;
        var candidates = text.Where(f => f != ReceivedField.Grid || LooksLikeGrid(w)).ToList();
        if (candidates.Count == 0) candidates = text;
        foreach (var f in candidates) if (Value(f).Trim().Length == 0) return f;
        return candidates[0];
    }
}
