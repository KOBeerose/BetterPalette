// The apps search shows, kept between index rebuilds so a rebuild doesn't pay for reading them again.
//
// Reading every app was ~470 ms of a ~500 ms root rebuild (measured with --perf on a PC with 246 Start Menu shortcuts and
// 40 Store apps, 2026-12-02): resolving each .lnk through COM and listing the AppsFolder (~280 ms) for the Store apps.
// Both rarely change, so:
//   - a shortcut's target is resolved once and kept until the file's size or write time changes;
//   - the Store apps are listed once and again only after the package catalog says a package was installed, removed or
//     updated (App.xaml.cs, WatchApps), or every time when that catalog couldn't be opened;
//   - App Paths is read from the registry each time (a few ms), an exe's description only once.
// Snapshot() is then a folder listing plus what changed (~5 ms), so the watcher can check whether the apps really changed
// before it rebuilds anything: an updater rewriting its own shortcut, or a temp file in the Start Menu, costs nothing.
// The same pattern as PowerToys Run's program repository (.examples/powertoys/src/modules/launcher/Plugins/
// Microsoft.Plugin.Program/Storage/Win32ProgramRepository.cs:55-63, one file at a time) and the Mac's AppWatcher
// (macos/Sources/AppWatcher.swift: rebuild only if the list changed). Shell COM: call from an STA thread.

using System.Diagnostics;
using BetterPalette.Native;
using Microsoft.Win32;

namespace BetterPalette;

/// <summary>One app as search lists it, before Hide from Search and the by-name dedupe (Providers.Apps).</summary>
internal readonly record struct AppEntry(string Title, string Subtitle, string Action, string Keywords);

internal sealed record AppSnapshot(IReadOnlyList<AppEntry> Entries, IReadOnlyDictionary<string, string> LinkTargets)
{
    public bool SameApps(AppSnapshot? other) => other != null && Entries.SequenceEqual(other.Entries);
}

internal static class AppCatalog
{
    /// <summary>The files a Start Menu holds that can be apps.</summary>
    public static readonly string[] Extensions = { ".lnk", ".url", ".appref-ms" };

    private static readonly object Gate = new();
    private static readonly Dictionary<string, (DateTime Written, long Length, string Target, string Arguments)> Links = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Descriptions = new(StringComparer.OrdinalIgnoreCase);
    private static List<(string Name, string Parsing)>? store;

    /// <summary>Set once the package catalog is followed; until then the Store apps are listed every time.</summary>
    public static bool StoreWatched { get; set; }

    /// <summary>A Store package was installed, removed or updated: list the Store apps again next time.</summary>
    public static void StoreChanged()
    {
        lock (Gate) store = null;
    }

    /// <summary>Forget everything (the Reload command): the next snapshot reads every app afresh.</summary>
    public static void Forget()
    {
        lock (Gate)
        {
            Links.Clear();
            Descriptions.Clear();
            store = null;
        }
    }

