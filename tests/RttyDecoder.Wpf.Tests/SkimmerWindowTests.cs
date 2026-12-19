using System.IO;
using HamCallsign;
using HamRig;
using HamSdr;
using RttyDecoder.Core.DeepRtty;
using RttyDecoder.Wpf.Skimmer;

namespace RttyDecoder.Wpf.Tests;

/// <summary>Fereastra skimmer-ului: indicativul statiei, QSY-ul pe ea, urmarirea VFO-ului, lista.</summary>
// SkimmerIqTap e static: testele care publica sau asculta IQ nu ruleaza in paralel
[Collection("SkimmerIqTap")]
public class SkimmerWindowTests
{
    private static readonly CallsignRecognizer Recognizer = new() { MyCall = "YO9VA" };

    private static string? CallOf(string text) => SkimmerCalls.Best(text, Recognizer.Recognize)?.Match.Callsign.Full;

    [Fact]
    public void IndicativulDupaDeSauCq()
    {
        Assert.Equal("W1AW", CallOf("CQ CQ DE W1AW W1AW K"));
        Assert.Equal("DL1ABC", CallOf("CQ TEST DL1ABC DL1ABC"));
        // corespondentul pomenit primul nu e statia care emite
        Assert.Equal("W1AW", CallOf("YO3XYZ DE W1AW TU 73"));
    }

    [Fact]
    public void CorespondentulCuRaportNuEStatia()
    {
        // statia care conduce concursul trimite indicativul celui care a chemat, urmat de raport
        Assert.Equal("DL1ABC", CallOf("TEST DL1ABC DL1ABC   OK1XYZ 599 012 012   TU DL1ABC"));
    }

    [Fact]
    public void InPileUpRamaneCelCareFaceRun()
    {
        // corespondentii cheama "DE X X K" si "X X X" (de mai multe ori); cel care face run: CQ / TEST / QRZ in jur
        Assert.Equal("OK2SLS", CallOf(
            "CQ TEST DE OK2SLS OK2SLS OK2SLS K   DE AE5T AE5T K   AE5T TU 599 039 039 OK2SLS   TU 599 018 018 AE5T   " +
            "TU AE5T OK2SLS TEST   DE PW2D PW2D K   PW2D PW2D PW2D   DE PW2D PW2D K   PW2D 599 040 040"));
    }

    [Fact]
    public void AltRunPeAceeasiFrecventaIaLocul()
    {
        // JH0WJE a terminat run-ul; HA8AT cheama CQ pe aceeasi frecventa (emisiile despartite de CR LF)
        string text = "TU 599 035 035\r\nTU JH0WJE QRZ?\r\nDK1OAX TU 599\r\nCQ TEST DE HA8AT HA8AT HA8AT K\r\nWA1FXK WA1FXK\r\n";
        Assert.Equal("HA8AT", SkimmerCalls.Handover(text, "JH0WJE", Recognizer.Recognize)?.Match.Callsign.Full);
        // acelasi run: nimic
        Assert.Null(SkimmerCalls.Handover(text, "HA8AT", Recognizer.Recognize));
    }

    [Fact]
    public void CorespondentulDupaCqNuIaLoculRunului()
    {
        // "TU I4DZ CQ" e sfarsitul emisiei run-ului; SP5TWA cheama in emisia lui, nu e run
        string text = "TU 599 032 032\r\nTU I4DZ CQ\r\nSP5TWA SP5TWA SP5TWA\r\nSP5TWA 599 009 009\r\nTU 599 017 017 SP5TWA\r\n";
        Assert.Null(SkimmerCalls.Handover(text, "I4DZ", Recognizer.Recognize));
        Assert.Equal("I4DZ", CallOf("CQ TEST DE I4DZ I4DZ K\r\n" + text));
    }

    [Fact]
    public void IndicativulPropriuNiciodata()
    {
        Assert.Null(CallOf("YO9VA YO9VA 599 001"));
        Assert.Equal("K1ABC", CallOf("YO9VA DE K1ABC K1ABC"));
    }

    [Theory]
    [InlineData("", "CQ TEST IK7YTT", false)]
    [InlineData("CQ TEST IK7YTT", "CQ TEST IK7YTT IK7YTT", false)]
    [InlineData("CQ TEST IK7YTT", "CQ TEST IK7YTT YO9VA 5NN 012", true)]
    [InlineData("CQ TEST IK7YTT", "CQ TEST IK7YTT DL1ABC 579 15", true)]
    [InlineData("DL1ABC 599 012 TU", "DL1ABC 599 012 TU CQ TEST", false)]   // raportul vechi nu conteaza
    [InlineData("TU IK7YTT 5", "TU IK7YTT 5NN 014", true)]                  // raport rupt intre doua bucati
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxx CQ TEST DE IK7YTT", "xxxxxxxxx CQ TEST DE IK7YTT OK1AB 5NN", true)] // buffer scurtat
    public void RaportNouInTextulStatiei(string before, string now, bool expected) =>
        Assert.Equal(expected, SkimmerRow.HasNewReport(before, now));

