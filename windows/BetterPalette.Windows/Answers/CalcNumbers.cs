// Thousands separators in the calculator (ROADMAP 6.8, Windows first), from the region format, kept in the shell so the
// core and the Mac are unchanged:
//   - Input: a number grouped the region's way ("1.234,5" in de-DE, "1’234.5" in de-CH, "1,23,456.7" in en-IN, "1 234,5"
//     in fr-FR with any kind of space) is ungrouped before the core reads it. Only whole, validly grouped numbers: "1.5",
//     "1,2,3", "f(1, 23)" and versions ("1.2.3") are left as typed. The core is asked a second time, only when that changed
//     something, and only its calculator row is taken, so quicklink arguments, searches and conversions keep what you typed.
//     Regions the core reads already ("1,234.5": comma groups of three, point decimal) skip it.
//   - Output: the calculator row shows its answer grouped ("1.234.567,5") and ↵ copies it so; Copy Unformatted Answer
//     copies it without the separators ("1234567,5"). windowsCalculatorGrouping off shows the core's answer as it was.
// Test runs use neither unless a check sets TestFormat, so their expected answers don't depend on the PC's region.

using System.Globalization;
using System.Text;
using BetterPalette.Core;

namespace BetterPalette;

internal static class CalcNumbers
{
    internal static NumberFormatInfo? TestFormat { get; set; }

    /// <summary>The region's number format; null in a test run unless a check sets one.</summary>
    public static NumberFormatInfo? Format => TestFormat ?? (Settings.IsTestRun ? null : CultureInfo.CurrentCulture.NumberFormat);

    private static bool IsSpace(char c) => c is ' ' or '\u00A0' or '\u202F' or '\u2009'; // space, no-break, narrow no-break, thin

    /// <summary>Whether the core can't read this region's grouping by itself (anything but comma groups of three).</summary>
    public static bool NeedsUngrouping(NumberFormatInfo nf) =>
        !(nf.NumberGroupSeparator == "," && nf.NumberDecimalSeparator == "." && nf.NumberGroupSizes is [3]);

    /// <summary>The query with the region's grouped numbers written plainly, the decimal as the core reads it ("," when
    /// `decimalComma`, else "."); the query itself when there's none.</summary>
    public static string Ungroup(string query, NumberFormatInfo nf, bool decimalComma)
    {
        string g = nf.NumberGroupSeparator, d = nf.NumberDecimalSeparator;
        if (g.Length != 1 || d.Length != 1 || g == d) return query;
        char group = g[0], dec = d[0];
        bool spaces = IsSpace(group);
        bool IsGroup(char c) => spaces ? IsSpace(c) : c == group || (group == '’' && c == '\'') || (group == '\'' && c == '’');
        StringBuilder? sb = null;
        int copied = 0, i = 0;
        while (i < query.Length)
        {
            char c = query[i];
            if (!char.IsAsciiDigit(c)) { i++; continue; }
            // A run of digits, group marks and decimal marks, each mark between two digits.
            int start = i;
            bool after = start > 0 && (char.IsLetterOrDigit(query[start - 1]) || query[start - 1] is '.' or ',' or '_' || IsGroup(query[start - 1]) && !spaces);
            while (i < query.Length && (char.IsAsciiDigit(query[i]) || (IsGroup(query[i]) || query[i] == dec) && i + 1 < query.Length && char.IsAsciiDigit(query[i + 1]))) i++;
            bool before = i < query.Length && (char.IsLetter(query[i]) || query[i] is '.' or ',' || query[i] == dec || IsGroup(query[i]) && !spaces);
            if (after || before) continue;
            if (Plain(query.AsSpan(start, i - start), IsGroup, dec, nf.NumberGroupSizes, decimalComma ? ',' : '.') is not { } plain) continue;
            sb ??= new StringBuilder(query.Length);
            sb.Append(query, copied, start - copied).Append(plain);
            copied = i;
        }
        if (sb == null) return query;
        return sb.Append(query, copied, query.Length - copied).ToString();
    }

