// Uninstall an app (Ctrl+K → Uninstall… on an app): the Windows side of macos/Sources/Uninstaller.swift (PARITY item 19).
//
// - The program itself is removed by its own uninstaller: the UninstallString of its entry under the registry's
//   Uninstall keys (HKLM, HKLM\WOW6432Node, HKCU), run after you confirm. MSI entries run `msiexec /X{product}`.
//   Store apps go to Settings → Apps → Installed apps (ms-settings:appsfeatures): Windows uninstalls those.
// - Leftovers (folders named after the app in AppData, LocalAppData, ProgramData) are listed with their sizes, as the
//   Mac lists ~/Library's; the checked ones go to the Recycle Bin (IFileOperation with FOFX_RECYCLEONDELETE, and a
//   warning from Windows if something can't be recycled). Nothing is ever deleted outright by BetterPalette.
// - Finding the entry for an app (install folder, icon, uninstaller next to the exe, then the name) and splitting an
//   unquoted UninstallString follow Wox: .examples/wox/wox.core/plugin/system/app/app_uninstall.go:63-260 (GPL-3.0,
//   private use; see THIRD_PARTY.md).

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using BetterPalette.Native;
using Microsoft.Win32;

namespace BetterPalette;

internal sealed record UninstallEntry(string DisplayName, string UninstallString, string InstallLocation = "", string DisplayIcon = "",
    string KeyName = "", string Publisher = "", bool NoRemove = false, bool WindowsInstaller = false);

/// <summary>A leftover folder or file: its size once measured (-1 until then), and whether it goes to the Recycle Bin.</summary>
internal sealed class LeftoverItem
{
    public string Path { get; init; } = "";
    public long Size { get; set; } = -1;
    public bool Checked { get; set; } = true;
}

internal static partial class Uninstaller
{
    // ---- Pure: parsing and matching (ported from Wox) ------------------------------------------------

    /// <summary>"\"C:\Program Files\Foo\unins000.exe\" /SILENT" or an unquoted path with spaces → (file, arguments).</summary>
    public static (string File, string Arguments) Split(string command)
    {
        command = command.Trim();
        if (command.Length == 0) return ("", "");
        if (command[0] == '"')
        {
            int end = command.IndexOf('"', 1);
            if (end > 0) return (command[1..end], command[(end + 1)..].Trim());
        }
        // Unquoted values often have spaces (C:\Program Files\Foo\unins000.exe): cut after the last executable
        // extension that ends a word, not at the first space.
        var lower = command.ToLowerInvariant();
        int best = -1;
        foreach (var ext in new[] { ".exe", ".bat", ".cmd", ".com", ".msi" })
        {
            for (int from = 0; ;)
            {
                int at = lower.IndexOf(ext, from, StringComparison.Ordinal);
                if (at < 0) break;
                int end = at + ext.Length;
                if (end == command.Length || command[end] is ' ' or '\t') best = Math.Max(best, end);
                from = at + 1;
            }
        }
        if (best >= 0) return (command[..best], command[best..].Trim());
        int space = command.IndexOf(' ');
        return space >= 0 ? (command[..space], command[(space + 1)..].Trim()) : (command, "");
    }

    [GeneratedRegex(@"\{[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\}", RegexOptions.IgnoreCase)]
    private static partial Regex ProductCode();

    /// <summary>An MSI entry ("MsiExec.exe /I{…}" opens the repair dialog) becomes "msiexec.exe /X{…}", which removes it.</summary>
    public static (string File, string Arguments) RewriteMsi(string file, string arguments, bool windowsInstaller, string keyName)
    {
        var code = ProductCode().Match(arguments) is { Success: true } m ? m.Value : ProductCode().Match(keyName) is { Success: true } k ? k.Value : "";
        var name = System.IO.Path.GetFileName(file.Trim());
        bool msiexec = name.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("msiexec", StringComparison.OrdinalIgnoreCase);
        if (code.Length == 0 || (!windowsInstaller && !msiexec)) return (file, arguments);
        return ("msiexec.exe", "/X" + code.ToUpperInvariant());
    }

    /// <summary>What to run for an entry: (file, arguments), environment variables expanded.</summary>
    public static (string File, string Arguments) Command(UninstallEntry e)
    {
        var (file, args) = Split(Environment.ExpandEnvironmentVariables(e.UninstallString));
        return RewriteMsi(file, args, e.WindowsInstaller, e.KeyName);
    }

