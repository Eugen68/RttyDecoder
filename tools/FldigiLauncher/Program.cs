using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace FldigiLauncher;

/// <summary>
/// Locul lui fldigi pentru N1MM Logger+. Porneste RttyDecoder.exe din acelasi folder cu "--fldigi" (serverul
/// XML-RPC porneste si cu N1MM debifat in setari) sau, daca ruleaza deja, ii aduce fereastra in fata. Ramane
/// pornit cat ruleaza RttyDecoder: N1MM vede "fldigi" pornit. Daca N1MM il inchide, RttyDecoder ramane deschis.
/// </summary>
internal static partial class Program
{
    private const int DefaultPort = 7362;

    [STAThread]
    private static int Main(string[] args)
    {
        int port = PortFrom(args) ?? DefaultPort;
        var running = Process.GetProcessesByName("RttyDecoder").FirstOrDefault();
        if (running != null)
        {
            BringToFront(running);
            if (!WaitForPort(port, TimeSpan.FromSeconds(3)))
                Message($"RTTY Decoder ruleaza, dar nu raspunde ca fldigi pe portul {port}.\n\n" +
                        "Bifeaza N1MM Logger+ in Setari > Statia mea si loggere (portul fldigi " + port + "), apoi Salveaza.");
            running.WaitForExit();
            return 0;
        }
        string exe = Path.Combine(AppContext.BaseDirectory, "RttyDecoder.exe");
        if (!File.Exists(exe))
        {
            Message("Nu gasesc RttyDecoder.exe langa fldigi.exe:\n" + exe + "\n\nPune fldigi.exe in folderul lui RTTY Decoder.");
            return 2;
        }
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        psi.ArgumentList.Add("--fldigi");
        if (port != DefaultPort)
        {
            psi.ArgumentList.Add("--fldigi-port");
            psi.ArgumentList.Add(port.ToString());
        }
        // argumentele primite de la N1MM ajung in jurnalul serverului (linia de comanda)
        if (args.Length > 0)
        {
            psi.ArgumentList.Add("--fldigi-args");
            foreach (var a in args) psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi);
        p?.WaitForExit();
        return 0;
    }

    /// <summary>fldigi: --xmlrpc-server-port N (sau --xmlrpc-server-port=N).</summary>
    private static int? PortFrom(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string? v = null;
            if (a.StartsWith("--xmlrpc-server-port=", StringComparison.OrdinalIgnoreCase)) v = a[(a.IndexOf('=') + 1)..];
            else if (a.Equals("--xmlrpc-server-port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) v = args[i + 1];
            if (v != null && int.TryParse(v, out int p) && p is > 0 and < 65536) return p;
        }
        return null;
    }

    private static bool WaitForPort(int port, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            try
            {
                using var c = new TcpClient();
                c.Connect("127.0.0.1", port);
                return true;
            }
            catch (SocketException)
            {
                if (DateTime.UtcNow > until) return false;
                Thread.Sleep(250);
            }
        }
    }

    private static void BringToFront(Process p)
    {
        IntPtr h = p.MainWindowHandle;
        if (h == IntPtr.Zero) return;
        if (IsIconic(h)) ShowWindow(h, 9);   // SW_RESTORE
        SetForegroundWindow(h);
    }

    private static void Message(string text) => MessageBoxW(IntPtr.Zero, text, "fldigi (RTTY Decoder)", 0x30);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr hWnd);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
