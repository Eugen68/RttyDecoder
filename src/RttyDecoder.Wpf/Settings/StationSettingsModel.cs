using System.Globalization;
using RttyDecoder.Core.Logging;
using RttyDecoder.Wpf.Skimmer;

namespace RttyDecoder.Wpf.Settings;

/// <summary>
/// Setari > Statia mea si loggere: indicativul si datele statiei, programul de log (Log4OM / N1MM Logger+) si
/// spoturile skimmer-ului pentru logger (serverul telnet). Lucreaza pe copii; <see cref="Validate"/> spune ce e
/// gresit, apoi fereastra principala ia rezultatul (<see cref="Station"/>, <see cref="Logger"/>, spoturile).
/// </summary>
public sealed class StationSettingsModel : ObservableObject
{
    private string _myCall, _grid, _qth, _name, _cqZone, _ituZone, _county;
    private LoggerKind _kind;
    private string _log4OmHost, _log4OmQsoPort, _log4OmCallPort, _n1mmPort, _spotPort;
    private bool _log4OmQsoOn, _log4OmCallOn, _spotServer, _spotFromNetwork;
    private Log4OmQsoFormat _format;

    public StationSettingsModel(string myCall, MyStation station, LoggerSettings logger, bool spotServer, int spotPort, bool spotFromNetwork)
    {
        _myCall = myCall ?? "";
        _grid = station.Grid; _qth = station.Qth; _name = station.Name; _county = station.County;
        _cqZone = station.CqZone > 0 ? station.CqZone.ToString(CultureInfo.InvariantCulture) : "";
        _ituZone = station.ItuZone > 0 ? station.ItuZone.ToString(CultureInfo.InvariantCulture) : "";
        _kind = logger.Kind;
        _log4OmHost = logger.Log4OmHost;
        _log4OmQsoOn = logger.Log4OmQsoOn;
        _log4OmQsoPort = logger.Log4OmQsoPort.ToString(CultureInfo.InvariantCulture);
        _format = logger.Log4OmFormat;
        _log4OmCallOn = logger.Log4OmCallOn;
        _log4OmCallPort = logger.Log4OmCallPort.ToString(CultureInfo.InvariantCulture);
        _n1mmPort = logger.N1mmPort.ToString(CultureInfo.InvariantCulture);
        _spotServer = spotServer;
        _spotPort = spotPort.ToString(CultureInfo.InvariantCulture);
        _spotFromNetwork = spotFromNetwork;
    }

    // ---- statia mea
    public string MyCall { get => _myCall; set { if (Set(ref _myCall, value ?? "")) OnPropertyChanged(nameof(SpotterCall)); } }
    public string Grid { get => _grid; set => Set(ref _grid, value ?? ""); }
    public string Qth { get => _qth; set => Set(ref _qth, value ?? ""); }
    public string OperatorName { get => _name; set => Set(ref _name, value ?? ""); }
    public string CqZone { get => _cqZone; set => Set(ref _cqZone, value ?? ""); }
    public string ItuZone { get => _ituZone; set => Set(ref _ituZone, value ?? ""); }
    public string County { get => _county; set => Set(ref _county, value ?? ""); }

