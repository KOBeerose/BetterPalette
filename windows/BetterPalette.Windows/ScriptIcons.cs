// Script commands' URL icons (ROADMAP 6.23): `@raycast.icon https://…` (or iconDark) is fetched once, when the row is
// first drawn, into %LOCALAPPDATA%\BetterPalette\script-icons, and read from there afterwards. Bounded: https only,
// never a private domain (privateDomains), a bare IP or localhost (Favicons.HostFor's rules); no cookies, no
// redirects; an image/* answer (not SVG, which WPF can't draw) of at most 256 KB; at most 100 files and 8 MB in the
// folder, the oldest deleted first. A failed URL isn't asked again until the app restarts.
// The self-test points it at scripts/fixtures/script_icon_mock.py on 127.0.0.1 (TestAllowLoopback).

using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace BetterPalette;

internal static class ScriptIcons
{
    public const int MaxBytes = 256 * 1024, MaxFiles = 100;
    public const long MaxTotal = 8L * 1024 * 1024;

    public static string CacheDirectory => Path.Combine(Settings.LocalDirectory, "script-icons");

    /// <summary>For the self-test: http://127.0.0.1 is allowed (the mock).</summary>
    internal static bool TestAllowLoopback { get; set; }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, List<Action<string>>> InFlight = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Failed = new(StringComparer.Ordinal);

    private static HttpClient? http;
    private static HttpClient Http => http ??= new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = TimeSpan.FromSeconds(6),
        DefaultRequestHeaders = { { "User-Agent", "BetterPalette" } },
    };

    /// <summary>Whether a URL may be fetched at all.</summary>
    public static bool Usable(string url)
    {
        if (TestAllowLoopback && url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal)) return true;
        return url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Favicons.HostFor(url, Settings.Data.PrivateDomains) != null;
    }

    /// <summary>The cache file for a URL (whether or not it's there yet).</summary>
    public static string FileFor(string url) =>
        Path.Combine(CacheDirectory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32].ToLowerInvariant() + ".img");

    /// <summary>Calls `ready` with the cached file: at once when it's there, else once it's downloaded (on a worker
    /// thread); never when the URL can't be used or the download fails.</summary>
    public static void Request(string url, Action<string> ready)
    {
        if (!Usable(url)) return;
        var file = FileFor(url);
        if (File.Exists(file)) { ready(file); return; }
        lock (Gate)
        {
            if (Failed.Contains(url)) return;
            if (InFlight.TryGetValue(url, out var waiting)) { waiting.Add(ready); return; }
            InFlight[url] = new() { ready };
        }
        _ = Task.Run(async () =>
        {
            bool ok = await Download(url, file).ConfigureAwait(false);
            List<Action<string>> callbacks;
            lock (Gate)
            {
                callbacks = InFlight.Remove(url, out var list) ? list : new();
                if (!ok) Failed.Add(url);
            }
            if (ok) foreach (var c in callbacks) c(file);
        });
    }

    private static async Task<bool> Download(string url, string file)
    {
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) return false;
            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || type.Contains("svg", StringComparison.OrdinalIgnoreCase)) return false;
            if (response.Content.Headers.ContentLength > MaxBytes) return false;
            await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int n;
            while ((n = await stream.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > MaxBytes) return false;
            }
            Directory.CreateDirectory(CacheDirectory);
            var tmp = file + ".tmp";
            await File.WriteAllBytesAsync(tmp, buffer.ToArray()).ConfigureAwait(false);
            File.Move(tmp, file, overwrite: true);
            Trim();
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    /// <summary>Keeps the folder within 100 files and 8 MB, deleting the oldest first.</summary>
    internal static void Trim()
    {
        try
        {
            var files = new DirectoryInfo(CacheDirectory).GetFiles("*.img").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            long total = 0;
            for (int i = 0; i < files.Count; i++)
            {
                total += files[i].Length;
                if (i >= MaxFiles || total > MaxTotal) { try { files[i].Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>For the self-test: forget failures, so a check can ask again.</summary>
    internal static void Forget()
    {
        lock (Gate) Failed.Clear();
    }
}
