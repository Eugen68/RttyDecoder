namespace RttyDecoder.Core.Skimmer;

/// <summary>Cum se muta DX-ul in split de la un QSO la altul (dupa unde au dat apelantii 599).</summary>
public enum PileupPattern
{
    /// <summary>Prea putine 599 ca sa se vada un tipar.</summary>
    Unknown,
    /// <summary>Asculta pe aceeasi frecventa.</summary>
    Fixed,
    /// <summary>Urca cu un pas dupa fiecare QSO (la capat sare inapoi jos).</summary>
    StepUp,
    /// <summary>Coboara cu un pas dupa fiecare QSO (la capat sare inapoi sus).</summary>
    StepDown,
    /// <summary>Urca si coboara intre doua capete.</summary>
    ZigZag,
    /// <summary>Fara regula: oriunde in zona.</summary>
    Random,
}

/// <summary>Un 599 dat de un apelant de deasupra DX-ului: acolo asculta DX-ul in acel moment.</summary>
public readonly record struct PileupReport(long MarkHz, DateTime Utc, string Call);

/// <summary>Ce stie urmaritorul acum (pentru fereastra skimmer-ului si jurnal).</summary>
public sealed record PileupState(
    long DxMarkHz,
    string DxCall,
    long LowHz,
    long HighHz,
    bool Narrow,
    PileupPattern Pattern,
    long? LastHz,
    long? NextHz,
    double StepHz,
    IReadOnlyList<PileupReport> Reports)
{
    /// <summary>
    /// Unde e bine sa emiti (Mark-ul pe RF; null fara niciun 599): la tiparul fix putin alaturi de grămada de pe
    /// frecventa ascultata (<see cref="PileupTracker.BesideHz"/>), la urca / coboara / zigzag unde va asculta DX-ul
    /// la urmatorul QSO, altfel unde a ascultat ultima oara.
    /// </summary>
    public long? SuggestHz => LastHz is not { } last ? null
        : Pattern == PileupPattern.Fixed ? last + (long)PileupTracker.BesideHz
        : NextHz ?? last;
}

/// <summary>
/// Modul Pile Up: un DX lucreaza split si asculta deasupra lui. Apelantul lucrat raspunde cu 599 de pe frecventa lui,
/// deci fiecare 599 de deasupra DX-ului arata unde asculta DX-ul in acel moment.
/// <list type="bullet">
/// <item>Intai se cauta pe toata zona: de la <see cref="BelowHz"/> sub DX pana la <see cref="SearchUpHz"/> deasupra.</item>
/// <item>Dupa <see cref="NarrowAfter"/> apelanti cu 599, fereastra se strange in jurul lor (cel putin
/// <see cref="MinWidthHz"/>), cu mai mult loc in directia in care se muta DX-ul.</item>
/// <item>Fara 599 cat ar tine <see cref="MissedQsos"/> QSO-uri ale DX-ului (cel mult <see cref="ResetSeconds"/>) se
/// cauta din nou pe toata zona.</item>
/// <item>DX-ul insusi (±<see cref="DxGuardHz"/>) e mereu in fereastra.</item>
/// </list>
/// Frecventele sunt Mark-ul pe RF, in Hz, ca la statiile skimmer-ului. Sigur pentru mai multe fire.
/// </summary>
public sealed class PileupTracker
{
    /// <summary>Cat sub DX se cauta (DX-ul insusi si un apelant usor dezacordat).</summary>
    public const double BelowHz = 200;
    /// <summary>Cat deasupra DX-ului se cauta 599 pana se gaseste zona.</summary>
    public const double SearchUpHz = 5000;
    /// <summary>In jurul DX-ului: nu e apelant (e chiar DX-ul care da raportul).</summary>
    public const double DxGuardHz = 200;
    /// <summary>Un apelant e macar atat deasupra DX-ului.</summary>
    public const double MinCallerHz = 300;
    /// <summary>Dupa cati apelanti cu 599 se strange fereastra.</summary>
    public const int NarrowAfter = 3;
    /// <summary>Marginea ferestrei stranse in jurul ultimelor 599.</summary>
    public const double MarginHz = 500;
    /// <summary>Latimea minima a ferestrei stranse.</summary>
    public const double MinWidthHz = 1000;
    /// <summary>Fara 599 atatea secunde: inapoi la cautarea pe toata zona.</summary>
    public const double ResetSeconds = 60;
    /// <summary>Acelasi 599 (repetat in aceeasi emisie, sau decodat de doua ori) daca e atat de aproape...</summary>
    public const double SameReportHz = 80;
    /// <summary>...si la cel mult atatea secunde.</summary>
    public const double SameReportSeconds = 10;
    /// <summary>Sub atat DX-ul n-a mutat frecventa de ascultare (apelantii nu sunt exact unde asculta el).</summary>
    public const double SameHz = 150;
    /// <summary>Cate 599 se pastreaza (si se folosesc pentru tipar).</summary>
    public const int Keep = 8;
    /// <summary>Din cate ultime 599 se strange fereastra.</summary>
    public const int WindowReports = 4;
    /// <summary>
    /// La tiparul fix: cat de alaturi de frecventa ascultata se recomanda emisia - acolo cheama toti, iar filtrul
    /// DX-ului (250-300 Hz) prinde si putin alaturi, unde apelantul se aude mai curat.
    /// </summary>
    public const double BesideHz = 60;

