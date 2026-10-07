// OAuth sign-in for remote MCP servers (ROADMAP 5.7; Windows first), as the MCP authorization spec asks (2025-06-18,
// with 2025-11-25's discovery fallbacks):
//
// 1. A server that wants a sign-in answers 401 with `WWW-Authenticate: Bearer resource_metadata="…", scope="…"`.
//    Its protected resource metadata (RFC 9728) names its authorization server; without the header, the well-known
//    URIs under the server's origin are tried. The metadata's `resource` must cover the server's URL.
// 2. The authorization server's metadata (RFC 8414, or OpenID discovery; issuers with a path too). Its `issuer` must
//    be the one asked for, and it must list PKCE S256 in `code_challenge_methods_supported` (refused otherwise).
// 3. With no client ID set on the server's card, BetterPalette registers itself (RFC 7591) as a public native client
//    with the redirect betterpalette://oauth/mcp, or http://127.0.0.1:<port>/callback when the server refuses a
//    custom scheme. A registration is kept for the next sign-in and forgotten on sign-out.
// 4. Authorization code + PKCE S256 with `resource` (RFC 8707) naming the MCP server, in your browser. The redirect
//    comes back as a betterpalette:// link (DeepLinks.cs → App.OpenLink → Handle) or to a one-shot listener on
//    127.0.0.1. Its `state` must be the waiting sign-in's exactly, and `iss` the issuer's (RFC 9207) when sent or
//    promised; anything else is refused and the sign-in keeps waiting.
// 5. Tokens: secrets.dat (DPAPI) as "mcp-oauth-<ID>", never settings.json, logs or exports. The access token goes
//    only to the URL that was signed in to (McpHttp.cs adds it, replacing any Authorization header), is renewed a
//    minute before it expires and once more on a 401; a refused refresh token means "needs sign-in".
//
// No redirects are followed (metadata, registration, tokens, the MCP endpoint), and every OAuth endpoint must be
// https (http only on 127.0.0.1 / localhost). The browser step is McpOAuth.OpenBrowser, which never opens anything
// in a test run: the self-test replaces it with a request to the mock's authorize endpoint.

using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BetterPalette;

/// <summary>What is kept per server in secrets.dat: the client, the endpoints and the tokens.</summary>
internal sealed class McpOAuthState
{
    /// <summary>The address signed in to: the token is sent to it alone (a changed URL means signing in again).</summary>
    public string McpUrl { get; set; } = "";
    public string Resource { get; set; } = "";
    public string Issuer { get; set; } = "";
    public string TokenEndpoint { get; set; } = "";
    public string? RevocationEndpoint { get; set; }
    public string ClientId { get; set; } = "";
    public string? ClientSecret { get; set; }
    /// <summary>"none", "client_secret_post" or "client_secret_basic".</summary>
    public string AuthMethod { get; set; } = "none";
    public string RedirectUri { get; set; } = "";
    /// <summary>Registered by dynamic client registration (reused by the next sign-in; dropped on sign-out).</summary>
    public bool Registered { get; set; }
    public string? AccessToken { get; set; }
    public string? RefreshToken { get; set; }
    /// <summary>Unix seconds; 0 when the server didn't say.</summary>
    public long ExpiresAt { get; set; }
    public string? Scope { get; set; }
}

/// <summary>A client you registered with the server yourself (Settings: the server's card).</summary>
internal sealed class McpOAuthClient
{
    public string ClientId { get; set; } = "";
    public string? ClientSecret { get; set; }
    /// <summary>Redirect to http://127.0.0.1:&lt;port&gt;/callback instead of betterpalette://oauth/mcp.</summary>
    public bool Loopback { get; set; }
}

