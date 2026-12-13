using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HamCallsign;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Banda skimmer-ului: waterfall pe toata banda IQ, statiile gasite (indicativ sau kHz) deasupra, frecventa
/// decodorului principal ca linie, scara in kHz dedesubt. Rotita mouse-ului mareste in jurul cursorului.
/// </summary>
public sealed class SkimmerBandControl : FrameworkElement
{
    private const double LabelLane = 17, Lanes = 3, ScaleHeight = 18, PointerLane = 20;
    private const double DynamicDb = 36;

    private WriteableBitmap? _bitmap;
    private int[] _pixels = Array.Empty<int>();
    private int _w, _h;
    private long _center;
    private int _rate;
    private double _spanHz;          // 0 = toata banda
    private double _viewOffsetHz;    // mijlocul vederii fata de centrul IQ
    private IReadOnlyList<SkimmerRow> _rows = Array.Empty<SkimmerRow>();
    private double? _decoderMarkRfHz;
    private static readonly int[] Palette = BuildPalette();

    public SkimmerBandControl()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        SizeChanged += (_, _) => ResetBitmap();
    }

    /// <summary>Click pe banda: frecventa RF de sub cursor si numarul de click-uri (2 = dublu click).</summary>
    public event Action<double, int>? FrequencyClicked;

    public void SetRows(IReadOnlyList<SkimmerRow> rows) { _rows = rows; InvalidateVisual(); }

    private IReadOnlyList<RttyDecoder.Core.Skimmer.RttySegment>? _segments;

    /// <summary>Segmentele RTTY in care se cauta (null = toata banda): marcate pe scara, restul umbrit.</summary>
    public void SetSegments(IReadOnlyList<RttyDecoder.Core.Skimmer.RttySegment>? segments)
    {
        _segments = segments;
        InvalidateVisual();
    }

    public void SetDecoderMark(double? rfHz)
    {
        if (_decoderMarkRfHz == rfHz) return;
        _decoderMarkRfHz = rfHz;
        InvalidateVisual();
    }

    private double WaterfallTop => LabelLane * Lanes;

    private Rect WaterfallRect => new(0, WaterfallTop, ActualWidth, Math.Max(0, ActualHeight - WaterfallTop - ScaleHeight - PointerLane));

    /// <summary>Latimea vazuta (Hz).</summary>
    public double SpanHz => _spanHz > 0 && _rate > 0 ? Math.Min(_spanHz, _rate) : _rate;

    private double LowHz => _center + _viewOffsetHz - SpanHz / 2;

    public double XToHz(double x) => ActualWidth <= 0 ? 0 : LowHz + x / ActualWidth * SpanHz;

    public double HzToX(double hz) => SpanHz <= 0 ? 0 : (hz - LowHz) / SpanHz * ActualWidth;

    private void ResetBitmap()
    {
        _w = Math.Max(1, (int)ActualWidth);
        _h = Math.Max(1, (int)WaterfallRect.Height);
        _pixels = new int[_w * _h];
        Array.Fill(_pixels, Palette[0]);
        _bitmap = new WriteableBitmap(_w, _h, 96, 96, PixelFormats.Bgr32, null);
        _bitmap.WritePixels(new Int32Rect(0, 0, _w, _h), _pixels, _w * 4, 0);
        InvalidateVisual();
    }

    /// <summary>Un rand nou de spectru (dB, de la centru - Fs/2 la centru + Fs/2).</summary>
    public void AddSpectrum(float[] db, long centerHz, int rate)
    {
        if (db.Length == 0 || rate <= 0) return;
        if (centerHz != _center || rate != _rate)
        {
            _center = centerHz;
            _rate = rate;
            ClampView();
            ResetBitmap();
        }
        if (_bitmap == null || _w < 2 || _h < 2) return;
        var column = new float[_w];
        double binHz = (double)rate / db.Length, first = centerHz - rate / 2.0;
        for (int x = 0; x < _w; x++)
        {
            int b0 = (int)Math.Floor((XToHz(x * ActualWidth / _w) - first) / binHz);
            int b1 = (int)Math.Floor((XToHz((x + 1) * ActualWidth / _w) - first) / binHz);
            b0 = Math.Clamp(b0, 0, db.Length - 1);
            b1 = Math.Clamp(Math.Max(b1, b0 + 1), b0 + 1, db.Length);
            float v = float.MinValue;
            for (int b = b0; b < b1; b++) if (db[b] > v) v = db[b];
            column[x] = v;
        }
        // podeaua: percentila 25 a randului (zgomotul benzii), deci culorile nu depind de castig
        var sorted = (float[])column.Clone();
        Array.Sort(sorted);
        float floor = sorted[sorted.Length / 4];
        Array.Copy(_pixels, 0, _pixels, _w, _w * (_h - 1));
        for (int x = 0; x < _w; x++)
        {
            double t = (column[x] - floor + 3) / DynamicDb;
            _pixels[x] = Palette[(int)Math.Clamp(t * (Palette.Length - 1), 0, Palette.Length - 1)];
        }
        _bitmap.WritePixels(new Int32Rect(0, 0, _w, _h), _pixels, _w * 4, 0);
        InvalidateVisual();
    }

    private void ClampView()
    {
        if (_rate <= 0) return;
        if (_spanHz >= _rate) _spanHz = 0;
        double half = (_rate - SpanHz) / 2;
        _viewOffsetHz = Math.Clamp(_viewOffsetHz, -half, half);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_rate <= 0 || ActualWidth <= 0) return;
        double x = e.GetPosition(this).X, hz = XToHz(x);
        double span = SpanHz * (e.Delta > 0 ? 1 / 1.5 : 1.5);
        span = Math.Clamp(span, 6000, _rate);
        _spanHz = span >= _rate ? 0 : span;
        // frecventa de sub cursor ramane sub cursor
        _viewOffsetHz = hz - _center - (x / ActualWidth - 0.5) * SpanHz;
        ClampView();
        ResetBitmap();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_rate <= 0) return;
        FrequencyClicked?.Invoke(XToHz(e.GetPosition(this).X), e.ClickCount);
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(BackBrush, null, new Rect(0, 0, w, h));
        var wf = WaterfallRect;
        if (_bitmap != null) dc.DrawImage(_bitmap, wf);
        if (_rate <= 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // segmentele RTTY: in afara lor nu se cauta (umbrit), pe scara o bara verde
        if (_segments != null)
        {
            dc.DrawRectangle(OutsideShade, null, wf);
            foreach (var seg in _segments)
            {
                double x0 = Math.Max(0, HzToX(seg.LowHz - RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2));
                double x1 = Math.Min(w, HzToX(seg.HighHz - RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2));
                if (x1 <= x0) continue;
                if (_bitmap != null)
                {
                    // zona din segment fara umbra: imaginea redesenata peste umbra, doar acolo
                    dc.PushClip(new RectangleGeometry(new Rect(x0, wf.Top, x1 - x0, wf.Height)));
                    dc.DrawImage(_bitmap, wf);
                    dc.Pop();
                }
                dc.DrawRectangle(SegmentBrush, null, new Rect(x0, h - PointerLane - ScaleHeight - 3, x1 - x0, 3));
            }
        }

        // statiile: linie pe mijlocul perechii, eticheta pe primul rand liber de deasupra
        var laneEnd = new double[(int)Lanes];
        Array.Fill(laneEnd, double.MinValue);
        foreach (var r in _rows)
        {
            double x = HzToX(r.MarkHz - RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2);
            if (x < -40 || x > w + 40) continue;
            var brush = LabelBrush(r);
            dc.DrawLine(new Pen(brush, 1) { DashStyle = DashStyles.Dot }, new Point(x, WaterfallTop - 2), new Point(x, wf.Bottom));
            string label = r.Call.Length > 0 ? (r.IsCq ? "CQ " : "") + r.Call : r.FrequencyText;
            var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, 11, brush, dpi);
            if (r.ContestState == ContestCallState.Dupe) text.SetTextDecorations(TextDecorations.Strikethrough);
            double left = Math.Clamp(x - text.Width / 2, 0, Math.Max(0, w - text.Width));
            int lane = 0;
            while (lane < laneEnd.Length && left < laneEnd[lane] + 4) lane++;
            if (lane == laneEnd.Length) continue;   // prea aglomerat: eticheta doar in lista
            laneEnd[lane] = left + text.Width;
            double top = WaterfallTop - (lane + 1) * LabelLane;
            if (r.Tuning != SkimmerTuning.None)
                dc.DrawRoundedRectangle(r.Tuning == SkimmerTuning.Exact ? ExactBack : NearBack, null,
                    new Rect(left - 3, top + 1, text.Width + 6, LabelLane - 2), 3, 3);
            dc.DrawText(text, new Point(left, top + 1));
        }

        // decodorul principal: perechea lui
        if (_decoderMarkRfHz is { } mark)
        {
            double xm = HzToX(mark), xs = HzToX(mark - RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz);
            if (xm >= 0 && xs <= w)
            {
                dc.DrawRectangle(DecoderBand, null, new Rect(Math.Min(xs, xm), wf.Top, Math.Max(2, Math.Abs(xm - xs)), wf.Height));
                dc.DrawLine(DecoderPen, new Point(xm, wf.Top), new Point(xm, wf.Bottom));
            }
        }

        // scara
        double scaleTop = h - PointerLane - ScaleHeight;
        dc.DrawLine(ScalePen, new Point(0, scaleTop), new Point(w, scaleTop));
        double step = NiceStep(SpanHz / Math.Max(1, w / 90));
        double first = Math.Ceiling(LowHz / step) * step;
        for (double f = first; f <= LowHz + SpanHz; f += step)
        {
            double x = HzToX(f);
            dc.DrawLine(ScalePen, new Point(x, scaleTop), new Point(x, scaleTop + 4));
            string s = (f / 1000).ToString(step >= 1000 ? "0" : "0.0", CultureInfo.InvariantCulture);
            var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, ScaleFace, 10, MutedBrush, dpi);
            dc.DrawText(t, new Point(Math.Clamp(x - t.Width / 2, 0, Math.Max(0, w - t.Width)), scaleTop + 3));
        }

        // sub scara, deasupra listei: triunghiul verde pe statia de sub mouse din lista
        double laneTop = h - PointerLane;
        dc.DrawRectangle(LaneBrush, null, new Rect(0, laneTop, w, PointerLane));
        if (_pointerMarkHz is { } pm)
        {
            double x = HzToX(pm - RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2);
            if (x >= 0 && x <= w)
            {
                var tri = new StreamGeometry();
                using (var g = tri.Open())
                {
                    g.BeginFigure(new Point(x, laneTop + 2), true, true);
                    g.LineTo(new Point(x + 8, laneTop + PointerLane - 2), true, false);
                    g.LineTo(new Point(x - 8, laneTop + PointerLane - 2), true, false);
                }
                tri.Freeze();
                dc.DrawGeometry(KnownBrush, null, tri);
                dc.DrawLine(PointerPen, new Point(x, wf.Top), new Point(x, wf.Bottom));
            }
        }
    }

    private long? _pointerMarkHz;

    /// <summary>Statia de sub mouse in lista (Mark-ul ei): triunghiul verde sub banda; null = niciuna.</summary>
    public void SetPointer(long? markHz)
    {
        if (_pointerMarkHz == markHz) return;
        _pointerMarkHz = markHz;
        InvalidateVisual();
    }

    public static double NiceStep(double raw)
    {
        if (!(raw > 0)) return 1000;
        double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (double m in new[] { 1.0, 2, 5, 10 }) if (m * p >= raw) return m * p;
        return 10 * p;
    }

    private static Brush LabelBrush(SkimmerRow r) => r.ContestState switch
    {
        ContestCallState.NewMultiplier => NewMultBrush,
        ContestCallState.Dupe => DupeBrush,
        _ => r.Call.Length == 0 ? MutedBrush : r.IsConfirmed ? KnownBrush : FormatBrush,
    };

    private static int[] BuildPalette()
    {
        // negru-albastru -> cyan -> galben -> rosu (ca waterfall-ul decodorului)
        (double t, byte r, byte g, byte b)[] stops = [(0, 4, 8, 24), (0.35, 0, 60, 140), (0.6, 0, 200, 230), (0.8, 250, 230, 60), (1, 255, 60, 30)];
        var p = new int[256];
        for (int i = 0; i < p.Length; i++)
        {
            double t = i / 255.0;
            int k = 0;
            while (k < stops.Length - 2 && t > stops[k + 1].t) k++;
            var (t0, r0, g0, b0) = stops[k];
            var (t1, r1, g1, b1) = stops[k + 1];
            double u = Math.Clamp((t - t0) / (t1 - t0), 0, 1);
            int r = (int)(r0 + (r1 - r0) * u), g = (int)(g0 + (g1 - g0) * u), b = (int)(b0 + (b1 - b0) * u);
            p[i] = (r << 16) | (g << 8) | b;
        }
        return p;
    }

    private static Brush Frozen(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly Brush BackBrush = Frozen(0x12, 0x12, 0x12);
    private static readonly Brush MutedBrush = Frozen(0x9A, 0x9A, 0x9A);
    private static readonly Brush KnownBrush = Frozen(0x69, 0xF0, 0xAE);
    private static readonly Brush FormatBrush = Frozen(0xFF, 0xD7, 0x00);
    private static readonly Brush NewMultBrush = Frozen(0xFF, 0x80, 0xC0);
    private static readonly Brush DupeBrush = Frozen(0x7A, 0x7A, 0x7A);
    private static readonly Brush ExactBack = Frozen(0x12, 0x38, 0x26);
    private static readonly Brush NearBack = Frozen(0x33, 0x2B, 0x00);
    private static readonly Brush LaneBrush = Frozen(0x1B, 0x1B, 0x1B);
    private static readonly Pen PointerPen = FrozenPen(Frozen(0x69, 0xF0, 0xAE, 0x90), 1);
    private static readonly Brush OutsideShade = Frozen(0x00, 0x00, 0x00, 0x90);
    private static readonly Brush SegmentBrush = Frozen(0x69, 0xF0, 0xAE);
    private static readonly Brush DecoderBand = Frozen(0x00, 0xE5, 0xFF, 0x30);
    private static readonly Pen DecoderPen = FrozenPen(Frozen(0x00, 0xE5, 0xFF), 1.5);
    private static readonly Pen ScalePen = FrozenPen(Frozen(0x52, 0x61, 0x6E), 1);
    private static readonly Typeface LabelFace = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface ScaleFace = new("Segoe UI");

    private static Pen FrozenPen(Brush b, double width)
    {
        var p = new Pen(b, width);
        p.Freeze();
        return p;
    }
}
