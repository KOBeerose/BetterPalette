// Corporate network for extensions (ROADMAP 6.26; the port of macos/Sources/Extensions/CorporateNetwork.swift): Node
// has its own CA store and ignores Windows' proxy settings, so behind a company proxy or a TLS-inspecting gateway every
// extension request fails. We hand Node what Windows knows:
//   - the user's proxy (Settings → Network → Proxy, i.e. the IE/WinINet settings WinHttpGetIEProxyConfigForCurrentUser
//     reads), else the machine's WinHTTP proxy (netsh winhttp set proxy): a static proxy as it is; a setup script (PAC)
//     or "Automatically detect settings" (WPAD) asked through WinHttpGetProxyForUrl which proxy it picks for a public
//     HTTPS address, which is then used for everything not bypassed. HTTPS_PROXY, HTTP_PROXY and NO_PROXY (both cases),
//     with NODE_USE_ENV_PROXY=1 so Node's fetch (undici) and http/https use them (the pinned Node 22.23.1 has it);
//   - root certificates IT deploys: the Group Policy and Enterprise (Active Directory) root stores of the computer and
//     the user, and the physical ".Default" Root stores (where Intune's trusted-certificate profiles, an admin's
//     certutil -addstore and a user's own roots go; Microsoft's few own roots there are public and harmless), CA
//     certificates valid now and good for TLS, as a PEM passed in NODE_EXTRA_CA_CERTS. Windows' auto-updated
//     third-party roots (AuthRoot) aren't copied: Node has the public ones.
//
// Cheap: nothing at launch. An extension launch takes the cached values (or, the first time, the static proxy and the
// PEM a previous run left) and refreshes them on the pool when they're over five minutes old; the PEM is rewritten only
// when it changes, in %LOCALAPPDATA%\BetterPalette\network, which the sandbox may read. Proxy credentials and SOCKS
// proxies aren't passed (Node has no SOCKS support); "<local>" (bypass simple host names) and wildcard address
// ranges (10.*) have no NO_PROXY equivalent.

using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace BetterPalette.Extensions;

internal static class CorporateNetwork
{
    public static string Folder => Path.Combine(Settings.LocalDirectory, "network");
    public static string CaFile => Path.Combine(Folder, "extra-ca-certs.pem");

    private static readonly object Gate = new();
    private static Dictionary<string, string>? cached;
    private static DateTime cachedAt = DateTime.MinValue;
    private static bool refreshing;

    /// <summary>The proxy settings Windows has: the user's (WinINet) first, else the machine's WinHTTP proxy.</summary>
    internal sealed record ProxyConfig(bool AutoDetect, string? AutoConfigUrl, string? Proxy, string? Bypass);

    /// <summary>Variables for an extension's Node process (merged into ExtensionHost.ChildEnvironment). Never blocks on a
    /// PAC file or the certificate stores.</summary>
    public static Dictionary<string, string> NodeEnvironment()
    {
        Dictionary<string, string>? hit;
        TimeSpan age;
        lock (Gate) { hit = cached; age = DateTime.UtcNow - cachedAt; }
        if (age > TimeSpan.FromMinutes(5)) Refresh();
        if (hit != null) return new(hit);
        var env = ProxyEnvironment(ReadProxy(), pac: null);
        if (File.Exists(CaFile)) env["NODE_EXTRA_CA_CERTS"] = CaFile;
        return env;
    }

