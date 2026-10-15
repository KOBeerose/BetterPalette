// The Settings window's pages as the Mac has them: shared/settings-pages.json (embedded in the exe) gives each page's
// sidebar group, title, one-line subtitle, search words, icon and tile colours, in order. Read once, on the first
// open of Settings. research/settings-design.md says what's shared and why.

using System.Globalization;
using System.Text.Json;
using System.Windows.Media;

namespace BetterPalette;

internal static class SettingsPages
{
    /// <summary>The shared page ids and the Settings window's page names (PanelFor) for the pages Windows has.</summary>
    private static readonly Dictionary<string, string> WindowsIds = new()
    {
        ["general"] = "General", ["palette"] = "Palette", ["commands"] = "Commands", ["keywords"] = "Keywords", ["importing"] = "Import",
        ["privacy"] = "Privacy", ["about"] = "About", ["ai"] = "Ai", ["clipboard"] = "Clipboard", ["snippets"] = "Snippets",
        ["quicklinks"] = "Quicklinks", ["windows"] = "Windows", ["extensions"] = "Extensions",
    };

    private static IReadOnlyList<NavEntry>? pages;

    /// <summary>Windows' pages in sidebar order, the "windows" overrides applied.</summary>
    public static IReadOnlyList<NavEntry> Windows => pages ??= Load();

    private static List<NavEntry> Load()
    {
        using var stream = typeof(SettingsPages).Assembly.GetManifestResourceStream("settings-pages.json")
                           ?? throw new InvalidOperationException("settings-pages.json isn't embedded");
        using var doc = JsonDocument.Parse(stream);
        var groups = doc.RootElement.GetProperty("groups").EnumerateArray()
            .Select(g => (Id: g.GetProperty("id").GetString()!, Title: g.GetProperty("title").GetString()!)).ToList();
        var output = new List<NavEntry>();
        foreach (var (groupId, groupTitle) in groups)
        {
            foreach (var p in doc.RootElement.GetProperty("pages").EnumerateArray())
            {
                if (p.GetProperty("group").GetString() != groupId) continue;
                if (p.TryGetProperty("platforms", out var platforms) && !platforms.EnumerateArray().Any(x => x.GetString() == "windows")) continue;
                if (!WindowsIds.TryGetValue(p.GetProperty("id").GetString()!, out var id)) continue;
                string Field(string name) =>
                    (p.TryGetProperty("windows", out var o) && o.TryGetProperty(name, out var v) ? v : p.GetProperty(name)).GetString() ?? "";
                var colors = p.GetProperty("colors").EnumerateArray().Select(c => Hex(c.GetString()!)).ToArray();
                output.Add(new NavEntry(id, Field("title"), ((char)int.Parse(p.GetProperty("glyph").GetString()!, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString())
                {
                    Group = groupTitle, Subtitle = Field("summary"), Keywords = Field("keywords"), Tile = TileBrush(colors[0], colors[^1]),
                });
            }
        }
        return output;
    }

    /// <summary>A tile's gradient, top to bottom, as the Mac's IconTile draws it.</summary>
    public static Brush TileBrush(Color top, Color bottom)
    {
        var brush = new LinearGradientBrush(top, bottom, 90);
        brush.Freeze();
        return brush;
    }

    public static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
