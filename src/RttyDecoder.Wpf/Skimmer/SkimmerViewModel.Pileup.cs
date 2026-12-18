using HamCallsign;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Modul Pile Up: un DX lucreaza split. Skimmer-ul decodeaza doar zona de deasupra DX-ului, urmareste 599-urile
/// apelantilor (acolo asculta DX-ul) si strange fereastra in jurul lor (<see cref="PileupTracker"/>).
/// </summary>
public sealed partial class SkimmerViewModel
{
    private PileupTracker? _pileup;
    private PileupState? _pileupState;
    private readonly Dictionary<int, DateTime> _pileupSeen = new();
    private readonly Dictionary<int, string> _pileupText = new();   // textul statiei la raportul ei de dinainte
    private string _pileupKey = "";

    /// <summary>Ceasul (testele il inlocuiesc).</summary>
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    /// <summary>Modul Pile Up e pornit.</summary>
    public bool PileupOn => _pileup != null;

    /// <summary>Ce stie urmaritorul acum (pentru banda); null cu modul oprit.</summary>
    public PileupState? Pileup => _pileupState;

    /// <summary>Randul e DX-ul modului Pile Up (pe frecventa lui sau cu indicativul lui).</summary>
    internal bool IsPileupDx(SkimmerRow r) => _pileup is { } p &&
        (Math.Abs(r.MarkHz - p.DxMarkHz) <= PileupTracker.DxGuardHz || p.DxCall.Length > 0 && r.Call == p.DxCall);

    /// <summary>Unde e bine sa emiti acum (Mark-ul pe RF; null fara niciun 599).</summary>
    public long? PileupSuggestHz => _pileupState?.SuggestHz;

    /// <summary>Butonul VFO-B: frecventa recomandata (Mark), sau doar "VFO-B" cat inca nu se stie.</summary>
    public string VfoBText => PileupSuggestHz is { } s ? $"VFO-B \u2192 {Khz(s)}" : "VFO-B";

    /// <summary>VFO-B (emisia la split) pe frecventa recomandata. True daca s-a trimis statiei.</summary>
    public bool SetVfoBToSuggest()
    {
        if (_pileup == null) { Message = "VFO-B: porneste intai PILE UP."; return false; }
        if (PileupSuggestHz is not { } mark) { Message = "VFO-B: inca n-a dat nimeni 599 - nu se stie unde asculta DX-ul."; return false; }
        if (_host.SetVfoB(mark) is not { } dial)
        {
            Message = "VFO-B: doar cu statia conectata si decodorul acordat.";
            return false;
        }
        Message = $"VFO-B pe {Khz(dial)}: emisia cu Mark-ul pe {Khz(mark)}" +
                  (_host.RigState.Split ? "." : " - porneste SPLIT pe statie.");
        Journal("PILEUP", $"VFO-B pe {Khz(dial)} (Mark {Khz(mark)}, {PileupTracker.Name(_pileupState!.Pattern)})");
        return true;
    }

    public string PileupButtonText => _pileup is { } p ? "■ PILE UP " + DxName(p) : "PILE UP";

