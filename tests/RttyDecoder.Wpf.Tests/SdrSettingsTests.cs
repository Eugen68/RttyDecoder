using HamRig;
using RttyDecoder.Wpf.Skimmer;

namespace RttyDecoder.Wpf.Tests;

/// <summary>Setari > SDR: LNA si atenuarea IF tinute minte pe banda.</summary>
// SkimmerIqTap e static: testele care publica sau asculta IQ nu ruleaza in paralel
[Collection("SkimmerIqTap")]
public class SdrSettingsTests
{
    [Fact]
    public void PrimaBandaIaValorileDeAcum()
    {
        var s = new SkimmerSettings { Lna = 2, GainReductionDb = 40 };
        Assert.False(s.SwitchGainBand("40m"));
        Assert.Equal("40m", s.GainBand);
        Assert.Equal(new[] { 2, 40 }, s.BandGain["40m"]);
    }

    [Fact]
    public void FiecareBandaIsiTineMinteCastigul()
    {
        var s = new SkimmerSettings { Lna = 2, GainReductionDb = 40 };
        s.SwitchGainBand("40m");
        s.Lna = 4; s.RememberGainBand();              // 40 m tare: LNA 4
        Assert.False(s.SwitchGainBand("20m"));        // 20 m noua: porneste de la cele de acum
        s.Lna = 1; s.GainReductionDb = 35; s.RememberGainBand();
        Assert.True(s.SwitchGainBand("40m"));
        Assert.Equal((4, 40), (s.Lna, s.GainReductionDb));
        Assert.True(s.SwitchGainBand("20m"));
        Assert.Equal((1, 35), (s.Lna, s.GainReductionDb));
        // copia setarilor nu imparte tabelul cu originalul
        var c = s.Clone();
        c.BandGain["20m"][0] = 9;
        Assert.Equal(1, s.BandGain["20m"][0]);
    }

    [Fact]
    public void InAfaraBenzilorSauAceeasiBandaNimic()
    {
        var s = new SkimmerSettings();
        Assert.False(s.SwitchGainBand(""));
        Assert.False(s.SwitchGainBand(null));
        Assert.Equal("", s.GainBand);
        s.SwitchGainBand("80m");
        Assert.False(s.SwitchGainBand("80m"));
        Assert.Single(s.BandGain);
    }

    [Fact]
    public void LnaSchimbatInFereastraSeTineMintePeBandaVfoului()
    {
        var host = new SkimmerWindowTests.FakeHost { RigState = new RigState(true, 7_045_000, RigMode.Unknown, false, "test") };
        var vm = new SkimmerViewModel(host, new SkimmerSettings { Lna = 2, GainReductionDb = 40 }, (_, _) => throw new InvalidOperationException());
        vm.FollowGainBand();
        Assert.Equal("LNA (40m)", vm.LnaLabel);
        vm.Lna = 4;
        host.RigState = host.RigState with { FrequencyHz = 14_085_000 };
        vm.FollowGainBand();
        Assert.Equal("LNA (20m)", vm.LnaLabel);
        vm.Lna = 1;
        host.RigState = host.RigState with { FrequencyHz = 7_050_000 };
        vm.FollowGainBand();
        Assert.Equal(4, vm.Lna);
        Assert.Equal(new[] { 1, 40 }, vm.Settings.BandGain["20m"]);
    }

    [Fact]
    public void FereastraSePoateDeschide()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var vm = new SkimmerViewModel(new SkimmerWindowTests.FakeHost(), new SkimmerSettings(), (_, _) => throw new InvalidOperationException());
                var w = new SdrSettingsWindow(vm);
                Assert.Same(vm, w.DataContext);
                Assert.Equal("YO9VA-#", vm.SpotterCall);
                var model = new RttyDecoder.Wpf.Settings.StationSettingsModel("YO9VA", new(), new(), true, 7300, false);
                var n = new RttyDecoder.Wpf.Settings.StationSettingsWindow(model);
                Assert.Same(model, n.DataContext);
            }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }
}
