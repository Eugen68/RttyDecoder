using NAudio.Wave;
using RttyDecoder.Audio;

namespace RttyDecoder.Core.Tests;

public class AudioMonitorTests
{
    /// <summary>Iesire audio falsa: retine ce i s-a dat, fara placa de sunet.</summary>
    private sealed class IesireFalsa : IWavePlayer
    {
        public IWaveProvider? Sursa;
        public bool Porneste;
        public bool Eliberata;
        public bool AruncaLaInit;
        public float Volume { get; set; } = 1;
        public PlaybackState PlaybackState { get; private set; }
        public WaveFormat OutputWaveFormat => Sursa!.WaveFormat;
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
            if (AruncaLaInit) throw new InvalidOperationException("nicio placa de iesire");
            Sursa = waveProvider;
        }

        public void Play() { Porneste = true; PlaybackState = PlaybackState.Playing; }
        public void Stop() => PlaybackState = PlaybackState.Stopped;
        public void Pause() => PlaybackState = PlaybackState.Paused;
        public void Dispose() => Eliberata = true;
        public void Deconecteaza() => PlaybackStopped?.Invoke(this, new StoppedEventArgs(new IOException("placa deconectata")));

        public short[] Citeste(int n)
        {
            var b = new byte[n * 2];
            int r = Sursa!.Read(b, 0, b.Length);
            var s = new short[r / 2];
            Buffer.BlockCopy(b, 0, s, 0, r);
            return s;
        }
    }

    private static float[] Sinus(int n, int fs, double hz, double amp = 0.5) =>
        Enumerable.Range(0, n).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / fs))).ToArray();

    [Fact]
    public void RedaEsantioaneleCuVolumul()
    {
        var iesiri = new List<IesireFalsa>();
        using var m = new AudioMonitor(() => { var o = new IesireFalsa(); iesiri.Add(o); return o; });
        m.Volume = 0.5f;
        var x = Sinus(4800, 48000, 1000);
        m.Write(x, x.Length, 48000); // oprit: nu se intampla nimic
        Assert.Empty(iesiri);

        m.Start();
        m.Write(x, x.Length, 48000);
        var o = Assert.Single(iesiri);
        Assert.True(o.Porneste);
        Assert.Equal(48000, o.Sursa!.WaveFormat.SampleRate);
        Assert.Equal(1, o.Sursa.WaveFormat.Channels);
        Assert.Equal(16, o.Sursa.WaveFormat.BitsPerSample);
        // 100 ms: sub rezerva (150 ms), deci inca liniste
        Assert.All(o.Citeste(480), v => Assert.Equal(0, v));
        m.Write(x, x.Length, 48000);
        // 200 ms in asteptare: porneste, cu intrare lina (5 ms), apoi tonul cu volumul
        var y = o.Citeste(4800);
        Assert.True(Math.Abs((int)y[0]) < 300);
        short varf = y.Skip(480).Max();
        Assert.InRange(varf, 0.25 * 32767 * 0.97, 0.25 * 32767 * 1.01);
    }

    [Fact]
    public void SchimbareaDeRataRedeschideRedarea()
    {
        var iesiri = new List<IesireFalsa>();
        using var m = new AudioMonitor(() => { var o = new IesireFalsa(); iesiri.Add(o); return o; });
        m.Start();
        m.Write(Sinus(800, 8000, 500), 800, 8000);
        m.Write(Sinus(800, 8000, 500), 800, 8000);
        Assert.Single(iesiri);
        m.Write(Sinus(4410, 44100, 500), 4410, 44100);
        Assert.Equal(2, iesiri.Count);
        Assert.True(iesiri[0].Eliberata);
        Assert.Equal(44100, iesiri[1].Sursa!.WaveFormat.SampleRate);
        m.Stop();
        Assert.True(iesiri[1].Eliberata);
    }

    [Fact]
    public void IntarziereaNuCrestePesteMaxim()
    {
        IesireFalsa? o = null;
        using var m = new AudioMonitor(() => o = new IesireFalsa());
        m.Start();
        // intrarea "merge mai repede" decat iesirea: 2 s scrise, nimic citit
        for (int k = 0; k < 20; k++) m.Write(Sinus(4800, 48000, 1000), 4800, 48000);
        Assert.True(m.BufferedMs <= AudioMonitor.TargetMs + AudioMonitor.MaxBufferMs, $"{m.BufferedMs} ms");
        Assert.True(m.BufferResets > 0);
    }

    [Fact]
    public void CeasurileDiferiteNuFacPocnituri()
    {
        // sursa cu 0,3% mai repede decat placa (ceasuri diferite), in blocuri de 20 ms, 2 minute: viteza de redare
        // se ajusteaza fin, deci bufferul nu se goleste si nu se taie
        IesireFalsa? o = null;
        using var m = new AudioMonitor(() => o = new IesireFalsa());
        m.Start();
        const int fs = 8000;
        double scris = 0;
        int scrise = 0;
        for (int k = 0; k < 6000; k++)
        {
            scris += 160 * 1.003;
            int n = (int)scris - scrise;
            m.Write(Sinus(n, fs, 1000, 0.5), n, fs);
            scrise += n;
            if (k % 2 == 1) o!.Citeste(320);   // placa cere 40 ms o data la doua blocuri
        }
        Assert.Equal(0, m.BufferResets);
        Assert.Equal(0, m.Underruns);
        Assert.InRange(m.BufferedMs, 100, 300);

        // si invers: sursa cu 0,3% mai incet
        using var m2 = new AudioMonitor(() => o = new IesireFalsa());
        m2.Start();
        scris = 0; scrise = 0;
        for (int k = 0; k < 6000; k++)
        {
            scris += 160 * 0.997;
            int n = (int)scris - scrise;
            m2.Write(Sinus(n, fs, 1000, 0.5), n, fs);
            scrise += n;
            if (k % 2 == 1) o!.Citeste(320);
        }
        Assert.Equal(0, m2.Underruns);
        Assert.Equal(0, m2.BufferResets);
    }

    [Fact]
    public void LaGolSunetulSeStingeLin()
    {
        IesireFalsa? o = null;
        using var m = new AudioMonitor(() => o = new IesireFalsa());
        m.Volume = 1;
        m.Start();
        const int fs = 8000;
        var dc = Enumerable.Repeat(0.5f, 1600).ToArray();   // 200 ms constant: o treapta ar fi o pocnitura
        m.Write(dc, dc.Length, fs);
        var y = o!.Citeste(2400);   // 300 ms cerute, doar 200 ms au venit
        Assert.Equal(1, m.Underruns);
        // nicio saritura mare intre doua esantioane vecine (intrarea si iesirea din liniste sunt line)
        for (int i = 1; i < y.Length; i++) Assert.True(Math.Abs(y[i] - y[i - 1]) < 32767 * 0.05, $"saritura la {i}: {y[i - 1]} -> {y[i]}");
        Assert.Equal(0, y[^1]);
        // sursa are sacadari mai mari: rezerva creste cu 100 ms, deci 200 ms nu mai ajung ca sa porneasca
        Assert.Equal(AudioMonitor.TargetMs + AudioMonitor.TargetStepMs, m.CurrentTargetMs, 6);
        m.Write(dc, dc.Length, fs);
        Assert.All(o.Citeste(80), v => Assert.Equal(0, v));
        // revine dupa ce se strange noua rezerva
        m.Write(dc, dc.Length, fs);
        var z = o.Citeste(800);
        Assert.True(z.Max() > 0.45 * 32767);

        // rezerva nu creste peste maxim, oricate goluri ar fi
        for (int k = 0; k < 20; k++)
        {
            m.Write(dc, dc.Length, fs);
            o.Citeste(16000);
        }
        Assert.Equal(AudioMonitor.MaxTargetMs, m.CurrentTargetMs, 6);
    }

    [Fact]
    public void FaraPlacaDeIesireSeOpresteSiAnunta()
    {
        using var m = new AudioMonitor(() => new IesireFalsa { AruncaLaInit = true });
        Exception? err = null;
        m.Failed += e => err = e;
        m.Start();
        m.Write(Sinus(480, 48000, 1000), 480, 48000);
        Assert.NotNull(err);
        Assert.False(m.IsEnabled);
    }

    [Fact]
    public void PlacaDeconectataInTimpulRedarii()
    {
        IesireFalsa? o = null;
        using var m = new AudioMonitor(() => o = new IesireFalsa());
        Exception? err = null;
        m.Failed += e => err = e;
        m.Start();
        m.Write(Sinus(480, 48000, 1000), 480, 48000);
        o!.Deconecteaza();
        Assert.IsType<IOException>(err);
        Assert.False(m.IsEnabled);
        Assert.True(o.Eliberata);
        m.Write(Sinus(480, 48000, 1000), 480, 48000); // dupa eroare nu mai reda
    }
}
