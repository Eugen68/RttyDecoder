using RttyDecoder.Core;

namespace RttyDecoder.Wpf;

public sealed record ReceptionProfileChoice(RttyReceptionProfile? Id, string Name, string Description);

public sealed partial class RttyDecoderViewModel
{
    public IReadOnlyList<ReceptionProfileChoice> ReceptionProfiles { get; } = new[]
    {
        new ReceptionProfileChoice(null, "Personalizat", "Reglaje manuale. Alegerea nu reseteaza valorile curente."),
        new ReceptionProfileChoice(RttyReceptionProfile.GoodSignal, "Semnal bun · rapid", "Matched Filter + SQL 35%. Acord bun, fading lent. Fara intarzierea modelului neural."),
        new ReceptionProfileChoice(RttyReceptionProfile.WeakSignal, "Semnal slab · DeepRTTY", "DeepRTTY: cele mai putine erori pe proba QRN; confirmarea textului dupa ~3,5 s (Rapid; Turbo ~1,3 s, Normal ~6,5 s)."),
        new ReceptionProfileChoice(RttyReceptionProfile.QrnFlutter, "QRN / flutter · rapid", "Chebyshev + SQL 35%. Alternativa clasica rapida; NB si ATC raman oprite deoarece nu au imbunatatit proba QRN masurata.")
    };

    private ReceptionProfileChoice? _selectedReceptionProfile;
    public ReceptionProfileChoice? SelectedReceptionProfile
    {
        get => _selectedReceptionProfile ?? ReceptionProfiles[0];
        set
        {
            if (value == null || !Set(ref _selectedReceptionProfile, value)) return;
            if (value.Id is { } id)
            {
                Receiver.Update(settings => RttyProfiles.Apply(id, settings));
                SyncFromSettings(Receiver.Settings);
                Message = value.Description;
            }
        }
    }

    private void SyncProfile(RttySettings settings, bool infer = false)
    {
        var current = SelectedReceptionProfile!;
        ReceptionProfileChoice selected = current;
        if (infer)
            selected = ReceptionProfiles.FirstOrDefault(p => p.Id is { } id && RttyProfiles.Matches(id, settings)) ?? ReceptionProfiles[0];
        else if (current.Id is { } id && !RttyProfiles.Matches(id, settings))
            selected = ReceptionProfiles[0];
        Set(ref _selectedReceptionProfile, selected, nameof(SelectedReceptionProfile));
    }

    /// <summary>SNR-G, Volant si Sensibilitate conteaza: decodoarele clasice si martorii votului.</summary>
    public bool IsClassic => Decoder is RttyDecoderType.Chebyshev or RttyDecoderType.MatchedFilter or RttyDecoderType.Vot;
    /// <summary>ATC: Chebyshev, si Chebyshev-ul din vot.</summary>
    public bool IsChebyshevDecoder => Decoder is RttyDecoderType.Chebyshev or RttyDecoderType.Vot;
    /// <summary>SQL: doar textul Chebyshev / Matched Filter; ML, Vot si DeepRTTY au filtrul lor de zgomot.</summary>
    public bool UsesSquelch => Decoder is RttyDecoderType.Chebyshev or RttyDecoderType.MatchedFilter;
    public bool CanAdjustSnrGate => IsClassic && SnrGating;
    public bool CanAdjustSquelch => UsesSquelch && Squelch;
    public string DecoderHelp => Decoder switch
    {
        RttyDecoderType.DeepRtty => "DeepRTTY primeste audio-ul original. NB, DNR si latimea filtrului schimba numai masurarea SNR si urmarirea AFC/PLL, nu filtreaza intrarea modelului. SQL, SNR-G, ATC, Volant si Sensibilitate nu modifica textul neural. NORM/REV si US-TTY se aplica. Confirmarea textului: ~1,3 s (Turbo), ~3,5 s (Rapid, implicit) sau ~6,5 s (Normal) - alegerea de langa decodor.",
        RttyDecoderType.ML => "ML citeste caracterul intreg (start, 5 biti, stop) la momentul cu cea mai buna potrivire, fara ceas de bit; odata prins semnalul, urmatorul caracter e citit la locul lui chiar daca e slab (fading) si se scrie cand semnalul revine. Pe zgomot nu scrie nimic (fara SQL). SNR-G, ATC, Volant si Sensibilitate nu se aplica; NB/DNR si latimea filtrului schimba doar SNR-ul si AFC-ul. Text aproape imediat (~0,2 s; in fading pana la ~1,6 s).",
        RttyDecoderType.Vot => "Vot: textul ML, corectat acolo unde Chebyshev si Matched Filter citesc amandoua alt acelasi caracter (cu stop valid) in acelasi moment. Cel mai putine erori dintre decodoarele imediate. ATC, SNR-G, Volant si Sensibilitate se aplica martorilor clasici; SQL nu (ML are filtrul lui).",
        RttyDecoderType.MatchedFilter => "Matched Filter integreaza un bit si normalizeaza automat cele doua tonuri. ATC si latimea filtrului Chebyshev nu se aplica. NB/DNR filtreaza intrarea, SNR-G si Sensibilitate influenteaza decizia, Volant sincronizeaza caracterele. SQL filtreaza numai textul afisat. La flutter rapid incercati Chebyshev sau DeepRTTY.",
        _ => "Chebyshev: NB/DNR filtreaza audio-ul decodorului; ATC compenseaza fading-ul selectiv. SNR-G si Sensibilitate influenteaza decizia, Volant sincronizeaza caracterele. SQL filtreaza numai textul afisat, fara sa schimbe bitii decodati. Profilurile pastreaza acordul, NORM/REV, AFC/PLL si alfabetul."
    };
}
