using System.Net.Sockets;
using RttyDecoder.Core.Fldigi;
using RttyDecoder.Core.Logging;
using RttyDecoder.Wpf;

namespace RttyDecoder.App;

/// <summary>
/// N1MM Logger+ (fereastra Digital Interface): RttyDecoder raspunde ca fldigi, prin XML-RPC pe portul 7362.
/// N1MM porneste "fldigi" din calea data in Configurer: acolo se pune fldigi.exe de langa RttyDecoder.exe,
/// care porneste RttyDecoder (sau il lasa pe cel deja pornit). Statia o tine RttyDecoder; N1MM o comanda
/// prin emulatorul CAT.
/// </summary>
public partial class MainWindow
{
    private FldigiServer? _fldigi;
    private FldigiApi? _fldigiApi;
    private FldigiJournal? _fldigiJournal;
    private bool _fldigiHooked;

    /// <summary>Pornit din fldigi.exe (N1MM): serverul merge si cu N1MM debifat in setari.</summary>
    private static bool StartedByLauncher => Environment.GetCommandLineArgs().Contains("--fldigi");

    private static int? LauncherPort()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--fldigi-port");
        return i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int p) && p is > 0 and < 65536 ? p : null;
    }

    /// <summary>Porneste serverul (daca e ales); intoarce textul pentru bara de jos ("" = nimic).</summary>
    private string StartFldigiServer()
    {
        StopFldigiServer();
        var l = _settings.Logger;
        if (l == null || (!l.N1mmOn && !StartedByLauncher)) return "";
        int port = LauncherPort() ?? l.N1mmPort;
        var api = new FldigiApi(new FldigiHost(_vm, Dispatcher));
        FldigiServer server;
        try
        {
            server = new FldigiServer(api, port);
        }
        catch (SocketException ex)
        {
            return $" Serverul fldigi (N1MM): portul {port} e ocupat - fldigi pornit? ({ex.SocketErrorCode})";
        }
        FldigiJournal? journal = null;
        try
        {
            journal = FldigiJournal.Create((_settings.Skimmer ?? new()).JournalFolderOrDefault(), DateTime.UtcNow);
            journal.Header($"Port {server.Port} (127.0.0.1); pornit {(StartedByLauncher ? "de fldigi.exe (N1MM)" : "din setari")}; linia de comanda: {string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}");
        }
        catch
        {
            // fara jurnal serverul merge oricum
        }
        server.Exchanged += x => journal?.Exchange(x);
        server.ClientChanged += c => journal?.Note(c);
        if (!_fldigiHooked)
        {
            // textul decodat si ecoul emisiei, aceleasi caractere ca in terminal
            _vm.TextAppended += t => _fldigiApi?.AppendRx(t);
            _vm.TxEcho += t => { if (_fldigiApi is { } a) foreach (char c in t) a.AppendTx(c); };
            _fldigiHooked = true;
        }
        _fldigi = server;
        _fldigiApi = api;
        _fldigiJournal = journal;
        return $" Server fldigi pentru N1MM pe portul {server.Port}.";
    }

    private void StopFldigiServer()
    {
        var server = _fldigi;
        var journal = _fldigiJournal;
        _fldigi = null;
        _fldigiApi = null;
        _fldigiJournal = null;
        server?.Dispose();
        journal?.Dispose();
    }

    /// <summary>Dupa Salveaza in setarile statiei: serverul reporneste daca s-a schimbat ceva la el.</summary>
    private void RestartFldigiServerIfChanged(LoggerSettings? before)
    {
        var now = _settings.Logger;
        if (before != null && before.N1mmOn == now.N1mmOn && before.N1mmPort == now.N1mmPort) return;
        string msg = StartFldigiServer();
        if (msg.Length > 0) _vm.Message += msg;
        else if (before is { N1mmOn: true }) _vm.Message += " Serverul fldigi oprit.";
    }
}
