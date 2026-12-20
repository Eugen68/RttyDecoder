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
    private const double ScaleHeight = 18, PointerLane = 20;

    /// <summary>Inaltimea etichetelor inclinate de deasupra waterfall-ului (incape "CQ OH2RTTY").</summary>
    public const double LabelArea = 64;

    /// <summary>Unghiul etichetelor (grade, urca spre dreapta).</summary>
    public const double LabelAngle = 45;

    /// <summary>
    /// Distanta minima pe orizontala dintre doua etichete: inclinate si paralele, intre ele raman ~13 px
    /// (distanta * sin 45), cat un rand de text.
    /// </summary>
    private const double LabelColumn = 19;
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
        if (_segDrag is { } drag)
        {
            DragSegment(drag, _mouse.X);
            return;
        }
        SetEdge(EdgeDirection(_mouse.X));
        if (_edgeDir == 0 && _editSegments)
        {
            var hit = SegmentHit(_mouse);
            Cursor = hit is { Part: SegmentPart.Move } ? Cursors.ScrollWE : hit != null ? Cursors.SizeWE : Cursors.Hand;
            if (hit != null) { ShowTip(null); return; }
        }
        ShowTip(_edgeDir == 0 ? RowAt(_mouse) : null);
    }

    // ------------------------------------------------------------------
    // Editarea segmentelor: marginile trase cu mouse-ul, bara de pe scara muta tot segmentul
    // ------------------------------------------------------------------

    internal enum SegmentPart { Low, High, Move }

    private bool _editSegments;
    private (int Index, SegmentPart Part, double StartX, long StartLow)? _segDrag;

    /// <summary>Distanta (px) de la o margine de segment la care aceasta se poate trage.</summary>
    public const double SegmentGrip = 6;

    /// <summary>Segmentele se editeaza: marginile lor se trag cu mouse-ul (click-ul pe ele nu mai face acord).</summary>
    public bool EditSegments
    {
        get => _editSegments;
        set
        {
            if (_editSegments == value) return;
            _editSegments = value;
            if (!value) { _segDrag = null; if (IsMouseCaptured) ReleaseMouseCapture(); Cursor = Cursors.Hand; }
            InvalidateVisual();
        }
    }

    /// <summary>Marginea unui segment trasa: indexul, marginea de jos (true) sau de sus, Mark-ul nou (Hz).</summary>
    public event Action<int, bool, long>? SegmentResized;

    /// <summary>Un segment mutat intreg: indexul si marginea de jos noua (Hz).</summary>
    public event Action<int, long>? SegmentMoved;

    /// <summary>Marginea sau bara segmentului de sub punctul <paramref name="p"/> (doar in editare).</summary>
    internal (int Index, SegmentPart Part)? SegmentHit(Point p)
    {
        if (!_editSegments || _segments == null || _rate <= 0) return null;
        double half = RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2;
        (int Index, SegmentPart Part)? best = null;
        double bestD = SegmentGrip;
        for (int i = 0; i < _segments.Count; i++)
        {
            double x0 = HzToX(_segments[i].LowHz - half), x1 = HzToX(_segments[i].HighHz - half);
            double d0 = Math.Abs(p.X - x0), d1 = Math.Abs(p.X - x1);
            if (d0 <= bestD) { bestD = d0; best = (i, SegmentPart.Low); }
            if (d1 <= bestD) { bestD = d1; best = (i, SegmentPart.High); }
        }
        if (best != null) return best;
        // bara de pe scara (si putin deasupra ei): tot segmentul
        if (p.Y >= ActualHeight - PointerLane - ScaleHeight - 10)
            for (int i = 0; i < _segments.Count; i++)
                if (p.X > HzToX(_segments[i].LowHz - half) && p.X < HzToX(_segments[i].HighHz - half)) return (i, SegmentPart.Move);
        return null;
    }

    private void DragSegment((int Index, SegmentPart Part, double StartX, long StartLow) drag, double x)
    {
        double half = RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2;
        if (drag.Part == SegmentPart.Move)
            SegmentMoved?.Invoke(drag.Index, drag.StartLow + (long)Math.Round(XToHz(x) - XToHz(drag.StartX)));
        else
            SegmentResized?.Invoke(drag.Index, drag.Part == SegmentPart.Low, (long)Math.Round(XToHz(Math.Clamp(x, 0, ActualWidth)) + half));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_segDrag == null) return;
        _segDrag = null;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _segDrag = null;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetEdge(0);
        ShowTip(null);
        if (_segDrag == null) Cursor = Cursors.Hand;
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
            if (r.Filtered) continue;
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

    private IReadOnlyList<long> _pending = Array.Empty<long>();

    /// <summary>Mark-ul (Hz pe RF) perechilor inca in verificare: in spectru au culoarea lor.</summary>
    public void SetPending(IReadOnlyList<long> marks) => _pending = marks;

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

    private RttyDecoder.Core.Skimmer.PileupState? _pileup;

    /// <summary>Modul Pile Up (null = oprit): fereastra decodata, DX-ul, 599-urile apelantilor, urmatoarea frecventa.</summary>
    public void SetPileup(RttyDecoder.Core.Skimmer.PileupState? state)
    {
        if (ReferenceEquals(_pileup, state)) return;
        _pileup = state;
        InvalidateVisual();
    }

    private double? _vfoBHz;

    /// <summary>Frecventa de emisie la split (VFO-B, linia rosie punctata); null = fara split.</summary>
    public void SetVfoB(double? hz)
    {
        if (_vfoBHz == hz) return;
        _vfoBHz = hz;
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

    private double WaterfallTop => ShowWaterfall ? LabelArea : 0;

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
        if (SegmentHit(e.GetPosition(this)) is { } hit)
        {
            _segDrag = (hit.Index, hit.Part, e.GetPosition(this).X, _segments![hit.Index].LowHz);
            SetEdge(0);
            CaptureMouse();
            e.Handled = true;
            return;
        }
        FrequencyClicked?.Invoke(XToHz(e.GetPosition(this).X), e.ClickCount);
        e.Handled = true;
    }

    /// <summary>In editare: marginile segmentelor ca linii verzi cu maner si frecventa lor (kHz, Mark-ul).</summary>
    private void DrawSegmentEdges(DrawingContext dc, double top, double bottom, double half, double dpi)
    {
        double w = ActualWidth;
        foreach (var seg in _segments!)
        {
            foreach (var (hz, low) in new[] { (seg.LowHz, true), (seg.HighHz, false) })
            {
                double x = HzToX(hz - half);
                if (x < -1 || x > w + 1) continue;
                dc.DrawLine(SegmentEdgePen, new Point(x, top), new Point(x, bottom));
                double mid = (top + bottom) / 2;
                dc.DrawRectangle(SegmentBrush, null, new Rect(x - 3, mid - 10, 6, 20));
                var t = new FormattedText((hz / 1000.0).ToString("0.0", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, ScaleFace, 10, SegmentBrush, dpi);
                double tx = low ? x + 4 : x - 4 - t.Width;
                dc.DrawRectangle(SegmentLabelBack, null, new Rect(tx - 2, top + 2, t.Width + 4, t.Height));
                dc.DrawText(t, new Point(tx, top + 2));
            }
        }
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
                dc.DrawRectangle(SegmentBrush, null, _editSegments
                    ? new Rect(x0, h - PointerLane - ScaleHeight - 6, x1 - x0, 6)
                    : new Rect(x0, h - PointerLane - ScaleHeight - 3, x1 - x0, 3));
            }
            if (from < w) dc.DrawRectangle(OutsideShade, null, new Rect(from, top, w - from, sr.Bottom - top));
            if (_editSegments) DrawSegmentEdges(dc, top, sr.Bottom, half, dpi);
        }

        // statiile: pe waterfall linie punctata si eticheta inclinata la 45 de grade deasupra (orizontal, intr-o banda
        // plina, etichetele se calcau si treceau pe trei randuri; verticale se citeau greu); pe spectru o linie scurta
        foreach (var r in _rows)
        {
            if (r.Filtered) continue;
            double x = HzToX(r.MarkHz - half);
            if (x < -40 || x > w + 40) continue;
            var brush = LabelBrush(r);
            dc.DrawRectangle(brush, null, new Rect(x - 1, sr.Bottom - TickHeight, r.Tuning == SkimmerTuning.Exact ? 3 : 2, TickHeight));
            if (wf.Height > 0) dc.DrawLine(new Pen(brush, 1) { DashStyle = DashStyles.Dot }, new Point(x, WaterfallTop - 2), new Point(x, wf.Bottom));
        }
        if (wf.Height > 0)
        {
            // cele care emit, apoi acordul, apoi cele mai puternice iau locurile; prea aproape de una desenata: doar in lista
            var taken = new List<double>();
            double sin = Math.Sin(LabelAngle * Math.PI / 180), cos = Math.Cos(LabelAngle * Math.PI / 180);
            foreach (var r in _rows.Where(r => !r.Filtered).OrderBy(r => r.Idle).ThenByDescending(r => r.Tuning).ThenByDescending(r => r.SnrDb))
            {
                double x = HzToX(r.MarkHz - half);
                if (x < 0 || x > w - 8) continue;
                if (taken.Any(t => Math.Abs(t - x) < LabelColumn)) continue;
                taken.Add(x);
                var brush = LabelBrush(r);
                string label = r.Call.Length > 0 ? (r.IsCq ? "CQ " : "") + r.Call : r.FrequencyText;
                var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, 11, brush, dpi);
                // cat incape: in inaltimea zonei si pana la marginea din dreapta
                double room = Math.Min((LabelArea - 4) / sin - text.Height, (w - x) / cos - 4);
                if (room < 12) continue;
                if (text.Width > room)
                {
                    text.MaxTextWidth = room;
                    text.MaxLineCount = 1;
                    text.Trimming = TextTrimming.CharacterEllipsis;
                }
                if (r.ContestState == ContestCallState.Dupe) text.SetTextDecorations(TextDecorations.Strikethrough);
                // marginea de jos a textului porneste din linia statiei si urca spre dreapta
                var turn = new TransformGroup();
                turn.Children.Add(new RotateTransform(-LabelAngle));
                turn.Children.Add(new TranslateTransform(x, WaterfallTop - 3));
                dc.PushTransform(turn);
                double tw = Math.Min(text.Width, text.MaxTextWidth > 0 ? text.MaxTextWidth : text.Width);
                if (r.Tuning != SkimmerTuning.None)
                    dc.DrawRoundedRectangle(r.Tuning == SkimmerTuning.Exact ? ExactBack : NearBack, null,
                        new Rect(0, -text.Height - 1, tw + 4, text.Height + 2), 3, 3);
                dc.DrawText(text, new Point(2, -text.Height));
                dc.Pop();
            }
        }

        if (_pileup is { } pile) DrawPileup(dc, pile, top, sr, w, half, dpi);

        // VFO-A: linie galbena punctata
        if (_vfoAHz is { } vfo)
        {
            double xv = HzToX(vfo);
            if (xv >= 0 && xv <= w) dc.DrawLine(VfoAPen, new Point(xv, top), new Point(xv, sr.Bottom));
        }

        // split: emisia pe VFO-B, linie rosie punctata cu "TX" sus pe spectru
        if (_vfoBHz is { } txHz)
        {
            double xt = HzToX(txHz);
            if (xt >= 0 && xt <= w)
            {
                dc.DrawLine(VfoBPen, new Point(xt, top), new Point(xt, sr.Bottom));
                var t = new FormattedText("TX", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, 10, VfoBBrush, dpi);
                double lx = xt + 3 + t.Width > w ? xt - 3 - t.Width : xt + 3;
                dc.DrawText(t, new Point(lx, sr.Bottom - TickHeight - t.Height - 2));
            }
        }

        // sagetile 5NN, sus pe spectru, cu varful in jos: rosu = ultima statie care a dat un raport, portocaliu = penultima
        foreach (var r in _rows.Where(r => r.ReportMark > 0 && !r.Filtered).OrderByDescending(r => r.ReportMark))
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

    private double _specRange = SpectrumMinDb;
    private const double SpectrumMinDb = 24, SpectrumMaxDb = 60;

    /// <summary>
    /// Spectrul mediat ca linie cu umplere in degrade: spectrul real, cu Mark-ul si Space-ul fiecarei statii separat
    /// (shift, dezacord, un ton slabit). Scara se potriveste singura: de la zgomot la cel mai tare semnal din vedere.
    /// </summary>
    private void DrawSpectrum(DrawingContext dc, Rect sr)
    {
        dc.DrawRectangle(SpectrumBack, null, sr);
        int n = (int)sr.Width;
        if (_spec.Length == 0 || n < 2 || sr.Height < 16 || _specRate <= 0) return;
        double binHz = (double)_specRate / _spec.Length, firstHz = _specCenter - _specRate / 2.0;
        float floor = NoiseFloor(_spec);
        var col = Resample(_spec, binHz, firstHz, n, 1);
        var peak = Resample(UpdatePeak(_spec), binHz, firstHz, n, 1);

        // scara: zgomotul jos, cel mai tare semnal din vedere sus (cu 3 dB loc), schimbata lin ca sa nu sara
        float top = col.Max();
        double target = Math.Clamp(top - floor + 6, SpectrumMinDb, SpectrumMaxDb);
        _specRange += (target - _specRange) * (target > _specRange ? 0.5 : 0.1);
        double yTop = sr.Top + 13, yBottom = sr.Bottom - 1;   // sus: loc pentru sagetile 5NN
        double Y(float v) => yBottom - SpectrumScale(v - floor + 3, _specRange) * (yBottom - yTop);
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
        var gradient = new LinearGradientBrush(SpectrumFillTop, SpectrumFillBottom, new Point(0, yTop), new Point(0, yBottom))
        {
            MappingMode = BrushMappingMode.Absolute,
        };
        gradient.Freeze();
        dc.DrawGeometry(gradient, null, fill);
        dc.DrawGeometry(null, SpectrumPen, line);

        // fiecare statie in culoarea etichetei ei (cunoscuta, nesigura, multiplicator nou, dupe; gri in pauza);
        // perechile inca in verificare in culoarea lor, sub statii
        double half = RttyDecoder.Core.Skimmer.RttySkimmer.ShiftHz / 2, reach = half + 35;
        var marks = _pending.Select(m => (Mark: (double)m, Brush: PendingBrush))
            .Concat(_rows.Where(r => !r.Filtered).OrderBy(r => !r.Idle).Select(r => (Mark: (double)r.MarkHz, Brush: LabelBrush(r))));
        foreach (var (mark, brush) in marks)
        {
            double c = mark - half;
            int x0 = (int)Math.Max(0, Math.Floor(HzToX(c - reach))), x1 = (int)Math.Min(n - 1, Math.Ceiling(HzToX(c + reach)));
            if (x1 - x0 < 2) continue;
            var seg = new StreamGeometry();
            var area = new StreamGeometry();
            using (var g = seg.Open())
            using (var f = area.Open())
            {
                g.BeginFigure(new Point(x0, Y(col[x0])), false, false);
                f.BeginFigure(new Point(x0, yBottom), true, true);
                for (int x = x0; x <= x1; x++)
                {
                    var pt = new Point(x, Y(col[x]));
                    if (x > x0) g.LineTo(pt, true, false);
                    f.LineTo(pt, false, false);
                }
                f.LineTo(new Point(x1, yBottom), false, false);
            }
            seg.Freeze();
            area.Freeze();
            dc.DrawGeometry(Translucent(brush), null, area);
            dc.DrawGeometry(null, StationPen(brush), seg);
        }

        // varful (peak hold): linia subtire care coboara incet, arata si statiile care emit din cand in cand
        var hold = new StreamGeometry();
        using (var g = hold.Open())
        {
            g.BeginFigure(new Point(0, Y(peak[0])), false, false);
            for (int x = 1; x < n; x++) g.LineTo(new Point(x, Y(peak[x])), true, false);
        }
        hold.Freeze();
        dc.DrawGeometry(null, PeakPen, hold);
    }

    /// <summary>
    /// Scara comprimata sus: <paramref name="db"/> peste zgomot -&gt; 0...1 (logaritmic, k = 6 dB). Semnalele slabe
    /// (6-15 dB) urca la o treime - jumatate din inaltime, cele tari raman cele mai inalte fara sa le striveasca.
    /// </summary>
    internal static double SpectrumScale(double db, double rangeDb)
    {
        const double k = 6;
        if (db <= 0) return 0;
        return Math.Min(1, Math.Log(1 + db / k) / Math.Log(1 + rangeDb / k));
    }

    /// <summary>Cat coboara linia de varf (dB pe secunda).</summary>
    public const double PeakDecayDbPerSecond = 4;

    private float[] _peak = Array.Empty<float>();
    private long _peakCenter, _peakAt;

    /// <summary>Varful fiecarei linii, coborat cu <see cref="PeakDecayDbPerSecond"/>; de la capat la alt centru.</summary>
    private float[] UpdatePeak(float[] spec)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_peak.Length != spec.Length || _peakCenter != _specCenter)
        {
            _peak = (float[])spec.Clone();
            _peakCenter = _specCenter;
        }
        else
        {
            float down = (float)(PeakDecayDbPerSecond * System.Diagnostics.Stopwatch.GetElapsedTime(_peakAt, now).TotalSeconds);
            for (int i = 0; i < spec.Length; i++) _peak[i] = Math.Max(spec[i], _peak[i] - down);
        }
        _peakAt = now;
        return _peak;
    }

    private static readonly Dictionary<Brush, (Brush Fill, Pen Line)> StationBrushes = new();

    private static (Brush Fill, Pen Line) StationStyle(Brush b)
    {
        if (StationBrushes.TryGetValue(b, out var st)) return st;
        var c = b is SolidColorBrush sc ? sc.Color : Colors.White;
        var fill = new SolidColorBrush(Color.FromArgb(0x55, c.R, c.G, c.B));
        fill.Freeze();
        var pen = new Pen(b, 1.4);
        pen.Freeze();
        return StationBrushes[b] = (fill, pen);
    }

    private static Brush Translucent(Brush b) => StationStyle(b).Fill;
    private static Pen StationPen(Brush b) => StationStyle(b).Line;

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
                // Catmull-Rom intre linii: curba neteda, nu segmente (marit, o linie FFT tine multi pixeli)
                double p = Math.Clamp((p0 + p1) / 2, 0, last);
                int i = Math.Min((int)p, last - 1);
                double t = p - i;
                double y0 = db[Math.Max(i - 1, 0)], y1 = db[i], y2 = db[i + 1], y3 = db[Math.Min(i + 2, last)];
                col[x] = (float)(y1 + 0.5 * t * (y2 - y0 + t * (2 * y0 - 5 * y1 + 4 * y2 - y3 + t * (3 * (y1 - y2) + y3 - y0))));
                continue;
            }
            int b0 = Math.Clamp((int)Math.Floor(p0), 0, last), b1 = Math.Clamp((int)Math.Ceiling(p1), b0 + 1, db.Length);
            float v = float.MinValue;
            for (int b = b0; b < b1; b++) if (db[b] > v) v = db[b];
            col[x] = v;
        }
        return col;
    }

    /// <summary>Triunghi cu varful in jos (varful la <paramref name="top"/> + <paramref name="height"/>).</summary>
    /// <summary>
    /// Pile Up: in afara ferestrei decodate umbrit; DX-ul linie cyan; fiecare 599 un punct sus pe spectru (cele vechi
    /// mai sterse, ultimul mai mare); unde va asculta probabil DX-ul linie verde punctata "urm?".
    /// </summary>
    private void DrawPileup(DrawingContext dc, RttyDecoder.Core.Skimmer.PileupState p, double top, Rect sr, double w, double half, double dpi)
    {
        double X(double mark) => HzToX(mark - half);
        // ce se decodeaza: DX-ul (±200 Hz) si fereastra
        var inside = new List<(double A, double B)>
        {
            (X(p.DxMarkHz - RttyDecoder.Core.Skimmer.PileupTracker.DxGuardHz), X(p.DxMarkHz + RttyDecoder.Core.Skimmer.PileupTracker.DxGuardHz)),
            (X(p.LowHz), X(p.HighHz)),
        };
        double from = 0;
        foreach (var (a, b) in inside.OrderBy(i => i.A))
        {
            double x0 = Math.Clamp(a, 0, w), x1 = Math.Clamp(b, 0, w);
            if (x0 > from) dc.DrawRectangle(OutsideShade, null, new Rect(from, top, x0 - from, sr.Bottom - top));
            from = Math.Max(from, x1);
        }
        if (from < w) dc.DrawRectangle(OutsideShade, null, new Rect(from, top, w - from, sr.Bottom - top));
        // marginile ferestrei, pe scara
        double lo = X(p.LowHz), hi = X(p.HighHz);
        if (hi > 0 && lo < w)
            dc.DrawRectangle(p.Narrow ? PileupWindowNarrow : PileupWindowWide, null,
                new Rect(Math.Max(0, lo), ActualHeight - PointerLane - ScaleHeight - 3, Math.Min(w, hi) - Math.Max(0, lo), 3));

        double xd = X(p.DxMarkHz);
        if (xd >= 0 && xd <= w)
        {
            dc.DrawLine(PileupDxPen, new Point(xd, top), new Point(xd, sr.Bottom));
            var t = new FormattedText("DX" + (p.DxCall.Length > 0 ? " " + p.DxCall : ""), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, LabelFace, 10, PileupDxBrush, dpi);
            double lx = xd + 3 + t.Width > w ? xd - 3 - t.Width : xd + 3;
            dc.DrawText(t, new Point(lx, sr.Top + 14));
        }

        // 599-urile: de la cel mai vechi la cel mai nou, tot mai aprinse
        int n = p.Reports.Count;
        for (int i = 0; i < n; i++)
        {
            double x = X(p.Reports[i].MarkHz);
            if (x < 0 || x > w) continue;
            bool last = i == n - 1;
            byte alpha = (byte)(80 + 175 * (i + 1) / n);
            var brush = new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0x3B, 0x3B));
            brush.Freeze();
            dc.DrawEllipse(brush, null, new Point(x, sr.Top + 20), last ? 4 : 2.5, last ? 4 : 2.5);
        }

        if (p.NextHz is { } next)
        {
            double xn = X(next);
            if (xn >= 0 && xn <= w)
            {
                dc.DrawLine(PileupNextPen, new Point(xn, top), new Point(xn, sr.Bottom));
                var t = new FormattedText("urm?", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, 10, PileupNextBrush, dpi);
                double lx = xn + 3 + t.Width > w ? xn - 3 - t.Width : xn + 3;
                dc.DrawText(t, new Point(lx, sr.Top + 28));
            }
        }

        // unde e bine sa emiti (butonul VFO-B): triunghi galben sus, "TX"
        if (p.SuggestHz is { } tx)
        {
            double xt = X(tx);
            if (xt >= 0 && xt <= w)
            {
                dc.DrawGeometry(PileupTxBrush, null, DownTriangle(xt, top, 5, 8));
                var t = new FormattedText("TX", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, 10, PileupTxBrush, dpi);
                double lx = xt + 6 + t.Width > w ? xt - 6 - t.Width : xt + 6;
                dc.DrawText(t, new Point(lx, top - 1));
            }
        }
    }

    private static readonly Brush PileupTxBrush = FreezeTx(new SolidColorBrush(Color.FromRgb(0xFF, 0xEB, 0x3B)));

    private static Brush FreezeTx(Brush b) { b.Freeze(); return b; }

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

    private static Brush LabelBrush(SkimmerRow r) => r.Idle || r.IsCandidate ? IdleBrush : r.ContestState switch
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
    /// <summary>Statie in pauza: eticheta stearsa, sub cele care emit.</summary>
    private static readonly Brush IdleBrush = Frozen(0x5E, 0x66, 0x6E);
    private static readonly Brush PendingBrush = Frozen(0x7F, 0xA8, 0xD0);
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
    private static readonly Pen SegmentEdgePen = FrozenPen(Frozen(0x69, 0xF0, 0xAE, 0xD0), 1.5);
    private static readonly Brush SegmentLabelBack = Frozen(0x10, 0x14, 0x18, 0xC0);
    private static readonly Pen VfoAPen = FrozenDashPen(Frozen(0xFF, 0xE0, 0x40), 1.2);
    private static readonly Brush PileupDxBrush = Frozen(0x00, 0xE5, 0xFF);
    private static readonly Pen PileupDxPen = FrozenPen(Frozen(0x00, 0xE5, 0xFF, 0xC0), 1.4);
    private static readonly Brush PileupNextBrush = Frozen(0x69, 0xF0, 0xAE);
    private static readonly Pen PileupNextPen = FrozenDashPen(Frozen(0x69, 0xF0, 0xAE, 0xD0), 1.4);
    private static readonly Brush PileupWindowWide = Frozen(0xFF, 0xB7, 0x4D, 0x90);
    private static readonly Brush PileupWindowNarrow = Frozen(0xFF, 0xB7, 0x4D);
    private static readonly Brush VfoBBrush = Frozen(0xFF, 0x50, 0x50);
    private static readonly Pen VfoBPen = FrozenDashPen(VfoBBrush, 1.4);
    private static readonly Brush SpectrumBack = Frozen(0x0B, 0x10, 0x16);
    private static readonly Color SpectrumFillTop = Color.FromArgb(0x90, 0x4F, 0xC3, 0xF7), SpectrumFillBottom = Color.FromArgb(0x10, 0x4F, 0xC3, 0xF7);
    private static readonly Pen SpectrumPen = FrozenPen(Frozen(0x9F, 0xDC, 0xFF), 1.2);
    private static readonly Pen PeakPen = FrozenPen(Frozen(0xFF, 0xFF, 0xFF, 0x70), 1);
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
