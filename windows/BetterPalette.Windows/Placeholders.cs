// Dynamic placeholders, in Raycast's syntax: a port of macos/Sources/Placeholders.swift (same syntax, same results).
//   {cursor} {clipboard} {clipboard offset=1} {selection} {uuid}
//   {date} {time} {datetime} {day}, each with format="yyyy-MM-dd", locale="fr-FR", offset="+3d -2h"
//   {argument name="tone" default="happy" options="happy, sad"} {snippet name="Signature"}
//   {calculator "2*(3+4)"} (also {calculator 2*(3+4)} and {calculator expression="…"}; a bare {calculator} evaluates
//   the clipboard), through the core's calculator; {browser-tab format="markdown|text|html|url"}, the front browser
//   tab, read as the extensions' BrowserExtension reads it (Windows first; Calculator.cs, BrowserTabPlaceholder.cs)
//   modifiers after pipes: {clipboard | trim | uppercase}, lowercase, percent-encode, json-stringify, raw
// Shared by snippets (paste and keyword expansion) and quicklink links.
// Pure functions over a Context: the caller supplies the clock, the clipboard, the selection and the
// other snippets, so tests inject fixed values and nothing here touches the clipboard.
// Unknown names ({foo}, JSON, code) stay as typed, so old snippets keep their braces.
//
// Windows differences: format= takes the Mac's Unicode (ICU) date patterns ("EEEE", "MMM d", "h:mm a") and
// they're formatted here field by field, since .NET's own patterns use other letters. Without format=, the
// culture's patterns stand in for the Mac's .abbreviated/.shortened styles ("Mar 15, 2026", "2:05 PM").
// Positions ({cursor}) are UTF-16 indexes; the caret moves back by text elements (one ← each).

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BetterPalette;

internal static partial class Placeholders
{
    public static readonly HashSet<string> Names = new() { "cursor", "clipboard", "selection", "uuid", "date", "time", "datetime", "day", "argument", "snippet", "calculator", "browser-tab" };

    /// <summary>One `{name key="value" | modifier}` in a text: [Start, End) in UTF-16 units.</summary>
    public sealed record Token(int Start, int End, string Name, Dictionary<string, string> Attributes, List<string> Modifiers);

    /// <summary>An `{argument}` to ask for. Unnamed ones are separate, keyed "#1", "#2"…; named ones share a value.</summary>
    public sealed record Argument(string Key, string Name, string DefaultValue, IReadOnlyList<string> Options);

    public sealed record Context
    {
        public DateTimeOffset Now { get; init; } = DateTimeOffset.Now;
        public CultureInfo Culture { get; init; } = CultureInfo.CurrentCulture;
        public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Local;
        /// <summary>Text of the clipboard (0) or an older copy from Clipboard History (1, 2…).</summary>
        public Func<int, string> Clipboard { get; init; } = _ => "";
        public Func<string> Selection { get; init; } = () => "";
        public Func<string> Uuid { get; init; } = () => Guid.NewGuid().ToString();
        /// <summary>Raw text of another snippet, by lower-cased name ({snippet name=…}).</summary>
        public Func<string, string?> Snippet { get; init; } = _ => null;
        /// <summary>Values typed for {argument}s, by Argument.Key.</summary>
        public IReadOnlyDictionary<string, string> Arguments { get; init; } = new Dictionary<string, string>();
        /// <summary>For arguments without a value (quicklinks: the text typed after the keyword); empty = their default.</summary>
        public string FallbackArgument { get; init; } = "";
        /// <summary>Applied to each value unless it says `raw` or `percent-encode` (quicklinks encode for the URL).</summary>
        public Func<string, string>? Encode { get; init; }
        /// <summary>Previews (Settings, the palette's detail pane): show ‹clipboard› and ‹argument› instead of reading them.</summary>
        public bool Preview { get; init; }
        /// <summary>{calculator}: the answer to an expression, or null when it isn't one (the core's calculator by default).</summary>
        public Func<string, string?> Calculate { get; init; } = Calculator.Evaluate;
        /// <summary>{browser-tab}: the front browser tab in a format (markdown, text, html, url); "" when there's none to read.</summary>
        public Func<string, string> BrowserTab { get; init; } = _ => "";
    }

