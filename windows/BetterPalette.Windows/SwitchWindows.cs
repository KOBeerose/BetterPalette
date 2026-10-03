// Switch Windows and Running Applications: the Windows side of macos/Sources/SwitchWindows.swift and
// MenuItems.swift's RunningApps. Search by window title or app name; ↵ brings the window forward (restoring it
// if minimized, switching virtual desktop if it's on another one); Ctrl+K minimizes, maximizes, closes, quits.
//
// - The list is Alt+Tab's, filtered as PowerToys' Window Walker does (Include, below): EnumWindows in z-order
//   (front to back), visible app windows only, and cloaked ones only when the shell hid them on another
//   virtual desktop (IVirtualDesktopManager says which).
// - Enumeration runs on the thread pool, one pass at a time: one EnumWindows plus a few cheap calls per window,
//   and process names and descriptions are cached by exe. Nothing that could block on a hung app (GetWindowText
//   on another process's window reads the cached caption, it sends no message).
// - The last list is kept and shown at once on the next open while a fresh one loads, as on the Mac.
// - Search is the Mac's (every word in the title or the app name, word starts first), not a CoreIndex: the list
//   changes on every open and the core's indexes can't be freed (CoreIndex.cs), and a hundred windows take
//   microseconds to scan.
// - Actions never block on the other app: ShowWindowAsync and PostMessage(WM_CLOSE). Quitting is graceful (the
//   close button's message, so apps ask about unsaved work); Force Quit asks first, then kills the process.

using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed record SwitchWindow(IntPtr Handle, uint ProcessId, string App, string ExePath, string Title)
{
    public bool Minimized { get; init; }
    public bool Maximized { get; init; }
    public bool OtherDesktop { get; init; }
    /// <summary>Z-order position (EnumWindows order): 0 is the front window.</summary>
    public int Order { get; init; } = int.MaxValue;
    /// <summary>A Store app's frame (ApplicationFrameHost) whose app process couldn't be found (it's minimized):
    /// it's told apart by its window, never by its process.</summary>
    public bool UnresolvedFrame { get; init; }

    public string DisplayTitle => Title.Length == 0 ? App : Title;
    public string Status => Minimized ? "Minimized" : OtherDesktop ? "Other Desktop" : Maximized ? "Maximized" : "";
    /// <summary>0 the current desktop, 1 minimized, 2 other desktops.</summary>
    public int Group => OtherDesktop ? 2 : Minimized ? 1 : 0;
    public static readonly string[] GroupNames = { "Current Desktop", "Minimized", "Other Desktops" };

    public string Action => "winid:" + Handle.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>What Running Applications groups by: the exe (any case), or the window for an unresolved Store frame.</summary>
    public string AppKey => UnresolvedFrame ? Action : ExePath.ToLowerInvariant();
}

/// <summary>An app with windows, for Running Applications.</summary>
internal sealed record RunningApp(string Key, string Name, string ExePath, IReadOnlyList<SwitchWindow> Windows)
{
    public string Action => "run:" + Key;
    public string ProcessName => Path.GetFileNameWithoutExtension(ExePath);
    public bool AllMinimized => Windows.All(w => w.Minimized);
}

/// <summary>What the window filter looks at, read once per window (made-up ones in the self-test).</summary>
internal readonly record struct WindowFacts(bool Visible, bool HasOwner, long ExStyle, string ClassName, int TitleLength,
    int Cloak, bool? OnCurrentDesktop, bool TaskListDeleted, bool Ours);

internal enum WindowPlace { Skip, Here, OtherDesktop }

internal static class SwitchWindows
{
    // ---- Pure: filter, order, search, grouping ------------------------------------------------------

