using System.Globalization;
using System.Text;

namespace RttyDecoder.Core.Fldigi;

/// <summary>
/// Ce face programul cand un logger (N1MM Logger+) il comanda ca pe fldigi. Apelat de pe firul serverului:
/// implementarea trece pe firul ei (UI) ce trebuie si raspunde repede.
/// </summary>
public interface IFldigiHost
{
    /// <summary>Tonul audio din mijlocul perechii Mark/Space (in fldigi: "carrier" la RTTY).</summary>
    int CarrierHz { get; }
    void SetCarrier(int hz);
    bool Reverse { get; }
    void SetReverse(bool on);
    bool Afc { get; }
    void SetAfc(bool on);
    bool Squelch { get; }
    void SetSquelch(bool on);
    /// <summary>Frecventa afisata de statie (Hz), 0 fara statie.</summary>
    double DialHz { get; }
    bool IsTransmitting { get; }
    /// <summary>Porneste emisia (diddle pana vine text).</summary>
    void StartTx();
    /// <summary>Text de emis, in ordinea primita.</summary>
    void SendTx(string text);
    /// <summary>Dupa ce iese tot ce e in coada, inapoi pe receptie ("^r" la fldigi).</summary>
    void EndTxWhenSent();
    /// <summary>Opreste emisia acum; textul ramas in coada se arunca.</summary>
    void StopTx();
}

/// <summary>
/// Metodele XML-RPC ale fldigi (lista din manualul fldigi, 164 de metode), cum le foloseste un logger care
/// tine statia si log-ul (N1MM): textul receptionat, textul de emis, TX/RX, tonul. Metodele fara rost aici
/// (RSID, WEFAX, NAVTEX, Olivia...) raspund cu o valoare neutra de tipul cerut, ca sa nu se opreasca clientul;
/// cele care ar muta statia (main.set_frequency, rig.*) doar se tin minte: statia o comanda N1MM prin
/// emulatorul CAT.
/// </summary>
public sealed class FldigiApi
{
    public const string Version = "4.2.05";
    private const int MaxRx = 1 << 20;

    private readonly IFldigiHost _host;
    private readonly object _lock = new();
    private readonly StringBuilder _rx = new();
    private long _rxBase;            // pozitia absoluta a primului caracter pastrat
    private long _rxData;            // rx.get_data: pana unde s-a citit
    private readonly StringBuilder _txEcho = new();
    private readonly StringBuilder _rxtx = new();
    private readonly StringBuilder _txWaiting = new();   // text.add_tx inainte de main.tx
    private readonly Dictionary<string, string> _log = new(StringComparer.Ordinal);
    private string _rigName = "", _rigMode = "", _rigBandwidth = "";
    private double _rigHz;
    private object?[] _rigModes = [], _rigBandwidths = [];
    private double _squelchLevel = 50;
    private int _afcRange = 100;
    private bool _lockTx, _txid, _rsid;
    private string _wfSideband = "USB";

    public FldigiApi(IFldigiHost host) => _host = host;

    /// <summary>Text decodat (aceleasi caractere ca in terminal).</summary>
    public void AppendRx(string text)
    {
        lock (_lock)
        {
            _rx.Append(text);
            _rxtx.Append(text);
            if (_rx.Length > MaxRx)
            {
                int drop = _rx.Length - MaxRx / 2;
                _rx.Remove(0, drop);
                _rxBase += drop;
            }
            if (_rxtx.Length > MaxRx) _rxtx.Remove(0, _rxtx.Length - MaxRx / 2);
        }
    }

    /// <summary>Un caracter emis (ecoul TX).</summary>
    public void AppendTx(char c)
    {
        lock (_lock)
        {
            _txEcho.Append(c);
            _rxtx.Append(c);
            if (_txEcho.Length > MaxRx) _txEcho.Remove(0, _txEcho.Length - MaxRx / 2);
        }
    }

    /// <summary>Indicativul de pe randul de log (log.get_call), de ex. ultimul pe care s-a dat click.</summary>
    public void SetLogCall(string call)
    {
        lock (_lock) _log["call"] = call;
    }

