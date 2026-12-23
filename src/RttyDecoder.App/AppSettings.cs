using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RttyDecoder.Audio;
using RttyDecoder.Core;

namespace RttyDecoder.App;

/// <summary>Setarile aplicatiei, in %APPDATA%\YO9VA\RttyDecoder\settings.json.</summary>
public sealed class AppSettings
{
    /// <summary>Folderul setarilor: %APPDATA%\YO9VA\RttyDecoder.</summary>
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YO9VA", "RttyDecoder");

    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    /// <summary>Ultima versiune buna, de dinaintea primei salvari din sesiunea curenta.</summary>
    private static readonly string BackupPath = Path.Combine(Folder, "settings.bak.json");

    /// <summary>Ce s-a intamplat la incarcare cand settings.json nu s-a putut citi (null = totul in regula).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? LoadProblem { get; private set; }

    // settings.json citit bine in sesiunea asta: la prima salvare devine copia de siguranta
    private bool _loadedFromFile;
    private bool _backedUp;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public RttySettings? Rtty { get; set; }

    public string? DeviceId { get; set; }

    public AudioChannel Channel { get; set; } = AudioChannel.Left;

    public bool RealTime { get; set; } = true;

    /// <summary>Volumul monitorizarii (0-100). Butonul MONITOR porneste mereu oprit.</summary>
    public double MonitorVolume { get; set; } = 50;

    /// <summary>Placa pe care se aude MONITOR (id WASAPI); gol = iesirea implicita a Windows.</summary>
    public string? MonitorDeviceId { get; set; }

    /// <summary>AGC-ul receptorului SDR din skimmer: Rapid, Lent sau Oprit.</summary>
    public string? SdrAgc { get; set; }

    /// <summary>Intrarea SDR: doar statia acordata (filtrul ingust).</summary>
    public bool SdrNarrow { get; set; }

    /// <summary>Indicativul propriu (evidentiat altfel, neinclus in lista statiilor).</summary>
    public string? MyCall { get; set; }

    /// <summary>Datele statiei proprii: locator, QTH, nume, zonele CQ / ITU, judetul.</summary>
    public RttyDecoder.Core.Logging.MyStation Station { get; set; } = new();

    /// <summary>Programul de log (Log4OM, N1MM Logger+).</summary>
    public RttyDecoder.Core.Logging.LoggerSettings Logger { get; set; } = new();

    public bool ShowStations { get; set; } = true;

    /// <summary>Reglajele waterfall-ului (podea auto/manuala, interval, gama).</summary>
    public RttyDecoder.Wpf.WaterfallSettings Waterfall { get; set; } = new() { LevelScaleVersion = 2 };

    /// <summary>Emisia RTTY (FSK).</summary>
    public RttyDecoder.Core.Tx.RttyTxSettings Tx { get; set; } = new();

    /// <summary>Macro-urile F1..F8 (lipsa = cele implicite).</summary>
    public List<RttyDecoder.Wpf.MacroSettings>? Macros { get; set; }

    /// <summary>Conexiunea la statie (HamRig): direct CAT Yaesu sau OmniRig.</summary>
    public HamRig.RigSettings Rig { get; set; } = new();

    // Conturile QRZ.com / HamQTH.com pentru verificarea online a indicativelor (ca in CwDecoder).
    // Utilizatorii in clar; parolele criptate cu Windows DPAPI (doar acest cont Windows, pe acest
    // calculator le poate citi). Parolele se citesc/scriu doar prin Get/Set*Password.
    public string? QrzUsername { get; set; }
    public string? QrzPasswordProtected { get; set; }
    public string? HamQthUsername { get; set; }
    public string? HamQthPasswordProtected { get; set; }

    public string GetQrzPassword() => Unprotect(QrzPasswordProtected);
    public void SetQrzPassword(string password) => QrzPasswordProtected = Protect(password);
    public string GetHamQthPassword() => Unprotect(HamQthPasswordProtected);
    public void SetHamQthPassword(string password) => HamQthPasswordProtected = Protect(password);

    private static string? Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return null;
        byte[] encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(plaintext), null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    private static string Unprotect(string? protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return "";
        try
        {
            byte[] decrypted = ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch
        {
            // criptat de alt utilizator / alt calculator (settings.json copiat): ca si cum n-ar fi setat
            return "";
        }
    }

    /// <summary>Pozitia si marimea ferestrei Contest (null = implicit, centrata pe fereastra principala).</summary>
    public WindowBounds? ContestWindow { get; set; }

    /// <summary>Skimmer-ul RTTY (receptorul SDR, pragurile); null = implicit.</summary>
    public RttyDecoder.Wpf.Skimmer.SkimmerSettings? Skimmer { get; set; }

    /// <summary>Pozitia si marimea ferestrei Skimmer.</summary>
    public WindowBounds? SkimmerWindow { get; set; }

    /// <summary>Pozitia ferestrei (coltul stanga-sus, in pixeli WPF); null = centrata.</summary>
    public double? Left { get; set; }

    public double? Top { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public bool Maximized { get; set; }

    /// <summary>
    /// settings.json; daca e corupt (scris pe jumatate de o versiune veche, editat gresit), il pastram ca
    /// settings.corupt_*.json si incercam copia de siguranta - nu pornim pe tacute cu setarile pierdute.
    /// </summary>
    public static AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new AppSettings();
        if (TryRead(FilePath, out var settings, out var error))
        {
            settings._loadedFromFile = true;
            return settings;
        }
        string? kept = null;
        try
        {
            kept = Path.Combine(Folder, $"settings.corupt_{DateTime.UtcNow:yyyyMMdd_HHmmss}Z.json");
            File.Copy(FilePath, kept, overwrite: true);
        }
        catch
        {
            kept = null;
        }
        string where = kept != null ? $" Fisierul stricat e pastrat in {kept}." : "";
        if (File.Exists(BackupPath) && TryRead(BackupPath, out var backup, out _))
        {
            backup.LoadProblem = $"Setarile nu s-au putut citi ({error}); am pornit cu copia de siguranta (settings.bak.json).{where}";
            return backup;
        }
        return new AppSettings { LoadProblem = $"Setarile nu s-au putut citi ({error}); am pornit cu valorile implicite.{where}" };
    }

    private static bool TryRead(string path, out AppSettings settings, out string error)
    {
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? throw new JsonException("fisier gol");
            error = "";
            return true;
        }
        catch (Exception e)
        {
            settings = null!;
            error = e.Message;
            return false;
        }
    }

    /// <summary>
    /// Scriere atomica (fisier temporar, apoi inlocuire): o pana de curent in timpul salvarii lasa fie setarile
    /// vechi, fie pe cele noi, niciodata un fisier taiat. La prima salvare din sesiune, versiunea citita la pornire
    /// devine settings.bak.json.
    /// </summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            if (_loadedFromFile && !_backedUp && File.Exists(FilePath))
            {
                File.Copy(FilePath, BackupPath, overwrite: true);
                _backedUp = true;
            }
            RttyDecoder.Wpf.Contest.ContestFiles.AtomicWrite(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch
        {
            // nu blocam inchiderea aplicatiei
        }
    }
}

/// <summary>Pozitia, marimea si starea unei ferestre secundare (salvate in settings.json).</summary>
public sealed class WindowBounds
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}
