// Run (Raycast's Windows "Run" page, research/raycast-manual-gap.md §29; Win+R's dialog in the palette).
//
// What reads as something to run, per keystroke (Classify: string checks and one dictionary lookup, no allocation,
// no disk): a name with a runnable extension (regedit.exe, services.msc, ncpa.cpl, tool.ps1, build.cmd), %VARIABLE%
// paths, shell: folders (shell:startup, shell:appsfolder), and the programs on PATH or in App Paths (cmd, regedit,
// notepad, control), with or without arguments. The PATH list (PathCommands) is read once on a background thread the
// first time root search is used, never at startup. \\server\share and C:\…\app.exe paths are browsed in Files, which
// shows a Run row for them too (ClassifyPath).
//
// Running (RunLauncher): ShellExecute, as Win+R does, from your home folder; the "runas" verb for Ctrl+Shift+↵, which
// shows Windows' own UAC prompt (cancelling it is not an error). The command line's first part is the program and the
// rest its arguments: quoted, the longest existing path ("C:\Program Files\x\app.exe -f"), or the first word.
// %VARIABLES% are expanded from this process's environment, i.e. the signed-in user's, nothing else. A .ps1 runs in
// Windows PowerShell (-File, under your execution policy) and stays open, rather than opening in Notepad.
// A test run (--selftest, --snapshot, --perf) never starts anything: RunLauncher records what it would have run.
//
// History: BetterPalette's own, run-history.json in the local data folder (50 entries), and Win+R's RunMRU read-only.
// Decision: RunMRU is never written. The Mac has no Run, so there's no shared choice to follow, and writing Explorer's
// MRU (its value letters and MRUList order) from another program is undocumented; Win+R keeps its own list.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BetterPalette.Core;
using Microsoft.Win32;

namespace BetterPalette;

internal enum RunStrength
{
    /// <summary>Not a run target.</summary>
    None,
    /// <summary>A program on PATH typed alone ("regedit") or with plain words ("calc history"): a Run row after the results.</summary>
    Weak,
    /// <summary>Clearly a command ("services.msc", "%temp%", "shell:startup", "ping 1.1.1.1"): the Run row first.</summary>
    Strong,
}

/// <summary>What to start: ShellExecute's file, arguments and verb ("runas" or ""), and what you typed.</summary>
internal sealed record RunPlan(string File, string Arguments, string Verb, string Display);

internal static class RunTargets
{
    /// <summary>Extensions that make a typed name a run target (.com only when it's on PATH: "google.com" is a site).</summary>
    private static readonly string[] Extensions = { ".exe", ".cmd", ".bat", ".ps1", ".msc", ".cpl" };

