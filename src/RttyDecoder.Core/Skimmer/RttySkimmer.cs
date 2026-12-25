using System.Collections.Concurrent;
using System.Text;
using RttyDecoder.Core.Baudot;
using RttyDecoder.Core.DeepRtty;

namespace RttyDecoder.Core.Skimmer;

/// <summary>O statie RTTY gasita de skimmer.</summary>
public sealed class SkimmerStation
{
    internal SkimmerStation(int id, double offsetHz) { Id = id; OffsetHz = offsetHz; FirstSeenUtc = LastSeenUtc = DateTime.UtcNow; }

    public int Id { get; }

    /// <summary>Centrul perechii Mark/Space fata de centrul IQ (Hz), fin (interpolat, mediat).</summary>
    public double OffsetHz { get; internal set; }

    /// <summary>Frecventa RF a Mark-ului (tonul de sus): cea pe care se acordeaza statia in RTTY-L.</summary>
    public long MarkHz { get; internal set; }

    /// <summary>Nivelul perechii peste zgomotul local (dB), din spectrul mediat.</summary>
    public double SnrDb { get; internal set; }

    public DateTime FirstSeenUtc { get; }
    /// <summary>Ultima data cand perechea a fost vazuta in spectru.</summary>
    public DateTime LastSeenUtc { get; internal set; }
    /// <summary>Ultimul caracter decodat (MinValue: inca nimic).</summary>
    public DateTime LastTextUtc { get; internal set; } = DateTime.MinValue;

    /// <summary>Statia are decodor (DeepRTTY) acum.</summary>
    public bool Decoding => Deep != null;

    /// <summary>Cate caractere tinem pe statie.</summary>
    public const int MaxText = 600;

    /// <summary>Ultimele caractere decodate (cel mult <see cref="MaxText"/>).</summary>
    public string Text { get { lock (Buffer) return Buffer.ToString(); } }

    /// <summary>Caractere decodate de cand a fost gasita.</summary>
    public int CharCount { get; internal set; }

    internal readonly StringBuilder Buffer = new();
    internal ChannelMixer? Mixer;
    internal DeepRttyStream? Deep;
    internal BaudotCodec Codec = new();
    internal long SeenTick, TextTick;
    /// <summary>Decodor nou: primeste intai istoricul IQ (inceputul transmisiei, de dinainte de detectie).</summary>
    internal bool NeedsHistory;
    /// <summary>Tic-ul ultimului caracter decodat; dupa schimbarea pasului, decodorul nou sare peste ce era deja.</summary>
    internal long LastTokenTick = long.MinValue, SkipUntilTick = long.MinValue;

    private volatile string _provisional = "";

    /// <summary>Textul provizoriu (inca neconfirmat de DeepRTTY), de dupa <see cref="Text"/>; se inlocuieste mereu.</summary>
    public string ProvisionalText { get => _provisional; internal set => _provisional = value; }

    /// <summary>Pasul DeepRTTY al statiei acum (esantioane la 3200 Hz); 0 fara decodor.</summary>
    public int Hop => Deep?.Hop ?? 0;
    internal double Level;

    /// <summary>
    /// Confirmata ca RTTY pe canalul ei (<see cref="RttyVerifier"/>): doar atunci apare in <see cref="RttySkimmer.Stations"/>.
    /// Perechile de tonuri care nu sunt RTTY (FT8/FT4, CW, purtatoare) nu ajung niciodata in lista.
    /// </summary>
    public bool Verified { get; internal set; }

    internal readonly RttyVerifier Verifier = new();

    /// <summary>Shift inversat (Mark sub Space, statia pe banda laterala gresita): decodata cu polaritatea inversa.</summary>
    public bool Inverted { get; internal set; }

    /// <summary>
    /// In pauza: confirmata si cu text, dar n-a mai emis de <see cref="RttySkimmer.IdleAfterSeconds"/>. Decodorul e
    /// eliberat pentru alte statii, textul ramane; daca reapare pe aceeasi frecventa, se reia de unde a ramas.
    /// </summary>
    public bool Idle { get; internal set; }

    /// <summary>La inceput fiecare statie se decodeaza pe ambele polaritati, pana se vede care da text.</summary>
    internal PolarityProbe? Probe;

    /// <summary>Tic-ul skimmer-ului la primul esantion al decodorului (cu tot cu istoric).</summary>
    internal long DeepStartTick, DecoderTick;
    internal long CreatedTick;
    private readonly List<(long From, long To)> _spans = new();

    /// <summary>
    /// Goluri mai scurte de atat (tic-uri) nu sunt pauze: perechea poate lipsi cateva clipe din spectru (QSB, alegerea
    /// perechilor intr-o banda plina) fara ca statia sa fi tacut.
    /// </summary>
    internal const long BridgeTicks = 30;

    /// <summary>Perechea statiei vazuta in spectru la tic-ul dat (in intervale).</summary>
    internal void MarkSeen(long tick)
    {
        lock (_spans)
        {
            if (_spans.Count > 0 && tick - _spans[^1].To <= BridgeTicks) _spans[^1] = (_spans[^1].From, tick);
            else _spans.Add((tick, tick));
            if (_spans.Count > 32) _spans.RemoveAt(0);
        }
    }

    /// <summary>
    /// Statia emitea la tic-ul <paramref name="t"/> (dupa spectru): perechea apare in media spectrului la ~1 s dupa
    /// inceput si mai ramane ~1,5 s dupa sfarsit. In pauze canalul ei prinde tonurile vecinelor: acel "text" nu e al ei.
    /// </summary>
    internal bool Transmitting(long t, long now)
    {
        if (t < CreatedTick) return true;   // istoricul de dinainte de detectie: inceputul transmisiei
        lock (_spans)
        {
            foreach (var (from, to) in _spans)
            {
                bool closed = now - to > 10;
                if (t >= from - 15 && t <= (closed ? to - 10 : to + 5)) return true;
            }
        }
        return false;
    }
    /// <summary>Statia a emis (sau poate emite inca) undeva intre tic-urile date: marginile din <see cref="Transmitting"/>, largite.</summary>
    internal bool TransmittingBetween(long a, long b)
    {
        if (a < CreatedTick) return true;
        lock (_spans)
            foreach (var (from, to) in _spans)
                if (from - 15 <= b && to + 5 >= a) return true;
        return false;
    }
    internal bool PolarityKnown;
    /// <summary>Tic-ul ultimului caracter (si LTRS) al statiei, pentru pauzele dintre emisii.</summary>
    internal long LastCharTick;
    internal int NormalTokens;
    internal double NormalScore;
}

/// <summary>Decodarea de proba cu polaritatea opusa (shift inversat), pana la decizie.</summary>
internal sealed class PolarityProbe
{
    public DeepRttyStream Deep = null!;
    public BaudotCodec Codec = new();
    public readonly StringBuilder Text = new();
    public int Tokens;
    public double Score;
}

/// <summary>
/// Skimmer RTTY pe un flux IQ (48, 96 sau 192 kHz, de exemplu un RSP pe tap-ul RF al statiei). O FFT complexa pe
/// toata banda (linii de ~12 Hz) la fiecare 100 ms, mediata pe ~1,5 s, gaseste perechile Mark/Space la 170 Hz
/// peste zgomotul local; o pereche vazuta de 3 ori la rand devine statie. Fiecare statie e scoasa din IQ ca audio
/// de 3200 Hz (<see cref="ChannelMixer"/>) si decodata cu DeepRTTY, in paralel pe nucleele procesorului.
/// <para>
/// IQ-ul intra prin <see cref="Feed"/> (de pe firul receptorului, fara sa-l blocheze) si se proceseaza pe firul
/// skimmer-ului; evenimentele vin pe acel fir. <see cref="Process"/> face acelasi lucru sincron (teste, fisiere).
/// </para>
/// </summary>
public sealed class RttySkimmer : IDisposable
{
    public const double ShiftHz = 170;
    /// <summary>Un pas de analiza: 100 ms.</summary>
    public const double TickSeconds = 0.1;

    /// <summary>Pauza (tic-uri) fara niciun caracter care desparte doua emisii in textul statiei.</summary>
    public const int TransmissionGapTicks = 20;

    /// <summary>Doar pentru analiza inregistrarilor: pauzele se marcheaza cu durata lor (\u001F + tic-uri), nu cu rand nou.</summary>
    internal static bool DebugGapMarks;

    private readonly ComplexFft _fft;
    private readonly float[] _win, _re, _im, _avg, _floor, _sort, _ring;
    private float[] _floorHop;
    private readonly int _hop;
    private int _ringPos, _since;
    private long _tick;
    private long _inPairs;   // IQ intrat de la pornire (ceasul comun al ferestrelor DeepRTTY)
    private readonly List<SkimmerStation> _stations = new();
    private readonly List<Candidate> _candidates = new();
    private readonly object _lock = new();
    private int _nextId = 1;
    private readonly RttyInference? _inference;
    private SkimmerStation[] _decoding = Array.Empty<SkimmerStation>();

    private sealed class Candidate { public double OffsetHz; public int Hits; public long Tick; }

