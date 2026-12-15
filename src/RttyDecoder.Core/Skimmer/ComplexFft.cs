namespace RttyDecoder.Core.Skimmer;

/// <summary>FFT complexa radix-2 pe loc (float), fara alocari dupa constructie. Nu e thread-safe.</summary>
public sealed class ComplexFft
{
    private readonly int _n;
    private readonly float[] _cos, _sin;
    private readonly int[] _rev;

    public ComplexFft(int n)
    {
        if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("n trebuie sa fie putere a lui 2", nameof(n));
        _n = n;
        _cos = new float[n / 2];
        _sin = new float[n / 2];
        for (int i = 0; i < n / 2; i++)
        {
            _cos[i] = (float)Math.Cos(-2 * Math.PI * i / n);
            _sin[i] = (float)Math.Sin(-2 * Math.PI * i / n);
        }
        _rev = new int[n];
        int bits = (int)Math.Round(Math.Log2(n));
        for (int i = 0; i < n; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
            _rev[i] = r;
        }
    }

    public int Size => _n;

    /// <summary>Transformata directa (exponent negativ), pe loc.</summary>
    public void Forward(float[] re, float[] im)
    {
        int n = _n;
        for (int i = 0; i < n; i++)
        {
            int j = _rev[i];
            if (j > i) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int size = 2; size <= n; size <<= 1)
        {
            int half = size >> 1, step = n / size;
            for (int start = 0; start < n; start += size)
            {
                for (int k = 0; k < half; k++)
                {
                    float wr = _cos[k * step], wi = _sin[k * step];
                    int a = start + k, b = a + half;
                    float tr = re[b] * wr - im[b] * wi;
                    float ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                }
            }
        }
    }
}
