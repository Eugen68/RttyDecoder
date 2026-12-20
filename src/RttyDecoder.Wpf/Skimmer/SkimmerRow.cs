using System.Globalization;
using HamCallsign;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>Cat de aproape e decodorul principal de o statie din skimmer.</summary>
public enum SkimmerTuning
{
    None,
    /// <summary>Sub 50 Hz: aproape, dar nu pe frecventa lui.</summary>
    Near,
    /// <summary>Sub 15 Hz: decodorul (si emisia FSK) pe frecventa lui.</summary>
    Exact,
}

/// <summary>O statie din lista skimmer-ului.</summary>
public sealed class SkimmerRow : ObservableObject
{
    public const double ExactHz = 15, NearHz = 50;

    internal SkimmerRow(SkimmerStation station) { Station = station; }

    internal SkimmerStation Station { get; }

    public int Id => Station.Id;

    private long _markHz;
    /// <summary>Frecventa RF a Mark-ului (tonul de sus).</summary>
    public long MarkHz { get => _markHz; private set { if (Set(ref _markHz, value)) OnPropertyChanged(nameof(FrequencyText)); } }

    /// <summary>kHz cu 10 Hz: "14083.27".</summary>
    public string FrequencyText => (MarkHz / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);

    private double _snrDb;
    public double SnrDb { get => _snrDb; private set => Set(ref _snrDb, value); }

    private DateTime _lastSeenUtc;
    public DateTime LastSeenUtc { get => _lastSeenUtc; private set => Set(ref _lastSeenUtc, value); }

    private string _call = "";
    /// <summary>Indicativul statiei (din textul ei), sau gol pana apare.</summary>
    public string Call { get => _call; private set => Set(ref _call, value); }

    public Callsign? Callsign { get; private set; }

    private readonly RunnerCall _runner = new();

    private RunnerCallLevel _callLevel;
    /// <summary>
    /// Cat de sigur e indicativul: candidat (doar "TU X CQ", gri), nesigur (un CQ, necunoscut), sigur (se spoteaza).
    /// </summary>
    public RunnerCallLevel CallLevel
    {
        get => _callLevel;
        private set { if (Set(ref _callLevel, value)) OnPropertyChanged(nameof(IsCandidate)); }
    }

    /// <summary>Indicativ doar din "TU X CQ / TEST", inca fara CQ: gri.</summary>
    public bool IsCandidate => CallLevel == RunnerCallLevel.Candidate;

    private bool _isConfirmed;
    /// <summary>Indicativ cunoscut (MASTER.SCP / LoTW): verde; altfel galben.</summary>
    public bool IsConfirmed { get => _isConfirmed; private set => Set(ref _isConfirmed, value); }

    private string _country = "";
    public string Country { get => _country; private set => Set(ref _country, value); }

    private string _prefix = "";
    /// <summary>Prefixul scurt al tarii (DL, I, G, K); numele intreg e in tooltip.</summary>
    public string Prefix { get => _prefix; private set => Set(ref _prefix, value); }

    private string _place = "";
    /// <summary>Continent si zone pentru tooltip: "EU · CQ 15 · ITU 28".</summary>
    public string Place { get => _place; private set => Set(ref _place, value); }

    private int _reportMark;
    /// <summary>Sageata 5NN: 1 = ultima statie care a dat un raport (rosu), 2 = penultima (portocaliu), 0 = niciuna.</summary>
    public int ReportMark { get => _reportMark; internal set => Set(ref _reportMark, value); }

    /// <summary>Ultima oara cand in textul nou al statiei a aparut un raport (599, 5NN, 579...).</summary>
    public DateTime LastReportUtc { get; internal set; }

    private string _seenText = "";

    private bool _isCq;
    /// <summary>Cheama CQ acum (in ultimul text).</summary>
    public bool IsCq { get => _isCq; private set => Set(ref _isCq, value); }

    private bool _decoding;
    public bool Decoding { get => _decoding; private set => Set(ref _decoding, value); }

    private bool _filtered;
    /// <summary>Ascunsa de filtrele listei (doar CQ / doar noi / doar multiplicatori): nici in lista, nici eticheta pe banda.</summary>
    public bool Filtered { get => _filtered; internal set => Set(ref _filtered, value); }

