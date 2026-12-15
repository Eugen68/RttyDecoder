namespace RttyDecoder.Core.Skimmer;

/// <summary>Ce s-a stabilit despre semnalul unei statii.</summary>
public enum RttyVerdict
{
    /// <summary>Inca nu se stie (semnal oprit, prea slab, prea putin timp).</summary>
    Unknown,
    /// <summary>RTTY: tonurile alterneaza in ritmul bitilor, unul singur odata, fara pauze.</summary>
    Rtty,
    /// <summary>Altceva (FT8/FT4, CW, purtatoare, doua semnale la 170 Hz unul de altul).</summary>
    NotRtty,
}

/// <summary>
/// Verifica pe canalul unei statii (audio 3200 Hz, Mark 715 Hz, Space 885 Hz, ca la <see cref="ChannelMixer"/>) ca
/// perechea gasita in spectru chiar e RTTY. In blocuri de 12,5 ms (mai scurte decat un bit de 22 ms), puterea pe
/// Mark si pe Space; pe ferestre de 2 s:
/// <list type="bullet">
/// <item>RTTY: un singur ton odata (dominanta mare), schimbari dese intre ele (zeci pe secunda) si fara pauze scurte
/// in timpul emisiei (anvelopa constanta);</item>
/// <item>FT8/FT4: tonurile la 6,25 Hz stau toate in jurul unuia din cele doua - nicio alternanta; doua semnale FT8
/// la 170 Hz sunt pe ambele tonuri deodata (dominanta mica);</item>
/// <item>CW: pauze intre elemente; o purtatoare: nicio alternanta.</item>
/// </list>
/// </summary>
public sealed class RttyVerifier
{
    public const int Block = 40;              // 12,5 ms la 3200 Hz; nulurile la 80 Hz, 170 Hz = ~2,1 nuluri
    public const int WindowBlocks = 160;      // 2 s
    public const double BlockSeconds = Block / (double)ChannelMixer.OutRate;

    /// <summary>Ferestre rele (fara nicio fereastra buna) dupa care semnalul nu e RTTY.</summary>
    public const int BadToReject = 3;

    private static readonly double[] Freqs = [715, 885, 545, 1055];   // Mark, Space, zgomot sub si peste pereche
    private static readonly float[,] Cos = new float[Freqs.Length, Block], Sin = new float[Freqs.Length, Block];

    static RttyVerifier()
    {
        for (int f = 0; f < Freqs.Length; f++)
            for (int i = 0; i < Block; i++)
            {
                double w = 2 * Math.PI * Freqs[f] * i / ChannelMixer.OutRate;
                Cos[f, i] = (float)Math.Cos(w);
                Sin[f, i] = (float)Math.Sin(w);
            }
    }

    private readonly float[] _buf = new float[Block];
    private int _fill;
    private readonly float[] _mark = new float[WindowBlocks], _space = new float[WindowBlocks], _noise = new float[WindowBlocks];
    private int _blocks;

    public RttyVerdict Verdict { get; private set; }

    /// <summary>Ferestre rele pana acum.</summary>
    public int BadWindows { get; private set; }

    /// <summary>Rezultatul ultimei ferestre (pentru teste si diagnostic).</summary>
    public WindowStats Last { get; private set; }

    public readonly record struct WindowStats(double OnFraction, double Dominance, double FlipsPerSecond, double GapFraction, RttyVerdict Verdict);

    public void Push(ReadOnlySpan<float> audio)
    {
        Span<float> p = stackalloc float[Freqs.Length];
        foreach (float x in audio)
        {
            _buf[_fill++] = x;
            if (_fill < Block) continue;
            _fill = 0;
            for (int f = 0; f < Freqs.Length; f++)
            {
                float re = 0, im = 0;
                for (int i = 0; i < Block; i++) { re += _buf[i] * Cos[f, i]; im -= _buf[i] * Sin[f, i]; }
                p[f] = re * re + im * im;
            }
            _mark[_blocks] = p[0];
            _space[_blocks] = p[1];
            _noise[_blocks] = Math.Min(p[2], p[3]);   // un vecin pe o parte nu strica zgomotul
            if (++_blocks == WindowBlocks)
            {
                _blocks = 0;
                Window();
            }
        }
    }

