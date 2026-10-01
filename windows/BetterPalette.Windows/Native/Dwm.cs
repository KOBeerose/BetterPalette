// DWM: cloaking (pre-created window shown without animation), dark title colours, rounded corners
// and the system backdrop (Mica / acrylic) on Windows 11 22H2+.

using System.Runtime.InteropServices;

namespace BetterPalette.Native;

internal static class Dwm
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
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

    /// <summary>Dark frame, rounded corners and, where available, an acrylic backdrop behind the client area.
    /// Returns true when the backdrop is active (the window then keeps a translucent background).</summary>
    public static bool Apply(IntPtr hwnd, Backdrop backdrop)
    {
        Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
        if (SupportsCorners)
        {
            Set(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, 2); // DWMWCP_ROUND
            Set(hwnd, DWMWA_BORDER_COLOR, unchecked((int)0x00303030)); // COLORREF 0x00BBGGRR: a quiet grey edge
        }
        if (!SupportsBackdrop || backdrop == Backdrop.None) return false;
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        return Set(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, (int)backdrop) == 0;
    }

    public static bool Cloak(IntPtr hwnd, bool cloak) => Set(hwnd, DWMWA_CLOAK, cloak ? 1 : 0) == 0;

    public static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int value, sizeof(int)) == 0 && value != 0;
}
