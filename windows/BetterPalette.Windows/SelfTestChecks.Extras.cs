// Self-test checks for ROADMAP 5.8 (rich clipboard), 5.9 (quicklinks 2.0), 5.15 (export/import) and 5.21 (script
// folders, live reload). Same rules as SelfTestChecks.cs: no network, the real clipboard is never read or written
// (data objects are built in memory), no browser window is touched (a fake tree and a fake tab), nothing is written
// outside the test run's own folder.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

internal static class ExtrasChecks
{
    public static void Run(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Clipboard(Check, palette);
        Quicklinks(Check, palette);
        ExportImport(Check);
        Scripts(Check);
    }

    private static string TempDir(string name)
    {
        var dir = Path.Combine(Settings.LocalDirectory, name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Remove(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- 5.8 Rich clipboard --------------------------------------------------------------------------------

    private const string Html = "Version:0.9\r\nStartHTML:00000097\r\nEndHTML:00000170\r\n<html><body><!--StartFragment--><b>Bonjour é RICHSECRET</b><!--EndFragment--></body></html>";
    private const string Rtf = @"{\rtf1\ansi{\b Bonjour RICHSECRET}}";

    /// <summary>A data object's formats as the clipboard would hand them to NativeClipboard: presence, and bytes (text as UTF-8).</summary>
    private static (Func<uint, bool> Has, Func<uint, byte[]?> Bytes) Formats(DataObject data)
    {
        static string Name(uint format) => DataFormats.GetDataFormat((int)format).Name;
        return (f => data.GetDataPresent(Name(f), false), f => data.GetData(Name(f), false) switch
        {
            string s => Encoding.UTF8.GetBytes(s),
            MemoryStream m => m.ToArray(),
            _ => null,
        });
    }

    /// <summary>RichClip.Read as the clipboard history runs it, on a data object built in memory.</summary>
    internal static RichClip? ReadRich(DataObject data)
    {
        var (has, bytes) = Formats(data);
        return RichClip.Read(has, bytes);
    }

    /// <summary>Whether clipboard histories (this one included) would skip `data`.</summary>
    internal static bool Excluded(DataObject data)
    {
        var (has, bytes) = Formats(data);
        return NativeClipboard.Excludes(has, bytes);
    }

    private static void Clipboard(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("clipboard rich: html and rtf kept sealed, restored on paste, dropped on edit", () =>
        {
            var dir = TempDir("clip-rich");
            try
            {
                var h = new ClipboardHistory(dir);
                h.Insert(ClipKind.Text, "Bonjour", null, "WINWORD", rich: new RichClip(Html, Rtf));
                h.Insert(ClipKind.Text, "plain", null, "notepad");
                var item = h.Items("Bonjour").First();
                var plain = h.Items("plain").First();
                if (item.Rich != (RichClip.HasHtml | RichClip.HasRtf) || plain.Rich != 0) return $"flags {item.Rich} {plain.Rich}";
                var file = Path.Combine(dir, "clipboard-rich", item.Id + ".bin");
                if (!File.Exists(file)) return "no rich file";
                if (Directory.GetFiles(Path.Combine(dir, "clipboard-rich")).Length != 1) return "a rich file for a plain item";
                foreach (var stored in new[] { file, Path.Combine(dir, "clipboard.db") })
                {
                    if (Encoding.UTF8.GetString(File.ReadAllBytes(stored)).Contains("RICHSECRET", StringComparison.Ordinal)) return Path.GetFileName(stored) + " holds the rich text unsealed";
                }
                // Reopened: the flags come from the log, the data from the file, only when asked.
                var again = new ClipboardHistory(dir);
                var back = again.Get(item.Id);
                if (back?.Rich != 3) return "flags lost on reopening";
                if (again.Rich(back) is not { } rich || rich.Html != Html || rich.Rtf != Rtf) return "rich data changed by the round trip";
                // Paste restores them; Paste as Plain Text doesn't.
                var full = again.Compose(back, plainText: false)!;
                if (full.GetData(DataFormats.Html) as string != Html || full.GetData(DataFormats.Rtf) as string != Rtf || full.GetData(DataFormats.UnicodeText) as string != "Bonjour") return "paste doesn't carry html, rtf and text";
                var text = again.Compose(back, plainText: true)!;
                if (text.GetDataPresent(DataFormats.Html, false) || text.GetDataPresent(DataFormats.Rtf, false) || text.GetData(DataFormats.UnicodeText) as string != "Bonjour") return "plain paste carries rich formats";
                // The plain item copied again, formatted this time: it takes the formats (and keeps them through a compaction).
                again.Insert(ClipKind.Text, "plain", null, "chrome", rich: new RichClip(Html, null));
                if (again.Items().Count != 2 || again.Get(plain.Id)?.Rich != RichClip.HasHtml) return "a formatted copy of the same text didn't update the item";
                again.Rename(plain.Id, "x");
                again.UpdateText(item.Id, "Bonjour le monde"); // Edit…: compacts, and the old formatting goes
                var third = new ClipboardHistory(dir);
                if (third.Get(plain.Id)?.Rich != RichClip.HasHtml || third.Rich(third.Get(plain.Id)!)?.Html != Html) return "rich flag lost in compaction";
                if (third.Get(item.Id)?.Rich != 0 || File.Exists(file)) return "an edited item kept its old formatting";
                third.Delete(plain.Id);
                if (Directory.GetFiles(Path.Combine(dir, "clipboard-rich")).Length != 0) return "a deleted item's rich file is still there";
                return null;
            }
            finally { Remove(dir); }
        });

        Check("clipboard rich: nothing over 1 MB, and never from excluded or password-manager copies", () =>
        {
            DataObject Copy(Action<DataObject>? mark = null)
            {
                var d = new DataObject();
                d.SetData(DataFormats.UnicodeText, "secret");
                d.SetData(DataFormats.Html, Html);
                d.SetData(DataFormats.Rtf, Rtf);
                mark?.Invoke(d);
                return d;
            }
            if (ReadRich(Copy()) is not { Html: Html, Rtf: Rtf }) return "an ordinary copy's formats aren't read";
            if (ReadRich(Copy(ClipboardHistory.MarkTransient)) != null) return "read from a copy marked as a password manager marks it";
            if (ReadRich(Copy(d => d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4])))) != null) return "read despite ExcludeClipboardContentFromMonitorProcessing";
            if (ReadRich(Copy(d => d.SetData("Clipboard Viewer Ignore", new MemoryStream(new byte[1])))) != null) return "read despite Clipboard Viewer Ignore";
            if (ReadRich(Copy(d => d.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4])))) != null) return "read despite CanIncludeInClipboardHistory = 0";
            if (ReadRich(Copy(d => d.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[2])))) != null) return "read despite an unreadable CanIncludeInClipboardHistory";
            if (ReadRich(Copy(d => d.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(1u))))) == null) return "CanIncludeInClipboardHistory = 1 should be recorded";
            if (ReadRich(new DataObject()) != null) return "no formats";
            // As the clipboard hands them over: UTF-8, ending in a null and whatever the allocation rounded up to.
            if (RichClip.Read(_ => false, f => f == NativeClipboard.Html ? [.. Encoding.UTF8.GetBytes(Html), 0, 0, 7] : null) is not { Html: Html, Rtf: null }) return "raw CF_HTML bytes misread";
            // Size: each format and both together stay under 1 MB; the text itself is not this code's business.
            var big = new string('x', RichClip.MaxBytes + 1);
            var d1 = new DataObject();
            d1.SetData(DataFormats.Html, big);
            d1.SetData(DataFormats.Rtf, Rtf);
            if (ReadRich(d1) is not { Html: null, Rtf: Rtf }) return "oversized html kept";
            var d2 = new DataObject();
            d2.SetData(DataFormats.Html, new string('h', 700_000));
            d2.SetData(DataFormats.Rtf, new string('r', 700_000));
            if (ReadRich(d2) is not { Html.Length: 700_000, Rtf: null }) return "html + rtf over 1 MB kept together";
            var d3 = new DataObject();
            d3.SetData(DataFormats.Html, big);
            if (ReadRich(d3) != null) return "only oversized data should be nothing";
            return null;
        });

        Check("clipboard native reads: CF_HDROP and CF_DIB parsed without WPF's Clipboard", () =>
        {
            // CF_HDROP: DROPFILES {pFiles = 20, pt, fNC, fWide = 1}, then null-terminated names and an empty one.
            static byte[] Drop(bool wide, params string[] names)
            {
                var list = (wide ? Encoding.Unicode : Encoding.ASCII).GetBytes(string.Concat(names.Select(n => n + "\0")) + "\0");
                var drop = new byte[20 + list.Length + 6]; // the allocation may be larger than what's in it
                BitConverter.GetBytes(20).CopyTo(drop, 0);
                BitConverter.GetBytes(wide ? 1 : 0).CopyTo(drop, 16);
                list.CopyTo(drop, 20);
                return drop;
            }
            if (string.Join("|", NativeClipboard.ParseDrop(Drop(true, @"C:\a b\é.txt", @"D:\x"))) != @"C:\a b\é.txt|D:\x") return "wide file list";
            if (string.Join("|", NativeClipboard.ParseDrop(Drop(false, @"C:\old.txt"))) != @"C:\old.txt") return "ANSI file list";
            if (NativeClipboard.ParseDrop(new byte[12]).Count != 0 || NativeClipboard.ParseDrop(BitConverter.GetBytes(999).Concat(new byte[20]).ToArray()).Count != 0) return "a malformed CF_HDROP gave files";

            // CF_DIB: a .bmp without its 14-byte file header, as WPF's own encoder writes one (24-bit, bottom-up).
            var pixels = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr32, null, new byte[] { 0, 0, 255, 0, 0, 255, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0 }, 8);
            var encoder = new BmpBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using var bmp = new MemoryStream();
            encoder.Save(bmp);
            var image = NativeClipboard.DecodeDib(bmp.ToArray()[14..]);
            if (image is not { PixelWidth: 2, PixelHeight: 2 }) return "BMP-encoded DIB not decoded";
            var top = new byte[8];
            new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0).CopyPixels(new Int32Rect(0, 0, 2, 1), top, 8, 0);
            if (top[2] != 255 || top[0] != 0 || top[5] != 255) return "DIB rows upside down or colours swapped";
            // 32-bit BI_BITFIELDS with a plain header: the three masks sit between header and pixels.
            var fields = new byte[40 + 12 + 4];
            BitConverter.GetBytes(40).CopyTo(fields, 0);
            BitConverter.GetBytes(1).CopyTo(fields, 4);
            BitConverter.GetBytes(1).CopyTo(fields, 8);
            BitConverter.GetBytes((ushort)1).CopyTo(fields, 12);
            BitConverter.GetBytes((ushort)32).CopyTo(fields, 14);
            BitConverter.GetBytes(3).CopyTo(fields, 16);
            BitConverter.GetBytes(0x00FF0000u).CopyTo(fields, 40);
            BitConverter.GetBytes(0x0000FF00u).CopyTo(fields, 44);
            BitConverter.GetBytes(0x000000FFu).CopyTo(fields, 48);
            new byte[] { 255, 0, 0, 0 }.CopyTo(fields, 52); // blue
            var one = new byte[4];
            if (NativeClipboard.DecodeDib(fields) is not { } blue) return "BI_BITFIELDS DIB not decoded";
            new FormatConvertedBitmap(blue, PixelFormats.Bgr32, null, 0).CopyPixels(one, 4, 0);
            if (one[0] != 255 || one[2] != 0) return "BI_BITFIELDS masks misplaced";
            if (NativeClipboard.DecodeDib(new byte[39]) != null || NativeClipboard.DecodeDib(fields[..52]) != null) return "a truncated DIB decoded";
            return null;
        });

        Check("clipboard: emails filter", () =>
        {
            foreach (var yes in new[] { "taha@example.com", "  first.last+tag@sub.example.co.uk \n", "mailto:someone@example.org" })
                if (!ClipboardHistory.IsEmail(yes)) return "not an e-mail: " + yes.Trim();
            foreach (var no in new[] { "hello", "a@b", "see taha@example.com", "@example.com", "x@y.z w", "https://user@example.com/", "a@b.c, d@e.f" })
                if (ClipboardHistory.IsEmail(no)) return "taken for an e-mail: " + no;
            var dir = TempDir("clip-email");
            try
            {
                var h = new ClipboardHistory(dir);
                h.Insert(ClipKind.Text, "notes", null, "notepad");
                h.Insert(ClipKind.Text, "taha@example.com", null, "outlook");
                h.Insert(ClipKind.Link, "https://example.com", null, "msedge");
                var emails = h.Items(kind: ClipKind.Email);
                if (emails.Count != 1 || emails[0].Text != "taha@example.com" || emails[0].Kind != ClipKind.Text) return "filter gave " + string.Join(", ", emails.Select(e => e.Text));
                return h.Items(kind: ClipKind.Text).Count == 2 ? null : "the Text filter lost the address";
            }
            finally { Remove(dir); }
        });

        Check("clipboard: primary action setting, paste as plain and rich text", () =>
        {
            var rich = new ClipItem { Id = -201, Kind = ClipKind.Text, Text = "formatted", Created = DateTime.UtcNow, Rich = RichClip.HasHtml };
            var plain = new ClipItem { Id = -202, Kind = ClipKind.Text, Text = "plain", Created = DateTime.UtcNow };
            var unread = new ClipItem { Id = -203, Kind = ClipKind.Image, Text = "Image 10×10", Created = DateTime.UtcNow };
            var before = Settings.Data.Clone();
            try
            {
                var (a, _, _) = palette.TestClipActions(rich);
                if (!a[0].StartsWith("Paste", StringComparison.Ordinal) || !a[0].EndsWith("[↵]", StringComparison.Ordinal) || a[1] != "Copy to Clipboard [Ctrl+↵]" || a[2] != "Paste as Plain Text [Shift+↵]" || a[3] != "Paste as Rich Text [Ctrl+Shift+V]") return "default: " + string.Join(", ", a.Take(4));
                var (b, _, _) = palette.TestClipActions(plain);
                if (b.Any(x => x.StartsWith("Paste as Rich Text", StringComparison.Ordinal))) return "Paste as Rich Text on an item without formats";
                var next = Settings.Data.Clone();
                next.ClipboardPrimaryAction = SettingsData.PrimaryCopy;
                next.ClipboardOcr = SettingsData.OcrOff;
                Settings.Update(next);
                var (c, _, _) = palette.TestClipActions(rich);
                if (c[0] != "Copy to Clipboard [↵]" || !c[1].StartsWith("Paste", StringComparison.Ordinal) || !c[1].EndsWith("[Ctrl+↵]", StringComparison.Ordinal) || c[2] != "Paste as Plain Text [Shift+↵]") return "copy first: " + string.Join(", ", c.Take(4));
                if (c.Count(x => x.EndsWith("[↵]", StringComparison.Ordinal)) != 1 || c.Count(x => x.EndsWith("[Ctrl+↵]", StringComparison.Ordinal)) != 1) return "two actions on one key";
                var (d, _, _) = palette.TestClipActions(unread);
                if (!d.Contains("Copy Text (OCR)")) return "with OCR off an image still needs Copy Text (OCR)";
                // Unknown values fall back, and the keys are the shared ones.
                var odd = JsonSerializer.Deserialize<SettingsData>("""{"clipboardPrimaryAction": "explode", "clipboardOcr": "fast", "clipboardKeepForever": true}""", Settings.Json)!;
                if (odd.ClipboardPrimaryAction != "paste" || odd.ClipboardOcr != "idle" || !odd.ClipboardKeepForever) return "unknown values";
                var json = JsonSerializer.SerializeToNode(next, Settings.Json)!;
                return (string?)json["clipboardPrimaryAction"] == "copy" && (string?)json["clipboardOcr"] == "off" && json["clipboardKeepForever"] != null ? null : "keys";
            }
            finally { Settings.Update(before); }
        });

        Check("clipboard: unlimited retention, and the managed cap still wins", () =>
        {
            if (SettingsData.ClipboardRetentionFor(true, 30, null) != null || SettingsData.ClipboardRetentionFor(false, 30, null) != 30) return "no policy";
            if (SettingsData.ClipboardRetentionFor(true, 30, 14) != 14 || SettingsData.ClipboardRetentionFor(false, 30, 14) != 14 || SettingsData.ClipboardRetentionFor(false, 7, 14) != 7) return "cap";
            var now = new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc);
            if (ClipboardHistory.PruneCutoff(now, null) != DateTime.MinValue || ClipboardHistory.PruneCutoff(now, 14) != now.AddDays(-14)) return "cutoff";
            var policy = new ManagedPolicy(new Dictionary<string, object> { ["ClipboardMaxDays"] = 14 });
            if (policy.ClipboardRetention(30, forever: true) != 14 || ManagedPolicy.None.ClipboardRetention(30, forever: true) != null) return "policy.ClipboardRetention";
            // The overlay: forever becomes the cap while the policy is there; settings.json keeps the user's own choice.
            var overlay = new ManagedOverlay(policy);
            var effective = overlay.Begin(new SettingsData { ClipboardKeepForever = true, ClipboardRetentionDays = 30 });
            if (effective.ClipboardKeepForever || effective.ClipboardRetentionDays != 14) return $"effective {effective.ClipboardKeepForever} {effective.ClipboardRetentionDays}";
            var file = overlay.ForFile(effective);
            if (!file.ClipboardKeepForever || file.ClipboardRetentionDays != 30) return $"file {file.ClipboardKeepForever} {file.ClipboardRetentionDays}";
            var sneaky = effective.Clone();
            sneaky.ClipboardKeepForever = true; // set from anywhere: snaps back
            if (overlay.Enforce(sneaky).ClipboardKeepForever) return "forever got past the policy";
            var picked = effective.Clone();
            picked.ClipboardRetentionDays = 7; // the user picks 7 days under the policy: that's theirs now, forever is over
            file = overlay.ForFile(overlay.Enforce(picked));
            if (file.ClipboardKeepForever || file.ClipboardRetentionDays != 7) return $"after picking days: {file.ClipboardKeepForever} {file.ClipboardRetentionDays}";
            // The settings box: Unlimited keeps the days as they were (the Mac reads 0 days as "delete everything").
            var s = new SettingsData { ClipboardRetentionDays = 90 };
            SettingsWindow.SetRetention(s, SettingsWindow.UnlimitedTag);
            if (!s.ClipboardKeepForever || s.ClipboardRetentionDays != 90) return "Unlimited changed the days";
            SettingsWindow.SetRetention(s, 7);
            if (s.ClipboardKeepForever || s.ClipboardRetentionDays != 7) return "a number of days left forever on";
            // An old item survives a prune with forever, and goes without it.
            var dir = TempDir("clip-keep");
            var before = Settings.Data.Clone();
            try
            {
                var h = new ClipboardHistory(dir);
                h.Insert(ClipKind.Text, "old", null, "notepad");
                long id = h.Items().First().Id;
                h.Append(new ClipboardHistory.Record { Op = "touch", Id = id, Created = DateTimeOffset.UtcNow.AddDays(-400).ToUnixTimeMilliseconds() });
                var next = Settings.Data.Clone();
                next.ClipboardKeepForever = true;
                Settings.Update(next);
                h.Prune();
                if (h.Get(id) == null) return "forever pruned an old item";
                next = Settings.Data.Clone();
                next.ClipboardKeepForever = false;
                next.ClipboardRetentionDays = 365;
                Settings.Update(next);
                h.Prune();
                return h.Get(id) == null ? null : "a 400-day-old item survived a 365-day limit";
            }
            finally { Settings.Update(before); Remove(dir); }
        });

        Check("clipboard: settings cards (primary action, text in images, unlimited)", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                foreach (var (query, header) in new[] { ("text in images", "Text in images"), ("primary", "Primary action"), ("export", "Export"), ("several folders", "More script folders") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                var retention = (System.Windows.Controls.ComboBox)w.FindName("RetentionBox");
                var last = (System.Windows.Controls.ComboBoxItem)retention.Items[^1];
                return (string)last.Content == "Unlimited" ? null : "no Unlimited choice";
            }
            finally { w.Close(); }
        });
    }

    // ---- 5.9 Quicklinks 2.0 ----------------------------------------------------------------------------------

    private sealed record Fake(string Type, string Class = "", string Id = "", string Name = "", params Fake[] Children);

    private static void Quicklinks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("quicklinks: several arguments, browser tab, save as quicklink, icons", () =>
        {
            var t = palette.TestQuicklinks();
            foreach (var (key, want) in new[]
            {
                ("asked", "prompt Repo=core | State: open,closed | Text → https://example.com/core/issues?state=closed&q=a%20b&c"),
                ("typed", "State → https://example.com/web/issues?state=open&q="),
                ("plain", "False False 0"),
                ("tab", "Quicklink name=The Guide → The Guide [] again:root 1"),
                ("urlRow", "Save as Quicklink [Ctrl S]"),
                ("saved", "bp-save.example.net → bp-save.example.net https://bp-save.example.net/page"),
                ("icons", "emoji:True file:True auto:False auto:False auto:False"),
            })
            {
                if (t.GetValueOrDefault(key) != want) return $"{key}: got “{t.GetValueOrDefault(key)}”, want “{want}”";
            }
            return null;
        });

        Check("quicklinks: icon and unknown keys round-trip; the command is indexed", () =>
        {
            const string json = """{"quicklinks": [{"id": "6F9619FF-8B86-D011-B42D-00C04FC964FF", "name": "GH", "url": "https://github.com/{argument name=\"repo\"}", "keyword": "gh", "icon": "🐙", "futureKey": {"a": 1}}]}""";
            var d = JsonSerializer.Deserialize<SettingsData>(json, Settings.Json)!;
            var q = d.Quicklinks[0];
            if (q.Icon != "🐙" || q.IconEmoji != "🐙" || q.IconFile != null) return "icon " + q.Icon;
            var back = JsonSerializer.SerializeToNode(d.Clone(), Settings.Json)!["quicklinks"]![0]!;
            if ((string?)back["icon"] != "🐙" || back["futureKey"]?["a"]?.GetValue<int>() != 1 || (string?)back["id"] != "6F9619FF-8B86-D011-B42D-00C04FC964FF") return "round trip " + back.ToJsonString();
            if (q.Clone().Extra?.ContainsKey("futureKey") != true) return "Clone drops unknown keys";
            var args = new Quicklink { Url = "https://x.test/{argument name=\"a\" default=\"1\"}/{argument name=\"b\" options=\"x, y\"}/{argument name=\"a\"}" }.Arguments();
            if (args.Count != 2 || args[0].DefaultValue != "1" || string.Join("|", args[1].Options) != "x|y") return "arguments";
            var file = new Quicklink { Icon = @"~\Pictures\gh.png" }.IconFile;
            if (file == null || !file.EndsWith(@"\Pictures\gh.png", StringComparison.Ordinal) || file.StartsWith('~')) return "icon file " + file;
            var index = new CoreIndex();
            Providers.Commands(index, new SettingsData());
            index.FinishLoading();
            return index.Find(PaletteWindow.QuicklinkFromTab) != null ? null : "Create Quicklink from Browser Tab isn't a command";
        });

        Check("browser tab: address bar found without entering the page; urls and titles", () =>
        {
            // A Chromium-like window: the page (Document) comes first and holds a decoy; the omnibox is in the toolbar.
            var chrome = new Fake("Window", Children: new[]
            {
                new Fake("Pane", Children: new[]
                {
                    new Fake("Document", Name: "The page", Children: new[] { new Fake("Edit", "OmniboxViewViews", Name: "decoy inside the page") }),
                    new Fake("Pane", Children: new[] { new Fake("ToolBar", Children: new[] { new Fake("Button", Name: "Back"), new Fake("Edit", "OmniboxViewViews", "view_1022", "Address and search bar") }) }),
                }),
            });
            var firefox = new Fake("Window", Children: new[] { new Fake("ToolBar", Id: "nav-bar", Children: new[] { new Fake("ComboBox", Children: new[] { new Fake("Edit", Id: "urlbar-input", Name: "Search with Google or enter address") }) }) });
            int looked = 0;
            BrowserTab.Node Describe(Fake f) { looked++; return new(f.Type, f.Class, f.Id, f.Name); }
            var found = BrowserTab.FindAddressBar(chrome, f => f.Children, Describe);
            if (found?.Id != "view_1022") return "chromium: " + (found?.Name ?? "nothing");
            if (BrowserTab.FindAddressBar(firefox, f => f.Children, Describe)?.Id != "urlbar-input") return "firefox";
            var notepad = new Fake("Window", Children: new[] { new Fake("Edit", "RichEditD2DPT", Name: "Text editor") });
            if (BrowserTab.FindAddressBar(notepad, f => f.Children, Describe) != null) return "an ordinary edit box taken for an address bar";
            // Bounded: a huge tree stops at the budget, an expired deadline at once.
            var wide = new Fake("Window", Children: Enumerable.Range(0, 5000).Select(i => new Fake("Pane")).ToArray());
            looked = 0;
            if (BrowserTab.FindAddressBar(wide, f => f.Children, Describe, budget: 100) != null || looked > 101) return $"budget: looked at {looked}";
            looked = 0;
            if (BrowserTab.FindAddressBar(chrome, f => f.Children, Describe, expired: () => true) != null || looked > 1) return "deadline";
            foreach (var (bar, want) in new[]
            {
                ("https://example.com/a?b=1", "https://example.com/a?b=1"), ("example.com/path", "https://example.com/path"), ("docs.example.org", "https://docs.example.org"),
                ("localhost:3000/app", "http://localhost:3000/app"), ("192.168.1.10/admin", "http://192.168.1.10/admin"), ("http://plain.example.com", "http://plain.example.com"),
                ("how to cook rice", null), ("", null), ("about:blank", null), ("chrome://settings", null), ("edge://newtab", null), ("rice", null), ("mailto:a@b.co", null),
            })
            {
                if (BrowserTab.NormalizeUrl(bar) != want) return $"url “{bar}” → {BrowserTab.NormalizeUrl(bar) ?? "null"}";
            }
            foreach (var (title, want) in new[]
            {
                ("GitHub - torvalds/linux - Google Chrome", "GitHub - torvalds/linux"), ("Inbox (3) — Mozilla Firefox", "Inbox (3)"),
                ("Docs and 3 more pages - Personal - Microsoft\u200B Edge", "Docs"), ("News - Work - Microsoft Edge", "News"), ("Plain title", "Plain title"),
                ("Bank — Mozilla Firefox Private Browsing", "Bank"),
            })
            {
                if (BrowserTab.CleanTitle(title) != want) return $"title “{title}” → “{BrowserTab.CleanTitle(title)}”";
            }
            if (!BrowserTab.IsBrowser("msedge") || !BrowserTab.IsBrowser("Chrome") || !BrowserTab.IsBrowser("firefox") || BrowserTab.IsBrowser("notepad") || BrowserTab.IsBrowser(null)) return "IsBrowser";
            return BrowserTab.HostName("https://www.example.com/x") == "example.com" ? null : "host";
        });
    }

    // ---- 5.15 Export and import --------------------------------------------------------------------------------

    private static void ExportImport(Action<string, Func<string?>> Check)
    {
        Check("export: snippets, quicklinks and settings, with no secrets", () =>
        {
            var settings = JsonSerializer.Deserialize<SettingsData>("""
                {"aiProvider": "openai", "aiBaseURL": "https://user:URLSECRET@gateway.example.com/v1", "apiKey": "KEYSECRET",
                 "mcpServers": [{"id": "6F9619FF-8B86-D011-B42D-00C04FC964FF", "name": "files", "command": "npx", "args": ["-y", "x"], "enabled": true}],
                 "someMacOnly": {"token": "TOKENSECRET", "keep": 1}, "keywords": {"clipboard": ["cb"]},
                 "quicklinks": [{"name": "GH", "url": "https://github.com", "keyword": "gh", "icon": "🐙"}]}
                """, Settings.Json)!;
            var snippets = new List<Snippet> { new() { Name = "Sig", Keyword = ";sig", Text = "Best,\nTaha", Tags = new() { "mail" }, Pinned = true } };
            var all = JsonNode.Parse(Exchange.Export(Exchange.Kind.Settings, settings, snippets))!;
            var text = all.ToJsonString();
            foreach (var secret in new[] { "URLSECRET", "KEYSECRET", "TOKENSECRET", "apiKey" })
                if (text.Contains(secret, StringComparison.Ordinal)) return secret + " is in the settings export";
            if ((string?)all[Exchange.Marker] != "settings" || all["settings"] is not JsonObject s) return "shape";
            if ((string?)s["aiBaseURL"] != "https://gateway.example.com/v1" || (string?)s["aiProvider"] != "openai") return "ai settings " + s["aiBaseURL"];
            if (s["someMacOnly"]?["keep"]?.GetValue<int>() != 1 || s["keywords"]?["clipboard"] == null || s["mcpServers"]?[0]?["command"] == null) return "too much was removed";
            if (all["snippets"] != null) return "the settings export holds snippets";
            // Scrub on its own: every secret-looking name, at any depth.
            var node = JsonNode.Parse("""{"a": {"env": {"X": "1"}, "list": [{"password": "p", "name": "n"}]}, "token": "t", "extensionPreferences": {}, "hotkey": "h", "keywords": {"clipboard": []}}""")!;
            Exchange.Scrub(node);
            if (node.ToJsonString() != """{"a":{"list":[{"name":"n"}]},"hotkey":"h","keywords":{"clipboard":[]}}""") return "scrub " + node.ToJsonString();
            var links = JsonNode.Parse(Exchange.Export(Exchange.Kind.Quicklinks, settings, snippets))!;
            if ((string?)links[Exchange.Marker] != "quicklinks" || (string?)links["quicklinks"]?[0]?["icon"] != "🐙" || links["settings"] != null) return "quicklinks export";
            var snips = JsonNode.Parse(Exchange.Export(Exchange.Kind.Snippets, settings, snippets))!;
            if ((string?)snips["snippets"]?[0]?["keyword"] != ";sig" || snips["snippets"]?[0]?["pinned"]?.GetValue<bool>() != true || snips["quicklinks"] != null) return "snippets export";
            return Exchange.DefaultFileName(Exchange.Kind.Settings, new DateTime(2026, 10, 5)) == "BetterPalette settings 2026-10-05.json" ? null : "file name";
        });

        Check("import: betterpalette files merge and skip duplicates", () =>
        {
            var dir = TempDir("exchange");
            try
            {
                var store = new SnippetStore(Path.Combine(dir, "snippets.json"));
                store.Set(new[] { new Snippet { Name = "Mine", Keyword = ";sig", Text = "my signature" } });
                var here = new SettingsData { DefaultCurrency = "CAD", HideOnBlur = true };
                here.Quicklinks.Add(new Quicklink { Name = "GitHub", Url = "https://www.github.com/", Keyword = "gh" });
                here.Aliases["cmd:emoji"] = "em";
                here.CommandHotkeys["cmd:clipboard"] = "Ctrl+Alt+C";
                var there = new SettingsData { DefaultCurrency = "EUR", HideOnBlur = false, ClipboardPrimaryAction = "copy", PalettePosition = new() { 0.1, 0.9 } };
                there.Quicklinks.Clear();
                there.Quicklinks.Add(new Quicklink { Name = "GH again", Url = "github.com", Keyword = "g" });                       // the same link: skipped
                there.Quicklinks.Add(new Quicklink { Name = "Docs", Url = "https://docs.example.org/{argument}", Keyword = "gh", Icon = "📚" }); // keyword taken: dropped
                there.Aliases["cmd:emoji"] = "theirs";
                there.Aliases["cmd:settings"] = "prefs";
                there.CommandHotkeys["cmd:emoji"] = "Ctrl+Alt+C";   // in use here: skipped
                there.CommandHotkeys["cmd:settings"] = "Ctrl+Alt+P";
                there.HiddenApps.Add(@"C:\x.lnk");
                there.Keywords["clipboard"] = new() { "cb", "pb" };
                var theirSnippets = new List<Snippet>
                {
                    new() { Name = "Dup", Text = "my signature" },
                    new() { Name = "New", Keyword = ";sig", Text = "another\r\ntext", Tags = new() { "t" }, Pinned = true },
                };

                var r1 = Exchange.Import(Exchange.Export(Exchange.Kind.Snippets, there, theirSnippets), here, store, Array.Empty<Hit>());
                if (r1 == null || r1.Settings != null || r1.Outcome.Detail != "Imported 1 snippet · 1 snippet already here") return "snippets: " + r1?.Outcome.Detail;
                var added = store.All.FirstOrDefault(x => x.Name == "New");
                if (store.All.Count != 2 || added is not { Keyword: "", Text: "another\ntext", Pinned: true } || added.Tags.FirstOrDefault() != "t") return "snippet merge";

                var r2 = Exchange.Import(Exchange.Export(Exchange.Kind.Quicklinks, there, theirSnippets), here, store, Array.Empty<Hit>());
                if (r2?.Settings is not { } s2 || r2.Outcome.Detail != "Imported 1 quicklink · 1 quicklink already here") return "quicklinks: " + r2?.Outcome.Detail;
                if (s2.Quicklinks.Count != here.Quicklinks.Count + 1 || s2.Quicklinks[^1] is not { Name: "Docs", Keyword: "", Icon: "📚" }) return "quicklink merge";
                if (here.Quicklinks.Any(q => q.Name == "Docs")) return "the live settings were changed in place";

                var r3 = Exchange.Import(Exchange.Export(Exchange.Kind.Settings, there, theirSnippets), here, store, Array.Empty<Hit>());
                if (r3?.Settings is not { } s3) return "settings: " + r3?.Outcome.Detail;
                if (s3.DefaultCurrency != "EUR" || s3.HideOnBlur || s3.ClipboardPrimaryAction != "copy") return "preferences weren't taken from the file";
                if (s3.Aliases["cmd:emoji"] != "em" || s3.Aliases.GetValueOrDefault("cmd:settings") != "prefs") return "aliases";
                if (s3.CommandHotkeys.ContainsKey("cmd:emoji") || s3.CommandHotkeys.GetValueOrDefault("cmd:settings") != "Ctrl+Alt+P" || s3.CommandHotkeys["cmd:clipboard"] != "Ctrl+Alt+C") return "hotkeys";
                if (!s3.HiddenApps.Contains(@"C:\x.lnk") || string.Join(",", s3.Keywords["clipboard"]) != "cb,clip,pb") return "lists " + string.Join(",", s3.Keywords["clipboard"]);
                if (s3.PalettePosition != null) return "the palette's position came over";
                if (s3.Quicklinks.Count(q => q.Name == "Docs") != 1 || s3.Quicklinks.Any(q => q.Name == "GH again")) return "settings quicklinks";
                // Twice is the same as once.
                var r4 = Exchange.Import(Exchange.Export(Exchange.Kind.Settings, there, theirSnippets), s3, store, Array.Empty<Hit>());
                if (r4 == null || r4.Settings != null || r4.Outcome.Status != "Up to date") return "second import: " + r4?.Outcome.Detail;
                // Not ours: left to the other importers.
                if (Exchange.Import("""{"SearchSources": []}""", here, store, Array.Empty<Hit>()) != null || Exchange.Import("[1]", here, store, Array.Empty<Hit>()) != null) return "claimed a file that isn't an export";
                // A hand-edited settings file can't bring a secret in.
                var planted = Exchange.Import("""{"betterPalette": "settings", "settings": {"apiKey": "PLANTED", "bangs": false}}""", here, store, Array.Empty<Hit>());
                if (planted?.Settings is not { Bangs: false } s5 || JsonSerializer.Serialize(s5, Settings.Json).Contains("PLANTED", StringComparison.Ordinal)) return "a secret-named key was imported";
                return null;
            }
            finally { Remove(dir); }
        });

        Check("import: raycast aliases and hotkeys (both export shapes)", () =>
        {
            var dir = TempDir("raycast");
            try
            {
                var store = new SnippetStore(Path.Combine(dir, "snippets.json"));
                var catalog = new List<Hit>
                {
                    new(Kind.App, "Notepad", "", @"C:\Windows\notepad.exe"), new(Kind.App, "Visual Studio Code", "", @"C:\Start\Visual Studio Code.lnk"),
                    new(Kind.Command, "Clipboard History", "", "cmd:clipboard"),
                };
                // Key codes are macOS': 9 = V, 45 = N, 8 = C, 96 = F5.
                foreach (var (raw, want) in new[] { ("Command-Option-9", "Ctrl+Alt+V"), ("Option-45", "Alt+N"), ("Command-8", null), ("Command-Shift-8", null), ("Control-96", "Ctrl+F5"), ("Option-999", null), ("nonsense", null) })
                {
                    if (RaycastCustomizations.DecodeClassic(raw) != want) return $"hotkey {raw} → {RaycastCustomizations.DecodeClassic(raw) ?? "null"}";
                }
                const string classic = """
                    {"builtin_package_rootSearch": {"rootSearch": [
                        {"key": "builtin_command_clipboardHistory", "hotkey": "Command-Option-11", "alias": "cb2"},
                        {"key": "app_notepad", "path": "/Applications/Notepad.app", "hotkey": "Option-45", "searchTerms": "np"},
                        {"key": "app_code", "path": "/Applications/Visual Studio Code.app", "hotkey": "Command-8"},
                        {"key": "extension_foo.bar", "hotkey": "Option-8", "alias": "fb"},
                        {"key": "app_other", "path": "/Applications/Other.app"}]},
                     "builtin_package_quicklinks": {"quicklinks": [{"name": "Search Wiki", "link": "https://wiki.example.org/?q={Query}"}]},
                     "builtin_package_snippets": {"snippets": [{"name": "Addr", "text": "1 Main St", "keyword": "!addr"}]}}
                    """;
                var here = new SettingsData();
                here.Aliases["cmd:clipboard"] = "mine";
                var r = Exchange.Import(classic, here, store, catalog);
                if (r?.Settings is not { } s) return "classic: " + r?.Outcome.Detail;
                if (s.Aliases["cmd:clipboard"] != "mine" || s.Aliases.GetValueOrDefault(@"C:\Windows\notepad.exe") != "np") return "aliases " + string.Join(",", s.Aliases);
                if (s.CommandHotkeys.GetValueOrDefault("cmd:clipboard") != "Ctrl+Alt+B" || s.CommandHotkeys.GetValueOrDefault(@"C:\Windows\notepad.exe") != "Alt+N" || s.CommandHotkeys.Count != 2) return "hotkeys " + string.Join(",", s.CommandHotkeys);
                if (!s.Quicklinks.Any(q => q.Url == "https://wiki.example.org/?q={argument}") || store.All.All(x => x.Keyword != "!addr")) return "quicklinks and snippets of the export";
                const string wantDetail = "Imported 1 quicklink, 1 snippet, 1 alias, 2 hotkeys · 1 alias already here · skipped 1 for commands that aren't here, 1 hotkey that can't be a Windows hotkey";
                if (r.Outcome.Detail != wantDetail) return "detail: " + r.Outcome.Detail;

                const string newer = """
                    {"settings": {"commands": [
                        {"id": "c:r:applications::*::application::=::C:\\Windows\\notepad.exe", "alias": "note",
                         "windowsHotkey": {"kind": {"type": "SingleStep", "shortcut": {"modifiers": [{"modifier": "Meta"}, {"modifier": "Shift"}], "key": {"type": "LayoutIndependent", "code": 45}}}}},
                        {"id": "c:r:quicklinks::*::quicklink::=::ql-1", "alias": "wk",
                         "macosHotkey": {"kind": {"type": "SingleStep", "shortcut": {"modifiers": [{"modifier": "Cmd"}, {"modifier": "Option"}], "key": {"type": "LayoutIndependent", "code": 13}}}}},
                        {"id": "c:r:applications::*::application::=::/Applications/Notepad.app", "macosHotkey": {"kind": {"type": "MultiStep"}}},
                        {"id": "c:r:something::else", "alias": "zz"}]},
                     "quicklinks": {"quicklinks": [{"id": "ql-1", "name": "Wiki", "link": "https://wiki2.example.org"}]}}
                    """;
                var r2 = Exchange.Import(newer, new SettingsData(), store, catalog);
                if (r2?.Settings is not { } s2) return "newer: " + r2?.Outcome.Detail;
                var wiki = s2.Quicklinks.FirstOrDefault(q => q.Name == "Wiki");
                if (wiki == null || s2.Aliases.GetValueOrDefault(wiki.Action) != "wk" || s2.CommandHotkeys.GetValueOrDefault(wiki.Action) != "Ctrl+Alt+W") return "quicklink alias/hotkey " + string.Join(",", s2.CommandHotkeys);
                if (s2.Aliases.GetValueOrDefault(@"C:\Windows\notepad.exe") != "note" || s2.CommandHotkeys.GetValueOrDefault(@"C:\Windows\notepad.exe") != "Shift+Win+N") return "app alias/hotkey " + string.Join(",", s2.CommandHotkeys);
                // The same hotkey for two commands: the first keeps it.
                var clash = new List<RaycastCustomization> { new("builtin_command_clipboardHistory", "", null, "Alt+N", true), new("builtin_command_searchEmoji", "", null, "Alt+N", true), new("builtin_command_lockScreen", "", null, "Ctrl+Space", true) };
                var applied = RaycastCustomizations.Apply(clash, new SettingsData(), catalog);
                return applied.Hotkeys is { Added: 1, Existing: 2 } ? null : $"clash {applied.Hotkeys.Added} {applied.Hotkeys.Existing}";
            }
            finally { Remove(dir); }
        });
    }

    // ---- 5.21 Script folders and live reload -----------------------------------------------------------------------

    private static void Scripts(Action<string, Func<string?>> Check)
    {
        const string script = "# @raycast.schemaVersion 1\n# @raycast.title {0}\n# @raycast.mode silent\n# @raycast.icon icon.png\n# @raycast.currentDirectoryPath {1}\n'hi'\n";

        Check("scripts: several folders, currentDirectoryPath, image icons", () =>
        {
            var root = TempDir("scripts");
            try
            {
                string a = Path.Combine(root, "a"), b = Path.Combine(root, "b"), missing = Path.Combine(root, "missing");
                Directory.CreateDirectory(a);
                Directory.CreateDirectory(b);
                File.WriteAllBytes(Path.Combine(b, "icon.png"), new byte[] { 1 });
                File.WriteAllText(Path.Combine(a, "one.ps1"), string.Format(script, "One", "~"));
                File.WriteAllText(Path.Combine(b, "two.ps1"), string.Format(script, "Two", root));
                File.WriteAllText(Path.Combine(b, "notes.txt"), "# @raycast.title Not a script");
                var all = ScriptCommands.ScanAll(new[] { a, b, missing, a });
                if (string.Join(",", all.Select(c => c.Title)) != "One,Two") return "scanned " + string.Join(",", all.Select(c => c.Title));
                if (Directory.Exists(missing)) return "an extra folder that doesn't exist was created";
                var (one, two) = (all[0], all[1]);
                if (one.IconFile != null || two.IconFile != Path.Combine(b, "icon.png")) return "image icon " + two.IconFile;
                if (one.WorkingDirectory != Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) || two.WorkingDirectory != root) return "currentDirectoryPath " + one.WorkingDirectory;
                if (ScriptCommands.StartInfo(two, Array.Empty<string>()).Start?.WorkingDirectory != root || ScriptCommands.StartInfo(one with { WorkingDirectory = missing }, Array.Empty<string>()).Start?.WorkingDirectory != a) return "working directory";
                var s = new SettingsData { ScriptsDirectory = a, ScriptsDirectories = new() { b, " ", "relative", b.ToUpperInvariant() + "\\", "%TEMP%\\bp-x", "~/Scripts" } };
                var folders = ScriptCommands.DirectoriesFor(s);
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (folders.Count != 4 || folders[1] != b || folders[2].Contains('%') || folders[3] != home + @"\Scripts") return "folders " + string.Join(" | ", folders);
                var json = JsonSerializer.SerializeToNode(s, Settings.Json)!;
                return json["scriptsDirectories"] is JsonArray { Count: 6 } ? null : "scriptsDirectories key";
            }
            finally { Remove(root); }
        });

        Check("scripts: live reload (debounced, script files only, stops when disposed)", () =>
        {
            var root = TempDir("script-watch");
            string a = Path.Combine(root, "a"), b = Path.Combine(root, "b");
            Directory.CreateDirectory(a);
            Directory.CreateDirectory(b);
            int fired = 0;
            using var signal = new AutoResetEvent(false);
            var watcher = new ScriptWatcher(() => { Interlocked.Increment(ref fired); signal.Set(); }, debounceMs: 150);
            try
            {
                watcher.Watch(new[] { a, b, Path.Combine(root, "missing") });
                if (watcher.Watched.Count != 2) return $"watching {watcher.Watched.Count} folders";
                // Not a script: nothing.
                File.WriteAllText(Path.Combine(a, "readme.txt"), "x");
                if (signal.WaitOne(500)) return "a .txt file caused a reload";
                // A burst of saves in both folders: one reload.
                for (int i = 0; i < 5; i++)
                {
                    File.WriteAllText(Path.Combine(a, "one.ps1"), string.Format(script, "One " + i, "~"));
                    File.WriteAllText(Path.Combine(b, "two.py"), string.Format(script, "Two " + i, "~"));
                }
                if (!signal.WaitOne(5000)) return "no reload after saving a script";
                Thread.Sleep(400);
                if (fired != 1) return $"{fired} reloads for one burst";
                // Deleting one reloads too.
                File.Delete(Path.Combine(b, "two.py"));
                if (!signal.WaitOne(5000)) return "no reload after deleting a script";
                // Another folder list replaces the watchers; a disposed one is silent.
                watcher.Watch(new[] { a });
                if (watcher.Watched.Count != 1) return "folders not replaced";
                File.WriteAllText(Path.Combine(b, "three.ps1"), "x");
                if (signal.WaitOne(500)) return "an unwatched folder caused a reload";
                watcher.Dispose();
                int before = fired;
                File.WriteAllText(Path.Combine(a, "four.ps1"), "x");
                Thread.Sleep(400);
                if (fired != before) return "a reload after Dispose";
                watcher.Watch(new[] { a, b });
                if (watcher.Watched.Count != 0) return "a disposed watcher watches again";
                return ScriptWatcher.IsRelevant(@"C:\s\x.PS1") && ScriptWatcher.IsRelevant("icon.png") && !ScriptWatcher.IsRelevant("x.txt") && !ScriptWatcher.IsRelevant(null) ? null : "IsRelevant";
            }
            finally { watcher.Dispose(); Remove(root); }
        });
    }
}
