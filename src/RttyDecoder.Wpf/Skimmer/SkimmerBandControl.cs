using System.Globalization;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HamCallsign;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Banda skimmer-ului: sus waterfall-ul (optional) cu statiile gasite (indicativ sau kHz) deasupra, dedesubt
/// spectrul mediat ca linie cu statiile marcate la baza, sagetile 5NN si VFO-A, scara in kHz si randul
/// triunghiului de sub mouse. Rotita mouse-ului mareste in jurul cursorului.
/// </summary>
public sealed class SkimmerBandControl : FrameworkElement
{
    private const double LabelLane = 17, Lanes = 3, ScaleHeight = 18, PointerLane = 20;
    private const double DynamicDb = 36;

    private WriteableBitmap? _bitmap;
    private float[] _spec = Array.Empty<float>();
    private long _specCenter;
    private int _specRate;
    private const float SpectrumSmoothing = 0.35f;
    private const double SpectrumDb = 45;
    private int[] _pixels = Array.Empty<int>();
    private int _w, _h;
    private long _center;
    private int _rate;
    private double _spanHz;          // 0 = toata banda
    private double _viewOffsetHz;    // mijlocul vederii fata de centrul IQ
    private IReadOnlyList<SkimmerRow> _rows = Array.Empty<SkimmerRow>();
    private static readonly int[] Palette = BuildPalette();

    public SkimmerBandControl()
    {
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        SizeChanged += (_, _) => ResetBitmap();
        // prioritate Input: pe prioritatea implicita (Background) ticurile pot fi amanate cat timp
        // fereastra are mereu ceva de desenat (waterfall-ul, lista) si banda nu se mai deruleaza
        _scrollTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _scrollTimer.Tick += (_, _) => EdgeScroll();
    }

    // ------------------------------------------------------------------
    // Derulare cu zoom: la marginile benzii (cursorul devine triunghi spre exterior) si la o statie din afara vederii
    // ------------------------------------------------------------------

    /// <summary>Latimea zonei de la margine (px) in care banda marita se deruleaza singura.</summary>
    public const double EdgeZone = 28;

    private readonly System.Windows.Threading.DispatcherTimer _scrollTimer;
    private int _edgeDir;            // -1 = spre stanga (frecvente mai mici), +1 = spre dreapta, 0 = nu
    private Point _mouse;

    /// <summary>Banda e marita (nu se vede toata banda IQ).</summary>
    public bool IsZoomed => _rate > 0 && SpanHz < _rate;

    /// <summary>Directia de derulare pentru cursorul la <paramref name="x"/>: doar cu zoom si daca mai e loc in acea parte.</summary>
    public int EdgeDirection(double x)
    {
        if (!IsZoomed || ActualWidth < 4 * EdgeZone) return 0;
        double half = (_rate - SpanHz) / 2;
        if (x <= EdgeZone && _viewOffsetHz > -half + 1) return -1;
        if (x >= ActualWidth - EdgeZone && _viewOffsetHz < half - 1) return 1;
        return 0;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mouse = e.GetPosition(this);
        SetEdge(EdgeDirection(_mouse.X));
        ShowTip(_edgeDir == 0 ? RowAt(_mouse) : null);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetEdge(0);
        ShowTip(null);
    }

    // ------------------------------------------------------------------
    // Tooltip-ul statiei: mouse-ul pe linia ei (spectru sau waterfall)
    // ------------------------------------------------------------------

    /// <summary>Cat de aproape (px) de linia unei statii trebuie sa fie mouse-ul ca sa-i apara tooltip-ul.</summary>
    public const double TipDistance = 6;

    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
    private SkimmerRow? _tipRow;

    /// <summary>Statia a carei linie e sub punctul <paramref name="p"/> (deasupra scarii), sau null.</summary>
    internal SkimmerRow? RowAt(Point p)
    {
        if (_rate <= 0 || p.Y < 0 || p.Y > SpectrumRect.Bottom) return null;
        SkimmerRow? best = null;
        double bestD = TipDistance;
        foreach (var r in _rows)
        {
            double d = Math.Abs(HzToX(r.MarkHz - RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2) - p.X);
            if (d <= bestD) { bestD = d; best = r; }
        }
        return best;
    }

