// Extension images for the palette's rows (a port of ExtIcons in macos/Sources/Extensions/ExtensionView.swift):
// files in the extension's assets folder (Raycast's name@dark.png variant first on the dark theme), absolute paths,
// data: URIs, http(s) URLs (fetched lazily, only for rows actually drawn, cached on disk, never for the private
// domains in settings.json's privateDomains, never in test runs), file icons, emoji or text used as an image, colour
// tiles ({color}) and Raycast's built-in Icon names, drawn as Segoe Fluent Icons glyphs. SVG goes through SvgLite.

using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BetterPalette.Extensions;

internal static class ExtensionIcons
{
    /// <summary>How a row shows an image: a glyph now (Segoe Fluent or emoji), an image now, or one loaded once drawn.</summary>
    public sealed record Plan(string Glyph, bool Emoji, ImageSource? Image, Action<Row>? Lazy);

    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new();
    private static readonly HashSet<string> Failed = new();
    private static HttpClient? http;

    private static string CacheDirectory => Path.Combine(Settings.LocalDirectory, "ext-icons");

    /// <summary>The plan for an icon spec (string, {source, fallback, tintColor}, {fileIcon}, {value, tooltip}, {color}).
    /// `shellIcon` loads a file's own icon (the palette's IconLoader).</summary>
    public static Plan For(JsonNode? spec, InstalledExtension ext, int px, Dispatcher ui, Action<string, Row>? shellIcon = null)
    {
        if (spec is JsonObject wrapped && wrapped["source"] == null && wrapped["fileIcon"] == null && wrapped["color"] == null && wrapped["value"] is { } inner) spec = inner;
        switch (spec)
        {
            case null:
                return new Plan("", false, null, null);
            case JsonValue v when v.TryGetValue<string>(out var s):
                return Resolve(s, s, ext, px, ui);
            case JsonObject o when o["fileIcon"]?.ToString() is { } path:
                var file = ExtensionHost.FilePath(path);
                return new Plan("", false, null, shellIcon == null ? null : row => shellIcon(file, row));
            case JsonObject o when o["color"] is { } color && o["source"] == null:
                return SvgLite.ParseColor(ColorString(color)) is { } c ? new Plan("", false, Swatch(c), null) : new Plan("", false, null, null);
            case JsonObject o:
                if (Sources(o["source"]) is { } src)
                {
                    var plan = Resolve(src.Light, src.Dark, ext, px, ui);
                    if (plan.Glyph.Length > 0 || plan.Image != null || plan.Lazy != null) return plan;
                }
                if (Sources(o["fallback"]) is { } fb) return Resolve(fb.Light, fb.Dark, ext, px, ui);
                return new Plan("", false, null, null);
            default:
                return new Plan("", false, null, null);
        }
    }

    internal static string ColorString(JsonNode color) =>
        color is JsonObject o ? (PaletteTheme.Current.IsLight ? o["light"] ?? o["raw"] ?? o["dark"] : o["dark"] ?? o["raw"] ?? o["light"])?.ToString() ?? "" : color.ToString();

    internal static (string Light, string Dark)? Sources(JsonNode? any)
    {
        if (any is JsonValue v && v.TryGetValue<string>(out var s)) return (s, s);
        if (any is not JsonObject src) return null;
        if (src["raw"]?.ToString() is { } raw) return (raw, raw);
        // {themed: {light, dark}} from Vicinae's serializer; a raw Raycast ImageLike has {light, dark}.
        var t = src["themed"] as JsonObject ?? (src["light"] != null || src["dark"] != null ? src : null);
        if (t == null) return null;
        var light = t["light"]?.ToString() ?? t["dark"]?.ToString();
        var dark = t["dark"]?.ToString() ?? light;
        return light != null && dark != null ? (light, dark) : null;
    }

    internal static readonly string[] ImageExtensions = { ".png", ".svg", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".bmp", ".tif", ".tiff" };

