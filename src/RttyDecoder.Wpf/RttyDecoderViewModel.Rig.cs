using System.Windows.Input;
using HamRig;
using RttyDecoder.Core;
using RttyDecoder.Core.Dsp;

namespace RttyDecoder.Wpf;

/// <summary>
/// Statia (biblioteca HamRig): afisarea frecventei si QSY. Statia o detine gazda (aplicatia) si o
/// da modulului prin <see cref="AttachRig"/> - in aplicatia mare, acelasi obiect e folosit de toate
/// modulele.
/// </summary>
public sealed partial class RttyDecoderViewModel
{
    private IRig? _rig;
    private RigState _rigState = RigState.Disconnected("fara statie");

    /// <summary>Shift+click pe waterfall: statia se muta ca semnalul de sub mouse sa ajunga pe Mark.</summary>
    public ICommand QsyCommand { get; private set; } = null!;

    /// <summary>Statia curenta (null = fara).</summary>
    public IRig? Rig => _rig;

    public RigState RigState => _rigState;

    private string _rigText = "";
    /// <summary>"FTX-1  14.083.500 DATA-U   Mark 14.085.625" - frecventa VFO si frecventa RF a Mark-ului.</summary>
    public string RigText
    {
        get => _rigText;
        private set => Set(ref _rigText, value);
    }

    private string _rigToolTip = "";
    public string RigToolTip
    {
        get => _rigToolTip;
        private set => Set(ref _rigToolTip, value);
    }

    private bool _rigTransmitting;
    public bool RigTransmitting
    {
        get => _rigTransmitting;
        private set => Set(ref _rigTransmitting, value);
    }

    private bool _rigConnected;
    public bool RigConnected
    {
        get => _rigConnected;
        private set => Set(ref _rigConnected, value);
    }

    private void InitRig()
    {
        QsyCommand = new RelayCommand(p => { if (p is double hz) Qsy(hz); }, p => CanQsy());
        UpdateRigText();
    }

    /// <summary>Leaga statia de modul (sau null). Gazda o conecteaza/deconecteaza; modulul doar o foloseste.</summary>
    public void AttachRig(IRig? rig)
    {
        if (_rig != null) _rig.StateChanged -= OnRigState;
        _rig = rig;
        _rigState = rig?.State ?? RigState.Disconnected("fara statie");
        if (rig != null) rig.StateChanged += OnRigState;
        UpdateRigText();
    }

    /// <summary>
    /// Tonul de jos al perechii in modul RTTY al statiei (FSK): 2125 Hz, shift 170. O statie aflata pe
    /// aceeasi frecventa se aude cu perechea pe 2125 / 2295 in ambele moduri - in RTTY-L Mark-ul e
    /// tonul de jos (NORM), in RTTY-U tonul de sus (2295, de aceea receptia cere REV). Statia emite
    /// exact unde e acordata, deci la FSK se muta statia (QSY), nu decodorul.
    /// </summary>
    public const double FskMarkHz = 2125;

    /// <summary>
    /// Frecventa statiei pentru emisie: perechea de tonuri a semnalului, cu tonul de jos auzit acum la
    /// <paramref name="lowerToneHz"/>, ajunge pe 2125 / 2295 - adica statia pe frecventa corespondentului.
    /// Se aliniaza perechea, nu Mark-ul: in RTTY-U Mark-ul unei statii de pe aceeasi frecventa e pe
    /// 2295, iar alinierea Mark-ului pe 2125 ducea statia cu 170 Hz alaturi (testul YO9VA,
    /// FTDX10 + FTX-1, 2026-11-05: RTTY-L 1 Hz, RTTY-U +170 Hz). Null daca modul nu permite QSY.
    /// </summary>
    public static long? TxDial(long dialHz, RigMode mode, double lowerToneHz) =>
        RigMath.QsyDial(dialHz, mode, lowerToneHz, FskMarkHz);

