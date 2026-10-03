// Named checks for --selftest: each is "ok" or "FAIL: why", reported under "checks" and asserted by
// windows/test.ps1 (so a feature lands with its test, as ROADMAP asks). Pure logic only: no window,
// no network, nothing written outside the test run's own temp folder.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace BetterPalette;

internal static class SelfTestChecks
{
    public static JsonObject Run(PaletteWindow palette)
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

        // ---- Settings window -----------------------------------------------------------------------
        Check("settings window", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var cards = w.AllCards();
                if (cards.Count < 30) return $"only {cards.Count} cards";
                if (cards.FirstOrDefault(c => c.Card.Header.Length == 0) is { Card: not null } blank) return $"a card without a header on {blank.Page.Title}";
                var hotkeys = w.Search("hotkey").Take(2).Select(h => h.Header).ToList();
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

        // ---- Placeholders: the Mac's placeholderReport (macos/Sources/SelfTest.swift), expected values from scripts/test.sh
        var p = PlaceholderReport();
        string? Expect(params (string Key, string Want)[] pairs) =>
            pairs.Where(x => p.GetValueOrDefault(x.Key) != x.Want).Select(x => $"{x.Key}: got “{p.GetValueOrDefault(x.Key)}”, want “{x.Want}”").FirstOrDefault();
        Check("placeholders: {date} {time} {datetime} {day}, locale", () =>
            Expect(("date", "Mar 15, 2026"), ("time", "2:05 PM"), ("datetime", "Mar 15, 2026 at 2:05 PM"), ("day", "Sunday"), ("day_fr", "dimanche")));
        Check("placeholders: format= (straight and smart quotes, quoted literals)", () =>
            Expect(("format", "2026-03-15"), ("format_smart_quotes", "2026"), ("format_literal", "2:05 on Sunday")));
        Check("placeholders: offset=", () => Expect(("offsets", "2026-03-18 2026-03-01 2026-04-15 2027-03-15 2028-03-14"), ("offset_time", "15:35")));
        Check("placeholders: clipboard and offsets", () => Expect(("clipboard", "[  Hello World  ]"), ("clipboard_offsets", "older|oldest|")));
        Check("placeholders: modifiers", () => Expect(("modifiers", "HELLO WORLD|hello world|Hello%20World"), ("selection", "a&b \"c\" a%26b%20%22c%22 \"a&b \\\"c\\\"\"")));
        Check("placeholders: cursor, uuid, unknown names and JSON untouched", () => Expect(("cursor", "Hi there|5"), ("uuid_unknown_json", "UUID-1 {foo} {\"a\": 1} {date")));
        Check("placeholders: arguments", () => Expect(("argument_list", "tone=tone:happy:happy/sad #1=Argument 1:: #2=Argument 2:z: who=who:Taha:"),
            ("argument_values", "I am sad, sad | I am happy, happy | a + b + z")));
        Check("placeholders: nested snippets, recursion guard, uses", () =>
            Expect(("nested", "Thanks!\nBest,\nTaha | Best,\nBob"), ("nested_cursor", "1<>2|2"), ("recursion", "AB||"), ("uses", "true false")));
        Check("placeholders: previews read nothing; quicklinks encode values unless raw", () =>
            Expect(("preview", "‹clipboard› ‹selection› ‹who› d"), ("quicklink", "https://x.test/s?q=c%20d&y=2026&s=a%26b%20%22c%22&r=older"),
                   ("quicklink_target", "https://x.test/?q=a%20b"), ("quicklink_file", @"C:\Notes\a b 2026.txt")));

        // ---- Snippet keywords: the Mac's match cases, then the hook's buffer --------------------------
        Check("snippet keywords: match", () => p["match"] == "sig/4/ short/3/ - short/3/ sig/5/  sig/5/ - -" ? null : p["match"]);
        Check("snippet keywords: buffer", () =>
        {
            var a = new Snippet { Name = "sig", Keyword = ";sig" };
            var table = new KeywordTable(new[] { (";sig", a), ("sig", new Snippet { Name = "short", Keyword = "sig" }) });
            var buffer = new KeywordBuffer();
            string Type(string text, SnippetOptions o)
            {
                string result = "-";
                foreach (var ch in text)
                {
                    if (ch == '\b') { buffer.Backspace(); continue; }
                    if (buffer.Type(ch.ToString(), table, o) is { } m) result = $"{m.Snippet.Name}/{m.Delete}/{m.Suffix}";
                }
                return result;
            }
            string Click(string before, string after, SnippetOptions o)
            {
                var first = Type(before, o);
                buffer.Clear(); // what the mouse hook does on a click
                return first + Type(after, o);
            }
            var now = new SnippetOptions();
            var keep = new SnippetOptions { Mode = SnippetOptions.DelimiterKeep };
            var words = new SnippetOptions { WithinWords = false };
            var got = new List<string>
            {
                Type("hello ;sj\big", now),                      // a typo fixed with Backspace
                buffer.Text.Length == 0 ? "cleared" : buffer.Text, // a match empties it
                Click(";si", "g", now),                         // a click in between: no match
                Type(";sig", keep) + "+" + Type(" ", keep),       // the delimiter completes it, and is kept
                Type("abcsig", words),                           // inside a word: no
                Type(new string('x', 100), now) + buffer.Text.Length, // only as long as the longest keyword needs (4 + 2)
            };
            var joined = string.Join(" | ", got);
            return joined == "sig/4/ | cleared | -- | -+sig/5/  | - | -6" ? null : joined;
        });

        // ---- snippets.json: the Mac's exact file shape --------------------------------------------
        Check("snippets.json: mac round trip", () =>
        {
            // As Swift's JSONEncoder writes it (.prettyPrinted, .sortedKeys), plus an entry with only the required keys.
            const string mac = """
            [
              {
                "id" : "0F8FAD5B-D9CB-469F-A165-70867728950E",
                "keyword" : ";sig",
                "name" : "Signature",
                "pinned" : true,
                "tags" : [
                  "email"
                ],
                "text" : "Best,\n{argument name=\"who\" default=\"Taha\"}"
              },
              {
                "name" : "Bare",
                "text" : "just text"
              }
            ]
            """;
            var list = SnippetStore.Decode(mac);
            if (list.Count != 2) return $"{list.Count} snippets";
            var sig = list[0];
            if (sig.Id != Guid.Parse("0F8FAD5B-D9CB-469F-A165-70867728950E") || sig.Keyword != ";sig" || !sig.Pinned || sig.Tags.SingleOrDefault() != "email" || !sig.Text.StartsWith("Best,\n", StringComparison.Ordinal))
                return "first entry misread";
            if (list[1].Keyword != "" || list[1].Pinned || list[1].Tags.Count != 0 || list[1].Id == Guid.Empty) return "missing keys not defaulted";
            if (sig.Action != "snippet:0F8FAD5B-D9CB-469F-A165-70867728950E") return sig.Action;
            var back = JsonNode.Parse(SnippetStore.Encode(list))!.AsArray();
            foreach (var o in back.OfType<JsonObject>())
            {
                var keys = string.Join(",", o.Select(kv => kv.Key));
                if (keys != "id,keyword,name,pinned,tags,text") return "keys " + keys; // every key, in Swift's sorted order
                var id = o["id"]!.GetValue<string>();
                if (id != id.ToUpperInvariant()) return "lower-case id " + id;
            }
            if (back[0]!["text"]!.GetValue<string>() != sig.Text) return "text changed";
            var again = SnippetStore.Decode(SnippetStore.Encode(list));
            return again.Select(s => (s.Id, s.Name, s.Keyword, s.Text, s.Pinned, string.Join(",", s.Tags)))
                .SequenceEqual(list.Select(s => (s.Id, s.Name, s.Keyword, s.Text, s.Pinned, string.Join(",", s.Tags)))) ? null : "round trip differs";
        });

        Check("settings: snippetOptions (mac shape)", () =>
        {
            const string mac = """
            {"snippetExpansion": true,
             "snippetOptions": {"mode": "delimiterKeep", "withinWords": false, "disabledApps": ["com.bitwarden.desktop", "notepad", "Code.exe"], "delay": 0.15, "future": 1}}
            """;
            var o = (JsonObject)JsonNode.Parse(mac)!;
            Settings.Migrate(o);
            var d = o.Deserialize<SettingsData>(Settings.Json)!;
            var opts = d.SnippetOptions;
            if (!d.SnippetExpansion || opts.Mode != SnippetOptions.DelimiterKeep || opts.WithinWords || Math.Abs(opts.DelaySeconds - 0.15) > 1e-9) return "values misread";
            var disabled = opts.WindowsDisabledApps().ToList();
            if (!disabled.Contains("notepad") || !disabled.Contains("Code") || !disabled.Contains("KeePassXC") || disabled.Any(a => a.Contains('.'))) return "disabled " + string.Join(",", disabled);
            var back = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject()["snippetOptions"]!.AsObject();
            var keys = string.Join(",", back.Select(kv => kv.Key));
            if (keys != "mode,withinWords,disabledApps,delay,future") return "keys " + keys;
            if (back["disabledApps"]!.AsArray().Count != 3) return "a Mac bundle id was dropped";
            var bad = JsonSerializer.Deserialize<SnippetOptions>("""{"mode": "sometimes"}""", Settings.Json)!;
            if (bad.Mode != SnippetOptions.Immediately) return "an unknown mode was kept: " + bad.Mode;
            var defaults = JsonSerializer.SerializeToNode(new SettingsData(), Settings.Json)!.AsObject();
            if (defaults["snippetExpansion"]?.GetValue<bool>() != false || defaults["snippetOptions"]?["mode"]?.GetValue<string>() != "immediately") return "defaults";
            if (string.Join(",", new SettingsData().Keywords.GetValueOrDefault("snippets") ?? new()) != "sn,snip") return "keywords.snippets";
            return null;
        });

        // ---- Snippets in the palette (the test run's own snippets.json) ---------------------------------
        var snippets = palette.TestSnippets();
        string? Want(string key, string want) => snippets.GetValueOrDefault(key) == want ? null : $"{key}: got “{snippets.GetValueOrDefault(key)}”, want “{want}”";
        Check("snippets: sn keyword and preview", () => Want("jump", "Snippets sig") ?? Want("preview", "Snippets [Snippets], Today's date [Snippets], Shrug [Snippets]"));
        Check("snippets: arguments asked in the palette (options as rows, default prefilled, caret at {cursor})", () => Want("form", "prompt happy,sad | Who Bob | sad Bob!|1"));
        Check("snippets: pin puts it first under Pinned; delete asks first", () => Want("pinDelete", "BP Pin Me Pinned | prompt Delete Snippet,Cancel | deleted:True snippets"));
        Check("snippets: actions and shortcuts", () => Want("actions",
            "Paste Snippet [↵], Copy Snippet [Ctrl+↵], Unpin Snippet [Ctrl+P], Edit Snippet… [Ctrl+E], Duplicate Snippet [Ctrl+Shift+D], Create Snippet… [Ctrl+N], Delete Snippet… [Ctrl+D]"));
        Check("snippets: create from typed text (Ctrl+N), name then keyword", () =>
            Want("create", "Create Snippet “bp typed {cursor}text” | Snippet name=bp typed {cursor}text | ;bpc bp typed {cursor}text snippets"));
        Check("snippets: #tag filter (Tab) and preview pane", () =>
        {
            var tags = snippets.GetValueOrDefault("tags") ?? "";
            if (!tags.StartsWith("bptag 1/", StringComparison.Ordinal) || !tags.EndsWith(" BP Tagged | BP Tagged | footer Snippets · All  (Tab to filter)", StringComparison.Ordinal)) return tags;
            return Want("detail", "tagged text | Name=BP Tagged, Keyword=none, Tags=bptag");
        });
        Check("snippets: root search", () =>
        {
            var shrug = palette.TestQuery("shrug").FirstOrDefault();
            if (shrug?.Kind != Core.Kind.Snippet || shrug.Title != "Shrug" || !shrug.Action.StartsWith("snippet:", StringComparison.Ordinal)) return $"shrug → {shrug?.Kind} {shrug?.Title}";
            if (!palette.TestQuery("search snippets").Any(h => h.Action == "cmd:snippets")) return "no Search Snippets command";
            if (!palette.TestQuery("create snippet").Any(h => h.Action == "cmd:snippet-create")) return "no Create Snippet command";
            var actions = palette.TestActions("shrug");
            // In root search Ctrl+P and Ctrl+N keep moving the selection: Pin and Create have no shortcut there.
            if (!actions.Contains("Paste Snippet [↵]") || !actions.Contains("Pin Snippet") || !actions.Contains("Create Snippet…") || !actions.Contains("Add to Favorites [Ctrl Shift F]"))
                return string.Join(", ", actions);
            return null;
        });

        // ---- Settings → Snippets ---------------------------------------------------------------------
        Check("settings window: snippets page", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var page = w.AllCards().Where(c => c.Page.Id == "Snippets").Select(c => c.Card.Header).ToList();
                foreach (var header in new[] { "Snippets", "Expand keywords as I type", "Expand", "Expand inside words", "Delay before pasting", "Don't expand in these apps" })
                {
                    if (!page.Contains(header)) return $"no “{header}” card (have {string.Join(", ", page)})";
                }
                foreach (var (query, header) in new[] { ("expand", "Expand keywords as I type"), ("delimiter", "Expand"), ("snippet", "Snippets") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                if (!w.AllCards().Any(c => c.Card.Header == "Search Snippets")) return "no Search Snippets keyword card";
                w.ShowPage("Snippets");
                return w.SnippetRowCount == SnippetStore.Shared.All.Count ? null : $"{w.SnippetRowCount} rows for {SnippetStore.Shared.All.Count} snippets";
            }
            finally { w.Close(); }
        });

        return checks;
    }

