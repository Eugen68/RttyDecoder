using System.Windows;
using System.Windows.Input;
using RttyDecoder.Wpf;
using RttyDecoder.Wpf.Skimmer;

namespace RttyDecoder.App;

/// <summary>
/// Skimmer-ul RTTY: fereastra separata, deschisa doar cand e nevoie (Ctrl+Shift+K). Decodorul lucreaza la fel
/// cu sau fara ea; receptorul SDR se deschide doar la PORNESTE si se elibereaza la oprire / inchidere.
/// </summary>
public partial class MainWindow
{
    private SkimmerViewModel? _skimmerModel;
    private SkimmerWindow? _skimmerWindow;

    private void InitializeSkimmer()
    {
        InputBindings.Add(new KeyBinding(new RelayCommand(ShowSkimmerWindow), Key.K, ModifierKeys.Control | ModifierKeys.Shift));
    }

    private void OnOpenSkimmer(object sender, RoutedEventArgs e) => ShowSkimmerWindow();

    private void ShowSkimmerWindow()
    {
        try
        {
            if (_skimmerWindow != null)
            {
                if (_skimmerWindow.WindowState == WindowState.Minimized) _skimmerWindow.WindowState = WindowState.Normal;
                _skimmerWindow.Activate();
                return;
            }
            _settings.Skimmer ??= new SkimmerSettings();
            _skimmerModel ??= new SkimmerViewModel(new DecoderSkimmerHost(_vm), _settings.Skimmer);
            var window = new SkimmerWindow(_skimmerModel);
            window.Owner = _settings.Skimmer.KeepAboveDecoder ? this : null;
            window.KeepAboveDecoderChanged += (_, _) =>
            {
                window.Owner = window.KeepAboveDecoder ? this : null;
                if (!window.KeepAboveDecoder) Activate();
            };
            RestorePlacement(window, _settings.SkimmerWindow);
            window.HelpRequested += ShowHelp;
            window.Closing += (_, _) =>
            {
                _settings.SkimmerWindow = PlacementOf(window) ?? _settings.SkimmerWindow;
                // fereastra inchisa = receptorul eliberat (alt program il poate folosi)
                _skimmerModel?.Stop();
                _settings.Save();
            };
            window.Closed += (_, _) => _skimmerWindow = null;
            _skimmerWindow = window;
            window.Show();   // nemodala: decodorul ramane folosibil
        }
        catch (Exception error) { _vm.Message = "Skimmer: " + error.Message; }
    }

    /// <summary>La inchiderea aplicatiei: skimmer-ul se opreste inainte de decodor (folosesc acelasi model DeepRTTY).</summary>
    private void CloseSkimmer()
    {
        if (_skimmerWindow != null) _settings.SkimmerWindow = PlacementOf(_skimmerWindow) ?? _settings.SkimmerWindow;
        _skimmerModel?.Dispose();
        _skimmerModel = null;
    }

    private void RestorePlacement(Window window, WindowBounds? bounds)
    {
        if (bounds is not { Width: > 0, Height: > 0 } b) return;
        window.Width = Math.Max(window.MinWidth, b.Width);
        window.Height = Math.Max(window.MinHeight, b.Height);
        if (IsOnScreen(b.Left, b.Top, window.Width, window.Height))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = b.Left;
            window.Top = b.Top;
        }
        if (b.Maximized) window.WindowState = WindowState.Maximized;
    }

    private static WindowBounds? PlacementOf(Window window)
    {
        var r = window.WindowState == WindowState.Normal ? new Rect(window.Left, window.Top, window.Width, window.Height) : window.RestoreBounds;
        if (r.IsEmpty || double.IsNaN(r.Left) || double.IsInfinity(r.Left) || r.Width <= 0) return null;
        return new WindowBounds
        {
            Left = r.Left, Top = r.Top, Width = r.Width, Height = r.Height,
            Maximized = window.WindowState == WindowState.Maximized,
        };
    }
}
