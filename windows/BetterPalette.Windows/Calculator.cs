// The calculator outside root search: the {calculator} placeholder (Placeholders.cs) asks the same Rust core the
// palette's calculator rows come from (core/src/calc.rs and the unit converter), through a core of its own with no
// items in it, so the answer is the one a calculator row would show.

using BetterPalette.Core;

namespace BetterPalette;

internal static class Calculator
{
    private static readonly object Gate = new();
    private static CoreIndex? core;
    private static bool comma;

    /// <summary>The answer to `expression` ("2*(3+4)" → "14", "5 km to mi" → "3.107 mi"), or null when it isn't one.</summary>
    public static string? Evaluate(string expression)
    {
        var q = expression.Trim();
        if (q.Length == 0) return null;
        lock (Gate)
        {
            if (core == null || comma != CoreIndex.DecimalComma) { core = new CoreIndex(); comma = CoreIndex.DecimalComma; } // the region's decimal separator

            var plain = CalcNumbers.ForCore(q); // "1.234,5*2" in de-DE: the region's thousands separators (Answers/CalcNumbers.cs)
            var hit = (ReferenceEquals(plain, q) ? null : core.Query(plain, 4).FirstOrDefault(h => h.Kind == Kind.Calc))
                      ?? core.Query(q, 4).FirstOrDefault(h => h.Kind is Kind.Calc or Kind.Convert);
            return hit?.Title;
        }
    }
}
