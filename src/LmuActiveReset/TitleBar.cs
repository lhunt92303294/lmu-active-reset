// LMU Active Reset - (c) 2026 anonymous developer.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace LmuActiveReset;

/// <summary>
/// v0.20.1: the window's title bar follows the app's theme (dark or light) instead of Windows' white bar. Uses the DWM
/// attributes of Windows 10 (dark mode) and Windows 11 (caption and text colour); where Windows doesn't know them nothing
/// changes.
/// </summary>
internal static class TitleBar
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const int DarkMode = 20, DarkModeOld = 19, CaptionColour = 35, TextColour = 36;
    private static string _theme = "dark";
    private static Window? _window;

    public static void Attach(Window w) { _window = w; Apply(); }

    public static void SetTheme(string theme)
    {
        _theme = theme == "light" ? "light" : "dark";
        Application.Current?.Dispatcher.BeginInvoke(Apply);
    }

    private static void Apply()
    {
        var w = _window;
        if (w == null) return;
        try
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            bool dark = _theme != "light";
            int on = dark ? 1 : 0;
            if (DwmSetWindowAttribute(h, DarkMode, ref on, sizeof(int)) != 0) DwmSetWindowAttribute(h, DarkModeOld, ref on, sizeof(int));
            int caption = dark ? 0x00130E0A : 0x00F4EFEA;        // COLORREF (0x00BBGGRR) of the page's #0a0e13 / #eaeff4
            int text = dark ? 0x00F5EDE6 : 0x002A170F;           // #e6edf5 / #0f172a
            DwmSetWindowAttribute(h, CaptionColour, ref caption, sizeof(int));
            DwmSetWindowAttribute(h, TextColour, ref text, sizeof(int));
            w.Background = new SolidColorBrush(dark ? Color.FromRgb(0x0a, 0x0e, 0x13) : Color.FromRgb(0xf3, 0xf6, 0xf9));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }
}