    /// <summary>Alt+Tab's rule as PowerToys' Window Walker applies it (.examples/powertoys/src/modules/cmdpal/ext/
    /// Microsoft.CmdPal.Ext.WindowWalker/Components/OpenWindows.cs:111-127): visible; an app window (WS_EX_APPWINDOW),
    /// or an unowned window that is neither a tool window nor no-activate; not dropped from the taskbar
    /// (ITaskList_Deleted); not a CoreWindow (a Store app's content inside its frame) or the shell's desktop and
    /// taskbar; and not cloaked, unless the shell cloaked it because it's on another virtual desktop (Window.cs:277-292).
    /// Untitled windows are left out too, as Quit All does: they're almost always invisible helpers.</summary>
    public static WindowPlace Include(in WindowFacts f)
    {
        if (!f.Visible || f.Ours || f.TaskListDeleted || f.TitleLength == 0) return WindowPlace.Skip;
        bool appWindow = (f.ExStyle & Win32.WS_EX_APPWINDOW) != 0;
        if (!appWindow && (f.HasOwner || (f.ExStyle & (Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE)) != 0)) return WindowPlace.Skip;
        if (f.ClassName is "Windows.UI.Core.CoreWindow" or "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return WindowPlace.Skip;
        if (f.Cloak == 0) return WindowPlace.Here;
        return f.Cloak == Dwm.CloakedShell && f.OnCurrentDesktop == false ? WindowPlace.OtherDesktop : WindowPlace.Skip;
    }

    /// <summary>Current desktop first, front to back; then minimized ones; then other desktops (each by app, then title).</summary>
    public static List<SwitchWindow> Sorted(IEnumerable<SwitchWindow> list) =>
        list.OrderBy(w => w.Group).ThenBy(w => w.Order)
            .ThenBy(w => w.App, StringComparer.CurrentCultureIgnoreCase).ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Every word must be in the title or the app name. Groups stay in order; inside one, matches at a word
    /// start rank above ones inside a word, then the front-to-back order (the Mac's search).</summary>
    public static List<SwitchWindow> Search(IReadOnlyList<SwitchWindow> list, string query)
    {
        var words = query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return list.ToList();
        int? Score(SwitchWindow w)
        {
            var text = (w.Title + " " + w.App).ToLowerInvariant();
            int total = 0;
            foreach (var word in words)
            {
                int at = text.IndexOf(word, StringComparison.Ordinal);
                if (at < 0) return null;
                if (at > 0 && char.IsLetter(text[at - 1])) total++;
            }
            if (w.App.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) || w.Title.StartsWith(words[0], StringComparison.OrdinalIgnoreCase)) total--;
            return total;
        }
        return list.Select((w, i) => (w, i, score: Score(w)))
            .Where(x => x.score != null)
            .OrderBy(x => x.w.Group).ThenBy(x => x.score).ThenBy(x => x.i)
            .Select(x => x.w).ToList();
    }

    /// <summary>Running Applications: one entry per app, by name (the Mac's order); its windows front to back.</summary>
    public static List<RunningApp> Apps(IEnumerable<SwitchWindow> windows) =>
        windows.GroupBy(w => w.AppKey)
            .Select(g => new RunningApp(g.Key, g.First().App, g.First().ExePath, g.OrderBy(w => w.Order).ToList()))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    // ---- State (UI thread) ----------------------------------------------------------------------

    /// <summary>The last enumeration, sorted.</summary>
    public static List<SwitchWindow> Cached { get; private set; } = new();
    public static bool LoadedOnce { get; private set; }
    private static bool loading, again, frozen;

    /// <summary>Enumerates again off the UI thread; `changed` runs on the UI thread when the list changed (or loaded
    /// the first time). A request while one is running is folded into one more pass after it.</summary>
    public static void Reload(Dispatcher ui, Action changed, int delayMs = 0)
    {
        if (frozen) return;
        if (loading) { again = true; return; }
        loading = true;
        Task.Run(async () =>
        {
            if (delayMs > 0) await Task.Delay(delayMs).ConfigureAwait(false);
            return Sorted(Enumerate());
        }).ContinueWith(t => ui.BeginInvoke(() =>
        {
            loading = false;
            _ = t.Exception; // observed: a failed pass just keeps the last list
            if (t.IsCompletedSuccessfully)
            {
                bool differs = !LoadedOnce || !t.Result.SequenceEqual(Cached);
                Cached = t.Result;
                LoadedOnce = true;
                if (differs) changed();
            }
            if (again) { again = false; Reload(ui, changed); }
        }), TaskScheduler.Default);
    }