internal static class McpOAuth
{
    public const string DeepLinkRedirect = "betterpalette://oauth/mcp";
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Opens the authorization URL in the browser; false if it couldn't. Never opens anything in a test run.</summary>
    public static Func<string, bool> OpenBrowser { get; set; } = DefaultOpenBrowser;

    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(30),
        MaxResponseContentBufferSize = 1 << 20,
    };

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private sealed record Challenge(Uri? ResourceMetadata, string? Scope, string? Error);
    private sealed record Pending(Guid Server, TaskCompletionSource<string> Code, string Issuer, bool IssRequired, bool Loopback);

    private static readonly object Gate = new();
    private static readonly Dictionary<Guid, Challenge> challenges = new();
    private static readonly Dictionary<string, Pending> pending = new(StringComparer.Ordinal); // state → sign-in
    private static readonly Dictionary<Guid, SemaphoreSlim> refreshGates = new();
    private static readonly Dictionary<Guid, CancellationTokenSource> signingIn = new();

    public static string StateKey(Guid id) => "mcp-oauth-" + id.ToString().ToUpperInvariant();
    public static string ClientKey(Guid id) => "mcp-oauth-client-" + id.ToString().ToUpperInvariant();

    public static bool DefaultOpenBrowser(string url)
    {
        if (Settings.IsTestRun) return false;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    // ---- Stored state ------------------------------------------------------------------------------------------------

    internal static McpOAuthState? Load(Guid id)
    {
        try { return SecretStore.Get(StateKey(id)) is { Length: > 0 } raw ? JsonSerializer.Deserialize<McpOAuthState>(raw, Json) : null; }
        catch (JsonException) { return null; }
    }

    private static void Save(Guid id, McpOAuthState? state) => SecretStore.Set(StateKey(id), state == null ? null : JsonSerializer.Serialize(state, Json));

    public static McpOAuthClient? ConfiguredClient(Guid id)
    {
        try { return SecretStore.Get(ClientKey(id)) is { Length: > 0 } raw ? JsonSerializer.Deserialize<McpOAuthClient>(raw, Json) : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Sets your own client (an empty ID removes it: BetterPalette registers itself again).</summary>
    public static void SetConfiguredClient(Guid id, string clientId, string? secret, bool loopback)
    {
        clientId = clientId.Trim();
        SecretStore.Set(ClientKey(id), clientId.Length == 0 ? null : JsonSerializer.Serialize(new McpOAuthClient { ClientId = clientId, ClientSecret = string.IsNullOrEmpty(secret) ? null : secret, Loopback = loopback }, Json));
    }

    /// <summary>Signed in to this server's current URL (an access or a refresh token is kept).</summary>
    public static bool IsSignedIn(McpServerConfig config) =>
        Load(config.Id) is { } s && s.McpUrl == config.Url.Trim() && (s.AccessToken != null || s.RefreshToken != null);

    /// <summary>The server asked for a sign-in (401 with a Bearer challenge, or more scope) and none is in place.</summary>
    public static bool NeedsSignIn(McpServerConfig config)
    {
        Challenge? c;
        lock (Gate) challenges.TryGetValue(config.Id, out c);
        return c != null && (!IsSignedIn(config) || c.Error == "insufficient_scope");
    }

    /// <summary>For the status line: " · signed in", or "".</summary>
    public static string StatusSuffix(McpServerConfig config) => config.IsRemote && IsSignedIn(config) ? " · signed in" : "";

    /// <summary>The OAuth line on the server's card.</summary>
    public static string Describe(McpServerConfig config)
    {
        if (IsSignedIn(config) && !NeedsSignIn(config))
        {
            var s = Load(config.Id)!;
            var host = Uri.TryCreate(s.Issuer, UriKind.Absolute, out var issuer) ? issuer.Host : s.Issuer;
            return $"Signed in (OAuth, {host}){(s.RefreshToken != null ? "; renews by itself" : s.ExpiresAt > 0 ? $"; expires {DateTimeOffset.FromUnixTimeSeconds(s.ExpiresAt).ToLocalTime():t}" : "")}";
        }
        if (NeedsSignIn(config)) return "Needs sign-in: the server asks for OAuth.";
        return "Not signed in. Sign in when the server asks for it (HTTP 401).";
    }

    /// <summary>The server was deleted: everything about it goes.</summary>
    public static void Forget(Guid id)
    {
        CancelSignIn(id);
        Save(id, null);
        SecretStore.Set(ClientKey(id), null);
        lock (Gate) challenges.Remove(id);
    }

    /// <summary>For the self-test: the stored access token counts as expired.</summary>
    internal static void ExpireForTest(Guid id)
    {
        if (Load(id) is not { } s) return;
        s.ExpiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1;
        Save(id, s);
    }

    internal static bool IsWaiting(Guid id) { lock (Gate) return pending.Values.Any(p => p.Server == id); }

    // ---- What McpHttp asks ---------------------------------------------------------------------------------------------

    /// <summary>The access token for a request to `config`'s URL, renewed first when it expires within a minute or
    /// when `refresh` (after a 401). Null when not signed in, or when the refresh was refused (tokens dropped).</summary>
    public static async Task<string?> Bearer(McpServerConfig config, bool refresh, CancellationToken token)
    {
        var state = Load(config.Id);
        if (state == null || state.McpUrl != config.Url.Trim() || state.AccessToken == null && state.RefreshToken == null) return null;
        if (!refresh && !Expiring(state) && state.AccessToken != null) return state.AccessToken;
        if (state.RefreshToken == null)
        {
            if (!refresh) return state.AccessToken; // expired, nothing to renew it with: the server will say so
            state.AccessToken = null;
            Save(config.Id, state);
            return null;
        }
        SemaphoreSlim gate;
        lock (Gate) { if (!refreshGates.TryGetValue(config.Id, out gate!)) refreshGates[config.Id] = gate = new SemaphoreSlim(1, 1); }
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var current = Load(config.Id);
            if (current == null || current.McpUrl != config.Url.Trim()) return null;
            // Someone else renewed it while this waited.
            if (current.AccessToken != null && current.AccessToken != state.AccessToken && !Expiring(current)) return current.AccessToken;
            if (current.RefreshToken == null) return null;
            var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = current.RefreshToken, ["resource"] = current.Resource };
            try
            {
                var json = await TokenRequest(current, form, token).ConfigureAwait(false);
                Apply(current, json);
                Save(config.Id, current);
                return current.AccessToken;
            }
            catch (OAuthError e) when (e.Code is "invalid_grant" or "invalid_client" or "unauthorized_client" or "invalid_target")
            {
                current.AccessToken = current.RefreshToken = null;
                current.ExpiresAt = 0;
                Save(config.Id, current);
                return null;
            }
        }
        finally { gate.Release(); }
    }

    private static bool Expiring(McpOAuthState s) => s.ExpiresAt > 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= s.ExpiresAt - 60;

    /// <summary>A 401 or 403 from the server: its Bearer challenge is kept for Sign in. Returns the hint for the
    /// error line.</summary>
    public static string Challenged(McpServerConfig config, HttpResponseMessage response)
    {
        int status = (int)response.StatusCode;
        var raw = response.Headers.NonValidated.TryGetValues("WWW-Authenticate", out var values) ? string.Join(", ", values) : "";
        var p = BearerParams(raw);
        if (p == null)
        {
            return IsSignedIn(config) ? " (sign in again: Settings → AI → the server's card)"
                : " (check the server's headers, or Sign in on its card in Settings → AI)";
        }
        Uri? metadata = p.TryGetValue("resource_metadata", out var m) && Uri.TryCreate(m, UriKind.Absolute, out var mu) ? mu : null;
        var error = p.GetValueOrDefault("error");
        lock (Gate) challenges[config.Id] = new Challenge(metadata, p.GetValueOrDefault("scope"), error);
        if (status == 403 && error == "insufficient_scope") return " (needs more access: Sign in again on its card in Settings → AI)";
        return " (needs sign-in: Sign in on its card in Settings → AI)";
    }

    /// <summary>The auth-params of the Bearer challenge in a WWW-Authenticate value (names lower-cased), or null.</summary>
    internal static Dictionary<string, string>? BearerParams(string header)
    {
        Dictionary<string, string>? result = null;
        bool inBearer = false;
        int i = 0, n = header.Length;
        while (i < n)
        {
            while (i < n && (header[i] is ' ' or '\t' or ',')) i++;
            int start = i;
            while (i < n && header[i] is not (' ' or '\t' or ',' or '=')) i++;
            var name = header[start..i];
            while (i < n && header[i] is ' ' or '\t') i++;
            if (name.Length > 0 && i < n && header[i] == '=' && (i + 1 >= n || header[i + 1] != '='))
            {
                i++;
                while (i < n && header[i] is ' ' or '\t') i++;
                var value = new StringBuilder();
                if (i < n && header[i] == '"')
                {
                    i++;
                    while (i < n && header[i] != '"')
                    {
                        if (header[i] == '\\' && i + 1 < n) i++;
                        value.Append(header[i++]);
                    }
                    i++;
                }
                else
                {
                    while (i < n && header[i] != ',') value.Append(header[i++]);
                }
                if (inBearer) result![name.ToLowerInvariant()] = value.ToString().Trim();
                continue;
            }
            if (name.Length == 0) { i++; continue; } // a stray "="
            // A token68 ("abc==") belongs to the scheme before it; any other bare token starts a new scheme.
            bool token68 = i < n && header[i] == '=';
            while (i < n && header[i] == '=') i++;
            if (token68) continue;
            inBearer = name.Equals("Bearer", StringComparison.OrdinalIgnoreCase);
            if (inBearer) result ??= new();
        }
        return result;
    }

    // ---- Sign in -----------------------------------------------------------------------------------------------------

    private sealed class OAuthError : McpException
    {
        public OAuthError(string? code, string message) : base(message) { Code = code; }
        public string? Code { get; }
    }

    private static void CancelSignIn(Guid id)
    {
        CancellationTokenSource? old;
        lock (Gate) signingIn.Remove(id, out old);
        try { old?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>The whole sign-in: discovery, registration, the browser, the token. Throws McpException with what
    /// went wrong. A second sign-in to the same server cancels the first.</summary>
    public static async Task SignIn(McpServerConfig config, CancellationToken cancel = default)
    {
        if (ManagedPolicy.Current.McpBlockReason(config.Name, config.CommandLine) is { } blocked) throw new McpException(blocked);
        if (!Uri.TryCreate(config.Url.Trim(), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            throw new McpException($"{config.Name}: {config.Url.Trim()} isn't an http or https address");
        CancelSignIn(config.Id);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        lock (Gate) signingIn[config.Id] = cts;
        try
        {
            await SignInCore(config, url, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested && !cts.IsCancellationRequested)
        {
            throw new McpException($"{config.Name}: the authorization server didn't answer in time");
        }
        catch (OperationCanceledException)
        {
            throw new McpException("Sign-in cancelled");
        }
        catch (HttpRequestException e)
        {
            throw new McpException($"{config.Name}: {e.Message}");
        }
        finally
        {
            lock (Gate) { if (signingIn.TryGetValue(config.Id, out var mine) && mine == cts) signingIn.Remove(config.Id); }
        }
    }

    private static async Task SignInCore(McpServerConfig config, Uri url, CancellationToken token)
    {
        Challenge? challenge;
        lock (Gate) challenges.TryGetValue(config.Id, out challenge);
        bool asked = challenge != null;
        if (challenge == null)
        {
            // Not connected yet: ask the server itself (an initialize with no token) for its challenge.
            challenge = await Probe(url, token).ConfigureAwait(false);
            asked = challenge != null;
        }

        // 1. Protected resource metadata (RFC 9728).
        var (resource, authServers, scopesSupported) = await ProtectedResource(url, challenge, token).ConfigureAwait(false);
        if (authServers == null && !asked) throw new McpException($"{config.Name} doesn't ask for a sign-in");
        bool legacy = authServers == null; // a 2025-03-26 server: its origin is the authorization server
        var issuer = authServers?.FirstOrDefault() ?? url.GetLeftPart(UriPartial.Authority);

        // 2. Authorization server metadata (RFC 8414 / OpenID discovery).
        var meta = await AuthorizationServer(issuer, legacy, token).ConfigureAwait(false);
        var scope = challenge?.Scope is { Length: > 0 } wanted ? wanted : scopesSupported is { Count: > 0 } ? string.Join(' ', scopesSupported) : null;

        var state = new McpOAuthState
        {
            McpUrl = config.Url.Trim(), Resource = resource, Issuer = meta.Issuer,
            TokenEndpoint = meta.Token.AbsoluteUri, RevocationEndpoint = meta.Revocation?.AbsoluteUri,
        };
        var previous = Load(config.Id);
        Loopback? loopback = null;
        string? key = null;
        try
        {
            // 3. The client: yours, the one registered last time with this issuer, or a new registration (RFC 7591).
            if (ConfiguredClient(config.Id) is { } mine)
            {
                state.ClientId = mine.ClientId;
                state.ClientSecret = mine.ClientSecret;
                state.AuthMethod = mine.ClientSecret == null ? "none" : meta.SecretMethod;
                if (mine.Loopback) loopback = new Loopback(0);
                state.RedirectUri = loopback?.RedirectUri ?? DeepLinkRedirect;
            }
            else if (previous is { Registered: true } p && p.Issuer == meta.Issuer && p.ClientId.Length > 0)
            {
                state.ClientId = p.ClientId;
                state.ClientSecret = p.ClientSecret;
                state.AuthMethod = p.AuthMethod;
                state.Registered = true;
                if (Uri.TryCreate(p.RedirectUri, UriKind.Absolute, out var r) && r.Scheme == "http") loopback = new Loopback(r.Port);
                state.RedirectUri = loopback?.RedirectUri ?? p.RedirectUri;
            }
            else
            {
                if (meta.Registration == null) throw new McpException($"{config.Name}: the authorization server doesn't register clients; set a client ID on the server's card");
                if (!await Register(meta.Registration, DeepLinkRedirect, scope, state, token).ConfigureAwait(false))
                {
                    // Refused the custom scheme: a loopback redirect (RFC 8252 §7.3), on the port it is registered with.
                    loopback = new Loopback(0);
                    if (!await Register(meta.Registration, loopback.RedirectUri, scope, state, token).ConfigureAwait(false))
                        throw new McpException($"{config.Name}: the authorization server refused both redirects (betterpalette:// and 127.0.0.1)");
                }
                state.Registered = true;
            }

            // 4. Authorization code + PKCE S256, with the resource (RFC 8707).
            var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
            var codeChallenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            key = Base64Url(RandomNumberGenerator.GetBytes(24));
            var waiting = new Pending(config.Id, new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously), meta.Issuer, meta.IssRequired, loopback != null);
            lock (Gate) pending[key] = waiting;
            var query = new List<(string, string)>
            {
                ("response_type", "code"), ("client_id", state.ClientId), ("redirect_uri", state.RedirectUri),
                ("state", key), ("code_challenge", codeChallenge), ("code_challenge_method", "S256"), ("resource", resource),
            };
            if (scope != null) query.Add(("scope", scope));
            var authorize = WithQuery(meta.Authorization, query);
            if (!OpenBrowser(authorize)) throw new McpException("Couldn't open the browser to sign in");
            string code;
            try { code = await waiting.Code.Task.WaitAsync(Timeout, token).ConfigureAwait(false); }
            catch (TimeoutException) { throw new McpException($"Signing in to {config.Name} timed out"); }

            var json = await TokenRequest(state, new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = state.RedirectUri,
                ["code_verifier"] = verifier, ["resource"] = resource,
            }, token).ConfigureAwait(false);
            Apply(state, json);
            Save(config.Id, state);
            lock (Gate) challenges.Remove(config.Id);
        }
        finally
        {
            if (key != null) lock (Gate) pending.Remove(key);
            loopback?.Dispose();
        }
    }

    /// <summary>Sign out: the tokens and a registered client are forgotten (here first, then revoked at the server,
    /// best effort), and the connection is closed.</summary>
    public static async Task SignOut(McpServerConfig config)
    {
        CancelSignIn(config.Id);
        var state = Load(config.Id);
        Save(config.Id, null);
        lock (Gate) challenges.Remove(config.Id);
        McpHub.Shared.Stop(config.Id);
        if (state?.RevocationEndpoint is not { } endpoint || !Uri.TryCreate(endpoint, UriKind.Absolute, out var url) || !Secure(url)) return;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        foreach (var (value, hint) in new[] { (state.RefreshToken, "refresh_token"), (state.AccessToken, "access_token") })
        {
            if (value == null) continue;
            try
            {
                using var request = ClientRequest(url, state, new Dictionary<string, string> { ["token"] = value, ["token_type_hint"] = hint });
                using var response = await Http.SendAsync(request, cts.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
        }
    }

    // ---- Discovery ---------------------------------------------------------------------------------------------------

    private static async Task<Challenge?> Probe(Uri url, CancellationToken token)
    {
        var hello = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 0, ["method"] = "initialize",
            ["params"] = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "BetterPalette", ["version"] = "0" } },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(hello.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if ((int)response.StatusCode is not (401 or 403)) return null;
        var raw = response.Headers.NonValidated.TryGetValues("WWW-Authenticate", out var values) ? string.Join(", ", values) : "";
        if (BearerParams(raw) is not { } p) return new Challenge(null, null, null);
        return new Challenge(p.TryGetValue("resource_metadata", out var m) && Uri.TryCreate(m, UriKind.Absolute, out var mu) ? mu : null, p.GetValueOrDefault("scope"), p.GetValueOrDefault("error"));
    }

    /// <summary>RFC 9728: (resource, authorization servers, scopes). Without metadata: the canonical URL and null.</summary>
    private static async Task<(string Resource, List<string>? Servers, List<string>? Scopes)> ProtectedResource(Uri url, Challenge? challenge, CancellationToken token)
    {
        var candidates = new List<Uri>();
        if (challenge?.ResourceMetadata is { } named) candidates.Add(named);
        candidates.AddRange(ResourceMetadataUrls(url));
        foreach (var candidate in candidates.Distinct())
        {
            if (!Secure(candidate)) continue;
            if (await GetJson(candidate, token).ConfigureAwait(false) is not { } doc) continue;
            var servers = Strings(doc["authorization_servers"]);
            if (servers.Count == 0) continue;
            var resource = doc["resource"] is JsonValue r && r.TryGetValue<string>(out var rs) ? rs : Canonical(url);
            if (!ResourceCovers(resource, url)) throw new McpException($"The server's metadata names another resource ({resource})");
            return (resource, servers, Strings(doc["scopes_supported"]));
        }
        return (Canonical(url), null, null);
    }

    /// <summary>RFC 9728 §3.1: the path-inserted well-known URI, then the origin's.</summary>
    internal static List<Uri> ResourceMetadataUrls(Uri url)
    {
        var origin = url.GetLeftPart(UriPartial.Authority);
        var path = url.AbsolutePath.TrimEnd('/');
        var list = new List<Uri>();
        if (path.Length > 0) list.Add(new Uri(origin + "/.well-known/oauth-protected-resource" + path));
        list.Add(new Uri(origin + "/.well-known/oauth-protected-resource"));
        return list;
    }

    /// <summary>RFC 8414 §3.1 and OpenID discovery, for an issuer with or without a path.</summary>
    internal static List<Uri> AuthorizationServerMetadataUrls(Uri issuer)
    {
        var origin = issuer.GetLeftPart(UriPartial.Authority);
        var path = issuer.AbsolutePath.TrimEnd('/');
        if (path.Length == 0) return new() { new(origin + "/.well-known/oauth-authorization-server"), new(origin + "/.well-known/openid-configuration") };
        return new()
        {
            new(origin + "/.well-known/oauth-authorization-server" + path),
            new(origin + "/.well-known/openid-configuration" + path),
            new(origin + path + "/.well-known/openid-configuration"),
        };
    }

    private sealed record ServerMetadata(string Issuer, Uri Authorization, Uri Token, Uri? Registration, Uri? Revocation, bool IssRequired, string SecretMethod);

    private static async Task<ServerMetadata> AuthorizationServer(string issuerText, bool legacy, CancellationToken token)
    {
        if (!Uri.TryCreate(issuerText, UriKind.Absolute, out var issuer) || !Secure(issuer)) throw new McpException($"The authorization server {issuerText} isn't an https address");
        foreach (var candidate in AuthorizationServerMetadataUrls(issuer))
        {
            if (await GetJson(candidate, token).ConfigureAwait(false) is not { } doc) continue;
            var said = doc["issuer"] is JsonValue iv && iv.TryGetValue<string>(out var s) ? s : null;
            if (said == null || said.TrimEnd('/') != issuerText.TrimEnd('/')) throw new McpException($"The authorization server's metadata names another issuer ({said ?? "none"})");
            var methods = Strings(doc["code_challenge_methods_supported"]);
            if (!methods.Contains("S256")) throw new McpException("The authorization server doesn't say it supports PKCE (S256), so BetterPalette won't sign in to it"); // the 2025-11-25 spec: refuse when not listed
            var auth = Endpoint(doc, "authorization_endpoint") ?? throw new McpException("The authorization server's metadata has no authorization_endpoint");
            var tokenUrl = Endpoint(doc, "token_endpoint") ?? throw new McpException("The authorization server's metadata has no token_endpoint");
            var secretMethods = Strings(doc["token_endpoint_auth_methods_supported"]);
            return new ServerMetadata(said, auth, tokenUrl, Endpoint(doc, "registration_endpoint"), Endpoint(doc, "revocation_endpoint"),
                doc["authorization_response_iss_parameter_supported"] is JsonValue b && b.TryGetValue<bool>(out var yes) && yes,
                secretMethods.Contains("client_secret_basic") || !secretMethods.Contains("client_secret_post") ? "client_secret_basic" : "client_secret_post");
        }
        if (!legacy) throw new McpException($"No authorization server metadata at {issuer.Host}");
        // 2025-03-26: a server with no metadata uses its origin's default paths.
        var origin = issuer.GetLeftPart(UriPartial.Authority);
        return new ServerMetadata(origin, new Uri(origin + "/authorize"), new Uri(origin + "/token"), new Uri(origin + "/register"), null, false, "client_secret_basic");
    }

    private static Uri? Endpoint(JsonObject doc, string name)
    {
        if (doc[name] is not JsonValue v || !v.TryGetValue<string>(out var text) || !Uri.TryCreate(text, UriKind.Absolute, out var url)) return null;
        if (!Secure(url)) throw new McpException($"The authorization server's {name} isn't https ({url.Host})");
        return url;
    }

    private static List<string> Strings(JsonNode? node) =>
        (node as JsonArray ?? new JsonArray()).Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList();

    private static async Task<JsonObject?> GetJson(Uri url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", "2025-06-18");
        try
        {
            using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null; // a redirect counts as missing: none are followed
            return JsonNode.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false)) as JsonObject;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>https anywhere; http only on this computer.</summary>
    internal static bool Secure(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp && (url.IsLoopback || url.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));

    /// <summary>RFC 8707's canonical server URI: lower-case scheme and host, no query, fragment or trailing slash.</summary>
    internal static string Canonical(Uri url)
    {
        var path = url.AbsolutePath.TrimEnd('/');
        return url.GetLeftPart(UriPartial.Authority).ToLowerInvariant() + path;
    }

    /// <summary>A metadata `resource` covers the server's URL: same origin, and the URL's path under the resource's.</summary>
    internal static bool ResourceCovers(string resource, Uri url)
    {
        if (!Uri.TryCreate(resource, UriKind.Absolute, out var r)) return false;
        if (!r.Scheme.Equals(url.Scheme, StringComparison.OrdinalIgnoreCase) || !r.Host.Equals(url.Host, StringComparison.OrdinalIgnoreCase) || r.Port != url.Port) return false;
        var rp = r.AbsolutePath.TrimEnd('/') + "/";
        var up = url.AbsolutePath.TrimEnd('/') + "/";
        return up.StartsWith(rp, StringComparison.Ordinal);
    }

    // ---- Registration and tokens -------------------------------------------------------------------------------------

    /// <summary>RFC 7591. False when the server refused the redirect (the caller tries a loopback one).</summary>
    private static async Task<bool> Register(Uri endpoint, string redirect, string? scope, McpOAuthState state, CancellationToken token)
    {
        var body = new JsonObject
        {
            ["client_name"] = "BetterPalette",
            ["redirect_uris"] = new JsonArray(redirect),
            ["grant_types"] = new JsonArray("authorization_code", "refresh_token"),
            ["response_types"] = new JsonArray("code"),
            ["token_endpoint_auth_method"] = "none",
            ["application_type"] = "native",
        };
        if (scope != null) body["scope"] = scope;
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await Http.SendAsync(request, token).ConfigureAwait(false);
        JsonObject? json;
        try { json = JsonNode.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false)) as JsonObject; }
        catch (JsonException) { json = null; }
        var error = json?["error"] is JsonValue ev && ev.TryGetValue<string>(out var es) ? es : null;
        if (!response.IsSuccessStatusCode)
        {
            if ((int)response.StatusCode == 400 && error is "invalid_redirect_uri" or "invalid_client_metadata" && redirect == DeepLinkRedirect) return false;
            throw new McpException($"Registering with the authorization server failed: HTTP {(int)response.StatusCode}{(error != null ? " " + error : "")}");
        }
        if (json?["client_id"] is not JsonValue idv || !idv.TryGetValue<string>(out var id) || id.Length == 0) throw new McpException("The authorization server registered no client_id");
        state.ClientId = id;
        state.ClientSecret = json["client_secret"] is JsonValue sv && sv.TryGetValue<string>(out var secret) && secret.Length > 0 ? secret : null;
        var method = json["token_endpoint_auth_method"] is JsonValue mv && mv.TryGetValue<string>(out var m) ? m : null;
        state.AuthMethod = state.ClientSecret == null ? "none" : method is "client_secret_post" ? "client_secret_post" : "client_secret_basic";
        state.RedirectUri = redirect;
        return true;
    }

    /// <summary>A form POST that authenticates the client the way it was registered.</summary>
    private static HttpRequestMessage ClientRequest(Uri url, McpOAuthState state, Dictionary<string, string> form)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        var fields = new Dictionary<string, string>(form);
        if (state.ClientSecret != null && state.AuthMethod == "client_secret_basic")
        {
            var pair = Uri.EscapeDataString(state.ClientId) + ":" + Uri.EscapeDataString(state.ClientSecret);
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(pair)));
        }
        else
        {
            fields["client_id"] = state.ClientId;
            if (state.ClientSecret != null) fields["client_secret"] = state.ClientSecret;
        }
        request.Content = new FormUrlEncodedContent(fields);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private static async Task<JsonObject> TokenRequest(McpOAuthState state, Dictionary<string, string> form, CancellationToken token)
    {
        if (!Uri.TryCreate(state.TokenEndpoint, UriKind.Absolute, out var url) || !Secure(url)) throw new McpException("The token endpoint isn't https");
        using var request = ClientRequest(url, state, form);
        HttpResponseMessage response;
        try { response = await Http.SendAsync(request, token).ConfigureAwait(false); }
        catch (HttpRequestException e) { throw new McpException("The token endpoint: " + e.Message); }
        using (response)
        {
            JsonObject? json;
            try { json = JsonNode.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false)) as JsonObject; }
            catch (JsonException) { json = null; }
            if (response.IsSuccessStatusCode && json?["access_token"] is JsonValue a && a.TryGetValue<string>(out var access) && access.Length > 0)
            {
                if (json["token_type"] is JsonValue t && t.TryGetValue<string>(out var type) && !type.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
                    throw new McpException($"The token endpoint gave a {type} token, not a Bearer one");
                return json;
            }
            // Only the error code and its description: never the body, which may echo what was sent.
            var error = json?["error"] is JsonValue ev && ev.TryGetValue<string>(out var es) ? es : null;
            var description = json?["error_description"] is JsonValue dv && dv.TryGetValue<string>(out var ds) ? ds : null;
            if (description is { Length: > 160 }) description = description[..160];
            throw new OAuthError(error, $"The token endpoint answered HTTP {(int)response.StatusCode}{(error != null ? ": " + error : "")}{(description != null ? " (" + description + ")" : "")}");
        }
    }

    private static void Apply(McpOAuthState state, JsonObject json)
    {
        state.AccessToken = json["access_token"]!.GetValue<string>();
        if (json["refresh_token"] is JsonValue r && r.TryGetValue<string>(out var refresh) && refresh.Length > 0) state.RefreshToken = refresh; // else the old one stays
        state.ExpiresAt = json["expires_in"] is JsonValue e && (e.TryGetValue<long>(out var seconds) || e.TryGetValue<string>(out var text) && long.TryParse(text, out seconds)) && seconds > 0
            ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds : 0;
        if (json["scope"] is JsonValue s && s.TryGetValue<string>(out var scope)) state.Scope = scope;
    }

    // ---- The redirect ------------------------------------------------------------------------------------------------

    /// <summary>betterpalette://oauth/mcp?code=…&amp;state=… (or ?error=…). True when it was one of ours (accepted
    /// or refused); other betterpalette://oauth links are left to the extensions' sign-in.</summary>
    public static bool Handle(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var url) || !url.Scheme.Equals(DeepLinks.Scheme, StringComparison.OrdinalIgnoreCase)
            || !url.Host.Equals("oauth", StringComparison.OrdinalIgnoreCase)) return false;
        var query = Query(url.Query);
        bool ours = url.AbsolutePath.TrimEnd('/').Equals("/mcp", StringComparison.OrdinalIgnoreCase);
        if (!ours && query.TryGetValue("state", out var st)) lock (Gate) ours = pending.ContainsKey(st);
        if (!ours) return false;
        var (ok, message) = Deliver(query, loopback: false);
        if (!ok) Hud.Show(message);
        return true;
    }

    /// <summary>A redirect's parameters to the sign-in waiting for its state: (accepted, what to tell the user).</summary>
    private static (bool Ok, string Message) Deliver(Dictionary<string, string> query, bool loopback)
    {
        Pending? p;
        lock (Gate)
        {
            if (!query.TryGetValue("state", out var state) || !pending.TryGetValue(state, out p) || p.Loopback != loopback)
                return (false, "No MCP sign-in is waiting for this redirect");
            if (query.TryGetValue("iss", out var iss) ? iss != p.Issuer : p.IssRequired)
                return (false, "This redirect didn't come from the server's authorization server");
            pending.Remove(state);
        }
        if (query.TryGetValue("code", out var code) && code.Length > 0)
        {
            p.Code.TrySetResult(code);
            return (true, "Signed in. You can close this tab and go back to BetterPalette.");
        }
        var reason = string.Join(": ", new[] { query.GetValueOrDefault("error"), query.GetValueOrDefault("error_description") }.Where(s => !string.IsNullOrEmpty(s)));
        p.Code.TrySetException(new McpException(reason.Length == 0 ? "The server sent no authorization code" : "The server refused the sign-in: " + reason));
        return (true, "The sign-in was refused. You can close this tab.");
    }

    private static Dictionary<string, string> Query(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            result[Uri.UnescapeDataString(kv[0])] = Uri.UnescapeDataString((kv.Length > 1 ? kv[1] : "").Replace('+', ' '));
        }
        return result;
    }

    private static string WithQuery(Uri url, IEnumerable<(string Key, string Value)> pairs)
    {
        var extra = string.Join('&', pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        var existing = url.Query.TrimStart('?');
        return new UriBuilder(url) { Query = existing.Length == 0 ? extra : existing + "&" + extra }.Uri.AbsoluteUri;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The loopback redirect (RFC 8252 §7.3): a listener on 127.0.0.1 that takes GET /callback?… while the
    /// sign-in waits, answers a short page, and stops with it.</summary>
    private sealed class Loopback : IDisposable
    {
        private readonly TcpListener listener;
        private readonly CancellationTokenSource stop = new();

        public Loopback(int port)
        {
            listener = Bind(port);
            RedirectUri = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/callback";
            _ = Task.Run(Serve);
        }

        public string RedirectUri { get; }

        private static TcpListener Bind(int port)
        {
            if (port > 0)
            {
                // The port it was registered with, when it is free (servers should accept any port on 127.0.0.1).
                var same = new TcpListener(IPAddress.Loopback, port);
                try { same.Start(); return same; }
                catch (SocketException) { }
            }
            var any = new TcpListener(IPAddress.Loopback, 0);
            any.Start();
            return any;
        }

        private async Task Serve()
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false); }
                catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException or InvalidOperationException) { return; }
                _ = Task.Run(() => Answer(client));
            }
        }

        private static async Task Answer(TcpClient client)
        {
            using (client)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    var stream = client.GetStream();
                    var head = new StringBuilder();
                    var buffer = new byte[2048];
                    while (head.Length < 8192 && !head.ToString().Contains('\n'))
                    {
                        int read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false);
                        if (read == 0) break;
                        head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }
                    var parts = head.ToString().Split('\n')[0].Trim().Split(' ');
                    (int status, string text) = (404, "Not found");
                    if (parts.Length >= 2 && parts[0] == "GET" && parts[1].StartsWith('/') && Uri.TryCreate("http://127.0.0.1" + parts[1], UriKind.Absolute, out var u) && u.AbsolutePath == "/callback")
                    {
                        var (ok, message) = Deliver(Query(u.Query), loopback: true);
                        (status, text) = (ok ? 200 : 400, message);
                    }
                    var body = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>BetterPalette</title><p style=\"font:16px system-ui,sans-serif;margin:48px\">{WebUtility.HtmlEncode(text)}</p>");
                    var reason = status switch { 200 => "OK", 400 => "Bad Request", _ => "Not Found" };
                    var header = $"HTTP/1.1 {status} {reason}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(header), cts.Token).ConfigureAwait(false);
                    await stream.WriteAsync(body, cts.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
            }
        }

        public void Dispose()
        {
            try { stop.Cancel(); } catch (ObjectDisposedException) { }
            listener.Stop();
        }
    }
}
