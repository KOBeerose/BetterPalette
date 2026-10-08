// {browser-tab} (Placeholders.cs) in snippets, quicklinks and AI command prompts: the page in the front browser tab,
// read the way the extensions' BrowserExtension reads it (Extensions/ExtensionBrowser*.cs): UI Automation only, never
// a click, a key, a tab switch or a debugging port, and private windows (InPrivate, Incognito, Private Browsing) are
// never read. format= markdown (the default, as in Raycast), text, html (rebuilt from the page's tree) or url (the
// active tab's address). No browser, a private window or a page that doesn't answer in time: the placeholder is
// empty and a note says why. Test runs read the fake browsers (ExtensionBrowser.Fake.cs).

using System.Text.Json.Nodes;
using System.Windows;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

internal static class BrowserTabPlaceholder
{
    /// <summary>Why the last {browser-tab} came out empty ("" when it didn't): the self-test reads it.</summary>
    public static string LastNote { get; private set; } = "";

    public static readonly string[] Formats = { "markdown", "text", "html", "url" };

    /// <summary>The front browser tab in `format`; "" (and a note) when there's nothing to read. Blocks for at most the
    /// BrowserExtension's content time limit (8 s); the reading itself runs on a worker thread.</summary>
    public static string Read(string format, IntPtr source = default)
    {
        LastNote = "";
        format = format is "md" ? "markdown" : format;
        if (!Formats.Contains(format)) return Note($"unknown format “{format}” (use markdown, text, html or url)");
        var fake = ExtensionBrowser.Fake;
        var world = (ExtensionBrowser.World?)fake ?? ExtensionBrowser.Real();
        if (fake != null && source == IntPtr.Zero) source = fake.Source;
        else if (fake == null && source == IntPtr.Zero) source = Win32.GetForegroundWindow();
        var limit = ExtensionBrowser.ContentTimeout;
        var deadline = DateTime.UtcNow + limit - TimeSpan.FromMilliseconds(300);
        var task = Task.Run(() => format == "url"
            ? Url(world, source, deadline)
            : ExtensionBrowser.Content(world, source, new JsonObject { ["format"] = format }, deadline));
        try
        {
            if (!task.Wait(limit)) return Note($"the browser didn't answer within {limit.TotalSeconds:0} s");
            return task.Result;
        }
        catch (AggregateException e) when (e.InnerException is ExtensionBrowser.BrowserError b) { return Note(b.Message); }
        catch (AggregateException e) when (e.InnerException is { } inner && ExtensionBrowser.IsAutomationFailure(inner)) { return Note("the browser stopped answering: " + inner.Message); }
    }

    /// <summary>The address of the front window's active tab.</summary>
    private static string Url(ExtensionBrowser.World world, IntPtr source, DateTime deadline)
    {
        var (windows, _) = ExtensionBrowser.Pick(world, source);
        var w = windows[0];
        var scan = ExtensionBrowser.Scan(world.Chrome(w, deadline) ?? throw new ExtensionBrowser.BrowserError($"Couldn't read {w.App}'s window"), w.Title);
        if (scan.Private) throw new ExtensionBrowser.BrowserError($"The front {w.App} window is private: BetterPalette doesn't read private windows");
        return scan.Url.Length > 0 ? scan.Url : throw new ExtensionBrowser.BrowserError($"{w.App} shows no address in its front window");
    }

    private static string Note(string why)
    {
        LastNote = why;
        if (!Settings.IsTestRun) Application.Current?.Dispatcher.BeginInvoke(() => Hud.Show("{browser-tab} is empty: " + why));
        return "";
    }
}
