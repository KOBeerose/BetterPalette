// --selftest checks for Raycast's BrowserExtension API on Windows (Extensions/ExtensionBrowser.cs, PARITY item 28), run
// with the extension checks (Extensions/ExtensionChecks.cs) before the third milestone's. No real browser is read: the
// host answers from its fake browsers (ExtensionBrowser.Fake.cs), and the fixture extension's `browser` command runs
// its real code against them through the real runtime and sandbox.
//   - what a window's UI tree says: tab titles without status words, private windows, addresses, the page chosen
//   - the page as markdown, text and HTML from a made-up accessibility tree
//   - getTabs / getContent end to end, gated on the scan; the browser you came from; private windows refused; time limit

using System.Text.Json.Nodes;
using BetterPalette.Extensions;
using static BetterPalette.Extensions.ExtensionBrowser;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    internal const string BrowserTestMarkdown = "# BetterPalette Test Page\n\nHello from the **test page**.\n\n## Links\n\n- one\n- [two](https://example.org/two)\n\n| Key | Value |\n| --- | --- |\n| a | 1 |";

    internal static void ExtensionsBrowser(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("browser extension: tab titles, private windows, addresses and the page from a window's UI tree", () =>
        {
            foreach (var (name, want) in new[]
            {
                ("Inbox - Audio playing", "Inbox"), ("Docs - Pinned", "Docs"), ("Build - Part of group Work", "Build"), ("Map - Memory usage - 120 MB", "Map"),
                ("A - B - Network error", "A - B"), ("Plain title", "Plain title"), ("Recording - studio tips", "Recording - studio tips"),
            })
            {
                if (CleanTabTitle(name) != want) return $"tab “{name}” → “{CleanTabTitle(name)}”";
            }
            foreach (var (title, want) in new[]
            {
                ("Secret - InPrivate - Microsoft​ Edge", true), ("New InPrivate tab - [InPrivate] - Microsoft Edge", true), ("Page — Mozilla Firefox Private Browsing", true),
                ("Page - Google Chrome (Incognito)", true), ("Page - Brave (Private)", true), ("Incognito mode explained - Google Chrome", false),
                ("News - Private equity - Personal - Microsoft Edge", false), ("Page - Personal - Microsoft​ Edge", false), ("", false),
            })
            {
                if (IsPrivateTitle(title) != want) return $"private “{title}” → {!want}";
            }
            if (AddressBarUrl("example.com/a?b=1") != "https://example.com/a?b=1" || AddressBarUrl("edge://settings/privacy") != "edge://settings/privacy"
                || AddressBarUrl("what is incognito") != null || AddressBarUrl("") != null) return "address bar";
            if (PageUrl("https://example.com/x") != "https://example.com/x" || PageUrl("devtools://devtools/x") != null || PageUrl("Some text") != null) return "page url";
            // Firefox: its own tab strip and "urlbar-input", no selection on the second tab, a page with no value.
            var firefox = N("Window", "Fox Page — Mozilla Firefox", "window", cls: "MozillaWindowClass", children: new[]
            {
                N("ToolBar", "Browser tabs", "tool bar", children: N("Tab", "", "tab list", children: new[] { N("TabItem", "Fox Page", "tab", selected: true, key: "1"), N("TabItem", "Other", "tab", key: "2") })),
                N("ToolBar", "Navigation", "tool bar", children: N("ComboBox", "", "combo box", children: N("Edit", "Search with Google or enter address", "edit", value: "mozilla.org/en-US/", children: Array.Empty<ExtensionBrowser.UiNode>()))),
                N("Document", "Fox Page", "document", area: 1000),
            });
            firefox.Children[1].Children[0].Children[0].Id = "urlbar-input";
            var scan = Scan(firefox, "Fox Page — Mozilla Firefox");
            var tabs = string.Join(", ", scan.Tabs.Select(t => (t.Active ? "*" : "-") + t.Title));
            if (scan.Private || tabs != "*Fox Page, -Other" || scan.Url != "https://mozilla.org/en-US/" || scan.Document?.Name != "Fox Page") return $"firefox: {tabs} <{scan.Url}> {scan.Document?.Name}";
            // A page whose tab strip isn't found: no tabs, but the page is still there.
            var bare = Scan(N("Window", "", children: N("Document", "Lone", area: 10)), "Lone - Google Chrome");
            if (bare.Tabs.Count != 0 || bare.Document?.Name != "Lone") return "bare window";
            Notes["browserAria"] = $"AriaRole {(BrowserAutomation.AriaRole != null ? "registered" : "missing")}, AriaProperties {(BrowserAutomation.AriaProperties != null ? "registered" : "missing")}";
            return BrowserAutomation.AriaRole != null && BrowserAutomation.AriaProperties != null ? null : "UIA's AriaRole/AriaProperties couldn't be registered with WPF's client: " + Notes["browserAria"];
        });

        Check("browser extension: a page's accessibility tree as markdown, text and HTML", () =>
        {
            ResetFake();
            var page = Fake!.All[0].Chrome.Descendants().First(n => n.Type == "Document" && n.Name == "BetterPalette Test Page").Native as ExtensionBrowser.UiNode;
            if (page == null) return "no fake page";
            var md = Render(page, "markdown");
            if (md != BrowserTestMarkdown) return "markdown: " + md.Replace("\n", "⏎", StringComparison.Ordinal);
            var text = Render(page, "text");
            if (!text.StartsWith("Home\nBetterPalette Test Page\nHello from the test page.\nLinks\none\ntwo\nKey\tValue\na\t1", StringComparison.Ordinal) || !text.EndsWith("Footer text", StringComparison.Ordinal)) return "text: " + text.Replace("\n", "⏎", StringComparison.Ordinal);
            var html = Render(page, "html");
            foreach (var want in new[] { "<!DOCTYPE html>", "<title>BetterPalette Test Page</title>", "<h1>BetterPalette Test Page</h1>", "<p>Hello from the <b>test page</b>.</p>", "<li><a href=\"https://example.org/two\">two</a></li>", "<tr><td>Key</td><td>Value</td></tr>" })
            {
                if (!html.Contains(want, StringComparison.Ordinal)) return $"html lacks {want}: {html}";
            }
            // Escaping, and a page without an h1 gets its title.
            var odd = N("Document", "A <b> & c", children: N("Group", "", "paragraph", children: N("Text", "x < y & [z]", "text")));
            if (Render(odd, "html").Contains("<p>x &lt; y &amp; [z]</p>", StringComparison.Ordinal) != true || Render(odd, "markdown") != "# A <b> & c\n\nx < y & [z]") return "escaping";
            return null;
        });

        var effects = new List<(string Method, JsonObject Params)>();
        string? Hud() => effects.FirstOrDefault(e => e.Method == "UI/showHud").Params?["text"]?.ToString();
        string RunHeadless()
        {
            effects.Clear();
            if (ExtensionRegistry.Find("ext:bp-fixture/browser") is not { } found) return "not installed";
            string? failure = null;
            var host = new ExtensionHost(found.Ext, found.Command, palette.Dispatcher) { SideEffectOverride = (m, p) => effects.Add((m, p)), OnFailure = f => failure = f };
            host.Start();
            ExtensionTesting.Pump(() => Hud() != null || failure != null, 30000);
            var hud = Hud();
            host.Stop();
            ExtensionTesting.Pump(() => !host.IsRunning, 3000);
            host.Dispose();
            return failure ?? hud ?? "no HUD";
        }

        Check("browser extension: getTabs and getContent end to end (fake browsers), private windows skipped, gated on the scan", () =>
        {
            try
            {
                ResetFake();
                ExtensionTesting.InstallFixture("bp-fixture", "browser");
                var hud = RunHeadless();
                if (JsonNode.Parse(hud) is not JsonObject r) return hud;
                string S(string key) => r[key]?.ToString() ?? "";
                if (S("canAccess") != "true") return "canAccess " + S("canAccess");
                var tabs = string.Join(" | ", (r["tabs"] as JsonArray)?.Select(t => t?.ToString()) ?? new[] { S("tabs") });
                if (tabs != "* BetterPalette Test Page <https://example.com/bp-test> | - Second Tab <> | - Pinned Page <> | * Background Window Page <https://github.com/kobe>") return "tabs: " + tabs;
                if (S("sameIds") != "true" || S("uniqueIds") != "true") return $"ids: same {S("sameIds")}, unique {S("uniqueIds")}";
                if (S("markdown") != BrowserTestMarkdown) return "markdown: " + S("markdown");
                if (S("text") != "BetterPalette Test Page\nHello from the test page." || S("byId") != S("text")) return $"text: {S("text")} / by id: {S("byId")}";
                if (!S("html").StartsWith("<!DOCTYPE html>", StringComparison.Ordinal) || !S("html").Contains("<h2>Links</h2>", StringComparison.Ordinal)) return "html: " + S("html");
                if (!S("background").Contains("isn't the one showing in its window", StringComparison.Ordinal)) return "background tab: " + S("background");
                if (!S("selector").StartsWith("error: cssSelector isn't supported on Windows", StringComparison.Ordinal)) return "selector: " + S("selector");
                if (S("badFormat") != "error: Unknown format pdf: use markdown, text or html" || S("unknownTab") != "error: No tab with id 9999") return $"errors: {S("badFormat")} / {S("unknownTab")}";
                if (hud.Contains("Secret", StringComparison.Ordinal) || hud.Contains("Incognito Page", StringComparison.Ordinal) || hud.Contains("Private text", StringComparison.Ordinal)) return "a private window was read: " + hud;
                int reads = Fake!.Reads;

                // Straight to the host's handler: the browser you came from, a private window in front, the time limit.
                (JsonNode? Result, string? Error) Ask(string method, JsonObject p, IntPtr source = default)
                {
                    JsonNode? result = null;
                    string? error = null;
                    using var done = new ManualResetEventSlim();
                    ExtensionBrowser.Handle(method, p, source, (res, err) => { result = res; error = err; done.Set(); });
                    return done.Wait(15000) ? (result, error) : (null, "no answer");
                }
                Fake.Source = (IntPtr)301;
                var chrome = Ask("BP/browserTabs", new JsonObject());
                if ((chrome.Result as JsonArray)?.Select(t => $"{t?["title"]} <{t?["url"]}>").SingleOrDefault() != "Chrome Page <http://localhost:3000/x>") return $"from Chrome: {chrome.Result?.ToJsonString()} {chrome.Error}";
                var chromeText = Ask("BP/browserContent", new JsonObject { ["format"] = "text" });
                if (chromeText.Result?.ToString() != "Chrome Page\nFrom Chrome.") return $"Chrome without TextPattern: {chromeText.Result} {chromeText.Error}";
                Fake.Source = (IntPtr)999; // Notepad: the frontmost browser instead
                if ((Ask("BP/browserTabs", new JsonObject()).Result as JsonArray)?.Count != 4) return "over Notepad";
                Fake.Source = (IntPtr)202;
                var secret = Ask("BP/browserContent", new JsonObject());
                if (secret.Error?.StartsWith("The front Microsoft Edge window is private", StringComparison.Ordinal) != true) return "private front window: " + (secret.Error ?? secret.Result?.ToString());
                Fake.Source = (IntPtr)302;
                if ((Ask("BP/browserTabs", new JsonObject()).Result as JsonArray)?.Count != 1) return "Chrome with only an Incognito window in front";
                if (Fake.Reads <= reads) return "nothing was read again (cached?)";
                Fake.Source = IntPtr.Zero;
                Fake.Delay = 1500;
                var saved = TabsTimeout;
                TabsTimeout = TimeSpan.FromMilliseconds(400);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var slow = Ask("BP/browserTabs", new JsonObject());
                TabsTimeout = saved;
                long ms = sw.ElapsedMilliseconds;
                Thread.Sleep(1700); // the slow read finishes and is dropped
                Fake.Delay = 0;
                if (slow.Error != "The browser didn't answer within 0.4 s" || ms > 1200) return $"time limit: {slow.Error} after {ms} ms";
                Notes["extensionsBrowser"] = $"4 tabs from 2 of 4 Edge windows (2 private skipped); time limit answered after {ms} ms";

                // Without the capability: refused, and canAccess says so.
                ResetFake();
                ExtensionTesting.InstallFixture();
                hud = RunHeadless();
                if (JsonNode.Parse(hud) is not JsonObject denied) return "ungated: " + hud;
                if (denied["canAccess"]?.ToString() != "false") return "canAccess without the capability";
                return denied["tabs"]?.ToString().StartsWith("error: BrowserExtension isn't allowed for BP Fixture: its install-time scan didn't find it", StringComparison.Ordinal) == true
                    ? null : "ungated: " + denied["tabs"];
            }
            finally
            {
                ResetFake();
                ExtensionTesting.InstallFixture();
            }
        });
    }
}
