// Script Commands in Raycast's format (port of macos/Sources/ScriptCommands.swift): any script in the scripts folder
// (default %APPDATA%\BetterPalette\scripts, or Settings → Keywords & Aliases → Script commands; more folders can be added
// there, and all of them are watched for changes: ScriptWatcher.cs) with `@raycast.*`
// header comments becomes a command:
//   # @raycast.schemaVersion 1
//   # @raycast.title Deploy Staging
//   # @raycast.mode silent | compact | fullOutput | inline
//   # @raycast.packageName Dev            (optional)
//   # @raycast.icon 🚀                    (optional: an emoji, an image file next to the script, or an https image:
//                                          ScriptIcons.cs; @raycast.iconDark wins, the palette being dark)
//   # @raycast.description …  @raycast.author …  @raycast.authorURL https://…   (optional)
//   # @raycast.argument1 { "type": "text", "placeholder": "branch", "optional": true }
//   # @raycast.needsConfirmation true     (optional)
//   # @raycast.refreshTime 5m             (inline only)
// Windows has no executable bit, so the extension picks the interpreter: .ps1 (Windows PowerShell, or pwsh when the
// script names it), .py (the py launcher, else python), .cmd/.bat (cmd), .js (node), .sh (Git for Windows' bash; never
// WSL's bash.exe). They're your own scripts, so they run as you, unsandboxed, as in Raycast.
//
// Arguments never go through a shell: Process.ArgumentList quotes each one. Batch files are the exception Windows
// forces (CreateProcess runs them through cmd.exe, which re-parses the line: the "BatBadBut" class of bugs), so for
// .cmd/.bat the line is built here with every argument quoted, and an argument cmd could still break out of (a
// double quote, %, a line break) is refused. Every script also gets its arguments as BP_ARGUMENT1…3.

using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace BetterPalette;

internal sealed record ScriptArgument(string Type, string Placeholder, bool Optional, bool PercentEncoded, IReadOnlyList<(string Title, string Value)> Choices)
{
    public bool IsPassword => Type == "password";
    public bool IsDropdown => Type == "dropdown" && Choices.Count > 0;
}

internal sealed record ScriptCommand(string Path, string Title, string Mode, string Package, string? Icon, IReadOnlyList<ScriptArgument> Arguments)
{
    /// <summary>`inline` scripts re-run when shown and older than this ("10s", "5m", "1h", "1d"; default 10 minutes, at least 10 s).</summary>
    public double RefreshSeconds { get; init; } = 600;
    public bool NeedsConfirmation { get; init; }
    /// <summary>@raycast.currentDirectoryPath; the script's folder when empty.</summary>
    public string WorkingDirectory { get; init; } = "";
    public string Action => "script:" + Path;
    /// <summary>An image file named by @raycast.icon (next to the script), when it isn't an emoji.</summary>
    public string? IconFile { get; init; }
    /// <summary>An https image named by @raycast.icon, downloaded once into a bounded cache (ScriptIcons.cs).</summary>
    public string? IconUrl { get; init; }
    /// <summary>@raycast.description, @raycast.author, @raycast.authorURL (an https or http link; "" for none).</summary>
    public string Description { get; init; } = "";
    public string Author { get; init; } = "";
    public string AuthorUrl { get; init; } = "";
    /// <summary>Its first argument is typed text, so it can be a fallback command: what you searched fills it.</summary>
    public bool TakesText => Arguments.Count > 0 && Arguments[0] is { IsPassword: false, IsDropdown: false };
}

internal static class ScriptCommands
{
    public static readonly string[] Extensions = { ".ps1", ".py", ".cmd", ".bat", ".js", ".sh" };
    private static readonly string[] Modes = { "silent", "compact", "fullOutput", "inline" };
    /// <summary>Image files an @raycast.icon may name.</summary>
    public static readonly string[] IconExtensions = { ".png", ".ico", ".jpg", ".jpeg", ".bmp" };