    private void ShowTip(SkimmerRow? row)
    {
        if (ReferenceEquals(row, _tipRow)) return;
        _tipRow = row;
        _tip.IsOpen = false;
        if (row == null) return;
        _tip.PlacementTarget = this;
        _tip.Content = row.ToolTip;
        _tip.IsOpen = true;
    }

    private void SetEdge(int dir)
    {
        if (dir == _edgeDir) { if (dir != 0) InvalidateVisual(); return; }
        _edgeDir = dir;
        // cursorul ascuns: in locul lui se deseneaza triunghiul (OnRender)
        Cursor = dir != 0 ? Cursors.None : Cursors.Hand;
        // tooltip-ul aparut peste banda nu trebuie sa intrerupa derularea
        ToolTipService.SetIsEnabled(this, dir == 0);
        if (dir != 0) _scrollTimer.Start(); else _scrollTimer.Stop();
        InvalidateVisual();
    }

    /// <summary>Derularea la margine e activa (cursorul e triunghi).</summary>
    internal bool EdgeActive => _edgeDir != 0;

    private void EdgeScroll()
    {
        // pozitia reala a mouse-ului la fiecare tic (mouse-ul tinut nemiscat la margine nu mai trimite MouseMove)
        var p = Mouse.GetPosition(this);
        bool inside = p.X >= -1 && p.Y >= 0 && p.X <= ActualWidth + 1 && p.Y <= ActualHeight;
        if (inside) _mouse = p;
        int dir = inside ? EdgeDirection(_mouse.X) : 0;
        if (dir == 0) { SetEdge(0); return; }
        // mai repede cu cat cursorul e mai aproape de margine: 2..10 px la fiecare 40 ms
        double depth = dir < 0 ? EdgeZone - _mouse.X : _mouse.X - (ActualWidth - EdgeZone);
        int px = (int)Math.Round(2 + 8 * Math.Clamp(depth / EdgeZone, 0, 1));
        ScrollPixels(dir * px);
    }

    /// <summary>Muta vederea cu <paramref name="dx"/> pixeli (pozitiv = spre frecvente mai mari), cu tot cu istoria waterfall-ului.</summary>
    private void ScrollPixels(int dx)
    {
        if (dx == 0 || ActualWidth <= 0) return;
        double before = _viewOffsetHz;
        _viewOffsetHz += dx * SpanHz / ActualWidth;
        ClampView();
        int moved = (int)Math.Round((_viewOffsetHz - before) / SpanHz * _w);
        if (moved == 0) return;
        // istoria se muta in sens invers; coloanele noi raman goale pana la randurile urmatoare
        for (int y = 0; y < _h; y++)
        {
            int row = y * _w;
            if (Math.Abs(moved) >= _w) { Array.Fill(_pixels, Palette[0], row, _w); continue; }
            if (moved > 0)
            {
                Array.Copy(_pixels, row + moved, _pixels, row, _w - moved);
                Array.Fill(_pixels, Palette[0], row + _w - moved, moved);
            }
            else
            {
                Array.Copy(_pixels, row, _pixels, row - moved, _w + moved);
                Array.Fill(_pixels, Palette[0], row, -moved);
            }
        }
        _bitmap?.WritePixels(new Int32Rect(0, 0, _w, _h), _pixels, _w * 4, 0);
        InvalidateVisual();
    }

    /// <summary>Frecventa (Mark-ul unei statii) se vede pe banda.</summary>
    public bool ShowsMark(long markHz)
    {
        double x = HzToX(markHz - RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2);
        return x >= 0 && x <= ActualWidth;
    }

    /// <summary>Vederea data direct (teste): latimea si mijlocul fata de centrul IQ.</summary>
    internal void SetView(double spanHz, double offsetHz)
    {
        _spanHz = spanHz;
        _viewOffsetHz = offsetHz;
        ClampView();
        ResetBitmap();
    }

    internal double ViewOffsetHz => _viewOffsetHz;

