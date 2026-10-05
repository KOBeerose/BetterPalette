// runInTerminal (Vicinae's API and Action.RunInTerminal) on Windows: the port of ExtensionHost.swift's runInTerminal.
// The command runs in a new terminal window, OUTSIDE the extension's sandbox (BetterPalette starts it with your own
// token, not the extension's AppContainer or low-integrity one, and not in its Job), so, as on the Mac, you're always
// shown the exact command and asked first; nothing runs unless you agree. Like the Mac it needs no capability: the
// question is the gate.
//
// How it runs: Windows Terminal (wt.exe, the app execution alias) when it's installed, else a console window (conhost),
// with Windows PowerShell running one -EncodedCommand: no script file is written, so nothing (an extension at low
// integrity included) can swap it between the question and the run, and no execution policy applies. The extension's
// argv becomes `& 'program' 'arg' …` with PowerShell's literal single-quoted strings ('' inside, and the curly quotes
// PowerShell also treats as quotes doubled), so `$`, `;`, `&`, `|` and the like stay plain text; the working directory is
// Set-Location -LiteralPath; `hold` waits for a key at the end; `title` names the window.
// Refused with a clear error (never mangled): an empty argument, or one with a double quote, a NUL or a line break
// (Windows PowerShell 5.1 can't pass those to a program intact), a working directory that doesn't exist.

using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace BetterPalette.Extensions;

internal static class ExtensionTerminal
{
    /// <summary>What runInTerminal asked for, checked.</summary>
    internal sealed record Plan(IReadOnlyList<string> Args, string Directory, string? Title, bool Hold)
    {
        /// <summary>The command as you're shown it: arguments with spaces in double quotes.</summary>
        public string Line => string.Join(' ', Args.Select(a => a.Any(c => char.IsWhiteSpace(c) || c is '&' or '|' or '<' or '>' or '^' or ';') ? $"\"{a}\"" : a));

        /// <summary>The PowerShell that runs it.</summary>
        public string Script
        {
            get
            {
                var s = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(Title)) s.Append("$Host.UI.RawUI.WindowTitle = ").Append(Quote(Title!)).Append('\n');
                s.Append("Set-Location -LiteralPath ").Append(Quote(Directory)).Append('\n');
                s.Append("& ").Append(string.Join(' ', Args.Select(Quote))).Append('\n');
                if (Hold) s.Append("Write-Host ''\nWrite-Host '[Process completed: press any key]'\n[void][Console]::ReadKey($true)\n");
                return s.ToString();
            }
        }
    }

    /// <summary>A PowerShell literal: single-quoted, each quote character doubled (PowerShell takes ‘ ’ ‚ ‛ for ' too).</summary>
    public static string Quote(string text)
    {
        var s = new StringBuilder("'");
        foreach (var c in text)
        {
            if (c is '\'' or '‘' or '’' or '‚' or '‛') s.Append(c);
            s.Append(c);
        }
        return s.Append('\'').ToString();
    }

    /// <summary>Checks the extension's options ({cmdline, hold, appId, title, workingDirectory}); returns the plan or why not.</summary>
    public static (Plan? Plan, string? Error) Prepare(JsonObject opts)
    {
        var args = (opts["cmdline"] as JsonArray)?.Select(a => a?.ToString() ?? "").ToList()
                   ?? (opts["cmdline"]?.ToString() is { Length: > 0 } single ? new List<string> { single } : new List<string>());
        if (args.Count == 0 || args[0].Trim().Length == 0) return (null, "Nothing to run");
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            string? why = a.Length == 0 ? "is empty" : a.Contains('"') ? "contains a double quote" : a.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0 ? "contains a line break" : null;
            if (why != null) return (null, $"runInTerminal: argument {i + 1} {why}, which can't be passed to a Windows program intact");
        }
        var dir = opts["workingDirectory"]?.ToString();
        dir = string.IsNullOrWhiteSpace(dir) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : ExtensionHost.FilePath(dir);
        if (!System.IO.Directory.Exists(dir)) return (null, $"No such folder: {dir}");
        var title = opts["title"]?.ToString();
        if (title != null) title = new string(title.Where(c => !char.IsControl(c)).Take(120).ToArray());
        bool hold = opts["hold"] is JsonValue h && h.TryGetValue<bool>(out var on) && on;
        return (new Plan(args, Path.GetFullPath(dir), title, hold), null);
    }

    /// <summary>Windows Terminal's execution alias, if it's installed.</summary>
    public static string? WindowsTerminal()
    {
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
        return File.Exists(alias) ? alias : null;
    }

    private static string PowerShell => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>The program and arguments that open the terminal: wt.exe when present, else PowerShell in a new console.</summary>
    public static (string File, List<string> Args, string Terminal) Command(Plan plan, string? wt)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(plan.Script));
        var shell = new List<string> { "-NoLogo", "-NoProfile", "-EncodedCommand", encoded };
        if (wt != null)
        {
            // A new window; the base64 has no ';' (wt's command separator) or quotes.
            var args = new List<string> { "-w", "new", "new-tab" };
            if (!string.IsNullOrWhiteSpace(plan.Title) && !plan.Title!.Contains(';') && !plan.Title.Contains('"')) args.AddRange(new[] { "--title", plan.Title });
            args.Add(PowerShell);
            args.AddRange(shell);
            return (wt, args, "Windows Terminal");
        }
        return (PowerShell, shell, "console");
    }

    /// <summary>Opens the terminal (after the question). Returns a problem, or null.</summary>
    public static string? Launch(Plan plan)
    {
        var (file, args, terminal) = Command(plan, WindowsTerminal());
        try
        {
            // UseShellExecute = false from a GUI process: a console program gets a new console window of its own.
            var info = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = plan.Directory, CreateNoWindow = false };
            foreach (var a in args) info.ArgumentList.Add(a);
            Process.Start(info)?.Dispose();
            ExtensionHost.Log($"runInTerminal: {plan.Line} in {plan.Directory} ({terminal})");
            return null;
        }
        catch (System.ComponentModel.Win32Exception e) { return $"Couldn't open {terminal}: {e.Message}"; }
    }
}