    /// <summary>A run like "1.234.567,5" as "1234567.5" when its groups follow the region's sizes; null when it has no
    /// group mark or isn't grouped that way.</summary>
    private static string? Plain(ReadOnlySpan<char> run, Func<char, bool> isGroup, char dec, int[] sizes, char coreDecimal)
    {
        int d = run.IndexOf(dec);
        if (d >= 0 && run[(d + 1)..].IndexOf(dec) >= 0) return null;
        var whole = d >= 0 ? run[..d] : run;
        var frac = d >= 0 ? run[(d + 1)..] : ReadOnlySpan<char>.Empty;
        foreach (var ch in frac) if (!char.IsAsciiDigit(ch)) return null;
        var groups = new List<int>(); // lengths, left to right
        int len = 0;
        foreach (var ch in whole)
        {
            if (char.IsAsciiDigit(ch)) { len++; continue; }
            if (!isGroup(ch) || len == 0) return null;
            groups.Add(len);
            len = 0;
        }
        groups.Add(len);
        if (groups.Count < 2) return null;
        // From the right: sizes[0], sizes[1], …, the last size repeating; the leftmost group 1 to that size.
        int k = 0;
        for (int gi = groups.Count - 1; gi >= 0; gi--)
        {
            int size = sizes.Length == 0 ? 3 : sizes[Math.Min(k, sizes.Length - 1)];
            if (size <= 0) return null;
            if (gi > 0 ? groups[gi] != size : groups[gi] < 1 || groups[gi] > size) return null;
            k++;
        }
        var sb = new StringBuilder(run.Length);
        foreach (var ch in whole) if (char.IsAsciiDigit(ch)) sb.Append(ch);
        if (d >= 0) sb.Append(coreDecimal).Append(frac);
        return sb.ToString();
    }

    /// <summary>A core answer ("-1234567,5") with the region's group marks in its whole part; as it was otherwise.</summary>
    public static string Group(string answer, NumberFormatInfo nf)
    {
        if (nf.NumberGroupSeparator.Length == 0) return answer;
        int sign = answer.StartsWith('-') ? 1 : 0;
        int end = sign;
        while (end < answer.Length && char.IsAsciiDigit(answer[end])) end++;
        if (end < answer.Length && answer[end] is not ('.' or ',')) return answer; // not a plain number
        for (int j = end + 1; j < answer.Length; j++) if (!char.IsAsciiDigit(answer[j])) return answer;
        var digits = answer[sign..end];
        var sizes = nf.NumberGroupSizes.Length == 0 ? new[] { 3 } : nf.NumberGroupSizes;
        if (digits.Length <= sizes[0]) return answer;
        var parts = new List<string>();
        int right = digits.Length, k = 0;
        while (right > 0)
        {
            int size = sizes[Math.Min(k++, sizes.Length - 1)];
            if (size <= 0 || right <= size) { parts.Add(digits[..right]); break; }
            parts.Add(digits[(right - size)..right]);
            right -= size;
        }
        parts.Reverse();
        return answer[..sign] + string.Join(nf.NumberGroupSeparator, parts) + answer[end..];
    }

    /// <summary>A grouped answer without its group marks (Copy Unformatted Answer).</summary>
    public static string Unformatted(string answer, NumberFormatInfo nf)
    {
        var g = nf.NumberGroupSeparator;
        if (g.Length == 0 || g == nf.NumberDecimalSeparator) return answer;
        return IsSpace(g[0]) ? new string(answer.Where(c => !IsSpace(c)).ToArray()) : answer.Replace(g, "", StringComparison.Ordinal);
    }

    /// <summary>Root search: the calculator row from the region-ungrouped query when that differs (in place of the core's
    /// own reading), then its answer grouped. Costs a second core query only when the query had a grouped number.</summary>
    public static void Apply(List<Hit> found, CoreIndex root, string query, bool grouping)
    {
        if (Format is not { } nf || query.Length == 0) return;
        int at = found.FindIndex(h => h.Kind == Kind.Calc);
        if (NeedsUngrouping(nf) && query.Any(char.IsAsciiDigit) && Ungroup(query, nf, CoreIndex.DecimalComma) is var plain && !ReferenceEquals(plain, query)
            && root.Query(plain, 8).FirstOrDefault(h => h.Kind == Kind.Calc) is { } calc)
        {
            calc = calc with { Subtitle = "= " + query };
            if (at >= 0) found[at] = calc;
            else found.Insert(at = found.TakeWhile(h => h.Kind is Kind.Bang or Kind.Url).Count(), calc);
        }
        if (grouping && at >= 0 && Group(found[at].Title, nf) is var shown && shown != found[at].Title)
            found[at] = found[at] with { Title = shown, Action = "copy:" + shown };
    }

    /// <summary>{calculator}: the ungrouped expression, when the region groups it differently from the core.</summary>
    public static string ForCore(string expression) =>
        Format is { } nf && NeedsUngrouping(nf) ? Ungroup(expression, nf, CoreIndex.DecimalComma) : expression;
}
