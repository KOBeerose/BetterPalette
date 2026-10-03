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

        return checks;
    }
}
