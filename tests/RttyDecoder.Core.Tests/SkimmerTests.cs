using RttyDecoder.Core.Baudot;
using RttyDecoder.Core.DeepRtty;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Core.Tests;

/// <summary>Skimmer-ul RTTY pe IQ sintetic: mai multe statii pe frecvente diferite, Mark sus pe RF.</summary>
public class SkimmerTests : IClassFixture<DeepRttyModelFixture>
{
    private readonly DeepRttyModel _model;
    public SkimmerTests(DeepRttyModelFixture fixture) => _model = fixture.Model;

    internal const int Rate = 96_000;
    internal const long Center = 14_080_000;

    /// <summary>O statie: centrul perechii fata de centrul IQ, textul, amplitudinea.</summary>
    internal sealed record Station(double OffsetHz, string Text, double Amplitude, double StartSeconds = 0);

    /// <summary>
    /// IQ complex cu statii RTTY 45,45 baud, shift 170, faza continua: Mark = centru + 85 Hz (tonul de sus).
    /// Fiecare statie: pauza pe Mark pana la start, 3 LTRS, textul, apoi Mark. Zgomot gaussian complex.
    /// </summary>
    internal static float[] Generate(double seconds, IEnumerable<Station> stations, double noise, long seed)
    {
        int pairs = (int)(seconds * Rate);
        var iq = new double[2 * pairs];
        foreach (var st in stations)
        {
            // bitii: true = Mark; jumatati de bit ca la 1,5 biti de stop
            var bits = new List<bool>();
            int idleHalves = (int)(st.StartSeconds * 45.45 * 2) + 20;
            for (int i = 0; i < idleHalves; i++) bits.Add(true);
            var codec = new BaudotCodec();
            void Char(int code)
            {
                bits.Add(false); bits.Add(false);
                for (int b = 0; b < 5; b++) { bool m = ((code >> b) & 1) == 1; bits.Add(m); bits.Add(m); }
                bits.Add(true); bits.Add(true); bits.Add(true);
            }
            for (int i = 0; i < 3; i++) Char(BaudotCodec.Ltrs);
            foreach (char c in st.Text) foreach (int code in codec.Encode(c)) Char(code);
            double halfBit = Rate / 45.45 / 2;
            double phase = 0;
            for (int i = 0; i < pairs; i++)
            {
                int idx = (int)(i / halfBit);
                bool mark = idx >= bits.Count || bits[idx];
                double f = st.OffsetHz + (mark ? 85 : -85);
                phase += 2 * Math.PI * f / Rate;
                iq[2 * i] += st.Amplitude * Math.Cos(phase);
                iq[2 * i + 1] += st.Amplitude * Math.Sin(phase);
            }
        }
        var rnd = new JavaRandom(seed);
        var result = new float[2 * pairs];
        for (int i = 0; i < 2 * pairs; i++) result[i] = (float)(iq[i] + noise * rnd.NextGaussian());
        return result;
    }

    internal static void Run(RttySkimmer sk, float[] iq)
    {
        const int block = 1920;   // 20 ms la 96 kHz
        var buf = new float[2 * block];
        int pairs = iq.Length / 2;
        for (int p = 0; p < pairs; p += block)
        {
            int n = Math.Min(block, pairs - p);
            Array.Copy(iq, 2 * p, buf, 0, 2 * n);
            sk.Process(buf, n);
        }
    }

    // statiile emit continuu (un CQ lung): skimmer-ul arata doar semnalele manipulate ca RTTY
    private const string Cq = "CQ CQ TEST DE YO9VA YO9VA YO9VA TEST CQ CQ TEST DE YO9VA YO9VA YO9VA TEST CQ CQ TEST DE YO9VA YO9VA YO9VA TEST";

    private static readonly Station[] Four =
    {
        new(-20_000, Cq, 0.05), new(-5_300, Cq, 0.02), new(7_100, Cq, 0.05), new(31_000, Cq, 0.01),
    };

