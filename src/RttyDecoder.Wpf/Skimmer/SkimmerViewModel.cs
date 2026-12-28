using System.IO;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using HamCallsign;
using HamRig;
using HamSdr;
using RttyDecoder.Audio;
using RttyDecoder.Core;
using RttyDecoder.Core.DeepRtty;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>Ce ia skimmer-ul de la decodorul principal (statia, indicativele, concursul, QSY-ul).</summary>
public interface ISkimmerHost
{
    RigState RigState { get; }

    /// <summary>Frecventa RF a Mark-ului pe care e acum decodorul principal (null fara statie).</summary>
    double? DecoderMarkRfHz { get; }

    CallsignMatch? Recognize(string word);

    ContestCallState ContestStateOf(string call);

    /// <summary>Statia (si decodorul principal) pe statia gasita. True daca s-a facut QSY.</summary>
    bool QsyTo(long markRfHz, string? call);

    /// <summary>Pile Up: VFO-B (emisia la split) cu Mark-ul pe <paramref name="markRfHz"/>; frecventa VFO-B sau null.</summary>
    long? SetVfoB(long markRfHz);

    /// <summary>Modelul DeepRTTY al decodorului (acelasi, o singura copie in memorie).</summary>
    Task<DeepRttyModel?> GetDeepModelAsync();

    void OpenQrz(Callsign call);

    /// <summary>Indicativul propriu (semnatura spoturilor: "YO9VA-#").</summary>
    string MyCall { get; }

    /// <summary>
    /// Click pe un cuvant din textul unei statii: un indicativ merge in campul Indicativ al formularului Contest,
    /// restul (numar, zona, nume...) in campul potrivit, ca la click in terminalul decodorului. False = nimic preluat.
    /// </summary>
    bool TakeWord(string word, CallsignMatch? call) => false;
}

/// <summary>Skimmer-ul RTTY: receptorul IQ, statiile gasite si decodate, urmarirea VFO-ului.</summary>
public sealed partial class SkimmerViewModel : ObservableObject, IDisposable
{
    /// <summary>Pasul ferestrei (spectrul); lista se reface la doi pasi, urmarirea VFO-ului la patru.</summary>
    public const int TickMs = 250;

    private readonly ISkimmerHost _host;
    private readonly Func<SkimmerSettings, long, IIqSource> _sourceFactory;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly AutoLna _autoLna = new();
    private IIqSource? _source;
    private SkimmerSpotServer? _spots;
    private readonly SpotThrottle _throttle = new();
    private RttySkimmer? _skimmer;
    private readonly Dictionary<int, SkimmerRow> _rows = new();
    private volatile float[]? _spectrum;
    private int _tick;
    private bool _starting;

