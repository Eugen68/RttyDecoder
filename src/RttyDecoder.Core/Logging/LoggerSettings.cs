namespace RttyDecoder.Core.Logging;

/// <summary>Programul de log cu care lucreaza RttyDecoder (niciodata doua deodata).</summary>
public enum LoggerKind
{
    /// <summary>Niciunul: RttyDecoder nu trimite nimic.</summary>
    None,
    /// <summary>Log4OM 2: indicativul in fereastra lui (Remote Control) si QSO-urile logate (UDP).</summary>
    Log4Om,
    /// <summary>N1MM Logger+: RttyDecoder ca motor RTTY in fereastra Digital Interface (in pregatire).</summary>
    N1mm,
}

/// <summary>Cum trimite RttyDecoder QSO-urile in Log4OM.</summary>
public enum Log4OmQsoFormat
{
    /// <summary>Protocolul WSJT-X, mesajul "Logged ADIF" (in Log4OM: conexiune UDP JT_MESSAGE, ca de la JTDX).</summary>
    Wsjtx,
    /// <summary>ADIF ca text (in Log4OM: conexiune UDP ADIF_MESSAGE).</summary>
    Adif,
}

/// <summary>Legatura cu programul de log (Setari > Statia mea si loggere).</summary>
public sealed class LoggerSettings
{
    public const int Log4OmQsoDefaultPort = 2237;
    public const int Log4OmRemoteDefaultPort = 2241;
    public const int N1mmDefaultPort = 7362;

    public LoggerKind Kind { get; set; } = LoggerKind.None;

    /// <summary>Adresa calculatorului cu Log4OM (de obicei acesta).</summary>
    public string Log4OmHost { get; set; } = "127.0.0.1";

    /// <summary>QSO-urile logate (in fereastra de concurs) trimise la Log4OM.</summary>
    public bool Log4OmQsoOn { get; set; } = true;
    public int Log4OmQsoPort { get; set; } = Log4OmQsoDefaultPort;
    public Log4OmQsoFormat Log4OmFormat { get; set; } = Log4OmQsoFormat.Wsjtx;

    /// <summary>Indicativul corespondentului (click pe el) apare si in fereastra de intrare a Log4OM.</summary>
    public bool Log4OmCallOn { get; set; } = true;
    public int Log4OmCallPort { get; set; } = Log4OmRemoteDefaultPort;

    /// <summary>N1MM: portul XML-RPC pe care RttyDecoder raspunde ca fldigi (urmatorul pas).</summary>
    public int N1mmPort { get; set; } = N1mmDefaultPort;

    /// <summary>Porturi in afara 1-65535 si adresa goala inapoi la implicit.</summary>
    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Log4OmHost)) Log4OmHost = "127.0.0.1";
        Log4OmHost = Log4OmHost.Trim();
        if (Log4OmQsoPort is < 1 or > 65535) Log4OmQsoPort = Log4OmQsoDefaultPort;
        if (Log4OmCallPort is < 1 or > 65535) Log4OmCallPort = Log4OmRemoteDefaultPort;
        if (N1mmPort is < 1 or > 65535) N1mmPort = N1mmDefaultPort;
    }

    public LoggerSettings Clone() => (LoggerSettings)MemberwiseClone();
}
