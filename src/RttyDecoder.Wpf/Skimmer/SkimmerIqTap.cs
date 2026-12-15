namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// IQ-ul receptorului skimmer-ului, pentru cine il mai vrea (iesirea audio catre decodor): skimmer-ul il publica
/// pe firul receptorului doar cand cineva asculta.
/// </summary>
public static class SkimmerIqTap
{
    /// <summary>IQ intercalat, perechi, rata, frecventa centrala, spectru inversat (pe firul receptorului).</summary>
    public static event Action<float[], int, int, long, bool>? Iq;

    internal static bool HasListeners => Iq != null;

    internal static void Publish(float[] iq, int pairs, int rate, long centerHz, bool mirror)
    {
        try { Iq?.Invoke(iq, pairs, rate, centerHz, mirror); }
        catch (Exception) { }
    }
}
