// Self-test for multi-app window layouts (ROADMAP 6.27, WindowLayouts.cs): the geometry (a window's place in fractions of
// its display and back, a display that's gone), matching (the saved title first, each window once, this desktop first,
// any case), the settings key and the root commands, and a real run against the helper window (BetterPalette.exe
// --live-helper window, its own process): launched because it isn't running, placed when it appears, then moved again
// without a second launch. The helper never takes the focus and is closed at the end.

using System.Diagnostics;
using System.Text.Json.Nodes;
using BetterPalette.Native;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void LayoutChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("windows: app layouts' geometry and matching (displays, a missing display, saved title first, each window once, this desktop first)", () => LayoutGeometryCheck());
        Check("windows: app layouts saved under windowsWindowLayouts, in root search with Save Current Layout…", () => LayoutIndexCheck(palette));
        Check("windows: an app layout launches what isn't running and places its window, then moves it without launching again (helper window)", () => LayoutRunCheck(palette));
    }

    private static SwitchWindow FakeWindow(long handle, string exe, string title, int order, bool otherDesktop = false) =>
        new((IntPtr)handle, 1, Path.GetFileNameWithoutExtension(exe), exe, title) { Order = order, OtherDesktop = otherDesktop };

    private static string? LayoutGeometryCheck()
    {
        var left = new Frame(0, 0, 1920, 1040);
        var right = new Frame(1920, -200, 2560, 1400);
        var ordered = WindowLayouts.Ordered(new[] { right, left });
        if (ordered[0] != left) return "display order";
        var code = FakeWindow(1, @"C:\Apps\Code.exe", "main.rs - Code", 0);
        var p = WindowLayouts.Capture(code, new Frame(1920 + 640, -200, 1280, 1400), ordered);
        if (p.Display != 1 || p.X != 0.25 || p.Y != 0 || p.Width != 0.5 || p.Height != 1 || p.App != code.ExePath || p.Title != code.Title)
            return $"capture: display {p.Display} {p.X},{p.Y} {p.Width}x{p.Height}";
        if (WindowLayouts.Target(p, ordered).ToString() != "2560,-200 1280x1400") return "target: " + WindowLayouts.Target(p, ordered);
        if (WindowLayouts.Target(p, new[] { left }).ToString() != "480,0 960x1040") return "a missing display: " + WindowLayouts.Target(p, new[] { left });
        var half = WindowLayouts.Capture(code, new Frame(960, 0, 960, 1040), ordered);
        if (WindowLayouts.Target(half, ordered).ToString() != "960,0 960x1040") return "round trip: " + WindowLayouts.Target(half, ordered);
        var huge = WindowLayouts.Capture(code, new Frame(-50, -50, 3000, 2000), ordered);
        if (huge.X != 0 || huge.Y != 0 || huge.Width > 1 || huge.Height > 1) return "a window bigger than its display";

        var placements = new List<AppPlacement>
        {
            new() { App = @"c:\apps\code.exe", Title = "b" },
            new() { App = @"C:\Apps\Code.exe", Title = "a" },
            new() { App = @"C:\Apps\Edge.exe" },
            new() { App = @"C:\Apps\Code.exe" },
        };
        var windows = new[]
        {
            FakeWindow(10, @"C:\Apps\Code.exe", "a", 0), FakeWindow(11, @"C:\Apps\Code.exe", "b", 1),
            FakeWindow(12, @"C:\Apps\Edge.exe", "x", 2, otherDesktop: true), FakeWindow(13, @"C:\Apps\Edge.exe", "y", 3),
        };
        var picks = WindowLayouts.Match(placements, windows);
        string Got(int i) => picks[i]?.Handle.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-";
        if (Got(0) != "11" || Got(1) != "10" || Got(2) != "13" || Got(3) != "-") return $"match: {Got(0)} {Got(1)} {Got(2)} {Got(3)}";
        var all = WindowLayouts.CaptureAll(windows.Append(FakeWindow(14, @"C:\Apps\Min.exe", "m", 4) with { Minimized = true }), _ => new Frame(0, 0, 800, 600), ordered);
        if (all.Count != 3 || all[0].Title != "a" || all.Any(a => a.App.EndsWith("Min.exe", StringComparison.Ordinal))) return "capture all: " + string.Join(",", all.Select(a => a.Title));
        var layout = new AppLayout { Windows = placements.Take(3).Select(x => { x.Name = Path.GetFileNameWithoutExtension(x.App); return x; }).ToList() };
        return WindowLayouts.Summary(layout) == "code, Code and Edge" ? null : "summary: " + WindowLayouts.Summary(layout);
    }

    private static string? LayoutIndexCheck(PaletteWindow palette)
    {
        var before = Settings.Data.Clone();
        try
        {
            var next = Settings.Data.Clone();
            next.WindowCommands = true;
            Settings.Update(next);
            var saved = PaletteWindow.SaveLayout("Deep Work", new() { new AppPlacement { App = @"C:\Apps\Code.exe", Name = "Visual Studio Code", X = 0, Width = 0.6 } });
            if (Settings.Snapshot() is not JsonObject json || json["windowsWindowLayouts"] is not JsonArray list || list.Count != 1
                || list[0]?["windows"]?[0]?["app"]?.ToString() != @"C:\Apps\Code.exe" || list[0]?["id"]?.ToString() != saved.Id.ToString().ToUpperInvariant())
                return "the key: " + Settings.Snapshot()?["windowsWindowLayouts"]?.ToJsonString();
            PaletteWindow.SaveLayout("deep work", new() { new AppPlacement { App = @"C:\Apps\Edge.exe", Name = "Edge" } });
            if (Settings.Data.WindowLayouts.Count != 1 || Settings.Data.WindowLayouts[0].Windows[0].Name != "Edge") return "saving under the same name doesn't replace it";
            palette.ReloadIndexes();
            if (!PumpUntil(() => palette.TestQuery("deep work").FirstOrDefault()?.Action == saved.Action, TimeSpan.FromSeconds(10)))
                return "the layout in root search: " + palette.TestQuery("deep work").FirstOrDefault()?.Action;
            if (palette.TestQuery("save current layout").FirstOrDefault()?.Action != WindowLayouts.SaveAction) return "Save Current Layout…";
            return WindowCommands.Glyph("layout:x") == WindowCommands.Glyph("left") ? "the layouts' glyph" : null;
        }
        finally
        {
            Settings.Update(before);
            palette.ReloadIndexes();
        }
    }

    private static string? LayoutRunCheck(PaletteWindow palette)
    {
        var exe = Environment.ProcessPath!;
        var marker = Path.Combine(Settings.LocalDirectory, "layout-helper.txt");
        File.WriteAllText(marker, "");
        Process? helper = null;
        int launches = 0;
        WindowLayouts.TestLaunch = p =>
        {
            launches++;
            var start = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in new[] { "--live-helper", "window", marker }) start.ArgumentList.Add(a);
            helper = Process.Start(start);
            return helper != null;
        };
        try
        {
            if (SwitchWindows.Enumerate().Any(w => string.Equals(w.ExePath, exe, StringComparison.OrdinalIgnoreCase))) return null; // another test's window of this exe: can't tell them apart
            var areas = WindowLayouts.Ordered(WindowCommands.WorkAreas());
            var placement = new AppPlacement { App = exe, Name = "Layout helper", X = 0.1, Y = 0.1, Width = 0.3, Height = 0.4 };
            var layout = new AppLayout { Name = "Helper", Windows = new() { placement } };
            string? result = "not done";
            bool done = false;
            WindowLayouts.Apply(layout, palette.Dispatcher, r => { result = r; done = true; });
            if (!PumpUntil(() => done, TimeSpan.FromSeconds(25))) return "the first run didn't finish";
            if (result != null) return "first run: " + result;
            if (launches != 1 || helper == null) return $"{launches} launches";
            var window = SwitchWindows.Enumerate().FirstOrDefault(w => w.ProcessId == (uint)helper.Id);
            if (window == null) return "the helper's window isn't listed";
            var target = WindowLayouts.Target(placement, areas);
            if (WindowCommands.VisibleFrame(window.Handle) is not { } frame || !WindowCommands.Near(frame, target)) return $"placed at {WindowCommands.VisibleFrame(window.Handle)}, not {target}";

            placement.X = 0.5;
            placement.Width = 0.25;
            done = false;
            WindowLayouts.Apply(layout, palette.Dispatcher, r => { result = r; done = true; });
            if (!PumpUntil(() => done, TimeSpan.FromSeconds(10))) return "the second run didn't finish";
            if (result != null || launches != 1) return $"second run: {result ?? "ok"}, {launches} launches";
            target = WindowLayouts.Target(placement, areas);
            return WindowCommands.VisibleFrame(window.Handle) is { } moved && WindowCommands.Near(moved, target) ? null : $"moved to {WindowCommands.VisibleFrame(window.Handle)}, not {target}";
        }
        finally
        {
            WindowLayouts.TestLaunch = null;
            try { if (helper is { HasExited: false }) { helper.Kill(); helper.WaitForExit(3000); } } catch (InvalidOperationException) { }
            helper?.Dispose();
        }
    }
}
