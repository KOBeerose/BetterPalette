// Root commands of the productivity extras (2026-10-11): Create Script Command (ROADMAP 6.23, ScriptTemplate.cs).

using BetterPalette.Core;

namespace BetterPalette;

/// <summary>The root commands these files add (Providers.Commands' hook).</summary>
internal static class ProductivityCommands
{
    public static void Add(CoreIndex index)
    {
        index.Add(Kind.Command, "Create Script Command", "BetterPalette · Script", "cmd:script-create", "new script command template raycast");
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
            default:
                return false;
        }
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
