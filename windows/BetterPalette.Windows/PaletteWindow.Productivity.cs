// Root commands and keys of the productivity extras (2026-10-11): Create Script Command (ROADMAP 6.23,
// ScriptTemplate.cs); Search Quicklinks (its own mode), Open Manual (F1, Ctrl+Shift+/) and Remove Alias / Remove Hotkey
// (ROADMAP 6.24).

using BetterPalette.Core;

namespace BetterPalette;

/// <summary>The root commands these files add (Providers.Commands' hook).</summary>
internal static class ProductivityCommands
{
    public static void Add(CoreIndex index)
    {
        index.Add(Kind.Command, "Create Script Command", "BetterPalette · Script", "cmd:script-create", "new script command template raycast");
        index.Add(Kind.Command, "Search Quicklinks", "BetterPalette", "cmd:quicklinks", "quicklinks links bookmarks");
        index.Add(Kind.Command, "Open Manual", "BetterPalette · F1", "cmd:manual", "help documentation docs guide");
    }
}

public partial class PaletteWindow
{
    /// <summary>Open()'s hook for ProductivityCommands. True when handled.</summary>
    private bool OpenProductivity(Hit hit)
    {
        switch (hit.Action)
        {
            case "cmd:script-create":
                RecordChoice(hit.Action);
                CreateScriptCommand();
                return true;
            case "cmd:manual":
                RecordChoice(hit.Action);
                OpenManual();
                return true;
            default:
                return false;
        }
    }

    // ---- Search Quicklinks (ROADMAP 6.24) ---------------------------------------------------------------------

    /// <summary>Every quicklink by name, filtered by name, keyword, link or #tag; ↵ opens one (asking its arguments).</summary>
    private void RefreshQuicklinks()
    {
        const StringComparison ci = StringComparison.CurrentCultureIgnoreCase;
        var q = Query.Trim();
        var tag = q.TrimStart('#');
        var links = Settings.Data.Quicklinks.Where(l => !string.IsNullOrWhiteSpace(l.Name) && !string.IsNullOrWhiteSpace(l.Url))
            .Where(l => q.Length == 0 || l.Name.Contains(q, ci) || l.Keyword.Contains(q, ci) || l.Url.Contains(q, ci) || l.Tags.Any(t => t.Contains(tag, ci)))
            .OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        hits = links.Select(l => new Hit(Kind.Quicklink, l.Name, l.Keyword.Length > 0 ? $"{l.Place} · {l.Keyword}" : l.Place, l.Action)).ToList();
        rows = hits.Select(h => RowFor(h, null)).ToList();
        if (rows.Count == 0)
            rows.Add(new Row { Title = Settings.Data.Quicklinks.Count == 0 ? "No quicklinks yet: Create Quicklink, or Ctrl+S on a link" : $"No quicklinks match “{q}”", Glyph = GlyphCommand });
    }

    // ---- The manual (ROADMAP 6.24): F1, Ctrl+Shift+/ (the Mac's ⇧⌘/), or Open Manual ------------------------------

    /// <summary>The manual build.ps1 puts next to the exe (docs/manual through scripts/build-docs.sh), opened from disk.</summary>
    internal static string ManualIndex => Path.Combine(AppContext.BaseDirectory, "manual", "index.html");

    /// <summary>For the self-test: what would be opened, instead of the browser.</summary>
    internal Action<string>? TestManualOpener { get; set; }

    private void OpenManual()
    {
        var index = ManualIndex;
        if (!File.Exists(index)) { Hud.Show("This build has no manual: windows\\build.ps1 adds it when Git Bash and Python are installed"); return; }
        HidePalette();
        if (TestManualOpener is { } test) { test(index); return; }
        ShellOpen(index);
    }

    /// <summary>HandleKey's hook: F1 and Ctrl+Shift+/ open the manual, in any mode.</summary>
    private bool HandleProductivityKey(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys mods)
    {
        if (key == System.Windows.Input.Key.F1 && mods == System.Windows.Input.ModifierKeys.None
            || key == System.Windows.Input.Key.OemQuestion && mods == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift))
        {
            OpenManual();
            return true;
        }
        return false;
    }

    /// <summary>For the self-test: removes an alias or a hotkey as Ctrl+K's Remove Alias / Remove Hotkey do.</summary>
    internal void TestRemoveAliasOrHotkey(Hit hit, bool alias) => RemoveAliasOrHotkey(hit, alias);

    /// <summary>Remove Alias / Remove Hotkey (Ctrl+K on a command that has one).</summary>
    private void RemoveAliasOrHotkey(Hit hit, bool alias)
    {
        var next = Settings.Data.Clone();
        if (alias) next.Aliases.Remove(hit.Action); else next.CommandHotkeys.Remove(hit.Action);
        Settings.Update(next);
        if (alias) ApplyAliases();
        Hud.Show(alias ? $"Alias removed from {hit.Title}" : $"Hotkey removed from {hit.Title}");
    }

    /// <summary>For the self-test: a script hit's row ("Title [Subtitle] Accessory") and its Ctrl+K titles.</summary>
    internal (string Row, List<string> Actions) TestScriptRow(Hit hit)
    {
        var row = RowFor(hit, null);
        return ($"{row.Title} [{row.Subtitle}] {row.Accessory}", ScriptActions(hit).Select(a => a.Title).ToList());
    }

    internal void TestCreateScriptCommand() => CreateScriptCommand();

    /// <summary>For the self-test: what Create Script Command opens, instead of an editor.</summary>
    internal Action<string>? TestScriptEditor { get; set; }

    /// <summary>A title, then a language, then the file is written to the main scripts folder and opened to edit.</summary>
    private void CreateScriptCommand()
    {
        if (!shown && TestScriptEditor == null) ShowPalette(Mode.Root);
        Ask("Script command title", "", null, title =>
        {
            if (title.Trim().Length == 0) { Hud.Show("A script command needs a title"); return; }
            var labels = ScriptTemplate.Languages.Select(l => l.Label).ToList();
            Ask("Language", labels[0], labels, language =>
            {
                var ext = ScriptTemplate.Languages.FirstOrDefault(l => l.Label == language).Extension ?? ".ps1";
                var (path, problem) = ScriptTemplate.Create(ScriptCommands.Directory, title, ext);
                if (path == null) { Hud.Show(problem ?? "Couldn't write the script"); return; }
                HidePalette();
                if (TestScriptEditor is { } test) { test(path); return; }
                EditScript(path);
                Hud.Show($"Created {Path.GetFileName(path)}: it's in root search as “{title.Trim()}”");
            });
        });
    }
}