    /// <summary>
    /// Frecventa RF a unui ton audio, pentru cursorul waterfall-ului. In RTTY afisajul statiei e
    /// frecventa Mark-ului unei statii de pe aceeasi frecventa: in RTTY-L Mark-ul ei se aude pe 2125
    /// (ca LSB: ton mai sus = RF mai jos), in RTTY-U pe 2295 (ca USB). Deci pe un Mark arata exact
    /// frecventa corespondentului. In SSB/DATA/CW: <see cref="RigMath.ToneToRf"/>. Null fara statie.
    /// </summary>
    public static double? AudioToRf(long dialHz, RigMode mode, double audioHz)
    {
        if (dialHz <= 0 || !double.IsFinite(audioHz)) return null;
        return mode switch
        {
            RigMode.RttyL => dialHz + (FskMarkHz - audioHz),
            RigMode.RttyU => dialHz + (audioHz - (FskMarkHz + RttySettings.ShiftHz)),
            _ => RigMath.ToneToRf(dialHz, mode, audioHz),
        };
    }

    /// <summary>
    /// Acordul iesirii audio din IQ (<see cref="SdrAudioSource"/>): dreapta RF = A + sign * audio, din frecventa si
    /// modul statiei, la fel ca waterfall-ul; fara statie, pe statia aleasa in skimmer. Null fara niciuna (sau intr-un mod fara audio, AM/FM). Pe firul receptorului.
    /// </summary>
    internal (double RfAtZeroAudio, int Sign)? SdrTuning()
    {
        var s = _rigState;
        if (!s.Connected || s.FrequencyHz <= 0)
        {
            // fara statie: receptorul SDR e acordat din skimmer (QSY pe o statie), in LSB ca RTTY-L: Mark-ul pe
            // FskMarkHz, Space-ul 170 Hz mai sus in audio (NORM)
            long mark = Interlocked.Read(ref _sdrMarkRf);
            return mark > 0 ? (mark + FskMarkHz, -1) : null;
        }
        if (AudioToRf(s.FrequencyHz, s.Mode, 0) is not { } a || AudioToRf(s.FrequencyHz, s.Mode, 1000) is not { } b) return null;
        return (a, b > a ? 1 : -1);
    }

    private Func<double, double?>? _waterfallRf;
    /// <summary>Ton audio -&gt; RF pentru cursorul waterfall-ului (null fara statie conectata).</summary>
    public Func<double, double?>? WaterfallRf { get => _waterfallRf; private set => Set(ref _waterfallRf, value); }

    private double _txPairLowerHz = double.NaN;
    /// <summary>Tonul de jos al perechii pe care pleaca emisia: FSK 2125 (statia in RTTY), AFSK perechea decodorului; NaN = nu se poate emite.</summary>
    public double TxPairLowerHz { get => _txPairLowerHz; private set => Set(ref _txPairLowerHz, value); }

    /// <summary>Mark-ul decodorului dupa QSY: tonul de jos pe NORM, cel de sus pe REV.</summary>
    public static double MarkAfterQsy(bool reverse) => reverse ? FskMarkHz + RttySettings.ShiftHz : FskMarkHz;

    // ------------------------------------------------------------------
    // QSY automat inainte de emisie (RttyTxSettings.AutoQsy)
    // ------------------------------------------------------------------

    /// <summary>Pauza dupa QSY, inainte de PTT, ca statia sa termine mutarea.</summary>
    public const int AutoQsySettleMs = 250;

    /// <summary>
    /// Decizia QSY-ului automat: frecventa calculata la ultimul A-TUNE (<paramref name="pendingDial"/>),
    /// daca statia e in RTTY-L / RTTY-U, n-a plecat de unde era la A-TUNE si frecventa calculata difera de
    /// a ei. Altfel null. E acelasi QSY ca la dublu click pe A-TUNE, facut la emisie.
    /// </summary>
    public static long? AutoQsyPlan(long? pendingDial, long pendingFrom, long dialHz, RigMode mode)
    {
        if (pendingDial is not { } dial || !RigMath.IsRtty(mode)) return null;
        if (dialHz != pendingFrom || dial == dialHz) return null;
        return dial;
    }

    /// <summary>Inainte de un raspuns: QSY-ul pregatit de A-TUNE. True = s-a mutat (emisia asteapta putin).</summary>
    private bool TryAutoQsy()
    {
        if (_rig == null || !_rigState.Connected) return false;
        if (AutoQsyPlan(_pendingQsyDial, _pendingQsyFrom, _rigState.FrequencyHz, _rigState.Mode) is not { } dial)
            return false;
        long diff = dial - _rigState.FrequencyHz;
        ApplyTxQsy(dial);
        Message = $"QSY automat {diff:+0;-0} Hz (A-TUNE) inainte de emisie: statia pe {RigMath.FormatFrequency(dial)}.";
        return true;
    }