    [Fact]
    public void TextulEvidentiazaRaportulIndicativulSiIndicativulPropriu()
    {
        var parts = SkimmerTextBlock.Split("CQ TEST IK7YTT  YO9VA 5NN 012 579", "IK7YTT", "YO9VA").ToList();
        Assert.Equal("CQ TEST IK7YTT  YO9VA 5NN 012 579", string.Concat(parts.Select(p => p.Text)));   // textul ramane intreg
        Assert.Contains(parts, p => p is ("IK7YTT", SkimmerTextBlock.Kind.Call));
        Assert.Contains(parts, p => p is ("YO9VA", SkimmerTextBlock.Kind.MyCall));
        Assert.Contains(parts, p => p is ("5NN", SkimmerTextBlock.Kind.Report));
        Assert.Contains(parts, p => p is ("579", SkimmerTextBlock.Kind.Report));
        Assert.DoesNotContain(parts, p => p.Text.Contains("012") && p.Kind != SkimmerTextBlock.Kind.Plain);

        // DX-ul la limita: YO9UA / YO9VAE in loc de YO9VA - seamana cu indicativul propriu
        parts = SkimmerTextBlock.Split("YO9UA 599 012 YO9VAE YO9UB 3Y0K", "3Y0K", "YO9VA").ToList();
        Assert.Contains(parts, p => p is ("YO9UA", SkimmerTextBlock.Kind.NearMyCall));
        Assert.Contains(parts, p => p is ("YO9VAE", SkimmerTextBlock.Kind.NearMyCall));
        Assert.DoesNotContain(parts, p => p.Text.Contains("YO9UB") && p.Kind != SkimmerTextBlock.Kind.Plain);
        Assert.Contains(parts, p => p is ("3Y0K", SkimmerTextBlock.Kind.Call));
    }

    [Fact]
    public void CqDoarCaCuvant()
    {
        Assert.True(SkimmerCalls.IsCalling("CQ CQ DE W1AW"));
        Assert.False(SkimmerCalls.IsCalling("W1AW DE CQAB 599"));
        // doar ultimele caractere: un CQ vechi nu mai conteaza
        Assert.False(SkimmerCalls.IsCalling("CQ " + new string('E', 300)));
    }

    [Theory]
    // RTTY-L: afisajul e Mark-ul, NORM (Mark pe 2125)
    [InlineData(RigMode.RttyL, 14_080_000, 14_083_270, 14_083_270, 2125, false)]
    // RTTY-U: afisajul e Mark-ul, REV (Mark pe 2295)
    [InlineData(RigMode.RttyU, 14_080_000, 14_083_270, 14_083_270, 2295, true)]
    // USB / DATA-U: Mark-ul pe tonul de sus al perechii decodorului (1500 + 170), REV
    [InlineData(RigMode.DataU, 14_080_000, 14_083_270, 14_083_270 - 1670, 1670, true)]
    // LSB: Mark-ul pe tonul de jos (1500), NORM
    [InlineData(RigMode.Lsb, 7_040_000, 7_043_000, 7_043_000 + 1500, 1500, false)]
    public void QsyPeStatiaDinSkimmer(RigMode mode, long dial, long markRf, long expectedDial, double markAudio, bool reverse)
    {
        var plan = RttyDecoderViewModel.SkimmerQsyPlan(dial, mode, markRf, 1500);
        Assert.NotNull(plan);
        Assert.Equal(expectedDial, plan.Value.Dial);
        Assert.Equal(markAudio, plan.Value.MarkAudioHz);
        Assert.Equal(reverse, plan.Value.Reverse);
        // dupa QSY, Mark-ul decodorului e exact pe Mark-ul statiei gasite
        Assert.Equal(markRf, RttyDecoderViewModel.AudioToRf(plan.Value.Dial, mode, markAudio));
    }

    [Fact]
    public void FaraQsyInCw()
    {
        Assert.Null(RttyDecoderViewModel.SkimmerQsyPlan(14_080_000, RigMode.CwU, 14_083_000, 1500));
        Assert.Null(RttyDecoderViewModel.SkimmerQsyPlan(0, RigMode.RttyL, 14_083_000, 1500));
    }