    [Fact]
    public void GasesteStatiileSiFrecventaMarkului()
    {
        var sk = new RttySkimmer(Rate, null);
        sk.SetCenter(Center);
        Run(sk, Generate(6, Four.Select(s => s with { Text = "RYRYRYRYRY CQ TEST" }), 0.01, 1));
        var found = sk.Stations;
        Assert.True(found.Count == 4, string.Join("; ", found.Select(f => $"{f.MarkHz - Center - 85} snr {f.SnrDb:0}")));
        foreach (var st in Four)
        {
            long mark = Center + (long)st.OffsetHz + 85;
            Assert.Contains(found, f => Math.Abs(f.MarkHz - mark) <= 5);
        }
    }

    /// <summary>
    /// Concurs: statii la 90-130 Hz una de alta, cu tonurile intercalate (Mark-ul uneia intre tonurile alteia).
    /// Toate se gasesc; perechile false (Mark de la una, Space de la alta) se resping.
    /// </summary>
    [Fact]
    public void StatiiIntercalateLa90Pana130Hz()
    {
        var dense = new[]
        {
            new Station(1_000, Cq, 0.03), new Station(1_128, Cq.Replace("YO9VA", "DL1ABC"), 0.03),
            new Station(1_216, Cq.Replace("YO9VA", "W1AW"), 0.03), new Station(1_342, Cq.Replace("YO9VA", "OH2BH"), 0.03),
        };
        var sk = new RttySkimmer(Rate, null);
        sk.SetCenter(Center);
        Run(sk, Generate(12, dense, 0.005, 5));
        var found = sk.Stations;
        string seen = string.Join("; ", found.Select(f => $"{f.MarkHz - Center - 85} snr {f.SnrDb:0}"));
        Assert.True(found.Count == dense.Length, seen);
        foreach (var st in dense)
            Assert.Contains(found, f => Math.Abs(f.MarkHz - (Center + (long)st.OffsetHz + 85)) <= 8);
    }

    [Theory]
    [InlineData(0, true)]      // aceeasi statie
    [InlineData(64, true)]     // banda laterala a unei statii tari
    [InlineData(90, false)]    // statii intercalate
    [InlineData(128, false)]
    [InlineData(165, true)]    // Mark-ul uneia peste Space-ul celeilalte
    [InlineData(220, false)]
    [InlineData(340, false)]
    public void TonurileSeSuprapun(double distanceHz, bool clash) =>
        Assert.Equal(clash, RttySkimmer.TonesClash(distanceHz));

    [Fact]
    public void DoarZgomotFaraStatii()
    {
        var sk = new RttySkimmer(Rate, null);
        sk.SetCenter(Center);
        Run(sk, Generate(8, Array.Empty<Station>(), 0.02, 2));
        Assert.Empty(sk.Stations);
    }

    [Fact]
    public void UnTonSimpluNuEStatie()
    {
        // o purtatoare (CW, broadcast) nu are pereche la 170 Hz
        int pairs = 6 * Rate;
        var iq = Generate(6, Array.Empty<Station>(), 0.01, 3);
        for (int i = 0; i < pairs; i++) { double p = 2 * Math.PI * 12_345.0 * i / Rate; iq[2 * i] += (float)(0.05 * Math.Cos(p)); iq[2 * i + 1] += (float)(0.05 * Math.Sin(p)); }
        var sk = new RttySkimmer(Rate, null);
        Run(sk, iq);
        Assert.Empty(sk.Stations);
    }

    /// <summary>
    /// Pile Up: in zona prioritara statia apare in lista imediat ce e gasita, fara verificarea pe canal, chiar daca
    /// doua statii mai puternice din afara zonei au luat deja canalele.
    /// </summary>
    [Fact]
    public void ZonaPileUpFaraVerificareSiCuDecodorIntai()
    {
        var stations = new[] { new Station(2_000, Cq, 0.01), new Station(-15_000, Cq, 0.05), new Station(20_000, Cq, 0.05) };
        var iq = Generate(2.4, stations, 0.005, 9);
        long weak = Center + 2_000 + 85;

        var plain = new RttySkimmer(Rate, null) { MaxDecoders = 2 };
        plain.SetCenter(Center);
        Run(plain, iq);
        Assert.DoesNotContain(plain.Stations, f => Math.Abs(f.MarkHz - weak) <= 5);   // inca in verificare / fara canal

        var events = new List<SkimmerEvent>();
        var sk = new RttySkimmer(Rate, null) { MaxDecoders = 2, Focus = m => Math.Abs(m - weak) <= 300 };
        sk.Event += events.Add;
        sk.SetCenter(Center);
        Run(sk, iq);
        var st = Assert.Single(sk.Stations, f => Math.Abs(f.MarkHz - weak) <= 5);
        Assert.True(st.Verified);
        Assert.Contains(events, e => e.Kind == SkimmerEventKind.Verified && e.Reason.Contains("Pile Up"));
    }

