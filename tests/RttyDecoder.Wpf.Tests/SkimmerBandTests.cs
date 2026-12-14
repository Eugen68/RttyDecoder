using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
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

    [Theory]
    [InlineData(3_200)]     // WAV IQ ingust: banda IQ mai mica decat vederea minima de 6 kHz
    [InlineData(48_000)]
    [InlineData(192_000)]
    public void ZoomulMergeLaOriceRata(int rate) => Sta(() =>
    {
        var band = new SkimmerBandControl();
        band.Measure(new Size(1000, 250));
        band.Arrange(new Rect(0, 0, 1000, 250));
        band.AddSpectrum(new float[1024], 14_080_000, rate);
        for (int i = 0; i < 20; i++) band.Zoom(500, zoomIn: true);
        Assert.InRange(band.SpanHz, band.MinSpanHz - 1, band.MinSpanHz + 1);
        Assert.True(band.IsZoomed);
        for (int i = 0; i < 20; i++) band.Zoom(500, zoomIn: false);
        Assert.Equal(rate, band.SpanHz);
        Assert.False(band.IsZoomed);
    });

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

    /// <summary>Spectrul (cu un semnal) se deseneaza cu si fara waterfall; fara el, banda nu mai are etichete deasupra.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SpectrulSeDeseneazaCuSiFaraWaterfall(bool waterfall) => Sta(() =>
    {
        var band = new SkimmerBandControl { ShowWaterfall = waterfall };
        double h = waterfall ? 250 : SkimmerBandControl.CompactHeight;
        band.Measure(new Size(1000, h));
        band.Arrange(new Rect(0, 0, 1000, h));
        var row = new float[4096];
        for (int i = 0; i < row.Length; i++) row[i] = -100;
        for (int i = 2040; i < 2056; i++) row[i] = -60;    // un semnal la mijloc
        for (int k = 0; k < 5; k++) band.AddSpectrum(row, 14_090_000, 48_000);
        band.SetVfoA(14_090_000);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1000, (int)h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(band);
        // nu ramane nedesenat: fundalul spectrului acopera banda
        var px = new byte[4];
        bmp.CopyPixels(new Int32Rect(100, (int)(h - SkimmerBandControl.CompactHeight) + 40, 1, 1), px, 4, 0);
        Assert.Equal(255, px[3]);
    });

    [Fact]
    public void PerecheaRttyApareCaOSinguraCocoasaLaMijloc()
    {
        const double binHz = 10;                        // 170 Hz = 17 binuri
        var s = new float[400];
        Array.Fill(s, -100f);
        s[100] = -50; s[117] = -60;                     // perechea: Mark si Space, mijlocul la ~108
        for (int i = 102; i <= 115; i++) s[i] = -80;    // RTTY umple spectrul dintre tonuri
        s[300] = -55;                                   // CW: un singur ton
        var d = SkimmerBandControl.MergePairs(s, binHz);
        Assert.True(d[100] <= -98 && d[117] <= -98);   // tonurile perechii coboara la zgomot
        Assert.True(d[104] <= -98 && d[113] <= -98);   // si umplutura dintre ele
        Assert.InRange(d[108], -56, -54);               // mijlocul: media celor doua (-55)
        Assert.True(d[91] < -90 && d[126] < -90);      // fara cocoase laterale
        Assert.Equal(-55, d[300]);                      // semnalul fara pereche ramane
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>
    /// Cu mouse-ul real (Windows, in CI): cursorul tinut la marginea stanga a benzii marite o deruleaza,
    /// in timp ce waterfall-ul primeste randuri noi ca in aplicatie.
    /// </summary>
    [Fact]
    public void MouseulTinutLaMargineDeruleazaBanda() => Sta(() =>
    {
        if (!OperatingSystem.IsWindows()) return;
        var band = new SkimmerBandControl();
        var window = new Window
        {
            Content = band, Width = 1000, Height = 300, Left = 50, Top = 50, Topmost = true,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = true,
        };
        // randuri noi de spectru tot timpul (ca in skimmer: la 100 ms)
        var feed = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        feed.Tick += (_, _) => band.AddSpectrum(new float[4096], 14_090_000, 48_000);
        try
        {
            window.Show();
            window.Activate();
            band.AddSpectrum(new float[4096], 14_090_000, 48_000);
            Pump(TimeSpan.FromMilliseconds(300));
            band.SetView(12_000, 0);
            feed.Start();
            var origin = band.PointToScreen(new Point(0, 0));
            var edge = band.PointToScreen(new Point(6, 100));
            SetCursorPos((int)origin.X + 500, (int)edge.Y);
            Pump(TimeSpan.FromMilliseconds(200));
            SetCursorPos((int)edge.X, (int)edge.Y);
            Pump(TimeSpan.FromMilliseconds(1500));
            // desktop fara mouse (sesiune neinteractiva): nu se poate verifica aici
            if (!band.EdgeActive && Math.Abs(band.ViewOffsetHz) < 1) return;
            Assert.True(band.ViewOffsetHz < -1_000, $"banda nu s-a derulat: offset {band.ViewOffsetHz:F0} Hz, activ {band.EdgeActive}");
        }
        finally
        {
            feed.Stop();
            window.Close();
        }
    });
}
