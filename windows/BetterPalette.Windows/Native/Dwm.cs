// DWM: cloaking (pre-created window shown without animation), dark title colours, rounded corners
// and the system backdrop (Mica / acrylic) on Windows 11 22H2+.

using System.Runtime.InteropServices;

namespace BetterPalette.Native;

internal static class Dwm
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWA_CLOAK = 13;
    private const int DWMWA_CLOAKED = 14;

    public enum Backdrop { Auto = 0, None = 1, Mica = 2, Acrylic = 3, Tabbed = 4 }

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    /// <summary>Windows 11 22H2 (build 22621) added DWMWA_SYSTEMBACKDROP_TYPE.</summary>
    public static bool SupportsBackdrop => Environment.OSVersion.Version.Build >= 22621;

    /// <summary>Windows 11 (build 22000) added rounded corners.</summary>
    public static bool SupportsCorners => Environment.OSVersion.Version.Build >= 22000;

    private static int Set(IntPtr hwnd, int attr, int value) => DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int));

    /// <summary>A dark (or light: the palette's light theme) frame, rounded corners and, where available, an acrylic
    /// backdrop behind the client area, tinted dark or light by the same flag. Returns true when the backdrop is active
    /// (the window then keeps a translucent background).</summary>
    public static bool Apply(IntPtr hwnd, Backdrop backdrop, bool dark = true, int border = 0x00303030)
    {
        Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, dark ? 1 : 0);
        if (SupportsCorners)
        {
            Set(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, 2); // DWMWCP_ROUND
            Set(hwnd, DWMWA_BORDER_COLOR, border); // COLORREF 0x00BBGGRR: a quiet grey edge
        }
        if (!SupportsBackdrop || backdrop == Backdrop.None) return false;
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        return Set(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, (int)backdrop) == 0;
    }

    /// <summary>A normal app window (Settings): Mica behind the whole window, light or dark caption buttons to
    /// match the system theme, the system's own border. Returns true when Mica is active.</summary>
    public static bool ApplyMica(IntPtr hwnd, bool dark)
    {
        Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, dark ? 1 : 0);
        if (!SupportsBackdrop) return false;
        // No caption colour: with "Show accent colour on title bars" on, DWM would paint an accent strip
        // over the Mica behind our own title row.
        Set(hwnd, DWMWA_CAPTION_COLOR, unchecked((int)0xFFFFFFFE)); // DWMWA_COLOR_NONE
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        return Set(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, (int)Backdrop.Mica) == 0;
    }

    /// <summary>Whether apps are in dark mode (Settings → Personalization → Colors → "Choose your app mode").</summary>
    public static bool AppsUseDarkTheme()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    public static bool Cloak(IntPtr hwnd, bool cloak) => Set(hwnd, DWMWA_CLOAK, cloak ? 1 : 0) == 0;

    public static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int value, sizeof(int)) == 0 && value != 0;

    /// <summary>DWM_CLOAKED_APP (an app cloaked itself: preloaded Store frames), _SHELL (the shell did: another
    /// virtual desktop, among others), _INHERITED (its owner is cloaked).</summary>
    public const int CloakedApp = 1, CloakedShell = 2, CloakedInherited = 4;

    /// <summary>0 when shown, else one of the Cloaked* values.</summary>
    public static int CloakState(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int value, sizeof(int)) == 0 ? value : 0;

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out Win32.RECT value, int size);

    /// <summary>The frame you see, in physical pixels: GetWindowRect minus the invisible resize borders
    /// (about 7 px left, right and bottom on Windows 10 and 11).</summary>
    public static bool ExtendedFrame(IntPtr hwnd, out Win32.RECT frame) =>
        DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out frame, Marshal.SizeOf<Win32.RECT>()) == 0 && frame.Width > 0 && frame.Height > 0;
}