    private static readonly string[] Texts =
    {
        "CQ TEST DE YO9VA YO9VA YO9VA K\nCQ TEST DE YO9VA YO9VA K\n",
        "DL1ABC 599 001 001 DE PA4O PA4O K\nTU 73\n",
        "CQ CQ DE W6IWI W6IWI W6IWI PSE K\nQRZ? DE W6IWI K\n",
    };

    [Fact]
    public void DecodeazaMaiMulteStatiiDeodata()
    {
        var stations = new[] { new Station(-12_000, Texts[0], 0.04), new Station(3_300, Texts[1], 0.02), new Station(22_000, Texts[2], 0.03) };
        var sk = new RttySkimmer(Rate, _model.RunConcurrent);
        sk.SetCenter(Center);
        Run(sk, Generate(28, stations, 0.01, 4));
        Assert.True(sk.Stations.Count == 3, string.Join("; ", sk.Stations.Select(f => $"{f.MarkHz - Center - 85} dec {f.Decoding} txt '{f.Text}'")));
        foreach (var st in stations)
        {
            var s = Assert.Single(sk.Stations, f => Math.Abs(f.MarkHz - (Center + (long)st.OffsetHz + 85)) <= 5);
            // pe Rapid textul se confirma mai devreme: o statie care a terminat poate fi deja in pauza (decodorul eliberat)
            Assert.True(s.Decoding || s.Idle, $"{st.OffsetHz}: idle {s.Idle} hop {s.Hop} txt '{s.Text}'");
            string text = Synthetic.Normalize(s.Text);
            Assert.Contains(Synthetic.Normalize(st.Text).Split(' ')[2], text);
            Assert.True(Synthetic.Cer(st.Text, s.Text) < 0.1, $"{st.OffsetHz}: {s.Text}");
        }
    }

    [Fact]
    public void StatiaAcordataTrecepeTurboFaraTextDublat()
    {
        var stations = new[] { new Station(-12_000, Texts[0], 0.04), new Station(3_300, Texts[1], 0.02) };
        var sk = new RttySkimmer(Rate, _model.RunConcurrent);
        sk.SetCenter(Center);
        var iq = Generate(28, stations, 0.01, 4);
        int half = 2 * Rate * 9;                                  // 9 s, apoi QSY pe prima statie
        Run(sk, iq[..half]);
        var a = Assert.Single(sk.Stations, f => Math.Abs(f.MarkHz - (Center - 12_000 + 85)) <= 5);
        var b = Assert.Single(sk.Stations, f => Math.Abs(f.MarkHz - (Center + 3_300 + 85)) <= 5);
        Assert.Equal(sk.DeepHop, a.Hop);
        long mark = a.MarkHz;
        sk.Priority = m => Math.Abs(m - mark) <= 60;
        bool sawTurbo = false, sawProvisional = false;
        const int block = 2 * 1920;
        for (int p = half; p < iq.Length; p += block)
        {
            Run(sk, iq[p..Math.Min(iq.Length, p + block)]);
            sawTurbo |= a.Hop == sk.FastHop;
            sawProvisional |= a.ProvisionalText.Length > 0;
        }
        Assert.True(sawTurbo, $"hop={a.Hop} probe={a.Probe != null} need={a.NeedsHistory} mixer={a.Mixer != null} idle={a.Idle} text={a.Text}");
        Assert.True(sawProvisional);
        Assert.NotEqual(sk.FastHop, b.Hop);                      // celelalte raman pe pasul lor
        // schimbarea pasului nu dubleaza si nu pierde text
        Assert.True(Synthetic.Cer(stations[0].Text, a.Text) < 0.1, a.Text);
        Assert.True(Synthetic.Cer(stations[1].Text, b.Text) < 0.1, b.Text);
    }