    private void Window()
    {
        var w = Judge(_mark, _space, _noise);
        Last = w;
        if (Verdict == RttyVerdict.Rtty) return;   // o data RTTY, ramane
        if (w.Verdict == RttyVerdict.Rtty) { Verdict = RttyVerdict.Rtty; BadWindows = 0; return; }
        // o fereastra nehotarata (pauza, fading) nu sterge ferestrele rele de dinainte
        if (w.Verdict == RttyVerdict.NotRtty && ++BadWindows >= BadToReject) Verdict = RttyVerdict.NotRtty;
    }

    /// <summary>O fereastra: puterea pe Mark, pe Space si zgomotul, pe blocuri.</summary>
    public static WindowStats Judge(float[] mark, float[] space, float[] noise)
    {
        int n = mark.Length;
        var sorted = (float[])noise.Clone();
        Array.Sort(sorted);
        // zgomotul pe un ton, intr-un bloc: mediana (o emisie vecina scurta nu il ridica)
        float floor = Math.Max(sorted[n / 2], 1e-20f);
        // pauza: sub ~6 dB peste zgomot, dar si de 10 ori sub nivelul obisnuit al statiei. In benzile aglomerate
        // tonurile vecinilor cad pe frecventele zgomotului si il ridica; atunci o statie mai slaba decat vecinii ar
        // parea plina de pauze (CW) desi anvelopa ei e constanta
        float pause = 4 * floor;
        var levels = new List<float>(n);
        for (int i = 0; i < n; i++) if (mark[i] + space[i] >= pause) levels.Add(mark[i] + space[i]);
        if (levels.Count > 0)
        {
            levels.Sort();
            pause = Math.Min(pause, levels[levels.Count / 2] / 10);
        }
        int on = 0, flips = 0, gap = 0, pendingGap = 0, state = 0;
        double dom = 0;
        bool seenOn = false;
        for (int i = 0; i < n; i++)
        {
            float e = mark[i] + space[i];
            if (e < pause)
            {
                if (seenOn) pendingGap++;
                state = 0;
                continue;
            }
            // pauza scurta (sub ~150 ms) intre doua blocuri cu semnal: CW, nu RTTY
            if (pendingGap is > 0 and <= 12) gap += pendingGap;
            pendingGap = 0;
            seenOn = true;
            on++;
            double d = (mark[i] - space[i]) / e;
            dom += Math.Abs(d);
            int s = d > 0.3 ? 1 : d < -0.3 ? -1 : 0;
            if (s != 0)
            {
                if (state != 0 && s != state) flips++;
                state = s;
            }
        }
        double onFrac = on / (double)n;
        if (on == 0) return new WindowStats(0, 0, 0, 0, RttyVerdict.Unknown);
        dom /= on;
        double rate = flips / (on * BlockSeconds);
        double gapFrac = gap / (double)on;
        RttyVerdict v;
        if (onFrac < 0.4) v = RttyVerdict.Unknown;                         // mai mult oprit: nu se poate spune
        // masurat: RTTY 18-25 schimbari/s (diddle ~13), dominanta 0,8-0,9, fara pauze; CW 0-5/s si 15-40 % pauze
        else if (dom >= 0.55 && rate >= 10 && gapFrac <= 0.05) v = RttyVerdict.Rtty;
        else if (rate < 5 || dom < 0.35 || gapFrac > 0.12) v = RttyVerdict.NotRtty;
        else v = RttyVerdict.Unknown;
        return new WindowStats(onFrac, dom, rate, gapFrac, v);
    }
}
