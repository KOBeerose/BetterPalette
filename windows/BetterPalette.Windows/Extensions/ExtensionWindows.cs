// Raycast's WindowManagement API on Windows: the port of macos/Sources/Extensions/ExtensionWindows.swift, answered by
// the host over BP/* RPCs (bp-overlay.js). The extension's sandbox is unchanged: its Node process never touches other
// apps' windows; it asks the host, and only extensions whose install-time scan found `WindowManagement` (the
// "windows" capability in extensions.lock.json) may ask (ExtensionHost.Allowed).
//
//   BP/getActiveWindow            → Window (rejects when there is none)
//   BP/getWindowsOnActiveDesktop  → [Window], front to back
//   BP/getDesktops                → [Desktop]
//   BP/setWindowBounds {id, bounds: {position?, size?} | "fullscreen", desktopId?}
//
// Model (the Mac's, with monitors for its displays):
// - One desktop per monitor: the primary first, then left to right. `id` and `screenId` are that order, 1-based ("1",
//   "2"); `size` is the monitor's work area (no taskbar). The active desktop is the one holding the window the palette
//   was opened over, else the one under the mouse. Windows' virtual desktops aren't desktops here: only the current one's
//   windows are listed (IVirtualDesktopManager, as Switch Windows does).
// - Physical pixels, positions relative to the top-left of their desktop's work area, in the frame you see (no invisible
//   resize borders: WindowCommands.VisibleFrame), so {x: 0, y: 0, width: size.width, height: size.height} fills the
//   desktop and a window's bounds round-trip through setWindowBounds. With `desktopId`, the position is relative to that
//   desktop instead, which moves the window to that monitor.
// - "fullscreen" is Windows' maximize (as Toggle Fullscreen does): `fullscreen` reads IsZoomed, `fullScreenSettable` is
//   WS_MAXIMIZEBOX, `resizable` WS_THICKFRAME. A maximized or minimized window is restored before it's moved.
// - Only the windows Switch Windows lists (Alt+Tab's filter) on the current virtual desktop and not minimized, never
//   BetterPalette's own. `id` is the HWND in decimal; setWindowBounds refuses any id not in that list.
// - The real work runs on a worker thread (another app's window can be slow to answer); test runs use a fixed fake world
//   (two monitors, four windows) so the extension's real code runs against known geometry and nothing on screen moves.
//   BP_TEST_REAL_WINDOWS=1 uses the real windows instead.

using System.Text.Json.Nodes;
using BetterPalette.Native;

namespace BetterPalette.Extensions;

internal static class ExtensionWindows
{
    internal sealed class Window
    {
        public required string Id { get; init; }
        public IntPtr Handle { get; init; }
        /// <summary>Screen pixels, top-left origin.</summary>
        public Frame Frame { get; set; }
        public bool Fullscreen { get; set; }
        public bool Positionable { get; init; } = true;
        public bool Resizable { get; init; } = true;
        public bool FullScreenSettable { get; init; }
        public bool Active { get; init; }
        public JsonObject App { get; init; } = new();
    }

    internal sealed record Desktop(string Id, Frame Frame, Frame Area)
    {
        public bool Active { get; set; }
    }

    internal sealed class WindowsError(string message) : Exception(message);

    private static readonly object Gate = new();

    // ---- Requests ----------------------------------------------------------------------------------------------------

    /// <summary>Answers one BP/* request. `source` is the window the palette was opened over; `done` gets the result or an
    /// error (on a worker thread for the real world, at once for the fake one).</summary>
    public static void Handle(string method, JsonObject p, IntPtr source, Action<string, JsonObject>? record, Action<JsonNode?, string?> done)
    {
        Win32.GetCursorPos(out var mouse);
        var fake = Fake;
        World world = (World?)fake ?? new RealWorld(source);
        void Run()
        {
            JsonNode? result = null;
            string? error = null;
            lock (Gate)
            {
                try { result = Answer(method, p, world, world.Desktops(), mouse, record); }
                catch (WindowsError e) { error = e.Message; }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { error = e.Message; }
            }
            done(result, error);
        }
        if (fake != null) Run(); else Task.Run(Run);
    }

