using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HamSdr;
using RttyDecoder.Core.Baudot;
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
    private readonly string? _skimmerSmoke;

    /// <summary>Test de fum pentru CI: setari curate, fara statie, nimic salvat.</summary>
    private bool IsSmoke => _smoke != null || _contestSmoke != null || _skimmerSmoke != null;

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
            if (_skimmerModel == null)
            {
                _skimmerModel = new SkimmerViewModel(new DecoderSkimmerHost(_vm), _settings.Skimmer);
                _skimmerModel.SegmentsSaved += () => { if (!IsSmoke) _settings.Save(); };
            }
            var window = new SkimmerWindow(_skimmerModel);
            // fara Owner: fereastra se minimizeaza independent de decodor (vezi KeepToolWindowsAbove)
            window.KeepAboveDecoderChanged += (_, _) => { if (!window.KeepAboveDecoder) Activate(); };
            RestorePlacement(window, _settings.SkimmerWindow);
            window.HelpRequested += ShowHelp;
            window.StationSettingsRequested += OpenStationSettings;
            window.Closing += (_, _) =>
            {
                _settings.SkimmerWindow = PlacementOf(window) ?? _settings.SkimmerWindow;
                // fereastra inchisa = receptorul eliberat (alt program il poate folosi)
                _skimmerModel?.Stop();
                if (!IsSmoke) _settings.Save();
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

    // ------------------------------------------------------------------
    // Test de fum: RttyDecoder.exe --skimmer-smoke folder
    // ------------------------------------------------------------------

    /// <summary>Statiile din WAV-ul IQ al testului: centrul perechii fata de centrul IQ, textul, amplitudinea.</summary>
    private static readonly (double OffsetHz, string Call, double Amplitude)[] SmokeStations =
    [
        // toate in segmentul RTTY 14.080-14.099 (centrul IQ 14.090)
        (-7_885, "W1AW", 0.05), (-4_215, "DL1ABC", 0.02), (-1_115, "YO9VA", 0.04), (3_915, "OH2BH", 0.01), (6_915, "K1TTT", 0.03),
    ];

    private async Task RunSkimmerSmoke(string directory)
    {
        int code = 0;
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        try
        {
            await _callsignData;
            const int rate = 48_000;
            const long center = 14_090_000;
            string wav = Path.Combine(directory, "skimmer-iq.wav");
            var iq = SmokeIq(rate, 24, out int pairs);
            WavIqReader.Write(wav, iq, pairs, rate);
            _vm.MyCall = "YO3ZZZ";
            _settings.Skimmer = new SkimmerSettings { Source = SkimmerSourceKind.Wav, WavPath = wav, CenterHz = center, SpotServer = true, SpotPort = 7391 };
            ShowSkimmerWindow();
            var window = _skimmerWindow ?? throw new InvalidOperationException("Skimmer window did not open.");
            var model = _skimmerModel!;
            if (window.Owner != null) throw new InvalidOperationException("Skimmer must not be above the decoder by default.");
            await model.StartAsync();
            if (!model.IsRunning) throw new InvalidOperationException("Skimmer did not start: " + model.Message);
            // un "logger" conectat la serverul de spoturi
            using var logger = new System.Net.Sockets.TcpClient();
            await logger.ConnectAsync("127.0.0.1", 7391);
            var spots = new System.Text.StringBuilder();
            var stream = logger.GetStream();
            await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes("YO3SMK\r\n"));
            var reading = Task.Run(async () =>
            {
                var buf = new byte[4096];
                try { int n; while ((n = await stream.ReadAsync(buf)) > 0) lock (spots) spots.Append(System.Text.Encoding.ASCII.GetString(buf, 0, n)); }
                catch { /* inchis la sfarsit */ }
            });
            var expected = SmokeStations.Select(s => s.Call).ToHashSet();
            var deadline = DateTime.UtcNow.AddSeconds(60);
            int maxRows = 0;
            while (DateTime.UtcNow < deadline && model.Rows.Count(r => expected.Contains(r.Call)) < SmokeStations.Length)
            {
                await Task.Delay(500);
                maxRows = Math.Max(maxRows, model.Rows.Count);
            }
            // FT8 si CW din WAV nu apar nici macar o clipa
            if (maxRows > SmokeStations.Length) throw new InvalidOperationException($"{maxRows} rows at some point (non-RTTY shown)");
            // si raman ascunse dupa ce s-au verificat
            await Task.Delay(8000);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            // dupa ultimele evenimente: cursorul din CI poate sta peste lista goala si ar sterge triunghiul
            window.PointAt(model.Rows.FirstOrDefault(r => r.Call == "YO9VA"));
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(Path.Combine(directory, "skimmer-window.png"))) encoder.Save(output);
            // banda marita pe 2 kHz in jurul lui YO9VA
            if (model.Rows.FirstOrDefault(r => r.Call == "YO9VA") is { } yo)
            {
                window.ZoomTo(yo.MarkHz - 85, 2000);
                await Task.Delay(3000);
                window.UpdateLayout();
                var zoomBitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                zoomBitmap.Render(window);
                var zoomEncoder = new PngBitmapEncoder();
                zoomEncoder.Frames.Add(BitmapFrame.Create(zoomBitmap));
                using (var output = File.Create(Path.Combine(directory, "skimmer-zoom.png"))) zoomEncoder.Save(output);
            }
            // Setari > SDR
            var sdr = window.OpenSdrSettings();
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            sdr.UpdateLayout();
            var sdrBitmap = new RenderTargetBitmap((int)sdr.ActualWidth, (int)sdr.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            sdrBitmap.Render(sdr);
            var sdrEncoder = new PngBitmapEncoder();
            sdrEncoder.Frames.Add(BitmapFrame.Create(sdrBitmap));
            using (var output = File.Create(Path.Combine(directory, "skimmer-sdr-settings.png"))) sdrEncoder.Save(output);
            sdr.Close();
            // Setari > Statia mea si loggere (si Network... din skimmer)
            var net = new RttyDecoder.Wpf.Settings.StationSettingsWindow(NewStationSettingsModel()) { Owner = window };
            net.Show();
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            net.UpdateLayout();
            var netBitmap = new RenderTargetBitmap((int)net.ActualWidth, (int)net.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            netBitmap.Render(net);
            var netEncoder = new PngBitmapEncoder();
            netEncoder.Frames.Add(BitmapFrame.Create(netBitmap));
            using (var output = File.Create(Path.Combine(directory, "station-settings.png"))) netEncoder.Save(output);
            net.Close();
            string rows = string.Join(Environment.NewLine, model.Rows.Select(r =>
                $"{r.FrequencyText} {r.Call,-8} cq={r.IsCq} snr={r.SnrDb:0} known={r.IsConfirmed} {r.Country} | {r.Text}"));
            int found = model.Rows.Count(r => expected.Contains(r.Call));
            // fiecare statie la +-15 Hz de Mark-ul ei
            foreach (var (offset, call, _) in SmokeStations)
            {
                var row = model.Rows.FirstOrDefault(r => r.Call == call);
                if (row != null && Math.Abs(row.MarkHz - (center + offset + 85)) > 15) throw new InvalidOperationException($"{call}: Mark {row.MarkHz}");
            }
            if (model.Rows.Count != SmokeStations.Length) throw new InvalidOperationException($"{model.Rows.Count} rows:{Environment.NewLine}{rows}");
            if (found < SmokeStations.Length - 1) throw new InvalidOperationException($"only {found} calls:{Environment.NewLine}{rows}");
            for (int wait = 0; wait < 40 && SpotLines(spots).Length < found; wait++) await Task.Delay(250);
            string[] spotLines = SpotLines(spots);
            if (spotLines.Length < 3) throw new InvalidOperationException($"only {spotLines.Length} spots:{Environment.NewLine}{spots}");
            window.Close();
            if (_skimmerModel is { IsRunning: true }) throw new InvalidOperationException("Closing the window must release the receiver.");
            File.WriteAllText(Path.Combine(directory, "result.txt"),
                $"PASS: {found}/{SmokeStations.Length} calls, {spotLines.Length} telnet spots, separate window, receiver released on close." +
                $"{Environment.NewLine}{rows}{Environment.NewLine}{string.Join(Environment.NewLine, spotLines)}");
        }
        catch (Exception error) { File.WriteAllText(Path.Combine(directory, "result.txt"), error.ToString()); code = 1; }
        Application.Current.Shutdown(code);
    }

    private static string[] SpotLines(System.Text.StringBuilder spots)
    {
        lock (spots)
            return spots.ToString().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith("DX de YO3ZZZ-#:", StringComparison.Ordinal)).ToArray();
    }

    /// <summary>IQ cu statiile de test: CQ-uri si un QSO, 45,45 Bd, shift 170, Mark sus pe RF, zgomot gaussian.</summary>
    private static float[] SmokeIq(int rate, double seconds, out int pairs)
    {
        pairs = (int)(rate * seconds);
        var iq = new double[2 * pairs];
        foreach (var (offset, call, amplitude) in SmokeStations)
        {
            string text = call == "YO9VA"
                ? "W1AW DE YO9VA YO9VA UR 599 599 NAME EUGEN EUGEN QTH ROMANIA W1AW DE YO9VA K "
                : $"CQ CQ CQ DE {call} {call} {call} K   CQ CQ CQ DE {call} {call} {call} K ";
            var bits = new List<bool>();
            for (int i = 0; i < 30; i++) bits.Add(true);
            var codec = new BaudotCodec();
            void Char(int c)
            {
                bits.Add(false); bits.Add(false);
                for (int b = 0; b < 5; b++) { bool m = ((c >> b) & 1) == 1; bits.Add(m); bits.Add(m); }
                bits.Add(true); bits.Add(true); bits.Add(true);
            }
            for (int i = 0; i < 4; i++) Char(BaudotCodec.Ltrs);
            while (bits.Count < seconds * 45.45 * 2 + 40)
                foreach (char ch in text) foreach (int c in codec.Encode(ch)) Char(c);
            double halfBit = rate / 45.45 / 2, phase = 0;
            for (int i = 0; i < pairs; i++)
            {
                bool mark = bits[Math.Min(bits.Count - 1, (int)(i / halfBit))];
                phase += 2 * Math.PI * (offset + (mark ? 85 : -85)) / rate;
                iq[2 * i] += amplitude * Math.Cos(phase);
                iq[2 * i + 1] += amplitude * Math.Sin(phase);
            }
        }
        // semnale care nu sunt RTTY si nu trebuie sa apara: doua FT8 si doua CW la 170 Hz unul de altul
        var r8 = new Random(5);
        int sym = (int)(0.16 * rate), dit = (int)(0.055 * rate);
        // tot in segment: trebuie oprite de verificarea RTTY, nu de segmente
        foreach (double f0 in new[] { 1_000.0, 1_170.0 })
        {
            var tones = Enumerable.Range(0, (int)(seconds / 0.16) + 2).Select(_ => r8.Next(8)).ToArray();
            double ph = 0;
            for (int i = 0; i < pairs; i++)
            {
                ph += 2 * Math.PI * (f0 + 6.25 * tones[i / sym]) / rate;
                iq[2 * i] += 0.03 * Math.Cos(ph);
                iq[2 * i + 1] += 0.03 * Math.Sin(ph);
            }
        }
        foreach (double f0 in new[] { -10_000.0, -9_830.0 })
        {
            for (int i = 0; i < pairs;)
            {
                int len = (r8.Next(2) == 0 ? 1 : 3) * dit;
                for (int k = 0; k < len && i < pairs; k++, i++)
                {
                    double ph = 2 * Math.PI * f0 * i / rate;
                    iq[2 * i] += 0.03 * Math.Cos(ph);
                    iq[2 * i + 1] += 0.03 * Math.Sin(ph);
                }
                i += (r8.Next(4) == 0 ? 3 : 1) * dit;
            }
        }
        var rnd = new Random(12345);
        var result = new float[2 * pairs];
        for (int i = 0; i < 2 * pairs; i++)
        {
            double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
            result[i] = (float)(iq[i] + 0.01 * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
        }
        return result;
    }
}
