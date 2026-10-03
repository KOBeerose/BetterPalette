// Named checks for --selftest: each is "ok" or "FAIL: why", reported under "checks" and asserted by
// windows/test.ps1 (so a feature lands with its test, as ROADMAP asks). Pure logic only: no window,
// no network, nothing written outside the test run's own temp folder.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace BetterPalette;

internal static class SelfTestChecks
{
    public static JsonObject Run(PaletteWindow palette, JsonObject report)
    {
        var checks = new JsonObject();
        void Check(string name, Func<string?> body)
        {
            string result;
            try { result = body() is { } why ? "FAIL: " + why : "ok"; }
            catch (Exception e) { result = $"FAIL: {e.GetType().Name}: {e.Message}"; }
            checks[name] = result;
        }

        // ---- settings.json shared with the Mac ----------------------------------------------------
        Check("settings: mac file", () =>
        {
            // A Mac settings.json: Carbon hotkeys, bundle ids, upper-case quicklink ids, Mac-only keys.
            const string mac = """
            {
              "hotkey": {"keyCode": 49, "modifiers": 6144},
              "clipboardHotkey": {"keyCode": 9, "modifiers": 6144},
              "showMenuBarIcon": false,
              "clipboardIgnoredApps": ["com.bitwarden.desktop"],
              "quicklinks": [{"id": "0F8FAD5B-D9CB-469F-A165-70867728950E", "name": "Docs", "url": "https://example.com/{argument}", "keyword": "docs", "tags": []}],
              "aliases": {"quicklink:0F8FAD5B-D9CB-469F-A165-70867728950E": "dd"},
              "snippetExpansion": true
            }
            """;
            var o = (JsonObject)JsonNode.Parse(mac)!;
            Settings.Migrate(o);
            var d = o.Deserialize<SettingsData>(Settings.Json)!;
            if (d.Hotkey != "Ctrl+Space") return $"hotkey {d.Hotkey}";
            if (d.ShowTrayIcon) return "showMenuBarIcon not read";
            if (!d.IgnoresClipboardFrom("Bitwarden") || !d.IgnoresClipboardFrom("KeePassXC")) return "built-in password managers not applied";
            if (d.Quicklinks[0].Action != "quicklink:0F8FAD5B-D9CB-469F-A165-70867728950E") return d.Quicklinks[0].Action;
            var back = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject();
            if (back["hotkey"] is not JsonObject) return "the Mac's hotkey object was not kept";
            if (back["clipboardHotkey"] is not JsonObject) return "the Mac's clipboardHotkey object was not kept";
            if (back["snippetExpansion"]?.GetValue<bool>() != true) return "a Mac-only key was dropped";
            if (back["quicklinks"]![0]!["id"]!.GetValue<string>() != "0F8FAD5B-D9CB-469F-A165-70867728950E") return "quicklink id case";
            if (back.ContainsKey("showTrayIcon") || back.ContainsKey("translucency")) return "old Windows key names written";
            return null;
        });

        Check("settings: legacy windows file", () =>
        {
            const string old = """
            {"hotkey": "Alt+Space", "clipboardHotkey": "Ctrl+Shift+V", "showTrayIcon": false, "translucency": false,
             "aliases": {"sys:signout": "bye", "quicklink:0f8fad5b-d9cb-469f-a165-70867728950e": "dd"},
             "favorites": [{"kind": 7, "title": "Sign Out", "subtitle": "", "action": "sys:signout"}]}
            """;
            var o = (JsonObject)JsonNode.Parse(old)!;
            Settings.Migrate(o);
            var d = o.Deserialize<SettingsData>(Settings.Json)!;
            if (d.Hotkey != "Alt+Space" || d.ClipboardHotkey != "Ctrl+Shift+V") return $"hotkeys {d.Hotkey} / {d.ClipboardHotkey}";
            if (d.ShowTrayIcon || d.Translucency) return "tray/translucency not migrated";
            if (!d.Aliases.ContainsKey("sys:logout") || !d.Aliases.ContainsKey("quicklink:0F8FAD5B-D9CB-469F-A165-70867728950E")) return "aliases " + string.Join(",", d.Aliases.Keys);
            if (d.Favorites[0].Action != "sys:logout") return d.Favorites[0].Action;
            var back = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject();
            if (back.ContainsKey("hotkey")) return "wrote a string hotkey the Mac can't decode";
            return null;
        });

        // ---- Files ----------------------------------------------------------------------------------
        Check("files: paths", () =>
        {
            foreach (var p in new[] { "~", @"~\Docs", "~/Docs", @"C:\", "d:/x", @"\\server\share" }) if (!FileSearch.IsPath(p)) return $"{p} not a path";
            foreach (var p in new[] { "notepad", "c:", "~x", "2*(3+4)" }) if (FileSearch.IsPath(p)) return $"{p} taken for a path";
            var dir = Path.Combine(Settings.LocalDirectory, "browse-test");
            Directory.CreateDirectory(Path.Combine(dir, "beta"));
            Directory.CreateDirectory(Path.Combine(dir, "zeta"));
            File.WriteAllText(Path.Combine(dir, "alpha.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "bravo.txt"), "x");
            var hidden = Path.Combine(dir, "hidden.txt");
            File.WriteAllText(hidden, "x");
            File.SetAttributes(hidden, FileAttributes.Hidden);
            var all = string.Join(",", FileSearch.Browse(dir + @"\").Select(Path.GetFileName));
            if (all != "beta,zeta,alpha.txt,bravo.txt") return "browse " + all;
            var b = string.Join(",", FileSearch.Browse(Path.Combine(dir, "b")).Select(Path.GetFileName));
            if (b != "beta,bravo.txt") return "prefix " + b;
            if (FileSearch.Useful(@"C:\Users\me\AppData\Local\x.txt") || FileSearch.Useful(@"C:\Users\me\.cargo\x.txt") || !FileSearch.Useful(@"C:\Users\me\Documents\report.pdf")) return "noise filter";
            var sql = FileSearch.Sql(FileSearch.Words("it's \"q1\" re*port"), "name");
            if (!sql.Contains("CONTAINS(System.FileName, '\"its*\" AND \"q1*\" AND \"report*\"')", StringComparison.Ordinal)) return sql;
            return null;
        });
        Check("files: root fallback", () =>
        {
            var hits = palette.TestQuery("quarterly report zz");
            int files = hits.FindIndex(h => h.Action == "cmd:files:quarterly report zz");
            int web = hits.FindIndex(h => h.Kind == Core.Kind.Web);
            return files >= 0 && web > files ? null : $"files at {files}, web at {web}";
        });
        Check("files: windows search", () =>
        {
            using var search = new FileSearch(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            var found = search.QueryNow("desktop", byContent: false); // it answers, even when nothing matches
            report["filesWindowsSearch"] = $"{found.Count} results for \"desktop\"";
            return null;
        });

        // ---- Brand Icons ---------------------------------------------------------------------------
        Check("logos", () =>
        {
            var index = new Core.CoreIndex();
            int count = LogoCatalog.Load(index);
            index.FinishLoading();
            if (count < 3000) return $"only {count} logos (build.ps1 packs .examples\\simple-icons)";
            var failed = LogoCatalog.All.Keys.Where(slug => LogoCatalog.Outline(slug) == null).ToList();
            if (failed.Count > 0) return $"{failed.Count} paths didn't parse: {string.Join(", ", failed.Take(5))}";
            var top = index.Query("github", 3).FirstOrDefault();
            if (top?.Action != "logo:github") return "\"github\" → " + top?.Action;
            if (LogoCatalog.Svg("github")?.Contains("<svg", StringComparison.Ordinal) != true) return "svg slice";
            if (LogoCatalog.Png("github", 64, "181717") is not { Length: > 100 }) return "png";
            if (LogoCatalog.DisplayColor("000000") == System.Windows.Media.Colors.Black) return "black logos would vanish on the dark palette";
            report["logos"] = count;
            return null;
        });

        // ---- Commands: alias prompt, hotkey entry, hide from search, shortcut sheet, section jumps ----
        Check("commands: ctrl+k", () =>
        {
            var actions = palette.TestActions("notepad");
            foreach (var want in new[] { "Set Alias…", "Set Hotkey…", "Hide from Search" })
                if (!actions.Contains(want)) return $"no {want} in {string.Join(", ", actions)}";
            return null;
        });
        Check("commands: alias prompt", () =>
        {
            var (mode, top) = palette.TestAliasPrompt("notepad", "zqnp");
            return mode == "prompt" && top == "Notepad" ? null : $"mode {mode}, \"zqnp\" → {top}";
        });
        Check("commands: hidden apps", () =>
        {
            var all = new Core.CoreIndex();
            int before = Providers.Apps(all);
            all.FinishLoading();
            var first = all.Query("notepad", 1).FirstOrDefault(h => h.Kind == Core.Kind.App);
            if (first == null) return "no notepad to hide";
            var hiddenIndex = new Core.CoreIndex();
            int after = Providers.Apps(hiddenIndex, hidden: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { first.Action });
            hiddenIndex.FinishLoading();
            if (after != before - 1) return $"{before} → {after}";
            return hiddenIndex.Query("notepad", 5).Any(h => h.Action == first.Action) ? "still found" : null;
        });
        Check("commands: sheet and jumps", () =>
        {
            var (sheet, jump) = palette.TestSheetAndJump("section", "notepad");
            if (sheet != "Alt+↑ Alt+↓") return "sheet " + sheet;
            // "notepad": Results (Notepad, Computer Management), then "Use “notepad” with…" at row 2.
            return jump == 2 ? null : $"Alt+↓ landed on {jump}";
        });

        // ---- Deep links, inhibit ---------------------------------------------------------------------
        Check("deep links", () =>
        {
            var cases = new (string Link, string Want)[]
            {
                ("betterpalette://open", "open:"), ("betterpalette://search?q=100%20usd", "search:100 usd"), ("betterpalette://search?q=a+b", "search:a b"),
                ("betterpalette://mode/clipboard", "mode:clipboard"), ("betterpalette://run?action=sys:lock", "run:sys:lock"),
                ("betterpalette://settings/ai", "settings:ai"), ("BetterPalette://settings", "settings:"), ("betterpalette://nope", "-"), ("https://example.com", "-"),
            };
            foreach (var (link, want) in cases)
            {
                var got = DeepLinks.Parse(link) is { } p ? $"{p.Verb}:{p.Argument}" : "-";
                if (got != want) return $"{link} → {got}";
            }
            return DeepLinks.FromArgs(new[] { "--settings", "betterpalette://open" }) == "betterpalette://open" ? null : "args";
        });
        Check("inhibit", () =>
        {
            var s = new SettingsData { InhibitApps = new() { "MyVm.exe", "com.parallels.desktop.console" } };
            if (Inhibit.Match("mstsc", s) == null || Inhibit.Match("VirtualBoxVM", s) == null) return "built-ins";
            if (Inhibit.Match("MyVm", s) == null) return "user entry";
            if (Inhibit.Match("notepad", s) != null || Inhibit.Match("com.parallels.desktop.console", s) != null) return "false match";
            return null;
        });

        // ---- Settings window -----------------------------------------------------------------------
        Check("settings window", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var cards = w.AllCards();
                if (cards.Count < 30) return $"only {cards.Count} cards";
                if (cards.FirstOrDefault(c => c.Card.Header.Length == 0) is { Card: not null } blank) return $"a card without a header on {blank.Page.Title}";
                var hotkeys = w.Search("hotkey").Take(3).Select(h => h.Header).ToList();
                if (!hotkeys.Contains("Open BetterPalette") || !hotkeys.Contains("Clipboard hotkey")) return "search \"hotkey\" → " + string.Join(", ", hotkeys);
                foreach (var (query, header) in new[] { ("activation", "Open BetterPalette"), ("password", "Never record copies from these apps"), ("gpu", "Draw with the GPU"), ("ollama", "Provider") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                return null;
            }
            finally { w.Close(); }
        });

        WindowManagement(Check, palette);
        return checks;
    }

    /// <summary>Window commands, Switch Windows and Running Applications (PARITY items 8 and 9): geometry and the
    /// window filter on made-up inputs, the palette modes on a made-up list, the settings keys and page. No real
    /// window is moved, closed or activated; the one real enumeration only reads.</summary>
    private static void WindowManagement(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var area = new Frame(0, 0, 1920, 1040);
        string? Expect(string what, Frame? got, string want) => got?.ToString() == want ? null : $"{what}: {got?.ToString() ?? "null"}, want {want}";

        Check("window commands: halves cycle", () =>
        {
            var half = WindowCommands.Target("left", new Frame(100, 100, 500, 400), area);
            var third = WindowCommands.Target("left", half!.Value, area);
            var twoThirds = WindowCommands.Target("left", third!.Value, area);
            var back = WindowCommands.Target("left", twoThirds!.Value, area);
            return Expect("left", half, "0,0 960x1040") ?? Expect("left again", third, "0,0 640x1040")
                ?? Expect("left a third time", twoThirds, "0,0 1280x1040") ?? Expect("left a fourth time", back, "0,0 960x1040")
                ?? Expect("right", WindowCommands.Target("right", new Frame(0, 0, 10, 10), area), "960,0 960x1040")
                ?? Expect("top", WindowCommands.Target("top", new Frame(0, 0, 10, 10), area), "0,0 1920x520")
                ?? Expect("bottom", WindowCommands.Target("bottom", new Frame(0, 0, 10, 10), area), "0,520 1920x520");
        });

        Check("window commands: thirds, quarters, sizes, custom", () =>
        {
            var any = new Frame(100, 100, 500, 400);
            Frame? T(string id) => WindowCommands.Target(id, any, area);
            return Expect("third2", T("third2"), "640,0 640x1040") ?? Expect("third3", T("third3"), "1280,0 640x1040")
                ?? Expect("twothirds2", T("twothirds2"), "640,0 1280x1040") ?? Expect("q4", T("q4"), "960,520 960x520")
                ?? Expect("centerhalf", T("centerhalf"), "480,0 960x1040") ?? Expect("maximize", T("maximize"), "0,0 1920x1040")
                ?? Expect("almost", T("almost"), "96,52 1728x936") ?? Expect("reasonable", T("reasonable"), "384,156 1152x728")
                ?? Expect("center", T("center"), "710,320 500x400")
                ?? Expect("custom 60%", WindowCommands.Target("custom:x", any, area, 0, new Frame(0, 0, 0.6, 1)), "0,0 1152x1040")
                ?? (WindowCommands.Target("nope", any, area) is { } odd ? $"unknown id gave {odd}" : null);
        });

        Check("window commands: gap", () =>
        {
            var left = WindowCommands.Target("left", new Frame(0, 0, 10, 10), area, 10);
            return Expect("left", left, "10,10 945x1020")
                ?? Expect("right", WindowCommands.Target("right", new Frame(0, 0, 10, 10), area, 10), "965,10 945x1020")
                ?? Expect("left again (cycles with the gap)", WindowCommands.Target("left", left!.Value, area, 10), "10,10 627x1020");
        });

        Check("window commands: frame bounds", () =>
        {
            // GetWindowRect includes ~7 px invisible borders left, right and bottom; the visible frame doesn't.
            var window = new Native.Win32.RECT { Left = 100, Top = 100, Right = 900, Bottom = 700 };
            var visible = new Native.Win32.RECT { Left = 107, Top = 100, Right = 893, Bottom = 693 };
            var r = WindowCommands.ToWindowRect(new Frame(0, 0, 960, 1040), window, visible);
            var got = $"{r.Left},{r.Top},{r.Right},{r.Bottom}";
            return got == "-7,0,967,1047" ? null : got;
        });

        Check("window commands: next display", () =>
        {
            var b = new Frame(-1280, 200, 1280, 984);
            var both = new[] { area, b };
            if (WindowCommands.OtherDisplay(both, area, next: true) != b) return "next from the right monitor";
            if (WindowCommands.OtherDisplay(both, b, next: true) != area) return "next from the left monitor";
            if (WindowCommands.OtherDisplay(both, area, next: false) != b) return "previous";
            if (WindowCommands.OtherDisplay(new[] { area }, area, next: true) != null) return "one monitor";
            return Expect("moved to the left monitor", WindowCommands.Moved(new Frame(960, 0, 960, 1040), area, b), "-640,200 960x984");
        });

        Check("switch windows: filter", () =>
        {
            var app = new WindowFacts(Visible: true, HasOwner: false, ExStyle: 0, ClassName: "Notepad", TitleLength: 7, Cloak: 0, OnCurrentDesktop: true, TaskListDeleted: false, Ours: false);
            var cases = new (string Name, WindowFacts Facts, WindowPlace Want)[]
            {
                ("app window", app, WindowPlace.Here),
                ("hidden", app with { Visible = false }, WindowPlace.Skip),
                ("tool window", app with { ExStyle = Native.Win32.WS_EX_TOOLWINDOW }, WindowPlace.Skip),
                ("no-activate", app with { ExStyle = Native.Win32.WS_EX_NOACTIVATE }, WindowPlace.Skip),
                ("owned dialog", app with { HasOwner = true }, WindowPlace.Skip),
                ("owned, WS_EX_APPWINDOW", app with { HasOwner = true, ExStyle = Native.Win32.WS_EX_APPWINDOW }, WindowPlace.Here),
                ("untitled", app with { TitleLength = 0 }, WindowPlace.Skip),
                ("ours", app with { Ours = true }, WindowPlace.Skip),
                ("dropped from the taskbar", app with { TaskListDeleted = true }, WindowPlace.Skip),
                ("CoreWindow", app with { ClassName = "Windows.UI.Core.CoreWindow" }, WindowPlace.Skip),
                ("taskbar", app with { ClassName = "Shell_TrayWnd" }, WindowPlace.Skip),
                ("cloaked by its app (preloaded Store frame)", app with { Cloak = Native.Dwm.CloakedApp }, WindowPlace.Skip),
                ("cloaked by the shell, another desktop", app with { Cloak = Native.Dwm.CloakedShell, OnCurrentDesktop = false }, WindowPlace.OtherDesktop),
                ("cloaked by the shell, this desktop", app with { Cloak = Native.Dwm.CloakedShell, OnCurrentDesktop = true }, WindowPlace.Skip),
                ("cloaked by the shell, unknown desktop", app with { Cloak = Native.Dwm.CloakedShell, OnCurrentDesktop = null }, WindowPlace.Skip),
            };
            var wrong = cases.Where(c => SwitchWindows.Include(c.Facts) != c.Want).Select(c => $"{c.Name} → {SwitchWindows.Include(c.Facts)}").ToList();
            return wrong.Count == 0 ? null : string.Join("; ", wrong);
        });

        var fake = FakeWindows();
        Check("switch windows: order and search", () =>
        {
            string Ids(IEnumerable<SwitchWindow> list) => string.Join(",", list.Select(w => w.Handle.ToInt64()));
            var sorted = SwitchWindows.Sorted(fake.AsEnumerable().Reverse());
            if (Ids(sorted) != "101,102,103,104,105") return "sorted " + Ids(sorted);
            foreach (var (query, want) in new[] { ("pal", "101,102"), ("edge manual", "103"), ("term", "102"), ("DOWNLOADS", "105"), ("zz", ""), ("", "101,102,103,104,105") })
            {
                var got = Ids(SwitchWindows.Search(sorted, query));
                if (got != want) return $"search \"{query}\" → {got}, want {want}";
            }
            var apps = SwitchWindows.Apps(sorted);
            var names = string.Join(",", apps.Select(a => $"{a.Name}:{a.Windows.Count}"));
            return names == "File Explorer:1,Microsoft Edge:2,Notepad:1,Windows Terminal:1" ? null : "apps " + names;
        });

        Check("switch windows: palette modes", () =>
        {
            var (windows, running, jumps) = palette.TestWindowModes(FakeWindows(), "");
            const string wantWindows = "Current Desktop,Minimized,Other Desktops | BetterPalette — Pull Request #42,~/Coding/BetterPalette [Maximized],"
                + "Raycast Manual — Window Management,Groceries [Minimized],Downloads [Other Desktop] | Switch to Window [↵],Minimize [Ctrl+↵],"
                + "Maximize [Shift+↵],Close Window [Ctrl+Shift+W],Quit Microsoft Edge [Ctrl+Q],Force Quit Microsoft Edge…,Copy Title [Ctrl+Shift+C]";
            const string wantRunning = " | File Explorer,Microsoft Edge,Notepad [Minimized],Windows Terminal | Switch to File Explorer [↵],"
                + "Quit File Explorer [Ctrl+↵],Minimize Windows [Shift+↵],Force Quit File Explorer…";
            if (windows != wantWindows) return "windows: " + windows;
            if (running != wantRunning) return "running: " + running;
            var (searched, _, _) = palette.TestWindowModes(FakeWindows(), "edge manual");
            if (!searched.StartsWith(" | Raycast Manual — Window Management | Switch to Window", StringComparison.Ordinal)) return "search: " + searched;
            return jumps == "Windows,Running,Running,Running" ? null : "keywords: " + jumps;
        });

        Check("switch windows: enumerate (read-only)", () =>
        {
            var list = SwitchWindows.Enumerate();
            if (list.Any(w => w.ProcessId == (uint)Environment.ProcessId)) return "listed BetterPalette's own window";
            if (list.Any(w => w.Title.Length == 0 || w.ExePath.Length == 0)) return "a window without a title or exe";
            return null;
        });

        Check("settings: window management keys", () =>
        {
            // A Mac settings.json's window keys (macos/Sources/Settings.swift: WindowLayout, windowGap, quitExcludedApps).
            const string mac = """
            {
              "windowCommands": true,
              "windowGap": 8,
              "customLayouts": [{"id": "6F9619FF-8B86-D011-B42D-00C04FC964FF", "name": "Left 60%", "x": 0, "y": 0, "width": 0.6, "height": 1}],
              "quitExcludedApps": ["com.spotify.client", "Spotify"]
            }
            """;
            var o = (JsonObject)JsonNode.Parse(mac)!;
            Settings.Migrate(o);
            var d = o.Deserialize<SettingsData>(Settings.Json)!;
            if (!d.WindowCommands || d.WindowGap != 8) return $"windowCommands {d.WindowCommands}, windowGap {d.WindowGap}";
            if (d.CustomLayouts.Count != 1 || d.CustomLayouts[0].Width != 0.6 || d.CustomLayouts[0].Name != "Left 60%") return "customLayouts not read";
            if (d.CustomLayouts[0].Action != "window:custom:6F9619FF-8B86-D011-B42D-00C04FC964FF") return d.CustomLayouts[0].Action;
            if (!d.KeepsRunningOnQuitAll("spotify") || d.KeepsRunningOnQuitAll("Teams")) return "quitExcludedApps";
            var layout = JsonSerializer.SerializeToNode(d, Settings.Json)!["customLayouts"]![0]!.AsObject();
            var keys = string.Join(",", layout.Select(p => p.Key));
            if (keys != "id,name,x,y,width,height") return "layout keys " + keys; // Swift's decoder needs every one
            if (layout["id"]!.GetValue<string>() != "6F9619FF-8B86-D011-B42D-00C04FC964FF") return "layout id case";
            var defaults = new SettingsData();
            if (defaults.WindowCommands || defaults.WindowGap != 0 || defaults.CustomLayouts.Count != 0) return "defaults differ from the Mac's";
            var words = $"{string.Join(",", defaults.Keywords["windows"])} {string.Join(",", defaults.Keywords["running"])}";
            return words == "win ra,running,quit" ? null : "keywords " + words;
        });

        Check("window commands: indexed", () =>
        {
            // A throwaway index (the core can't free one; this is the self-test's own process).
            var on = new Core.CoreIndex();
            Providers.Commands(on, new SettingsData { WindowCommands = true, CustomLayouts = { new WindowLayout { Name = "Left 60%", Width = 0.6 } } });
            on.FinishLoading();
            int count = on.Catalog.Count(h => h.Kind == Core.Kind.Window);
            if (count != WindowCommands.All.Length + 1) return $"{count} window commands";
            if (on.Query("left half").FirstOrDefault()?.Action != "window:left") return "\"left half\" → " + on.Query("left half").FirstOrDefault()?.Action;
            var off = new Core.CoreIndex();
            Providers.Commands(off, new SettingsData());
            if (off.Catalog.Any(h => h.Kind == Core.Kind.Window)) return "listed while off";
            return off.Find("cmd:windows") != null && off.Find("cmd:running") != null ? null : "Switch Windows or Running Applications missing";
        });

        Check("settings: window management page", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var headers = w.AllCards().Where(c => c.Page.Id == "Windows").Select(c => c.Card.Header).ToList();
                foreach (var want in new[] { "Switch Windows", "Running Applications", "Quit All leaves these running", "Window commands", "Gap between windows", "Custom layouts" })
                {
                    if (!headers.Contains(want)) return $"no \"{want}\" card (has {string.Join(", ", headers)})";
                }
                foreach (var (query, header) in new[] { ("gap", "Gap between windows"), ("virtual desktop", "Switch Windows"), ("layout", "Custom layouts"), ("force quit", "Running Applications") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                w.ShowPage("Windows");
                return null;
            }
            finally { w.Close(); }
        });
    }

    /// <summary>Five windows in four apps: two on this desktop (one maximized), a minimized one, one on another desktop.</summary>
    private static List<SwitchWindow> FakeWindows() => new()
    {
        new((IntPtr)101, 11, "Microsoft Edge", @"C:\Edge\msedge.exe", "BetterPalette — Pull Request #42") { Order = 0 },
        new((IntPtr)102, 12, "Windows Terminal", @"C:\Terminal\WindowsTerminal.exe", "~/Coding/BetterPalette") { Order = 1, Maximized = true },
        new((IntPtr)103, 11, "Microsoft Edge", @"C:\Edge\msedge.exe", "Raycast Manual — Window Management") { Order = 2 },
        new((IntPtr)104, 13, "Notepad", @"C:\Windows\notepad.exe", "Groceries") { Order = 5, Minimized = true },
        new((IntPtr)105, 14, "File Explorer", @"C:\Windows\explorer.exe", "Downloads") { Order = 9, OtherDesktop = true },
    };
}
