using System.Windows;
using HamContest;

namespace RttyDecoder.Wpf.Contest;

/// <summary>"Concurs al meu": schimbul, dublele si numele Cabrillo ale unui concurs care nu e in lista.</summary>
public partial class CustomContestWindow : Window
{
    private readonly Func<ContestDefinition, bool> _save;

    /// <param name="existing">Un concurs propriu de modificat; null = concurs nou.</param>
    /// <param name="save">Salveaza definitia; false = eroare (fereastra ramane deschisa).</param>
    public CustomContestWindow(ContestDefinition? existing, Func<ContestDefinition, bool> save)
    {
        InitializeComponent();
        _save = save;
        if (existing != null)
        {
            var fields = existing.Received[^1].Fields;
            NameBox.Text = existing.Name; CabrilloBox.Text = existing.CabrilloName; SentBox.Text = existing.SentExchange;
            SerialBox.IsChecked = existing.SendsSerial;
            ReportBox.IsChecked = fields.Any(f => f.Field == ContestField.Report);
            NrBox.IsChecked = fields.Any(f => f.Field == ContestField.Serial);
            NameFieldBox.IsChecked = fields.Any(f => f.Field == ContestField.Name);
            ExchangeBox.Text = fields.FirstOrDefault(f => f.Field == ContestField.Exchange)?.Label ?? "";
            DupeContestBox.IsChecked = existing.Dupe == DupeScope.Contest;
            DxccBox.IsChecked = existing.Multipliers.Any(m => m.Kind == MultiplierKind.Dxcc);
        }
        Loaded += (_, _) => NameBox.Focus();
    }

    /// <summary>Identificatorul (numele fisierului) din numele concursului: litere, cifre si '-'.</summary>
    public static string IdFor(string name)
    {
        string normalized = name.Trim().ToUpperInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var chars = normalized.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        string id = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return id.Length > 40 ? id[..40].TrimEnd('-') : id;
    }

    /// <summary>Definitia din campurile ferestrei; arunca o eroare de citit pentru campuri lipsa.</summary>
    public ContestDefinition Build()
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0) throw new ArgumentException("Completati numele concursului.");
        string id = IdFor(name);
        if (id.Length == 0) throw new ArgumentException("Numele concursului trebuie sa contina litere sau cifre.");
        string cabrillo = CabrilloBox.Text.Trim().Replace(' ', '-');
        if (cabrillo.Length == 0) cabrillo = id;
        bool report = ReportBox.IsChecked == true, nr = NrBox.IsChecked == true, named = NameFieldBox.IsChecked == true;
        if (!report && !nr && !named && ExchangeBox.Text.Trim().Length == 0) throw new ArgumentException("Alegeti cel putin un camp primit.");
        try
        {
            return ContestCatalog.Custom(id, name, cabrillo, SerialBox.IsChecked == true, SentBox.Text, report, nr, ExchangeBox.Text, named,
                DupeContestBox.IsChecked == true ? DupeScope.Contest : DupeScope.Band, DxccBox.IsChecked == true);
        }
        catch (System.IO.InvalidDataException error) { throw new ArgumentException("Definitie invalida: " + error.Message); }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        ContestDefinition definition;
        try { definition = Build(); }
        catch (ArgumentException error) { MessageBox.Show(this, error.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (_save(definition)) DialogResult = true;
    }
}
