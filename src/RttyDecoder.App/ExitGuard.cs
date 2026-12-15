using System.Runtime.InteropServices;
using System.Threading;

namespace RttyDecoder.App;

/// <summary>
/// Garanteaza ca procesul se termina dupa inchiderea ferestrei principale. Drivere/biblioteci native
/// (SDRplay API, COM OmniRig, WASAPI, ONNX Runtime) pot tine procesul in viata dupa ce fereastra a disparut,
/// iar executabilul ramane blocat (nu poate fi sters/inlocuit). Daca procesul mai traieste dupa termen,
/// este terminat fortat - setarile si jurnalul de concurs sunt deja salvate in acel moment.
/// </summary>
internal static class ExitGuard
{
    /// <summary>Porneste un fir care termina procesul dupa <paramref name="delay"/>.</summary>
    public static void Arm(TimeSpan delay, int exitCode)
    {
        var t = new Thread(() =>
        {
            Thread.Sleep(delay);
            Terminate(exitCode);
        })
        { IsBackground = true, Name = "Exit guard" };
        t.Start();
    }

    private static void Terminate(int exitCode)
    {
        try
        {
            if (OperatingSystem.IsWindows()) TerminateProcess(GetCurrentProcess(), (uint)exitCode);
        }
        catch
        {
            // varianta de rezerva mai jos
        }
        Environment.Exit(exitCode);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