    private static Plan Resolve(string light, string dark, InstalledExtension ext, int px, Dispatcher ui)
    {
        // Raycast's "dark" source is the one for a dark background: the palette's theme picks (PaletteTheme.cs).
        bool lightTheme = PaletteTheme.Current.IsLight;
        var src = lightTheme ? (light.Length > 0 ? light : dark) : (dark.Length > 0 ? dark : light);
        if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return new Plan("", false, null, row => Remote(src, px, ui, row));
        if (src.StartsWith("data:", StringComparison.Ordinal))
            return new Plan("", false, null, row => Load("data:" + src.GetHashCode(), () => DataUri(src), px, ui, row));
        var path = ExtensionHost.FilePath(src);
        bool absolute = Path.IsPathRooted(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (absolute || ImageExtensions.Contains(extension))
        {
            var file = absolute ? path : Path.Combine(ext.Assets, path);
            if (!absolute && light == dark && !lightTheme)
            {
                // Raycast's convention: icon@dark.png next to icon.png.
                var alt = Path.Combine(ext.Assets, Path.ChangeExtension(path, null) + "@dark" + extension);
                if (File.Exists(alt)) file = alt;
            }
            return new Plan("", false, null, row => Load("file:" + file, () => File.Exists(file) ? File.ReadAllBytes(file) : null, px, ui, row));
        }
        // Emoji and other text used as an image (grid content "😀", accessory icons).
        if (src.Any(c => c > 127)) return new Plan(src, true, null, null);
        return new Plan(Glyph(src), false, null, null);
    }

    // ---- Loading -------------------------------------------------------------------------------------------------

    private static void Load(string key, Func<byte[]?> bytes, int px, Dispatcher ui, Row row)
    {
        var cacheKey = key + "@" + px + (PaletteTheme.Current.IsLight ? "L" : ""); // an SVG's currentColor follows the theme
        if (Cache.TryGetValue(cacheKey, out var hit)) { if (hit != null) row.Icon = hit; return; }
        if (Cache.Count > 800) Cache.Clear(); // row icons are small, but a long session shouldn't keep every one it ever drew
        Task.Run(() =>
        {
            ImageSource? image = null;
            try { image = bytes() is { } data ? Decode(data, px) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException) { }
            Cache[cacheKey] = image;
            if (image != null) ui.BeginInvoke(DispatcherPriority.Background, () => row.Icon = image);
        });
    }

    /// <summary>PNG, JPEG, GIF, ICO, BMP, TIFF (and WebP with the Store codec) through WIC; SVG through SvgLite.</summary>
    public static ImageSource? Decode(byte[] data, int px)
    {
        var head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512));
        if (head.Contains("<svg", StringComparison.OrdinalIgnoreCase) || head.TrimStart().StartsWith("<?xml", StringComparison.Ordinal))
        {
            return SvgLite.Render(Encoding.UTF8.GetString(data), px);
        }
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.StreamSource = new MemoryStream(data);
        bmp.DecodePixelWidth = px;
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    internal static byte[]? DataUri(string uri)
    {
        int comma = uri.IndexOf(',');
        if (comma < 0) return null;
        var meta = uri[..comma];
        var body = uri[(comma + 1)..];
        return meta.EndsWith(";base64", StringComparison.Ordinal) ? Convert.FromBase64String(body) : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(body));
    }

    /// <summary>A remote icon: from the disk cache, or fetched once (never in test runs, never for private domains).</summary>
    private static void Remote(string url, int px, Dispatcher ui, Row row)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        var file = Path.Combine(CacheDirectory, Fnv(url));
        if (File.Exists(file)) { Load("url:" + url, () => File.ReadAllBytes(file), px, ui, row); return; }
        if (!MayFetch(uri)) return;
        Load("url:" + url, () => RemoteBytes(url), px, ui, row);
    }

    /// <summary>Tests only: lets one tool (--ext-snapshot of an installed extension) fetch the images it draws.</summary>
    internal static bool AllowRemoteInTests { get; set; }

    /// <summary>Whether a remote image may be fetched: never in test runs, never from a private domain, not again after it failed.</summary>
    internal static bool MayFetch(Uri uri)
    {
        if (Settings.IsTestRun && !AllowRemoteInTests || IsPrivate(uri.Host)) return false;
        lock (Failed) return !Failed.Contains(uri.OriginalString);
    }

    internal static string RemoteCacheFile(string url) => Path.Combine(CacheDirectory, Fnv(url));

    /// <summary>A remote image's bytes: the disk cache, else one GET (4 MB at most), kept on disk. Never on the UI thread.</summary>
    internal static byte[]? RemoteBytes(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var file = RemoteCacheFile(url);
        try { if (File.Exists(file)) return File.ReadAllBytes(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (!MayFetch(uri)) return null;
        {
            http ??= new HttpClient(new SocketsHttpHandler { UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(10) };
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("BetterPalette");
            try
            {
                using var response = http.Send(request);
                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 4 << 20) { lock (Failed) Failed.Add(url); return null; }
                using var stream = response.Content.ReadAsStream();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                var data = copy.ToArray();
                Directory.CreateDirectory(CacheDirectory);
                File.WriteAllBytes(file, data);
                return data;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                lock (Failed) Failed.Add(url);
                return null;
            }
        }
    }

    /// <summary>settings.json's privateDomains (the Mac's key): no request ever goes to these hosts (or their subdomains).</summary>
    public static bool IsPrivate(string host)
    {
        if (Settings.Data.Extra?.GetValueOrDefault("privateDomains") is not { ValueKind: JsonValueKind.Array } list) return false;
        foreach (var d in list.EnumerateArray())
        {
            var rule = d.GetString()?.Trim().TrimStart('*', '.').ToLowerInvariant();
            if (string.IsNullOrEmpty(rule)) continue;
            if (host.Equals(rule, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + rule, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string Fnv(string s)
    {
        ulong h = 1469598103934665603; // FNV-1a, stable across launches (as on the Mac)
        foreach (var b in Encoding.UTF8.GetBytes(s)) h = (h ^ b) * 1099511628211;
        return h.ToString("x", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static ImageSource Swatch(Color color, double size = 22)
    {
        var rect = new Rect(size * 0.07, size * 0.07, size * 0.86, size * 0.86);
        var drawing = new GeometryDrawing(new SolidColorBrush(color), new Pen(PaletteTheme.Current.SwatchBorder.Brush, 1), new RectangleGeometry(rect, size * 0.23, size * 0.23));
        var image = new DrawingImage(new DrawingGroup { Children = { new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, size, size))), drawing } });
        image.Freeze();
        return image;
    }

    // ---- Raycast Icon names → Segoe Fluent Icons --------------------------------------------------------------------

    private static readonly Dictionary<string, string> Glyphs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["copy-clipboard"] = "", ["clipboard"] = "", ["link"] = "", ["globe"] = "", ["globe-01"] = "",
        ["star"] = "", ["star-circle"] = "", ["star-filled"] = "", ["stars"] = "", ["heart"] = "", ["heart-disabled"] = "",
        ["trash"] = "", ["pencil"] = "", ["plus"] = "", ["plus-circle"] = "", ["plus-circle-filled"] = "", ["plus-square"] = "",
        ["minus"] = "", ["minus-circle"] = "", ["check"] = "", ["checkmark"] = "", ["check-circle"] = "", ["check-list"] = "",
        ["xmark"] = "", ["x-mark-circle"] = "", ["x-mark-circle-filled"] = "", ["magnifying-glass"] = "", ["cog"] = "", ["gear"] = "",
        ["folder"] = "", ["new-folder"] = "", ["blank-document"] = "", ["document"] = "", ["new-document"] = "", ["save-document"] = "",
        ["finder"] = "", ["terminal"] = "", ["code"] = "", ["code-block"] = "", ["eye"] = "", ["eye-disabled"] = "",
        ["eye-dropper"] = "", ["lock"] = "", ["lock-unlocked"] = "", ["lock-disabled"] = "", ["key"] = "", ["person"] = "",
        ["person-circle"] = "", ["add-person"] = "", ["calendar"] = "", ["clock"] = "", ["stopwatch"] = "", ["alarm"] = "",
        ["bell"] = "", ["bell-disabled"] = "", ["bookmark"] = "", ["tag"] = "", ["info-01"] = "", ["info-circle"] = "",
        ["question-mark-circle"] = "", ["exclamationmark"] = "", ["warning"] = "", ["circle"] = "", ["circle-filled"] = "",
        ["dot"] = "", ["circle-ellipsis"] = "", ["ellipsis"] = "", ["arrow-right"] = "", ["arrow-left"] = "", ["arrow-up"] = "",
        ["arrow-down"] = "", ["arrow-ne"] = "", ["arrow-clockwise"] = "", ["arrow-counter-clockwise"] = "", ["rotate-clockwise"] = "",
        ["rotate-anti-clockwise"] = "", ["chevron-right"] = "", ["chevron-left"] = "", ["chevron-up"] = "", ["chevron-down"] = "",
        ["download"] = "", ["upload"] = "", ["house"] = "", ["image"] = "", ["camera"] = "", ["music"] = "", ["play"] = "",
        ["play-filled"] = "", ["pause"] = "", ["pause-filled"] = "", ["stop"] = "", ["stop-filled"] = "", ["envelope"] = "",
        ["message"] = "", ["phone"] = "", ["map"] = "", ["pin"] = "", ["pin-disabled"] = "", ["list"] = "", ["sidebar"] = "",
        ["app-window"] = "", ["app-window-list"] = "", ["app-window-grid-2x2"] = "", ["app-window-grid-3x3"] = "", ["window"] = "",
        ["bolt"] = "", ["cloud"] = "", ["sun"] = "", ["moon"] = "", ["wifi"] = "", ["battery"] = "", ["monitor"] = "",
        ["desktop"] = "", ["keyboard"] = "", ["mouse"] = "", ["hashtag"] = "", ["text"] = "", ["text-cursor"] = "",
        ["brush"] = "", ["filter"] = "", ["repeat"] = "", ["shuffle"] = "", ["power"] = "", ["logout"] = "", ["box"] = "",
        ["cart"] = "", ["credit-card"] = "", ["coin"] = "", ["coins"] = "", ["bug"] = "", ["video"] = "", ["microphone"] = "",
        ["speaker"] = "", ["speaker-on"] = "", ["speaker-off"] = "", ["calculator"] = "", ["flag"] = "", ["shield-01"] = "",
        ["fingerprint"] = "", ["airplane"] = "", ["layers"] = "", ["emoji"] = "", ["sparkles"] = "", ["print"] = "",
        ["reply"] = "", ["share"] = "", ["github"] = "", ["switch"] = "", ["wand"] = "", ["undo"] = "", ["redo"] = "",
        ["raycast-logo-neg"] = "", ["raycast-logo-pos"] = "", ["blank"] = "", ["building"] = "", ["car"] = "", ["compass"] = "",
    };

    /// <summary>A Raycast Icon name ("copy-clipboard", "star-16") as a Segoe Fluent Icons glyph; unknown names get a generic one.</summary>
    public static string Glyph(string name) =>
        Glyphs.TryGetValue(name.Replace("-16", "", StringComparison.Ordinal), out var g) ? g : "";

    /// <summary>Tests: whether a name maps to its own glyph.</summary>
    public static bool KnowsGlyph(string name) => Glyphs.ContainsKey(name);
}
