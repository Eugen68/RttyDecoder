using System.ComponentModel;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using HamCallsign;
using Microsoft.Win32;

namespace RttyDecoder.Wpf;

/// <summary>
/// Decodorul RTTY ca UserControl, de pus in orice fereastra WPF:
/// <code>&lt;rtty:RttyDecoderView DataContext="{Binding Rtty}" /&gt;</code>
/// cu un <see cref="RttyDecoderViewModel"/> ca DataContext.
/// </summary>
[SupportedOSPlatform("windows")]
public partial class RttyDecoderView : UserControl
{
    /// <summary>Peste atatea caractere, terminalul pastreaza doar ultima parte.</summary>
    private const int MaxTerminalChars = 400_000;

    /// <summary>O bucata de text simplu din terminal se lungeste pana la atatea caractere, apoi incepe alta.</summary>
    private const int MaxRunChars = 256;

    private RttyDecoderViewModel? _vm;

    /// <summary>Tot textul din terminal, in paralel cu documentul (pentru salvare si limita de marime).</summary>
    private readonly StringBuilder _text = new();
    private readonly CallsignHighlighter _highlighter;
    private Run? _plain;        // ultima bucata de text simplu, se lungeste
    private Run? _pendingRun;   // cuvantul neterminat, mereu ultimul
    private GridLength _stationsWidth = new(380);

    private readonly System.Windows.Threading.DispatcherTimer _levelTimer;

