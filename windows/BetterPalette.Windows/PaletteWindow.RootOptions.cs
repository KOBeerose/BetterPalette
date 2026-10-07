// Root search options (gap §1 and §6; keys in Settings.RootOptions.cs):
//   - search sensitivity: RefreshRoot's filter (RootSensitivity.cs);
//   - compact window mode: only the search bar until you type. No animation: the window and Root just change height,
//     so showing the palette costs no more than before (less: a smaller window). ↓ or Ctrl+K on the empty search shows
//     the list without typing; it stays shown until you type, leave root search or close the palette;
//   - an app's own hotkey hides it when it's already the app in front (minimized, so Windows brings back the window
//     you were in before), instead of starting it again.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private bool compactApplied, compactPeek;
    private DateTime compactPeekAt;

    /// <summary>Refresh's hook: compact (only the search bar) while the root search is empty and the setting is on.</summary>
    private void ApplyCompact()
    {
        if (compactPeekAt < hiddenAt || Mode != Mode.Root || Query.Length > 0) compactPeek = false; // closing the palette ends it
        bool want = Settings.Data.CompactMode && Mode == Mode.Root && Query.Length == 0 && !compactPeek && !ActionsOpen;
        if (want != compactApplied) SetCompact(want);
    }

    private void SetCompact(bool on)
    {
        compactApplied = on;
        if (Root.Child is Grid grid && grid.RowDefinitions.Count == 3) grid.RowDefinitions[2].Height = new GridLength(on ? 0 : 40);
        ContentArea.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Footer.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Root.Height = on ? 66 : 480;
        Height = Math.Round((on ? 66 : 480) * scale);
    }

    /// <summary>ApplyScale's hook: a new size keeps the compact height.</summary>
    private void ReapplyCompact()
    {
        if (compactApplied) SetCompact(true);
    }

    /// <summary>HandleKey's hook while compact: ↓ (or PgDn) shows the list; Ctrl+K shows it and opens the actions.</summary>
    private bool CompactKey(Key key, ModifierKeys mods)
    {
        if (!compactApplied) return false;
        if (mods == ModifierKeys.None && key is Key.Down or Key.PageDown) { ShowCompactList(); return true; }
        if (mods == ModifierKeys.Control && key == Key.K) ShowCompactList();
        return false;
    }

    /// <summary>The list under the bar, its first row selected (the hidden list may have lost its selection).</summary>
    private void ShowCompactList()
    {
        compactPeek = true;
        compactPeekAt = DateTime.UtcNow;
        ApplyCompact();
        Results.ItemsSource = rows;
        if (Results.SelectedIndex < 0 && rows.Count > 0) { Select(0); SelectionChanged(); }
    }

    /// <summary>The self-test: "compact 66" or "full 480" (Root's height in layout units).</summary>
    internal string TestCompact => $"{(compactApplied ? "compact" : "full")} {Root.Height}";
    internal bool TestActionsOpen => ActionsOpen;
    internal bool TestHideAppIfFront(Hit app) => HideAppIfFront(app);

    // ---- An app's hotkey hides it when it's in front ------------------------------------------------------------

    /// <summary>The self-test's stand-ins for the window in front, what runs it, and minimizing it.</summary>
    internal IntPtr? TestForegroundWindow;
    internal Func<IntPtr, (string? Exe, string? Aumid)>? TestForegroundApp;
    internal Action<IntPtr>? TestMinimize;

    /// <summary>RunCommand's hook: true when `app` is the app in front and was minimized (then it isn't started again).</summary>
    private bool HideAppIfFront(Hit app)
    {
        if (!Settings.Data.AppHotkeyToggles || app.Kind != Kind.App) return false;
        var fg = TestForegroundWindow ?? Win32.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == hwnd) return false;
        var (exe, aumid) = TestForegroundApp?.Invoke(fg) ?? ForegroundApp(fg);
        if (!AppToggle.Matches(app.Action, exe, aumid, appTargets)) return false;
        var top = AppToggle.GetAncestor(fg, AppToggle.GA_ROOTOWNER);
        if (top == IntPtr.Zero) top = fg;
        if (TestMinimize != null) TestMinimize(top); else Win32.ShowWindow(top, AppToggle.SW_MINIMIZE);
        return true;
    }

    /// <summary>The exe and (for a packaged app) the AppUserModelID behind a window; a Store app's frame is looked through.</summary>
    private static (string? Exe, string? Aumid) ForegroundApp(IntPtr window)
    {
        Win32.GetWindowThreadProcessId(window, out uint pid);
        var path = Processes.ImagePath(pid);
        if (path != null && Path.GetFileNameWithoutExtension(path).Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            uint frame = pid, found = 0;
            Win32.EnumChildWindows(window, (child, _) =>
            {
                Win32.GetWindowThreadProcessId(child, out uint p);
                if (p == 0 || p == frame) return true;
                found = p;
                return false;
            }, IntPtr.Zero);
            if (found != 0) { pid = found; path = Processes.ImagePath(found); }
        }
        return (path, AppToggle.AppUserModelId(pid));
    }
}

/// <summary>Whether the app in front is the app a root entry opens.</summary>
internal static class AppToggle
{
    public const int GA_ROOTOWNER = 3, SW_MINIMIZE = 6;

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hwnd, int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, char[]? id);

    /// <summary>A packaged process's AppUserModelID ("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"), or null.</summary>
    public static string? AppUserModelId(uint pid)
    {
        if (pid == 0) return null;
        var process = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            uint length = 256;
            var buffer = new char[length];
            return GetApplicationUserModelId(process, ref length, buffer) == 0 && length > 1 ? new string(buffer, 0, (int)length - 1) : null;
        }
        finally { Win32.CloseHandle(process); }
    }

    /// <summary>A Store app by its AppUserModelID; an exe by its path; a Start Menu shortcut by the exe it points at.</summary>
    public static bool Matches(string action, string? exe, string? aumid, IReadOnlyDictionary<string, string> linkTargets)
    {
        if (action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
            return aumid != null && string.Equals(action[Providers.AppsFolderPrefix.Length..], aumid, StringComparison.OrdinalIgnoreCase);
        var target = action.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? action : linkTargets.GetValueOrDefault(action);
        return target != null && exe != null && string.Equals(target, exe, StringComparison.OrdinalIgnoreCase);
    }
}
