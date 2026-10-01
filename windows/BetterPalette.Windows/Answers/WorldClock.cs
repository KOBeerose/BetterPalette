// Time zones in the search, ported from macos/Sources/WorldClock.swift:
//   "time in tokyo", "tokyo time", "time in pst": the current time in another zone;
//   "paris vs tokyo", "diff new york paris", "3pm paris in tokyo", "9:30 in london": a conversion
//   between two zones (or from here), shown as an answer card.
//
// Zones are IANA ids ("Asia/Tokyo"). .NET 8 resolves them on Windows through ICU, which ships with
// Windows 10 1903 and later; FindZone falls back to the Windows id via TryConvertIanaIdToWindowsId.
// City names come from the IANA ids themselves (their last segment). On Windows GetSystemTimeZones
// returns Windows ids ("Tokyo Standard Time"), so each one is mapped to the IANA id of every region
// it covers ("W. Europe Standard Time" + IT → Europe/Rome). That map is built once, off the UI thread
// (Warm); until it's ready only the alias table below answers. Windows has no zone abbreviations
// like "JST", so labels show the UTC offset ("UTC+9") instead.

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using BetterPalette.Core;

namespace BetterPalette.Answers;

public static partial class WorldClock
{
    /// <summary>The Mac's aliases, plus big cities whose IANA id names another city.</summary>
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["pst"] = "America/Los_Angeles", ["pdt"] = "America/Los_Angeles", ["pt"] = "America/Los_Angeles", ["sf"] = "America/Los_Angeles",
        ["san francisco"] = "America/Los_Angeles", ["seattle"] = "America/Los_Angeles", ["est"] = "America/New_York", ["edt"] = "America/New_York",
        ["et"] = "America/New_York", ["nyc"] = "America/New_York", ["new york"] = "America/New_York", ["montreal"] = "America/Toronto",
        ["cst"] = "America/Chicago", ["mst"] = "America/Denver", ["cet"] = "Europe/Paris", ["cest"] = "Europe/Paris",
        ["bst"] = "Europe/London", ["uk"] = "Europe/London", ["jst"] = "Asia/Tokyo", ["ist"] = "Asia/Kolkata", ["india"] = "Asia/Kolkata",
        ["morocco"] = "Africa/Casablanca", ["rabat"] = "Africa/Casablanca", ["sydney"] = "Australia/Sydney", ["beijing"] = "Asia/Shanghai",
        // Windows-only extras: the alias table is all there is until Warm() finishes, so cover the usual ones.
        ["london"] = "Europe/London", ["paris"] = "Europe/Paris", ["tokyo"] = "Asia/Tokyo", ["berlin"] = "Europe/Berlin",
        ["madrid"] = "Europe/Madrid", ["rome"] = "Europe/Rome", ["amsterdam"] = "Europe/Amsterdam", ["dubai"] = "Asia/Dubai",
        ["singapore"] = "Asia/Singapore", ["hong kong"] = "Asia/Hong_Kong", ["shanghai"] = "Asia/Shanghai", ["seoul"] = "Asia/Seoul",
        ["toronto"] = "America/Toronto", ["vancouver"] = "America/Vancouver", ["chicago"] = "America/Chicago", ["denver"] = "America/Denver",
        ["los angeles"] = "America/Los_Angeles", ["la"] = "America/Los_Angeles", ["casablanca"] = "Africa/Casablanca",
        ["mumbai"] = "Asia/Kolkata", ["delhi"] = "Asia/Kolkata", ["new delhi"] = "Asia/Kolkata", ["bangalore"] = "Asia/Kolkata",
        ["melbourne"] = "Australia/Melbourne", ["auckland"] = "Pacific/Auckland", ["sao paulo"] = "America/Sao_Paulo",
        ["mexico city"] = "America/Mexico_City", ["lisbon"] = "Europe/Lisbon", ["dublin"] = "Europe/Dublin", ["zurich"] = "Europe/Zurich",
        ["istanbul"] = "Europe/Istanbul", ["moscow"] = "Europe/Moscow", ["cairo"] = "Africa/Cairo", ["hawaii"] = "Pacific/Honolulu",
        ["honolulu"] = "Pacific/Honolulu", ["boston"] = "America/New_York", ["miami"] = "America/New_York", ["austin"] = "America/Chicago",
    };

    private static volatile Dictionary<string, string>? cities;
    private static readonly ConcurrentDictionary<string, TimeZoneInfo?> zoneCache = new(StringComparer.OrdinalIgnoreCase);
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>Builds the city → IANA id map. Call once off the UI thread (tens of ms on Windows).</summary>
    public static void Warm()
    {
        if (cities != null) return;
        var map = new Dictionary<string, string>();
        void Add(string iana)
        {
            var city = iana.Split('/').Last().Replace('_', ' ').ToLowerInvariant();
            if (city.Length > 0 && iana.Contains('/')) map.TryAdd(city, iana);
        }
        List<string>? regions = null;
        foreach (var tz in TimeZoneInfo.GetSystemTimeZones())
        {
            if (tz.Id.Contains('/')) { Add(tz.Id); continue; } // macOS/Linux: already IANA ids
            // Windows: one Windows zone covers many IANA zones, one per region ("Romance Standard Time" + ES → Europe/Madrid).
            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(tz.Id, out var main)) Add(main);
            regions ??= Regions();
            foreach (var region in regions)
            {
                if (TimeZoneInfo.TryConvertWindowsIdToIanaId(tz.Id, region, out var iana)) Add(iana);
            }
        }
        cities = map;
    }

    private static List<string> Regions()
    {
        var output = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try { var r = new RegionInfo(c.Name).TwoLetterISORegionName; if (r.Length == 2) output.Add(r); }
            catch (ArgumentException) { }
        }
        return output.ToList();
    }

    /// <summary>For --selftest: how many city names resolve (0 until Warm has run).</summary>
    public static int CityCount => cities?.Count ?? 0;

    /// <summary>An IANA id → TimeZoneInfo, or null when this machine can't resolve it (no ICU).</summary>
    public static TimeZoneInfo? FindZone(string iana) => zoneCache.GetOrAdd(iana, id =>
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or System.Security.SecurityException) { }
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windows))
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(windows); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or System.Security.SecurityException) { }
        }
        return null;
    });

    private static string? IdFor(string place) =>
        Aliases.TryGetValue(place, out var id) ? id : cities is { } map && map.TryGetValue(place, out var city) ? city : null;

    private static string NameOf(string iana) => iana.Split('/').Last().Replace('_', ' ');

    /// <summary>"UTC+9", "UTC−3:30", "UTC" for a zone at an instant.</summary>
    public static string OffsetLabel(TimeZoneInfo zone, DateTime utc)
    {
        var o = zone.GetUtcOffset(utc);
        if (o == TimeSpan.Zero) return "UTC";
        var sign = o < TimeSpan.Zero ? "−" : "+";
        o = o.Duration();
        return o.Minutes == 0 ? $"UTC{sign}{o.Hours}" : $"UTC{sign}{o.Hours}:{o.Minutes:00}";
    }

    /// <summary>Answer-card data in Hit.Detail (the palette draws it): left, left label, right, right label.</summary>
    public static string Card(string left, string leftLabel, string right, string rightLabel) =>
        string.Join('\u001f', "card", left, leftLabel, right, rightLabel);

    /// <summary>"time in tokyo": the time there now, with the difference from here.</summary>
    public static Hit? Hit(string query, DateTime? nowUtc = null, TimeZoneInfo? here = null)
    {
        var q = query.ToLowerInvariant().Trim();
        string? place = null;
        foreach (var prefix in new[] { "time in ", "what time in ", "time at ", "now in " })
        {
            if (q.StartsWith(prefix, StringComparison.Ordinal)) place = q[prefix.Length..];
        }
        if (place == null && q.EndsWith(" time", StringComparison.Ordinal)) place = q[..^5];
        place = place?.Trim();
        if (string.IsNullOrEmpty(place) || IdFor(place) is not { } id || FindZone(id) is not { } zone) return null;
        var now = nowUtc ?? DateTime.UtcNow;
        here ??= TimeZoneInfo.Local;
        var there = TimeZoneInfo.ConvertTimeFromUtc(now, zone);
        int offset = (int)((zone.GetUtcOffset(now) - here.GetUtcOffset(now)).TotalSeconds / 3600);
        var diff = offset == 0 ? "same time as here" : $"{(offset > 0 ? "+" : "")}{offset}h from here";
        var name = NameOf(id);
        var text = $"{there.ToString("ddd, MMM d", Culture)}, {there.ToString("t", Culture)}";
        return new Hit(Kind.Glance, text, $"{name} · {OffsetLabel(zone, now)} · {diff}", $"copy:{text} ({name})")
        {
            Detail = Card(Time(now, here, here), $"Here · {OffsetLabel(here, now)}", Time(now, zone, here), $"{name} · {OffsetLabel(zone, now)} · {diff}"),
        };
    }

    /// <summary>The time in `zone`, with the weekday when it's another day than here.</summary>
    private static string Time(DateTime utc, TimeZoneInfo zone, TimeZoneInfo here)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        var mine = TimeZoneInfo.ConvertTimeFromUtc(utc, here);
        var t = local.ToString("t", Culture);
        return local.Date != mine.Date ? local.ToString("ddd ", Culture) + t : t;
    }

    private sealed record Place(TimeZoneInfo Zone, string Name);

    private static Place? Zone(string name, TimeZoneInfo here)
    {
        var n = name.Trim();
        if (n is "here" or "local" or "me") return new Place(here, "Here");
        if (n is "utc" or "gmt") return new Place(TimeZoneInfo.Utc, n.ToUpperInvariant());
        if (IdFor(n) is not { } id || FindZone(id) is not { } z) return null;
        // "pst" → PST, "new york" → New York
        return new Place(z, n.Length <= 3 ? n.ToUpperInvariant() : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n));
    }

    /// <summary>Splits "new york paris" into two places that both resolve.</summary>
    private static (Place, Place)? TwoZones(IReadOnlyList<string> words, TimeZoneInfo here)
    {
        for (int i = 1; i < words.Count; i++)
        {
            if (Zone(string.Join(' ', words.Take(i)), here) is { } a && Zone(string.Join(' ', words.Skip(i)), here) is { } b) return (a, b);
        }
        return null;
    }

    [GeneratedRegex(@"^(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    /// <summary>"3pm paris in tokyo", "9:30 in london", "paris vs tokyo", "diff new york paris".</summary>
    public static Hit? Conversion(string query, DateTime? nowUtc = null, TimeZoneInfo? here = null)
    {
        var q = query.ToLowerInvariant().Trim();
        var now = nowUtc ?? DateTime.UtcNow;
        here ??= TimeZoneInfo.Local;
        var m = TimePattern().Match(q);
        if (m.Success && (m.Groups[2].Success || m.Groups[3].Success)) // "3pm", "15:30", but not "5 km"
        {
            int hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            if (m.Groups[3].Success)
            {
                bool pm = m.Groups[3].Value == "pm";
                if (hour == 12) hour = pm ? 12 : 0; else if (pm) hour += 12;
            }
            if (hour >= 24 || minute >= 60) return null;
            var rest = m.Groups[4].Value;
            var from = new Place(here, "Here");
            Place? to = null;
            foreach (var sep in new[] { " in ", " to " })
            {
                var parts = (" " + rest).Split(sep);
                if (parts.Length != 2) continue;
                var left = parts[0].Trim();
                if (left.Length > 0)
                {
                    if (Zone(left, here) is not { } z) return null;
                    from = z;
                }
                to = Zone(parts[1], here);
            }
            if (to == null) return null;
            // That time today, on the clock in `from`.
            var fromNow = TimeZoneInfo.ConvertTimeFromUtc(now, from.Zone);
            var wall = new DateTime(fromNow.Year, fromNow.Month, fromNow.Day, hour, minute, 0, DateTimeKind.Unspecified);
            if (from.Zone.IsInvalidTime(wall)) wall = wall.AddHours(1); // inside a spring-forward gap
            DateTime at;
            try { at = TimeZoneInfo.ConvertTimeToUtc(wall, from.Zone); }
            catch (ArgumentException) { return null; }
            return Result(at, from, to, here);
        }
        foreach (var sep in new[] { " vs ", " vs. ", " versus ", " and " })
        {
            if (!q.Contains(sep, StringComparison.Ordinal)) continue;
            var parts = q.Split(sep);
            if (parts.Length == 2 && Zone(parts[0], here) is { } a && Zone(parts[1], here) is { } b) return Result(now, a, b, here);
        }
        foreach (var prefix in new[] { "time difference ", "difference ", "diff " })
        {
            if (!q.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var words = q[prefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("and" or "vs" or "to")).ToList();
            if (TwoZones(words, here) is { } pair) return Result(now, pair.Item1, pair.Item2, here);
        }
        return null;
    }

    private static Hit Result(DateTime utc, Place from, Place to, TimeZoneInfo here)
    {
        double hours = (to.Zone.GetUtcOffset(utc) - from.Zone.GetUtcOffset(utc)).TotalHours;
        var diff = hours == 0 ? "same time"
            : (hours > 0 ? "+" : "−") + (hours % 1 == 0 ? $"{(int)Math.Abs(hours)}h" : Math.Abs(hours).ToString("0.0", CultureInfo.InvariantCulture) + "h");
        string left = Time(utc, from.Zone, here), right = Time(utc, to.Zone, here);
        return new Hit(Kind.Glance, right, $"{left} {from.Name} = {right} {to.Name} ({diff})", $"copy:{right} {to.Name}")
        {
            Detail = Card(left, $"{from.Name} · {OffsetLabel(from.Zone, utc)}", right, $"{to.Name} · {OffsetLabel(to.Zone, utc)} · {diff}"),
        };
    }
}
