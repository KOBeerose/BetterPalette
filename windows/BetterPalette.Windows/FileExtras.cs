// File search extras (ROADMAP 6.18, Windows first): a browsed folder sorted by name or date and remembered per folder
// (windowsFolderSort), our own exclusion list for file search (windowsFileSearchExcluded: Windows Search's own index
// settings are left alone), and Open in Terminal: Windows Terminal (`wt.exe -d <folder>`) when it's installed, else a
// console started in the folder, which Windows opens in the default terminal app.

using System.Diagnostics;

namespace BetterPalette;

internal static class FileExtras
{
    /// <summary>A folder as written in settings ("~\Downloads", "%USERPROFILE%\x") as a full path without a trailing
    /// backslash (a drive's root keeps its own); "" when it isn't one.</summary>
    public static string ExpandFolder(string entry)
    {
        var f = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"')).Replace('/', '\\');
        if (f.StartsWith('~')) f = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + f[1..];
        if (!Path.IsPathFullyQualified(f)) return "";
        return f.Length > 3 ? f.TrimEnd('\\') : f;
    }

    /// <summary>The key a folder's sort is kept under: its full path, lower-case, without a trailing backslash.</summary>
    public static string FolderKey(string folder) => ExpandFolder(folder).ToLowerInvariant();

    /// <summary>The settings with a folder's sort changed ("date", or "name" which is the default and so not stored);
    /// at most 300 folders are remembered.</summary>
    public static void SetFolderSort(SettingsData s, string folder, bool byDate)
    {
        var key = FolderKey(folder);
        if (key.Length == 0) return;
        s.FolderSort.Remove(key);
        if (!byDate) return;
        if (s.FolderSort.Count >= 300) s.FolderSort.Remove(s.FolderSort.Keys.First());
        s.FolderSort[key] = "date";
    }

    // ---- Open in Terminal --------------------------------------------------------------------------------

    /// <summary>For the self-test: where wt.exe is looked for, and what would be started instead of starting it.</summary>
    internal static string? TestWindowsTerminal { get; set; }
    internal static Action<ProcessStartInfo>? TestStart { get; set; }

    /// <summary>Windows Terminal's app alias, or null when it isn't installed.</summary>
    public static string? WindowsTerminal()
    {
        if (TestWindowsTerminal != null) return TestWindowsTerminal.Length > 0 ? TestWindowsTerminal : null;
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\wt.exe");
        return File.Exists(alias) ? alias : null;
    }

    /// <summary>How a terminal opens in `folder`: wt.exe -d (its ";" escaped, which wt reads as a command separator, and a
    /// root's backslash kept off the closing quote), else cmd.exe through the shell, so Windows' default terminal opens it.</summary>
    public static ProcessStartInfo TerminalIn(string folder)
    {
        if (WindowsTerminal() is { } wt)
        {
            var dir = folder.Length > 3 ? folder.TrimEnd('\\') : folder.TrimEnd('\\') + "\\.";
            var info = new ProcessStartInfo(wt) { UseShellExecute = false, WorkingDirectory = folder };
            info.ArgumentList.Add("-d");
            info.ArgumentList.Add(dir.Replace(";", "\\;", StringComparison.Ordinal));
            return info;
        }
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        return new ProcessStartInfo(cmd) { UseShellExecute = true, WorkingDirectory = folder };
    }

    /// <summary>Opens a terminal in the folder, or the file's folder. Null when it started, else why not.</summary>
    public static string? OpenTerminal(string path)
    {
        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return "That folder isn't there any more";
        var info = TerminalIn(folder);
        if (TestStart is { } stub) { stub(info); return null; }
        try
        {
            using var started = Process.Start(info);
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return "Couldn't open a terminal: " + e.Message; }
    }
}
