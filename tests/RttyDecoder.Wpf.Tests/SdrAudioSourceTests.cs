using System.Windows.Threading;
using HamRig;
using RttyDecoder.Core;
using RttyDecoder.Wpf;
using RttyDecoder.Wpf.Skimmer;
using Xunit;

namespace RttyDecoder.Wpf.Tests;

// SkimmerIqTap e static: testele care publica sau asculta IQ nu ruleaza in paralel
[Collection("SkimmerIqTap")]
public class SdrAudioSourceTests
{
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            ready.SetResult(dispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    });
    private static Task Sta(Action action) => Ui.Value.InvokeAsync(action).Task.WaitAsync(TimeSpan.FromSeconds(40));

    [Fact]
    public Task FaraStatieReceptorulSdrUrmeazaQsyDinSkimmer() => Sta(() =>
    {
        using var rx = new RttyReceiver(() => null!);
        using var vm = new RttyDecoderViewModel(rx);
        // fara receptorul SDR in decodor: QSY-ul din skimmer nu are pe ce sa se faca
        Assert.False(vm.QsyToMarkRf(14_085_131, "UI5A"));
        Assert.Null(vm.SdrTuning());
        Assert.Equal("", vm.LastCallsign);   // QSY nereusit: indicativul nu se schimba

        vm.SelectedDevice = SdrAudioSource.Device;
        vm.StartLive();
        try
        {
            Assert.Null(vm.SdrTuning());   // inca nicio statie aleasa: liniste
            Assert.True(vm.QsyToMarkRf(14_085_131, "UI5A"));
            Assert.Equal("UI5A", vm.LastCallsign);   // ca un click pe indicativ: {CALL} si Log4OM
            // LSB (ca RTTY-L): Mark-ul statiei pe 2125 Hz in audio, Space-ul (170 Hz mai jos pe RF) pe 2295 Hz
            var t = vm.SdrTuning()!.Value;
            Assert.Equal(-1, t.Sign);
            Assert.Equal(2125, t.RfAtZeroAudio - 14_085_131, 6);
            Assert.Equal(2295, t.RfAtZeroAudio - (14_085_131 - 170), 6);
            Assert.Contains("receptorul SDR", vm.Message);
        }
        finally { vm.StopSource(); }
    });

    [Fact]
    public Task MonitorulSeAudePePlacaAleasa() => Sta(() =>
    {
        using var rx = new RttyReceiver(() => null!);
        using var vm = new RttyDecoderViewModel(rx);
        var asked = new List<string>();
        vm.MonitorPlayerFactory = id => { asked.Add(id); return null; };
        vm.MonitorDeviceId = "{0.0.0.00000000}.{cablu-c}";
        vm.MonitorDeviceId = "{0.0.0.00000000}.{cablu-c}";   // aceeasi: nimic nou
        vm.MonitorDeviceId = "";
        Assert.Equal(new[] { "{0.0.0.00000000}.{cablu-c}", "" }, asked);
    });

    [Fact]
    public void AudioDinIqPeFrecventaStatiei()
    {
        const int rate = 96000;
        const long center = 14_080_000, dial = 14_083_000;
        // RTTY-L ca in decodor: Mark-ul unei statii de pe frecventa afisata se aude pe 2125 Hz
        double a = RttyDecoderViewModel.AudioToRf(dial, RigMode.RttyL, 0)!.Value;
        bool connected = true;
        using var src = new SdrAudioSource(() => connected ? (a, -1) : null);
        var got = new List<float>();
        int gotRate = 0;
        src.SamplesAvailable += (buf, n, r) => { lock (got) got.AddRange(buf.AsSpan(0, n).ToArray()); gotRate = r; };
        src.Start();
        int block = rate / 50;
        var iq = new float[2 * block];
        double f = dial - center;   // Mark-ul statiei, in banda IQ
        for (int b = 0; b < 100; b++)
        {
            for (int k = 0; k < block; k++)
            {
                double ph = 2 * Math.PI * f * (b * block + k) / rate;
                iq[2 * k] = (float)(0.01 * Math.Cos(ph));
                iq[2 * k + 1] = (float)(0.01 * Math.Sin(ph));
            }
            SkimmerIqTap.Publish(iq, block, rate, center, false);
        }
        Assert.Equal(8000, gotRate);
        Assert.Equal(2 * 8000, got.Count);
        double P(double hz)
        {
            int st = got.Count / 2;
            double w = 2 * Math.PI * hz / gotRate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
            for (int i = st; i < got.Count; i++) { double s = got[i] + c * s1 - s2; s2 = s1; s1 = s; }
            return s1 * s1 + s2 * s2 - c * s1 * s2;
        }
        Assert.True(P(2125) > 1000 * P(2295));

        // statia deconectata: liniste; oprita: nu mai primeste nimic
        // statia nu raspunde o clipa la CAT: receptorul ramane pe ultima frecventa, nu tace
        connected = false;
        got.Clear();
        SkimmerIqTap.Publish(iq, block, rate, center, false);
        Assert.Contains(got, v => v != 0f);
        Assert.Equal(0, src.SilentGaps);
        // fara statie mai mult decat se pastreaza frecventa: liniste, numarata
        src.HoldMs = 0;
        Thread.Sleep(20);
        got.Clear();
        SkimmerIqTap.Publish(iq, block, rate, center, false);
        Assert.All(got, v => Assert.Equal(0f, v));
        Assert.Equal(1, src.SilentGaps);
        src.Stop();
        got.Clear();
        SkimmerIqTap.Publish(iq, block, rate, center, false);
        Assert.Empty(got);
    }

    [Fact]
    public void CaderileLantuluiSeNumaraPauzeleNu()
    {
        // ton + zgomot; 3-5 s pauza intre emisii (ramane zgomotul): nu e cadere; 6-6,2 s IQ-ul vine zero si
        // 8-8,2 s frecventa iese din IQ: doua caderi, fiecare cu cauza ei
        const int rate = 6400;
        const long center = 14_085_000;
        const double markRf = 14_084_500;
        bool outside = false;
        using var src = new SdrAudioSource(() => outside ? (center + 9000, -1) : (markRf + 2125, -1));
        var drops = new List<string>();
        src.Dropout += (cause, ms) => drops.Add(cause);
        src.Start();
        const int block = 128;
        var iq = new float[2 * block];
        var rnd = new Random(1);
        long k0 = 0;
        for (int b = 0; b < 500; b++)
        {
            double t = b * 0.02;
            bool tone = !(t >= 3 && t < 5), zero = t >= 6 && t < 6.2;
            outside = t >= 8 && t < 8.2;
            for (int k = 0; k < block; k++, k0++)
            {
                double ph = 2 * Math.PI * (markRf - center) * k0 / rate;
                float i = (float)((rnd.NextDouble() - .5) * 0.004), q = (float)((rnd.NextDouble() - .5) * 0.004);
                if (tone) { i += (float)(0.01 * Math.Cos(ph)); q += (float)(0.01 * Math.Sin(ph)); }
                if (zero) { i = 0; q = 0; }
                iq[2 * k] = i; iq[2 * k + 1] = q;
            }
            SkimmerIqTap.Publish(iq, block, rate, center, false);
        }
        src.Stop();
        Assert.Equal(2, drops.Count);
        Assert.Contains("IQ", drops[0]);
        Assert.Contains("afara", drops[1]);
    }
}