    public readonly record struct Result(string Text, int? Cursor)
    {
        /// <summary>Text elements after {cursor}: how many ← presses move the caret back after pasting.</summary>
        public int AfterCursor => Cursor is int c ? TextElements(Text[c..]) : 0;
    }

    /// <summary>Nested snippets deeper than this are dropped (a loop is caught sooner, by name).</summary>
    public const int MaxDepth = 8;

    public static int TextElements(string s) => s.Length == 0 ? 0 : new StringInfo(s).LengthInTextElements;

    // ---- Expanding --------------------------------------------------------------------------------

    private sealed class Walk
    {
        public List<string> Stack = new();
        public int Positional;
        public Dictionary<string, string> Defaults = new();
    }

    /// <summary>`name`: the snippet being expanded, so it can't include itself.</summary>
    public static Result Expand(string text, Context ctx, string? name = null)
    {
        if (!text.Contains('{')) return new Result(text, null);
        var walk = new Walk();
        if (name != null) walk.Stack.Add(name.ToLowerInvariant());
        return Expand(text, ctx, walk);
    }

    /// <summary>The {argument}s to ask for, in order, nested snippets included; repeated names once.</summary>
    public static List<Argument> Arguments(string text, Func<string, string?>? snippet = null, string? name = null)
    {
        var output = new List<Argument>();
        var walk = new Walk();
        if (name != null) walk.Stack.Add(name.ToLowerInvariant());
        Visit(text, snippet ?? (_ => null), walk, (t, key) =>
        {
            if (t.Name != "argument" || output.Any(a => a.Key == key)) return;
            var options = (t.Attributes.GetValueOrDefault("options") ?? "").Split(',').Select(o => o.Trim(' ', '\t')).Where(o => o.Length > 0).ToList();
            output.Add(new Argument(key, t.Attributes.GetValueOrDefault("name") ?? $"Argument {key[1..]}", t.Attributes.GetValueOrDefault("default") ?? "", options));
        });
        return output;
    }

    /// <summary>Whether `placeholder` ("selection", "clipboard"…) appears, nested snippets included, so callers
    /// only read the selection or the clipboard history when a text asks for it.</summary>
    public static bool Uses(string placeholder, string text, Func<string, string?>? snippet = null)
    {
        if (!text.Contains('{')) return false;
        bool found = false;
        Visit(text, snippet ?? (_ => null), new Walk(), (t, _) => { if (t.Name == placeholder) found = true; });
        return found;
    }

    private static Result Expand(string text, Context ctx, Walk walk)
    {
        var output = new StringBuilder();
        int? cursor = null;
        int last = 0;
        foreach (var t in Tokens(text))
        {
            output.Append(text, last, t.Start - last);
            last = t.End;
            switch (t.Name)
            {
                case "cursor":
                    cursor ??= output.Length; // only the first one counts
                    break;
                case "snippet":
                    var name = (t.Attributes.GetValueOrDefault("name") ?? "").ToLowerInvariant();
                    if (walk.Stack.Count >= MaxDepth || walk.Stack.Contains(name) || ctx.Snippet(name) is not { } raw) continue;
                    walk.Stack.Add(name);
                    var r = Expand(raw, ctx with { Encode = null }, walk); // encoded once, as a whole, below
                    walk.Stack.RemoveAt(walk.Stack.Count - 1);
                    if (cursor == null && r.Cursor is int c && t.Modifiers.Count == 0 && ctx.Encode == null) cursor = output.Length + c;
                    output.Append(Finish(r.Text, t.Modifiers, ctx));
                    break;
                default:
                    output.Append(Finish(Value(t, ctx, walk), t.Modifiers, ctx));
                    break;
            }
        }
        output.Append(text, last, text.Length - last);
        return new Result(output.ToString(), cursor);
    }

    /// <summary>Walks tokens in expansion order (into nested snippets, with the same loop guard and argument numbering).</summary>
    private static void Visit(string text, Func<string, string?> snippet, Walk walk, Action<Token, string> body)
    {
        foreach (var t in Tokens(text))
        {
            if (t.Name == "snippet")
            {
                var name = (t.Attributes.GetValueOrDefault("name") ?? "").ToLowerInvariant();
                body(t, "");
                if (walk.Stack.Count >= MaxDepth || walk.Stack.Contains(name) || snippet(name) is not { } raw) continue;
                walk.Stack.Add(name);
                Visit(raw, snippet, walk, body);
                walk.Stack.RemoveAt(walk.Stack.Count - 1);
            }
            else if (t.Name == "argument")
            {
                body(t, ArgumentKey(t, walk));
            }
            else
            {
                body(t, "");
            }
        }
    }