    /// <summary>Placeholder expansion with a fixed clock (Sunday 15 March 2026, 14:05 UTC), en-US, and a fake clipboard,
    /// selection and snippets: the same cases as the Mac's SelfTest.placeholderReport.</summary>
    private static Dictionary<string, string> PlaceholderReport()
    {
        var history = new[] { "  Hello World  ", "older", "oldest" };
        var snippets = new Dictionary<string, string>
        {
            ["sig"] = "Best,\n{argument name=\"who\" default=\"Taha\"}",
            ["loopa"] = "A{snippet name=\"loopB\"}", ["loopb"] = "B{snippet name=\"loopA\"}",
            ["self"] = "x{snippet name=\"self\"}", ["cur"] = "<{cursor}>",
        };
        var ctx = new Placeholders.Context
        {
            Now = DateTimeOffset.FromUnixTimeSeconds(1_773_583_509), // 2026-03-15 14:05:09 UTC
            TimeZone = TimeZoneInfo.Utc,
            Culture = System.Globalization.CultureInfo.GetCultureInfo("en-US"),
            Clipboard = i => i < history.Length ? history[i] : "",
            Selection = () => "a&b \"c\"",
            Uuid = () => "UUID-1",
            Snippet = n => snippets.GetValueOrDefault(n),
        };
        string X(string text, Dictionary<string, string>? args = null, string? name = null) =>
            Placeholders.Expand(text, ctx with { Arguments = args ?? new() }, name).Text;
        var output = new Dictionary<string, string>
        {
            ["date"] = X("{date}"),
            ["time"] = X("{time}"),
            ["datetime"] = X("{datetime}"),
            ["day"] = X("{day}"),
            ["day_fr"] = X("{day locale=\"fr-FR\"}"),
            ["format"] = X("{date format=\"yyyy-MM-dd\"}"),
            ["format_smart_quotes"] = X("{date format=“yyyy”}"),
            ["format_literal"] = X("{date format=\"h:mm 'on' EEEE\"}"),
            ["offsets"] = string.Join(" ", new[] { "+3d", "-2w", "+1M", "+1y", "-1d +2y" }.Select(o => X($"{{date format=\"yyyy-MM-dd\" offset=\"{o}\"}}"))),
            ["offset_time"] = X("{time format=\"HH:mm\" offset=\"+2h -30m\"}"),
            ["clipboard"] = X("[{clipboard}]"),
            ["clipboard_offsets"] = X("{clipboard offset=1}|{clipboard offset=2}|{clipboard offset=9}"),
            ["modifiers"] = X("{clipboard | trim | uppercase}|{clipboard|trim|lowercase}|{clipboard | trim | percent-encode}"),
            ["selection"] = X("{selection} {selection | percent-encode} {selection | json-stringify}"),
            ["uuid_unknown_json"] = X("{uuid} {foo} {\"a\": 1} {date"),
        };
        var cursor = Placeholders.Expand("Hi {cursor}there{cursor}", ctx);
        output["cursor"] = $"{cursor.Text}|{cursor.AfterCursor}";
        const string tone = "I am {argument name=\"tone\" default=\"happy\" options=\"happy, sad\"}, {argument name=\"tone\"}";
        output["argument_list"] = string.Join(" ", Placeholders.Arguments(tone + " {argument} {argument default=\"z\"} {snippet name=\"sig\"}", ctx.Snippet)
            .Select(a => $"{a.Key}={a.Name}:{a.DefaultValue}:{string.Join("/", a.Options)}"));
        output["argument_values"] = X(tone, new() { ["tone"] = "sad" }) + " | " + X(tone) + " | " + X("{argument} + {argument} + {argument default=\"z\"}", new() { ["#1"] = "a", ["#2"] = "b" });
        output["nested"] = X("Thanks!\n{snippet name=\"Sig\"}") + " | " + X("{snippet name=\"sig\"}", new() { ["who"] = "Bob" });
        output["recursion"] = X("{snippet name=\"loopA\"}") + "|" + X("{snippet name=\"self\"}", name: "self") + "|" + X("{snippet name=\"missing\"}");
        var nestedCursor = Placeholders.Expand("1{snippet name=\"cur\"}2", ctx);
        output["nested_cursor"] = $"{nestedCursor.Text}|{nestedCursor.AfterCursor}";
        output["preview"] = Placeholders.Expand("{clipboard} {selection} {argument name=\"who\"} {argument default=\"d\"}", ctx with { Preview = true }).Text;
        output["uses"] = $"{Placeholders.Uses("selection", "a {snippet name=\"wrap\"}", n => n == "wrap" ? "{selection}" : null)} {Placeholders.Uses("selection", "{clipboard}")}".ToLowerInvariant();
        // Quicklinks: values percent-encoded unless `raw`; the typed text fills {argument}; paths take values as typed.
        var link = ctx with { Encode = Placeholders.UrlQueryEncode, FallbackArgument = "c d" };
        output["quicklink"] = Placeholders.Expand("https://x.test/s?q={argument}&y={date format=\"yyyy\"}&s={selection | percent-encode}&r={clipboard offset=1 | raw}", link).Text;
        output["quicklink_target"] = new Quicklink { Name = "t", Url = "https://x.test/?q={argument}" }.Target("a b");
        output["quicklink_file"] = new Quicklink { Name = "f", Url = @"C:\Notes\{argument} {date format=""yyyy""}.txt" }.Target("a b", ctx);
        // Keyword matching for each expansion mode.
        var a = new Snippet { Name = "sig", Keyword = ";sig" };
        var b = new Snippet { Name = "short", Keyword = "sig" };
        var table = new List<(string, Snippet)> { (";sig", a), ("sig", b) };
        string M(string buffer, string mode, bool words = true)
        {
            var o = new SnippetOptions { Mode = mode, WithinWords = words };
            return SnippetMatcher.Match(buffer, buffer[^1].ToString(), table, o) is { } r ? $"{r.Snippet.Name}/{r.Delete}/{r.Suffix}" : "-";
        }
        output["match"] = string.Join(" ", new[]
        {
            M("hi;sig", SnippetOptions.Immediately), M("abcsig", SnippetOptions.Immediately), M("abcsig", SnippetOptions.Immediately, words: false),
            M("abc sig", SnippetOptions.Immediately, words: false), M(";sig ", SnippetOptions.DelimiterKeep), M(";sig.", SnippetOptions.DelimiterDiscard),
            M(";sig", SnippetOptions.DelimiterKeep), M(";sigx ", SnippetOptions.DelimiterKeep),
        });
        return output;
    }
}
