// Caffeinate, Quit All Applications / Quit All Except Frontmost, Minimize Others / Restore, and Auto Quit:
// the Windows side of macos/Sources/ImageConvert.swift (Caffeinate), SystemCommands.swift ("quitall",
// "quitothers", "hideothers", "unhideall") and AutoQuit.swift.
//
// "Quitting" here is always graceful: WM_CLOSE is posted to each app's main windows, exactly what the
// window's close button does, so apps still ask about unsaved work. Nothing is ever killed.

using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>Keeps the PC and its display awake until turned off (the Mac's IOPMAssertion).</summary>
internal static class Caffeinate
{
    public static bool IsOn { get; private set; }
    public static event Action? Changed;

    /// <summary>Must run on the UI thread: SetThreadExecutionState is per thread, and the UI thread lives as long as the app.</summary>
    public static bool Toggle()
    {
        if (IsOn)
        {
            Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS); // back to normal: the PC may sleep again
            IsOn = false;
        }
        else
        {
            // ES_CONTINUOUS keeps the request in force until the next call; DISPLAY keeps the screen on, SYSTEM the PC.
            IsOn = Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS | Win32.ES_DISPLAY_REQUIRED | Win32.ES_SYSTEM_REQUIRED) != 0;
        }
        Changed?.Invoke();
        return IsOn;
    }
}

/// <summary>An app's main window: visible, unowned, not a tool window, not cloaked, with a title.</summary>
internal sealed record AppWindow(IntPtr Handle, uint ProcessId, string ExePath)
{
    public string ExeName => Path.GetFileNameWithoutExtension(ExePath);
}

