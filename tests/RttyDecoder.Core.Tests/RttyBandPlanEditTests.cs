using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Core.Tests;

public class RttyBandPlanEditTests
{
    private static readonly IReadOnlyList<RttySegment> Plan = RttyBandPlan.Segments;
    private static int Index(long low) => Plan.ToList().FindIndex(s => s.LowHz == low);

    [Fact]
    public void MargineaTrasaSeRotunjesteSiNuTreceDeVecini()
    {
        int eu = Index(7_040_000);
        // marginea de jos a segmentului de 20 m trasa la 14.0712 kHz: rotunjita la 100 Hz
        var s20 = RttyBandPlan.Resize(Plan, Index(14_080_000), lowEdge: true, 14_071_230);
        Assert.Equal((14_071_200, 14_099_000), (s20.LowHz, s20.HighHz));
        // 40 m Europa: marginea de sus nu intra in segmentul SUA (7.080), ramane la 100 Hz de el
        var up = RttyBandPlan.Resize(Plan, eu, lowEdge: false, 7_095_000);
        Assert.Equal(7_079_900, up.HighHz);
        // nu se poate strange sub 500 Hz
        var narrow = RttyBandPlan.Resize(Plan, eu, lowEdge: true, 7_070_000);
        Assert.Equal(7_060_000 - RttyBandPlan.MinWidthHz, narrow.LowHz);
    }

    [Fact]
    public void SegmentulMutatIsiPastreazaLatimea()
    {
        int eu = Index(7_040_000);
        var moved = RttyBandPlan.Move(Plan, eu, -5_000);
        Assert.Equal((7_035_000, 7_055_000), (moved.LowHz, moved.HighHz));
        var stopped = RttyBandPlan.Move(Plan, eu, +50_000);       // se opreste la segmentul SUA
        Assert.Equal((7_059_900, 7_079_900), (stopped.LowHz, stopped.HighHz));
        Assert.True(RttyBandPlan.Contains([moved], 7_036_000));
        Assert.False(RttyBandPlan.Contains([moved], 7_058_000));
    }
}