    /// <summary>Uita QSY-ul pregatit de A-TUNE (click pe alt semnal, CQ).</summary>
    private void ForgetPendingQsy()
    {
        if (_pendingQsyDial == null) return;
        _pendingQsyDial = null;
        UpdateRigText();
    }

    // ------------------------------------------------------------------
    // Confirmarea QSY-ului: statia trebuie sa raporteze frecventa noua
    // ------------------------------------------------------------------

    /// <summary>
    /// Cat asteapta confirmarea unui QSY. Un program intermediar (Win4Yaesu, OmniRig) poate raspunde din
    /// memorie cu frecventa veche cand a pierdut legatura cu statia: atunci QSY-ul nu se confirma.
    /// </summary>
    public const int QsyConfirmMs = 1500;

    private int _qsyCheck;
    private (long Dial, long From)? _qsyPending;

    /// <summary>Frecventa ultimului QSY inca neconfirmat, sau null.</summary>
    private long? QsyTarget => _qsyPending?.Dial;

    /// <summary>
    /// QSY-ul e confirmat (sau nu mai conteaza): statia raporteaza frecventa ceruta (+-2 Hz), sau s-a
    /// mutat in alta parte (VFO rotit intre timp). Neconfirmat: fara statie, sau tot pe frecventa veche.
    /// </summary>
    public static bool QsyConfirmed(long dial, long from, RigState state) =>
        state.Connected && (Math.Abs(state.FrequencyHz - dial) <= 2 || Math.Abs(state.FrequencyHz - from) > 2);

    /// <summary>Toate QSY-urile trec pe aici: comanda, apoi verificarea dupa <see cref="QsyConfirmMs"/>.</summary>
    private void SendQsy(long dial)
    {
        long from = _rigState.FrequencyHz;
        _rig!.SetFrequency(dial);
        if (Math.Abs(dial - from) <= 2) return;
        _qsyPending = (dial, from);
        int id = ++_qsyCheck;
        _ = CheckQsyAsync(id, dial, from);
    }

    private async Task CheckQsyAsync(int id, long dial, long from)
    {
        await Task.Delay(QsyConfirmMs);   // continuarea revine pe firul UI
        if (id != _qsyCheck) return;      // alt QSY intre timp
        _qsyPending = null;
        if (QsyConfirmed(dial, from, _rigState)) return;
        Message = QsyNotConfirmedText(dial);
    }

    private string QsyNotConfirmedText(long dial) =>
        $"ATENTIE: statia nu a confirmat QSY-ul pe {RigMath.FormatFrequency(dial)} - frecventa citita e tot " +
        $"{RigMath.FormatFrequency(_rigState.FrequencyHz)}. Verifica legatura CAT (Win4Yaesu / OmniRig / Hamlib) si frecventa de pe statie.";

    /// <summary>
    /// Asteapta (pe firul UI) confirmarea ultimului QSY, cel mult <see cref="QsyConfirmMs"/>. True = confirmat
    /// sau niciun QSY in curs.
    /// </summary>
    private async Task<bool> WaitQsyConfirmedAsync()
    {
        if (_qsyPending is not { } q) return true;
        for (int waited = 0; waited < QsyConfirmMs; waited += 50)
        {
            if (Math.Abs(_rigState.FrequencyHz - q.Dial) <= 2 && _rigState.Connected) return true;
            await Task.Delay(50);
        }
        return QsyConfirmed(q.Dial, q.From, _rigState);
    }

    /// <summary>Statia pe frecventa pentru emisie, decodorul pe perechea 2125 / 2295.</summary>
    private void ApplyTxQsy(long dial)
    {
        _pendingQsyDial = null;
        SendQsy(dial);
        // perechea semnalului vine pe 2125 / 2295: Mark-ul pe tonul de jos (NORM) sau de sus (REV)
        // (dupa SyncFromSettings deja in coada)
        double mark = MarkAfterQsy(Reverse);
        _dispatcher.BeginInvoke(() => MarkFrequencyHz = mark, System.Windows.Threading.DispatcherPriority.Background);
        UpdateRigText();
    }

