// The extension Store on Windows: the port of macos/Sources/Extensions/ExtensionStore.swift. Raycast's public store
// listing to find extensions, then the same build-from-source pipeline as windows\install-extension.ps1 to install them.
//
// What comes from where:
//   listing   backend.raycast.com/api/v1/store_listings[/search?q=], /extensions/<author>/<name>
//             (the endpoints Vicinae's store uses: .examples/vicinae/src/server/src/services/raycast/raycast-store.cpp:18-97)
//   source    the extension's folder in github.com/raycast/extensions at the commit the listing names: one tree call
//             (api.github.com …/git/trees/<commit>:<path>?recursive=1), then each file from raw.githubusercontent.com,
//             checked against its git blob hash from that tree. Symlinks and unsafe paths are never written.
//   never     Raycast's prebuilt download_url bundles: code is always built here, from source.
//
// Before anything is built, scripts\extension-scan.py runs on the downloaded source and the Store window shows what it
// found (network, files, programs…) for you to agree to. Then install-extension.ps1 (copied next to the exe into
// installer\ by the build, or found in the repo above it) does the rest: the pinned Node and esbuild, `npm ci
// --ignore-scripts` from the extension's lockfile in a scrubbed environment, the swift:/rust: rewrite, and the lock entry
// (commit, tree, store page, capabilities) the sandbox reads. Everything here blocks: call it off the UI thread.
//
// Network only when you open the Store, search, install or check for updates; never in test runs unless BP_STORE_MOCK
// points at a loopback fixture server (scripts/fixtures/store_mock.py, the Mac's own).
// Windows difference: listings aren't filtered to one platform (Raycast lists most extensions for macOS only, and many
// still run here); a macOS-only one is marked, and install-extension.ps1 warns about it.

using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BetterPalette.Extensions;

/// <summary>One extension in Raycast's store.</summary>
internal sealed record StoreExtension
{
    public sealed record Command(string Name, string Title, string Description, string Mode);

    public required string Name { get; init; }
    public required string Title { get; init; }
    public string Description { get; init; } = "";
    public string Author { get; init; } = "";
    public string AuthorHandle { get; init; } = "";
    public int Downloads { get; init; }
    public required string Commit { get; init; }
    /// <summary>"extensions/svgl" in raycast/extensions.</summary>
    public required string Path { get; init; }
    public string? StoreUrl { get; init; }
    public string? SourceUrl { get; init; }
    public string? IconUrl { get; init; }
    public DateTimeOffset Updated { get; init; }
    public IReadOnlyList<Command> Commands { get; init; } = Array.Empty<Command>();
    public bool KillListed { get; init; }
    /// <summary>Its listing names platforms and Windows isn't one of them.</summary>
    public bool MacOnly { get; init; }

    private static readonly Regex SafeName = new("^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant);
    private static readonly Regex Sha = new("^[0-9a-f]{40}$", RegexOptions.CultureInvariant);

    public static bool IsSafeName(string? s) => s != null && SafeName.IsMatch(s) && s is not ("." or "..");

    public static StoreExtension? From(JsonObject json)
    {
        var name = json["name"]?.ToString();
        var commit = json["commit_sha"]?.ToString();
        if (!IsSafeName(name) || commit == null || !Sha.IsMatch(commit)) return null;
        var path = (json["relative_path"]?.ToString() ?? $"extensions/{name}").Trim('/');
        if (path.Length == 0 || path.StartsWith('.') || path.Contains('\\') || path.Split('/').Any(p => p is "" or "." or "..")) return null;
        var platforms = (json["platforms"] as JsonArray)?.Select(p => p?.ToString() ?? "").ToList() ?? new();
        var author = json["author"] as JsonObject;
        var icons = json["icons"] as JsonObject;
        static string? Https(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.IsLoopback) ? url : null;
        long updated = json["updated_at"] is JsonValue up && up.TryGetValue<double>(out var t) ? (long)t : 0;
        return new StoreExtension
        {
            Name = name!,
            Commit = commit,
            Path = path,
            Title = json["title"]?.ToString() ?? name!,
            Description = json["description"]?.ToString() ?? "",
            Author = author?["name"]?.ToString() ?? "",
            AuthorHandle = author?["handle"]?.ToString() ?? author?["username"]?.ToString() ?? "",
            Downloads = json["download_count"] is JsonValue d && d.TryGetValue<int>(out var n) ? n : 0,
            StoreUrl = Https(json["store_url"]?.ToString()),
            SourceUrl = Https(json["source_url"]?.ToString()),
            IconUrl = Https(icons?["light"]?.ToString() ?? icons?["dark"]?.ToString()),
            Updated = DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(updated, 0, 253402300799)),
            Commands = (json["commands"] as JsonArray ?? new()).OfType<JsonObject>()
                .Select(c => new Command(c["name"]?.ToString() ?? "", c["title"]?.ToString() ?? "", c["description"]?.ToString() ?? "", c["mode"]?.ToString() ?? "view")).ToList(),
            KillListed = json["kill_listed_at"] is JsonValue k && k.GetValueKind() != JsonValueKind.Null,
            MacOnly = platforms.Count > 0 && !platforms.Any(p => p.Equals("windows", StringComparison.OrdinalIgnoreCase)),
        };
    }

