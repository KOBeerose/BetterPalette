// Raycast's BrowserExtension API on Windows: the counterpart of macos/Sources/Extensions/ExtensionBrowser.swift,
// answered by the host over the Mac's two requests (bp-overlay.js):
//
//   BP/browserTabs {}                                  → [{id, title, url, active}]
//   BP/browserContent {tabId?, format?, cssSelector?}  → string ("markdown" by default)
//
// Windows has no Apple Events, so the host reads the browser through UI Automation, the accessibility interface screen
// readers use, and nothing else: no remote-debugging port, no browser extension, no injected script, no profile or
// history file. Reading never changes what you see: no tab is switched, no window focused, nothing clicked or typed,
// and no pattern that acts (Select, Invoke, SetValue, SetFocus) is ever called.
//
// - Browsers: Edge, Chrome, Brave, Vivaldi, Arc, Chromium and Firefox (and its forks LibreWolf, Waterfox, Zen). Only a
//   window that's already open is read; a browser is never started. The browser asked is the one whose window the
//   palette was opened over, else the one with the frontmost window (Switch Windows' z-order). Its windows are read
//   front to back.
// - getTabs walks each window's own UI (never inside a page): the tab strip's tab items (title, and the selected one is
//   `active`), the address bar, and what tells a private window apart. What UI Automation gives:
//     - titles of every tab, from the tab's accessible name minus Chromium's status words (" - Audio playing",
//       " - Pinned", " - Part of group …"; English UI);
//     - the URL of each window's active tab only: from the page itself (its document's value) or the address bar.
//       Background tabs' addresses aren't exposed (Chromium and Firefox show them only in a hover card), so their
//       `url` is "" rather than a guess. A browser never has to switch tabs for this.
//   Tab ids are small numbers kept in memory for the app's session (window + the tab item's UI Automation runtime id),
//   so getContent({tabId}) finds the tab again.
// - getContent reads the page shown in the window (the active tab's document; a docked DevTools or side panel is
//   another, smaller document and is passed over):
//     - "text": the browser's own text of the page (TextPattern on the document), else the text of its elements;
//     - "markdown": rebuilt from the page's accessibility tree, reader-style as on the Mac (the main landmark or article
//       when there is one; navigation, footer, aside, forms and controls left out): headings with their level, links
//       with their address, lists, tables, bold, italic and code;
//     - "html": a plain HTML document rebuilt from the same tree (headings, paragraphs, links, lists, tables). UI
//       Automation has no access to the page's source, so this is not the page's own HTML.
//   `cssSelector` is refused with a clear error: there is no DOM here to select in. getContent({tabId}) works for a
//   window's active tab; a background tab gets an error that says why (it would need switching tabs, which this never
//   does).
// - Privacy: only for extensions whose install-time scan found `BrowserExtension` (the "browser" capability in
//   extensions.lock.json, ExtensionHost.Allowed). Private windows (Edge InPrivate, Chrome/Brave Incognito, Firefox
//   Private Browsing, Guest) are never read, recognised by their title or the "InPrivate"/"Incognito" badge in their
//   toolbar; getContent refuses when the window it would read is one. Nothing is cached or logged beyond the method
//   name (the host's request counter): each request reads afresh and keeps nothing but the tab-id numbers.
// - Threads: the reading runs on a worker thread with a time limit (5 s for tabs, 8 s for content); a browser that
//   doesn't answer in time gets an error, and the late answer is dropped. At most two reads run at once.
// - Test runs use a fixed fake world (ExtensionBrowser.Fake.cs: two Edge windows, one InPrivate, and a Chrome) so an
//   extension's real code runs against known tabs and pages; BP_TEST_REAL_BROWSER=1 reads the real browsers instead.

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BetterPalette.Native;

namespace BetterPalette.Extensions;

internal static partial class ExtensionBrowser
{
    internal sealed class BrowserError(string message) : Exception(message);