    private bool _idle;
    /// <summary>In pauza: n-a mai emis de cateva secunde; ramane in lista (gri) cu textul, se reia daca revine.</summary>
    public bool Idle { get => _idle; private set => Set(ref _idle, value); }

    private string _text = "";
    /// <summary>Ultimul text decodat, pe un singur rand.</summary>
    public string Text { get => _text; private set => Set(ref _text, value); }

    private string _provisional = "";

    /// <summary>Textul inca neconfirmat de DeepRTTY (gri, dupa <see cref="Text"/>); se inlocuieste la fiecare pas.</summary>
    public string Provisional { get => _provisional; private set => Set(ref _provisional, value); }

    private ContestCallState _contestState;
    public ContestCallState ContestState { get => _contestState; internal set => Set(ref _contestState, value); }

    private SkimmerTuning _tuning;
    public SkimmerTuning Tuning { get => _tuning; private set => Set(ref _tuning, value); }

    private int _charCount = -1;

    /// <summary>Textul cat incape intr-o coloana: ultimele caractere, fara randuri noi.</summary>
    public const int TextTail = 90;

    /// <summary>Cat de la sfarsitul textului se cauta indicativul pentru spot (cam o emisie si ceva).</summary>
    public const int HeardTail = 150;

    private string _heardTail = "";

    /// <summary>
    /// Cand a aparut ultima data indicativul in textul nou (MinValue: niciodata). O statie care a plecat, dar
    /// a carei frecventa e inca "vazuta" (o vecina), nu se mai spoteaza cu indicativul vechi.
    /// </summary>
    public DateTime CallHeardUtc { get; private set; } = DateTime.MinValue;

    /// <summary>Indicativul e in ultimele <see cref="HeardTail"/> caractere ale textului.</summary>
    public bool CallInTail => Call.Length > 0 && SkimmerCalls.Words(_heardTail).Contains(Call);

    /// <summary>Datele statiei, citite pe firul UI. True daca s-a schimbat indicativul.</summary>
    /// <param name="elsewhere">Indicativul apare in textul recent al altei statii din banda (corespondent); null = nu se stie.</param>
    internal bool Refresh(Func<string, CallsignMatch?> recognize, double? decoderMarkRfHz, Func<string, bool>? elsewhere = null)
    {
        MarkHz = Station.MarkHz;
        SnrDb = Math.Round(Station.SnrDb);
        LastSeenUtc = Station.LastTextUtc > Station.LastSeenUtc ? Station.LastTextUtc : Station.LastSeenUtc;
        Decoding = Station.Decoding;
        Idle = Station.Idle;
        Tuning = TuningFor(decoderMarkRfHz, MarkHz);
        Provisional = Station.ProvisionalText.Replace('\r', ' ').Replace('\n', ' ');
        bool callChanged = false;
        if (Station.CharCount != _charCount)
        {
            _charCount = Station.CharCount;
            string text = Station.Text;
            if (HasNewReport(_seenText, text)) LastReportUtc = DateTime.UtcNow;
            _seenText = text;
            OnPropertyChanged(nameof(ToolTip));   // doar cand vine text nou, nu la fiecare pas al listei
            string flat = text.Replace('\r', ' ').Replace('\n', ' ');
            Text = flat.Length > TextTail - 24 ? flat[^(TextTail - 24)..] : flat;   // loc si pentru textul provizoriu
            IsCq = SkimmerCalls.IsCalling(text);
            // indicativul statiei care cheama: CQ ... X, TU X CQ (gri); cei care raspund nu schimba nimic
            if (_runner.Update(text, w => SkimmerCalls.Word(w, recognize), elsewhere))
            {
                if (_runner.Call.Length == 0 && Call.Length > 0)
                {
                    ClearCall();   // statia a plecat sau candidatul era un corespondent
                    callChanged = true;
                }
                else if (_runner.Call != Call && recognize(_runner.Call) is { } m)
                {
                    SetCall(m);
                    callChanged = true;
                }
                IsConfirmed = _runner.Known;
                CallLevel = _runner.Level;
            }
            // indicativul auzit din nou: in textul nou de la sfarsit (spoturile doar cu indicativul proaspat)
            string tail = flat.Length > HeardTail ? flat[^HeardTail..] : flat;
            if (Call.Length > 0 && tail != _heardTail && SkimmerCalls.Words(tail).Contains(Call)) CallHeardUtc = DateTime.UtcNow;
            _heardTail = tail;
        }
        return callChanged;
    }

