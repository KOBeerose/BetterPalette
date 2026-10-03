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
}
