using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RttyDecoder.App;

/// <summary>
/// Contest si Skimmer sunt ferestre independente (fara Owner): fiecare se minimizeaza singura,
/// iar minimizarea decodorului nu le ascunde. "Deasupra decodorului" e pastrat altfel: cand decodorul
/// vine in fata, ferestrele bifate sunt aduse peste el, fara sa li se dea focusul.
/// </summary>
public partial class MainWindow
{
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        // dupa ce Windows a terminat de adus decodorul in fata
        Dispatcher.BeginInvoke(KeepToolWindowsAbove, DispatcherPriority.Input);
    }

    private void KeepToolWindowsAbove()
    {
        if (_contestWindow?.KeepAboveDecoder == true) BringAboveWithoutFocus(_contestWindow);
        if (_skimmerWindow?.KeepAboveDecoder == true) BringAboveWithoutFocus(_skimmerWindow);
    }

    private static void BringAboveWithoutFocus(Window window)
    {
        if (!window.IsVisible || window.WindowState == WindowState.Minimized) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero) SetWindowPos(handle, IntPtr.Zero /* HWND_TOP */, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
    }

    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoActivate = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
}