    /// <summary>Recomputes everything on the pool; one at a time.</summary>
    public static void Refresh()
    {
        lock (Gate)
        {
            if (refreshing) return;
            refreshing = true;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Dictionary<string, string> env;
            try { env = Compute(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { env = new(); }
            lock (Gate)
            {
                if (cached == null || !Same(cached, env)) { if (env.Count > 0) ExtensionHost.Log("corporate network: " + Describe(env)); }
                cached = env;
                cachedAt = DateTime.UtcNow;
                refreshing = false;
            }
        });
    }

    /// <summary>Synchronous (the background refresh, and tests).</summary>
    public static Dictionary<string, string> Compute()
    {
        var config = ReadProxy();
        var env = ProxyEnvironment(config, ResolveAutomatic);
        if (WritePem(TrustedRoots(), CaFile)) env["NODE_EXTRA_CA_CERTS"] = CaFile;
        return env;
    }

    public static string Describe(IReadOnlyDictionary<string, string> env) =>
        string.Join(" ", new[] { "HTTPS_PROXY", "HTTP_PROXY", "NO_PROXY", "NODE_EXTRA_CA_CERTS" }.Where(env.ContainsKey).Select(k => $"{k}={env[k]}"));

    private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    // ---- Proxy ----------------------------------------------------------------------------------------------------

    /// <summary>Windows' settings → Node's variables. A static proxy wins; otherwise `pac` (null: not asked, the quick
    /// path) says which proxy the setup script or WPAD picks for a public HTTPS address, used for everything.</summary>
    internal static Dictionary<string, string> ProxyEnvironment(ProxyConfig config, Func<ProxyConfig, string?>? pac)
    {
        var (http, https) = ParseProxy(config.Proxy);
        if (http == null && https == null && pac != null && (config.AutoDetect || config.AutoConfigUrl is { Length: > 0 }))
            http = https = pac(config);
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        if (http == null && https == null) return env;
        env["NODE_USE_ENV_PROXY"] = "1";
        // Both spellings: undici reads either, curl and other tools an extension runs read the lowercase ones.
        foreach (var (k, v) in new[] { ("HTTPS_PROXY", https ?? http), ("HTTP_PROXY", http ?? https) })
        {
            env[k] = v!;
            env[k.ToLowerInvariant()] = v!;
        }
        var noProxy = string.Join(",", new[] { "localhost", "127.0.0.1", "::1" }.Concat(Bypass(config.Bypass)).Distinct(StringComparer.OrdinalIgnoreCase));
        env["NO_PROXY"] = env["no_proxy"] = noProxy;
        return env;
    }

    /// <summary>"proxy:8080", "http://proxy:8080" or "http=a:80;https=b:443;socks=c:1080" → the HTTP and HTTPS proxies as
    /// URLs (a lone entry serves both; SOCKS is dropped).</summary>
    internal static (string? Http, string? Https) ParseProxy(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, null);
        string? http = null, https = null, any = null;
        foreach (var part in text.Split(new[] { ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=');
            var scheme = eq > 0 ? part[..eq].ToLowerInvariant() : "";
            var address = Url(eq > 0 ? part[(eq + 1)..] : part);
            if (address == null) continue;
            switch (scheme)
            {
                case "http": http = address; break;
                case "https": https = address; break;
                case "": any ??= address; break;
            }
        }
        return (http ?? any, https ?? any);

        static string? Url(string raw)
        {
            raw = raw.Trim();
            if (raw.StartsWith("socks", StringComparison.OrdinalIgnoreCase)) return null;
            if (!raw.Contains("://", StringComparison.Ordinal)) raw = "http://" + raw;
            return Uri.TryCreate(raw, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Length > 0
                ? $"{u.Scheme}://{u.Host}{(u.IsDefaultPort ? "" : ":" + u.Port)}" // Host keeps an IPv6 address's brackets
                : null;
        }
    }

    /// <summary>The bypass list's entries NO_PROXY can say: host names and "*.domain"; not "&lt;local&gt;" or 10.*.</summary>
    internal static IEnumerable<string> Bypass(string? text) =>
        (text ?? "").Split(new[] { ';', ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.Contains("://", StringComparison.Ordinal) ? e[(e.IndexOf("://", StringComparison.Ordinal) + 3)..] : e)
            .Where(e => e.Length > 0 && !e.StartsWith('<') && !e.Contains('/') && (e.IndexOf('*') < 0 || e.StartsWith("*.", StringComparison.Ordinal) && e.LastIndexOf('*') == 0));

    internal static ProxyConfig ReadProxy()
    {
        var ie = new WINHTTP_CURRENT_USER_IE_PROXY_CONFIG();
        if (WinHttpGetIEProxyConfigForCurrentUser(ref ie))
        {
            var config = new ProxyConfig(ie.fAutoDetect, Take(ie.lpszAutoConfigUrl), Take(ie.lpszProxy), Take(ie.lpszProxyBypass));
            if (config.AutoDetect || config.AutoConfigUrl != null || config.Proxy != null) return config;
        }
        // No user proxy: the machine-wide WinHTTP one (services and some VPN clients set only this).
        var info = new WINHTTP_PROXY_INFO();
        if (WinHttpGetDefaultProxyConfiguration(ref info))
        {
            var proxy = Take(info.lpszProxy);
            var bypass = Take(info.lpszProxyBypass);
            if (info.dwAccessType == WINHTTP_ACCESS_TYPE_NAMED_PROXY && proxy != null) return new ProxyConfig(false, null, proxy, bypass);
        }
        return new ProxyConfig(false, null, null, null);
    }

    /// <summary>The proxy a setup script or WPAD picks for a public HTTPS address (5 s at most), or null for DIRECT.</summary>
    private static string? ResolveAutomatic(ProxyConfig config)
    {
        var session = WinHttpOpen("BetterPalette", WINHTTP_ACCESS_TYPE_NO_PROXY, null, null, 0);
        if (session == IntPtr.Zero) return null;
        try
        {
            WinHttpSetTimeouts(session, 5000, 5000, 5000, 5000);
            var options = new WINHTTP_AUTOPROXY_OPTIONS
            {
                dwFlags = config.AutoConfigUrl is { Length: > 0 } ? WINHTTP_AUTOPROXY_CONFIG_URL : WINHTTP_AUTOPROXY_AUTO_DETECT,
                dwAutoDetectFlags = config.AutoConfigUrl is { Length: > 0 } ? 0 : WINHTTP_AUTO_DETECT_TYPE_DHCP | WINHTTP_AUTO_DETECT_TYPE_DNS_A,
                lpszAutoConfigUrl = config.AutoConfigUrl,
                fAutoLogonIfChallenged = true,
            };
            var info = new WINHTTP_PROXY_INFO();
            if (!WinHttpGetProxyForUrl(session, "https://www.raycast.com/", ref options, ref info)) return null;
            var proxy = Take(info.lpszProxy);
            Take(info.lpszProxyBypass);
            return info.dwAccessType == WINHTTP_ACCESS_TYPE_NAMED_PROXY ? ParseProxy(proxy).Https : null;
        }
        finally { WinHttpCloseHandle(session); }
    }

    /// <summary>A WinHTTP-allocated string, freed.</summary>
    private static string? Take(IntPtr p)
    {
        if (p == IntPtr.Zero) return null;
        var s = Marshal.PtrToStringUni(p);
        GlobalFree(p);
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    // ---- Certificates ---------------------------------------------------------------------------------------------

    /// <summary>The root stores IT writes to, as CertOpenStore arguments (provider, location flags, store name).</summary>
    private static readonly (uint Provider, uint Location, string Name)[] Stores =
    {
        (CERT_STORE_PROV_SYSTEM, 8u << 16, "Root"),       // the computer's Group Policy roots
        (CERT_STORE_PROV_SYSTEM, 9u << 16, "Root"),       // the computer's Enterprise (Active Directory) roots
        (CERT_STORE_PROV_SYSTEM, 7u << 16, "Root"),       // the user's Group Policy roots
        (CERT_STORE_PROV_PHYSICAL, 2u << 16, @"Root\.Default"), // the computer's own Root store (Intune, certutil), not AuthRoot
        (CERT_STORE_PROV_PHYSICAL, 1u << 16, @"Root\.Default"), // the user's own roots
    };

    /// <summary>CA certificates for TLS from those stores, valid now, each once.</summary>
    internal static List<X509Certificate2> TrustedRoots()
    {
        var output = new List<X509Certificate2>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (provider, location, name) in Stores)
        {
            var handle = CertOpenStore(provider, 0, IntPtr.Zero, location | CERT_STORE_READONLY_FLAG | CERT_STORE_OPEN_EXISTING_FLAG, name);
            if (handle == IntPtr.Zero) continue; // a store that doesn't exist on this PC
            try
            {
                using var store = new X509Store(handle);
                foreach (var cert in store.Certificates)
                {
                    if (IsTlsRoot(cert, DateTime.Now) && seen.Add(cert.Thumbprint)) output.Add(cert);
                    else cert.Dispose();
                }
            }
            catch (System.Security.Cryptography.CryptographicException) { }
            finally { CertCloseStore(handle, 0); }
        }
        return output;
    }

    /// <summary>A CA (basic constraints, or a v1 self-signed root), valid at `now`, not limited to purposes other than TLS.</summary>
    internal static bool IsTlsRoot(X509Certificate2 cert, DateTime now)
    {
        if (now < cert.NotBefore || now > cert.NotAfter) return false;
        bool ca = cert.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault() is { } bc ? bc.CertificateAuthority : cert.SubjectName.RawData.AsSpan().SequenceEqual(cert.IssuerName.RawData);
        if (!ca) return false;
        if (cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault() is { } eku && eku.EnhancedKeyUsages.Count > 0)
            return eku.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>().Any(o => o.Value is "1.3.6.1.5.5.7.3.1" or "2.5.29.37.0"); // server auth, any
        return true;
    }

    internal static string Pem(IEnumerable<X509Certificate2> certs)
    {
        var sb = new StringBuilder();
        foreach (var c in certs)
        {
            sb.Append("-----BEGIN CERTIFICATE-----\n");
            var b64 = Convert.ToBase64String(c.RawData);
            for (int i = 0; i < b64.Length; i += 64) sb.Append(b64, i, Math.Min(64, b64.Length - i)).Append('\n');
            sb.Append("-----END CERTIFICATE-----\n");
        }
        return sb.ToString();
    }

    /// <summary>Writes the PEM only when it changed; removes it when there's nothing to pass (false).</summary>
    internal static bool WritePem(List<X509Certificate2> certs, string file)
    {
        try
        {
            if (certs.Count == 0) { File.Delete(file); return false; }
            var text = Pem(certs);
            if (!File.Exists(file) || File.ReadAllText(file) != text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file + ".tmp", text, new UTF8Encoding(false));
                File.Move(file + ".tmp", file, overwrite: true);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return File.Exists(file); }
        finally { foreach (var c in certs) c.Dispose(); }
    }

    // ---- Native -----------------------------------------------------------------------------------------------------

    private const uint WINHTTP_ACCESS_TYPE_NO_PROXY = 1, WINHTTP_ACCESS_TYPE_NAMED_PROXY = 3;
    private const uint WINHTTP_AUTOPROXY_AUTO_DETECT = 1, WINHTTP_AUTOPROXY_CONFIG_URL = 2;
    private const uint WINHTTP_AUTO_DETECT_TYPE_DHCP = 1, WINHTTP_AUTO_DETECT_TYPE_DNS_A = 2;
    private const uint CERT_STORE_PROV_SYSTEM = 10, CERT_STORE_PROV_PHYSICAL = 14;
    private const uint CERT_STORE_READONLY_FLAG = 0x8000, CERT_STORE_OPEN_EXISTING_FLAG = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINHTTP_CURRENT_USER_IE_PROXY_CONFIG
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fAutoDetect;
        public IntPtr lpszAutoConfigUrl, lpszProxy, lpszProxyBypass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINHTTP_PROXY_INFO
    {
        public uint dwAccessType;
        public IntPtr lpszProxy, lpszProxyBypass;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINHTTP_AUTOPROXY_OPTIONS
    {
        public uint dwFlags, dwAutoDetectFlags;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszAutoConfigUrl;
        public IntPtr lpvReserved;
        public uint dwReserved;
        [MarshalAs(UnmanagedType.Bool)] public bool fAutoLogonIfChallenged;
    }

    [DllImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpGetIEProxyConfigForCurrentUser(ref WINHTTP_CURRENT_USER_IE_PROXY_CONFIG config);

    [DllImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpGetDefaultProxyConfiguration(ref WINHTTP_PROXY_INFO info);

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr WinHttpOpen(string agent, uint accessType, string? proxy, string? bypass, uint flags);

    [DllImport("winhttp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpSetTimeouts(IntPtr handle, int resolve, int connect, int send, int receive);

    [DllImport("winhttp.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpGetProxyForUrl(IntPtr session, string url, ref WINHTTP_AUTOPROXY_OPTIONS options, ref WINHTTP_PROXY_INFO info);

    [DllImport("winhttp.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinHttpCloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr mem);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CertOpenStore(uint provider, uint encoding, IntPtr cryptProv, uint flags, string para);

    [DllImport("crypt32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CertCloseStore(IntPtr store, uint flags);
}