    private static JsonNode? Answer(string method, JsonObject p, World world, List<Desktop> desktops, Win32.POINT mouse, Action<string, JsonObject>? record)
    {
        var windows = world.Windows();
        var activeFrame = windows.FirstOrDefault(w => w.Active)?.Frame;
        int activeIndex = activeFrame is { } af && DesktopIndex(af, desktops) is { } ai ? ai : desktops.FindIndex(d => Contains(d.Frame, mouse.X, mouse.Y));
        if (activeIndex < 0) activeIndex = 0;
        for (int i = 0; i < desktops.Count; i++) desktops[i].Active = i == activeIndex;
        switch (method)
        {
            case "BP/getActiveWindow":
                return windows.FirstOrDefault(w => w.Active) is { } active ? Json(active, desktops) : throw new WindowsError("No active window");
            case "BP/getWindowsOnActiveDesktop":
                if (activeIndex < 0 || activeIndex >= desktops.Count) return new JsonArray();
                return new JsonArray(windows.Where(w => DesktopIndex(w.Frame, desktops) == activeIndex).Select(w => (JsonNode?)Json(w, desktops)).ToArray());
            case "BP/getDesktops":
                return new JsonArray(desktops.Select(d => (JsonNode?)Json(d)).ToArray());
            case "BP/setWindowBounds":
                var id = p["id"]?.ToString() ?? "";
                var w = windows.FirstOrDefault(x => x.Id == id) ?? throw new WindowsError($"No window with id {id} on the current desktop");
                record?.Invoke(method, p.DeepClone().AsObject());
                if (p["bounds"] is JsonValue v && v.TryGetValue<string>(out var s) && s == "fullscreen")
                {
                    if (!w.FullScreenSettable && !w.Fullscreen) throw new WindowsError("This window can't go full screen");
                    world.SetFullscreen(w, true);
                    return null;
                }
                var bounds = p["bounds"] as JsonObject ?? new JsonObject();
                var position = bounds["position"] as JsonObject;
                var size = bounds["size"] as JsonObject;
                if (position != null && !w.Positionable) throw new WindowsError("This window can't be moved");
                if (size != null && !w.Resizable) throw new WindowsError("This window can't be resized");
                var current = DesktopIndex(w.Frame, desktops) is { } ci ? desktops[ci] : null;
                var wanted = p["desktopId"]?.ToString();
                var reference = (wanted != null ? desktops.FirstOrDefault(d => d.Id == wanted) : null) ?? current ?? desktops.FirstOrDefault()
                                ?? throw new WindowsError("No display");
                world.SetFrame(w, Target(w.Frame, position, size, current ?? reference, reference));
                return null;
            default:
                return null;
        }
    }

    // ---- Geometry (pure) ---------------------------------------------------------------------------------------------

    private static bool Contains(Frame f, double x, double y) => x >= f.X && x < f.Right && y >= f.Y && y < f.Bottom;

    /// <summary>The desktop holding the window's centre, else the one it overlaps most.</summary>
    public static int? DesktopIndex(Frame frame, IReadOnlyList<Desktop> desktops)
    {
        for (int i = 0; i < desktops.Count; i++) if (Contains(desktops[i].Frame, frame.MidX, frame.MidY)) return i;
        int? best = null;
        double most = 0;
        for (int i = 0; i < desktops.Count; i++)
        {
            var d = desktops[i].Frame;
            double w = Math.Min(d.Right, frame.Right) - Math.Max(d.X, frame.X), h = Math.Min(d.Bottom, frame.Bottom) - Math.Max(d.Y, frame.Y);
            if (w > 0 && h > 0 && w * h > most) { most = w * h; best = i; }
        }
        return best;
    }

