// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.
// Preluat din CWKey-YO9VA (partea SDRplay scrisa de YO9VA), relicentiat MIT de autor.

using System.Runtime.InteropServices;
using System.Text;

namespace HamSdr;

/// <summary>Setarile receptorului SDRplay.</summary>
public sealed record RspOptions
{
    /// <summary>Starea LNA (0 = castig maxim; RSP1A in HF 0...6).</summary>
    public int Lna { get; init; } = 3;
    /// <summary>Reducerea de castig IF, in dB (20...59).</summary>
    public int GainReductionDb { get; init; } = 40;
    /// <summary>AGC-ul API-ului (50 Hz) in loc de castig fix.</summary>
    public bool Agc { get; init; }
    /// <summary>Corectia cuartului, in ppm.</summary>
    public double Ppm { get; init; }
    /// <summary>Filtrele notch pentru statiile de broadcast AM/FM (RSP1A/RSP1B).</summary>
    public bool BroadcastNotch { get; init; }
    /// <summary>Numarul de serie al receptorului (gol = primul gasit).</summary>
    public string Serial { get; init; } = "";
}

/// <summary>
/// IQ direct de la un receptor SDRplay (RSP1A si celelalte RSP) prin SDRplay API 3.x, fara SDRuno si fara cablu
/// audio virtual. Receptorul lucreaza la 3,072 sau 6,144 MHz, API-ul imparte la 32 (96 sau 192 kHz), iar pentru
/// 48 kHz se mai imparte aici la 2. Frecventa se schimba cu <see cref="Tune"/>.
/// </summary>
public sealed unsafe class RspIqSource : ITunableIqSource
{
    private readonly object _lock = new();
    private readonly int _outRate;
    private readonly int _apiRate;
    private readonly HalfbandDecimator? _half;
    private RspOptions _opt;
    private readonly SdrPlayApi.StreamCallback _streamCb;
    private readonly SdrPlayApi.EventCallback _eventCb;
    private readonly SdrPlayApi.StreamCallback _streamBCb;
    private SdrPlayApi.DeviceT* _device;
    private IntPtr _dev;
    private SdrPlayApi.DeviceParamsT* _params;
    private bool _selected, _running;

    /// <summary>
    /// API-ul SDRplay se deschide o singura data si ramane deschis cat lucreaza programul: inchiderea
    /// (sdrplay_api_Close) si redeschiderea imediata, ca la fiecare conectare noua, duc API-ul 3.08 in
    /// AccessViolation (nu se poate prinde, programul se inchide). Deschiderile si eliberarile trec pe rand.
    /// </summary>
    private static readonly object ApiLock = new();
    private static bool _apiOpen;
    /// <summary>Serviciul a cazut cat API-ul era deschis: la urmatoarea deschidere se redeschide.</summary>
    private static bool _apiStale;
    private static float _apiVersion;

    private static Exception ServiceDown() => new InvalidOperationException(
        "SDRplay API Service e oprit si nu porneste (Servicii Windows > SDRplay API Service > Start).");

    private float[] _buf = new float[8192];

    public event Action<float[], int, int>? Iq;
    public event Action<string>? Log;

    /// <summary>
    /// Dupa pornire: (rand scurt pentru operator, detaliul parametrilor pentru jurnal). Valorile sunt cele folosite
    /// efectiv de receptor, nu cele de dinainte de pornire.
    /// </summary>
    public event Action<string, string>? Started;

    public string Name { get; private set; } = "SDRplay";
    public long CenterHz { get; private set; }
    public float ApiVersion { get; private set; }
    /// <summary>API mai nou decat 3.15: se foloseste, dar doar daca valorile citite au sens (<see cref="LayoutLooksRight"/>).</summary>
    public bool UntestedApi { get; private set; }
    public int HwVer { get; private set; }
    public string Serial { get; private set; } = "";
    public long Samples { get; private set; }
    /// <summary>La deschidere serviciul SDRplay era oprit si a fost pornit de aici.</summary>
    public bool StartedService { get; private set; }