    internal void Scroll(int dx) => ScrollPixels(dx);

    /// <summary>Statia din afara vederii (cu zoom): banda se deruleaza ca ea sa ajunga la mijloc.</summary>
    public void ScrollTo(long markHz)
    {
        if (!IsZoomed || ActualWidth <= 0 || ShowsMark(markHz) && HzToX(markHz) > EdgeZone && HzToX(markHz) < ActualWidth - EdgeZone) return;
        double target = markHz - RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2;
        int dx = (int)Math.Round((target - (LowHz + SpanHz / 2)) / SpanHz * ActualWidth);
        ScrollPixels(dx);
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

    private double? _vfoAHz;

    /// <summary>Frecventa VFO-A a statiei (linia galbena punctata); null = fara statie.</summary>
    public void SetVfoA(double? hz)
    {
        if (_vfoAHz == hz) return;
        _vfoAHz = hz;
        InvalidateVisual();
    }

    /// <summary>Inaltimea spectrului (linia) cand waterfall-ul e aratat deasupra lui.</summary>
    public const double SpectrumHeight = 80;

    /// <summary>Inaltimea benzii fara waterfall: spectrul, scara si randul triunghiului de sub mouse.</summary>
    public const double CompactHeight = SpectrumHeight + ScaleHeight + PointerLane;

    public static readonly DependencyProperty ShowWaterfallProperty = DependencyProperty.Register(
        nameof(ShowWaterfall), typeof(bool), typeof(SkimmerBandControl),
        new FrameworkPropertyMetadata(true, (d, _) => ((SkimmerBandControl)d).ResetBitmap()));

    /// <summary>Waterfall-ul (cu etichetele statiilor) deasupra spectrului; ascuns = doar spectrul.</summary>
    public bool ShowWaterfall { get => (bool)GetValue(ShowWaterfallProperty); set => SetValue(ShowWaterfallProperty, value); }

    private double WaterfallTop => ShowWaterfall ? LabelLane * Lanes : 0;

    private double BottomHeight => ScaleHeight + PointerLane;

    private Rect WaterfallRect => ShowWaterfall
        ? new(0, WaterfallTop, ActualWidth, Math.Max(0, ActualHeight - WaterfallTop - SpectrumHeight - BottomHeight))
        : new(0, 0, ActualWidth, 0);

    /// <summary>Spectrul ca linie: sub waterfall, sau toata banda (fara scara) cand waterfall-ul e ascuns.</summary>
    private Rect SpectrumRect
    {
        get
        {
            double top = ShowWaterfall ? WaterfallRect.Bottom : 0;
            return new(0, top, ActualWidth, Math.Max(0, ActualHeight - BottomHeight - top));
        }
    }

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
        // spectrul ca linie: medie scurta (~1 s), ca sa nu tremure
        if (_spec.Length != db.Length || _specCenter != centerHz || _specRate != rate)
        {
            _spec = (float[])db.Clone();
            _specCenter = centerHz;
            _specRate = rate;
        }
        else for (int i = 0; i < db.Length; i++) _spec[i] += (db[i] - _spec[i]) * SpectrumSmoothing;
        if (!ShowWaterfall) { InvalidateVisual(); return; }
        if (_bitmap == null || _w < 2 || _h < 2) return;
        var column = Resample(db, (double)rate / db.Length, centerHz - rate / 2.0, _w, ActualWidth / _w);
        // podeaua: percentila 25 a intregii benzi IQ (zgomotul), nu doar a vederii: marit pe un segment aglomerat
        // vederea poate fi plina de semnale si atunci totul ar parea zgomot
        float floor = NoiseFloor(db);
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
        Zoom(e.GetPosition(this).X, e.Delta > 0);
        e.Handled = true;
    }

    /// <summary>Cea mai ingusta vedere: 6 kHz, sau jumatate din banda IQ daca aceasta e mai ingusta (ex. 3200 Hz).</summary>
    public double MinSpanHz => Math.Min(1000, _rate / 2.0);

