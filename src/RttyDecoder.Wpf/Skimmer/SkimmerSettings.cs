using System.IO;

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
    /// <summary>Receptor HPSDR prin retea: TRX-duo / Red Pitaya (aplicatiile "SDR receiver compatible with HPSDR"), Hermes...</summary>
    Hpsdr,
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

    /// <summary>LNA si atenuarea IF tinute minte pe banda ("40m" -> [LNA, dB]); <see cref="Lna"/> si
    /// <see cref="GainReductionDb"/> sunt cele ale benzii <see cref="GainBand"/>.</summary>
    public Dictionary<string, int[]> BandGain { get; set; } = new();

    /// <summary>Banda careia ii apartin <see cref="Lna"/> si <see cref="GainReductionDb"/> (gol = niciuna inca).</summary>
    public string GainBand { get; set; } = "";

    /// <summary>
    /// Receptorul a trecut pe <paramref name="band"/>: LNA-ul si IF-ul benzii de dinainte se pun deoparte si se iau
    /// cele tinute minte pentru banda noua (o banda noua porneste de la cele de acum). True daca s-au schimbat valorile.
    /// </summary>
    public bool SwitchGainBand(string? band)
    {
        if (string.IsNullOrEmpty(band) || band == GainBand) return false;
        RememberGainBand();
        GainBand = band;
        if (BandGain.TryGetValue(band, out var g) && g is { Length: 2 } && (g[0] != Lna || g[1] != GainReductionDb))
        {
            Lna = Math.Clamp(g[0], 0, 27);
            GainReductionDb = Math.Clamp(g[1], 20, 59);
            return true;
        }
        BandGain[band] = [Lna, GainReductionDb];
        return false;
    }

    /// <summary>LNA sau IF schimbate de mana: se tin minte pentru banda de acum.</summary>
    public void RememberGainBand()
    {
        if (GainBand.Length > 0) BandGain[GainBand] = [Lna, GainReductionDb];
    }

    /// <summary>LNA automat: urca LNA-ul la suprasarcini repetate, coboara dupa liniste.</summary>
    public bool AutoLna { get; set; } = true;

    /// <summary>Corectia ceasului receptorului (ppm).</summary>
    public double Ppm { get; set; }

    public bool BroadcastNotch { get; set; }

    /// <summary>Seria receptorului dorit (gol = primul gasit).</summary>
    public string Serial { get; set; } = "";

    /// <summary>Adresa TRX-duo / a receptorului HPSDR (gol = cautat in retea; cu adresa, aplicatia HPSDR se porneste singura).</summary>
    public string HpsdrHost { get; set; } = "";

    /// <summary>Protocolul HPSDR: 0 = cel in care raspunde receptorul, 1 sau 2.</summary>
    public int HpsdrProtocol { get; set; }

    /// <summary>Receptorul e acordat de program (RSP, HPSDR): centrul se muta dupa VFO.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Tunable => Source is SkimmerSourceKind.Rsp or SkimmerSourceKind.Hpsdr;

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

    /// <summary>Segmentele RTTY modificate cu mouse-ul pe banda (null = cele implicite, <see cref="RttyDecoder.Core.Skimmer.RttyBandPlan.Segments"/>).</summary>
    public List<RttyDecoder.Core.Skimmer.RttySegment>? Segments { get; set; }

    /// <summary>Filtrul listei: doar statiile care cheama CQ.</summary>
    public bool OnlyCq { get; set; }

    /// <summary>Filtrul listei: fara dublurile din log-ul de concurs.</summary>
    public bool OnlyNew { get; set; }

    /// <summary>Filtrul listei: doar multiplicatorii noi.</summary>
    public bool OnlyMultipliers { get; set; }

    /// <summary>Waterfall-ul deasupra spectrului (ascuns = doar linia spectrului).</summary>
    public bool ShowWaterfall { get; set; } = true;

    /// <summary>Lista fara coloana cu textul decodat: doar frecventa, indicativul, tara, CQ si nivelul.</summary>
    public bool HideText { get; set; }

    /// <summary>Inaltimea benzii cu waterfall (pixeli), pastrata cand waterfall-ul e ascuns.</summary>
    public double BandHeight { get; set; } = 250;

    /// <summary>Pragul de detectie peste zgomot (dB).</summary>
    public double DetectDb { get; set; } = 6;

    /// <summary>Cate statii se decodeaza simultan (DeepRTTY pe fiecare).</summary>
    public int MaxDecoders { get; set; } = 48;

    /// <summary>Pasul DeepRTTY al statiilor obisnuite: Rapid (implicit) sau Normal. Statia acordata si Pile Up: Turbo.</summary>
    public RttyDecoder.Core.DeepRttyLatency DeepLatency { get; set; } = RttyDecoder.Core.DeepRttyLatency.Rapid;

    /// <summary>Serverul de spoturi (telnet, format DX cluster) pentru loggere.</summary>
    public bool SpotServer { get; set; }

    public int SpotPort { get; set; } = 7300;

    /// <summary>Spoturile si pentru alte calculatoare din retea (altfel doar 127.0.0.1).</summary>
    public bool SpotFromNetwork { get; set; }

    /// <summary>Deasupra decodorului (fereastra detinuta de fereastra principala).</summary>
    public bool KeepAboveDecoder { get; set; }

    /// <summary>Unde se salveaza inregistrarile IQ (gol = Documente\RttyDecoder\IQ).</summary>
    public string IqFolder { get; set; } = "";

    /// <summary>Folderul inregistrarilor IQ: cel ales sau cel implicit.</summary>
    public string IqFolderOrDefault() => string.IsNullOrWhiteSpace(IqFolder)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RttyDecoder", "IQ")
        : IqFolder;

    /// <summary>Jurnalul statiilor (fisier text: intrari, iesiri, frecvente, indicative) la fiecare pornire.</summary>
    public bool SaveJournal { get; set; } = true;

    /// <summary>Unde se salveaza jurnalele (gol = Documente\RttyDecoder\Jurnal).</summary>
    public string JournalFolder { get; set; } = "";

    /// <summary>Folderul jurnalelor: cel ales sau cel implicit.</summary>
    public string JournalFolderOrDefault() => string.IsNullOrWhiteSpace(JournalFolder)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RttyDecoder", "Jurnal")
        : JournalFolder;

    public SkimmerSettings Clone()
    {
        var c = (SkimmerSettings)MemberwiseClone();
        c.BandGain = BandGain.ToDictionary(p => p.Key, p => (int[])p.Value.Clone());
        c.Segments = Segments?.ToList();
        return c;
    }

    /// <summary>Valori in afara domeniului (fisier editat de mana) aduse la cele valide.</summary>
    public void Sanitize()
    {
        if (Array.IndexOf(SampleRates, SampleRate) < 0) SampleRate = 96000;
        if (DeepLatency != RttyDecoder.Core.DeepRttyLatency.Normal) DeepLatency = RttyDecoder.Core.DeepRttyLatency.Rapid;
        Lna = Math.Clamp(Lna, 0, 27);
        GainReductionDb = Math.Clamp(GainReductionDb, 20, 59);
        if (!double.IsFinite(Ppm)) Ppm = 0;
        Ppm = Math.Clamp(Ppm, -100, 100);
        if (CenterHz < 100_000 || CenterHz > 2_000_000_000) CenterHz = 14_080_000;
        if (!double.IsFinite(DetectDb)) DetectDb = 6;
        DetectDb = Math.Clamp(DetectDb, 4, 30);
        MaxDecoders = Math.Clamp(MaxDecoders, 1, 80);
        Serial ??= "";
        HpsdrHost = (HpsdrHost ?? "").Trim();
        if (HpsdrProtocol is not (0 or 1 or 2)) HpsdrProtocol = 0;
        IqFolder ??= "";
        JournalFolder ??= "";
        BandGain ??= new();
        GainBand ??= "";
        if (SpotPort is < 1 or > 65535) SpotPort = 7300;
    }
}