    [GeneratedRegex(@"[\s\-_.]*v?\d+(?:\.\d+){1,3}\b.*$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionSuffix();

    [GeneratedRegex(@"\s*\((?:x64|x86|64-bit|32-bit|user|machine)\)", RegexOptions.IgnoreCase)]
    private static partial Regex ArchSuffix();

    /// <summary>"Foo App 2.4.1 (x64)" → "foo app": names compare without versions and architectures.</summary>
    public static string NormalizeName(string name)
    {
        var n = ArchSuffix().Replace(name.Trim().ToLowerInvariant(), "").Replace("version", " ", StringComparison.Ordinal);
        n = VersionSuffix().Replace(n, "");
        return string.Join(' ', n.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Canonical(string path)
    {
        path = path.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
        return path.ToLowerInvariant();
    }

    private static string StripIconIndex(string icon)
    {
        icon = icon.Trim().Trim('"');
        int comma = icon.LastIndexOf(',');
        if (comma > 0 && int.TryParse(icon[(comma + 1)..].Trim(), out _)) icon = icon[..comma].Trim().Trim('"');
        return Canonical(icon);
    }

    private static bool Under(string file, string folder) => folder.Length > 0 && (file == folder || file.StartsWith(folder + "\\", StringComparison.Ordinal));

    private static string Parent(string path) { int i = path.LastIndexOf('\\'); return i > 0 ? path[..i] : ""; }

    /// <summary>How well an entry fits the app: inside its install folder 100, its icon 90, uninstaller next to the
    /// exe 80, the same name 40 (Wox's weights).</summary>
    public static int Score(UninstallEntry e, string normalizedName, IEnumerable<string> targets)
    {
        int score = 0;
        var location = Canonical(Environment.ExpandEnvironmentVariables(e.InstallLocation));
        var icon = StripIconIndex(Environment.ExpandEnvironmentVariables(e.DisplayIcon));
        var uninstallerDir = Parent(Canonical(Split(Environment.ExpandEnvironmentVariables(e.UninstallString)).File));
        foreach (var raw in targets)
        {
            var t = Canonical(raw);
            if (t.Length == 0) continue;
            if (location.Length > 0 && Under(t, location)) score += 100;
            if (icon.Length > 0 && icon == t) score += 90;
            if (uninstallerDir.Length > 0 && uninstallerDir == Parent(t)) score += 80;
        }
        // The name alone is weak (40). With a path match as well it outweighs any path-only match: products of one
        // launcher share its exe and its uninstaller (League of Legends and Riot Client both run RiotClientServices.exe),
        // and only the name says which entry is this app's.
        if (normalizedName.Length > 0 && normalizedName == NormalizeName(e.DisplayName)) score += score > 0 ? 400 : 40;
        return score;
    }

    /// <summary>The entry for an app: the best path match (≥ 80), or a name match that's the only one of its score.</summary>
    public static UninstallEntry? Find(string appName, IEnumerable<string> targets, IEnumerable<UninstallEntry> entries)
    {
        var name = NormalizeName(appName);
        var list = targets.Where(t => t.Length > 0).ToList();
        UninstallEntry? best = null;
        int bestScore = 0, ties = 0;
        foreach (var e in entries)
        {
            if (e.NoRemove || e.UninstallString.Trim().Length == 0) continue;
            int s = Score(e, name, list);
            if (s <= 0) continue;
            if (s > bestScore) { best = e; bestScore = s; ties = 1; }
            else if (s == bestScore) ties++;
        }
        if (best == null) return null;
        return bestScore >= 80 || (ties == 1 && bestScore >= 40) ? best : null;
    }

    // ---- Leftovers --------------------------------------------------------------------------------------

    /// <summary>Folder names too generic to stand for one app (an exe called Update.exe is Squirrel's, not the app).</summary>
    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "google", "mozilla", "apple", "adobe", "packages", "programs", "temp", "tmp", "common files", "cache", "caches",
        "update", "updater", "setup", "install", "installer", "launcher", "app", "apps", "bin", "client", "main", "data", "local", "roaming",
        "crashpad", "crashdumps", "logs", "betterpalette", "nvidia", "intel", "amd", "package cache", "squirrel", "electron", "java", "python",
    };

    /// <summary>"Google LLC" → "Google": the publisher as vendors name their AppData folder.</summary>
    public static string PublisherFolder(string publisher)
    {
        var p = publisher.Trim().TrimEnd('.');
        foreach (var suffix in new[] { ", Inc", " Inc", " LLC", " Ltd", " Limited", " GmbH", " Corporation", " Corp", " Co", " S.A", " AB", " B.V", " Pty" })
        {
            if (p.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) p = p[..^suffix.Length].TrimEnd(',', ' ', '.');
        }
        return p;
    }

    /// <summary>Where an app's leftovers would be: each name (and publisher\name) under each root. Names too short,
    /// too generic or containing path characters are skipped, so nothing above an app's own folder is ever listed.</summary>
    public static List<string> Candidates(IEnumerable<string> names, string publisher, IEnumerable<string> roots)
    {
        static bool Safe(string n) => n.Length >= 3 && !Generic.Contains(n) && n.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0 && n.Trim('.').Length > 0;
        var clean = names.Select(n => n.Trim()).Where(Safe).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var vendor = PublisherFolder(publisher);
        var output = new List<string>();
        foreach (var root in roots.Where(r => r.Length > 0))
        {
            foreach (var n in clean)
            {
                output.Add(System.IO.Path.Combine(root, n));
                if (vendor.Length >= 2 && !vendor.Equals(n, StringComparison.OrdinalIgnoreCase) && vendor.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0)
                    output.Add(System.IO.Path.Combine(root, vendor, n));
            }
        }
        return output.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The per-user and per-machine data roots (the Mac's ~/Library folders).</summary>
    public static string[] Roots() =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    ];

    /// <summary>The leftovers that exist. A folder holding the uninstaller itself starts unchecked: it must run first.</summary>
    public static List<LeftoverItem> Leftovers(string appName, string exePath, UninstallEntry? entry)
    {
        var names = new List<string> { appName, System.IO.Path.GetFileNameWithoutExtension(exePath) };
        if (entry != null) names.Add(NormalizeName(entry.DisplayName) is { Length: > 0 } n ? CultureCase(entry.DisplayName, n) : entry.DisplayName);
        var uninstaller = entry == null ? "" : Canonical(Command(entry).File);
        var ours = Canonical(Settings.LocalDirectory);
        var oursRoaming = Canonical(Settings.Directory);
        return Candidates(names, entry?.Publisher ?? "", Roots())
            .Where(p => Directory.Exists(p) || File.Exists(p))
            .Where(p => { var c = Canonical(p); return !Under(ours, c) && !Under(oursRoaming, c) && !Under(c, ours); })
            .Select(p => new LeftoverItem { Path = p, Checked = uninstaller.Length == 0 || !Under(uninstaller, Canonical(p)) })
            .ToList();
    }

    /// <summary>The display name with its version cut, in its own capitals ("Foo App 2.1" → "Foo App").</summary>
    private static string CultureCase(string display, string normalized) =>
        display.Trim().Length >= normalized.Length && display.Trim()[..normalized.Length].Equals(normalized, StringComparison.OrdinalIgnoreCase) ? display.Trim()[..normalized.Length] : display;

    /// <summary>Bytes on disk (files only; unreadable ones are skipped). Background thread.</summary>
    public static long Size(string path)
    {
        try
        {
            if (File.Exists(path)) return new FileInfo(path).Length;
            if (!Directory.Exists(path)) return 0;
            return new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 })
                .Sum(f => { try { return f.Length; } catch (IOException) { return 0L; } });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    // ---- The registry, the uninstaller, the Recycle Bin --------------------------------------------------

    /// <summary>Every entry with a name under the Uninstall keys (both views, both hives). Reads only.</summary>
    public static List<UninstallEntry> Entries()
    {
        var output = new List<UninstallEntry>();
        foreach (var (hive, path) in new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        })
        {
            try
            {
                using var root = hive.OpenSubKey(path);
                if (root == null) continue;
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    if (k?.GetValue("DisplayName") is not string display || display.Trim().Length == 0) continue;
                    string S(string v) => k.GetValue(v) as string ?? "";
                    bool B(string v) => k.GetValue(v) switch { int i => i != 0, string s => s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase), _ => false };
                    output.Add(new UninstallEntry(display, S("UninstallString"), S("InstallLocation"), S("DisplayIcon"), name, S("Publisher"), B("NoRemove"), B("WindowsInstaller")));
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return output;
    }

    /// <summary>Never offered for BetterPalette itself or Windows' own programs.</summary>
    public static bool CanUninstall(string exePath)
    {
        if (exePath.Length == 0) return true; // a shortcut whose target we don't know: the registry decides
        var exe = Canonical(exePath);
        var windows = Canonical(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        var self = Canonical(Environment.ProcessPath ?? "");
        return !Under(exe, windows) && exe != self && !Under(exe, Parent(self));
    }

    /// <summary>Starts the app's own uninstaller (Windows asks for elevation when it needs it). Returns a problem or null.</summary>
    public static string? Run(UninstallEntry entry)
    {
        var (file, args) = Command(entry);
        if (file.Length == 0) return $"{entry.DisplayName} has no uninstaller";
        try
        {
            Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return e.NativeErrorCode == 1223 ? null : $"Couldn't start the uninstaller: {e.Message}"; // 1223: UAC cancelled
        }
        catch (InvalidOperationException e) { return $"Couldn't start the uninstaller: {e.Message}"; }
    }

    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr hwnd);
        void ApplyPropertiesToItem(IntPtr item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IntPtr item, [MarshalAs(UnmanagedType.LPWStr)] string newName, IntPtr sink);
        void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        void MoveItem(IntPtr item, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? newName, IntPtr sink);
        void MoveItems(IntPtr items, IntPtr destination);
        void CopyItem(IntPtr item, IntPtr destination, [MarshalAs(UnmanagedType.LPWStr)] string? copyName, IntPtr sink);
        void CopyItems(IntPtr items, IntPtr destination);
        void DeleteItem(Shell.IShellItem item, IntPtr sink);
        void DeleteItems(IntPtr items);
        void NewItem(IntPtr destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IntPtr sink);
        void PerformOperations();
        [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
    }

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation { }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out Shell.IShellItem item);

    // FOF_NOCONFIRMATION (asked already) | FOF_ALLOWUNDO | FOF_WANTNUKEWARNING (Windows warns before anything would be
    // destroyed instead of recycled) | FOFX_RECYCLEONDELETE.
    private const uint RecycleFlags = 0x10 | 0x40 | 0x4000 | 0x80000;

    /// <summary>Moves `paths` to the Recycle Bin on an STA thread, as Explorer's Delete does. `done` gets how many went
    /// and a problem (or null) on that thread; marshal it back yourself.</summary>
    public static void Recycle(IReadOnlyList<string> paths, IntPtr owner, Action<int, string?> done)
    {
        var thread = new Thread(() =>
        {
            int queued = 0;
            string? problem = null;
            object? op = null;
            try
            {
                op = new FileOperation();
                var files = (IFileOperation)op;
                files.SetOperationFlags(RecycleFlags);
                if (owner != IntPtr.Zero) files.SetOwnerWindow(owner);
                var iid = typeof(Shell.IShellItem).GUID;
                foreach (var p in paths)
                {
                    if (!File.Exists(p) && !Directory.Exists(p)) continue;
                    SHCreateItemFromParsingName(p, IntPtr.Zero, ref iid, out var item);
                    files.DeleteItem(item, IntPtr.Zero);
                    Marshal.ReleaseComObject(item);
                    queued++;
                }
                if (queued > 0) files.PerformOperations();
                if (queued > 0 && files.GetAnyOperationsAborted()) problem = "Stopped before everything was moved";
            }
            catch (COMException e) { problem = (uint)e.HResult == 0x800704C7 ? "Cancelled" : $"Couldn't move everything to the Recycle Bin ({e.Message})"; }
            catch (Exception e) when (e is UnauthorizedAccessException or ArgumentException or InvalidCastException) { problem = $"Couldn't move everything to the Recycle Bin ({e.Message})"; }
            finally { if (op != null) Marshal.ReleaseComObject(op); }
            int left = paths.Count(p => File.Exists(p) || Directory.Exists(p));
            done(Math.Max(0, queued - left), problem);
        })
        { IsBackground = true, Name = "BetterPalette recycle" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
}