    /// <summary>Mareste (<paramref name="zoomIn"/>) sau micsoreaza banda in jurul punctului <paramref name="x"/>.</summary>
    internal void Zoom(double x, bool zoomIn)
    {
        if (_rate <= 0 || ActualWidth <= 0) return;
        double hz = XToHz(x);
        double span = SpanHz * (zoomIn ? 1 / 1.5 : 1.5);
        span = Math.Clamp(span, MinSpanHz, _rate);
        _spanHz = span >= _rate ? 0 : span;
        // frecventa de sub cursor ramane sub cursor
        _viewOffsetHz = hz - _center - (x / ActualWidth - 0.5) * SpanHz;
        ClampView();
        ResetBitmap();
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
        var sr = SpectrumRect;
        if (_bitmap != null && wf.Height > 0) dc.DrawImage(_bitmap, wf);
        if (_rate <= 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double half = RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2;
        double top = wf.Height > 0 ? wf.Top : sr.Top;   // sus: waterfall-ul daca e aratat, altfel spectrul

        DrawSpectrum(dc, sr);

        // segmentele RTTY: in afara lor nu se cauta (umbrit), pe scara o bara verde
        if (_segments != null)
        {
            var inside = new List<(double X0, double X1)>();
            foreach (var seg in _segments)
            {
                double x0 = Math.Max(0, HzToX(seg.LowHz - half)), x1 = Math.Min(w, HzToX(seg.HighHz - half));
                if (x1 > x0) inside.Add((x0, x1));
            }
            double from = 0;
            foreach (var (x0, x1) in inside.OrderBy(i => i.X0))
            {
                if (x0 > from) dc.DrawRectangle(OutsideShade, null, new Rect(from, top, x0 - from, sr.Bottom - top));
                from = Math.Max(from, x1);
                dc.DrawRectangle(SegmentBrush, null, new Rect(x0, h - PointerLane - ScaleHeight - 3, x1 - x0, 3));
            }
            if (from < w) dc.DrawRectangle(OutsideShade, null, new Rect(from, top, w - from, sr.Bottom - top));
        }

        // statiile: pe waterfall linie punctata si eticheta deasupra; pe spectru o linie scurta la baza
        var laneEnd = new double[(int)Lanes];
        Array.Fill(laneEnd, double.MinValue);
        foreach (var r in _rows)
        {
            double x = HzToX(r.MarkHz - half);
            if (x < -40 || x > w + 40) continue;
            var brush = LabelBrush(r);
            dc.DrawRectangle(brush, null, new Rect(x - 1, sr.Bottom - TickHeight, r.Tuning == SkimmerTuning.Exact ? 3 : 2, TickHeight));
            if (wf.Height <= 0) continue;
            dc.DrawLine(new Pen(brush, 1) { DashStyle = DashStyles.Dot }, new Point(x, WaterfallTop - 2), new Point(x, wf.Bottom));
            string label = r.Call.Length > 0 ? (r.IsCq ? "CQ " : "") + r.Call : r.FrequencyText;
            var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, 11, brush, dpi);
            if (r.ContestState == ContestCallState.Dupe) text.SetTextDecorations(TextDecorations.Strikethrough);
            double left = Math.Clamp(x - text.Width / 2, 0, Math.Max(0, w - text.Width));
            int lane = 0;
            while (lane < laneEnd.Length && left < laneEnd[lane] + 4) lane++;
            if (lane == laneEnd.Length) continue;   // prea aglomerat: eticheta doar in lista
            laneEnd[lane] = left + text.Width;
            double labelTop = WaterfallTop - (lane + 1) * LabelLane;
            if (r.Tuning != SkimmerTuning.None)
                dc.DrawRoundedRectangle(r.Tuning == SkimmerTuning.Exact ? ExactBack : NearBack, null,
                    new Rect(left - 3, labelTop + 1, text.Width + 6, LabelLane - 2), 3, 3);
            dc.DrawText(text, new Point(left, labelTop + 1));
        }

        // VFO-A: linie galbena punctata
        if (_vfoAHz is { } vfo)
        {
            double xv = HzToX(vfo);
            if (xv >= 0 && xv <= w) dc.DrawLine(VfoAPen, new Point(xv, top), new Point(xv, sr.Bottom));
        }

        // sagetile 5NN, sus pe spectru, cu varful in jos: rosu = ultima statie care a dat un raport, portocaliu = penultima
        foreach (var r in _rows.Where(r => r.ReportMark > 0).OrderByDescending(r => r.ReportMark))
        {
            var brush = r.ReportMark == 1 ? ReportRed : ReportOrange;
            double x = HzToX(r.MarkHz - half);
            if (x < 0 || x > w)
            {
                int side = x < 0 ? -1 : 1;
                dc.DrawGeometry(brush, null, Triangle(new Point(side < 0 ? 2 : w - 2, sr.Top + 8), side, 6));
                continue;
            }
            dc.DrawLine(r.ReportMark == 1 ? ReportRedPen : ReportOrangePen, new Point(x, top), new Point(x, sr.Bottom));
            dc.DrawGeometry(brush, null, DownTriangle(x, sr.Top + 1, 6, 11));
            string label = (r.ReportMark == 1 ? "1 " : "2 ") + (r.Call.Length > 0 ? r.Call : r.FrequencyText);
            var t = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, 10, brush, dpi);
            double tx = x + 8 + t.Width <= w ? x + 8 : x - 8 - t.Width;
            dc.DrawText(t, new Point(Math.Max(0, tx), sr.Top));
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
            double x = HzToX(pm - half);
            if (x < 0 || x > w)
            {
                // statia e in afara vederii (zoom): triunghiul la margine, cu varful spre ea
                int side = x < 0 ? -1 : 1;
                double xe = side < 0 ? 2 : w - 2;
                dc.DrawGeometry(KnownBrush, null, Triangle(new Point(xe, laneTop + PointerLane / 2), side, 9));
            }
            else
            {
                dc.DrawGeometry(KnownBrush, null, UpTriangle(x, laneTop, 8));
                dc.DrawLine(PointerPen, new Point(x, top), new Point(x, sr.Bottom));
            }
        }

