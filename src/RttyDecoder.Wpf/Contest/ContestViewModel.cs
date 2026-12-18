using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using HamContest;

namespace RttyDecoder.Wpf.Contest;

public sealed partial class ContestViewModel : ObservableObject
{
    private readonly ContestFiles _files;
    private readonly ContestStationResolver _resolver;
    private readonly IContestHost _host;
    private ContestSession? _session;
    private ContestRules? _rules;
    private ContestMacros? _macros;
    private string? _macroError;
    private bool _searchAndPounce;

    public bool SearchAndPounce
    {
        get => _searchAndPounce;
        set { if (Set(ref _searchAndPounce, value)) NotifyMacros(); }
    }
    public string F1Label => MacroLabel(0);
    public string F2Label => MacroLabel(1);
    public string F3Label => MacroLabel(2);
    public string F4Label => MacroLabel(3);
    public string F5Label => MacroLabel(4);
    public string F6Label => MacroLabel(5);
    public string F7Label => MacroLabel(6);

    private PendingContestContact? _pending;
    private Guid? _editing;
    private (string Report, string Fixed)? _beforeEdit;
    private bool _updating;
    private string _ownCall = "", _firstSerial = "1";
    private string _sentReport = "599", _sentExchange = "", _status = "Alegeti concursul din lista si incepeti sesiunea.", _preview = "", _contestInfo = "", _sessionPath = "", _summary = "";
    private ContestChoice? _selectedContest;
    private ContestQsoRow? _selectedQso;
    private const string EmptyHeaders = "CATEGORY-OPERATOR: \nCATEGORY-BAND: \nCATEGORY-POWER: \nCATEGORY-ASSISTED: \nCATEGORY-TRANSMITTER: \nOPERATORS: ";
    private string _cabrilloHeaders = EmptyHeaders;
    public ObservableCollection<ContestChoice> Contests { get; } = new();
    public ObservableCollection<ContestQsoRow> Contacts { get; } = new();
    public ContestEntry Entry { get; } = new();
    public ContestFiles Files => _files;
    public bool HasSession => _session != null;
    public bool IsSetup => !HasSession;
    public bool IsReserved => _pending != null;
    public bool CanChangeSent => !IsReserved && _editing == null;
    public bool CanChangeCall => !IsReserved;
    public bool IsEditing => _editing != null;
    public string LogButtonText => IsEditing ? "Salveaza corectia" : "Logheaza QSO (Enter)";
    public string SessionTitle => _session == null ? "Nicio sesiune activa" : $"{_session.Rules.Name} · {_session.OwnStation.Callsign}";
    public string ExportBaseName => _session == null ? "contest" : _session.Rules.Name + "-" + _session.OwnStation.Callsign.Replace('/', '_');
    public string SerialText => _session == null ? "" : !_session.Rules.UsesSerialNumbers ? "Fara seriale" : IsEditing
        ? "Serialul transmis se pastreaza" : _session.PendingSerial is { } pending ? $"Serial rezervat: {pending.Number:D3}" : $"Urmatorul serial: {_session.NextSerial:D3}";
    public string SessionPath { get => _sessionPath; private set => Set(ref _sessionPath, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Preview { get => _preview; private set => Set(ref _preview, value); }
    /// <summary>Regulile pe scurt ale concursului ales (data, schimbul, dublele, multiplicatorii).</summary>
    public string ContestInfo { get => _contestInfo; private set => Set(ref _contestInfo, value); }
    public string OwnCall { get => _ownCall; set => Set(ref _ownCall, value ?? ""); }
    /// <summary>Ce contine schimbul fix transmis (zona CQ, nume + HNY...); gol = concursul nu cere nimic fix.</summary>
    public string SentExchangeLabel => _rules?.Definition.SentExchangeLabel is { Length: > 0 } label ? "Schimb fix (" + label + "):" : "Schimb fix:";
    public bool ShowSentExchange => _rules == null || _rules.Definition.SentExchangeLabel.Length != 0 || SentExchange.Length != 0;
    public string FirstSerial { get => _firstSerial; set => Set(ref _firstSerial, value ?? ""); }
    public string CabrilloHeaders { get => _cabrilloHeaders; set => Set(ref _cabrilloHeaders, value ?? ""); }
    public string SentReport { get => _sentReport; set { if (CanChangeSent && Set(ref _sentReport, value ?? "")) RefreshPreview(); } }
    public string SentExchange { get => _sentExchange; set { if (CanChangeSent && Set(ref _sentExchange, value ?? "")) RefreshPreview(); } }
    public ContestChoice? SelectedContest
    {
        get => _selectedContest;
        set
        {
            if (!Set(ref _selectedContest, value) || HasSession) return;
            try { _rules = value == null ? null : new ContestRules(value.Definition); }
            catch (Exception error) { _rules = null; Status = "Concursul nu poate fi folosit: " + error.Message; }
            ContestInfo = _rules?.Definition.Description ?? "";
            _sentExchange = _rules == null ? "" : StationText(_rules.Definition.SentExchange);
            if (_rules != null) Status = _rules.Definition.Name + ". Verificati regulamentul curent inainte de concurs.";
            OnPropertyChanged(nameof(SentExchange)); OnPropertyChanged(nameof(SentExchangeLabel)); OnPropertyChanged(nameof(ShowSentExchange));
            LoadMacros();
            CommandManager.InvalidateRequerySuggested();
        }
    }
    public ContestQsoRow? SelectedQso { get => _selectedQso; set => Set(ref _selectedQso, value); }
    public ICommand CreateCommand { get; }
    public ICommand LogCommand { get; }
    public ICommand ReserveCommand { get; }
    public ICommand CancelContactCommand { get; }
    /// <summary>Alt+W: sterge campurile corespondentului (indicativ, Nr., schimb...); RST-ul ramane.</summary>
    public ICommand ClearCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand CqCommand { get; }
    public ICommand ReportCommand { get; }
    public ICommand AgnCommand { get; }
    public ICommand TuCommand { get; }
    /// <summary>F5..F7: mesaje libere (implicit NR?, Indicativ?, QRZ / 73).</summary>
    public ICommand F5Command { get; }
    public ICommand F6Command { get; }
    public ICommand F7Command { get; }
    public ICommand StopCommand { get; }
    public ICommand CheckCommand { get; }
    /// <summary>Enter in formular: ESM (trimite / logheaza dupa stare) sau doar logare.</summary>
    public ICommand EnterCommand { get; }

    public ContestViewModel(ContestFiles files, ContestStationResolver resolver, IContestHost host)
    {
        _files = files; _resolver = resolver; _host = host; OwnCall = host.MyCall;
        CreateCommand = Command(CreateSession, () => IsSetup && _rules != null);
        LogCommand = Command(LogContact, () => HasSession && !string.IsNullOrWhiteSpace(Entry.Callsign) && !_host.IsBusy);
        ReserveCommand = Command(ReserveSerial, () => HasSession && !IsEditing && !string.IsNullOrWhiteSpace(Entry.Callsign) && !_host.IsBusy);
        CancelContactCommand = Command(CancelContact, () => HasSession && !_host.IsBusy);
        ClearCommand = Command(ClearEntry, () => HasSession && !IsEditing && !_host.IsBusy);
        EditCommand = Command(EditSelected, () => HasSession && !IsReserved && SelectedQso != null && !_host.IsBusy);
        // F1: in Run e CQ (nu peste un QSO fixat); in S&P e indicativul propriu, care se poate repeta oricand
        CqCommand = Command(() => Send("CQ"), () => HasSession && !IsEditing && (!IsReserved || SearchAndPounce) && !_host.IsBusy);
        ReportCommand = Command(() => Send("REPORT"), () => HasSession && !IsEditing && !string.IsNullOrWhiteSpace(Entry.Callsign) && !_host.IsBusy);
        AgnCommand = Command(() => Send("AGN"), () => HasSession && !IsEditing && !_host.IsBusy);
        TuCommand = Command(() => Send("TU"), () => HasSession && !IsEditing && !_host.IsBusy);
        F5Command = Command(() => Send("F5"), () => HasSession && !IsEditing && !_host.IsBusy);
        F6Command = Command(() => Send("F6"), () => HasSession && !IsEditing && !_host.IsBusy);
        F7Command = Command(() => Send("F7"), () => HasSession && !IsEditing && !_host.IsBusy);
        StopCommand = new RelayCommand(host.Stop);
        CheckCommand = new RelayCommand(RefreshPreview);
        EnterCommand = Command(EnterPressed, () => HasSession && !_host.IsBusy);
        Entry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ContestEntry.Callsign)) { UpdateFields(); OnPropertyChanged(nameof(EntryIsDupe)); }
            if (!_updating) { if (e.PropertyName == nameof(ContestEntry.UseCat)) SyncFrequency(); RefreshPreview(); }
        };
        RefreshContests(); SyncFrequency();
    }
    private ICommand Command(Action action, Func<bool> enabled) => new RelayCommand(() => Run(action), enabled);
    public bool Run(Action action)
    {
        try { action(); return true; }
        catch (Exception error) { Status = error.Message; return false; }
    }
    /// <summary>Lista concursurilor (incluse + proprii); <paramref name="selectId"/> ramane ales daca exista.</summary>
    public void RefreshContests(string? selectId = null)
    {
        if (HasSession) return;
        selectId ??= _selectedContest?.Definition.Id;
        _selectedContest = null; _rules = null; LoadMacros(); OnPropertyChanged(nameof(SelectedContest));
        var errors = new List<string>();
        Contests.Clear(); foreach (var contest in _files.ListContests(errors)) Contests.Add(contest);
        SelectedContest = Contests.FirstOrDefault(c => c.Definition.Id.Equals(selectId, StringComparison.OrdinalIgnoreCase)) ?? Contests.FirstOrDefault();
        if (errors.Count != 0) Status = "Concursuri proprii care nu se pot citi: " + string.Join("; ", errors);
    }

    /// <summary>Concurs propriu nou sau modificat: salvat in MyContests si ales in lista.</summary>
    public void SaveCustomContest(ContestDefinition definition)
    {
        if (HasSession) throw new InvalidOperationException("Inchideti sesiunea curenta (Fisiere > Nou) inainte de a schimba concursul.");
        _files.SaveCustom(definition);
        RefreshContests(definition.Id);
        Status = "Concursul propriu \"" + definition.Name + "\" a fost salvat.";
    }

    /// <summary>Textul cu {CQZ} {NAME}... completat din Setari > Statia mea (zona CQ si din cty.dat).</summary>
    private string StationText(string template)
    {
        if (template.Length == 0) return "";
        return System.Text.RegularExpressions.Regex.Replace(template, @"\{([A-Z]+)\}", match =>
        {
            string key = match.Groups[1].Value;
            string? value = (_host.Station ?? new()).Value(key);
            if (string.IsNullOrWhiteSpace(value) && key == "CQZ")
                try { value = _resolver.Resolve(OwnCall.Length != 0 ? OwnCall : _host.MyCall, CountryIdentityKind.Dxcc).CqZone?.ToString("D2", CultureInfo.InvariantCulture); }
                catch (ArgumentException) { }
            return string.IsNullOrWhiteSpace(value) ? "" : value.Trim().ToUpperInvariant();
        }).Trim();
    }
    public void SyncFrequency()
    {
        if (Entry.UseCat && !IsEditing && _host.FrequencyHz is { } frequency)
        {
            string text = (frequency / 1000m).ToString("0.###", CultureInfo.InvariantCulture);
            if (text == Entry.FrequencyKhz) return;
            _updating = true; Entry.FrequencyKhz = text; _updating = false; RefreshPreview();
            // banda noua: dublele si multiplicatorii se judeca pe ea
            if ((Bands.FromFrequency(frequency) ?? "") != _callStatesBand) InvalidateCallStates();
        }
    }
    /// <summary>
    /// QSY din skimmer pe alta statie: campurile corespondentului de dinainte se sterg (ca Alt+W, RST-ul ramane)
    /// si se scrie indicativul statiei noi (daca e decodat). Un QSO lucrat deja apare taiat (<see cref="EntryIsDupe"/>).
    /// </summary>
    public void QsyCallsign(string call)
    {
        if (_session == null) return;
        if (IsEditing) { Status = "Corectie in lucru: terminati-o inainte de QSY."; return; }
        call = call.Trim().ToUpperInvariant();
        if (call.Length != 0 && call == Entry.Callsign.Trim().ToUpperInvariant()) return;   // aceeasi statie: nimic de sters
        ClearEntry();
        if (call.Length == 0) return;
        _updating = true; Entry.Callsign = call; Entry.Wpx = ContestStationResolver.SimpleWpx(call); _updating = false;
        SyncFrequency(); RefreshPreview();
        Status = EntryIsDupe ? $"QSY pe {call}: lucrat deja pe aceasta banda (dublu)." : $"QSY pe {call}.";
    }

    /// <summary>Indicativul din formular e lucrat deja (dublu pe banda curenta): in fereastra apare taiat.</summary>
    public bool EntryIsDupe => _session != null && !IsEditing && Entry.Callsign.Trim().Length >= 3
        && CallState(Entry.Callsign) == ContestCallState.Dupe;

    public void SelectCallsign(string call)
    {
        if (IsReserved || IsEditing) { Status = "QSO-ul curent este fixat. Logati-l sau anulati-l inainte de a alege alt indicativ."; return; }
        _updating = true; Entry.Callsign = call; Entry.Wpx = ContestStationResolver.SimpleWpx(call); _updating = false;
        SyncFrequency(); RefreshPreview();
    }

    public void CreateSession()
    {
        if (HasSession || _rules == null) throw new InvalidOperationException("Alegeti un concurs pentru o sesiune noua.");
        var rules = _rules;
        if (!int.TryParse(FirstSerial, NumberStyles.None, CultureInfo.InvariantCulture, out int first) || first < 1) throw new ArgumentException("Serialul de inceput trebuie sa fie un numar pozitiv.");
        StationInfo own;
        try { own = _resolver.Resolve(OwnCall, CountryIdentityKind.Dxcc); }
        catch (ArgumentException) { throw new ArgumentException("Completati indicativul propriu."); }
        var session = new ContestSession(rules, own, first);
        string path = _files.NewSessionPath(rules.Definition.Id);
        var previousPath = SessionPath; SessionPath = path;
        try { SaveCandidate(session, null, Entry.Capture()); }
        catch { SessionPath = previousPath; throw; }
        _files.Remember(path); Status = _macroError ?? "Sesiune creata. QSO-urile si rezervarile se salveaza automat.";
    }

    public void LoadSession(string path)
    {
        EnsureIdle(); if (HasSession && !Flush()) throw new IOException("Sesiunea curenta nu a putut fi salvata.");
        var document = _files.Load(path);
        var rules = new ContestRules(ContestDefinition.FromJson(document.DefinitionJson));
        var session = SessionStore.Deserialize(document.SessionJson, rules);
        if ((session.PendingSerial != null) != (document.PendingContact != null && rules.UsesSerialNumbers)) throw new InvalidDataException("Rezervarea si QSO-ul in asteptare nu corespund.");
        if (document.PendingContact is { } bound && (bound.Callsign.Length == 0 || document.Draft is { } draft && !draft.Callsign.Trim().Equals(bound.Callsign, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Indicativul rezervarii nu corespunde formularului salvat.");
        session.Score();
        _rules = rules;
        _session = session; _pending = document.PendingContact; _editing = null; _beforeEdit = null; SessionPath = System.IO.Path.GetFullPath(path);
        OwnCall = session.OwnStation.Callsign;
        _sentReport = _pending?.Report ?? document.SentReport; _sentExchange = _pending?.FixedExchange ?? document.FixedExchange;
        CabrilloHeaders = document.CabrilloHeaders;
        _updating = true; Entry.Apply(document.Draft ?? new()); _updating = false;
        if (_pending != null) { Entry.Callsign = _pending.Callsign; }
        ContestInfo = rules.Definition.Description;
        _files.Remember(path); Refresh(); Status = "Sesiune redeschisa; rezervarea existenta este pastrata.";
        LoadMacros();
    }

    public void EndSession()
    {
        EnsureIdle(); if (!Flush()) throw new IOException("Sesiunea nu a putut fi salvata.");
        _session = null; _pending = null; _editing = null; _beforeEdit = null; SessionPath = ""; Contacts.Clear(); Summary = "";
        _sentReport = "599"; _sentExchange = ""; FirstSerial = "1"; CabrilloHeaders = EmptyHeaders;
        _updating = true; Entry.Apply(new()); _updating = false; RefreshContests(); NotifyState();
        InvalidateCallStates();
    }

    private ContestSession Clone() => ContestSession.Restore(_session!.Rules, _session.CaptureState());
    private ContestDocument Document(ContestSession candidate, PendingContestContact? pending, ContestDraft draft) =>
        new(ContestFiles.DocumentVersion, _rules!.Definition.ToJson(), SessionStore.Serialize(candidate), _beforeEdit?.Report ?? SentReport, _beforeEdit?.Fixed ?? SentExchange, pending, draft, CabrilloHeaders);
    private void SaveCandidate(ContestSession candidate, PendingContestContact? pending, ContestDraft draft)
    {
        candidate.Score();
        _files.Save(SessionPath, Document(candidate, pending, draft)); // publish in-memory state only AFTER durable replacement
        if (_beforeEdit is { } original) { _sentReport = original.Report; _sentExchange = original.Fixed; _beforeEdit = null; }
        _session = candidate; _pending = pending; _editing = null;
        _updating = true; Entry.Apply(draft); _updating = false; Refresh();
    }
    public bool Flush()
    {
        if (_session == null) return true;
        try { _files.Save(SessionPath, Document(_session, _pending, IsEditing ? new(FrequencyKhz: Entry.FrequencyKhz, UseCat: Entry.UseCat) : Entry.Capture())); return true; }
        catch (Exception error) { Status = "Salvarea a esuat: " + error.Message; return false; }
    }

    public void ReserveSerial()
    {
        EnsureIdle(); EnsureSession(); if (IsEditing) throw new InvalidOperationException("Finalizati editarea inainte de rezervare.");
        if (_pending != null) return;
        var rules = _session!.Rules;
        var station = _resolver.Resolve(Entry.Callsign, CountryIdentityKind.Dxcc, EmptyNull(Entry.Wpx));
        ValidateSent(); SyncFrequency(); ReadFrequency();
        var candidate = Clone(); if (rules.UsesSerialNumbers) candidate.ReserveSerial();
        var pending = new PendingContestContact(station.Callsign, SentReport, SentExchange, DateTimeOffset.UtcNow);
        SaveCandidate(candidate, pending, Entry.Capture() with { Callsign = station.Callsign });
        Status = "Schimb fixat si salvat. Repetarea foloseste acelasi serial.";
    }

    public void LogContact()
    {
        EnsureIdle(); EnsureSession(); SyncFrequency();
        var candidate = Clone();
        Guid? added = null;
        if (_editing is { } id) candidate.Replace(BuildQso(id));
        else
        {
            var qso = BuildQso(Guid.NewGuid()); // validate received data before spending a new serial
            if (candidate.Rules.UsesSerialNumbers && candidate.PendingSerial == null) candidate.ReserveSerial();
            candidate.Log(qso, candidate.PendingSerial);
            added = qso.Id;
        }
        var empty = new ContestDraft(FrequencyKhz: Entry.FrequencyKhz, UseCat: Entry.UseCat);
        SaveCandidate(candidate, null, empty); Status = "QSO salvat.";
        // programul de log primeste doar QSO-urile noi (o corectura ar aparea acolo ca un QSO in plus)
        if (added is { } newId)
        {
            try { if (ContestAdif.ExportOne(_session!, newId, _host.Station) is { } adif) _host.QsoLogged(adif); }
            catch (Exception error) { Status = "QSO salvat; nu s-a putut trimite programului de log: " + error.Message; }
        }
    }

    /// <summary>
    /// Sterge campurile corespondentului: indicativ, Nr., schimb, nume, locator, comentariu, WPX, ora.
    /// RST-ul primit, frecventa si CAT raman. Un QSO fixat se elibereaza (ca Anuleaza; serialul nu se refoloseste).
    /// </summary>
    public void ClearEntry()
    {
        EnsureIdle(); EnsureSession();
        if (IsEditing) throw new InvalidOperationException("Terminati sau anulati corectia inainte de a sterge campurile.");
        string report = Entry.Report;
        if (IsReserved) CancelContact();
        _updating = true;
        Entry.Apply(Entry.Capture() with { Callsign = "", Report = report, Serial = "", Exchange = "", Name = "", Misc = "", Section = "", Grid = "", Comment = "", Wpx = "", TimeUtc = "" });
        _updating = false;
        NotifyState(); RefreshPreview();
        Status = "Campurile corespondentului au fost sterse.";
        FocusRequested?.Invoke("call");
    }

    public void CancelContact()
    {
        EnsureIdle(); EnsureSession();
        var candidate = Clone(); if (_editing == null && candidate.PendingSerial is { } serial) candidate.AbandonSerial(serial);
        SaveCandidate(candidate, null, new(FrequencyKhz: Entry.FrequencyKhz, UseCat: Entry.UseCat));
        Status = "Formular eliberat; serialele deja rezervate nu sunt refolosite.";
    }
    public void EditSelected()
    {
        EnsureIdle(); EnsureSession(); if (IsReserved || SelectedQso == null) throw new InvalidOperationException("Selectati un QSO si finalizati rezervarea curenta.");
        var qso = SelectedQso.Qso; _beforeEdit ??= (SentReport, SentExchange); _editing = qso.Id; _sentReport = qso.Sent.Report; _sentExchange = qso.Sent.Value;
        _updating = true;
        Entry.Apply(new(qso.Station.Callsign, (qso.FrequencyHz / 1000m).ToString(CultureInfo.InvariantCulture), qso.Received.Report,
            qso.Received.Serial?.ToString(CultureInfo.InvariantCulture) ?? "", qso.Received.Value, qso.Received.Name, qso.Received.Misc,
            qso.Received.Section, qso.Received.Grid, qso.Received.Comment, qso.Station.WpxPrefix, qso.Time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss"), false));
        _updating = false; NotifyState(); RefreshPreview();
    }
    public void DeleteSelected()
    {
        EnsureIdle(); EnsureSession(); if (IsReserved || IsEditing || SelectedQso == null) throw new InvalidOperationException("Selectati un QSO, fara rezervare/editare activa.");
        var candidate = Clone(); candidate.Remove(SelectedQso.Qso.Id); SaveCandidate(candidate, null, Entry.Capture()); Status = "QSO sters; dublele si multiplicatorii au fost recalculati.";
    }

    private Qso BuildQso(Guid id)
    {
        var rules = (ContestRules)_session!.Rules;
        string call = Entry.Callsign.Trim().ToUpperInvariant();
        if (_pending != null && call != _pending.Callsign) throw new InvalidOperationException("Indicativul difera de QSO-ul rezervat.");
        // ora QSO-ului = ora logarii (ca in N1MM), nu momentul in care s-a fixat serialul
        DateTimeOffset time = DateTimeOffset.UtcNow;
        if (Entry.TimeUtc.Length != 0)
        {
            if (!DateTimeOffset.TryParseExact(Entry.TimeUtc, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time))
                throw new ArgumentException("Ora UTC trebuie sa fie yyyy-MM-dd HH:mm:ss sau goala pentru ora curenta.");
        }
        int? receivedSerial = null;
        if (Entry.Serial.Length != 0)
        { if (!int.TryParse(Entry.Serial, NumberStyles.None, CultureInfo.InvariantCulture, out int serial) || serial <= 0) throw new ArgumentException("Numarul primit trebuie sa fie pozitiv."); receivedSerial = serial; }
        var edited = _editing is { } edit ? _session.Contacts.First(q => q.Id == edit) : null;
        int? sentSerial = edited != null ? edited.Sent.Serial : _session.PendingSerial?.Number;
        // BARTG HF: ora transmisa = ora fixarii QSO-ului (F2); la o corectie ramane cea transmisa
        string sentTime = !rules.Definition.SendsTime ? "" : edited?.Sent.Misc
            ?? (_pending?.Time ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("HHmm", CultureInfo.InvariantCulture);
        ValidateSent();
        return new()
        {
            Id = id, Time = time, FrequencyHz = ReadFrequency(), Mode = ContactMode.RTTY,
            Station = _resolver.Resolve(call, CountryIdentityKind.Dxcc, EmptyNull(Entry.Wpx)),
            Sent = new() { Report = _pending?.Report ?? SentReport, Serial = sentSerial, Value = _pending?.FixedExchange ?? SentExchange, Misc = sentTime },
            Received = new() { Report = Entry.Report.Trim(), Serial = receivedSerial, Value = Entry.Exchange.Trim(), Misc = Entry.Misc.Trim(), Name = Entry.Name.Trim(),
                Section = Entry.Section.Trim(), Grid = Entry.Grid.Trim().ToUpperInvariant(), Comment = Entry.Comment.Trim() }
        };
    }
    private long ReadFrequency()
    {
        if (Entry.UseCat && !IsEditing && _host.FrequencyHz == null) throw new ArgumentException("CAT indisponibil. Debifati CAT si introduceti frecventa RF manual.");
        if (!decimal.TryParse(Entry.FrequencyKhz.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal khz) || khz <= 0 || khz > 30_000)
            throw new ArgumentException("Completati frecventa RF in kHz (CAT sau manual), de exemplu 14080.");
        return checked((long)decimal.Round(khz * 1000));
    }
    private void ValidateSent()
    {
        foreach (string value in new[] { SentReport, SentExchange }) if (value.Any(char.IsControl)) throw new ArgumentException("Schimbul transmis trebuie sa fie pe o singura linie.");
        if (!IsEditing && _session?.Rules is ContestRules { Definition.SentExchangeLabel: { Length: > 0 } label } && string.IsNullOrWhiteSpace(SentExchange))
            throw new ArgumentException($"Completati schimbul fix transmis ({label}), conform regulamentului.");
    }
    private void EnsureIdle() { if (_host.IsBusy) throw new InvalidOperationException("Asteptati terminarea emisiei sau apasati STOP."); }
    private void EnsureSession() { if (_session == null) throw new InvalidOperationException("Creati sau deschideti o sesiune."); }
    private static string? EmptyNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private void LoadMacros()
    {
        _macros = null;
        _macroError = null;
        if (_rules != null)
        {
            try { _macros = ContestMacros.LoadOrCreate(_files.MacroPath(_rules.Definition.Id)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
            {
                _macroError = "Macro-uri: " + error.Message;
                Status = _macroError;
            }
        }
        NotifyMacros();
    }

    /// <summary>Macro-urile F1-F7 s-au schimbat (concurs, Run/S&amp;P, editare): decodorul le reia pe butoanele lui.</summary>
    public event Action? MacrosChanged;

    /// <summary>Macro-urile F1-F7 ale modului curent (Run sau S&amp;P), cu numele si textul lor.</summary>
    public IReadOnlyList<MacroSettings> CurrentMacros
    {
        get
        {
            var macros = _macros ?? ContestMacros.Defaults();
            return Enumerable.Range(0, ContestMacros.Count).Select(slot => macros.Get(SearchAndPounce, slot))
                .Select(m => new MacroSettings { Name = m.Name, Text = m.Text }).ToList();
        }
    }

    /// <summary>
    /// F1-F7 apasat in decodor cat e deschisa fereastra Contest: acelasi lucru ca in fereastra Contest
    /// (serialul se fixeaza la F2). False = nu s-a trimis; motivul e in <see cref="Status"/>.
    /// </summary>
    public bool SendSlot(int slot) => Run(() => Send(slot switch
    {
        0 => "CQ", 1 => "REPORT", 2 => "AGN", 3 => "TU", 4 => "F5", 5 => "F6", 6 => "F7",
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    }));

    private void NotifyMacros()
    {
        MacrosChanged?.Invoke();
        OnPropertyChanged(nameof(F1Label));
        OnPropertyChanged(nameof(F2Label));
        OnPropertyChanged(nameof(F3Label));
        OnPropertyChanged(nameof(F4Label));
        OnPropertyChanged(nameof(F5Label));
        OnPropertyChanged(nameof(F6Label));
        OnPropertyChanged(nameof(F7Label));
    }

    private string MacroLabel(int slot) => $"F{slot + 1} · {_macros?.Get(SearchAndPounce, slot).Name ?? ContestMacros.Defaults().Get(SearchAndPounce, slot).Name}";
    internal ContestMacro GetMacro(int slot) => RequireMacros().Get(SearchAndPounce, slot);

    internal void SaveMacro(int slot, ContestMacro value)
    {
        var path = _files.MacroPath(_rules?.Definition.Id ?? throw new InvalidOperationException("Alegeti un concurs."));
        // Re-read to preserve edits made to other slots since this session was opened.
        var updated = ContestMacros.LoadOrCreate(path).With(SearchAndPounce, slot, value);
        ContestFiles.AtomicWrite(path, updated.Serialize());
        _macros = updated;
        _macroError = null;
        NotifyMacros();
        Status = "Macro salvat in " + System.IO.Path.GetFileName(path);
    }

    private ContestMacros RequireMacros() => _macros ?? throw new InvalidOperationException(_macroError ?? "Alegeti un concurs.");

    private string RenderMacro(ContestMacro macro, bool preview)
    {
        string own = _session?.OwnStation.Callsign ?? OwnCall.Trim().ToUpperInvariant();
        string call = _pending?.Callsign ?? Entry.Callsign.Trim().ToUpperInvariant();
        int? serial = _session?.PendingSerial?.Number;
        if (preview && serial == null && _session?.Rules.UsesSerialNumbers == true)
            serial = _session.NextSerial;
        string fixedExchange = (_pending?.FixedExchange ?? SentExchange).Trim();
        string? time = _session?.Rules is ContestRules { Definition.SendsTime: true }
            ? (_pending?.Time ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("HHmm", CultureInfo.InvariantCulture) : null;
        string exchange = string.Join(" ", new[] { serial?.ToString("D3", CultureInfo.InvariantCulture), time, fixedExchange }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        return ContestMacros.Render(macro, key => key switch
        {
            "MYCALL" => Required(own, "Completati indicativul propriu."),
            "CALL" => Required(call, "Completati indicativul corespondentului."),
            "RST" => _pending?.Report ?? SentReport,
            "EXCHANGE" => exchange,
            _ when (_host.Station ?? new()).Value(key) is { } station =>
                Required(station, "Completati {" + key + "} in Setari > Statia mea si loggere."),
            _ => throw new InvalidOperationException("Variabila de macro necunoscuta.")
        });
    }

    private static string Required(string value, string message) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException(message) : value;

    internal string MacroTooltip(int slot)
    {
        const string help = "\n\nClick sau F1–F7: trimite. Click dreapta: editeaza.";
        try
        {
            var macro = GetMacro(slot);
            if (slot == 1) ValidateSent();
            string text = RenderMacro(macro, preview: true);
            if (slot == 1 && macro.Text.Contains("{EXCHANGE}") && _session?.Rules.UsesSerialNumbers == true && !IsReserved)
                text += "\nSerial estimat; se fixeaza la transmitere.";
            return text + help;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return error.Message + help;
        }
    }

    public void Send(string kind)
    {
        EnsureIdle(); EnsureSession(); if (IsEditing) throw new InvalidOperationException("Incheiati editarea inainte de emisie.");
        int slot = kind switch { "CQ" => 0, "REPORT" => 1, "AGN" => 2, "TU" => 3, "F5" => 4, "F6" => 5, "F7" => 6, _ => throw new ArgumentException("Mesaj necunoscut.") };
        var macro = GetMacro(slot);
        if (slot == 0 && IsReserved && !SearchAndPounce) throw new InvalidOperationException("Logati sau anulati QSO-ul curent inainte de F1.");
        if (slot == 1)
        {
            ValidateSent();
            RenderMacro(macro, preview: true);
            ReserveSerial();
        }
        string text = RenderMacro(macro, preview: false);
        if (!_host.TryTransmit(text, allowAutoQsy: SearchAndPounce)) throw new InvalidOperationException("Mesajul nu a fost acceptat pentru emisie. Verificati statia si configuratia FSK in aplicatia principala.");
        Status = "Mesaj acceptat pentru emisie. Logarea QSO-ului se face explicit.";
    }

    // ------------------------------------------------------------------
    // Decodor: culorile indicativelor (dublu / multiplicator nou)
    // ------------------------------------------------------------------

    /// <summary>Jurnalul, sesiunea sau banda s-au schimbat: culorile din decodor trebuie refacute.</summary>
    public event Action? JournalChanged;

    private readonly Dictionary<string, ContestCallState> _callStates = new(StringComparer.OrdinalIgnoreCase);
    private string _callStatesBand = "";

    // jurnalul punctat o singura data pe versiune (HamContest StationPreviewContext): culorile a sute de
    // indicative nu mai repuncteaza tot jurnalul fiecare
    private StationPreviewContext? _previewContext;

    private void InvalidateCallStates()
    {
        _callStates.Clear();
        _previewContext = null;
        OnPropertyChanged(nameof(EntryIsDupe));
        JournalChanged?.Invoke();
    }

    /// <summary>
    /// Starea unui indicativ auzit, pe banda curenta: dublu, multiplicator nou sau QSO valid
    /// (HamContest <c>ContestRules.CreatePreview</c>). Multiplicatorii care vin din indicativ (tara, prefix
    /// WPX, zona din cty.dat) se vad inainte de QSO; cei din schimb (sectiune, numar) abia la logare.
    /// "Dublu" = lucrat deja pe banda/modul cerut de regulament. Fara sesiune sau frecventa cunoscuta:
    /// None. Rezultatele se pastreaza pana la urmatoarea schimbare a jurnalului sau a benzii.
    /// </summary>
    public ContestCallState CallState(string call)
    {
        if (_session == null || CurrentFrequencyHz() is not { } hz) return ContestCallState.None;
        string band = Bands.FromFrequency(hz) ?? "";
        if (band != _callStatesBand) { _callStates.Clear(); _callStatesBand = band; }
        call = call.Trim().ToUpperInvariant();
        if (_callStates.TryGetValue(call, out var cached)) return cached;
        var state = ComputeCallState(call, hz);
        _callStates[call] = state;
        return state;
    }

    private long? CurrentFrequencyHz()
    {
        if (Entry.UseCat && _host.FrequencyHz is { } cat) return cat;
        return decimal.TryParse(Entry.FrequencyKhz.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal khz)
               && khz > 0 && khz <= 30_000 ? (long)(khz * 1000) : null;
    }

    private ContestCallState ComputeCallState(string call, long frequencyHz)
    {
        try
        {
            var rules = (ContestRules)_session!.Rules;
            var station = _resolver.Resolve(call, CountryIdentityKind.Dxcc);
            // HamContest evalueaza statia fara schimbul primit (Score cere un QSO complet)
            _previewContext ??= rules.CreatePreview(_session.Contacts, _session.OwnStation);
            var preview = _previewContext.Evaluate(station, frequencyHz, ContactMode.RTTY);
            if (preview.IsWorked) return ContestCallState.Dupe;
            return preview.NewMultipliers.Length != 0 ? ContestCallState.NewMultiplier : ContestCallState.Needed;
        }
        catch (ArgumentException) { return ContestCallState.None; }   // indicativ nerezolvat: fara culoare de concurs
    }

    // ------------------------------------------------------------------
    // Click pe text in decodor: preluarea schimbului
    // ------------------------------------------------------------------

    /// <summary>Cuvinte uzuale in RTTY care nu sunt schimb: click pe ele nu completeaza nimic.</summary>
    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "CQ", "DE", "K", "KN", "BK", "TU", "TNX", "TKS", "QRZ", "TEST", "NR", "UR", "RST", "AGN", "PSE", "ES", "GL", "SK",
        "QSL", "QSO", "FB", "OK", "R", "CFM", "HW", "CPY", "ALL", "MY", "AR", "73", "88", "BEST", "LUCK", "CONTEST", "WW", "DX",
    };

    /// <summary>
    /// Click pe un cuvant din terminal (nu indicativ): un RST 5x9 / 5NN = RST primit; un numar = Nr. primit
    /// daca concursul are seriale si campul e gol; altfel primul camp gol cerut de concurs (vezi
    /// <see cref="GrabTarget"/>).
    /// Cuvintele uzuale (DE, TU, K, CQ...) sunt ignorate.
    /// </summary>
    public void GrabWord(string word)
    {
        if (_session == null) return;
        if (IsEditing) { Status = "Terminati corectia inainte de a prelua din text."; return; }
        string w = GrabText(word);
        if (w.Length == 0 || CommonWords.Contains(w)) return;
        if (IsReport(w)) { Entry.Report = w == "5NN" ? "599" : w; Status = "Preluat din text: RST " + Entry.Report; return; }
        if (w.All(char.IsDigit) && _session.Rules.UsesSerialNumbers && Entry.Serial.Trim().Length == 0)
        {
            Entry.Serial = w; Status = "Preluat din text: Nr. " + w;
            return;
        }
        var target = GrabTarget(w);
        SetValue(target, w);
        NotifyFields();
        Status = $"Preluat din text: {Label(target)} {w}";
    }

    private static string GrabText(string word) => word.Trim().Trim('/').ToUpperInvariant();

    /// <summary>
    /// Cuvantul s-ar prelua la click (pentru evidentierea din terminal): sesiune activa, fara corectie
    /// in lucru, nu e un cuvant uzual si are cel mult 12 caractere.
    /// </summary>
    public bool CanGrab(string word)
    {
        if (_session == null || IsEditing) return false;
        string w = GrabText(word);
        return w.Length is > 0 and <= 12 && w.All(c => char.IsLetterOrDigit(c) || c == '/') && !CommonWords.Contains(w);
    }

    // ------------------------------------------------------------------
    // ESM: Enter trimite mesajul potrivit starii
    // ------------------------------------------------------------------

    private bool _enterSendsMessages = true;
    /// <summary>ESM: Enter trimite mesajul potrivit starii QSO-ului (vezi <see cref="EnterPressed"/>); oprit = Enter doar logheaza.</summary>
    public bool EnterSendsMessages { get => _enterSendsMessages; set => Set(ref _enterSendsMessages, value); }

    /// <summary>Fereastra muta cursorul: "call" (indicativ) sau "received" (numarul/schimbul primit).</summary>
    public event Action<string>? FocusRequested;

    /// <summary>Concursul cere un numar de la corespondent (pentru focus).</summary>
    public bool ReceivesSerial => _session?.Rules.UsesSerialNumbers == true;

    // schimbul primit: Nr. sau oricare camp cerut de concurs (nume, sectiune, locator...), nu doar "Schimb primit"
    private bool HasReceived => Entry.Serial.Trim().Length != 0 || Entry.Exchange.Trim().Length != 0
        || (Fields ?? Array.Empty<ReceivedField>()).Any(f => f is not (ReceivedField.Report or ReceivedField.Comment) && Value(f).Trim().Length != 0);

    /// <summary>
    /// Enter in formular. Cu ESM:
    /// Run - fara indicativ: CQ (F1); cu indicativ, pana primesti schimbul: raportul (F2, fixeaza serialul;
    /// repetat = acelasi serial); cu schimbul primit: logheaza, apoi TU (F4).
    /// S&amp;P - fara schimb primit: indicativul propriu (F1); cu schimbul primit: schimbul tau (F2); apoi
    /// logheaza. Fara ESM sau la o corectie: doar logheaza.
    /// </summary>
    public void EnterPressed()
    {
        if (!EnterSendsMessages || IsEditing)
        {
            LogContact(); FocusRequested?.Invoke("call");
            return;
        }
        EnsureSession();
        bool hasCall = Entry.Callsign.Trim().Length != 0;
        if (!SearchAndPounce)
        {
            if (!hasCall) { Send("CQ"); return; }
            if (!IsReserved || !HasReceived) { Send("REPORT"); FocusRequested?.Invoke("received"); return; }
            // textul TU se pregateste cat QSO-ul e inca fixat ({CALL}), apoi se logheaza si se trimite
            string tu = RenderMacro(GetMacro(3), preview: false);
            LogContact();
            FocusRequested?.Invoke("call");
            Status = _host.TryTransmit(tu, allowAutoQsy: false) ? "QSO salvat, TU trimis." : "QSO salvat; TU nu a putut fi transmis.";
            return;
        }
        if (!hasCall) throw new InvalidOperationException("Completati indicativul statiei chemate.");
        if (!HasReceived) { Send("CQ"); FocusRequested?.Invoke("received"); return; }   // S&P: F1 = indicativul propriu
        if (!IsReserved) { Send("REPORT"); return; }                                     // schimbul tau
        LogContact(); FocusRequested?.Invoke("call");
    }

    public void RefreshPreview()
    {
        if (_updating) return;
        if (_session == null) return;
        if (string.IsNullOrWhiteSpace(Entry.Callsign) && !IsReserved && !IsEditing)
        { Preview = "Selectati un indicativ din decodor sau completati formularul."; return; }
        try
        {
            var candidate = BuildQso(_editing ?? Guid.NewGuid());
            if (_session.Rules.UsesSerialNumbers && candidate.Sent.Serial == null) candidate = candidate with { Sent = candidate.Sent with { Serial = _session.NextSerial } };
            var errors = _session.Rules.Validate(candidate, _session.OwnStation);
            if (!errors.IsEmpty) { Preview = "De verificat: " + string.Join("; ", errors.Select(e => e.Message)); return; }
            var existing = _session.Contacts.Where(q => q.Id != candidate.Id);
            var result = _session.Rules.Score(existing.Append(candidate), _session.OwnStation).Contacts.First(r => r.Qso.Id == candidate.Id);
            Preview = result.IsDupe ? "DUBLU — QSO-ul va ramane in jurnal, marcat dublu."
                : result.NewMultipliers.IsEmpty ? "Valid" : "Valid · multiplicator nou: " + string.Join(", ", result.NewMultipliers.Select(m => m.Key));
        }
        catch (Exception error) { Preview = error.Message; }
    }
    private void Refresh()
    {
        Contacts.Clear();
        if (_session != null)
        {
            var score = _session.Score();
            foreach (var item in score.Contacts.Reverse()) Contacts.Add(new(item.Qso, item.IsDupe, item.Points, item.NewMultipliers));
            Summary = $"{Contacts.Count} QSO · {score.Contacts.Count(q => q.IsDupe)} duble · {score.Multipliers} multiplicatori";
        }
        NotifyState(); RefreshPreview(); InvalidateCallStates();
    }
    private void NotifyState()
    {
        foreach (string property in new[] { nameof(HasSession), nameof(IsSetup), nameof(IsReserved), nameof(CanChangeCall), nameof(CanChangeSent), nameof(IsEditing), nameof(LogButtonText), nameof(SessionTitle), nameof(SerialText), nameof(SentReport), nameof(SentExchange), nameof(SentExchangeLabel), nameof(ShowSentExchange), nameof(EntryIsDupe) }) OnPropertyChanged(property);
        UpdateFields();
        CommandManager.InvalidateRequerySuggested();
    }
    public string ExportCabrillo()
    {
        EnsureSession(); if (!Flush()) throw new IOException("Salvarea sesiunii a esuat.");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in CabrilloHeaders.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) throw new ArgumentException("Antet Cabrillo invalid. Folositi CHEIE: valoare, cate unul pe linie.");
            string key = line[..colon].Trim().ToUpperInvariant(), value = line[(colon + 1)..].Trim();
            if (value.Length != 0 && !headers.TryAdd(key, value)) throw new ArgumentException("Antet Cabrillo repetat: " + key);
        }
        foreach (string key in new[] { "CATEGORY-OPERATOR", "CATEGORY-BAND", "CATEGORY-POWER", "CATEGORY-ASSISTED", "CATEGORY-TRANSMITTER" })
            if (!headers.ContainsKey(key)) throw new ArgumentException("Completati categoria in Antete Cabrillo: " + key);
        if (headers.TryGetValue("CATEGORY-MODE", out string? mode) && mode != "RTTY") throw new ArgumentException("Categoria de mod trebuie sa fie RTTY.");
        headers["CATEGORY-MODE"] = "RTTY";
        return CabrilloExporter.Export(_session!, headers);
    }
    public string ExportAdif() { EnsureSession(); if (!Flush()) throw new IOException("Salvarea sesiunii a esuat."); return ContestAdif.Export(_session!, _host.Station); }
}