    /// <summary>Process names (no .exe) of the browsers asked: true for Firefox and its forks.</summary>
    internal static readonly Dictionary<string, bool> Supported = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge"] = false, ["chrome"] = false, ["brave"] = false, ["vivaldi"] = false, ["arc"] = false, ["chromium"] = false,
        ["firefox"] = true, ["librewolf"] = true, ["waterfox"] = true, ["zen"] = true,
    };

    internal const string SupportedNames = "Edge, Chrome, Brave, Vivaldi, Arc or Firefox";

    /// <summary>Time limits; the self-test shortens them.</summary>
    internal static TimeSpan TabsTimeout = TimeSpan.FromSeconds(5), ContentTimeout = TimeSpan.FromSeconds(8);

    internal const int MaxContent = 4_000_000;

    /// <summary>A top-level browser window, front (Order 0) to back.</summary>
    internal sealed record Window(IntPtr Handle, uint Pid, string Process, string ExePath, string App, string Title, int Order);

    /// <summary>One element of a browser's UI or page, as read (or made up by the fake world).</summary>
    internal sealed class UiNode
    {
        /// <summary>The control type without "ControlType.": Document, TabItem, Edit, Text, Hyperlink, List…</summary>
        public string Type = "";
        public string Class = "", Id = "", Name = "", Value = "";
        /// <summary>LocalizedControlType and AriaRole, lower case ("heading", "main", "navigation"…).</summary>
        public string Kind = "", Role = "";
        /// <summary>AriaProperties ("level=2;…").</summary>
        public string Aria = "";
        /// <summary>SelectionItem.IsSelected, when the element has it.</summary>
        public bool? Selected;
        /// <summary>On-screen area in square pixels (0 when it has none).</summary>
        public double Area;
        /// <summary>The UI Automation runtime id, joined: stable for the element's life.</summary>
        public string Key = "";
        public List<UiNode> Children = new();
        /// <summary>The live element (real world) or the fake page (fake world).</summary>
        public object? Native;

        public IEnumerable<UiNode> Descendants()
        {
            foreach (var c in Children)
            {
                yield return c;
                foreach (var d in c.Descendants()) yield return d;
            }
        }
    }

    /// <summary>Where the reading happens: the real browsers through UI Automation, or the fake world.</summary>
    internal abstract class World
    {
        /// <summary>Open windows of supported browsers, front to back.</summary>
        public abstract List<Window> Windows();
        /// <summary>The process of the window the palette was opened over (0 for none).</summary>
        public abstract uint ProcessOf(IntPtr window);
        /// <summary>The window's own UI: pages (Documents) are leaves, never entered. Null if it couldn't be read.</summary>
        public abstract UiNode? Chrome(Window w, DateTime deadline);
        /// <summary>The page's elements under `document` (one of Chrome's leaves).</summary>
        public abstract UiNode? Page(Window w, UiNode document, DateTime deadline);
        /// <summary>The browser's own text of the page (TextPattern), or null when it has none.</summary>
        public abstract string? Text(Window w, UiNode document, DateTime deadline);
    }

    // ---- Requests ----------------------------------------------------------------------------------------------------

    private static int busy;

    /// <summary>Answers BP/browserTabs or BP/browserContent. `source` is the window the palette was opened over; `done`
    /// gets the result or an error once, on a worker thread (or at once for a bad argument).</summary>
    public static void Handle(string method, JsonObject p, IntPtr source, Action<JsonNode?, string?> done)
    {
        bool tabs = method == "BP/browserTabs";
        if (!tabs && ArgumentProblem(p) is { } problem) { done(null, problem); return; }
        var fakeWorld = Fake;
        var world = (World?)fakeWorld ?? new RealWorld();
        if (fakeWorld != null && source == IntPtr.Zero) source = fakeWorld.Source;
        var limit = tabs ? TabsTimeout : ContentTimeout;
        if (Interlocked.Increment(ref busy) > 2)
        {
            Interlocked.Decrement(ref busy);
            done(null, "The browser is still answering an earlier request; try again in a moment");
            return;
        }
        int answered = 0;
        void Answer(JsonNode? result, string? error)
        {
            if (Interlocked.Exchange(ref answered, 1) == 0) done(result, error);
        }
        var deadline = DateTime.UtcNow + limit - TimeSpan.FromMilliseconds(Math.Min(300, limit.TotalMilliseconds / 5));
        Task.Run(() =>
        {
            try
            {
                JsonNode? result = tabs ? Tabs(world, source, deadline) : JsonValue.Create(Content(world, source, p, deadline));
                Answer(result, null);
            }
            catch (BrowserError e) { Answer(null, e.Message); }
            catch (Exception e) when (IsAutomationFailure(e)) { Answer(null, "The browser stopped answering: " + e.Message); }
            finally { Interlocked.Decrement(ref busy); }
        });
        Task.Delay(limit).ContinueWith(_ => Answer(null, FormattableString.Invariant($"The browser didn't answer within {limit.TotalSeconds:0.#} s")), TaskScheduler.Default);
    }

    internal static bool IsAutomationFailure(Exception e) =>
        e is System.Windows.Automation.ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException
            or ArgumentException or TimeoutException or UnauthorizedAccessException;

    /// <summary>getContent's options that can be refused before anything is read.</summary>
    internal static string? ArgumentProblem(JsonObject p)
    {
        var format = Format(p);
        if (format is not ("markdown" or "text" or "html")) return $"Unknown format {format}: use markdown, text or html";
        if (p["cssSelector"] is JsonValue v && v.TryGetValue<string>(out var selector) && selector.Length > 0)
        {
            return "cssSelector isn't supported on Windows: BetterPalette reads the page through UI Automation, which has no CSS to select with. Leave it out to get the whole page";
        }
        return null;
    }

    private static string Format(JsonObject p) => p["format"] is JsonValue v && v.TryGetValue<string>(out var f) && f.Length > 0 ? f : "markdown";

    // ---- getTabs -----------------------------------------------------------------------------------------------------

    internal static JsonArray Tabs(World world, IntPtr source, DateTime deadline)
    {
        var (windows, app) = Pick(world, source);
        var output = new JsonArray();
        int read = 0;
        foreach (var w in windows)
        {
            if (DateTime.UtcNow > deadline) break; // what was read in time
            if (world.Chrome(w, deadline) is not { } root) continue;
            read++;
            var scan = Scan(root, w.Title);
            if (scan.Private || scan.Tabs.Count == 0) continue;
            foreach (var tab in scan.Tabs)
            {
                output.Add(new JsonObject
                {
                    ["id"] = Number(w, tab.Key), ["title"] = tab.Title, ["url"] = tab.Active ? scan.Url : "", ["active"] = tab.Active,
                });
            }
        }
        if (read == 0) throw new BrowserError(DateTime.UtcNow > deadline ? $"{app} didn't answer in time" : $"Couldn't read {app}'s windows");
        return output;
    }

    // ---- getContent --------------------------------------------------------------------------------------------------

    internal static string Content(World world, IntPtr source, JsonObject p, DateTime deadline)
    {
        if (ArgumentProblem(p) is { } problem) throw new BrowserError(problem);
        var format = Format(p);
        Window window;
        WindowScan scan;
        if (p["tabId"] is JsonValue idValue && idValue.TryGetValue<double>(out var number))
        {
            int id = (int)number;
            var entry = Locate(id) ?? throw new BrowserError($"No tab with id {id}");
            window = world.Windows().FirstOrDefault(w => w.Handle == entry.Handle && w.ExePath.Equals(entry.ExePath, StringComparison.OrdinalIgnoreCase))
                     ?? throw new BrowserError("The tab was closed");
            scan = Scan(world.Chrome(window, deadline) ?? throw new BrowserError($"Couldn't read {window.App}'s window"), window.Title);
            if (scan.Private) throw new BrowserError("BetterPalette doesn't read private windows");
            var tab = scan.Tabs.FirstOrDefault(t => t.Key == entry.Key) ?? throw new BrowserError("The tab was closed");
            if (!tab.Active)
            {
                throw new BrowserError($"Tab {id} isn't the one showing in its window. On Windows the page is read from the screen, and BetterPalette never switches tabs: switch to it, or leave tabId out to read the active tab");
            }
        }
        else
        {
            var (windows, _) = Pick(world, source);
            window = windows[0];
            scan = Scan(world.Chrome(window, deadline) ?? throw new BrowserError($"Couldn't read {window.App}'s window"), window.Title);
            if (scan.Private) throw new BrowserError($"The front {window.App} window is private (InPrivate, Incognito or Private Browsing): BetterPalette doesn't read private windows");
        }
        var document = scan.Document ?? throw new BrowserError($"{window.App} shows no page in its front window");
        string text = "";
        for (int attempt = 0; attempt < 2 && text.Length == 0; attempt++)
        {
            // Chromium fills in a page's tree the first time a reader asks: an empty first answer gets one more look.
            if (attempt > 0)
            {
                if (DateTime.UtcNow.AddMilliseconds(600) > deadline) break;
                Thread.Sleep(400);
            }
            if (format == "text" && world.Text(window, document, deadline) is { } own && own.Trim().Length > 0) { text = own; break; }
            if (DateTime.UtcNow > deadline) throw new BrowserError($"{window.App} didn't answer in time");
            if (world.Page(window, document, deadline) is { } page) text = Render(page, format);
        }
        if (text.Trim().Length == 0) throw new BrowserError("The page returned nothing");
        return text.Length > MaxContent ? text[..MaxContent] : text;
    }

    // ---- Which browser -----------------------------------------------------------------------------------------------

    /// <summary>The windows to read: the browser the palette was opened over, else the one with the frontmost window;
    /// all its windows front to back, the one the palette was opened over first.</summary>
    internal static (List<Window> Windows, string App) Pick(World world, IntPtr source)
    {
        var all = world.Windows();
        Window? chosen = all.FirstOrDefault(w => w.Handle == source && source != IntPtr.Zero);
        if (chosen == null && source != IntPtr.Zero && world.ProcessOf(source) is var pid and > 0) chosen = all.FirstOrDefault(w => w.Pid == pid);
        chosen ??= all.OrderBy(w => w.Order).FirstOrDefault();
        if (chosen == null) throw new BrowserError($"No supported browser has a window open ({SupportedNames})");
        var mine = all.Where(w => w.ExePath.Equals(chosen.ExePath, StringComparison.OrdinalIgnoreCase)).OrderBy(w => w.Handle == source ? -1 : w.Order).ToList();
        return (mine, chosen.App);
    }

    // ---- What a window's UI shows (pure) -----------------------------------------------------------------------------

    internal sealed record Tab(string Key, string Title, bool Active);

    internal sealed class WindowScan
    {
        public bool Private;
        public List<Tab> Tabs = new();
        /// <summary>The active tab's address ("" when neither the page nor the address bar gives one).</summary>
        public string Url = "";
        /// <summary>The page shown: the active tab's document.</summary>
        public UiNode? Document;
    }

    [GeneratedRegex(@"(?:[-—–]\s*InPrivate\b.*|\[InPrivate\].*|\bPrivate Browsing\s*|\((?:Incognito|InPrivate|Private|Guest)\)\s*|[-—–]\s*(?:Incognito|Private|Guest)\s*(?:[-—–].*)?)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PrivateTitle();

    [GeneratedRegex(@"^(?:Incognito|InPrivate|InPrivate browsing|Private|Private browsing|Private window|Private with Tor|Guest)(?:\s*\(\d+\))?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PrivateBadge();

    [GeneratedRegex(@"\s+[-—–]\s+(?:Pinned|Crashed|Network error|Audio playing|Audio muted|Muted|Recording|Camera recording|Microphone recording|Camera and microphone recording|Sharing (?:your )?screen|Screen sharing|Bluetooth device connected|Connected to a Bluetooth device|USB device connected|Connected to a USB device|Connected to an HID device|HID device connected|Serial port active|Media casting|Casting|Picture[- ]in[- ]picture|Inactive|Sleeping|Snoozed|Loading|Memory usage - [\d.,]+\s?[KMG]B|Part of unnamed group|Part of group .+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TabStatus();

    /// <summary>A tab's page title from its accessible name: without Chromium's status words.</summary>
    internal static string CleanTabTitle(string name)
    {
        var t = name.Replace("​", "", StringComparison.Ordinal).Trim();
        for (int i = 0; i < 6; i++)
        {
            var next = TabStatus().Replace(t, "").TrimEnd();
            if (next == t) break;
            t = next;
        }
        return t;
    }

    /// <summary>Whether a window's title says it's private (Edge's " - InPrivate - Microsoft Edge", Firefox's "Private
    /// Browsing", Chrome's accessible "(Incognito)").</summary>
    internal static bool IsPrivateTitle(string title) => title.Length > 0 && PrivateTitle().IsMatch(title.Replace("​", "", StringComparison.Ordinal).TrimEnd());

    private static bool IsPrivateBadge(UiNode n) =>
        n.Type is "Button" or "Text" or "Image" or "Pane" or "Group" or "MenuItem" or "SplitButton" && PrivateBadge().IsMatch(n.Name.Trim());

    /// <summary>Reads a window's UI tree: its tabs, the active one's address and page, and whether it's private.</summary>
    internal static WindowScan Scan(UiNode root, string windowTitle)
    {
        var scan = new WindowScan { Private = IsPrivateTitle(windowTitle) || IsPrivateTitle(root.Name) };
        var bar = (UiNode?)null;
        var documents = new List<UiNode>();
        var groups = new List<List<UiNode>>();
        void Walk(UiNode n)
        {
            var tabItems = n.Children.Where(c => c.Type == "TabItem" && c.Class != "TabbedPaneTab").ToList();
            if (tabItems.Count > 0) groups.Add(tabItems);
            foreach (var c in n.Children)
            {
                if (c.Type == "Document") { documents.Add(c); continue; }
                if (IsPrivateBadge(c)) scan.Private = true;
                if (bar == null && BrowserTab.IsAddressBar(new BrowserTab.Node(c.Type, c.Class, c.Id, c.Name))) bar = c;
                Walk(c);
            }
        }
        Walk(root);
        if (scan.Private) return scan;

        // The tab strip: the group holding the tab whose title is the window's, else the biggest (a side panel's own
        // tabs are TabbedPaneTab in Chromium and left out above).
        var pageTitle = BrowserTab.CleanTitle(windowTitle);
        bool Shows(UiNode t) => pageTitle.Length > 0 && CleanTabTitle(t.Name) is { Length: > 0 } name
                                && (pageTitle.Equals(name, StringComparison.Ordinal) || pageTitle.StartsWith(name, StringComparison.Ordinal));
        var strip = groups.FirstOrDefault(g => g.Any(t => t.Selected == true && Shows(t))) ?? groups.FirstOrDefault(g => g.Any(Shows))
                    ?? groups.OrderByDescending(g => g.Count).FirstOrDefault();
        if (strip != null)
        {
            var active = strip.FirstOrDefault(t => t.Selected == true) ?? strip.FirstOrDefault(Shows);
            for (int i = 0; i < strip.Count; i++)
            {
                var t = strip[i];
                scan.Tabs.Add(new Tab(t.Key.Length > 0 ? t.Key : $"{i}:{t.Name}", CleanTabTitle(t.Name), t == active));
            }
        }

        // The page: the biggest document, preferring one titled as the active tab (a docked DevTools or side panel is
        // another, smaller document).
        var activeTitle = scan.Tabs.FirstOrDefault(t => t.Active)?.Title ?? pageTitle;
        var shown = documents.Where(d => d.Area > 0 && !d.Name.StartsWith("DevTools", StringComparison.Ordinal)).ToList();
        if (shown.Count == 0) shown = documents.Where(d => !d.Name.StartsWith("DevTools", StringComparison.Ordinal)).ToList();
        double biggest = shown.Count > 0 ? shown.Max(d => d.Area) : 0;
        scan.Document = shown.Where(d => d.Area >= biggest / 2 && activeTitle.Length > 0 && d.Name == activeTitle).OrderByDescending(d => d.Area).FirstOrDefault()
                        ?? shown.OrderByDescending(d => d.Area).FirstOrDefault();
        scan.Url = PageUrl(scan.Document?.Value) ?? AddressBarUrl(bar?.Value) ?? "";
        return scan;
    }

    /// <summary>A document's value, when it's the page's address.</summary>
    internal static string? PageUrl(string? value) =>
        Uri.TryCreate((value ?? "").Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "file" && !(value ?? "").Any(char.IsWhiteSpace) ? value!.Trim() : null;

    /// <summary>The address bar as a link: a web address (https put back), or an internal page as shown (edge://…).</summary>
    internal static string? AddressBarUrl(string? bar)
    {
        if (BrowserTab.NormalizeUrl(bar) is { } url) return url;
        var t = (bar ?? "").Trim();
        return t.Length > 0 && !t.Any(char.IsWhiteSpace) && t.Contains(':', StringComparison.Ordinal) && Uri.TryCreate(t, UriKind.Absolute, out var u)
               && u.Scheme is "edge" or "chrome" or "brave" or "vivaldi" or "about" or "file" or "arc" ? t : null;
    }

    // ---- Session tab ids (in memory only) ----------------------------------------------------------------------------

    private static readonly Dictionary<string, int> ids = new();
    private static readonly Dictionary<int, (string ExePath, IntPtr Handle, string Key)> keys = new();
    private static readonly object idLock = new();

    internal static int Number(Window w, string key)
    {
        lock (idLock)
        {
            var k = $"{w.ExePath.ToLowerInvariant()}|{w.Handle.ToInt64()}|{key}";
            if (ids.TryGetValue(k, out var n)) return n;
            n = ids.Count + 1;
            ids[k] = n;
            keys[n] = (w.ExePath, w.Handle, key);
            return n;
        }
    }

    private static (string ExePath, IntPtr Handle, string Key)? Locate(int id)
    {
        lock (idLock) return keys.TryGetValue(id, out var e) ? e : null;
    }

    // ---- The real browsers -------------------------------------------------------------------------------------------

    internal static List<Window> RealWindows() =>
        SwitchWindows.Enumerate()
            .Where(w => !w.UnresolvedFrame && Supported.ContainsKey(Path.GetFileNameWithoutExtension(w.ExePath)))
            .OrderBy(w => w.Order)
            .Select(w => new Window(w.Handle, w.ProcessId, Path.GetFileNameWithoutExtension(w.ExePath), w.ExePath, w.App, w.Title, w.Order))
            .ToList();

    /// <summary>The real browsers, also in test runs (--verify-live reads them read-only).</summary>
    internal static World Real() => new RealWorld();

    private sealed class RealWorld : World
    {
        public override List<Window> Windows() => RealWindows();

        public override uint ProcessOf(IntPtr window)
        {
            if (window == IntPtr.Zero || !Win32.IsWindow(window)) return 0;
            Win32.GetWindowThreadProcessId(window, out uint pid);
            return pid;
        }

        public override UiNode? Chrome(Window w, DateTime deadline) => BrowserAutomation.Chrome(w.Handle, deadline);
        public override UiNode? Page(Window w, UiNode document, DateTime deadline) => BrowserAutomation.Page(document, deadline);
        public override string? Text(Window w, UiNode document, DateTime deadline) => BrowserAutomation.Text(document);
    }
}
