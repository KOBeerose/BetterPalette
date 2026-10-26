// Brand Icons: simple-icons (CC0; logos are trademarks of their owners), packed by build.ps1 into
// data\logos.json (slug, title, hex, aliases, offset, length) and data\logos.svgpack (every SVG back to
// back), the same files the Mac build makes. Loaded on first use, not at launch; the pack is memory-mapped.
// Each simple-icons SVG is one 24×24 path, which WPF's own path parser reads: no SVG library needed.

using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Core;

namespace BetterPalette;

internal sealed record Logo(string Slug, string Title, string Hex, string[] Aliases, long Offset, int Length);

internal static partial class LogoCatalog
{
    private static Dictionary<string, Logo>? bySlug;
    private static MemoryMappedFile? pack;
    private static MemoryMappedViewAccessor? view;
    private static readonly Dictionary<string, Geometry?> Paths = new();
    private static readonly object Gate = new();

    public static IReadOnlyDictionary<string, Logo> All => bySlug ?? (IReadOnlyDictionary<string, Logo>)new Dictionary<string, Logo>();

    /// <summary>Reads logos.json and maps the pack; adds every logo to `index` (title, then slug and aliases as keywords).</summary>
    public static int Load(CoreIndex index)
    {
        lock (Gate)
        {
            var json = Path.Combine(Providers.DataDirectory, "logos.json");
            var file = Path.Combine(Providers.DataDirectory, "logos.svgpack");
            if (!File.Exists(json) || !File.Exists(file)) { bySlug = new(); return 0; }
            using var doc = JsonDocument.Parse(File.ReadAllBytes(json));
            var map = new Dictionary<string, Logo>(StringComparer.Ordinal);
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var logo = new Logo(
                    e.GetProperty("slug").GetString()!, e.GetProperty("title").GetString()!, e.GetProperty("hex").GetString() ?? "888888",
                    e.TryGetProperty("aliases", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray() : Array.Empty<string>(),
                    e.GetProperty("o").GetInt64(), e.GetProperty("n").GetInt32());
                map[logo.Slug] = logo;
                index.Add(Kind.Logo, logo.Title, $"#{logo.Hex} · {logo.Slug}", "logo:" + logo.Slug, string.Join(' ', new[] { logo.Slug }.Concat(logo.Aliases)));
            }
            pack ??= MemoryMappedFile.CreateFromFile(file, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            view ??= pack.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            bySlug = map;
            return map.Count;
        }
    }

    public static string? Svg(string slug)
    {
        lock (Gate)
        {
            if (bySlug == null || view == null || !bySlug.TryGetValue(slug, out var logo)) return null;
            var bytes = new byte[logo.Length];
            view.ReadArray(logo.Offset, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
    }

    [GeneratedRegex("<path[^>]*\\sd=\"([^\"]+)\"")]
    private static partial Regex PathData();

    /// <summary>The logo's outline in its 24×24 box, parsed once and frozen; null if it can't be read.</summary>
    public static Geometry? Outline(string slug)
    {
        lock (Gate) { if (Paths.TryGetValue(slug, out var cached)) return cached; }
        Geometry? geometry = null;
        if (Svg(slug) is { } svg && PathData().Match(svg) is { Success: true } m)
        {
            try
            {
                geometry = Geometry.Parse(m.Groups[1].Value);
                geometry.Freeze();
            }
            catch (FormatException) { }
        }
        lock (Gate)
        {
            if (Paths.Count > 512) Paths.Clear(); // bounded: a screenful of thumbnails and the preview
            Paths[slug] = geometry;
        }
        return geometry;
    }

    /// <summary>The brand colour, or a light grey when it's too dark to read on the dark palette (black logos), a dark grey
    /// when it's too light for the light one (white logos). `light`: the palette's theme by default (PaletteTheme.cs).</summary>
    public static Color DisplayColor(string hex, bool? light = null)
    {
        var c = Parse(hex);
        double luminance = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
        if (light ?? PaletteTheme.Current.IsLight) return luminance > 0.85 ? Color.FromRgb(0x3A, 0x3A, 0x3C) : c;
        return luminance < 0.22 ? Color.FromRgb(0xE5, 0xE5, 0xEA) : c;
    }

    public static Color Parse(string hex) =>
        hex.Length == 6 && int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var v)
            ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v) : Color.FromRgb(0x88, 0x88, 0x88);

    /// <summary>The logo in its display colour as a frozen `px`-square bitmap: a Brand Icons tile, made on a tile worker
    /// (the outline is frozen, so any thread may draw it).</summary>
    public static BitmapSource? Bitmap(string slug, int px)
    {
        if (!All.TryGetValue(slug, out var logo) || Outline(slug) is not { } outline) return null;
        var brush = new SolidColorBrush(DisplayColor(logo.Hex));
        brush.Freeze();
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / 24.0, px / 24.0));
            dc.DrawGeometry(brush, null, outline);
        }
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The palette hid: the parsed outlines go (the pack stays mapped; it's the OS's to page out).</summary>
    public static void Trim()
    {
        lock (Gate) Paths.Clear();
    }

    /// <summary>Tests: how many parsed outlines are held.</summary>
    internal static int CachedOutlines { get { lock (Gate) return Paths.Count; } }

    /// <summary>A transparent PNG of the logo in its brand colour, `px` square (Copy PNG).</summary>
    public static byte[]? Png(string slug, int px, string hex)
    {
        if (Outline(slug) is not { } outline) return null;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / 24.0, px / 24.0));
            dc.DrawGeometry(new SolidColorBrush(Parse(hex)), null, outline);
        }
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
