namespace RttyDecoder.Core.Skimmer;

/// <summary>Ce s-a intamplat cu o statie (pentru jurnal).</summary>
public enum SkimmerEventKind
{
    /// <summary>Pereche Mark/Space gasita de 3 ori la rand: statie noua, inca neconfirmata.</summary>
    Found,
    /// <summary>Verificarea pe canal a confirmat RTTY: apare in lista.</summary>
    Verified,
    /// <summary>Verificarea a gasit altceva (FT8, CW, purtatoare): scoasa, frecventa ignorata o vreme.</summary>
    Rejected,
    /// <summary>Tacuta: trece in pauza (decodorul eliberat, textul ramane).</summary>
    Idle,
    /// <summary>A revenit din pauza.</summary>
    Back,
    /// <summary>Scoasa din lista.</summary>
    Removed,
    /// <summary>Procesorul nu tine pasul: mai putine decodoare (sau, dupa o vreme, din nou mai multe).</summary>
    DecoderLimit,
}

/// <summary>
/// Un eveniment al skimmer-ului, cu starea statiei din acel moment (copiata: statia se schimba mai departe).
/// </summary>
/// <param name="Seconds">Timpul IQ de la pornire (secunde): la un WAV, pozitia in fisier.</param>
/// <param name="Reason">De ce (in romana, pentru om).</param>
/// <param name="Text">Ultimul text decodat (la pauza si la scoatere), altfel null.</param>
public sealed record SkimmerEvent(
    SkimmerEventKind Kind, double Seconds, int Id, long MarkHz, double SnrDb, bool Verified, int Chars,
    string? Call, string Reason, string? Text);
