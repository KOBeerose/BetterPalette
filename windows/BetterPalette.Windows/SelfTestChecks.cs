// Named checks for --selftest: each is "ok" or "FAIL: why", reported under "checks" and asserted by
// windows/test.ps1 (so a feature lands with its test, as ROADMAP asks). Pure logic only: no window,
// no network, nothing written outside the test run's own temp folder.

using System.Text.Json;
using System.Text.Json.Nodes;
using BetterPalette.Native;

namespace BetterPalette;

internal static class SelfTestChecks
{
    /// <summary>What a check saw that's worth reading but isn't pass/fail (a skipped OCR, the current volume): "checkNotes".</summary>
    public static JsonObject Notes { get; } = new();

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
        SystemChecks(Check, palette);
        ClipboardChecks(Check, palette);
        PickColorChecks(Check, palette);
        return checks;
    }

    // ---- System commands (PARITY item 10). Nothing here changes the volume, the theme or Explorer. --------------

    /// <summary>The Mac's command ids, in its order (macos/Sources/SystemCommands.swift, SystemCommands.all).</summary>
    private static readonly string[] MacSystemIds =
    {
        "lock", "sleep", "displaysleep", "screensaver", "darkmode", "hiddenfiles", "opentrash", "eject", "quitall", "quitothers",
        "hideothers", "unhideall", "showdesktop", "playpause", "nexttrack", "previoustrack", "volumeup", "volumedown", "mute",
        "volume:0", "volume:25", "volume:50", "volume:75", "volume:100", "micmute", "logout", "restart", "shutdown",
    };

    /// <summary>Mac commands with no Windows version.</summary>
    private static readonly string[] MacOnlySystemIds = { "eject" };

    private static void SystemChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("system: volume answer", () =>
        {
            foreach (var (q, want) in new (string, int?)[]
            {
                ("volume 40", 40), ("vol 40%", 40), ("set volume to 40", 40), ("set volume 7", 7), ("volume to 100", 100), ("VOLUME  0 %", 0),
                (" vol 5", 5), ("volume 101", null), ("volume", null), ("volume -5", null), ("volumes 4", null), ("volume 4x", null), ("vol 1000", null),
            })
            {
                var got = SystemCommands.VolumeLevel(q);
                if (got != want) return $"\"{q}\" → {got?.ToString() ?? "null"}, want {want?.ToString() ?? "null"}";
            }
            var top = palette.TestQuery("volume 40").FirstOrDefault();
            if (top?.Action != "sys:volume:40" || top.Title != "Set Volume to 40%") return $"root \"volume 40\" → {top?.Title} {top?.Action}";
            if (SystemCommands.Glyph("sys:volume:40") == SystemCommands.Glyph("sys:unknown")) return "no glyph for the volume answer";
            return null;
        });

        Check("system: catalogue matches the mac", () =>
        {
            var ids = SystemCommands.All.Select(c => c.Id).ToList();
            var expected = MacSystemIds.Except(MacOnlySystemIds).ToList();
            if (!ids.SequenceEqual(expected)) return $"ids {string.Join(",", ids)} ≠ {string.Join(",", expected)}";
            if (ids.Distinct().Count() != ids.Count) return "duplicate id";
            if (SystemCommands.All.FirstOrDefault(c => c.Glyph.Length == 0 || c.Title.Length == 0) is { } blank) return $"{blank.Id} has no title or glyph";
            var catalog = palette.CommandCatalog.Select(h => h.Action).ToHashSet();
            var missing = ids.Where(id => !catalog.Contains("sys:" + id)).ToList();
            return missing.Count > 0 ? "not indexed: " + string.Join(",", missing) : null;
        });

        Check("system: quitExcludedApps", () =>
        {
            AppWindow W(string exe) => new(IntPtr.Zero, 1, $@"C:\Apps\{exe}");
            var windows = new[] { W("chrome.exe"), W("notepad.exe"), W("Code.exe"), W("Safari.exe") };
            // A shared settings.json: a Mac bundle id (skipped), a bare name, a name with .exe, different case.
            var excluded = new[] { "com.apple.Safari", "NOTEPAD", "code.exe", " " };
            var left = string.Join(",", AppWindows.WithoutExcluded(windows, excluded).Select(w => w.ExeName));
            if (left != "chrome,Safari") return "left " + left;
            var o = (JsonObject)JsonNode.Parse("""{"quitExcludedApps": ["com.apple.finder", "notepad"]}""")!;
            Settings.Migrate(o);
            var d = o.Deserialize<SettingsData>(Settings.Json)!;
            if (string.Join(",", d.QuitExcludedApps) != "com.apple.finder,notepad") return "not read: " + string.Join(",", d.QuitExcludedApps);
            var back = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject();
            if (back["quitExcludedApps"] is not JsonArray { Count: 2 }) return "not written back under the Mac's key";
            return null;
        });

        Check("system: toggles and steps (pure)", () =>
        {
            // Dark mode: apps light (1) or missing → dark (0); dark → light. Hidden files: 1 shown ↔ 2 hidden.
            var dark = $"{SystemCommands.NextLightTheme(1)}{SystemCommands.NextLightTheme(0)}{SystemCommands.NextLightTheme(null)}";
            if (dark != "010") return "dark mode " + dark;
            var hidden = $"{SystemCommands.NextHidden(1)}{SystemCommands.NextHidden(2)}{SystemCommands.NextHidden(null)}";
            if (hidden != "211") return "hidden files " + hidden;
            // Volume Up/Down in sixteenths, as the Mac's keys.
            var steps = string.Join(" ", new[] { Audio.Step(0.5f, true), Audio.Step(0.5f, false), Audio.Step(1, true), Audio.Step(0, false), Audio.Step(0.33f, true) }.Select(Audio.Percent));
            return steps == "56 44 100 0 38" ? null : "steps " + steps;
        });

        Check("system: audio endpoint (read only)", () =>
        {
            // Reads the speakers and microphone through IAudioEndpointVolume; sets nothing.
            var volume = Audio.Volume(input: false);
            var muted = Audio.Muted(input: false);
            var mic = Audio.Muted(input: true);
            Notes["audio"] = $"speakers {(volume is { } v ? Audio.Percent(v) + "%" : "none")}{(muted == true ? " muted" : "")}, microphone {(mic == null ? "none" : mic == true ? "muted" : "on")}";
            return volume is < 0f or > 1f ? $"volume out of range: {volume}" : null;
        });
    }

    // ---- Clipboard extras (PARITY item 6), in a store in the test run's temp folder ------------------------------

    private static void ClipboardChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("clipboard: log round trip with the new records", () =>
        {
            var dir = Path.Combine(Settings.LocalDirectory, "clip-roundtrip-" + Guid.NewGuid().ToString("N"));
            try
            {
                var h = new ClipboardHistory(dir);
                h.Insert(ClipKind.Text, "hello world", null, "notepad");
                h.Insert(ClipKind.Link, "https://example.com/a", null, "msedge");
                h.Insert(ClipKind.Text, "twin", null, "notepad");
                h.Insert(ClipKind.Image, "Image 4×4", TextPng("x", 4, 4), "SnippingTool", 4, 4);
                var all = h.Items();
                long Id(string text) => all.First(i => i.Text == text).Id;
                long text = Id("hello world"), link = Id("https://example.com/a"), twin = Id("twin"), image = Id("Image 4×4");
                // The add records above are exactly what older builds write (no title, no ocr): this build reads them.
                h.Rename(text, "  Greeting Card ");
                h.ApplyOcr(new[] { (image, "Invoice 4711") });
                h.UpdateText(link, "https://example.org/b");   // compacts: title and ocr must survive it
                h.UpdateText(twin, "hello world");               // now identical to another item: that one goes (UPDATE OR REPLACE)
                h.SetPinned(link, true);
                h.Append(new ClipboardHistory.Record { Op = "a-future-op", Id = link, Title = "ignored" }); // a newer build's record
                var raw = File.ReadAllBytes(Path.Combine(dir, "clipboard.db"));
                foreach (var secret in new[] { "Greeting", "Invoice", "example.org" })
                {
                    if (System.Text.Encoding.UTF8.GetString(raw).Contains(secret, StringComparison.Ordinal)) return $"\"{secret}\" is in clipboard.db unsealed";
                }

                var again = new ClipboardHistory(dir);
                var items = again.Items();
                if (items.Count != 3) return $"{items.Count} items after reopening: " + string.Join(" | ", items.Select(i => i.Text));
                if (again.Get(text) != null) return "the twin replaced by Edit… is still there";
                if (again.Get(twin) is not { Text: "hello world" }) return "edit lost";
                if (again.Get(link) is not { Text: "https://example.org/b", Pinned: true, Title: "" }) return "link edit/pin lost";
                if (again.Get(image) is not { Ocr: "Invoice 4711" }) return "ocr lost";
                if (again.Items("example.com").Count != 0) return "the old link text is still searchable";
                if (again.Items("invoice").FirstOrDefault()?.Id != image) return "ocr text not searchable";
                if (again.PendingOcr(10).Count != 0) return "an image with text is still pending";
                // Rename on the surviving item, then reopen: the title is searchable and kept.
                again.Rename(twin, "Greeting Card");
                var third = new ClipboardHistory(dir);
                if (third.Items("greeting card").FirstOrDefault()?.Id != twin) return "title not searchable after reopening";
                third.Rename(twin, "");
                if (new ClipboardHistory(dir).Get(twin)?.Title != "") return "an empty name doesn't clear it";
                return null;
            }
            finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
        });

        Check("clipboard: background ocr indexes image text", () =>
        {
            var dir = Path.Combine(Settings.LocalDirectory, "clip-ocr-" + Guid.NewGuid().ToString("N"));
            try
            {
                var h = new ClipboardHistory(dir);
                h.Insert(ClipKind.Image, "Image 640×120", TextPng("BetterPalette 2026", 640, 120), "test", 640, 120);
                var pending = h.PendingOcr(25);
                if (pending.Count != 1) return $"{pending.Count} pending";
                var sources = pending.Select(id => (id, (Func<byte[]?>)(() => h.Image(id)))).ToList();
                bool unavailable = false;
                // Off the UI thread, as the real queue runs (WinRT continuations need no dispatcher there).
                var task = Task.Run(() => ClipboardHistory.RecognizeBatch(sources, out unavailable));
                if (!task.Wait(TimeSpan.FromSeconds(60))) return "timed out";
                if (unavailable) { Notes["clipboardOcr"] = "skipped: no OCR language installed (counted as ok)"; return null; }
                h.ApplyOcr(task.Result);
                var found = h.Items("palette").FirstOrDefault();
                Notes["clipboardOcr"] = $"read \"{task.Result.FirstOrDefault().Text?.Replace('\n', ' ')}\"";
                if (found?.Kind != ClipKind.Image) return "image not found by its text: " + task.Result.FirstOrDefault().Text;
                return h.PendingOcr(25).Count == 0 ? null : "still pending after OCR";
            }
            finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
        });

        Check("clipboard: actions and shortcuts", () =>
        {
            var note = new ClipItem { Id = -101, Kind = ClipKind.Text, Text = "hello", Created = DateTime.UtcNow };
            var shot = new ClipItem { Id = -102, Kind = ClipKind.Image, Text = "Image 10×10", Created = DateTime.UtcNow, Ocr = "IMG TEXT", Title = "Receipt" };
            var fresh = new ClipItem { Id = -103, Kind = ClipKind.Image, Text = "Image 10×10", Created = DateTime.UtcNow };
            var (text, _, textTitle) = palette.TestClipActions(note);
            foreach (var want in new[] { "Edit… [Ctrl+E]", "Rename… [Ctrl+R]", "Add to Paste Stack [Ctrl+Shift+↵]", "Paste as Plain Text [Shift+↵]" })
            {
                if (!text.Contains(want)) return $"text item: no {want} in " + string.Join(", ", text);
            }
            if (text.Any(a => a.StartsWith("Paste Stack", StringComparison.Ordinal))) return "Paste Stack offered with an empty stack";
            var (image, stackText, imageTitle) = palette.TestClipActions(shot, note, shot);
            foreach (var want in new[] { "Copy Text [Ctrl+Shift+C]", "Paste Text in Image [Shift+↵]", "Remove from Paste Stack [Ctrl+Shift+↵]", "Paste Stack (2) [Alt+↵]", "Clear Paste Stack", "Rename (Receipt)… [Ctrl+R]" })
            {
                if (!image.Contains(want)) return $"image item: no {want} in " + string.Join(", ", image);
            }
            if (image.Any(a => a.StartsWith("Edit…", StringComparison.Ordinal) || a.Contains("(OCR)", StringComparison.Ordinal))) return "image item: " + string.Join(", ", image);
            if (stackText != "hello\nIMG TEXT") return "stack text " + stackText.Replace("\n", "\\n");
            if (imageTitle != "Receipt · Stack 2") return "row " + imageTitle;
            if (!textTitle.StartsWith("hello · ", StringComparison.Ordinal)) return "row " + textTitle;
            var (unread, _, _) = palette.TestClipActions(fresh);
            if (!unread.Contains("Copy Text (OCR)") || unread.Any(a => a.StartsWith("Copy Text [", StringComparison.Ordinal))) return "unread image: " + string.Join(", ", unread);
            // Never a text-editing chord: those stay with the search field.
            var editing = new[] { "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Z", "Ctrl+Y", "Ctrl+Shift+Z" };
            var clash = text.Concat(image).Concat(unread).FirstOrDefault(a => editing.Any(e => a.EndsWith($"[{e}]", StringComparison.Ordinal)));
            return clash == null ? null : "uses an editing chord: " + clash;
        });
    }

    // ---- Pick Color (PARITY item 3) ---------------------------------------------------------------------------

    private static void PickColorChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("pick color: result", () =>
        {
            if (ColorPicker.Hex(255, 136, 0) != "#FF8800" || ColorPicker.Hex(0, 10, 171) != "#000AAB") return "hex " + ColorPicker.Hex(0, 10, 171);
            // A 3×2 capture of a monitor at (-1920, 100): pixels are BGRA, rows top-down; points outside clamp to the edge.
            var bgra = new byte[]
            {
                0, 0, 255, 0,   0, 255, 0, 0,   255, 0, 0, 0,
                0, 136, 255, 0, 17, 34, 51, 0,  255, 255, 255, 0,
            };
            var capture = new ColorPicker.Capture(new Native.Win32.RECT { Left = -1920, Top = 100, Right = -1917, Bottom = 102 }, bgra);
            var got = string.Join(" ", capture.HexAt(0, 0), capture.HexAt(1, 0), capture.HexAt(2, 0), capture.HexAt(0, 1), capture.HexAt(1, 1), capture.HexAt(-5, 9));
            if (got != "#FF0000 #00FF00 #0000FF #FF8800 #332211 #FF8800") return "pixels " + got;
            // The palette then opens on the colour's answer rows, HEX first (the Mac's show(query: hex)).
            var rows = palette.TestQuery(capture.HexAt(0, 1));
            if (rows.FirstOrDefault() is not { Title: "#FF8800", Subtitle: "HEX" }) return $"palette → {rows.FirstOrDefault()?.Title} [{rows.FirstOrDefault()?.Subtitle}]";
            if (!rows.Any(r => r.Title == "rgb(255, 136, 0)")) return "no RGB row";
            // The loupe, drawn off-screen on (0, 1): its middle cell is that pixel (orange).
            var loupe = ColorPicker.RenderLoupe(capture, 0, 1);
            var px = new byte[4];
            loupe.CopyPixels(new System.Windows.Int32Rect(loupe.PixelWidth / 2, loupe.PixelWidth / 2, 1, 1), px, 4, 0);
            if (ColorPicker.Hex(px[2], px[1], px[0]) != "#FF8800") return "loupe centre " + ColorPicker.Hex(px[2], px[1], px[0]);
            // A gradient's loupe, kept in the test run's folder to look at (loupe.png).
            var gradient = new byte[32 * 32 * 4];
            for (int i = 0; i < 32 * 32; i++) { gradient[i * 4] = (byte)(i % 32 * 8); gradient[i * 4 + 1] = (byte)(i / 32 * 8); gradient[i * 4 + 2] = 200; }
            var sample = ColorPicker.RenderLoupe(new ColorPicker.Capture(new Native.Win32.RECT { Right = 32, Bottom = 32 }, gradient), 16, 16);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(sample));
            using (var f = File.Create(Path.Combine(Settings.LocalDirectory, "loupe.png"))) png.Save(f);
            // The real capture path (GDI, per-monitor DPI): sizes only, nothing kept or written.
            var monitors = ColorPicker.CaptureMonitors();
            Notes["pickColor"] = monitors.Count == 0 ? "no monitor captured" : string.Join(", ", monitors.Select(m => $"{m.Width}×{m.Height} at {m.Bounds.Left},{m.Bounds.Top}"));
            if (monitors.Any(m => m.Pixels.Length != m.Width * m.Height * 4)) return "capture size mismatch";
            return null;
        });
    }

    /// <summary>`text` drawn black on white as a PNG (for OCR and image records).</summary>
    private static byte[] TextPng(string text, int width, int height)
    {
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new System.Windows.Rect(0, 0, width, height));
            var formatted = new System.Windows.Media.FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                new System.Windows.Media.Typeface("Segoe UI"), Math.Max(1, height * 0.45), System.Windows.Media.Brushes.Black, 1.0);
            dc.DrawText(formatted, new System.Windows.Point(Math.Min(24, width / 8.0), height * 0.18));
        }
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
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
