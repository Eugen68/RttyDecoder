namespace RttyDecoder.Core.Dsp;

/// <summary>
/// Decodor RTTY "pe caracter intreg" (maximum likelihood), scris de la zero dupa ideea din GTTY.
/// Nu are ceas de bit: pentru un moment de start citeste cele 7 celule ale caracterului (start,
/// 5 biti de date, stop) din energia Mark/Space integrata pe cate un bit si alege startul cu cea
/// mai buna potrivire. Codul cel mai probabil e semnul fiecarei celule de date.
/// <para>Odata prins semnalul, emitatorul (o masina) trimite caracterele unul dupa altul: urmatorul
/// incepe la o perioada de caracter dupa cel curent, deci se citeste acolo chiar daca e slab
/// (fading) - decodoarele cu ceas de bit cauta din nou fiecare start si pierd mai mult decat a
/// durat fading-ul. Caracterele nesigure se tin deoparte: ies cand semnalul revine, se arunca
/// daca nu revine. Pe zgomot nu se prinde nimic: primul caracter trebuie sa aiba toate celulele
/// hotarate si raport peste zgomot, iar urmatoarele doua trebuie sa fie sigure la locul prezis.</para>
/// <para>W6IWI (eroare pe toata transmisia, ca la bench_rtty din GTTY): 40 m 1,45%, 20 m 0,99%
/// (Chebyshev 2,68% / 1,57%); 0 caractere pe 2 x 5 minute de zgomot.</para>
/// </summary>
public sealed class MlCharDecoder
{
    /// <summary>Un caracter: codul ITA2 (5 biti) si siguranta lui (celula cea mai slaba, ~0..1).</summary>
    public Action<int, double>? CharDecoded;

    private const int PerBit = 16;            // esantioane decimate pe bit
    private const int Ring = 8192;            // ~11 s de celule
    private const double Acquire = 0.40;      // fiecare celula a primului caracter
    private const double Sure = 0.22;         // caracter sigur cand semnalul e prins
    private const double IdleMark = 0.35;     // Mark clar unde trebuia startul = pauza de tastare
    private const double MinSnr = 2.6;        // amplitudinea tonurilor fata de zgomotul lor
    private const int Confirm = 3;            // caractere sigure la rand pana se scrie ceva
    private const int MaxHeld = 10;           // ~1,6 s de fading tinute in asteptare
    private const double Window = 0.2;        // cautarea startului in jurul prezicerii (biti)
    private const double TimingGain = 0.5;    // cat din abaterea masurata corecteaza prezicerea
    private const double OtherTone = 0.3;     // amplitudinea minima a unui ton fata de celalalt
    private const double PauseSec = 3;        // pauza pe Mark dupa care semnalul e luat tot ca prins
    private const double AtcAttack = 0.05, AtcDecay = 0.004, NoiseRate = 0.01;

    private readonly double _sr;
    private readonly double _shiftHz;
    private readonly int _n;        // esantioane audio pe bit (integrarea)
    private readonly int _dec;      // decimare
    private readonly double _bit;   // bit in esantioane decimate

    // oscilatoare (fazor rotit) si integratoarele glisante pe un bit
    private double _omRe = 1, _omIm, _osRe = 1, _osIm, _stepMRe, _stepMIm, _stepSRe, _stepSIm;
    private readonly double[] _bufMr, _bufMi, _bufSr, _bufSi;
    private int _pos, _decCount;
    private double _mr, _mi, _sre, _si;

    private readonly float[] _d = new float[Ring];
    private readonly float[] _snr = new float[Ring];
    private readonly float[] _raw = new float[Ring];   // Mark - Space brut: varful corect si cand ATC-ul inca se regleaza
    private long _w;                // urmatorul index decimat
    private double _am = 1e-6, _as = 1e-6, _nm = 1e-7, _ns = 1e-7;

    private bool _locked, _confirmed;
    private double _search;         // cautare libera: urmatorul start incercat
    private double _next;           // semnal prins: startul prezis
    private double _period;
    private double _lastSure = double.NaN;
    private int _sureRun;
    private bool _pause;            // cautare dupa o pauza de tastare: purtatoarea a ramas pe Mark
    private long _pauseFrom;
    private int _unclear;           // esantioane la rand fara Mark si fara Space clar (in pauza)
    private readonly List<(int Code, double Q, double T)> _held = new();

    public MlCharDecoder(double sampleRate, double markHz, bool reverse = false, double shiftHz = 170, double baud = 45.45)
    {
        _sr = sampleRate;
        _n = Math.Max(4, (int)Math.Round(sampleRate / baud));
        _dec = Math.Max(1, (int)Math.Round(sampleRate / baud / PerBit));
        _bit = sampleRate / baud / _dec;
        _bufMr = new double[_n]; _bufMi = new double[_n]; _bufSr = new double[_n]; _bufSi = new double[_n];
        _shiftHz = shiftHz;
        Retune(markHz, reverse);
        Reset();
    }