    public static IReadOnlyDictionary<string, (string Signature, string Help)> Methods => Catalog;

    /// <summary>Raspunsul la un apel; <paramref name="handled"/> = false pentru metodele doar acceptate (valoare neutra).</summary>
    public object? Call(string method, IReadOnlyList<object?> p, out bool handled)
    {
        handled = true;
        lock (_lock)
        {
            switch (method)
            {
                case "system.listMethods": return Catalog.Keys.Concat(["system.listMethods", "system.methodHelp", "system.methodSignature"]).ToArray();
                case "system.methodHelp": return Catalog.TryGetValue(S(p, 0), out var mh) ? mh.Help : "";
                case "system.methodSignature": return Catalog.TryGetValue(S(p, 0), out var ms) ? new object?[] { ms.Signature } : Array.Empty<object?>();
                case "fldigi.list":
                    return Catalog.Select(kv => (object?)new Dictionary<string, object?> { ["name"] = kv.Key, ["signature"] = kv.Value.Signature, ["help"] = kv.Value.Help }).ToArray();
                case "fldigi.name": return "fldigi";
                case "fldigi.version": return Version;
                case "fldigi.name_version": return "fldigi " + Version;
                case "fldigi.version_struct": return new Dictionary<string, object?> { ["major"] = 4, ["minor"] = 2, ["patch"] = "05" };
                case "fldigi.config_dir": return Path.Combine(Path.GetTempPath(), "RttyDecoder-fldigi") + Path.DirectorySeparatorChar;
                case "fldigi.terminate": handled = false; return null;   // N1MM inchide fereastra: programul ramane pornit

                case "modem.get_name": return "RTTY";
                case "modem.get_names": return new object?[] { "RTTY" };
                case "modem.get_id": return 0;
                case "modem.get_max_id": return 0;
                case "modem.set_by_name": handled = S(p, 0).Equals("RTTY", StringComparison.OrdinalIgnoreCase); return "RTTY";
                case "modem.set_by_id": handled = I(p, 0) == 0; return 0;
                case "modem.get_carrier": return _host.CarrierHz;
                case "modem.set_carrier": { int old = _host.CarrierHz; _host.SetCarrier(I(p, 0)); return old; }
                case "modem.inc_carrier": { int now = _host.CarrierHz + I(p, 0); _host.SetCarrier(now); return now; }
                case "modem.get_bandwidth": return 170;
                case "modem.set_bandwidth":
                case "modem.inc_bandwidth": handled = false; return 170;
                case "modem.get_afc_search_range": return _afcRange;
                case "modem.set_afc_search_range": { int old = _afcRange; _afcRange = I(p, 0); return old; }
                case "modem.inc_afc_search_range": _afcRange += I(p, 0); return _afcRange;
                case "modem.get_quality": return 0.0;

                case "main.get_frequency": return _host.DialHz;
                case "main.set_frequency": handled = false; { double old = _host.DialHz; return old; }
                case "main.inc_frequency": handled = false; return _host.DialHz;
                case "main.get_wf_sideband":
                case "main.get_sideband": return _wfSideband;
                case "main.set_wf_sideband":
                case "main.set_sideband": _wfSideband = S(p, 0); return null;
                case "main.get_afc": return _host.Afc;
                case "main.set_afc": { bool old = _host.Afc; _host.SetAfc(B(p, 0)); return old; }
                case "main.toggle_afc": { bool now = !_host.Afc; _host.SetAfc(now); return now; }
                case "main.get_squelch": return _host.Squelch;
                case "main.set_squelch": { bool old = _host.Squelch; _host.SetSquelch(B(p, 0)); return old; }
                case "main.toggle_squelch": { bool now = !_host.Squelch; _host.SetSquelch(now); return now; }
                case "main.get_squelch_level": return _squelchLevel;
                case "main.set_squelch_level": { double old = _squelchLevel; _squelchLevel = D(p, 0); return old; }
                case "main.inc_squelch_level": _squelchLevel += D(p, 0); return _squelchLevel;
                case "main.get_reverse": return _host.Reverse;
                case "main.set_reverse": { bool old = _host.Reverse; _host.SetReverse(B(p, 0)); return old; }
                case "main.toggle_reverse": { bool now = !_host.Reverse; _host.SetReverse(now); return now; }
                case "main.get_lock": return _lockTx;
                case "main.set_lock": { bool old = _lockTx; _lockTx = B(p, 0); return old; }
                case "main.toggle_lock": return _lockTx = !_lockTx;
                case "main.get_txid": return _txid;
                case "main.set_txid": { bool old = _txid; _txid = B(p, 0); return old; }
                case "main.toggle_txid": return _txid = !_txid;
                case "main.get_rsid": return _rsid;
                case "main.set_rsid": { bool old = _rsid; _rsid = B(p, 0); return old; }
                case "main.toggle_rsid": return _rsid = !_rsid;
                case "main.get_trx_status": return _host.IsTransmitting ? "tx" : "rx";
                case "main.get_trx_state": return _host.IsTransmitting ? "TX" : "RX";
                case "main.tx":
                    _host.StartTx();
                    if (_txWaiting.Length > 0)
                    {
                        string waiting = _txWaiting.ToString();
                        _txWaiting.Clear();
                        SendTx(waiting);
                    }
                    return null;
                case "main.rx":
                case "main.abort":
                    _txWaiting.Clear();
                    _host.StopTx();
                    return null;
                case "main.tune":
                case "main.rx_tx":
                case "main.rx_only":
                case "main.rsid":
                    handled = false; return null;
                case "main.get_status1":
                case "main.get_status2":
                case "main.get_char_rates": return "";
                case "main.get_max_macro_id": return -1;
                case "main.run_macro": handled = false; return null;

                case "text.get_rx_length": return (int)Math.Min(int.MaxValue, _rxBase + _rx.Length);
                case "text.get_rx": return RxRange(I(p, 0), I(p, 1));
                case "text.clear_rx": _rx.Clear(); _rxBase = 0; _rxData = 0; return null;
                case "text.add_tx":
                case "text.add_tx_queu":
                    AddTx(S(p, 0)); return null;
                case "text.add_tx_bytes": AddTx(p.Count > 0 && p[0] is byte[] b ? Encoding.UTF8.GetString(b) : S(p, 0)); return null;
                case "text.clear_tx": _txWaiting.Clear(); return null;
                case "rx.get_data": return RxData();
                case "tx.get_data": { var s = Encoding.UTF8.GetBytes(_txEcho.ToString()); _txEcho.Clear(); return s; }
                case "rxtx.get_data": { var s = Encoding.UTF8.GetBytes(_rxtx.ToString()); _rxtx.Clear(); return s; }

                case "rig.set_name": _rigName = S(p, 0); return null;
                case "rig.get_name": return _rigName;
                case "rig.set_frequency": { double old = _rigHz; _rigHz = D(p, 0); return old; }
                case "rig.get_frequency": return _rigHz > 0 ? _rigHz : _host.DialHz;
                case "rig.set_mode": _rigMode = S(p, 0); return null;
                case "rig.get_mode": return _rigMode;
                case "rig.set_modes": _rigModes = A(p, 0); return null;
                case "rig.get_modes": return _rigModes;
                case "rig.set_bandwidth": _rigBandwidth = S(p, 0); return null;
                case "rig.get_bandwidth": return _rigBandwidth;
                case "rig.set_bandwidths": _rigBandwidths = A(p, 0); return null;
                case "rig.get_bandwidths": return _rigBandwidths;
                case "rig.set_smeter":
                case "rig.set_pwrmeter":
                case "rig.set_notch":
                case "rig.take_control":
                case "rig.release_control": return null;
                case "rig.get_notch": return "0";
                case "main.set_rig_name": _rigName = S(p, 0); return null;
                case "main.set_rig_frequency": { double old = _rigHz; _rigHz = D(p, 0); return old; }
                case "main.set_rig_mode": _rigMode = S(p, 0); return null;
                case "main.get_rig_mode": return _rigMode;
                case "main.set_rig_modes": _rigModes = A(p, 0); return null;
                case "main.get_rig_modes": return _rigModes;
                case "main.set_rig_bandwidth": _rigBandwidth = S(p, 0); return null;
                case "main.get_rig_bandwidth": return _rigBandwidth;
                case "main.set_rig_bandwidths": _rigBandwidths = A(p, 0); return null;
                case "main.get_rig_bandwidths": return _rigBandwidths;

                case "log.clear": _log.Clear(); return null;
                case "log.get_frequency":
                    return (_rigHz > 0 ? _rigHz : _host.DialHz) is var hz && hz > 0 ? (hz / 1000).ToString("0.000", CultureInfo.InvariantCulture) : "";
            }
            if (method.StartsWith("log.get_", StringComparison.Ordinal)) return _log.GetValueOrDefault(method[8..], "");
            if (method.StartsWith("log.set_", StringComparison.Ordinal)) { _log[method[8..]] = S(p, 0); return null; }
            if (Catalog.TryGetValue(method, out var m))
            {
                handled = false;
                return Neutral(m.Signature);
            }
        }
        throw new XmlRpcFault(-32601, "Unknown method: " + method);
    }