    /// <summary>Statia e conectata si in RTTY-L / RTTY-U (FSK).</summary>
    public bool RigInRtty => _rig != null && _rigState.Connected && RigMath.IsRtty(_rigState.Mode);

    private void OnRigState(RigState s) => _dispatcher.BeginInvoke(() =>
    {
        // VFO mutat (QSY, butonul statiei): urmatorul text decodat primeste ora
        if (s.Connected && _rigState.Connected && s.FrequencyHz != _rigState.FrequencyHz) TuningChanged?.Invoke();
        _rigState = s;
        UpdateRigText();
    });

    /// <summary>Frecventa afisata de statie (Hz), 0 fara statie conectata.</summary>
    public long RigDialHz => _rigState.Connected ? _rigState.FrequencyHz : 0;

    private bool CanQsy() =>
        _rig != null && _rigState.Connected && RigMath.QsyDial(_rigState.FrequencyHz, _rigState.Mode, 1000, 2000) != null;

    /// <summary>Frecventa Mark-ului pe RF (Hz) pentru ora din terminal; null fara statie (si fara receptorul SDR acordat).</summary>
    public double? StampFrequencyHz =>
        _rig != null && _rigState.Connected ? AudioToRf(_rigState.FrequencyHz, _rigState.Mode, MarkFrequencyHz)
        : _source is SdrAudioSource && SdrTuning() is { } t ? t.RfAtZeroAudio + t.Sign * MarkFrequencyHz : null;

    /// <summary>Mark-ul (Hz pe RF) ales in skimmer pentru receptorul SDR cand statia nu e conectata; 0 = niciunul.</summary>
    private long _sdrMarkRf;

    /// <summary>"3505.20" (kHz) pentru ora din terminal; null fara statie.</summary>
    public string? StampFrequencyText =>
        StampFrequencyHz is { } hz ? (hz / 1000).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>Unde e acum semnalul decodat (statia, perechea decodorului) - pentru lista statiilor.</summary>
    private SignalSpot CurrentSpot()
    {
        bool rig = _rig != null && _rigState.Connected;
        return new SignalSpot(rig ? _rigState.FrequencyHz : 0, rig ? _rigState.Mode : RigMode.Unknown, DecoderLowerHz, Reverse,
            // in RTTY afisajul statiei e Mark-ul unei statii acordate exact: AudioToRf (ca la cursorul waterfall-ului)
            rig ? AudioToRf(_rigState.FrequencyHz, _rigState.Mode, MarkFrequencyHz) : null);
    }

    /// <summary>
    /// Unde trebuie dusa statia pentru o statie din lista: null = nu se poate (alt mod sau fara statie).
    /// FSK (statia in RTTY): perechea lui pe 2125 / 2295 - emisia pe frecventa lui, ca la dublu click pe
    /// A-TUNE. Altfel (AFSK, SSB/DATA): perechea lui pe perechea curenta a decodorului.
    /// </summary>
    public static long? SpotDial(SignalSpot spot, long dialHz, RigMode mode, bool fskTx, double decoderLowerHz)
    {
        if (spot.DialHz <= 0 || dialHz <= 0 || spot.Mode != mode) return null;
        double target = fskTx && RigMath.IsRtty(mode) ? FskMarkHz : decoderLowerHz;
        return RigMath.QsyDial(spot.DialHz, mode, spot.LowerHz, target);
    }