    /// <summary>For the self-test: show a made-up list from now on (nothing is enumerated or touched).</summary>
    public static void UseForTest(List<SwitchWindow> fake)
    {
        frozen = true;
        Cached = Sorted(fake);
        LoadedOnce = true;
    }

    public static SwitchWindow? Find(string action) => Cached.FirstOrDefault(w => w.Action == action);

    // ---- Enumeration (thread pool) ----------------------------------------------------------------

    private static readonly object enumerating = new();
    /// <summary>exe path → display name ("Visual Studio Code"): FileVersionInfo reads the exe once per run.</summary>
    private static readonly Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
    private const string FrameHost = "ApplicationFrameHost";

    /// <summary>Every switchable window, in z-order. Reads only; safe on any thread.</summary>
    public static List<SwitchWindow> Enumerate()
    {
        lock (enumerating)
        {
            var me = (uint)Environment.ProcessId;
            var output = new List<SwitchWindow>();
            var paths = new Dictionary<uint, string?>();
            var cls = new char[256];
            using var desktops = new VirtualDesktops();
            int z = 0;
            Win32.EnumWindows((hwnd, _) =>
            {
                int order = z++;
                if (!Win32.IsWindowVisible(hwnd)) return true;
                Win32.GetWindowThreadProcessId(hwnd, out uint pid);
                int n = Win32.GetClassName(hwnd, cls, cls.Length);
                int cloak = Dwm.CloakState(hwnd);
                var facts = new WindowFacts(
                    Visible: true,
                    HasOwner: Win32.GetWindow(hwnd, Win32.GW_OWNER) != IntPtr.Zero,
                    ExStyle: Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64(),
                    ClassName: new string(cls, 0, Math.Max(0, n)),
                    TitleLength: Win32.GetWindowTextLength(hwnd),
                    Cloak: cloak,
                    OnCurrentDesktop: cloak == Dwm.CloakedShell ? desktops.IsOnCurrentDesktop(hwnd) : true,
                    TaskListDeleted: Win32.GetProp(hwnd, "ITaskList_Deleted") != IntPtr.Zero,
                    Ours: pid == me);
                var place = Include(facts);
                if (place == WindowPlace.Skip) return true;
                if (!paths.TryGetValue(pid, out var path)) paths[pid] = path = Processes.ImagePath(pid);
                if (path == null) return true; // protected, or gone
                var title = Title(hwnd, facts.TitleLength);
                bool unresolved = false;
                // A Store app's window belongs to ApplicationFrameHost; its content (a child window) to the app itself
                // (.examples/powertoys/src/modules/cmdpal/ext/Microsoft.CmdPal.Ext.WindowWalker/Components/Window.cs:362-390).
                if (Path.GetFileNameWithoutExtension(path).Equals(FrameHost, StringComparison.OrdinalIgnoreCase))
                {
                    if (StoreAppProcess(hwnd, pid) is { } app && Processes.ImagePath(app) is { } appPath) { pid = app; path = appPath; }
                    else unresolved = true; // minimized: the content window is parked elsewhere
                }
                output.Add(new SwitchWindow(hwnd, pid, unresolved ? title : AppName(path), path, title)
                {
                    Minimized = Win32.IsIconic(hwnd),
                    Maximized = Win32.IsZoomed(hwnd),
                    OtherDesktop = place == WindowPlace.OtherDesktop,
                    Order = order,
                    UnresolvedFrame = unresolved,
                });
                return true;
            }, IntPtr.Zero);
            return output;
        }
    }

    private static string Title(IntPtr hwnd, int length)
    {
        var buffer = new char[Math.Clamp(length + 1, 2, 1024)];
        int n = Win32.GetWindowText(hwnd, buffer, buffer.Length);
        return n > 0 ? new string(buffer, 0, n) : "";
    }

    /// <summary>The process behind a Store app's frame: the first child window owned by another process.</summary>
    private static uint? StoreAppProcess(IntPtr frame, uint framePid)
    {
        uint found = 0;
        Win32.EnumChildWindows(frame, (child, _) =>
        {
            Win32.GetWindowThreadProcessId(child, out uint pid);
            if (pid == 0 || pid == framePid) return true;
            found = pid;
            return false;
        }, IntPtr.Zero);
        return found == 0 ? null : found;
    }

