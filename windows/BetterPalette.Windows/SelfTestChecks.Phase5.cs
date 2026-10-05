// Checks for the ROADMAP Phase 5 items on Windows: files in root search (5.5), fallback commands (5.17), hotkey
// clashes (5.10), root ergonomics (5.22), emoji extras (5.19) and screenshots (5.24). Root file rows are fed from a
// fixed list (Windows Search isn't asked), nothing is pasted, no key is sent. One real thing: a throwaway hotkey
// (Ctrl+Alt+Shift+F23) is registered twice on a hidden window for a moment, to see Windows refuse the second.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void Phase5Checks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        void Set(Action<SettingsData> edit)
        {
            var next = Settings.Data.Clone();
            edit(next);
            Settings.Update(next);
        }

        // ---- 5.5 Files in root search ---------------------------------------------------------------
        Check("root files: section, narrowing, switches", () =>
        {
            var docs = @"C:\Users\me\Documents\";
            var paths = new List<string>
            {
                docs + "Zzreport Q1.docx", docs + "Zzreport Q2.docx", docs + "zzreport-notes.txt", docs + "Old zzreport.pdf",
                docs + "zzreport final.xlsx", docs + "zzreport draft.md", docs + "zzreport 7.txt",
            };
            try
            {
                palette.UseRootFilesForTest("zzreport", paths, new() { docs + "Recent One.txt", docs + "Recent Two.txt" });
                var rows = palette.TestRootRows("zzreport");
                int files = rows.IndexOf("§Files"), fallback = rows.FindIndex(r => r.StartsWith("§Use “zzreport”", StringComparison.Ordinal));
                if (files < 0 || fallback < files) return "no Files section before the fallbacks: " + string.Join(" / ", rows);
                var listed = rows.Skip(files + 1).Take(fallback - files - 1).ToList();
                if (listed.Count != 5 || listed.Any(r => !r.EndsWith("[File]", StringComparison.Ordinal))) return "file rows: " + string.Join(" / ", listed);
                if (listed[0] != "Zzreport Q1.docx [File]") return "first file row: " + listed[0];
                // Typing on: the rows we have stay only while their names still match; nothing is searched here.
                var narrowed = palette.TestRootRows("zzreport q").Where(r => r.EndsWith("[File]", StringComparison.Ordinal)).ToList();
                if (string.Join(",", narrowed) != "Zzreport Q1.docx [File],Zzreport Q2.docx [File]") return "narrowed: " + string.Join(",", narrowed);
                if (palette.TestRootRows("zzrepoxx").Contains("§Files")) return "rows that no longer match were kept";
                if (palette.TestRootRows("zz").Contains("§Files")) return "file rows for a two-letter search";
                if (palette.TestRootRows("2*(3+4)").Contains("§Files")) return "file rows under a calculation";
                // The actions are the Files mode's.
                palette.TestRootRows("zzreport");
                var actions = palette.TestActionsOn(paths[0]);
                if (!actions.Contains("Open [↵]") || !actions.Contains("Show in Explorer [Ctrl+↵]")) return "file actions: " + string.Join(", ", actions);
                Set(s => s.RootFileSearch = false);
                if (palette.TestRootRows("zzreport").Contains("§Files")) return "file rows with windowsRootFileSearch off";
                Set(s => s.RootFileSearch = true);
                // The empty search.
                var empty = palette.TestRootRows("");
                int recent = empty.IndexOf("§Recent Files");
                if (recent < 0 || empty.ElementAtOrDefault(recent + 1) != "Recent One.txt [File]") return "empty search: " + string.Join(" / ", empty);
                Set(s => s.RecentFiles = false);
                if (palette.TestRootRows("").Contains("§Recent Files")) return "recent files with windowsRecentFiles off";
                return null;
            }
            finally
            {
                Set(s => { s.RootFileSearch = true; s.RecentFiles = true; });
                palette.UseRootFilesForTest("", new(), null);
            }
        });

        Check("root files: a keystroke's share stays under 1 ms", () =>
        {
            palette.TimeRootFiles(50); // warm (JIT)
            var (median, p95, max) = palette.TimeRootFiles(400);
            Notes["rootFilesKeystrokeMs"] = $"median {median:0.000}, p95 {p95:0.000}, worst {max:0.000} (60 cached paths, filtered by the words typed)";
            return p95 < 1.0 ? null : $"p95 {p95:0.000} ms (median {median:0.000}, worst {max:0.000})";
        });

        Check("root files: scopes, hidden files, recent folder", () =>
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var words = FileSearch.Words("report");
            var dir = Path.Combine(Path.GetTempPath(), "bp-hidden-" + Guid.NewGuid().ToString("N"));
            try
            {
                var one = FileSearch.Sql(words, "name");
                if (!one.Contains($"WHERE SCOPE='file:{home.Replace('\\', '/')}' AND ", StringComparison.Ordinal)) return "default scope: " + one;
                Set(s => s.FileSearchScopes = new() { @"D:\Work", "~/Docs", @"d:\work", "not a path", @"C:\It's here" });
                var scopes = Settings.Data.FileScopes();
                if (string.Join("|", scopes) != $@"D:\Work|{home}\Docs|C:\It's here") return "scopes: " + string.Join("|", scopes);
                var many = FileSearch.Sql(words, "name");
                if (!many.Contains($"WHERE (SCOPE='file:D:/Work' OR SCOPE='file:{home.Replace('\\', '/')}/Docs' OR SCOPE='file:C:/It''s here') AND ", StringComparison.Ordinal)) return "scopes in SQL: " + many;
                Set(s => s.FileSearchScopes = new());

                if (FileSearch.Useful(@"C:\Users\me\.config\a.txt", hidden: false) || !FileSearch.Useful(@"C:\Users\me\.config\a.txt", hidden: true)) return "dot folders";
                if (!FileSearch.Useful(@"C:\Users\me\AppData\Roaming\a.txt", hidden: true)) return "AppData with hidden on";
                if (FileSearch.Useful(@"C:\p\node_modules\a.js", hidden: true) || FileSearch.Useful(@"C:\p\.git\config", hidden: true)) return "noise with hidden on";
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "seen.txt"), "");
                File.WriteAllText(Path.Combine(dir, ".dot.txt"), "");
                File.WriteAllText(Path.Combine(dir, "secret.txt"), "");
                File.SetAttributes(Path.Combine(dir, "secret.txt"), FileAttributes.Hidden);
                var plain = string.Join(",", FileSearch.Browse(dir + @"\").Select(Path.GetFileName));
                Set(s => s.FileSearchHidden = true);
                var all = string.Join(",", FileSearch.Browse(dir + @"\").Select(Path.GetFileName));
                if (plain != "seen.txt" || all != ".dot.txt,secret.txt,seen.txt") return $"browse: {plain} | {all}";

                // The Recent folder: an empty one gives nothing; the real one is only counted (read-only).
                if (RecentFiles.Read(dir, 5, hidden: false).Count != 0) return "recent files from a folder without shortcuts";
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var real = RecentFiles.Read(Environment.GetFolderPath(Environment.SpecialFolder.Recent), 5, hidden: false);
                Notes["recentFiles"] = $"{real.Count} read in {sw.ElapsedMilliseconds} ms (on a background thread in the app)";
                var keys = JsonSerializer.SerializeToNode(Settings.Data, Settings.Json)!.AsObject();
                foreach (var k in new[] { "windowsRootFileSearch", "windowsRecentFiles", "windowsFileSearchScopes", "windowsFileSearchHidden" }) if (!keys.ContainsKey(k)) return "no key " + k;
                return null;
            }
            finally
            {
                Set(s => { s.FileSearchScopes = new(); s.FileSearchHidden = false; });
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        });

        // ---- 5.17 Fallback commands -----------------------------------------------------------------
        Check("fallbacks: which and in what order", () =>
        {
            const string q = "zzqq words";
            string Tail()
            {
                palette.TestQuery(q);
                return string.Join(",", palette.TestHits.Where(h => h.Kind == Kind.Web || h.Kind == Kind.Quicklink || h.Action.StartsWith("cmd:files:", StringComparison.Ordinal) || h.Action.StartsWith("cmd:ai:", StringComparison.Ordinal))
                    .Select(h => h.Kind == Kind.Web ? "web" : h.Kind == Kind.Quicklink ? "link" : h.Action.StartsWith("cmd:ai:", StringComparison.Ordinal) ? "ai" : "files"));
            }
            try
            {
                Set(s => { s.FallbackCommands = null; s.AiProvider = "none"; });
                if (Tail() != "files,web") return "default: " + Tail();
                Set(s => s.AiProvider = "ollama");
                if (Tail() != "files,ai,web") return "default with AI: " + Tail();
                var link = Settings.Data.Quicklinks.First(l => l.TakesArgument);
                Set(s => s.FallbackCommands = new() { "web", link.Action, "ai", "files", "quicklink:00000000-0000-0000-0000-000000000000" });
                if (Tail() != "web,link,ai,files") return "custom order: " + Tail();
                var hit = palette.TestHits.First(h => h.Kind == Kind.Quicklink);
                if (hit.Action != link.Action + "\u001f" + q || hit.Title != $"{link.Name}: {q}") return $"quicklink fallback: {hit.Title} {hit.Action}";
                var rows = palette.TestRootRows(q);
                int header = rows.IndexOf($"§Use “{q}” with…");
                if (header < 0 || rows.Count - header != 5 || rows.Skip(header + 1).Any(r => r.StartsWith('§'))) return "one header over the four: " + string.Join(" / ", rows);
                // "keyword text" for that link: its own row is first, and it isn't offered twice.
                palette.TestQuery($"{link.Keyword} cats");
                if (link.Keyword.Length > 0 && palette.TestHits.Count(h => h.Kind == Kind.Quicklink && h.Action.StartsWith(link.Action + "\u001f", StringComparison.Ordinal)) != 1) return "the typed quicklink is listed twice";
                Set(s => s.FallbackCommands = new() { "files" });
                if (Tail() != "files") return "files only: " + Tail();
                Set(s => s.FallbackCommands = new());
                if (Tail() != "") return "none: " + Tail();
                // Settings' list: the chosen ones first, in order; the default is written as "unset".
                Set(s => s.FallbackCommands = new() { "web", "files" });
                var items = FallbackCatalog.Items(Settings.Data);
                if (string.Join(",", items.Take(3).Select(i => i.Id + (i.On ? "+" : "-"))) != "web+,files+,ai-") return "catalog: " + string.Join(",", items.Select(i => i.Id + (i.On ? "+" : "-")));
                if (!items.Any(i => i.Id == link.Action && !i.On)) return "quicklinks with an argument aren't offered";
                if (string.Join(",", FallbackCatalog.ToSetting(items) ?? new()) != "web,files") return "to setting";
                if (FallbackCatalog.ToSetting(FallbackCatalog.Items(new SettingsData())) != null) return "the default isn't written as unset";
                var back = JsonSerializer.SerializeToNode(Settings.Data, Settings.Json)!.AsObject();
                return back["windowsFallbackCommands"] is JsonArray { Count: 2 } ? null : "windowsFallbackCommands not written";
            }
            finally { Set(s => { s.FallbackCommands = null; s.AiProvider = "none"; }); }
        });

        // ---- 5.10 Hotkey clashes --------------------------------------------------------------------
        Check("hotkeys: clashes between our own", () =>
        {
            string? Title(string action) => palette.CommandCatalog.FirstOrDefault(h => h.Action == action)?.Title;
            var s = new SettingsData { Hotkey = "Ctrl+Space", ClipboardHotkey = "Ctrl+Alt+V", CommandHotkeys = new() { ["cmd:emoji"] = "Ctrl+Alt+E", ["sys:lock"] = "ctrl+alt+e" } };
            if (HotkeyClashes.Owner(s, "ctrl+space", HotkeyClashes.ClipboardId, Title) != "Open BetterPalette") return "main not found as owner";
            if (HotkeyClashes.Owner(s, "Ctrl+Space", HotkeyClashes.MainId, Title) != null) return "a hotkey clashes with itself";
            if (HotkeyClashes.Owner(s, "Alt+Ctrl+V", "cmd:fonts", Title) != "Clipboard History") return "clipboard not found as owner";
            if (HotkeyClashes.Owner(s, "Ctrl+Alt+E", HotkeyClashes.MainId, Title) != "Search Emoji") return "command owner: " + HotkeyClashes.Owner(s, "Ctrl+Alt+E", HotkeyClashes.MainId, Title);
            if (HotkeyClashes.Owner(s, "Ctrl+Alt+F9", null, Title) != null) return "free keys have an owner";
            var problems = HotkeyClashes.Problems(s, Title);
            if (problems.Count != 1 || !problems[0].Message.Contains("Search Emoji and Lock", StringComparison.Ordinal)) return "duplicates: " + string.Join(" / ", problems.Select(p => p.Message));
            s.ClipboardHistory = false; // its hotkey isn't registered then
            if (HotkeyClashes.Owner(s, "Ctrl+Alt+V", null, Title) != null) return "clipboard hotkey counted while clipboard history is off";
            s.CommandHotkeys.Remove("sys:lock");
            if (HotkeyClashes.Problems(s, Title).Count != 0) return "problems without any";
            return null;
        });

        Check("hotkeys: refused by Windows is reported", () =>
        {
            HotkeyClashes.ForgetRefused();
            var keys = Hotkey.Parse("Ctrl+Alt+Shift+F23")!.Value;
            var s = new SettingsData { Hotkey = "Ctrl+Alt+Shift+F23", ClipboardHotkey = null };
            int events = 0;
            Action count = () => events++;
            HotkeyClashes.Changed += count;
            var window = new MessageWindow();
            try
            {
                if (!window.RegisterHotkey(9001, keys, () => { })) { Notes["hotkeyProbe"] = "Ctrl+Alt+Shift+F23 is taken on this PC: the refusal was seen at the first try"; }
                else if (window.RegisterHotkey(9002, keys, () => { })) return "Windows registered the same hotkey twice";
                if (!HotkeyClashes.IsRefused(keys) || events == 0) return "the refusal wasn't recorded";
                var problems = HotkeyClashes.Problems(s);
                if (problems.Count != 1 || !problems[0].Message.Contains("in use by another app", StringComparison.Ordinal) || !problems[0].Message.Contains("Open BetterPalette", StringComparison.Ordinal)) return "message: " + string.Join(" / ", problems.Select(p => p.Message));
                HotkeyClashes.Report(keys, ok: true);
                return HotkeyClashes.Problems(s).Count == 0 ? null : "still reported after it registered";
            }
            finally
            {
                window.Dispose();
                HotkeyClashes.Changed -= count;
                HotkeyClashes.ForgetRefused();
            }
        });

        // ---- 5.22 Root ergonomics -------------------------------------------------------------------
        Check("ergonomics: disable a command, copy deeplink", () =>
        {
            try
            {
                palette.TestQuery("calculator history");
                var actions = palette.TestActionsOn("cmd:calc-history");
                if (!actions.Contains("Disable Command [Ctrl+Shift+D]") || !actions.Contains("Copy Deeplink")) return "actions: " + string.Join(", ", actions);
                if (!palette.TestKeyOn("cmd:calc-history", Key.D, ModifierKeys.Control | ModifierKeys.Shift)) return "Ctrl+Shift+D wasn't handled";
                if (!Settings.Data.DisabledCommands.Contains("cmd:calc-history")) return "not in disabledCommands";
                palette.TestQuery("calculator history");
                if (palette.TestHits.Any(h => h.Action == "cmd:calc-history")) return "a disabled command is still found";
                Set(s => s.DisabledCommands.Add("cmd:emoji"));
                palette.TestQuery("");
                if (palette.TestHits.Any(h => h.Action == "cmd:emoji")) return "a disabled command is on the empty search";
                Set(s => s.DisabledCommands.Clear());
                palette.TestQuery("calculator history");
                if (!palette.TestHits.Any(h => h.Action == "cmd:calc-history")) return "not back after enabling";
                palette.TestQuery("betterpalette settings");
                if (palette.TestActionsOn("cmd:settings").Any(a => a.StartsWith("Disable", StringComparison.Ordinal))) return "Settings can be disabled";
                palette.TestQuery("notepad");
                var app = palette.TestHits.FirstOrDefault(h => h.Kind == Kind.App);
                if (app != null && palette.TestActionsOn(app.Action).Any(a => a.StartsWith("Disable", StringComparison.Ordinal))) return "apps get Disable (they have Hide from Search)";
                // Deeplinks run through DeepLinks.Parse.
                foreach (var action in new[] { "sys:lock", "cmd:clipboard", @"C:\Program Files\A & B\app 1.lnk", "quicklink:0F8FAD5B-D9CB-469F-A165-70867728950E" })
                {
                    var link = PaletteWindow.DeepLinkFor(action);
                    if (DeepLinks.Parse(link) is not ("run", var parsed) || parsed != action) return $"deeplink {link}";
                }
                return PaletteWindow.DeepLinkFor("sys:lock") == "betterpalette://run?action=sys%3Alock" ? null : PaletteWindow.DeepLinkFor("sys:lock");
            }
            finally { Set(s => s.DisabledCommands.Clear()); }
        });

        Check("ergonomics: favourites order, Shift+Esc, Alt+J/K, reset history", () =>
        {
            try
            {
                Set(s => s.Favorites = new()
                {
                    new RecentItem((int)Kind.Command, "Search Emoji", "", "cmd:emoji"), new RecentItem((int)Kind.Command, "Search Fonts", "", "cmd:fonts"),
                    new RecentItem((int)Kind.Command, "Search Files", "", "cmd:files"),
                });
                string Order() => string.Join(",", Settings.Data.Favorites.Select(f => f.Action[4..]));
                palette.TestQuery("");
                var first = palette.TestActionsOn("cmd:emoji");
                if (first.Contains("Move Up in Favorites [Ctrl+Alt+↑]") || !first.Contains("Move Down in Favorites [Ctrl+Alt+↓]")) return "first favourite's actions: " + string.Join(", ", first);
                if (!palette.TestKeyOn("cmd:emoji", Key.Down, ModifierKeys.Control | ModifierKeys.Alt) || Order() != "fonts,emoji,files") return "Ctrl+Alt+↓: " + Order();
                if (palette.TestHits.ElementAtOrDefault(int.Parse(palette.TestState.Split('|')[2], CultureInfo.InvariantCulture))?.Action != "cmd:emoji") return "the moved favourite isn't selected";
                if (!palette.TestRunAction("cmd:files", "Move Up in Favorites") || Order() != "fonts,files,emoji") return "Move Up: " + Order();
                palette.TestKeyOn("cmd:fonts", Key.Up, ModifierKeys.Control | ModifierKeys.Alt); // already first
                if (Order() != "fonts,files,emoji") return "moved past the top: " + Order();

                // Alt+J / Alt+K move the selection; Shift+Esc goes back to root from a mode, with the search cleared.
                palette.TestQuery("");
                var top = palette.TestHits[0].Action;
                if (!palette.TestKeyOn(top, Key.J, ModifierKeys.Alt) || !palette.TestState.EndsWith("|1", StringComparison.Ordinal)) return "Alt+J: " + palette.TestState;
                if (!palette.TestKeyOn(null, Key.K, ModifierKeys.Alt) || !palette.TestState.EndsWith("|0", StringComparison.Ordinal)) return "Alt+K: " + palette.TestState;
                palette.TestEnter(Mode.Emoji, "heart");
                if (!palette.TestKeyOn(null, Key.Escape, ModifierKeys.Shift) || !palette.TestState.StartsWith("root||", StringComparison.Ordinal)) return "Shift+Esc from Emoji: " + palette.TestState;
                Set(s => s.EscapeCloses = true);
                palette.TestEnter(Mode.Fonts, "ar");
                palette.TestKeyOn(null, Key.Escape, ModifierKeys.Shift);
                Set(s => s.EscapeCloses = false);
                if (!palette.TestState.StartsWith("root||", StringComparison.Ordinal)) return "Shift+Esc with escapeCloses: " + palette.TestState;

                // Reset Search History: a root command; ↑ has nothing to recall afterwards.
                History.RememberQuery("zz one");
                History.RememberQuery("zz two");
                if (palette.CommandCatalog.All(h => h.Action != "cmd:reset-history")) return "no Reset Search History command";
                palette.Run("cmd:reset-history");
                if (History.Queries.Count != 0) return $"{History.Queries.Count} searches left";
                var sheet = string.Join("|", PaletteWindow.ShortcutSheet.Select(x => x.Keys));
                return sheet.Contains("Shift+Esc", StringComparison.Ordinal) && sheet.Contains("Alt+J Alt+K", StringComparison.Ordinal) ? null : "the shortcut sheet doesn't list them";
            }
            finally { Set(s => { s.Favorites = new(); s.EscapeCloses = false; }); palette.TestEnter(Mode.Root, ""); }
        });

        // ---- 5.19 Emoji extras ----------------------------------------------------------------------
        Check("emoji: skin tones and code points", () =>
        {
            static string U(string e) => EmojiTones.CodePoints(e);
            foreach (var (emoji, tone, want) in new[]
            {
                ("\U0001F44B", "medium", "U+1F44B U+1F3FD"),                                   // waving hand
                ("\u261D\uFE0F", "dark", "U+261D U+1F3FF"),                                    // index pointing up: the modifier replaces VS16
                ("\U0001F3C3\u200D\u2640\uFE0F", "light", "U+1F3C3 U+1F3FB U+200D U+2640 U+FE0F"), // woman running
                ("\U0001F575\uFE0F\u200D\u2642\uFE0F", "medium-light", "U+1F575 U+1F3FC U+200D U+2642 U+FE0F"), // man detective
                ("\U0001F9D1\u200D\U0001F91D\u200D\U0001F9D1", "medium-dark", "U+1F9D1 U+1F3FE U+200D U+1F91D U+200D U+1F9D1 U+1F3FE"), // people holding hands
                ("\U0001F469\u200D\u2764\uFE0F\u200D\U0001F468", "medium", "U+1F469 U+1F3FD U+200D U+2764 U+FE0F U+200D U+1F468 U+1F3FD"), // couple with heart
                ("\U0001F468\u200D\U0001F469\u200D\U0001F467", "medium", "U+1F468 U+200D U+1F469 U+200D U+1F467"), // family: no toned form
                ("\U0001F91D", "medium", "U+1F91D U+1F3FD"),                                   // handshake on its own
                ("\U0001F680", "medium", "U+1F680"), ("\u2764\uFE0F", "dark", "U+2764 U+FE0F"), ("\U0001F46F", "dark", "U+1F46F"),
                ("\U0001F44B", "", "U+1F44B"), ("\U0001F44B", "none", "U+1F44B"), ("\U0001F44B", "purple", "U+1F44B"),
                ("\U0001F44B\U0001F3FB", "dark", "U+1F44B U+1F3FB"),                           // already toned
            })
            {
                if (U(EmojiTones.Apply(emoji, tone)) != want) return $"{U(emoji)} in {tone}: {U(EmojiTones.Apply(emoji, tone))}";
            }
            if (!EmojiTones.Takes("\U0001F44D") || EmojiTones.Takes("\U0001F680")) return "which emoji take a tone";
            var s = new SettingsData { EmojiSkinTone = "medium", EmojiSkinTones = new() { ["\U0001F44D"] = "none", ["\U0001F44B"] = "dark" } };
            if (U(EmojiTones.For(s, "\U0001F44F")) != "U+1F44F U+1F3FD" || U(EmojiTones.For(s, "\U0001F44D")) != "U+1F44D" || U(EmojiTones.For(s, "\U0001F44B")) != "U+1F44B U+1F3FF") return "default and per-emoji tones";
            var words = new Dictionary<string, string> { ["\U0001F680"] = "ship launch, deploy", ["\U0001F6A2"] = "ship" };
            if (string.Join("", EmojiTones.ByKeyword(words, "ship")) != "\U0001F680\U0001F6A2" || string.Join("", EmojiTones.ByKeyword(words, "dep sh")) != "\U0001F680" || EmojiTones.ByKeyword(words, "hip").Count != 0) return "keywords";
            var all = Providers.Emoji(new CoreIndex()).Select(h => h.Title).ToList();
            int variants = EmojiTones.WithVariants(all).Count() - all.Count;
            Notes["emojiToneVariants"] = $"{variants} toned forms of {variants / 5} emoji go into the pack";
            return variants is > 1000 and < 2500 && variants % 5 == 0 ? null : $"{variants} toned variants";
        });

        Check("emoji: pins, keywords, tone and actions in the grid", () =>
        {
            const string rocket = "\U0001F680", wave = "\U0001F44B";
            try
            {
                Set(s => { s.EmojiPins = new() { rocket }; s.EmojiKeywords = new() { [rocket] = "zzship launch" }; s.EmojiSkinTone = "medium"; s.EmojiSkinTones = new(); });
                palette.TestEnter(Mode.Emoji, "");
                var grid = palette.TestRowList(4);
                if (grid.Count < 3 || grid[0] != "§Pinned" || !grid[1].StartsWith(rocket, StringComparison.Ordinal) || !grid[2].StartsWith('§')) return "grid: " + string.Join(" / ", grid);
                palette.TestEnter(Mode.Emoji, "zzship");
                var found = palette.TestRowList(3);
                if (found.Count < 2 || found[0] != "§Results" || !found[1].StartsWith(rocket, StringComparison.Ordinal)) return "by keyword: " + string.Join(" / ", found);

                palette.TestEnter(Mode.Emoji, "waving hand");
                var actions = palette.TestActionsOn("emoji:" + wave);
                foreach (var want in new[] { $"Paste {wave}\U0001F3FD [↵]", $"Copy {wave}\U0001F3FD [Ctrl+↵]", "Paste and Keep Open [Shift+↵]", "Skin Tone… [Ctrl+T]", "Pin Emoji [Ctrl+Shift+P]", "Add Keywords…", "Copy Code Point [Ctrl+Shift+C]" })
                {
                    if (!actions.Contains(want)) return $"no “{want}” in " + string.Join(", ", actions);
                }
                // One emoji's own tone, asked in the field; afterwards the grid is back on the same search.
                if (!palette.TestRunAction("emoji:" + wave, "Skin Tone") || !palette.TestState.StartsWith("prompt|", StringComparison.Ordinal)) return "Skin Tone… didn't ask: " + palette.TestState;
                if (!palette.TestAnswerPrompt("Dark") || Settings.Data.EmojiSkinTones.GetValueOrDefault(wave) != "dark") return "tone not saved: " + JsonSerializer.Serialize(Settings.Data.EmojiSkinTones);
                if (!palette.TestState.StartsWith("emoji|waving hand|", StringComparison.Ordinal)) return "after the prompt: " + palette.TestState;
                if (!palette.TestActionsOn("emoji:" + wave).Contains($"Paste {wave}\U0001F3FF [↵]")) return "the emoji's own tone isn't used";
                palette.TestRunAction("emoji:" + wave, "Skin Tone");
                if (!palette.TestAnswerPrompt("Default") || Settings.Data.EmojiSkinTones.ContainsKey(wave)) return "Default didn't clear the emoji's tone";
                // Pin and keywords from Ctrl+K.
                if (!palette.TestRunAction("emoji:" + wave, "Pin Emoji") || string.Join("", Settings.Data.EmojiPins) != rocket + wave) return "pin: " + string.Join("", Settings.Data.EmojiPins);
                if (!palette.TestActionsOn("emoji:" + wave).Contains("Unpin Emoji [Ctrl+Shift+P]")) return "no Unpin on a pinned emoji";
                palette.TestRunAction("emoji:" + wave, "Add Keywords");
                if (!palette.TestAnswerPrompt("Hello, zzhi") || Settings.Data.EmojiKeywords.GetValueOrDefault(wave) != "hello zzhi") return "keywords: " + Settings.Data.EmojiKeywords.GetValueOrDefault(wave);
                palette.TestEnter(Mode.Emoji, "zzhi");
                if (palette.TestHits.FirstOrDefault()?.Action != "emoji:" + wave) return "the new keyword doesn't find it";
                // Root search shows it in its tone too (the Paste action).
                var keys = JsonSerializer.SerializeToNode(Settings.Data, Settings.Json)!.AsObject();
                foreach (var k in new[] { "windowsEmojiSkinTone", "windowsEmojiSkinTones", "windowsEmojiPins", "windowsEmojiKeywords" }) if (!keys.ContainsKey(k)) return "no key " + k;
                return null;
            }
            finally
            {
                Set(s => { s.EmojiPins = new(); s.EmojiKeywords = new(); s.EmojiSkinTone = ""; s.EmojiSkinTones = new(); });
                palette.TestEnter(Mode.Root, "");
            }
        });

        // ---- 5.24 Screenshots -----------------------------------------------------------------------
        Check("screenshots: name: text: date: filters", () =>
        {
            var en = CultureInfo.GetCultureInfo("en-US");
            var now = new DateTime(2026, 10, 5, 9, 0, 0, DateTimeKind.Local);
            var today = new Screenshot(@"C:\Shots\Screenshot 2026-10-05 081500.png", now.AddMinutes(-45).ToUniversalTime());
            var yesterday = new Screenshot(@"C:\Shots\invoice total.png", now.AddDays(-1).ToUniversalTime());
            var older = new Screenshot(@"C:\Shots\receipt.png", new DateTime(2026, 8, 20, 12, 0, 0, DateTimeKind.Local).ToUniversalTime());
            foreach (var (shot, text, query, want) in new (Screenshot, string, string, bool)[]
            {
                (yesterday, "Lunch menu", "name:invoice", true), (yesterday, "Lunch menu", "text:invoice", false), (yesterday, "Lunch menu", "invoice", true),
                (older, "Invoice 4711 Total due", "name:invoice", false), (older, "Invoice 4711 Total due", "text:invoice", true), (older, "Invoice 4711 Total due", "TEXT:\"total due\"", true),
                (older, "Invoice 4711 Total due", "text:\"due total\"", false), (older, "Invoice 4711 Total due", "text:invoice name:receipt", true), (older, "Invoice 4711 Total due", "text:invoice name:zzz", false),
                (today, "", "date:today", true), (yesterday, "", "date:today", false), (yesterday, "", "date:yesterday", true), (today, "", "date:yesterday", false),
                (today, "", "date:2026-10", true), (today, "", "date:2026-10-05", true), (today, "", "date:2026-10-04", false), (older, "", "date:2026", true), (older, "", "date:2026-10", false),
                (older, "", "date:august", true), (older, "", "date:thursday", true), (older, "", "date:\"august 20\"", true), (older, "", "date:october", false),
                (older, "", "name:", true), (older, "", "text: receipt", true), (today, "", "date:today screenshot", true), (today, "", "date:today receipt", false),
            })
            {
                if (Screenshots.Matches(shot, text, query, en, now) != want) return $"“{query}” on {shot.Name} [{text}] should be {want}";
            }
            var mode = palette.TestScreenshotMode(new() { today, yesterday, older }, new() { [older.Path] = "Invoice 4711" }, "text:invoice");
            return mode.StartsWith("receipt.png |", StringComparison.Ordinal) ? null : "in the palette: " + mode;
        });

        Check("screenshots: extra folders, the latest one", () =>
        {
            var a = Path.Combine(Path.GetTempPath(), "bp-shots-a-" + Guid.NewGuid().ToString("N"));
            var b = Path.Combine(Path.GetTempPath(), "bp-shots-b-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(a);
                Directory.CreateDirectory(b);
                void Picture(string path, BitmapEncoder encoder, DateTime written)
                {
                    encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(4, 4, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[64], 16)));
                    using (var f = File.Create(path)) encoder.Save(f);
                    File.SetLastWriteTimeUtc(path, written);
                }
                var t = DateTime.UtcNow;
                Picture(Path.Combine(a, "old.png"), new PngBitmapEncoder(), t.AddHours(-3));
                Picture(Path.Combine(a, "mid.png"), new PngBitmapEncoder(), t.AddHours(-2));
                File.WriteAllText(Path.Combine(a, "notes.txt"), "not a picture");
                var settings = new SettingsData { ScreenshotFolders = new() { b + @"\", "  ", b.ToUpperInvariant(), "relative" } };
                var folders = Screenshots.Folders(settings);
                if (folders.Count != 2 || folders[0] != Screenshots.Folder || !string.Equals(folders[1], b, StringComparison.OrdinalIgnoreCase)) return "folders: " + string.Join("|", folders);
                var two = new[] { a, b, Path.Combine(a, "missing") };
                if (LatestScreenshot.Read(new[] { b }) is not (null, null)) return "a latest screenshot in an empty folder";
                if (LatestScreenshot.Read(two).Name != "mid.png") return "latest: " + LatestScreenshot.Read(two).Name;
                Picture(Path.Combine(b, "new.jpg"), new JpegBitmapEncoder(), t.AddHours(-1));
                if (string.Join(",", Screenshots.ScanAll(two).Select(s => s.Name)) != "new.jpg,mid.png,old.png") return "merged: " + string.Join(",", Screenshots.ScanAll(two).Select(s => s.Name));
                var (name, png) = LatestScreenshot.Read(two);
                // On the clipboard it's a PNG whatever the file was.
                if (name != "new.jpg" || png == null || png.Length < 8 || png[0] != 0x89 || png[1] != (byte)'P' || png[2] != (byte)'N' || png[3] != (byte)'G') return $"latest as PNG: {name}, {png?.Length} bytes";
                if (palette.CommandCatalog.All(h => h.Action != "cmd:paste-screenshot")) return "no Paste Latest Screenshot command";
                return JsonSerializer.SerializeToNode(settings, Settings.Json)!.AsObject().ContainsKey("windowsScreenshotFolders") ? null : "no key windowsScreenshotFolders";
            }
            finally
            {
                foreach (var d in new[] { a, b }) { try { Directory.Delete(d, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
        });

        // ---- Settings ---------------------------------------------------------------------------------
        Check("settings window: phase 5 cards", () =>
        {
            SettingsWindow? w = null;
            try
            {
                Set(s =>
                {
                    s.ClipboardHotkey = s.Hotkey;
                    s.FallbackCommands = new() { "web", "files" };
                    s.EmojiPins = new() { "\U0001F680" };
                    s.DisabledCommands = new() { "cmd:fonts", "ext:someone/else" };
                });
                w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
                var headers = w.AllCards().Select(c => $"{c.Page.Id}/{c.Card.Header}").ToList();
                foreach (var want in new[] { "General/Shortcut conflicts", "General/Files in root search", "General/Recent files on the empty search", "General/Folders to search", "General/Hidden files",
                    "General/Fallback commands", "General/Default skin tone", "General/Your emoji", "General/More screenshot folders", "Keywords/Disabled commands" })
                {
                    if (!headers.Contains(want)) return $"no card {want}";
                }
                var summary = w.Phase5Summary();
                if (!summary.Contains("is set for Open BetterPalette and Clipboard History", StringComparison.Ordinal)) return "conflict not shown: " + summary;
                if (!summary.Contains("fallbacks Web search+,Search Files+,Ask AI-", StringComparison.Ordinal)) return "fallback rows: " + summary;
                if (!summary.Contains("emoji \U0001F680 |", StringComparison.Ordinal) || !summary.EndsWith("disabled Search Fonts", StringComparison.Ordinal)) return "lists: " + summary;
                // Recording a hotkey another command has is refused, by name.
                if (w.ClashOwner(Settings.Data.Hotkey, HotkeyClashes.ClipboardId) != "Open BetterPalette") return "the clipboard box would take the main hotkey";
                if (w.ClashOwner(Settings.Data.Hotkey, HotkeyClashes.MainId) != "Clipboard History") return "the main box would take the clipboard hotkey";
                if (w.ClashOwner("Ctrl+Alt+Shift+F22", HotkeyClashes.MainId) != null) return "free keys are refused";
                foreach (var (query, header) in new[] { ("fallback", "Fallback commands"), ("skin tone", "Default skin tone"), ("conflicts", "Shortcut conflicts"), ("disabled", "Disabled commands") })
                {
                    if (w.Search(query).FirstOrDefault()?.Header != header) return $"search \"{query}\" → {w.Search(query).FirstOrDefault()?.Header ?? "nothing"}";
                }
                Set(s => s.ClipboardHotkey = "Ctrl+Alt+V");
                return w.Phase5Summary().StartsWith("conflicts none", StringComparison.Ordinal) ? null : "the conflict stays after it's fixed";
            }
            finally
            {
                w?.Close();
                Set(s => { s.ClipboardHotkey = "Ctrl+Alt+V"; s.FallbackCommands = null; s.EmojiPins = new(); s.DisabledCommands = new(); });
            }
        });
    }
}
