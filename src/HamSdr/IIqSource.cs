// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.

namespace HamSdr;

/// <summary>
/// O sursa de IQ complex (de exemplu un RSP pe tap-ul RF al statiei, sau un fisier WAV IQ). Esantioanele vin
/// pe firul sursei, intercalate I, Q, I, Q... in [-1, 1).
/// </summary>
public interface IIqSource : IDisposable
{
    /// <summary>Numele afisat ("SDRplay RSP1A 1234567890", "fisier.wav").</summary>
    string Name { get; }

    /// <summary>Rata IQ (perechi pe secunda).</summary>
    int SampleRate { get; }

    /// <summary>Frecventa RF din centrul benzii IQ (Hz).</summary>
    long CenterHz { get; }

    /// <summary>IQ nou: tamponul (I, Q intercalate, valid doar in timpul apelului), numarul de perechi si rata.</summary>
    event Action<float[], int, int>? Iq;

    /// <summary>Mesaje pentru operator / jurnal (erori, sovraccarico).</summary>
    event Action<string>? Log;

    void Start();
    void Stop();
}

/// <summary>Sursa al carei centru se poate muta (receptorul urmareste statia).</summary>
public interface ITunableIqSource : IIqSource
{
    /// <summary>Muta centrul benzii (si in timpul receptiei).</summary>
    void Tune(long hz);
}

/// <summary>Unde sta centrul SDR-ului fata de VFO-ul statiei.</summary>
public static class SdrFollow
{
    /// <summary>Distanta minima intre VFO si centrul SDR-ului: acolo e restul de curent continuu al receptorului (zero-IF).</summary>
    public const int DcGuardHz = 3000;

    /// <summary>
    /// Centrul pentru un SDR acordat de program (scris de YO9VA in CWKey-YO9VA): ramane pe loc cat timp VFO-ul sta in
    /// 80 % din mijlocul benzii (skimmer-ul nu pierde lista la fiecare rotire a butonului); cand iese, VFO-ul ajunge
    /// la un sfert de banda sub centru, departe de linia de continuu, rotunjit la kHz. Se reacordeaza si cand VFO-ul
    /// ajunge la mai putin de <see cref="DcGuardHz"/> de centru: acolo restul de continuu se vede ca un varf chiar
    /// langa frecventa ascultata (mai ales cu LNA mare).
    /// </summary>
    public static long FollowCenter(long current, long vfo, int rate)
    {
        if (vfo <= 0) return current;
        long off = Math.Abs(vfo - current);
        if (current > 0 && off <= rate * 0.4 && off >= DcGuardHz) return current;
        return (long)Math.Round((vfo + rate / 4.0) / 1000.0) * 1000;
    }
}
