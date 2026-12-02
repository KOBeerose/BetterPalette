// Site icons for link rows: clipboard links, quicklinks, URLs, bangs and web searches (port of macos/Sources/Favicons.swift).
// Privacy (CLAUDE.md): fetched only from the site's own origin, never from a third-party favicon service, and never for
// hosts on the private-domain list (Settings → Privacy). The Mac's rule syntax:
//   "acme"      any host with a "acme" label (acme.example.net, x.acme.example.org, …)
//   "corp.com"  that domain and its subdomains
//   "!acme.example.com" an exception: acme.example.com and www.acme.example.com may be fetched
// The order: https://host/favicon.ico, then the home page's <link rel="icon"> when it points at the same site
// (the same host, or it with or without "www."). A redirect is followed only within the site. No cookies are sent or
// kept. Icons are cached as 32 px PNGs in %LOCALAPPDATA%\BetterPalette\favicons; a miss is remembered for a day.
// Everything runs off the UI thread, and only for rows on screen (Row.LazyIcon). Test runs never touch the network.
// The redirect check after /favicon.ico follows PowerToys' bookmark favicons (.examples/powertoys/src/modules/cmdpal/ext/
// Microsoft.CmdPal.Ext.Bookmark/Services/FaviconLoader.cs:43-67), narrowed to the same site.

