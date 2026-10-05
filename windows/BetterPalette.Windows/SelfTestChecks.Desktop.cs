// Checks for the desktop features (PARITY items 16-20): menu-item search, screenshots, uninstall, display modes and
// presets, CPU/memory pills, drag and drop, the context menu. Pure logic on made-up inputs wherever the real thing
// would change the PC: no display mode is changed, nothing is uninstalled or moved to the Recycle Bin, no menu is
// opened or invoked, nothing is dragged, and the screen isn't captured. The read-only parts (reading classic menu
// bars, listing display modes, the Uninstall keys, the Screenshots folder, process stats, building a context menu
// without showing it) run for real and say what they saw under "checkNotes".

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void DesktopChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        MenuChecks(Check, palette);
        UninstallChecks(Check, palette);
        DisplayChecks(Check, palette);
        ScreenshotChecks(Check, palette);
        StatsAndFileChecks(Check, palette);

        Check("settings: desktop keys (mac file)", () =>
        {
            const string mac = """
            {"appStats": false,
             "menuPins": {"com.apple.TextEdit": ["Format › Make Plain Text"], "notepad": ["File › Save"]},
             "displayPresets": {"Home": {"37D8832A-2D66-02CA-B9F7-8F30A301B230": 12}}}
            """;
            var o = (JsonObject)JsonNode.Parse(mac)!;
            Settings.Migrate(o);
            var d = o.Deserialize<SettingsData>(Settings.Json)!;
            if (d.AppStats || d.MenuPins.Count != 2 || d.DisplayPresets.Count != 0) return $"read: appStats {d.AppStats}, menuPins {d.MenuPins.Count}, presets {d.DisplayPresets.Count}";
            d.DisplayPresets["Work"] = new() { [@"\\?\DISPLAY#DEL1"] = new DisplayModeSpec { Width = 2560, Height = 1440, Frequency = 144 } };
            var back = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject();
            if (back["displayPresets"]?["Home"]?["37D8832A-2D66-02CA-B9F7-8F30A301B230"]?.GetValue<int>() != 12) return "the Mac's displayPresets changed";
            if (back["menuPins"]?["com.apple.TextEdit"]?[0]?.GetValue<string>() != "Format › Make Plain Text") return "a Mac menu pin was dropped";
            var mode = back["windowsDisplayPresets"]?["Work"]?[@"\\?\DISPLAY#DEL1"]?.AsObject();
            var keys = mode == null ? "-" : string.Join(",", mode.Select(kv => kv.Key));
            if (keys != "width,height,frequency,bitsPerPixel") return "preset keys " + keys;
            var again = back.Deserialize<SettingsData>(Settings.Json)!;
            if (again.DisplayPresets["Work"][@"\\?\DISPLAY#DEL1"].Frequency != 144 || again.AppStats) return "round trip";
            var defaults = new SettingsData();
            if (!defaults.AppStats || string.Join(",", defaults.Keywords["menu"]) != "m,menu") return "defaults";
            return null;
        });

        Check("desktop: root commands", () =>
        {
            foreach (var (q, action) in new[] { ("search menu items", "cmd:menu"), ("display resolution", "cmd:displays"), ("search screenshots", "cmd:screenshots") })
            {
                if (!palette.TestQuery(q).Any(h => h.Action == action)) return $"\"{q}\" doesn't find {action}";
            }
            return null;
        });

        Check("settings window: desktop cards", () =>
        {
            var next = Settings.Data.Clone();
            next.MenuPins["bptestapp"] = new() { "File › BP Test" };
            next.DisplayPresets["BP Test"] = new() { ["x"] = new DisplayModeSpec { Width = 800, Height = 600 } };
            Settings.Update(next);
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var cards = w.AllCards();
                foreach (var (page, header) in new[] { ("Palette", "CPU and memory on running apps"), ("Windows", "Search Menu Items"), ("Windows", "Pinned menu items"),
                                                       ("Windows", "Change Display Resolution"), ("Windows", "Display presets"), ("General", "Search Screenshots"), ("Keywords", "Search Menu Items") })
                {
                    if (!cards.Any(c => c.Page.Id == page && c.Card.Header == header)) return $"no “{header}” on {page}";
                }
                foreach (var (query, header) in new[] { ("cpu", "CPU and memory on running apps"), ("resolution", "Change Display Resolution"), ("screenshot", "Search Screenshots") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                var counts = w.DesktopListCounts();
                return counts == (1, 1) ? null : $"lists show {counts.Pins} pins, {counts.Presets} presets";
            }
            finally
            {
                w.Close();
                var clean = Settings.Data.Clone();
                clean.MenuPins.Remove("bptestapp");
                clean.DisplayPresets.Remove("BP Test");
                Settings.Update(clean);
            }
        });
    }

    // ---- Menu items (item 17) ------------------------------------------------------------------------

    private static void MenuChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("menu items: win32 text", () =>
        {
            foreach (var (raw, want) in new[]
            {
                ("&Open...\tCtrl+O", "Open…|Ctrl+O"), ("&Find && Replace...\tCtrl+H", "Find & Replace…|Ctrl+H"), ("E&xit", "Exit|"),
                ("Save &As\tCtrl+Shift+S", "Save As|Ctrl+Shift+S"), ("Zoom\bCtrl++", "Zoom|Ctrl++"), ("ファイル(&F)", "ファイル(F)|"), ("  Spaced  \t F5 ", "Spaced|F5"),
            })
            {
                var (title, shortcut) = MenuItems.ParseWin32Text(raw);
                if ($"{title}|{shortcut}" != want) return $"{raw.Replace("\t", "\\t").Replace("\b", "\\b")} → {title}|{shortcut}";
            }
            return null;
        });

        Check("menu items: tree walk and search (fake menus)", () =>
        {
            var set = PaletteWindow.SampleMenus();
            var paths = string.Join(";", set.Commands.Select(c => c.Path + (c.Shortcut.Length > 0 ? "=" + c.Shortcut : "")));
            const string want = "File › New=Ctrl+N;File › Open…=Ctrl+O;File › Save=Ctrl+S;File › Export › As PDF…;File › Exit;Edit › Cut=Ctrl+X;Edit › Copy=Ctrl+C;"
                + "Edit › Find & Replace…=Ctrl+H;View › Zoom › Zoom In=Ctrl+Plus;View › Zoom › Zoom Out=Ctrl+Minus;View › Status Bar";
            if (paths != want) return "walk " + paths; // disabled items (Undo, As HTML) and separators are left out
            if (set.Commands.First(c => c.Title == "Save").CommandId != 3 || set.Commands.Any(c => c.ViaAutomation)) return "command ids";
            if (set.Commands.First(c => c.Title == "As PDF…").Parent != "File › Export") return "parent";
            foreach (var (q, expect) in new[] { ("zoom", "Zoom In,Zoom Out"), ("pdf", "As PDF…"), ("export", "As PDF…"), ("FIND rep", "Find & Replace…"), ("ex", "Exit,As PDF…"), ("zz", "") })
            {
                var got = string.Join(",", MenuItems.Search(set.Commands, q).Select(c => c.Title));
                if (got != expect) return $"search \"{q}\" → {got}, want {expect}";
            }
            var pinned = MenuItems.PinnedFirst(set.Commands, new[] { "View › Status Bar", "File › Save" });
            if (pinned[0].Title != "Save" || pinned[1].Title != "Status Bar" || pinned.Count != set.Commands.Count) return "pins first: " + string.Join(",", pinned.Take(3).Select(c => c.Title));
            // Deeper than six levels, the walk stops (as the Mac's).
            MenuNode deep = new("leaf", "", true, Array.Empty<MenuNode>(), 9);
            for (int i = 0; i < 8; i++) deep = new MenuNode("level" + i, "", true, new[] { deep });
            return MenuItems.Flatten(new[] { deep }).Count == 0 ? null : "walked deeper than six levels";
        });

        Check("menu items: palette mode, pins and the empty search", () =>
        {
            var next = Settings.Data.Clone();
            next.MenuPins["notepad"] = new() { "File › Save" };
            next.MenuPins["com.apple.TextEdit"] = new() { "File › Save" }; // a Mac key in the same file: ignored here
            Settings.Update(next);
            try
            {
                var all = palette.TestMenuMode(PaletteWindow.SampleMenus(), "");
                const string wantStart = "Pinned,Notepad Menus | File › Save [Ctrl+S],File › New [Ctrl+N],File › Open… [Ctrl+O],File › Export › As PDF…,";
                const string wantActions = " | Run “Save”  (Ctrl+S) [↵],Unpin [Ctrl+Shift+P],Copy Menu Path";
                if (!all.StartsWith(wantStart, StringComparison.Ordinal) || !all.EndsWith(wantActions, StringComparison.Ordinal)) return "empty query: " + all;
                var zoom = palette.TestMenuMode(PaletteWindow.SampleMenus(), "zoom");
                const string wantZoom = "Notepad Menus | View › Zoom › Zoom In [Ctrl+Plus],View › Zoom › Zoom Out [Ctrl+Minus] | Run “Zoom In”  (Ctrl+Plus) [↵],Pin to Top for Notepad [Ctrl+Shift+P],Copy Menu Path";
                if (zoom != wantZoom) return "\"zoom\": " + zoom;
                var empty = palette.TestMenuMode(new MenuSet(IntPtr.Zero, "Calculator", "CalculatorApp", "", new(), "Calculator has no menus to search"), "");
                if (empty != " | Open the palette over an app with a menu bar › Calculator has no menus to search | ") return "no menus: " + empty;
                var glance = palette.TestMenuGlance("NOTEPAD", "Notepad");
                if (glance != "Save [Notepad]") return "empty search: " + glance;
                var jumps = string.Join(",", new[] { "m save", "menu x", "mx y" }.Select(PaletteWindow.TestJump));
                return jumps == "Menu,Menu,-" ? null : "keywords " + jumps;
            }
            finally
            {
                var clean = Settings.Data.Clone();
                clean.MenuPins.Remove("notepad");
                clean.MenuPins.Remove("com.apple.TextEdit");
                Settings.Update(clean);
            }
        });

        Check("menu items: classic menu bars (read-only)", () =>
        {
            // GetMenu/GetMenuItemInfo read the menu without sending the app a message; nothing opens or runs.
            foreach (var w in SwitchWindows.Enumerate())
            {
                var commands = MenuItems.Flatten(MenuItems.ReadWin32(w.Handle));
                if (commands.Count == 0) continue;
                Notes["menuItems"] = $"{w.App}: {commands.Count} commands, e.g. {commands[0].Path}";
                return commands.Any(c => c.Title.Contains('\t') || c.Title.Length == 0) ? "an accelerator or an empty title was left in" : null;
            }
            Notes["menuItems"] = "no open window has a classic menu bar (UI Automation menus are only read on request, never in the self-test)";
            return null;
        });
    }

    // ---- Uninstall (item 19) -------------------------------------------------------------------------

    private static void UninstallChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("uninstall: command parsing", () =>
        {
            foreach (var (command, want) in new[]
            {
                ("\"C:\\Program Files\\Foo\\unins000.exe\" /SILENT", @"C:\Program Files\Foo\unins000.exe|/SILENT"),
                (@"C:\Program Files\Foo Bar\uninstall.exe --remove", @"C:\Program Files\Foo Bar\uninstall.exe|--remove"),
                (@"C:\Program Files (x86)\Old App\uninst.exe", @"C:\Program Files (x86)\Old App\uninst.exe|"),
                ("rundll32.exe dfshim.dll,ShArpMaintain app.application", "rundll32.exe|dfshim.dll,ShArpMaintain app.application"),
                ("  ", "|"),
            })
            {
                var (file, args) = Uninstaller.Split(command);
                if ($"{file}|{args}" != want) return $"{command} → {file}|{args}";
            }
            var msi = Uninstaller.RewriteMsi("MsiExec.exe", "/I{12345678-90ab-CDEF-1234-567890ABCDEF}", false, "");
            if ($"{msi.File} {msi.Arguments}" != "msiexec.exe /X{12345678-90AB-CDEF-1234-567890ABCDEF}") return "msi " + msi;
            var byKey = Uninstaller.RewriteMsi("setup.exe", "/remove", true, "{12345678-90AB-CDEF-1234-567890ABCDEF}");
            if (byKey.File != "msiexec.exe") return "msi from the key name: " + byKey;
            var plain = Uninstaller.RewriteMsi(@"C:\x\setup.exe", "/remove", false, "{12345678-90AB-CDEF-1234-567890ABCDEF}");
            return plain.File == @"C:\x\setup.exe" ? null : "a non-MSI entry was rewritten";
        });

        Check("uninstall: finding the entry", () =>
        {
            var foo = new UninstallEntry("Foo App 2.4.1", "\"C:\\Program Files\\Foo\\unins000.exe\"", InstallLocation: @"C:\Program Files\Foo\", Publisher: "Foo Software, Inc.");
            var helper = new UninstallEntry("Foo App Helper", @"C:\Program Files\FooHelper\uninstall.exe");
            var bar = new UninstallEntry("Bar 3.0 (x64)", @"C:\Bar\uninst.exe", DisplayIcon: "\"C:\\Bar\\bar.exe\",0");
            var locked = new UninstallEntry("Locked", @"C:\Locked\u.exe", InstallLocation: @"C:\Locked", NoRemove: true);
            var twinA = new UninstallEntry("Twin", @"C:\T1\u.exe");
            var twinB = new UninstallEntry("Twin", @"C:\T2\u.exe");
            var all = new[] { foo, helper, bar, locked, twinA, twinB };
            if (Uninstaller.Find("Foo App", new[] { @"C:\ProgramData\Start Menu\Foo App.lnk", @"C:\Program Files\Foo\foo.exe" }, all) != foo) return "by install folder";
            if (Uninstaller.Find("Bar", new[] { @"c:\bar\BAR.exe" }, all) != bar) return "by icon";
            if (Uninstaller.Find("Foo App", Array.Empty<string>(), all) != foo) return "by name alone";
            if (Uninstaller.Find("Twin", Array.Empty<string>(), all) != null) return "two entries with the same name: should ask Settings instead";
            if (Uninstaller.Find("Locked", new[] { @"C:\Locked\l.exe" }, all) != null) return "NoRemove entry offered";
            // Two products of one launcher (found by --verify-live): the same exe and uninstaller, told apart by name.
            var client = new UninstallEntry("Riot Client ", "\"C:\\Riot Games\\Riot Client\\RiotClientServices.exe\" --uninstall-product=Riot_Client", InstallLocation: "C:/Riot Games/Riot Client");
            var league = new UninstallEntry("League of Legends", "\"C:\\Riot Games\\Riot Client\\RiotClientServices.exe\" --uninstall-product=league_of_legends", InstallLocation: "C:/Riot Games/League of Legends");
            var riot = new[] { client, league };
            var launcher = @"C:\Riot Games\Riot Client\RiotClientServices.exe";
            if (Uninstaller.Find("League of Legends", new[] { @"C:\Start Menu\League of Legends.lnk", launcher }, riot) != league) return "a launcher's product got the launcher's uninstaller";
            if (Uninstaller.Find("Riot Client", new[] { @"C:\Start Menu\Riot Client.lnk", launcher }, riot) != client) return "the launcher itself";
            if (Uninstaller.NormalizeName("Bar 3.0.12 (x64)") != "bar" || Uninstaller.NormalizeName("Foo  App version 2.0") != "foo app") return "names: " + Uninstaller.NormalizeName("Bar 3.0.12 (x64)");
            if (Uninstaller.CanUninstall(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"))) return "a Windows program offered";
            if (Uninstaller.CanUninstall(Environment.ProcessPath ?? "")) return "BetterPalette offered itself";
            return Uninstaller.CanUninstall(@"C:\Program Files\Foo\foo.exe") ? null : "an ordinary app refused";
        });

        Check("uninstall: leftovers (names only, nothing touched)", () =>
        {
            if (Uninstaller.PublisherFolder("Foo Software, Inc.") != "Foo Software" || Uninstaller.PublisherFolder("Google LLC") != "Google") return "publisher " + Uninstaller.PublisherFolder("Foo Software, Inc.");
            var got = Uninstaller.Candidates(new[] { "Foo App", "foo", "Update", "app", "..", "a\\b", "ab", "FOO" }, "Foo Software, Inc.", new[] { @"R:\Roaming", @"R:\Local" });
            const string want = @"R:\Roaming\Foo App;R:\Roaming\Foo Software\Foo App;R:\Roaming\foo;R:\Roaming\Foo Software\foo;R:\Local\Foo App;R:\Local\Foo Software\Foo App;R:\Local\foo;R:\Local\Foo Software\foo";
            if (string.Join(";", got) != want) return string.Join(";", got);
            if (Uninstaller.Candidates(new[] { "Google" }, "Google LLC", new[] { @"R:\x" }).Count != 0) return "a whole vendor folder was listed";
            return null;
        });

        Check("uninstall: palette list (nothing run or moved)", () =>
        {
            var entry = new UninstallEntry("Foo App 2.1", "\"C:\\Program Files\\Foo\\unins000.exe\" /SILENT");
            var items = new List<LeftoverItem>
            {
                new() { Path = @"C:\Users\x\AppData\Roaming\Foo App", Size = 2_000_000 },
                new() { Path = @"C:\ProgramData\Foo", Checked = false },
            };
            var got = palette.TestUninstallMode("Foo App", entry, items);
            const string want = "Run Foo App 2.1's Uninstaller… [↵],Move 1 Leftover to the Recycle Bin… [↵],Foo App [☑  2 MB],Foo [☐  …] | "
                + "Run Uninstaller…,Move to the Recycle Bin…,Leave Out+Show in Explorer,Include+Show in Explorer | Move 2 Leftovers to the Recycle Bin… | "
                + "Move Foo App's Leftovers to the Recycle Bin… [Uninstall] → uninstall uninstall:go";
            if (got != want) return got;
            var none = palette.TestUninstallMode("Portable", null, new());
            return none.StartsWith("Open Installed Apps in Settings [↵] | Open Installed Apps", StringComparison.Ordinal) ? null : "no entry: " + none;
        });

        Check("uninstall: registry (read-only)", () =>
        {
            var entries = Uninstaller.Entries();
            Notes["uninstall"] = $"{entries.Count} entries under the Uninstall keys, {entries.Count(e => e.UninstallString.Length > 0)} with an uninstaller";
            return entries.Count > 0 ? null : "no Uninstall entries read";
        });
    }

    // ---- Display resolution and presets (item 20) -----------------------------------------------------------

    private static DisplayModeSpec M(int w, int h, int hz, int bits = 32) => new() { Width = w, Height = h, Frequency = hz, BitsPerPixel = bits };

    private static void DisplayChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var dell = new DisplayDevice(@"\\.\DISPLAY1", @"\\?\DISPLAY#DEL1", "DELL U2720Q", true, M(2560, 1440, 60));
        var lg = new DisplayDevice(@"\\.\DISPLAY2", @"\\?\DISPLAY#GSM2", "LG HDR 4K", false, M(1920, 1080, 60));
        var dellModes = new[] { M(2560, 1440, 60), M(2560, 1440, 144), M(2560, 1440, 120), M(2560, 1440, 165, 16), M(1920, 1080, 60), M(1920, 1080, 144), M(1280, 720, 60), M(640, 480, 60), M(320, 200, 60) };
        var lgModes = new[] { M(1920, 1080, 60), M(1280, 1024, 75) };

        Check("displays: one row per resolution", () =>
        {
            string Show(IEnumerable<DisplayOption> list) => string.Join(",", list.Select(o => $"{o.Label}@{o.Frequency}{(o.IsCurrent ? "*" : "")}{(o.IsNative ? "!" : "")}"));
            var picked = Show(DisplayModes.Pick(dell, dellModes));
            if (picked != "2560 × 1440@60*!,1920 × 1080@144,1280 × 720@60,640 × 480@60") return "current at 60 Hz: " + picked;
            var fast = Show(DisplayModes.Pick(dell with { Current = M(1920, 1080, 60) }, dellModes));
            if (fast != "2560 × 1440@144!,1920 × 1080@60*,1280 × 720@60,640 × 480@60") return "current 1080p: " + fast;
            var detail = DisplayModes.Pick(dell, dellModes)[0].Detail;
            if (detail != "DELL U2720Q · 60 Hz · native") return "detail " + detail;
            if (DisplayModes.CountdownText(15) != "Keep these display settings? They go back in 15 seconds." || !DisplayModes.CountdownText(1).EndsWith("1 second.", StringComparison.Ordinal)) return "countdown";
            return null;
        });

        Check("displays: presets", () =>
        {
            var preset = DisplayModes.PresetOf(new[] { dell, lg });
            if (preset.Count != 2 || preset[dell.Key].Width != 2560 || preset[lg.Key].Height != 1080) return "current preset";
            var work = new Dictionary<string, DisplayModeSpec> { [dell.Key] = M(2560, 1440, 144), [@"\\?\GONE"] = M(1920, 1080, 60) };
            var describe = DisplayModes.Describe(work, new[] { dell, lg });
            if (describe != "2560 × 1440, 1920 × 1080 · 1 not connected") return "describe " + describe;
            var changes = DisplayModes.Changes(work, new[] { dell, lg });
            return changes.Count == 1 && changes[0].Device == dell.Device && changes[0].Spec.Frequency == 144 ? null : $"{changes.Count} changes";
        });

        Check("displays: palette mode (made-up displays, nothing switched)", () =>
        {
            var next = Settings.Data.Clone();
            next.DisplayPresets["Work"] = new() { [dell.Key] = M(2560, 1440, 144), [@"\\?\GONE"] = M(1920, 1080, 60) };
            Settings.Update(next);
            try
            {
                var options = DisplayModes.Pick(dell, dellModes).Concat(DisplayModes.Pick(lg, lgModes)).ToList();
                var all = palette.TestDisplayMode(new() { dell, lg }, options, "");
                const string want = "Presets,DELL U2720Q,LG HDR 4K | Work (2560 × 1440, 1920 × 1080 · 1 not connected) [Preset],2560 × 1440 (60 Hz · native) [Current],"
                    + "1920 × 1080 (144 Hz),1280 × 720 (60 Hz),640 × 480 (60 Hz),1920 × 1080 (60 Hz · native) [Current],1280 × 1024 (75 Hz) | "
                    + "Load Preset “Work” [↵],Delete Preset [Ctrl+D],Save Current Resolutions as Preset… [Ctrl+S]";
                if (all != want) return all;
                var filtered = palette.TestDisplayMode(new() { dell, lg }, options, "1080");
                const string wantFiltered = "DELL U2720Q,LG HDR 4K | 1920 × 1080 (144 Hz),1920 × 1080 (60 Hz · native) [Current] | Switch to 1920 × 1080 [↵],Save Current Resolutions as Preset… [Ctrl+S]";
                return filtered == wantFiltered ? null : "\"1080\": " + filtered;
            }
            finally
            {
                var clean = Settings.Data.Clone();
                clean.DisplayPresets.Remove("Work");
                Settings.Update(clean);
            }
        });

        Check("displays: enumerate (read-only)", () =>
        {
            var (displays, options) = DisplayModes.Options();
            Notes["displays"] = string.Join("; ", displays.Select(d => $"{d.Name} {d.Current.Label} @ {d.Current.Frequency} Hz, {options.Count(o => o.Device == d.Device)} resolutions, current marked: {options.Count(o => o.Device == d.Device && o.IsCurrent)}"));
            if (displays.Count > 0 && options.Count == 0) return "displays but no modes";
            return displays.Any(d => d.Key.Length == 0) ? "a display without a key" : null;
        });
    }

    // ---- Screenshots (item 18) ------------------------------------------------------------------------

    private static void ScreenshotChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var a = new Screenshot(@"C:\Shots\Screenshot 2026-10-03 101500.png", new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc));
        var b = new Screenshot(@"C:\Shots\Screenshot (12).png", new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc));
        var c = new Screenshot(@"C:\Shots\receipt.png", new DateTime(2026, 8, 20, 12, 0, 0, DateTimeKind.Utc));

        Check("screenshots: filters (name, text, date)", () =>
        {
            var en = CultureInfo.GetCultureInfo("en-US");
            foreach (var (shot, text, query, want) in new (Screenshot, string, string, bool)[]
            {
                (a, "", "october 2026", true), (a, "", "saturday", true), (a, "", "screenshot 101500", true), (a, "", "september", false),
                (b, "Invoice 4711 total", "invoice", true), (b, "Invoice 4711 total", "INVOICE total", true), (b, "Invoice 4711 total", "invoice zzz", false),
                (c, "", "", true), (c, "", "RECEIPT", true), (c, "", "invoice", false),
            })
            {
                if (Screenshots.Matches(shot, text, query, en) != want) return $"{shot.Name} + \"{text}\" for \"{query}\" → {!want}";
            }
            // Regions whose long date has no weekday (found by --verify-live on an en-CA PC): the day's name still matches.
            foreach (var region in new[] { "en-GB", "en-CA", "fr-FR" })
            {
                var culture = CultureInfo.GetCultureInfo(region);
                var day = a.Modified.ToLocalTime().ToString("dddd", culture);
                if (!Screenshots.Matches(a, "", day, culture)) return $"{region}: \"{day}\" doesn't find a screenshot taken on one";
            }
            return null;
        });

        Check("screenshots: palette mode (made-up pictures)", () =>
        {
            var got = palette.TestScreenshotMode(new() { a, b, c }, new() { [b.Path] = "Invoice 4711 total", [a.Path] = "" }, "invoice");
            if (got != "Screenshot (12).png | Open,Copy Text in Screenshot,Show Context Menu…") return got;
            var all = palette.TestScreenshotMode(new() { a, b, c }, new(), "");
            return all.StartsWith("Screenshot 2026-10-03 101500.png,Screenshot (12).png,receipt.png | Open,Show Context Menu…", StringComparison.Ordinal) ? null : "all: " + all;
        });

        Check("screenshots: folder (read-only)", () =>
        {
            var folder = Screenshots.Folder;
            if (string.IsNullOrWhiteSpace(folder)) return "no Screenshots folder";
            var shots = Screenshots.Scan(folder);
            Notes["screenshots"] = $"{FileSearch.Tilde(folder)}: {shots.Count} pictures{(Directory.Exists(folder) ? "" : " (the folder doesn't exist yet)")}";
            return shots.Zip(shots.Skip(1)).Any(p => p.First.Modified < p.Second.Modified) ? "not newest first" : null;
        });
    }

    // ---- Pills, drag and drop, the context menu (item 16) ----------------------------------------------------

    private static void StatsAndFileChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("app stats: pill formats", () =>
        {
            var inv = CultureInfo.InvariantCulture;
            foreach (var (stat, want) in new (AppStats.Stat, string)[]
            {
                (new(1.234, 312UL * 1_048_576), "CPU 1.2% Mem 312 MB"), (new(null, 50UL * 1_048_576), "Mem 50.0 MB"),
                (new(150.4, 3UL * 1024 * 1_048_576), "CPU 150% Mem 3.0 GB"), (new(0, 1_048_576 / 2), "CPU 0.0% Mem 0.5 MB"), (new(99.96, 100UL * 1_048_576), "CPU 100.0% Mem 100 MB"),
            })
            {
                var got = string.Join(" ", AppStats.Badges(stat, inv));
                if (got != want) return $"{stat} → {got}, want {want}";
            }
            var sample = new AppStats.Stat(1.234, 312UL * 1_048_576);
            var pills = string.Join(" ", AppStats.Badges(sample));
            var rows = palette.TestStatBadges(@"C:\Fake\Fake.exe", sample);
            return rows == $"{pills}|{pills}|-" ? null : "rows " + rows;
        });

        Check("app stats: sampling (read-only)", () =>
        {
            var stats = new AppStats();
            stats.Collect();
            Thread.Sleep(300);
            var second = stats.Collect();
            var self = (Environment.ProcessPath ?? "").ToLowerInvariant();
            if (!second.TryGetValue(self, out var mine)) return $"BetterPalette itself not measured ({second.Count} apps)";
            Notes["appStats"] = $"{second.Count} apps measured; this one: {string.Join(" ", AppStats.Badges(mine))}";
            return mine.Memory > 0 && mine.Cpu != null ? null : "no memory or CPU for BetterPalette";
        });

        Check("drag, drop and Ctrl+M (nothing dragged or shown)", () =>
        {
            var file = Path.Combine(Settings.LocalDirectory, "drop-test.txt");
            File.WriteAllText(file, "x");
            var (actions, drag, dropped) = palette.TestFileHandling(@"C:\Fake\Start Menu\Fake App.lnk", @"C:\Fake\fake.exe", file);
            if (actions != "Uninstall Fake App…,Show Context Menu… [Ctrl+M]") return "app actions: " + actions;
            if (drag != "Fake App.lnk,drop-test.txt,-") return "drag: " + drag; // Store apps have no file to drag
            if (dropped != "files 2 Files drop-test.txt,Fake App.lnk Open,Show Context Menu…") return "dropped: " + dropped;
            int items = Native.ShellContextMenu.CountItems(file); // built, never shown or run
            Notes["contextMenu"] = $"{items} items in Explorer's menu for a .txt file";
            return items > 0 ? null : "the shell gave no context menu";
        });
    }
}
