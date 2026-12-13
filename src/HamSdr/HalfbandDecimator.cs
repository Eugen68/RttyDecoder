// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.
// Preluat din CWKey-YO9VA (scris de YO9VA), relicentiat MIT de autor.

namespace HamSdr;

/// <summary>Imparte la 2 un flux IQ cu un filtru de jumatate de banda (47 de coeficienti, Blackman), fara sa plieze zgomotul.</summary>
public sealed class HalfbandDecimator
{
    private static readonly float[] Taps = MakeTaps(47);
    private readonly float[] _hi = new float[Taps.Length * 2], _hq = new float[Taps.Length * 2];
    private int _pos;
    private bool _odd;

    private static float[] MakeTaps(int n)
    {
        var h = new float[n];
        int m = n / 2;
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            int k = i - m;
            double sinc = k == 0 ? 0.5 : Math.Sin(Math.PI * k / 2) / (Math.PI * k);
            double w = 0.42 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)) + 0.08 * Math.Cos(4 * Math.PI * i / (n - 1));
            h[i] = (float)(sinc * w);
            sum += h[i];
        }
        for (int i = 0; i < n; i++) h[i] = (float)(h[i] / sum);
        return h;
    }

    public void Reset() { Array.Clear(_hi); Array.Clear(_hq); _pos = 0; _odd = false; }

    /// <summary>Filtreaza si injumatateste pe loc: <paramref name="iq"/> are <paramref name="pairs"/> perechi I/Q; intoarce perechile ramase.</summary>
    public int Process(float[] iq, int pairs)
    {
        int n = Taps.Length, outN = 0;
        for (int i = 0; i < pairs; i++)
        {
            // tampon circular dublu: fereastra e mereu continua
            _hi[_pos] = _hi[_pos + n] = iq[2 * i];
            _hq[_pos] = _hq[_pos + n] = iq[2 * i + 1];
            _pos = (_pos + 1) % n;
            _odd = !_odd;
            if (!_odd) continue;
            float si = 0, sq = 0;
            for (int k = 0; k < n; k++) { float t = Taps[k]; si += t * _hi[_pos + k]; sq += t * _hq[_pos + k]; }
            iq[2 * outN] = si; iq[2 * outN + 1] = sq;
            outN++;
        }
        return outN;
    }
}
