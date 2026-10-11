// "Create Script Command" (ROADMAP 6.23, Raycast's command of that name): a new script in the main scripts folder from a
// template with every @raycast header filled in or shown commented, in the language you pick, then opened to edit.
// The folder watcher (ScriptWatcher.cs) adds it to root search as soon as it's written.

using System.Text;

namespace BetterPalette;

internal static class ScriptTemplate
{
    public static readonly (string Label, string Extension)[] Languages =
    {
        ("PowerShell", ".ps1"), ("Python", ".py"), ("Batch (cmd)", ".cmd"), ("Node.js", ".js"), ("Bash (Git for Windows)", ".sh"),
    };

    /// <summary>The script's text for a title and an extension (".ps1", ".py", ".cmd", ".js", ".sh").</summary>
    public static string For(string title, string extension, string author)
    {
        string c = extension switch { ".cmd" or ".bat" => ":: ", ".js" => "// ", _ => "# " };
        var head = new StringBuilder();
        if (extension == ".sh") head.Append("#!/bin/bash\n\n");
        if (extension is ".cmd" or ".bat") head.Append("@echo off\n");
        foreach (var line in new[]
        {
            "Required parameters:",
            "@raycast.schemaVersion 1",
            $"@raycast.title {title}",
            "@raycast.mode compact",
            "",
            "Optional parameters:",
            "@raycast.icon 🤖",
            "@raycast.packageName Custom",
            "@raycast.argument1 { \"type\": \"text\", \"placeholder\": \"text\", \"optional\": true }",
            "",
            "Documentation:",
            "@raycast.description What it does",
            $"@raycast.author {author}",
            "Modes: silent (a HUD), compact (the last line in a HUD), fullOutput (all of it in the palette), inline (in the row,",
            "refreshed with @raycast.refreshTime 5m). Arguments come as $1… / argv, and as BP_ARGUMENT1…3.",
        })
        {
            head.Append(line.Length == 0 ? "\n" : c + line + "\n");
        }
        head.Append('\n');
        head.Append(extension switch
        {
            ".ps1" => "param([string]$Text = \"\")\n\"Hello $Text\"\n",
            ".py" => "import sys\n\ntext = sys.argv[1] if len(sys.argv) > 1 else \"\"\nprint(f\"Hello {text}\")\n",
            ".cmd" or ".bat" => "echo Hello %~1\n",
            ".js" => "const text = process.argv[2] ?? \"\";\nconsole.log(`Hello ${text}`);\n",
            _ => "echo \"Hello $1\"\n",
        });
        // Windows' own consoles want CRLF in batch files; the rest keep LF (bash needs it).
        return extension is ".cmd" or ".bat" or ".ps1" ? head.ToString().Replace("\n", "\r\n", StringComparison.Ordinal) : head.ToString();
    }

    /// <summary>A file name for a title ("Deploy Staging" → deploy-staging.ps1), not taken yet in `folder`.</summary>
    public static string PathFor(string folder, string title, string extension)
    {
        var slug = new StringBuilder();
        foreach (var ch in title.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) slug.Append(ch);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        }
        var name = slug.ToString().Trim('-');
        if (name.Length == 0) name = "script";
        if (name.Length > 60) name = name[..60].Trim('-');
        var path = Path.Combine(folder, name + extension);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name}-{i}{extension}");
        return path;
    }

    /// <summary>Writes the script (UTF-8; with a BOM for .ps1, which Windows PowerShell needs; without for the rest,
    /// which bash and cmd would choke on). The path written, or null with the reason.</summary>
    public static (string? Path, string? Problem) Create(string folder, string title, string extension)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = PathFor(folder, title, extension);
            File.WriteAllText(path, For(title.Trim(), extension, Environment.UserName), new UTF8Encoding(encoderShouldEmitUTF8Identifier: extension == ".ps1"));
            return (path, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return (null, "Couldn't write the script: " + e.Message); }
    }
}
