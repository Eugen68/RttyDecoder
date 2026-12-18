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
    private string _log4OmHost, _log4OmQsoPort, _log4OmCallPort, _n1mmPort, _spotPort, _catPort;
    private bool _log4OmOn, _n1mmOn, _log4OmQsoOn, _log4OmCallOn, _spotServer, _spotFromNetwork, _catOn;
    private Log4OmQsoFormat _format;

    public StationSettingsModel(string myCall, MyStation station, LoggerSettings logger, bool spotServer, int spotPort, bool spotFromNetwork)
    {
        _myCall = myCall ?? "";
        _grid = station.Grid; _qth = station.Qth; _name = station.Name; _county = station.County;
        _cqZone = station.CqZone > 0 ? station.CqZone.ToString(CultureInfo.InvariantCulture) : "";
        _ituZone = station.ItuZone > 0 ? station.ItuZone.ToString(CultureInfo.InvariantCulture) : "";
        _log4OmOn = logger.Log4OmOn;
        _n1mmOn = logger.N1mmOn;
        _log4OmHost = logger.Log4OmHost;
        _log4OmQsoOn = logger.Log4OmQsoOn;
        _log4OmQsoPort = logger.Log4OmQsoPort.ToString(CultureInfo.InvariantCulture);
        _format = logger.Log4OmFormat;
        _log4OmCallOn = logger.Log4OmCallOn;
        _log4OmCallPort = logger.Log4OmCallPort.ToString(CultureInfo.InvariantCulture);
        _n1mmPort = logger.N1mmPort.ToString(CultureInfo.InvariantCulture);
        _catOn = logger.CatEmulatorOn;
        _catPort = logger.CatEmulatorPort;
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
    /// <summary>Log4OM: indicativul si QSO-urile (cand Log4OM ruleaza).</summary>
    public bool Log4OmOn { get => _log4OmOn; set => Set(ref _log4OmOn, value); }
    /// <summary>N1MM Logger+: RttyDecoder asteapta conectarea lui (cand N1MM ruleaza).</summary>
    public bool N1mmOn { get => _n1mmOn; set => Set(ref _n1mmOn, value); }

    public string Log4OmHost { get => _log4OmHost; set => Set(ref _log4OmHost, value ?? ""); }
    public bool Log4OmQsoOn { get => _log4OmQsoOn; set => Set(ref _log4OmQsoOn, value); }
    public string Log4OmQsoPort { get => _log4OmQsoPort; set => Set(ref _log4OmQsoPort, value ?? ""); }
    /// <summary>0 = WSJT-X (JT_MESSAGE), 1 = ADIF (ADIF_MESSAGE): indexul din lista ferestrei.</summary>
    public int Log4OmFormatIndex { get => (int)_format; set { if (value is 0 or 1 && Set(ref _format, (Log4OmQsoFormat)value)) OnPropertyChanged(); } }
    public bool Log4OmCallOn { get => _log4OmCallOn; set => Set(ref _log4OmCallOn, value); }
    public string Log4OmCallPort { get => _log4OmCallPort; set => Set(ref _log4OmCallPort, value ?? ""); }
    public string N1mmPort { get => _n1mmPort; set => Set(ref _n1mmPort, value ?? ""); }

    /// <summary>Emulatorul CAT (un FTDX10 pe un port virtual, pentru N1MM).</summary>
    public bool CatEmulatorOn { get => _catOn; set => Set(ref _catOn, value); }
    public string CatEmulatorPort { get => _catPort; set => Set(ref _catPort, value ?? ""); }

    /// <summary>Porturile COM ale calculatorului (lista din fereastra).</summary>
    public IReadOnlyList<string> AvailablePorts { get; init; } = Array.Empty<string>();

    /// <summary>Porturile folosite de statie (CAT, manipulare): emulatorul nu poate sta pe ele.</summary>
    public IReadOnlyCollection<string> RigPorts { get; init; } = Array.Empty<string>();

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
        if (_log4OmOn)
        {
            if (_log4OmHost.Trim().Length == 0 || _log4OmHost.Trim().Any(char.IsWhiteSpace)) return "Log4OM: adresa calculatorului (de obicei 127.0.0.1).";
            if (!Port(_log4OmQsoPort, out _)) return "Log4OM: portul pentru QSO-uri trebuie sa fie intre 1 si 65535.";
            if (!Port(_log4OmCallPort, out _)) return "Log4OM: portul Remote Control trebuie sa fie intre 1 si 65535.";
        }
        if (_n1mmOn && !Port(_n1mmPort, out _)) return "N1MM: portul trebuie sa fie intre 1 si 65535.";
        if (_n1mmOn && _catOn)
        {
            string cat = _catPort.Trim().ToUpperInvariant();
            if (!(cat.StartsWith("COM", StringComparison.Ordinal) && cat.Length > 3 && cat[3..].All(char.IsAsciiDigit)))
                return "Emulatorul CAT: alege portul nostru din perechea virtuala (de exemplu COM21).";
            if (RigPorts.Any(r => string.Equals(r?.Trim(), cat, StringComparison.OrdinalIgnoreCase)))
                return $"Emulatorul CAT: {cat} e portul statiei; alege capatul nostru al perechii virtuale (com0com).";
        }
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
                Log4OmOn = _log4OmOn,
                N1mmOn = _n1mmOn,
                Log4OmHost = _log4OmHost.Trim(),
                Log4OmQsoOn = _log4OmQsoOn,
                Log4OmQsoPort = Port(_log4OmQsoPort, out int q) ? q : LoggerSettings.Log4OmQsoDefaultPort,
                Log4OmFormat = _format,
                Log4OmCallOn = _log4OmCallOn,
                Log4OmCallPort = Port(_log4OmCallPort, out int c) ? c : LoggerSettings.Log4OmRemoteDefaultPort,
                N1mmPort = Port(_n1mmPort, out int n) ? n : LoggerSettings.N1mmDefaultPort,
                CatEmulatorOn = _catOn,
                CatEmulatorPort = _catPort,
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