    [Fact]
    public void AcordulFataDeStatie()
    {
        Assert.Equal(SkimmerTuning.Exact, SkimmerRow.TuningFor(14_083_280, 14_083_270));
        Assert.Equal(SkimmerTuning.Near, SkimmerRow.TuningFor(14_083_310, 14_083_270));
        Assert.Equal(SkimmerTuning.None, SkimmerRow.TuningFor(14_083_500, 14_083_270));
        Assert.Equal(SkimmerTuning.None, SkimmerRow.TuningFor(null, 14_083_270));
    }

    [Fact]
    public void PornesteLangaVfo()
    {
        var s = new SkimmerSettings { SampleRate = 96000, CenterHz = 7_040_000 };
        var rig = new RigState(true, 14_080_000, RigMode.RttyL, false, "");
        // VFO-ul la un sfert de banda sub centru
        Assert.Equal(14_104_000, SkimmerViewModel.StartCenter(s, rig));
        s.FollowVfo = false;
        Assert.Equal(7_040_000, SkimmerViewModel.StartCenter(s, rig));
        s.FollowVfo = true;
        s.Source = SkimmerSourceKind.Wav;
        Assert.Equal(7_040_000, SkimmerViewModel.StartCenter(s, rig));
    }

    [Fact]
    public void SetarileStricateSeRepara()
    {
        var s = new SkimmerSettings { SampleRate = 12345, Lna = 99, GainReductionDb = 5, Ppm = double.NaN, CenterHz = 5, DetectDb = 0, MaxDecoders = 0, Serial = null! };
        s.Sanitize();
        Assert.Equal(96000, s.SampleRate);
        Assert.Equal(27, s.Lna);
        Assert.Equal(20, s.GainReductionDb);
        Assert.Equal(0, s.Ppm);
        Assert.Equal(14_080_000, s.CenterHz);
        Assert.Equal(4, s.DetectDb);
        Assert.Equal(1, s.MaxDecoders);
        Assert.Equal("", s.Serial);
    }

    [Fact]
    public void OptiunileReceptorului()
    {
        var s = new SkimmerSettings { Lna = 2, GainReductionDb = 45, Agc = true, Ppm = 1.5, BroadcastNotch = true, Serial = "1234" };
        var o = SkimmerViewModel.RspOptionsFor(s, extraLna: 2);
        Assert.Equal(4, o.Lna);
        Assert.Equal(45, o.GainReductionDb);
        Assert.True(o.Agc);
        Assert.Equal(1.5, o.Ppm);
        Assert.True(o.BroadcastNotch);
        Assert.Equal("1234", o.Serial);
    }

    [Fact]
    public async Task InAfaraSegmentelorRttyNuCauta()
    {
        const int rate = 48000;
        const long center = 14_080_000;
        FakeSource? source = null;
        var vm = new SkimmerViewModel(new FakeHost(), new SkimmerSettings { Source = SkimmerSourceKind.Wav, CenterHz = center },
            (s, c) => source = new FakeSource(rate, c));
        await vm.StartAsync();
        try
        {
            // 14.071 (sub segment) si 14.083 (in segment)
            var iq = TwoStations(rate, 8, -9000, 3000);
            for (int i = 0; i < iq.Length; i += 2 * 960) source!.Push(iq[i..Math.Min(iq.Length, i + 2 * 960)]);
            for (int wait = 0; wait < 300 && vm.Rows.Count < 1; wait++) { await Task.Delay(50); vm.SyncRows(); }
            await Task.Delay(1500);
            vm.SyncRows();
            var row = Assert.Single(vm.Rows);
            Assert.InRange(row.MarkHz, center + 3000 - 15, center + 3000 + 15);
            Assert.Contains(vm.VisibleSegments, seg => seg.Band == "20m");
        }
        finally { vm.Stop(); }
    }

    [Theory]
    [InlineData("CQ TEST DE YO3ABC YO3ABC", 13, "YO3ABC")]
    [InlineData("TU 599 0123 BU", 9, "0123")]
    [InlineData("TU 599 0123 BU", 11, "0123")]                // chiar la capatul cuvantului
    [InlineData("TU 599 DL/YO9VA/P", 10, "DL/YO9VA/P")]
    [InlineData("TU 599 ", 7, null)]                         // pe spatiu
    public void ClickPeTextulStatieiAlegeCuvantul(string text, int index, string? word) =>
        Assert.Equal(word, SkimmerTextBlock.WordAround(text, index));

