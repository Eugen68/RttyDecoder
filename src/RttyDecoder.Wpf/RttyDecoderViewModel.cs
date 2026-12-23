using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Windows.Input;
using System.Windows.Threading;
using HamCallsign;
using RttyDecoder.Audio;
using RttyDecoder.Core;
using RttyDecoder.Core.Dsp;

namespace RttyDecoder.Wpf;

/// <summary>
/// ViewModel-ul decodorului: leaga <see cref="RttyReceiver"/> de o sursa audio (placa de sunet sau
/// fisier WAV) si de interfata. Se creeaza pe firul UI. Gazda (aplicatia) salveaza/incarca
/// setarile prin <see cref="ExportSettings"/> / <see cref="ImportSettings"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class RttyDecoderViewModel : ObservableObject, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly object _textLock = new();
    private readonly StringBuilder _pendingText = new();
    private string? _pendingProvisional;
    private object? _pendingStatus; // RttyStatus impachetat, schimbat atomic intre fire
    private bool _syncing;

    private IAudioSource? _source;
    private WavFileSource? _file;
    private long _sourceRequest;
    private bool _disposed;

    public RttyDecoderViewModel() : this(new RttyReceiver()) { }

    /// <summary>Receptor furnizat de gazda; ViewModel-ul preia responsabilitatea Dispose.</summary>
    public RttyDecoderViewModel(RttyReceiver receiver)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        Receiver = receiver ?? throw new ArgumentNullException(nameof(receiver));
        Receiver.TextReceived += t => { lock (_textLock) _pendingText.Append(t); };
        Receiver.ProvisionalTextChanged += t => _pendingProvisional = t;
        Receiver.StatusUpdated += s =>
        {
            Volatile.Write(ref _pendingStatus, s);
            Scope.SetTones(s.MarkFrequencyHz, s.MarkFrequencyHz + (s.Reverse ? -RttySettings.ShiftHz : RttySettings.ShiftHz));
        };
        Receiver.SpectrumAvailable += row => SpectrumRow?.Invoke(row);
        Receiver.SpectrumFrameAvailable += frame => SpectrumFrame?.Invoke(frame);
        Receiver.SettingsChanged += s => _dispatcher.BeginInvoke(() => SyncFromSettings(s));
        Receiver.Message += m => _dispatcher.BeginInvoke(() => Message = m);

        Monitor = new AudioMonitor();
        Monitor.Volume = (float)(_monitorVolume / 100.0);
        Monitor.Underrun += () => _dispatcher.BeginInvoke(() =>
        {
            _monitorGaps++;
            UpdateMonitorToolTip();
        });
        Monitor.Failed += e => _dispatcher.BeginInvoke(() =>
        {
            MonitorOn = false;
            Message = "Monitorizarea s-a oprit: " + e.Message;
        });

        StartStopCommand = new RelayCommand(() => { if (IsRunning) StopSource(); else StartLive(); });
        OpenFileCommand = new RelayCommand(p => { if (p is string path) OpenFile(path); });
        AutoTuneCommand = new RelayCommand(AutoTune, () => IsRunning);
        ReverseCommand = new RelayCommand(() =>
        {
            Receiver.ToggleReverse();
            SyncFromSettings(Receiver.Settings);
            TuningChanged?.Invoke();
        });
        ClearCommand = new RelayCommand(Clear);
        RefreshDevicesCommand = new RelayCommand(RefreshDevices);
        // click pe waterfall = alt semnal: QSY-ul pregatit de A-TUNE nu mai e pentru el
        SetFrequencyCommand = new RelayCommand(p => { if (p is double hz) { ForgetPendingQsy(); MarkFrequencyHz = hz; } });

        ClearStationsCommand = new RelayCommand(ClearStations);
        _callsigns = CreateTracker(new CallsignRecognizer());
        CreateVerifier();
        InitRig();
        InitTx();
        HeardStationsView = CreateStationsView();

        RefreshDevices();
        SyncFromSettings(Receiver.Settings);

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => Drain(), _dispatcher);
        _timer.Start();
    }

    public RttyReceiver Receiver { get; }

    /// <summary>Indicatorul de acord (elipsele Mark/Space), alimentat cu acelasi semnal ca decodorul.</summary>
    public TuningScope Scope { get; } = new();

    // ------------------------------------------------------------------
    // Evenimente catre View
    // ------------------------------------------------------------------

    /// <summary>Text decodat de adaugat in terminal (pe firul UI).</summary>
    public event Action<string>? TextAppended;

    /// <summary>
    /// Acordul s-a schimbat (click/rotita pe waterfall, A-TUNE, NORM/REV, frecventa statiei) - nu si
    /// deriva AFC. Pe firul UI.
    /// </summary>
    public event Action? TuningChanged;

    /// <summary>Mesaj al aplicatiei de adaugat in terminal, nu text decodat (pe firul UI).</summary>
    public event Action<string>? InfoAppended;

    /// <summary>Terminalul trebuie golit (pe firul UI).</summary>
    public event Action? TerminalCleared;

    /// <summary>Rand de spectru pentru waterfall - pe firul audio (WaterfallControl.PushRow e thread-safe).</summary>
    public event Action<float[]>? SpectrumRow;
    public event Action<SpectrumFrame>? SpectrumFrame;

    // ------------------------------------------------------------------
    // Comenzi
    // ------------------------------------------------------------------

    public ICommand StartStopCommand { get; }
    public ICommand OpenFileCommand { get; }
    public ICommand AutoTuneCommand { get; }
    public ICommand ReverseCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand RefreshDevicesCommand { get; }
    public ICommand SetFrequencyCommand { get; }

    // ------------------------------------------------------------------
    // Sursa audio
    // ------------------------------------------------------------------

    public ObservableCollection<AudioDevice> Devices { get; } = new();

    private AudioDevice? _selectedDevice;
    public AudioDevice? SelectedDevice
    {
        get => _selectedDevice;
        set => Set(ref _selectedDevice, value);
    }

    public IReadOnlyList<AudioChannel> Channels { get; } = Enum.GetValues<AudioChannel>();

    private AudioChannel _channel = AudioChannel.Left;
    public AudioChannel Channel
    {
        get => _channel;
        set => Set(ref _channel, value);
    }

    private bool _realTime = true;
    /// <summary>Fisierele WAV se redau in timp real (altfel cat de repede se poate).</summary>
    public bool RealTime
    {
        get => _realTime;
        set
        {
            if (Set(ref _realTime, value) && _file != null) _file.RealTime = value;
        }
    }

    /// <summary>Redarea in difuzoare a semnalului primit.</summary>
    public AudioMonitor Monitor { get; }

    private bool _monitorOn;
    /// <summary>MONITOR: semnalul primit se aude in difuzoare (placa aleasa in <see cref="MonitorDeviceId"/>).</summary>
    public bool MonitorOn
    {
        get => _monitorOn;
        set
        {
            if (!Set(ref _monitorOn, value)) return;
            if (value)
            {
                _monitorGaps = 0;
                _sdrSilences = 0;
                _sdrOutside = 0;
                _sdrDropouts = 0;
                _inputGaps = 0;
                UpdateMonitorToolTip();
                Monitor.Start();
                if (_file is { RealTime: false }) Message = "Monitorizare: se aude doar cu \"Timp real\" bifat.";
            }
            else
            {
                Monitor.Stop();
            }
        }
    }

    private string _monitorDeviceId = "";
    /// <summary>Unde se aude MONITOR: id-ul WASAPI al placii de redare (difuzoare, casti, cablu virtual); gol = implicita.</summary>
    public string MonitorDeviceId
    {
        get => _monitorDeviceId;
        set
        {
            value ??= "";
            if (!Set(ref _monitorDeviceId, value)) return;
            Monitor.SetPlayer(MonitorPlayerFactory(value));
        }
    }

    /// <summary>Iesirea MONITOR pentru un id (testele o inlocuiesc); null = placa implicita.</summary>
    internal Func<string, Func<NAudio.Wave.IWavePlayer>?> MonitorPlayerFactory { get; set; } = id =>
        string.IsNullOrEmpty(id) || !OperatingSystem.IsWindows() ? null : () => OpenMonitorOutput(id);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static NAudio.Wave.IWavePlayer OpenMonitorOutput(string id)
    {
        using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        var device = en.GetDevice(id);   // lipsa (deconectata): eroarea ajunge in Monitor.Failed
        return new NAudio.Wave.WasapiOut(device, NAudio.CoreAudioApi.AudioClientShareMode.Shared, true, 200);
    }

    /// <summary>Placile de redare pentru meniul MONITOR (gol pe alt sistem decat Windows).</summary>
    public static IReadOnlyList<AudioDevice> MonitorDevices() =>
        OperatingSystem.IsWindows() ? WasapiAfskSink.ListDevices() : Array.Empty<AudioDevice>();

    private int _monitorGaps, _sdrSilences, _sdrOutside, _sdrDropouts;
    private string _sdrLastDropout = "";
    private int _inputGaps;
    private string _lastInputGap = "";

    /// <summary>Modurile AGC ale receptorului SDR (pentru lista din fereastra).</summary>
    public IReadOnlyList<RttyDecoder.Core.Skimmer.SdrAgcMode> SdrAgcModes { get; } = Enum.GetValues<RttyDecoder.Core.Skimmer.SdrAgcMode>();

    private RttyDecoder.Core.Skimmer.SdrAgcMode _sdrAgc = RttyDecoder.Core.Skimmer.SdrAgcMode.Rapid;
    /// <summary>AGC-ul receptorului SDR din skimmer (intrarea "SDR"); se aplica din mers.</summary>
    public RttyDecoder.Core.Skimmer.SdrAgcMode SdrAgc
    {
        get => _sdrAgc;
        set
        {
            if (!Set(ref _sdrAgc, value)) return;
            if (_source is SdrAudioSource sdr) sdr.Agc = value;
        }
    }
    private bool _sdrNarrow;
    /// <summary>
    /// Intrarea "SDR": doar statia pe care e acordat decodorul (+-250 Hz in jurul Mark/Space), nu toti cei 3 kHz:
    /// AGC-ul si decodorul nu mai sunt deranjate de vecine. Se aplica din mers.
    /// </summary>
    public bool SdrNarrow { get => _sdrNarrow; set => Set(ref _sdrNarrow, value); }

    /// <summary>Mijlocul dintre Mark si Space (audio), pentru filtrul ingust; null cu filtrul oprit.</summary>
    private double? SdrNarrowCenter() =>
        _sdrNarrow ? _markFrequencyHz + (_reverse ? -RttySettings.ShiftHz / 2 : RttySettings.ShiftHz / 2) : null;

    private const string MonitorHelp =
        "Clic: se aude receptia (ce intra in decodor, si de la receptorul SDR). Clic dreapta: alegi unde se aude " +
        "(difuzoare, casti, cablu virtual). Atentie: daca intrarea e chiar iesirea aleasa (Stereo Mix, acelasi cablu), apare reactie.";

    private string _monitorToolTip = MonitorHelp;
    /// <summary>Ajutorul butonului Monitor, cu golurile de pana acum (sursa a intarziat) si rezerva la care a ajuns.</summary>
    public string MonitorToolTip { get => _monitorToolTip; private set => Set(ref _monitorToolTip, value); }

    private void UpdateMonitorToolTip()
    {
        string info = "";
        if (_monitorGaps > 0) info += $"\nGoluri de la pornire: {_monitorGaps} (sursa a intarziat); rezerva acum {Monitor.CurrentTargetMs:0} ms.";
        if (_sdrSilences > 0) info += $"\nReceptorul SDR a ramas fara frecventa de {_sdrSilences} ori (statia nu a raspuns la CAT peste {SdrAudioSource.HoldTuningMs / 1000} s): atunci e liniste.";
        if (_sdrOutside > 0) info += $"\nFrecventa receptorului SDR a iesit din banda IQ de {_sdrOutside} ori (prea aproape de marginea IQ-ului): atunci e liniste.";
        if (_inputGaps > 0) info += $"\nProbleme venite de la placa / cablu: {_inputGaps}; ultima {_lastInputGap}";
        if (_sdrDropouts > 0) info += $"\nCaderi ale audio-ului SDR (nu pauze intre emisii): {_sdrDropouts}; ultima {_sdrLastDropout}.";
        MonitorToolTip = info.Length == 0 ? MonitorHelp : MonitorHelp + "\n" + info;
    }

    private double _monitorVolume = 50;
    /// <summary>Volumul monitorizarii, 0-100.</summary>
    public double MonitorVolume
    {
        get => _monitorVolume;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (Set(ref _monitorVolume, value) && Monitor != null) Monitor.Volume = (float)(value / 100.0);
        }
    }

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (!Set(ref _isRunning, value)) return;
            OnPropertyChanged(nameof(StartStopText));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string StartStopText => IsRunning ? "STOP" : "START";

    private string _sourceName = "";
    public string SourceName
    {
        get => _sourceName;
        private set => Set(ref _sourceName, value);
    }

    private bool _isFile;
    public bool IsFile
    {
        get => _isFile;
        private set => Set(ref _isFile, value);
    }

    private double _fileProgress;
    public double FileProgress
    {
        get => _fileProgress;
        private set => Set(ref _fileProgress, value);
    }

    // ------------------------------------------------------------------
    // Starea
    // ------------------------------------------------------------------

    private string _snrText = "SNR: -";
    public string SnrText { get => _snrText; private set => Set(ref _snrText, value); }

    private string _levelText = "Nivel: -";
    public string LevelText { get => _levelText; private set => Set(ref _levelText, value); }

    private double _inputLevelDb = -100;
    /// <summary>Nivelul de intrare (dBFS), pentru indicator.</summary>
    public double InputLevelDb { get => _inputLevelDb; private set => Set(ref _inputLevelDb, value); }

    private string _provisionalText = "";
    public string ProvisionalText { get => _provisionalText; private set => Set(ref _provisionalText, value); }

    private string _decoderQueueText = "";
    public string DecoderQueueText { get => _decoderQueueText; private set => Set(ref _decoderQueueText, value); }

    private string _message = "";
    public string Message { get => _message; set => Set(ref _message, value); }

    // ------------------------------------------------------------------
    // Setarile decodorului (oglinda RttySettings)
    // ------------------------------------------------------------------

    public IReadOnlyList<RttyDecoderType> Decoders { get; } = Enum.GetValues<RttyDecoderType>();
    public IReadOnlyList<RttyTracking> TrackingModes { get; } = Enum.GetValues<RttyTracking>();

    private double _markFrequencyHz;
    public double MarkFrequencyHz
    {
        get => _markFrequencyHz;
        set
        {
            if (Set(ref _markFrequencyHz, value))
            {
                OnPropertyChanged(nameof(MarkText));
                OnMarkChangedForRig();
                // acordul schimbat de utilizator (nu deriva AFC): urmatorul text decodat primeste ora
                if (!_syncing) TuningChanged?.Invoke();
                Push(s => s.MarkFrequencyHz = value);
            }
        }
    }

    public string MarkText => $"MARK {MarkFrequencyHz.ToString("0", CultureInfo.InvariantCulture)} Hz  |  SPACE {(MarkFrequencyHz + (Reverse ? -170 : 170)).ToString("0", CultureInfo.InvariantCulture)} Hz";

    private bool _reverse;
    public bool Reverse
    {
        get => _reverse;
        private set
        {
            if (Set(ref _reverse, value))
            {
                OnPropertyChanged(nameof(ReverseText));
                OnPropertyChanged(nameof(MarkText));
                OnMarkChangedForRig();
            }
        }
    }

    public string ReverseText => Reverse ? "REV" : "NORM";

    private RttyDecoderType _decoder;
    public RttyDecoderType Decoder
    {
        get => _decoder;
        set
        {
            if (Set(ref _decoder, value))
            {
                OnPropertyChanged(nameof(IsChebyshev));
                OnPropertyChanged(nameof(WaterfallFilterWidthHz));
                OnPropertyChanged(nameof(IsClassic));
                OnPropertyChanged(nameof(IsChebyshevDecoder));
                OnPropertyChanged(nameof(UsesSquelch));
                OnPropertyChanged(nameof(CanAdjustSnrGate));
                OnPropertyChanged(nameof(CanAdjustSquelch));
                OnPropertyChanged(nameof(DecoderHelp));
                OnPropertyChanged(nameof(IsDeepRtty));
                if (value == RttyDecoderType.DeepRtty && !Receiver.IsDeepRttyReady) Message = "DeepRTTY: se incarca modelul...";
                Push(s => s.Decoder = value);
            }
        }
    }

    public bool IsDeepRtty => Decoder == RttyDecoderType.DeepRtty;

    public IReadOnlyList<DeepRttyLatency> DeepLatencies { get; } = [DeepRttyLatency.Turbo, DeepRttyLatency.Rapid, DeepRttyLatency.Normal];

    private DeepRttyLatency _deepLatency = DeepRttyLatency.Rapid;
    /// <summary>DeepRTTY: Turbo (~1,3 s), Rapid (~3,5 s, implicit) sau Normal (~6,5 s) pana la textul confirmat.</summary>
    public DeepRttyLatency DeepLatency
    {
        get => _deepLatency;
        set { if (Set(ref _deepLatency, value)) Push(s => s.DeepLatency = value); }
    }

    /// <summary>Filtrele Chebyshev: text clasic sau masurare SNR/AFC la DeepRTTY.</summary>
    public bool IsChebyshev => Decoder != RttyDecoderType.MatchedFilter;

    private RttyTracking _tracking;
    public RttyTracking Tracking { get => _tracking; set { if (Set(ref _tracking, value)) Push(s => s.Tracking = value); } }

    private bool _noiseBlanker;
    public bool NoiseBlanker { get => _noiseBlanker; set { if (Set(ref _noiseBlanker, value)) Push(s => s.NoiseBlanker = value); } }

    private double _noiseBlankerThreshold;
    public double NoiseBlankerThreshold { get => _noiseBlankerThreshold; set { if (Set(ref _noiseBlankerThreshold, value)) Push(s => s.NoiseBlankerThreshold = value); } }

    private bool _dnr;
    public bool Dnr { get => _dnr; set { if (Set(ref _dnr, value)) Push(s => s.Dnr = value); } }

    private double _dnrWidthHz;
    public double DnrWidthHz { get => _dnrWidthHz; set { if (Set(ref _dnrWidthHz, value)) Push(s => s.DnrWidthHz = value); } }

    private bool _snrGating;
    public bool SnrGating { get => _snrGating; set { if (Set(ref _snrGating, value)) { OnPropertyChanged(nameof(CanAdjustSnrGate)); Push(s => s.SnrGating = value); } } }

    private double _snrGatingK;
    public double SnrGatingK { get => _snrGatingK; set { if (Set(ref _snrGatingK, value)) Push(s => s.SnrGatingK = value); } }

    private bool _atc;
    public bool Atc { get => _atc; set { if (Set(ref _atc, value)) Push(s => s.Atc = value); } }

    private bool _flywheel;
    public bool Flywheel { get => _flywheel; set { if (Set(ref _flywheel, value)) Push(s => s.Flywheel = value); } }

    private double _sensitivityPercent;
    /// <summary>Sensibilitatea in procente (0-20), ca pe Android.</summary>
    public double SensitivityPercent { get => _sensitivityPercent; set { if (Set(ref _sensitivityPercent, value)) Push(s => s.Sensitivity = value / 100.0); } }

    private double _filterWidthHz;
    public double FilterWidthHz { get => _filterWidthHz; set { if (Set(ref _filterWidthHz, value)) { OnPropertyChanged(nameof(WaterfallFilterWidthHz)); Push(s => s.FilterWidthHz = value); } } }

    /// <summary>Zona filtrului pe waterfall: latimea filtrelor Chebyshev, doar cand decodeaza Chebyshev; altfel NaN (ascunsa).</summary>
    public double WaterfallFilterWidthHz => Decoder == RttyDecoderType.Chebyshev ? FilterWidthHz : double.NaN;

    private bool _usTty;
    public bool UsTty { get => _usTty; set { if (Set(ref _usTty, value)) Push(s => s.UsTty = value); } }

    private bool _squelch;
    /// <summary>SQL: textul decodorului clasic iese doar cand caracterele vin in ritmul RTTY.</summary>
    public bool Squelch { get => _squelch; set { if (Set(ref _squelch, value)) { OnPropertyChanged(nameof(CanAdjustSquelch)); Push(s => s.Squelch = value); } } }

    private double _squelchPercent;
    /// <summary>Pragul SQL in procente (10-80): proportia minima de caractere in ritm.</summary>
    public double SquelchPercent { get => _squelchPercent; set { if (Set(ref _squelchPercent, value)) Push(s => s.SquelchLevel = value / 100.0); } }

    public RttySettings ExportSettings() => Receiver.Settings;

    public void ImportSettings(RttySettings settings)
    {
        Receiver.ApplySettings(settings);
        SyncFromSettings(Receiver.Settings);
        SyncProfile(Receiver.Settings, infer: true);
    }

    private void Push(Action<RttySettings> change)
    {
        if (_syncing) return;
        Receiver.Update(change);
        // valorile pot fi corectate (limite, DNR minim pentru Matched Filter)
        SyncFromSettings(Receiver.Settings);
    }

    private void SyncFromSettings(RttySettings s)
    {
        Scope.SetTones(s.MarkFrequencyHz, s.MarkFrequencyHz + (s.Reverse ? -RttySettings.ShiftHz : RttySettings.ShiftHz));
        _syncing = true;
        try
        {
            MarkFrequencyHz = s.MarkFrequencyHz;
            Reverse = s.Reverse;
            Decoder = s.Decoder;
            Tracking = s.Tracking;
            NoiseBlanker = s.NoiseBlanker;
            NoiseBlankerThreshold = s.NoiseBlankerThreshold;
            Dnr = s.Dnr;
            DnrWidthHz = s.DnrWidthHz;
            SnrGating = s.SnrGating;
            SnrGatingK = s.SnrGatingK;
            Atc = s.Atc;
            Flywheel = s.Flywheel;
            SensitivityPercent = Math.Round(s.Sensitivity * 100, 1);
            FilterWidthHz = s.FilterWidthHz;
            UsTty = s.UsTty;
            Squelch = s.Squelch;
            DeepLatency = s.DeepLatency;
            SquelchPercent = Math.Round(s.SquelchLevel * 100);
        }
        finally
        {
            _syncing = false;
        }
        SyncProfile(s);
    }

    // ------------------------------------------------------------------
    // Actiuni
    // ------------------------------------------------------------------

    public void RefreshDevices()
    {
        string? selectat = SelectedDevice?.Id;
        Devices.Clear();
        try
        {
            foreach (var d in WasapiInputSource.ListDevices()) Devices.Add(d);
        }
        catch (Exception e)
        {
            Message = "Nu pot lista placile de sunet: " + e.Message;
        }
        Devices.Add(SdrAudioSource.Device);   // al doilea receptor din IQ-ul skimmer-ului (RSP1A)
        SelectedDevice = Devices.FirstOrDefault(d => d.Id == selectat)
                         ?? Devices.FirstOrDefault(d => d.IsDefault)
                         ?? Devices.FirstOrDefault();
    }

    /// <summary>Selecteaza dupa Id (din setarile salvate), daca dispozitivul exista.</summary>
    public void SelectDevice(string? id)
    {
        var d = Devices.FirstOrDefault(x => x.Id == id);
        if (d != null) SelectedDevice = d;
    }

    public void StartLive()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        StopSource();
        IAudioSource src = SelectedDevice?.Id == SdrAudioSource.DeviceId
            ? new SdrAudioSource(SdrTuning)
            : new WasapiInputSource(SelectedDevice?.Id, Channel);
        if (src is SdrAudioSource sdr) { sdr.Agc = SdrAgc; sdr.NarrowCenter = SdrNarrowCenter; }
        if (src is WasapiInputSource card)
            card.Log += text => _dispatcher.BeginInvoke(() =>
            {
                _inputGaps++;
                _lastInputGap = text;
                Message = text;
                UpdateMonitorToolTip();
            });
        if (src is SdrAudioSource sdr2)
        {
            sdr2.WentSilent += () => _dispatcher.BeginInvoke(() => { _sdrSilences++; UpdateMonitorToolTip(); });
            sdr2.WentOutside += () => _dispatcher.BeginInvoke(() => { _sdrOutside++; UpdateMonitorToolTip(); });
            sdr2.Dropout += (cause, ms) => _dispatcher.BeginInvoke(() =>
            {
                _sdrDropouts++;
                _sdrLastDropout = $"{DateTime.Now:HH:mm:ss}, {ms} ms: {cause}";
                Message = "Cadere audio SDR " + _sdrLastDropout;
                UpdateMonitorToolTip();
            });
        }
        try
        {
            Attach(src, file: false);
            Receiver.Start();
            src.Start();
            SourceName = src is SdrAudioSource ? src.Name : src.Name + $" ({src.SampleRate} Hz)";
            Message = src is SdrAudioSource
                ? "Receptorul SDR din skimmer: porneste skimmer-ul. Cu statia conectata (CAT) urmeaza VFO-ul; fara statie, dublu clic pe o statie in skimmer."
                : "";
        }
        catch (Exception e)
        {
            Detach();
            Receiver.Stop();
            Message = "Nu pot porni captura: " + e.Message;
        }
    }

    /// <summary>
    /// Decodeaza un fisier WAV. Cu DeepRTTY, asteapta intai incarcarea modelului (altfel inceputul
    /// fisierului s-ar pierde la decodarea rapida).
    /// </summary>
    public async void OpenFile(string path) => await OpenFileAsync(path);

    public async Task OpenFileAsync(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        StopSource();
        long request = _sourceRequest;
        WavFileSource src;
        try
        {
            src = new WavFileSource(path, RealTime, Channel);
        }
        catch (Exception e)
        {
            Message = "Nu pot deschide fisierul: " + e.Message;
            return;
        }
        if (Decoder == RttyDecoderType.DeepRtty && !Receiver.IsDeepRttyReady)
        {
            Message = "DeepRTTY: se incarca modelul...";
            await Receiver.WaitForModelAsync();
        }
        if (_disposed || request != _sourceRequest)
        {
            src.Dispose();
            return;
        }
        _file = src;
        Attach(src, file: true);
        AppendLocal($"\n--- {src.Name} ({src.SampleRate} Hz, {src.Channels} ch, {src.Duration:hh\\:mm\\:ss}) ---\n");
        Receiver.Start();
        SourceName = src.Name;
        Message = "";
        src.Start();
    }

    public void StopSource()
    {
        // Invalideaza si un OpenFileAsync care inca asteapta modelul.
        _sourceRequest++;
        var src = _source;
        if (src == null) return;
        Detach();
        Receiver.Stop(); // elibereaza citirea WAV daca asteapta loc in bufferul DeepRTTY
        try
        {
            src.Stop();
        }
        catch
        {
            // sursa deja oprita
        }
        src.Dispose();
        Receiver.Stop();
        IsRunning = false;
        IsFile = false;
    }

    private void Attach(IAudioSource src, bool file)
    {
        _source = src;
        IsFile = file;
        FileProgress = 0;
        IsRunning = true;
        src.SamplesAvailable += OnSamples;
        src.Stopped += OnSourceStopped;
    }

    private void Detach()
    {
        if (_source != null)
        {
            _source.SamplesAvailable -= OnSamples;
            _source.Stopped -= OnSourceStopped;
        }
        _source = null;
        _file = null;
    }

    private void OnSamples(float[] buffer, int count, int sampleRate)
    {
        // in timpul emisiei statia nu receptioneaza: decodarea sta (monitorizarea merge mai departe)
        // fisier decodat "cat de repede se poate": sunetul ar fi accelerat - nu il redam. Monitorul primul: nu
        // asteapta dupa decodor
        var file = _file;
        if (file == null || file.RealTime) Monitor.Write(buffer, count, sampleRate);
        if (!_tx.IsTransmitting)
        {
            KeepAudio(buffer.AsSpan(0, count), sampleRate);
            Receiver.Process(buffer.AsSpan(0, count), sampleRate, waitForDecoder: _file != null);
            Scope.Process(buffer.AsSpan(0, count), sampleRate);
        }
    }

    /// <summary>Pe firul sursei: sfarsitul fisierului sau o eroare (placa deconectata).</summary>
    private void OnSourceStopped(Exception? error)
    {
        var src = _source;
        if (error == null && src is WavFileSource)
        {
            if (!Receiver.TryFlush())
                error = new TimeoutException("DeepRTTY nu a confirmat finalul fisierului (timeout sau sesiune intrerupta).");
        }
        _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_source, src)) return; // deja oprita/inlocuita
            if (error != null) Message = "Sursa audio s-a oprit: " + error.Message;
            else if (src is WavFileSource) Message = "Fisier decodat.";
            Drain();
            StopSource();
        });
    }

    /// <summary>
    /// A-TUNE: perechea de tonuri din spectru, apoi care dintre ele e Mark (incadrarea caracterelor pe
    /// ultimele secunde, <see cref="RttyPolarity"/>) - decodorul se acordeaza pe Mark-ul real, cu
    /// NORM/REV pus dupa el. In subsidiar se calculeaza frecventa statiei pentru emisie (perechea
    /// semnalului pe 2125 / 2295); dublu click pe A-TUNE duce statia acolo (<see cref="QsyToPending"/>).
    /// </summary>
    private void AutoTune()
    {
        if (DateTime.UtcNow < _ignoreAutoTuneUntil) return;   // al doilea click al unui dublu click, dupa QSY
        // primul click al unui eventual dublu click: tine minte calculul afisat pana acum
        RememberBeforeAutoTune();
        if (Receiver.FindLowerTone() is not { } lower)
        {
            _pendingQsyDial = null;
            Message = "A-TUNE: semnal prea slab - acordeaza manual (click pe waterfall).";
            return;
        }
        var pol = DetectPolarity(lower);
        // polaritate nesigura (semnal scurt / slab): ca inainte, dupa NORM/REV-ul curent
        bool rev = pol.MarkIsLow is bool low ? !low : Reverse;
        double mark = Math.Round(rev ? lower + RttySettings.ShiftHz : lower, 1);
        Receiver.Update(s =>
        {
            s.MarkFrequencyHz = mark;
            s.Reverse = rev;
        });
        SyncFromSettings(Receiver.Settings);
        TuningChanged?.Invoke();
        Message = $"A-TUNE: Mark {mark.ToString("0", CultureInfo.InvariantCulture)} Hz, {(rev ? "REV" : "NORM")}"
                  + (pol.MarkIsLow == null ? " (polaritate nesigura - semnal prea scurt sau slab)" : "")
                  + PrepareQsy(Math.Round(lower, 1));
    }

    private void Clear()
    {
        lock (_textLock) _pendingText.Clear();
        Receiver.ClearDecoderState();
        ProvisionalText = "";
        _callsigns.ResetWord();
        TerminalCleared?.Invoke();
    }

    /// <summary>Mesaj al aplicatiei in terminal (nu text decodat: fara indicative).</summary>
    private void AppendLocal(string text) => InfoAppended?.Invoke(text);

    /// <summary>Pe firul UI: transfera textul si starea adunate de pe firele audio/DeepRTTY.</summary>
    private void Drain()
    {
        string? text = null;
        lock (_textLock)
        {
            if (_pendingText.Length > 0)
            {
                text = _pendingText.ToString();
                _pendingText.Clear();
            }
        }
        if (text != null)
        {
            TextAppended?.Invoke(text);
            _callsigns.Feed(text);
        }

        var p = Interlocked.Exchange(ref _pendingProvisional, null);
        if (p != null) ProvisionalText = Decoder == RttyDecoderType.DeepRtty ? p : "";

        if (Interlocked.Exchange(ref _pendingStatus, null) is RttyStatus st)
        {
            SnrText = $"SNR {st.SnrDb.ToString("0.0", CultureInfo.InvariantCulture)} dB";
            LevelText = $"Nivel {st.InputLevelDbfs.ToString("0", CultureInfo.InvariantCulture)} dBFS";
            InputLevelDb = st.InputLevelDbfs;
            if (Math.Abs(st.MarkFrequencyHz - MarkFrequencyHz) > 0.05)
            {
                // deriva AFC: doar afisam, fara sa trimitem inapoi in receptor
                _syncing = true;
                try { MarkFrequencyHz = Math.Round(st.MarkFrequencyHz, 1); }
                finally { _syncing = false; }
            }
        }

        var queue = Receiver.DeepRttyQueueStatus;
        DecoderQueueText = Decoder == RttyDecoderType.DeepRtty && IsRunning
            ? $"DeepRTTY: {queue.PendingAudioSeconds:0.0} s audio in asteptare"
                + (queue.Overruns > 0 ? $" | recuperari dupa suprasarcina: {queue.Overruns}" : "")
            : "";
        if (_file != null) FileProgress = _file.Progress;
        DrainTxEcho();
    }

    partial void OnMarkChangedForRig();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tx.Dispose();   // emisia oprita (PTT, FSK) inainte de orice
        _timer.Stop();
        StopSource();
        Monitor.Dispose();
        Receiver.Dispose();
    }
}
