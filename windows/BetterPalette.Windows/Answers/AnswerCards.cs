// Raycast's answer card: "100 USD" → "141.83 CAD", each half with a small label pill
// (port of answerCard in macos/Sources/Palette.swift). Pure logic; the palette draws it.

using System.Globalization;
using BetterPalette.Core;

namespace BetterPalette.Answers;

public sealed record AnswerCard(string Left, string LeftLabel, string Right, string RightLabel);

public static class AnswerCards
{
    private static readonly Dictionary<string, string> UnitNames = new()
    {
        ["km"] = "Kilometres", ["m"] = "Metres", ["cm"] = "Centimetres", ["mm"] = "Millimetres", ["mi"] = "Miles", ["ft"] = "Feet", ["in"] = "Inches", ["yd"] = "Yards",
        ["kg"] = "Kilograms", ["g"] = "Grams", ["lb"] = "Pounds", ["oz"] = "Ounces", ["°C"] = "Celsius", ["°F"] = "Fahrenheit", ["K"] = "Kelvin",
        ["l"] = "Litres", ["L"] = "Litres", ["ml"] = "Millilitres", ["gal"] = "Gallons", ["B"] = "Bytes", ["KB"] = "Kilobytes", ["MB"] = "Megabytes", ["GB"] = "Gigabytes",
        ["TB"] = "Terabytes", ["KiB"] = "Kibibytes", ["MiB"] = "Mebibytes", ["GiB"] = "Gibibytes", ["TiB"] = "Tebibytes", ["km/h"] = "Kilometres per hour", ["mph"] = "Miles per hour",
        ["s"] = "Seconds", ["min"] = "Minutes", ["h"] = "Hours", ["d"] = "Days",
    };

    private static volatile Dictionary<string, string>? currencies;

    /// <summary>ISO 4217 code → English name ("USD" → "US Dollar"), from the OS's region data.
    /// Built once off the UI thread (Warm), or on first use.</summary>
    public static void Warm()
    {
        if (currencies != null) return;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                var r = new RegionInfo(c.Name);
                if (r.ISOCurrencySymbol.Length == 3 && r.CurrencyEnglishName.Length > 0) map.TryAdd(r.ISOCurrencySymbol, r.CurrencyEnglishName);
            }
            catch (ArgumentException) { }
        }
        map["EUR"] = "Euro"; // otherwise whichever euro country comes first names it
        currencies = map;
    }

    private static string Label(string amount)
    {
        var space = amount.LastIndexOf(' ');
        if (space < 0) return "";
        var unit = amount[(space + 1)..];
        if (unit.Length == 3 && unit.All(char.IsAsciiLetterUpper))
        {
            if (currencies == null) Warm();
            if (currencies!.TryGetValue(unit, out var name)) return name;
        }
        return UnitNames.TryGetValue(unit, out var n) ? n : unit;
    }

    /// <summary>The card for a hit: answers carry one in Detail ("card␟left␟label␟right␟label");
    /// calculator and conversion results get one built from their title and subtitle.</summary>
    public static AnswerCard? For(Hit hit, string query)
    {
        if (hit.Detail is { } d && d.StartsWith("card\u001f", StringComparison.Ordinal))
        {
            var f = d.Split('\u001f');
            if (f.Length == 5) return new AnswerCard(f[1], f[2], f[3], f[4]);
        }
        switch (hit.Kind)
        {
            case Kind.Calc:
                var expr = hit.Subtitle.StartsWith("= ", StringComparison.Ordinal) ? hit.Subtitle[2..] : query.Trim();
                return new AnswerCard(expr, "Expression", hit.Title, "Result");
            case Kind.Convert:
                // "100 USD = 136.11 CAD · ECB 2026-09-30"
                var halves = hit.Subtitle.Split(" = ");
                var from = halves.Length > 0 && halves[0].Length > 0 ? halves[0] : query.Trim();
                var notes = hit.Subtitle.Split(" · ");
                var note = notes.Length > 1 ? notes[1] : "";
                var right = Label(hit.Title);
                return new AnswerCard(from, Label(from), hit.Title, note.Length == 0 ? right : $"{right} · {note}");
            default:
                return null;
        }
    }
}
