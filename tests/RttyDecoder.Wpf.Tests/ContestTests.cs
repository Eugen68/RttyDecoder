using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HamContest;
using RttyDecoder.Core;
using RttyDecoder.Wpf;
using RttyDecoder.Wpf.Contest;

namespace RttyDecoder.Wpf.Tests;

public class ContestTests
{
    // WPF native HWND callbacks may outlive an individual test action. Keep the STA dispatcher
    // alive for this test host instead of destroying its CLR thread state after every window.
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
    private static Task Sta(Func<Task> action) => Ui.Value.InvokeAsync(action).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(40));
    private sealed class Host : IContestHost
    {
        public long? FrequencyHz { get; set; } = 14_080_000;
        public bool IsBusy { get; set; }
        public string MyCall => "YO9VA";
        public List<string> Sent { get; } = new();
        public Action? BeforeSend { get; set; }
        public bool Accept { get; set; } = true;
        public int Stops { get; private set; }
        public List<bool> AutoQsy { get; } = new();
        public bool TryTransmit(string text, bool allowAutoQsy)
        {
            BeforeSend?.Invoke(); if (!Accept) return false;
            Sent.Add(text); AutoQsy.Add(allowAutoQsy); return true;
        }
        public void Stop() => Stops++;
        public RttyDecoder.Core.Logging.MyStation? Station { get; set; }
        public List<string> Logged { get; } = new();
        public void QsoLogged(string adif) => Logged.Add(adif);
    }
    private sealed class Workspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "RttyContest-tests-" + Guid.NewGuid().ToString("N"));
        public Host Host { get; } = new();
        public ContestFiles Files { get; }
        public ContestViewModel Model { get; }
        public bool FailWrites { get; set; }
        public Workspace()
        {
            Files = new(Root, (path, text) => { if (FailWrites) throw new IOException("Simulated disk error"); ContestFiles.AtomicWrite(path, text); });
            Model = new(Files, ContestStationResolver.Load(), Host);
            Files.SaveCustom(Demo); Model.RefreshContests(Demo.Id);
        }
        /// <summary>Concurs de proba: serial, primit RST + Nr. + sectiune, duble pe banda, fara multiplicatori.</summary>
        public static ContestDefinition Demo { get; } = ContestCatalog.Custom("DEMO", "Demo", "DEMO-RTTY", true, "", true, true, "Sectiune", false, DupeScope.Band, false);
        public void Use(string id) => Model.SelectedContest = Model.Contests.Single(c => c.Definition.Id == id);
        public void Start() { Model.CreateSession(); Fill(); }
        public void Fill(string call = "YO3ABC") { Model.SelectCallsign(call); Model.Entry.Serial = "12"; Model.Entry.Exchange = "BU"; }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }

    [Fact]
    public Task ClickOnDecodedTextFillsTheReceivedExchange() => Sta(() =>
    {
        using var work = new Workspace();
        work.Model.GrabWord("014");   // fara sesiune: nimic
        Assert.Equal("", work.Model.Entry.Serial);
        work.Model.CreateSession();
        work.Model.SelectCallsign("YO3ABC");
        work.Model.Entry.Report = "";
        work.Model.GrabWord("5NN");
        Assert.Equal("599", work.Model.Entry.Report);
        work.Model.GrabWord("TU");    // cuvant uzual: ignorat
        work.Model.GrabWord("014");   // primul numar: Nr. primit
        Assert.Equal("014", work.Model.Entry.Serial);
        work.Model.GrabWord("BU");    // cuvant: schimbul primit
        Assert.Equal("BU", work.Model.Entry.Exchange);
        work.Model.GrabWord("15");    // Nr. completat: numarul merge in schimb
        Assert.Equal("014", work.Model.Entry.Serial);
        Assert.Equal("15", work.Model.Entry.Exchange);
        Assert.Equal("", string.Join(",", work.Host.Sent));   // preluarea nu transmite nimic
        return Task.CompletedTask;
    });

    [Fact]
    public Task GrabFillsTheFieldsTheContestAsksFor() => Sta(() =>
    {
        // NAQP: nume + stat; cuvintele merg pe rand in Nume, apoi in Loc, nu mereu in Schimb
        using var work = new Workspace();
        work.Use("NAQP-RTTY"); work.Model.CreateSession();
        work.Model.SentExchange = "EUGEN";
        work.Model.SelectCallsign("K1ABC");
        // formularul arata doar ce cere concursul de la o statie NA
        Assert.True(work.Model.ShowName && work.Model.ShowExchange);
        Assert.Equal("Loc", work.Model.ExchangeLabel);
        Assert.False(work.Model.ShowReport || work.Model.ShowSerial || work.Model.ShowSection || work.Model.ShowGrid || work.Model.ShowMisc || work.Model.ShowWpx || work.Model.ShowComment);
        work.Model.GrabWord("BOB");
        Assert.Equal("BOB", work.Model.Entry.Name);
        work.Model.GrabWord("MA");
        Assert.Equal("MA", work.Model.Entry.Exchange);
        Assert.Equal("BOB", work.Model.Entry.Name);
        work.Model.LogContact();
        var qso = Assert.Single(work.Model.Contacts).Qso;
        Assert.Equal("BOB", qso.Received.Name);
        Assert.Equal("MA", qso.Received.Value);
        // o statie din afara NA da doar numele
        work.Model.SelectCallsign("DL1ABC");
        Assert.True(work.Model.ShowName); Assert.False(work.Model.ShowExchange);
        return Task.CompletedTask;
    });

    [Fact]
    public Task RoundupFieldsFollowTheCallsign() => Sta(() =>
    {
        using var work = new Workspace();
        work.Use("ARRL-RTTY"); work.Model.CreateSession();
        Assert.True(work.Model.ShowSerial && work.Model.ShowExchange);     // fara indicativ: tot ce se poate primi
        work.Model.SelectCallsign("W1AW");
        Assert.True(work.Model.ShowExchange); Assert.False(work.Model.ShowSerial);
        Assert.Equal("Stat/prov.", work.Model.ExchangeLabel);
        work.Model.GrabWord("CT");
        Assert.Equal("CT", work.Model.Entry.Exchange);
        work.Model.LogContact();
        work.Model.SelectCallsign("DL1ABC");
        Assert.True(work.Model.ShowSerial); Assert.False(work.Model.ShowExchange);
        work.Model.GrabWord("014");
        Assert.Equal("014", work.Model.Entry.Serial);
        work.Model.LogContact();
        Assert.Equal(2, work.Model.Contacts.Count);
        Assert.Contains("CT", work.Model.Contacts.Last().Result);           // primul QSO: multiplicatorul CT
        return Task.CompletedTask;
    });

    [Fact]
    public Task BartgHfSendsTheUtcTimeAndSartgIsOnlyOn80And40() => Sta(() =>
    {
        using var work = new Workspace();
        work.Use("BARTG-RTTY"); work.Model.CreateSession();
        work.Model.SelectCallsign("DL1ABC");
        work.Model.Send("REPORT");
        Assert.Matches(@"599 001 \d{4}", work.Host.Sent.Single());
        Assert.Equal("Ora", work.Model.MiscLabel);
        work.Model.Entry.Serial = "5"; work.Model.Entry.Misc = "1203"; work.Model.LogContact();
        var qso = work.Model.Contacts.Single().Qso;
        Assert.Matches(@"^\d{4}$", qso.Sent.Misc);
        work.Model.CabrilloHeaders = "CATEGORY-OPERATOR: SINGLE-OP\nCATEGORY-BAND: ALL\nCATEGORY-POWER: LOW\nCATEGORY-ASSISTED: NON-ASSISTED\nCATEGORY-TRANSMITTER: ONE";
        Assert.Contains("599 001  " + qso.Sent.Misc + " DL1ABC", work.Model.ExportCabrillo());

        work.Model.EndSession();
        work.Use("SARTG-NY-RTTY"); work.Model.CreateSession();
        work.Model.SelectCallsign("DL1ABC"); work.Model.Entry.Serial = "1"; work.Model.Entry.Name = "HANS"; work.Model.Entry.Misc = "HNY";
        Assert.False(work.Model.Run(work.Model.LogContact));                 // 20 m: nu e banda concursului
        work.Host.FrequencyHz = 3_580_000; work.Model.SyncFrequency();
        work.Model.LogContact();
        Assert.Single(work.Model.Contacts);
        return Task.CompletedTask;
    });

    [Fact]
    public Task MyOwnContestIsSavedListedAndUsed() => Sta(() =>
    {
        using var work = new Workspace();
        var mine = ContestCatalog.Custom("YO-TEST", "YO Test", "YO-TEST", true, "{JUD}", true, true, "Judet", false, DupeScope.Contest, false);
        work.Host.Station = new() { County = "BC" };
        work.Model.SaveCustomContest(mine);
        Assert.True(work.Model.SelectedContest!.IsCustom);
        Assert.Equal("YO-TEST", work.Model.SelectedContest.Definition.Id);
        Assert.Equal("BC", work.Model.SentExchange);                         // {JUD} din Setari > Statia mea
        Assert.True(File.Exists(Path.Combine(work.Files.MyContestsFolder, "YO-TEST.json")));
        Assert.Throws<ArgumentException>(() => work.Model.SaveCustomContest(ContestCatalog.Find("CQ-WPX-RTTY")!));
        work.Model.CreateSession();
        work.Fill(); work.Model.LogContact();
        work.Host.FrequencyHz = 7_080_000; work.Fill();
        Assert.Contains("DUBLU", work.Model.Preview);                        // o data in tot concursul
        // un fisier propriu stricat nu blocheaza lista
        work.Model.EndSession();
        File.WriteAllText(Path.Combine(work.Files.MyContestsFolder, "rupt.json"), "{ nu e json");
        work.Model.RefreshContests();
        Assert.Contains("rupt.json", work.Model.Status);
        Assert.Equal(ContestCatalog.All.Length + 2, work.Model.Contests.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ClearWipesTheCorrespondentButKeepsTheReport() => Sta(() =>
    {
        using var work = new Workspace(); work.Start();
        var focus = new List<string>();
        work.Model.FocusRequested += focus.Add;
        work.Model.Entry.Report = "579"; work.Model.Entry.Comment = "X"; work.Model.Entry.TimeUtc = "2026-12-18 10:00:00";
        string frequency = work.Model.Entry.FrequencyKhz;
        work.Model.ClearCommand.Execute(null);
        Assert.Equal("", work.Model.Entry.Callsign); Assert.Equal("", work.Model.Entry.Serial); Assert.Equal("", work.Model.Entry.Exchange);
        Assert.Equal("", work.Model.Entry.Comment); Assert.Equal("", work.Model.Entry.TimeUtc); Assert.Equal("", work.Model.Entry.Wpx);
        Assert.Equal("579", work.Model.Entry.Report);                     // RST-ul ramane
        Assert.Equal(frequency, work.Model.Entry.FrequencyKhz);
        Assert.Equal("call", focus.Last());
        // un QSO fixat se elibereaza, serialul nu se refoloseste
        work.Fill(); work.Model.ReserveSerial();
        work.Model.ClearEntry();
        Assert.False(work.Model.IsReserved); Assert.Equal("", work.Model.Entry.Callsign);
        Assert.Contains("002", work.Model.SerialText);
        Assert.Empty(work.Model.Contacts); Assert.Empty(work.Host.Sent);
        return Task.CompletedTask;
    });

    [Fact]
    public Task SkimmerQsyReplacesTheCorrespondentAndMarksWorkedStations() => Sta(() =>
    {
        using var work = new Workspace(); work.Start();
        work.Model.LogContact();                                             // YO3ABC lucrat pe 20 m
        work.Model.QsyCallsign("DL1ABC");
        Assert.Equal("DL1ABC", work.Model.Entry.Callsign); Assert.False(work.Model.EntryIsDupe);
        work.Model.Entry.Serial = "5"; work.Model.Entry.Exchange = "BU"; work.Model.Entry.Report = "579";
        work.Model.QsyCallsign("yo3abc");                                    // alta statie: cea veche se sterge
        Assert.Equal("YO3ABC", work.Model.Entry.Callsign);
        Assert.Equal("", work.Model.Entry.Serial); Assert.Equal("", work.Model.Entry.Exchange);
        Assert.Equal("579", work.Model.Entry.Report);                       // RST-ul ramane
        Assert.True(work.Model.EntryIsDupe);                                 // lucrat deja: taiat
        Assert.Contains("dublu", work.Model.Status);
        work.Host.FrequencyHz = 7_080_000; work.Model.SyncFrequency();
        Assert.False(work.Model.EntryIsDupe);                                // pe 40 m nu e dublu
        work.Model.Entry.Serial = "9";
        work.Model.QsyCallsign("YO3ABC");                                    // aceeasi statie: nu se sterge nimic
        Assert.Equal("9", work.Model.Entry.Serial);
        work.Model.QsyCallsign("");                                          // statie fara indicativ decodat: formular gol
        Assert.Equal("", work.Model.Entry.Callsign);
        return Task.CompletedTask;
    });

    [Fact]
    public Task QsoTimeIsTheLoggingTimeNotTheReservation() => Sta(() =>
    {
        using var work = new Workspace();
        work.Start();
        work.Model.ReserveSerial();
        var reserved = DateTimeOffset.UtcNow;
        Thread.Sleep(1200);
        work.Model.LogContact();
        var qso = Assert.Single(work.Model.Contacts).Qso;
        Assert.True(qso.Time > reserved.AddSeconds(1), $"{qso.Time:O} vs {reserved:O}");
        return Task.CompletedTask;
    });

    [Fact]
    public Task OnlyGrabbableWordsAreHighlighted() => Sta(() =>
    {
        using var work = new Workspace();
        Assert.False(work.Model.CanGrab("014"));           // fara sesiune
        work.Model.CreateSession();
        Assert.True(work.Model.CanGrab("014"));
        Assert.True(work.Model.CanGrab("5NN"));
        Assert.True(work.Model.CanGrab("bu"));
        Assert.False(work.Model.CanGrab("TU"));            // cuvant uzual
        Assert.False(work.Model.CanGrab("DE"));
        Assert.False(work.Model.CanGrab("ABCDEFGHIJKLMN")); // prea lung pentru un schimb
        Assert.False(work.Model.CanGrab("  "));
        return Task.CompletedTask;
    });

    [Fact]
    public Task DecodedCallsignsAreColoredByContestState() => Sta(() =>
    {
        using var work = new Workspace();
        Assert.Equal(ContestCallState.None, work.Model.CallState("YO3ABC"));   // fara sesiune
        int changes = 0;
        work.Model.JournalChanged += () => changes++;
        work.Start();
        Assert.Equal(ContestCallState.Needed, work.Model.CallState("YO3ABC"));
        work.Model.ReserveSerial(); work.Model.LogContact();
        Assert.True(changes > 0);
        Assert.Equal(ContestCallState.Dupe, work.Model.CallState("yo3abc"));
        Assert.Equal(ContestCallState.Needed, work.Model.CallState("YO3ABD"));
        // DupeType=2 (pe banda): pe 40 m acelasi indicativ nu mai e dublu
        int before = changes;
        work.Host.FrequencyHz = 7_030_000; work.Model.SyncFrequency();
        Assert.True(changes > before);
        Assert.Equal(ContestCallState.Needed, work.Model.CallState("YO3ABC"));
        // indicativ care nu se poate rezolva: fara culoare de concurs
        Assert.Equal(ContestCallState.None, work.Model.CallState("NUEXISTA"));
        // WPX: prefixul nou e multiplicator, acelasi prefix nu
        work.Model.EndSession(); work.Use("CQ-WPX-RTTY"); work.Model.CreateSession();
        work.Model.SelectCallsign("YO3ABC"); work.Model.Entry.Serial = "1"; work.Model.LogContact();
        Assert.Equal(ContestCallState.Needed, work.Model.CallState("YO3XYZ"));
        Assert.Equal(ContestCallState.NewMultiplier, work.Model.CallState("YO4XYZ"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task EsmRunSendsCqReportThenLogsWithTu() => Sta(() =>
    {
        using var work = new Workspace();
        var focus = new List<string>();
        work.Model.FocusRequested += focus.Add;
        work.Model.CreateSession();
        work.Model.EnterPressed();                         // fara indicativ: CQ
        Assert.StartsWith("CQ TEST DE YO9VA", work.Host.Sent.Last());
        work.Model.SelectCallsign("YO3ABC");
        work.Model.EnterPressed();                         // raportul, serialul fixat
        Assert.StartsWith("YO3ABC 599 001", work.Host.Sent.Last());
        Assert.True(work.Model.IsReserved);
        Assert.Equal("received", focus.Last());
        work.Model.EnterPressed();                         // nimic primit inca: repeta raportul, acelasi serial
        Assert.Equal(work.Host.Sent[^2], work.Host.Sent[^1]);
        work.Model.Entry.Serial = "12"; work.Model.Entry.Exchange = "BU";
        work.Model.EnterPressed();                         // logheaza, apoi TU
        Assert.Single(work.Model.Contacts);
        Assert.False(work.Model.IsReserved);
        Assert.Equal("YO3ABC TU DE YO9VA K", work.Host.Sent.Last());
        Assert.All(work.Host.AutoQsy, Assert.False);       // Run: fara QSY automat
        Assert.Equal("call", focus.Last());
        return Task.CompletedTask;
    });

    [Fact]
    public Task EsmSearchAndPounceSendsOwnCallExchangeThenLogs() => Sta(() =>
    {
        using var work = new Workspace();
        work.Model.CreateSession();
        work.Model.SearchAndPounce = true;
        Assert.Throws<InvalidOperationException>(work.Model.EnterPressed);   // fara indicativ
        work.Model.SelectCallsign("YO3ABD");
        work.Model.EnterPressed();                         // indicativul propriu
        Assert.Equal("YO9VA YO9VA", work.Host.Sent.Last());
        Assert.False(work.Model.IsReserved);
        work.Model.Entry.Serial = "7"; work.Model.Entry.Exchange = "BU";
        work.Model.EnterPressed();                         // schimbul tau, serialul fixat
        Assert.Equal("599 001", work.Host.Sent.Last());
        Assert.True(work.Model.IsReserved);
        int sent = work.Host.Sent.Count;
        work.Model.EnterPressed();                         // logheaza, fara emisie
        Assert.Single(work.Model.Contacts);
        Assert.Equal(sent, work.Host.Sent.Count);
        Assert.All(work.Host.AutoQsy, Assert.True);        // S&P: QSY automat permis
        return Task.CompletedTask;
    });

    [Fact]
    public Task WithoutEsmEnterOnlyLogs() => Sta(() =>
    {
        using var work = new Workspace(); work.Start();
        work.Model.EnterSendsMessages = false;
        work.Model.EnterPressed();
        Assert.Single(work.Model.Contacts);
        Assert.Empty(work.Host.Sent);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AutoQsyOnlyInSearchAndPounce() => Sta(() =>
    {
        // Run: raportul pleaca fara QSY automat - frecventa de Run nu aluneca spre corespondent
        using var work = new Workspace(); work.Start();
        work.Model.SelectCallsign("YO3ABC");
        work.Model.Send("REPORT");
        Assert.False(work.Host.AutoQsy.Single());
        work.Model.CancelContact();
        // S&P: QSY-ul automat (dupa A-TUNE) e permis - mergi pe frecventa statiei chemate
        work.Model.SearchAndPounce = true;
        work.Model.SelectCallsign("YO3ABD");
        work.Model.Send("REPORT");
        Assert.True(work.Host.AutoQsy.Last());
        return Task.CompletedTask;
    });

    [Fact]
    public Task F1RepeatsOwnCallInSearchAndPounceAfterReserving() => Sta(() =>
    {
        using var work = new Workspace(); work.Start();
        work.Model.SelectCallsign("YO3ABC");
        work.Model.ReserveSerial();
        // Run: F1 = CQ, nu peste un QSO fixat
        Assert.Throws<InvalidOperationException>(() => work.Model.Send("CQ"));
        Assert.False(work.Model.CqCommand.CanExecute(null));
        // S&P: F1 = indicativul propriu, se poate repeta dupa ce ai trimis schimbul
        work.Model.SearchAndPounce = true;
        Assert.True(work.Model.CqCommand.CanExecute(null));
        work.Model.Send("CQ");
        Assert.Single(work.Host.Sent);
        Assert.True(work.Model.IsReserved);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OldMacroFilesGainF5ToF7() => Sta(() =>
    {
        using var work = new Workspace();
        string macroPath = Path.Combine(work.Files.MacrosFolder, "DEMO.macros.json");
        // fisier din versiunea cu F1..F4
        File.WriteAllText(macroPath, """
            {"Version":1,
             "Run":[{"Name":"CQ","Text":"CQ X DE {MYCALL}"},{"Name":"R","Text":"{CALL} {RST} {EXCHANGE}"},{"Name":"AGN","Text":"AGN"},{"Name":"TU","Text":"TU"}],
             "SearchAndPounce":[{"Name":"I","Text":"{MYCALL}"},{"Name":"R","Text":"{RST} {EXCHANGE}"},{"Name":"AGN","Text":"AGN"},{"Name":"TU","Text":"TU"}]}
            """);
        work.Model.RefreshContests();   // macro-urile se citesc la alegerea concursului
        work.Start();
        Assert.Equal("CQ", work.Model.GetMacro(0).Name);
        Assert.Equal("CQ X DE {MYCALL}", work.Model.GetMacro(0).Text);
        Assert.Equal("NR?", work.Model.GetMacro(4).Name);
        Assert.Equal("QRZ", work.Model.GetMacro(6).Name);
        work.Model.SaveMacro(5, new("Repeta", "{CALL} {CALL}"));
        Assert.Contains("\"Version\": 2", File.ReadAllText(macroPath));
        Assert.Equal("CQ X DE {MYCALL}", work.Model.GetMacro(0).Text);   // F1..F4 pastrate
        work.Model.SelectCallsign("YO3ABC");
        work.Model.Send("F6");
        Assert.Equal("YO3ABC YO3ABC", work.Host.Sent.Single());
        return Task.CompletedTask;
    });

    [Fact]
    public Task MacrosAreCreatedPerContestAndReloadedForAReopenedSession() => Sta(() =>
    {
        using var work = new Workspace();
        string macroPath = Path.Combine(work.Files.MacrosFolder, "DEMO.macros.json");
        Assert.True(File.Exists(macroPath));
        work.Start();
        string sessionPath = work.Model.SessionPath;
        work.Model.SearchAndPounce = true;
        work.Model.SaveMacro(1, new("Schimb", "{RST} {EXCHANGE} DE {MYCALL}"));
        Assert.Contains("599 001 DE YO9VA", work.Model.MacroTooltip(1));
        Assert.Contains("Serial estimat", work.Model.MacroTooltip(1));
        Assert.False(work.Model.IsReserved);

        var reopened = new ContestViewModel(work.Files, ContestStationResolver.Load(), work.Host);
        reopened.LoadSession(sessionPath);
        Assert.Equal("Raport", reopened.GetMacro(1).Name);
        reopened.SearchAndPounce = true;
        Assert.Equal("Schimb", reopened.GetMacro(1).Name);
        reopened.SelectCallsign("YO3ABC");
        reopened.Send("REPORT");
        Assert.Equal("599 001 DE YO9VA", work.Host.Sent.Single());
        Assert.DoesNotContain("Serial estimat", reopened.MacroTooltip(1));

        reopened.EndSession();
        reopened.SelectedContest = reopened.Contests.Single(c => c.Definition.Id == "CQ-WPX-RTTY");
        Assert.True(File.Exists(Path.Combine(work.Files.MacrosFolder, "CQ-WPX-RTTY.macros.json")));
        Assert.Equal("Raport", reopened.GetMacro(1).Name);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ReservationIsDurableBeforeTxAndRepeatRestartUseTheSameNumber() => Sta(() =>
    {
        using var work = new Workspace(); work.Start();
        work.Host.BeforeSend = () =>
        {
            var saved = work.Files.Load(work.Model.SessionPath);
            Assert.Equal("YO3ABC", saved.PendingContact!.Callsign);
            Assert.Contains("\"Number\": 1", saved.SessionJson);
        };
        work.Model.Send("REPORT"); work.Model.Send("REPORT");
        Assert.Equal(2, work.Host.Sent.Count); Assert.All(work.Host.Sent, text => Assert.Contains("001 001", text));
        Assert.Empty(work.Model.Contacts);
        // A session stores its own definition; changing the user's contest must not change a running journal.
        work.Files.SaveCustom(Workspace.Demo with { SendsSerial = false, CabrilloSent = "rst" });
        var reopened = new ContestViewModel(work.Files, ContestStationResolver.Load(), work.Host);
        reopened.LoadSession(work.Model.SessionPath);
        Assert.True(reopened.IsReserved); Assert.Equal("YO3ABC", reopened.Entry.Callsign);
        reopened.LogContact();
        Assert.Equal(1, reopened.Contacts.Single().Qso.Sent.Serial);
        Assert.Equal(1, reopened.Contacts.Single().Points);
        Assert.Contains("002", reopened.SerialText);
        return Task.CompletedTask;
    });

    [Fact]
    public Task FailedPersistenceCannotTransmitOrSpendANumberAndFailedCancelKeepsReservation() => Sta(() =>
    {
        using var work = new Workspace(); work.Start();
        work.FailWrites = true;
        Assert.False(work.Model.Run(() => work.Model.Send("REPORT")));
        Assert.Empty(work.Host.Sent); Assert.False(work.Model.IsReserved); Assert.Contains("001", work.Model.SerialText);
        work.FailWrites = false; work.Model.ReserveSerial();
        work.FailWrites = true;
        Assert.False(work.Model.Run(work.Model.CancelContact)); Assert.True(work.Model.IsReserved);
        Assert.NotNull(work.Files.Load(work.Model.SessionPath).PendingContact);
        work.FailWrites = false; work.Model.CancelContact(); work.Fill(); work.Model.LogContact();
        Assert.Equal(2, work.Model.Contacts.Single().Qso.Sent.Serial);
        Assert.Empty(work.Host.Sent);
        return Task.CompletedTask;
    });

    [Fact]
    public Task InvalidReceivedExchangeDoesNotAdvanceSerialOrJournal() => Sta(() =>
    {
        using var work = new Workspace(); work.Start(); work.Model.Entry.Exchange = "";
        Assert.False(work.Model.Run(work.Model.LogContact));
        Assert.Empty(work.Model.Contacts); Assert.Contains("001", work.Model.SerialText);
        work.Model.Entry.Exchange = "BU"; work.Model.LogContact();
        Assert.Equal(1, work.Model.Contacts.Single().Qso.Sent.Serial);
        return Task.CompletedTask;
    });

    [Fact]
    public Task BoundCallCannotBeSwitchedAndBusyHostBlocksChanges() => Sta(() =>
    {
        using var work = new Workspace(); work.Start(); work.Model.ReserveSerial();
        work.Model.SelectCallsign("YO4ABC"); Assert.Equal("YO3ABC", work.Model.Entry.Callsign);
        work.Host.IsBusy = true;
        Assert.Throws<InvalidOperationException>(work.Model.LogContact);
        Assert.Throws<InvalidOperationException>(work.Model.CancelContact);
        work.Host.IsBusy = false; work.Model.LogContact();
        Assert.Equal("YO3ABC", work.Model.Contacts.Single().Call);
        return Task.CompletedTask;
    });

    [Fact]
    public Task EditingAndDeletingRecalculateDupesAndPreserveTransmittedNumbers() => Sta(() =>
    {
        using var work = new Workspace(); work.Start(); work.Model.LogContact();
        work.Fill(); Assert.Contains("DUBLU", work.Model.Preview); work.Model.LogContact();
        Assert.Equal(1, work.Model.Contacts.Count(q => q.IsDupe));
        work.Model.SelectedQso = work.Model.Contacts.Single(q => q.Qso.Sent.Serial == 1); work.Model.EditSelected();
        work.Model.Entry.Callsign = "YO4ABC"; work.Model.LogContact();
        Assert.Equal(1, work.Model.Contacts.Single(q => q.Call == "YO4ABC").Qso.Sent.Serial);
        Assert.Equal(0, work.Model.Contacts.Count(q => q.IsDupe));
        work.Model.SelectedQso = work.Model.Contacts.Single(q => q.Call == "YO4ABC"); work.Model.DeleteSelected();
        Assert.Single(work.Model.Contacts); Assert.Equal(2, work.Model.Contacts.Single().Qso.Sent.Serial);
        var reopened = new ContestViewModel(work.Files, ContestStationResolver.Load(), work.Host); reopened.LoadSession(work.Model.SessionPath);
        Assert.Single(reopened.Contacts); Assert.Contains("003", reopened.SerialText);
        return Task.CompletedTask;
    });

    [Fact]
    public Task OldUdcSessionsAreRefusedWithAClearMessage() => Sta(() =>
    {
        using var work = new Workspace();
        string path = Path.Combine(work.Files.SessionsFolder, "old.contest.json");
        File.WriteAllText(path, "{\"Version\":1,\"DefinitionFileName\":\"DEMO-RTTY.udc\",\"DefinitionText\":\"[Contest]\",\"SectionTexts\":[],\"SessionJson\":\"{}\",\"SentReport\":\"599\",\"FixedExchange\":\"\",\"PendingContact\":null}");
        var error = Assert.Throws<InvalidDataException>(() => work.Model.LoadSession(path));
        Assert.Contains("UDC", error.Message);
        Assert.False(work.Model.HasSession);
        return Task.CompletedTask;
    });

    [Fact]
    public Task CatFrequencyIsRfAndDisconnectRequiresExplicitManualMode() => Sta(() =>
    {
        using var work = new Workspace(); work.Start();
        work.Host.FrequencyHz = null;
        Assert.False(work.Model.Run(work.Model.LogContact)); Assert.Empty(work.Model.Contacts);
        work.Model.Entry.UseCat = false; work.Model.Entry.FrequencyKhz = "7080,125"; work.Model.LogContact();
        Assert.Equal(7_080_125, work.Model.Contacts.Single().Qso.FrequencyHz);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AdifUsesLengthsUtcMhzAndExplicitSerialsWithoutLosingEmbeddedTags() => Sta(() =>
    {
        using var work = new Workspace(); work.Start(); work.Model.Entry.TimeUtc = "2026-11-06 12:13:14";
        work.Model.Entry.Comment = "TEXT <EOR> HERE"; work.Model.LogContact();
        var fields = ParseAdi(work.Model.ExportAdif());
        Assert.Equal("20261106", fields["QSO_DATE"]); Assert.Equal("121314", fields["TIME_ON"]);
        Assert.Equal("14.08", fields["FREQ"]); Assert.Equal("1", fields["STX"]); Assert.Equal("12", fields["SRX"]);
        Assert.Equal("TEXT <EOR> HERE", fields["COMMENT"]); Assert.Equal("YO9VA", fields["STATION_CALLSIGN"]);
        Assert.Single(Directory.GetFiles(work.Files.SessionsFolder, "*.json"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task QsoUlNouPleacaLaProgramulDeLogCuStatiaMea() => Sta(() =>
    {
        using var work = new Workspace();
        work.Host.Station = new() { Grid = "KN35", Qth = "Bacău", Name = "Eugen", CqZone = 20, ItuZone = 28, County = "BC" };
        work.Start(); work.Model.LogContact();
        var fields = ParseAdi(Assert.Single(work.Host.Logged));
        Assert.Equal("YO3ABC", fields["CALL"]); Assert.Equal("YO9VA", fields["STATION_CALLSIGN"]);
        Assert.Equal("KN35", fields["MY_GRIDSQUARE"]); Assert.Equal("Bacau", fields["MY_CITY"]);   // ADI: fara diacritice
        Assert.Equal("Eugen", fields["MY_NAME"]); Assert.Equal("20", fields["MY_CQ_ZONE"]);
        Assert.Equal("28", fields["MY_ITU_ZONE"]); Assert.Equal("BC", fields["MY_CNTY"]);
        Assert.Equal("BC", ParseAdi(work.Model.ExportAdif())["MY_CNTY"]);   // si exportul ADIF intreg

        work.Fill("DL1ABC"); work.Model.LogContact();
        Assert.Equal(2, work.Host.Logged.Count);
        Assert.Equal("DL1ABC", ParseAdi(work.Host.Logged[1])["CALL"]);

        // variabilele statiei in macro-urile de concurs
        Assert.True(work.Model.Run(() => work.Model.SaveMacro(0, new("CQ", "CQ TEST {MYCALL} {CQZ} {JUD}"))));
        Assert.Contains("CQ TEST YO9VA 20 BC", work.Model.MacroTooltip(0));
        work.Host.Station = new();
        Assert.Contains("{CQZ}", work.Model.MacroTooltip(0));   // necompletata: spune ce lipseste
        return Task.CompletedTask;
    });

    [Fact]
    public Task CabrilloRequiresOperatorCategoryAndAdifDoesNotSilentlyDropUnicode() => Sta(() =>
    {
        using var work = new Workspace(); work.Start(); work.Model.Entry.Comment = "Stefan Ș"; work.Model.LogContact();
        Assert.Throws<ArgumentException>(() => work.Model.ExportAdif());
        Assert.Equal("Stefan Ș", work.Model.Contacts.Single().Qso.Received.Comment);
        Assert.Throws<ArgumentException>(() => work.Model.ExportCabrillo());
        return Task.CompletedTask;
    });

    [Fact]
    public void WaeOverlayOverridesDxccAliasesAndPortableWpxIsExplicit()
    {
        const string source = "Island: 14: 28: EU: 0: 0: 0: *T/i:\n    =T1ABC;\nMainland: 14: 28: EU: 0: 0: 0: T:\n    T,=T1ABC;\n";
        var resolver = new ContestStationResolver(source);
        Assert.Equal("T", resolver.Resolve("T1ABC", CountryIdentityKind.Dxcc).CountryPrefix);
        Assert.Equal("T/i", resolver.Resolve("T1ABC", CountryIdentityKind.Wae).CountryPrefix);
        Assert.Equal("YO9", ContestStationResolver.SimpleWpx("YO9VA"));
        Assert.Equal("", ContestStationResolver.SimpleWpx("DL/YO9VA"));
    }

    [Fact]
    public Task DecoderBridgeCannotTransmitWithoutRigOrAlterTheNormalMacros() => Sta(() =>
    {
        using var rx = new RttyReceiver(() => null!);
        using var decoder = new RttyDecoderViewModel(rx);
        var before = decoder.ExportMacros().Select(m => m.Text).ToArray();
        Assert.False(decoder.TrySendContestText("CQ TEST DE YO9VA", allowAutoQsy: false));
        Assert.False(decoder.Tx.IsTransmitting); Assert.Equal(before, decoder.ExportMacros().Select(m => m.Text));
        return Task.CompletedTask;
    });

    [Fact]
    public Task ContestMacrosCoverTheDecoderKeysAndComeBackOnClose() => Sta(() =>
    {
        using var rx = new RttyReceiver(() => null!);
        using var decoder = new RttyDecoderViewModel(rx);
        var own = decoder.ExportMacros().Select(m => m.Name + "|" + m.Text).ToArray();
        var contest = Enumerable.Range(1, 7).Select(i => new MacroSettings { Name = "C" + i, Text = "CONTEST " + i }).ToList();
        var sent = new List<int>();
        decoder.UseContestMacros(contest, slot => { sent.Add(slot); return true; });
        Assert.True(decoder.ContestMacrosActive);
        Assert.Equal("C1", decoder.Macros[0].Name); Assert.Equal("CONTEST 7", decoder.Macros[6].Text);
        Assert.Equal(own[7], decoder.Macros[7].Name + "|" + decoder.Macros[7].Text);  // F8 ramane al decodorului
        Assert.True(decoder.IsContestMacro(1)); Assert.False(decoder.IsContestMacro(7));
        Assert.Equal(own, decoder.ExportMacros().Select(m => m.Name + "|" + m.Text));  // settings.json nu se schimba
        decoder.SendMacro(1);
        Assert.Equal(new[] { 1 }, sent); Assert.False(decoder.Tx.IsTransmitting);
        contest[0].Name = "CQ2";
        decoder.UseContestMacros(contest, slot => true);                               // S&P / editare: se reiau
        Assert.Equal("CQ2", decoder.Macros[0].Name);
        decoder.RestoreOwnMacros();
        Assert.False(decoder.ContestMacrosActive); Assert.False(decoder.IsContestMacro(0));
        Assert.Equal(own, decoder.Macros.Select(m => m.Name + "|" + m.Text));
        return Task.CompletedTask;
    });

    [Fact]
    public Task ContestMacroListFollowsRunAndSearchAndPounce() => Sta(() =>
    {
        using var work = new Workspace(); work.Start();
        int changes = 0; work.Model.MacrosChanged += () => changes++;
        var run = work.Model.CurrentMacros;
        Assert.Equal(7, run.Count);
        work.Model.SearchAndPounce = true;
        Assert.True(changes > 0);
        var sp = work.Model.CurrentMacros;
        Assert.NotEqual(run[0].Text, sp[0].Text);                                       // F1: CQ vs indicativul meu
        Assert.True(work.Model.SendSlot(0));                                            // F1 in S&P = indicativul meu, prin concurs
        Assert.NotEmpty(work.Host.Sent);
        return Task.CompletedTask;
    });

    [Fact]
    public Task FixedExchangeMustBeFilledBeforeReportOrLog()
        => Sta(() =>
    {
        using var work = new Workspace();
        work.Use("OK-DX-RTTY");
        Assert.Equal("20", work.Model.SentExchange);                          // zona CQ din cty.dat (YO9VA)
        Assert.Contains("zona CQ", work.Model.SentExchangeLabel);
        work.Model.SentExchange = "";
        work.Model.CreateSession(); work.Fill(); work.Model.Entry.Exchange = "14";
        Assert.Throws<ArgumentException>(() => work.Model.Send("REPORT")); Assert.Empty(work.Host.Sent);
        Assert.Throws<ArgumentException>(work.Model.LogContact); Assert.Empty(work.Model.Contacts);
        work.Model.SentExchange = "20"; work.Model.Send("REPORT");
        Assert.Contains("20 20", work.Host.Sent.Single());
        return Task.CompletedTask;
    });

    [Fact]
    public Task FailedSessionLoadCannotReplaceTheActiveDefinitionOrJournal() => Sta(() =>
    {
        using var work = new Workspace(); work.Start(); work.Model.LogContact();
        string originalPath = work.Model.SessionPath;
        var original = work.Files.Load(originalPath);
        string changed = (Workspace.Demo with { Dupe = DupeScope.Contest }).ToJson();
        string badPath = Path.Combine(work.Files.SessionsFolder, "bad.contest.json");
        work.Files.Save(badPath, original with { DefinitionJson = changed });
        Assert.Throws<InvalidDataException>(() => work.Model.LoadSession(badPath));
        Assert.Equal(originalPath, work.Model.SessionPath); Assert.True(work.Model.Flush());
        Assert.Equal(original.DefinitionJson, work.Files.Load(originalPath).DefinitionJson);
        Assert.Equal(1, work.Model.Contacts.Single().Points);
        return Task.CompletedTask;
    });

    [Fact]
    public Task NewSessionDoesNotReusePreviousExchangeCategoryOrStartingSerial() => Sta(() =>
    {
        using var work = new Workspace(); work.Model.FirstSerial = "42"; work.Start();
        work.Model.SentExchange = "OLD"; work.Model.CabrilloHeaders = "CATEGORY-POWER: HIGH";
        work.Model.EndSession();
        Assert.Equal("1", work.Model.FirstSerial); Assert.Equal("", work.Model.SentExchange);
        Assert.DoesNotContain("HIGH", work.Model.CabrilloHeaders);
        work.Model.CreateSession(); Assert.Contains("001", work.Model.SerialText);
        return Task.CompletedTask;
    });

    [Fact]
    public Task SeparateWindowIsModelessAndCanReopenWithoutLosingTheJournal() => Sta(async () =>
    {
        using var work = new Workspace(); var parent = new Window { Width = 600, Height = 400 };
        ContestWindow? window = null;
        try
        {
            parent.Show(); window = new(work.Model) { Owner = parent }; window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(parent.IsEnabled); Assert.True(window.IsVisible);
            var menu = Assert.IsType<Menu>(window.FindName("ContestMenu"));
            Assert.Equal(new[] { "_Fișiere", "_Setări", "_Deasupra decodorului", "_Unelte", "_Ajutor" }, menu.Items.OfType<MenuItem>().Select(item => Assert.IsType<string>(item.Header)));
            var keepAbove = Assert.IsType<MenuItem>(menu.Items[2]);
            Assert.True(keepAbove.IsCheckable);
            Assert.True(keepAbove.IsChecked);
            var tools = Assert.IsType<MenuItem>(menu.Items[3]);
            Assert.All(tools.Items.OfType<MenuItem>(), item => Assert.False(item.IsEnabled));
            Capture(window, "contest-setup.png");
            work.Start(); work.Model.ReserveSerial();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); Capture(window, "contest-reserved.png");
            work.Model.LogContact();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.All(tools.Items.OfType<MenuItem>(), item => Assert.True(item.IsEnabled));
            Capture(window, "contest-journal.png");
            window.Close(); Assert.True(parent.IsEnabled); Assert.Equal(0, work.Host.Stops);
            window = new(work.Model) { Owner = parent, Width = 920, Height = 640 }; window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Single(work.Model.Contacts); Capture(window, "contest-small.png");

            work.Model.EndSession();
            var reopenedMenu = Assert.IsType<Menu>(window.FindName("ContestMenu"));
            var files = Assert.IsType<MenuItem>(reopenedMenu.Items[0]);
            var resume = Assert.IsType<MenuItem>(files.Items[2]);
            resume.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Single(work.Model.Contacts);
        }
        finally { window?.Close(); parent.Close(); }
    });

    private static Dictionary<string, string> ParseAdi(string text)
    {
        var fields = new Dictionary<string, string>(); int index = 0;
        while ((index = text.IndexOf('<', index)) >= 0)
        {
            int end = text.IndexOf('>', index); string header = text[(index + 1)..end]; index = end + 1;
            int colon = header.IndexOf(':'); if (colon < 0) continue;
            string key = header[..colon]; int length = int.Parse(header[(colon + 1)..]); fields[key] = text.Substring(index, length); index += length;
        }
        return fields;
    }
    private static void Capture(Window window, string name)
    {
        string? folder = Environment.GetEnvironmentVariable("RTTY_UI_ARTIFACTS"); if (folder == null) return;
        Directory.CreateDirectory(folder); window.UpdateLayout();
        var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); image.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var file = File.Create(Path.Combine(folder, name)); encoder.Save(file);
    }
}
