using System.Windows;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>Setarile receptorului SDR al skimmer-ului (Setari > SDR...), aplicate imediat prin modelul ferestrei.</summary>
public partial class SdrSettingsWindow : Window
{
    private readonly SkimmerViewModel _vm;

    public SdrSettingsWindow(SkimmerViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        SourceBox.ItemsSource = new[]
        {
            new KeyValuePair<SkimmerSourceKind, string>(SkimmerSourceKind.Rsp, "SDRplay RSP direct (SDRplay API)"),
            new KeyValuePair<SkimmerSourceKind, string>(SkimmerSourceKind.Hpsdr, "TRX-duo / Red Pitaya / HPSDR (retea)"),
            new KeyValuePair<SkimmerSourceKind, string>(SkimmerSourceKind.SoundCard, "Cablu virtual / placa de sunet (IQ stereo)"),
            new KeyValuePair<SkimmerSourceKind, string>(SkimmerSourceKind.Wav, "Fisier WAV IQ"),
        };
        DataContext = vm;
    }

    /// <summary>
    /// Cauta: receptoarele HPSDR din retea (raspund doar cele cu aplicatia HPSDR pornita). Unul singur: adresa lui intra in
    /// casuta. Mai multe: un meniu cu ele (TRX-duo primele).
    /// </summary>
    private async void OnHpsdrSearch(object sender, RoutedEventArgs e)
    {
        SearchButton.IsEnabled = false;
        SearchResult.Text = "caut...";
        try
        {
            var found = await Task.Run(() => HamSdr.HpsdrIqSource.Discover("", 1500));
            found.Sort((a, b) => (b.Kind.StartsWith("TRX-duo", StringComparison.Ordinal) ? 1 : 0) - (a.Kind.StartsWith("TRX-duo", StringComparison.Ordinal) ? 1 : 0));
            if (found.Count == 0)
            {
                SearchResult.Text = "niciun receptor gasit: porneste pe TRX-duo aplicatia SDR receiver compatible with HPSDR, sau scrie adresa de mana";
                return;
            }
            if (found.Count == 1) { Choose(found[0]); return; }
            SearchResult.Text = $"{found.Count} receptoare: alege";
            var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = SearchButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var d in found)
            {
                var item = new System.Windows.Controls.MenuItem { Header = $"{d.Name}  ·  MAC {d.Mac}" + (d.Busy ? "  ·  ocupat" : "") };
                item.Click += (_, _) => Choose(d);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            SearchResult.Text = "cautarea nu merge: " + ex.Message;
        }
        finally
        {
            SearchButton.IsEnabled = true;
        }
    }

    private void Choose(HamSdr.HpsdrDevice d)
    {
        _vm.HpsdrHost = d.Address.ToString();
        SearchResult.Text = $"{d.Kind}, protocolul {d.Protocol}" + (d.Busy ? ", ocupat de alt program" : "");
    }

    private void OnGainDown(object sender, RoutedEventArgs e) => _vm.GainReductionDb--;

    private void OnGainUp(object sender, RoutedEventArgs e) => _vm.GainReductionDb++;

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