    /// <summary>Inceputul ultimului caracter emis, in secunde de la pornirea decodorului.</summary>
    public double CharTime { get; private set; }

    /// <summary>Muta tonurile fara sa piarda starea (AFC, corectii mici de acord).</summary>
    public void Retune(double markHz, bool reverse)
    {
        double spaceHz = reverse ? markHz - _shiftHz : markHz + _shiftHz;
        double wm = 2 * Math.PI * markHz / _sr, ws = 2 * Math.PI * spaceHz / _sr;
        _stepMRe = Math.Cos(wm); _stepMIm = -Math.Sin(wm);
        _stepSRe = Math.Cos(ws); _stepSIm = -Math.Sin(ws);
    }

    /// <summary>Uita semnalul prins si caracterele tinute (alt semnal, CLEAR).</summary>
    public void Reset()
    {
        _locked = _confirmed = _pause = false;
        _search = _w;
        _period = 7.5 * _bit;
        _lastSure = double.NaN;
        _sureRun = 0;
        _held.Clear();
    }

    public void Process(ReadOnlySpan<float> x)
    {
        for (int i = 0; i < x.Length; i++) Step(x[i]);
    }

    /// <summary>PCM 16 biti.</summary>
    public void Process(ReadOnlySpan<short> x)
    {
        for (int i = 0; i < x.Length; i++) Step(x[i] / 32768.0);
    }

    private void Step(double v)
    {
        double ar = v * _omRe, ai = v * _omIm, br = v * _osRe, bi = v * _osIm;
        double t = _omRe * _stepMRe - _omIm * _stepMIm; _omIm = _omRe * _stepMIm + _omIm * _stepMRe; _omRe = t;
        t = _osRe * _stepSRe - _osIm * _stepSIm; _osIm = _osRe * _stepSIm + _osIm * _stepSRe; _osRe = t;
        _mr += ar - _bufMr[_pos]; _mi += ai - _bufMi[_pos];
        _sre += br - _bufSr[_pos]; _si += bi - _bufSi[_pos];
        _bufMr[_pos] = ar; _bufMi[_pos] = ai; _bufSr[_pos] = br; _bufSi[_pos] = bi;
        if (++_pos == _n)
        {
            _pos = 0;
            // o data pe bit: fazorii inapoi pe cercul unitate, sumele glisante refacute (rotunjiri)
            double gm = 1 / Math.Sqrt(_omRe * _omRe + _omIm * _omIm), gs = 1 / Math.Sqrt(_osRe * _osRe + _osIm * _osIm);
            _omRe *= gm; _omIm *= gm; _osRe *= gs; _osIm *= gs;
            _mr = _mi = _sre = _si = 0;
            for (int k = 0; k < _n; k++) { _mr += _bufMr[k]; _mi += _bufMi[k]; _sre += _bufSr[k]; _si += _bufSi[k]; }
        }
        if (++_decCount < _dec) return;
        _decCount = 0;
        Sample(Math.Sqrt(_mr * _mr + _mi * _mi), Math.Sqrt(_sre * _sre + _si * _si));
    }

    private void Sample(double m, double s)
    {
        // ATC: amplitudinea fiecarui ton cand domina, zgomotul lui cand domina celalalt
        if (m > 1.5 * s) { _am += (m > _am ? AtcAttack : AtcDecay) * (m - _am); _ns += NoiseRate * (s - _ns); }
        else if (s > 1.5 * m) { _as += (s > _as ? AtcAttack : AtcDecay) * (s - _as); _nm += NoiseRate * (m - _nm); }
        // un ton inca nevazut (Mark idle la pornire) se presupune de amplitudine apropiata de celalalt,
        // altfel zgomotul de pe el, raportat la ~0, pare semnal
        double am = Math.Max(_am, OtherTone * _as), aS = Math.Max(_as, OtherTone * _am);
        double dm = Math.Clamp((m - _nm) / Math.Max(am - _nm, 1e-12), -0.5, 1.5);
        double ds = Math.Clamp((s - _ns) / Math.Max(aS - _ns, 1e-12), -0.5, 1.5);
        int k = (int)(_w & (Ring - 1));
        _d[k] = (float)(dm - ds);
        _raw[k] = (float)(m - s);
        _snr[k] = (float)((_am + _as) / Math.Max(_nm + _ns, 1e-15));
        _w++;
        Run();
    }

    private double D(double t) => _d[(int)((long)Math.Round(t) & (Ring - 1))];

    /// <summary>Celula k a caracterului care incepe la t (integrarea se termina la sfarsitul bitului).</summary>
    private double Cell(double t, int k) => D(t + (k + 1) * _bit - 1);