    public RttyDecoderView()
    {
        InitializeComponent();
        Waterfall.SpectrumSizeChanged += size => _vm?.Receiver.SetSpectrumSize(size);
        Waterfall.Info += text => { if (_vm != null) _vm.Message = text; };
        _levelTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(250),
            System.Windows.Threading.DispatcherPriority.Background, (_, _) => UpdateLevels(), Dispatcher);
        Loaded += (_, _) => _levelTimer.Start();
        Unloaded += (_, _) => _levelTimer.Stop();
        _scrollBackTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(1),
            System.Windows.Threading.DispatcherPriority.Background, (_, _) => ReturnToLatestText(), Dispatcher);
        Loaded += (_, _) => _scrollBackTimer.Start();
        Unloaded += (_, _) => _scrollBackTimer.Stop();
        // F1..F8 si Esc oriunde in fereastra, nu doar cand modulul are focusul
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } w)
            {
                w.PreviewKeyDown -= OnWindowKeyDown;
                w.PreviewKeyDown += OnWindowKeyDown;
            }
        };
        _highlighter = new CallsignHighlighter(w => _vm?.RecognizeWord(w));
        DataContextChanged += (_, e) => Bind(e.NewValue as RttyDecoderViewModel);
    }

    private void Bind(RttyDecoderViewModel? vm)
    {
        if (_vm != null)
        {
            _vm.TextAppended -= OnText;
            _vm.InfoAppended -= OnInfo;
            _vm.TerminalCleared -= OnCleared;
            _vm.SpectrumFrame -= Waterfall.PushFrame;
            Tuning.Scope = null;
            _vm.CallsignSettingsChanged -= RecolorCallsigns;
            _vm.TxEcho -= OnTxEcho;
            _vm.TuningChanged -= OnTuningChanged;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = vm;
        if (vm != null)
        {
            vm.TextAppended += OnText;
            vm.InfoAppended += OnInfo;
            vm.TerminalCleared += OnCleared;
            vm.SpectrumFrame += Waterfall.PushFrame;
            vm.Receiver.SetSpectrumSize(Waterfall.SpectrumSize);
            Tuning.Scope = vm.Scope;
            vm.CallsignSettingsChanged += RecolorCallsigns;
            vm.TxEcho += OnTxEcho;
            vm.TuningChanged += OnTuningChanged;
            vm.PropertyChanged += OnVmPropertyChanged;
            UpdateStationsColumn();
        }
    }

    /// <summary>Tot textul din terminal.</summary>
    public string TerminalText => _text.ToString();

    // ------------------------------------------------------------------
    // Terminal: text decodat cu indicativele evidentiate
    // ------------------------------------------------------------------

    // ------------------------------------------------------------------
    // Reglajele waterfall-ului
    // ------------------------------------------------------------------

    /// <summary>Reglajele waterfall-ului (gazda le salveaza).</summary>
    public WaterfallSettings WaterfallSettings
    {
        get => new()
        {
            LevelScaleVersion = 2, AutoFloor = Waterfall.AutoFloor, LockLevels = Waterfall.LockLevels,
            FloorDb = Waterfall.EffectiveFloorDb, RangeDb = Waterfall.RangeDb, Gamma = Waterfall.Gamma,
            Palette = Waterfall.Palette, SpectrumSize = Waterfall.SpectrumSize, HistorySeconds = Waterfall.HistorySeconds,
            MinFrequencyHz = Waterfall.MinFrequencyHz, MaxFrequencyHz = Waterfall.MaxFrequencyHz,
            ShowSpectrum = Waterfall.ShowSpectrum, FollowSignal = Waterfall.FollowSignal,
            SnapToSignal = Waterfall.SnapToSignal, ShowSignals = Waterfall.ShowSignals, Height = WaterfallHeight.Value
        };
        set
        {
            static double Limit(double x, double min, double max, double fallback) => Math.Clamp(double.IsFinite(x) ? x : fallback, min, max);
            Waterfall.RangeDb = Limit(value.RangeDb, 10, 120, 40);
            Waterfall.Gamma = Limit(value.Gamma, .2, 3, 1);
            Waterfall.Palette = value.LevelScaleVersion < 2 ? WaterfallPalette.Classic : value.Palette;
            Waterfall.AutoFloor = value.AutoFloor;
            Waterfall.FloorDb = RttyDecoder.Wpf.WaterfallSettings.NormalizedFloor(value);
            Waterfall.LockLevels = value.LockLevels;
            if (value.LockLevels) Waterfall.RestoreHeldLevel(Waterfall.FloorDb);
            Waterfall.SpectrumSize = value.SpectrumSize == 1024 ? 1024 : 512;
            Waterfall.HistorySeconds = value.HistorySeconds <= 8 ? 8 : value.HistorySeconds <= 15 ? 15 : 30;
            Waterfall.ShowSpectrum = value.ShowSpectrum;
            Waterfall.SnapToSignal = value.SnapToSignal;
            Waterfall.ShowSignals = value.ShowSignals;
            Waterfall.SetViewport(Limit(value.MinFrequencyHz, 0, 3900, 0), Limit(value.MaxFrequencyHz - value.MinFrequencyHz, 100, 4000, 4000));
            Waterfall.FollowSignal = value.FollowSignal;
            WaterfallHeight.Value = Limit(value.Height, 160, 400, 230);
            UpdateLevels();
        }
    }

    /// <summary>Clic dreapta pe Monitor: placile de redare, bifata cea pe care se aude acum.</summary>
    private void OnMonitorMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_vm == null || MonitorToggle.ContextMenu is not { } menu) { e.Handled = true; return; }
        menu.Items.Clear();
        string current = _vm.MonitorDeviceId;
        void Add(string id, string name)
        {
            var item = new MenuItem { Header = name, IsCheckable = true, IsChecked = id == current };
            item.Click += (_, _) => _vm.MonitorDeviceId = id;
            menu.Items.Add(item);
        }
        Add("", "Iesirea implicita a Windows");
        IReadOnlyList<RttyDecoder.Audio.AudioDevice> devices;
        try { devices = RttyDecoderViewModel.MonitorDevices(); }
        catch (Exception ex) { devices = Array.Empty<RttyDecoder.Audio.AudioDevice>(); _vm.Message = "Placile de redare nu se pot citi: " + ex.Message; }
        if (devices.Count > 0) menu.Items.Add(new Separator());
        foreach (var d in devices) Add(d.Id, d.ToString());
        // placa aleasa inainte, dar lipsa acum (cablu dezinstalat, casti scoase)
        if (current.Length > 0 && devices.All(d => d.Id != current)) Add(current, "(placa aleasa nu mai e conectata)");
    }

    private void OnWaterfallFull(object sender, RoutedEventArgs e) => Waterfall.FullView();
    private void OnWaterfallCenter(object sender, RoutedEventArgs e) { Waterfall.FollowSignal = true; Waterfall.CenterOnSignal(); }
    private void OnWaterfallZoomIn(object sender, RoutedEventArgs e) => Waterfall.Zoom(.5, Waterfall.ActualWidth / 2);
    private void OnWaterfallZoomOut(object sender, RoutedEventArgs e) => Waterfall.Zoom(2, Waterfall.ActualWidth / 2);
    private void OnWaterfallCapture(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Imagine PNG|*.png", FileName = "rtty-waterfall.png" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(Waterfall.Capture()));
            using var stream = File.Create(dialog.FileName);
            encoder.Save(stream);
            if (_vm != null) _vm.Message = "Waterfall salvat: " + dialog.FileName;
        }
        catch (Exception error) { if (_vm != null) _vm.Message = "Nu pot salva waterfall-ul: " + error.Message; }
    }

    private void UpdateClocks()
    {
        if (UtcClock == null || LocalClock == null) return;
        var now = DateTime.Now;
        UtcClock.Text = now.ToUniversalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        LocalClock.Text = now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void UpdateLevels()
    {
        UpdateClocks();
        // bifa Auto isi primeste valoarea inca din InitializeComponent, inainte sa existe textele de langa ea
        if (SignalText == null || FloorText == null || FloorSlider == null) return;
        SignalText.Text = Waterfall.CurrentLevelRangeDb is { } r ? $"{r.MinDb:0}..{r.MaxDb:0} dBFS" : "-";
        double floor = Waterfall.EffectiveFloorDb;
        FloorText.Text = double.IsNaN(floor) ? "auto" : $"{floor:0} dBFS";
        if (WaterfallStatus != null)
            WaterfallStatus.Text = $"timp audio · {Waterfall.HistorySeconds:0}s" + (Waterfall.DroppedFrames > 0 ? $" · randuri omise: {Waterfall.DroppedFrames}" : "");
    }

    private void OnAutoFloorChanged(object sender, RoutedEventArgs e) => UpdateLevels();

    /// <summary>Textul trimis: galben, fara evidentierea indicativelor.</summary>
    private void OnTxEcho(string text)
    {
        foreach (var seg in _highlighter.Flush())
        {
            if (seg.Match is { } m) AddCallsign(seg.Text, m);
            else AddPlain(seg.Text);
        }
        if (_pendingRun != null)
        {
            TerminalParagraph.Inlines.Remove(_pendingRun);
            _pendingRun = null;
        }
        text = text.Replace("\r", "");
        bool laCapat = Terminal.VerticalOffset + Terminal.ViewportHeight >= Terminal.ExtentHeight - 2;
        text = MaybeStamp(text, Speaker.Tx, () => { });
        var inlines = TerminalParagraph.Inlines;
        int i = 0;
        while (i < text.Length)
        {
            int nl = text.IndexOf('\n', i);
            int end = nl < 0 ? text.Length : nl;
            if (end > i)
            {
                inlines.Add(new Run(text.Substring(i, end - i)) { Foreground = TxBrush });
                _plain = null;
            }
            if (nl < 0) break;
            inlines.Add(new LineBreak());
            _plain = null;
            i = nl + 1;
        }
        _text.Append(text);
        if (_text.Length > MaxTerminalChars)
        {
            TrimStart(_text.Length - MaxTerminalChars * 3 / 4);
            laCapat = true;
        }
        if (laCapat) Terminal.ScrollToEnd();
    }

    private static readonly Brush TxBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xEB, 0x3B));

    // ------------------------------------------------------------------
    // Emisie: tastatura si macro-uri
    // ------------------------------------------------------------------

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm == null) return;
        if (e.Key == Key.Escape && _vm.IsTransmitting)
        {
            _vm.StopTx();
            e.Handled = true;
            return;
        }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key >= Key.F1 && key <= Key.F8 && Keyboard.Modifiers == ModifierKeys.None)
        {
            _vm.SendMacro(key - Key.F1);
            e.Handled = true;
        }
    }

    /// <summary>Dublu click pe A-TUNE: statia pe frecventa calculata pentru emisie.</summary>
    private void OnAtuneDoubleClick(object sender, MouseButtonEventArgs e)
    {
        _vm?.QsyToPending();
        e.Handled = true;
    }

    private void OnTxKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm == null || e.Key != Key.Enter) return;
        if (_vm.LiveMode)
        {
            _vm.SendLiveChar('\n');
            _vm.TxText = "";
        }
        else
        {
            _vm.SendText();
        }
        e.Handled = true;
    }

    private void OnTxTextInput(object sender, TextCompositionEventArgs e)
    {
        if (_vm == null || !_vm.LiveMode) return;
        foreach (char c in e.Text) _vm.SendLiveChar(c);
    }

    private void OnEditMacro(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: MacroItem m }) return;
        if (_vm?.IsContestMacro(m.Index) == true)
        {
            _vm.Message = $"{m.Key} e macro-ul concursului: se editeaza in fereastra Contest (click dreapta pe {m.Key} acolo).";
            e.Handled = true;
            return;
        }
        var dlg = new MacroEditWindow(m.Key, m.Name, m.Text) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true)
        {
            m.Name = dlg.MacroName;
            m.Text = dlg.MacroText;
            MacrosChanged?.Invoke();
        }
        e.Handled = true;
    }

    /// <summary>Un macro a fost editat (gazda salveaza setarile).</summary>
    public event Action? MacrosChanged;

    /// <summary>Text decodat: indicativele se evidentiaza.</summary>
    private void OnText(string text) => Append(text, true);

    /// <summary>Mesaj al aplicatiei (ex. numele fisierului): text simplu.</summary>
    private void OnInfo(string text)
    {
        Append(text, false);
        _lastSpeaker = Speaker.None;   // dupa un mesaj al aplicatiei, urmatorul text primeste ora
    }

    // ------------------------------------------------------------------
    // Ora UTC in fata mesajelor: [23:44:34]: - verde la receptie, rosu la emisie
    // ------------------------------------------------------------------

    private enum Speaker { None, Rx, Tx }

    /// <summary>Tag-ul randurilor cu ora (<c>[HH:mm:ss]:</c>), ca sa nu fie luate drept text decodat.</summary>
    private static readonly object StampMarker = new();

    /// <summary>La emisie: peste atata pauza, urmatoarea emisie incepe cu ora.</summary>
    private static readonly TimeSpan StampGap = TimeSpan.FromSeconds(5);

    private static readonly Brush StampTxBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x52, 0x52));
    /// <summary>Ora la receptie: albastru deschis, separat de textul verde.</summary>
    private static readonly Brush StampRxBrush = new SolidColorBrush(Color.FromRgb(0x4F, 0xC3, 0xF7));

    private Speaker _lastSpeaker = Speaker.None;
    private DateTime _lastRxUtc = DateTime.MinValue;
    private DateTime _lastTxUtc = DateTime.MinValue;
    private DateTime _lastStampUtc = DateTime.MinValue;
    private bool _stampNextRx = true;
    private double? _lastStampFreqHz;

    /// <summary>Acordul s-a schimbat: urmatorul text decodat incepe obligatoriu cu ora si frecventa.</summary>
    private void OnTuningChanged() { _stampNextRx = true; Waterfall.MarkBoundary("ACORD / QSY"); }

    /// <summary>
    /// Pune ora (pe un rand al ei, textul dedesubt) daca e un mesaj nou:
    /// <list type="bullet">
    /// <item>la trecerea intre receptie si emisie;</item>
    /// <item>la receptie, dupa o schimbare de acord / frecventa: <c>[12:34:56] [3505.20]:</c> (frecventa Mark-ului pe RF; fara statie doar ora);</item>
    /// <item>la receptie, periodic la :00 si :30 (<see cref="TerminalStamps.PeriodicDue"/>): fara sa rupa traficul - asteapta o pauza de 3 s, cel mult 10 s;</item>
    /// <item>la emisie, dupa o pauza de cel putin 5 s (fiecare emisie noua).</item>
    /// </list>
    /// Spatiile / randurile goale de la inceputul mesajului se sar; un text doar din spatii nu conteaza ca
    /// activitate. <paramref name="beforeStamp"/> incheie ce era inceput (cuvantul neterminat).
    /// </summary>
    private string MaybeStamp(string text, Speaker who, Action beforeStamp)
    {
        int first = 0;
        while (first < text.Length && char.IsWhiteSpace(text[first])) first++;
        if (first == text.Length) return text;

        var now = DateTime.UtcNow;
        // acordul schimbat cu cel putin 10 Hz (RF-ul Mark-ului, sau tonul audio fara statie)
        double? freqHz = _vm == null ? null : _vm.StampFrequencyHz ?? _vm.MarkFrequencyHz;
        bool tuning = who == Speaker.Rx && _stampNextRx && freqHz is { } f && TerminalStamps.FrequencyChanged(_lastStampFreqHz, f);
        if (tuning) _lastStampFreqHz = freqHz;
        bool need = who != _lastSpeaker || tuning || (who == Speaker.Rx
            ? TerminalStamps.PeriodicDue(now, _lastRxUtc, _lastStampUtc)
            : now - _lastTxUtc >= StampGap);
        if (who == Speaker.Rx)
        {
            _lastRxUtc = now;
            _stampNextRx = false;
        }
        else
        {
            _lastTxUtc = now;
        }
        _lastSpeaker = who;
        if (!need) return text;

        beforeStamp();
        _lastStampUtc = now;
        bool lineStart = _text.Length == 0 || _text[^1] == '\n';
        string? freq = tuning ? _vm?.StampFrequencyText : null;
        string stamp = TerminalStamps.Header(now, freq);
        var inlines = TerminalParagraph.Inlines;
        if (!lineStart)
        {
            inlines.Add(new LineBreak());
            _text.Append('\n');
        }
        // marcata: cifrele orei / frecventei nu se preiau in Contest (click / evidentiere)
        var run = new Run(stamp) { Tag = StampMarker };
        run.Foreground = who == Speaker.Tx ? StampTxBrush : StampRxBrush;
        inlines.Add(run);
        inlines.Add(new LineBreak());
        _text.Append(stamp).Append('\n');
        _plain = null;
        return text.Substring(first);
    }

    private void FlushPendingWord()
    {
        foreach (var seg in _highlighter.Flush())
        {
            if (seg.Match is { } m) AddCallsign(seg.Text, m);
            else AddPlain(seg.Text);
        }
    }

    private void Append(string text, bool decoded)
    {
        text = text.Replace("\r", "");
        if (text.Length == 0) return;
        // derulam automat doar daca utilizatorul e deja la capat (nu cand citeste mai sus)
        bool laCapat = Terminal.VerticalOffset + Terminal.ViewportHeight >= Terminal.ExtentHeight - 2;
        var inlines = TerminalParagraph.Inlines;
        if (_pendingRun != null)
        {
            inlines.Remove(_pendingRun);
            _pendingRun = null;
        }

        if (decoded)
        {
            text = MaybeStamp(text, Speaker.Rx, FlushPendingWord);
            foreach (var seg in _highlighter.Feed(text))
            {
                if (seg.Match is { } m) AddCallsign(seg.Text, m);
                else AddPlain(seg.Text);
            }
            string pending = _highlighter.PendingWord;
            if (pending.Length > 0)
            {
                _pendingRun = new Run(pending);
                inlines.Add(_pendingRun);
            }
        }
        else
        {
            // cuvantul inceput se incheie aici, ca text simplu (mesajul incepe cu '\n')
            foreach (var seg in _highlighter.Flush())
            {
                if (seg.Match is { } m) AddCallsign(seg.Text, m);
                else AddPlain(seg.Text);
            }
            AddPlain(text);
        }
        _text.Append(text);

        if (_text.Length > MaxTerminalChars)
        {
            TrimStart(_text.Length - MaxTerminalChars * 3 / 4);
            laCapat = true;
        }
        if (laCapat) Terminal.ScrollToEnd();
    }

    private void AddPlain(string s)
    {
        var inlines = TerminalParagraph.Inlines;
        int i = 0;
        while (i < s.Length)
        {
            int nl = s.IndexOf('\n', i);
            int end = nl < 0 ? s.Length : nl;
            if (end > i)
            {
                string part = s.Substring(i, end - i);
                if (_plain != null && _plain.Text.Length + part.Length <= MaxRunChars && inlines.LastInline == _plain)
                {
                    _plain.Text += part;
                }
                else
                {
                    _plain = new Run(part);
                    inlines.Add(_plain);
                }
            }
            if (nl < 0) break;
            inlines.Add(new LineBreak());
            _plain = null;
            i = nl + 1;
        }
    }

    private void AddCallsign(string text, CallsignMatch m)
    {
        var run = new Run(text) { FontWeight = FontWeights.Bold, Cursor = Cursors.Hand };
        ApplyCallsignStyle(run, m);
        TerminalParagraph.Inlines.Add(run);
        _plain = null;
    }

    private void ApplyCallsignStyle(Run run, CallsignMatch m)
    {
        // necunoscut local, dar confirmat de QRZ.com / HamQTH.com: verde ca un indicativ cunoscut
        var online = _vm?.Verifier.GetState(m.Callsign) ?? HamCallsign.Online.CallsignVerificationState.Pending;
        var result = _vm?.Verifier.GetResult(m.Callsign);
        string key = m.Status switch
        {
            CallsignStatus.Own => "Call.Own",
            CallsignStatus.Known => "Call.Known",
            _ when online == HamCallsign.Online.CallsignVerificationState.Confirmed => "Call.Known",
            _ => "Call.FormatOnly",
        };
        // concursul activ are prioritate: dublu = gri taiat, multiplicator nou = roz (indicativul propriu ramane)
        var contest = m.Status == CallsignStatus.Own ? ContestCallState.None : _vm?.ContestStateOf(m.Callsign.Full) ?? ContestCallState.None;
        if (contest == ContestCallState.Dupe) key = "Call.Dupe";
        else if (contest == ContestCallState.NewMultiplier) key = "Call.NewMult";
        run.TextDecorations = contest == ContestCallState.Dupe ? TextDecorations.Strikethrough : null;
        run.Tag = m;
        run.Foreground = (Brush)FindResource(key);
        run.Background = (Brush)FindResource(key + ".Back");
        var e = m.Entity;
        run.ToolTip = (e == null ? m.Callsign.Full : $"{m.Callsign.Full} - {e.Name} ({e.Continent}), CQ {e.CqZone}, ITU {e.ItuZone}") +
                      m.Status switch
                      {
                          CallsignStatus.Own => "\nindicativul propriu",
                          _ => "\n" + HeardStationRow.KnownText(m.KnownIn) + HeardStationRow.OnlineText(online, result),
                      } +
                      HeardStationRow.ContestText(contest) +
                      "\nClick: copiaza   Dublu click: QRZ.com";
    }

    /// <summary>Baza sau indicativul propriu s-au schimbat: refacem culorile indicativelor afisate.</summary>
    private void RecolorCallsigns()
    {
        if (_vm == null) return;
        foreach (var inline in TerminalParagraph.Inlines)
        {
            if (inline is Run { Tag: CallsignMatch } run && _vm.RecognizeWord(run.Text) is { } m) ApplyCallsignStyle(run, m);
        }
    }

    private void TrimStart(int chars)
    {
        var inlines = TerminalParagraph.Inlines;
        int removed = 0;
        while (removed < chars && inlines.FirstInline is { } first && first != _pendingRun)
        {
            removed += first is Run r ? r.Text.Length : 1; // LineBreak = '\n'
            if (first == _plain) _plain = null;
            inlines.Remove(first);
        }
        _text.Remove(0, Math.Min(removed, _text.Length));
    }

    private void OnCleared()
    {
        TerminalParagraph.Inlines.Clear();
        _text.Clear();
        _plain = null;
        _pendingRun = null;
        _highlighter.Reset();
        _lastSpeaker = Speaker.None;
        _stampNextRx = true;
        _lastStampFreqHz = null;   // primul text dupa CLEAR arata din nou frecventa
        Waterfall.Clear();
    }

    private CallsignMatch? CallsignAt(MouseEventArgs e)
    {
        var pos = Terminal.GetPositionFromPoint(e.GetPosition(Terminal), false);
        return pos?.Parent is Run { Tag: CallsignMatch m } ? m : null;
    }

    private void OnTerminalClick(object sender, MouseButtonEventArgs e)
    {
        if (!Terminal.Selection.IsEmpty) return; // utilizatorul selecteaza text
        if (CallsignAt(e) is { } m) _vm?.SelectCallsign(m.Callsign);
        else if (WordAt(e) is { } word) _vm?.SelectWord(word.Text);   // Contest: numar / schimb
    }

    /// <summary>
    /// Cuvantul (litere, cifre, '/') de sub mouse, doar din textul decodat simplu: nu din indicative,
    /// ora, textul trimis (au culoare proprie) si nici din cuvantul inca in curs de decodare.
    /// </summary>
    private (string Text, TextPointer Start, TextPointer End)? WordAt(MouseEventArgs e)
    {
        var pos = Terminal.GetPositionFromPoint(e.GetPosition(Terminal), false);
        if (pos?.Parent is not Run run || run == _pendingRun || run.Tag != null
            || run.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue) return null;
        string text = run.Text;
        int i = run.ContentStart.GetOffsetToPosition(pos);
        if (i < 0 || i > text.Length) return null;
        static bool Part(char c) => char.IsLetterOrDigit(c) || c == '/';
        int start = i, end = i;
        while (start > 0 && Part(text[start - 1])) start--;
        while (end < text.Length && Part(text[end])) end++;
        if (end <= start) return null;
        return (text[start..end], run.ContentStart.GetPositionAtOffset(start)!, run.ContentStart.GetPositionAtOffset(end)!);
    }

    private WordHighlightAdorner? _grabHighlight;

    /// <summary>Contest: cuvantul de sub mouse care se poate prelua - mana si evidentiere, ca la indicative.</summary>
    private bool ShowGrabHighlight(MouseEventArgs e)
    {
        if (_vm == null || WordAt(e) is not { } word || !_vm.CanGrabWord(word.Text)) { HideGrabHighlight(); return false; }
        var rect = Rect.Union(word.Start.GetCharacterRect(LogicalDirection.Forward), word.End.GetCharacterRect(LogicalDirection.Backward));
        if (_grabHighlight == null && AdornerLayer.GetAdornerLayer(Terminal) is { } layer)
        {
            _grabHighlight = new WordHighlightAdorner(Terminal);
            layer.Add(_grabHighlight);
        }
        if (_grabHighlight != null) _grabHighlight.Rect = rect;
        return true;
    }

    private void HideGrabHighlight()
    {
        if (_grabHighlight != null) _grabHighlight.Rect = null;
    }

    private void OnTerminalMouseLeave(object sender, MouseEventArgs e) => HideGrabHighlight();

    /// <summary>Textul s-a mutat sub mouse: evidentierea veche nu mai e pe cuvant.</summary>
    private void OnTerminalScrolled(object sender, ScrollChangedEventArgs e)
    {
        HideGrabHighlight();
        // derulat de utilizator (textul nou schimba doar inaltimea, nu pozitia, cand nu esti la capat)
        if (e.VerticalChange != 0) _lastTerminalScroll = DateTime.UtcNow;
    }

    /// <summary>Dupa atata timp fara derulare, terminalul revine singur la textul nou.</summary>
    public static readonly TimeSpan ScrollBackDelay = TimeSpan.FromSeconds(15);

    private readonly System.Windows.Threading.DispatcherTimer _scrollBackTimer;
    private DateTime _lastTerminalScroll;

    /// <summary>Ai derulat in urma si nu mai umbli de 15 s: terminalul sare la capat (textul nou).</summary>
    private void ReturnToLatestText()
    {
        bool atEnd = Terminal.VerticalOffset + Terminal.ViewportHeight >= Terminal.ExtentHeight - 2;
        if (atEnd || DateTime.UtcNow - _lastTerminalScroll < ScrollBackDelay) return;
        // nu in timpul unei selectii cu mouse-ul
        if (Mouse.LeftButton == MouseButtonState.Pressed) return;
        Terminal.ScrollToEnd();
    }

    private void OnTerminalDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CallsignAt(e) is not { } m) return;
        _vm?.OpenQrz(m.Callsign);
        e.Handled = true;
    }

    private void OnTerminalMouseMove(object sender, MouseEventArgs e)
    {
        // RichTextBox arata mereu cursorul de text: mana doar deasupra indicativelor
        // si (cu fereastra Contest deschisa) deasupra numerelor / schimbului care se pot prelua
        bool call = CallsignAt(e) != null;
        bool grab = !call && ShowGrabHighlight(e);
        if (call) HideGrabHighlight();
        Terminal.Cursor = call || grab ? Cursors.Hand : null;
    }

    // ------------------------------------------------------------------
    // Lista statiilor
    // ------------------------------------------------------------------

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RttyDecoderViewModel.ShowStations)) UpdateStationsColumn();
        if (_vm == null) return;
        if (e.PropertyName == nameof(RttyDecoderViewModel.IsRunning)) Waterfall.MarkBoundary(_vm.IsRunning ? "START" : "STOP");
        if (e.PropertyName == nameof(RttyDecoderViewModel.SourceName)) Waterfall.MarkBoundary(_vm.SourceName);
        if (e.PropertyName == nameof(RttyDecoderViewModel.IsTransmitting)) Waterfall.MarkBoundary(_vm.IsTransmitting ? "TX" : "RX");
    }

    private void UpdateStationsColumn()
    {
        if (_vm == null) return;
        if (_vm.ShowStations)
        {
            StationsColumn.Width = _stationsWidth;
        }
        else
        {
            if (StationsColumn.Width.Value > 0) _stationsWidth = StationsColumn.Width;
            StationsColumn.Width = new GridLength(0);
        }
    }

    private static HeardStationRow? RowAt(MouseButtonEventArgs e) =>
        (e.OriginalSource as FrameworkElement)?.DataContext as HeardStationRow ??
        (e.OriginalSource as FrameworkContentElement)?.DataContext as HeardStationRow;

    private void OnStationClick(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e) is { } row) _vm?.SelectCallsign(row.Callsign);
    }

    /// <summary>Dublu click pe o statie: QSY pe frecventa unde a fost auzita (QRZ.com e in meniul de la click dreapta).</summary>
    private void OnStationDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e) is { } row) _vm?.QsyToStation(row);
    }

    /// <summary>Click dreapta selecteaza randul de sub mouse; meniul lucreaza pe el.</summary>
    private void OnStationRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e) is { } row) StationsGrid.SelectedItem = row;
    }

    private HeardStationRow? SelectedStation => StationsGrid.SelectedItem as HeardStationRow;

    private void OnStationMenuOpened(object sender, RoutedEventArgs e)
    {
        var row = SelectedStation;
        StationQrzItem.IsEnabled = StationCopyItem.IsEnabled = row != null;
        StationQsyItem.IsEnabled = row?.Spot != null;
        StationQrzItem.Header = row != null ? $"_Look-up QRZ.com ({row.Callsign.HomeCall})" : "_Look-up QRZ.com";
        StationQsyItem.Header = row?.FrequencyText is { Length: > 0 } f ? $"_QSY pe frecventa lui ({f})" : "_QSY pe frecventa lui";
    }

    private void OnStationQrz(object sender, RoutedEventArgs e)
    {
        if (SelectedStation is { } row) _vm?.OpenQrz(row.Callsign);
    }

    private void OnStationQsy(object sender, RoutedEventArgs e)
    {
        if (SelectedStation is { } row) _vm?.QsyToStation(row);
    }

    private void OnStationCopy(object sender, RoutedEventArgs e)
    {
        if (SelectedStation is { } row) _vm?.SelectCallsign(row.Callsign);
    }

    private void OnMyCallKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box) return;
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        Keyboard.ClearFocus();
    }

    private void OnSaveStations(object sender, RoutedEventArgs e) => SaveStationsDialog();

    /// <summary>Dialogul de salvare a listei statiilor (CSV) - si pentru meniul gazdei.</summary>
    public void SaveStationsDialog()
    {
        if (_vm == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Salveaza lista statiilor",
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"statii_{DateTime.UtcNow:yyyyMMdd_HHmm}.csv",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, _vm.Callsigns.ToCsv());
        }
        catch (Exception ex)
        {
            _vm.Message = "Nu pot salva: " + ex.Message;
        }
    }

    /// <summary>Dialogul de deschidere a unui fisier WAV - si pentru meniul gazdei.</summary>
    public void OpenWavDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Deschide o inregistrare RTTY",
            Filter = "Fisiere WAV (*.wav)|*.wav|Toate fisierele (*.*)|*.*",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) _vm?.OpenFileCommand.Execute(dlg.FileName);
    }

    private void OnSaveText(object sender, RoutedEventArgs e) => SaveTextDialog();

    /// <summary>Dialogul de salvare a textului receptionat - si pentru meniul gazdei.</summary>
    public void SaveTextDialog()
    {
        var dlg = new SaveFileDialog
        {
            Title = "Salveaza textul receptionat",
            Filter = "Text (*.txt)|*.txt",
            FileName = $"rtty_{DateTime.Now:yyyyMMdd_HHmm}.txt",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, _text.ToString());
        }
        catch (Exception ex)
        {
            if (_vm != null) _vm.Message = "Nu pot salva: " + ex.Message;
        }
    }
}
