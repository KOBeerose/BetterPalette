// Self-test for the {calculator} and {browser-tab} placeholders (Placeholders.cs, Calculator.cs,
// BrowserTabPlaceholder.cs): the calculator through the real core, the browser tab against the fake browsers
// (ExtensionBrowser.Fake.cs), in snippets, quicklinks and AI command prompts. No real browser is read.

using BetterPalette.Extensions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void PlaceholderExtraChecks(Action<string, Func<string?>> Check)
    {
        Check("placeholders: {calculator}", () =>
        {
            var ctx = new Placeholders.Context { Clipboard = _ => "3*3" };
            string E(string text, Placeholders.Context? c = null) => Placeholders.Expand(text, c ?? ctx).Text;
            if (E("Total: {calculator \"2*(3+4)\"}") != "Total: 14") return "quoted: " + E("Total: {calculator \"2*(3+4)\"}");
            if (E("{calculator 10/4}") != "2.5") return "bare expression: " + E("{calculator 10/4}");
            if (E("{calculator expression=\"2^10\"}") != "1024") return "expression=: " + E("{calculator expression=\"2^10\"}");
            if (E("{calculator “15% of 80”}") != "12") return "smart quotes: " + E("{calculator “15% of 80”}");
            if (E("{calculator \"5 km to mi\"}") != "3.107 mi") return "units: " + E("{calculator \"5 km to mi\"}");
            if (E("{calculator}") != "9") return "clipboard: " + E("{calculator}");
            if (E("{calculator \"hello\"}") != "hello") return "not a sum: " + E("{calculator \"hello\"}");
            if (E("{calculator \"1+1\" | json-stringify}") != "\"2\"") return "modifier";
            if (E("{calculator}", SnippetContext.Preview) != "‹calculator›" || E("{calculator \"6*7\"}", SnippetContext.Preview) != "42") return "preview";
            var link = new Quicklink { Name = "Sum", Url = "https://example.com/?q={calculator \"2+2\"}&a={argument}" };
            if (link.Target("x y") != "https://example.com/?q=4&a=x%20y") return "quicklink: " + link.Target("x y");
            if (Placeholders.Tokens("{calculator}{calculatorx}").Count != 1) return "tokens";
            return null;
        });

        Check("placeholders: {browser-tab} (fake browsers)", () =>
        {
            ExtensionBrowser.ResetFake();
            var fake = ExtensionBrowser.Fake;
            if (fake == null) return "no fake browsers in a test run";
            try
            {
                var md = BrowserTabPlaceholder.Read("markdown");
                if (!md.StartsWith("# BetterPalette Test Page", StringComparison.Ordinal) || BrowserTabPlaceholder.LastNote.Length > 0) return "markdown: " + md + " " + BrowserTabPlaceholder.LastNote;
                var text = BrowserTabPlaceholder.Read("text");
                if (!text.Contains("Hello from the test page.", StringComparison.Ordinal)) return "text: " + text;
                if (BrowserTabPlaceholder.Read("url") != "https://example.com/bp-test") return "url: " + BrowserTabPlaceholder.Read("url");
                if (BrowserTabPlaceholder.Read("pdf") != "" || !BrowserTabPlaceholder.LastNote.Contains("unknown format", StringComparison.Ordinal)) return "bad format";
                // Through a live snippet context, as a paste, a quicklink and an AI command prompt expand it.
                var live = SnippetContext.Live();
                var snippet = Placeholders.Expand("Source: {browser-tab format=\"url\"}\n\n{browser-tab}", live).Text;
                if (!snippet.StartsWith("Source: https://example.com/bp-test\n\n# BetterPalette Test Page", StringComparison.Ordinal)) return "snippet: " + snippet;
                var link = new Quicklink { Name = "Archive", Url = "https://web.archive.org/save/{browser-tab format=\"url\" | raw}" };
                if (link.Target("", live) != "https://web.archive.org/save/https://example.com/bp-test") return "quicklink: " + link.Target("", live);
                if (PaletteWindow.AiCommandNeedsSelection("Summarize {browser-tab}") || !PaletteWindow.AiCommandNeedsSelection("Fix this")) return "AI commands: {browser-tab} needs no selection";
                if (Placeholders.Expand("{browser-tab format=\"text\"}", SnippetContext.Preview).Text != "‹browser tab text›") return "preview reads nothing";
                // The window it was opened over is private: nothing is read, and the note says why.
                fake.Source = (IntPtr)202;
                if (BrowserTabPlaceholder.Read("markdown") != "" || !BrowserTabPlaceholder.LastNote.Contains("private", StringComparison.Ordinal)) return "private window: " + BrowserTabPlaceholder.LastNote;
                if (BrowserTabPlaceholder.Read("url") != "" || !BrowserTabPlaceholder.LastNote.Contains("private", StringComparison.Ordinal)) return "private url: " + BrowserTabPlaceholder.LastNote;
                // No browser open.
                fake.Source = IntPtr.Zero;
                fake.All.Clear();
                if (Placeholders.Expand("[{browser-tab}]", live).Text != "[]" || !BrowserTabPlaceholder.LastNote.StartsWith("No supported browser", StringComparison.Ordinal))
                    return "no browser: " + BrowserTabPlaceholder.LastNote;
                return null;
            }
            finally { ExtensionBrowser.ResetFake(); }
        });
    }
}
