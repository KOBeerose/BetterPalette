// Self-test for the small extras of 2026-10-07: the calculator's decimal comma from the region format (the core's
// opt-in lc_set_decimal_comma, CoreIndex), and the Translator's counts, source language and Swap Languages
// (PaletteWindow.Translate.cs). Translations are seeded into the cache, so nothing is sent anywhere.

using System.Globalization;
using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void TranslateExtraChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("calculator: decimal comma from the region (opt-in in the core)", () =>
        {
            try
            {
                if (!CoreIndex.UsesDecimalComma(CultureInfo.GetCultureInfo("fr-FR")) || CoreIndex.UsesDecimalComma(CultureInfo.GetCultureInfo("en-US"))) return "culture detection";
                if (CoreIndex.DecimalComma) return "a test run must keep the point unless asked";
                CoreIndex.TestDecimalComma = true;
                var comma = new CoreIndex().Query("1,5 + 2", 5).FirstOrDefault(h => h.Kind == Kind.Calc);
                if (comma?.Title != "3,5" || comma.Action != "copy:3,5") return "fr: " + comma?.Title;
                if (new CoreIndex().Query("2 x 1,25", 5).FirstOrDefault(h => h.Kind == Kind.Calc)?.Title != "2,5") return "fr multiply";
                if (Placeholders.Expand("{calculator \"1,5*3\"}", new Placeholders.Context()).Text != "4,5") return "{calculator} in fr";
                CoreIndex.TestDecimalComma = false;
                if (new CoreIndex().Query("1,5 + 2", 5).Any(h => h.Kind == Kind.Calc)) return "en: 1,5 + 2 is not a sum";
                if (new CoreIndex().Query("1.5 + 2", 5).FirstOrDefault(h => h.Kind == Kind.Calc)?.Title != "3.5") return "en";
                if (Placeholders.Expand("{calculator \"1.5*3\"}", new Placeholders.Context()).Text != "4.5") return "{calculator} in en";
                return null;
            }
            finally { CoreIndex.TestDecimalComma = null; }
        });

        Check("translator: counts, source language, swap (Ctrl+S)", () =>
        {
            if (Translator.Counts("good night") != "2 words · 10 characters" || Translator.Counts("") != "0 words · 0 characters" || Translator.Counts("Hi 👋🏽 — !") != "1 word · 8 characters")
                return "counts: " + Translator.Counts("Hi 👋🏽 — !");
            string fr = Translator.LanguageName("fr"), en = Translator.LanguageName("en");
            if (Translator.Prompt(new Translator.Request("x", "fr", "en")) != $"Translate from {en} into {fr}. Reply with the translation only, no quotes or notes.\n\nx") return "prompt with a source";
            var saved = Settings.Data.Clone();
            try
            {
                var next = Settings.Data.Clone();
                next.AiProvider = "ollama";
                next.AiBaseUrl = "http://127.0.0.1:9"; // refuses at once, should anything be sent (nothing is: the answers are seeded)
                next.TranslatorLanguages = new() { "fr", "en" };
                Settings.Update(next);
                Translator.Seed(new Translator.Request("good night", "fr"), "Bonne nuit");
                Translator.Seed(new Translator.Request("Bonne nuit", "en", "fr"), "Good night");
                Translator.Seed(new Translator.Request("good night", "fr", "en"), "Bonne nuit");
                palette.TestOpenTranslator("");
                palette.TestType("good night");
                palette.TestTranslateNow();
                var text = palette.TestChatText();
                if (!text.Contains("Bonne nuit2 words · 10 characters", StringComparison.Ordinal) || !text.Contains("Originalgood night2 words · 10 characters", StringComparison.Ordinal)) return "counts on screen: " + text;
                var actions = palette.TestAiActions();
                if (!actions.Contains("Swap Languages [Ctrl+S]") || !actions.Contains("Source Language… (Detect) [Ctrl+P]")) return "actions: " + string.Join(", ", actions);
                // Swap: the translation becomes the text, French → English.
                if (!palette.TestKey(Key.S, ModifierKeys.Control)) return "Ctrl+S";
                if (palette.TestQueryText != "Bonne nuit" || palette.TestTranslateTarget != "en" || palette.TestTranslateFrom != "fr") return $"swapped: “{palette.TestQueryText}” {palette.TestTranslateFrom}→{palette.TestTranslateTarget}";
                if (!palette.TestChatText().Contains("Good night", StringComparison.Ordinal) || palette.TestFooter != $"Translate · {fr} → {en}" || palette.TestPlaceholder != $"{fr} text to translate into {en}…") return "after swap: " + palette.TestFooter;
                // Ctrl+P: the source list, Detect first; picking English.
                if (!palette.TestKey(Key.P, ModifierKeys.Control) || palette.TestAiView != "Languages" || palette.TestModeChip != "Translate from") return "Ctrl+P: " + palette.TestAiView + " " + palette.TestModeChip;
                var rows = palette.TestAiRows();
                if (!rows[0].StartsWith("Source> Detect language", StringComparison.Ordinal) || rows[0].EndsWith("Current", StringComparison.Ordinal)) return "source rows: " + rows[0];
                palette.TestSelect(0);
                palette.TestKey(Key.Enter, ModifierKeys.None);
                if (palette.TestAiView != "Translate" || palette.TestTranslateFrom != "") return "detect picked: " + palette.TestTranslateFrom;
                // Ctrl+L still picks the target, with its own chip.
                if (!palette.TestKey(Key.L, ModifierKeys.Control) || palette.TestModeChip != "Translate into") return "Ctrl+L chip: " + palette.TestModeChip;
                palette.TestKey(Key.Escape, ModifierKeys.None);
                return null;
            }
            finally
            {
                palette.TestLeaveAi();
                Settings.Update(saved);
            }
        });
    }
}