    private static string ArgumentKey(Token t, Walk walk)
    {
        if (t.Attributes.TryGetValue("name", out var name) && name.Length > 0) return name;
        walk.Positional++;
        return "#" + walk.Positional.ToString(CultureInfo.InvariantCulture);
    }

    private static string Value(Token t, Context ctx, Walk walk)
    {
        switch (t.Name)
        {
            case "clipboard":
                if (ctx.Preview) return "‹clipboard›";
                int offset = int.TryParse(t.Attributes.GetValueOrDefault("offset") ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
                return ctx.Clipboard(Math.Max(0, offset));
            case "selection":
                return ctx.Preview ? "‹selection›" : ctx.Selection();
            case "uuid":
                return ctx.Uuid();
            case "calculator":
                var expression = t.Attributes.GetValueOrDefault("expression") ?? (ctx.Preview ? "" : ctx.Clipboard(0));
                if (ctx.Preview && expression.Length == 0) return "‹calculator›";
                return ctx.Calculate(expression) ?? expression.Trim(); // not a sum: as typed
            case "browser-tab":
                var format = (t.Attributes.GetValueOrDefault("format") ?? "markdown").Trim().ToLowerInvariant();
                return ctx.Preview ? $"‹browser tab{(format == "markdown" ? "" : " " + format)}›" : ctx.BrowserTab(format);
            case "argument":
                var key = ArgumentKey(t, walk);
                if (ctx.Arguments.TryGetValue(key, out var v)) return v;
                if (ctx.FallbackArgument.Length > 0) return ctx.FallbackArgument;
                if (walk.Defaults.TryGetValue(key, out var d)) return d; // a repeated name keeps the first one's default
                var fallback = t.Attributes.GetValueOrDefault("default") ?? "";
                var shown = ctx.Preview && fallback.Length == 0 ? $"‹{t.Attributes.GetValueOrDefault("name") ?? "argument"}›" : fallback;
                walk.Defaults[key] = shown;
                return shown;
            default:
                return Date(t, ctx);
        }
    }

    // ---- Dates ------------------------------------------------------------------------------------

    private static string Date(Token t, Context ctx)
    {
        var zone = ctx.TimeZone;
        var when = TimeZoneInfo.ConvertTime(ctx.Now, zone).DateTime; // the wall clock there
        if (t.Attributes.TryGetValue("offset", out var spec)) when = Offset(when, spec, zone);
        var culture = t.Attributes.TryGetValue("locale", out var locale) ? CultureFor(locale) ?? ctx.Culture : ctx.Culture;
        var format = t.Attributes.GetValueOrDefault("format") ?? (t.Name == "day" ? "EEEE" : null);
        if (format != null) return FormatPattern(when, format, culture, zone.GetUtcOffset(when));
        var dtf = culture.DateTimeFormat;
        string date = when.ToString(AbbreviatedDatePattern(dtf), culture), time = when.ToString(dtf.ShortTimePattern, culture);
        var text = t.Name switch
        {
            "date" => date,
            "time" => time,
            // The Mac's "Mar 15, 2026 at 2:05 PM" in English; other languages get "date, time".
            _ => date + (culture.TwoLetterISOLanguageName == "en" ? " at " : ", ") + time,
        };
        return text.Replace(' ', ' ').Replace(' ', ' ');
    }

    private static CultureInfo? CultureFor(string identifier)
    {
        try { return CultureInfo.GetCultureInfo(identifier.Replace('_', '-')); }
        catch (CultureNotFoundException) { return null; }
    }

    [GeneratedRegex(@"\s*dddd[,.\s]*|[,\s]*dddd\s*$")]
    private static partial Regex WeekdayPattern();

    /// <summary>The Mac's .abbreviated date style from the culture's long date: no weekday, short month name
    /// ("dddd, MMMM d, yyyy" → "MMM d, yyyy").</summary>
    private static string AbbreviatedDatePattern(DateTimeFormatInfo dtf)
    {
        var p = WeekdayPattern().Replace(dtf.LongDatePattern, "").Trim();
        p = p.Replace("MMMM", "MMM", StringComparison.Ordinal);
        return p.Length > 1 ? p : dtf.ShortDatePattern;
    }

    /// <summary>"+3d -2w +1M +1y +2h -30m": applied left to right; m is minutes, M months (as in Raycast). Days and
    /// longer move the wall clock (a day is a day across a DST change); hours and minutes move real time.</summary>
    public static DateTime Offset(DateTime wall, string spec, TimeZoneInfo zone)
    {
        var output = wall;
        foreach (var part in spec.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var s = part;
            int sign = 1;
            if (s.StartsWith('+')) s = s[1..];
            else if (s.StartsWith('-')) { sign = -1; s = s[1..]; }
            if (s.Length < 2 || !int.TryParse(s[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) continue;
            n *= sign;
            try
            {
                output = s[^1] switch
                {
                    'm' => Shift(output, TimeSpan.FromMinutes(n), zone),
                    'h' => Shift(output, TimeSpan.FromHours(n), zone),
                    'd' => output.AddDays(n),
                    'w' => output.AddDays(7.0 * n),
                    'M' => output.AddMonths(n),
                    'y' => output.AddYears(n),
                    _ => output,
                };
            }
            catch (ArgumentOutOfRangeException) { }
        }
        return output;
    }

    private static DateTime Shift(DateTime wall, TimeSpan by, TimeZoneInfo zone)
    {
        var w = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(w)) w = w.AddHours(1); // inside a spring-forward gap
        var utc = TimeZoneInfo.ConvertTimeToUtc(w, zone) + by;
        return TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
    }

    /// <summary>A Unicode (LDML) date pattern, as the Mac's DateFormatter takes it: letters are fields, text in
    /// single quotes is literal ('' is a quote), anything else is copied.</summary>
    public static string FormatPattern(DateTime when, string pattern, CultureInfo culture, TimeSpan utcOffset)
    {
        var output = new StringBuilder();
        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            if (c == '\'')
            {
                if (i + 1 < pattern.Length && pattern[i + 1] == '\'') { output.Append('\''); i += 2; continue; }
                int j = i + 1;
                while (j < pattern.Length)
                {
                    if (pattern[j] == '\'')
                    {
                        if (j + 1 < pattern.Length && pattern[j + 1] == '\'') { output.Append('\''); j += 2; continue; }
                        break;
                    }
                    output.Append(pattern[j++]);
                }
                i = j + 1;
                continue;
            }
            if (!char.IsAsciiLetter(c)) { output.Append(c); i++; continue; }
            int count = 1;
            while (i + count < pattern.Length && pattern[i + count] == c) count++;
            output.Append(Field(c, count, when, culture, utcOffset));
            i += count;
        }
        return output.ToString();
    }

    private static string Field(char c, int n, DateTime when, CultureInfo culture, TimeSpan utcOffset)
    {
        var dtf = culture.DateTimeFormat;
        string Num(int value, int width) => value.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
        int dow = (int)when.DayOfWeek;
        switch (c)
        {
            case 'G': return when.ToString("gg", culture);
            case 'y' or 'u' or 'Y':
                int year = c == 'Y' ? ISOWeek.GetYear(when) : when.Year;
                return n == 2 ? Num(year % 100, 2) : Num(year, n);
            case 'Q' or 'q':
                int quarter = (when.Month - 1) / 3 + 1;
                return n <= 2 ? Num(quarter, n) : "Q" + quarter.ToString(CultureInfo.InvariantCulture);
            case 'M' or 'L':
                int m = when.Month;
                return n switch
                {
                    1 or 2 => Num(m, n),
                    3 => c == 'M' ? dtf.AbbreviatedMonthGenitiveNames[m - 1] : dtf.AbbreviatedMonthNames[m - 1],
                    4 => c == 'M' ? dtf.MonthGenitiveNames[m - 1] : dtf.MonthNames[m - 1],
                    _ => dtf.MonthNames[m - 1].Length > 0 ? dtf.MonthNames[m - 1][..1].ToUpper(culture) : "",
                };
            case 'w': return Num(ISOWeek.GetWeekOfYear(when), n);
            case 'W': return Num((when.Day - 1) / 7 + 1, n);
            case 'd': return Num(when.Day, n);
            case 'D': return Num(when.DayOfYear, n);
            case 'F': return Num((when.Day - 1) / 7 + 1, n);
            case 'e' or 'c' when n <= 2: return Num((dow - (int)dtf.FirstDayOfWeek + 7) % 7 + 1, n);
            case 'E' or 'e' or 'c':
                return n switch
                {
                    <= 3 => dtf.AbbreviatedDayNames[dow],
                    4 => dtf.DayNames[dow],
                    5 => dtf.DayNames[dow].Length > 0 ? dtf.DayNames[dow][..1].ToUpper(culture) : "",
                    _ => dtf.ShortestDayNames[dow],
                };
            case 'a' or 'b' or 'B':
                var designator = when.Hour < 12 ? dtf.AMDesignator : dtf.PMDesignator;
                return designator.Length > 0 ? designator : when.Hour < 12 ? "AM" : "PM";
            case 'h': return Num(when.Hour % 12 == 0 ? 12 : when.Hour % 12, n);
            case 'H': return Num(when.Hour, n);
            case 'K': return Num(when.Hour % 12, n);
            case 'k': return Num(when.Hour == 0 ? 24 : when.Hour, n);
            case 'm': return Num(when.Minute, n);
            case 's': return Num(when.Second, n);
            case 'S':
                var fraction = (when.Ticks % TimeSpan.TicksPerSecond).ToString("0000000", CultureInfo.InvariantCulture);
                return n <= 7 ? fraction[..n] : fraction.PadRight(n, '0');
            case 'A': return Num((int)when.TimeOfDay.TotalMilliseconds, n);
            case 'z' or 'O' or 'v':
                return n >= 4 ? Gmt(utcOffset, longForm: true) : Gmt(utcOffset, longForm: false);
            case 'Z':
                return n switch { <= 3 => Iso(utcOffset, colon: false, zulu: false), 4 => Gmt(utcOffset, longForm: true), _ => Iso(utcOffset, colon: true, zulu: true) };
            case 'x' or 'X':
                bool zulu = c == 'X';
                if (n == 1) return zulu && utcOffset == TimeSpan.Zero ? "Z" : (utcOffset < TimeSpan.Zero ? "-" : "+") + Num(Math.Abs(utcOffset.Hours), 2) + (utcOffset.Minutes != 0 ? Num(Math.Abs(utcOffset.Minutes), 2) : "");
                return Iso(utcOffset, colon: n == 3 || n == 5, zulu: zulu);
            case 'V':
                return TimeZoneInfo.Local.HasIanaId ? TimeZoneInfo.Local.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana : TimeZoneInfo.Local.Id;
            default:
                return new string(c, n); // not a field letter: as typed
        }
    }

    /// <summary>"GMT", "GMT+2", "GMT+5:30" (short) or "GMT+02:00" (long), as ICU writes zones without an abbreviation.</summary>
    private static string Gmt(TimeSpan offset, bool longForm)
    {
        if (offset == TimeSpan.Zero) return "GMT";
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        int h = Math.Abs(offset.Hours), m = Math.Abs(offset.Minutes);
        if (longForm) return $"GMT{sign}{h:00}:{m:00}";
        return m == 0 ? $"GMT{sign}{h}" : $"GMT{sign}{h}:{m:00}";
    }

    private static string Iso(TimeSpan offset, bool colon, bool zulu)
    {
        if (zulu && offset == TimeSpan.Zero) return "Z";
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        int h = Math.Abs(offset.Hours), m = Math.Abs(offset.Minutes);
        return colon ? $"{sign}{h:00}:{m:00}" : $"{sign}{h:00}{m:00}";
    }

    // ---- Modifiers --------------------------------------------------------------------------------

    private static string Finish(string value, List<string> modifiers, Context ctx)
    {
        var v = value;
        foreach (var m in modifiers)
        {
            v = m switch
            {
                "uppercase" => v.ToUpperInvariant(),
                "lowercase" => v.ToLowerInvariant(),
                "trim" => v.Trim(),
                "percent-encode" => PercentEncode(v),
                "json-stringify" => JsonStringify(v),
                _ => v, // raw, and anything unknown
            };
        }
        if (ctx.Encode is { } encode && !modifiers.Contains("raw") && !modifiers.Contains("percent-encode")) v = encode(v);
        return v;
    }

    private const string UriComponentAllowed = "-_.!~*'()";
    private const string UrlQueryAllowed = "-._~!$&'()*+,;=:@/?";

    /// <summary>Like JavaScript's encodeURIComponent.</summary>
    public static string PercentEncode(string s) => Escape(s, UriComponentAllowed);

    /// <summary>What quicklinks apply to every value, like the Mac's .urlQueryAllowed: "a b" → "a%20b", "&" kept.</summary>
    public static string UrlQueryEncode(string s) => Escape(s, UrlQueryAllowed);

    private static string Escape(string s, string allowed)
    {
        var output = new StringBuilder(s.Length);
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            char c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || allowed.Contains(c))) output.Append(c);
            else output.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return output.ToString();
    }

    private static readonly JsonSerializerOptions StringifyJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A JSON string literal, quotes included (like JSON.stringify).</summary>
    public static string JsonStringify(string s) => JsonSerializer.Serialize(s, StringifyJson);

    // ---- Parsing ----------------------------------------------------------------------------------

    private static bool IsQuote(char c) => c is '"' or '“' or '”';

    /// <summary>Every placeholder in `text`, in order. A brace pair must close on the same line and start with a
    /// known name, or it's left alone. Quotes may be straight or curly (smart quotes from an editor).</summary>
    public static List<Token> Tokens(string text)
    {
        var output = new List<Token>();
        int i = 0;
        while (i < text.Length)
        {
            int open = text.IndexOf('{', i);
            if (open < 0) break;
            int close = -1;
            bool quoted = false;
            for (int j = open + 1; j < text.Length; j++)
            {
                char c = text[j];
                if (c is '\n' or '\r') break;
                if (IsQuote(c)) quoted = !quoted;
                else if (c == '}' && !quoted) { close = j; break; }
            }
            if (close < 0) { i = open + 1; continue; }
            if (Parse(text[(open + 1)..close], open, close + 1) is { } t)
            {
                output.Add(t);
                i = t.End;
            }
            else
            {
                i = open + 1;
            }
        }
        return output;
    }

    private static Token? Parse(string body, int start, int end)
    {
        var parts = new List<string>();
        int from = 0;
        bool quoted = false;
        for (int k = 0; k < body.Length; k++)
        {
            if (IsQuote(body[k])) quoted = !quoted;
            else if (body[k] == '|' && !quoted) { parts.Add(body[from..k]); from = k + 1; }
        }
        parts.Add(body[from..]);
        var head = parts[0].TrimStart(' ');
        int length = 0;
        while (length < head.Length && (char.IsLetter(head[length]) || head[length] == '-')) length++;
        var name = head[..length];
        if (!Names.Contains(name)) return null;
        var rest = head[length..];
        if (rest.Length > 0 && rest[0] != ' ') return null;
        if (Attributes(rest) is not { } attributes)
        {
            // {calculator "2*(3+4)"} or {calculator 2*(3+4)}: the rest is the expression.
            if (name != "calculator" || rest.Trim().Length == 0) return null;
            var e = rest.Trim();
            if (e.Length >= 2 && IsQuote(e[0]) && IsQuote(e[^1])) e = e[1..^1];
            attributes = new Dictionary<string, string> { ["expression"] = e };
        }
        var modifiers = parts.Skip(1).Select(p => p.Trim(' ', '\t').ToLowerInvariant()).Where(p => p.Length > 0).ToList();
        return new Token(start, end, name, attributes, modifiers);
    }

    /// <summary>` key="value" key=value` → {key: value}; null when it isn't that shape.</summary>
    private static Dictionary<string, string>? Attributes(string s)
    {
        var output = new Dictionary<string, string>();
        int k = 0;
        while (true)
        {
            while (k < s.Length && s[k] == ' ') k++;
            if (k == s.Length) return output;
            int keyStart = k;
            while (k < s.Length && (char.IsLetter(s[k]) || s[k] == '-' || s[k] == '_')) k++;
            if (k == keyStart) return null;
            var key = s[keyStart..k];
            if (k >= s.Length || s[k] != '=') return null;
            k++;
            if (k < s.Length && IsQuote(s[k]))
            {
                k++;
                int close = k;
                while (close < s.Length && !IsQuote(s[close])) close++;
                if (close >= s.Length) return null;
                output[key] = s[k..close];
                k = close + 1;
            }
            else
            {
                int valueStart = k;
                while (k < s.Length && s[k] != ' ') k++;
                output[key] = s[valueStart..k];
            }
        }
    }
}