        // cursorul la marginea benzii marite: triunghi cu varful spre exterior (sensul derularii)
        if (_edgeDir != 0)
            dc.DrawGeometry(KnownBrush, EdgePen, Triangle(_mouse, _edgeDir, 11));
    }

    /// <summary>Inaltimea liniilor statiilor la baza spectrului.</summary>
    private const double TickHeight = 10;

    /// <summary>
    /// Spectrul mediat ca linie: inaltimea = taria semnalului fata de zgomotul benzii (percentila 25 a vederii),
    /// pe <see cref="SpectrumDb"/> dB; sub linie o umplere slaba.
    /// </summary>
    private void DrawSpectrum(DrawingContext dc, Rect sr)
    {
        dc.DrawRectangle(SpectrumBack, null, sr);
        int n = (int)sr.Width;
        if (_spec.Length == 0 || n < 2 || sr.Height < 16 || _specRate <= 0) return;
        var spec = MergePairs(_spec, (double)_specRate / _spec.Length);
        var col = Resample(spec, (double)_specRate / _spec.Length, _specCenter - _specRate / 2.0, n, 1);
        float floor = NoiseFloor(_spec);
        double yTop = sr.Top + 13, yBottom = sr.Bottom - 1;   // sus: loc pentru sagetile 5NN
        double Y(float v) => yBottom - Math.Clamp((v - floor + 3) / SpectrumDb, 0, 1) * (yBottom - yTop);
        var line = new StreamGeometry();
        var fill = new StreamGeometry();
        using (var g = line.Open())
        using (var f = fill.Open())
        {
            g.BeginFigure(new Point(0, Y(col[0])), false, false);
            f.BeginFigure(new Point(0, yBottom), true, true);
            f.LineTo(new Point(0, Y(col[0])), false, false);
            for (int x = 1; x < n; x++)
            {
                var pt = new Point(x, Y(col[x]));
                g.LineTo(pt, true, false);
                f.LineTo(pt, false, false);
            }
            f.LineTo(new Point(n - 1, yBottom), false, false);
        }
        line.Freeze();
        fill.Freeze();
        dc.DrawGeometry(SpectrumFill, null, fill);
        dc.DrawGeometry(null, SpectrumPen, line);
    }

    /// <summary>Zgomotul benzii: percentila 25 a tuturor liniilor FFT.</summary>
    internal static float NoiseFloor(float[] db)
    {
        var sorted = (float[])db.Clone();
        Array.Sort(sorted);
        return sorted[sorted.Length / 4];
    }

    /// <summary>
    /// Liniile FFT pe <paramref name="n"/> coloane (de <paramref name="pxPerColumn"/> pixeli) ale vederii: cand o coloana
    /// cuprinde mai multe linii se ia cea mai tare (nu se pierd semnalele inguste); marit, cand o linie acopera mai multe
    /// coloane, se interpoleaza intre linii (fara trepte).
    /// </summary>
    private float[] Resample(float[] db, double binHz, double firstHz, int n, double pxPerColumn)
    {
        var col = new float[n];
        int last = db.Length - 1;
        for (int x = 0; x < n; x++)
        {
            double p0 = (XToHz(x * pxPerColumn) - firstHz) / binHz, p1 = (XToHz((x + 1) * pxPerColumn) - firstHz) / binHz;
            if (p1 - p0 < 1)
            {
                double p = Math.Clamp((p0 + p1) / 2, 0, last);
                int i = Math.Min((int)p, last - 1);
                double f = p - i;
                col[x] = (float)(db[i] + (db[i + 1] - db[i]) * f);
                continue;
            }
            int b0 = Math.Clamp((int)Math.Floor(p0), 0, last), b1 = Math.Clamp((int)Math.Ceiling(p1), b0 + 1, db.Length);
            float v = float.MinValue;
            for (int b = b0; b < b1; b++) if (db[b] > v) v = db[b];
            col[x] = v;
        }
        return col;
    }

    /// <summary>
    /// Perechile RTTY (doua tonuri la 170 Hz) ca o singura cocoasa: toata zona perechii (tonurile si umplutura dintre ele)
    /// coboara la zgomot, iar la mijloc se deseneaza o cocoasa cu forma tonului mai tare si inaltimea = media celor doua
    /// tonuri (dB). Un semnal fara pereche (CW, purtatoare) ramane cum e.
    /// </summary>
    internal static float[] MergePairs(float[] s, double binHz)
    {
        int n = s.Length;
        if (n < 8 || binHz <= 0) return s;
        float floor = NoiseFloor(s), strong = floor + 6;
        int k = Math.Max(1, (int)Math.Round(RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2 / binHz));
        // cel mai tare bin la distanta d (+-1 bin: shift-ul nu e exact 170 Hz)
        int Peak(int i)
        {
            int best = Math.Clamp(i, 0, n - 1);
            for (int j = i - 1; j <= i + 1; j++) if (j >= 0 && j < n && s[j] > s[best]) best = j;
            return best;
        }
        float Pair(int i) => i - k - 1 < 0 || i + k + 1 >= n ? float.MinValue : Math.Min(s[Peak(i - k)], s[Peak(i + k)]);
        var d = (float[])s.Clone();
        int pad = 2 * k + 2;   // tonurile cu tot cu flancuri (~200 Hz de la mijloc)
        for (int i = 0; i < n; i++)
        {
            if (Pair(i) <= strong) continue;
            // un sir de mijlocuri posibile: cel cu tonurile cele mai tari
            int m = i, end = i;
            while (end + 1 < n && Pair(end + 1) > strong) end++;
            for (int j = i; j <= end; j++) if (Pair(j) > Pair(m)) m = j;
            int lo = Peak(m - k), hi = Peak(m + k), tone = s[lo] >= s[hi] ? lo : hi;
            float height = (s[lo] + s[hi]) / 2;
            for (int j = Math.Max(0, m - pad); j <= Math.Min(n - 1, m + pad); j++) d[j] = Math.Min(s[j], floor + 2);
            // forma: flancul exterior al tonului (cel interior e plin de RTTY), oglindit
            int outward = tone == lo ? -1 : 1;
            for (int dj = -pad; dj <= pad; dj++)
            {
                int j = m + dj, t = tone + outward * Math.Abs(dj);
                if (j < 0 || j >= n || t < 0 || t >= n) continue;
                d[j] = Math.Max(d[j], height + (s[t] - s[tone]));
            }
            i = Math.Max(end, m + pad);
        }
        return d;
    }

    /// <summary>Triunghi cu varful in jos (varful la <paramref name="top"/> + <paramref name="height"/>).</summary>
    private static StreamGeometry DownTriangle(double x, double top, double half, double height)
    {
        var tri = new StreamGeometry();
        using (var g = tri.Open())
        {
            g.BeginFigure(new Point(x, top + height), true, true);
            g.LineTo(new Point(x + half, top), true, false);
            g.LineTo(new Point(x - half, top), true, false);
        }
        tri.Freeze();
        return tri;
    }

    /// <summary>Triunghi cu varful in sus, in banda de sub scara, centrat pe <paramref name="x"/>.</summary>
    private static StreamGeometry UpTriangle(double x, double laneTop, double half)
    {
        var tri = new StreamGeometry();
        using (var g = tri.Open())
        {
            g.BeginFigure(new Point(x, laneTop + 2), true, true);
            g.LineTo(new Point(x + half, laneTop + PointerLane - 2), true, false);
            g.LineTo(new Point(x - half, laneTop + PointerLane - 2), true, false);
        }
        tri.Freeze();
        return tri;
    }

    /// <summary>Triunghi cu varful in <paramref name="tip"/> spre stanga (-1) sau dreapta (+1).</summary>
    private static StreamGeometry Triangle(Point tip, int dir, double size)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(tip, true, true);
            c.LineTo(new Point(tip.X - dir * size * 1.4, tip.Y - size), true, false);
            c.LineTo(new Point(tip.X - dir * size * 1.4, tip.Y + size), true, false);
        }
        g.Freeze();
        return g;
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
    private static readonly Pen EdgePen = FrozenPen(Frozen(0x12, 0x38, 0x26), 1.5);
    private static readonly Brush ReportRed = Frozen(0xFF, 0x3B, 0x3B);
    private static readonly Brush ReportOrange = Frozen(0xFF, 0x9F, 0x1A);
    private static readonly Pen ReportRedPen = FrozenDashPen(Frozen(0xFF, 0x3B, 0x3B, 0xA0), 1);
    private static readonly Pen ReportOrangePen = FrozenDashPen(Frozen(0xFF, 0x9F, 0x1A, 0xA0), 1);
    private static readonly Brush LaneBrush = Frozen(0x1B, 0x1B, 0x1B);
    private static readonly Pen PointerPen = FrozenPen(Frozen(0x69, 0xF0, 0xAE, 0x90), 1);
    private static readonly Brush OutsideShade = Frozen(0x00, 0x00, 0x00, 0x90);
    private static readonly Brush SegmentBrush = Frozen(0x69, 0xF0, 0xAE);
    private static readonly Pen VfoAPen = FrozenDashPen(Frozen(0xFF, 0xE0, 0x40), 1.2);
    private static readonly Brush SpectrumBack = Frozen(0x0B, 0x10, 0x16);
    private static readonly Brush SpectrumFill = Frozen(0x4F, 0xC3, 0xF7, 0x30);
    private static readonly Pen SpectrumPen = FrozenPen(Frozen(0x9F, 0xDC, 0xFF), 1.2);
    private static readonly Pen ScalePen = FrozenPen(Frozen(0x52, 0x61, 0x6E), 1);
    private static readonly Typeface LabelFace = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface ScaleFace = new("Segoe UI");

    private static Pen FrozenPen(Brush b, double width)
    {
        var p = new Pen(b, width);
        p.Freeze();
        return p;
    }

    private static Pen FrozenDashPen(Brush b, double width)
    {
        var p = new Pen(b, width) { DashStyle = new DashStyle(new double[] { 2, 3 }, 0) };
        p.Freeze();
        return p;
    }
}
