// Prefer Existing Tab (ROADMAP 6.24, Raycast's "Prefer existing tabs"): opening a web quicklink first looks for a browser
// window already showing that address, and brings that window to the front instead of opening a new tab. Off by default
// (`windowsQuicklinkPreferExistingTab`, Settings → Quicklinks).
//
// It reads the browsers with the BrowserExtension reader (Extensions/ExtensionBrowser.cs), which is read-only: it never
// selects a tab, clicks or types. So only the tab each window shows counts: UI Automation gives the address of a
// window's active tab only (a background tab's address is in no accessible property), and switching to a background
// tab would mean acting on the browser's tab strip. A match brings its window forward (restored if minimized); no match,
// a private window (InPrivate, Incognito, Private Browsing: never read), a browser that doesn't answer within 1.5 s, or
// none open: the link opens as usual. Nothing is kept: each opening reads afresh on a worker thread.

using System.Windows.Threading;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

internal static class ExistingTab
{
    internal static TimeSpan Limit = TimeSpan.FromMilliseconds(1500);

    /// <summary>Whether opening `link` at `target` should look for an open tab first: the setting on, a web address, and
    /// the default browser or a supported one as its "Open with".</summary>
    public static bool Applies(Quicklink link, string target, SettingsData s) =>
        s.QuicklinkPreferExistingTab && !link.IsFile && IsWeb(target)
        && (string.IsNullOrWhiteSpace(link.OpenWith) || ExtensionBrowser.Supported.ContainsKey(Path.GetFileNameWithoutExtension(link.OpenWith)));

    private static bool IsWeb(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    /// <summary>Looks for the tab on a worker thread, then, on `ui`, brings its window forward or calls `open`.</summary>
    public static void FocusOrOpen(string target, string? openWith, Dispatcher ui, Action open)
    {
        var world = (ExtensionBrowser.World?)ExtensionBrowser.Fake ?? ExtensionBrowser.Real();
        Task.Run(() =>
        {
            ExtensionBrowser.Window? found = null;
            try { found = Find(world, target, openWith, DateTime.UtcNow + Limit); }
            catch (Exception e) when (ExtensionBrowser.IsAutomationFailure(e) || e is ExtensionBrowser.BrowserError) { }
            ui.BeginInvoke(() =>
            {
                if (found != null && ExtensionBrowser.Fake == null && Focus(found.Handle)) return;
                if (found != null && ExtensionBrowser.Fake != null) { LastFocused = found.Handle; return; } // test runs: never touch real windows
                open();
            });
        });
    }

    /// <summary>For the self-test: the fake window the last opening went to.</summary>
    internal static IntPtr LastFocused;

    private static bool Focus(IntPtr hwnd)
    {
        if (!Win32.IsWindow(hwnd) || Win32.IsHungAppWindow(hwnd)) return false;
        if (Win32.IsIconic(hwnd)) Win32.ShowWindow(hwnd, Win32.SW_RESTORE);
        Win32.ForceForeground(hwnd);
        return true;
    }

    /// <summary>The front-most non-private browser window whose shown tab is `target` (pure over the world: the self-test
    /// gives it the fake browsers). With `openWith`, only that browser's windows.</summary>
    internal static ExtensionBrowser.Window? Find(ExtensionBrowser.World world, string target, string? openWith, DateTime deadline)
    {
        if (Key(target) is not { } wanted) return null;
        var exe = string.IsNullOrWhiteSpace(openWith) ? null : Path.GetFileNameWithoutExtension(openWith);
        foreach (var w in world.Windows().OrderBy(w => w.Order))
        {
            if (DateTime.UtcNow > deadline) return null;
            if (exe != null && !w.Process.Equals(exe, StringComparison.OrdinalIgnoreCase)) continue;
            if (ExtensionBrowser.IsPrivateTitle(w.Title)) continue; // known private before reading anything
            if (world.Chrome(w, deadline) is not { } root) continue;
            var scan = ExtensionBrowser.Scan(root, w.Title);
            if (!scan.Private && Key(scan.Url) == wanted) return w;
        }
        return null;
    }

    /// <summary>An address as compared: http and https alike, the host without "www." in lower case, the path without a
    /// trailing slash, the query as is, no fragment. Null for anything that isn't a web address.</summary>
    internal static string? Key(string? url)
    {
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host.Length == 0) return null;
        var host = u.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        var port = u.IsDefaultPort ? "" : ":" + u.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return host + port + u.AbsolutePath.TrimEnd('/') + u.Query;
    }
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: a web quicklink switches to a browser window already showing it (ExistingTab.cs). Off by default.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("windowsQuicklinkPreferExistingTab")]
    public bool QuicklinkPreferExistingTab { get; set; }
}
