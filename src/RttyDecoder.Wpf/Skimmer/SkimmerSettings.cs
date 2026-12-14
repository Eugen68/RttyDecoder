namespace RttyDecoder.Wpf.Skimmer;

/// <summary>De unde vine IQ-ul skimmer-ului.</summary>
public enum SkimmerSourceKind
{
    /// <summary>SDRplay (RSP1A pe iesirea RF a FTDX10), prin sdrplay_api.</summary>
    Rsp,
    /// <summary>Fisier WAV IQ (stereo I/Q), pentru proba fara receptor.</summary>
    Wav,
    /// <summary>Intrare audio stereo cu IQ: cablu virtual (de la SDRuno, HDSDR, SDR Console...) sau placa de sunet.</summary>
    SoundCard,
}

/// <summary>Setarile ferestrei Skimmer (salvate in settings.json).</summary>
public sealed class SkimmerSettings
{
    public SkimmerSourceKind Source { get; set; } = SkimmerSourceKind.Rsp;

    /// <summary>Banda IQ (Hz): 48000, 96000 sau 192000.</summary>
    public int SampleRate { get; set; } = 96000;

    public static readonly int[] SampleRates = [48000, 96000, 192000];

    /// <summary>Treapta LNA aleasa de mana (0 = castig maxim).</summary>
    public int Lna { get; set; } = 3;

    /// <summary>Atenuarea IF (dB, 20-59) cand AGC e oprit.</summary>
    public int GainReductionDb { get; set; } = 40;

    public bool Agc { get; set; }

    /// <summary>LNA automat: urca LNA-ul la suprasarcini repetate, coboara dupa liniste.</summary>
    public bool AutoLna { get; set; } = true;

    /// <summary>Corectia ceasului receptorului (ppm).</summary>
    public double Ppm { get; set; }

    public bool BroadcastNotch { get; set; }

    /// <summary>Seria receptorului dorit (gol = primul gasit).</summary>
    public string Serial { get; set; } = "";

    /// <summary>Spectru inversat (alt tap / mixer care inverseaza I si Q).</summary>
    public bool Mirror { get; set; }

    /// <summary>Receptorul urmareste VFO-ul statiei (centrul mutat cand VFO-ul iese din banda utila).</summary>
    public bool FollowVfo { get; set; } = true;

    /// <summary>Centrul folosit fara statie conectata, sau pentru WAV (Hz).</summary>
    public long CenterHz { get; set; } = 14_080_000;

    public string? WavPath { get; set; }

    /// <summary>Intrarea audio IQ (Id-ul WASAPI; null = cea implicita).</summary>
    public string? AudioDeviceId { get; set; }

    /// <summary>Cauta doar in segmentele RTTY ale benzilor (<see cref="RttyDecoder.Core.Skimmer.RttyBandPlan"/>).</summary>
    public bool BandPlanOnly { get; set; } = true;

    /// <summary>Waterfall-ul deasupra spectrului (ascuns = doar linia spectrului).</summary>
    public bool ShowWaterfall { get; set; } = true;

    /// <summary>Inaltimea benzii cu waterfall (pixeli), pastrata cand waterfall-ul e ascuns.</summary>
    public double BandHeight { get; set; } = 250;

    /// <summary>Pragul de detectie peste zgomot (dB).</summary>
    public double DetectDb { get; set; } = 8;

    /// <summary>Cate statii se decodeaza simultan (DeepRTTY pe fiecare).</summary>
    public int MaxDecoders { get; set; } = 48;

    /// <summary>Serverul de spoturi (telnet, format DX cluster) pentru loggere.</summary>
    public bool SpotServer { get; set; }

    public int SpotPort { get; set; } = 7300;

    /// <summary>Spoturile si pentru alte calculatoare din retea (altfel doar 127.0.0.1).</summary>
    public bool SpotFromNetwork { get; set; }

    /// <summary>Deasupra decodorului (fereastra detinuta de fereastra principala).</summary>
    public bool KeepAboveDecoder { get; set; }

    public SkimmerSettings Clone() => (SkimmerSettings)MemberwiseClone();

    /// <summary>Valori in afara domeniului (fisier editat de mana) aduse la cele valide.</summary>
    public void Sanitize()
    {
        if (Array.IndexOf(SampleRates, SampleRate) < 0) SampleRate = 96000;
        Lna = Math.Clamp(Lna, 0, 27);
        GainReductionDb = Math.Clamp(GainReductionDb, 20, 59);
        if (!double.IsFinite(Ppm)) Ppm = 0;
        Ppm = Math.Clamp(Ppm, -100, 100);
        if (CenterHz < 100_000 || CenterHz > 2_000_000_000) CenterHz = 14_080_000;
        if (!double.IsFinite(DetectDb)) DetectDb = 8;
        DetectDb = Math.Clamp(DetectDb, 4, 30);
        MaxDecoders = Math.Clamp(MaxDecoders, 1, 80);
        Serial ??= "";
        if (SpotPort is < 1 or > 65535) SpotPort = 7300;
    }
}
