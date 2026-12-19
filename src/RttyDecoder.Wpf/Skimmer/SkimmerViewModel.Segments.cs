using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Segmentele RTTY editabile: EDITEAZA SEGMENTE, apoi marginile (sau bara verde de pe scara) trase cu mouse-ul pe banda,
/// SALVEAZA. IMPLICIT revine la segmentele implicite (<see cref="RttyBandPlan.Segments"/>), RENUNTA pastreaza cele salvate.
/// </summary>
public sealed partial class SkimmerViewModel
{
    // planul folosit la cautare: tablou nou la fiecare salvare (firul skimmer-ului il citeste fara lock)
    private RttySegment[] _plan;
    private List<RttySegment>? _draft;

    /// <summary>Mark-ul e intr-un segment salvat (filtrul skimmer-ului cu "doar segmente RTTY").</summary>
    private bool InPlan(long markHz) => RttyBandPlan.Contains(Volatile.Read(ref _plan), markHz);

    private static RttySegment[] PlanOf(IReadOnlyList<RttySegment>? saved) =>
        saved is { Count: > 0 } && saved.All(s => s.LowHz > 0 && s.HighHz - s.LowHz >= RttyBandPlan.MinWidthHz)
            ? saved.OrderBy(s => s.LowHz).ToArray()
            : RttyBandPlan.Segments.ToArray();

    /// <summary>Segmentele salvate (implicite sau modificate).</summary>
    public IReadOnlyList<RttySegment> Segments => Volatile.Read(ref _plan);

    /// <summary>Segmentele sunt cele implicite.</summary>
    public bool SegmentsAreDefault => SamePlan(Segments, RttyBandPlan.Segments);

    /// <summary>Se editeaza segmentele pe banda.</summary>
    public bool EditingSegments => _draft != null;

    /// <summary>Segmentele aratate pe banda: in editare cele trase cu mouse-ul (nesalvate inca).</summary>
    public IReadOnlyList<RttySegment> ShownSegments => _draft ?? (IReadOnlyList<RttySegment>)Segments;

    /// <summary>Segmentele trase si nesalvate difera de cele salvate.</summary>
    public bool SegmentsDirty => _draft != null && !SamePlan(_draft, Segments);

    public void BeginSegmentEdit()
    {
        if (_draft != null) return;
        _draft = Segments.ToList();
        Message = "Segmente: trage de marginile lor pe banda (sau de bara verde de pe scara, ca sa muti tot segmentul), apoi SALVEAZA.";
        NotifySegments();
    }

    /// <summary>Marginea de jos sau de sus a segmentului <paramref name="index"/> trasa la Mark-ul <paramref name="markHz"/>.</summary>
    public void ResizeSegment(int index, bool lowEdge, long markHz)
    {
        if (_draft == null || index < 0 || index >= _draft.Count) return;
        _draft[index] = RttyBandPlan.Resize(_draft, index, lowEdge, markHz);
        NotifySegments();
    }

    /// <summary>Segmentul <paramref name="index"/> mutat intreg, la <paramref name="lowHz"/> (latimea ramane).</summary>
    public void MoveSegment(int index, long lowHz)
    {
        if (_draft == null || index < 0 || index >= _draft.Count) return;
        _draft[index] = RttyBandPlan.Move(_draft, index, lowHz - _draft[index].LowHz);
        NotifySegments();
    }

    /// <summary>Segmentele implicite (in editare; raman dupa SALVEAZA).</summary>
    public void DefaultSegments()
    {
        _draft = RttyBandPlan.Segments.ToList();
        Message = "Segmente: cele implicite. SALVEAZA ca sa ramana.";
        NotifySegments();
    }

    public void SaveSegments()
    {
        if (_draft == null) return;
        var plan = _draft.OrderBy(s => s.LowHz).ToArray();
        _draft = null;
        Settings.Segments = SamePlan(plan, RttyBandPlan.Segments) ? null : plan.ToList();
        Volatile.Write(ref _plan, plan);
        Journal("SEGMENTE", SegmentsAreDefault ? "implicite" : string.Join(", ", plan.Select(s => $"{s.LowHz / 1000.0:0.0}-{s.HighHz / 1000.0:0.0}")));
        if (_skimmer != null && Settings.BandPlanOnly && !PileupOn)
        {
            ApplyFilterZones();
            _skimmer.RemoveOutsideAllowed("in afara segmentelor RTTY salvate");
            SyncRows();
        }
        _checkedCenter = 0;
        CheckBandPlan();
        Message = SegmentsAreDefault ? "Segmente salvate: cele implicite." : "Segmente salvate. IMPLICIT revine oricand la cele implicite.";
        SegmentsSaved?.Invoke();
        NotifySegments();
    }

    public void CancelSegmentEdit()
    {
        if (_draft == null) return;
        _draft = null;
        Message = "Segmente: modificarile nesalvate au fost renuntate.";
        NotifySegments();
    }

    /// <summary>Segmentele s-au salvat (gazda scrie setarile).</summary>
    public event Action? SegmentsSaved;

    private void NotifySegments()
    {
        OnPropertyChanged(nameof(EditingSegments));
        OnPropertyChanged(nameof(ShownSegments));
        OnPropertyChanged(nameof(SegmentsDirty));
        OnPropertyChanged(nameof(SegmentsAreDefault));
        OnPropertyChanged(nameof(SegmentsToolTip));
    }

    /// <summary>Tooltip-ul bifei "doar segmente RTTY": segmentele salvate acum.</summary>
    public string SegmentsToolTip =>
        "Cauta statii doar in segmentele RTTY (Mark-ul)" + (SegmentsAreDefault ? "" : ", modificate") + ": " +
        string.Join(", ", Segments.Select(s => $"{s.LowHz / 1e6:0.0000}-{s.HighHz / 1e6:0.0000}")) +
        " MHz. Lista ramane cand bifezi sau debifezi; bifat pleaca doar statiile din afara segmentelor.";

    private static bool SamePlan(IReadOnlyList<RttySegment> a, IReadOnlyList<RttySegment> b) =>
        a.Count == b.Count && a.OrderBy(s => s.LowHz).Zip(b.OrderBy(s => s.LowHz)).All(p => p.First.LowHz == p.Second.LowHz && p.First.HighHz == p.Second.HighHz);
}
