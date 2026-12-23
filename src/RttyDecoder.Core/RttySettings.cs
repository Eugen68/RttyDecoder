namespace RttyDecoder.Core;

/// <summary>
/// DeepRTTY: pasul dintre ferestrele de 6 s (vezi <see cref="DeepRtty.DeepRttyConst.HopFor(DeepRttyLatency)"/>).
/// Un caracter se confirma dupa ~1,5-2 pasi: Turbo (pas 0,5 s) ~1,3 s, Rapid (pas 2 s) ~3,5 s, Normal (pas 4 s) ~6,5 s. Cu modelul
/// din decembrie 2026, masurat pe W6IWI si QRN: aceeasi precizie la ambele, deci implicit Rapid.
/// </summary>
public enum DeepRttyLatency
{
    /// <summary>Pas 0,5 s: textul confirmat dupa ~1,3 s, provizoriul la fiecare 0,5 s; de ~4 ori mai mult calcul decat Rapid.</summary>
    Turbo = 1,
    Rapid = 2,
    Normal = 4,
    /// <summary>Doar pentru setarile salvate de versiunea cu modelul vechi (pas 8 s); se trateaza ca Normal.</summary>
    Precis = 8,
}

/// <summary>Detectorul de text.</summary>
public enum RttyDecoderType
{
    /// <summary>Rezonatoare Chebyshev pe Mark/Space (implicit).</summary>
    Chebyshev = 0,

    /// <summary>Corelatie pe durata unui bit (Matched Filter).</summary>
    MatchedFilter = 1,

    /// <summary>Modelul neural DeepRTTY (ONNX). Demodulatorul clasic ramane pornit pentru SNR si AFC.</summary>
    DeepRtty = 2,

    /// <summary>
    /// Decodor pe caracter intreg (maximum likelihood, <see cref="Dsp.MlCharDecoder"/>): fara ceas de
    /// bit, tine ritmul caracterelor prin fading si nu scrie nimic pe zgomot (are filtrul lui, fara SQL).
    /// </summary>
    ML = 3,

    /// <summary>ML corectat de Chebyshev si Matched Filter cand amandoua citesc acelasi alt caracter.</summary>
    Vot = 4,
}

/// <summary>Urmarirea frecventei.</summary>
public enum RttyTracking
{
    Off = 0,

    /// <summary>AFC lent (5% din eroarea filtrata la fiecare ~44 ms).</summary>
    Afc = 1,

    /// <summary>Urmarire rapida (25%).</summary>
    Pll = 2,
}

/// <summary>
/// Setarile receptorului RTTY. Clasa simpla, serializabila (System.Text.Json), ca aplicatia gazda sa
/// le poata salva unde vrea. Valorile implicite sunt cele ale aplicatiei Android.
/// </summary>
public sealed class RttySettings
{
    public const double ShiftHz = 170.0;
    public const double MinFilterWidthHz = 54.5;   // 1.2 x baud
    public const double MaxFilterWidthHz = 114.6;  // rCheb = 0.985
    public const double MinDnrWidthHz = 250;
    public const double MaxDnrWidthHz = 1500;
    public const double MinDnrWidthMatchedFilterHz = 400;

    /// <summary>Frecventa audio a tonului Mark (Hz).</summary>
    public double MarkFrequencyHz { get; set; } = 2125.0;

    /// <summary>REV: Space e SUB Mark (Mark = tonul de sus).</summary>
    public bool Reverse { get; set; }

    public RttyDecoderType Decoder { get; set; } = RttyDecoderType.Chebyshev;

    public RttyTracking Tracking { get; set; } = RttyTracking.Off;

    /// <summary>Noise Blanker (impulsuri QRN).</summary>
    public bool NoiseBlanker { get; set; }

    /// <summary>Pragul NB, multiplu al nivelului mediu (2..12).</summary>
    public double NoiseBlankerThreshold { get; set; } = 5.0;

    /// <summary>DNR: bandpass centrat intre Mark si Space.</summary>
    public bool Dnr { get; set; }

    public double DnrWidthHz { get; set; } = 250.0 + 9 * (1250.0 / 20.0); // ~812 Hz, ca pe Android (pasul 9)

    /// <summary>SNR gating: la energie prea mica decizia deriva spre Mark (idle).</summary>
    public bool SnrGating { get; set; }

    /// <summary>Pragul SNR-G, multiplu al podelei de zgomot (1..3).</summary>
    public double SnrGatingK { get; set; } = 1.3;

    /// <summary>ATC W7AY - ajuta la fading selectiv; doar pentru Chebyshev.</summary>
    public bool Atc { get; set; }

    /// <summary>Volantul de caracter (sincronizare pe RTTY continuu).</summary>
    public bool Flywheel { get; set; } = true;

    /// <summary>Sensibilitatea deciziei (0..0.20); sub prag bitul e considerat Mark.</summary>
    public double Sensitivity { get; set; } = 0.05;

    /// <summary>Latimea rezonatoarelor Chebyshev (Hz).</summary>
    public double FilterWidthHz { get; set; } = (1.0 - 0.992) * 48000.0 / (2 * Math.PI);

    /// <summary>Tabelul FIGS US-TTY in loc de ITA2.</summary>
    public bool UsTty { get; set; }

    /// <summary>
    /// SQL: textul decodorului clasic iese doar cand caracterele vin in ritmul RTTY (semnal real), nu
    /// pe zgomot. Nu afecteaza decodarea; la DeepRTTY nu se aplica.
    /// </summary>
    public bool Squelch { get; set; } = true;

    /// <summary>Pragul SQL: proportia minima de caractere in ritm (0.1..0.8).</summary>
    public double SquelchLevel { get; set; } = 0.35;

    /// <summary>DeepRTTY: cat de repede se confirma textul (vezi <see cref="DeepRttyLatency"/>).</summary>
    public DeepRttyLatency DeepLatency { get; set; } = DeepRttyLatency.Rapid;

    public RttySettings Clone() => (RttySettings)MemberwiseClone();
}