    private void ClearCall()
    {
        Callsign = null;
        Call = "";
        Country = Prefix = Place = "";
    }

    private void SetCall(CallsignMatch m)
    {
        Callsign = m.Callsign;
        Call = m.Callsign.Full;
        IsConfirmed = m.Status == CallsignStatus.Known;
        Country = m.Entity?.Name ?? "";
        Prefix = m.Entity?.PrimaryPrefix ?? "";
        Place = m.Entity is { } en ? $"{en.Continent} · CQ {en.CqZone} · ITU {en.ItuZone}" : "";
    }

    /// <summary>
    /// In textul venit de la ultima citire (<paramref name="now"/> fata de <paramref name="before"/>) e un raport
    /// RST: 5NN sau 5x9 (599, 579...). Bufferul statiei se scurteaza la inceput, deci textul nou se cauta dupa
    /// sfarsitul textului vechi; cateva caractere dinainte prind si un raport rupt intre doua bucati.
    /// </summary>
    internal static bool HasNewReport(string before, string now)
    {
        if (now.Length == 0 || now == before) return false;
        foreach (var w in SkimmerCalls.Words(NewPart(before, now))) if (IsReport(w)) return true;
        return false;
    }

    /// <summary>
    /// Textul venit dupa <paramref name="before"/> (bufferul se scurteaza la inceput), cu cateva caractere dinainte
    /// ca sa prinda un cuvant rupt intre doua bucati.
    /// </summary>
    internal static string NewPart(string before, string now)
    {
        if (now.Length == 0 || now == before) return "";
        int start;
        if (before.Length == 0) start = 0;
        else if (now.StartsWith(before, StringComparison.Ordinal)) start = before.Length;
        else
        {
            string tail = before.Length > 24 ? before[^24..] : before;
            int at = now.LastIndexOf(tail, StringComparison.Ordinal);
            start = at >= 0 ? at + tail.Length : Math.Max(0, now.Length - 40);
        }
        start = Math.Max(0, start - 4);
        return now[start..];
    }

    /// <summary>Raport RTTY: 5NN sau 5x9 (599, 579, 589...), plus TOO (FIGS pierdut) si 5995 - vezi <see cref="RttyDecoder.Core.Skimmer.PileupTracker.IsReport"/>.</summary>
    public static bool IsReport(string w) => RttyDecoder.Core.Skimmer.PileupTracker.IsReport(w);

    public static SkimmerTuning TuningFor(double? decoderMarkRfHz, long markHz)
    {
        if (decoderMarkRfHz is not { } rig || markHz <= 0) return SkimmerTuning.None;
        double d = Math.Abs(rig - markHz);
        return d <= ExactHz ? SkimmerTuning.Exact : d <= NearHz ? SkimmerTuning.Near : SkimmerTuning.None;
    }

    /// <summary>Tooltip-ul randului: indicativ, tara, zone, frecventa, nivel, ora si textul complet.</summary>
    public string ToolTip
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(Call.Length > 0 ? Call : "(indicativ necunoscut)");
            if (Country.Length > 0) sb.Append("  ·  ").Append(Country);
            if (Place.Length > 0) sb.Append("  ·  ").Append(Place);
            sb.AppendLine();
            sb.Append($"Mark {FrequencyText} kHz  ·  {SnrDb:0} dB  ·  {LastSeenUtc:HH:mm:ss} UTC");
            string text = Station.Text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (text.Length > 0)
            {
                sb.AppendLine().AppendLine();
                if (text.Length > ToolTipText) text = "…" + text[^ToolTipText..];
                sb.Append(Wrap(text, 64));
            }
            sb.AppendLine().AppendLine().Append("Click: arata pe banda · dublu click: QSY · click dreapta: meniu");
            return sb.ToString();
        }
    }

    private const int ToolTipText = 320;

    private static string Wrap(string text, int width)
    {
        var sb = new System.Text.StringBuilder();
        int line = 0;
        foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line > 0 && line + 1 + w.Length > width) { sb.AppendLine(); line = 0; }
            else if (line > 0) { sb.Append(' '); line++; }
            sb.Append(w);
            line += w.Length;
        }
        return sb.ToString();
    }
}
