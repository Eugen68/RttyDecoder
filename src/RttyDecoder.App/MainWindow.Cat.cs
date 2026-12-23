using System.Windows;
using HamRig;
using RttyDecoder.Core.Logging;

namespace RttyDecoder.App;

/// <summary>
/// Emulatorul CAT pentru N1MM: un FTDX10 pe capatul nostru al perechii virtuale (com0com). RttyDecoder ramane
/// singurul legat la statia reala; emulatorul porneste dupa statie si se opreste odata cu ea.
/// </summary>
public partial class MainWindow
{
    private Ftdx10CatEmulator? _catEmulator;
    private CatJournal? _catJournal;
    private Action<RigState>? _catRigHandler;

    /// <summary>Porneste emulatorul (daca e ales); intoarce textul pentru mesajul din bara de jos ("" = nimic).</summary>
    private string StartCatEmulator()
    {
        StopCatEmulator();
        var l = _settings.Logger;
        if (_rig is not { } rig || l == null || !l.N1mmOn || !l.CatEmulatorOn || string.IsNullOrWhiteSpace(l.CatEmulatorPort)) return "";
        Ftdx10CatEmulator emu;
        try
        {
            emu = new Ftdx10CatEmulator(rig, l.CatEmulatorPort);
        }
        catch (Exception ex)
        {
            return " Emulatorul CAT: " + ex.Message + " (com0com instalat? Setari > Statia mea si loggere)";
        }
        CatJournal? journal = null;
        try
        {
            journal = CatJournal.Create((_settings.Skimmer ?? new()).JournalFolderOrDefault(), DateTime.UtcNow);
            journal.Header($"Port emulat: {emu.PortName} (FTDX10, ID {Ftdx10CatEmulator.RadioId}); statia reala: {rig.Description}");
        }
        catch
        {
            // fara jurnal emulatorul merge oricum
        }
        emu.Exchanged += x => journal?.Exchange(x.Utc, x.Command, x.Reply, x.Known, x.Note);
        // si ce raporteaza statia reala: daca N1MM ramane pe loc, se vede daca a stat statia (OmniRig) sau programul
        RigState? lastRig = null;
        void OnRig(RigState st)
        {
            var prev = lastRig;
            lastRig = st;
            if (journal == null || (prev != null && prev.FrequencyHz == st.FrequencyHz && prev.Mode == st.Mode && prev.Connected == st.Connected
                                    && prev.StatusText == st.StatusText && prev.Split == st.Split)) return;
            journal.Note($"statia: {st.FrequencyHz} Hz {st.Mode}{(st.Split ? " split" : "")} - {st.StatusText}");
        }
        rig.StateChanged += OnRig;
        OnRig(rig.State);
        _catRigHandler = OnRig;
        emu.Failed += ex =>
        {
            journal?.Note("eroare port: " + ex.Message);
            Dispatcher.BeginInvoke(() => _vm.Message = $"Emulatorul CAT ({emu.PortName}): {ex.Message}");
        };
        // N1MM a lasat emisia pornita (blocat, port pierdut) sau emulatorul s-a oprit in emisie: PTT oprit de emulator
        emu.PttReleased += why => Dispatcher.BeginInvoke(() => _vm.Message = "Emulatorul CAT: emisia pornita de N1MM a fost oprita - " + why + ".");
        _catEmulator = emu;
        _catJournal = journal;
        return $" Emulator CAT FTDX10 pe {emu.PortName}.";
    }

    private void StopCatEmulator()
    {
        var emu = _catEmulator;
        var journal = _catJournal;
        _catEmulator = null;
        _catJournal = null;
        if (_catRigHandler != null && _rig != null) _rig.StateChanged -= _catRigHandler;
        _catRigHandler = null;
        emu?.Dispose();
        journal?.Dispose();
    }

    /// <summary>Dupa Salveaza in setarile statiei: emulatorul reporneste daca s-a schimbat ceva la el.</summary>
    private void RestartCatEmulatorIfChanged(LoggerSettings? before)
    {
        var now = _settings.Logger;
        bool was = before is { N1mmOn: true, CatEmulatorOn: true };
        bool will = now is { N1mmOn: true, CatEmulatorOn: true };
        if (was == will && (!will || string.Equals(before!.CatEmulatorPort, now!.CatEmulatorPort, StringComparison.OrdinalIgnoreCase))) return;
        string msg = StartCatEmulator();
        if (msg.Length > 0) _vm.Message += msg;
        else if (was) _vm.Message += " Emulatorul CAT oprit.";
    }

    /// <summary>Porturile statiei (CAT, manipulare): emulatorul nu poate sta pe ele.</summary>
    private IReadOnlyCollection<string> RigPorts()
    {
        var r = _settings.Rig;
        return r == null ? Array.Empty<string>() : new[] { r.CatPort, r.KeyPort }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!).ToArray();
    }

    private static IReadOnlyList<string> ComPorts()
    {
        try
        {
            return System.IO.Ports.SerialPort.GetPortNames().Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