    private static string DxName(PileupTracker p) => p.DxCall.Length > 0 ? p.DxCall : (p.DxMarkHz / 1000.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Porneste modul Pile Up pe <paramref name="dx"/>; fara rand: statia pe care e acordat decodorul, apoi Mark-ul
    /// decodorului. True daca a pornit.
    /// </summary>
    public bool StartPileup(SkimmerRow? dx)
    {
        if (_skimmer == null) { Message = "Pile Up: porneste intai skimmer-ul."; return false; }
        var row = dx ?? Rows.FirstOrDefault(r => r.Tuning == SkimmerTuning.Exact);
        long mark;
        string call;
        if (row != null) { mark = row.MarkHz; call = row.Call; }
        else if (_host.DecoderMarkRfHz is { } m && Math.Abs(m - CenterHz) < SampleRate / 2.0) { mark = (long)Math.Round(m); call = ""; }
        else
        {
            Message = "Pile Up: alege DX-ul in lista (click pe randul lui) sau fa QSY pe el, apoi PILE UP.";
            return false;
        }
        var now = Clock();
        _pileup = new PileupTracker(mark, call, now);
        _pileupSeen.Clear();
        _pileupText.Clear();
        foreach (var r in Rows)   // rapoartele de dinainte nu conteaza
        {
            _pileupSeen[r.Id] = r.LastReportUtc;
            _pileupText[r.Id] = r.Station.Text;
        }
        _pileupState = null;
        _pileupKey = "";
        ApplyFilterZones();
        var (lo, hi) = _pileup.Wide;
        Journal("PILEUP", $"pornit: DX {DxName(_pileup)} pe {Khz(mark)}, caut 599 intre {Khz(lo)} si {Khz(hi)}");
        UpdatePileup();
        OnPropertyChanged(nameof(PileupOn));
        OnPropertyChanged(nameof(PileupButtonText));
        return true;
    }

    public void StopPileup() => StopPileup("oprit");

    private void StopPileup(string why)
    {
        if (_pileup == null) return;
        Journal("PILEUP", $"{why}: DX {DxName(_pileup)}");
        _pileup = null;
        _pileupState = null;
        _pileupSeen.Clear();
        _pileupText.Clear();
        ApplyFilterZones();
        Message = $"Pile Up {why}: skimmer-ul cauta din nou pe toata banda.";
        OnPropertyChanged(nameof(PileupOn));
        OnPropertyChanged(nameof(PileupButtonText));
        OnPropertyChanged(nameof(Pileup));
        OnPropertyChanged(nameof(VfoBText));
    }

    public void TogglePileup(SkimmerRow? dx)
    {
        if (_pileup != null) StopPileup();
        else StartPileup(dx);
    }

    /// <summary>
    /// Unde cauta skimmer-ul: cu Pile Up doar fereastra (DX-ul si zona de deasupra lui, si in afara segmentelor RTTY:
    /// apelantii depasesc des segmentul), decodata imediat; altfel segmentele RTTY sau toata banda.
    /// </summary>
    private void ApplyFilterZones()
    {
        if (_skimmer is not { } k) return;
        if (_pileup is { } p)
        {
            var clock = Clock;
            Func<long, bool> inside = m => p.Contains(m, clock());
            k.Allowed = inside;
            k.Focus = inside;
        }
        else
        {
            k.Allowed = Settings.BandPlanOnly ? RttyBandPlan.Contains : null;
            k.Focus = null;
        }
    }

    /// <summary>
    /// Rapoartele noi (599 / 5NN) din lista ajung la urmaritor; mesajul si jurnalul cand se schimba ceva.
    /// True daca s-a schimbat starea (banda se redeseneaza).
    /// </summary>
    internal bool UpdatePileup()
    {
        if (_pileup is not { } p) return false;
        foreach (var r in Rows)
        {
            // textul de dinainte de pauza e al altei emisii (alt apelant, poate, revenit pe acelasi rand)
            if (r.Station.Idle) _pileupText[r.Id] = r.Station.Text;
            if (r.LastReportUtc == default || IsPileupDx(r)) continue;
            if (_pileupSeen.TryGetValue(r.Id, out var seen) && seen == r.LastReportUtc) continue;
            _pileupSeen[r.Id] = r.LastReportUtc;
            string text = r.Station.Text;
            string call = ReportCall(SkimmerRow.NewPart(_pileupText.GetValueOrDefault(r.Id) ?? "", text), p.DxCall);
            _pileupText[r.Id] = text;
            if (p.Report(r.MarkHz, r.LastReportUtc, call))
                Journal("PILEUP", $"599 de la {(call.Length > 0 ? call : "?")} pe {Khz(r.MarkHz)} (DX +{(r.MarkHz - p.DxMarkHz) / 1000.0:0.00} kHz)");
        }
        var s = p.State(Clock());
        string key = $"{s.Narrow}|{s.Pattern}|{s.LowHz}|{s.HighHz}|{s.NextHz}|{s.LastHz}|{s.Reports.Count}";
        if (key == _pileupKey) { _pileupState = s; return false; }
        var old = _pileupState;
        _pileupKey = key;
        _pileupState = s;
        if (old != null && old.Narrow != s.Narrow)
            Journal("PILEUP", s.Narrow
                ? $"fereastra stransa la {Khz(s.LowHz)} - {Khz(s.HighHz)} dupa {PileupTracker.NarrowAfter} apelanti cu 599"
                : $"fara 599 de {PileupTracker.MissedQsos} QSO-uri: caut din nou intre {Khz(s.LowHz)} si {Khz(s.HighHz)}");
        if (old != null && old.Pattern != s.Pattern && s.Pattern != PileupPattern.Unknown)
            Journal("PILEUP", $"tipar {PileupTracker.Name(s.Pattern)}" + (s.StepHz > 0 ? $", pas {s.StepHz:0} Hz" : "") +
                              (s.NextHz is { } n ? $", urmatorul ~{Khz(n)}" : ""));
        Message = PileupSummary(s);
        OnPropertyChanged(nameof(Pileup));
        OnPropertyChanged(nameof(VfoBText));
        return true;
    }

    /// <summary>
    /// Cine a dat 599: indicativul din textul venit de la raportul de dinainte al aceleiasi statii ("M0NIE M0NIE" ...
    /// "TU 599 012 012"), nu indicativul randului - la DX-ul care asculta pe loc, toti apelantii lucrati vin pe
    /// aceeasi frecventa, deci pe acelasi rand. "" daca nu se vede (nici DX-ul, nici indicativul propriu).
    /// </summary>
    internal string ReportCall(string recent, string dxCall)
    {
        // apelantul isi repeta indicativul ("M0NIE M0NIE"); coada emisiei de dinainte ("021 F5JVP") il are o data.
        // Cel mai repetat, la egalitate cel mai recent; un indicativ cunoscut nu bate unul repetat.
        string best = "";
        int bestCount = 0, bestLast = -1;
        var seen = new Dictionary<string, (int Count, int Last)>(StringComparer.Ordinal);
        var words = SkimmerCalls.Words(recent);
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            if (w.Length < 3 || w == dxCall || w == MyCall || PileupTracker.IsReport(w)) continue;
            CallsignMatch? m;
            try { m = _host.Recognize(w); }
            catch (Exception) { continue; }
            if (m == null || m.Status == CallsignStatus.Own || m.Length < w.Length - 2) continue;
            string call = m.Callsign.Full;
            if (call == dxCall) continue;
            var (count, _) = seen.GetValueOrDefault(call);
            seen[call] = (count + 1, i);
        }
        foreach (var (call, (count, last)) in seen)
            if (count > bestCount || count == bestCount && last > bestLast) { best = call; bestCount = count; bestLast = last; }
        return best;
    }

    /// <summary>Mesajul de jos: unde asculta DX-ul, tiparul, urmatoarea frecventa, fereastra.</summary>
    internal static string PileupSummary(PileupState s)
    {
        string dx = s.DxCall.Length > 0 ? s.DxCall : Khz(s.DxMarkHz);
        if (s.LastHz is not { } last)
            return $"Pile Up {dx}: caut 599 intre {Khz(s.LowHz)} si {Khz(s.HighHz)} kHz (DX -0,2 ... +5 kHz).";
        string pattern = s.Pattern == PileupPattern.Unknown ? "" :
            $" · {PileupTracker.Name(s.Pattern)}" + (s.StepHz > 0 && s.Pattern != PileupPattern.Fixed ? $" {s.StepHz:0} Hz" : "");
        string next = s.NextHz is { } n && n != last ? $" · urmatorul ~{Khz(n)}" : "";
        string window = s.Narrow ? $" · fereastra {Khz(s.LowHz)}-{Khz(s.HighHz)}" : $" · caut pe toata zona ({s.Reports.Count} apelanti)";
        return $"Pile Up {dx}: asculta ~{Khz(last)} (+{(last - s.DxMarkHz) / 1000.0:0.00} kHz){pattern}{next}{window}";
    }
}
