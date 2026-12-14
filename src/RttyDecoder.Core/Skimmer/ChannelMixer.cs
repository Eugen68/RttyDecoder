using RttyDecoder.Core.DeepRtty;

namespace RttyDecoder.Core.Skimmer;

/// <summary>
/// Scoate o statie RTTY din fluxul IQ si o aduce in audio de 3200 Hz cum il vrea DeepRTTY: centrul perechii pe
/// 800 Hz, Mark JOS (715 Hz) si Space SUS (885 Hz). Pasi: mixer complex (centrul perechii -&gt; 0 Hz), decimare in
/// doua trepte (FIR la ~16 kHz, apoi FIR la 3200 Hz), spectrul oglindit (in IQ Mark e tonul de sus pe RF; DeepRTTY
/// il vrea jos), urcat pe 800 Hz si partea reala (la 3200 Hz, o rotatie de un sfert de tura pe esantion).
/// Polaritatea vine din RF: nu depinde de USB/LSB, RTTY-L/U sau NORM/REV. Nu e thread-safe.
/// </summary>
public sealed class ChannelMixer
{
    public const int OutRate = DeepRttyConst.SampleRate;

    private readonly int _d1, _d2;
    private readonly float[] _t1, _t2;
    private readonly float[] _h1i, _h1q, _h2i, _h2q;
    private int _p1, _p2, _c1, _c2, _quarter, _renorm;
    private double _c = 1, _s, _wc, _ws;
    private float[] _out = new float[512], _outInv = new float[512];
    private int _lastCount;

    /// <summary>Shift inversat (Mark sub Space): audio-ul principal e cel neoglindit.</summary>
    public bool Invert { get; set; }

    /// <summary>Audio-ul ultimului <see cref="Process"/> cu polaritatea opusa (aceleasi esantioane, fara calcul in plus).</summary>
    public ReadOnlySpan<float> Opposite => _outInv.AsSpan(0, _lastCount);

    /// <summary>Frecventa centrului perechii in fluxul IQ (Hz fata de centrul IQ).</summary>
    public double MixHz { get; private set; }

    /// <param name="inRate">Rata IQ, multiplu de 3200 (48000, 96000, 192000).</param>
    /// <param name="mixHz">Centrul perechii fata de centrul IQ (Hz).</param>
    public ChannelMixer(int inRate, double mixHz)
    {
        if (inRate % OutRate != 0) throw new ArgumentException("Rata IQ trebuie sa fie multiplu de 3200 Hz.", nameof(inRate));
        int total = inRate / OutRate;
        // treapta 1 pana pe la 16 kHz, treapta 2 cu 5 (sau ce ramane)
        _d2 = total % 5 == 0 && total >= 10 ? 5 : 1;
        _d1 = total / _d2;
        double mid = (double)inRate / _d1;
        // treapta 1: taie la 1 kHz, aliasurile de la ~mid +- 1 kHz sunt departe de banda pastrata
        _t1 = Lowpass(1000 / (double)inRate, 8 * _d1 + 1);
        // treapta 2: pastreaza +-500 Hz; ce s-ar plia in +-300 Hz vine de la peste 2,9 kHz si e taiat
        _t2 = _d2 > 1 ? Lowpass(500 / mid, 81) : new float[] { 1f };
        _h1i = new float[_t1.Length * 2]; _h1q = new float[_t1.Length * 2];
        _h2i = new float[_t2.Length * 2]; _h2q = new float[_t2.Length * 2];
        InRate = inRate;
        Retune(mixHz);
    }

    public int InRate { get; }

    /// <summary>Muta mixerul pe alt centru (fara sa piarda starea filtrelor).</summary>
    public void Retune(double mixHz)
    {
        MixHz = mixHz;
        double w = -2 * Math.PI * mixHz / InRate;
        _wc = Math.Cos(w); _ws = Math.Sin(w);
    }

    /// <summary>FIR trece-jos cu fereastra Blackman, castig 1 in continuu.</summary>
    internal static float[] Lowpass(double cutoff, int n)
    {
        var t = new float[n];
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            double k = i - (n - 1) / 2.0;
            double sinc = k == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * k) / (Math.PI * k);
            double w = 0.42 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)) + 0.08 * Math.Cos(4 * Math.PI * i / (n - 1));
            t[i] = (float)(sinc * w); sum += t[i];
        }
        for (int i = 0; i < n; i++) t[i] = (float)(t[i] / sum);
        return t;
    }

    /// <summary>IQ intercalat; intoarce audio-ul de 3200 Hz produs (valid pana la urmatorul apel).</summary>
    public ReadOnlySpan<float> Process(ReadOnlySpan<float> iq, int pairs)
    {
        int need = pairs / (_d1 * _d2) + 4;
        if (_out.Length < need) { _out = new float[need * 2]; _outInv = new float[need * 2]; }
        int o = 0, n1 = _t1.Length, n2 = _t2.Length;
        for (int p = 0; p < pairs; p++)
        {
            double x = iq[2 * p], y = iq[2 * p + 1];
            float re = (float)(x * _c - y * _s), im = (float)(x * _s + y * _c);
            double nc = _c * _wc - _s * _ws; _s = _c * _ws + _s * _wc; _c = nc;
            if (++_renorm >= 4096) { _renorm = 0; double g = 1 / Math.Sqrt(_c * _c + _s * _s); _c *= g; _s *= g; }

            _h1i[_p1] = _h1i[_p1 + n1] = re;
            _h1q[_p1] = _h1q[_p1 + n1] = im;
            _p1 = (_p1 + 1) % n1;
            if (++_c1 < _d1) continue;
            _c1 = 0;
            float ai = 0, aq = 0;
            for (int k = 0; k < n1; k++) { float t = _t1[k]; ai += t * _h1i[_p1 + k]; aq += t * _h1q[_p1 + k]; }

            _h2i[_p2] = _h2i[_p2 + n2] = ai;
            _h2q[_p2] = _h2q[_p2 + n2] = aq;
            _p2 = (_p2 + 1) % n2;
            if (++_c2 < _d2) continue;
            _c2 = 0;
            float bi = 0, bq = 0;
            for (int k = 0; k < n2; k++) { float t = _t2[k]; bi += t * _h2i[_p2 + k]; bq += t * _h2q[_p2 + k]; }

            // oglindire (conj: Mark de sus -> jos), apoi * e^{j*pi/2*n} (800 Hz la 3200 Hz) si partea reala:
            // Re((bi - j*bq) * j^n) = bi, bq, -bi, -bq pentru n = 0, 1, 2, 3
            // fara oglindire (shift inversat): Re((bi + j*bq) * j^n) = bi, -bq, -bi, bq
            float v = (_quarter & 3) switch { 0 => bi, 1 => bq, 2 => -bi, _ => -bq };
            float u = (_quarter & 1) == 0 ? v : -v;
            _quarter++;
            if (Invert) { _out[o] = u; _outInv[o] = v; }
            else { _out[o] = v; _outInv[o] = u; }
            o++;
        }
        _lastCount = o;
        return _out.AsSpan(0, o);
    }
}
