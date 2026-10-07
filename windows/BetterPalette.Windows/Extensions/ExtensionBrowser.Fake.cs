// The browsers test runs read instead of real ones (ExtensionBrowser.Fake), shaped like what UI Automation shows of
// Chromium: a window whose own UI holds a tab strip (Tab › TabItem, the selected one IsSelected), an address bar
// (OmniboxViewViews), a profile button, a side panel with its own tabs and page, and the page itself, a Document with
// a docked DevTools beside it. Windows, front to back:
//   201  Edge, three tabs (one playing audio, one pinned), the page "BetterPalette Test Page"
//   202  Edge InPrivate (its title says so)
//   301  Chrome, one tab on localhost, a page with no TextPattern
//   203  Edge InPrivate (only its toolbar badge says so)
//   204  Edge, one tab whose selection isn't exposed, an address bar only
//   302  Chrome Incognito (its accessible name says so)
// `Source` stands for the window the palette was opened over; `Delay` makes every window slow to read.

namespace BetterPalette.Extensions;

internal static partial class ExtensionBrowser
{
    private static FakeWorld? fake;

    /// <summary>Test runs: the fake browsers (unless BP_TEST_REAL_BROWSER is set). ResetFake() starts them over.</summary>
    internal static FakeWorld? Fake => Settings.IsTestRun && Environment.GetEnvironmentVariable("BP_TEST_REAL_BROWSER") == null ? fake ??= new FakeWorld() : null;
    internal static void ResetFake() => fake = null;

    internal static UiNode N(string type, string name = "", string kind = "", string cls = "", string value = "", string aria = "", bool? selected = null,
        double area = 0, string key = "", params UiNode[] children)
    {
        var n = new UiNode { Type = type, Name = name, Kind = kind, Role = kind is "main" or "navigation" or "heading" ? kind : kind == "content information" ? "contentinfo" : "", Class = cls, Value = value, Aria = aria, Selected = selected, Area = area, Key = key };
        n.Children.AddRange(children);
        return n;
    }

    internal sealed class FakeWorld : World
    {
        private const string Edge = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Chrome_ = @"C:\Program Files\Google\Chrome\Application\chrome.exe";

        /// <summary>The window the palette was "opened over" (IntPtr.Zero: none).</summary>
        public IntPtr Source;
        /// <summary>Milliseconds each window takes to read.</summary>
        public int Delay;
        /// <summary>How many times a window or page was read (every request reads afresh).</summary>
        public int Reads;

        public readonly List<(Window Window, UiNode Chrome, string? Text)> All = new();