    /// <summary>"File Explorer", the exe's description ("Visual Studio Code"), else its file name.</summary>
    private static string AppName(string path)
    {
        if (names.TryGetValue(path, out var name)) return name;
        var exe = Path.GetFileNameWithoutExtension(path);
        name = exe;
        if (exe.Equals("explorer", StringComparison.OrdinalIgnoreCase)) name = "File Explorer";
        else
        {
            try
            {
                var described = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
                if (!string.IsNullOrEmpty(described) && described.Length <= 40) name = described;
            }
            catch (FileNotFoundException) { }
        }
        names[path] = name;
        return name;
    }

    // ---- Actions (UI thread) --------------------------------------------------------------------

    /// <summary>Brings `w` to the front: restored if minimized; Windows switches to its virtual desktop by itself.
    /// Called while the palette still has the foreground, so SetForegroundWindow is allowed.</summary>
    public static string? Focus(SwitchWindow w)
    {
        if (!Win32.IsWindow(w.Handle)) return "That window is gone";
        if (Win32.IsHungAppWindow(w.Handle)) return $"{w.App} isn't responding";
        if (Win32.IsIconic(w.Handle)) Win32.ShowWindow(w.Handle, Win32.SW_RESTORE);
        Win32.ForceForeground(w.Handle);
        return null;
    }

    /// <summary>Neither way activates anything, so the palette keeps the focus (SW_MINIMIZE would activate the next window).</summary>
    public static void Minimize(SwitchWindow w, bool minimize) =>
        Win32.ShowWindowAsync(w.Handle, minimize ? Win32.SW_SHOWMINNOACTIVE : Win32.SW_SHOWNOACTIVATE);

    /// <summary>Maximized ↔ restored, then to the front (the Mac's Toggle Fullscreen leaves the palette too).</summary>
    public static string? ToggleMaximize(SwitchWindow w)
    {
        if (Focus(w) is { } problem) return problem;
        Win32.ShowWindowAsync(w.Handle, Win32.IsZoomed(w.Handle) ? Win32.SW_RESTORE : Win32.SW_MAXIMIZE);
        return null;
    }

    /// <summary>The close button's message: the app may still ask about unsaved work.</summary>
    public static string? Close(IEnumerable<SwitchWindow> windows)
    {
        var list = windows.ToList();
        int refused = list.Count(w => !Win32.PostMessage(w.Handle, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero));
        return refused == 0 ? null : $"{refused} window{(refused == 1 ? "" : "s")} refused: run as administrator?";
    }

    /// <summary>Quitting an app closes all its windows; a Store app (its frame shared with every other) just its own.</summary>
    public static IEnumerable<SwitchWindow> AppWindows(SwitchWindow w) =>
        w.UnresolvedFrame ? new[] { w } : Cached.Where(x => x.AppKey == w.AppKey);

    /// <summary>Kills the app's processes after asking. Never the shell, the Store frame host or BetterPalette.</summary>
    public static string? ForceQuit(string name, string exePath, IEnumerable<uint> pids)
    {
        var exe = Path.GetFileNameWithoutExtension(exePath);
        if (BetterPalette.AppWindows.IsShell(exe) || exe.Equals(FrameHost, StringComparison.OrdinalIgnoreCase)) return $"{name} is part of Windows: quit it instead";
        var ids = pids.Distinct().Where(p => p != (uint)Environment.ProcessId).ToList();
        if (ids.Count == 0) return null;
        var answer = MessageBox.Show($"Force quit {name}? Unsaved work in it is lost.", "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK) return null;
        int failed = 0;
        foreach (var id in ids)
        {
            try { using var p = Process.GetProcessById((int)id); p.Kill(); }
            catch (ArgumentException) { } // already gone
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { failed++; }
        }
        return failed == 0 ? $"Force quit {name}" : $"Couldn't force quit {name} (run as administrator?)";
    }
}
