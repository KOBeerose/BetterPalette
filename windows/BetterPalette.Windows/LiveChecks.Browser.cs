// --verify-live: Raycast's BrowserExtension API (Extensions/ExtensionBrowser.cs) against a real Edge or Chrome, read
// only. It runs only when one of them already has a window open (it's skipped otherwise: no browser is ever started),
// sends no input, switches no tab and focuses nothing. The report holds counts, lengths and times, never a title, an
// address or page text.

using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed partial class LiveChecks
{
    private void BrowserChecks()
    {
        Check("browser extension: tabs and page text from a running Edge or Chrome (read-only)", 60, saw =>
        {
            var windows = ExtensionBrowser.RealWindows().Where(w => w.Process is "msedge" or "chrome").ToList();
            if (windows.Count == 0) throw new SkipException("no Edge or Chrome window is open (none is started for this check)");
            var world = ExtensionBrowser.Real();
            var front = windows[0];
            var source = front.Handle;
            var foreground = Win32.GetForegroundWindow();
            string Active() => string.Join(",", windows.Where(w => w.ExePath == front.ExePath).Select(w => world.Chrome(w, DateTime.UtcNow.AddSeconds(5)) is { } root
                ? ExtensionBrowser.Scan(root, w.Title).Tabs.FirstOrDefault(t => t.Active)?.Key ?? "-" : "?"));
            var before = Active();

            // What each window's UI gives, without the protocol.
            int privateWindows = 0, strips = 0, withUrl = 0, pages = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var w in windows.Where(w => w.ExePath == front.ExePath))
            {
                if (world.Chrome(w, DateTime.UtcNow.AddSeconds(5)) is not { } root) continue;
                var scan = ExtensionBrowser.Scan(root, w.Title);
                if (scan.Private) { privateWindows++; continue; }
                if (scan.Tabs.Count > 0) strips++;
                if (scan.Url.Length > 0) withUrl++;
                if (scan.Document != null) pages++;
            }
            saw.Add($"{front.App}: {windows.Count(w => w.ExePath == front.ExePath)} windows read in {sw.ElapsedMilliseconds} ms, {privateWindows} private (skipped), {strips} with a tab strip, {withUrl} with the active tab's address, {pages} with a page");
            saw.Add($"AriaRole {(BrowserAutomation.AriaRole != null ? "registered" : "missing")}");

            // The protocol's answers.
            sw.Restart();
            var tabs = ExtensionBrowser.Tabs(world, source, DateTime.UtcNow.AddSeconds(8));
            int active = tabs.Count(t => t?["active"]?.GetValue<bool>() == true), addressed = tabs.Count(t => (t?["url"]?.ToString() ?? "").Length > 0);
            saw.Add($"getTabs: {tabs.Count} tabs, {active} active, {addressed} with an address, in {sw.ElapsedMilliseconds} ms");
            if (strips > 0 && tabs.Count == 0) return "the tab strip was found but getTabs returned nothing";
            if (tabs.Any(t => t?["active"]?.GetValue<bool>() != true && (t?["url"]?.ToString() ?? "").Length > 0)) return "a background tab has an address (it can't be known)";

            string Read(string format)
            {
                sw.Restart();
                try
                {
                    var text = ExtensionBrowser.Content(world, source, new System.Text.Json.Nodes.JsonObject { ["format"] = format }, DateTime.UtcNow.AddSeconds(10));
                    var lines = text.Split('\n');
                    var extra = format == "markdown" ? $", {lines.Count(l => l.StartsWith('#'))} headings, {lines.Count(l => l.Contains("](", StringComparison.Ordinal))} lines with links" : "";
                    saw.Add($"getContent {format}: {text.Length:N0} characters{extra}, in {sw.ElapsedMilliseconds} ms");
                    return "";
                }
                catch (ExtensionBrowser.BrowserError e)
                {
                    saw.Add($"getContent {format}: {e.Message.Split(':')[0]} ({sw.ElapsedMilliseconds} ms)");
                    return e.Message;
                }
            }
            var problem = Read("text");
            if (problem.Contains("is private", StringComparison.Ordinal)) { saw.Add("the front window is private: refused, as it should be"); problem = ""; }
            else if (problem.Length == 0) problem = Read("markdown");
            if (problem.Length > 0 && pages > 0) return "getContent failed: " + problem;

            if (Win32.GetForegroundWindow() != foreground) return "the foreground window changed";
            var after = Active();
            return after == before ? null : "a window's active tab changed during the reading";
        });
    }
}
