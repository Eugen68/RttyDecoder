namespace RttyDecoder.Core.Logging;

/// <summary>Cum trimite RttyDecoder QSO-urile in Log4OM.</summary>
public enum Log4OmQsoFormat
{
    /// <summary>Protocolul WSJT-X, mesajul "Logged ADIF" (in Log4OM: conexiune UDP JT_MESSAGE, ca de la JTDX).</summary>
    Wsjtx,
    /// <summary>ADIF ca text (in Log4OM: conexiune UDP ADIF_MESSAGE).</summary>
    Adif,
}

/// <summary>
/// Legatura cu programele de log (Setari > Statia mea si loggere). Amandoua sunt pornite implicit: rulezi Log4OM
/// sau N1MM Logger+ (niciodata amandoua deodata) si RttyDecoder lucreaza cu cel pornit, fara sa intri in setari.
/// Bifele sunt doar ca sa opresti unul daca e nevoie.
/// </summary>
public sealed class LoggerSettings
{
    public const int Log4OmQsoDefaultPort = 2237;
    public const int Log4OmRemoteDefaultPort = 2241;
    public const int N1mmDefaultPort = 7362;

    /// <summary>
    /// Log4OM: indicativul (Remote Control) si QSO-urile logate, prin UDP. Cu Log4OM oprit mesajele se pierd
    /// fara nicio eroare; cand porneste, primeste de la urmatorul click / QSO.
    /// </summary>
    public bool Log4OmOn { get; set; } = true;

    /// <summary>N1MM Logger+: RttyDecoder asculta ca fldigi (XML-RPC) si N1MM se conecteaza cand porneste (in pregatire).</summary>
    public bool N1mmOn { get; set; } = true;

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

    /// <summary>
    /// Emulatorul CAT: pe <see cref="CatEmulatorPort"/> RttyDecoder se prezinta ca un FTDX10, iar N1MM (setat cu
    /// FTDX10 pe celalalt capat al perechii virtuale com0com) comanda statia prin RttyDecoder, care ramane singurul
    /// legat la statia reala. Oprit implicit: cere perechea de porturi virtuale.
    /// </summary>
    public bool CatEmulatorOn { get; set; }

    /// <summary>Capatul nostru al perechii virtuale (de ex. COM21; N1MM pe COM20).</summary>
    public string CatEmulatorPort { get; set; } = "";

    /// <summary>Porturi in afara 1-65535 si adresa goala inapoi la implicit.</summary>
    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Log4OmHost)) Log4OmHost = "127.0.0.1";
        Log4OmHost = Log4OmHost.Trim();
        if (Log4OmQsoPort is < 1 or > 65535) Log4OmQsoPort = Log4OmQsoDefaultPort;
        if (Log4OmCallPort is < 1 or > 65535) Log4OmCallPort = Log4OmRemoteDefaultPort;
        if (N1mmPort is < 1 or > 65535) N1mmPort = N1mmDefaultPort;
        CatEmulatorPort = (CatEmulatorPort ?? "").Trim().ToUpperInvariant();
    }

    public LoggerSettings Clone() => (LoggerSettings)MemberwiseClone();
}