    [Fact]
    public async Task ListaRamaneLaSegmenteSiStaPeLocSubMouse()
    {
        const int rate = 48000;
        const long center = 14_080_000;
        FakeSource? source = null;
        var settings = new SkimmerSettings { Source = SkimmerSourceKind.Wav, CenterHz = center, BandPlanOnly = false };
        var vm = new SkimmerViewModel(new FakeHost(), settings, (s, c) => source = new FakeSource(rate, c));
        await vm.StartAsync();
        try
        {
            var iq = TwoStations(rate, 8, -9000, 3000);              // 14.071 (in afara segmentului) si 14.083
            for (int i = 0; i < iq.Length; i += 2 * 960) source!.Push(iq[i..Math.Min(iq.Length, i + 2 * 960)]);
            for (int wait = 0; wait < 300 && vm.Rows.Count < 2; wait++) { await Task.Delay(50); vm.SyncRows(); }
            Assert.Equal(2, vm.Rows.Count);
            var inside = vm.Rows.Single(r => r.MarkHz > center);

            // mouse-ul pe lista: bifa scoate statia de pe 14.071 din skimmer, dar randul ramane pe loc
            vm.HoldRows = true;
            vm.BandPlanOnly = true;
            Assert.Equal(2, vm.Rows.Count);
            Assert.Equal(1, vm.HeldChanges);
            Assert.Contains("tinuta", vm.HoldText);
            vm.HoldRows = false;                                      // mouse-ul pleaca: lista la zi
            Assert.Same(inside, Assert.Single(vm.Rows));              // aceeasi statie, nu decodarea de la capat

            vm.BandPlanOnly = false;                                  // debifat: nu pleaca nimic
            Assert.Same(inside, Assert.Single(vm.Rows));

            // segmentele: marginea de jos a celui de 20 m trasa, salvata, apoi inapoi la implicit
            int s20 = vm.Segments.ToList().FindIndex(x => x.LowHz == 14_080_000);
            vm.BeginSegmentEdit();
            vm.ResizeSegment(s20, lowEdge: true, 14_070_000);
            Assert.True(vm.SegmentsDirty);
            Assert.Equal(14_080_000, vm.Segments[s20].LowHz);          // inca nesalvat: se cauta cu cele vechi
            vm.SaveSegments();
            Assert.False(vm.EditingSegments);
            Assert.Equal(14_070_000, vm.Segments[s20].LowHz);
            Assert.NotNull(settings.Segments);
            Assert.False(vm.SegmentsAreDefault);
            Assert.Contains("14.0700", vm.SegmentsToolTip);

            vm.BeginSegmentEdit();
            vm.MoveSegment(s20, 14_060_000);
            vm.CancelSegmentEdit();                                   // renunta: ramane cel salvat
            Assert.Equal(14_070_000, vm.Segments[s20].LowHz);

            vm.BeginSegmentEdit();
            vm.DefaultSegments();
            vm.SaveSegments();
            Assert.True(vm.SegmentsAreDefault);
            Assert.Null(settings.Segments);
        }
        finally { vm.Stop(); }
    }

    [Theory]
    [InlineData(900, 1000)]
    [InlineData(1500, 2000)]
    [InlineData(4100, 5000)]
    [InlineData(12000, 20000)]
    public void PasulScarii(double raw, double step) => Assert.Equal(step, SkimmerBandControl.NiceStep(raw));

    // ------------------------------------------------------------------
    // Lista: o sursa IQ falsa cu doua statii RTTY (fara DeepRTTY: doar gasirea lor)
    // ------------------------------------------------------------------

    [Fact]
    public async Task InregistrareaIqSeReiaCuCentrulDinFisier()
    {
        const int rate = 48000;
        string dir = Path.Combine(Path.GetTempPath(), "skimmer-iq-" + Guid.NewGuid().ToString("N"));
        FakeSource? source = null;
        var vm = new SkimmerViewModel(new FakeHost(), new SkimmerSettings { Source = SkimmerSourceKind.Wav, CenterHz = 14_080_000, IqFolder = dir },
            (s, c) => source = new FakeSource(rate, c));
        Assert.False(vm.RecordCommand.CanExecute(null));   // oprit: nimic de inregistrat
        await vm.StartAsync();
        try
        {
            vm.RecordCommand.Execute(null);
            Assert.True(vm.IsRecording, vm.Message);
            var iq = TwoStations(rate, 2, 3000, 12000);
            void Push(int from, int to) { for (int i = from; i < to; i += 2 * 960) source!.Push(iq[i..Math.Min(to, i + 2 * 960)]); }
            Push(0, iq.Length / 2);
            vm.CenterKhzText = "14085";   // LO-ul mutat: fisier nou, cu centrul nou
            Push(iq.Length / 2, iq.Length);
            vm.StopRecording();
            Assert.False(vm.IsRecording);
            Assert.Contains("salvata", vm.Message);
        }
        finally { vm.Stop(); }

        var files = Directory.GetFiles(dir, "IQ_*.wav").OrderBy(f => f).ToArray();
        Assert.Equal(2, files.Length);
        long total = 0;
        foreach (var (file, hz) in files.Zip(new long[] { 14_080_000, 14_085_000 }))
        {
            Assert.Contains($"_{hz}Hz_48k", Path.GetFileName(file));
            using var r = WavIqReader.Open(file);
            Assert.Equal(rate, r.SampleRate);
            Assert.Equal(hz, r.CenterHz);
            total += r.Pairs;
        }
        Assert.Equal(2 * rate, total);

        // reluarea: centrul se ia din fisier
        var replay = new SkimmerViewModel(new FakeHost(), new SkimmerSettings { CenterHz = 7_040_000 });
        Assert.Equal(14_085_000, replay.ChooseWav(files[1]));
        Assert.Equal(SkimmerSourceKind.Wav, replay.Settings.Source);
        Assert.Equal(14_085_000, replay.Settings.CenterHz);
        Directory.Delete(dir, true);
    }