    /// <param name="sampleRate">Rata IQ, multiplu de 3200 (48000, 96000, 192000).</param>
    /// <param name="inference">Modelul DeepRTTY (de obicei <c>model.RunConcurrent</c>); null = doar detectie.</param>
    public RttySkimmer(int sampleRate, RttyInference? inference)
    {
        if (sampleRate % ChannelMixer.OutRate != 0) throw new ArgumentException("Rata IQ trebuie sa fie multiplu de 3200 Hz.", nameof(sampleRate));
        SampleRate = sampleRate;
        _inference = inference;
        _pending = new float[2 * (sampleRate / 50)];
        int n = 256;
        while (n * 2 <= sampleRate / 6.0 * 1.41) n *= 2;    // linii de ~6 Hz: tonuri vecine la 25 Hz se despart
        _fft = new ComplexFft(n);
        _hop = (int)Math.Round(sampleRate * TickSeconds);
        _win = new float[n];
        double sum = 0;
        for (int i = 0; i < n; i++) { _win[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1))); sum += _win[i]; }
        for (int i = 0; i < n; i++) _win[i] = (float)(_win[i] / sum);   // un ton de amplitudine A da A
        _re = new float[n]; _im = new float[n]; _avg = new float[n]; _floor = new float[n];
        _sort = new float[256];
        _floorHop = new float[(n + 31) / 32];
        _ring = new float[2 * n];
        _history = new float[2 * (int)(sampleRate * HistorySeconds)];
    }

    public int SampleRate { get; }

    /// <summary>Timpul IQ procesat de la pornire (secunde): la un WAV, pozitia in fisier.</summary>
    public double Seconds => Interlocked.Read(ref _tick) * TickSeconds;
    public int FftSize => _fft.Size;
    public double BinHz => (double)SampleRate / FftSize;

    /// <summary>Frecventa RF din centrul fluxului IQ (Hz).</summary>
    public long CenterHz { get; private set; }

    /// <summary>Spectru inversat (I si Q schimbate de receptor): frecventele se citesc in oglinda.</summary>
    public bool Mirror { get; set; }

    /// <summary>Pragul de detectie: fiecare ton al perechii peste zgomotul local, in dB (puterea medie).</summary>
    public double DetectDb { get; set; } = 6;

    /// <summary>
    /// Descarcarile (QRN, scantei) ridica toate liniile spectrului deodata; un semnal ingust, oricat de tare, nu muta
    /// mediana liniilor. Un cadru FFT cu mediana de peste <see cref="ImpulseFactor"/> ori mediana obisnuita nu intra in
    /// media din care se detecteaza statiile (altfel ar ridica zgomotul ~1,5 s si statiile slabe ar disparea).
    /// </summary>
    public bool ImpulseBlanker { get; set; } = true;

    /// <summary>De cate ori peste mediana obisnuita e un cadru cu descarcare (4 = 6 dB).</summary>
    public double ImpulseFactor { get; set; } = 4;

    /// <summary>Cadre FFT scoase din medie de <see cref="ImpulseBlanker"/> de la pornire.</summary>
    public long BlankedFrames => Interlocked.Read(ref _blanked);

    /// <summary>Dupa atatea cadre la rand peste prag nu mai e o descarcare, ci zgomotul a crescut (castig, QRN continuu).</summary>
    private const int BlankMaxRun = 12;
    private const int MedianStep = 8;   // mediana pe fiecare a 8-a linie: la 8192 de linii, 1024 de valori
    private float[] _medBuf = Array.Empty<float>();
    private double _medRef;
    private int _blankRun;
    private long _blanked;

    /// <summary>
    /// Cat din latimea benzii IQ nu se cauta la fiecare capat (filtrul receptorului slabeste acolo si statiile de
    /// dincolo se pot oglindi inauntru): 3%, la 96 kHz cate 2,9 kHz.
    /// </summary>
    public const double EdgeFraction = 0.03;

    /// <summary>Distanta minima intre doua statii (centrele perechilor): mai aproape tonurile s-ar suprapune.</summary>
    public const double MinSpacingHz = 150;

    /// <summary>Cate statii se urmaresc cel mult.</summary>
    public int MaxStations { get; set; } = 80;

    /// <summary>Cate statii se decodeaza cel mult cu DeepRTTY (cele mai puternice).</summary>
    public int MaxDecoders { get; set; } = 48;

    /// <summary>O statie decodata care n-a dat niciun caracter in atatea secunde se scoate (nu e o statie).</summary>
    public double SilentSeconds { get; set; } = 20;

    /// <summary>O statie nevazuta si fara text atata timp se scoate (neconfirmata sau fara niciun caracter).</summary>
    public double DropAfterSeconds { get; set; } = 30;

    /// <summary>O statie confirmata, cu text, nevazuta si fara text nou atata timp trece in pauza (<see cref="SkimmerStation.Idle"/>).</summary>
    public double IdleAfterSeconds { get; set; } = 15;

    /// <summary>Cat ramane in lista o statie in pauza (pauze lungi intre CQ-uri, emisie pe rand cu alte statii).</summary>
    public double KeepIdleSeconds { get; set; } = 180;

    /// <summary>
    /// Pasul DeepRTTY (esantioane la 3200 Hz); implicit 4 s. Fata de 2 s, jumatate din inferente (procesorul
    /// tine de doua ori mai multe statii) cu aceeasi decodare; textul apare cu ~2 s mai tarziu.
    /// </summary>
    public int DeepHop { get; set; } = DeepRttyConst.HopFor(DeepRttyLatency.Rapid);

    /// <summary>
    /// Pasul statiilor prioritare (<see cref="Priority"/> si fereastra <see cref="Focus"/>): implicit Turbo (0,5 s),
    /// ca textul statiei lucrate sa apara repede; celelalte merg pe <see cref="DeepHop"/>.
    /// </summary>
    public int FastHop { get; set; } = DeepRttyConst.HopFor(DeepRttyLatency.Turbo);

    /// <summary>Statiile cu Mark-ul aici (de obicei cea pe care e acordat decodorul) se decodeaza cu <see cref="FastHop"/>.</summary>
    public Func<long, bool>? Priority { get; set; }

    private bool InPriority(SkimmerStation s) => Priority is { } p && p(s.MarkHz);

    /// <summary>Pasul DeepRTTY potrivit statiei acum.</summary>
    private int HopOf(SkimmerStation s) => InFocus(s) || InPriority(s) ? Math.Min(FastHop, DeepHop) : DeepHop;

    /// <summary>Tabelul FIGS US-TTY in loc de ITA2.</summary>
    public bool UsTty { get; set; }

    /// <summary>Statie noua (pe firul skimmer-ului).</summary>
    public event Action<SkimmerStation>? StationAdded;
    /// <summary>Statie scoasa (pe firul skimmer-ului).</summary>
    public event Action<SkimmerStation>? StationRemoved;
    /// <summary>Text nou pe o statie (pe firul skimmer-ului).</summary>
    public event Action<SkimmerStation, string>? Text;
    /// <summary>Un rand de spectru mediat (dB, de la -Fs/2 la +Fs/2), la fiecare 200 ms, pentru banda din interfata.</summary>
    public event Action<float[]>? SpectrumRow;
    /// <summary>
    /// Ce se intampla cu statiile (gasite, confirmate, in pauza, scoase si de ce), pentru jurnal; pe firul
    /// skimmer-ului (sau al apelantului lui <see cref="Clear"/> / <see cref="SetCenter"/>).
    /// </summary>
    public event Action<SkimmerEvent>? Event;

    private SkimmerEvent Ev(SkimmerEventKind kind, SkimmerStation s, string reason, bool text = false)
    {
        string t;
        lock (s.Buffer) t = s.Buffer.ToString();
        return new SkimmerEvent(kind, Interlocked.Read(ref _tick) * TickSeconds, s.Id, s.MarkHz, s.SnrDb, s.Verified,
            s.CharCount, MainCall(t), reason, text ? t.Trim() : null);
    }

    private void Raise(List<SkimmerEvent>? events)
    {
        if (events == null) return;
        foreach (var e in events) try { Event?.Invoke(e); } catch { }
    }

    /// <summary>Copie a statiilor confirmate ca RTTY, in ordinea frecventei.</summary>
    public List<SkimmerStation> Stations
    {
        get
        {
            lock (_lock)
            {
                var l = _stations.Where(s => s.Verified).ToList();
                l.Sort((a, b) => a.MarkHz.CompareTo(b.MarkHz));
                return l;
            }
        }
    }

    public int StationCount { get { lock (_lock) return _stations.Count(s => s.Verified); } }

    /// <summary>Mark-ul (Hz pe RF) perechilor care inca se verifica, pentru spectru.</summary>
    public List<long> PendingMarks { get { lock (_lock) return _stations.Where(s => !s.Verified).Select(s => s.MarkHz).ToList(); } }

    /// <summary>Perechi gasite care inca se verifica (sau nu sunt RTTY si asteapta sa fie scoase).</summary>
    public int PendingCount { get { lock (_lock) return _stations.Count(s => !s.Verified); } }

    /// <summary>Statii confirmate in pauza (<see cref="SkimmerStation.Idle"/>).</summary>
    public int IdleCount { get { lock (_lock) return _stations.Count(s => s.Idle); } }

    /// <summary>
    /// Doar statii cu Mark-ul unde e permis (de exemplu <see cref="RttyBandPlan.Contains"/>); null = toata banda IQ.
    /// </summary>
    public Func<long, bool>? Allowed { get; set; }

    /// <summary>
    /// Zona prioritara (modul Pile Up): statiile cu Mark-ul aici se decodeaza imediat, fara verificarea pe canal,
    /// si primesc decodoare inaintea celorlalte. null = nicio zona prioritara.
    /// </summary>
    public Func<long, bool>? Focus { get; set; }

    private bool InFocus(SkimmerStation s) => Focus is { } f && f(s.MarkHz);

    /// <summary>Cat sta un apelant nou din fereastra Pile Up langa o statie cu care are un ton comun.</summary>
    public const double FocusGraceSeconds = 10;

    private bool FocusNewcomer(SkimmerStation s, long tick) =>
        tick - s.CreatedTick < FocusGraceSeconds / TickSeconds && InFocus(s);

    /// <summary>Cat se ignora o frecventa pe care s-a gasit altceva decat RTTY (FT8, CW...).</summary>
    public double RejectSeconds { get; set; } = 90;

    private readonly List<(double OffsetHz, long UntilTick, double Level)> _rejected = new();

    /// <summary>Statii decodate acum cu DeepRTTY.</summary>
    public int DecoderCount => _decoding.Count(s => s.Deep != null);

    /// <summary>
    /// Centrul IQ s-a schimbat (receptorul s-a mutat): statiile vechi nu mai sunt la aceleasi linii, deci se
    /// scot; spectrul se reia.
    /// </summary>
    /// <remarks>
    /// Sincron, pentru apelantul lui <see cref="Process"/>. Cu <see cref="Feed(float[], int, long)"/> centrul vine
    /// cu fiecare bloc si se schimba pe firul skimmer-ului exact intre blocurile vechi si cele noi.
    /// </remarks>
    public void SetCenter(long hz)
    {
        if (hz == CenterHz) return;
        CenterHz = hz;
        Clear($"centrul IQ mutat pe {hz / 1000.0:F2} kHz");
        _historyFill = 0;   // IQ-ul vechi e din alta parte a benzii
    }

    public void Clear() => Clear("lista golita");

    /// <summary>
    /// Scoate doar statiile cu Mark-ul unde nu mai e permis (<see cref="Allowed"/> schimbat); celelalte raman in lista,
    /// cu textul si decodorul lor. Fara <see cref="Allowed"/> nu scoate nimic.
    /// </summary>
    public void RemoveOutsideAllowed(string reason)
    {
        if (Allowed is not { } allowed) return;
        List<SkimmerStation> removed;
        List<SkimmerEvent>? events = null;
        lock (_lock)
        {
            removed = _stations.Where(s => !allowed(s.MarkHz)).ToList();
            if (removed.Count == 0) return;
            if (Event != null) events = removed.Select(s => Ev(SkimmerEventKind.Removed, s, reason, text: true)).ToList();
            var gone = removed.ToHashSet();
            _stations.RemoveAll(gone.Contains);
            _candidates.RemoveAll(c => !allowed(CenterHz + (long)Math.Round(c.OffsetHz + ShiftHz / 2)));
            _decoding = _decoding.Where(s => !gone.Contains(s)).ToArray();
        }
        Raise(events);
        foreach (var s in removed) if (s.Verified) try { StationRemoved?.Invoke(s); } catch { }
    }

    private void Clear(string reason)
    {
        SkimmerStation[] removed;
        List<SkimmerEvent>? events = null;
        lock (_lock)
        {
            removed = _stations.ToArray();
            if (Event != null) events = removed.Select(s => Ev(SkimmerEventKind.Removed, s, reason, text: true)).ToList();
            _stations.Clear();
            _candidates.Clear();
            _rejected.Clear();
            _decoding = Array.Empty<SkimmerStation>();
            Array.Clear(_avg);
            _medRef = 0;
            _blankRun = 0;
        }
        Raise(events);
        foreach (var s in removed) if (s.Verified) try { StationRemoved?.Invoke(s); } catch { }
    }

    // ------------------------------------------------------------------
    // Firul skimmer-ului
    // ------------------------------------------------------------------

    private readonly BlockingCollection<(float[] Iq, long CenterHz)> _queue = new(new ConcurrentQueue<(float[], long)>());
    private Thread? _worker;
    private long _queuedPairs;
    private bool _disposed;

    /// <summary>Cel mult atatea secunde de IQ in asteptare; peste, blocurile noi se arunca (si se numara).</summary>
    public double MaxQueueSeconds { get; set; } = 5;

    /// <summary>Blocuri aruncate pentru ca procesorul nu a tinut pasul.</summary>
    public long Overruns { get; private set; }

    /// <summary>IQ in asteptare (secunde).</summary>
    public double PendingSeconds => Interlocked.Read(ref _queuedPairs) / (double)SampleRate;

    /// <summary>
    /// IQ nou de la receptor (I, Q intercalate): se copiaza si se proceseaza pe firul skimmer-ului, deci firul
    /// receptorului nu asteapta niciodata decodarea.
    /// </summary>
    public void Feed(float[] iq, int pairs) => Feed(iq, pairs, CenterHz);

    /// <summary>
    /// Ca <see cref="Feed(float[], int)"/>, cu frecventa centrala pe care a fost receptionat blocul (receptorul
    /// mutat dupa VFO): blocurile deja in coada se proceseaza cu centrul lor, apoi statiile se reiau.
    /// </summary>
    public void Feed(float[] iq, int pairs, long centerHz)
    {
        if (_disposed || pairs <= 0) return;
        // SDRplay cu decimare livreaza blocuri de cateva zeci de esantioane; fiecare bloc trece prin toate
        // statiile, deci blocurile mici se aduna in bucati de ~20 ms (altfel costul fix pe bloc depaseste timpul real)
        if (_pendingFill > 0 && centerHz != _pendingCenter) FlushPending();
        _pendingCenter = centerHz;
        int at = 0;
        while (at < pairs)
        {
            int n = Math.Min(pairs - at, ChunkPairs - _pendingFill);
            Array.Copy(iq, 2 * at, _pending, 2 * _pendingFill, 2 * n);
            _pendingFill += n;
            at += n;
            if (_pendingFill == ChunkPairs) FlushPending();
        }
    }

    private int ChunkPairs => _pending.Length / 2;
    private float[] _pending = Array.Empty<float>();
    private int _pendingFill;
    private long _pendingCenter;

    private void FlushPending()
    {
        int pairs = _pendingFill;
        _pendingFill = 0;
        if (pairs == 0) return;
        if (PendingSeconds > MaxQueueSeconds) { Overruns++; return; }
        var copy = new float[2 * pairs];
        Array.Copy(_pending, copy, 2 * pairs);
        long centerHz = _pendingCenter;
        Interlocked.Add(ref _queuedPairs, pairs);
        _queue.Add((copy, centerHz));
        if (_worker == null)
        {
            lock (_lock)
            {
                if (_worker == null)
                {
                    _worker = new Thread(Loop) { IsBackground = true, Name = "RTTY skimmer", Priority = ThreadPriority.BelowNormal };
                    _worker.Start();
                }
            }
        }
    }

    /// <summary>Cate statii se decodeaza deodata: toate nucleele mai putin unul (pentru restul programului).</summary>
    public static int Workers { get; } = Math.Max(1, Environment.ProcessorCount - 1);

    private void Loop()
    {
        foreach (var (block, center) in _queue.GetConsumingEnumerable())
        {
            int pairs = block.Length / 2;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { SetCenter(center); Process(block, pairs); }
            catch (Exception) { /* un bloc stricat nu opreste skimmer-ul */ }
            MeasureLoad(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds, pairs / (double)SampleRate);
            Interlocked.Add(ref _queuedPairs, -pairs);
            try { AdaptLoad(); } catch (Exception) { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        _worker?.Join(3000);
    }

    // ------------------------------------------------------------------
    // Procesarea
    // ------------------------------------------------------------------

    /// <summary>
    /// Cat IQ se tine pentru un decodor nou: o statie devine "statie" dupa ~1,5-2 s de detectie, iar decodorul ei
    /// porneste cu aceste secunde, deci primeste si inceputul transmisiei (de obicei CQ-ul si indicativul).
    /// </summary>
    public const double HistorySeconds = 4;

    private readonly float[] _history;
    private int _historyPos, _historyFill;

    private void Remember(float[] iq, int pairs)
    {
        int cap = _history.Length / 2;
        for (int p = 0; p < pairs; p++)
        {
            _history[2 * _historyPos] = iq[2 * p];
            _history[2 * _historyPos + 1] = iq[2 * p + 1];
            if (++_historyPos == cap) _historyPos = 0;
        }
        _historyFill = Math.Min(cap, _historyFill + pairs);
    }

    /// <summary>Istoricul IQ in ordine (cel mai vechi primul).</summary>
    private float[] HistoryCopy(out int pairs)
    {
        int cap = _history.Length / 2;
        pairs = _historyFill;
        var copy = new float[2 * pairs];
        int start = (_historyPos - pairs + cap) % cap;
        for (int i = 0; i < pairs; i++)
        {
            int j = (start + i) % cap;
            copy[2 * i] = _history[2 * j];
            copy[2 * i + 1] = _history[2 * j + 1];
        }
        return copy;
    }

    /// <summary>Proceseaza sincron IQ (I, Q intercalate). Un singur apelant odata (firul skimmer-ului sau testele).</summary>
    public void Process(float[] iq, int pairs)
    {
        if (Mirror)
        {
            // spectru inversat: Q cu semn schimbat o data, la intrare, si restul lucreaza ca de obicei
            var flipped = new float[2 * pairs];
            for (int i = 0; i < pairs; i++) { flipped[2 * i] = iq[2 * i]; flipped[2 * i + 1] = -iq[2 * i + 1]; }
            iq = flipped;
        }
        int n = FftSize;
        for (int p = 0; p < pairs; p++)
        {
            _ring[2 * _ringPos] = iq[2 * p];
            _ring[2 * _ringPos + 1] = iq[2 * p + 1];
            _ringPos = (_ringPos + 1) % n;
            if (++_since >= _hop)
            {
                _since = 0;
                Analyze();
            }
        }

        var snap = _decoding;
        float[]? history = null;
        int historyPairs = 0;
        long first = 0;
        long blockStart = _inPairs;
        _inPairs += pairs;
        if (snap.Any(s => s.NeedsHistory))
        {
            history = HistoryCopy(out historyPairs);
            // Ferestrele DeepRTTY ale tuturor statiilor pe acelasi ceas: istoricul incepe pe un esantion de iesire al
            // ceasului comun (multiplu de decimare), iar in fata lui intra zerouri cat sa fie esantionul statiei
            // congruent cu ceasul comun modulo pas. Asa toate statiile fac inferenta in acelasi bloc, in paralel pe
            // toate nucleele; decalate, fiecare bloc avea una-doua inferente si mergea practic pe un singur nucleu.
            // (Mai mult istoric in locul zerourilor strica: prinde pauzele cu zgomot dinaintea transmisiei.)
            int d = SampleRate / ChannelMixer.OutRate;
            int cut = (int)(((blockStart - historyPairs) % d + d) % d);
            if (cut > 0) { historyPairs -= cut; history = history.AsSpan(2 * cut).ToArray(); }
            first = (blockStart - historyPairs) / d;   // primul esantion al statiei pe ceasul comun
        }
        void One(SkimmerStation st)
        {
            var mixer = st.Mixer; var deep = st.Deep;
            if (mixer == null) return;
            if (st.NeedsHistory)
            {
                st.NeedsHistory = false;
                // pasii (Turbo / Rapid / Normal) sunt multipli unul altuia: aliniat pe pasul propriu, e aliniat si pe ceilalti
                int hop = deep?.Hop ?? DeepHop;
                int pad = (int)(((first % hop) + hop) % hop);
                st.DeepStartTick = Interlocked.Read(ref _tick)
                    - (long)Math.Round(((double)historyPairs / SampleRate + (double)pad / DeepRttyConst.SampleRate) / TickSeconds);
                if (deep != null && pad > 0)
                    lock (deep)
                    {
                        var zeros = new float[pad];   // mai scurt decat o fereastra: nicio inferenta aici
                        deep.Push(zeros, pad);
                        st.Probe?.Deep.Push(zeros, pad);
                    }
                if (history != null && historyPairs > 0)
                {
                    var past = mixer.Process(history, historyPairs).ToArray();
                    if (!st.Verified) st.Verifier.Push(past);
                    if (deep != null) lock (deep) { Decoded(st, deep.Push(past, past.Length)); Probe(st, mixer); }
                }
            }
            var audio = mixer.Process(iq, pairs).ToArray();
            if (!st.Verified) st.Verifier.Push(audio);
            if (deep != null) lock (deep) { Decoded(st, deep.Push(audio, audio.Length)); Probe(st, mixer); Provisional(st, deep); }
        }
        // sub prioritatea normala si cu un nucleu liber: receptorul SDR al decodorului, decodorul, redarea (Monitor)
        // si fereastra au intaietate; cand nu ajunge, skimmer-ul intarzie si renunta la statii (AdaptLoad), nu ele
        void Low(SkimmerStation st)
        {
            var th = Thread.CurrentThread;
            var was = th.Priority;
            if (was != ThreadPriority.BelowNormal) try { th.Priority = ThreadPriority.BelowNormal; } catch { }
            try { One(st); }
            finally { if (was != ThreadPriority.BelowNormal) try { th.Priority = was; } catch { } }
        }
        if (snap.Length == 1) Low(snap[0]);
        else if (snap.Length > 1) Parallel.ForEach(snap, new ParallelOptions { MaxDegreeOfParallelism = Workers }, Low);
        Remember(iq, pairs);
    }


    /// <summary>
    /// Fara inferenta pe ferestrele in care statia n-a emis: caracterele lor ar fi aruncate oricum (vezi
    /// <see cref="SkimmerStation.Transmitting"/>), iar reteaua e aproape tot timpul de procesor al skimmer-ului.
    /// </summary>
    internal static bool GateWindows = true;

    private DeepRttyStream NewDeep(SkimmerStation s, int hop)
    {
        var d = new DeepRttyStream(_inference!, hop);
        if (GateWindows)
            d.Gate = (a, b) => s.TransmittingBetween(
                s.DeepStartTick + (long)Math.Floor(a / (double)DeepRttyConst.SampleRate / TickSeconds),
                s.DeepStartTick + (long)Math.Ceiling(b / (double)DeepRttyConst.SampleRate / TickSeconds));
        return d;
    }

    /// <summary>Tic-ul skimmer-ului la care a fost transmis caracterul.</summary>
    private static long TokenTick(SkimmerStation st, CtcToken t) =>
        st.DeepStartTick + (long)Math.Round(t.Sample / (double)DeepRttyConst.SampleRate / TickSeconds);

    /// <summary>Cate caractere trebuie sa dea fiecare polaritate inainte de decizie.</summary>
    private const int ProbeTokens = 40;

    /// <summary>Caracterele polaritatii normale de la care o proba fara raspuns (sub un sfert din ele) se incheie.</summary>
    private const int ProbeSettleTokens = 2 * ProbeTokens;

    /// <summary>Polaritatea opusa, pe acelasi audio (sub lacatul decodorului principal).</summary>
    private void Probe(SkimmerStation st, ChannelMixer mixer)
    {
        var pr = st.Probe;
        if (pr == null) return;
        var flipped = mixer.Opposite.ToArray();
        var tokens = pr.Deep.Push(flipped, flipped.Length);
        long now = Interlocked.Read(ref _tick);
        foreach (var t in tokens)
        {
            char c = pr.Codec.Decode(t.Index);
            if (!st.Transmitting(TokenTick(st, t), now)) continue;
            pr.Tokens++;
            pr.Score += t.Score;
            if (c != '\0') pr.Text.Append(c);
        }
        // pana se aduna destule caractere (o statie poate tacea intre doua transmisii)
        if (pr.Tokens < ProbeTokens)
        {
            // Polaritatea gresita da foarte putine caractere (mai ales zgomot): cand cea normala are de cateva ori
            // pragul, iar cea inversata nici un sfert din ea, e decis - altfel proba ar dubla inferenta statiei minute
            // intregi (pe inregistrarile din concurs, aproape jumatate din procesorul skimmer-ului).
            if (st.NormalTokens >= ProbeSettleTokens && pr.Tokens * 4 < st.NormalTokens)
            {
                st.Probe = null;
                st.PolarityKnown = true;
            }
            return;
        }
        st.Probe = null;
        st.PolarityKnown = true;
        string normal, opposite = pr.Text.ToString();
        lock (st.Buffer) normal = st.Buffer.ToString();
        // polaritatea gresita da caractere cu incredere mica si text fara cuvinte; o statie slaba stransa intre doua
        // tari da insa, inversata, textul unei vecine (tonurile ei cad pe canal): daca majoritatea indicativelor din
        // el sunt ale vecinelor, nu e al ei
        bool few = st.NormalTokens < 10;
        double qn = few ? 0 : TextQuality(normal), qi = TextQuality(opposite);
        double sn = few ? 0 : st.NormalScore / st.NormalTokens, si = pr.Score / pr.Tokens;
        var calls = opposite.Split(' ', '\n', '\r').Where(LooksLikeCall).ToList();
        int owned = calls.Count(NeighborOwns(st));
        bool invert = si >= InvertConfidence && si >= sn + 0.08 && qi >= 0.5 && qi >= qn + 0.2 && calls.Count > 0 && owned * 2 < calls.Count;
        if (!invert) return;
        mixer.Invert = true;
        st.Inverted = true;
        st.Deep = pr.Deep;
        st.Codec = pr.Codec;
        lock (st.Buffer)
        {
            st.Buffer.Clear();
            st.Buffer.Append(opposite);
        }
        st.CharCount = opposite.Count(c => !char.IsWhiteSpace(c)) + st.CharCount + 1;   // alt numar: lista reciteste textul
        st.TextTick = Interlocked.Read(ref _tick);
        st.LastTextUtc = DateTime.UtcNow;
    }

    /// <summary>
    /// Increderea medie DeepRTTY de la care textul inversat e luat in seama: polaritatea corecta da 0,9-1, iar o statie
    /// slaba, inversata, prinde bucati din vecine cu 0,6-0,85.
    /// </summary>
    private const double InvertConfidence = 0.88;

    /// <summary>
    /// Indicativele statiilor vecine (cel mult 400 Hz): al fiecareia e cel care apare de cele mai multe ori in textul ei
    /// (un indicativ pomenit de cateva ori, de exemplu de la o vecina, nu o face al ei).
    /// </summary>
    private Func<string, bool> NeighborOwns(SkimmerStation st, bool fuzzy = true)
    {
        SkimmerStation[] near;
        lock (_lock) near = _stations.Where(o => o != st && Math.Abs(o.OffsetHz - st.OffsetHz) <= 400).ToArray();
        var owned = new HashSet<string>();
        foreach (var o in near)
        {
            string t;
            lock (o.Buffer) t = o.Buffer.ToString();
            if (MainCall(t) is { } main) owned.Add(main);
        }
        // si cu o litera gresita (HA5UHA nu e HA5K, dar JA1RTTH e JA1RTTY)
        return call => owned.Contains(call) || fuzzy && owned.Any(o => OneEdit(o, call));
    }

    /// <summary>
    /// Cele doua indicative difera prin cel mult o litera (inlocuita, adaugata sau lipsa). Cifrele trebuie sa fie
    /// aceleasi: YO3DX si YO8DX sunt statii diferite.
    /// </summary>
    internal static bool OneEdit(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return false;
        int i = 0, j = 0, edits = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j]) { i++; j++; continue; }
            if (++edits > 1) return false;
            if (a.Length > b.Length) { if (char.IsDigit(a[i])) return false; i++; }
            else if (b.Length > a.Length) { if (char.IsDigit(b[j])) return false; j++; }
            else { if (char.IsDigit(a[i]) || char.IsDigit(b[j])) return false; i++; j++; }
        }
        if (i < a.Length && char.IsDigit(a[i])) return false;
        if (j < b.Length && char.IsDigit(b[j])) return false;
        return edits + (a.Length - i) + (b.Length - j) <= 1;
    }

    /// <summary>Indicativul care apare de cele mai multe ori (macar de doua ori), altfel null.</summary>
    /// <summary>In pauza: decodorul eliberat, textul pastrat (sub lacat).</summary>
    private static void GoIdle(SkimmerStation s)
    {
        s.Idle = true;
        s.Deep = null; s.Mixer = null; s.Probe = null;
    }

    /// <summary>
    /// Statie adevarata, nu banda laterala sau pereche falsa: confirmata, cu un indicativ repetat in text care nu e al
    /// unei vecine (o banda laterala repeta textul vecinei).
    /// </summary>
    private bool OwnStation(SkimmerStation s)
    {
        if (!s.Verified) return false;
        string text;
        lock (s.Buffer) text = s.Buffer.ToString();
        // exact: OK1K si OK1M, G0Q si G0Z sunt statii diferite, nu o litera gresita
        return MainCall(text) is { } call && !NeighborOwns(s, fuzzy: false)(call);
    }

    internal static string? MainCall(string text)
    {
        var best = text.Split(' ', '\n', '\r').Where(LooksLikeCall).GroupBy(w => w)
            .Select(g => (Call: g.Key, Count: g.Count())).OrderByDescending(g => g.Count).FirstOrDefault();
        return best.Count >= 2 ? best.Call : null;
    }

    /// <summary>Cat de mult arata a text de concurs: cuvinte cunoscute si indicative, fata de lungime.</summary>
    internal static double TextQuality(string text)
    {
        int words = 0, good = 0;
        foreach (var w in text.Split(' ', '\n', '\r'))
        {
            if (w.Length == 0) continue;
            words++;
            if (Vocabulary.Contains(w) || LooksLikeCall(w) || (w.Length == 3 && w.All(char.IsDigit)) || w.StartsWith("RYRY")) good++;
        }
        return words == 0 ? 0 : (double)good / words;
    }

    private static readonly HashSet<string> Vocabulary = new(StringComparer.Ordinal)
    {
        "CQ", "DE", "TEST", "TU", "599", "5NN", "K", "KN", "PSE", "QRZ", "QRZ?", "AR", "SK", "73", "TNX", "TKS", "UR", "RST",
        "NAME", "QTH", "LOC", "MSG", "DX", "GL", "BK", "NR", "QSL", "AGN", "HW", "CPY", "FB", "OM", "ES", "GM", "GA", "GE",
    };

    private static bool LooksLikeCall(string w)
    {
        if (w.Length < 3 || w.Length > 10) return false;
        int digits = w.Count(char.IsDigit), letters = w.Count(char.IsLetter);
        return digits >= 1 && digits <= 2 && letters >= 2 && letters + digits + w.Count(c => c == '/') == w.Length && char.IsLetter(w[^1]);
    }

    private void Decoded(SkimmerStation st, List<CtcToken> tokens)
    {
        if (tokens.Count == 0) return;
        long now = Interlocked.Read(ref _tick);
        var sb = new StringBuilder();
        foreach (var t in tokens)
        {
            long tt = TokenTick(st, t);
            if (tt <= st.SkipUntilTick) continue;   // decodat deja de decodorul de dinainte (alt pas)
            st.LastTokenTick = Math.Max(st.LastTokenTick, tt);
            char c = st.Codec.Decode(t.Index);   // si cele aruncate trec prin codec (LTRS/FIGS)
            if (!st.Transmitting(tt, now)) continue;
            if (st.Probe != null) { st.NormalTokens++; st.NormalScore += t.Score; }
            // o pauza fara niciun caracter (nici LTRS de asteptare): alta emisie, poate a altei statii (cel care
            // raspunde) - rand nou, ca "TU X CQ" sa nu se lipeasca de indicativul de dupa
            if (st.LastCharTick > 0 && DebugGapMarks && tt - st.LastCharTick > 3) sb.Append('\u001F').Append(Math.Min(99, tt - st.LastCharTick).ToString("00"));
            else if (st.LastCharTick > 0 && tt - st.LastCharTick > TransmissionGapTicks) sb.Append('\n');
            st.LastCharTick = Math.Max(st.LastCharTick, tt);
            if (c != '\0') sb.Append(c);
        }
        if (sb.Length > 0) AddText(st, sb.ToString());
    }

    /// <summary>Textul provizoriu al statiei: tokenii neconfirmati ai ultimei ferestre, pe o copie a codecului.</summary>
    private void Provisional(SkimmerStation st, DeepRttyStream deep)
    {
        var pending = deep.PendingTokens();
        if (pending.Count == 0) { st.ProvisionalText = ""; return; }
        long now = Interlocked.Read(ref _tick);
        var codec = st.Codec.Copy();
        var sb = new StringBuilder();
        foreach (var t in pending)
        {
            long tt = TokenTick(st, t);
            if (tt <= st.SkipUntilTick) continue;
            char c = codec.Decode(t.Index);
            if (c == '\0' || !st.Transmitting(tt, now)) continue;
            sb.Append(c);
        }
        st.ProvisionalText = sb.ToString();
    }

    private void AddText(SkimmerStation st, string t)
    {
        lock (st.Buffer)
        {
            st.Buffer.Append(t);
            if (st.Buffer.Length > SkimmerStation.MaxText) st.Buffer.Remove(0, st.Buffer.Length - SkimmerStation.MaxText);
        }
        if (t.Any(c => !char.IsWhiteSpace(c)))
        {
            st.CharCount += t.Count(c => !char.IsWhiteSpace(c));
            st.TextTick = Interlocked.Read(ref _tick);
            st.LastTextUtc = DateTime.UtcNow;
        }
        if (st.Verified) try { Text?.Invoke(st, t); } catch { }
    }

    private void Analyze()
    {
        int n = FftSize;
        for (int i = 0, j = _ringPos; i < n; i++)
        {
            _re[i] = _ring[2 * j] * _win[i];
            _im[i] = _ring[2 * j + 1] * _win[i];
            if (++j == n) j = 0;
        }
        _fft.Forward(_re, _im);
        if (!Impulse(n))
        {
            const float a = (float)(TickSeconds / 1.5);   // medie pe ~1,5 s
            for (int k = 0; k < n; k++)
            {
                float pw = _re[k] * _re[k] + _im[k] * _im[k];
                _avg[k] += (pw - _avg[k]) * a;
            }
        }
        long tick = Interlocked.Increment(ref _tick);
        if (tick % 2 == 0 && SpectrumRow != null)
        {
            var row = new float[n];
            for (int i = 0; i < n; i++) row[i] = (float)(10 * Math.Log10(_avg[(i + n / 2) % n] + 1e-20));
            try { SpectrumRow(row); } catch { }
        }
        if (tick % 5 == 0) Detect(tick);
    }

    /// <summary>
    /// Cadrul FFT curent are o descarcare: mediana puterii pe linii mult peste cea obisnuita. Referinta urmareste incet
    /// cadrele curate; dupa <see cref="BlankMaxRun"/> cadre la rand peste prag se muta pe nivelul nou.
    /// </summary>
    private bool Impulse(int n)
    {
        if (!ImpulseBlanker) return false;
        int m = n / MedianStep;
        if (_medBuf.Length != m) _medBuf = new float[m];
        for (int i = 0; i < m; i++)
        {
            int k = i * MedianStep;
            _medBuf[i] = _re[k] * _re[k] + _im[k] * _im[k];
        }
        Array.Sort(_medBuf);
        double med = _medBuf[m / 2];
        if (_medRef <= 0) { _medRef = med; return false; }
        if (med > ImpulseFactor * _medRef)
        {
            if (++_blankRun <= BlankMaxRun)
            {
                Interlocked.Increment(ref _blanked);
                return true;
            }
            _medRef = med;   // nivel nou, nu o descarcare
        }
        _blankRun = 0;
        _medRef += (med - _medRef) * 0.03;
        return false;
    }

    /// <summary>Linia FFT (0...N-1) -&gt; frecventa fata de centru (Hz, negativa sub centru), fara oglindire.</summary>
    private double BinOffset(double k) => (k < FftSize / 2.0 ? k : k - FftSize) * BinHz;

    private void Detect(long tick)
    {
        int n = FftSize;
        // zgomotul: percentila 20 a puterii medii pe o fereastra de 256 de linii care aluneca in pasi de 32, cu
        // interpolare intre pasi (in benzile pline mediana ar cadea pe semnale). Blocuri fixe faceau trepte: cele doua
        // tonuri ale unei statii de o parte si de alta a granitei iesau cu SNR-uri diferite cu cativa dB.
        const int B = 256, H = 32;
        int steps = (n + H - 1) / H;
        if (_floorHop.Length < steps) _floorHop = new float[steps];
        for (int j = 0; j < steps; j++)
        {
            int len = Math.Min(B, n);
            int from = Math.Clamp(j * H + H / 2 - len / 2, 0, n - len);
            for (int t = 0; t < len; t++) _sort[t] = _avg[(from + t + n / 2) % n];
            Array.Sort(_sort, 0, len);
            _floorHop[j] = _sort[len / 5];
        }
        for (int i = 0; i < n; i++)
        {
            double x = (i - H / 2.0) / H;
            int j0 = Math.Clamp((int)Math.Floor(x), 0, steps - 1), j1 = Math.Min(j0 + 1, steps - 1);
            double f = Math.Clamp(x - j0, 0, 1);
            _floor[(i + n / 2) % n] = (float)(_floorHop[j0] + (_floorHop[j1] - _floorHop[j0]) * f);
        }
        float thr = (float)Math.Pow(10, DetectDb / 10);
        int edge = (int)(n * EdgeFraction);
        int dc = (int)Math.Ceiling(DcGuardHz / BinHz);

        // varfuri: maxime locale (+-2 linii) peste prag, in ordinea frecventei, cu pozitia interpolata
        var peaks = new List<(double Hz, float Power, float Snr)>();
        for (int i = edge; i < n - edge; i++)
        {
            int k = (i + n / 2) % n;
            if (k <= dc || k >= n - dc) continue;
            float h = _avg[k];
            if (h < _floor[k] * thr) continue;
            int k1 = (k - 1 + n) % n, k2 = (k + 1) % n;
            if (h < _avg[k1] || h < _avg[k2] || h < _avg[(k - 2 + n) % n] || h < _avg[(k + 2) % n]) continue;
            double y0 = Math.Log(_avg[k1] + 1e-30), y1 = Math.Log(h + 1e-30), y2 = Math.Log(_avg[k2] + 1e-30);
            double den = y0 - 2 * y1 + y2;
            double off = Math.Abs(den) < 1e-12 ? 0 : Math.Clamp(0.5 * (y0 - y2) / den, -0.5, 0.5);
            peaks.Add((BinOffset(k + off), h, h / Math.Max(_floor[k], 1e-30f)));
        }

        // perechi: doua varfuri la 170 Hz (+-15), cu niveluri apropiate (cel mult 15 dB intre ele)
        var pairs = new List<(double Center, double Snr, double Level)>();
        for (int i = 0; i < peaks.Count; i++)
        {
            int best = -1;
            double bestErr = 15;
            for (int j = i + 1; j < peaks.Count && peaks[j].Hz - peaks[i].Hz <= ShiftHz + 15; j++)
            {
                double err = Math.Abs(peaks[j].Hz - peaks[i].Hz - ShiftHz);
                float ratio = peaks[i].Power / peaks[j].Power;
                if (err <= bestErr && ratio < 31.6f && ratio > 1 / 31.6f) { best = j; bestErr = err; }
            }
            if (best < 0) continue;
            var lo = peaks[i]; var hi = peaks[best];
            pairs.Add(((lo.Hz + hi.Hz) / 2, 10 * Math.Log10(Math.Min(lo.Snr, hi.Snr)), Math.Min(lo.Power, hi.Power)));
        }

        // benzile laterale ale modulatiei fac si ele "perechi" langa una reala, iar doua statii RTTY nu pot sta asa
        // incat sa-si suprapuna tonurile (TonesClash). In benzile pline perechile fac lanturi: Mark-ul unei statii cu
        // Space-ul vecinei e o pereche falsa care se suprapune cu amandoua. Fiecare ton e al unei singure statii, deci
        // verigile din mijloc vin la urma; intai cele deja confirmate ca RTTY, apoi cele mai tari. Perechile respinse deja (FT8, CW, tonuri de la statii diferite) nu
        // mai concureaza deloc.
        HashSet<int> confirmed;
        lock (_lock)
        {
            // ...si nici benzile laterale ale lor (manipularea unui CW tare face perechi la sute de Hz in jur)
            pairs.RemoveAll(p => _rejected.Any(x => Math.Abs(x.OffsetHz - p.Center) <= 60 || InSkirt((x.OffsetHz, 0, x.Level), p)));
            confirmed = pairs.Select((p, i) => (p, i))
                .Where(x => _stations.Any(st => st.Verified && !st.Idle && Math.Abs(st.OffsetHz - x.p.Center) <= 40))
                .Select(x => x.i).ToHashSet();
        }
        // veriga din mijloc: se suprapune pe ambele parti cu perechi cel putin la fel de tari (cu 6 dB rezerva)
        bool Middle((double Center, double Snr, double Level) p) =>
            pairs.Any(q => q.Center < p.Center && q.Snr >= p.Snr - 6 && TonesClash(q.Center - p.Center)) &&
            pairs.Any(q => q.Center > p.Center && q.Snr >= p.Snr - 6 && TonesClash(q.Center - p.Center));
        var middle = pairs.Select(Middle).ToArray();
        var order = Enumerable.Range(0, pairs.Count)
            .OrderBy(i => middle[i]).ThenByDescending(i => confirmed.Contains(i)).ThenByDescending(i => pairs[i].Snr).ToList();
        var kept = new List<(double Center, double Snr, double Level)>();
        foreach (int i in order)
        {
            var p = pairs[i];
            if (kept.Any(k => TonesClash(k.Center - p.Center) || InSkirt(k, p))) continue;
            kept.RemoveAll(k => InSkirt(p, k));   // o pereche slaba aleasa inainte era banda laterala a acesteia
            kept.Add(p);
        }
        pairs = kept;

        var allowed = Allowed;
        if (allowed != null) pairs.RemoveAll(p => !allowed(CenterHz + (long)Math.Round(p.Center + ShiftHz / 2)));

        var added = new List<SkimmerStation>();
        var removed = new List<SkimmerStation>();
        var events = Event != null ? new List<SkimmerEvent>() : null;
        lock (_lock)
        {
            foreach (var p in pairs)
            {
                // statie existenta aproape: frecventa urmarita lin
                var st = _stations.FirstOrDefault(s => Math.Abs(s.OffsetHz - p.Center) <= 40);
                if (st != null)
                {
                    st.OffsetHz += (p.Center - st.OffsetHz) * 0.3;
                    if (st.Idle)
                    {
                        // a revenit: decodorul nou (cu istoricul) continua textul de dinainte
                        events?.Add(Ev(SkimmerEventKind.Back, st, $"reaparuta dupa {(tick - st.SeenTick) * TickSeconds:F0} s"));
                        st.Idle = false;
                        st.TextTick = tick;
                        lock (st.Buffer) if (st.Buffer.Length > 0 && st.Buffer[^1] != ' ') st.Buffer.Append(' ');
                    }
                    st.SeenTick = tick;
                    st.MarkSeen(tick);
                    st.LastSeenUtc = DateTime.UtcNow;
                    st.SnrDb = p.Snr;
                    st.Level = p.Level;
                    Place(st);
                    continue;
                }
                // pe o frecventa unde s-a gasit FT8 / CW / purtatoare: nimic, o vreme
                if (_rejected.Any(x => Math.Abs(x.OffsetHz - p.Center) <= 60)) continue;
                // candidat: devine statie dupa 3 detectii la rand (~1,5 s), ca zgomotul sa nu faca statii
                var c = _candidates.FirstOrDefault(x => Math.Abs(x.OffsetHz - p.Center) <= 30);
                if (c == null) _candidates.Add(c = new Candidate { OffsetHz = p.Center });
                else c.OffsetHz += (p.Center - c.OffsetHz) * 0.5;
                c.Hits = c.Tick == tick - 5 ? c.Hits + 1 : 1;
                c.Tick = tick;
                if (c.Hits >= 3 && _stations.Count(s => !s.Idle) < MaxStations)
                {
                    _candidates.Remove(c);
                    st = new SkimmerStation(_nextId++, c.OffsetHz) { SeenTick = tick, SnrDb = p.Snr, Level = p.Level, TextTick = tick, CreatedTick = tick };
                    st.MarkSeen(tick);
                    st.Codec.UsTty = UsTty;
                    Place(st);
                    _stations.Add(st);
                    events?.Add(Ev(SkimmerEventKind.Found, st, "pereche Mark/Space vazuta de 3 ori la rand"));

                }
            }
            _candidates.RemoveAll(c => c.Tick != tick);
            _rejected.RemoveAll(x => x.UntilTick < tick);

            // verificarea pe canal: RTTY -> apare in lista; altceva -> scoasa, frecventa ignorata o vreme
            for (int i = _stations.Count - 1; i >= 0; i--)
            {
                var s = _stations[i];
                if (s.Verified) continue;
                if (s.Verifier.Verdict == RttyVerdict.Rtty)
                {
                    s.Verified = true;
                    added.Add(s);
                    events?.Add(Ev(SkimmerEventKind.Verified, s, "verificarea pe canal: RTTY"));
                }
                else if (InFocus(s))
                {
                    // Pile Up: fiecare emisie conteaza (un 599 tine 2-3 s), deci fara asteptarea verificarii
                    s.Verified = true;
                    added.Add(s);
                    events?.Add(Ev(SkimmerEventKind.Verified, s, "in fereastra Pile Up: decodata fara verificare"));
                }
                else if (s.Verifier.Verdict == RttyVerdict.NotRtty)
                {
                    _stations.RemoveAt(i);
                    removed.Add(s);
                    _rejected.Add((s.OffsetHz, tick + (long)(RejectSeconds / TickSeconds), s.Level));
                    events?.Add(Ev(SkimmerEventKind.Rejected, s, $"verificarea pe canal: nu e RTTY, frecventa ignorata {RejectSeconds:F0} s"));
                }
            }

            // doua statii pe aceeasi pereche: ramane cea care a decodat mai mult
            for (int i = _stations.Count - 1; i >= 0; i--)
            {
                var s = _stations[i];
                var other = _stations.FirstOrDefault(o => o != s && TonesClash(o.OffsetHz - s.OffsetHz));
                if (other == null) continue;
                // una confirmata, dar pe care alegerea perechilor n-o mai vede, nu blocheaza perechea aleasa acum:
                // pleaca ea, mai jos, dupa 3 s (altfel o pereche falsa confirmata o data ar tine locul pentru totdeauna)
                if (other.Idle == s.Idle && other.Verified != s.Verified && Math.Abs(s.SeenTick - other.SeenTick) > 10) continue;
                // o statie in pauza nu ocupa nimic: pleaca doar daca alta emite chiar pe locul ei (nu doar pe un ton comun)
                if ((s.Idle || other.Idle) && (s.Idle == other.Idle || Math.Abs(s.OffsetHz - other.OffsetHz) >= MinCenterHz)) continue;
                // doua statii adevarate cu un ton comun (mijloacele la ~170 Hz), fiecare cu indicativul ei: raman amandoua
                if (s.Verified && other.Verified && Math.Abs(s.OffsetHz - other.OffsetHz) >= MinCenterHz &&
                    OwnStation(s) && OwnStation(other)) continue;
                // Pile Up: un apelant nou al carui Mark cade pe Space-ul altuia (la 170 Hz) n-are inca text cu care sa
                // castige; are cateva secunde sa-si decodeze indicativul (altfel e scos la fiecare emisie)
                if (Math.Abs(s.OffsetHz - other.OffsetHz) >= MinCenterHz &&
                    (FocusNewcomer(s, tick) || FocusNewcomer(other, tick))) continue;
                var loser = other.Idle != s.Idle ? (s.Idle ? s : other)
                    : other.Verified != s.Verified ? (s.Verified ? other : s)
                    : other.CharCount > s.CharCount || (other.CharCount == s.CharCount && other.Id < s.Id) ? s : other;
                var winner = loser == s ? other : s;
                if (!loser.Idle && tick - loser.SeenTick > 10 && OwnStation(loser))
                {
                    events?.Add(Ev(SkimmerEventKind.Idle, loser, $"perechea luata de #{winner.Id}", text: true));
                    GoIdle(loser);
                    continue;
                }
                _stations.Remove(loser);
                removed.Add(loser);
                events?.Add(Ev(SkimmerEventKind.Removed, loser,
                    $"pereche comuna cu #{winner.Id} ({(loser.Idle ? "era in pauza" : !loser.Verified && winner.Verified ? "neconfirmata" : $"{loser.CharCount} fata de {winner.CharCount} car.")})", text: true));
                i = Math.Min(i, _stations.Count);
            }

            // statii pe care alegerea perechilor le-a pierdut (o banda laterala sau o pereche falsa dintr-un lant):
            // nevazute de 3 s, langa o statie vazuta acum cu care se suprapun, ies (altfel textul lor, gunoi, le-ar tine)
            for (int i = _stations.Count - 1; i >= 0; i--)
            {
                var s = _stations[i];
                if (tick - s.SeenTick <= 30) continue;
                var me = (s.OffsetHz, s.SnrDb, s.Level);
                // inca neconfirmata si nevazuta de 3 s: nu mai e nimic de verificat acolo
                var near = _stations.FirstOrDefault(o => o != s && tick - o.SeenTick <= 10 &&
                    (TonesClash(o.OffsetHz - s.OffsetHz) || InSkirt((o.OffsetHz, o.SnrDb, o.Level), me)));
                if (!s.Verified || near != null)
                {
                    // o statie adevarata care doar a tacut langa o vecina care emite: are indicativul ei, nu al vecinei
                    if (s.Idle) continue;
                    string why = near == null ? "neconfirmata, nevazuta 3 s" : $"nevazuta 3 s langa #{near.Id}, care emite";
                    if (OwnStation(s)) { events?.Add(Ev(SkimmerEventKind.Idle, s, why, text: true)); GoIdle(s); continue; }
                    _stations.RemoveAt(i);
                    removed.Add(s);
                    events?.Add(Ev(SkimmerEventKind.Removed, s, why + (s.Verified ? " (indicativul din text e al unei vecine sau lipseste)" : ""), text: true));
                }
            }

            // confirmata, dar DeepRTTY n-a scos din ea niciun caracter in SilentSeconds: o pereche formata din tonurile a
            // doua statii vecine (trece verificarea, dar nu e o statie); frecventa ignorata o vreme
            long silent = (long)(SilentSeconds / TickSeconds);
            for (int i = _stations.Count - 1; i >= 0; i--)
            {
                var s = _stations[i];
                if (s.Deep == null || s.CharCount > 0 || tick - s.DecoderTick <= silent) continue;
                _stations.RemoveAt(i);
                removed.Add(s);
                events?.Add(Ev(SkimmerEventKind.Removed, s, $"DeepRTTY fara niciun caracter in {SilentSeconds:F0} s, frecventa ignorata {RejectSeconds:F0} s"));
                _rejected.Add((s.OffsetHz, tick + (long)(RejectSeconds / TickSeconds), s.Level));
            }

            // statii tacute: cele confirmate, cu text, trec in pauza (decodorul liber, textul ramane in lista
            // KeepIdleSeconds); celelalte, nici vazute, nici text de DropAfterSeconds, se scot
            long drop = (long)(DropAfterSeconds / TickSeconds), idle = (long)(IdleAfterSeconds / TickSeconds),
                keep = (long)(KeepIdleSeconds / TickSeconds);
            for (int i = _stations.Count - 1; i >= 0; i--)
            {
                var s = _stations[i];
                if (s.Idle)
                {
                    if (tick - s.SeenTick > keep)
                    {
                        _stations.RemoveAt(i); removed.Add(s);
                        events?.Add(Ev(SkimmerEventKind.Removed, s, $"in pauza peste {KeepIdleSeconds:F0} s", text: true));
                    }
                }
                else if (s.Verified && s.CharCount > 0)
                {
                    if (tick - s.SeenTick > idle && tick - s.TextTick > idle)
                    {
                        events?.Add(Ev(SkimmerEventKind.Idle, s, $"nevazuta si fara text {IdleAfterSeconds:F0} s", text: true));
                        GoIdle(s);
                    }
                }
                else if (tick - s.SeenTick > drop && tick - s.TextTick > drop)
                {
                    _stations.RemoveAt(i); removed.Add(s);
                    events?.Add(Ev(SkimmerEventKind.Removed, s,
                        $"nevazuta si fara text {DropAfterSeconds:F0} s ({(s.Verified ? "niciun caracter" : "neconfirmata")})", text: true));
                }
            }

            AssignDecoders();
        }
        Raise(events);
        foreach (var s in removed) { s.Deep = null; s.Mixer = null; s.Probe = null; if (s.Verified) try { StationRemoved?.Invoke(s); } catch { } }
        foreach (var s in added) try { StationAdded?.Invoke(s); } catch { }
    }

    /// <summary>
    /// Benzile laterale ale manipularii unei statii foarte puternice (din ritmul de 45,45 Bd) fac si ele "perechi"
    /// la 170 Hz, mai slabe cu ~45 dB la 340 Hz si tot mai slabe cu departarea (masurat: ~35 dB pe decada). O
    /// pereche mai slaba decat <see cref="SkirtDb"/> fata de una mai tare de langa ea e o banda laterala, nu o statie.
    /// </summary>
    private static bool InSkirt((double Center, double Snr, double Level) strong, (double Center, double Snr, double Level) p)
    {
        double d = Math.Abs(strong.Center - p.Center);
        if (d > SkirtMaxHz || strong.Level <= p.Level) return false;
        return 10 * Math.Log10(strong.Level / Math.Max(p.Level, 1e-30)) > SkirtDb(d);
    }

    /// <summary>
    /// In jurul centrului (linia de continuu a receptorului) nu se cauta varfuri. Doar linia ingusta a continuului:
    /// o statie cu un ton de fiecare parte a centrului (Mark +85, Space -85) se gaseste si ea.
    /// </summary>
    public double DcGuardHz { get; set; } = 12;

    /// <summary>Cat de departe trebuie sa fie Mark-ul unei statii de Space-ul alteia ca sa se poata desparti (45,45 Bd).</summary>
    public const double ToneClearHz = 20;

    /// <summary>
    /// Doua perechi la <paramref name="distanceHz"/> intre mijloace nu pot fi amandoua statii: aceeasi statie sau o
    /// banda laterala (sub <see cref="MinCenterHz"/>), ori Mark-ul uneia peste Space-ul celeilalte (la ~170 Hz). In concursuri statiile stau
    /// si la 90-130 Hz una de alta, cu tonurile intercalate: acelea se pot decoda.
    /// </summary>
    public static bool TonesClash(double distanceHz)
    {
        double d = Math.Abs(distanceHz);
        return d < MinCenterHz || Math.Abs(d - ShiftHz) < ToneClearHz;
    }

    /// <summary>
    /// Sub atat intre mijloace, perechea mai slaba e din benzile laterale ale celei tari (masurat: o "pereche" la
    /// ~65 Hz, cu ~14 dB mai slaba, pe care canalul ei o vede manipulata ca pe statia adevarata). Statiile reale
    /// intercalate din concursuri stau la 90 Hz si peste.
    /// </summary>
    public const double MinCenterHz = 80;

    /// <summary>Cat de jos sunt benzile laterale ale unei statii la <paramref name="distanceHz"/> de ea (dB), cu rezerva.</summary>
    public static double SkirtDb(double distanceHz) => distanceHz >= MinSpacingHz
        ? 38 + 35 * Math.Log10(distanceHz / 340)
        // mai aproape (intre MinCenterHz si MinSpacingHz): statiile intercalate reale sunt cel mult ~11 dB sub vecina,
        // "perechile" din benzile laterale ale uneia tari (la ~80-90 Hz) cu 13 dB si mai mult
        : 12 + (38 + 35 * Math.Log10(MinSpacingHz / 340) - 12) * Math.Clamp((distanceHz - MinCenterHz) / (MinSpacingHz - MinCenterHz), 0, 1);

    /// <summary>Mai departe de atat benzile laterale sunt sub ~60 dB: orice pereche e o statie.</summary>
    public const double SkirtMaxHz = 1500;

    /// <summary>Frecventa RF a Mark-ului si mixerul pe centrul nou (sub lacat).</summary>
    private void Place(SkimmerStation st)
    {
        st.MarkHz = CenterHz + (long)Math.Round(st.OffsetHz + ShiftHz / 2);
        if (st.Mixer != null && Math.Abs(st.Mixer.MixHz - st.OffsetHz) > 2) st.Mixer.Retune(st.OffsetHz);
    }

    /// <summary>DeepRTTY pe cele mai puternice statii fara decodor, pana la <see cref="MaxDecoders"/> (sub lacat).</summary>
    private void AssignDecoders()
    {
        // canalul (si verificarea RTTY) pentru fiecare statie cu loc; DeepRTTY doar daca exista model.
        // Intai statiile confirmate, apoi cele mai puternice.
        int max = DecoderLimit;
        int have = _stations.Count(s => s.Mixer != null);
        if (have < max)
        {
            foreach (var s in _stations.Where(s => s.Mixer == null && !s.Idle).OrderByDescending(InFocus).ThenByDescending(InPriority).ThenByDescending(s => s.Verified).ThenByDescending(s => s.Level))
            {
                if (have >= max) break;
                s.Mixer = new ChannelMixer(SampleRate, s.OffsetHz) { Invert = s.Inverted };
                if (_inference != null)
                {
                    s.Deep = NewDeep(s, HopOf(s));
                    s.DecoderTick = _tick;
                    s.NormalTokens = 0; s.NormalScore = 0;
                    s.Probe = s.PolarityKnown ? null : new PolarityProbe
                    {
                        Deep = NewDeep(s, s.Deep.Hop), Codec = { UsTty = UsTty },
                    };
                }
                s.NeedsHistory = true;
                have++;
            }
        }
        // statia lucrata (sau iesita din prioritate): alt pas, iar proba de polaritate (daca mai e) trece si ea pe el
        if (_inference != null)
            foreach (var s in _stations)
                if (s.Deep is { } d && !s.NeedsHistory && d.Hop != HopOf(s)) Rehop(s, d);
        _decoding = _stations.Where(s => s.Mixer != null).ToArray();
    }

    /// <summary>
    /// Decodorul statiei pe alt pas: textul neconfirmat al celui vechi se ia asa cum e, iar cel nou primeste istoricul
    /// (ca la orice decodor nou) si sare peste caracterele deja decodate.
    /// </summary>
    private void Rehop(SkimmerStation s, DeepRttyStream old)
    {
        List<CtcToken> rest;
        lock (old) rest = old.Finish();
        Decoded(s, rest);
        s.SkipUntilTick = s.LastTokenTick + 1;
        s.ProvisionalText = "";
        s.Deep = NewDeep(s, HopOf(s));
        // proba o ia de la capat pe acelasi istoric
        if (s.Probe != null) s.Probe = new PolarityProbe { Deep = NewDeep(s, s.Deep.Hop), Codec = { UsTty = UsTty } };
        s.NeedsHistory = true;
    }

    // ------------------------------------------------------------------
    // Procesor prea incet: mai putine decodoare in loc de IQ aruncat (IQ aruncat strica decodarea tuturor)
    // ------------------------------------------------------------------

    private int _loadLimit = int.MaxValue;
    private long _lastShed, _calmSince;

    /// <summary>Cate statii se decodeaza acum: <see cref="MaxDecoders"/>, mai putine daca procesorul nu tine pasul.</summary>
    public int DecoderLimit => Math.Max(1, Math.Min(MaxDecoders, _loadLimit));

    /// <summary>Numarul de decodoare a fost redus ca procesorul sa tina pasul.</summary>
    public bool LoadLimited => _loadLimit < MaxDecoders;

    /// <summary>Intarzierea peste care se renunta la decodoarele celor mai slabe statii (secunde).</summary>
    public double ShedSeconds { get; set; } = 1.5;

    private double _busySeconds, _audioSeconds;

    /// <summary>
    /// Incarcarea skimmer-ului: timpul de procesare fata de durata IQ-ului, pe ultimele ~8 s (0,4 = 40% din timpul
    /// real). Peste 1 procesorul nu mai tine pasul. Ce face DeepRTTY pe mai multe nuclee intra o singura data (timpul
    /// pe ceas), deci e chiar rezerva ramasa, nu procentul unui nucleu. NaN pana la primele secunde si cand nu mai vine IQ.
    /// </summary>
    public double Load => Environment.TickCount64 - _lastBlockMs > 3000 ? double.NaN : _load;   // nimic de 3 s: oprit / WAV terminat
    private double _load = double.NaN;
    private long _lastBlockMs;

    private void MeasureLoad(double busy, double audio)
    {
        _lastBlockMs = Environment.TickCount64;
        _busySeconds += busy;
        _audioSeconds += audio;
        if (_audioSeconds < 2) return;
        double now = _busySeconds / _audioSeconds;
        // ferestre de 2 s, medie exponentiala (~8 s): un pas DeepRTTY (o data la 4 s) nu face valul
        _load = double.IsNaN(_load) ? now : _load + (now - _load) * 0.25;
        _busySeconds = _audioSeconds = 0;
    }

    private long _lagWindowStart;
    private double _lagWindowMin, _lagTrough;

    private void LimitEvent(string reason)
    {
        if (Event == null) return;
        try { Event(new SkimmerEvent(SkimmerEventKind.DecoderLimit, Interlocked.Read(ref _tick) * TickSeconds, 0, 0, 0, false, 0, null, reason, null)); }
        catch { }
    }

    private void AdaptLoad()
    {
        long now = Environment.TickCount64;
        // DeepRTTY lucreaza pe toate statiile in acelasi bloc, o data pe pas: intarzierea sare atunci si scade la loc
        // pana la pasul urmator. Conteaza minimul pe un pas intreg: daca nici atunci coada nu se goleste, procesorul
        // chiar nu tine pasul (altfel un varf trecator ar taia decodoare pe un procesor care face fata in medie).
        double current = PendingSeconds;
        long period = (long)(DeepHop * 1000.0 / DeepRttyConst.SampleRate) + 500;
        if (_lagWindowStart == 0 || now - _lagWindowStart > period)
        {
            _lagTrough = _lagWindowStart == 0 ? 0 : _lagWindowMin;
            _lagWindowStart = now;
            _lagWindowMin = current;
        }
        else _lagWindowMin = Math.Min(_lagWindowMin, current);
        double lag = _lagTrough;
        if (lag > ShedSeconds)
        {
            _calmSince = 0;
            if (now - _lastShed < period) return;   // dupa o reducere, un pas intreg cu noul numar
            _lastShed = now;
            lock (_lock)
            {
                int active = _decoding.Length;
                if (active <= 2) return;
                _loadLimit = Math.Max(2, active * 3 / 4);
                // pastreaza statiile confirmate si cele mai puternice
                var keep = _decoding.OrderByDescending(InFocus).ThenByDescending(InPriority).ThenByDescending(s => s.Verified).ThenByDescending(s => s.Level).Take(_loadLimit).ToHashSet();
                foreach (var s in _decoding) if (!keep.Contains(s)) { s.Mixer = null; s.Deep = null; s.Probe = null; }
                _decoding = _stations.Where(s => s.Mixer != null).ToArray();
            }
            LimitEvent($"procesorul nu tine pasul (intarziere {lag:F1} s): {_loadLimit} decodoare din {MaxDecoders}");
        }
        else if (_loadLimit < MaxDecoders && lag < 0.3)
        {
            if (_calmSince == 0) _calmSince = now;
            else if (now - _calmSince > 20_000)
            {
                // a tinut pasul 20 s: inca doua statii
                _calmSince = now;
                lock (_lock) { _loadLimit = _decoding.Length + 2 >= MaxDecoders ? int.MaxValue : _decoding.Length + 2; AssignDecoders(); }
                LimitEvent($"a tinut pasul 20 s: {DecoderLimit} decodoare din {MaxDecoders}");
            }
        }
    }
}
