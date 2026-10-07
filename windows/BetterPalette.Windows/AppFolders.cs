// More folders to scan for apps (Raycast's "Applications: extra search scopes", gap §6): windowsAppFolders, Settings →
// General → Apps. Each folder and two levels below it (PortableApps\App\App.exe), on the index thread with the Start Menu:
// shortcuts (.lnk, .url, .appref-ms) as the Start Menu's are read, and programs (.exe) named by their file description.
// Installers, uninstallers, updaters and crash reporters are left out, and at most 500 apps a folder, so pointing it at
// C:\ can't flood root search. An app already found under the same name isn't added twice.

using System.Diagnostics;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

internal static class AppFolders
{
    private const int MaxDepth = 2, MaxPerFolder = 500;
    private static readonly string[] Noise = { "unins", "uninstall", "setup", "install", "update", "updater", "crash", "report", "helper", "elevate", "vc_redist", "dotnet" };

    /// <summary>The folders, expanded (~, %VARS%), existing ones only.</summary>
    public static List<string> Expanded(IEnumerable<string> folders)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return folders.Select(f => Environment.ExpandEnvironmentVariables(f.Trim().Trim('"')))
            .Select(f => f == "~" || f.StartsWith(@"~\", StringComparison.Ordinal) || f.StartsWith("~/", StringComparison.Ordinal) ? home + f[1..] : f)
            .Select(f => f.Replace('/', '\\'))
            .Where(f => Path.IsPathFullyQualified(f) && Directory.Exists(f))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Whether a program or shortcut name is noise (an installer, an updater…).</summary>
    public static bool IsNoise(string name) => Noise.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds the apps in the folders to `index` (titles already there are skipped). Returns how many.</summary>
    public static int Scan(CoreIndex index, IEnumerable<string> folders, ISet<string> hidden, Dictionary<string, string>? linkTargets = null)
    {
        var titles = index.Catalog.Where(h => h.Kind == Kind.App).Select(h => h.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (var root in Expanded(folders))
        {
            int here = 0;
            foreach (var file in Files(root))
            {
                if (here >= MaxPerFolder) break;
                if (hidden.Contains(file)) continue;
                var ext = Path.GetExtension(file);
                var name = Path.GetFileNameWithoutExtension(file);
                if (IsNoise(name)) continue;
                string title = name, keywords = "";
                if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var info = FileVersionInfo.GetVersionInfo(file);
                        var described = !string.IsNullOrWhiteSpace(info.FileDescription) ? info.FileDescription.Trim() : info.ProductName?.Trim();
                        if (!string.IsNullOrWhiteSpace(described) && described.Length <= 60 && !described.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) title = described;
                    }
                    catch (FileNotFoundException) { }
                    if (IsNoise(title)) continue;
                    if (!title.Contains(name, StringComparison.OrdinalIgnoreCase)) keywords = name;
                }
                else if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    var target = Shell.LinkTarget(file, out _);
                    if (target.Length > 0 && IsNoise(Path.GetFileNameWithoutExtension(target))) continue;
                    if (linkTargets != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) linkTargets[file] = target;
                    var exe = target.Length > 0 ? Path.GetFileNameWithoutExtension(target) : "";
                    if (exe.Length > 0 && !title.Contains(exe, StringComparison.OrdinalIgnoreCase)) keywords = exe;
                }
                if (!titles.Add(title)) continue;
                index.Add(Kind.App, title, FileSearch.Tilde(Path.GetDirectoryName(file) ?? root), file, keywords);
                here++;
            }
            count += here;
        }
        return count;
    }

    /// <summary>Shortcuts and programs in `root` and up to MaxDepth folders below, skipping what can't be read.</summary>
    private static IEnumerable<string> Files(string root)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, RecurseSubdirectories = true, MaxRecursionDepth = MaxDepth };
        IEnumerable<string> all;
        try { all = Directory.EnumerateFiles(root, "*", options); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        using var walk = all.GetEnumerator();
        while (true)
        {
            string file;
            try
            {
                if (!walk.MoveNext()) yield break;
                file = walk.Current;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
            var ext = Path.GetExtension(file);
            if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".url", StringComparison.OrdinalIgnoreCase) || ext.Equals(".appref-ms", StringComparison.OrdinalIgnoreCase)) yield return file;
        }
    }
}
