// Search Fonts (port of the Mac's fonts mode): every installed family, each row drawn in its own font,
// and a preview of its styles. Fonts.SystemFontFamilies scans the Fonts folder, so the list is built once
// on a background thread the first time the mode opens; rows then only create a FontFamily per visible
// row (WPF loads the glyphs lazily, at render time).

using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace BetterPalette;

internal sealed record FontEntry(string Name, string Source, int Styles);

internal static class FontCatalog
{
    private static volatile List<FontEntry>? families;
    private static Task? loading;
    private static readonly Dictionary<string, FontFamily> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly XmlLanguage English = XmlLanguage.GetLanguage("en-us");

    public static IReadOnlyList<FontEntry>? Families => families;

    /// <summary>Starts the scan (once); `done` runs on the UI thread when it finishes.</summary>
    public static void Load(System.Windows.Threading.Dispatcher ui, Action done)
    {
        if (families != null) { done(); return; }
        loading ??= Task.Run(Scan);
        loading.ContinueWith(_ => ui.BeginInvoke(done), TaskScheduler.Default);
    }

    /// <summary>Synchronous, for --selftest.</summary>
    public static IReadOnlyList<FontEntry> LoadNow()
    {
        if (families == null) Scan();
        return families!;
    }

    private static void Scan()
    {
        var list = new List<FontEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var family in Fonts.SystemFontFamilies)
            {
                var name = DisplayName(family);
                if (name.Length == 0 || name.StartsWith('@') || !seen.Add(name)) continue; // "@" = vertical CJK variants
                int styles;
                try { styles = family.GetTypefaces().Count; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FormatException) { styles = 0; }
                list.Add(new FontEntry(name, family.Source, styles));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        finally
        {
            // Whatever was found, so the mode never stays on "Loading fonts…".
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            families = list;
        }
    }

    private static string DisplayName(FontFamily family)
    {
        if (family.FamilyNames.TryGetValue(English, out var en) && en.Length > 0) return en;
        foreach (var n in family.FamilyNames.Values) if (n.Length > 0) return n;
        // Source is the family name for system fonts, or "file:///…#Name" for fonts loaded from a file.
        var source = family.Source;
        var hash = source.LastIndexOf('#');
        return hash >= 0 ? source[(hash + 1)..] : source;
    }

    /// <summary>The family to draw a row in. Called on the UI thread for realized rows only; cached.</summary>
    public static FontFamily Family(FontEntry entry)
    {
        if (!Cache.TryGetValue(entry.Source, out var f))
        {
            try { f = new FontFamily(entry.Source); }
            catch (ArgumentException) { f = new FontFamily("Segoe UI"); }
            Cache[entry.Source] = f;
        }
        return f;
    }

    /// <summary>The family's faces (Regular, Bold, Italic…), at most `max`.</summary>
    public static List<(string Style, FontWeight Weight, FontStyle Slant, FontStretch Stretch)> Styles(FontEntry entry, int max = 10)
    {
        var output = new List<(string, FontWeight, FontStyle, FontStretch)>();
        try
        {
            // Regular first, then by weight, as Font Book and the Settings app list them.
            foreach (var face in Family(entry).GetTypefaces().OrderBy(t => t.Style != FontStyles.Normal).ThenBy(t => t.Stretch.ToOpenTypeStretch()).ThenBy(t => t.Weight.ToOpenTypeWeight()))
            {
                var style = face.FaceNames.TryGetValue(English, out var n) ? n : face.FaceNames.Values.FirstOrDefault() ?? "Regular";
                output.Add((style, face.Weight, face.Style, face.Stretch));
                if (output.Count >= max) break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FormatException) { }
        if (output.Count == 0) output.Add(("Regular", FontWeights.Normal, FontStyles.Normal, FontStretches.Normal));
        return output;
    }
}