    private readonly object _lock = new();
    private readonly List<PileupReport> _reports = new();
    private (PileupPattern Pattern, long From, long To)? _jump;   // ultima intoarcere vazuta (tine si dupa ce 599-urile ies din lista)
    private DateTime _since;   // de cand se numara apelantii pentru strangere (porneste, sau ultima revenire la zona toata)

    public PileupTracker(long dxMarkHz, string dxCall, DateTime startUtc)
    {
        DxMarkHz = dxMarkHz;
        DxCall = dxCall ?? "";
        _since = startUtc;
    }

    public long DxMarkHz { get; }
    public string DxCall { get; }

    /// <summary>
    /// Raport RST dat in RTTY de un apelant: 599 / 5x9 si 5NN, plus formele stricate obisnuite: TOO (FIGS pierdut:
    /// 5 = T, 9 = O) si 5995 (599 lipit de un 5 din numar).
    /// </summary>
    public static bool IsReport(string w) =>
        w == "5NN" || w == "TOO" || w == "5995" ||
        w.Length == 3 && w[0] == '5' && w[2] == '9' && w[1] is >= '1' and <= '9';

    /// <summary>Zona toata: de sub DX pana la <see cref="SearchUpHz"/> deasupra.</summary>
    public (long Low, long High) Wide => (DxMarkHz - (long)BelowHz, DxMarkHz + (long)SearchUpHz);

    /// <summary>
    /// Un 599 auzit pe <paramref name="markHz"/>. False daca nu e al unui apelant (prea aproape de DX, in afara zonei)
    /// sau e acelasi 599 inca o data.
    /// </summary>
    public bool Report(long markHz, DateTime utc, string? call = null)
    {
        double up = markHz - DxMarkHz;
        if (up < MinCallerHz || up > SearchUpHz) return false;
        if (DxCall.Length > 0 && string.Equals(call, DxCall, StringComparison.OrdinalIgnoreCase)) return false;   // DX-ul, oriunde ar fi decodat
        lock (_lock)
        {
            Expire(utc);
            if (_reports.Any(r => Math.Abs(r.MarkHz - markHz) <= SameReportHz && (utc - r.Utc).TotalSeconds <= SameReportSeconds))
                return false;
            _reports.Add(new PileupReport(markHz, utc, call ?? ""));
            // intoarcerea se tine minte acum: 599-urile ei ies curand din lista
            var (pattern, step) = Classify(_reports);
            if (pattern is PileupPattern.StepUp or PileupPattern.StepDown && Jump(_reports, pattern, step) is { } j)
                _jump = (pattern, j.From, j.To);
            if (_reports.Count > Keep) _reports.RemoveAt(0);
            return true;
        }
    }

    /// <summary>Totul de la capat: cautare pe toata zona.</summary>
    public void Reset(DateTime utc)
    {
        lock (_lock) { _reports.Clear(); _jump = null; _since = utc; }
    }

    /// <summary>Mark-ul e in fereastra decodata acum (DX-ul mereu).</summary>
    public bool Contains(long markHz, DateTime utc)
    {
        if (Math.Abs(markHz - DxMarkHz) <= DxGuardHz) return true;
        var (lo, hi) = Window(utc);
        return markHz >= lo && markHz <= hi;
    }