    /// <summary>Whether a watcher event's path can change the apps: a shortcut, or a folder (no extension).</summary>
    public static bool Relevant(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Length == 0 || Extensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Every app, in the order search adds them: Start Menu shortcuts (this user, then all users), App Paths,
    /// then Store apps. Shortcuts that point at the same program with the same arguments show once.</summary>
    public static AppSnapshot Snapshot()
    {
        lock (Gate) return Read();
    }

    private static AppSnapshot Read()
    {
        var entries = new List<AppEntry>();
        var linkTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),        // %AppData%\Microsoft\Windows\Start Menu
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),  // %ProgramData%\Microsoft\Windows\Start Menu
        };
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r)))
        {
            List<FileInfo> files;
            try
            {
                files = new DirectoryInfo(root).EnumerateFiles("*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    .Where(f => Extensions.Any(e => f.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var info in files)
            {
                var file = info.FullName;
                seen.Add(file);
                var title = Path.GetFileNameWithoutExtension(file);
                if (IsNoise(title)) continue;
                var (target, arguments) = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Resolve(info) : ("", "");
                if (target.Length > 0)
                {
                    if (IsNoise(Path.GetFileNameWithoutExtension(target))) continue;
                    // The same program with other arguments is another app (browser web apps through chrome_proxy.exe, a
                    // launcher's games): only the same target with the same arguments is a duplicate.
                    if (!targets.Add(arguments.Length == 0 ? target : target + "\n" + arguments)) continue;
                    exes.Add(target); // so its App Paths entry doesn't show it again
                    // Shortcut → exe, so Ctrl+K (Auto Quit) knows the program without COM on the UI thread.
                    if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) linkTargets[file] = target;
                }
                var exe = target.Length > 0 ? Path.GetFileNameWithoutExtension(target) : "";
                var keywords = exe.Length > 0 && !title.Contains(exe, StringComparison.OrdinalIgnoreCase) ? exe : "";
                var folder = Path.GetRelativePath(root, Path.GetDirectoryName(file) ?? root);
                entries.Add(new(title, folder == "." ? "Start Menu" : folder, file, keywords));
            }
        }
        // Shortcuts that went away leave the cache with them.
        foreach (var gone in Links.Keys.Where(k => !seen.Contains(k)).ToList()) Links.Remove(gone);

        // App Paths: programs that register a name ("winword", "chrome") without always having a shortcut.
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
            if (key == null) continue;
            foreach (var name in key.GetSubKeyNames())
            {
                using var sub = key.OpenSubKey(name);
                if (sub?.GetValue(null) is not string raw) continue;
                var path = Environment.ExpandEnvironmentVariables(raw.Trim('"'));
                if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path) || !exes.Add(path)) continue;
                // A packaged app's exe (Notepad on Windows 11): the AppsFolder pass below lists it under its real
                // name, and its version info isn't readable here, so it would show again as "Notepad.exe".
                if (path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) continue;
                var exe = Path.GetFileNameWithoutExtension(path);
                if (IsNoise(exe)) continue;
                entries.Add(new(Describe(path, exe), "App Paths", path, exe));
            }
        }

        // Store / packaged apps: AppsFolder entries whose parsing name is an AUMID (Family!App).
        var packaged = store ?? Shell.AppsFolder();
        if (StoreWatched) store = packaged; // kept until the package catalog says something changed
        foreach (var (name, parsing) in packaged)
        {
            if (!parsing.Contains('!') || parsing.Contains('\\') || IsNoise(name)) continue;
            entries.Add(new(name, "Microsoft Store app", Providers.AppsFolderPrefix + parsing, ""));
        }
        return new AppSnapshot(entries, linkTargets);
    }

    /// <summary>A shortcut's target and arguments, through COM only when the file is new or changed.</summary>
    private static (string Target, string Arguments) Resolve(FileInfo info)
    {
        var written = info.LastWriteTimeUtc;
        if (Links.TryGetValue(info.FullName, out var known) && known.Written == written && known.Length == info.Length) return (known.Target, known.Arguments);
        var target = Shell.LinkTarget(info.FullName, out var arguments);
        Links[info.FullName] = (written, info.Length, target, arguments);
        return (target, arguments);
    }

    /// <summary>An App Paths program's name: its file description, else the product name, else the exe's name.</summary>
    private static string Describe(string path, string exe)
    {
        if (Descriptions.TryGetValue(path, out var known)) return known;
        string title = exe;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var described = !string.IsNullOrWhiteSpace(info.FileDescription) ? info.FileDescription : info.ProductName;
            if (!string.IsNullOrWhiteSpace(described) && described.Length <= 60) title = described.Trim();
        }
        catch (FileNotFoundException) { }
        return Descriptions[path] = title;
    }

    internal static bool IsNoise(string name) =>
        name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("unins000", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tests: how many shortcuts are resolved and kept, and whether the Store list is kept.</summary>
    internal static (int Links, bool Store) Cached
    {
        get { lock (Gate) return (Links.Count, store != null); }
    }
}