    /// <summary>
    /// Dublu click pe o statie din lista: statia pe frecventa ei (vezi <see cref="SpotDial"/>), decodorul
    /// pe perechea ei cu NORM/REV-ul ei. Fara statie conectata doar decodorul (daca VFO-ul n-a fost mutat).
    /// </summary>
    public void QsyToStation(HeardStationRow row)
    {
        if (row.Spot is not { } spot)
        {
            Message = $"{row.Call}: nu stiu unde a fost auzit.";
            return;
        }
        ForgetPendingQsy();
        if (spot.Reverse != Reverse)
        {
            Receiver.Update(s => s.Reverse = spot.Reverse);
            SyncFromSettings(Receiver.Settings);
        }
        bool rig = _rig != null && _rigState.Connected;
        if (!rig || spot.DialHz <= 0)
        {
            double mark = Math.Round(spot.Reverse ? spot.LowerHz + RttySettings.ShiftHz : spot.LowerHz, 1);
            MarkFrequencyHz = mark;
            Message = $"{row.Call}: decodorul pe Mark {mark:0} Hz" + (rig ? "" : " (fara statie: corect doar daca VFO-ul n-a fost mutat)") + ".";
            return;
        }
        bool fsk = !IsAfsk && RigMath.IsRtty(_rigState.Mode);
        if (SpotDial(spot, _rigState.FrequencyHz, _rigState.Mode, fsk, DecoderLowerHz) is not { } dial)
        {
            Message = $"{row.Call}: a fost auzit in {RigMath.ModeName(spot.Mode)}, statia e acum in {RigMath.ModeName(_rigState.Mode)} - pune statia in acelasi mod.";
            return;
        }
        double lower = fsk ? FskMarkHz : DecoderLowerHz;
        double newMark = Math.Round(spot.Reverse ? lower + RttySettings.ShiftHz : lower, 1);
        SendQsy(dial);
        _dispatcher.BeginInvoke(() => MarkFrequencyHz = newMark, System.Windows.Threading.DispatcherPriority.Background);
        TuningChanged?.Invoke();
        Message = $"QSY {row.Call}: statia pe {RigMath.FormatFrequency(dial)}" +
                  (spot.MarkRfHz is { } m ? $" (Mark {RigMath.FormatFrequency(m)})" : "") +
                  (fsk ? " - emisia FSK pe frecventa lui." : ".");
    }

    /// <summary>
    /// QSY pe o statie gasita de skimmer, data prin frecventa RF a Mark-ului (tonul de sus pe RF, standard).
    /// RTTY-L / RTTY-U: afisajul statiei e Mark-ul (2125 NORM / 2295 REV) - emisia FSK pe frecventa lui.
    /// USB/DATA-U: Mark-ul pe tonul de sus al perechii decodorului (REV); LSB/DATA-L: pe tonul de jos (NORM).
    /// Null in CW / fara mod cunoscut.
    /// </summary>
    public static (long Dial, double MarkAudioHz, bool Reverse)? SkimmerQsyPlan(long dialHz, RigMode mode, long markRfHz, double decoderLowerHz)
    {
        if (dialHz <= 0 || markRfHz <= 0) return null;
        (double markAudio, bool reverse) = mode switch
        {
            RigMode.RttyL => (FskMarkHz, false),
            RigMode.RttyU => (FskMarkHz + RttySettings.ShiftHz, true),
            RigMode.Usb or RigMode.DataU => (decoderLowerHz + RttySettings.ShiftHz, true),
            RigMode.Lsb or RigMode.DataL => (decoderLowerHz, false),
            _ => (double.NaN, false),
        };
        if (double.IsNaN(markAudio) || AudioToRf(dialHz, mode, markAudio) is not { } rf) return null;
        return (dialHz + (long)Math.Round(markRfHz - rf), Math.Round(markAudio, 1), reverse);
    }

    /// <summary>QSY din skimmer facut: indicativul statiei (gol daca nu s-a decodat inca), pentru fereastra Contest.</summary>
    public event Action<string>? SkimmerQsyDone;

    /// <summary>Dublu click in skimmer: statia pe statia gasita (vezi <see cref="SkimmerQsyPlan"/>), decodorul pe perechea ei.</summary>
    public bool QsyToMarkRf(long markRfHz, string? call = null)
    {
        if (!QsyToSkimmerStation(markRfHz, call)) return false;
        // ca un click pe indicativ: {CALL} in macro-uri si indicativul in programul de log (Log4OM)
        if (!string.IsNullOrWhiteSpace(call)) LastCallsign = call;
        SkimmerQsyDone?.Invoke(call?.Trim() ?? "");
        return true;
    }