    // starea de suprasarcina a receptorului care lucreaza (statica: un singur SDRplay deschis odata)
    private static int _runningCount;
    /// <summary>Un receptor SDRplay trimite IQ.</summary>
    public static bool AnyRunning => Volatile.Read(ref _runningCount) > 0;
    /// <summary>Receptorul e in suprasarcina acum (de la API: "detectat" pana vine "corectat").</summary>
    public static bool Overloaded { get; private set; }
    private static long _overloadCount;
    /// <summary>Suprasarcini detectate de la pornirea programului (pentru LNA automat).</summary>
    public static long OverloadCount => Interlocked.Read(ref _overloadCount);
    /// <summary>Ultima suprasarcina (detectata sau abia terminata), UTC; MinValue daca niciodata.</summary>
    public static DateTime LastOverloadUtc { get; private set; } = DateTime.MinValue;

    /// <param name="rate">Rata IQ: 48000, 96000 sau 192000.</param>
    public RspIqSource(int rate, long centerHz, RspOptions? options = null)
    {
        _opt = options ?? new RspOptions();
        _outRate = rate >= 192000 ? 192000 : rate >= 96000 ? 96000 : 48000;
        _apiRate = _outRate == 48000 ? 96000 : _outRate;
        if (_outRate == 48000) _half = new HalfbandDecimator();
        CenterHz = centerHz;
        _streamCb = OnStream;
        _streamBCb = (_, _, _, _, _, _) => { };
        _eventCb = OnEvent;
        Open();
    }

    public int SampleRate => _outRate;

    private void Open()
    {
        lock (ApiLock) OpenLocked();
    }