    [Fact]
    public void SpectruOglinditDaAceleasiStatii()
    {
        var stations = new[] { new Station(-9_000, Texts[0], 0.04), new Station(15_000, Texts[2], 0.03) };
        var iq = Generate(24, stations, 0.01, 5);
        // receptor cu I si Q inversate: in IQ totul e in oglinda
        var mirrored = (float[])iq.Clone();
        for (int i = 1; i < mirrored.Length; i += 2) mirrored[i] = -mirrored[i];
        var sk = new RttySkimmer(Rate, _model.RunConcurrent) { Mirror = true };
        sk.SetCenter(Center);
        Run(sk, mirrored);
        foreach (var st in stations)
        {
            var s = Assert.Single(sk.Stations, f => Math.Abs(f.MarkHz - (Center + (long)st.OffsetHz + 85)) <= 5);
            Assert.True(Synthetic.Cer(st.Text, s.Text) < 0.1, s.Text);
        }
    }

    [Fact]
    public void CentrulNouScoateStatiile()
    {
        var sk = new RttySkimmer(Rate, null);
        sk.SetCenter(Center);
        Run(sk, Generate(5, Four, 0.01, 6));
        Assert.NotEmpty(sk.Stations);
        sk.SetCenter(Center + 50_000);
        Assert.Empty(sk.Stations);
    }

    [Fact]
    public void BenzileLateraleAleUneiStatiiPuterniceNuSuntStatii()
    {
        // statie locala foarte puternica (~65 dB peste zgomot): ritmul de 45,45 Bd face "perechi" la 170 Hz
        // la +-340, 520, 700 Hz, cu 45-55 dB mai jos
        var sk = new RttySkimmer(Rate, null);
        sk.SetCenter(Center);
        const string text = "CQ TEST YO9VA YO9VA RYRYRYRYRY CQ TEST YO9VA YO9VA RYRYRYRYRY ";
        Run(sk, Generate(8, new[] { new Station(3_000, text + text, 0.3), new Station(-9_000, text + text, 0.1) }, 0.0003, 9));
        var marks = sk.Stations.Select(st => st.MarkHz - Center - 85).OrderBy(x => x).ToArray();
        Assert.Equal(2, marks.Length);
        Assert.InRange(marks[0], -9_005, -8_995);
        Assert.InRange(marks[1], 2_995, 3_005);
    }

    [Fact]
    public void StatieSlabaLangaUnaTareRamane()
    {
        // 30 dB mai slaba, la 600 Hz de una foarte tare: e o statie (benzile laterale sunt cu ~47 dB mai jos acolo)
        var sk = new RttySkimmer(Rate, null);
        sk.SetCenter(Center);
        Run(sk, Generate(6, new[] { new Station(3_000, Cq, 0.3), new Station(3_600, Cq, 0.3 / 31.6) }, 0.0003, 10));
        Assert.Equal(2, sk.Stations.Count);
        Assert.Contains(sk.Stations, st => Math.Abs(st.MarkHz - Center - 85 - 3_600) <= 5);
        Assert.True(RttySkimmer.SkirtDb(600) > 40);
    }

    /// <summary>Adauga in IQ un semnal complex cu frecventa instantanee data (Hz fata de centru) la fiecare esantion.</summary>
    private static void AddTone(float[] iq, Func<int, double> hzAt, Func<int, double> ampAt)
    {
        double ph = 0;
        for (int i = 0; i < iq.Length / 2; i++)
        {
            ph += 2 * Math.PI * hzAt(i) / Rate;
            double a = ampAt(i);
            if (a == 0) continue;
            iq[2 * i] += (float)(a * Math.Cos(ph));
            iq[2 * i + 1] += (float)(a * Math.Sin(ph));
        }
    }

