namespace RttyDecoder.Core.Skimmer;

/// <summary>Un segment RTTY: frecventa Mark-ului (Hz) intre <see cref="LowHz"/> si <see cref="HighHz"/>.</summary>
public sealed record RttySegment(string Band, long LowHz, long HighHz, string Note)
{
    public bool Contains(long hz) => hz >= LowHz && hz <= HighHz;
}

/// <summary>
/// Unde se lucreaza RTTY (dupa tabelul YO9VA, inclusiv extinderile din concursuri, fara balizele de la .100/.150/.200):
/// skimmer-ul cauta statii doar aici, deci FT8, CW, balizele si restul benzii nu ajung nici macar la verificare.
/// </summary>
public static class RttyBandPlan
{
    public static IReadOnlyList<RttySegment> Segments { get; } =
    [
        new("160m", 1_838_000, 1_843_000, "activitate rara; fereastra DX CW 1.830-1.840 evitata"),
        new("80m", 3_570_000, 3_600_000, "3.580-3.600, in concursuri de la 3.570"),
        new("40m", 7_040_000, 7_060_000, "Europa"),
        new("40m", 7_080_000, 7_100_000, "SUA"),
        new("30m", 10_140_000, 10_150_000, "WARC, fara concursuri"),
        new("20m", 14_080_000, 14_099_000, "balizele de la 14.100 evitate"),
        new("17m", 18_100_000, 18_109_000, "WARC; balizele de la 18.110 evitate"),
        new("15m", 21_080_000, 21_149_000, "21.080-21.100, in concursuri pana la 21.150 (balize)"),
        new("12m", 24_920_000, 24_929_000, "WARC; balizele de la 24.930 evitate"),
        new("10m", 28_080_000, 28_199_000, "28.080-28.100, in concursuri pana la 28.200 (balize)"),
    ];

    /// <summary>Mark-ul e intr-un segment RTTY.</summary>
    public static bool Contains(long markHz)
    {
        foreach (var s in Segments) if (s.Contains(markHz)) return true;
        return false;
    }

    /// <summary>Segmentele care se vad (macar in parte) intre <paramref name="lowHz"/> si <paramref name="highHz"/>.</summary>
    public static IEnumerable<RttySegment> Within(double lowHz, double highHz) =>
        Segments.Where(s => s.HighHz >= lowHz && s.LowHz <= highHz);
}
