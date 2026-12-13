using System.Windows;
using RttyDecoder.Wpf.Skimmer;

namespace RttyDecoder.Wpf.Tests;

/// <summary>Banda skimmer-ului marita: derularea la margini si la o statie din afara vederii.</summary>
public class SkimmerBandTests
{
    private static void Sta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Exception("STA", error);
    }

    private static SkimmerBandControl Band()
    {
        var band = new SkimmerBandControl();
        band.Measure(new Size(1000, 250));
        band.Arrange(new Rect(0, 0, 1000, 250));
        band.AddSpectrum(new float[4096], 14_090_000, 48_000);
        return band;
    }

    [Fact]
    public void FaraZoomNuSeDeruleaza() => Sta(() =>
    {
        var band = Band();
        Assert.False(band.IsZoomed);
        Assert.Equal(0, band.EdgeDirection(3));
        Assert.Equal(0, band.EdgeDirection(997));
    });

    [Fact]
    public void LaMarginiSeDeruleazaSprePartea_Aceea() => Sta(() =>
    {
        var band = Band();
        band.SetView(12_000, 0);
        Assert.True(band.IsZoomed);
        Assert.Equal(-1, band.EdgeDirection(5));
        Assert.Equal(1, band.EdgeDirection(995));
        Assert.Equal(0, band.EdgeDirection(500));
        band.Scroll(100);
        Assert.Equal(1_200, band.ViewOffsetHz, 1);   // 100 px din 1000 = 10 % din 12 kHz
        // la capatul benzii IQ nu mai e loc in acea parte
        band.SetView(12_000, 18_000);
        Assert.Equal(0, band.EdgeDirection(995));
        Assert.Equal(-1, band.EdgeDirection(5));
    });

    [Fact]
    public void ClickPeOStatieDinAfaraVederiiDeruleazaLaEa() => Sta(() =>
    {
        var band = Band();
        band.SetView(6_000, 0);                       // 14.087 - 14.093
        long mark = 14_097_085;                       // perechea pe 14.097
        Assert.False(band.ShowsMark(mark));
        band.ScrollTo(mark);
        Assert.True(band.ShowsMark(mark));
        Assert.InRange(band.HzToX(mark - 85), 400, 600);   // ajunge la mijloc
    });
}
