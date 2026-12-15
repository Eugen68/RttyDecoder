namespace RttyDecoder.Core.Skimmer;

/// <summary>
/// Receptor SSB din fluxul IQ: audio (0-3 kHz) ca de la statie, pentru decodorul obisnuit. Acordul e o dreapta
/// RF = <c>rfAtZeroAudio + sign * audio</c> (sign +1 ca USB / RTTY-U, -1 ca LSB / RTTY-L), deci Mark-ul si Space-ul
/// cad pe aceleasi tonuri ca in audio-ul statiei.
/// </summary>
/// <remarks>
/// Mutare in banda (NCO), filtru FIR complex trece-jos (+-1,5 kHz in jurul mijlocului benzii audio), decimare la
/// ~8 kHz, intoarcere la audio real; AGC lent (ca al statiei). Pe un singur fir (al receptorului); <see cref="Tune"/>
/// de pe orice fir.
/// </remarks>
public sealed class IqAudioOut
{
    /// <summary>Mijlocul benzii audio (Hz): RTTY la 2125/2295, cu loc si pentru tonurile mai joase.</summary>
    public const double CenterAudioHz = 1600;

    /// <summary>Jumatate din latimea benzii audio (Hz): ~150-3050 Hz.</summary>
    public const double HalfWidthHz = 1450;

    // treapta 1: la rata IQ, filtru lejer + decimare; treapta 2: la rata audio, filtru abrupt (nimic peste
    // +-CenterAudioHz, altfel s-ar intoarce in oglinda sub 0 Hz audio)
    private readonly float[] _taps, _taps2;
    private readonly float[] _histI, _histQ, _h2I, _h2Q;
    private int _pos, _pos2, _phaseIn;
    private readonly int _decim;
    private double _nco, _out;
    private double _ms = 1e-6;
    private volatile Tuning? _tuning;

    private sealed record Tuning(double RfAtZeroAudio, int Sign);

    public IqAudioOut(int iqRate)
    {
        if (iqRate < 6400) throw new ArgumentOutOfRangeException(nameof(iqRate), "Rata IQ prea mica pentru 3 kHz de audio.");
        IqRate = iqRate;
        int d = Math.Max(1, iqRate / 8000);
        while (iqRate % d != 0) d--;
        _decim = d;
        AudioRate = iqRate / d;
        // treapta 1: tot ce s-ar intoarce prin decimare peste banda (AudioRate - f < CenterAudioHz) e taiat
        _taps = d == 1 ? new float[] { 1f } : LowPass(iqRate, CenterAudioHz, AudioRate - CenterAudioHz - 50);
        _taps2 = LowPass(AudioRate, HalfWidthHz, CenterAudioHz + 50);
        _histI = new float[2 * _taps.Length];
        _histQ = new float[2 * _taps.Length];
        _h2I = new float[2 * _taps2.Length];
        _h2Q = new float[2 * _taps2.Length];
    }