        public FakeWorld()
        {
            var testPage = N("Document", "BetterPalette Test Page", "document", children: new[]
            {
                N("Group", "", "navigation", children: N("Hyperlink", "Home", "link", value: "https://example.com/", children: N("Text", "Home", "text"))),
                N("Group", "", "main", children: new[]
                {
                    N("Text", "BetterPalette Test Page", "heading", aria: "level=1", children: N("Text", "BetterPalette Test Page", "text")),
                    N("Group", "", "paragraph", children: new[] { N("Text", "Hello from the ", "text"), N("Group", "", "strong", children: N("Text", "test page", "text")), N("Text", ".", "text") }),
                    N("Text", "Links", "heading", aria: "level=2"),
                    N("List", "", "list", children: new[]
                    {
                        N("ListItem", "", "list item", children: N("Text", "one", "text")),
                        N("ListItem", "", "list item", children: N("Hyperlink", "two", "link", value: "https://example.org/two", children: N("Text", "two", "text"))),
                    }),
                    N("Table", "", "table", children: new[]
                    {
                        N("DataItem", "", "row", children: new[] { N("HeaderItem", "Key", "column header", children: N("Text", "Key", "text")), N("HeaderItem", "Value", "column header", children: N("Text", "Value", "text")) }),
                        N("DataItem", "", "row", children: new[] { N("DataItem", "a", "cell", children: N("Text", "a", "text")), N("DataItem", "1", "cell", children: N("Text", "1", "text")) }),
                    }),
                    N("Button", "Subscribe", "button"),
                }),
                N("Group", "", "content information", children: N("Text", "Footer text", "text")),
            });
            var chromePage = N("Document", "Chrome Page", "document", children: new[]
            {
                N("Text", "Chrome Page", "heading", aria: "level=1"),
                N("Group", "", "paragraph", children: N("Text", "From Chrome.", "text")),
            });
            UiNode Page(string title, string url, UiNode? tree, double area = 1200 * 800)
            {
                var doc = N("Document", title, "document", value: url, area: area);
                doc.Native = tree ?? N("Document", title, "document", children: N("Text", "Private text", "text"));
                return doc;
            }
            UiNode Window(string title, UiNode strip, UiNode toolbar, params UiNode[] rest) =>
                N("Window", title, "window", cls: "Chrome_WidgetWin_1", children: N("Pane", "", "pane", cls: "BrowserView", children: new[] { N("Pane", "", "pane", cls: "TopContainerView", children: new[] { strip, toolbar }) }.Concat(rest).ToArray()));
            UiNode Strip(params UiNode[] tabs) => N("Tab", "Tab bar", "tab list", cls: "TabStrip", children: tabs.Append(N("Button", "New Tab", "button")).ToArray());
            UiNode Tab(string name, bool? selected, string key) => N("TabItem", name, "tab", cls: "Tab", selected: selected, key: key);
            UiNode Toolbar(string bar, string profile) => N("ToolBar", "App bar", "tool bar", cls: "ToolbarView", children: new[]
            {
                N("Button", "Back", "button"), N("Edit", "Address and search bar", "edit", cls: "OmniboxViewViews", value: bar), N("Button", profile, "button", cls: "AvatarToolbarButton"),
            });
            const string Ms = "Microsoft\u200B Edge";

            Add(new Window((IntPtr)201, 11, "msedge", Edge, "Microsoft Edge", $"BetterPalette Test Page - Personal - {Ms}", 0),
                Window($"BetterPalette Test Page - Personal - {Ms}",
                    Strip(Tab("BetterPalette Test Page", true, "42.1"), Tab("Second Tab - Audio playing", false, "42.2"), Tab("Pinned Page - Pinned", false, "42.3")),
                    Toolbar("example.com/bp-test", "Personal"),
                    N("Pane", "", "pane", cls: "SidePanel", children: new[]
                    {
                        N("Tab", "", "tab list", children: new[] { N("TabItem", "Favorites", "tab", cls: "TabbedPaneTab", selected: true, key: "42.8"), N("TabItem", "History", "tab", cls: "TabbedPaneTab", selected: false, key: "42.9") }),
                        Page("Favorites", "edge://favorites/", null, 300 * 800),
                    }),
                    N("Pane", "", "pane", cls: "ContentsWebView", children: Page("BetterPalette Test Page", "https://example.com/bp-test", testPage)),
                    N("Pane", "", "pane", cls: "DevToolsWebView", children: Page("DevTools - example.com/bp-test", "devtools://devtools/bundled/inspector.html", null, 1200 * 300))),
                "BetterPalette Test Page\nHello from the test page.");
            Add(new Window((IntPtr)202, 11, "msedge", Edge, "Microsoft Edge", $"Secret Page - InPrivate - {Ms}", 1),
                Window($"Secret Page - InPrivate - {Ms}", Strip(Tab("Secret Page", true, "43.1")), Toolbar("secret.example.com", "InPrivate"),
                    N("Pane", "", "pane", cls: "ContentsWebView", children: Page("Secret Page", "https://secret.example.com/", null))),
                "Private text");
            Add(new Window((IntPtr)301, 21, "chrome", Chrome_, "Google Chrome", "Chrome Page - Google Chrome", 2),
                Window("Chrome Page - Google Chrome", Strip(Tab("Chrome Page", true, "7.1")), Toolbar("localhost:3000/x", "Kobe"),
                    N("Pane", "", "pane", cls: "ContentsWebView", children: Page("Chrome Page", "", chromePage))),
                null);
            Add(new Window((IntPtr)203, 11, "msedge", Edge, "Microsoft Edge", $"Other Secret - {Ms}", 3),
                Window($"Other Secret - {Ms}", Strip(Tab("Other Secret", true, "44.1")), Toolbar("other.example.com", "InPrivate"),
                    N("Pane", "", "pane", cls: "ContentsWebView", children: Page("Other Secret", "https://other.example.com/", null))),
                "Private text");
            Add(new Window((IntPtr)204, 11, "msedge", Edge, "Microsoft Edge", $"Background Window Page - Work - {Ms}", 4),
                Window($"Background Window Page - Work - {Ms}", Strip(Tab("Background Window Page", null, "45.1")), Toolbar("github.com/kobe", "Work"),
                    N("Pane", "", "pane", cls: "ContentsWebView", children: Page("Background Window Page", "", null))),
                "Background window text");
            var incognito = Window("Incognito Page - Google Chrome (Incognito)", Strip(Tab("Incognito Page", true, "8.1")), Toolbar("incognito.example.com", "Kobe"),
                N("Pane", "", "pane", cls: "ContentsWebView", children: Page("Incognito Page", "https://incognito.example.com/", null)));
            Add(new Window((IntPtr)302, 21, "chrome", Chrome_, "Google Chrome", "Incognito Page - Google Chrome", 5), incognito, "Private text");
        }

        private void Add(Window w, UiNode chrome, string? text) => All.Add((w, chrome, text));

        public override List<Window> Windows() => All.Select(a => a.Window).OrderBy(w => w.Order).ToList();

        public override uint ProcessOf(IntPtr window) => All.FirstOrDefault(a => a.Window.Handle == window).Window?.Pid ?? (window == (IntPtr)999 ? 77u : 0u);

        public override UiNode? Chrome(Window w, DateTime deadline)
        {
            Interlocked.Increment(ref Reads);
            if (Delay > 0) Thread.Sleep(Delay);
            return All.FirstOrDefault(a => a.Window.Handle == w.Handle).Chrome;
        }

        public override UiNode? Page(Window w, UiNode document, DateTime deadline)
        {
            Interlocked.Increment(ref Reads);
            return document.Native as UiNode;
        }

        public override string? Text(Window w, UiNode document, DateTime deadline) =>
            document.Name.StartsWith("DevTools", StringComparison.Ordinal) || document.Name == "Favorites" ? "wrong document" : All.FirstOrDefault(a => a.Window.Handle == w.Handle).Text;
    }
}
