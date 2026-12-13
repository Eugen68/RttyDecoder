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

    internal int CallScore { get; private set; }

    private bool _isConfirmed;
    /// <summary>Indicativ cunoscut (MASTER.SCP / LoTW): verde; altfel galben.</summary>
    public bool IsConfirmed { get => _isConfirmed; private set => Set(ref _isConfirmed, value); }

    private string _country = "";
    public string Country { get => _country; private set => Set(ref _country, value); }

    private bool _isCq;
    /// <summary>Cheama CQ acum (in ultimul text).</summary>
    public bool IsCq { get => _isCq; private set => Set(ref _isCq, value); }

    private bool _decoding;
    public bool Decoding { get => _decoding; private set => Set(ref _decoding, value); }

    private string _text = "";
    /// <summary>Ultimul text decodat, pe un singur rand.</summary>
    public string Text { get => _text; private set => Set(ref _text, value); }

    private ContestCallState _contestState;
    public ContestCallState ContestState { get => _contestState; internal set => Set(ref _contestState, value); }

    private SkimmerTuning _tuning;
    public SkimmerTuning Tuning { get => _tuning; private set => Set(ref _tuning, value); }

    private int _charCount = -1;

    /// <summary>Textul cat incape intr-o coloana: ultimele caractere, fara randuri noi.</summary>
    public const int TextTail = 90;

    /// <summary>Datele statiei, citite pe firul UI. True daca s-a schimbat indicativul.</summary>
    internal bool Refresh(Func<string, CallsignMatch?> recognize, double? decoderMarkRfHz)
    {
        MarkHz = Station.MarkHz;
        SnrDb = Math.Round(Station.SnrDb);
        LastSeenUtc = Station.LastTextUtc > Station.LastSeenUtc ? Station.LastTextUtc : Station.LastSeenUtc;
        Decoding = Station.Decoding;
        Tuning = TuningFor(decoderMarkRfHz, MarkHz);
        bool callChanged = false;
        if (Station.CharCount != _charCount)
        {
            _charCount = Station.CharCount;
            string text = Station.Text;
            string flat = text.Replace('\r', ' ').Replace('\n', ' ');
            Text = flat.Length > TextTail ? flat[^TextTail..] : flat;
            IsCq = SkimmerCalls.IsCalling(text);
            if (SkimmerCalls.Best(text, recognize) is { } pick)
            {
                if (pick.Match.Callsign.Full == Call) CallScore = pick.Score;
                else if (CallScore < SkimmerCalls.Sure || pick.Score > CallScore)
                {
                    // un indicativ sigur nu se schimba cu unul mai slab (un corespondent pomenit o data)
                    Callsign = pick.Match.Callsign;
                    Call = pick.Match.Callsign.Full;
                    CallScore = pick.Score;
                    IsConfirmed = pick.Match.Status == CallsignStatus.Known;
                    Country = pick.Match.Entity?.Name ?? "";
                    callChanged = true;
                }
            }
        }
        return callChanged;
    }

    public static SkimmerTuning TuningFor(double? decoderMarkRfHz, long markHz)
    {
        if (decoderMarkRfHz is not { } rig || markHz <= 0) return SkimmerTuning.None;
        double d = Math.Abs(rig - markHz);
        return d <= ExactHz ? SkimmerTuning.Exact : d <= NearHz ? SkimmerTuning.Near : SkimmerTuning.None;
    }

    public string ToolTip =>
        $"{(Call.Length > 0 ? Call + " - " : "")}Mark {FrequencyText} kHz, {SnrDb:0} dB peste zgomot. Dublu click: QSY.";
}