internal static class AppWindows
{
    /// <summary>Shell processes whose windows are part of Windows, not apps you'd quit (the Mac skips Finder).</summary>
    private static readonly HashSet<string> Shell = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "SearchUI", "TextInputHost",
        "LockApp", "ShellHost", "dwm", "sihost", "ctfmon",
    };

    private const string UwpHost = "ApplicationFrameHost";

    /// <summary>Part of Windows (Explorer, the Start menu…): never force quit, never closed by Quit All.</summary>
    public static bool IsShell(string exeName) => Shell.Contains(exeName);

    /// <summary>Every app window on the desktop except ours and the shell's. Cheap (one EnumWindows pass);
    /// runs only when a command or the Auto Quit timer asks.</summary>
    public static List<AppWindow> List()
    {
        var me = (uint)Environment.ProcessId;
        var output = new List<AppWindow>();
        var paths = new Dictionary<uint, string?>();
        var className = new char[64];
        Win32.EnumWindows((hwnd, _) =>
        {
            if (!Win32.IsWindowVisible(hwnd) || Win32.GetWindow(hwnd, Win32.GW_OWNER) != IntPtr.Zero) return true;
            var ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
            if ((ex & Win32.WS_EX_TOOLWINDOW) != 0 || Win32.GetWindowTextLength(hwnd) == 0 || Dwm.IsCloaked(hwnd)) return true;
            int n = Win32.GetClassName(hwnd, className, className.Length);
            var cls = new string(className, 0, Math.Max(0, n));
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow") return true;
            Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == me) return true;
            if (!paths.TryGetValue(pid, out var path)) paths[pid] = path = Processes.ImagePath(pid);
            if (path == null) return true; // protected or elevated beyond our reach
            if (Shell.Contains(Path.GetFileNameWithoutExtension(path))) return true;
            output.Add(new AppWindow(hwnd, pid, path));
            return true;
        }, IntPtr.Zero);
        return output;
    }

    /// <summary>Store apps share one ApplicationFrameHost process, so they're told apart by window, not by process.</summary>
    public static bool IsUwpFrame(AppWindow w) => w.ExeName.Equals(UwpHost, StringComparison.OrdinalIgnoreCase);

    /// <summary>Posts WM_CLOSE (asynchronous: a hung app can't hang us). Returns the windows it was sent to.</summary>
    public static int Close(IEnumerable<AppWindow> windows)
    {
        int sent = 0;
        foreach (var w in windows)
        {
            // UIPI refuses this for elevated windows when we're not elevated; those stay open.
            if (Win32.PostMessage(w.Handle, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero)) sent++;
        }
        return sent;
    }

    /// <summary>Everything but the front app's windows. A Store app in front keeps just its window (all Store apps
    /// share the frame host process).</summary>
    private static List<AppWindow> ExceptFront(List<AppWindow> all, IntPtr front)
    {
        if (front == IntPtr.Zero) return all;
        Win32.GetWindowThreadProcessId(front, out uint frontPid);
        var frontWindow = all.FirstOrDefault(w => w.Handle == front);
        return frontWindow != null && IsUwpFrame(frontWindow)
            ? all.Where(w => w.Handle != front).ToList()
            : all.Where(w => w.ProcessId != frontPid).ToList();
    }

    /// <summary>Settings' quitExcludedApps: process names ("notepad", "Code.exe"), compared case-insensitively. A Mac
    /// file's bundle ids (com.apple.Safari: a dot, no .exe) don't apply here and are skipped, as for clipboardIgnoredApps.</summary>
    public static List<AppWindow> WithoutExcluded(IEnumerable<AppWindow> windows, IEnumerable<string> excluded)
    {
        var names = excluded.Where(a => !a.Contains('.') || a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Select(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a)
            .Select(a => a.Trim()).Where(a => a.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return windows.Where(w => !names.Contains(w.ExeName)).ToList();
    }

    /// <summary>"Quit All Applications" (`exceptFront` false) or "Quit All Except Frontmost" (the app you were in).
    /// Apps named in Settings (quitExcludedApps) keep running, as on the Mac.</summary>
    public static string QuitAll(bool exceptFront, IntPtr front, IEnumerable<string>? excluded = null)
    {
        // Apps listed in Settings (quitExcludedApps, as on the Mac) keep running.
        var all = List().Where(w => !Settings.Data.KeepsRunningOnQuitAll(w.ExeName)).ToList();
        if (exceptFront) all = ExceptFront(all, front);
        if (excluded != null) all = WithoutExcluded(all, excluded);
        if (all.Count == 0) return "No other apps to quit";
        int apps = all.Select(w => IsUwpFrame(w) ? w.Handle.ToString() : w.ExePath.ToLowerInvariant()).Distinct().Count();
        int sent = Close(all);
        string s = apps == 1 ? "" : "s";
        return sent == all.Count ? $"Quitting {apps} app{s}" : $"Quitting {apps} app{s} ({all.Count - sent} window{(all.Count - sent == 1 ? "" : "s")} refused: run as administrator?)";
    }

    /// <summary>The windows "Minimize All Apps Except Frontmost" minimized, so "Restore Minimized Apps" brings back
    /// only those (not windows you had minimized yourself). Top of the z-order first.</summary>
    private static readonly List<IntPtr> minimizedByUs = new();

    /// <summary>The Mac's "Hide Others": Windows has no hidden-app state, so the other apps' windows are minimized.</summary>
    public static string? MinimizeOthers(IntPtr front)
    {
        var others = ExceptFront(List(), front).Where(w => !Win32.IsIconic(w.Handle)).ToList();
        if (others.Count == 0) return "Nothing else to minimize";
        minimizedByUs.RemoveAll(h => !Win32.IsWindow(h) || !Win32.IsIconic(h));
        foreach (var w in others)
        {
            // SW_SHOWMINNOACTIVE: the front window keeps the focus.
            if (Win32.ShowWindowAsync(w.Handle, Win32.SW_SHOWMINNOACTIVE) && !minimizedByUs.Contains(w.Handle)) minimizedByUs.Add(w.Handle);
        }
        return null;
    }

    /// <summary>The Mac's "Unhide All": restores what MinimizeOthers minimized, bottom first so the old order comes back.</summary>
    public static void RestoreMinimized()
    {
        for (int i = minimizedByUs.Count - 1; i >= 0; i--)
        {
            var h = minimizedByUs[i];
            if (Win32.IsWindow(h) && Win32.IsIconic(h)) Win32.ShowWindowAsync(h, Win32.SW_SHOWNOACTIVATE);
        }
        minimizedByUs.Clear();
    }
}

/// <summary>Auto Quit: apps you pick close by themselves after N minutes of not being in front.
/// "Last used" comes from foreground changes (an out-of-context WinEvent hook, installed only while a
/// rule exists); checked once a minute, as on the Mac. The key is the exe path (the Mac's is a bundle id).</summary>
internal sealed partial class AutoQuit : IDisposable
{
    public static readonly AutoQuit Shared = new();

    private readonly Dictionary<string, DateTime> lastActive = new(StringComparer.OrdinalIgnoreCase);
    private IntPtr hook;
    private Win32.WinEventProc? callback; // kept alive: the OS holds only a raw function pointer
    private DispatcherTimer? timer;
    private IntPtr lastForeground;

    /// <summary>Rules whose key is a Windows exe path (Mac bundle ids in a shared file are skipped).</summary>
    public static Dictionary<string, double> Rules(SettingsData s) =>
        s.AutoQuit.Where(r => r.Value > 0 && Path.IsPathFullyQualified(r.Key) && r.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Never(r.Key))
            .ToDictionary(r => r.Key, r => r.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>Starts or stops watching to match the settings. UI thread.</summary>
    public void Configure(SettingsData s, Dispatcher ui)
    {
        bool want = Rules(s).Count > 0;
        if (want == (timer != null)) return;
        if (!want) { Dispose(); return; }
        callback = OnForeground;
        hook = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, callback, 0, 0,
            Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
        lastForeground = Win32.GetForegroundWindow();
        timer = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) => Check(), ui);
        timer.Start();
    }

    private void OnForeground(IntPtr h, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        // The app losing the foreground was in use until now; so is the one gaining it.
        var now = DateTime.UtcNow;
        foreach (var w in new[] { lastForeground, hwnd })
        {
            if (w == IntPtr.Zero) continue;
            Win32.GetWindowThreadProcessId(w, out uint pid);
            if (Processes.ImagePath(pid) is { } path) lastActive[path] = now;
        }
        lastForeground = hwnd;
    }

    /// <summary>Apps whose idle time passed their limit (pure, for the self-test). `running` is (exe path, in front).</summary>
    public static List<string> Due(IReadOnlyDictionary<string, double> rules, IReadOnlyDictionary<string, DateTime> lastActive,
        IEnumerable<(string Path, bool Active)> running, DateTime now)
    {
        var output = new List<string>();
        foreach (var (path, active) in running)
        {
            if (active || !rules.TryGetValue(path, out var minutes) || minutes <= 0) continue;
            var since = lastActive.TryGetValue(path, out var t) ? t : DateTime.MinValue;
            if ((now - since).TotalMinutes >= minutes) output.Add(path);
        }
        return output;
    }

    private void Check()
    {
        var rules = Rules(Settings.Data);
        if (rules.Count == 0) return;
        var now = DateTime.UtcNow;
        // Store apps all live in ApplicationFrameHost: a rule on it would close every one of them, so they're skipped.
        var windows = AppWindows.List().Where(w => !AppWindows.IsUwpFrame(w) && rules.ContainsKey(w.ExePath)).ToList();
        if (windows.Count == 0) return;
        Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out uint frontPid);
        var byPath = windows.GroupBy(w => w.ExePath, StringComparer.OrdinalIgnoreCase).ToList();
        // An app we've never seen in front counts from the moment we started watching it.
        foreach (var g in byPath) lastActive.TryAdd(g.Key, now);
        var due = Due(rules, lastActive, byPath.Select(g => (g.Key, g.Any(w => w.ProcessId == frontPid))), now);
        var closing = byPath.Where(g => due.Contains(g.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        if (closing.Count == 0) return;
        if (!Settings.Data.AutoQuitPauseForMedia) { Quit(closing, now); return; }
        // Not while it plays sound, nor while anyone is on the microphone (AppControl.AutoQuit.cs): read off the UI thread.
        Task.Run(() => (Playing: Native.AudioActivity.PlayingProcesses(), Mic: Native.AudioActivity.MicrophoneUsers())).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully) return;
            var keep = Paused(closing.Select(g => (g.Key, g.Select(w => w.ProcessId))), t.Result.Playing, t.Result.Mic.Count);
            timer?.Dispatcher.BeginInvoke(() => Quit(closing.Where(g => !keep.Contains(g.Key)).ToList(), now));
        }, TaskScheduler.Default);
    }

    private void Quit(List<IGrouping<string, AppWindow>> closing, DateTime now)
    {
        foreach (var g in closing)
        {
            AppWindows.Close(g);
            lastActive[g.Key] = now; // if it asks about unsaved work, ask again only after another full wait
        }
    }

    public void Dispose()
    {
        timer?.Stop();
        timer = null;
        if (hook != IntPtr.Zero) { Win32.UnhookWinEvent(hook); hook = IntPtr.Zero; }
        callback = null;
    }
}
