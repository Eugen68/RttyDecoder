using System.Numerics;

namespace RttyDecoder.Core.DeepRtty;

/// <summary>Inferenta: primeste [1, 1, T, 13] si intoarce log-probabilitatile [1, T', 33] cu forma lor.</summary>
public delegate (float[] Data, long[] Dims)? RttyInference(float[] input, long[] dims);

/// <summary>
/// Spectrograma de intrare DeepRTTY - port al <c>audio_to_spectrogram</c> din
/// examples/python/rtty_stream.py: STFT centrat (reflect-pad 64), Hann periodica de 96 in cadru de
/// 128, pas 24, bin-urile 26..38 (650-950 Hz) si normalizarea "noise_q25_active_log1p".
/// </summary>
public static class DeepRttySpectrogram
{
    // Fereastra Hann (96) e centrata in cadrul de 128: doar esantioanele [Offset, Offset + 96) conteaza.
    private const int Offset = (DeepRttyConst.FftLength - DeepRttyConst.WinLength) / 2;
    private const int Taps = DeepRttyConst.WinLength;

    /// <summary>Pentru fiecare bin: cos apoi sin (inmultite cu fereastra), cate <see cref="Taps"/> valori.</summary>
    private static readonly float[] Table;

    static DeepRttySpectrogram()
    {
        Table = new float[DeepRttyConst.Bins * 2 * Taps];
        for (int b = 0; b < DeepRttyConst.Bins; b++)
        {
            int k = DeepRttyConst.StartBin + b;
            for (int i = 0; i < Taps; i++)
            {
                int n = Offset + i;
                double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / DeepRttyConst.WinLength);
                Table[(2 * b) * Taps + i] = (float)(w * Math.Cos(2 * Math.PI * k * n / DeepRttyConst.FftLength));
                Table[(2 * b + 1) * Taps + i] = (float)(w * Math.Sin(2 * Math.PI * k * n / DeepRttyConst.FftLength));
            }
        }
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        int n = a.Length, i = 0;
        float sum = 0f;
        if (Vector.IsHardwareAccelerated && n >= Vector<float>.Count)
        {
            var acc = Vector<float>.Zero;
            for (; i <= n - Vector<float>.Count; i += Vector<float>.Count)
                acc += new Vector<float>(a.Slice(i)) * new Vector<float>(b.Slice(i));
            sum = Vector.Sum(acc);
        }
        for (; i < n; i++) sum += a[i] * b[i];
        return sum;
    }

    /// <summary>Elementul de rang <paramref name="k"/> (ca dupa sortare), prin selectie (Hoare); amesteca vectorul.</summary>
    private static float Select(float[] a, int k)
    {
        int lo = 0, hi = a.Length - 1;
        while (lo < hi)
        {
            float pivot = a[lo + (hi - lo) / 2];
            int i = lo, j = hi;
            while (i <= j)
            {
                while (a[i] < pivot) i++;
                while (a[j] > pivot) j--;
                if (i <= j) { (a[i], a[j]) = (a[j], a[i]); i++; j--; }
            }
            if (k <= j) hi = j;
            else if (k >= i) lo = i;
            else break;
        }
        return a[k];
    }

    /// <returns>datele [1, 1, cadre, 13] si dimensiunile, sau null daca audio-ul e prea scurt.</returns>
    public static (float[] Data, long[] Dims)? Compute(float[] audio)
    {
        const int pad = DeepRttyConst.FftLength / 2;
        if (audio.Length <= pad + 1) return null;
        var p = new float[audio.Length + 2 * pad];
        for (int i = 0; i < pad; i++)
        {
            p[i] = audio[pad - i];
            p[pad + audio.Length + i] = audio[audio.Length - 2 - i];
        }
        Array.Copy(audio, 0, p, pad, audio.Length);

        const int bins = DeepRttyConst.Bins;
        int cadre = (p.Length - DeepRttyConst.FftLength) / DeepRttyConst.HopLength + 1;
        var mag = new float[cadre * bins];
        var table = Table.AsSpan();
        for (int t = 0; t < cadre; t++)
        {
            var seg = p.AsSpan(t * DeepRttyConst.HopLength + Offset, Taps);
            for (int b = 0; b < bins; b++)
            {
                float re = Dot(seg, table.Slice(2 * b * Taps, Taps));
                float im = Dot(seg, table.Slice((2 * b + 1) * Taps, Taps));
                mag[t * bins + b] = MathF.Sqrt(re * re + im * im);
            }
        }

        // noise_q25_active_log1p: nivelul zgomotului = percentila 25 a magnitudinilor din cadrele
        // "active" (nu tacere), corectata Rayleigh; cadrele tacute ar trage-o in jos.
        int rangCadru = (int)Math.Floor(DeepRttyConst.NoiseLevelQuantile * (bins - 1));
        var niveluri = new float[cadre];
        var tmp = new float[bins];
        for (int t = 0; t < cadre; t++)
        {
            Array.Copy(mag, t * bins, tmp, 0, bins);
            Array.Sort(tmp);
            niveluri[t] = tmp[rangCadru];
        }
        float referinta = Select((float[])niveluri.Clone(), (int)Math.Floor(DeepRttyConst.SilentFrameReferenceQuantile * (cadre - 1)));
        float pragActiv = referinta * DeepRttyConst.SilentFrameRelativeLevel;

        int activeCount = 0;
        for (int t = 0; t < cadre; t++) if (niveluri[t] >= pragActiv) activeCount++;
        var sursa = new float[activeCount * bins];
        int j = 0;
        float maxim = 0f;
        for (int t = 0; t < cadre; t++)
        {
            bool activ = niveluri[t] >= pragActiv;
            for (int b = 0; b < bins; b++)
            {
                float v = mag[t * bins + b];
                if (v > maxim) maxim = v;
                if (activ) sursa[j++] = v;
            }
        }
        float q25 = sursa.Length == 0 ? 0f : Select(sursa, (int)Math.Floor(DeepRttyConst.NoiseLevelQuantile * (sursa.Length - 1)));
        float zgomot = Math.Max(Math.Max(q25 / DeepRttyConst.NoiseLevelRayleighFactor,
            maxim * DeepRttyConst.NoiseLevelMinRelativeToPeak), DeepRttyConst.NoiseLevelMin);
        for (int i = 0; i < mag.Length; i++) mag[i] = (float)Math.Log(1.0 + mag[i] / zgomot);
        return (mag, new long[] { 1, 1, cadre, bins });
    }
}