    private void AddTx(string text)
    {
        if (_host.IsTransmitting) SendTx(text);
        else _txWaiting.Append(text);
    }

    /// <summary>Textul pleaca in ordine; "^r" (fldigi) = inapoi pe receptie dupa ce iese ce e inainte.</summary>
    private void SendTx(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            int k = text.IndexOf('^', i);
            if (k < 0 || k + 1 >= text.Length)
            {
                _host.SendTx(text[i..]);
                return;
            }
            if (k > i) _host.SendTx(text[i..k]);
            char c = char.ToLowerInvariant(text[k + 1]);
            if (c == 'r') _host.EndTxWhenSent();
            else if (c != 't') _host.SendTx(text.Substring(k, 2));
            i = k + 2;
        }
    }

    private byte[] RxRange(int start, int length)
    {
        long from = Math.Max(start, _rxBase), to = Math.Min((long)start + Math.Max(0, length), _rxBase + _rx.Length);
        if (to <= from) return Array.Empty<byte>();
        return Encoding.UTF8.GetBytes(_rx.ToString((int)(from - _rxBase), (int)(to - from)));
    }

    private byte[] RxData()
    {
        long end = _rxBase + _rx.Length, from = Math.Max(_rxData, _rxBase);
        _rxData = end;
        return from >= end ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(_rx.ToString((int)(from - _rxBase), (int)(end - from)));
    }

    private static object? Neutral(string signature) => signature[0] switch
    {
        's' => "",
        'i' => 0,
        'd' => 0.0,
        'b' => false,
        'A' => Array.Empty<object?>(),
        '6' => Array.Empty<byte>(),
        'S' => new Dictionary<string, object?>(),
        _ => null,
    };

    private static string S(IReadOnlyList<object?> p, int i) => i < p.Count ? Convert.ToString(p[i], CultureInfo.InvariantCulture) ?? "" : "";
    private static int I(IReadOnlyList<object?> p, int i) => i < p.Count ? p[i] switch
    {
        int v => v,
        long v => (int)v,
        double v => (int)Math.Round(v),
        string v when int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) => r,
        _ => 0,
    } : 0;
    private static double D(IReadOnlyList<object?> p, int i) => i < p.Count ? p[i] switch
    {
        double v => v,
        int v => v,
        long v => v,
        string v when double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) => r,
        _ => 0,
    } : 0;
    private static bool B(IReadOnlyList<object?> p, int i) => i < p.Count && p[i] switch
    {
        bool v => v,
        int v => v != 0,
        string v => v is "1" or "true",
        _ => false,
    };
    private static object?[] A(IReadOnlyList<object?> p, int i) => i < p.Count && p[i] is object?[] a ? a : [];

    /// <summary>Metodele fldigi (nume, semnatura "intors:parametri", descriere scurta proprie).</summary>
    private static readonly Dictionary<string, (string Signature, string Help)> Catalog = Build();

    private static Dictionary<string, (string, string)> Build()
    {
        const string list = """
            fldigi.list A:n|lista metodelor
            fldigi.name s:n|numele programului
            fldigi.version_struct S:n|versiunea (major, minor, patch)
            fldigi.version s:n|versiunea
            fldigi.name_version s:n|nume si versiune
            fldigi.config_dir s:n|folderul de configurare
            fldigi.terminate n:i|inchidere (ignorata: RttyDecoder ramane pornit)
            modem.get_name s:n|modemul curent
            modem.get_names A:n|modemurile
            modem.get_id i:n|id-ul modemului
            modem.get_max_id i:n|id-ul maxim
            modem.set_by_name s:s|alege modemul dupa nume
            modem.set_by_id i:i|alege modemul dupa id
            modem.set_carrier i:i|tonul audio
            modem.inc_carrier i:i|muta tonul audio
            modem.get_carrier i:n|tonul audio
            modem.get_afc_search_range i:n|domeniul AFC
            modem.set_afc_search_range i:i|domeniul AFC
            modem.inc_afc_search_range i:i|domeniul AFC
            modem.get_bandwidth i:n|latimea (shift)
            modem.set_bandwidth i:i|latimea
            modem.inc_bandwidth i:i|latimea
            modem.get_quality d:n|calitatea semnalului
            modem.search_up n:n|cautare in sus
            modem.search_down n:n|cautare in jos
            modem.olivia.set_bandwidth n:i|Olivia
            modem.olivia.get_bandwidth i:n|Olivia
            modem.olivia.set_tones n:i|Olivia
            modem.olivia.get_tones i:n|Olivia
            main.get_status1 s:n|bara de stare 1
            main.get_status2 s:n|bara de stare 2
            main.get_sideband s:n|banda laterala
            main.set_sideband n:s|banda laterala
            main.get_wf_sideband s:n|banda laterala a waterfall-ului
            main.set_wf_sideband n:s|banda laterala a waterfall-ului
            main.get_frequency d:n|frecventa statiei
            main.set_frequency d:d|frecventa statiei (doar notata)
            main.inc_frequency d:d|frecventa statiei (doar notata)
            main.get_afc b:n|AFC
            main.set_afc b:b|AFC
            main.toggle_afc b:n|AFC
            main.get_squelch b:n|SQL
            main.set_squelch b:b|SQL
            main.toggle_squelch b:n|SQL
            main.get_squelch_level d:n|nivelul SQL
            main.set_squelch_level d:d|nivelul SQL
            main.inc_squelch_level d:d|nivelul SQL
            main.get_reverse b:n|NORM/REV
            main.set_reverse b:b|NORM/REV
            main.toggle_reverse b:n|NORM/REV
            main.get_lock b:n|blocarea TX
            main.set_lock b:b|blocarea TX
            main.toggle_lock b:n|blocarea TX
            main.get_txid b:n|TXID
            main.set_txid b:b|TXID
            main.toggle_txid b:n|TXID
            main.get_rsid b:n|RSID
            main.set_rsid b:b|RSID
            main.toggle_rsid b:n|RSID
            main.get_trx_status s:n|rx / tx / tune
            main.tx n:n|emisie
            main.tune n:n|acord
            main.rsid n:n|RSID
            main.rx n:n|receptie
            main.rx_tx n:n|RX/TX
            main.rx_only n:n|doar RX
            main.abort n:n|opreste emisia
            main.get_trx_state s:n|RX / TX
            main.get_tx_timing n:s|timpul de emisie
            main.get_char_rates s:n|vitezele de caracter
            main.get_char_timing n:i|timpul unui caracter
            main.set_rig_name n:s|numele statiei
            main.set_rig_frequency d:d|frecventa statiei
            main.set_rig_modes n:A|modurile statiei
            main.set_rig_mode n:s|modul statiei
            main.get_rig_modes A:n|modurile statiei
            main.get_rig_mode s:n|modul statiei
            main.set_rig_bandwidths n:A|filtrele statiei
            main.set_rig_bandwidth n:s|filtrul statiei
            main.get_rig_bandwidth s:n|filtrul statiei
            main.get_rig_bandwidths n:A|filtrele statiei
            main.run_macro n:i|macro
            main.get_max_macro_id i:n|numarul de macro-uri
            rig.set_name n:s|numele statiei
            rig.get_name s:n|numele statiei
            rig.set_frequency d:d|frecventa statiei
            rig.set_smeter n:i|S-metrul
            rig.set_pwrmeter n:i|puterea
            rig.set_modes n:A|modurile statiei
            rig.set_mode n:s|modul statiei
            rig.get_modes A:n|modurile statiei
            rig.get_mode s:n|modul statiei
            rig.set_bandwidths n:A|filtrele statiei
            rig.set_bandwidth n:s|filtrul statiei
            rig.get_frequency d:n|frecventa statiei
            rig.get_bandwidth s:n|filtrul statiei
            rig.get_bandwidths A:n|filtrele statiei
            rig.get_notch s:n|notch
            rig.set_notch n:i|notch
            rig.take_control n:n|controlul statiei
            rig.release_control n:n|controlul statiei
            log.get_frequency s:n|frecventa (kHz)
            log.get_time_on s:n|log
            log.get_time_off s:n|log
            log.get_call s:n|indicativul
            log.get_name s:n|log
            log.get_rst_in s:n|log
            log.get_rst_out s:n|log
            log.set_rst_in n:s|log
            log.set_rst_out n:s|log
            log.get_serial_number s:n|log
            log.set_serial_number n:s|log
            log.get_serial_number_sent s:n|log
            log.get_exchange s:n|log
            log.set_exchange n:s|log
            log.get_state s:n|log
            log.get_province s:n|log
            log.get_country s:n|log
            log.get_qth s:n|log
            log.get_band s:n|log
            log.get_sideband s:n|log
            log.get_notes s:n|log
            log.get_locator s:n|log
            log.get_az s:n|log
            log.clear n:n|goleste randul de log
            log.set_call n:s|indicativul
            log.set_name n:s|log
            log.set_qth n:s|log
            log.set_locator n:s|log
            main.flmsg_online n:n|flmsg
            main.flmsg_available n:n|flmsg
            main.flmsg_transfer n:n|flmsg
            main.flmsg_squelch b:n|flmsg
            io.in_use s:n|ARQ / KISS
            io.enable_kiss n:n|KISS
            io.enable_arq n:n|ARQ
            text.get_rx_length i:n|lungimea textului receptionat
            text.get_rx 6:ii|textul receptionat (start, lungime)
            text.clear_rx n:n|goleste textul receptionat
            text.add_tx n:s|text de emis (^r = inapoi pe RX)
            text.add_tx_queu n:s|text de emis
            text.add_tx_bytes n:6|text de emis
            text.clear_tx n:n|goleste textul de emis
            rxtx.get_data 6:n|RX si TX de la ultima citire
            rx.get_data 6:n|RX de la ultima citire
            tx.get_data 6:n|TX de la ultima citire
            spot.get_auto b:n|spotare
            spot.set_auto b:b|spotare
            spot.toggle_auto b:n|spotare
            spot.pskrep.get_count i:n|PSK Reporter
            wefax.state_string s:n|WEFAX
            wefax.skip_apt s:n|WEFAX
            wefax.skip_phasing s:n|WEFAX
            wefax.set_tx_abort_flag s:n|WEFAX
            wefax.end_reception s:n|WEFAX
            wefax.start_manual_reception s:n|WEFAX
            wefax.set_adif_log s:b|WEFAX
            wefax.set_max_lines s:i|WEFAX
            wefax.get_received_file s:i|WEFAX
            wefax.send_file s:si|WEFAX
            navtex.get_message s:i|NAVTEX
            navtex.send_message s:s|NAVTEX
            """;
        var d = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (var line in list.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int sp = line.IndexOf(' '), bar = line.IndexOf('|');
            d[line[..sp]] = (line[(sp + 1)..bar], line[(bar + 1)..]);
        }
        return d;
    }
}
