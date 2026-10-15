// Self-test for the features of 2026-10-14 (ROADMAP 6.24 rest, ...): Prefer Existing Tab against the fake browsers
// (ExtensionBrowser.Fake.cs; nothing real is focused or opened), the inline hotkey recorder (Record Hotkey… in Ctrl+K).

using BetterPalette.Extensions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void FeatureChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("quicklinks: Prefer Existing Tab finds the window showing the link (fake browsers), never a private one, else opens", () => PreferTabCheck());
        Check("keys: Record Hotkey… in Ctrl+K records in the field, refuses another command's keys, saves and removes", () => RecordHotkeyCheck(palette));
    }

    private static string? PreferTabCheck()
    {
        if (ExistingTab.Key("https://www.Example.com/bp-test/") != "example.com/bp-test" || ExistingTab.Key("http://example.com/bp-test#top") != "example.com/bp-test"
            || ExistingTab.Key("https://example.com/a?q=1") == ExistingTab.Key("https://example.com/a?q=2") || ExistingTab.Key("localhost:3000") != null
            || ExistingTab.Key("http://localhost:3000/x") != "localhost:3000/x" || ExistingTab.Key("mailto:a@b.c") != null) return "Key";
        ExtensionBrowser.ResetFake();
        var world = ExtensionBrowser.Fake!;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        IntPtr? Found(string url, string? openWith = null) => ExistingTab.Find(world, url, openWith, deadline)?.Handle;
        if (Found("https://example.com/bp-test/") != 201) return "the front Edge window: " + Found("https://example.com/bp-test/");
        if (Found("https://github.com/kobe") != 204) return "a window behind, by its address bar";
        if (Found("http://localhost:3000/x") != 301) return "Chrome on localhost";
        if (Found("https://secret.example.com/") != null || Found("https://other.example.com/") != null || Found("https://incognito.example.com/") != null) return "a private window was matched";
        if (Found("https://example.com/elsewhere") != null) return "a page no window shows";
        if (Found("https://example.com/bp-test", @"C:\Program Files\Google\Chrome\Application\chrome.exe") != null) return "Open with Chrome matched Edge";
        if (Found("https://github.com/kobe", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe") != 204) return "Open with Edge";
        // Whether it applies: the setting, a web link, the default or a supported browser.
        var on = new SettingsData { QuicklinkPreferExistingTab = true };
        var web = new Quicklink { Name = "W", Url = "https://example.com/{argument}" };
        if (ExistingTab.Applies(web, "https://example.com/x", new SettingsData()) || !ExistingTab.Applies(web, "https://example.com/x", on)) return "the setting";
        if (ExistingTab.Applies(new Quicklink { Url = @"C:\Projects" }, @"C:\Projects", on) || ExistingTab.Applies(new Quicklink { Url = "notion://x" }, "notion://x", on)) return "a folder or an app link";
        if (ExistingTab.Applies(new Quicklink { Url = "https://a.example", OpenWith = @"C:\Tools\curl.exe" }, "https://a.example", on)) return "Open with a program that isn't a browser";
        // The whole path: found → that window (in a test run, only noted), not found → opened; slow browsers → opened.
        ExistingTab.LastFocused = IntPtr.Zero;
        bool opened = false;
        ExistingTab.FocusOrOpen("https://example.com/bp-test", null, System.Windows.Application.Current.Dispatcher, () => opened = true);
        if (!PumpUntil(() => ExistingTab.LastFocused != IntPtr.Zero || opened, TimeSpan.FromSeconds(5)) || opened || ExistingTab.LastFocused != 201) return "focus: " + ExistingTab.LastFocused;
        ExistingTab.FocusOrOpen("https://example.com/nowhere", null, System.Windows.Application.Current.Dispatcher, () => opened = true);
        if (!PumpUntil(() => opened, TimeSpan.FromSeconds(5))) return "not found: not opened";
        var limit = ExistingTab.Limit;
        try
        {
            world.Delay = 400;
            ExistingTab.Limit = TimeSpan.FromMilliseconds(300);
            opened = false;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ExistingTab.FocusOrOpen("https://github.com/kobe", null, System.Windows.Application.Current.Dispatcher, () => opened = true);
            if (!PumpUntil(() => opened, TimeSpan.FromSeconds(5)) || watch.ElapsedMilliseconds > 2000) return $"a slow browser: opened {opened} after {watch.ElapsedMilliseconds} ms";
        }
        finally { ExistingTab.Limit = limit; ExtensionBrowser.ResetFake(); }
        return null;
    }

    private static string? RecordHotkeyCheck(PaletteWindow palette)
    {
        var before = Settings.Data.Clone();
        try
        {
            if (!palette.TestActions("notepad").Contains("Record Hotkey…")) return "no Record Hotkey… on Notepad";
            var hit = palette.TestQuery("notepad").First();
            var next = Settings.Data.Clone();
            next.Hotkey = "Ctrl+Space";
            next.CommandHotkeys = new() { ["cmd:caffeinate"] = "RightAlt+K" };
            Settings.Update(next);
            string? TitleOf(string a) => a == "cmd:caffeinate" ? "Caffeinate" : null;
            if (PaletteWindow.RecordedHotkeyProblem(Settings.Data, hit.Action, "Alt+K", TitleOf) != "Alt+K is Caffeinate's hotkey") return "an overlap: " + PaletteWindow.RecordedHotkeyProblem(Settings.Data, hit.Action, "Alt+K", TitleOf);
            if (PaletteWindow.RecordedHotkeyProblem(Settings.Data, "cmd:caffeinate", "Alt+K", TitleOf) != null) return "its own keys";
            if (PaletteWindow.RecordedHotkeyProblem(Settings.Data, hit.Action, "", TitleOf) != null) return "removing";

            palette.TestStartRecording(hit.Action, hit.Title);
            if (palette.TestMode != "prompt" || palette.TestHits.FirstOrDefault()?.Title != $"Hotkey for {hit.Title}") return "not recording: " + palette.TestMode;
            var (row, still) = palette.TestRecordChord("Ctrl+Space");
            if (!still || !row.Contains("Ctrl+Space is Open BetterPalette's hotkey", StringComparison.Ordinal)) return "the palette's hotkey: " + row;
            if (Settings.Data.CommandHotkeys.ContainsKey(hit.Action)) return "saved despite the clash";
            (row, still) = palette.TestRecordChord("Ctrl+Alt+Shift+F11");
            if (still || Settings.Data.CommandHotkeys.GetValueOrDefault(hit.Action) != "Ctrl+Alt+Shift+F11" || palette.TestMode != "root") return $"saved: {Settings.Data.CommandHotkeys.GetValueOrDefault(hit.Action)} {palette.TestMode}";
            if (!palette.TestActions("notepad").Contains("Change Hotkey (Ctrl+Alt+Shift+F11)…")) return "Change Hotkey: " + string.Join(", ", palette.TestActions("notepad"));
            palette.TestStartRecording(hit.Action, hit.Title);
            palette.TestRecordChord("");
            if (Settings.Data.CommandHotkeys.ContainsKey(hit.Action)) return "not removed";
            palette.TestStartRecording(hit.Action, hit.Title);
            palette.TestStopRecording();
            return palette.TestMode == "root" ? null : "Esc: " + palette.TestMode;
        }
        finally
        {
            palette.TestStopRecording();
            Settings.Update(before);
        }
    }
}
