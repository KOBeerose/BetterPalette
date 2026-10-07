// Checks for the root search options (RootSensitivity.cs, PaletteWindow.RootOptions.cs, AppFolders.cs,
// DestructiveActions.cs, SettingsWindow.RootOptions.cs). No window is minimized for real (a stand-in records it), no app
// is started, and the app folders are made up in the test run's temp folder.

using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void RootOptionChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("root options: search sensitivity (low, medium, high)", () =>
        {
            var L = RootSensitivity.Level.Low; var M = RootSensitivity.Level.Medium; var H = RootSensitivity.Level.High;
            var cases = new (string Query, string Text, RootSensitivity.Level Level, bool Want)[]
            {
                ("chrm", "Google Chrome", L, true), ("chrm", "Google Chrome", M, false), ("chrm", "Google Chrome", H, false),
                ("fari", "Safari", M, true), ("fari", "Safari", H, false),
                ("clhi", "Clipboard History", M, true), ("clhi", "Clipboard History", H, true),
                ("hist", "Clipboard History", H, true), ("clip hist", "Clipboard History", H, true), ("hist clip", "Clipboard History", H, true),
                ("vsc", "Visual Studio Code", H, true), ("vscode", "Visual Studio Code", H, true), ("vcode", "Visual Studio Code", H, false), ("vcode", "Visual Studio Code", M, true),
                ("wm", "Window Management", H, true), ("ntf", "Notification settings", M, false), ("notif", "Notification settings", H, true),
                ("ps", "PowerShell", H, true), ("pshell", "PowerShell", H, true), ("chrome", "Google Chrome", H, true), ("x", "Google Chrome", M, false),
                ("ty", "Settings › Typing", H, true), ("2", "Paint 2D", H, true), ("", "Anything", H, false),
            };
            foreach (var (q, text, level, want) in cases)
            {
                if (RootSensitivity.Passes(q, text, level) != want) return $"“{q}” in “{text}” at {level}: {!want}";
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) { RootSensitivity.Passes("clip hist", "Clipboard History", H); RootSensitivity.Passes("chrm", "Google Chrome", M); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated > 1024) return $"{allocated} bytes allocated by 2000 checks";
            // On the core's own answer: Medium drops Chrome for "chrm"; keywords count (an app found by its exe name);
            // an alias typed exactly always keeps its command; answers and the web row are never filtered.
            var index = new CoreIndex();
            index.Add(Kind.App, "Google Chrome", "", @"C:\chrome.lnk", "chrome");
            index.Add(Kind.App, "Character Map", "", @"C:\charmap.lnk", "charmap");
            index.Add(Kind.App, "Visual Studio Code", "", @"C:\code.lnk", "Code");
            index.Add(Kind.Command, "Clipboard History", "", "cmd:clipboard", "paste history copy");
            index.FinishLoading();
            var s = new SettingsData { SearchSensitivity = "medium" };
            string After(string q, SettingsData settings)
            {
                var found = index.Query(q);
                RootSensitivity.Apply(found, q, settings, index);
                return string.Join(",", found.Select(h => h.Kind == Kind.Web ? "web" : h.Title));
            }
            if (After("chrm", s) != "web") return "medium chrm → " + After("chrm", s);
            if (!After("chrm", new SettingsData()).Contains("Google Chrome", StringComparison.Ordinal)) return "low chrm → " + After("chrm", new SettingsData());
            if (!After("code", new SettingsData { SearchSensitivity = "high" }).Contains("Visual Studio Code", StringComparison.Ordinal)) return "high code";
            if (!After("paste", new SettingsData { SearchSensitivity = "high" }).Contains("Clipboard History", StringComparison.Ordinal)) return "keywords not looked at";
            var aliased = new SettingsData { SearchSensitivity = "high", Aliases = new() { [@"C:\chrome.lnk"] = "zz" } };
            index.SetAliases(aliased.Aliases);
            return After("zz", aliased).StartsWith("Google Chrome", StringComparison.Ordinal) ? null : "alias zz → " + After("zz", aliased);
        });

        Check("root options: compact mode (search bar only until you type)", () =>
        {
            var next = Settings.Data.Clone();
            next.CompactMode = true;
            Settings.Update(next);
            try
            {
                palette.TestEnter(Mode.Root, "");
                if (palette.TestCompact != "compact 66") return "empty: " + palette.TestCompact;
                palette.TestType("note");
                if (palette.TestCompact != "full 480") return "typing: " + palette.TestCompact;
                palette.TestType("");
                if (palette.TestCompact != "compact 66") return "cleared: " + palette.TestCompact;
                palette.TestKey(Key.Down);
                if (palette.TestCompact != "full 480" || palette.TestState != "root||0") return "↓: " + palette.TestCompact + " " + palette.TestState;
                palette.TestEnter(Mode.Clipboard, "");
                if (palette.TestCompact != "full 480") return "clipboard: " + palette.TestCompact;
                palette.TestEnter(Mode.Root, "");
                palette.TestKey(Key.K, ModifierKeys.Control);
                bool opened = palette.TestActionsOpen;
                palette.TestKey(Key.Escape);
                if (!opened || palette.TestCompact != "full 480") return "Ctrl+K: " + palette.TestCompact + (opened ? "" : $" (no panel; {palette.TestState}, {palette.TestHits.Count} hits: {string.Join(",", palette.TestHits.Take(3).Select(h => h.Action))})");
            }
            finally
            {
                next = Settings.Data.Clone();
                next.CompactMode = false;
                Settings.Update(next);
                palette.TestEnter(Mode.Root, "");
            }
            return palette.TestCompact == "full 480" ? null : "off: " + palette.TestCompact;
        });

        Check("root options: destructive actions drawn in red", () =>
        {
            foreach (var t in new[] { "Delete", "Delete All Unpinned", "Remove from History", "Remove from Recents", "Uninstall Notepad…", "Quit", "Force Quit", "Reset Ranking", "Clear History", "Move to Recycle Bin" })
                if (!DestructiveActions.Looks(t)) return t + " not destructive";
            foreach (var t in new[] { "Open", "Run", "Copy Command", "Removed Items", "Quitter", "Pin", "Run as Administrator", "Disable Command", "Paste" })
                if (DestructiveActions.Looks(t)) return t + " destructive";
            if (!new PaletteAction("Archive", "", () => { }) { Danger = true }.Destructive) return "Danger = true ignored";
            if (new PaletteAction("Delete", "", () => { }) { Danger = false }.Destructive) return "Danger = false ignored";
            return null;
        });

        Check("root options: more folders for apps", () =>
        {
            var root = Path.Combine(Settings.LocalDirectory, "app-folders");
            Directory.CreateDirectory(Path.Combine(root, "Tools", "Sub", "Deep", "Deeper"));
            foreach (var f in new[] { @"Tools\MyTool.exe", @"Tools\Sub\Other Tool.exe", @"Tools\Sub\Deep\Deep Tool.exe", @"Tools\Sub\Deep\Deeper\TooDeep.exe", @"Tools\setup.exe", @"Tools\unins000.exe", @"Tools\MyUpdater.exe", @"Tools\notes.txt", @"Tools\Hidden.exe" })
                File.WriteAllText(Path.Combine(root, f), "not a real program");
            File.WriteAllText(Path.Combine(root, "Tools", "Docs Site.url"), "[InternetShortcut]\nURL=https://example.com\n");
            var index = new CoreIndex();
            index.Add(Kind.App, "Other Tool", "Start Menu", @"C:\Other Tool.lnk");
            var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(root, @"Tools\Hidden.exe") };
            int n = AppFolders.Scan(index, new[] { Path.Combine(root, "Tools"), @"%NO_SUCH_VAR_BP%\x", "relative\\folder" }, hidden);
            index.FinishLoading();
            var titles = string.Join(",", index.Catalog.Where(h => h.Kind == Kind.App).Select(h => h.Title).OrderBy(t => t, StringComparer.Ordinal));
            if (n != 3 || titles != "Deep Tool,Docs Site,MyTool,Other Tool") return $"{n}: {titles}";
            if (index.Query("mytool").FirstOrDefault()?.Action != Path.Combine(root, @"Tools\MyTool.exe")) return "MyTool not searchable";
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var expanded = AppFolders.Expanded(new[] { "~", "%USERPROFILE%", "  \"" + root + "\"  " });
            return expanded.SequenceEqual(new[] { home, root }, StringComparer.OrdinalIgnoreCase) ? null : "expanded " + string.Join(";", expanded);
        });

        Check("root options: an app's hotkey hides it when it's in front", () =>
        {
            var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [@"C:\Start\Notepad++.lnk"] = @"C:\Apps\notepad++.exe" };
            var cases = new (string Action, string? Exe, string? Aumid, bool Want)[]
            {
                (@"C:\Start\Notepad++.lnk", @"c:\apps\NOTEPAD++.exe", null, true), (@"C:\Start\Notepad++.lnk", @"C:\Apps\other.exe", null, false),
                (@"C:\Start\Unknown.lnk", @"C:\Apps\notepad++.exe", null, false), (@"C:\Apps\tool.exe", @"C:\Apps\tool.exe", null, true),
                (Providers.AppsFolderPrefix + "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", @"C:\Program Files\WindowsApps\x\CalculatorApp.exe", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", true),
                (Providers.AppsFolderPrefix + "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", @"C:\x.exe", "Microsoft.Paint_8wekyb3d8bbwe!App", false),
                (@"C:\Apps\tool.exe", null, null, false),
            };
            foreach (var (action, exe, aumid, want) in cases)
                if (AppToggle.Matches(action, exe, aumid, targets) != want) return $"{action} vs {exe ?? aumid}: {!want}";
            // Through the palette, with stand-ins for the window in front and for minimizing (nothing is started: the
            // hook is called directly, not RunCommand).
            var app = new Hit(Kind.App, "Tool", "", @"C:\Apps\tool.exe");
            var minimized = new List<IntPtr>();
            palette.TestForegroundWindow = new IntPtr(0x5A5A0);
            palette.TestMinimize = minimized.Add;
            try
            {
                palette.TestForegroundApp = _ => (@"C:\Apps\tool.exe", null);
                if (!palette.TestHideAppIfFront(app) || minimized.Count != 1 || minimized[0] != new IntPtr(0x5A5A0)) return "in front: not hidden";
                palette.TestForegroundApp = _ => (@"C:\Apps\other.exe", null);
                if (palette.TestHideAppIfFront(app) || minimized.Count != 1) return "another app in front was hidden";
                palette.TestForegroundApp = _ => (@"C:\Apps\tool.exe", null);
                var next = Settings.Data.Clone();
                next.AppHotkeyToggles = false;
                Settings.Update(next);
                bool hiddenWhileOff = palette.TestHideAppIfFront(app);
                next = Settings.Data.Clone();
                next.AppHotkeyToggles = true;
                Settings.Update(next);
                if (hiddenWhileOff || minimized.Count != 1) return "hidden with the setting off";
                if (palette.TestHideAppIfFront(app with { Kind = Kind.Command })) return "a command was treated as an app";
            }
            finally
            {
                palette.TestForegroundWindow = null;
                palette.TestForegroundApp = null;
                palette.TestMinimize = null;
            }
            return null;
        });

        Check("root options: settings cards", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var cards = w.AllCards().ToList();
                foreach (var (page, header) in new[] { ("General", "Search sensitivity"), ("General", "More folders for apps"), ("General", "An app's shortcut hides it when it's in front"), ("Palette", "Compact mode") })
                    if (!cards.Any(c => c.Page.Id == page && c.Card.Header as string == header)) return $"no “{header}” on {page}";
                var next = Settings.Data.Clone();
                next.SearchSensitivity = "high";
                next.AppFolders = new() { @"D:\Apps" };
                Settings.Update(next);
                var summary = w.RootOptionsSummary();
                next = Settings.Data.Clone();
                next.SearchSensitivity = "low";
                next.AppFolders = new();
                Settings.Update(next);
                return summary == @"high | compact off | toggles on | D:\Apps" ? null : summary;
            }
            finally { w.Close(); }
        });
    }
}