    public SkimmerViewModel(ISkimmerHost host, SkimmerSettings settings,
        Func<SkimmerSettings, long, IIqSource>? sourceFactory = null, Dispatcher? dispatcher = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        Settings = settings ?? new SkimmerSettings();
        Settings.Sanitize();
        _plan = PlanOf(Settings.Segments);
        _sourceFactory = sourceFactory ?? CreateSource;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
        _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(TickMs) };
        _timer.Tick += (_, _) => OnTick();
        StartStopCommand = new RelayCommand(() => { if (IsRunning) Stop(); else _ = StartAsync(); }, () => !_starting);
        LnaUpCommand = new RelayCommand(() => Lna++);
        LnaDownCommand = new RelayCommand(() => Lna--);
        ClearCommand = new RelayCommand(() =>
        {
            if (_skimmer == null) return;
            int n = Rows.Count;
            Journal("CLEAR", $"sterse {n} statii din meniu");
            _skimmer.Clear();
            SyncRows();
            Message = $"Clear: {n} statii sterse; se cauta din nou.";
        });
        RecordCommand = new RelayCommand(() => { if (IsRecording) StopRecording(); else StartRecording(); }, () => IsRunning);
    }

    public SkimmerSettings Settings { get; }

    /// <summary>Statiile, in ordinea frecventei.</summary>
    public ObservableCollection<SkimmerRow> Rows { get; } = new();

    public RelayCommand StartStopCommand { get; }
    public RelayCommand LnaUpCommand { get; }
    public RelayCommand LnaDownCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand RecordCommand { get; }

    /// <summary>Un rand nou de spectru (dB de la -Fs/2 la +Fs/2), pe firul UI, cu centrul si banda lui.</summary>
    public event Action<float[], long, int>? SpectrumUpdated;

    /// <summary>Lista s-a schimbat (statii noi, scoase, indicative): banda se redeseneaza.</summary>
    public event Action? RowsChanged;

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set { if (Set(ref _isRunning, value)) OnPropertyChanged(nameof(StartStopText)); }
    }

    public string StartStopText => IsRunning ? "OPRESTE" : "PORNESTE";

    private string _message = "Skimmer oprit. PORNESTE deschide receptorul (SDRplay sau WAV IQ).";
    public string Message { get => _message; set => Set(ref _message, value); }

    private string _status = "";
    public string Status { get => _status; private set => Set(ref _status, value); }

    private bool _overload;
    /// <summary>Receptorul e (sau a fost in ultimele 2 s) in suprasarcina.</summary>
    public bool Overload { get => _overload; private set => Set(ref _overload, value); }

    private string _gainText = "";
    public string GainText { get => _gainText; private set => Set(ref _gainText, value); }

    public long CenterHz => _source is ITunableIqSource t ? t.CenterHz : Settings.CenterHz;

    public int SampleRate => _source?.SampleRate ?? Settings.SampleRate;

    public double? DecoderMarkRfHz => _host.DecoderMarkRfHz;

    public bool IsRsp => Settings.Source == SkimmerSourceKind.Rsp;

    public bool IsHpsdr => Settings.Source == SkimmerSourceKind.Hpsdr;

    /// <summary>Receptor acordat de program (RSP sau HPSDR): banda IQ si urmarirea VFO-ului se pot alege.</summary>
    public bool IsTunable => Settings.Tunable;

    // ------------------------------------------------------------------
    // Setarile din fereastra (cele care se pot schimba din mers se aplica imediat)
    // ------------------------------------------------------------------

    public SkimmerSourceKind Source
    {
        get => Settings.Source;
        set { if (Settings.Source == value) return; Settings.Source = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsRsp)); OnPropertyChanged(nameof(IsHpsdr)); OnPropertyChanged(nameof(IsTunable)); NeedsRestart(); }
    }

    public int[] SampleRates => SkimmerSettings.SampleRates;

    public int SampleRateSetting
    {
        get => Settings.SampleRate;
        set { if (Settings.SampleRate == value) return; Settings.SampleRate = value; OnPropertyChanged(); NeedsRestart(); }
    }

    public int Lna
    {
        get => Settings.Lna;
        set
        {
            int max = _source is RspIqSource rsp && rsp.MaxLna > 0 ? rsp.MaxLna : 27;
            value = Math.Clamp(value, 0, max);
            if (Settings.Lna == value) return;
            Settings.Lna = value;
            Settings.RememberGainBand();
            _autoLna.Reset();
            OnPropertyChanged();
            ApplyRspOptions();
        }
    }

    public int GainReductionDb
    {
        get => Settings.GainReductionDb;
        set { value = Math.Clamp(value, 20, 59); if (Settings.GainReductionDb == value) return; Settings.GainReductionDb = value; Settings.RememberGainBand(); OnPropertyChanged(); ApplyRspOptions(); }
    }

    /// <summary>"LNA (40m)": banda careia ii apartin LNA-ul si IF-ul aratate.</summary>
    public string LnaLabel => Settings.GainBand.Length > 0 ? $"LNA ({Settings.GainBand})" : "LNA";

    public string GainReductionLabel => Settings.GainBand.Length > 0 ? $"Atenuare IF ({Settings.GainBand}, dB)" : "Atenuare IF (dB)";

    private string _rspStatusText = "SDRplay nu e pornit (porneste skimmer-ul)";
    /// <summary>Starea receptorului in fereastra de setari: suprasarcina in direct.</summary>
    public string RspStatusText { get => _rspStatusText; private set => Set(ref _rspStatusText, value); }

    /// <summary>
    /// Banda pe care asculta receptorul (VFO-ul statiei, altfel centrul): la schimbarea benzii se iau LNA-ul si IF-ul ei.
    /// </summary>
    internal void FollowGainBand()
    {
        var rig = _host.RigState;
        long hz = rig is { Connected: true, FrequencyHz: > 0 } ? rig.FrequencyHz : CenterHz;
        string? band = HamContest.Bands.FromFrequency(hz);
        string before = Settings.GainBand;
        if (Settings.SwitchGainBand(band))
        {
            _autoLna.Reset();
            OnPropertyChanged(nameof(Lna));
            OnPropertyChanged(nameof(GainReductionDb));
            ApplyRspOptions();
            Message = $"SDRplay: banda {band}, LNA {Settings.Lna} si IF -{Settings.GainReductionDb} dB tinute minte pentru ea.";
        }
        if (before != Settings.GainBand)
        {
            OnPropertyChanged(nameof(LnaLabel));
            OnPropertyChanged(nameof(GainReductionLabel));
        }
    }

    public bool Agc
    {
        get => Settings.Agc;
        set { if (Settings.Agc == value) return; Settings.Agc = value; OnPropertyChanged(); ApplyRspOptions(); }
    }

    public bool AutoLnaEnabled
    {
        get => Settings.AutoLna;
        set { if (Settings.AutoLna == value) return; Settings.AutoLna = value; _autoLna.Reset(); OnPropertyChanged(); ApplyRspOptions(); }
    }

    public string PpmText
    {
        get => Settings.Ppm.ToString("0.##", CultureInfo.InvariantCulture);
        set
        {
            if (!double.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double ppm) || !double.IsFinite(ppm)) return;
            ppm = Math.Clamp(ppm, -100, 100);
            if (Settings.Ppm == ppm) return;
            Settings.Ppm = ppm;
            OnPropertyChanged();
            ApplyRspOptions();
        }
    }

    public bool BroadcastNotch
    {
        get => Settings.BroadcastNotch;
        set { if (Settings.BroadcastNotch == value) return; Settings.BroadcastNotch = value; OnPropertyChanged(); ApplyRspOptions(); }
    }

    public string Serial
    {
        get => Settings.Serial;
        set { value = (value ?? "").Trim(); if (Settings.Serial == value) return; Settings.Serial = value; OnPropertyChanged(); NeedsRestart(); }
    }

    public string HpsdrHost
    {
        get => Settings.HpsdrHost;
        set { value = (value ?? "").Trim(); if (Settings.HpsdrHost == value) return; Settings.HpsdrHost = value; OnPropertyChanged(); NeedsRestart(); }
    }

    public static IReadOnlyList<KeyValuePair<int, string>> HpsdrProtocols { get; } =
    [
        new(0, "cel in care raspunde"),
        new(1, "1 (Metis, pana la 384 kHz)"),
        new(2, "2 (pana la 192 kHz)"),
    ];

    public int HpsdrProtocol
    {
        get => Settings.HpsdrProtocol;
        set { if (Settings.HpsdrProtocol == value) return; Settings.HpsdrProtocol = value; OnPropertyChanged(); NeedsRestart(); }
    }

    public bool Mirror
    {
        get => Settings.Mirror;
        set { if (Settings.Mirror == value) return; Settings.Mirror = value; OnPropertyChanged(); if (_skimmer != null) { _skimmer.Mirror = value; _skimmer.Clear(); } }
    }

    public bool FollowVfo
    {
        get => Settings.FollowVfo;
        set { if (Settings.FollowVfo == value) return; Settings.FollowVfo = value; OnPropertyChanged(); if (value) Follow(); }
    }

    /// <summary>Centrul fara statie / pentru WAV, in kHz.</summary>
    public string CenterKhzText
    {
        get => (Settings.CenterHz / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
        set
        {
            if (!double.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double khz) || !double.IsFinite(khz)) return;
            long hz = (long)Math.Round(khz * 1000);
            if (hz < 100_000 || hz > 2_000_000_000 || hz == Settings.CenterHz) return;
            Settings.CenterHz = hz;
            Interlocked.Exchange(ref _manualCenter, hz);
            OnPropertyChanged();
            OnPropertyChanged(nameof(CenterHz));
            // fara urmarirea VFO-ului receptorul se muta pe centrul scris
            if (_source is ITunableIqSource t && !(Settings.FollowVfo && _host.RigState.Connected)) t.Tune(hz);
        }
    }

    /// <summary>
    /// WAV IQ ales din meniu: sursa devine WAV, iar centrul se ia din fisier (chunk-ul "auxi" al inregistrarilor
    /// skimmer-ului, HDSDR, SDRuno, sau din nume) cand se gaseste. Intoarce centrul gasit, sau null.
    /// </summary>
    public long? ChooseWav(string path)
    {
        WavPath = path;
        Source = SkimmerSourceKind.Wav;
        if (WavIqReader.CenterOf(path) is not { } hz || hz < 100_000 || hz > 2_000_000_000) return null;
        Settings.CenterHz = hz;
        Interlocked.Exchange(ref _manualCenter, hz);
        OnPropertyChanged(nameof(CenterKhzText));
        OnPropertyChanged(nameof(CenterHz));
        return hz;
    }

    public string? WavPath
    {
        get => Settings.WavPath;
        set { if (Settings.WavPath == value) return; Settings.WavPath = value; OnPropertyChanged(); NeedsRestart(); }
    }

    public double DetectDb
    {
        get => Settings.DetectDb;
        set { value = Math.Clamp(value, 4, 30); if (Settings.DetectDb == value) return; Settings.DetectDb = value; OnPropertyChanged(); if (_skimmer != null) _skimmer.DetectDb = value; }
    }

    /// <summary>Pasii DeepRTTY pentru statiile obisnuite (cea acordata si Pile Up merg mereu pe Turbo).</summary>
    public IReadOnlyList<DeepRttyLatency> DeepLatencies { get; } = [DeepRttyLatency.Rapid, DeepRttyLatency.Normal];

    /// <summary>Pasul DeepRTTY al statiilor obisnuite: Rapid (~3,5 s, implicit) sau Normal (~6,5 s, jumatate din procesor).</summary>
    public DeepRttyLatency DeepLatency
    {
        get => Settings.DeepLatency;
        set
        {
            if (value != DeepRttyLatency.Normal) value = DeepRttyLatency.Rapid;
            if (Settings.DeepLatency == value) return;
            Settings.DeepLatency = value;
            OnPropertyChanged();
            if (_skimmer != null) _skimmer.DeepHop = DeepRttyConst.HopFor(value);   // decodoarele trec pe noul pas din mers
        }
    }

    // Mark-ul statiei pe care e acordat decodorul (0 = niciuna), pentru firul skimmer-ului: ea merge pe Turbo
    private long _priorityMark;

    private bool IsPriority(long markHz)
    {
        long m = Volatile.Read(ref _priorityMark);
        return m != 0 && Math.Abs(markHz - m) <= 60;
    }

    public int MaxDecoders
    {
        get => Settings.MaxDecoders;
        set { value = Math.Clamp(value, 1, 80); if (Settings.MaxDecoders == value) return; Settings.MaxDecoders = value; OnPropertyChanged(); if (_skimmer != null) _skimmer.MaxDecoders = value; }
    }

    // ------------------------------------------------------------------
    // Spoturi (telnet) pentru loggere
    // ------------------------------------------------------------------

    public bool SpotServer
    {
        get => Settings.SpotServer;
        set { if (Settings.SpotServer == value) return; Settings.SpotServer = value; OnPropertyChanged(); UpdateSpotServer(); }
    }

    public int SpotPort
    {
        get => Settings.SpotPort;
        set
        {
            value = Math.Clamp(value, 1, 65535);
            if (Settings.SpotPort == value) return;
            Settings.SpotPort = value;
            OnPropertyChanged();
            if (_spots != null) { StopSpotServer(); UpdateSpotServer(); }
        }
    }

    public bool SpotFromNetwork
    {
        get => Settings.SpotFromNetwork;
        set { if (Settings.SpotFromNetwork == value) return; Settings.SpotFromNetwork = value; OnPropertyChanged(); if (_spots != null) { StopSpotServer(); UpdateSpotServer(); } }
    }

    /// <summary>Semnatura spoturilor: indicativul propriu + "-#" (cum se recunosc skimmere-le in cluster).</summary>
    /// <summary>Semnatura spoturilor (indicativul propriu cu -#).</summary>
    public string SpotterCall => SpotterFor(_host.MyCall);

    public static string SpotterFor(string myCall) =>
        (string.IsNullOrWhiteSpace(myCall) ? "SKIMMER" : myCall.Trim().ToUpperInvariant()) + "-#";

    /// <summary>Serverul porneste cu skimmer-ul (daca e bifat) si se opreste cu el.</summary>
    private void UpdateSpotServer()
    {
        if (!(Settings.SpotServer && IsRunning)) { StopSpotServer(); return; }
        if (_spots != null) return;
        try
        {
            var server = new SkimmerSpotServer(SpotterFor(_host.MyCall), Settings.SpotPort, Settings.SpotFromNetwork);
            server.Log += text => _dispatcher.BeginInvoke(() => Message = text);
            server.Start();
            _spots = server;
            _throttle.Clear();
            Message = $"Spoturi: server pornit pe {(Settings.SpotFromNetwork ? "toate adresele" : "127.0.0.1")}:{server.Port} (in logger: Telnet / DX cluster).";
        }
        catch (Exception e)
        {
            Message = $"Spoturi: portul {Settings.SpotPort} nu se poate deschide - {e.Message}";
        }
    }

    private void StopSpotServer()
    {
        _spots?.Dispose();
        _spots = null;
    }

    /// <summary>
    /// O statie se spoteaza cand indicativul ei e sigur (<see cref="RunnerCallLevel.Confirmed"/>: CQ cu indicativ
    /// cunoscut, de doua ori, sau dupa "TU X CQ") si statia chiar e decodata; acelasi indicativ pe aceeasi frecventa doar o data la 10 minute.
    /// </summary>
    /// <summary>Spotul doar cu indicativul auzit de curand: dupa atatea secunde fara el in text nou, nu se mai trimite.</summary>
    public const double SpotFreshSeconds = 30;

    public static bool Spottable(SkimmerRow row, DateTime now) =>
        row.Call.Length > 0 && row.Decoding && row.CallLevel == RunnerCallLevel.Confirmed &&
        row.CallInTail && (now - row.CallHeardUtc).TotalSeconds <= SpotFreshSeconds;

    private void SendSpots()
    {
        if (_spots == null) return;
        var now = DateTime.UtcNow;
        foreach (var row in Rows)
        {
            if (!Spottable(row, now)) continue;
            var spot = new SkimmerSpot(row.Call, row.MarkHz, row.SnrDb, row.IsCq, now);
            if (_throttle.ShouldSpot(spot)) _spots.Send(spot);
        }
    }

    private long _manualCenter;

    /// <summary>Doar segmentele RTTY ale benzilor (implicit): FT8, CW, balizele si restul benzii nu se cauta deloc.</summary>
    public bool BandPlanOnly
    {
        get => Settings.BandPlanOnly;
        set
        {
            if (Settings.BandPlanOnly == value) return;
            Settings.BandPlanOnly = value;
            OnPropertyChanged();
            if (_skimmer != null && !PileupOn)   // cu Pile Up se cauta oricum doar fereastra DX-ului
            {
                // lista ramane: bifat pleaca doar statiile din afara segmentelor, debifat nu pleaca nimic
                ApplyFilterZones();
                _skimmer.RemoveOutsideAllowed("in afara segmentelor RTTY");
                SyncRows();
            }
            CheckBandPlan();
        }
    }

    /// <summary>Waterfall-ul (cu etichetele statiilor) deasupra spectrului.</summary>
    public bool ShowWaterfall
    {
        get => Settings.ShowWaterfall;
        set
        {
            if (Settings.ShowWaterfall == value) return;
            Settings.ShowWaterfall = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Lista fara textul decodat (Setari > Ascunde textul decodat): doar indicativele pe frecventa.</summary>
    public bool HideText
    {
        get => Settings.HideText;
        set
        {
            if (Settings.HideText == value) return;
            Settings.HideText = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Frecventa VFO-A a statiei (linia galbena punctata din banda); null fara statie.</summary>
    public double? VfoAHz => _host.RigState is { Connected: true, FrequencyHz: > 0 } rig ? rig.FrequencyHz : null;

    /// <summary>Frecventa de emisie la split (VFO-B, linia rosie punctata din banda); null fara split sau fara statie.</summary>
    public double? VfoBHz => _host.RigState is { Connected: true, Split: true, VfoBHz: > 0 } rig ? rig.TxFrequencyHz : null;

    /// <summary>Segmentele RTTY din banda vazuta acum (cele salvate; nu cele inca in editare).</summary>
    public IReadOnlyList<RttySegment> VisibleSegments =>
        RttyBandPlan.Within(_plan, CenterHz - SampleRate / 2.0, CenterHz + SampleRate / 2.0).ToList();

    private long _checkedCenter;

    /// <summary>Spune o data pe centru cand banda vazuta nu are niciun segment RTTY (nu se va gasi nimic).</summary>
    private void CheckBandPlan()
    {
        if (!IsRunning || !Settings.BandPlanOnly) return;
        long c = CenterHz;
        if (c == _checkedCenter) return;
        _checkedCenter = c;
        if (VisibleSegments.Count == 0)
            Message = $"In banda vazuta ({RigMath.FormatFrequency(c - SampleRate / 2)} - {RigMath.FormatFrequency(c + SampleRate / 2)}) nu e niciun segment RTTY: " +
                      "muta VFO-ul / centrul pe un segment, sau debifeaza \"doar segmente RTTY\".";
    }

    /// <summary>Intrarea audio IQ aleasa (null = implicita).</summary>
    public string? AudioDeviceId
    {
        get => Settings.AudioDeviceId;
        set { if (Settings.AudioDeviceId == value) return; Settings.AudioDeviceId = value; OnPropertyChanged(); NeedsRestart(); }
    }

    private void NeedsRestart()
    {
        if (IsRunning) Message = "Schimbarea se aplica la urmatoarea pornire (OPRESTE, apoi PORNESTE).";
    }

    // ------------------------------------------------------------------
    // Pornire / oprire
    // ------------------------------------------------------------------

    /// <summary>Unde porneste receptorul: langa VFO-ul statiei (un sfert de banda sub centru) sau centrul din setari.</summary>
    public static long StartCenter(SkimmerSettings s, RigState rig)
    {
        if (s.Tunable && s.FollowVfo && rig.Connected && rig.FrequencyHz > 0)
            return SdrFollow.FollowCenter(0, rig.FrequencyHz, s.SampleRate);
        return s.CenterHz;
    }

    private static IIqSource CreateSource(SkimmerSettings s, long center) => s.Source switch
    {
        SkimmerSourceKind.SoundCard => new RttyDecoder.Audio.WasapiIqSource(s.AudioDeviceId, center),
        SkimmerSourceKind.Wav => new WavIqSource(
            string.IsNullOrWhiteSpace(s.WavPath) ? throw new InvalidOperationException("alege un fisier WAV IQ") : s.WavPath, center, realTime: true),
        SkimmerSourceKind.Hpsdr => new HpsdrIqSource(s.SampleRate, center, s.HpsdrHost, s.HpsdrProtocol),
        _ => new RspIqSource(s.SampleRate, center, RspOptionsFor(s, 0)),
    };

    public static RspOptions RspOptionsFor(SkimmerSettings s, int extraLna) => new()
    {
        Lna = s.Lna + extraLna,
        GainReductionDb = s.GainReductionDb,
        Agc = s.Agc,
        Ppm = s.Ppm,
        BroadcastNotch = s.BroadcastNotch,
        Serial = s.Serial,
    };

    public async Task StartAsync()
    {
        if (IsRunning || _starting) return;
        _starting = true;
        IIqSource? source = null;
        RttySkimmer? skimmer = null;
        try
        {
            Settings.Sanitize();
            Message = "Pornesc: incarc DeepRTTY...";
            var model = await _host.GetDeepModelAsync();
            long center = StartCenter(Settings, _host.RigState);
            if (Settings.Source == SkimmerSourceKind.Rsp && Settings.SwitchGainBand(HamContest.Bands.FromFrequency(
                    _host.RigState is { Connected: true, FrequencyHz: > 0 } r ? r.FrequencyHz : center)))
            {
                OnPropertyChanged(nameof(Lna));
                OnPropertyChanged(nameof(GainReductionDb));
            }
            OnPropertyChanged(nameof(LnaLabel));
            OnPropertyChanged(nameof(GainReductionLabel));
            source = _sourceFactory(Settings, center);
            skimmer = new RttySkimmer(source.SampleRate, model == null ? null : model.RunConcurrent)
            {
                Mirror = Settings.Mirror,
                DetectDb = Settings.DetectDb,
                MaxDecoders = Settings.MaxDecoders,
                Allowed = Settings.BandPlanOnly ? InPlan : null,
                DeepHop = DeepRttyConst.HopFor(Settings.DeepLatency),
                Priority = IsPriority,
            };
            skimmer.SetCenter(source.CenterHz);
            skimmer.SpectrumRow += row => _spectrum = row;
            OpenJournal(skimmer, source);
            var s = skimmer;
            var src = source;
            // receptorul acordat de program isi stie centrul; la WAV / cablu virtual il da utilizatorul (si il poate
            // corecta din mers, cand muta LO-ul in programul SDR)
            Interlocked.Exchange(ref _manualCenter, Settings.CenterHz);
            void Deliver(float[] iq, int pairs, int rate)
            {
                long c = src is ITunableIqSource ? src.CenterHz : Interlocked.Read(ref _manualCenter);
                s.Feed(iq, pairs, c);
                Record(iq, pairs, rate, c);
                if (SkimmerIqTap.HasListeners) SkimmerIqTap.Publish(iq, pairs, rate, c, Settings.Mirror);
            }
            // SDRplay: firul driverului doar copiaza IQ-ul; skimmer-ul, inregistrarea, receptorul SDR al decodorului,
            // decodorul si Monitor-ul lucreaza pe firul predarii (prioritate peste normal). O intarziere a lor (GC,
            // procesor ocupat) nu mai tine pe loc driverul, care altfel arunca esantioane: goluri in sunet.
            // (Cablul virtual are deja predarea lui.)
            // HPSDR la fel: firul care citeste reteaua nu trebuie tinut pe loc (pachetele UDP s-ar pierde)
            if (source is RspIqSource or HpsdrIqSource)
            {
                var handoff = _handoff = new IqHandoff(source.SampleRate, Deliver,
                    text => _dispatcher.BeginInvoke(() => Message = text), label: source is HpsdrIqSource ? "HPSDR" : "SDRplay");
                source.Iq += (iq, pairs, rate) => handoff.Write(iq.AsSpan(0, 2 * pairs), pairs);
            }
            else source.Iq += Deliver;
            source.Log += text => _dispatcher.BeginInvoke(() => Message = text);
            if (source is WavIqSource wav)
                wav.Finished += () => _dispatcher.BeginInvoke(() => { if (ReferenceEquals(_source, src)) WavFinished(); });
            _autoLna.Reset();
            // HPSDR: cautarea in retea (si pornirea aplicatiei pe TRX-duo, pana la 15 s) nu tine fereastra pe loc
            if (source is HpsdrIqSource)
            {
                Message = string.IsNullOrEmpty(Settings.HpsdrHost) ? "Caut receptorul HPSDR in retea..." : $"Caut receptorul HPSDR la {Settings.HpsdrHost}...";
                await Task.Run(source.Start);
            }
            else source.Start();
            _source = source;
            _skimmer = skimmer;
            ClearRows();
            IsRunning = true;
            _tick = 0;
            _timer.Start();
            Message = (model == null ? "DeepRTTY indisponibil: skimmer-ul gaseste statiile, dar nu le decodeaza. " : "") +
                      $"Skimmer pornit: {source.Name}, {source.SampleRate / 1000} kHz in jurul {RigMath.FormatFrequency(source.CenterHz)}.";
            UpdateSpotServer();
            OnPropertyChanged(nameof(CenterHz));
            OnPropertyChanged(nameof(SampleRate));
            UpdateGain();
        }
        catch (Exception e)
        {
            try { source?.Dispose(); } catch { }
            skimmer?.Dispose();
            CloseJournal("nu a pornit: " + e.Message);
            Message = "Skimmer: nu porneste - " + e.Message;
        }
        finally
        {
            _starting = false;
            CommandManager_Refresh();
        }
    }

    /// <summary>Fisierul WAV s-a terminat: ultima stare a listei, apoi oprire ca la OPRESTE (jurnalul primeste FINAL si STOP).</summary>
    internal void WavFinished()
    {
        if (_skimmer == null) return;
        SyncRows();
        Stop("sfarsitul fisierului WAV");
        Message = "WAV IQ terminat, skimmer oprit." + (_lastJournal != null ? $" Jurnal: {_lastJournal}" : "");
    }

    private string? _lastJournal;

    private IqHandoff? _handoff;

    public void Stop() => Stop("oprit");

    private void Stop(string why)
    {
        StopPileup("oprit odata cu skimmer-ul");
        _timer.Stop();
        StopSpotServer();
        var source = _source;
        var skimmer = _skimmer;
        if (skimmer != null) _lastSeconds = skimmer.Seconds;
        _source = null;
        _skimmer = null;
        try { source?.Stop(); } catch { }
        try { source?.Dispose(); } catch { }
        var handoff = _handoff;
        _handoff = null;
        try { handoff?.Dispose(); } catch { }
        skimmer?.Dispose();
        if (IsRunning) Message = "Skimmer oprit (receptorul eliberat).";
        StopRecording();   // dupa sursa: tot IQ-ul primit ajunge in fisier; mesajul arata unde
        string? journal = _lastJournal = CloseJournal(why);
        if (journal != null) Message += $" Jurnal: {journal}";
        IsRunning = false;
        Overload = false;
        _hpsdrOverloads = 0;
        if (HpsdrOverload) { HpsdrOverload = false; OnPropertyChanged(nameof(HpsdrOverload)); }
        RspStatusText = "SDRplay nu e pornit (porneste skimmer-ul)";
        Status = "";
    }

    public void Dispose() => Stop();

    private static void CommandManager_Refresh() => System.Windows.Input.CommandManager.InvalidateRequerySuggested();

    // ------------------------------------------------------------------
    // Jurnalul statiilor: un fisier text la fiecare pornire (intrari, iesiri si de ce, frecvente, indicative)
    // ------------------------------------------------------------------

    private SkimmerJournal? _journal;
    private long _journalCenter, _journalRig;
    private bool _journalTx;
    private int _journalMinute;

    /// <summary>Fisierul jurnalului de acum (null: oprit sau jurnalul dezactivat).</summary>
    public string? JournalPath => _journal?.Path;

    /// <summary>Folderul jurnalelor (creat daca lipseste).</summary>
    public string JournalFolder
    {
        get
        {
            string dir = Settings.JournalFolderOrDefault();
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public bool SaveJournal
    {
        get => Settings.SaveJournal;
        set
        {
            if (Settings.SaveJournal == value) return;
            Settings.SaveJournal = value;
            OnPropertyChanged();
            if (value && _skimmer != null && _source != null && _journal == null) OpenJournal(_skimmer, _source);
            else if (!value && _journal != null) Message = $"Jurnal oprit: {CloseJournal("jurnal dezactivat din meniu")}";
        }
    }

    private void OpenJournal(RttySkimmer skimmer, IIqSource source)
    {
        if (!Settings.SaveJournal) return;
        try
        {
            var j = SkimmerJournal.Create(JournalFolder, DateTime.UtcNow);
            var rig = _host.RigState;
            j.Header(
                $"Sursa: {source.Name}, {source.SampleRate / 1000} kHz, centrul {Khz(source.CenterHz)} kHz" +
                (source is WavIqSource && Settings.WavPath is { Length: > 0 } wavPath ? $"\nFisier: {wavPath}" : "") +
                $"\nPrag {Settings.DetectDb:0} dB, {Settings.MaxDecoders} decodoare, " +
                $"pauza dupa {skimmer.IdleAfterSeconds:0} s, scoasa din pauza dupa {skimmer.KeepIdleSeconds:0} s, " +
                $"{(Settings.BandPlanOnly ? "doar segmentele RTTY" : "toata banda")}{(Settings.Mirror ? ", spectru inversat" : "")}" +
                $"\nStatia: {(rig.Connected ? $"{Khz(rig.FrequencyHz)} kHz {rig.Mode}" : "neconectata")}" +
                $"\nProcesor: {Environment.ProcessorCount} nuclee");
            j.Attach(skimmer);
            _journal = j;
            _journalCenter = source.CenterHz;
            _journalRig = rig.Connected ? rig.FrequencyHz : 0;
            _journalTx = rig.Transmitting;
            _journalMinute = 0;
            _lastSeconds = 0;
            j.Note(skimmer.Seconds, "START", $"{source.Name}, centrul {Khz(source.CenterHz)} kHz");
            OnPropertyChanged(nameof(JournalPath));
        }
        catch (Exception e) { Message = "Jurnalul nu se poate scrie: " + e.Message; }
    }

    /// <summary>Inchide jurnalul (cu un rand STOP si starea de la final); intoarce fisierul.</summary>
    private string? CloseJournal(string why)
    {
        var j = _journal;
        if (j == null) return null;
        _journal = null;
        // lista de la final: ce s-a vazut pana la urma, cu tot textul (pentru comparat cu ce era pe banda)
        foreach (var r in Rows)
        {
            var st = r.Station;
            j.Note(_lastSeconds, "FINAL", $"#{r.Id,-5} {Khz(r.MarkHz),10} {r.SnrDb,4:+0;-0} dB  {r.Call,-10} " +
                $"{(r.Idle ? "in pauza" : st.Decoding ? "decodata" : "fara decodor")}, {st.CharCount} car. | {SkimmerJournal.OneLine(st.Text, 300)}");
        }
        j.Note(_lastSeconds, "STOP", $"{why}; {Rows.Count} statii in lista");
        j.Dispose();
        OnPropertyChanged(nameof(JournalPath));
        return j.Path;
    }

    private double _lastSeconds;

    /// <summary>kHz cu punct zecimal, ca restul jurnalului, oricare ar fi setarile regionale ale Windows.</summary>
    private static string Khz(double hz) => (hz / 1000.0).ToString("F2", CultureInfo.InvariantCulture);

    private void Journal(string kind, string details) => _journal?.Note(_skimmer?.Seconds ?? _lastSeconds, kind, details);

    private void JournalCall(SkimmerRow row)
    {
        if (_journal == null || row.Call.Length == 0 || _skimmer == null) return;
        _journal.Call(_skimmer.Seconds, row.Id, row.MarkHz, row.SnrDb, row.Call);
    }

    /// <summary>Centrul mutat, statia mutata / pe emisie, rezumatul pe minut.</summary>
    private void UpdateJournal()
    {
        if (_journal == null || _skimmer is not { } k || _source is not { } src) return;
        _lastSeconds = k.Seconds;
        long center = src is ITunableIqSource ? src.CenterHz : Interlocked.Read(ref _manualCenter);
        if (center != _journalCenter)
        {
            _journalCenter = center;
            Journal("CENTRU", $"receptorul pe {Khz(center)} kHz");
        }
        var rig = _host.RigState;
        long f = rig.Connected ? rig.FrequencyHz : 0;
        if (f != _journalRig)
        {
            _journalRig = f;
            Journal("RIG", f > 0 ? $"{Khz(f)} kHz {rig.Mode}" + (rig.Split && rig.VfoBHz > 0 ? $", split TX {Khz(rig.VfoBHz)} kHz" : "") : "deconectata");
        }
        if (rig.Transmitting != _journalTx)
        {
            _journalTx = rig.Transmitting;
            Journal("RIG", rig.Transmitting ? "emisie" : "receptie");
        }
        int minute = (int)(k.Seconds / 60);
        if (minute > _journalMinute)
        {
            _journalMinute = minute;
            var calls = Rows.Where(r => !r.Idle && r.Call.Length > 0).Select(r => r.Call);
            double load = k.Load;
            Journal("STARE", $"{Rows.Count} statii ({k.IdleCount} in pauza, {k.PendingCount} in verificare), " +
                $"{k.DecoderCount} decodate din {k.DecoderLimit}" +
                (double.IsNaN(load) ? "" : $", procesor {load * 100:0}% din timp real") +
                (k.Overruns > 0 ? $", {k.Overruns} blocuri IQ pierdute" : "") +
                $" | active: {string.Join(" ", calls)}");
        }
    }

    // ------------------------------------------------------------------
    // Inregistrarea IQ (ce intra in skimmer: pentru proba pe IQ real si pentru reluarea unei benzi)
    // ------------------------------------------------------------------

    private readonly object _recLock = new();
    private IqRecorder? _recorder;
    private long _recordedPairs, _recordedFiles;
    private readonly List<Task> _closing = new();   // fisierele de dinaintea unei mutari a receptorului, inca inchizandu-se

    /// <summary>Sub atata spatiu liber pe disc inregistrarea nu porneste / se opreste singura.</summary>
    public const long MinFreeBytes = 1L << 30;

    private bool _isRecording;
    public bool IsRecording { get => _isRecording; private set { if (Set(ref _isRecording, value)) OnPropertyChanged(nameof(RecordText)); } }

    private string _recordInfo = "";
    /// <summary>Butonul: "● REC" oprit, "■ 02:15 · 210 MB" in timpul inregistrarii.</summary>
    public string RecordText => IsRecording ? "■ " + _recordInfo : "● REC";

    /// <summary>Folderul inregistrarilor (creat daca lipseste).</summary>
    public string IqFolder
    {
        get
        {
            string dir = Settings.IqFolderOrDefault();
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public void StartRecording()
    {
        if (!IsRunning || _source is not { } src || IsRecording) return;
        try
        {
            string dir = IqFolder;
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!).AvailableFreeSpace;
            if (free < MinFreeBytes)
            {
                Message = $"Inregistrarea IQ nu porneste: doar {free / 1e9:0.0} GB liberi in {dir}.";
                return;
            }
            long center = src is ITunableIqSource ? src.CenterHz : Interlocked.Read(ref _manualCenter);
            var rec = NewRecorder(dir, src.SampleRate, center);
            lock (_recLock) { _recorder = rec; _recordedPairs = 0; _recordedFiles = 1; }
            _recordInfo = "00:00 · 0 MB";
            IsRecording = true;
            Journal("IQ", $"inregistrare pornita: {rec.Path}");
            Message = $"Inregistrez IQ ({src.SampleRate / 1000} kHz, {src.SampleRate * 4 * 60 / 1e6:0} MB/minut) in {rec.Path}";
        }
        catch (Exception e) { Message = "Inregistrarea IQ nu porneste: " + e.Message; }
    }

    private static IqRecorder NewRecorder(string dir, int rate, long center)
    {
        var now = DateTime.UtcNow;
        string path = Path.Combine(dir, IqRecorder.FileName(now, center, rate));
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, Path.GetFileNameWithoutExtension(IqRecorder.FileName(now, center, rate)) + $"_{i}.wav");
        return new IqRecorder(path, rate, center);
    }

    /// <summary>Pe firul receptorului. Receptorul mutat (dupa VFO): fisier nou, cu centrul nou in antet si in nume.</summary>
    private void Record(float[] iq, int pairs, int rate, long center)
    {
        IqRecorder? old = null;
        lock (_recLock)
        {
            var rec = _recorder;
            if (rec == null) return;
            if (rec.CenterHz != center || rec.SampleRate != rate)
            {
                try
                {
                    _recordedPairs += rec.Pairs;
                    old = rec;
                    rec = _recorder = NewRecorder(Path.GetDirectoryName(rec.Path)!, rate, center);
                    _recordedFiles++;
                }
                catch (Exception) { _recorder = null; }
            }
            _recorder?.Write(iq, pairs);
        }
        if (old != null)
        {
            var closing = Task.Run(old.Dispose);   // nu tine receptorul cat se goleste coada pe disc
            lock (_recLock) { _closing.RemoveAll(t => t.IsCompleted); _closing.Add(closing); }
        }
    }

    public void StopRecording()
    {
        IqRecorder? rec;
        long files;
        Task[] closing;
        lock (_recLock) { rec = _recorder; _recorder = null; files = _recordedFiles; closing = _closing.ToArray(); _closing.Clear(); }
        if (!IsRecording && rec == null) return;
        IsRecording = false;
        try { Task.WaitAll(closing, 10_000); } catch (AggregateException) { }
        if (rec == null) return;
        rec.Dispose();
        string more = files > 1 ? $" ({files} fisiere: receptorul s-a mutat dupa VFO)" : "";
        string lost = rec.Dropped > 0 ? $"; {rec.Dropped} blocuri pierdute (discul nu a tinut pasul)" : "";
        Journal("IQ", rec.Error is { } err ? "inregistrare oprita: " + err.Message : $"inregistrare oprita: {rec.Path}{more}{lost}");
        Message = rec.Error is { } e
            ? $"Inregistrarea IQ oprita: {e.Message}"
            : $"Inregistrare IQ salvata: {rec.Path}{more}{lost}";
    }

    /// <summary>Durata si marimea pe buton; oprire la eroare sau disc aproape plin.</summary>
    private void UpdateRecording()
    {
        IqRecorder? rec;
        long before;
        lock (_recLock) { rec = _recorder; before = _recordedPairs; }
        if (rec == null) { if (IsRecording) StopRecording(); return; }
        if (rec.Error != null) { StopRecording(); return; }
        double seconds = (before + rec.Pairs) / (double)rec.SampleRate;
        long bytes = (before + rec.Pairs) * 4;
        _recordInfo = $"{(int)(seconds / 60):00}:{(int)seconds % 60:00} · {bytes / 1e6:0} MB";
        OnPropertyChanged(nameof(RecordText));
        try
        {
            if (_tick % 40 == 0 && new DriveInfo(Path.GetPathRoot(Path.GetFullPath(rec.Path))!).AvailableFreeSpace < MinFreeBytes / 2)
            {
                StopRecording();
                Message = "Inregistrarea IQ oprita: discul e aproape plin.";
            }
        }
        catch (Exception) { }
    }

    // ------------------------------------------------------------------
    // Pasul ferestrei
    // ------------------------------------------------------------------

    private void OnTick()
    {
        if (_skimmer == null || _source == null) return;
        _tick++;
        if (_spectrum is { } row) { _spectrum = null; SpectrumUpdated?.Invoke(row, _skimmer.CenterHz, _skimmer.SampleRate); }
        if (_tick % 2 == 0) { SyncRows(); SendSpots(); }
        if (_tick % 4 == 0) { UpdateJournal(); UpdateRecording(); Follow(); if (_source is RspIqSource) FollowGainBand(); UpdateAutoLna(); UpdateStatus(); CheckBandPlan(); }
    }

    /// <summary>Receptorul dupa VFO-ul statiei (cand VFO-ul iese din banda utila sau ajunge pe linia de continuu).</summary>
    private void Follow()
    {
        if (!Settings.FollowVfo || _source is not ITunableIqSource t) return;
        var rig = _host.RigState;
        if (!rig.Connected || rig.FrequencyHz <= 0) return;
        long next = SdrFollow.FollowCenter(t.CenterHz, rig.FrequencyHz, t.SampleRate);
        if (next == t.CenterHz) return;
        t.Tune(next);
        Message = $"Receptorul mutat pe {RigMath.FormatFrequency(next)} (dupa VFO).";
        OnPropertyChanged(nameof(CenterHz));
    }

    private void ApplyRspOptions()
    {
        if (_source is RspIqSource rsp)
        {
            try { Message = rsp.ApplyOptions(RspOptionsFor(Settings, Settings.AutoLna ? _autoLna.Extra : 0)); }
            catch (Exception e) { Message = "SDRplay: " + e.Message; }
        }
        UpdateGain();
    }

    private long _hpsdrOverloads;
    private DateTime _hpsdrOverloadUtc;

    /// <summary>Receptorul HPSDR a semnalat convertorul saturat (in ultimele 2 s).</summary>
    public bool HpsdrOverload { get; private set; }

    private void UpdateAutoLna()
    {
        if (_source is HpsdrIqSource hp)
        {
            // tinut 2 s dupa ultimul pachet saturat, ca sa se vada si o saturatie scurta
            if (hp.Overloads != _hpsdrOverloads) { _hpsdrOverloads = hp.Overloads; _hpsdrOverloadUtc = DateTime.UtcNow; }
            bool ovl = hp.Overloaded || DateTime.UtcNow - _hpsdrOverloadUtc < TimeSpan.FromSeconds(2);
            if (ovl != HpsdrOverload) { HpsdrOverload = ovl; OnPropertyChanged(nameof(HpsdrOverload)); }
            return;
        }
        if (_source is not RspIqSource rsp) return;
        var now = DateTime.UtcNow;
        Overload = RspIqSource.Overloaded || now - RspIqSource.LastOverloadUtc < TimeSpan.FromSeconds(2);
        RspStatusText = Overload
            ? $"SUPRASARCINA ({RspIqSource.OverloadCount} in total): mareste LNA-ul (atenuarea)"
            : RspIqSource.OverloadCount > 0 ? $"fara suprasarcina acum ({RspIqSource.OverloadCount} in total)" : "fara suprasarcina";
        if (!Settings.AutoLna) return;
        if (_autoLna.Update(now, RspIqSource.OverloadCount, RspIqSource.Overloaded, Settings.Lna, rsp.MaxLna))
        {
            ApplyRspOptions();
            Message = _autoLna.Extra > 0
                ? $"LNA automat: +{_autoLna.Extra} trepte (suprasarcina)."
                : "LNA automat: inapoi la LNA ales.";
        }
    }

    private void UpdateGain()
    {
        if (_source is RspIqSource rsp)
        {
            int lna = Settings.Lna + (Settings.AutoLna ? _autoLna.Extra : 0);
            int db = rsp.LnaDb(lna);
            GainText = $"LNA {lna}" + (db >= 0 ? $" (-{db} dB)" : "") + (Settings.AutoLna && _autoLna.Extra > 0 ? " auto" : "") +
                       (Settings.Agc ? ", AGC" : $", IF -{Settings.GainReductionDb} dB");
        }
        else GainText = "";
    }

    private TimeSpan _cpuAt;
    private long _cpuStamp;
    private double _cpuPercent = double.NaN;

    /// <summary>Procesorul folosit de tot programul (fereastra, waterfall, skimmer), procent din toate nucleele.</summary>
    private void MeasureCpu()
    {
        try
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            var cpu = me.TotalProcessorTime;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_cpuStamp != 0)
            {
                double wall = System.Diagnostics.Stopwatch.GetElapsedTime(_cpuStamp, now).TotalSeconds;
                if (wall >= 1.5)
                {
                    _cpuPercent = 100 * (cpu - _cpuAt).TotalSeconds / wall / Environment.ProcessorCount;
                    _cpuAt = cpu; _cpuStamp = now;
                }
            }
            else { _cpuAt = cpu; _cpuStamp = now; }
        }
        catch (Exception) { _cpuPercent = double.NaN; }
    }

    /// <summary>"CPU": tot programul, din toate nucleele; "skimmer": timpul de procesare fata de timpul real.</summary>
    public string CpuText { get => _cpuText; private set { if (_cpuText == value) return; _cpuText = value; OnPropertyChanged(); } }
    private string _cpuText = "";

    /// <summary>Skimmer-ul aproape de limita (peste 80% din timpul real) sau deja redus.</summary>
    public bool CpuWarning { get => _cpuWarning; private set { if (_cpuWarning == value) return; _cpuWarning = value; OnPropertyChanged(); } }
    private bool _cpuWarning;

    private void UpdateStatus()
    {
        if (_skimmer is not { } k) return;
        MeasureCpu();
        string cpu = double.IsNaN(_cpuPercent) ? "" : $"CPU {_cpuPercent:0}% ({Environment.ProcessorCount} nuclee)";
        string load = double.IsNaN(k.Load) ? "" : $"skimmer {k.Load * 100:0}% din timp real";
        CpuText = string.Join(" · ", new[] { cpu, load }.Where(x => x.Length > 0));
        CpuWarning = k.LoadLimited || k.Load > 0.8;
        string lag = k.PendingSeconds >= 1 ? $", intarziere {k.PendingSeconds:0.0} s" : "";
        string lost = k.Overruns > 0 ? $", {k.Overruns * 20 / 1000.0:0.0} s IQ pierdut (procesor prea incet)" : "";
        string limited = k.LoadLimited ? $" (max {k.DecoderLimit}: procesorul nu tine pasul)" : "";
        string spots = _spots is { } sp ? $", spoturi {sp.SpotCount} la {sp.ClientCount} logger(e)" : "";
        string pending = k.PendingCount > 0 ? $" (+{k.PendingCount} in verificare)" : "";
        int idle = Rows.Count(r => r.Idle), hidden = FilteredCount;
        string paused = idle > 0 ? $" ({idle} in pauza)" : "";
        string filtered = hidden > 0 ? $", {hidden} ascunse de filtre" : "";
        Status = $"{Rows.Count} statii RTTY{paused}{pending}{filtered}, {k.DecoderCount} decodate{limited}{spots}{lag}{lost}";
    }

    private void ClearRows()
    {
        Rows.Clear();
        _rows.Clear();
        RowsChanged?.Invoke();
    }

    /// <summary>Mark-ul (Hz pe RF) perechilor inca in verificare (spectrul le coloreaza altfel).</summary>
    public IReadOnlyList<long> PendingMarks => _skimmer?.PendingMarks ?? (IReadOnlyList<long>)Array.Empty<long>();

    /// <summary>Mai departe de atat (Hz) e alta statie, nu banda laterala / dublura aceleiasi.</summary>
    private const long OtherStationHz = 300;

    /// <summary>Lista dupa statiile skimmer-ului (pe firul UI).</summary>

    internal void SyncRows()
    {
        if (_skimmer == null) { if (Rows.Count > 0) ClearRows(); return; }
        var stations = _skimmer.Stations;
        bool changed = false;
        bool hold = HoldRows;
        var alive = new HashSet<int>();
        foreach (var s in stations) alive.Add(s.Id);
        int waiting = 0;
        for (int i = Rows.Count - 1; i >= 0; i--)
        {
            if (alive.Contains(Rows[i].Id)) continue;
            if (hold) { waiting++; continue; }   // lista tinuta: randul ramane pe loc pana pleaca mouse-ul
            _rows.Remove(Rows[i].Id);
            Rows.RemoveAt(i);
            changed = true;
        }
        double? rigMark = _host.DecoderMarkRfHz;
        bool contest = _tick % 8 == 0;
        // cuvintele din ultimul minut al fiecarei statii: un indicativ auzit si pe alta frecventa e al unui corespondent
        var band = stations.Select(s =>
        {
            string t = s.Text;
            return (Mark: s.MarkHz, Words: SkimmerCalls.Words(t.Length > RunnerCall.RepeatTail ? t[^RunnerCall.RepeatTail..] : t).ToHashSet());
        }).ToList();
        Func<string, bool> Elsewhere(long mark) => c => band.Any(b => Math.Abs(b.Mark - mark) > OtherStationHz && b.Words.Contains(c));
        foreach (var s in stations)
        {
            if (!_rows.TryGetValue(s.Id, out var row))
            {
                if (hold) { if (s.Verified) waiting++; continue; }
                row = new SkimmerRow(s);
                _rows[s.Id] = row;
                row.Refresh(_host.Recognize, rigMark, Elsewhere(s.MarkHz));
                Insert(row);
                JournalCall(row);
                row.ContestState = row.Call.Length > 0 ? _host.ContestStateOf(row.Call) : ContestCallState.None;
                changed = true;
                continue;
            }
            long before = row.MarkHz;
            bool callChanged = row.Refresh(_host.Recognize, rigMark, Elsewhere(s.MarkHz));
            if (row.MarkHz != before && !hold && !InOrder(row))
            {
                Rows.Remove(row);
                Insert(row);
            }
            if (callChanged) JournalCall(row);
            if (callChanged || contest) row.ContestState = row.Call.Length > 0 ? _host.ContestStateOf(row.Call) : ContestCallState.None;
            changed |= callChanged || row.MarkHz != before;
        }
        changed |= UpdateReportMarks(DateTime.UtcNow);
        changed |= UpdatePileup();
        Volatile.Write(ref _priorityMark, Rows.FirstOrDefault(r => r.Tuning == SkimmerTuning.Exact)?.MarkHz
                                          ?? Rows.FirstOrDefault(r => r.Tuning == SkimmerTuning.Near)?.MarkHz ?? 0);
        if (!hold) changed |= ApplyFilters();   // un filtru ar ascunde randuri de sub mouse
        if (HeldChanges != waiting) { HeldChanges = waiting; OnPropertyChanged(nameof(HeldChanges)); OnPropertyChanged(nameof(HoldText)); }
        if (changed) RowsChanged?.Invoke();
    }

    private bool _holdRows;

    /// <summary>
    /// Mouse-ul e pe lista: randurile nu se adauga, nu se scot si nu se reordoneaza (textul lor se actualizeaza), ca
    /// statia pe care dai click sa nu fuga de sub mouse. La plecarea mouse-ului lista se pune la zi.
    /// </summary>
    public bool HoldRows
    {
        get => _holdRows;
        set
        {
            if (_holdRows == value) return;
            _holdRows = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HoldText));
            if (!value) SyncRows();
        }
    }

    /// <summary>Statii noi sau plecate care asteapta sa intre / sa iasa din lista tinuta.</summary>
    public int HeldChanges { get; private set; }

    /// <summary>"lista tinuta" in bara de jos cat sta mouse-ul pe lista.</summary>
    public string HoldText => !_holdRows ? "" : HeldChanges > 0 ? $"lista tinuta pe loc ({HeldChanges} schimbari in asteptare)" : "lista tinuta pe loc";

    /// <summary>Randul e tot intre vecinii lui (frecventa urmarita s-a miscat putin): nu se muta.</summary>
    private bool InOrder(SkimmerRow row)
    {
        int i = Rows.IndexOf(row);
        return i >= 0 && (i == 0 || Rows[i - 1].MarkHz <= row.MarkHz) && (i == Rows.Count - 1 || Rows[i + 1].MarkHz >= row.MarkHz);
    }

    // ------------------------------------------------------------------
    // Filtrele listei (spoturile pentru logger nu se filtreaza: logger-ul are filtrele lui)
    // ------------------------------------------------------------------

    /// <summary>Doar statiile care cheama CQ (in ultimul text).</summary>
    public bool OnlyCq { get => Settings.OnlyCq; set => SetFilter(Settings.OnlyCq = value); }

    /// <summary>Fara dublurile din log-ul de concurs (fara fereastra Contest deschisa nu ascunde nimic).</summary>
    public bool OnlyNew { get => Settings.OnlyNew; set => SetFilter(Settings.OnlyNew = value); }

    /// <summary>Doar multiplicatorii noi (cu fereastra Contest deschisa).</summary>
    public bool OnlyMultipliers { get => Settings.OnlyMultipliers; set => SetFilter(Settings.OnlyMultipliers = value); }

    private void SetFilter(bool _)
    {
        OnPropertyChanged(nameof(OnlyCq));
        OnPropertyChanged(nameof(OnlyNew));
        OnPropertyChanged(nameof(OnlyMultipliers));
        if (ApplyFilters()) RowsChanged?.Invoke();
        UpdateStatus();
    }

    /// <summary>
    /// Ascunde statiile care nu trec de filtre. Statia pe care e acordat decodorul ramane mereu (lucrezi cu ea).
    /// True daca s-a schimbat ceva.
    /// </summary>
    internal bool ApplyFilters()
    {
        bool changed = false;
        foreach (var row in Rows)
        {
            bool show = row.Tuning != SkimmerTuning.None
                        || (!Settings.OnlyCq || row.IsCq)
                        && (!Settings.OnlyNew || row.ContestState != ContestCallState.Dupe)
                        && (!Settings.OnlyMultipliers || row.ContestState == ContestCallState.NewMultiplier);
            if (row.Filtered == !show) continue;
            row.Filtered = !show;
            changed = true;
        }
        return changed;
    }

    /// <summary>Cate statii ascund filtrele acum.</summary>
    public int FilteredCount => Rows.Count(r => r.Filtered);

    /// <summary>Cat timp ramane sageata 5NN pe o statie dupa ultimul ei raport.</summary>
    public static readonly TimeSpan ReportMarkTime = TimeSpan.FromSeconds(25);

    /// <summary>
    /// Sagetile 5NN: rosu pe statia cu cel mai nou raport (5NN / 5x9) din ultimele <see cref="ReportMarkTime"/>,
    /// portocaliu pe penultima. True daca s-a schimbat ceva.
    /// </summary>
    internal bool UpdateReportMarks(DateTime nowUtc)
    {
        // cu Pile Up, raportul DX-ului ("{C} 599 NR") nu e al unui apelant: fara sageata
        var recent = Rows.Where(r => r.LastReportUtc != default && nowUtc - r.LastReportUtc <= ReportMarkTime && !IsPileupDx(r))
            .OrderByDescending(r => r.LastReportUtc).Take(2).ToList();
        bool changed = false;
        foreach (var r in Rows)
        {
            int mark = recent.IndexOf(r) + 1;
            if (r.ReportMark != mark) { r.ReportMark = mark; changed = true; }
        }
        return changed;
    }

    /// <summary>Indicativul propriu (evidentiat in textul statiilor).</summary>
    public string MyCall => _host.MyCall;

    /// <summary>Statiile cu sageata 5NN (1 = rosu, 2 = portocaliu), pentru banda.</summary>
    public IReadOnlyList<SkimmerRow> ReportRows => Rows.Where(r => r.ReportMark > 0).OrderBy(r => r.ReportMark).ToList();

    private void Insert(SkimmerRow row)
    {
        int i = 0;
        while (i < Rows.Count && Rows[i].MarkHz <= row.MarkHz) i++;
        Rows.Insert(i, row);
    }

    // ------------------------------------------------------------------
    // Actiuni pe o statie
    // ------------------------------------------------------------------

    /// <summary>Click pe un cuvant din textul statiei <paramref name="row"/>: in formularul Contest (prin gazda).</summary>
    public void TakeWord(SkimmerRow? row, string word)
    {
        word = word.Trim().Trim('/');
        if (word.Length == 0) return;
        var call = _host.Recognize(word) is { } m && m.Length == word.Length ? m : null;
        if (_host.TakeWord(word, call))
            Message = $"{(call != null ? "Indicativ" : "Cuvant")} preluat in Contest: {word.ToUpperInvariant()}" + (row != null ? $" (de la {row.FrequencyText} kHz)" : "");
    }

    public void Qsy(SkimmerRow? row)
    {
        if (row == null) return;
        if (!_host.QsyTo(row.MarkHz, row.Call.Length > 0 ? row.Call : null)) return;
        // indicativul in clipboard, gata de lipit in log (fara indicativ, clipboard-ul ramane cum era)
        bool copied = row.Call.Length > 0 && CopyToClipboard(row.Call);
        Journal("QSY", $"#{row.Id,-5} {Khz(row.MarkHz),10} {row.SnrDb,4:+0;-0} dB  {row.Call}");
        Message = $"QSY pe {(row.Call.Length > 0 ? row.Call : row.FrequencyText + " kHz")}{(copied ? " (indicativul copiat in clipboard)" : "")}.";
    }

    /// <summary>Copierea in clipboard (testele o inlocuiesc); false daca clipboard-ul e ocupat.</summary>
    internal Func<string, bool> CopyToClipboard { get; set; } = text =>
    {
        try { System.Windows.Clipboard.SetText(text); return true; }
        catch (Exception) { return false; }
    };

    /// <summary>Click pe banda: statia cea mai apropiata de <paramref name="rfHz"/> (cel mult <paramref name="maxHz"/>).</summary>
    public SkimmerRow? Nearest(double rfHz, double maxHz)
    {
        SkimmerRow? best = null;
        double bestD = maxHz;
        foreach (var r in Rows)
        {
            double d = Math.Abs(r.MarkHz - SkimmerStationShift / 2 - rfHz);
            if (d <= bestD) { bestD = d; best = r; }
        }
        return best;
    }

    private const double SkimmerStationShift = RttySkimmer.ShiftHz;

    public void OpenQrz(SkimmerRow? row)
    {
        if (row?.Callsign is { } c) _host.OpenQrz(c);
    }
}