    /// <summary>Fereastra decodata acum: zona toata, sau stransa dupa <see cref="NarrowAfter"/> apelanti.</summary>
    public (long Low, long High) Window(DateTime utc)
    {
        var s = State(utc);
        return (s.LowHz, s.HighHz);
    }

    public PileupState State(DateTime utc)
    {
        lock (_lock)
        {
            Expire(utc);
            var recent = _reports.Where(r => r.Utc >= _since).ToList();
            var (pattern, step) = Classify(recent);
            long? last = recent.Count > 0 ? recent[^1].MarkHz : null;
            long? next = Predict(recent, pattern, step);
            var (lo, hi) = Wide;
            bool narrow = recent.Count >= NarrowAfter;
            if (narrow)
            {
                var use = recent.Skip(Math.Max(0, recent.Count - WindowReports)).Select(r => (double)r.MarkHz).ToList();
                if (next is { } n) use.Add(n);
                double a = use.Min() - MarginHz, b = use.Max() + MarginHz;
                // mai mult loc in directia in care merge DX-ul
                if (pattern == PileupPattern.StepUp) b += step;
                else if (pattern == PileupPattern.StepDown) a -= step;
                // a mai sarit o data de la un capat la celalalt: aproape de capat, si capatul celalalt in fereastra
                if (next is { } nx && _jump is { } jump && jump.Pattern == pattern)
                {
                    var (_, from, to) = jump;
                    if (pattern == PileupPattern.StepUp && nx >= from - step / 2) a = Math.Min(a, to - MarginHz);
                    if (pattern == PileupPattern.StepDown && nx <= from + step / 2) b = Math.Max(b, to + MarginHz);
                }
                else if (pattern is PileupPattern.ZigZag or PileupPattern.Random) { a -= step / 2; b += step / 2; }
                if (b - a < MinWidthHz) { double c = (a + b) / 2; a = c - MinWidthHz / 2; b = c + MinWidthHz / 2; }
                lo = Math.Max(lo, (long)Math.Floor(a));
                hi = Math.Min(hi, (long)Math.Ceiling(b));
            }
            return new PileupState(DxMarkHz, DxCall, lo, hi, narrow, pattern, last, next, step, _reports.ToList());
        }
    }

    /// <summary>Fara 599 de <see cref="ResetSeconds"/>: inapoi la zona toata (sub lacat).</summary>
    private void Expire(DateTime utc)
    {
        var lastUtc = _reports.Count > 0 ? _reports[^1].Utc : _since;
        double limit = ResetAfter(_reports.Where(r => r.Utc >= _since).ToList());
        if ((utc - lastUtc).TotalSeconds <= limit || (utc - _since).TotalSeconds <= limit) return;
        _since = utc;
    }

    /// <summary>Cate QSO-uri la rand fara 599 (DX-ul a sarit in alta parte) aduc inapoi cautarea pe toata zona.</summary>
    public const int MissedQsos = 2;

    /// <summary>Cel mai repede se revine la zona toata dupa atatea secunde fara 599.</summary>
    public const double MinResetSeconds = 30;

    /// <summary>
    /// Dupa cate secunde fara 599 se cauta iar pe toata zona: dupa <see cref="MissedQsos"/> QSO-uri ratate la ritmul
    /// DX-ului (intervalul tipic dintre 599), intre <see cref="MinResetSeconds"/> si <see cref="ResetSeconds"/>.
    /// </summary>
    internal static double ResetAfter(IReadOnlyList<PileupReport> recent)
    {
        if (recent.Count < NarrowAfter) return ResetSeconds;
        var gaps = new List<double>();
        for (int i = 1; i < recent.Count; i++) gaps.Add((recent[i].Utc - recent[i - 1].Utc).TotalSeconds);
        // al doilea QSO ratat: 599-ul lui ar fi venit la ~2 intervale dupa ultimul; un sfert de interval rezerva
        return Math.Clamp((MissedQsos + 0.25) * Median(gaps), MinResetSeconds, ResetSeconds);
    }