using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Favicons
{
    private static readonly Dictionary<string, ImageSource> memory = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<Action<ImageSource>>> inFlight = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object gate = new();
    private const int Pixels = 32;
    private const int MaxBytes = 512 * 1024;

    public static string CacheDirectory => Path.Combine(Settings.LocalDirectory, "favicons");

    private static HttpClient? http;
    private static HttpClient Http => http ??= new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, // followed by hand, within the site only
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = TimeSpan.FromSeconds(4),
        DefaultRequestHeaders = { { "User-Agent", "BetterPalette" } },
    };

    // ---- The rules (pure) ----------------------------------------------------------------------------------

    /// <summary>The Mac's isPrivate(_:rules:).</summary>
    public static bool IsPrivate(string host, IEnumerable<string> rules)
    {
        var h = host.ToLowerInvariant().TrimEnd('.');
        var labels = h.Split('.');
        var list = rules.Select(r => r.Trim().ToLowerInvariant()).Where(r => r.Length > 0).ToList();
        bool blocked = list.Where(r => !r.StartsWith('!')).Any(r => r.Contains('.') ? h == r || h.EndsWith("." + r, StringComparison.Ordinal) : labels.Contains(r));
        if (!blocked) return false;
        foreach (var exception in list.Where(r => r.StartsWith('!')).Select(r => r[1..].Trim()))
        {
            if (h == exception || h == "www." + exception) return false;
        }
        return true;
    }

    /// <summary>The host to fetch an icon for: http(s) links only, never a private one, never a bare IP or localhost.</summary>
    public static string? HostFor(string link, IEnumerable<string> rules)
    {
        if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) return null;
        var host = uri.IdnHost.ToLowerInvariant();
        if (host.Length == 0 || uri.HostNameType is not UriHostNameType.Dns || !host.Contains('.') || host.EndsWith(".local", StringComparison.Ordinal)) return null;
        return IsPrivate(host, rules) ? null : host;
    }

    /// <summary>Where the icon is looked for first: the site's own /favicon.ico (https; the Mac does the same).</summary>
    public static Uri FaviconUrl(string host) => new($"https://{host}/favicon.ico");

    /// <summary>The same site: the same host, or it with or without "www.", over http(s).</summary>
    public static bool SameSite(Uri candidate, string host)
    {
        if (candidate.Scheme != Uri.UriSchemeHttps && candidate.Scheme != Uri.UriSchemeHttp) return false;
        static string Bare(string h) => h.StartsWith("www.", StringComparison.Ordinal) ? h[4..] : h;
        return Bare(candidate.IdnHost.ToLowerInvariant()) == Bare(host.ToLowerInvariant());
    }

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LinkTag();

    [GeneratedRegex(@"\b(rel|href|type|sizes)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();

    /// <summary>The home page's icon links that point at the same site, best first: PNG/ICO icons by size (32 px or more first),
    /// then apple-touch-icon. SVG is skipped (WPF can't draw it). Relative hrefs resolve against the page.</summary>
    public static List<Uri> IconLinks(string html, Uri page)
    {
        var found = new List<(Uri Url, int Score)>();
        foreach (Match tag in LinkTag().Matches(html.Length > 200_000 ? html[..200_000] : html))
        {
            var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Attribute().Matches(tag.Value))
            {
                attrs.TryAdd(m.Groups[1].Value.ToLowerInvariant(), WebUtility.HtmlDecode(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value));
            }
            if (!attrs.TryGetValue("rel", out var rel) || !attrs.TryGetValue("href", out var href)) continue;
            var rels = rel.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool touch = rels.Contains("apple-touch-icon") || rels.Contains("apple-touch-icon-precomposed");
            if (!rels.Contains("icon") && !touch) continue;
            if (attrs.GetValueOrDefault("type", "").Contains("svg", StringComparison.OrdinalIgnoreCase) || href.Split('?')[0].EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
            if (!Uri.TryCreate(page, href.Trim(), out var url) || !SameSite(url, page.IdnHost)) continue;
            int size = attrs.TryGetValue("sizes", out var sizes) && int.TryParse(sizes.Split('x', 'X')[0], out var s) ? s : touch ? 180 : 16;
            int score = touch ? 1000 : size >= Pixels ? 2000 - size : 500 + size; // the smallest icon of 32 px or more, then larger ones, then touch icons
            found.Add((url, score));
        }
        return found.OrderByDescending(f => f.Score).Select(f => f.Url).Distinct().ToList();
    }

    public static string CacheFile(string host) => Path.Combine(CacheDirectory, host + ".png");
    private static string MissFile(string host) => Path.Combine(CacheDirectory, host + ".none");

    // ---- Loading -----------------------------------------------------------------------------------------------

    /// <summary>For a row on screen: the icon at once if it's in memory, else read from disk or fetched off the UI thread and
    /// handed to `loaded` on the UI thread. Returns false when no icon will come (not a web link, private, a recent miss).</summary>
    public static bool Request(string link, Dispatcher ui, Action<ImageSource> loaded)
    {
        if (HostFor(link, Settings.Data.PrivateDomains) is not { } host) return false;
        lock (gate)
        {
            if (memory.TryGetValue(host, out var hit)) { loaded(hit); return true; }
            if (inFlight.TryGetValue(host, out var waiting)) { waiting.Add(loaded); return true; }
            inFlight[host] = new List<Action<ImageSource>> { loaded };
        }
        Task.Run(async () =>
        {
            ImageSource? image = null;
            try { image = FromDisk(host) ?? (Settings.IsTestRun || RecentMiss(host) ? null : await Fetch(host)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException or NotSupportedException or FormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException) { }
            List<Action<ImageSource>> callbacks;
            lock (gate)
            {
                callbacks = inFlight.Remove(host, out var list) ? list : new();
                if (image != null) memory[host] = image;
            }
            if (image != null) _ = ui.BeginInvoke(() => { foreach (var c in callbacks) c(image); });
        });
        return true;
    }

    private static bool RecentMiss(string host)
    {
        var miss = MissFile(host);
        return File.Exists(miss) && DateTime.UtcNow - File.GetLastWriteTimeUtc(miss) < TimeSpan.FromDays(1);
    }

    private static ImageSource? FromDisk(string host)
    {
        var file = CacheFile(host);
        if (!File.Exists(file)) return null;
        return Decode(File.ReadAllBytes(file));
    }

    /// <summary>For --verify-live: told every URL just before it's requested.</summary>
    internal static Action<Uri>? RequestObserver { get; set; }

    internal static async Task<ImageSource?> Fetch(string host)
    {
        var candidates = new List<Uri> { FaviconUrl(host) };
        var image = await TryImage(candidates[0], host);
        if (image == null && await GetSameSite(new Uri($"https://{host}/"), host, "text/html") is { } page)
        {
            var html = System.Text.Encoding.UTF8.GetString(page.Bytes);
            foreach (var url in IconLinks(html, page.Url).Take(3))
            {
                if ((image = await TryImage(url, host)) != null) break;
            }
        }
        Directory.CreateDirectory(CacheDirectory);
        if (image == null) { await File.WriteAllBytesAsync(MissFile(host), Array.Empty<byte>()); return null; }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Create(CacheFile(host))) encoder.Save(file);
        return image;
    }

    private static async Task<BitmapSource?> TryImage(Uri url, string host) =>
        await GetSameSite(url, host, "image/*") is { } got ? Decode(got.Bytes) : null;

    /// <summary>GET within the site: redirects followed (up to 3) only while they stay on it; at most MaxBytes; 200 only.</summary>
    private static async Task<(Uri Url, byte[] Bytes)?> GetSameSite(Uri url, string host, string accept)
    {
        for (int hop = 0; hop < 4; hop++)
        {
            if (!SameSite(url, host)) return null;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Accept", accept);
            RequestObserver?.Invoke(url);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                url = next.IsAbsoluteUri ? next : new Uri(url, next);
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > MaxBytes) return null;
            using var stream = await response.Content.ReadAsStreamAsync();
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int n;
            while ((n = await stream.ReadAsync(chunk)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > MaxBytes) return null;
            }
            return (url, buffer.ToArray());
        }
        return null;
    }

    /// <summary>PNG, ICO (the frame nearest 32 px), JPEG, GIF or BMP, scaled to 32 px and frozen; null if it isn't an image.</summary>
    public static BitmapSource? Decode(byte[] bytes)
    {
        if (bytes.Length < 16) return null;
        try
        {
            var decoder = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - Pixels) + (f.PixelWidth < Pixels ? 1000 : 0)).First();
            if (frame.PixelWidth < 8 || frame.PixelHeight < 8) return null;
            BitmapSource result = frame;
            if (frame.PixelWidth != Pixels)
            {
                double scale = (double)Pixels / Math.Max(frame.PixelWidth, frame.PixelHeight);
                result = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            }
            var converted = new FormatConvertedBitmap(result, PixelFormats.Pbgra32, null, 0);
            var copy = new WriteableBitmap(converted);
            copy.Freeze();
            return copy;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>For the self-test: forget what's in memory (the disk cache stays).</summary>
    internal static void ClearMemory() { lock (gate) memory.Clear(); }
}

public partial class PaletteWindow
{
    /// <summary>A link row's icon: the site's favicon once it's cached or fetched (the glyph until then, and for private hosts).</summary>
    private Action<Row> FaviconIcon(string link) => r => Favicons.Request(link, Dispatcher, image => r.Icon = image);
}