    [Fact]
    public void DoarRttyNuFt8CwSauPurtatoare()
    {
        var iq = Generate(16, new[] { new Station(-20_000, Cq + Cq, 0.05), new Station(7_100, Cq + Cq, 0.02) }, 0.01, 11);
        // doua FT8 la 170 Hz unul de altul (8 tonuri la 6,25 Hz, simboluri de 160 ms)
        foreach (var (f0, seed) in new[] { (12_000.0, 1), (12_170.0, 2) })
        {
            var r = new Random(seed);
            var tones = Enumerable.Range(0, 200).Select(_ => r.Next(8)).ToArray();
            AddTone(iq, i => f0 + 6.25 * tones[i / (int)(0.16 * Rate)], _ => 0.04);
        }
        // doua CW (22 WPM) la 170 Hz unul de altul
        foreach (var (f0, seed) in new[] { (-30_000.0, 3), (-29_830.0, 4) })
        {
            var r = new Random(seed);
            var on = new bool[iq.Length / 2];
            int dit = (int)(0.055 * Rate);
            for (int i = 0; i < on.Length;)
            {
                int len = (r.Next(2) == 0 ? 1 : 3) * dit;
                for (int k = 0; k < len && i < on.Length; k++, i++) on[i] = true;
                i += (r.Next(4) == 0 ? 3 : 1) * dit;
            }
            AddTone(iq, _ => f0, i => on[i] ? 0.04 : 0);
        }
        // doua purtatoare la 170 Hz
        AddTone(iq, _ => 25_000, _ => 0.03);
        AddTone(iq, _ => 25_170, _ => 0.02);

        var sk = new RttySkimmer(Rate, null);
        sk.SetCenter(Center);
        var shown = new List<long>();
        sk.StationAdded += st => shown.Add(st.MarkHz - Center - 85);
        Run(sk, iq);
        // niciodata aratate, nici macar o clipa
        Assert.Equal(2, shown.Count);
        var marks = sk.Stations.Select(st => st.MarkHz - Center - 85).OrderBy(x => x).ToArray();
        Assert.Equal(2, marks.Length);
        Assert.InRange(marks[0], -20_005, -19_995);
        Assert.InRange(marks[1], 7_095, 7_105);
        Assert.Equal(0, sk.PendingCount);   // celelalte au fost scoase, nu asteapta la nesfarsit
    }

    [Fact]
    public void CentrulVineCuBlocurileIq()
    {
        // receptorul mutat dupa VFO: blocurile deja in coada au centrul vechi, cele noi pe cel nou -
        // statiile se reiau si se dau cu centrul nou
        using var sk = new RttySkimmer(Rate, null) { MaxQueueSeconds = 60 };   // tot IQ-ul odata, fara pierderi
        sk.SetCenter(Center);
        var iq = Generate(5, new[] { new Station(7_100, "CQ CQ DE W1AW W1AW CQ CQ DE W1AW W1AW K", 0.05) }, 0.01, 8);
        const int block = 1920;
        long moved = Center + 50_000;
        foreach (long center in new[] { Center, moved })
            for (int p = 0; p < iq.Length / 2; p += block)
                sk.Feed(iq[(2 * p)..Math.Min(iq.Length, 2 * (p + block))], Math.Min(block, iq.Length / 2 - p), center);
        for (int wait = 0; wait < 600 && (sk.PendingSeconds > 0 || sk.CenterHz != moved); wait++) Thread.Sleep(50);
        Thread.Sleep(200);
        Assert.Equal(0, sk.Overruns);
        Assert.Equal(moved, sk.CenterHz);
        var st = Assert.Single(sk.Stations);
        Assert.InRange(st.MarkHz, moved + 7_100 + 85 - 15, moved + 7_100 + 85 + 15);
    }

    [Fact]
    public void BlocuriMiciDeLaReceptorSeAduna()
    {
        // SDRplay cu decimare: cateva zeci de esantioane pe apel. Se aduna in bucati de 20 ms, altfel fiecare
        // bloc trece prin toate statiile si procesarea ramane in urma timpului real.
        using var sk = new RttySkimmer(Rate, null) { MaxQueueSeconds = 60 };
        sk.SetCenter(Center);
        var iq = Generate(5, new[] { new Station(-7_100, "CQ CQ DE W1AW W1AW CQ CQ DE W1AW W1AW K", 0.05) }, 0.01, 11);
        var block = new float[64];
        for (int p = 0; p + 32 <= iq.Length / 2; p += 32)
        {
            Array.Copy(iq, 2 * p, block, 0, 64);
            sk.Feed(block, 32, Center);
        }
        for (int wait = 0; wait < 600 && sk.PendingSeconds > 0; wait++) Thread.Sleep(50);
        Thread.Sleep(200);
        Assert.Equal(0, sk.Overruns);
        var st = Assert.Single(sk.Stations);
        Assert.InRange(st.MarkHz, Center - 7_100 + 85 - 15, Center - 7_100 + 85 + 15);
        Assert.Equal(sk.MaxDecoders, sk.DecoderLimit);
        // incarcarea: doar ca e masurata - valoarea e timp de ceas si depinde de cat de ocupat e runner-ul CI;
        // ca procesarea tine pasul o arata deja Overruns == 0 si coada golita
        Assert.True(double.IsFinite(sk.Load) && sk.Load > 0, $"Load = {sk.Load}");
    }