    private bool QsyToSkimmerStation(long markRfHz, string? call)
    {
        string who = string.IsNullOrEmpty(call) ? RigMath.FormatFrequency(markRfHz) : call;
        if (_rig == null || !_rigState.Connected)
        {
            if (_source is not SdrAudioSource)
            {
                Message = $"Skimmer {who}: QSY doar cu statia conectata (sau cu intrarea \"SDR\" in decodor).";
                return false;
            }
            // fara statie, dar decodorul asculta receptorul SDR: el se muta pe statia aleasa
            Interlocked.Exchange(ref _sdrMarkRf, markRfHz);
            if (Reverse)
            {
                Receiver.Update(s => s.Reverse = false);
                SyncFromSettings(Receiver.Settings);
            }
            _dispatcher.BeginInvoke(() => MarkFrequencyHz = FskMarkHz, System.Windows.Threading.DispatcherPriority.Background);
            TuningChanged?.Invoke();
            Message = $"QSY skimmer {who}: receptorul SDR pe Mark {RigMath.FormatFrequency(markRfHz)} (statia nu e conectata).";
            return true;
        }
        if (SkimmerQsyPlan(_rigState.FrequencyHz, _rigState.Mode, markRfHz, DecoderLowerHz) is not { } plan)
        {
            Message = $"Skimmer {who}: statia e in {RigMath.ModeName(_rigState.Mode)} - pune-o in RTTY, USB/LSB sau DATA.";
            return false;
        }
        ForgetPendingQsy();
        if (plan.Reverse != Reverse)
        {
            Receiver.Update(s => s.Reverse = plan.Reverse);
            SyncFromSettings(Receiver.Settings);
        }
        SendQsy(plan.Dial);
        _dispatcher.BeginInvoke(() => MarkFrequencyHz = plan.MarkAudioHz, System.Windows.Threading.DispatcherPriority.Background);
        TuningChanged?.Invoke();
        Message = $"QSY skimmer {who}: statia pe {RigMath.FormatFrequency(plan.Dial)} (Mark {RigMath.FormatFrequency(markRfHz)}).";
        return true;
    }

    /// <summary>
    /// Pile Up: VFO-B (emisia la split) astfel incat Mark-ul emis sa fie pe <paramref name="markRfHz"/>. Aceeasi
    /// legatura dintre afisaj si Mark ca la receptie (VFO-A si Mark-ul decodorului), deci merge in orice mod.
    /// Split-ul nu se porneste aici. Null daca nu se poate (fara statie, fara Mark cunoscut); altfel frecventa VFO-B.
    /// </summary>
    public long? SetVfoBToMarkRf(long markRfHz)
    {
        if (_rig == null || !_rigState.Connected || DecoderMarkRfHz is not { } rxMark || _rigState.FrequencyHz <= 0)
        {
            Message = "VFO-B: doar cu statia conectata si decodorul acordat.";
            return null;
        }
        long dial = _rigState.FrequencyHz + (long)Math.Round(markRfHz - rxMark);
        _rig.SetFrequencyB(dial);
        Message = $"VFO-B pe {RigMath.FormatFrequency(dial)} (Mark {RigMath.FormatFrequency(markRfHz)})" +
                  (_rigState.Split ? "." : " - porneste SPLIT pe statie ca sa emiti acolo.");
        return dial;
    }

    /// <summary>Frecventa RF a Mark-ului pe care e acordat acum decodorul (pentru marcajul din skimmer); null fara statie.</summary>
    public double? DecoderMarkRfHz => StampFrequencyHz;

    /// <summary>Shift+click: semnalul auzit la <paramref name="audioHz"/> ajunge pe Mark-ul curent.</summary>
    public void Qsy(double audioHz)
    {
        if (_rig == null || RigMath.QsyDial(_rigState.FrequencyHz, _rigState.Mode, audioHz, MarkFrequencyHz) is not { } dial)
        {
            Message = "QSY: doar cu statia conectata, in USB/LSB/DATA/RTTY.";
            return;
        }
        SendQsy(dial);
        Message = $"QSY: statia pe {RigMath.FormatFrequency(dial)} - semnalul de la {audioHz:0} Hz vine pe Mark ({MarkFrequencyHz:0} Hz).";
    }

    // ------------------------------------------------------------------
    // A-TUNE: frecventa statiei pentru emisie (dublu click = QSY acolo)
    // ------------------------------------------------------------------

    private long? _pendingQsyDial;   // unde trebuie dusa statia ca perechea semnalului sa fie pe 2125 / 2295
    private long _pendingQsyFrom;    // frecventa statiei la calcul (daca s-a mutat intre timp, calculul nu mai e valabil)
    private DateTime _ignoreAutoTuneUntil;

    /// <summary>Frecventa calculata la ultimul A-TUNE pentru emisie, sau null.</summary>
    public long? PendingQsyDial => _pendingQsyDial;

