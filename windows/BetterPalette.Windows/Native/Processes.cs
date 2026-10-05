// "Paste to Notepad": the name of the app that owns a window. Uses QueryFullProcessImageName with
// PROCESS_QUERY_LIMITED_INFORMATION, which also works for elevated processes (Process.MainModule
// would throw for those), then the exe's FileDescription.

using System.Diagnostics;

namespace BetterPalette.Native;

internal static class Processes
{
    /// <summary>A display name for the app behind `hwnd` ("Notepad", "Visual Studio Code"), or null.</summary>
    public static string? WindowAppName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return null;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        var path = ImagePath(pid);
        if (path == null) return null;
        var exe = Path.GetFileNameWithoutExtension(path);
        // Store apps run inside ApplicationFrameHost; their window title is the app's name ("Calculator").
        if (exe.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return WindowTitle(hwnd);
        if (exe.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return "File Explorer";
        try
        {
            var described = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            // Windows 11's Notepad describes itself as "Notepad.exe": a file name isn't a name ("Paste to Notepad.exe").
            if (described != null && described.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) described = described[..^4].TrimEnd();
            if (!string.IsNullOrEmpty(described) && described.Length <= 40) return described;
        }
        catch (FileNotFoundException) { }
        return exe;
    }

    /// <summary>The full exe path of process `pid`, or null (it exited, or it's protected).</summary>
    public static string? ImagePath(uint pid)
    {
        if (pid == 0) return null;
        var process = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            uint size = (uint)buffer.Length;
            return Win32.QueryFullProcessImageName(process, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally { Win32.CloseHandle(process); }
    }

    public static string? WindowTitle(IntPtr hwnd)
    {
        var buffer = new char[256];
        int n = Win32.GetWindowText(hwnd, buffer, buffer.Length);
        return n > 0 ? new string(buffer, 0, n) : null;
    }
}