    [Theory]
    [InlineData(48_000)]
    [InlineData(96_000)]
    [InlineData(192_000)]
    public void MixerulDa3200HzDinOriceRata(int rate)
    {
        var m = new ChannelMixer(rate, 1000);
        int pairs = rate;   // 1 s
        var iq = new float[2 * pairs];
        int got = 0;
        for (int i = 0; i < pairs; i += 4800) got += m.Process(iq.AsSpan(2 * i), Math.Min(4800, pairs - i)).Length;
        Assert.InRange(got, 3199, 3201);
    }

    [Fact]
    public void MixerulInversatMutaTonulPeCealaltaFrecventa()
    {
        // un ton la +85 Hz de centrul perechii (Mark-ul normal): in audio la 715 Hz, inversat la 885 Hz
        const int rate = 48_000;
        var iq = new float[2 * rate];
        for (int i = 0; i < rate; i++)
        {
            double ph = 2 * Math.PI * (1000 + 85) * i / rate;
            iq[2 * i] = (float)Math.Cos(ph); iq[2 * i + 1] = (float)Math.Sin(ph);
        }
        double Power(ReadOnlySpan<float> x, double hz)
        {
            double re = 0, im = 0;
            for (int i = x.Length / 2; i < x.Length; i++) { re += x[i] * Math.Cos(2 * Math.PI * hz * i / 3200); im += x[i] * Math.Sin(2 * Math.PI * hz * i / 3200); }
            return re * re + im * im;
        }
        var normal = new ChannelMixer(rate, 1000);
        var a = normal.Process(iq, rate).ToArray();
        var opposite = normal.Opposite.ToArray();
        var inverted = new ChannelMixer(rate, 1000) { Invert = true };
        var b = inverted.Process(iq, rate).ToArray();
        Assert.True(Power(a, 715) > 100 * Power(a, 885));
        Assert.True(Power(b, 885) > 100 * Power(b, 715));
        Assert.Equal(b, opposite);   // polaritatea opusa vine din acelasi calcul
    }
}

/// <summary>Masuratoarea de viteza ruleaza singura: in paralel cu celelalte teste DeepRTTY ar imparti nucleele cu ele.</summary>
[CollectionDefinition("Skimmer viteza", DisableParallelization = true)]
public sealed class SkimmerSpeedCollection : ICollectionFixture<DeepRttyModelFixture> { }

[Collection("Skimmer viteza")]
public class SkimmerSpeedTests
{
    private readonly DeepRttyModel _model;
    public SkimmerSpeedTests(DeepRttyModelFixture fixture) => _model = fixture.Model;

    [Fact]
    public void DouazeciSiCinciDeStatiiMaiRepedeDecatTimpulReal()
    {
        // ca intr-un concurs: 25 de statii la 1,5 kHz una de alta, niveluri diferite, 20 s
        var stations = Enumerable.Range(0, 25)
            .Select(i => new SkimmerTests.Station(-38_000 + i * 1_500 + (i % 3) * 170, $"CQ TEST DE YO{i % 10}AB{(char)('A' + i)} K ", 0.005 + 0.002 * (i % 5), i * 0.1))
            .ToArray();
        var iq = SkimmerTests.Generate(20, stations, 0.01, 7);
        var sk = new RttySkimmer(SkimmerTests.Rate, _model.RunConcurrent);
        sk.SetCenter(SkimmerTests.Center);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        SkimmerTests.Run(sk, iq);
        watch.Stop();
        Assert.Equal(25, sk.StationCount);
        Assert.Equal(25, sk.DecoderCount);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{watch.Elapsed.TotalSeconds:0.0} s pentru 20 s de IQ");
        int decoded = sk.Stations.Count(s => s.Text.Contains("CQ TEST", StringComparison.Ordinal));
        Assert.True(decoded >= 23, $"{decoded} din 25 cu text");
    }
}