    private void OpenLocked()
    {
        // API-ul era deja deschis, dar serviciul a cazut intre timp (sau e oprit acum): deschiderea veche vorbeste cu
        // un serviciu care nu mai exista. Se porneste serviciul, apoi se inchide si se redeschide API-ul, fara
        // ApiVersion (dupa o redeschidere duce la AccessViolation; versiunea e deja cunoscuta).
        if (_apiOpen && (_apiStale || SdrPlayService.IsStopped()))
        {
            if (SdrPlayService.IsStopped())
            {
                StartedService = true;
                if (!SdrPlayService.TryStart()) throw ServiceDown();
            }
            try { SdrPlayApi.sdrplay_api_Close(); } catch { }
            SdrPlayApi.Check(SdrPlayApi.sdrplay_api_Open(), "Open");
            _apiStale = false;
        }
        if (!_apiOpen)
        {
            try
            {
                int e = SdrPlayApi.sdrplay_api_Open();
                if (e != 0 && SdrPlayService.IsStopped())
                {
                    // serviciul API-ului e oprit (de obicei dupa ce a cazut): se porneste si se reincearca
                    StartedService = true;
                    if (!SdrPlayService.TryStart()) throw ServiceDown();
                    e = SdrPlayApi.sdrplay_api_Open();
                }
                SdrPlayApi.Check(e, "Open");
            }
            catch (DllNotFoundException)
            {
                throw new InvalidOperationException("SDRplay API nu e instalat: instaleaza \"SDRplay API 3.x\" (sdrplay.com).");
            }
            _apiOpen = true;
            SdrPlayApi.sdrplay_api_ApiVersion(out _apiVersion);
        }
        try
        {
            ApiVersion = _apiVersion;
            // structurile sunt cele din 3.07...3.15: un API mai vechi sau din alta serie nu se foloseste
            bool usable = SdrPlayApi.VersionUsable(_apiVersion, out bool untested);
            if (_apiVersion > 0 && !usable)
                throw new InvalidOperationException(
                    $"SDRplay API {_apiVersion:0.00} nepotrivit: trebuie 3.07 sau mai nou din seria 3.x (sdrplay.com).");
            UntestedApi = _apiVersion > 0 && untested;
            _device = (SdrPlayApi.DeviceT*)NativeMemory.AllocZeroed((nuint)(sizeof(SdrPlayApi.DeviceT) * 16));
            SdrPlayApi.sdrplay_api_LockDeviceApi();
            try
            {
                // eroare aici sau la alegerea receptorului: poate API-ul vorbeste inca cu un serviciu cazut si
                // repornit de Windows; la urmatoarea incercare se redeschide
                int ge = SdrPlayApi.sdrplay_api_GetDevices(_device, out uint n, 16);
                if (ge != 0) _apiStale = true;
                SdrPlayApi.Check(ge, "GetDevices");
                if (n == 0) throw new InvalidOperationException(
                    "Niciun receptor SDRplay conectat (sau e deschis de alt program, de exemplu SDRuno sau CWKey).");
                int pick = 0;
                for (int i = 0; i < n; i++)
                    if (_opt.Serial.Length > 0 && SdrPlayApi.SerialOf(_device + i) == _opt.Serial) pick = i;
                if (pick != 0) _device[0] = _device[pick];
                _device->tuner = SdrPlayApi.TunerA;
                int se = SdrPlayApi.sdrplay_api_SelectDevice(_device);
                if (se != 0) _apiStale = true;
                SdrPlayApi.Check(se, "SelectDevice");
                _selected = true;
            }
            finally { SdrPlayApi.sdrplay_api_UnlockDeviceApi(); }
            HwVer = _device->hwVer;
            Serial = SdrPlayApi.SerialOf(_device);
            Name = $"SDRplay {SdrPlayApi.Model(HwVer)} {Serial}".Trim();
            _dev = _device->dev;
            SdrPlayApi.Check(SdrPlayApi.sdrplay_api_GetDeviceParams(_dev, out IntPtr par), "GetDeviceParams");
            _params = (SdrPlayApi.DeviceParamsT*)par;
            if (_params == null) throw new InvalidOperationException("SDRplay: GetDeviceParams gol.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private SdrPlayApi.DevParamsT* DevParams => _params == null ? null : _params->devParams;
    private SdrPlayApi.RxChannelParamsT* RxA => _params == null ? null : _params->rxChannelA;

    /// <summary>Atenuarea LNA a RSP1A sub 60 MHz, in dB, pe starile 0...6 (date SDRplay).</summary>
    private static readonly int[] Rsp1aLnaHfDb = { 0, 6, 12, 18, 37, 42, 61 };

    /// <summary>Atenuarea in dB a unei stari LNA la frecventa de acum; -1 daca nu e cunoscuta pentru acest model.</summary>
    public int LnaDb(int lna) => HwVer is SdrPlayApi.Rsp1a or SdrPlayApi.Rsp1b && CenterHz < 60_000_000 && lna >= 0 && lna < Rsp1aLnaHfDb.Length ? Rsp1aLnaHfDb[lna] : -1;

    /// <summary>"SDRplay: LNA 5 (-42 dB) · reducere de castig 40 dB · AGC oprit": ce foloseste receptorul acum.</summary>
    public string GainSummary()
    {
        var rx = RxA;
        if (rx == null) return "";
        int lna = rx->tunerParams.gain.LNAstate, gr = rx->tunerParams.gain.gRdB;
        bool agc = rx->ctrlParams.agc.enable != SdrPlayApi.AgcDisable;
        int db = LnaDb(lna);
        string lnaDb = db >= 0 ? $" (-{db} dB)" : "";
        return $"SDRplay: LNA {lna}{lnaDb} · reducere de castig {gr} dB · AGC {(agc ? "pornit" : "oprit")}";
    }

    public string Describe()
    {
        var dp = DevParams; var rx = RxA;
        var sb = new StringBuilder();
        sb.AppendLine($"API {ApiVersion:0.00} (structuri {SdrPlayApi.ApiMin:0.00}...{SdrPlayApi.ApiMaxKnown:0.00}{(UntestedApi ? ", API mai nou netestat: valori verificate" : "")}), {Name}, hwVer {HwVer}");
        if (dp != null) sb.AppendLine($"devParams: fsHz {dp->fsFreq.fsHz:0}  ppm {dp->ppm:0.00}  rfNotch {dp->rsp1aParams.rfNotchEnable}  dabNotch {dp->rsp1aParams.rfDabNotchEnable}");
        if (rx != null)
            sb.AppendLine($"rxChannelA: bwType {rx->tunerParams.bwType}  ifType {rx->tunerParams.ifType}  loMode {rx->tunerParams.loMode}  " +
                $"gRdB {rx->tunerParams.gain.gRdB}  LNA {rx->tunerParams.gain.LNAstate}  rfHz {rx->tunerParams.rfFreq.rfHz:0}  " +
                $"DC {rx->ctrlParams.dcOffset.DCenable}/{rx->ctrlParams.dcOffset.IQenable}  dec {rx->ctrlParams.decimation.enable}x{rx->ctrlParams.decimation.decimationFactor}  agc {rx->ctrlParams.agc.enable} {rx->ctrlParams.agc.setPoint_dBfs} dBfs");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Verifica daca valorile implicite citite au sens (fs de cativa MHz, banda si frecventa plauzibile): daca nu,
    /// structurile API-ului instalat nu sunt cele asteptate si nu se scrie nimic.
    /// </summary>
    public bool LayoutLooksRight(out string why)
    {
        var dp = DevParams; var rx = RxA;
        why = "";
        if (dp == null || rx == null) { why = "pointeri goi"; return false; }
        double fs = dp->fsFreq.fsHz;
        double rf = rx->tunerParams.rfFreq.rfHz;
        int bw = rx->tunerParams.bwType, ift = rx->tunerParams.ifType;
        int gr = rx->tunerParams.gain.gRdB;
        if (!(fs >= 1e6 && fs <= 11e6)) why += $" fsHz={fs}";
        if (!(rf >= 1e3 && rf <= 2.1e9)) why += $" rfHz={rf}";
        if (bw is not (200 or 300 or 600 or 1536 or 5000 or 6000 or 7000 or 8000)) why += $" bwType={bw}";
        if (ift is not (0 or 450 or 1620 or 2048)) why += $" ifType={ift}";
        if (gr is < 0 or > 80) why += $" gRdB={gr}";
        why = why.Trim();
        return why.Length == 0;
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_running || _dev == IntPtr.Zero) return;
            if (!LayoutLooksRight(out var why))
                throw new InvalidOperationException($"SDRplay API {ApiVersion:0.00}: structuri diferite de cele asteptate ({why}).");
            var dp = DevParams; var rx = RxA;
            dp->fsFreq.fsHz = _apiRate * 32.0;
            dp->ppm = _opt.Ppm;
            if (HwVer is SdrPlayApi.Rsp1a or SdrPlayApi.Rsp1b)
            {
                dp->rsp1aParams.rfNotchEnable = (byte)(_opt.BroadcastNotch ? 1 : 0);
                dp->rsp1aParams.rfDabNotchEnable = (byte)(_opt.BroadcastNotch ? 1 : 0);
            }
            rx->tunerParams.bwType = SdrPlayApi.BwType200k;
            rx->tunerParams.ifType = SdrPlayApi.IfZero;
            rx->tunerParams.rfFreq.rfHz = CenterHz;
            rx->tunerParams.gain.LNAstate = (byte)Math.Clamp(_opt.Lna, 0, 9);
            rx->tunerParams.gain.gRdB = Math.Clamp(_opt.GainReductionDb, 20, 59);
            rx->ctrlParams.dcOffset.DCenable = 1;
            rx->ctrlParams.dcOffset.IQenable = 1;
            rx->ctrlParams.decimation.enable = 1;
            rx->ctrlParams.decimation.decimationFactor = 32;
            rx->ctrlParams.decimation.wideBandSignal = 1;
            rx->ctrlParams.agc.enable = _opt.Agc ? SdrPlayApi.Agc50Hz : SdrPlayApi.AgcDisable;
            rx->ctrlParams.agc.setPoint_dBfs = -30;

            var cb = new SdrPlayApi.CallbackFns
            {
                StreamACbFn = Marshal.GetFunctionPointerForDelegate(_streamCb),
                StreamBCbFn = Marshal.GetFunctionPointerForDelegate(_streamBCb),
                EventCbFn = Marshal.GetFunctionPointerForDelegate(_eventCb),
            };
            SdrPlayApi.Check(SdrPlayApi.sdrplay_api_Init(_dev, &cb, IntPtr.Zero), "Init");
            _running = true;
            Interlocked.Increment(ref _runningCount);
            Overloaded = false;
        }
        try { Started?.Invoke(GainSummary(), Describe()); } catch { }
    }

    public void Stop()
    {
        lock (_lock)
        {
            if (!_running) return;
            _running = false;
            Interlocked.Decrement(ref _runningCount);
            Overloaded = false;
            // serviciu cazut: apelurile API-ului ar astepta zeci de secunde un raspuns care nu vine
            if (SdrPlayService.IsStopped()) _apiStale = true;
            else SdrPlayApi.sdrplay_api_Uninit(_dev);
        }
    }

    /// <summary>
    /// Cea mai mare stare LNA pentru acest receptor la frecventa de acum (RSP1: 0...3; RSP1A/RSP1B sub 60 MHz: 0...6,
    /// peste 0...9; celelalte modele: 0...9).
    /// </summary>
    public int MaxLna => HwVer switch
    {
        SdrPlayApi.Rsp1 => 3,
        SdrPlayApi.Rsp1a or SdrPlayApi.Rsp1b => CenterHz < 60_000_000 ? 6 : 9,
        _ => 9,
    };

    /// <summary>Setarile in uz (ultimele date constructorului sau lui <see cref="ApplyOptions"/>).</summary>
    public RspOptions Options => _opt;

    /// <summary>
    /// LNA, reducere de castig, AGC, ppm si notch schimbate cat lucreaza receptorul (sdrplay_api_Update), fara sa-l
    /// opreasca. Numarul de serie nu se schimba aici. Intoarce randul "SDRplay: LNA ... · ..." cu valorile de acum
    /// (gol daca receptorul nu e deschis).
    /// </summary>
    public string ApplyOptions(RspOptions o)
    {
        string summary;
        lock (_lock)
        {
            var old = _opt;
            _opt = o with { Serial = old.Serial };
            if (_dev == IntPtr.Zero) return "";
            var dp = DevParams; var rx = RxA;
            if (dp == null || rx == null) return "";
            int reason = 0;
            if (o.Lna != old.Lna || o.GainReductionDb != old.GainReductionDb)
            {
                rx->tunerParams.gain.LNAstate = (byte)Math.Clamp(o.Lna, 0, 9);
                rx->tunerParams.gain.gRdB = Math.Clamp(o.GainReductionDb, 20, 59);
                reason |= SdrPlayApi.UpdateTunerGr;
            }
            if (o.Agc != old.Agc)
            {
                rx->ctrlParams.agc.enable = o.Agc ? SdrPlayApi.Agc50Hz : SdrPlayApi.AgcDisable;
                reason |= SdrPlayApi.UpdateCtrlAgc;
                // AGC oprit: se revine la castigul ales, nu la cel lasat de AGC
                if (!o.Agc)
                {
                    rx->tunerParams.gain.LNAstate = (byte)Math.Clamp(o.Lna, 0, 9);
                    rx->tunerParams.gain.gRdB = Math.Clamp(o.GainReductionDb, 20, 59);
                    reason |= SdrPlayApi.UpdateTunerGr;
                }
            }
            if (o.Ppm != old.Ppm)
            {
                dp->ppm = o.Ppm;
                reason |= SdrPlayApi.UpdateDevPpm;
            }
            if (o.BroadcastNotch != old.BroadcastNotch && HwVer is SdrPlayApi.Rsp1a or SdrPlayApi.Rsp1b)
            {
                dp->rsp1aParams.rfNotchEnable = (byte)(o.BroadcastNotch ? 1 : 0);
                dp->rsp1aParams.rfDabNotchEnable = (byte)(o.BroadcastNotch ? 1 : 0);
                reason |= SdrPlayApi.UpdateRsp1aRfNotch | SdrPlayApi.UpdateRsp1aDabNotch;
            }
            if (reason != 0 && _running)
            {
                int e = SdrPlayApi.sdrplay_api_Update(_dev, SdrPlayApi.TunerA, reason, 0);
                if (e != 0) throw new InvalidOperationException($"SDRplay Update: {SdrPlayApi.Error(e)}");
                Overloaded = false;
            }
            summary = GainSummary();
        }
        return summary;
    }

    /// <summary>Muta receptorul (si cat lucreaza).</summary>
    public void Tune(long hz)
    {
        if (hz <= 0) return;
        lock (_lock)
        {
            CenterHz = hz;
            if (_dev == IntPtr.Zero) return;
            RxA->tunerParams.rfFreq.rfHz = hz;
            if (_running)
            {
                int e = SdrPlayApi.sdrplay_api_Update(_dev, SdrPlayApi.TunerA, SdrPlayApi.UpdateTunerFrf, 0);
                if (e != 0) Note($"SDRplay: frecventa nu s-a schimbat ({SdrPlayApi.Error(e)})");
            }
        }
    }

    private void OnStream(short* xi, short* xq, IntPtr parameters, uint numSamples, uint reset, IntPtr context)
    {
        try
        {
            int n = (int)numSamples;
            if (n <= 0) return;
            if (reset != 0) _half?.Reset();
            if (_buf.Length < 2 * n) _buf = new float[4 * n];
            const float k = 1f / 32768f;
            for (int i = 0; i < n; i++) { _buf[2 * i] = xi[i] * k; _buf[2 * i + 1] = xq[i] * k; }
            if (_half != null) n = _half.Process(_buf, n);
            Samples += n;
            if (n > 0) Iq?.Invoke(_buf, n, _outRate);
        }
        catch (Exception ex) { Once(ref _streamError, "SDRplay stream", ex); }
    }

    private void OnEvent(int eventId, int tuner, IntPtr parameters, IntPtr context)
    {
        try
        {
            if (eventId == SdrPlayApi.EventPowerOverloadChange)
            {
                // API-ul asteapta confirmarea, apoi continua
                SdrPlayApi.sdrplay_api_Update(_dev, SdrPlayApi.TunerA, SdrPlayApi.UpdateCtrlOverloadMsgAck, 0);
                // primul int din parametri: 0 = suprasarcina detectata, 1 = corectata
                int kind = parameters != IntPtr.Zero ? Marshal.ReadInt32(parameters) : 0;
                LastOverloadUtc = DateTime.UtcNow;
                Overloaded = kind == 0;
                if (kind != 0) return;
                Interlocked.Increment(ref _overloadCount);
                Note("SDRplay: semnal prea puternic (suprasarcina): mareste reducerea de castig sau LNA-ul.");
            }
            else if (eventId == SdrPlayApi.EventDeviceRemoved)
                Note("SDRplay: receptorul a fost deconectat.");
        }
        catch (Exception ex) { Once(ref _eventError, "SDRplay event", ex); }
    }

    private int _streamError, _eventError;

    /// <summary>Eroare in apelurile API-ului (firul receptorului): scrisa prima data, apoi nu.</summary>
    private void Once(ref int flag, string where, Exception ex)
    {
        if (Interlocked.Exchange(ref flag, 1) != 0) return;
        try { Log?.Invoke($"{where}: {ex.GetType().Name}: {ex.Message}"); } catch { }
    }

    private DateTime _lastNote;
    private void Note(string s)
    {
        if ((DateTime.UtcNow - _lastNote).TotalSeconds < 10) return;
        _lastNote = DateTime.UtcNow;
        try { Log?.Invoke(s); } catch { }
    }

    public void Dispose()
    {
        lock (ApiLock)
        {
            try { Stop(); } catch { }
            lock (_lock)
            {
                if (_selected && _device != null && SdrPlayService.IsStopped()) _apiStale = true;
                else if (_selected && _device != null)
                {
                    try
                    {
                        SdrPlayApi.sdrplay_api_LockDeviceApi();
                        int e = SdrPlayApi.sdrplay_api_ReleaseDevice(_device);
                        SdrPlayApi.sdrplay_api_UnlockDeviceApi();
                        // neeliberat: la urmatoarea conectare ar putea aparea ocupat
                        if (e != 0) try { Log?.Invoke($"SDRplay ReleaseDevice: {SdrPlayApi.Error(e)}"); } catch { }
                    }
                    catch (Exception ex) { try { Log?.Invoke($"SDRplay ReleaseDevice: {ex.Message}"); } catch { } }
                }
                _selected = false;
                // API-ul ramane deschis (vezi ApiLock): se elibereaza doar receptorul
                if (_device != null) { NativeMemory.Free(_device); _device = null; }
                _dev = IntPtr.Zero; _params = null;
            }
        }
    }
}
