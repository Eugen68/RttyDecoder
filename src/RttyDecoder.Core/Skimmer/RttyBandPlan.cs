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
    /// <summary>Segmentele implicite (butonul "Implicit" din skimmer revine la ele).</summary>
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

    /// <summary>Mark-ul e intr-un segment RTTY implicit.</summary>
    public static bool Contains(long markHz) => Contains(Segments, markHz);

    /// <summary>Mark-ul e intr-unul din segmentele <paramref name="plan"/>.</summary>
    public static bool Contains(IReadOnlyList<RttySegment> plan, long markHz)
    {
        foreach (var s in plan) if (s.Contains(markHz)) return true;
        return false;
    }

    /// <summary>Segmentele implicite care se vad (macar in parte) intre <paramref name="lowHz"/> si <paramref name="highHz"/>.</summary>
    public static IEnumerable<RttySegment> Within(double lowHz, double highHz) => Within(Segments, lowHz, highHz);

    /// <summary>Segmentele din <paramref name="plan"/> care se vad (macar in parte) intre <paramref name="lowHz"/> si <paramref name="highHz"/>.</summary>
    public static IEnumerable<RttySegment> Within(IReadOnlyList<RttySegment> plan, double lowHz, double highHz) =>
        plan.Where(s => s.HighHz >= lowHz && s.LowHz <= highHz);

    /// <summary>Cel mai ingust segment care se poate trage cu mouse-ul (Hz).</summary>
    public const long MinWidthHz = 500;

    /// <summary>Marginea de jos (<paramref name="lowEdge"/>) sau de sus a segmentului <paramref name="index"/> trasa la <paramref name="hz"/>.</summary>
    public static RttySegment Resize(IReadOnlyList<RttySegment> plan, int index, bool lowEdge, long hz)
    {
        var seg = plan[index];
        var (floor, ceiling) = Room(plan, index);
        hz = Round100(hz);
        return lowEdge
            ? seg with { LowHz = Math.Clamp(hz, floor, seg.HighHz - MinWidthHz) }
            : seg with { HighHz = Math.Clamp(hz, seg.LowHz + MinWidthHz, ceiling) };
    }

    /// <summary>Segmentul <paramref name="index"/> mutat intreg cu <paramref name="deltaHz"/> (latimea ramane), pana la vecini.</summary>
    public static RttySegment Move(IReadOnlyList<RttySegment> plan, int index, long deltaHz)
    {
        var seg = plan[index];
        var (floor, ceiling) = Room(plan, index);
        long width = seg.HighHz - seg.LowHz;
        long lo = Math.Clamp(Round100(seg.LowHz + deltaHz), floor, Math.Max(floor, ceiling - width));
        return seg with { LowHz = lo, HighHz = lo + width };
    }

    private static long Round100(long hz) => (long)Math.Round(hz / 100.0) * 100;

    /// <summary>Intre ce frecvente poate sta segmentul <paramref name="index"/>: nu trece peste vecini (100 Hz intre ei).</summary>
    private static (long Floor, long Ceiling) Room(IReadOnlyList<RttySegment> plan, int index)
    {
        var seg = plan[index];
        long floor = 0, ceiling = long.MaxValue;
        for (int i = 0; i < plan.Count; i++)
        {
            if (i == index) continue;
            if (plan[i].HighHz <= seg.LowHz) floor = Math.Max(floor, plan[i].HighHz + 100);
            else if (plan[i].LowHz >= seg.HighHz) ceiling = Math.Min(ceiling, plan[i].LowHz - 100);
        }
        return (floor, ceiling);
    }
}
