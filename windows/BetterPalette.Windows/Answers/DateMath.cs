// Date maths and discounts in the search, shown as answer cards (port of macos/Sources/DateMath.swift):
//   "days until 25 dec", "days since 1 jan 2026", "days between 1 mar and 30 jun", "weeks until dec 25"
//   "today + 3 weeks", "friday + 10 days", "in 45 days", "3 weeks ago", "25 dec - 2 weeks"
//   "25% off 399", "399 - 25%", "399 + 13%"
//   Workdays (Monday to Friday; holidays aren't known): "workdays until 25 dec", "business days between 1 mar and 30 jun",
//   "today + 10 workdays", "in 5 working days"
// The Mac reads dates with NSDataDetector; Windows has nothing like it, so DateMath.Date is a small
// parser for the forms people type: today / tomorrow / yesterday / now, weekday names ("friday",
// "next fri", "last monday"), "25 dec", "25th of december", "dec 25", "december 25, 2026",
// "2026-12-25" and the culture's own numeric dates with a four-digit year ("25/12/2026").

using System.Globalization;
using System.Text.RegularExpressions;
using BetterPalette.Core;

namespace BetterPalette.Answers;

public static partial class DateMath
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly Dictionary<string, int> Months = new()
    {
        ["jan"] = 1, ["january"] = 1, ["feb"] = 2, ["february"] = 2, ["mar"] = 3, ["march"] = 3, ["apr"] = 4, ["april"] = 4,
        ["may"] = 5, ["jun"] = 6, ["june"] = 6, ["jul"] = 7, ["july"] = 7, ["aug"] = 8, ["august"] = 8,
        ["sep"] = 9, ["sept"] = 9, ["september"] = 9, ["oct"] = 10, ["october"] = 10, ["nov"] = 11, ["november"] = 11,
        ["dec"] = 12, ["december"] = 12,
    };

    private static readonly Dictionary<string, DayOfWeek> Weekdays = new()
    {
        ["mon"] = DayOfWeek.Monday, ["monday"] = DayOfWeek.Monday, ["tue"] = DayOfWeek.Tuesday, ["tues"] = DayOfWeek.Tuesday, ["tuesday"] = DayOfWeek.Tuesday,
        ["wed"] = DayOfWeek.Wednesday, ["wednesday"] = DayOfWeek.Wednesday, ["thu"] = DayOfWeek.Thursday, ["thur"] = DayOfWeek.Thursday,
        ["thurs"] = DayOfWeek.Thursday, ["thursday"] = DayOfWeek.Thursday, ["fri"] = DayOfWeek.Friday, ["friday"] = DayOfWeek.Friday,
        ["sat"] = DayOfWeek.Saturday, ["saturday"] = DayOfWeek.Saturday, ["sun"] = DayOfWeek.Sunday, ["sunday"] = DayOfWeek.Sunday,
    };

    [GeneratedRegex(@"^(\d{1,2})(?:st|nd|rd|th)?\s+(?:of\s+)?([a-z]+)\.?,?(?:\s+(\d{4}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex DayMonth();

    [GeneratedRegex(@"^([a-z]+)\.?\s+(\d{1,2})(?:st|nd|rd|th)?,?(?:\s+(\d{4}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex MonthDay();

    [GeneratedRegex(@"^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})$", RegexOptions.CultureInvariant)]
    private static partial Regex Iso();

    [GeneratedRegex(@"^\d{1,2}[/.\-]\d{1,2}[/.\-]\d{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex Numeric();

    /// <summary>A single date in the text, at midnight; null if the whole text isn't one. Without a year,
    /// "25 dec" is the next one (or, with `past`, the last one); a weekday is the next (or last) such day.</summary>
    public static DateTime? Date(string text, bool past = false, DateTime? todayOverride = null)
    {
        var today = (todayOverride ?? DateTime.Today).Date;
        var t = text.Trim().ToLowerInvariant();
        switch (t)
        {
            case "today" or "now": return today;
            case "tomorrow": return today.AddDays(1);
            case "yesterday": return today.AddDays(-1);
            case "": return null;
        }
        // Weekdays: "friday", "next fri", "this friday", "last monday".
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 1 or 2 && Weekdays.TryGetValue(words[^1].TrimEnd('.'), out var wd))
        {
            bool back = past;
            if (words.Length == 2)
            {
                if (words[0] == "last") back = true;
                else if (words[0] is "next" or "this" or "coming") back = false;
                else return null;
            }
            int step = back ? -1 : 1;
            var d = today.AddDays(step);
            while (d.DayOfWeek != wd) d = d.AddDays(step);
            return d;
        }
        int? year = null, month = null, day = null;
        Match m;
        if ((m = Iso().Match(t)).Success)
        {
            year = int.Parse(m.Groups[1].Value, Inv); month = int.Parse(m.Groups[2].Value, Inv); day = int.Parse(m.Groups[3].Value, Inv);
        }
        else if ((m = DayMonth().Match(t)).Success && Months.TryGetValue(m.Groups[2].Value, out var dm))
        {
            day = int.Parse(m.Groups[1].Value, Inv); month = dm;
            if (m.Groups[3].Success) year = int.Parse(m.Groups[3].Value, Inv);
        }
        else if ((m = MonthDay().Match(t)).Success && Months.TryGetValue(m.Groups[1].Value, out var md))
        {
            month = md; day = int.Parse(m.Groups[2].Value, Inv);
            if (m.Groups[3].Success) year = int.Parse(m.Groups[3].Value, Inv);
        }
        else if (Numeric().IsMatch(t))
        {
            // The user's own order (25/12/2026 or 12/25/2026), as Windows formats dates for them.
            if (DateTime.TryParse(t, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed)) return parsed.Date;
            return null;
        }
        if (month is not { } mo || day is not { } dd) return null;
        bool hasYear = year != null;
        int y = year ?? today.Year;
        if (y < 1 || y > 9999 || mo < 1 || mo > 12 || dd < 1 || dd > DateTime.DaysInMonth(y, mo)) return null;
        var date = new DateTime(y, mo, dd);
        if (!hasYear)
        {
            if (!past && date < today) date = Safe(y + 1, mo, dd) ?? date;
            if (past && date > today) date = Safe(y - 1, mo, dd) ?? date;
        }
        return date;
    }

    private static DateTime? Safe(int y, int m, int d) => d <= DateTime.DaysInMonth(y, m) ? new DateTime(y, m, d) : null;

    private static string Label(DateTime d) => d.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture);

    private static DateTime? Add(DateTime date, int n, string unit)
    {
        try
        {
            return unit switch
            {
                "d" or "day" or "days" => date.AddDays(n),
                "workday" or "workdays" => AddWorkdays(date, n),
                "w" or "wk" or "wks" or "week" or "weeks" => date.AddDays(n * 7),
                "mo" or "month" or "months" => date.AddMonths(n),
                "y" or "yr" or "yrs" or "year" or "years" => date.AddYears(n),
                _ => null,
            };
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    [GeneratedRegex(@"\b(?:workdays?|work\s+days?|business\s+days?|working\s+days?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex WorkdayWords();

    /// <summary>Monday-to-Friday days after the earlier date, up to and including the later one (Friday to Monday is 1).</summary>
    internal static int Workdays(DateTime a, DateTime b)
    {
        if (b < a) (a, b) = (b, a);
        int total = (int)(b - a).TotalDays;
        int weeks = total / 7, count = weeks * 5;
        for (var d = a.AddDays(weeks * 7 + 1); d <= b; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) count++;
        return count;
    }

    /// <summary>`n` workdays after (or before) `date`, skipping weekends.</summary>
    internal static DateTime AddWorkdays(DateTime date, int n)
    {
        int step = Math.Sign(n);
        for (int left = Math.Abs(n); left > 0;)
        {
            date = date.AddDays(step);
            if (date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) left--;
        }
        return date;
    }

    private static Hit Card(string left, string leftLabel, string right, string rightLabel, string subtitle) =>
        new(Kind.Glance, right, subtitle, "copy:" + right) { Detail = WorldClock.Card(left, leftLabel, right, rightLabel) };

    private static string Fmt(double v) => Math.Round(v) == v && Math.Abs(v) < 1e15 ? ((long)v).ToString(Inv) : v.ToString("0.00", Inv);

    private static string Capitalized(string s) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s);

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*%\s*off\s+(\d+(?:\.\d+)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Discount();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*([+-])\s*(\d+(?:\.\d+)?)\s*%$", RegexOptions.CultureInvariant)]
    private static partial Regex Markup();

    [GeneratedRegex(@"^(days|weeks|workdays)\s+(until|till|to|since|from)\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Until();

    [GeneratedRegex(@"^(days|workdays)\s+between\s+(.+?)\s+and\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Between();

    [GeneratedRegex(@"^in\s+(\d+)\s+([a-z]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex InN();

    [GeneratedRegex(@"^(\d+)\s+([a-z]+)\s+(ago|from now|later)$", RegexOptions.CultureInvariant)]
    private static partial Regex Ago();

    [GeneratedRegex(@"^(.+?)\s*([+-])\s*(\d+)\s*([a-z]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Offset();

    public static Hit? Hit(string query, DateTime? todayOverride = null)
    {
        var q = query.Trim().ToLowerInvariant();
        if (q.Length < 4) return null;
        // "business days", "working days", "work days" are all workdays.
        if (q.Contains(" day", StringComparison.Ordinal) || q.StartsWith("work", StringComparison.Ordinal) || q.StartsWith("bus", StringComparison.Ordinal))
            q = WorkdayWords().Replace(q, "workdays");
        var today = (todayOverride ?? DateTime.Today).Date;
        Match m;

        // Discounts and markups: "25% off 399", "399 - 25%", "399 + 13%".
        if ((m = Discount().Match(q)).Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out var p) && double.TryParse(m.Groups[2].Value, NumberStyles.Float, Inv, out var v))
        {
            var r = v * (1 - p / 100);
            return Card(m.Groups[2].Value, "Price", Fmt(r), $"{m.Groups[1].Value}% off · saves {Fmt(v - r)}", $"{m.Groups[1].Value}% off {m.Groups[2].Value} = {Fmt(r)}");
        }
        if ((m = Markup().Match(q)).Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out var amount) && double.TryParse(m.Groups[3].Value, NumberStyles.Float, Inv, out var pct))
        {
            var sign = m.Groups[2].Value;
            var r = sign == "+" ? amount * (1 + pct / 100) : amount * (1 - pct / 100);
            return Card(m.Groups[1].Value, "Amount", Fmt(r), $"{sign}{m.Groups[3].Value}%", $"{m.Groups[1].Value} {sign} {m.Groups[3].Value}% = {Fmt(r)}");
        }
        // "days until X", "days since X" (also weeks).
        if ((m = Until().Match(q)).Success && Date(m.Groups[3].Value, m.Groups[2].Value is "since" or "from", today) is { } target)
        {
            int days = (int)(target - today).TotalDays;
            int abs = Math.Abs(days);
            var n = m.Groups[1].Value switch
            {
                "weeks" => (abs / 7.0).ToString("0.0", Inv) + " weeks",
                "workdays" when Workdays(today, target) is var w => $"{w} workday{(w == 1 ? "" : "s")}",
                _ => $"{abs} day{(abs == 1 ? "" : "s")}",
            };
            var when = days >= 0 ? "until" : "since";
            return Card("Today", Label(today), n, $"{when} {Label(target)}", $"{n} {when} {Label(target)}");
        }
        if ((m = Between().Match(q)).Success && Date(m.Groups[2].Value, false, today) is { } a && Date(m.Groups[3].Value, false, today) is { } b)
        {
            var unit = m.Groups[1].Value;
            int days = unit == "workdays" ? Workdays(a, b) : Math.Abs((int)(b - a).TotalDays);
            var n = unit == "workdays" ? $"{days} workday{(days == 1 ? "" : "s")}" : $"{days} days";
            return Card(Label(a), "From", n, $"to {Label(b)}", $"{n} between {Label(a)} and {Label(b)}");
        }
        // "in 45 days", "3 weeks ago", "3 weeks from now".
        if ((m = InN().Match(q)).Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, Inv, out var inN) && Add(today, inN, m.Groups[2].Value) is { } inDate)
        {
            return Card("Today", Label(today), Label(inDate), $"in {m.Groups[1].Value} {m.Groups[2].Value}", $"In {m.Groups[1].Value} {m.Groups[2].Value}: {Label(inDate)}");
        }
        if ((m = Ago().Match(q)).Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, Inv, out var agoN)
            && Add(today, m.Groups[3].Value == "ago" ? -agoN : agoN, m.Groups[2].Value) is { } agoDate)
        {
            var phrase = $"{m.Groups[1].Value} {m.Groups[2].Value} {m.Groups[3].Value}";
            return Card("Today", Label(today), Label(agoDate), phrase, $"{phrase}: {Label(agoDate)}");
        }
        // "<date> + 3 weeks", "friday - 2 days".
        if ((m = Offset().Match(q)).Success && Date(m.Groups[1].Value, false, today) is { } baseDate && int.TryParse(m.Groups[3].Value, NumberStyles.None, Inv, out var offN)
            && Add(baseDate, m.Groups[2].Value == "+" ? offN : -offN, m.Groups[4].Value) is { } moved)
        {
            var change = $"{m.Groups[2].Value} {m.Groups[3].Value} {m.Groups[4].Value}";
            return Card(Label(baseDate), Capitalized(m.Groups[1].Value), Label(moved), change, $"{Label(baseDate)} {change} = {Label(moved)}");
        }
        return null;
    }
}