    /// <summary>
    /// Calculeaza (fara sa mute statia) frecventa pe care trebuie sa fie statia ca perechea semnalului,
    /// cu tonul de jos auzit acum la <paramref name="lowerToneHz"/>, sa ajunga pe 2125 / 2295 - acolo
    /// emisia FSK pleaca exact pe frecventa corespondentului (<see cref="TxDial"/>). Textul pentru mesaj.
    /// </summary>
    private string PrepareQsy(double lowerToneHz)
    {
        _pendingQsyDial = null;
        if (_rig == null || !_rigState.Connected) return "";
        if (TxDial(_rigState.FrequencyHz, _rigState.Mode, lowerToneHz) is not { } dial) return "";
        _pendingQsyFrom = _rigState.FrequencyHz;
        if (Math.Abs(dial - _rigState.FrequencyHz) < 3) return ". Statia e deja pe frecventa pentru emisie.";
        _pendingQsyDial = dial;
        UpdateRigText();
        return $". Pentru emisie: statia pe {RigMath.FormatFrequency(dial)} - dublu click pe A-TUNE.";
    }

    // calculul afisat inainte de ultimul click pe A-TUNE: primul click al unui dublu click il reface, iar
    // semnalul se poate fi oprit intre timp (recalculul ar iesi pe zgomot)
    private (long Dial, long From, bool Reverse)? _beforeClick;
    private DateTime _lastAutoTuneClick;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private void RememberBeforeAutoTune()
    {
        _beforeClick = _pendingQsyDial is { } d ? (d, _pendingQsyFrom, Reverse) : null;
        _lastAutoTuneClick = DateTime.UtcNow;
    }

    /// <summary>
    /// Ce calcul foloseste dublu click-ul: cel afisat inainte de dublu click (daca exista si statia e tot
    /// acolo), nu cel refacut de primul click al dublu click-ului. Null = calculul curent.
    /// </summary>
    public static (long Dial, long From, bool Reverse)? DoubleClickTarget(
        (long Dial, long From, bool Reverse)? before, TimeSpan sinceClick, long rigHz, TimeSpan doubleClickTime)
    {
        if (before is not { } b) return null;
        if (sinceClick > doubleClickTime + TimeSpan.FromMilliseconds(300)) return null;   // nu e dublu click-ul acestui click
        return b.From == rigHz ? b : null;
    }

    /// <summary>Dublu click pe A-TUNE: statia pe frecventa calculata (cea afisata), decodorul pe perechea 2125 / 2295.</summary>
    public void QsyToPending()
    {
        if (DoubleClickTarget(_beforeClick, DateTime.UtcNow - _lastAutoTuneClick, _rigState.FrequencyHz,
                TimeSpan.FromMilliseconds(GetDoubleClickTime())) is { } before)
        {
            // primul click a refacut A-TUNE (poate pe zgomot, dupa ce emisia corespondentului s-a oprit):
            // se revine la calculul afisat, cu NORM/REV-ul lui
            _pendingQsyDial = before.Dial;
            _pendingQsyFrom = before.From;
            if (Reverse != before.Reverse)
            {
                Receiver.Update(s => s.Reverse = before.Reverse);
                SyncFromSettings(Receiver.Settings);
            }
        }
        _beforeClick = null;
        if (_pendingQsyDial is not { } dial || _rig == null || !_rigState.Connected)
        {
            Message = "A-TUNE: nu e nimic de mutat (statia deja pe frecventa, sau fara statie).";
            return;
        }
        if (_rigState.FrequencyHz != _pendingQsyFrom)
        {
            _pendingQsyDial = null;
            UpdateRigText();
            Message = "Statia s-a mutat intre timp - apasa din nou A-TUNE.";
            return;
        }
        // dublu click: al doilea "click" al butonului vine dupa (la ridicarea mouse-ului) si ar acorda
        // decodorul pe pozitia veche a semnalului - A-TUNE se ignora putin dupa QSY
        _ignoreAutoTuneUntil = DateTime.UtcNow.AddSeconds(1.5);
        ApplyTxQsy(dial);
        double mark = MarkAfterQsy(Reverse);
        Message = $"QSY: statia pe {RigMath.FormatFrequency(dial)} - semnalul pe {FskMarkHz:0} / {FskMarkHz + RttySettings.ShiftHz:0} Hz (Mark {mark:0}), emisia pe frecventa lui.";
    }