    /// <summary>The last scan (made on the index thread, read on the UI thread; replaced whole).</summary>
    public static volatile IReadOnlyList<ScriptCommand> Current = Array.Empty<ScriptCommand>();

    public static string Directory
    {
        get
        {
            var custom = Settings.Data.ScriptsDirectory.Trim();
            if (custom.Length == 0) return Path.Combine(Settings.Directory, "scripts");
            if (custom.StartsWith('~')) custom = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + custom[1..].Replace('/', '\\');
            return Environment.ExpandEnvironmentVariables(custom);
        }
    }

    /// <summary>Every script folder: the main one, then scriptsDirectories ("~" and %VARS% expand), each once.</summary>
    public static List<string> Directories => DirectoriesFor(Settings.Data);

    public static List<string> DirectoriesFor(SettingsData s)
    {
        var list = new List<string> { Directory };
        foreach (var raw in s.ScriptsDirectories)
        {
            var folder = raw.Trim().Trim('"');
            if (folder.Length == 0) continue;
            if (folder.StartsWith('~')) folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + folder[1..].Replace('/', '\\');
            folder = Environment.ExpandEnvironmentVariables(folder).TrimEnd('\\');
            if (Path.IsPathRooted(folder)) list.Add(folder);
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The scripts of several folders, in folder order; a file reached twice counts once. Only the first folder
    /// is created when missing (the others are the user's to make).</summary>
    public static List<ScriptCommand> ScanAll(IReadOnlyList<string> folders)
    {
        var output = new List<ScriptCommand>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < folders.Count; i++)
        {
            if (i > 0 && !System.IO.Directory.Exists(folders[i])) continue;
            foreach (var c in Scan(folders[i])) if (seen.Add(c.Path)) output.Add(c);
        }
        return output;
    }

    /// <summary>Scans the folders (creating the main one, and the example, the first time) and adds a root entry per script. On the index thread.</summary>
    public static int Index(Core.CoreIndex index)
    {
        if (!Settings.IsTestRun) InstallExampleIfEmpty();
        var list = ScanAll(Directories);
        Current = list;
        foreach (var c in list) index.Add(Core.Kind.Command, c.Title, c.Package == "Script" ? "Script" : $"{c.Package} · Script", c.Action, $"script {c.Description} {c.Author}".TrimEnd());
        return list.Count;
    }

    /// <summary>The script for a row's action; a fallback row's action carries the search after a \u001f.</summary>
    public static ScriptCommand? Find(string action)
    {
        int cut = action.IndexOf('\u001f');
        var plain = cut >= 0 ? action[..cut] : action;
        return Current.FirstOrDefault(c => string.Equals(c.Action, plain, StringComparison.OrdinalIgnoreCase));
    }

    public static List<ScriptCommand> Scan(string dir)
    {
        try { System.IO.Directory.CreateDirectory(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
        IEnumerable<string> files;
        try { files = System.IO.Directory.EnumerateFiles(dir).Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())).Order(StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
        var output = new List<ScriptCommand>();
        foreach (var file in files)
        {
            string head;
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var buffer = new byte[8192];
                int n = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                head = Encoding.UTF8.GetString(buffer, 0, n);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (Parse(file, head) is { } command) output.Add(command);
        }
        return output;
    }

    /// <summary>The `@raycast.*` lines from the first 40 lines of a script (any comment style: #, //, REM, ::).</summary>
    public static ScriptCommand? Parse(string path, string text)
    {
        var head = text.TrimStart('﻿').Split('\n').Take(40)
            .Select(l => l.IndexOf("@raycast.", StringComparison.Ordinal) is var i and >= 0 ? l[i..].TrimEnd('\r') : null)
            .Where(l => l != null).Select(l => l!).ToList();
        if (head.Count == 0) return null;
        string? Value(string key)
        {
            var prefix = "@raycast." + key + " ";
            var line = head.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
            return line?[prefix.Length..].Trim() is { Length: > 0 } v ? v : null;
        }
        if (Value("title") is not { } title) return null;
        var args = new List<ScriptArgument>();
        for (int i = 1; i <= 3; i++)
        {
            if (Value("argument" + i) is not { } json) continue;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var o = doc.RootElement;
                if (o.ValueKind != JsonValueKind.Object) continue;
                string Str(string k, string fallback) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : fallback;
                bool Flag(string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
                var choices = new List<(string, string)>();
                if (o.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                {
                    foreach (var d in data.EnumerateArray().Where(d => d.ValueKind == JsonValueKind.Object))
                    {
                        var value = d.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : null;
                        var label = d.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : value;
                        if (value != null && label != null) choices.Add((label, value));
                    }
                }
                args.Add(new ScriptArgument(Str("type", "text"), Str("placeholder", $"argument {i}"), Flag("optional"), Flag("percentEncoded"), choices));
            }
            catch (JsonException) { }
        }
        var mode = Value("mode") is { } m && Modes.Contains(m) ? m : "silent";
        var dir = Path.GetDirectoryName(path) ?? "";
        string? icon = null, iconFile = null, iconUrl = null;
        // The palette is always dark, so @raycast.iconDark wins over @raycast.icon when it's usable.
        foreach (var rawIcon in new[] { Value("iconDark"), Value("icon") })
        {
            if (rawIcon == null || icon != null || iconFile != null || iconUrl != null) continue;
            if (IsEmoji(rawIcon)) icon = rawIcon;
            else if (rawIcon.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || rawIcon.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                iconUrl = ScriptIcons.Usable(rawIcon) ? rawIcon : null; // https only (and the self-test's 127.0.0.1)
            else if (!rawIcon.Contains("://", StringComparison.Ordinal) && IconExtensions.Contains(Path.GetExtension(rawIcon).ToLowerInvariant()))
            {
                // A local file, relative to the script's folder.
                var file = Path.IsPathRooted(rawIcon) ? rawIcon : Path.GetFullPath(Path.Combine(dir, rawIcon));
                if (File.Exists(file)) iconFile = file;
            }
        }
        var authorUrl = Value("authorURL") is { } au && Uri.TryCreate(au, UriKind.Absolute, out var aUri) && aUri.Scheme is "https" or "http" ? aUri.AbsoluteUri : "";
        var command = new ScriptCommand(path, title, mode, Value("packageName") ?? "Script", icon, args)
        {
            NeedsConfirmation = Value("needsConfirmation") is "true",
            IconFile = iconFile,
            IconUrl = iconUrl,
            Description = Value("description") ?? "",
            Author = Value("author") ?? "",
            AuthorUrl = authorUrl,
            WorkingDirectory = Value("currentDirectoryPath") is { } cwd
                ? Environment.ExpandEnvironmentVariables(cwd.StartsWith('~') ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + cwd[1..] : cwd)
                : "",
        };
        if (Value("refreshTime") is { Length: >= 2 } r && double.TryParse(r[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount))
        {
            double unit = r[^1] switch { 's' => 1, 'm' => 60, 'h' => 3600, 'd' => 86400, _ => 60 };
            command = command with { RefreshSeconds = Math.Max(10, amount * unit) };
        }
        return command;
    }

    /// <summary>An emoji icon, not a path or a word (the Mac: the first scalar has the Emoji property, no "/").</summary>
    private static bool IsEmoji(string s)
    {
        if (s.Contains('/') || s.Contains('\\') || s.Length > 16) return false;
        var rune = s.EnumerateRunes().FirstOrDefault();
        return rune.Value >= 0x2190 && Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.OtherSymbol or System.Globalization.UnicodeCategory.MathSymbol
               || rune.Value >= 0x1F000;
    }

    // ---- Running ------------------------------------------------------------------------------------------

    /// <summary>The program, its arguments and the output encoding for a script, or why it can't run.</summary>
    public static (ProcessStartInfo? Start, string? Problem) StartInfo(ScriptCommand c, IReadOnlyList<string> arguments)
    {
        var ext = Path.GetExtension(c.Path).ToLowerInvariant();
        var oem = OemEncoding();
        ProcessStartInfo start;
        switch (ext)
        {
            case ".ps1":
            {
                bool core = HeadMentions(c.Path, "pwsh") && FindOnPath("pwsh.exe") is not null;
                start = new ProcessStartInfo(core ? FindOnPath("pwsh.exe")! : SystemExe(@"WindowsPowerShell\v1.0\powershell.exe")) { StandardOutputEncoding = oem, StandardErrorEncoding = oem };
                foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", c.Path }) start.ArgumentList.Add(a);
                break;
            }
            case ".py":
            {
                var py = FindOnPath("py.exe") ?? FindOnPath("python.exe") ?? FindOnPath("python3.exe");
                if (py == null) return (null, "Python isn't installed (no py.exe or python.exe on the PATH)");
                start = new ProcessStartInfo(py) { StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
                if (Path.GetFileName(py).Equals("py.exe", StringComparison.OrdinalIgnoreCase)) start.ArgumentList.Add("-3");
                start.ArgumentList.Add(c.Path);
                start.Environment["PYTHONIOENCODING"] = "utf-8";
                start.Environment["PYTHONUTF8"] = "1";
                break;
            }
            case ".js":
            {
                var node = FindOnPath("node.exe");
                if (node == null) return (null, "Node.js isn't installed (no node.exe on the PATH)");
                start = new ProcessStartInfo(node) { StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
                start.ArgumentList.Add(c.Path);
                break;
            }
            case ".sh":
            {
                var bash = GitBash();
                if (bash == null) return (null, "Shell scripts need Git for Windows (Git Bash)");
                start = new ProcessStartInfo(bash) { StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
                start.ArgumentList.Add(c.Path.Replace('\\', '/'));
                break;
            }
            case ".cmd" or ".bat":
            {
                if (BatchProblem(new[] { c.Path }.Concat(arguments)) is { } problem) return (null, problem);
                // cmd /d (no AutoRun) /v:off (no !delayed! expansion) /s /c ""script" "arg" …": inside quotes & | < > ^ are text.
                start = new ProcessStartInfo(SystemExe("cmd.exe"))
                {
                    Arguments = "/d /v:off /s /c \"" + string.Join(" ", new[] { c.Path }.Concat(arguments).Select(a => "\"" + a + "\"")) + "\"",
                    StandardOutputEncoding = oem, StandardErrorEncoding = oem,
                };
                break;
            }
            default:
                return (null, $"{ext} scripts aren't supported");
        }
        if (ext is not (".cmd" or ".bat")) foreach (var a in arguments) start.ArgumentList.Add(a);
        for (int i = 0; i < 3; i++) start.Environment[$"BP_ARGUMENT{i + 1}"] = i < arguments.Count ? arguments[i] : "";
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.RedirectStandardInput = true; // a script that reads stdin gets EOF instead of hanging
        start.WorkingDirectory = c.WorkingDirectory.Length > 0 && System.IO.Directory.Exists(c.WorkingDirectory) ? c.WorkingDirectory : Path.GetDirectoryName(c.Path) ?? "";
        return (start, null);
    }

    /// <summary>Why these batch-file arguments can't be passed safely through cmd.exe, or null.</summary>
    public static string? BatchProblem(IEnumerable<string> arguments)
    {
        foreach (var a in arguments)
        {
            if (a.IndexOfAny(new[] { '"', '%', '\r', '\n', '\0' }) >= 0)
                return "Batch scripts can't take \", % or line breaks in an argument (cmd.exe would run them). Read BP_ARGUMENT1 in a .ps1 instead";
        }
        return null;
    }

    /// <summary>Runs the script (off the UI thread) and calls back with the exit status and the output (stdout and stderr in
    /// the order they came), trimmed. `timeout`: inline refreshes only; the others run as long as they need, as on the Mac.</summary>
    public static void Run(ScriptCommand c, IReadOnlyList<string> arguments, Action<bool, string> done, TimeSpan? timeout = null)
    {
        var (start, problem) = StartInfo(c, arguments);
        if (start == null) { done(false, problem ?? "Can't run this script"); return; }
        Task.Run(() =>
        {
            var output = new StringBuilder();
            try
            {
                using var p = new Process { StartInfo = start };
                // A null line is the end of that stream. A program the script started and left running (start "" app.exe)
                // inherits the pipes and keeps them open, so the end may not come until that program quits.
                using var drained = new CountdownEvent(2);
                void Line(string? data) { if (data != null) { lock (output) output.AppendLine(data); } else { try { drained.Signal(); } catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { } } }
                p.OutputDataReceived += (_, e) => Line(e.Data);
                p.ErrorDataReceived += (_, e) => Line(e.Data);
                p.Start();
                p.StandardInput.Close();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                // With a time limit .NET waits for the process only; without one it would also wait for the pipes to close,
                // which is the wait a left-running program never ends. So: the process here, the pipes below, briefly.
                bool exited = timeout is { } limit ? p.WaitForExit(limit) : WaitForProcess(p);
                if (!exited)
                {
                    try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    lock (output) output.AppendLine($"Stopped after {timeout?.TotalSeconds:0} s");
                    done(false, output.ToString().Trim());
                    return;
                }
                drained.Wait(TimeSpan.FromSeconds(1)); // what the script itself printed arrives well within this
                string text;
                lock (output) text = output.ToString().Trim();
                done(p.ExitCode == 0, text);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                done(false, e.Message);
            }
        });
    }

    private static bool WaitForProcess(Process p)
    {
        while (!p.WaitForExit(60_000)) { }
        return true;
    }

    /// <summary>The last line of output, at most 100 characters (the HUD and inline subtitles).</summary>
    public static string LastLine(string output)
    {
        var last = output.Split('\n').Select(l => l.TrimEnd('\r')).LastOrDefault(l => l.Trim().Length > 0) ?? "";
        return last.Length > 100 ? last[..100] : last;
    }

    private static bool HeadMentions(string path, string word)
    {
        try { return File.ReadLines(path).Take(3).Any(l => l.Contains(word, StringComparison.OrdinalIgnoreCase)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string SystemExe(string relative) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), relative);

    public static string? FindOnPath(string exe)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(Environment.ExpandEnvironmentVariables(dir.Trim('"')), exe);
                // The Store's python.exe stub in WindowsApps opens the Store instead of running anything.
                if (File.Exists(candidate) && !(exe.StartsWith("python", StringComparison.OrdinalIgnoreCase) && candidate.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>Git for Windows' bash.exe (never System32\bash.exe, which is WSL's).</summary>
    public static string? GitBash()
    {
        var roots = new List<string>();
        foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
        {
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\GitForWindows");
                if (key?.GetValue("InstallPath") is string p) roots.Add(p);
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Git"));
        return roots.Select(r => Path.Combine(r, @"bin\bash.exe")).FirstOrDefault(File.Exists);
    }

    private static Encoding OemEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return Encoding.UTF8; }
    }

    /// <summary>Writes an example script the first time the folder is empty, so the feature is discoverable (as on the Mac).</summary>
    public static void InstallExampleIfEmpty()
    {
        var dir = Directory;
        try
        {
            if (System.IO.Directory.Exists(dir) && System.IO.Directory.EnumerateFileSystemEntries(dir).Any()) return;
            System.IO.Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "hello.ps1"), ExampleScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The example (UTF-8 with a BOM: Windows PowerShell reads a BOM-less file as the ANSI code page).</summary>
    public const string ExampleScript = """
        # Example script command. Edit or delete it; any .ps1, .py, .cmd, .bat, .js or .sh here with @raycast headers shows up.
        # @raycast.schemaVersion 1
        # @raycast.title Say Hello
        # @raycast.mode compact
        # @raycast.packageName Examples
        # @raycast.icon 👋
        # @raycast.argument1 { "type": "text", "placeholder": "name", "optional": true }
        param([string]$Name = "world")
        if (-not $Name) { $Name = "world" }
        "Hello, $Name!"
        """;
}