/// <summary>
/// Decodarea continua DeepRTTY (port al StreamingDecoder din rtty_stream.py): ferestre de 6 s
/// pornite la fiecare pas (implicit 4 s) pe grila cadrelor de iesire, imbinate cu <see cref="OverlapMerger"/> - fiecare
/// caracter iese o singura data. <see cref="Preview"/> decodeaza coada inca neconfirmata.
/// Nu e thread-safe: un singur fir de decodare.
/// </summary>
public sealed class DeepRttyStream
{
    private readonly RttyInference _inferenta;
    private readonly int _hop;
    private float[] _buf = Array.Empty<float>();
    private long _bufStart;
    private long _nextWindow;
    private long _lastWindowStart = -1;
    private OverlapMerger _merger = NewMerger();
    private long _ultimulConfirmat = long.MinValue;

    /// <param name="hop">Pasul ferestrelor (esantioane la 3200 Hz); implicit <see cref="DeepRttyConst.Hop"/>.</param>
    public DeepRttyStream(RttyInference inferenta, int? hop = null)
    {
        _inferenta = inferenta;
        _hop = hop ?? DeepRttyConst.Hop;
        if (_hop <= 0 || _hop > DeepRttyConst.MaxHop || _hop % DeepRttyConst.OutputHopLength != 0)
            throw new ArgumentOutOfRangeException(nameof(hop));
    }

    /// <summary>Pasul ferestrelor (esantioane la 3200 Hz).</summary>
    public int Hop => _hop;

    /// <summary>
    /// Optional: primeste inceputul si sfarsitul ferestrei (esantioane in stream) si spune daca merita inferenta.
    /// O fereastra sarita nu da niciun caracter (ca una goala), iar fereastra urmatoare e crezuta singura.
    /// </summary>
    public Func<long, long, bool>? Gate { get; set; }

    /// <summary>Ferestre sarite de <see cref="Gate"/> (pentru masuratori).</summary>
    public int SkippedWindows { get; private set; }

    private static OverlapMerger NewMerger() => new(DeepRttyConst.EdgeGuard, DeepRttyConst.Tolerance);

    public long Total => _bufStart + _buf.Length;

    public void Reset()
    {
        _buf = Array.Empty<float>();
        _bufStart = 0;
        _nextWindow = 0;
        _lastWindowStart = -1;
        _merger = NewMerger();
        _ultimulConfirmat = long.MinValue;
    }

    /// <summary>Adauga audio (3200 Hz); intoarce caracterele confirmate de ferestrele complete noi.</summary>
    public List<CtcToken> Push(float[] x, int n)
    {
        if (n > 0)
        {
            var nou = new float[_buf.Length + n];
            Array.Copy(_buf, nou, _buf.Length);
            Array.Copy(x, 0, nou, _buf.Length, n);
            _buf = nou;
        }
        var confirmate = new List<CtcToken>();
        while (_nextWindow + DeepRttyConst.Window <= Total)
        {
            int off = (int)(_nextWindow - _bufStart);
            var fereastra = _buf.AsSpan(off, DeepRttyConst.Window).ToArray();
            List<CtcToken> c;
            if (Gate != null && !Gate(_nextWindow, _nextWindow + DeepRttyConst.Window))
            {
                c = _merger.Skip();
                SkippedWindows++;
            }
            else
            {
                var tokeni = Decode(fereastra, _nextWindow) ?? new List<CtcToken>();
                c = _merger.Push(_nextWindow, DeepRttyConst.Window, tokeni);
            }
            if (c.Count > 0) _ultimulConfirmat = c[^1].Sample;
            confirmate.AddRange(c);
            _lastWindowStart = _nextWindow;
            _nextWindow += _hop;
        }
        // Pastram doar ce mai trebuie: de la inceputul ultimei ferestre (pentru preview) incolo.
        long pastreazaDe = Math.Max(_bufStart, _lastWindowStart >= 0 ? _lastWindowStart : _bufStart);
        if (pastreazaDe > _bufStart)
        {
            _buf = _buf.AsSpan((int)(pastreazaDe - _bufStart)).ToArray();
            _bufStart = pastreazaDe;
        }
        return confirmate;
    }

