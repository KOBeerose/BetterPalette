// System commands (Raycast's "System" set, the Windows subset of macos/Sources/SystemCommands.swift).
// Restart, shut down and sign out ask first, as loginwindow does on the Mac; emptying the
// recycle bin shows Explorer's own confirmation.

using System.Diagnostics;
using System.Windows;
using BetterPalette.Native;

namespace BetterPalette;

internal static class SystemCommands
{
    public sealed record Command(string Id, string Title, string Keywords, string Glyph);

    public static readonly Command[] All =
    {
        new("lock", "Lock Screen", "lock away computer", "\uE72E"),
        new("sleep", "Sleep", "suspend standby", "\uE708"),
        new("emptybin", "Empty Recycle Bin", "trash bin delete recycle", "\uE74D"),
        new("quitall", "Quit All Applications", "close all apps exit", "\uE8BB"),
        new("quitothers", "Quit All Except Frontmost", "close other apps exit hide others", "\uE8BB"),
        new("signout", "Sign Out", "log out logoff logout", "\uE748"),
        new("restart", "Restart", "reboot", "\uE777"),
        new("shutdown", "Shut Down", "power off turn off", "\uE7E8"),
    };

    /// <summary>Runs `id`; returns a message for the HUD when something went wrong (or, for Quit All, what it did).
    /// `front` is the window the palette was opened over ("Quit All Except Frontmost" keeps its app).</summary>
    public static string? Run(string id, IntPtr front = default)
    {
        switch (id)
        {
            case "quitall":
            case "quitothers":
                // Graceful, as on the Mac: WM_CLOSE to each app's windows, so they still ask about unsaved work.
                return AppWindows.QuitAll(exceptFront: id == "quitothers", front);
            case "lock":
                return Win32.LockWorkStation() ? null : "Couldn't lock the screen";
            case "sleep":
                return Win32.SetSuspendState(false, false, false) ? null : "Sleep isn't available on this PC";
            case "emptybin":
                int hr = Win32.SHEmptyRecycleBin(IntPtr.Zero, null, 0);
                // S_OK, or E_UNEXPECTED/0x8000FFFF when it was already empty, or cancelled by the user.
                return hr == 0 || hr == unchecked((int)0x8000FFFF) ? null : $"Couldn't empty the recycle bin (0x{hr:X8})";
            case "signout":
                if (!Confirm("Sign out of Windows now?")) return null;
                return Win32.ExitWindowsEx(Win32.EWX_LOGOFF, 0) ? null : "Couldn't sign out";
            case "restart":
                if (!Confirm("Restart the PC now?")) return null;
                return Shutdown("/r /t 0");
            case "shutdown":
                if (!Confirm("Shut down the PC now?")) return null;
                return Shutdown("/s /t 0");
            default:
                return "Unknown system command";
        }
    }

    private static bool Confirm(string question) =>
        MessageBox.Show(question, "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    private static string? Shutdown(string args)
    {
        try
        {
            var shutdown = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
            Process.Start(new ProcessStartInfo(shutdown, args) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            return null;
        }
        catch (System.ComponentModel.Win32Exception e) { return e.Message; }
    }
}