    /// <summary>The new frame: given coordinates are relative to `to`'s work area; missing ones keep the window's current
    /// offset within its desktop (`from`), so a desktopId alone moves it across monitors.</summary>
    public static Frame Target(Frame frame, JsonObject? position, JsonObject? size, Desktop from, Desktop to)
    {
        static double? Number(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;
        double x = Number(position?["x"]) ?? frame.X - from.Area.X;
        double y = Number(position?["y"]) ?? frame.Y - from.Area.Y;
        double w = Math.Max(1, Number(size?["width"]) ?? frame.Width), h = Math.Max(1, Number(size?["height"]) ?? frame.Height);
        return new Frame(to.Area.X + x, to.Area.Y + y, w, h);
    }

    private static double R(double v) => Math.Round(v * 100) / 100;

    public static JsonObject Json(Window w, IReadOnlyList<Desktop> desktops)
    {
        var d = DesktopIndex(w.Frame, desktops) is { } i ? desktops[i] : null;
        double ox = d?.Area.X ?? 0, oy = d?.Area.Y ?? 0;
        JsonNode bounds = w.Fullscreen
            ? JsonValue.Create("fullscreen")
            : new JsonObject
            {
                ["position"] = new JsonObject { ["x"] = R(w.Frame.X - ox), ["y"] = R(w.Frame.Y - oy) },
                ["size"] = new JsonObject { ["width"] = R(w.Frame.Width), ["height"] = R(w.Frame.Height) },
            };
        return new JsonObject
        {
            ["id"] = w.Id, ["active"] = w.Active, ["bounds"] = bounds, ["desktopId"] = d?.Id ?? "", ["positionable"] = w.Positionable,
            ["resizable"] = w.Resizable, ["fullScreenSettable"] = w.FullScreenSettable, ["application"] = w.App.DeepClone(),
        };
    }

    public static JsonObject Json(Desktop d) => new()
    {
        ["id"] = d.Id, ["screenId"] = d.Id, ["size"] = new JsonObject { ["width"] = d.Area.Width, ["height"] = d.Area.Height }, ["active"] = d.Active, ["type"] = 0,
    };

    /// <summary>Raycast's Application shape for a Windows program (no bundle id: the exe path is its identity here).</summary>
    public static JsonObject Application(string name, string path) => new()
    {
        ["name"] = name, ["localizedName"] = name, ["path"] = path, ["id"] = path, ["bundleId"] = "",
    };

    // ---- Worlds: the real one and the test fixture ---------------------------------------------------------------------

    internal abstract class World
    {
        public abstract List<Desktop> Desktops();
        public abstract List<Window> Windows();
        public abstract void SetFrame(Window w, Frame frame);
        public abstract void SetFullscreen(Window w, bool on);
    }

    private static FakeWorld? fake;
    /// <summary>Test runs: the fake world (unless BP_TEST_REAL_WINDOWS is set). Reset() starts it over.</summary>
    internal static FakeWorld? Fake => Settings.IsTestRun && Environment.GetEnvironmentVariable("BP_TEST_REAL_WINDOWS") == null ? fake ??= new FakeWorld() : null;
    internal static void ResetFake() => fake = null;

    /// <summary>The Mac's fixture, in the same numbers: two monitors (1440×900 with a 25 px top bar and a 75 px bottom one,
    /// and 1920×1080 to its right) and four windows.</summary>
    internal sealed class FakeWorld : World
    {
        public readonly List<Desktop> Screens = new()
        {
            new("1", new Frame(0, 0, 1440, 900), new Frame(0, 25, 1440, 800)),
            new("2", new Frame(1440, 0, 1920, 1080), new Frame(1440, 0, 1920, 1080)),
        };
        public readonly List<Window> All = new()
        {
            new() { Id = "101", Frame = new Frame(100, 125, 800, 600), FullScreenSettable = true, Active = true, App = Application("Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe") },
            new() { Id = "102", Frame = new Frame(300, 225, 700, 500), FullScreenSettable = true, App = Application("Notepad", @"C:\Windows\System32\notepad.exe") },
            new() { Id = "103", Frame = new Frame(50, 60, 230, 400), Resizable = false, App = Application("Calculator", @"C:\Windows\System32\calc.exe") },
            new() { Id = "104", Frame = new Frame(1600, 100, 600, 400), FullScreenSettable = true, App = Application("Terminal", @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal\WindowsTerminal.exe") },
        };
        public override List<Desktop> Desktops() => Screens.Select(d => d with { }).ToList();
        public override List<Window> Windows() => All;
        public override void SetFrame(Window w, Frame frame) { w.Frame = frame; w.Fullscreen = false; }
        public override void SetFullscreen(Window w, bool on) => w.Fullscreen = on;

        /// <summary>"id@desktop x,y w×h" of each window, relative to its desktop's work area, for test reports.</summary>
        public List<string> Layout => All.Select(w =>
        {
            var d = DesktopIndex(w.Frame, Screens) is { } i ? Screens[i] : null;
            return $"{w.Id}@{d?.Id ?? "?"} {(int)(w.Frame.X - (d?.Area.X ?? 0))},{(int)(w.Frame.Y - (d?.Area.Y ?? 0))} {(int)w.Frame.Width}×{(int)w.Frame.Height}" + (w.Fullscreen ? " fullscreen" : "");
        }).ToList();
    }

    private sealed class RealWorld(IntPtr source) : World
    {
        private const long WS_THICKFRAME = 0x00040000, WS_MAXIMIZEBOX = 0x00010000;

        /// <summary>Monitors: the primary first, then left to right, top to bottom.</summary>
        public override List<Desktop> Desktops()
        {
            var found = new List<(Frame Frame, Frame Area, bool Primary)>();
            Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref Win32.RECT _, IntPtr _) =>
            {
                var info = new Win32.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32.MONITORINFO>() };
                if (Win32.GetMonitorInfo(m, ref info)) found.Add((Frame.From(info.rcMonitor), Frame.From(info.rcWork), (info.dwFlags & 1) != 0));
                return true;
            }, IntPtr.Zero);
            return found.OrderByDescending(f => f.Primary).ThenBy(f => f.Frame.X).ThenBy(f => f.Frame.Y)
                .Select((f, i) => new Desktop((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), f.Frame, f.Area)).ToList();
        }

        /// <summary>Switch Windows' list: on this virtual desktop, not minimized, front to back.</summary>
        public override List<Window> Windows()
        {
            var output = new List<Window>();
            foreach (var w in SwitchWindows.Enumerate().Where(w => !w.Minimized && !w.OtherDesktop && !w.UnresolvedFrame).OrderBy(w => w.Order))
            {
                if (!WindowCommands.IsMovable(w.Handle) || WindowCommands.VisibleFrame(w.Handle) is not { } frame) continue;
                long style = Win32.GetWindowLongPtr(w.Handle, Win32.GWL_STYLE).ToInt64();
                output.Add(new Window
                {
                    Id = w.Handle.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Handle = w.Handle,
                    Frame = frame,
                    Fullscreen = w.Maximized,
                    Positionable = !Win32.IsHungAppWindow(w.Handle),
                    Resizable = (style & WS_THICKFRAME) != 0,
                    FullScreenSettable = (style & WS_MAXIMIZEBOX) != 0,
                    Active = w.Handle == source,
                    App = Application(w.App, w.ExePath),
                });
            }
            return output;
        }

        public override void SetFrame(Window w, Frame frame)
        {
            if (Win32.IsIconic(w.Handle) || Win32.IsZoomed(w.Handle)) Win32.ShowWindow(w.Handle, Win32.SW_RESTORE);
            if (WindowCommands.Set(w.Handle, frame.Integral()) is { } problem) throw new WindowsError(problem);
        }

        public override void SetFullscreen(Window w, bool on)
        {
            if (!Win32.ShowWindow(w.Handle, on ? Win32.SW_MAXIMIZE : Win32.SW_RESTORE) && !Win32.IsWindow(w.Handle)) throw new WindowsError("The window is gone");
        }
    }
}