    /// <summary>Per keystroke: is the root search text a run target, and how sure. No allocation, no disk.</summary>
    public static RunStrength Classify(ReadOnlySpan<char> text, PathCommands? path)
    {
        var t = text.Trim();
        if (t.Length < 2 || t[0] == '>') return RunStrength.None; // ">" switches to Run mode before this
        if (IsPathShaped(t)) return RunStrength.None; // root jumps into Files for these (ClassifyPath there)
        if (t[0] == '%') return t[1..].IndexOf('%') > 0 ? RunStrength.Strong : RunStrength.None;
        if (t.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return t.Length > 6 && char.IsAsciiLetter(t[6]) ? RunStrength.Strong : RunStrength.None;
        if (t[0] == '"') return t[1..].IndexOf('"') > 0 ? RunStrength.Strong : RunStrength.None;
        int space = t.IndexOfAny(' ', '\t');
        var first = space < 0 ? t : t[..space];
        var rest = space < 0 ? ReadOnlySpan<char>.Empty : t[(space + 1)..].TrimStart();
        if (first.IndexOfAny('/', ':') >= 0) return RunStrength.None; // a URL or a time, not a program
        bool known = path != null && path.Contains(first);
        if (!known && HasRunnableExtension(first)) return RunStrength.Strong;
        if (!known) return RunStrength.None;
        if (first.Length < 2) return RunStrength.None;
        if (rest.Length == 0) return HasExtension(first) ? RunStrength.Strong : RunStrength.Weak;
        // "ping 1.1.1.1", "cmd /k dir", "notepad C:\x.txt": arguments that look like arguments. "calc history",
        // "control panel": words, which are more likely a search.
        return LooksLikeArguments(rest) ? RunStrength.Strong : RunStrength.Weak;
    }

    /// <summary>In Files' path browsing: a UNC name (\\server, \\server\share) or a path to a runnable file, with or
    /// without arguments ("C:\Tools\x.exe --help"). String checks only.</summary>
    public static bool ClassifyPath(ReadOnlySpan<char> text)
    {
        var t = text.Trim();
        if (t.StartsWith(@"\\", StringComparison.Ordinal)) return t.Length > 2 && t[2] != '\\' && t[2] != '?' && t[2] != '.';
        if (!IsPathShaped(t)) return false;
        foreach (var ext in Extensions)
        {
            int at = t.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
            while (at > 0)
            {
                int end = at + ext.Length;
                if (end == t.Length || char.IsWhiteSpace(t[end]) || t[end] == '"') return true;
                int next = t[end..].IndexOf(ext, StringComparison.OrdinalIgnoreCase);
                at = next < 0 ? -1 : end + next;
            }
        }
        return false;
    }

    private static bool IsPathShaped(ReadOnlySpan<char> t) =>
        t.StartsWith(@"\\", StringComparison.Ordinal) || t[0] == '~' && (t.Length == 1 || t[1] is '\\' or '/')
        || t.Length >= 3 && char.IsAsciiLetter(t[0]) && t[1] == ':' && t[2] is '\\' or '/';

    private static bool HasExtension(ReadOnlySpan<char> name)
    {
        int dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1;
    }

    private static bool HasRunnableExtension(ReadOnlySpan<char> name)
    {
        foreach (var ext in Extensions)
        {
            if (name.Length > ext.Length && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool LooksLikeArguments(ReadOnlySpan<char> rest)
    {
        foreach (var c in rest)
        {
            if (c is '/' or '-' or '\\' or ':' or '.' or '%' or '"' or '=' or '@' or '*' || char.IsAsciiDigit(c)) return true;
        }
        return false;
    }

    // ---- Planning: what ShellExecute is given ------------------------------------------------------------

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string System32 => Environment.GetFolderPath(Environment.SpecialFolder.System);
    internal static string WindowsPowerShell => Path.Combine(System32, "WindowsPowerShell", "v1.0", "powershell.exe");
    internal static string CmdExe => Path.Combine(System32, "cmd.exe");

    /// <summary>%VARIABLES% from this process's (the signed-in user's) environment, and a leading ~ as the home folder.</summary>
    public static string Expand(string line)
    {
        var t = Environment.ExpandEnvironmentVariables(line.Trim());
        if (t == "~" || t.StartsWith(@"~\", StringComparison.Ordinal) || t.StartsWith("~/", StringComparison.Ordinal)) t = Home + t[1..];
        return t;
    }

    /// <summary>A command line as Win+R reads it. `exists` answers whether a file or folder is there (File.Exists or
    /// Directory.Exists when run; a fake in the self-test): it's only asked about path-shaped prefixes.</summary>
    public static RunPlan Plan(string line, bool admin, Func<string, bool> exists)
    {
        var display = line.Trim();
        if (display.StartsWith('>')) display = display[1..].TrimStart();
        var t = Expand(display);
        string file, args;
        int close = t.StartsWith('"') ? t.IndexOf('"', 1) : -1;
        if (close > 1)
        {
            file = t[1..close];
            args = t[(close + 1)..].Trim();
        }
        else if (exists(t) || t.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && !t.Contains(' '))
        {
            file = t;
            args = "";
        }
        else
        {
            file = "";
            args = "";
            // "C:\Program Files\App\app.exe --flag": the longest prefix that exists is the program.
            if (t.Contains('\\') || t.Contains(':'))
            {
                for (int i = t.LastIndexOf(' '); i > 0; i = t.LastIndexOf(' ', i - 1))
                {
                    var prefix = t[..i].TrimEnd();
                    if (prefix.Length > 0 && exists(prefix)) { file = prefix; args = t[(i + 1)..].Trim(); break; }
                }
            }
            if (file.Length == 0)
            {
                int space = t.IndexOfAny(new[] { ' ', '\t' });
                file = space < 0 ? t : t[..space];
                args = space < 0 ? "" : t[(space + 1)..].Trim();
            }
        }
        // A PowerShell script runs (in Windows PowerShell, under your execution policy) instead of opening in Notepad.
        if (file.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            args = $"-NoLogo -NoExit -File {Quote(file)}" + (args.Length > 0 ? " " + args : "");
            file = WindowsPowerShell;
        }
        return new RunPlan(file, args, admin ? "runas" : "", display);
    }

    /// <summary>A command line through a shell: "cmd" (/s /c "…", /k to stay open), "powershell" or "pwsh" (-EncodedCommand,
    /// -NoExit to stay open); "" runs it straight (Plan).</summary>
    public static RunPlan Wrap(string line, string shell, bool keepOpen, bool admin, Func<string, bool> exists)
    {
        var display = line.Trim();
        string verb = admin ? "runas" : "";
        switch (shell)
        {
            case "cmd":
                return new RunPlan(CmdExe, $"/s {(keepOpen ? "/k" : "/c")} \"{display}\"", verb, display);
            case "powershell" or "pwsh":
                var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(display));
                return new RunPlan(shell == "pwsh" ? "pwsh.exe" : WindowsPowerShell, $"-NoLogo {(keepOpen ? "-NoExit " : "")}-EncodedCommand {encoded}", verb, display);
            default:
                return Plan(display, admin, exists);
        }
    }

    /// <summary>A custom run command, as its settings say.</summary>
    public static RunPlan PlanCustom(RunCommand c, bool admin, bool keepOpen, Func<string, bool> exists) =>
        c.Shell.Length == 0 && !keepOpen ? Plan(c.Command, admin, exists) : Wrap(c.Command, c.Shell.Length == 0 ? "cmd" : c.Shell, keepOpen || c.KeepOpen, admin, exists);

    private static string Quote(string s) => s.Contains(' ') ? $"\"{s}\"" : s;

    /// <summary>The real filesystem, for Plan when something is run.</summary>
    public static bool Exists(string path)
    {
        try { return File.Exists(path) || Directory.Exists(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    // ---- Root entries ----------------------------------------------------------------------------------------

    /// <summary>Providers.Commands' hook: the Run command and each custom run command.</summary>
    public static void Index(CoreIndex index, SettingsData s)
    {
        index.Add(Kind.Command, "Run", "BetterPalette · like Win+R", "cmd:run", "run command execute program win+r dialog cmd shell launch open");
        foreach (var c in s.RunCommands.Where(c => !string.IsNullOrWhiteSpace(c.Name) && !string.IsNullOrWhiteSpace(c.Command)))
        {
            index.Add(Kind.Command, c.Name, Subtitle(c), c.Action, "run command " + c.Command);
        }
    }

    public static string Subtitle(RunCommand c) => "Run" + (c.Shell switch { "cmd" => " · cmd", "powershell" => " · PowerShell", "pwsh" => " · PowerShell 7", _ => "" }) + " · " + c.Command;
}

/// <summary>The programs ShellExecute finds by name: every PATHEXT file (plus .msc and .cpl) in the PATH folders, and
/// App Paths. Name (with and without its extension) → full path. Built off the UI thread; looked up per keystroke by
/// the span's case-insensitive hash, so the typed word is never copied (C# 12 here: no Dictionary alternate lookup).</summary>
internal sealed class PathCommands
{
    private readonly Dictionary<int, (string Name, string Path)[]> byHash = new();
    public DateTime Built { get; } = DateTime.UtcNow;
    public int Count { get; private set; }

    public PathCommands(IEnumerable<(string Name, string Path)> entries)
    {
        foreach (var (name, path) in entries)
        {
            Add(name, path);
            var bare = System.IO.Path.GetFileNameWithoutExtension(name);
            if (bare.Length > 0) Add(bare, path);
        }
    }

    private void Add(string name, string path)
    {
        if (PathOf(name) != null) return; // the first one wins, as in PATH order
        int hash = string.GetHashCode(name, StringComparison.OrdinalIgnoreCase);
        byHash[hash] = byHash.TryGetValue(hash, out var list) ? list.Append((name, path)).ToArray() : new[] { (name, path) };
        Count++;
    }

    public bool Contains(ReadOnlySpan<char> name) => PathOf(name) != null;

    public string? PathOf(ReadOnlySpan<char> name)
    {
        if (!byHash.TryGetValue(string.GetHashCode(name, StringComparison.OrdinalIgnoreCase), out var list)) return null;
        foreach (var (n, p) in list)
        {
            if (name.Equals(n, StringComparison.OrdinalIgnoreCase)) return p;
        }
        return null;
    }

    private static PathCommands? current;
    private static bool loading;

    /// <summary>The list, or null until the first read has finished. Asking starts that read (and a fresh one every ten
    /// minutes, the old list answering meanwhile); `loaded` runs on the UI thread when a read lands.</summary>
    public static PathCommands? Get(System.Windows.Threading.Dispatcher ui, Action loaded)
    {
        var now = current;
        if (Settings.IsTestRun) return now; // tests use a made-up list (UseForTest), never this PC's PATH
        if (!loading && (now == null || DateTime.UtcNow - now.Built > TimeSpan.FromMinutes(10)))
        {
            loading = true;
            Task.Run(Scan).ContinueWith(t =>
            {
                ui.BeginInvoke(() =>
                {
                    loading = false;
                    if (t.IsCompletedSuccessfully) { current = t.Result; loaded(); }
                });
            });
        }
        return now;
    }

    /// <summary>The self-test's made-up list (no PATH read).</summary>
    public static void UseForTest(PathCommands? fake) => current = fake;

    public static PathCommands Scan()
    {
        var entries = new List<(string, string)>();
        var exts = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(".MSC").Append(".CPL").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => Environment.ExpandEnvironmentVariables(d.Trim('"'))).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in dirs)
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { IgnoreInaccessible = true }))
                {
                    if (exts.Contains(System.IO.Path.GetExtension(file))) entries.Add((System.IO.Path.GetFileName(file), file));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                if (key == null) continue;
                foreach (var name in key.GetSubKeyNames())
                {
                    using var sub = key.OpenSubKey(name);
                    if (sub?.GetValue(null) is string raw && raw.Trim('"') is { Length: > 0 } target) entries.Add((name, Environment.ExpandEnvironmentVariables(target)));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return new PathCommands(entries);
    }
}

/// <summary>Starts a RunPlan, or (in any test run) only records it.</summary>
internal static class RunLauncher
{
    /// <summary>What a test run would have started, in order.</summary>
    internal static readonly List<RunPlan> Recorded = new();

    /// <summary>Null when it started (or UAC was cancelled), else why not.</summary>
    public static string? Start(RunPlan plan)
    {
        if (plan.File.Length == 0) return "Nothing to run";
        if (Settings.IsTestRun)
        {
            lock (Recorded) Recorded.Add(plan);
            return null;
        }
        try
        {
            var info = new ProcessStartInfo(plan.File)
            {
                UseShellExecute = true,
                Arguments = plan.Arguments,
                Verb = plan.Verb,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            };
            Process.Start(info)?.Dispose();
            return null;
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return null; } // UAC cancelled
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return $"Couldn't run {plan.Display}: {e.Message}";
        }
    }
}

/// <summary>BetterPalette's own run history: run-history.json in the local data folder, newest first, 50 at most.</summary>
internal static class RunHistory
{
    public const int Cap = 50;
    private static List<string>? items;
    private static string FilePath => Path.Combine(Settings.LocalDirectory, "run-history.json");

    public static IReadOnlyList<string> Items => Load();

    private static List<string> Load()
    {
        if (items != null) return items;
        try { items = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { items = new(); }
        items = items.Where(i => !string.IsNullOrWhiteSpace(i)).Take(Cap).ToList();
        return items;
    }

    public static void Add(string line)
    {
        line = line.Trim();
        if (line.Length == 0) return;
        var list = Load();
        list.RemoveAll(i => string.Equals(i, line, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, line);
        if (list.Count > Cap) list.RemoveRange(Cap, list.Count - Cap);
        Save();
    }

    public static void Remove(string line)
    {
        if (Load().RemoveAll(i => string.Equals(i, line, StringComparison.OrdinalIgnoreCase)) > 0) Save();
    }

    public static void Clear()
    {
        Load().Clear();
        Save();
    }

    /// <summary>Forgets what's in memory (the self-test, after writing the file).</summary>
    internal static void Reload() => items = null;

    private static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(items)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Win+R's history (HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU), read only. A test run
/// reads `Fake` instead of the registry.</summary>
internal static class RunMru
{
    internal static List<string>? Fake;

    public static List<string> Read()
    {
        if (Settings.IsTestRun) return Fake?.ToList() ?? new();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU", writable: false);
            if (key == null) return new();
            return Parse(key.GetValue("MRUList") as string, name => key.GetValue(name) as string);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new(); }
    }

    /// <summary>MRUList is the value names, newest first ("dbca"); each value is the command and "\1".</summary>
    public static List<string> Parse(string? order, Func<string, string?> value)
    {
        var output = new List<string>();
        foreach (var c in order ?? "")
        {
            if (value(c.ToString()) is not { } v) continue;
            if (v.EndsWith(@"\1", StringComparison.Ordinal)) v = v[..^2];
            v = v.Trim();
            if (v.Length > 0 && !output.Contains(v, StringComparer.OrdinalIgnoreCase)) output.Add(v);
        }
        return output;
    }
}