    // ultimele secunde de audio, pentru detectia polaritatii la A-TUNE
    private readonly object _audioLock = new();
    private float[] _audioRing = Array.Empty<float>();
    private int _audioPos;
    private int _audioCount;
    private int _audioRate;

    private const double KeepAudioSeconds = 6;

    /// <summary>Pe firul audio.</summary>
    private void KeepAudio(ReadOnlySpan<float> x, int rate)
    {
        lock (_audioLock)
        {
            if (rate != _audioRate || _audioRing.Length == 0)
            {
                _audioRate = rate;
                _audioRing = new float[(int)(rate * KeepAudioSeconds)];
                _audioPos = 0;
                _audioCount = 0;
            }
            foreach (float v in x)
            {
                _audioRing[_audioPos] = v;
                _audioPos = (_audioPos + 1) % _audioRing.Length;
            }
            _audioCount = Math.Min(_audioRing.Length, _audioCount + x.Length);
        }
    }

    private PolarityResult DetectPolarity(double lowerHz)
    {
        float[] a;
        int rate;
        lock (_audioLock)
        {
            rate = _audioRate;
            int n = Math.Min(_audioCount, (int)(rate * 5));
            a = new float[n];
            int start = (_audioPos - n + _audioRing.Length) % Math.Max(1, _audioRing.Length);
            for (int i = 0; i < n; i++) a[i] = _audioRing[(start + i) % _audioRing.Length];
        }
        return RttyPolarity.Detect(a, rate, lowerHz, lowerHz + RttySettings.ShiftHz);
    }

    /// <summary>Si la schimbarea Mark-ului (acord, AFC) se reface frecventa RF afisata.</summary>
    partial void OnMarkChangedForRig() => UpdateRigText();

    private void UpdateRigText()
    {
        var s = _rigState;
        WaterfallRf = _rig != null && s.Connected ? audio => AudioToRf(s.FrequencyHz, s.Mode, audio) : null;
        TxPairLowerHz = IsAfsk
            ? (_rig != null && s.Connected && IsAfskMode(s.Mode) ? DecoderLowerHz : double.NaN)
            : RigInRtty ? FskMarkHz : double.NaN;
        RigConnected = s.Connected;
        RigTransmitting = s.Connected && s.Transmitting;
        if (_rig == null)
        {
            RigText = "";
            RigToolTip = "Fara statie: Setari > Conexiune statie";
            return;
        }
        if (!s.Connected)
        {
            RigText = "Statie: " + s.StatusText;
            RigToolTip = _rig.Description + " - " + s.StatusText;
            return;
        }
        string vfo = $"{RigMath.FormatFrequency(s.FrequencyHz)} {RigMath.ModeName(s.Mode)}";
        RigText = (RigMath.ToneToRf(s.FrequencyHz, s.Mode, MarkFrequencyHz) is { } rf
                      ? $"{vfo}   Mark {RigMath.FormatFrequency(rf)}"
                      : vfo)
                  + (_pendingQsyDial is { } p && s.FrequencyHz == _pendingQsyFrom ? $"   TX: {RigMath.FormatFrequency(p)}" : "");
        RigToolTip = _rig.Description + "\nVFO " + vfo +
                     (RigMath.ToneToRf(s.FrequencyHz, s.Mode, MarkFrequencyHz) is { } m ? $"\nMark (RF): {RigMath.FormatFrequency(m)} Hz" : "") +
                     (RigMath.QsyDial(s.FrequencyHz, s.Mode, 1000, 2000) != null
                         ? "\nShift+click pe waterfall: QSY - semnalul ajunge pe Mark" +
                           $"\nA-TUNE calculeaza frecventa pentru emisie (semnalul pe {FskMarkHz:0} / {FskMarkHz + RttySettings.ShiftHz:0} Hz); dublu click pe A-TUNE muta statia acolo"
                         : "\nQSY: doar in USB/LSB/DATA/RTTY") +
                     (_pendingQsyDial is { } pq && s.FrequencyHz == _pendingQsyFrom ? $"\nPentru emisie: {RigMath.FormatFrequency(pq)}" : "");
        CommandManager.InvalidateRequerySuggested();
    }
}