    /// <summary>FIR trece-jos (fereastra Blackman), castig 1.</summary>
    private static float[] LowPass(int rate, double pass, double stop)
    {
        int n = (int)Math.Ceiling(5.5 * rate / (stop - pass)) | 1;
        n = Math.Clamp(n, 31, 2047);
        double fc = (pass + stop) / 2 / rate;
        var taps = new float[n];
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            double m = i - (n - 1) / 2.0;
            double sinc = m == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * m) / (Math.PI * m);
            double w = 0.42 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)) + 0.08 * Math.Cos(4 * Math.PI * i / (n - 1));
            taps[i] = (float)(sinc * w);
            sum += taps[i];
        }
        for (int i = 0; i < n; i++) taps[i] = (float)(taps[i] / sum);
        return taps;
    }

    public int IqRate { get; }

    /// <summary>Rata audio iesita (IqRate / un intreg, ~8 kHz).</summary>
    public int AudioRate { get; }

    /// <summary>Lungimea filtrelor (pentru teste).</summary>
    public int Taps => _taps.Length + _taps2.Length;

    /// <summary>Acordul: frecventa RF a tonului audio 0 si sensul (+1 USB, -1 LSB); null = liniste.</summary>
    public void Tune(double rfAtZeroAudio, int sign) => _tuning = new Tuning(rfAtZeroAudio, sign >= 0 ? 1 : -1);

    public void Untune() => _tuning = null;

    public bool IsTuned => _tuning != null;

    /// <summary>AGC: viteza de coborare a castigului (1/s, pe putere; impulsul e limitat la 4x nivelul).</summary>
    public const double AgcAttack = 10;

    /// <summary>AGC: viteza de urcare a castigului (1/s, pe putere): 20 dB in ~1,5 s.</summary>
    public const double AgcRelease = 3;

    /// <summary>Nivelul RMS al audio-ului iesit (AGC-ul il tine pe aici).</summary>
    public const float TargetRms = 0.1f;

    /// <summary>
    /// IQ intercalat (I, Q) primit pe <paramref name="centerHz"/>; scrie audio in <paramref name="audio"/> (cel
    /// putin pairs / decimare + 1) si intoarce cate esantioane. Fara acord sau cu banda in afara IQ-ului: liniste.
    /// </summary>
    public int Process(ReadOnlySpan<float> iq, int pairs, long centerHz, bool mirror, float[] audio)
    {
        var t = _tuning;
        int n = _taps.Length, count = 0;
        // frecventa (in banda IQ) a mijlocului benzii audio
        double mid = t == null ? 0 : t.RfAtZeroAudio + t.Sign * CenterAudioHz - centerHz;
        // mijlocul benzii audio in IQ (la rate IQ mici, marginea benzii audio poate iesi din IQ: acolo e doar zgomot)
        bool inside = t != null && Math.Abs(mid) + 300 < IqRate / 2.0;
        double step = -2 * Math.PI * mid / IqRate;
        double outStep = 2 * Math.PI * CenterAudioHz / AudioRate;
        for (int k = 0; k < pairs; k++)
        {
            float i0 = iq[2 * k], q0 = iq[2 * k + 1];
            if (mirror) (i0, q0) = (q0, i0);
            // mutarea mijlocului benzii pe 0 Hz
            double c = Math.Cos(_nco), s = Math.Sin(_nco);
            _nco += step;
            if (_nco > Math.PI) _nco -= 2 * Math.PI; else if (_nco < -Math.PI) _nco += 2 * Math.PI;
            float bi = (float)(i0 * c - q0 * s), bq = (float)(i0 * s + q0 * c);
            _histI[_pos] = _histI[_pos + n] = bi;
            _histQ[_pos] = _histQ[_pos + n] = bq;
            if (++_pos == n) _pos = 0;
            if (++_phaseIn < _decim) continue;
            _phaseIn = 0;
            float yi = 0, yq = 0;
            var hi = _histI.AsSpan(_pos, n);
            var hq = _histQ.AsSpan(_pos, n);
            for (int j = 0; j < n; j++) { yi += _taps[j] * hi[j]; yq += _taps[j] * hq[j]; }
            int n2 = _taps2.Length;
            _h2I[_pos2] = _h2I[_pos2 + n2] = yi;
            _h2Q[_pos2] = _h2Q[_pos2 + n2] = yq;
            if (++_pos2 == n2) _pos2 = 0;
            yi = 0; yq = 0;
            var gi = _h2I.AsSpan(_pos2, n2);
            var gq = _h2Q.AsSpan(_pos2, n2);
            for (int j = 0; j < n2; j++) { yi += _taps2[j] * gi[j]; yq += _taps2[j] * gq[j]; }
            if (!inside) { audio[count++] = 0; continue; }
            if (t!.Sign < 0) yq = -yq;   // LSB: tonul mai sus e RF mai jos
            // inapoi la audio real: mijlocul benzii pe CenterAudioHz
            double oc = Math.Cos(_out), os = Math.Sin(_out);
            _out += outStep;
            if (_out > Math.PI) _out -= 2 * Math.PI;
            float a = (float)(yi * oc - yq * os);
            // AGC imun la impulsuri: un esantion conteaza cel mult de 4 ori nivelul de acum, coboara in ~100 ms (un
            // semnal puternic nou ajunge la nivel in ~0,2 s; o pocnitura de cativa ms schimba castigul sub 1 dB) si
            // urca inapoi in ~1,5 s la 20 dB. Inainte coboara in 20 ms si urca in 2 s: dupa fiecare pocnitura
            // receptorul tacea 10-15 s.
            double p = Math.Min((double)a * a, Math.Max(4 * _ms, 1e-10));
            _ms += (p - _ms) * (p > _ms ? AgcAttack : AgcRelease) / AudioRate;
            float g = (float)Math.Min(TargetRms / Math.Sqrt(_ms + 1e-12), 1e5);
            audio[count++] = Math.Clamp(a * g, -1f, 1f);
        }
        return count;
    }
}
