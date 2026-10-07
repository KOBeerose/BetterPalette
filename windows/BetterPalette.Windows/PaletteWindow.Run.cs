// Run in the palette (Raycast's Windows "Run" page; RunTargets.cs has the rules and the launcher):
//   - root search: a "Run" row for what reads as a command ("services.msc", "%temp%", "shell:startup", "ping 1.1.1.1"
//     first; a bare program on PATH, "regedit", after the results); Files' path browsing: one for \\server\share and
//     C:\…\app.exe [arguments];
//   - the Run mode (the "Run" command, the "run" keyword, or ">" typed first in root search): Win+R in the palette, the
//     typed line first, then your run history, Win+R's (read only) and your custom run commands;
//   - custom run commands (Settings → General → Run) are root entries with an alias and a hotkey like any command.
// Keys on a Run row: ↵ run, Ctrl+↵ copy the command, Shift+↵ run in a console that stays open (cmd /k),
// Ctrl+Shift+↵ run as administrator (Windows' UAC prompt), Ctrl+D remove from history (red: destructive); Tab in the
// Run mode puts the selected line in the field.

using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const string RunPrefix = "run:", RunCustomPrefix = "run:custom:";
    /// <summary>Hit.Detail of a Run row (the typed line), and of history rows from BetterPalette and from Win+R.</summary>
    private const string RunDetail = "run", RunHistoryDetail = "run-history", RunMruDetail = "run-mru";

    private List<string>? runMru;
    private DateTime runMruRead;

    private static bool IsRunAction(string action) => action.StartsWith(RunPrefix, StringComparison.Ordinal);

    private RunCommand? RunCommandFor(string action) =>
        action.StartsWith(RunCustomPrefix, StringComparison.Ordinal) && Guid.TryParse(action.AsSpan(RunCustomPrefix.Length), out var id)
            ? Settings.Data.RunCommands.FirstOrDefault(c => c.Id == id) : null;

    // ---- Root search -----------------------------------------------------------------------------------------

    /// <summary>RefreshRoot's hook (before files and fallbacks): the Run row, first when it's clearly a command, else
    /// after the results. The PATH list is read in the background the first time; until then only the obvious forms.</summary>
    private void AddRunRow(List<Hit> found, string trimmed)
    {
        var path = PathCommands.Get(Dispatcher, () => { if (shown && Mode == Mode.Root && Query.Trim().Length > 0) Refresh(keepSelection: true); });
        var strength = RunTargets.Classify(trimmed, path);
        if (strength == RunStrength.None) return;
        var hit = RunHit(trimmed, path);
        if (strength == RunStrength.Strong) found.Insert(0, hit); else found.Add(hit);
    }

    /// <summary>A Run row for a typed line: its expansion or the program's path underneath.</summary>
    private static Hit RunHit(string line, PathCommands? path)
    {
        var subtitle = "Run command";
        if (line.Contains('%') || line.StartsWith('~'))
        {
            var expanded = RunTargets.Expand(line);
            if (expanded != line) subtitle = FileSearch.Tilde(expanded);
        }
        else if (path != null)
        {
            int space = line.IndexOf(' ');
            if (path.PathOf(line.AsSpan(0, space < 0 ? line.Length : space)) is { } exe) subtitle = FileSearch.Tilde(exe);
        }
        return new Hit(Kind.Command, line, subtitle, RunPrefix + line) { Detail = RunDetail };
    }

    /// <summary>After RefreshRoot's rows: Run rows get their look ("Run" accessory, the program's icon) and section.</summary>
    private void LabelRunRows()
    {
        for (int i = 0; i < hits.Count && i < rows.Count; i++)
        {
            if (hits[i].Detail != RunDetail) continue;
            rows[i] = RunRow(hits[i], "Run");
            if (i + 1 < rows.Count && rows[i + 1].Section == null && !IsFallback(hits[i + 1]) && hits[i + 1].Kind != Kind.File) rows[i + 1].Section = "Results";
        }
    }

    private Row RunRow(Hit hit, string? section)
    {
        // The program's own icon when it's a file we know (from the subtitle: a path, never a network share).
        var place = hit.Subtitle.StartsWith('~') ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + hit.Subtitle[1..] : hit.Subtitle;
        bool local = place.Length > 3 && place[1] == ':' && place[2] == '\\';
        return new Row
        {
            Title = hit.Title,
            Subtitle = hit.Subtitle,
            Accessory = hit.Detail switch { RunHistoryDetail => "History", RunMruDetail => "Win+R", _ => "Run" },
            Glyph = GlyphCommand,
            Section = section,
            LazyIcon = local ? r => icons?.Request(place, r) : null,
        };
    }

    /// <summary>RefreshFiles' hook while browsing a path: a Run row for \\server\share or C:\…\app.exe [arguments].</summary>
    private void AddPathRunRow(string text)
    {
        if (!RunTargets.ClassifyPath(text)) return;
        var line = text.Trim();
        var hit = new Hit(Kind.Command, line, line.StartsWith(@"\\", StringComparison.Ordinal) ? "Open on the network" : "Run command", RunPrefix + line) { Detail = RunDetail };
        hits.Insert(0, hit);
        rows.Insert(0, RunRow(hit, null));
    }

    /// <summary>OnTextChanged's hook: ">" typed first in root search opens the Run mode with the rest.</summary>
    private bool RunJump(string text)
    {
        if (Mode != Mode.Root || text.Length == 0 || text[0] != '>') return false;
        var rest = text[1..].TrimStart();
        Enter(Mode.Run);
        SetQuery(rest);
        Refresh();
        return true;
    }

    // ---- The Run mode ----------------------------------------------------------------------------------------

    private void RefreshRun()
    {
        var q = Query.Trim();
        if (runMru == null || DateTime.UtcNow - runMruRead > TimeSpan.FromSeconds(30))
        {
            runMru = Settings.Data.RunReadMru ? RunMru.Read() : new(); // a registry read, when the mode opens (not per keystroke)
            runMruRead = DateTime.UtcNow;
        }
        hits = new();
        rows = new();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (q.Length > 0)
        {
            var hit = RunHit(q, PathCommands.Get(Dispatcher, () => { if (shown && Mode == Mode.Run) Refresh(keepSelection: true); }));
            hits.Add(hit);
            rows.Add(RunRow(hit, null));
            seen.Add(q);
        }
        void Section(IEnumerable<string> lines, string detail, string subtitle, string header)
        {
            bool first = true;
            foreach (var line in Ranked(lines, q))
            {
                if (!seen.Add(line)) continue;
                var hit = new Hit(Kind.Command, line, subtitle, RunPrefix + line) { Detail = detail };
                hits.Add(hit);
                rows.Add(RunRow(hit, first ? header : null));
                first = false;
                if (hits.Count >= 40) return;
            }
        }
        Section(RunHistory.Items, RunHistoryDetail, "Run history", "History");
        Section(runMru, RunMruDetail, "Win+R history", "Win+R");
        bool firstCustom = true;
        foreach (var c in Settings.Data.RunCommands)
        {
            if (string.IsNullOrWhiteSpace(c.Name) || q.Length > 0 && !c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && !c.Command.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            var hit = new Hit(Kind.Command, c.Name, RunTargets.Subtitle(c), c.Action);
            hits.Add(hit);
            rows.Add(new Row { Title = c.Name, Subtitle = hit.Subtitle, Accessory = "Run Command", Glyph = GlyphCommand, Section = firstCustom ? "Run Commands" : null });
            firstCustom = false;
        }
        if (rows.Count == 0) rows.Add(new Row { Title = "Type a program, folder, document or command line", Subtitle = "   regedit · services.msc · %temp% · shell:startup · ping 1.1.1.1", Glyph = GlyphCommand });
    }

    /// <summary>Lines containing the text, those starting with it first; all of them, newest first, when it's empty.</summary>
    private static IEnumerable<string> Ranked(IEnumerable<string> lines, string q) =>
        q.Length == 0 ? lines : lines.Where(l => l.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            .Concat(lines.Where(l => !l.StartsWith(q, StringComparison.OrdinalIgnoreCase) && l.Contains(q, StringComparison.OrdinalIgnoreCase)));

    private string RunFooter() => Query.Trim().Length == 0 ? "Ctrl+Shift+↵ runs as administrator" : "Shift+↵ keeps the console open";

    /// <summary>HandleKey's hook in the Run mode: Tab puts the selected history line in the field.</summary>
    private bool HandleRunKey(Key key, ModifierKeys mods)
    {
        if (Mode != Mode.Run || key != Key.Tab || mods != ModifierKeys.None) return false;
        if (SelectedHit is { } hit && IsRunAction(hit.Action) && RunCommandFor(hit.Action) == null)
        {
            SetQuery(hit.Action[RunPrefix.Length..]);
            Refresh();
        }
        return true;
    }

    // ---- Actions and running ---------------------------------------------------------------------------------

    /// <summary>BaseActions' hook: the actions of a Run row or a custom run command; null for anything else.</summary>
    private List<PaletteAction>? RunActionsFor(Hit? hit)
    {
        if (hit == null || !IsRunAction(hit.Action)) return null;
        if (RunCommandFor(hit.Action) is { } custom)
        {
            return new()
            {
                new("Run", "↵", () => Open(hit)),
                new("Copy Command", "Ctrl+↵", () => Copy(custom.Command)),
                new("Run and Keep Window Open", "Shift+↵", () => { RememberRun(hit); RunCustom(custom, admin: false, keepOpen: true); }),
                new("Run as Administrator", "Ctrl+Shift+↵", () => { RememberRun(hit); RunCustom(custom, admin: true, keepOpen: false); }),
            };
        }
        var line = hit.Action[RunPrefix.Length..];
        var list = new List<PaletteAction>
        {
            new("Run", "↵", () => Open(hit)),
            new("Copy Command", "Ctrl+↵", () => Copy(line)),
            new("Run in Terminal", "Shift+↵", () => { Remember(hit); RunLine(line, RunTargets.Wrap(line, "cmd", keepOpen: true, admin: false, RunTargets.Exists)); }),
            new("Run as Administrator", "Ctrl+Shift+↵", () => { Remember(hit); RunLine(line, RunTargets.Plan(line, admin: true, RunTargets.Exists)); }),
        };
        if (hit.Detail == RunHistoryDetail)
        {
            list.Add(new("Remove from History", "Ctrl+D", () => { RunHistory.Remove(line); Refresh(keepSelection: true); }));
        }
        return list;
    }

    /// <summary>Open's hook: ↵ on a Run row or a custom run command.</summary>
    private bool OpenRun(Hit hit, bool admin)
    {
        if (!IsRunAction(hit.Action)) return false;
        RememberRun(hit);
        if (RunCommandFor(hit.Action) is { } custom) { RunCustom(custom, admin, keepOpen: false); return true; }
        if (hit.Action.StartsWith(RunCustomPrefix, StringComparison.Ordinal)) { Hud.Show("That run command isn't there any more"); return true; }
        var line = hit.Action[RunPrefix.Length..];
        RunLine(line, RunTargets.Plan(line, admin, RunTargets.Exists));
        return true;
    }

    /// <summary>Recents for both; the ranking learns custom commands (indexed ones) only.</summary>
    private void RememberRun(Hit hit)
    {
        Remember(hit);
        if (RunCommandFor(hit.Action) != null) RecordChoice(hit.Action);
    }

    private void RunLine(string line, RunPlan plan)
    {
        HidePalette();
        if (RunLauncher.Start(plan) is { } problem) { Hud.Show(problem); return; }
        RunHistory.Add(line); // BetterPalette's own history; Win+R's RunMRU is never written
    }

    private void RunCustom(RunCommand c, bool admin, bool keepOpen)
    {
        HidePalette();
        if (RunLauncher.Start(RunTargets.PlanCustom(c, admin, keepOpen, RunTargets.Exists)) is { } problem) Hud.Show(problem);
    }

    // ---- Self-test -------------------------------------------------------------------------------------------

    /// <summary>The rows as "Section> Title | Subtitle | Accessory" (the self-test).</summary>
    internal List<string> TestRunRows() => rows.Select(r => $"{(r.Section == null ? "" : r.Section + "> ")}{r.Title} | {r.Subtitle} | {r.Accessory}").ToList();

    internal void TestForgetRunMru() => runMru = null;
}