    // ---- programul de log
    public LoggerKind Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            OnPropertyChanged(nameof(IsNone)); OnPropertyChanged(nameof(IsLog4Om)); OnPropertyChanged(nameof(IsN1mm));
        }
    }
    public bool IsNone { get => _kind == LoggerKind.None; set { if (value) Kind = LoggerKind.None; } }
    public bool IsLog4Om { get => _kind == LoggerKind.Log4Om; set { if (value) Kind = LoggerKind.Log4Om; } }
    public bool IsN1mm { get => _kind == LoggerKind.N1mm; set { if (value) Kind = LoggerKind.N1mm; } }

    public string Log4OmHost { get => _log4OmHost; set => Set(ref _log4OmHost, value ?? ""); }
    public bool Log4OmQsoOn { get => _log4OmQsoOn; set => Set(ref _log4OmQsoOn, value); }
    public string Log4OmQsoPort { get => _log4OmQsoPort; set => Set(ref _log4OmQsoPort, value ?? ""); }
    /// <summary>0 = WSJT-X (JT_MESSAGE), 1 = ADIF (ADIF_MESSAGE): indexul din lista ferestrei.</summary>
    public int Log4OmFormatIndex { get => (int)_format; set { if (value is 0 or 1 && Set(ref _format, (Log4OmQsoFormat)value)) OnPropertyChanged(); } }
    public bool Log4OmCallOn { get => _log4OmCallOn; set => Set(ref _log4OmCallOn, value); }
    public string Log4OmCallPort { get => _log4OmCallPort; set => Set(ref _log4OmCallPort, value ?? ""); }
    public string N1mmPort { get => _n1mmPort; set => Set(ref _n1mmPort, value ?? ""); }

    // ---- spoturile skimmer-ului
    public bool SpotServer { get => _spotServer; set => Set(ref _spotServer, value); }
    public string SpotPortText { get => _spotPort; set => Set(ref _spotPort, value ?? ""); }
    public bool SpotFromNetwork { get => _spotFromNetwork; set => Set(ref _spotFromNetwork, value); }
    /// <summary>Semnatura spoturilor, din indicativul de mai sus (YO9VA-#).</summary>
    public string SpotterCall => SkimmerViewModel.SpotterFor(_myCall);

    /// <summary>Ce e gresit (null daca e bine): primul camp gresit, in cuvinte.</summary>
    public string? Validate()
    {
        string call = _myCall.Trim();
        if (call.Length > 0 && (call.Length < 3 || call.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '/'))))
            return "Indicativul: doar litere, cifre si /, cel putin 3 caractere.";
        if (!MyStation.IsGrid(_grid)) return "Locatorul: 4, 6 sau 8 caractere, de exemplu KN36 sau KN36DQ.";
        if (!Zone(_cqZone, 40, out _)) return "Zona CQ: un numar intre 1 si 40 (sau gol).";
        if (!Zone(_ituZone, 90, out _)) return "Zona ITU: un numar intre 1 si 90 (sau gol).";
        if (_county.Trim().Any(c => !char.IsAsciiLetterOrDigit(c))) return "Judetul: doar litere si cifre (de exemplu BC).";
        if (_kind == LoggerKind.Log4Om)
        {
            if (_log4OmHost.Trim().Length == 0 || _log4OmHost.Trim().Any(char.IsWhiteSpace)) return "Log4OM: adresa calculatorului (de obicei 127.0.0.1).";
            if (!Port(_log4OmQsoPort, out _)) return "Log4OM: portul pentru QSO-uri trebuie sa fie intre 1 si 65535.";
            if (!Port(_log4OmCallPort, out _)) return "Log4OM: portul Remote Control trebuie sa fie intre 1 si 65535.";
        }
        if (_kind == LoggerKind.N1mm && !Port(_n1mmPort, out _)) return "N1MM: portul trebuie sa fie intre 1 si 65535.";
        if (!Port(_spotPort, out _)) return "Spoturi: portul trebuie sa fie intre 1 si 65535.";
        return null;
    }

    public string ResultMyCall => _myCall.Trim().ToUpperInvariant();

    public MyStation Station => new()
    {
        Grid = Fix(_grid.Trim()),
        Qth = _qth.Trim(),
        Name = _name.Trim(),
        CqZone = Zone(_cqZone, 40, out int cq) ? cq : 0,
        ItuZone = Zone(_ituZone, 90, out int itu) ? itu : 0,
        County = _county.Trim().ToUpperInvariant(),
    };

    public LoggerSettings Logger
    {
        get
        {
            var s = new LoggerSettings
            {
                Kind = _kind,
                Log4OmHost = _log4OmHost.Trim(),
                Log4OmQsoOn = _log4OmQsoOn,
                Log4OmQsoPort = Port(_log4OmQsoPort, out int q) ? q : LoggerSettings.Log4OmQsoDefaultPort,
                Log4OmFormat = _format,
                Log4OmCallOn = _log4OmCallOn,
                Log4OmCallPort = Port(_log4OmCallPort, out int c) ? c : LoggerSettings.Log4OmRemoteDefaultPort,
                N1mmPort = Port(_n1mmPort, out int n) ? n : LoggerSettings.N1mmDefaultPort,
            };
            s.Normalize();
            return s;
        }
    }

    public int SpotPort => Port(_spotPort, out int p) ? p : 7300;

    /// <summary>KN36dq: primele doua litere mari, ultimele doua mici (forma obisnuita).</summary>
    private static string Fix(string grid) =>
        grid.Length <= 4 ? grid.ToUpperInvariant() : grid[..4].ToUpperInvariant() + grid[4..6].ToLowerInvariant() + grid[6..];

    private static bool Zone(string text, int max, out int zone)
    {
        zone = 0;
        if (text.Trim().Length == 0) return true;
        return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out zone) && zone >= 1 && zone <= max;
    }

    private static bool Port(string text, out int port) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;
}