    /// <summary>
    /// Coada neconfirmata: tokenii inca neconfirmati ai ultimei ferestre complete, pana la inceputul
    /// zonei sigure a unei ferestre de final, plus fereastra de final (ultimele &lt;= 6 s, completate
    /// in oglinda pana la 6 s, ca in referinta) de acolo incolo.
    ///
    /// CORECTIE fata de port-ul Android: acolo coada era doar fereastra de final, iar tokenii ultimei
    /// ferestre dintre textul confirmat si inceputul ferestrei de final (pana la ~4 s) lipseau - din
    /// textul gri, iar la sfarsitul unui fisier se pierdeau de tot.
    /// </summary>
    public List<CtcToken> Preview()
    {
        long total = Total;
        long start = Math.Max(Math.Max(_lastWindowStart >= 0 ? _lastWindowStart : _bufStart, total - DeepRttyConst.Window), _bufStart);
        int lungime = (int)(total - start);
        double dupa = Math.Max(_merger.CommittedUntil, _ultimulConfirmat + DeepRttyConst.Tolerance);
        // de aici incolo crede fereastra de final (fara marginea ei nesigura de la inceput)
        double granita = Math.Max(_lastWindowStart >= 0 ? start + DeepRttyConst.EdgeGuard : start, dupa);
        var rezultat = _merger.Pending.Where(t => t.Sample > dupa && t.Sample < granita).ToList();
        if (lungime < DeepRttyConst.SampleRate) return rezultat;
        var audio = _buf.AsSpan((int)(start - _bufStart)).ToArray();
        var tokeni = Decode(Oglinda(audio, DeepRttyConst.Window), start);
        if (tokeni != null) rezultat.AddRange(tokeni.Where(t => t.Sample >= granita && t.Sample > dupa && t.Sample < total));
        return rezultat;
    }

    /// <summary>
    /// Textul provizoriu fara inferenta noua: tokenii ultimei ferestre complete inca neconfirmati (dupa textul
    /// confirmat). Pentru skimmer, unde o inferenta in plus pe fiecare statie ar costa prea mult.
    /// </summary>
    public List<CtcToken> PendingTokens()
    {
        double dupa = Math.Max(_merger.CommittedUntil, _ultimulConfirmat + DeepRttyConst.Tolerance);
        return _merger.Pending.Where(t => t.Sample > dupa).ToList();
    }

    /// <summary>Sfarsitul unei surse finite: intoarce tot textul inca neconfirmat si reseteaza.</summary>
    public List<CtcToken> Finish()
    {
        var rest = Preview();
        Reset();
        return rest;
    }

    /// <summary>Ultima eroare de inferenta (fereastra respectiva e tratata ca goala), sau null.</summary>
    public Exception? LastError { get; set; }

    private List<CtcToken>? Decode(float[] audio, long start)
    {
        var spec = DeepRttySpectrogram.Compute(audio);
        if (spec == null) return null;
        (float[] Data, long[] Dims)? rez;
        try
        {
            rez = _inferenta(spec.Value.Data, spec.Value.Dims);
        }
        catch (Exception e1)
        {
            // O singura reincercare; daca tot nu merge, fereastra e goala. Exceptia NU are voie sa
            // iasa din Push: ar arunca si caracterele deja confirmate de ferestrele dinainte.
            try
            {
                rez = _inferenta(spec.Value.Data, spec.Value.Dims);
            }
            catch (Exception e2)
            {
                LastError = new AggregateException(e1, e2);
                return null;
            }
        }
        if (rez == null) return null;
        return CtcTokens.Greedy(rez.Value.Data, rez.Value.Dims, DeepRttyConst.BlankIndex)
            .Select(t => new CtcToken(start + (long)Math.Round((double)(t.Frame * DeepRttyConst.OutputHopLength), MidpointRounding.AwayFromZero), t.Index, t.Score))
            .ToList();
    }

    /// <summary>Completare "symmetric" (ca numpy.pad) pana la lungime.</summary>
    private static float[] Oglinda(float[] a, int lungime)
    {
        if (a.Length >= lungime) return a;
        int perioada = 2 * a.Length;
        var r = new float[lungime];
        for (int i = 0; i < lungime; i++)
        {
            int k = i % perioada;
            r[i] = k < a.Length ? a[k] : a[perioada - 1 - k];
        }
        return r;
    }
}
