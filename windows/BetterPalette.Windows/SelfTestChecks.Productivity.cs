// Self-test for the productivity extras of 2026-10-11 (ROADMAP 6.8, 6.17–6.20, 6.23, 6.24): the calculator's thousands
// separators (Answers/CalcNumbers.cs). Regions are made-up NumberFormatInfos, so nothing depends on the PC's.

using System.Globalization;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void ProductivityChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("calculator: thousands separators from the region (input, output, Copy Unformatted Answer)", () => CalcGroupingCheck(palette));
    }

    private static NumberFormatInfo Region(string group, string dec, params int[] sizes)
    {
        var nf = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        nf.NumberGroupSeparator = group;
        nf.NumberDecimalSeparator = dec;
        nf.NumberGroupSizes = sizes.Length == 0 ? new[] { 3 } : sizes;
        return nf;
    }

    private static string? CalcGroupingCheck(PaletteWindow palette)
    {
        var de = Region(".", ",");
        var ch = Region("’", ".");
        var fr = Region("\u202F", ",");
        var en = Region(",", ".");
        var india = Region(",", ".", 3, 2);
        // Input: whole, validly grouped numbers only; lists, versions and arguments stay as typed.
        var cases = new (NumberFormatInfo Nf, bool Comma, string In, string Out)[]
        {
            (de, true, "1.234,5 + 1", "1234,5 + 1"), (de, true, "1.234.567 * 2", "1234567 * 2"), (de, true, "1.5 + 2", "1.5 + 2"),
            (de, true, "1.2.3 + 1", "1.2.3 + 1"), (de, true, "1.2345 + 1", "1.2345 + 1"), (de, true, "v1.234 + 1", "v1.234 + 1"),
            (de, true, "(1.000 + 2.000) / 3", "(1000 + 2000) / 3"), (de, true, "1.234km", "1.234km"), (de, true, "12.345,6,7", "12.345,6,7"),
            (ch, false, "1’234.5 * 2", "1234.5 * 2"), (ch, false, "1'234 + 1", "1234 + 1"),
            (fr, true, "1 234,5 + 1", "1234,5 + 1"), (fr, true, "10\u00A0000 / 4", "10000 / 4"), (fr, true, "1 23 + 4", "1 23 + 4"),
            (india, false, "1,23,456.7 + 1", "123456.7 + 1"), (india, false, "1,234,567 + 1", "1,234,567 + 1"),
            (en, false, "max(1, 234)", "max(1, 234)"),
        };
        foreach (var (nf, comma, input, want) in cases)
        {
            var got = CalcNumbers.Ungroup(input, nf, comma);
            if (got != want) return $"ungroup “{input}” ({nf.NumberGroupSeparator}{nf.NumberDecimalSeparator}): “{got}”";
        }
        if (CalcNumbers.NeedsUngrouping(en) || !CalcNumbers.NeedsUngrouping(de) || !CalcNumbers.NeedsUngrouping(india)) return "which regions need the shell";
        // Output: grouped by the region's sizes; anything not a plain number is left alone.
        foreach (var (nf, answer, want) in new[] { (de, "1234567,5", "1.234.567,5"), (de, "-1234", "-1.234"), (de, "999", "999"), (en, "1234567.125", "1,234,567.125"),
                                                    (india, "1234567.5", "12,34,567.5"), (fr, "10000", "10\u202F000"), (en, "0xff", "0xff"), (en, "3.107 mi", "3.107 mi") })
        {
            if (CalcNumbers.Group(answer, nf) != want) return $"group {answer}: {CalcNumbers.Group(answer, nf)}";
        }
        if (CalcNumbers.Unformatted("1.234.567,5", de) != "1234567,5" || CalcNumbers.Unformatted("10\u202F000", fr) != "10000" || CalcNumbers.Unformatted("1,234.5", en) != "1234.5") return "unformatted";
        if (CalcNumbers.Format != null) return "a test run must not use the PC's region unless asked";

        // In root search with de-CH (the root index keeps the test run's decimal point): "1’234.5 * 2000", which the core
        // alone doesn't read, is 2’469’000, with the unformatted copy; "2*(3+4)" keeps its three actions; grouping off
        // shows the core's answer.
        var before = Settings.Data.Clone();
        try
        {
            CalcNumbers.TestFormat = ch;
            palette.TestEnter(Mode.Root, "1’234.5 * 2000");
            if (palette.TestHits.FirstOrDefault(h => h.Kind == Kind.Calc) is not { Title: "2’469’000", Action: "copy:2’469’000", Subtitle: "= 1’234.5 * 2000" }) return "root: " + string.Join(" | ", palette.TestHits.Take(3).Select(h => $"{h.Kind} {h.Title} {h.Subtitle}"));
            var actions = palette.TestActionsOn("copy:2’469’000");
            if (!actions.SequenceEqual(new[] { "Copy 2’469’000 [↵]", "Copy Unformatted Answer [Ctrl+Shift+↵]", "Paste 2’469’000 [Ctrl+↵]", "Copy Question and Answer [Ctrl+Shift+C]" })) return "actions: " + string.Join(", ", actions);
            palette.TestEnter(Mode.Root, "2*(3+4)");
            if (string.Join(", ", palette.TestActionsOn("copy:14")) != "Copy 14 [↵], Paste 14 [Ctrl+↵], Copy Question and Answer [Ctrl+Shift+C]") return "small answers: " + string.Join(", ", palette.TestActionsOn("copy:14"));
            if (Placeholders.Expand("{calculator \"1’000.5*2\"}", new Placeholders.Context()).Text is var expanded && expanded != "2001") return "{calculator} in de-CH: " + expanded;
            // The decimal comma's core with de-DE: "1.234 * 2" is 2468 there (the core alone reads 1.234 as a decimal).
            CoreIndex.TestDecimalComma = true;
            CalcNumbers.TestFormat = de;
            if (Calculator.Evaluate("1.234 * 2") is var dm && dm != "2468" || Calculator.Evaluate("1.234,5 * 2") != "2469" || Calculator.Evaluate("1.5 + 2") != "3,5") return "de-DE: " + Calculator.Evaluate("1.234 * 2");
            CoreIndex.TestDecimalComma = null;
            CalcNumbers.TestFormat = ch;
            var next = Settings.Data.Clone();
            next.CalculatorGrouping = false;
            Settings.Update(next);
            palette.TestEnter(Mode.Root, "1’234.5 * 2000");
            if (palette.TestHits.FirstOrDefault(h => h.Kind == Kind.Calc)?.Title != "2469000") return "grouping off: " + palette.TestHits.FirstOrDefault()?.Title;
            return null;
        }
        finally
        {
            CoreIndex.TestDecimalComma = null;
            CalcNumbers.TestFormat = null;
            Settings.Update(before);
            palette.TestEnter(Mode.Root, "");
        }
    }
}