    [Fact]
    public async Task FiltrulCqAscundeStatiileDarNuPeCeaAcordata()
    {
        const int rate = 48000;
        const long center = 14_080_000;
        var host = new FakeHost();
        FakeSource? source = null;
        var settings = new SkimmerSettings { Source = SkimmerSourceKind.Wav, CenterHz = center };
        var vm = new SkimmerViewModel(host, settings, (s, c) => source = new FakeSource(rate, c));
        await vm.StartAsync();
        try
        {
            var iq = TwoStations(rate, 8, 3000, 12000);
            for (int i = 0; i < iq.Length; i += 2 * 960) source!.Push(iq[i..Math.Min(iq.Length, i + 2 * 960)]);
            for (int wait = 0; wait < 300 && vm.Rows.Count < 2; wait++) { await Task.Delay(50); vm.SyncRows(); }
            Assert.Equal(2, vm.Rows.Count);
            Assert.Equal(0, vm.FilteredCount);

            vm.OnlyCq = true;   // fara DeepRTTY in test: niciun text, deci niciun CQ
            Assert.True(settings.OnlyCq);
            Assert.All(vm.Rows, r => Assert.True(r.Filtered));

            var tuned = vm.Rows[0];
            host.DecoderMarkRfHz = tuned.MarkHz;   // decodorul pe ea: ramane, chiar fara CQ
            vm.SyncRows();
            Assert.False(tuned.Filtered);
            Assert.Equal(1, vm.FilteredCount);

            vm.OnlyCq = false;
            Assert.Equal(0, vm.FilteredCount);
        }
        finally { vm.Stop(); }
    }

    [Fact]
    public async Task JurnalulScrieStatiileQsySiListaDeLaFinal()
    {
        const int rate = 48000;
        string dir = Path.Combine(Path.GetTempPath(), "skimmer-jurnal-" + Guid.NewGuid().ToString("N"));
        FakeSource? source = null;
        var vm = new SkimmerViewModel(new FakeHost(), new SkimmerSettings { Source = SkimmerSourceKind.Wav, CenterHz = 14_080_000, JournalFolder = dir },
            (s, c) => source = new FakeSource(rate, c));
        await vm.StartAsync();
        string? path;
        try
        {
            path = vm.JournalPath;
            Assert.NotNull(path);
            var iq = TwoStations(rate, 8, 3000, 12000);
            for (int i = 0; i < iq.Length; i += 2 * 960) source!.Push(iq[i..Math.Min(iq.Length, i + 2 * 960)]);
            for (int wait = 0; wait < 300 && vm.Rows.Count < 2; wait++) { await Task.Delay(50); vm.SyncRows(); }
            Assert.Equal(2, vm.Rows.Count);
            vm.Qsy(vm.Rows[0]);
        }
        finally { vm.Stop(); }
        Assert.Null(vm.JournalPath);
        Assert.Contains(path!, vm.Message);

        var lines = File.ReadAllLines(path!);
        Assert.StartsWith("# Jurnal RttyDecoder Skimmer", lines[0]);
        string[] Of(string kind) => lines.Where(l => !l.StartsWith('#') && l.Length > 20 && l[19..].StartsWith(kind + " ")).ToArray();
        Assert.Single(Of("START"));
        Assert.True(Of("GASITA").Length >= 2);
        Assert.True(Of("CONFIRMATA").Length >= 2);
        Assert.Single(Of("QSY"));
        Assert.Equal(2, Of("FINAL").Length);
        Assert.Single(Of("STOP"));
        Assert.StartsWith("STOP", lines.Last(l => !l.StartsWith('#'))[19..]);
        Directory.Delete(dir, true);
    }