    /// <summary>"1.2k", "3.4M".</summary>
    public static string Count(int n) => n >= 1_000_000 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{n / 1e6:0.#}M") : n >= 1000 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{n / 1e3:0.#}k") : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>What extension-scan.py found in the source, shown before installing.</summary>
internal sealed record StoreScan(IReadOnlyList<StoreScan.Capability> Capabilities, IReadOnlyList<string> Warnings, IReadOnlyList<string> Dependencies)
{
    public sealed record Capability(string Key, string Description, IReadOnlyList<string> Files);

    public static StoreScan? From(JsonObject json)
    {
        if (json["capabilities"] is not JsonArray caps) return null;
        return new StoreScan(
            caps.OfType<JsonObject>().Select(c => new Capability(c["key"]?.ToString() ?? "", c["description"]?.ToString() ?? "",
                (c["files"] as JsonArray ?? new()).Select(f => f?.ToString() ?? "").ToList())).ToList(),
            (json["warnings"] as JsonArray ?? new()).Select(w => w?.ToString() ?? "").ToList(),
            (json["dependencies"] as JsonArray ?? new()).Select(w => w?.ToString() ?? "").ToList());
    }
}

/// <summary>Source downloaded and scanned, waiting for your yes. The source is at Work\src\&lt;name&gt;.</summary>
internal sealed record StoreDownload(StoreExtension Listing, string Work, string Tree, int Files, long Bytes, StoreScan Scan)
{
    public string Source => System.IO.Path.Combine(Work, "src", Listing.Name);
}

internal sealed class StoreException(string message) : Exception(message);

internal static class ExtensionStore
{
    public sealed record Endpoints(Uri Api, Uri GitHub, Uri Raw);

    /// <summary>Raycast's store and GitHub; a loopback fixture server under BP_STORE_MOCK; nothing in test runs otherwise.</summary>
    public static Endpoints? Current
    {
        get
        {
            if (Uri.TryCreate(Environment.GetEnvironmentVariable("BP_STORE_MOCK"), UriKind.Absolute, out var mock) && mock.Scheme == "http" && mock.Host is "127.0.0.1" or "localhost")
            {
                var root = mock.AbsoluteUri.TrimEnd('/');
                return new Endpoints(new Uri(root + "/api/v1"), new Uri(root + "/github"), new Uri(root + "/raw"));
            }
            if (Settings.IsTestRun) return null;
            return new Endpoints(new Uri("https://backend.raycast.com/api/v1"), new Uri("https://api.github.com/repos/raycast/extensions"), new Uri("https://raw.githubusercontent.com/raycast/extensions"));
        }
    }

    public const string Offline = "The Store is off in test runs.";

    /// <summary>No cookies, no disk cache, nothing sent but the request. Made on first use.</summary>
    private static HttpClient Client => client ??= MakeClient();
    private static HttpClient? client;

    private static HttpClient MakeClient()
    {
        var made = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = true, MaxAutomaticRedirections = 3, AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        made.DefaultRequestHeaders.UserAgent.ParseAdd("BetterPalette");
        made.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return made;
    }

    /// <summary>Blocking GET (never on the UI thread).</summary>
    public static byte[] Get(Uri url)
    {
        // The app runs with UseSystemResourceKeys: the framework's own messages are bare keys, so say it here.
        try { return Fetch(url); }
        catch (HttpRequestException e) { throw new StoreException($"Couldn't reach {url.Host} ({e.HttpRequestError})"); }
        catch (TaskCanceledException) { throw new StoreException($"{url.Host} didn't answer in time"); }
    }

    private static byte[] Fetch(Uri url)
    {
        using var response = Client.Send(new HttpRequestMessage(HttpMethod.Get, url));
        int code = (int)response.StatusCode;
        if (code is < 200 or >= 300)
        {
            throw new StoreException(code is 403 or 429 && url.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase)
                ? "GitHub's rate limit was hit (60 requests an hour without an account). Try again later."
                : $"HTTP {code} from {url.Host}");
        }
        using var stream = response.Content.ReadAsStream();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static JsonNode Json(Uri url)
    {
        try { return JsonNode.Parse(Get(url)) ?? throw new StoreException($"Unexpected reply from {url.Host}"); }
        catch (JsonException) { throw new StoreException($"Unexpected reply from {url.Host}"); }
    }

    private static Uri Url(Uri root, string path, params (string Key, string Value)[] query)
    {
        var b = new StringBuilder(root.AbsoluteUri.TrimEnd('/')).Append('/').Append(path);
        for (int i = 0; i < query.Length; i++) b.Append(i == 0 ? '?' : '&').Append(Uri.EscapeDataString(query[i].Key)).Append('=').Append(Uri.EscapeDataString(query[i].Value));
        return new Uri(b.ToString());
    }

    // ---- Listing -----------------------------------------------------------------------------------------------------

    /// <summary>The store's first page (Raycast orders it by popularity), or a search.</summary>
    public static List<StoreExtension> List(string query, int page = 1)
    {
        var e = Current ?? throw new StoreException(Offline);
        var q = query.Trim();
        var url = q.Length == 0 ? Url(e.Api, "store_listings", ("page", page.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("per_page", "50"))
                                : Url(e.Api, "store_listings/search", ("q", q));
        return (Json(url)["data"] as JsonArray ?? new()).OfType<JsonObject>().Select(StoreExtension.From).OfType<StoreExtension>().ToList();
    }

    /// <summary>One extension by its author's handle and name (package.json's author and name).</summary>
    public static StoreExtension? Listing(string author, string name)
    {
        var e = Current ?? throw new StoreException(Offline);
        if (!StoreExtension.IsSafeName(author) || !StoreExtension.IsSafeName(name)) return null;
        try
        {
            if (Json(Url(e.Api, $"extensions/{author}/{name}")) is JsonObject o && StoreExtension.From(o) is { } found) return found;
        }
        catch (StoreException ex) when (ex.Message.StartsWith("HTTP 404", StringComparison.Ordinal)) { }
        return List(name).FirstOrDefault(x => x.Name == name);
    }

    // ---- Source --------------------------------------------------------------------------------------------------------

    /// <summary>git's object id for a file: sha1("blob &lt;size&gt;\0" + bytes).</summary>
    public static string BlobId(byte[] data)
    {
        var header = Encoding.ASCII.GetBytes($"blob {data.Length}\0");
        var all = new byte[header.Length + data.Length];
        header.CopyTo(all, 0);
        data.CopyTo(all, header.Length);
        return Convert.ToHexString(SHA1.HashData(all)).ToLowerInvariant();
    }

    /// <summary>Store screenshots and repo plumbing aren't needed to build (install-extension.ps1 skips them too).</summary>
    private static readonly string[] Skipped = { "metadata/", "media/", "node_modules/", ".github/" };

    /// <summary>Downloads the extension's folder at the listed commit into a temp folder, checks every file against its blob
    /// id, then scans it. `progress` is called on the calling (worker) thread.</summary>
    public static StoreDownload Download(StoreExtension ext, Action<string> progress)
    {
        var e = Current ?? throw new StoreException(Offline);
        // A managed profile can turn extensions off or allow only some (Managed.cs): refuse before downloading.
        if (ManagedPolicy.Current.ExtensionBlockReason(ext.Name) is { } why) throw new StoreException(why);
        progress("Reading the source tree…");
        if (Json(Url(e.GitHub, $"git/trees/{ext.Commit}:{ext.Path}", ("recursive", "1"))) is not JsonObject tree
            || tree["sha"]?.ToString() is not { } treeId || tree["tree"] is not JsonArray entries)
        {
            throw new StoreException($"No source for {ext.Title} at {ext.Commit[..7]}");
        }
        if (tree["truncated"] is JsonValue tr && tr.TryGetValue<bool>(out var truncated) && truncated) throw new StoreException($"{ext.Title}'s source tree is too large to list");
        var files = new List<(string Path, string Blob)>();
        long total = 0;
        foreach (var entry in entries.OfType<JsonObject>().Where(x => x["type"]?.ToString() == "blob"))
        {
            if (entry["path"]?.ToString() is not { } path || entry["sha"]?.ToString() is not { } blob) continue;
            if (entry["mode"]?.ToString() == "120000") continue; // symlinks: never written
            var parts = path.Split('/');
            if (path.StartsWith('/') || path.Contains('\\') || path.Contains(':') || parts.Any(p => p is "" or "." or "..") || path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0)
            {
                throw new StoreException($"Unsafe path in the source tree: {path}");
            }
            if (Skipped.Any(s => path.StartsWith(s, StringComparison.Ordinal))) continue;
            total += entry["size"] is JsonValue sz && sz.TryGetValue<long>(out var size) ? size : 0;
            files.Add((path, blob));
        }
        if (!files.Any(f => f.Path == "package.json")) throw new StoreException($"{ext.Title} has no package.json at {ext.Path}");
        if (files.Count > 4000 || total > 100_000_000) throw new StoreException($"{ext.Title}'s source is too large ({files.Count} files, {total / 1_000_000} MB)");

        var work = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"bp-store-{ext.Name}-{Guid.NewGuid().ToString("N")[..8]}");
        var root = System.IO.Path.GetFullPath(System.IO.Path.Combine(work, "src", ext.Name)).TrimEnd('\\');
        Directory.CreateDirectory(root);
        try
        {
            int done = 0;
            // A few files at a time: raw.githubusercontent.com is a CDN, but be polite.
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 6 }, (f, state) =>
            {
                var encoded = string.Join('/', f.Path.Split('/').Select(Uri.EscapeDataString));
                var data = Get(new Uri($"{e.Raw.AbsoluteUri.TrimEnd('/')}/{ext.Commit}/{ext.Path}/{encoded}"));
                if (BlobId(data) != f.Blob) throw new StoreException($"{f.Path} doesn't match the hash in the extension's source tree. Nothing was installed.");
                var dest = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, f.Path.Replace('/', '\\')));
                if (!dest.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw new StoreException($"Unsafe path in the source tree: {f.Path}");
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest)!);
                File.WriteAllBytes(dest, data);
                int n = Interlocked.Increment(ref done);
                if (n % 10 == 0 || n == files.Count) progress($"Downloading source… {n}/{files.Count} files");
            });
            progress("Scanning what it can do…");
            return new StoreDownload(ext, work, treeId, files.Count, total, Scan(root));
        }
        catch (AggregateException agg)
        {
            Discard(work);
            var inner = agg.Flatten().InnerExceptions.FirstOrDefault(x => x is StoreException) ?? agg.InnerException ?? agg;
            throw inner is StoreException ? inner : new StoreException(inner.Message);
        }
        catch
        {
            Discard(work);
            throw;
        }
    }

    public static void Discard(string work)
    {
        try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    // ---- The installer ---------------------------------------------------------------------------------------------------

    /// <summary>The folder holding windows\install-extension.ps1 and scripts\extension-scan.py: installer\ next to the exe
    /// (the build copies them there), else the repo the exe was built in.</summary>
    public static string? InstallerRoot()
    {
        static bool Has(string root) => File.Exists(System.IO.Path.Combine(root, "windows", "install-extension.ps1")) && File.Exists(System.IO.Path.Combine(root, "scripts", "extension-scan.py"));
        var bundled = System.IO.Path.Combine(AppContext.BaseDirectory, "installer");
        if (Has(bundled)) return bundled;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent) if (Has(dir.FullName)) return dir.FullName;
        return null;
    }

    /// <summary>python.exe for the scan: the py launcher (Python 3), else python.exe on PATH, never the Store's alias.</summary>
    public static (string Exe, string[] Args)? Python()
    {
        var py = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "py.exe");
        if (File.Exists(py)) return (py, new[] { "-3" });
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (dir.Contains(@"\WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var p = System.IO.Path.Combine(dir.Trim(), "python.exe");
                if (File.Exists(p)) return (p, Array.Empty<string>());
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>Runs a program hidden, its output line by line to `line`; returns its exit code and output.</summary>
    private static (int Code, string Output) Run(string exe, IEnumerable<string> args, Dictionary<string, string?>? env = null, Action<string>? line = null, int timeoutMs = 30 * 60_000)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        if (env != null) foreach (var (k, v) in env) info.Environment[k] = v;
        using var p = Process.Start(info) ?? throw new StoreException($"Couldn't start {exe}");
        p.StandardInput.Close();
        var output = new StringBuilder();
        void Take(string? l)
        {
            if (l == null) return;
            lock (output) output.AppendLine(l);
            line?.Invoke(l);
        }
        p.OutputDataReceived += (_, a) => Take(a.Data);
        p.ErrorDataReceived += (_, a) => Take(a.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } throw new StoreException($"{System.IO.Path.GetFileName(exe)} took too long"); }
        p.WaitForExit();
        lock (output) return (p.ExitCode, output.ToString());
    }

    /// <summary>extension-scan.py --json on downloaded source.</summary>
    public static StoreScan Scan(string dir)
    {
        var root = InstallerRoot() ?? throw new StoreException("scripts\\extension-scan.py isn't next to BetterPalette.exe: rebuild with windows\\build.ps1");
        var (exe, pre) = Python() ?? throw new StoreException("Python 3 is needed for the capability scan (scripts\\extension-scan.py): install it from python.org");
        var (code, output) = Run(exe, pre.Concat(new[] { System.IO.Path.Combine(root, "scripts", "extension-scan.py"), dir, "--json" }), timeoutMs: 120_000);
        int start = output.IndexOf('{');
        JsonObject? json = null;
        try { if (code == 0 && start >= 0) json = JsonNode.Parse(output[start..]) as JsonObject; }
        catch (JsonException) { }
        return (json != null ? StoreScan.From(json) : null) ?? throw new StoreException("The capability scan failed:\n" + (output.Length > 600 ? output[^600..] : output));
    }

    /// <summary>The PowerShell that installs downloaded source: install-extension.ps1 with the store's commit, tree and page.</summary>
    public static (string Exe, List<string> Args) InstallCommand(StoreDownload d, string root)
    {
        var args = new List<string>
        {
            "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", System.IO.Path.Combine(root, "windows", "install-extension.ps1"),
            d.Listing.Name, "-From", System.IO.Path.Combine(d.Work, "src"), "-Commit", d.Listing.Commit, "-Tree", d.Tree,
        };
        if (d.Listing.StoreUrl != null) args.AddRange(new[] { "-Store", d.Listing.StoreUrl });
        return (System.IO.Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), args);
    }

    private static readonly (string Prefix, string Status)[] Steps =
    {
        ("==> toolchain", "Checking the pinned Node and esbuild…"), ("  downloading node", "Downloading Node (sha256-pinned)…"),
        ("  installing esbuild", "Installing esbuild (pinned)…"), ("==> npm ci", "Installing dependencies (npm ci --ignore-scripts)…"),
        ("==> build", "Building with esbuild…"), ("==> capabilities", "Recording capabilities…"), ("==> install", "Installing…"),
    };

    /// <summary>Builds and installs downloaded source with install-extension.ps1 (BP_HOME = this app's data folder).
    /// `progress` gets a short status per step. The temp folder is removed afterwards. Tests never call it.</summary>
    public static void Install(StoreDownload d, Action<string> progress)
    {
        try
        {
            if (ManagedPolicy.Current.ExtensionBlockReason(d.Listing.Name) is { } why) throw new StoreException(why);
            var root = InstallerRoot() ?? throw new StoreException("install-extension.ps1 isn't next to BetterPalette.exe: rebuild with windows\\build.ps1");
            var (exe, args) = InstallCommand(d, root);
            ExtensionHost.Log($"[store] installing {d.Listing.Name} at {d.Listing.Commit} (tree {d.Tree})");
            // npm behind a company proxy or TLS-inspecting gateway needs the same as the extensions (CorporateNetwork.cs).
            var env = new Dictionary<string, string?> { ["BP_HOME"] = ExtensionRegistry.Root };
            foreach (var (k, v) in CorporateNetwork.NodeEnvironment()) env[k] = v;
            var (code, output) = Run(exe, args, env, line =>
            {
                foreach (var (prefix, status) in Steps) if (line.StartsWith(prefix, StringComparison.Ordinal)) progress(status);
            });
            ExtensionHost.Log($"[store] install-extension.ps1 {d.Listing.Name} exited {code}");
            if (code != 0)
            {
                var tail = string.Join('\n', output.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(12));
                throw new StoreException($"Install failed (exit {code}):\n{tail}");
            }
        }
        finally { Discard(d.Work); }
    }

    // ---- Updates -----------------------------------------------------------------------------------------------------------

    public enum UpdateState { UpToDate, Available, NotInStore }

    /// <summary>Is the store's version newer than what's installed? Same commit or same source tree: no. Installs without a
    /// recorded tree fall back to "published after it was installed".</summary>
    public static (UpdateState State, StoreExtension? Listing) CheckUpdate(InstalledExtension ext, JsonObject? lockEntry)
    {
        if (Listing(ext.Author, ext.Name) is not { } listing) return (UpdateState.NotInStore, null);
        var source = lockEntry?["source"] as JsonObject;
        if (source?["commit"]?.ToString() == listing.Commit) return (UpdateState.UpToDate, listing);
        if (source?["tree"]?.ToString() is { Length: > 0 } tree && Current is { } e)
        {
            try
            {
                if (Json(Url(e.GitHub, $"git/trees/{listing.Commit}:{listing.Path}"))["sha"]?.ToString() is { } remote)
                    return (remote == tree ? UpdateState.UpToDate : UpdateState.Available, listing);
            }
            catch (StoreException) { }
        }
        var installed = DateTimeOffset.TryParse(lockEntry?["installed_at"]?.ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : DateTimeOffset.MinValue;
        return (listing.Updated > installed ? UpdateState.Available : UpdateState.UpToDate, listing);
    }

    /// <summary>Installed, and how it compares with a listing, from the lock file alone (no network): the Mac's installed().</summary>
    public static string? InstalledTag(StoreExtension ext)
    {
        if (!ExtensionRegistry.Installed.Any(i => i.Name == ext.Name)) return null;
        var entry = ExtensionRegistry.LockEntry(ext.Name);
        if (entry?["source"]?["commit"]?.ToString() == ext.Commit) return "Installed";
        var installed = DateTimeOffset.TryParse(entry?["installed_at"]?.ToString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : DateTimeOffset.MinValue;
        return ext.Updated > installed ? "Update" : "Installed";
    }

    /// <summary>The lock entry's tree, if any (a download with the same tree is already installed).</summary>
    public static string? InstalledTree(string name) => ExtensionRegistry.LockEntry(name)?["source"]?["tree"]?.ToString();
}
