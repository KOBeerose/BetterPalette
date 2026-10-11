// Self-test for the productivity extras of 2026-10-11 (ROADMAP 6.8, 6.17–6.20, 6.23, 6.24): the calculator's thousands
// separators (Answers/CalcNumbers.cs), with made-up NumberFormatInfos so nothing depends on the PC's region; clipboard
// bursts, deleting by time, Paste as PNG and Share's data package on a store of the check's own (the sheet isn't shown).

using System.Globalization;
using System.Text;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void ProductivityChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("calculator: thousands separators from the region (input, output, Copy Unformatted Answer)", () => CalcGroupingCheck(palette));
        Check("clipboard: copies at the same moment grouped, delete the last hour or day, Paste as PNG, Share's package", () => ClipboardExtrasCheck(palette));
        Check("files: sort a folder by date or name (remembered), Exclude from Index, Open in Terminal, Save as Quicklink", () => FileExtrasCheck(palette));
        Check("auto quit: default duration, paused for sound and the microphone, never Explorer or BetterPalette", () =>
        {
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (!AutoQuit.Never(explorer) || !AutoQuit.Never(Environment.ProcessPath!) || !AutoQuit.Never(@"C:\Elsewhere\BetterPalette.exe") || AutoQuit.Never(@"C:\Tools\notepad++.exe")) return "Never";
            var rules = AutoQuit.Rules(new SettingsData { AutoQuit = new() { [explorer] = 5, [Environment.ProcessPath!] = 5, [@"C:\Tools\app.exe"] = 5 } });
            if (rules.Count != 1 || !rules.ContainsKey(@"C:\Tools\app.exe")) return "rules: " + string.Join(", ", rules.Keys);
            var due = new (string, IEnumerable<uint>)[] { (@"C:\A\a.exe", new uint[] { 11 }), (@"C:\B\b.exe", new uint[] { 21, 22 }) };
            if (string.Join(",", AutoQuit.Paused(due, new HashSet<uint> { 22 }, 0)) != @"C:\B\b.exe") return "a player is kept open";
            if (AutoQuit.Paused(due, new HashSet<uint>(), 1).Count != 2 || AutoQuit.Paused(due, new HashSet<uint>(), 0).Count != 0) return "the microphone pauses everything";
            if (AutoQuit.Label(60) != "1 Hour" || AutoQuit.Label(240) != "4 Hours" || AutoQuit.Label(15) != "15 Minutes") return "labels";
            if (new SettingsData { AutoQuitDefaultMinutes = 50 }.AutoQuitDefault != 60 || new SettingsData().AutoQuitDefault != 30) return "default snapping";
            // The real readers answer quickly and change nothing (what they find depends on the PC).
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var playing = Native.AudioSessions.PlayingProcesses();
            var mic = Native.AudioActivity.MicrophoneUsers();
            if (watch.ElapsedMilliseconds > 2000) return $"the readers took {watch.ElapsedMilliseconds} ms";
            Notes["autoQuitMedia"] = $"{playing.Count} playing, {mic.Count} on the microphone, {watch.ElapsedMilliseconds} ms";
            var before = Settings.Data.Clone();
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var next = Settings.Data.Clone();
                next.AutoQuitDefaultMinutes = 60;
                next.AutoQuitPauseForMedia = false;
                Settings.Update(next);
                return w.AutoQuitChoicesSummary() == "60 off" ? null : "Settings shows " + w.AutoQuitChoicesSummary();
            }
            finally { w.Close(); Settings.Update(before); }
        });
        Check("scripts: description and author, URL and dark icons (cached, bounded; against the mock), fallback commands, Create Script Command", () => ScriptExtrasCheck(palette));
        Check("quicklinks and keys: Search Quicklinks, Copy Name, Ctrl+K sections, Remove Alias / Remove Hotkey, F1 and Ctrl+Shift+/ open the manual", () => QuicklinkKeysCheck(palette));
        Check("emoji: emoji a line and the primary action (paste or copy), in the grid and in Settings", () =>
        {
            var before = Settings.Data.Clone();
            try
            {
                palette.TestEnter(Mode.Emoji, "");
                if (palette.TestGridColumns != 8) return "default columns " + palette.TestGridColumns;
                string FirstTwo()
                {
                    var hit = palette.TestHits.First(h => h.Kind == Kind.Emoji);
                    return string.Join(", ", palette.TestActionsOn(hit.Action).Take(2));
                }
                if (!FirstTwo().StartsWith("Paste ", StringComparison.Ordinal) || !FirstTwo().Contains("[↵], Copy ", StringComparison.Ordinal)) return "paste first: " + FirstTwo();
                var next = Settings.Data.Clone();
                next.EmojiColumns = 99;
                next.EmojiPrimaryAction = "copy";
                Settings.Update(next);
                palette.TestEnter(Mode.Root, "");
                palette.TestEnter(Mode.Emoji, "");
                if (palette.TestGridColumns != 10) return "columns clamped to 10: " + palette.TestGridColumns;
                if (!FirstTwo().StartsWith("Copy ", StringComparison.Ordinal) || !FirstTwo().EndsWith("[Ctrl+↵]", StringComparison.Ordinal) || !FirstTwo().Contains("[↵], Paste ", StringComparison.Ordinal)) return "copy first: " + FirstTwo();
                var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
                try { if (w.EmojiChoicesSummary() != "copy 10") return "Settings shows " + w.EmojiChoicesSummary(); }
                finally { w.Close(); }
                return null;
            }
            finally
            {
                Settings.Update(before);
                palette.TestEnter(Mode.Root, "");
            }
        });
    }

    private static string? FileExtrasCheck(PaletteWindow palette)
    {
        var dir = ScratchDir("files-productivity");
        var before = Settings.Data.Clone();
        try
        {
            var sub = Directory.CreateDirectory(Path.Combine(dir, "Sub")).FullName;
            var a = Path.Combine(dir, "a.txt");
            var b = Path.Combine(dir, "b.txt");
            File.WriteAllText(a, "a");
            File.WriteAllText(b, "b");
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-2));
            File.SetLastWriteTimeUtc(b, DateTime.UtcNow.AddDays(-1));
            string Names() => string.Join(",", palette.TestHits.Select(h => h.Title));
            // By name, then by date (newest first, folders still first), remembered for that folder only.
            palette.TestEnter(Mode.Files, dir + "\\");
            if (Names() != "Sub,a.txt,b.txt") return "by name: " + Names();
            var actions = palette.TestActionsOn(a);
            foreach (var want in new[] { "Open in Terminal [Ctrl+Alt+T]", "Save as Quicklink", "Exclude from Index", "Sort by Date Modified" })
                if (!actions.Contains(want)) return $"no {want}: " + string.Join(", ", actions);
            if (!palette.TestRunAction(a, "Sort by Date Modified")) return "Sort by Date Modified didn't run";
            if (Names() != "Sub,b.txt,a.txt") return "by date: " + Names();
            if (!Settings.Data.SortsByDate(dir + "\\") || Settings.Data.SortsByDate(sub) || !Settings.Data.FolderSort.ContainsKey(dir.ToLowerInvariant())) return "the sort isn't kept per folder: " + string.Join(";", Settings.Data.FolderSort.Keys);
            palette.TestEnter(Mode.Files, dir + "\\");
            if (Names() != "Sub,b.txt,a.txt" || !palette.TestActionsOn(a).Contains("Sort by Name")) return "not remembered: " + Names();
            palette.TestRunAction(a, "Sort by Name");
            if (Names() != "Sub,a.txt,b.txt" || Settings.Data.FolderSort.Count != before.FolderSort.Count) return "back to by name: " + Names();
            palette.TestEnter(Mode.Root, "");

            // Exclude from Index: the path, and what's under a folder; ~ and %VARIABLES% in the list.
            var next = Settings.Data.Clone();
            next.FileSearchExcluded = new() { FileSearch.Tilde(sub), "%BP_TEST_EXCLUDED%\\Private", @"C:\BpExcluded\" };
            Settings.Update(next);
            Environment.SetEnvironmentVariable("BP_TEST_EXCLUDED", dir);
            var s = Settings.Data;
            if (!s.ExcludedFromFiles(sub) || !s.ExcludedFromFiles(Path.Combine(sub, "deep", "x.txt")) || s.ExcludedFromFiles(sub + "Other\\x.txt") || s.ExcludedFromFiles(a)
                || !s.ExcludedFromFiles(Path.Combine(dir, "Private", "notes.md")) || FileSearch.Useful(@"C:\BpExcluded\x.txt") || !FileSearch.Useful(@"C:\BpIncluded\x.txt")) return "exclusion rules";
            palette.TestEnter(Mode.Files, dir + "\\");
            if (!palette.TestRunAction(b, "Exclude from Index")) return "Exclude from Index didn't run";
            if (!Settings.Data.ExcludedFromFiles(b) || Settings.Data.FileSearchExcluded.Count != 4) return "Exclude from Index: " + string.Join(";", Settings.Data.FileSearchExcluded);

            // Open in Terminal: Windows Terminal with -d (";" escaped, a drive's root kept off the quote), else a console.
            var started = new List<System.Diagnostics.ProcessStartInfo>();
            FileExtras.TestStart = started.Add;
            FileExtras.TestWindowsTerminal = @"C:\Fake\wt.exe";
            var odd = Directory.CreateDirectory(Path.Combine(dir, "x;y")).FullName;
            if (FileExtras.OpenTerminal(Path.Combine(odd)) != null || FileExtras.OpenTerminal(a) != null) return "Open in Terminal failed";
            if (started[0].FileName != @"C:\Fake\wt.exe" || string.Join("|", started[0].ArgumentList) != "-d|" + odd.Replace(";", "\\;", StringComparison.Ordinal)) return "wt: " + string.Join("|", started[0].ArgumentList);
            if (string.Join("|", started[1].ArgumentList) != "-d|" + dir || started[1].UseShellExecute) return "a file's folder: " + string.Join("|", started[1].ArgumentList);
            if (string.Join("|", FileExtras.TerminalIn(@"C:\").ArgumentList) != @"-d|C:\.") return "a drive's root";
            FileExtras.TestWindowsTerminal = "";
            var console = FileExtras.TerminalIn(dir);
            if (!console.FileName.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase) || !console.UseShellExecute || console.WorkingDirectory != dir || console.ArgumentList.Count != 0) return "without Windows Terminal: " + console.FileName;
            if (FileExtras.OpenTerminal(Path.Combine(dir, "gone", "x.txt")) == null) return "a missing folder opened a terminal";
            return null;
        }
        finally
        {
            FileExtras.TestStart = null;
            FileExtras.TestWindowsTerminal = null;
            Environment.SetEnvironmentVariable("BP_TEST_EXCLUDED", null);
            Settings.Update(before);
            palette.TestEnter(Mode.Root, "");
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    private static string? ScriptExtrasCheck(PaletteWindow palette)
    {
        var dir = ScratchDir("scripts-productivity");
        var before = Settings.Data.Clone();
        var current = ScriptCommands.Current;
        (System.Diagnostics.Process Process, int Port)? mock = null;
        try
        {
            mock = StartMock("script_icon_mock.py");
            int port = mock?.Port ?? 9;
            ScriptIcons.TestAllowLoopback = true;
            // Headers: description, author, authorURL; iconDark wins over icon; https icons only (and the mock's 127.0.0.1).
            var search = Path.Combine(dir, "search-notes.ps1");
            File.WriteAllText(search, $"# @raycast.schemaVersion 1\n# @raycast.title Search Notes\n# @raycast.mode compact\n# @raycast.description Find a word in my notes\n# @raycast.author Taha\n# @raycast.authorURL https://example.com/taha\n# @raycast.icon 📝\n# @raycast.iconDark http://127.0.0.1:{port}/icon.png\n# @raycast.argument1 {{ \"type\": \"text\", \"placeholder\": \"word\" }}\n\"found $args\"\n");
            File.WriteAllText(Path.Combine(dir, "plain.ps1"), "# @raycast.schemaVersion 1\n# @raycast.title Plain\n# @raycast.icon http://example.com/x.png\n# @raycast.argument1 { \"type\": \"password\", \"placeholder\": \"secret\" }\n");
            var scanned = ScriptCommands.Scan(dir);
            var notes = scanned.Single(s => s.Title == "Search Notes");
            var plain = scanned.Single(s => s.Title == "Plain");
            if (notes is not { Description: "Find a word in my notes", Author: "Taha", AuthorUrl: "https://example.com/taha", Icon: null, TakesText: true } || notes.IconUrl != $"http://127.0.0.1:{port}/icon.png") return "parsed: " + notes;
            if (plain.IconUrl != null || plain.Icon != null || plain.TakesText) return "an http icon or a password-first script: " + plain;
            if (ScriptIcons.Usable("https://192.168.1.4/i.png") || ScriptIcons.Usable("https://localhost/i.png") || !ScriptIcons.Usable("https://example.com/i.png")) return "usable URLs";
            // This folder as the scripts folder (so a rescan finds the same scripts), the script as a fallback command.
            var next = Settings.Data.Clone();
            next.ScriptsDirectory = dir;
            next.FallbackCommands = new() { "web", notes.Action };
            Settings.Update(next);
            ScriptCommands.Current = scanned;

            // The row and Ctrl+K: the description as the subtitle, the author beside "Script", the author's page.
            var (row, actions) = palette.TestScriptRow(new Hit(Kind.Command, notes.Title, "Script", notes.Action));
            if (row != "Search Notes [Find a word in my notes] Script · Taha" || !actions.Contains("Open Taha's Page")) return $"row {row} | {string.Join(", ", actions)}";

            // The URL icon: downloaded once into the cache, then read from it; refused: too big, not an image, a redirect.
            if (mock != null)
            {
                foreach (var f in Directory.Exists(ScriptIcons.CacheDirectory) ? Directory.GetFiles(ScriptIcons.CacheDirectory) : Array.Empty<string>()) File.Delete(f);
                ScriptIcons.Forget();
                string? got = null;
                ScriptIcons.Request(notes.IconUrl!, f => got = f);
                if (!PumpUntil(() => got != null, TimeSpan.FromSeconds(10)) || !File.Exists(got)) return "the icon wasn't downloaded";
                string? again = null;
                ScriptIcons.Request(notes.IconUrl!, f => again = f);
                if (again != got) return "the cached icon wasn't used at once";
                int bad = 0;
                foreach (var path in new[] { "big.png", "page.html", "moved.png" }) ScriptIcons.Request($"http://127.0.0.1:{port}/{path}", _ => bad++);
                Pump(Task.Delay(1500), TimeSpan.FromSeconds(5));
                if (bad != 0 || Directory.GetFiles(ScriptIcons.CacheDirectory, "*.img").Length != 1) return $"{bad} refused icons were kept";
                using var client = new System.Net.Http.HttpClient();
                if (client.GetStringAsync($"http://127.0.0.1:{port}/count").GetAwaiter().GetResult() != "1") return "the icon was fetched more than once";
                for (int i = 0; i < ScriptIcons.MaxFiles + 5; i++) File.WriteAllBytes(Path.Combine(ScriptIcons.CacheDirectory, $"fill{i}.img"), new byte[10]);
                ScriptIcons.Trim();
                if (Directory.GetFiles(ScriptIcons.CacheDirectory, "*.img").Length > ScriptIcons.MaxFiles) return "the cache isn't bounded";
                foreach (var f in Directory.GetFiles(ScriptIcons.CacheDirectory)) File.Delete(f);
            }

            // As a fallback command: the search fills its first argument.
            if (!FallbackCatalog.Items(Settings.Data).Any(i => i.Id == notes.Action && i.On) || FallbackCatalog.Items(Settings.Data).Any(i => i.Id == plain.Action)) return "Settings' fallback list";
            palette.TestEnter(Mode.Root, "quarterly plan");
            var fallback = notes.Action + "\u001fquarterly plan";
            if (palette.TestHits.LastOrDefault()?.Action != fallback) return "fallback row: " + string.Join(" | ", palette.TestHits.Select(h => h.Title));
            var ran = new List<string>();
            palette.TestScriptRunner = (s, args) => ran.Add($"{s.Title}({string.Join("|", args)})");
            if (!palette.TestRunAction(fallback, "Run Script") || ran.SingleOrDefault() != "Search Notes(quarterly plan)") return "fallback run: " + string.Join(";", ran);

            // Create Script Command: a title, a language, a file in the main folder with the headers, opened to edit.
            string? opened = null;
            palette.TestScriptEditor = p => opened = p;
            palette.TestCreateScriptCommand();
            if (!palette.TestAnswerPrompt("Deploy Staging!") || !palette.TestAnswerPrompt("Python")) return "Create Script Command's prompts";
            if (opened != Path.Combine(dir, "deploy-staging.py") || ScriptCommands.Parse(opened, File.ReadAllText(opened)) is not { Title: "Deploy Staging!", Mode: "compact", Description: "What it does", TakesText: true }) return "created: " + opened;
            foreach (var (label, ext) in ScriptTemplate.Languages)
            {
                var text = ScriptTemplate.For("T", ext, "me");
                if (ScriptCommands.Parse(@"C:\x\t" + ext, text) is not { Title: "T", Author: "me" }) return "template " + label;
            }
            if (ScriptTemplate.PathFor(dir, "Deploy Staging!", ".py") != Path.Combine(dir, "deploy-staging-2.py")) return "a second one isn't numbered";
            return null;
        }
        finally
        {
            palette.TestScriptRunner = null;
            palette.TestScriptEditor = null;
            ScriptIcons.TestAllowLoopback = false;
            ScriptIcons.Forget();
            ScriptCommands.Current = current;
            Settings.Update(before);
            palette.TestEnter(Mode.Root, "");
            if (mock is { } m) StopMock(m.Process);
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    private static string? QuicklinkKeysCheck(PaletteWindow palette)
    {
        var before = Settings.Data.Clone();
        try
        {
            // Sections: the primary actions first with no header, then Actions, Copy, Organize, Remove; short lists flat.
            PaletteAction A(string title, string keys = "") => new(title, keys, () => { });
            var arranged = ActionSections.Arrange(new[] { A("Open", "↵"), A("Copy Path", "Ctrl+↵"), A("Show in Explorer", "Shift+↵"), A("Copy Name", "Ctrl+Shift+C"), A("Pin", "Ctrl+P"), A("Delete", "Ctrl+D"), A("Open With…") });
            var shown = string.Join(", ", arranged.Select(a => a.Section == null ? a.Title : $"[{a.Section}] {a.Title}"));
            if (shown != "Open, Copy Path, Show in Explorer, [Actions] Open With…, [Copy] Copy Name, [Organize] Pin, [Remove] Delete") return "sections: " + shown;
            if (ActionSections.Arrange(new[] { A("Open", "↵"), A("Copy", "Ctrl+↵"), A("Delete") }).Any(a => a.Section != null)) return "a short list got headers";

            // Search Quicklinks: its own list, by name, filtered by name, keyword, link or #tag; Copy Name on each.
            var next = Settings.Data.Clone();
            var docs = new Quicklink { Name = "Zeta Docs", Url = "https://example.com/docs", Keyword = "zd", Tags = new() { "work" } };
            var alpha = new Quicklink { Name = "Alpha Search", Url = "https://example.com/s?q={argument}" };
            next.Quicklinks.Add(docs);
            next.Quicklinks.Add(alpha);
            next.Aliases["cmd:caffeinate"] = "zzcaf";
            next.CommandHotkeys["cmd:caffeinate"] = "Ctrl+Alt+Shift+F11";
            Settings.Update(next);
            if (palette.CommandCatalog.All(h => h.Action != "cmd:quicklinks") || palette.CommandCatalog.All(h => h.Action != "cmd:manual")) return "no Search Quicklinks / Open Manual command";
            palette.TestEnter(Mode.Quicklinks, "");
            var names = palette.TestHits.Select(h => h.Title).ToList();
            if (names.IndexOf("Alpha Search") < 0 || names.IndexOf("Alpha Search") > names.IndexOf("Zeta Docs")) return "list: " + string.Join(", ", names);
            palette.TestEnter(Mode.Quicklinks, "#work");
            if (palette.TestHits.Select(h => h.Title).SingleOrDefault() != "Zeta Docs") return "#work: " + string.Join(", ", palette.TestHits.Select(h => h.Title));
            if (!palette.TestActionsOn(docs.Action).Contains("Copy Name [Ctrl+Shift+C]")) return "no Copy Name: " + string.Join(", ", palette.TestActionsOn(docs.Action));

            // Remove Alias / Remove Hotkey, offered only when there's one.
            palette.TestEnter(Mode.Root, "caffeinate");
            var actions = palette.TestActionsOn("cmd:caffeinate");
            if (!actions.Contains("Remove Alias") || !actions.Contains("Remove Hotkey")) return "remove actions: " + string.Join(", ", actions);
            palette.TestRunAction("cmd:caffeinate", "Remove Alias");
            palette.TestRunAction("cmd:caffeinate", "Remove Hotkey");
            if (Settings.Data.Aliases.ContainsKey("cmd:caffeinate") || Settings.Data.CommandHotkeys.ContainsKey("cmd:caffeinate")) return "not removed";
            palette.TestEnter(Mode.Root, "caffeinate");
            actions = palette.TestActionsOn("cmd:caffeinate");
            if (actions.Contains("Remove Alias") || actions.Contains("Remove Hotkey")) return "offered with none: " + string.Join(", ", actions);

            // The manual: F1 and Ctrl+Shift+/ open dist\manual\index.html (when the build made it).
            var opened = new List<string>();
            palette.TestManualOpener = opened.Add;
            palette.TestKey(System.Windows.Input.Key.F1);
            palette.TestKey(System.Windows.Input.Key.OemQuestion, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift);
            bool built = File.Exists(PaletteWindow.ManualIndex);
            Notes["manual"] = built ? "in the build" : "not in this build";
            if (built ? opened.Count != 2 || opened.Any(o => o != PaletteWindow.ManualIndex) : opened.Count != 0) return "manual: " + string.Join(", ", opened);
            return null;
        }
        finally
        {
            palette.TestManualOpener = null;
            Settings.Update(before);
            palette.TestEnter(Mode.Root, "");
        }
    }

    /// <summary>A fresh folder in the test run's data folder (deleted with it).</summary>
    private static string ScratchDir(string name)
    {
        var dir = Path.Combine(Settings.LocalDirectory, name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string? ClipboardExtrasCheck(PaletteWindow palette)
    {
        var dir = ScratchDir("clip-productivity");
        try
        {
            long now = 1_000_000;
            var h = new ClipboardHistory(dir) { Clock = () => now, GroupBursts = true };
            // A burst from one app: the last copy wins; files add up; another app, a pause or a pinned item breaks it.
            h.Insert(ClipKind.Text, "first draft", null, "app");
            now += 200;
            h.Insert(ClipKind.Text, "final text", null, "app");
            if (string.Join("|", h.Items().Select(i => i.Text)) != "final text") return "burst: " + string.Join("|", h.Items().Select(i => i.Text));
            now += 200;
            h.Insert(ClipKind.Text, "other app", null, "other");
            now += 600;
            h.Insert(ClipKind.Text, "after a pause", null, "other");
            if (h.Items().Count != 3) return "a pause or another app was grouped: " + string.Join("|", h.Items().Select(i => i.Text));
            now += 2000;
            h.Insert(ClipKind.File, @"C:\a.txt", null, "explorer");
            now += 100;
            h.Insert(ClipKind.File, @"C:\b.txt", null, "explorer");
            if (h.Items(kind: ClipKind.File).SingleOrDefault()?.Text != "C:\\a.txt\nC:\\b.txt") return "files: " + string.Join("|", h.Items(kind: ClipKind.File).Select(i => i.Text.Replace("\n", "+")));
            now += 2000;
            h.Insert(ClipKind.Text, "older item", null, "app"); // an existing item copied again isn't removed by the next copy
            now += 2000;
            h.Insert(ClipKind.Text, "final text", null, "app");
            now += 100;
            h.Insert(ClipKind.Text, "right after", null, "app");
            if (h.Items("final text").Count != 1) return "an older item copied again was dropped by a burst";
            var off = new ClipboardHistory(ScratchDir("clip-productivity-off")) { Clock = () => now, GroupBursts = false };
            off.Insert(ClipKind.Text, "one", null, "app");
            off.Insert(ClipKind.Text, "two", null, "app");
            if (off.Items().Count != 2) return "grouping off still grouped";

            // Delete the last hour: unpinned items newer than the cutoff go; older and pinned ones stay.
            var old = h.Items("after a pause").Single();
            h.Append(new ClipboardHistory.Record { Op = "touch", Id = old.Id, Created = DateTimeOffset.UtcNow.AddHours(-3).ToUnixTimeMilliseconds() });
            var kept = h.Items("other app").Single();
            h.SetPinned(kept.Id, true);
            int gone = h.DeleteSince(DateTime.UtcNow.AddHours(-1));
            var left = string.Join("|", h.Items().Select(i => i.Text).OrderBy(t => t, StringComparer.Ordinal));
            if (left != "after a pause|other app") return $"delete the last hour: {gone} gone, left {left}";
            if (Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir, "clipboard.db"))).Contains("right after", StringComparison.Ordinal)) return "log not sealed";
            if (new ClipboardHistory(dir).Items().Count != 2) return "deleted items came back on reopening";

            // Paste as PNG: a .png file named after the item, plus the PNG format; swept after 10 minutes.
            var png = ScreenCapture.Png(4, 3, new byte[48]);
            h.Insert(ClipKind.Image, "Image 4×3", png, "snip");
            var image = h.Items(kind: ClipKind.Image).Single();
            var data = h.ComposePng(image);
            var files = data?.GetFileDropList();
            if (files is not { Count: 1 } || Path.GetFileName(files[0]) != "Image 4×3.png" || !File.ReadAllBytes(files[0]!).SequenceEqual(png) || data!.GetData("PNG") is not MemoryStream) return "Paste as PNG's data";
            var folder = Path.GetDirectoryName(files[0])!;
            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddMinutes(-11));
            h.SweepPngFiles(TimeSpan.FromMinutes(10));
            if (Directory.Exists(folder)) return "the PNG file wasn't swept";
            var (actions, _, _) = palette.TestClipActions(new ClipItem { Id = -301, Kind = ClipKind.Image, Text = "Image 4×3", Ocr = "" });
            int at = actions.IndexOf("Paste as PNG");
            if (at < 0 || !actions.Contains("Share…") || !actions.Contains("Delete Items from the Last Hour") || !actions.Contains("Delete Items from the Last 24 Hours")) return "actions: " + string.Join(", ", actions);
            var (textActions, _, _) = palette.TestClipActions(new ClipItem { Id = -302, Kind = ClipKind.Text, Text = "x" });
            if (textActions.Contains("Paste as PNG")) return "Paste as PNG on text";

            // Share's package (the sheet itself is never shown in a test run): text, a link, a picture as a file and a bitmap.
            var text = ClipShare.PackageAsync(new ClipItem { Kind = ClipKind.Text, Text = "hello there" }, h);
            var link = ClipShare.PackageAsync(new ClipItem { Kind = ClipKind.Link, Text = "https://example.com/a" }, h);
            var pic = ClipShare.PackageAsync(image, h);
            var timeout = TimeSpan.FromSeconds(10);
            if (!Pump(Task.WhenAll(text, link, pic), timeout)) return "share packages didn't finish";
            return ShareFormats(text.Result, link.Result, pic.Result);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    private static string? ShareFormats(params Windows.ApplicationModel.DataTransfer.DataPackage?[] packages)
    {
        var formats = packages.Select(p => p == null ? "null" : $"{p.Properties.Title}:{string.Join(",", p.GetView().AvailableFormats.OrderBy(f => f, StringComparer.Ordinal))}").ToList();
        string want0 = "hello there:Text", want1 = "https://example.com/a:Text,UniformResourceLocatorW";
        if (formats[0] != want0 || formats[1] != want1
            || !formats[2].StartsWith("Image 4×3:", StringComparison.Ordinal) || !formats[2].Contains("Bitmap", StringComparison.Ordinal) || !formats[2].Contains("Shell IDList Array", StringComparison.Ordinal)) // storage items, as the shell names them
            return "share formats: " + string.Join(" | ", formats) + $" (want {want0} | {want1})";
        return null;
    }

    private static NumberFormatInfo Region(string group, string dec, params int[] sizes)
    {
        var nf = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        nf.NumberGroupSeparator = group;
        nf.NumberDecimalSeparator = dec;
        nf.NumberGroupSizes = sizes.Length == 0 ? new[] { 3 } : sizes;
        return nf;
    }

    private static string? CalcGroupingCheck(PaletteWindow palette)
    {
        var de = Region(".", ",");
        var ch = Region("’", ".");
        var fr = Region("\u202F", ",");
        var en = Region(",", ".");
        var india = Region(",", ".", 3, 2);
        // Input: whole, validly grouped numbers only; lists, versions and arguments stay as typed.
        var cases = new (NumberFormatInfo Nf, bool Comma, string In, string Out)[]
        {
            (de, true, "1.234,5 + 1", "1234,5 + 1"), (de, true, "1.234.567 * 2", "1234567 * 2"), (de, true, "1.5 + 2", "1.5 + 2"),
            (de, true, "1.2.3 + 1", "1.2.3 + 1"), (de, true, "1.2345 + 1", "1.2345 + 1"), (de, true, "v1.234 + 1", "v1.234 + 1"),
            (de, true, "(1.000 + 2.000) / 3", "(1000 + 2000) / 3"), (de, true, "1.234km", "1.234km"), (de, true, "12.345,6,7", "12.345,6,7"),
            (ch, false, "1’234.5 * 2", "1234.5 * 2"), (ch, false, "1'234 + 1", "1234 + 1"),
            (fr, true, "1 234,5 + 1", "1234,5 + 1"), (fr, true, "10\u00A0000 / 4", "10000 / 4"), (fr, true, "1 23 + 4", "1 23 + 4"),
            (india, false, "1,23,456.7 + 1", "123456.7 + 1"), (india, false, "1,234,567 + 1", "1,234,567 + 1"),
            (en, false, "max(1, 234)", "max(1, 234)"),
        };
        foreach (var (nf, comma, input, want) in cases)
        {
            var got = CalcNumbers.Ungroup(input, nf, comma);
            if (got != want) return $"ungroup “{input}” ({nf.NumberGroupSeparator}{nf.NumberDecimalSeparator}): “{got}”";
        }
        if (CalcNumbers.NeedsUngrouping(en) || !CalcNumbers.NeedsUngrouping(de) || !CalcNumbers.NeedsUngrouping(india)) return "which regions need the shell";
        // Output: grouped by the region's sizes; anything not a plain number is left alone.
        foreach (var (nf, answer, want) in new[] { (de, "1234567,5", "1.234.567,5"), (de, "-1234", "-1.234"), (de, "999", "999"), (en, "1234567.125", "1,234,567.125"),
                                                    (india, "1234567.5", "12,34,567.5"), (fr, "10000", "10\u202F000"), (en, "0xff", "0xff"), (en, "3.107 mi", "3.107 mi") })
        {
            if (CalcNumbers.Group(answer, nf) != want) return $"group {answer}: {CalcNumbers.Group(answer, nf)}";
        }
        if (CalcNumbers.Unformatted("1.234.567,5", de) != "1234567,5" || CalcNumbers.Unformatted("10\u202F000", fr) != "10000" || CalcNumbers.Unformatted("1,234.5", en) != "1234.5") return "unformatted";
        if (CalcNumbers.Format != null) return "a test run must not use the PC's region unless asked";

        // In root search with de-CH (the root index keeps the test run's decimal point): "1’234.5 * 2000", which the core
        // alone doesn't read, is 2’469’000, with the unformatted copy; "2*(3+4)" keeps its three actions; grouping off
        // shows the core's answer.
        var before = Settings.Data.Clone();
        try
        {
            CalcNumbers.TestFormat = ch;
            palette.TestEnter(Mode.Root, "1’234.5 * 2000");
            if (palette.TestHits.FirstOrDefault(h => h.Kind == Kind.Calc) is not { Title: "2’469’000", Action: "copy:2’469’000", Subtitle: "= 1’234.5 * 2000" }) return "root: " + string.Join(" | ", palette.TestHits.Take(3).Select(h => $"{h.Kind} {h.Title} {h.Subtitle}"));
            var actions = palette.TestActionsOn("copy:2’469’000");
            if (!actions.SequenceEqual(new[] { "Copy 2’469’000 [↵]", "Copy Unformatted Answer [Ctrl+Shift+↵]", "Paste 2’469’000 [Ctrl+↵]", "Copy Question and Answer [Ctrl+Shift+C]" })) return "actions: " + string.Join(", ", actions);
            palette.TestEnter(Mode.Root, "2*(3+4)");
            if (string.Join(", ", palette.TestActionsOn("copy:14")) != "Copy 14 [↵], Paste 14 [Ctrl+↵], Copy Question and Answer [Ctrl+Shift+C]") return "small answers: " + string.Join(", ", palette.TestActionsOn("copy:14"));
            if (Placeholders.Expand("{calculator \"1’000.5*2\"}", new Placeholders.Context()).Text is var expanded && expanded != "2001") return "{calculator} in de-CH: " + expanded;
            // The decimal comma's core with de-DE: "1.234 * 2" is 2468 there (the core alone reads 1.234 as a decimal).
            CoreIndex.TestDecimalComma = true;
            CalcNumbers.TestFormat = de;
            if (Calculator.Evaluate("1.234 * 2") is var dm && dm != "2468" || Calculator.Evaluate("1.234,5 * 2") != "2469" || Calculator.Evaluate("1.5 + 2") != "3,5") return "de-DE: " + Calculator.Evaluate("1.234 * 2");
            CoreIndex.TestDecimalComma = null;
            CalcNumbers.TestFormat = ch;
            var next = Settings.Data.Clone();
            next.CalculatorGrouping = false;
            Settings.Update(next);
            palette.TestEnter(Mode.Root, "1’234.5 * 2000");
            if (palette.TestHits.FirstOrDefault(h => h.Kind == Kind.Calc)?.Title != "2469000") return "grouping off: " + palette.TestHits.FirstOrDefault()?.Title;
            return null;
        }
        finally
        {
            CoreIndex.TestDecimalComma = null;
            CalcNumbers.TestFormat = null;
            Settings.Update(before);
            palette.TestEnter(Mode.Root, "");
        }
    }
}
