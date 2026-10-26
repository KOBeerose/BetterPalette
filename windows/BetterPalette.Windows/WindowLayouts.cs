// Multi-app window layouts (ROADMAP 6.27, Windows first; with the window commands, off by default): a named layout is
// a list of apps, each with a rectangle in fractions of a display's work area. Running it puts each app's window in
// its place and launches the apps that aren't running, placing their windows as they show up. "Save Current Layout…"
// records the windows on the current desktop (not minimized), front to back, as a new layout named in the field.
// - Key windowsWindowLayouts: [{id, name, windows: [{app, name, title, aumid, display, x, y, width, height}]}]; app is
//   the exe's path, aumid a Store app's id (launched through shell:AppsFolder), title the window's when it was saved.
// - Matching: an app's windows by exe path (any case), the one with the saved title first, then front to back, the
//   current desktop before others; each window is used once, so two entries for one app take two of its windows.
// - Moving goes through WindowCommands (the visible frame, the invisible borders, a maximized window restored first,
//   a second pass across DPIs). A launched app's window is placed when it appears (polled every 400 ms for 15 s, the
//   enumeration on the thread pool) and once more a moment later if the app moved it back (apps restore their bounds).
// - Displays: by order, left to right then top to bottom (as Next Display); a display that's gone puts its windows on
//   the first one. Placing raises the layout's windows, the first listed in front.
// The geometry and matching are pure and checked by SelfTestChecks.Layouts.cs; only Apply touches windows.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>One app's place in a layout: fractions (0…1) of display `Display`'s work area, y from the top.</summary>
public sealed class AppPlacement
{
    /// <summary>The exe's full path.</summary>
    public string App { get; set; } = "";
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>A Store app's AppUserModelID: launched through shell:AppsFolder (its exe can't be started directly).</summary>
    public string? Aumid { get; set; }
    public int Display { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 0.5;
    public double Height { get; set; } = 1;
}

public sealed class AppLayout
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<AppPlacement> Windows { get; set; } = new();

    /// <summary>The root-search action, "window:layout:" + the upper-case UUID.</summary>
    [JsonIgnore] public string Action => WindowLayouts.Prefix + Id.ToString().ToUpperInvariant();
}

public sealed partial class SettingsData
{
    /// <summary>Multi-app layouts (WindowLayouts.cs). Windows only: the Mac has none yet.</summary>
    [JsonPropertyName("windowsWindowLayouts")] public List<AppLayout> WindowLayouts { get => windowLayouts; set => windowLayouts = value ?? new(); }
    private List<AppLayout> windowLayouts = new();
}

internal static class WindowLayouts
{
    public const string Prefix = "window:layout:";
    public const string SaveAction = "window:save-layout";

    // ---- Pure: displays, capture, targets, matching -------------------------------------------------------------

    /// <summary>Work areas in display order: left to right, then top to bottom.</summary>
    public static List<Frame> Ordered(IEnumerable<Frame> areas) => areas.OrderBy(a => a.X).ThenBy(a => a.Y).ToList();

    /// <summary>Where a window at `frame` sits: the display holding its centre (else the nearest), in fractions of it.</summary>
    public static AppPlacement Capture(SwitchWindow w, Frame frame, IReadOnlyList<Frame> ordered)
    {
        int display = 0;
        double best = double.MaxValue;
        for (int i = 0; i < ordered.Count; i++)
        {
            var a = ordered[i];
            double dx = Math.Max(0, Math.Max(a.X - frame.MidX, frame.MidX - a.Right)), dy = Math.Max(0, Math.Max(a.Y - frame.MidY, frame.MidY - a.Bottom));
            double d = dx * dx + dy * dy;
            if (d < best) { best = d; display = i; }
        }
        var area = ordered.Count > 0 ? ordered[display] : frame;
        static double R(double v) => Math.Round(Math.Clamp(v, 0, 1), 4);
        double x = R((frame.X - area.X) / area.Width), y = R((frame.Y - area.Y) / area.Height);
        return new AppPlacement
        {
            App = w.ExePath, Name = w.App, Title = w.Title, Display = display,
            X = x, Y = y, Width = Math.Min(R(frame.Width / area.Width), 1 - x), Height = Math.Min(R(frame.Height / area.Height), 1 - y),
        };
    }

    /// <summary>Where placement `p` puts its window, in pixels.</summary>
    public static Frame Target(AppPlacement p, IReadOnlyList<Frame> ordered)
    {
        var a = ordered[p.Display >= 0 && p.Display < ordered.Count ? p.Display : 0];
        double x = Math.Clamp(p.X, 0, 1), y = Math.Clamp(p.Y, 0, 1);
        double w = Math.Clamp(p.Width, 0.05, 1 - x), h = Math.Clamp(p.Height, 0.05, 1 - y);
        return new Frame(a.X + a.Width * x, a.Y + a.Height * y, a.Width * w, a.Height * h).Integral();
    }

