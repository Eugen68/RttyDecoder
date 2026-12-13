using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Fereastra separata a skimmer-ului: se deschide din meniu doar cand e nevoie, iar receptorul SDR se deschide
/// doar la PORNESTE. Decodorul principal lucreaza independent, cu sau fara ea.
/// </summary>
public partial class SkimmerWindow : Window
{
    private readonly SkimmerViewModel _vm;

    public SkimmerWindow(SkimmerViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        KeepAboveItem.IsChecked = vm.Settings.KeepAboveDecoder;
        UpdateSourceItems();
        vm.SpectrumUpdated += OnSpectrum;
        vm.RowsChanged += OnRowsChanged;
        Band.FrequencyClicked += OnBandClick;
        Band.SetRows(vm.Rows);
        Closed += (_, _) =>
        {
            vm.SpectrumUpdated -= OnSpectrum;
            vm.RowsChanged -= OnRowsChanged;
        };
    }

    /// <summary>"Deasupra decodorului" schimbat: gazda pune / scoate fereastra principala ca Owner.</summary>
    public event EventHandler? KeepAboveDecoderChanged;

    /// <summary>Ajutorul skimmer-ului (gazda deschide subiectul).</summary>
    public event Action<string>? HelpRequested;

    public bool KeepAboveDecoder
    {
        get => KeepAboveItem.IsChecked;
        set => KeepAboveItem.IsChecked = value;
    }

    private void OnKeepAboveChanged(object sender, RoutedEventArgs e)
    {
        _vm.Settings.KeepAboveDecoder = KeepAboveItem.IsChecked;
        KeepAboveDecoderChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSpectrum(float[] row, long center, int rate)
    {
        Band.AddSpectrum(row, center, rate);
        Band.SetDecoderMark(_vm.DecoderMarkRfHz);
    }

    private void OnRowsChanged() => Band.SetRows(_vm.Rows);

    private void OnBandClick(double hz, int clicks)
    {
        // o statie la cel mult ~1,5 pixeli de etichete sau 150 Hz
        double tolerance = Math.Max(150, Band.SpanHz / Math.Max(1, Band.ActualWidth) * 12);
        if (_vm.Nearest(hz, tolerance) is not { } row) return;
        Grid.SelectedItem = row;
        Grid.ScrollIntoView(row);
        if (clicks >= 2) _vm.Qsy(row);
    }

    private SkimmerRow? Selected => Grid.SelectedItem as SkimmerRow;

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<DataGridRow>(d) is { Item: SkimmerRow row }) _vm.Qsy(row);
    }

    private void OnRowRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<DataGridRow>(d) is { } row) row.IsSelected = true;
    }

    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        var row = Selected;
        QsyItem.IsEnabled = row != null;
        QrzItem.IsEnabled = row?.Callsign != null;
        CopyItem.IsEnabled = row?.Call.Length > 0;
        CopyTextItem.IsEnabled = row?.Text.Length > 0;
    }

    private void OnQsy(object sender, RoutedEventArgs e) => _vm.Qsy(Selected);

    private void OnQrz(object sender, RoutedEventArgs e) => _vm.OpenQrz(Selected);

    private void OnCopy(object sender, RoutedEventArgs e) => Copy(Selected?.Call);

    private void OnCopyText(object sender, RoutedEventArgs e) => Copy(Selected?.Station.Text);

    private void Copy(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); _vm.Message = "Copiat in clipboard."; }
        catch { /* clipboard ocupat */ }
    }

    private void OnSourceRsp(object sender, RoutedEventArgs e)
    {
        _vm.Source = SkimmerSourceKind.Rsp;
        UpdateSourceItems();
    }

    private void OnSourceWav(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "WAV IQ (*.wav)|*.wav|Toate fisierele|*.*", Title = "WAV IQ (stereo: I stanga, Q dreapta)" };
        if (dialog.ShowDialog(this) == true)
        {
            _vm.WavPath = dialog.FileName;
            _vm.Source = SkimmerSourceKind.Wav;
            _vm.Message = "WAV IQ ales: scrie centrul (kHz) la care a fost inregistrat, apoi PORNESTE.";
        }
        UpdateSourceItems();
    }

    private void UpdateSourceItems()
    {
        SourceRspItem.IsChecked = _vm.Source == SkimmerSourceKind.Rsp;
        SourceWavItem.IsChecked = _vm.Source == SkimmerSourceKind.Wav;
    }

    private void OnHelp(object sender, RoutedEventArgs e) => HelpRequested?.Invoke("12-skimmer");

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