    private (double Score, double Q, int Code) Char(double t)
    {
        double st = -Cell(t, 0), sp = Cell(t, 6);
        double score = st + sp, q = Math.Min(st, sp);
        int code = 0;
        for (int b = 0; b < 5; b++)
        {
            double v = Cell(t, b + 1);
            if (v > 0) code |= 1 << b;
            score += Math.Abs(v);
            q = Math.Min(q, Math.Abs(v));
        }
        return (score, q, code);
    }

    private double RawScore(double t)
    {
        double score = 0;
        for (int k = 0; k < 7; k++)
        {
            double v = _raw[(int)((long)Math.Round(t + (k + 1) * _bit - 1) & (Ring - 1))];
            score += k == 0 ? -v : k == 6 ? v : Math.Abs(v);
        }
        return score;
    }

    private (double T, (double Score, double Q, int Code) C) Best(double from, double to)
    {
        double best = from; var bc = Char(from);
        for (double t = Math.Ceiling(from); t <= to; t++)
        {
            var c = Char(t);
            if (c.Score > bc.Score) { bc = c; best = t; }
        }
        return (best, bc);
    }

    private bool Ready(double t) => t + 7.5 * _bit < _w;

    private void Run()
    {
        while (true)
        {
            if (_locked)
            {
                double half = Window * _bit;
                if (!Ready(_next + half)) return;
                var (best, bc) = Best(_next - half, _next + half);
                if (-Cell(best, 0) < -IdleMark && Cell(_next, 0) > IdleMark)
                {
                    // Mark curat unde trebuia startul: pauza de tastare. Ce era nesigur se arunca.
                    bool confirmed = _confirmed;
                    Unlock(_next);
                    // dupa o pauza pe Mark (purtatoarea ramane) urmatorul caracter nu mai asteapta confirmare
                    _pause = confirmed;
                    _pauseFrom = _w;
                    _unclear = 0;
                    continue;
                }
                if (bc.Q >= Sure)
                {
                    if (!double.IsNaN(_lastSure) && Math.Abs(best - _lastSure - _period) < 0.3 * _bit)
                        _period += 0.1 * (best - _lastSure - _period);
                    _lastSure = best;
                    _held.Add((bc.Code, bc.Q, best));
                    if (!_confirmed && ++_sureRun >= Confirm) _confirmed = true;
                    if (_confirmed) FlushHeld();
                    _next += TimingGain * (best - _next) + _period;
                }
                else if (!_confirmed)
                {
                    // inca neconfirmat: un caracter slab inseamna ca n-a fost semnal
                    Unlock(_next);
                }
                else
                {
                    // fading: citit la locul prezis, tinut pana se vede daca revine semnalul
                    _held.Add((bc.Code, Math.Max(bc.Q, 0), best));
                    _next += _period;
                    if (_held.Count > MaxHeld) Unlock(_next);
                }
            }
            else
            {
                double t = Math.Max(_search, _w - Ring + 3 * _bit);
                if (!Ready(t + _bit)) return;
                var c = Char(t);
                if (_pause)
                {
                    // pauza se termina daca dispare Mark-ul (zgomot, nu idle) sau dureaza prea mult
                    _unclear = Math.Abs(Cell(t, 0)) < IdleMark ? _unclear + 1 : 0;
                    if (_unclear > 1.5 * _bit || _w - _pauseFrom > PauseSec * _sr / _dec) _pause = false;
                }
                if (c.Q < Acquire || _snr[(int)((long)Math.Round(t + 7 * _bit) & (Ring - 1))] < MinSnr)
                {
                    _search = t + 1;
                    continue;
                }
                // varful potrivirii in jurul primului moment acceptat, pe Mark - Space brut: la primul
                // caracter ATC-ul inca invata amplitudinile, iar celulele normalizate saturate fac
                // potrivirea plata (startul ales prea devreme)
                double best = t, top = double.MinValue;
                for (double u = t; u <= t + 0.75 * _bit; u++)
                {
                    double r = RawScore(u);
                    if (r > top) { top = r; best = u; }
                }
                var bc = Char(best);
                if (bc.Q < Acquire)
                {
                    _search = t + 1;
                    continue;
                }
                _locked = true;
                _confirmed = _pause;
                _pause = false;
                _lastSure = best;
                _sureRun = 1;
                _held.Clear();
                _held.Add((bc.Code, bc.Q, best));
                if (_confirmed) FlushHeld();
                _next = best + _period;
            }
        }
    }

    private void Unlock(double from)
    {
        _held.Clear();
        _locked = _confirmed = _pause = false;
        _sureRun = 0;
        _search = from;
    }

    private void FlushHeld()
    {
        foreach (var (code, q, t) in _held)
        {
            CharTime = t * _dec / _sr;
            CharDecoded?.Invoke(code, q);
        }
        _held.Clear();
    }
}
