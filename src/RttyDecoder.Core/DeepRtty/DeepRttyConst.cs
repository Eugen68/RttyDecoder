namespace RttyDecoder.Core.DeepRtty;

/// <summary>
/// Parametrii modelului DeepRTTY (e04, github.com/e04/DeepRTTY, MIT) - din model.onnx.json, modelul din
/// 12.12.2026 (3,5 milioane de parametri, fereastra de 6 s, spectrograma cu FFT 256). Modelul e inclus
/// ca resursa in RttyDecoder.Core.dll.
/// </summary>
public static class DeepRttyConst
{
    public const string ModelResource = "RttyDecoder.Core.Models.model_rtty.onnx";

    public const int SampleRate = 3200;
    public const double CentruHz = 800.0;
    public const double Baud = 45.45;

    public const int FftLength = 256;
    public const int WinLength = 96;
    public const int HopLength = 24;
    public const int OutputHopLength = 48;

    /// <summary>Bin-urile 650-950 Hz, cate 12,5 Hz: ceil(650 / 12.5) .. floor(950 / 12.5) (25 de bin-uri).</summary>
    public const int StartBin = 52;
    public const int StopBin = 77;
    public const int Bins = StopBin - StartBin;

    /// <summary>Indexul clasei blank; clasele 0..31 sunt codurile ITA2.</summary>
    public const int BlankIndex = 32;

    public const double NoiseLevelQuantile = 0.25;
    public const double SilentFrameReferenceQuantile = 0.9;
    public const float SilentFrameRelativeLevel = 0.01f;
    public const float NoiseLevelRayleighFactor = 0.7585276164409321f;
    public const float NoiseLevelMinRelativeToPeak = 0.001f;
    public const float NoiseLevelMin = 0.00001f;

    /// <summary>Fereastra de decodare: 6 s (modelul din decembrie 2026; cel vechi folosea 12 s).</summary>
    public const int Window = 6 * SampleRate;

    /// <summary>Marginea nesigura a fiecarei ferestre interioare: 0.5 s.</summary>
    public const int EdgeGuard = SampleRate / 2;

    /// <summary>Toleranta de imperechere intre ferestre: 0.45 dintr-un caracter (7.5 biti).</summary>
    public const double Tolerance = 0.45 * 7.5 / Baud * SampleRate;

    /// <summary>Un caracter RTTY (start + 5 biti + 1.5 stop), in esantioane.</summary>
    public const double CharacterSamples = 7.5 / Baud * SampleRate;

    /// <summary>
    /// Pasul maxim: suprapunerea a doua ferestre, fara cele doua margini nesigure, trebuie sa cuprinda
    /// cel putin doua caractere (aceeasi regula ca referinta Python) - ~4,6 s la fereastra de 6 s.
    /// </summary>
    public static readonly int MaxHop =
        (int)Math.Floor((Window - 2 * EdgeGuard - 2 * CharacterSamples) / OutputHopLength) * OutputHopLength;

    /// <summary>Pasul implicit al ferestrelor: 4 s (Normal), ca in referinta Python actuala.</summary>
    public static readonly int Hop = HopFor(4);

    /// <summary>Pasul pentru alegerea din interfata: Turbo 0,5 s, Rapid 2 s, Normal 4 s (Precis, din setari vechi, = Normal).</summary>
    public static int HopFor(DeepRttyLatency latency) => HopFor(latency switch
    {
        DeepRttyLatency.Turbo => 0.5,
        DeepRttyLatency.Rapid => 2,
        _ => 4,
    });

    /// <summary>Pasul de <paramref name="seconds"/> secunde, rotunjit la grila cadrelor de iesire (48 esantioane), cel mult <see cref="MaxHop"/>.</summary>
    public static int HopFor(double seconds) =>
        Math.Min(Math.Max(1, (int)Math.Round(seconds * SampleRate / OutputHopLength, MidpointRounding.AwayFromZero)) * OutputHopLength, MaxHop);
}
