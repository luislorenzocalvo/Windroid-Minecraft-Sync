using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WMSync.Windows.Helpers;

/// <summary>
/// Enables Windows 10/11 dark native title bar, custom caption color, and subtle border color via DWM.
/// Degrades gracefully on older OS builds.
/// </summary>
public static class DarkTitleBarHelper
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;

    // COLORREF is 0x00BBGGRR
    private const int CaptionColorRef = 0x0017110D; // #0D1117
    private const int BorderColorRef = 0x0036271E;  // #1E2736

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void EnableDarkTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var useDark = 1;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
            {
                _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref useDark, sizeof(int));
            }

            var captionColor = CaptionColorRef;
            _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));

            var borderColor = BorderColorRef;
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(int));
        }
        catch
        {
            // Ignore on platforms where DWM attributes are unsupported.
        }
    }
}
