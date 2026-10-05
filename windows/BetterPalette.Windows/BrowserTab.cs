// The address of the tab in a browser window, for "Create Quicklink from Browser Tab" (ROADMAP 5.9).
// Read with UI Automation and nothing else: the address bar's value is read, never set, the window is never focused,
// clicked or typed into, and no browser extension, debugging port or history file is involved.
//   Chromium (Chrome, Edge, Brave, Vivaldi): the Edit of class "OmniboxViewViews".
//   Firefox (and its forks): the Edit with AutomationId "urlbar-input".
// The walk is breadth-first from the window, never goes into the page itself (a Document), and stops after a few
// hundred elements or when its time is up; it runs on a worker thread, since a busy browser can make UIA slow.
// Browsers hide "https://" in the bar, so a bare host gets it back (http for localhost and private addresses).

using System.Text.RegularExpressions;
using System.Windows.Automation;
using BetterPalette.Native;

namespace BetterPalette;

internal static partial class BrowserTab
{
    private static readonly HashSet<string> Chromium = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "brave", "vivaldi", "chromium" };
    private static readonly HashSet<string> Gecko = new(StringComparer.OrdinalIgnoreCase) { "firefox", "librewolf", "waterfox", "zen" };

    /// <summary>What the walk knows about an element.</summary>
    internal readonly record struct Node(string ControlType, string ClassName, string AutomationId, string Name);

    public static bool IsBrowser(string? process) => process != null && (Chromium.Contains(process) || Gecko.Contains(process));

    /// <summary>The process name (no .exe) of the window's app, or null.</summary>
    public static string? ProcessOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return null;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        return Processes.ImagePath(pid) is { } path ? Path.GetFileNameWithoutExtension(path) : null;
    }

    internal static bool IsAddressBar(Node n) =>
        n.ControlType == "Edit" && (n.ClassName == "OmniboxViewViews" || n.AutomationId == "urlbar-input"
            || n.Name.StartsWith("Address and search bar", StringComparison.OrdinalIgnoreCase));

    /// <summary>Breadth-first from `root` to the address bar: pages (Document) are never entered, at most `budget` elements
    /// are looked at, `expired` stops it.</summary>
    internal static T? FindAddressBar<T>(T root, Func<T, IEnumerable<T>> children, Func<T, Node> describe, int budget = 500, int maxDepth = 14, Func<bool>? expired = null) where T : class
    {
        var level = new List<T> { root };
        for (int depth = 0; depth < maxDepth && level.Count > 0; depth++)
        {
            var next = new List<T>();
            foreach (var parent in level)
            {
                foreach (var child in children(parent))
                {
                    if (budget-- <= 0 || expired?.Invoke() == true) return null;
                    var node = describe(child);
                    if (IsAddressBar(node)) return child;
                    if (node.ControlType != "Document") next.Add(child);
                }
            }
            level = next;
        }
        return null;
    }

    /// <summary>What's in the address bar as a link, or null when it isn't one (a search being typed, a new tab, an internal page).</summary>
    public static string? NormalizeUrl(string? addressBar)
    {
        var t = (addressBar ?? "").Trim();
        if (t.Length == 0 || t.Length > 4000 || t.Any(char.IsWhiteSpace)) return null;
        if (t.Contains("://", StringComparison.Ordinal))
        {
            return Uri.TryCreate(t, UriKind.Absolute, out var full) && full.Scheme is "http" or "https" && full.Host.Length > 0 ? t : null;
        }
        if (t.Contains(':') && !char.IsDigit(t[(t.IndexOf(':') + 1)..].FirstOrDefault('x'))) return null; // about:blank, chrome:…, mailto:…
        var host = t.Split('/', '?', '#')[0];
        var name = host.Split(':')[0];
        bool local = name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || name.StartsWith("127.", StringComparison.Ordinal)
                     || name.StartsWith("192.168.", StringComparison.Ordinal) || name.StartsWith("10.", StringComparison.Ordinal) || name.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        if (!local && (!name.Contains('.') || name.StartsWith('.') || name.EndsWith('.'))) return null;
        var url = (local ? "http://" : "https://") + t;
        return Uri.TryCreate(url, UriKind.Absolute, out _) ? url : null;
    }

    [GeneratedRegex(@"\s+[-—–]\s+(?:(?:Personal|Work|InPrivate|Profile \d+)\s+[-—–]\s+)?(?:Microsoft Edge|Google Chrome|Chromium|Brave|Vivaldi|Mozilla Firefox(?: Private Browsing)?|LibreWolf|Waterfox|Zen Browser)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex BrowserSuffix();

    [GeneratedRegex(@"\s+and \d+ more pages?$", RegexOptions.CultureInvariant)]
    private static partial Regex MorePages();

    /// <summary>The page's title from the window's: without " - Google Chrome", " — Mozilla Firefox", " - Personal - Microsoft Edge".</summary>
    public static string CleanTitle(string? windowTitle)
    {
        var t = (windowTitle ?? "").Replace("​", "", StringComparison.Ordinal).Trim(); // Edge writes "Microsoft​ Edge" with a zero-width space
        t = BrowserSuffix().Replace(t, "");
        t = MorePages().Replace(t, "");
        return t.Trim();
    }

    /// <summary>A name for a link when the page has no title: its host without "www.".</summary>
    public static string HostName(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host) : url;

    /// <summary>The front tab of the browser window `hwnd`: its link and title, or null. Worker thread; gives up at `deadline`.</summary>
    public static (string Url, string Title)? Read(IntPtr hwnd, DateTime deadline)
    {
        try
        {
            var cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.NameProperty);
            IEnumerable<AutomationElement> Children(AutomationElement e)
            {
                try
                {
                    using (cache.Activate()) return e.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().ToList(); // one call per level, properties included
                }
                catch (Exception x) when (x is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException) { return Array.Empty<AutomationElement>(); }
            }
            static Node Describe(AutomationElement e)
            {
                var c = e.Cached;
                return new Node(c.ControlType.ProgrammaticName.Replace("ControlType.", "", StringComparison.Ordinal), c.ClassName ?? "", c.AutomationId ?? "", c.Name ?? "");
            }
            var root = AutomationElement.FromHandle(hwnd);
            var bar = FindAddressBar(root, Children, Describe, expired: () => DateTime.UtcNow > deadline);
            if (bar == null || !bar.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) || pattern is not ValuePattern value) return null;
            if (NormalizeUrl(value.Current.Value) is not { } url) return null;
            var title = CleanTitle(Processes.WindowTitle(hwnd));
            return (url, title.Length > 0 ? title : HostName(url));
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            return null;
        }
    }
}