    [Fact]
    public async Task LaSfarsitulWavSeOpresteSiInchideJurnalul()
    {
        const int rate = 48000;
        string dir = Path.Combine(Path.GetTempPath(), "skimmer-jurnal-" + Guid.NewGuid().ToString("N"));
        FakeSource? source = null;
        var vm = new SkimmerViewModel(new FakeHost(), new SkimmerSettings { Source = SkimmerSourceKind.Wav, CenterHz = 14_080_000, JournalFolder = dir },
            (s, c) => source = new FakeSource(rate, c));
        await vm.StartAsync();
        string? path = vm.JournalPath;
        try
        {
            Assert.NotNull(path);
            var iq = TwoStations(rate, 8, 3000, 12000);
            for (int i = 0; i < iq.Length; i += 2 * 960) source!.Push(iq[i..Math.Min(iq.Length, i + 2 * 960)]);
            for (int wait = 0; wait < 300 && vm.Rows.Count < 2; wait++) { await Task.Delay(50); vm.SyncRows(); }
            vm.WavFinished();
        }
        finally { vm.Stop(); }
        Assert.False(vm.IsRunning);
        Assert.Null(vm.JournalPath);
        Assert.Contains("WAV IQ terminat", vm.Message);
        Assert.Contains(path!, vm.Message);
        var lines = File.ReadAllLines(path!);
        string[] Of(string kind) => lines.Where(l => !l.StartsWith('#') && l.Length > 20 && l[19..].StartsWith(kind + " ")).ToArray();
        Assert.Equal(vm.Rows.Count, Of("FINAL").Length);
        Assert.Contains("sfarsitul fisierului WAV", Assert.Single(Of("STOP")));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void LiniaRosieDoarLaSplit()
    {
        var host = new FakeHost();
        var vm = new SkimmerViewModel(host, new SkimmerSettings());
        Assert.Null(vm.VfoAHz);
        Assert.Null(vm.VfoBHz);
        host.RigState = new RigState(true, 14_083_000, RigMode.RttyL, false, "test", VfoBHz: 14_085_000);
        Assert.Equal(14_083_000, vm.VfoAHz);
        Assert.Null(vm.VfoBHz);   // VFO-B cunoscut, dar fara split: nu se emite acolo
        host.RigState = host.RigState with { Split = true };
        Assert.Equal(14_085_000, vm.VfoBHz);
        Assert.Equal(14_085_000, host.RigState.TxFrequencyHz);
        host.RigState = host.RigState with { Connected = false };
        Assert.Null(vm.VfoBHz);
    }

    /// <summary>
    /// Pile Up: DX-ul e statia aleasa; 599-urile unui apelant de deasupra lui intra in urmaritor, iar dupa trei
    /// fereastra se strange. Oprit, skimmer-ul cauta iar peste tot.
    /// </summary>
    [Fact]
    public async Task PileUpUrmaresteRapoarteleDeasupraDxului()
    {
        const int rate = 48000;
        const long center = 14_080_000;
        var host = new FakeHost();
        FakeSource? source = null;
        var vm = new SkimmerViewModel(host, new SkimmerSettings { Source = SkimmerSourceKind.Wav, CenterHz = center },
            (s, c) => source = new FakeSource(rate, c));
        Assert.False(vm.StartPileup(null));                 // skimmer-ul oprit
        await vm.StartAsync();
        try
        {
            Assert.False(vm.StartPileup(null));             // nicio statie aleasa / acordata
            Assert.Contains("alege DX-ul", vm.Message);
            var iq = TwoStations(rate, 8, 3000, 6000);      // DX pe 14.083, un apelant cu 3 kHz mai sus
            for (int i = 0; i < iq.Length; i += 2 * 960) source!.Push(iq[i..Math.Min(iq.Length, i + 2 * 960)]);
            for (int wait = 0; wait < 300 && vm.Rows.Count < 2; wait++) { await Task.Delay(50); vm.SyncRows(); }
            Assert.Equal(2, vm.Rows.Count);
            var dx = vm.Rows[0];
            var caller = vm.Rows[1];

            var now = new DateTime(2026, 2, 14, 12, 0, 0, DateTimeKind.Utc);
            vm.Clock = () => now;
            Assert.True(vm.StartPileup(dx));
            Assert.True(vm.PileupOn);
            Assert.StartsWith("■ PILE UP", vm.PileupButtonText);
            var st = vm.Pileup!;
            Assert.Equal(dx.MarkHz, st.DxMarkHz);
            Assert.Equal((dx.MarkHz - 200, dx.MarkHz + 5000), (st.LowHz, st.HighHz));
            Assert.Contains("caut 599", vm.Message);

            for (int k = 0; k < 3; k++)
            {
                now = now.AddSeconds(25);
                caller.LastReportUtc = now;
                dx.LastReportUtc = now.AddSeconds(-3);      // DX-ul da si el 599: nu e apelant
                Assert.True(vm.UpdatePileup());
            }
            st = vm.Pileup!;
            Assert.Equal(3, st.Reports.Count);
            Assert.All(st.Reports, r => Assert.Equal(caller.MarkHz, r.MarkHz));
            Assert.True(st.Narrow);
            Assert.Equal(RttyDecoder.Core.Skimmer.PileupPattern.Fixed, st.Pattern);
            Assert.Contains("asculta ~", vm.Message);
            Assert.Contains("fereastra", vm.Message);
            Assert.False(vm.UpdatePileup());                // nimic nou
            // sagetile 5NN: DX-ul nu primeste sageata, doar apelantul
            dx.LastReportUtc = now;
            caller.LastReportUtc = now.AddSeconds(-2);
            vm.UpdateReportMarks(now);
            Assert.Equal(0, dx.ReportMark);
            Assert.Equal(1, caller.ReportMark);

            // cine a dat 599: din textul nou al statiei, nu indicativul ramas pe rand de la apelantul de dinainte
            Assert.Equal("M0NIE", vm.ReportCall("021 F5JVP\r\nM0NIE M0NIE\r\nTU 599 033 033", "3Y0K"));
            Assert.Equal("", vm.ReportCall("3Y0K 599 012\r\nTU 599 033 033", "3Y0K"));

            // VFO-B: tipar fix, deci putin alaturi de frecventa ascultata
            long tx = caller.MarkHz + (long)RttyDecoder.Core.Skimmer.PileupTracker.BesideHz;
            Assert.Equal(tx, vm.PileupSuggestHz);
            Assert.StartsWith("VFO-B \u2192 ", vm.VfoBText);
            Assert.True(vm.SetVfoBToSuggest());
            Assert.Equal(tx, host.VfoBMark);
            Assert.Contains("VFO-B pe", vm.Message);

            vm.StopPileup();
            Assert.False(vm.PileupOn);
            Assert.Null(vm.Pileup);
            Assert.Equal("PILE UP", vm.PileupButtonText);
            Assert.False(vm.SetVfoBToSuggest());            // fara Pile Up
            Assert.Equal("VFO-B", vm.VfoBText);
        }
        finally { vm.Stop(); }
    }

    internal sealed class FakeHost : ISkimmerHost
    {
        public RigState RigState { get; set; } = RigState.Disconnected("test");
        public double? DecoderMarkRfHz { get; set; }
        public CallsignMatch? Recognize(string word) => Recognizer.Recognize(word);
        public ContestCallState ContestStateOf(string call) => ContestCallState.None;
        public long? QsyMark;
        public bool QsyTo(long markRfHz, string? call) { QsyMark = markRfHz; return true; }
        public long? VfoBMark { get; private set; }
        public long? SetVfoB(long markRfHz) { VfoBMark = markRfHz; return markRfHz - 2125; }
        public Task<DeepRttyModel?> GetDeepModelAsync() => Task.FromResult<DeepRttyModel?>(null);
        public void OpenQrz(Callsign call) { }
        public string MyCall => "YO9VA";
    }

    private sealed class FakeSource(int rate, long center) : IIqSource
    {
        public string Name => "test";
        public int SampleRate => rate;
        public long CenterHz => center;
        public event Action<float[], int, int>? Iq;
        public event Action<string>? Log { add { } remove { } }
        public bool Started, Stopped;
        public void Start() => Started = true;
        public void Stop() => Stopped = true;
        public void Dispose() => Stop();
        public void Push(float[] iq) => Iq?.Invoke(iq, iq.Length / 2, rate);
    }

    /// <summary>Doua statii RTTY 45,45 Bd / 170 Hz la Mark-urile date fata de centru (biti aleatori).</summary>
    private static float[] TwoStations(int rate, double seconds, double mark1, double mark2)
    {
        int n = (int)(rate * seconds);
        var iq = new float[2 * n];
        var rnd = new Random(7);
        double samplesPerBit = rate / 45.45;
        double p1 = 0, p2 = 0;
        bool b1 = true, b2 = true;
        var noise = new Random(3);
        for (int i = 0; i < n; i++)
        {
            if (i % (int)samplesPerBit == 0) { b1 = rnd.Next(2) == 0; b2 = rnd.Next(2) == 0; }
            p1 += 2 * Math.PI * (b1 ? mark1 : mark1 - 170) / rate;
            p2 += 2 * Math.PI * (b2 ? mark2 : mark2 - 170) / rate;
            iq[2 * i] = (float)(0.05 * Math.Cos(p1) + 0.02 * Math.Cos(p2) + 0.002 * (noise.NextDouble() - 0.5));
            iq[2 * i + 1] = (float)(0.05 * Math.Sin(p1) + 0.02 * Math.Sin(p2) + 0.002 * (noise.NextDouble() - 0.5));
        }
        return iq;
    }

    [Fact]
    public async Task ListaGasesteStatiileSiFaceQsy()
    {
        const int rate = 48000;
        const long center = 14_080_000;
        var host = new FakeHost();
        FakeSource? source = null;
        var vm = new SkimmerViewModel(host, new SkimmerSettings { Source = SkimmerSourceKind.Wav, CenterHz = center },
            (s, c) => source = new FakeSource(rate, c));
        await vm.StartAsync();
        try
        {
            Assert.True(vm.IsRunning, vm.Message);
            Assert.NotNull(source);
            Assert.True(source!.Started);
            // +3 kHz (14.083) si +12 kHz (14.092): in segmentul RTTY; -9 kHz (14.071, langa FT8) ar fi in afara lui
            var iq = TwoStations(rate, 8, 3000, 12000);
            for (int i = 0; i < iq.Length; i += 2 * 960) source.Push(iq[i..Math.Min(iq.Length, i + 2 * 960)]);
            for (int wait = 0; wait < 300 && vm.Rows.Count < 2; wait++)
            {
                await Task.Delay(50);
                vm.SyncRows();
            }
            Assert.Equal(2, vm.Rows.Count);
            // in ordinea frecventei, Mark-ul la +-15 Hz
            Assert.InRange(vm.Rows[0].MarkHz, center + 3000 - 15, center + 3000 + 15);
            Assert.InRange(vm.Rows[1].MarkHz, center + 12000 - 15, center + 12000 + 15);
            Assert.Same(vm.Rows[0], vm.Nearest(center + 3000 - 85 + 40, 150));
            string? copied = null;
            vm.CopyToClipboard = t => { copied = t; return true; };
            vm.Qsy(vm.Rows[0]);
            Assert.Equal(vm.Rows[0].MarkHz, host.QsyMark);
            Assert.Null(copied);   // fara indicativ, clipboard-ul ramane cum era

            // sagetile 5NN: rosu pe cel mai nou raport, portocaliu pe cel dinainte, dispar dupa 25 s
            var now = DateTime.UtcNow;
            vm.Rows[0].LastReportUtc = now.AddSeconds(-5);
            vm.Rows[1].LastReportUtc = now.AddSeconds(-1);
            Assert.True(vm.UpdateReportMarks(now));
            Assert.Equal(1, vm.Rows[1].ReportMark);
            Assert.Equal(2, vm.Rows[0].ReportMark);
            Assert.Equal(new[] { vm.Rows[1], vm.Rows[0] }, vm.ReportRows);
            Assert.True(vm.UpdateReportMarks(now.AddSeconds(22)));   // al doilea a expirat (27 s)
            Assert.Equal(1, vm.Rows[1].ReportMark);
            Assert.Equal(0, vm.Rows[0].ReportMark);
            Assert.True(vm.UpdateReportMarks(now.AddSeconds(30)));
            Assert.All(vm.Rows, r => Assert.Equal(0, r.ReportMark));
        }
        finally
        {
            vm.Stop();
        }
        Assert.False(vm.IsRunning);
        Assert.True(source!.Stopped);
    }

    [Fact]
    public void WaterfallulSeAscundeSiVfoASeVedeDoarCuStatia()
    {
        var host = new FakeHost();
        var settings = new SkimmerSettings();
        var vm = new SkimmerViewModel(host, settings, (_, _) => throw new InvalidOperationException());
        Assert.True(vm.ShowWaterfall);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.ShowWaterfall = false;
        Assert.False(settings.ShowWaterfall);
        Assert.Contains(nameof(SkimmerViewModel.ShowWaterfall), changed);

        Assert.Null(vm.VfoAHz);
        host.RigState = new RigState(true, 14_085_000, RigMode.Unknown, false, "test");
        Assert.Equal(14_085_000, vm.VfoAHz);
    }

    [Fact]
    public async Task SursaCareNuPornesteNuLasaSkimmerulPornit()
    {
        var vm = new SkimmerViewModel(new FakeHost(), new SkimmerSettings(), (_, _) => throw new InvalidOperationException("sdrplay_api lipsa"));
        await vm.StartAsync();
        Assert.False(vm.IsRunning);
        Assert.Contains("sdrplay_api lipsa", vm.Message);
    }
}
