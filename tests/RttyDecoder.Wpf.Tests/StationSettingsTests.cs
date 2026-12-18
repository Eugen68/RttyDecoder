using RttyDecoder.Core;
using RttyDecoder.Core.Logging;
using RttyDecoder.Wpf.Settings;

namespace RttyDecoder.Wpf.Tests;

/// <summary>Setari > Statia mea si loggere.</summary>
public class StationSettingsTests
{
    private static StationSettingsModel Model() =>
        new("yo9va", new MyStation { Grid = "KN35" }, new LoggerSettings(), false, 7300, false);

    [Fact]
    public void ModelulVerificaSiDaRezultatul()
    {
        var m = Model();
        Assert.Null(m.Validate());
        Assert.Equal("YO9VA-#", m.SpotterCall);

        m.Grid = "KN3"; Assert.Contains("Locatorul", m.Validate());
        m.Grid = "kn35dq"; m.CqZone = "41"; Assert.Contains("Zona CQ", m.Validate());
        m.CqZone = "20"; m.ItuZone = "0"; Assert.Contains("Zona ITU", m.Validate());
        m.ItuZone = "28"; m.County = "B-C"; Assert.Contains("Judetul", m.Validate());
        m.County = "bc"; m.MyCall = "Y!"; Assert.Contains("Indicativul", m.Validate());
        m.MyCall = "yo9va/p"; m.SpotPortText = "70000"; Assert.Contains("Spoturi", m.Validate());
        m.SpotPortText = "7301";
        m.Log4OmQsoPort = "x"; Assert.Contains("Log4OM", m.Validate());
        m.Log4OmQsoPort = "2240"; m.Log4OmFormatIndex = 1; m.Log4OmHost = " 192.168.1.10 ";
        Assert.Null(m.Validate());

        Assert.Equal("YO9VA/P", m.ResultMyCall);
        var s = m.Station;
        Assert.Equal(("KN35dq", 20, 28, "BC"), (s.Grid, s.CqZone, s.ItuZone, s.County));
        var l = m.Logger;
        Assert.Equal((true, true, "192.168.1.10", 2240, Log4OmQsoFormat.Adif), (l.Log4OmOn, l.N1mmOn, l.Log4OmHost, l.Log4OmQsoPort, l.Log4OmFormat));
        Assert.Equal(7301, m.SpotPort);
        // Log4OM oprit: portul lui gresit nu mai conteaza
        m.Log4OmOn = false; m.Log4OmQsoPort = "x";
        Assert.Null(m.Validate());
        m.N1mmOn = false;
        Assert.Equal((false, false), (m.Logger.Log4OmOn, m.Logger.N1mmOn));
    }

    [Fact]
    public void EmulatorulCatVreaUnPortCareNuEAlStatiei()
    {
        var m = new StationSettingsModel("yo9va", new MyStation(), new LoggerSettings(), false, 7300, false) { RigPorts = new[] { "COM5", "COM6" } };
        m.CatEmulatorOn = true;
        Assert.Contains("Emulatorul CAT", m.Validate());       // port gol
        m.CatEmulatorPort = "com5";
        Assert.Contains("portul statiei", m.Validate());
        m.CatEmulatorPort = " com21 ";
        Assert.Null(m.Validate());
        Assert.Equal((true, "COM21"), (m.Logger.CatEmulatorOn, m.Logger.CatEmulatorPort));
        // cu N1MM oprit emulatorul nu mai conteaza
        m.CatEmulatorPort = "x"; m.N1mmOn = false;
        Assert.Null(m.Validate());
    }

    [Fact]
    public async Task MacroUrileDecodoruluiFolosescStatiaMea()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var receiver = new RttyReceiver((input, dims) => null);
                using var vm = new RttyDecoderViewModel(receiver);
                vm.MyCall = "YO9VA";
                vm.LastCallsign = "DL1ABC";
                Assert.Null(vm.Expand("{CALL} OP {NAME} QTH {QTH}"));           // necompletate
                Assert.Contains("Statia mea", vm.Message);
                vm.Station = new MyStation { Name = "Eugen", Qth = "Bacau", Grid = "KN35", CqZone = 20, ItuZone = 28, County = "BC" };
                Assert.Equal("DL1ABC OP EUGEN QTH BACAU KN35 20 28 BC DE YO9VA",
                    vm.Expand("{CALL} OP {NAME} QTH {QTH} {GRID} {CQZ} {ITUZ} {JUD} DE {MYCALL}"));
                done.SetResult();
            }
            catch (Exception e) { done.TrySetException(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void FereastraSePoateDeschide()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var m = Model();
                var w = new StationSettingsWindow(m);
                Assert.Same(m, w.DataContext);
                // sectiunile loggerelor pornesc stranse; o eroare intr-una o deschide
                Assert.False(w.Log4OmSection.IsExpanded);
                Assert.False(w.N1mmSection.IsExpanded);
                m.Log4OmQsoPort = "x";
                typeof(StationSettingsWindow).GetMethod("OnSave", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(w, new object?[] { null, new System.Windows.RoutedEventArgs() });
                Assert.True(w.Log4OmSection.IsExpanded);
                Assert.False(w.N1mmSection.IsExpanded);
            }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }
}