    /// <summary>
    /// Tiparul din ultimele 599 (in ordinea timpului) si pasul tipic (mediana mutarilor, Hz).
    /// O singura saritura mare in sens invers e intoarcerea la capatul zonei, nu schimbarea sensului.
    /// </summary>
    internal static (PileupPattern Pattern, double StepHz) Classify(IReadOnlyList<PileupReport> reports)
    {
        if (reports.Count < NarrowAfter) return (PileupPattern.Unknown, 0);
        var moves = new List<double>();
        for (int i = 1; i < reports.Count; i++)
        {
            double d = reports[i].MarkHz - reports[i - 1].MarkHz;
            if (Math.Abs(d) > SameHz) moves.Add(d);
        }
        if (moves.Count == 0) return (PileupPattern.Fixed, 0);
        double step = Median(moves.Select(Math.Abs));
        if (moves.Count == 1) return (moves[0] > 0 ? PileupPattern.StepUp : PileupPattern.StepDown, step);

        int ups = moves.Count(m => m > 0), downs = moves.Count - ups;
        // intoarcerea: o saritura in sens invers, mult mai mare decat pasul
        if (downs == 1 && ups >= 2 && -moves.Min() > 2 * Median(moves.Where(m => m > 0))) return (PileupPattern.StepUp, Median(moves.Where(m => m > 0)));
        if (ups == 1 && downs >= 2 && moves.Max() > 2 * Median(moves.Where(m => m < 0).Select(Math.Abs))) return (PileupPattern.StepDown, Median(moves.Where(m => m < 0).Select(Math.Abs)));
        if (downs == 0) return (PileupPattern.StepUp, step);
        if (ups == 0) return (PileupPattern.StepDown, step);

        // zigzag: pasi asemanatori, cu putine schimbari de sens (cate o data la fiecare capat)
        double max = moves.Max(Math.Abs), min = moves.Min(Math.Abs);
        int turns = 0;
        for (int i = 1; i < moves.Count; i++) if (Math.Sign(moves[i]) != Math.Sign(moves[i - 1])) turns++;
        if (max <= 2.5 * min && turns <= (moves.Count + 1) / 2) return (PileupPattern.ZigZag, step);
        return (PileupPattern.Random, step);
    }

    /// <summary>
    /// Ultima intoarcere vazuta la urca / coboara: de unde (capatul la care a ajuns) si unde a sarit (null daca n-a
    /// sarit inca). Din toate 599-urile pastrate, si cele de dinainte de o revenire la zona toata.
    /// </summary>
    internal static (long From, long To)? Jump(IReadOnlyList<PileupReport> reports, PileupPattern pattern, double step)
    {
        if (step <= 0) return null;
        for (int i = reports.Count - 1; i > 0; i--)
        {
            long d = reports[i].MarkHz - reports[i - 1].MarkHz;
            if (pattern == PileupPattern.StepUp && d < -2 * step || pattern == PileupPattern.StepDown && d > 2 * step)
                return (reports[i - 1].MarkHz, reports[i].MarkHz);
        }
        return null;
    }

    /// <summary>Unde va asculta DX-ul la urmatorul QSO (null la tipar necunoscut sau aleator).</summary>
    internal static long? Predict(IReadOnlyList<PileupReport> reports, PileupPattern pattern, double step)
    {
        if (reports.Count == 0) return null;
        long last = reports[^1].MarkHz;
        switch (pattern)
        {
            case PileupPattern.Fixed: return last;
            case PileupPattern.StepUp: return last + (long)Math.Round(step);
            case PileupPattern.StepDown: return last - (long)Math.Round(step);
            case PileupPattern.ZigZag:
            {
                long dir = 0;
                for (int i = reports.Count - 1; i > 0 && dir == 0; i--)
                {
                    long d = reports[i].MarkHz - reports[i - 1].MarkHz;
                    if (Math.Abs(d) > SameHz) dir = Math.Sign(d);
                }
                long next = last + dir * (long)Math.Round(step);
                long lo = reports.Min(r => r.MarkHz), hi = reports.Max(r => r.MarkHz);
                // dincolo de ce s-a vazut pana acum: probabil se intoarce
                if (hi - lo > 2 * step && (next > hi + step / 2 || next < lo - step / 2)) next = last - dir * (long)Math.Round(step);
                return next;
            }
            default: return null;
        }
    }

    private static double Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToList();
        if (v.Count == 0) return 0;
        return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }

    /// <summary>Numele tiparului, pentru mesaje.</summary>
    public static string Name(PileupPattern p) => p switch
    {
        PileupPattern.Fixed => "fix",
        PileupPattern.StepUp => "urca",
        PileupPattern.StepDown => "coboara",
        PileupPattern.ZigZag => "zigzag",
        PileupPattern.Random => "aleator",
        _ => "necunoscut",
    };
}
