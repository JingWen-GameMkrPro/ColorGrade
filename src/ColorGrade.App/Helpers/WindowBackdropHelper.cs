using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ColorGrade.App.Helpers;

public static class WindowBackdropHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;

    private const int DwmcpRound = 2;
    private const int DwmSbMainWindow = 2; // Mica

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attr,
        ref int attrValue,
        int attrSize);

    public static void ApplyDarkGlassFrame(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            try
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;

                int useDarkMode = 1;
                _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDarkMode, sizeof(int));

                int cornerPref = DwmcpRound;
                _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));

                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
                {
                    int backdropType = DwmSbMainWindow;
                    _ = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdropType, sizeof(int));
                }
            }
            catch
            {
                // Safely ignore on Windows versions without these DWM attributes.
            }
        };
    }
}
