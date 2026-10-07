// Checks for Run (RunTargets.cs, PaletteWindow.Run.cs, SettingsWindow.Run.cs): what reads as a run target, how a command
// line is split and wrapped, the Run rows in root search and Files, the Run mode with BetterPalette's history and a
// made-up Win+R history, custom run commands, and the Settings rows. Nothing is ever started: a test run's RunLauncher
// only records (the checks read RunLauncher.Recorded), PATH is a made-up list, and RunMRU is never read (RunMru.Fake).

using System.Text;
using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    internal static PathCommands FakePath() => new(new[]
    {
        ("cmd.exe", @"C:\Windows\System32\cmd.exe"), ("regedit.exe", @"C:\Windows\regedit.exe"), ("notepad.exe", @"C:\Windows\System32\notepad.exe"),
        ("control.exe", @"C:\Windows\System32\control.exe"), ("ping.exe", @"C:\Windows\System32\PING.EXE"), ("calc.exe", @"C:\Windows\System32\calc.exe"),
        ("tree.com", @"C:\Windows\System32\tree.com"), ("services.msc", @"C:\Windows\System32\services.msc"), ("code.cmd", @"C:\Tools\VS Code\bin\code.cmd"),
    });

    private static void RunChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("run: what reads as a run target", () =>
        {
            var path = FakePath();
            var cases = new (string Text, RunStrength Want)[]
            {
                ("services.msc", RunStrength.Strong), ("ncpa.cpl", RunStrength.Strong), ("regedit.exe", RunStrength.Strong), ("build.ps1", RunStrength.Strong),
                ("deploy.cmd --prod", RunStrength.Strong), ("%temp%", RunStrength.Strong), (@"%APPDATA%\Microsoft", RunStrength.Strong),
                ("shell:startup", RunStrength.Strong), ("Shell:AppsFolder", RunStrength.Strong), ("ping 1.1.1.1", RunStrength.Strong), ("cmd /k dir", RunStrength.Strong),
                (@"notepad C:\x.txt", RunStrength.Strong), ("code .", RunStrength.Strong), ("tree.com", RunStrength.Strong), ("\"C:\\x y\\a.exe\" -v", RunStrength.Strong),
                ("cmd", RunStrength.Weak), ("regedit", RunStrength.Weak), ("Notepad", RunStrength.Weak), ("control", RunStrength.Weak),
                ("control panel", RunStrength.Weak), ("calc history", RunStrength.Weak),
                ("google.com", RunStrength.None), ("notes", RunStrength.None), ("5 km to mi", RunStrength.None), ("3pm paris in tokyo", RunStrength.None),
                ("%", RunStrength.None), ("50% off", RunStrength.None), ("%%", RunStrength.None), ("https://x.com/a.exe", RunStrength.None), ("a", RunStrength.None),
                ("shell:", RunStrength.None), (@"C:\x.exe", RunStrength.None), (@"\\server\share", RunStrength.None), ("> cmd", RunStrength.None), ("!yt cats", RunStrength.None),
            };
            foreach (var (text, want) in cases)
            {
                var got = RunTargets.Classify(text, path);
                if (got != want) return $"“{text}” → {got}, want {want}";
            }
            // Before PATH has been read, only the obvious forms.
            if (RunTargets.Classify("regedit", null) != RunStrength.None || RunTargets.Classify("services.msc", null) != RunStrength.Strong) return "without the PATH list";
            foreach (var (text, want) in new[] { (@"\\server", true), (@"\\server\share", true), (@"C:\Tools\x.exe --help", true), (@"~\bin\a.cmd", true), (@"C:\a.exe.txt", false), (@"C:\Users\", false), (@"\\?\C:\x", false), (@"\\", false), ("notes", false) })
            {
                if (RunTargets.ClassifyPath(text) != want) return $"path “{text}” → {!want}";
            }
            // Per keystroke: no allocation once the list is built.
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) { RunTargets.Classify("regedit", path); RunTargets.Classify("ping 1.1.1.1", path); RunTargets.Classify("visual studio code", path); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            return allocated > 1024 ? $"{allocated} bytes allocated by 3000 classifications" : null;
        });

        Check("run: command lines as Win+R reads them", () =>
        {
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Program Files\App\app.exe", @"C:\x y\a.exe" };
            bool Exists(string p) => files.Contains(p);
            string Show(RunPlan p) => $"{p.File}|{p.Arguments}|{p.Verb}";
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var ps = RunTargets.WindowsPowerShell;
            var cases = new (string Line, bool Admin, string Want)[]
            {
                (@"C:\Program Files\App\app.exe --flag x", false, @"C:\Program Files\App\app.exe|--flag x|"),
                ("\"C:\\x y\\a.exe\" -v", false, @"C:\x y\a.exe|-v|"),
                ("ping 1.1.1.1", false, "ping|1.1.1.1|"),
                ("regedit", true, "regedit||runas"),
                ("shell:startup", false, "shell:startup||"),
                (@"%USERPROFILE%\Downloads", false, home + @"\Downloads||"),
                (@"~\tools\x.cmd a b", false, home + @"\tools\x.cmd|a b|"),
                ("> cmd /k dir", false, "cmd|/k dir|"),
                (@"build.ps1 -Fast", false, $"{ps}|-NoLogo -NoExit -File build.ps1 -Fast|"),
            };
            foreach (var (line, admin, want) in cases)
            {
                var got = Show(RunTargets.Plan(line, admin, Exists));
                if (got != want) return $"“{line}” → {got}, want {want}";
            }
            if (RunTargets.Plan("> cmd", false, Exists).Display != "cmd") return "display keeps the >";
            var cmd = RunTargets.Wrap("ping 1.1.1.1 && pause", "cmd", keepOpen: true, admin: true, Exists);
            if (Show(cmd) != $"{RunTargets.CmdExe}|/s /k \"ping 1.1.1.1 && pause\"|runas") return Show(cmd);
            if (RunTargets.Wrap("dir", "cmd", keepOpen: false, admin: false, Exists).Arguments != "/s /c \"dir\"") return "cmd /c";
            var pwsh = RunTargets.Wrap("Get-Date; 'a \"b\"'", "pwsh", keepOpen: true, admin: false, Exists);
            var encoded = pwsh.Arguments.Split(' ').Last();
            if (pwsh.File != "pwsh.exe" || !pwsh.Arguments.StartsWith("-NoLogo -NoExit -EncodedCommand ", StringComparison.Ordinal)
                || Encoding.Unicode.GetString(Convert.FromBase64String(encoded)) != "Get-Date; 'a \"b\"'") return Show(pwsh);
            var powershell = RunTargets.Wrap("Get-Date", "powershell", keepOpen: false, admin: false, Exists);
            if (powershell.File != ps || powershell.Arguments.Contains("-NoExit", StringComparison.Ordinal)) return Show(powershell);
            var custom = new RunCommand { Name = "Flush DNS", Command = "ipconfig /flushdns", Shell = "cmd", KeepOpen = true };
            if (RunTargets.PlanCustom(custom, false, false, Exists).Arguments != "/s /k \"ipconfig /flushdns\"") return "custom keep open";
            var straight = new RunCommand { Name = "Startup", Command = "shell:startup" };
            if (Show(RunTargets.PlanCustom(straight, true, false, Exists)) != "shell:startup||runas") return "custom straight";
            if (RunTargets.PlanCustom(straight, false, true, Exists).File != RunTargets.CmdExe) return "custom kept open goes through cmd";
            // RunMRU: MRUList order, the "\1" ending dropped, duplicates once.
            var values = new Dictionary<string, string> { ["a"] = @"cmd\1", ["b"] = @"regedit\1", ["c"] = @"CMD\1", ["d"] = "services.msc" };
            var mru = RunMru.Parse("bdac", n => values.GetValueOrDefault(n));
            return string.Join(",", mru) == "regedit,services.msc,cmd" ? null : string.Join(",", mru);
        });

        Check("run: root search rows, keys and launches (recorded, never run)", () =>
        {
            PathCommands.UseForTest(FakePath());
            RunHistory.Clear();
            lock (RunLauncher.Recorded) RunLauncher.Recorded.Clear();
            var first = palette.TestQuery("services.msc").FirstOrDefault();
            if (first?.Action != "run:services.msc") return "services.msc → " + first?.Action;
            var sections = palette.TestSections("services.msc");
            if (sections.FirstOrDefault() != "Run") return "sections " + string.Join(",", sections);
            var regedit = palette.TestQuery("regedit");
            var all = palette.TestHits.ToList();
            int at = all.FindIndex(h => h.Action == "run:regedit");
            if (at < 0) return "no Run row for regedit";
            if (at == 0 && all.Count > 2) return "a bare program's Run row went first";
            if (all.Skip(at + 1).Any(h => h.Kind is Kind.App or Kind.Setting)) return "results after the bare Run row";
            if (palette.TestQuery("google.com").Any(h => h.Action.StartsWith("run:", StringComparison.Ordinal))) return "google.com got a Run row";
            palette.TestQuery("services.msc");
            var actions = palette.TestActionsOn("run:services.msc");
            var want = new[] { "Run [↵]", "Copy Command [Ctrl+↵]", "Run in Terminal [Shift+↵]", "Run as Administrator [Ctrl+Shift+↵]" };
            if (!want.All(actions.Contains)) return string.Join(", ", actions);
            if (actions.Any(a => a.StartsWith("Remove from History", StringComparison.Ordinal))) return "Remove from History on a typed line";
            palette.TestKeyOn("run:services.msc", Key.Enter, ModifierKeys.None);
            palette.TestQuery("ping 1.1.1.1");
            palette.TestKeyOn("run:ping 1.1.1.1", Key.Enter, ModifierKeys.Control | ModifierKeys.Shift);
            palette.TestQuery("ping 1.1.1.1");
            palette.TestKeyOn("run:ping 1.1.1.1", Key.Enter, ModifierKeys.Shift);
            palette.TestQuery("%temp%");
            palette.TestKeyOn("run:%temp%", Key.Enter, ModifierKeys.None);
            List<RunPlan> runs;
            lock (RunLauncher.Recorded) runs = RunLauncher.Recorded.ToList();
            var got = string.Join(" ; ", runs.Select(p => $"{p.File}|{p.Arguments}|{p.Verb}"));
            var temp = Environment.ExpandEnvironmentVariables("%temp%");
            var expect = $"services.msc|| ; ping|1.1.1.1|runas ; {RunTargets.CmdExe}|/s /k \"ping 1.1.1.1\"| ; {temp}||";
            if (got != expect) return got;
            if (string.Join(",", RunHistory.Items) != "%temp%,ping 1.1.1.1,services.msc") return "history " + string.Join(",", RunHistory.Items);
            // Files' path browsing: a UNC name and an exe with arguments.
            palette.TestEnter(Mode.Files, @"\\fileserver\share");
            if (palette.TestHits.FirstOrDefault()?.Action != @"run:\\fileserver\share") return "UNC in Files: " + palette.TestHits.FirstOrDefault()?.Action;
            palette.TestEnter(Mode.Files, @"C:\Tools\x.exe --help");
            return palette.TestHits.FirstOrDefault()?.Action == @"run:C:\Tools\x.exe --help" ? null : "exe in Files: " + palette.TestHits.FirstOrDefault()?.Action;
        });

        Check("run: the Run mode, history, Win+R's (read only), > and \"run\"", () =>
        {
            RunMru.Fake = new() { "regedit", "cmd", "services.msc" };
            palette.TestForgetRunMru();
            palette.TestEnter(Mode.Run, "");
            var rows = palette.TestRunRows();
            var want = "History> %temp% | Run history | History;ping 1.1.1.1 | Run history | History;services.msc | Run history | History;Win+R> regedit | Win+R history | Win+R;cmd | Win+R history | Win+R";
            if (string.Join(";", rows) != want) return string.Join(";", rows);
            palette.TestEnter(Mode.Run, "reg");
            rows = palette.TestRunRows();
            if (rows.Count != 2 || !rows[0].StartsWith("reg | ", StringComparison.Ordinal) || !rows[1].StartsWith("Win+R> regedit", StringComparison.Ordinal)) return string.Join(";", rows);
            // Tab puts the selected line in the field; Ctrl+D removes a history line; Win+R's have no Remove.
            palette.TestKeyOn("run:regedit", Key.Tab, ModifierKeys.None);
            if (palette.TestState != "run|regedit|0") return "Tab: " + palette.TestState;
            if (palette.TestActionsOn("run:regedit").Any(a => a.StartsWith("Remove", StringComparison.Ordinal))) return "Remove on a Win+R line";
            palette.TestEnter(Mode.Run, "ping");
            if (!palette.TestActionsOn("run:ping 1.1.1.1").Contains("Remove from History [Ctrl+D]")) return "no Remove from History";
            palette.TestKeyOn("run:ping 1.1.1.1", Key.D, ModifierKeys.Control);
            if (RunHistory.Items.Contains("ping 1.1.1.1")) return "Ctrl+D didn't remove it";
            if (RunMru.Fake.Count != 3) return "Win+R's list changed";
            // The history file is read back as written.
            RunHistory.Reload();
            if (string.Join(",", RunHistory.Items) != "%temp%,services.msc") return "reloaded " + string.Join(",", RunHistory.Items);
            // ">" typed first, and the "run" keyword.
            palette.TestEnter(Mode.Root, "");
            palette.TestType(">ping 8.8.8.8");
            if (palette.TestState != "run|ping 8.8.8.8|0") return "> jump: " + palette.TestState;
            palette.TestEnter(Mode.Root, "");
            palette.TestType("run notepad");
            if (palette.TestState != "run|notepad|0") return "keyword: " + palette.TestState;
            if (!palette.TestQuery("run").Any(h => h.Action == "cmd:run")) return "no Run command";
            // Off: Win+R's history isn't offered.
            var next = Settings.Data.Clone();
            next.RunReadMru = false;
            Settings.Update(next);
            palette.TestForgetRunMru();
            palette.TestEnter(Mode.Run, "");
            bool mruShown = palette.TestRunRows().Any(r => r.Contains("Win+R", StringComparison.Ordinal));
            next = Settings.Data.Clone();
            next.RunReadMru = true;
            Settings.Update(next);
            palette.TestEnter(Mode.Root, "");
            return mruShown ? "Win+R's history shown while off" : null;
        });

        Check("run: custom run commands (root entries, alias, shells, settings rows)", () =>
        {
            var flush = new RunCommand { Name = "Flush DNS", Command = "ipconfig /flushdns", Shell = "cmd", KeepOpen = true };
            var startup = new RunCommand { Name = "Startup Folder", Command = "shell:startup" };
            var next = Settings.Data.Clone();
            next.RunCommands = new() { flush, startup };
            next.Aliases[flush.Action] = "dns";
            Settings.Update(next);
            var index = new CoreIndex();
            RunTargets.Index(index, Settings.Data);
            index.FinishLoading();
            index.SetAliases(Settings.Data.Aliases);
            if (index.Query("flush").FirstOrDefault()?.Action != flush.Action) return "flush → " + index.Query("flush").FirstOrDefault()?.Action;
            if (index.Query("dns").FirstOrDefault()?.Action != flush.Action) return "alias dns";
            if (index.Find(flush.Action)?.Subtitle != "Run · cmd · ipconfig /flushdns") return index.Find(flush.Action)?.Subtitle;
            lock (RunLauncher.Recorded) RunLauncher.Recorded.Clear();
            palette.TestEnter(Mode.Run, "flush");
            var rows = palette.TestRunRows();
            if (!rows.Any(r => r.StartsWith("Run Commands> Flush DNS", StringComparison.Ordinal))) return string.Join(";", rows);
            var actions = palette.TestActionsOn(flush.Action);
            if (!actions.Contains("Run and Keep Window Open [Shift+↵]") || !actions.Contains("Run as Administrator [Ctrl+Shift+↵]")) return string.Join(", ", actions);
            palette.TestKeyOn(flush.Action, Key.Enter, ModifierKeys.None);
            palette.TestEnter(Mode.Run, "startup");
            palette.TestKeyOn(startup.Action, Key.Enter, ModifierKeys.Control | ModifierKeys.Shift);
            List<RunPlan> runs;
            lock (RunLauncher.Recorded) runs = RunLauncher.Recorded.ToList();
            var got = string.Join(" ; ", runs.Select(p => $"{p.File}|{p.Arguments}|{p.Verb}"));
            if (got != $"{RunTargets.CmdExe}|/s /k \"ipconfig /flushdns\"| ; shell:startup||runas") return got;
            if (RunHistory.Items.Contains("ipconfig /flushdns")) return "a custom command went into the typed-line history";
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var listed = string.Join(";", w.RunRows());
                if (listed != "Flush DNS | dns  ·  cmd · ipconfig /flushdns  ·  stays open;Startup Folder | shell:startup") return listed;
                if (!w.AllCards().Any(c => c.Page.Id == "General" && c.Card.Header == "Run commands")) return "no Run commands card on General";
                if (!w.AllCards().Any(c => c.Card.Header == "Run")) return "no Run keyword card";
            }
            finally { w.Close(); }
            next = Settings.Data.Clone();
            next.RunCommands = new();
            next.Aliases.Remove(flush.Action);
            Settings.Update(next);
            PathCommands.UseForTest(null);
            palette.TestEnter(Mode.Root, "");
            return null;
        });
    }
}
