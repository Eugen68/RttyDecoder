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

    private void OnGainDown(object sender, RoutedEventArgs e) => _vm.GainReductionDb--;

    private void OnGainUp(object sender, RoutedEventArgs e) => _vm.GainReductionDb++;

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
