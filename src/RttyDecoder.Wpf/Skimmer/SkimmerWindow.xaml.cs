using System.IO;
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
        Grid.AddHandler(SkimmerTextBlock.WordClickedEvent, new EventHandler<WordClickedEventArgs>(OnWordClicked));
        Band.SegmentResized += (i, low, hz) => { _vm.ResizeSegment(i, low, hz); ShowSegments(); };
        Band.SegmentMoved += (i, lowHz) => { _vm.MoveSegment(i, lowHz); ShowSegments(); };
        Band.SetRows(vm.Rows);
        // filtrele: lista se reface singura cand se schimba Filtered pe un rand
        if (System.Windows.Data.CollectionViewSource.GetDefaultView(vm.Rows) is System.Windows.Data.ListCollectionView view)
        {
            view.Filter = r => r is SkimmerRow { Filtered: false };
            view.IsLiveFiltering = true;
            view.LiveFilteringProperties.Add(nameof(SkimmerRow.Filtered));
        }
        ApplyBandHeight();
        ApplyHideText();
        vm.PropertyChanged += OnVmChanged;
        // inaltimea trasa cu despartitorul se tine minte (doar cu waterfall)
        Band.SizeChanged += (_, _) =>
        {
            if (_vm.ShowWaterfall && Band.ActualHeight >= 140) _vm.Settings.BandHeight = Band.ActualHeight;
        };
        Closed += (_, _) =>
        {
            vm.HoldRows = false;
            vm.CancelSegmentEdit();
            vm.SpectrumUpdated -= OnSpectrum;
            vm.RowsChanged -= OnRowsChanged;
            vm.PropertyChanged -= OnVmChanged;
        };
    }

    /// <summary>"Deasupra decodorului" schimbat: gazda aduce sau nu fereastra peste decodor.</summary>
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
        Band.SetPending(_vm.PendingMarks);
        Band.AddSpectrum(row, center, rate);
        ShowSegments();
        Band.SetPileup(_vm.Pileup);
        Band.SetVfoA(_vm.VfoAHz);
        Band.SetVfoB(_vm.VfoBHz);
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SkimmerViewModel.ShowWaterfall)) ApplyBandHeight();
        if (e.PropertyName == nameof(SkimmerViewModel.HideText)) ApplyHideText();
        if (e.PropertyName is nameof(SkimmerViewModel.EditingSegments) or nameof(SkimmerViewModel.BandPlanOnly)) ShowSegments();
    }

    /// <summary>Coloana cu textul decodat (o coloana de DataGrid nu e in arborele vizual: se ascunde de aici).</summary>
    private void ApplyHideText() => TextColumn.Visibility = _vm.HideText ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Segmentele pe banda: in editare toate (cu marginile de tras), altfel cele salvate, daca se cauta doar in ele.</summary>
    private void ShowSegments()
    {
        Band.EditSegments = _vm.EditingSegments;
        EditSegmentsButton.Visibility = _vm.EditingSegments ? Visibility.Collapsed : Visibility.Visible;
        Band.SetSegments(_vm.EditingSegments ? _vm.ShownSegments : _vm.BandPlanOnly && !_vm.PileupOn ? _vm.VisibleSegments : null);
    }

    private void OnEditSegments(object sender, RoutedEventArgs e) => _vm.BeginSegmentEdit();
    private void OnSaveSegments(object sender, RoutedEventArgs e) => _vm.SaveSegments();
    private void OnCancelSegments(object sender, RoutedEventArgs e) => _vm.CancelSegmentEdit();
    private void OnDefaultSegments(object sender, RoutedEventArgs e) { _vm.DefaultSegments(); ShowSegments(); }

    /// <summary>Click pe un cuvant din textul unei statii: indicativul sau schimbul in formularul Contest.</summary>
    private void OnWordClicked(object? sender, WordClickedEventArgs e)
    {
        var row = (e.OriginalSource as FrameworkElement)?.DataContext as SkimmerRow;
        _vm.TakeWord(row, e.Word);
    }

    /// <summary>Mouse-ul pe lista: randurile stau pe loc (vezi <see cref="SkimmerViewModel.HoldRows"/>).</summary>
    private void OnGridMouseEnter(object sender, MouseEventArgs e) => _vm.HoldRows = true;

    /// <summary>Fara waterfall banda se strange la spectru + scara; cu waterfall revine la inaltimea de dinainte.</summary>
    private void ApplyBandHeight()
    {
        if (_vm.ShowWaterfall)
        {
            BandRow.MinHeight = 140;
            BandRow.Height = new GridLength(Math.Max(140, _vm.Settings.BandHeight));
        }
        else
        {
            BandRow.MinHeight = SkimmerBandControl.CompactHeight;
            BandRow.Height = new GridLength(SkimmerBandControl.CompactHeight);
        }
    }

    private void OnRowsChanged() => Band.SetRows(_vm.Rows);

    private void OnBandClick(double hz, int clicks)
    {
        // o statie la cel mult ~1,5 pixeli de etichete sau 150 Hz
        double tolerance = Math.Max(150, Band.SpanHz / Math.Max(1, Band.ActualWidth) * 12);
        if (_vm.Nearest(hz, tolerance) is not { } row) return;
        Grid.SelectedItem = row;
        Grid.ScrollIntoView(row);
        if (clicks >= 2) Qsy(row);
    }

    /// <summary>
    /// QSY pe o statie, la fel de oriunde vine (dublu click in lista sau pe banda, meniul de click dreapta): randul
    /// selectat si adus in vedere, banda marita derulata la ea, decodorul (si statia) pe frecventa ei, indicativul
    /// in clipboard.
    /// </summary>
    private void Qsy(SkimmerRow? row)
    {
        if (row == null) return;
        Grid.SelectedItem = row;
        Grid.ScrollIntoView(row);
        Band.ScrollTo(row.MarkHz);
        _vm.Qsy(row);
    }

    /// <summary>Randul pe care s-a dat click dreapta (meniul lucreaza cu el, nu cu o selectie mai veche).</summary>
    private SkimmerRow? _menuRow;

    private SkimmerRow? Selected => Grid.SelectedItem as SkimmerRow;

    /// <summary>Mouse-ul peste o statie din lista: triunghiul verde sub banda arata unde e ea.</summary>
    private void OnGridMouseMove(object sender, MouseEventArgs e) =>
        Band.SetPointer(e.OriginalSource is DependencyObject d && FindParent<DataGridRow>(d) is { Item: SkimmerRow row } ? row.MarkHz : null);

    private void OnGridMouseLeave(object sender, MouseEventArgs e)
    {
        Band.SetPointer(null);
        // meniul de click dreapta deschis: lista ramane tinuta pana se inchide
        if (Grid.ContextMenu is { IsOpen: true }) return;
        _vm.HoldRows = false;
    }

    /// <summary>Click pe o statie din lista: daca banda marita nu o arata, se deruleaza la ea.</summary>
    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<DataGridRow>(d) is { Item: SkimmerRow row }) Band.ScrollTo(row.MarkHz);
    }

    /// <summary>Banda marita la <paramref name="spanHz"/> in jurul lui <paramref name="hz"/> (pentru testul de fum).</summary>
    public void ZoomTo(long hz, double spanHz)
    {
        Band.SetView(spanHz, 0);
        Band.ScrollTo(hz + 85);
    }

    /// <summary>Triunghiul pe o statie (ca la mouse peste rand) - pentru testul de fum.</summary>
    public void PointAt(SkimmerRow? row) => Band.SetPointer(row?.MarkHz);

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<DataGridRow>(d) is { Item: SkimmerRow row }) Qsy(row);
    }

    private void OnRowRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // doar randul de sub mouse: cu o statie selectata inainte, SelectedItem ramanea pe aceea si QSY mergea acolo
        _menuRow = e.OriginalSource is DependencyObject d && FindParent<DataGridRow>(d) is { Item: SkimmerRow row } ? row : null;
        if (_menuRow != null) Grid.SelectedItem = _menuRow;
    }

    private void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        if (!Grid.IsMouseOver) _vm.HoldRows = false;
    }

    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        var row = _menuRow ?? Selected;
        QsyItem.IsEnabled = row != null;
        QrzItem.IsEnabled = row?.Callsign != null;
        PileupItem.IsEnabled = row != null && _vm.IsRunning;
        PileupItem.Header = _vm.PileupOn ? "_Pile Up: DX nou = statia aceasta" : "_Pile Up: DX = statia aceasta";
    }

    /// <summary>PILE UP: DX-ul e statia selectata (sau cea pe care e acordat decodorul); apasat din nou, oprit.</summary>
    private void OnPileup(object sender, RoutedEventArgs e)
    {
        _vm.TogglePileup(Selected);
        Band.SetPileup(_vm.Pileup);
        if (_vm.Pileup is { } p) Band.ScrollTo(p.DxMarkHz + 2500);
    }

    private void OnVfoB(object sender, RoutedEventArgs e) => _vm.SetVfoBToSuggest();

    private void OnPileupHere(object sender, RoutedEventArgs e)
    {
        if ((_menuRow ?? Selected) is not { } row) return;
        if (_vm.PileupOn) _vm.StopPileup();
        _vm.StartPileup(row);
        Band.SetPileup(_vm.Pileup);
        Band.ScrollTo(row.MarkHz + 2500);
    }

    private void OnQsy(object sender, RoutedEventArgs e) => Qsy(_menuRow ?? Selected);

    private void OnQrz(object sender, RoutedEventArgs e) => _vm.OpenQrz(_menuRow ?? Selected);

    private void OnSourceRsp(object sender, RoutedEventArgs e)
    {
        _vm.Source = SkimmerSourceKind.Rsp;
        UpdateSourceItems();
    }

    private void OnSourceHpsdr(object sender, RoutedEventArgs e)
    {
        _vm.Source = SkimmerSourceKind.Hpsdr;
        if (!_vm.IsRunning)
            _vm.Message = string.IsNullOrEmpty(_vm.HpsdrHost)
                ? "TRX-duo / HPSDR: se cauta in retea la PORNESTE (adresa se poate scrie in Setari > SDR)."
                : $"TRX-duo / HPSDR la {_vm.HpsdrHost}: PORNESTE.";
        UpdateSourceItems();
    }

    private void OnSourceWav(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "WAV IQ (*.wav)|*.wav|Toate fisierele|*.*", Title = "WAV IQ (stereo: I stanga, Q dreapta)" };
        if (Directory.Exists(_vm.Settings.IqFolderOrDefault())) dialog.InitialDirectory = _vm.Settings.IqFolderOrDefault();
        if (dialog.ShowDialog(this) == true)
        {
            _vm.Message = _vm.ChooseWav(dialog.FileName) is { } hz
                ? $"WAV IQ ales, inregistrat pe {hz / 1000.0:0.###} kHz (din fisier). PORNESTE il reda."
                : "WAV IQ ales: scrie in Setari > SDR centrul (kHz) la care a fost inregistrat, apoi PORNESTE.";
        }
        UpdateSourceItems();
    }

    private void OnOpenIqFolder(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = _vm.IqFolder, UseShellExecute = true }); }
        catch (Exception ex) { _vm.Message = "Folderul inregistrarilor nu se deschide: " + ex.Message; }
    }

    private void OnChooseIqFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Folderul inregistrarilor IQ", InitialDirectory = _vm.Settings.IqFolderOrDefault() };
        if (dialog.ShowDialog(this) != true) return;
        _vm.Settings.IqFolder = dialog.FolderName;
        _vm.Message = "Inregistrarile IQ se salveaza in " + dialog.FolderName;
    }

    /// <summary>Enter in casuta centrului: aplica imediat (altfel abia la iesirea din casuta).</summary>
    private void OnCenterKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter || sender is not System.Windows.Controls.TextBox box) return;
        box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        e.Handled = true;
    }

    private void OnOpenJournalFolder(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = _vm.JournalFolder, UseShellExecute = true }); }
        catch (Exception ex) { _vm.Message = "Folderul jurnalelor nu se deschide: " + ex.Message; }
    }

    private void OnChooseJournalFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Folderul jurnalelor skimmer-ului", InitialDirectory = _vm.Settings.JournalFolderOrDefault() };
        if (dialog.ShowDialog(this) != true) return;
        _vm.Settings.JournalFolder = dialog.FolderName;
        _vm.Message = "Jurnalele se salveaza in " + dialog.FolderName + " (de la urmatoarea pornire)";
    }

    private void UpdateSourceItems()
    {
        SourceRspItem.IsChecked = _vm.Source == SkimmerSourceKind.Rsp;
        SourceWavItem.IsChecked = _vm.Source == SkimmerSourceKind.Wav;
        SourceHpsdrItem.IsChecked = _vm.Source == SkimmerSourceKind.Hpsdr;
        SourceSoundItem.IsChecked = _vm.Source == SkimmerSourceKind.SoundCard;
    }

    /// <summary>Intrarile audio, citite la fiecare deschidere (un cablu virtual instalat intre timp apare).</summary>
    private void OnSoundMenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != SourceSoundItem) return;
        SourceSoundItem.Items.Clear();
        IReadOnlyList<RttyDecoder.Audio.AudioDevice> devices;
        try { devices = RttyDecoder.Audio.WasapiIqSource.ListDevices(); }
        catch (Exception error)
        {
            SourceSoundItem.Items.Add(new MenuItem { Header = "Intrarile audio nu se pot citi: " + error.Message, IsEnabled = false });
            return;
        }
        if (devices.Count == 0) SourceSoundItem.Items.Add(new MenuItem { Header = "(nicio intrare audio activa)", IsEnabled = false });
        foreach (var d in devices)
        {
            var item = new MenuItem
            {
                Header = d.ToString(),
                IsCheckable = true,
                IsChecked = _vm.Source == SkimmerSourceKind.SoundCard && (_vm.AudioDeviceId ?? "") == d.Id,
            };
            item.Click += (_, _) =>
            {
                _vm.AudioDeviceId = d.Id;
                _vm.Source = SkimmerSourceKind.SoundCard;
                if (!_vm.IsRunning)
                    _vm.Message = $"IQ din {d.Name} (stanga = I, dreapta = Q): scrie in Setari > SDR centrul (LO) din programul SDR, apoi PORNESTE.";
                UpdateSourceItems();
            };
            SourceSoundItem.Items.Add(item);
        }
    }

    private SdrSettingsWindow? _sdrSettings;

    /// <summary>Setari > SDR: o singura fereastra, nemodala (suprasarcina se vede in direct cat reglezi LNA-ul).</summary>
    private void OnSdrSettings(object sender, RoutedEventArgs e) => OpenSdrSettings();

    public SdrSettingsWindow OpenSdrSettings()
    {
        if (_sdrSettings != null) { _sdrSettings.Activate(); return _sdrSettings; }
        _sdrSettings = new SdrSettingsWindow(_vm) { Owner = this };
        _sdrSettings.Closed += (_, _) => { _sdrSettings = null; UpdateSourceItems(); };
        _sdrSettings.Show();
        return _sdrSettings;
    }

    /// <summary>Setari > Network: spoturile sunt acum in Setari > Statia mea si loggere (fereastra principala o deschide).</summary>
    public event Action? StationSettingsRequested;

    private void OnNetworkSettings(object sender, RoutedEventArgs e) => StationSettingsRequested?.Invoke();

    private void OnHelp(object sender, RoutedEventArgs e) => HelpRequested?.Invoke("12-skimmer");

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