    /// <summary>The window each placement takes, or null where the app has no window left to give.</summary>
    public static SwitchWindow?[] Match(IReadOnlyList<AppPlacement> placements, IEnumerable<SwitchWindow> windows)
    {
        var picks = new SwitchWindow?[placements.Count];
        var used = new HashSet<IntPtr>();
        var ordered = windows.Where(w => !w.UnresolvedFrame).OrderBy(w => w.OtherDesktop).ThenBy(w => w.Order).ToList();
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < placements.Count; i++)
            {
                if (picks[i] != null) continue;
                var p = placements[i];
                var pick = ordered.FirstOrDefault(w => !used.Contains(w.Handle) && string.Equals(w.ExePath, p.App, StringComparison.OrdinalIgnoreCase)
                                                       && (pass == 1 || (p.Title.Length > 0 && w.Title == p.Title)));
                if (pick == null) continue;
                used.Add(pick.Handle);
                picks[i] = pick;
            }
        }
        return picks;
    }

    /// <summary>The windows to save, front to back: on this desktop, not minimized, a real size.</summary>
    public static List<AppPlacement> CaptureAll(IEnumerable<SwitchWindow> windows, Func<IntPtr, Frame?> frameOf, IReadOnlyList<Frame> ordered)
    {
        var output = new List<AppPlacement>();
        foreach (var w in windows.Where(w => !w.Minimized && !w.OtherDesktop && !w.UnresolvedFrame).OrderBy(w => w.Order))
        {
            if (frameOf(w.Handle) is not { Width: >= 40, Height: >= 40 } frame) continue;
            var p = Capture(w, frame, ordered);
            p.Aumid = PackagedAppId(w.ProcessId);
            output.Add(p);
        }
        return output;
    }

    /// <summary>"Code, Edge and 2 more".</summary>
    public static string Summary(AppLayout layout)
    {
        var names = layout.Windows.Select(w => w.Name.Length > 0 ? w.Name : Path.GetFileNameWithoutExtension(w.App)).Distinct().ToList();
        return names.Count switch
        {
            0 => "No windows",
            1 => names[0],
            2 or 3 => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
            _ => $"{names[0]}, {names[1]} and {names.Count - 2} more",
        };
    }

    // ---- Applying ------------------------------------------------------------------------------------------------

    /// <summary>Tests: starts a placement's app instead of the shell (the self-test's helper window). True if started.</summary>
    internal static Func<AppPlacement, bool>? TestLaunch { get; set; }

    private static int generation;

    /// <summary>The root-search action (the palette hidden first). A HUD says what couldn't be placed.</summary>
    public static void Run(string action, Dispatcher ui)
    {
        var layout = Guid.TryParse(action.AsSpan(Prefix.Length), out var id) ? Settings.Data.WindowLayouts.FirstOrDefault(l => l.Id == id) : null;
        if (layout == null) { Hud.Show("That layout was removed"); return; }
        Apply(layout, ui, problem => { if (problem != null) Hud.Show(problem); });
    }

    /// <summary>Places what's running, launches the rest and places it as it appears; `done` gets null or what went wrong.
    /// UI thread. A newer Apply stops an older one's waiting.</summary>
    public static void Apply(AppLayout layout, Dispatcher ui, Action<string?> done)
    {
        int gen = ++generation;
        var placements = layout.Windows.ToList();
        Task.Run(Enumerate).ContinueWith(t => ui.BeginInvoke(() =>
        {
            if (gen != generation) return;
            var windows = t.Result;
            var areas = Ordered(WindowCommands.WorkAreas());
            if (areas.Count == 0) { done("No display"); return; }
            var problems = new List<string>();
            var picks = Match(placements, windows);
            var placed = new List<IntPtr>();
            var settle = new List<(IntPtr Window, Frame Target, long At)>();
            for (int i = 0; i < picks.Length; i++)
            {
                if (picks[i] is not { } w) continue;
                var target = Target(placements[i], areas);
                if (Place(w.Handle, target) is { } problem) problems.Add($"{placements[i].Name}: {problem}");
                else placed.Add(w.Handle);
            }
            var pending = new List<int>();
            for (int i = 0; i < picks.Length; i++)
            {
                if (picks[i] != null) continue;
                if (Launch(placements[i])) pending.Add(i);
                else problems.Add($"Couldn't start {placements[i].Name}");
            }
            Raise(placed);
            if (pending.Count == 0) { done(Message(problems)); return; }

            // Wait for the launched apps' windows: new ones (not there before), matched as above.
            var known = new HashSet<IntPtr>(windows.Select(w => w.Handle));
            var started = Stopwatch.GetTimestamp();
            bool busy = false;
            var timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(400) };
            timer.Tick += (_, _) =>
            {
                if (gen != generation) { timer.Stop(); return; }
                if (busy) return;
                bool late = Stopwatch.GetElapsedTime(started).TotalSeconds > 15;
                if (late || (pending.Count == 0 && settle.Count == 0))
                {
                    timer.Stop();
                    problems.AddRange(pending.Select(i => $"{placements[i].Name} didn't open a window"));
                    done(Message(problems));
                    return;
                }
                // A window placed a moment ago that its app moved back (it restored its own bounds): once more.
                foreach (var s in settle.Where(s => Stopwatch.GetTimestamp() > s.At).ToList())
                {
                    settle.Remove(s);
                    if (WindowCommands.VisibleFrame(s.Window) is { } now && !WindowCommands.Near(now, s.Target)) Place(s.Window, s.Target);
                }
                if (pending.Count == 0) return;
                busy = true;
                Task.Run(Enumerate).ContinueWith(next => ui.BeginInvoke(() =>
                {
                    busy = false;
                    if (gen != generation) return;
                    var fresh = next.Result.Where(w => !known.Contains(w.Handle)).ToList();
                    var found = Match(pending.Select(i => placements[i]).ToList(), fresh);
                    var appeared = new List<IntPtr>();
                    for (int k = found.Length - 1; k >= 0; k--)
                    {
                        if (found[k] is not { } w) continue;
                        int i = pending[k];
                        known.Add(w.Handle);
                        var target = Target(placements[i], Ordered(WindowCommands.WorkAreas()));
                        if (Place(w.Handle, target) is { } problem) problems.Add($"{placements[i].Name}: {problem}");
                        else { appeared.Add(w.Handle); settle.Add((w.Handle, target, Stopwatch.GetTimestamp() + Stopwatch.Frequency * 4 / 5)); }
                        pending.RemoveAt(k);
                    }
                    appeared.Reverse();
                    if (appeared.Count > 0) Raise(appeared);
                }));
            };
            timer.Start();
        }));
    }

    private static List<SwitchWindow> Enumerate()
    {
        try { return SwitchWindows.Enumerate(); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or COMException) { return new(); }
    }

    private static string? Message(List<string> problems) => problems.Count == 0 ? null : string.Join(" · ", problems.Take(3)) + (problems.Count > 3 ? $" · {problems.Count - 3} more" : "");

    /// <summary>Restored if minimized or maximized, then moved (WindowCommands.Set). Null when it's there.</summary>
    private static string? Place(IntPtr hwnd, Frame target)
    {
        if (!WindowCommands.IsMovable(hwnd)) return "the window is gone";
        if (Win32.IsHungAppWindow(hwnd)) return "not responding";
        if (Win32.IsIconic(hwnd) || Win32.IsZoomed(hwnd)) Win32.ShowWindow(hwnd, Win32.SW_RESTORE);
        return WindowCommands.Set(hwnd, target);
    }

    private const uint NoMove = 0x0002; // SWP_NOMOVE

    /// <summary>The layout's windows above the others, the first in front (and focused, outside tests).</summary>
    private static void Raise(List<IntPtr> windows)
    {
        for (int i = windows.Count - 1; i >= 0; i--)
            Win32.SetWindowPos(windows[i], IntPtr.Zero, 0, 0, 0, 0, NoMove | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
        if (windows.Count > 0 && !Settings.IsTestRun) Win32.ForceForeground(windows[0]);
    }

    private static bool Launch(AppPlacement p)
    {
        if (TestLaunch is { } test) return test(p);
        try
        {
            if (!string.IsNullOrEmpty(p.Aumid)) Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + p.Aumid) { UseShellExecute = true })?.Dispose();
            else if (File.Exists(p.App)) Process.Start(new ProcessStartInfo(p.App) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(p.App) ?? "" })?.Dispose();
            else return false;
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return false; }
    }

    // ---- A Store app's id ----------------------------------------------------------------------------------------

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, [Out] char[]? id);

    /// <summary>The AppUserModelID of a packaged app's process, or null (a desktop app: launched by its exe).</summary>
    private static string? PackagedAppId(uint pid)
    {
        var process = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            uint length = 0;
            if (GetApplicationUserModelId(process, ref length, null) != 122 || length == 0 || length > 512) return null; // ERROR_INSUFFICIENT_BUFFER
            var buffer = new char[length];
            return GetApplicationUserModelId(process, ref length, buffer) == 0 ? new string(buffer, 0, (int)Math.Max(0, length - 1)) : null;
        }
        finally { Win32.CloseHandle(process); }
    }
}
