// Switch Windows (`win`) and Running Applications (`ra`, `running`, `quit`) in the palette, ported from
// macos/Sources/Palette.swift (loadWindows, refreshWindows, the .running mode and their ⌘K lists). The lists
// come from SwitchWindows.cs; this file only turns them into rows and actions. Same class as
// PaletteWindow.xaml.cs, split only to keep files readable.
//
// Shortcuts, the Mac's with Ctrl for ⌘ (SCOPE's "primary" rule):
//   Switch Windows: ↵ switch, Ctrl+↵ minimize/restore, Shift+↵ maximize/restore down (the Mac's Toggle
//   Fullscreen), Ctrl+Shift+W close, Ctrl+Q quit the app, Ctrl+Shift+C copy the title. Ctrl+W still closes the
//   palette, which is why closing a window takes Shift, as on the Mac. Windows has no Hide (⌘H): Force Quit
//   takes its place in Ctrl+K.
//   Running Applications: ↵ switch, Ctrl+↵ quit, Shift+↵ minimize/restore its windows (the Mac's Hide), and
//   Ctrl+K → Force Quit, Keep Running on Quit All.

using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const string GlyphWindows = "", GlyphRunning = "";

    private List<SwitchWindow> windowsShown = new();
    private List<RunningApp> appsShown = new();

    /// <summary>Enumerates in the background; the list updates in place (selection kept) when it changed.</summary>
    private void LoadWindows(int delayMs = 0) =>
        SwitchWindows.Reload(Dispatcher, () => { if (Mode is Mode.Windows or Mode.Running) RefreshKeepingSelection(); }, delayMs);

    private void RefreshKeepingSelection()
    {
        var action = SelectedHit?.Action;
        int at = Results.SelectedIndex;
        Refresh();
        int i = action == null ? -1 : hits.FindIndex(h => h.Action == action);
        Select(i >= 0 ? i : Math.Min(Math.Max(at, 0), Math.Max(rows.Count - 1, 0)));
        SelectionChanged();
    }

    private void RefreshWindows()
    {
        windowsShown = SwitchWindows.Search(SwitchWindows.Cached, Query);
        hits = windowsShown.Select(w => new Hit(Kind.Window, w.DisplayTitle, w.App, w.Action)).ToList();
        rows = new List<Row>(windowsShown.Count);
        // Group headers only when there's more than one group, as on the Mac.
        bool sectioned = windowsShown.Select(w => w.Group).Distinct().Count() > 1;
        int last = -1;
        foreach (var w in windowsShown)
        {
            var exe = w.ExePath;
            rows.Add(new Row
            {
                Title = w.DisplayTitle,
                Subtitle = w.Title.Length == 0 ? "" : w.App,
                Accessory = w.Status,
                Glyph = GlyphWindows,
                Section = sectioned && w.Group != last ? SwitchWindow.GroupNames[w.Group] : null,
                LazyIcon = r => icons?.Request(exe, r),
            });
            last = w.Group;
        }
        if (rows.Count == 0)
        {
            var empty = !SwitchWindows.LoadedOnce ? "Reading windows…" : Query.Trim().Length == 0 ? "No windows open" : "No windows match";
            rows.Add(new Row { Title = empty, Glyph = GlyphWindows });
        }
    }

    private void RefreshRunning()
    {
        var q = Query.Trim();
        appsShown = SwitchWindows.Apps(SwitchWindows.Cached)
            .Where(a => q.Length == 0 || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || a.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        hits = appsShown.Select(a => new Hit(Kind.Command, a.Name, RunningSubtitle(a), a.Action)).ToList();
        rows = appsShown.Select(a =>
        {
            var exe = a.ExePath;
            return new Row { Title = a.Name, Subtitle = RunningSubtitle(a), Accessory = RunningAccessory(a), Glyph = GlyphRunning, LazyIcon = r => icons?.Request(exe, r) };
        }).ToList();
        if (rows.Count == 0)
        {
            var empty = !SwitchWindows.LoadedOnce ? "Reading running apps…" : q.Length == 0 ? "No apps with windows" : "No apps match";
            rows.Add(new Row { Title = empty, Glyph = GlyphRunning });
        }
    }

    private static string RunningSubtitle(RunningApp a) => a.Windows.Count == 1 ? a.Windows[0].Title : $"{a.Windows.Count} windows";

    /// <summary>"Active" for the app you opened the palette over; then whether Quit All leaves it, or it's all minimized.</summary>
    private string RunningAccessory(RunningApp a) =>
        a.Windows.Any(w => w.Handle == previousForeground) ? "Active"
        : !a.Windows[0].UnresolvedFrame && Settings.Data.KeepsRunningOnQuitAll(a.ProcessName) ? "Kept by Quit All"
        : a.AllMinimized ? "Minimized" : "";

    private string WindowsFooter()
    {
        if (!SwitchWindows.LoadedOnce) return "Reading windows…";
        return Mode == Mode.Windows
            ? $"{windowsShown.Count} window{(windowsShown.Count == 1 ? "" : "s")}"
            : $"{appsShown.Count} app{(appsShown.Count == 1 ? "" : "s")}";
    }

    /// <summary>Switching and maximizing leave the palette (the window comes to the front first, while the palette
    /// may still hand over the foreground); the rest keep it open on the updated list, to tidy up several in a row.</summary>
    private List<PaletteAction> WindowModeActions()
    {
        if (SelectedHit is not { } hit) return new();
        void Leave(string? problem)
        {
            HidePalette();
            if (problem != null) Hud.Show(problem);
        }
        void Stay(string? problem, int reloadMs)
        {
            if (problem != null) Hud.Show(problem);
            LoadWindows(reloadMs);
        }
        if (Mode == Mode.Windows && SwitchWindows.Find(hit.Action) is { } w)
        {
            var app = w.App;
            var mine = SwitchWindows.AppWindows(w).ToList();
            return new()
            {
                new("Switch to Window", "↵", () => Leave(SwitchWindows.Focus(w))),
                new(w.Minimized ? "Restore" : "Minimize", "Ctrl+↵", () => { SwitchWindows.Minimize(w, !w.Minimized); Stay(null, 150); }),
                new(w.Maximized ? "Restore Down" : "Maximize", "Shift+↵", () => Leave(SwitchWindows.ToggleMaximize(w))),
                new("Close Window", "Ctrl+Shift+W", () => Stay(SwitchWindows.Close(new[] { w }), 400)),
                new($"Quit {app}", "Ctrl+Q", () => Stay(SwitchWindows.Close(mine), 400)),
                new($"Force Quit {app}…", "", () => Stay(SwitchWindows.ForceQuit(app, w.ExePath, mine.Select(x => x.ProcessId)), 400)),
                new("Copy Title", "Ctrl+Shift+C", () => Copy(w.DisplayTitle)),
            };
        }
        if (Mode == Mode.Running && appsShown.FirstOrDefault(a => a.Action == hit.Action) is { } a)
        {
            var front = a.Windows.FirstOrDefault(x => !x.Minimized) ?? a.Windows[0];
            var list = new List<PaletteAction>
            {
                new($"Switch to {a.Name}", "↵", () => Leave(SwitchWindows.Focus(front))),
                new($"Quit {a.Name}", "Ctrl+↵", () => Stay(SwitchWindows.Close(a.Windows), 400)),
                new(a.AllMinimized ? "Restore Windows" : "Minimize Windows", "Shift+↵", () =>
                {
                    foreach (var x in a.Windows) SwitchWindows.Minimize(x, !a.AllMinimized);
                    Stay(null, 150);
                }),
                new($"Force Quit {a.Name}…", "", () => Stay(SwitchWindows.ForceQuit(a.Name, a.ExePath, a.Windows.Select(x => x.ProcessId)), 400)),
            };
            // quitExcludedApps holds process names; a Store frame's (ApplicationFrameHost) would cover every Store app.
            if (!a.Windows[0].UnresolvedFrame && !AppWindows.IsShell(a.ProcessName))
            {
                bool kept = Settings.Data.KeepsRunningOnQuitAll(a.ProcessName);
                list.Add(new(kept ? "Let Quit All Close It" : "Keep Running on Quit All", "", () =>
                {
                    var next = Settings.Data.Clone();
                    next.QuitExcludedApps.RemoveAll(n => string.Equals(n.Replace(".exe", "", StringComparison.OrdinalIgnoreCase), a.ProcessName, StringComparison.OrdinalIgnoreCase));
                    if (!kept) next.QuitExcludedApps.Add(a.ProcessName);
                    Settings.Update(next);
                    Hud.Show(kept ? $"Quit All closes {a.Name} again" : $"Quit All leaves {a.Name} running (Settings → Window Management)");
                    Refresh(keepSelection: true);
                }));
            }
            return list;
        }
        return new();
    }

    // ---- Self-test ------------------------------------------------------------------------------

    /// <summary>Both modes on a made-up list (SwitchWindows.UseForTest: nothing is enumerated, focused or closed):
    /// "sections | rows | actions" for Switch Windows with `query`, then the same for Running Applications.</summary>
    internal (string Windows, string Running, string Jumps) TestWindowModes(List<SwitchWindow> fake, string query)
    {
        SwitchWindows.UseForTest(fake);
        string Describe()
        {
            Results.ItemsSource = rows;
            Results.SelectedIndex = 0;
            var sections = string.Join(",", rows.Where(r => r.Section != null).Select(r => r.Section));
            var list = string.Join(",", rows.Select(r => r.Accessory.Length == 0 ? r.Title : $"{r.Title} [{r.Accessory}]"));
            var actions = string.Join(",", Actions().Select(x => x.Shortcut.Length == 0 ? x.Title : $"{x.Title} [{x.Shortcut}]"));
            return $"{sections} | {list} | {actions}";
        }
        Enter(Mode.Windows);
        SetQuery(query);
        Refresh();
        var windows = Describe();
        Enter(Mode.Running);
        var running = Describe();
        var jumps = string.Join(",", new[] { "win x", "ra x", "running x", "quit x" }.Select(t => KeywordJump(t)?.Mode.ToString() ?? "-"));
        Enter(Mode.Root);
        return (windows, running, jumps);
    }
}
