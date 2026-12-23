using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace RttyDecoder.App;

public partial class App : Application
{
    /// <summary>
    /// Oprirea de urgenta a emisiei (PTT si pinul FSK), pusa de fereastra principala odata cu statia. Chemata la o
    /// eroare netratata pe orice fir: procesul se inchide, dar statia nu trebuie sa ramana pe emisie (PTT-ul prin
    /// comanda CAT nu se opreste singur cand moare programul, ca liniile RTS/DTR).
    /// </summary>
    internal static Action? EmergencyStop { get; set; }

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            StopTransmitting();
            WriteCrash(e.ExceptionObject as Exception, "fir din fundal");
        };
        // o sarcina uitata cu eroare nu inchide programul, dar se noteaza
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteCrash(e.Exception, "sarcina neobservata");
            e.SetObserved();
        };
    }

    private static int _stopping;

    private static void StopTransmitting()
    {
        if (Interlocked.Exchange(ref _stopping, 1) == 1) return;
        try { EmergencyStop?.Invoke(); } catch { /* statia poate fi chiar cauza */ }
        Volatile.Write(ref _stopping, 0);
    }

    /// <summary>%APPDATA%\YO9VA\RttyDecoder\Erori\eroare_yyyyMMdd_HHmmss.txt (de trimis cand ceva nu merge).</summary>
    internal static string? WriteCrash(Exception? e, string where)
    {
        try
        {
            string folder = Path.Combine(AppSettings.Folder, "Erori");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, $"eroare_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}Z.txt");
            File.WriteAllText(path, $"RttyDecoder {Environment.GetCommandLineArgs().FirstOrDefault()}\n{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC, {where}\n\n{e}\n");
            return path;
        }
        catch
        {
            return null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
        // daca vreun fir nativ tine procesul in viata dupa iesire, executabilul ar ramane blocat
        ExitGuard.Arm(TimeSpan.FromSeconds(1.5), e.ApplicationExitCode);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // testul de fum din CI (--smoke): fara fereastra de mesaj, care l-ar bloca la nesfarsit
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--smoke");
        if (i >= 0)
        {
            try
            {
                if (i + 2 < args.Length) File.WriteAllText(args[i + 2], "[exception] " + e.Exception);
            }
            catch
            {
                // nimic de facut
            }
            e.Handled = true;
            Shutdown(3);
            return;
        }
        // eroare pe firul ferestrei: programul continua, dar o emisie in curs se opreste (starea ei e acum nesigura)
        StopTransmitting();
        string? file = WriteCrash(e.Exception, "firul ferestrei");
        MessageBox.Show(e.Exception.Message + "\n\nEmisia a fost oprita." + (file != null ? "\nDetalii: " + file : ""),
            "RTTY Decoder - eroare", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
