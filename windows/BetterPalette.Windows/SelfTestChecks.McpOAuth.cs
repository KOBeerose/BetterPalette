// Self-test for the remote MCP servers' OAuth sign-in (McpOAuth.cs), against scripts/fixtures/mcp_oauth_mock.py on
// 127.0.0.1: the challenge, metadata discovery, dynamic client registration, PKCE checked by the token endpoint,
// the resource parameter, forged redirects refused, refresh on a 401 and before expiry, a refused refresh, sign-out
// (secrets gone, tokens revoked), the loopback redirect, your own client ID and the managed allow-list. The browser
// is simulated: McpOAuth.OpenBrowser is replaced by a request to the mock's authorize endpoint, which approves at
// once, and its redirect is handed back as a betterpalette:// link or sent to the 127.0.0.1 listener. Nothing opens.

using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void McpOAuthChecks(Action<string, Func<string?>> Check)
    {
        Check("mcp oauth: challenges, discovery URLs, canonical resource, https only", () =>
        {
            var p = McpOAuth.BearerParams("Basic realm=\"x\", Bearer resource_metadata=\"https://mcp.example.com/.well-known/oauth-protected-resource\", scope=\"files:read files:write\", error=\"invalid_token\", Negotiate abc==");
            if (p == null || p.Count != 3 || p["resource_metadata"] != "https://mcp.example.com/.well-known/oauth-protected-resource" || p["scope"] != "files:read files:write" || p["error"] != "invalid_token")
                return "bearer params: " + (p == null ? "none" : string.Join(" | ", p.Select(kv => kv.Key + "=" + kv.Value)));
            if (McpOAuth.BearerParams("Basic realm=\"x\"") != null) return "a Basic challenge read as Bearer";
            if (McpOAuth.BearerParams("bearer") is not { Count: 0 }) return "a bare Bearer";
            var quoted = McpOAuth.BearerParams("Bearer realm=\"a\\\"b, c\", scope=s1");
            if (quoted?.GetValueOrDefault("realm") != "a\"b, c" || quoted.GetValueOrDefault("scope") != "s1") return "quoted: " + quoted?.GetValueOrDefault("realm");

            string Join(IEnumerable<Uri> urls) => string.Join(" ", urls.Select(u => u.AbsoluteUri));
            if (Join(McpOAuth.AuthorizationServerMetadataUrls(new Uri("https://auth.example.com/tenant1/"))) != "https://auth.example.com/.well-known/oauth-authorization-server/tenant1 https://auth.example.com/.well-known/openid-configuration/tenant1 https://auth.example.com/tenant1/.well-known/openid-configuration")
                return "issuer with a path: " + Join(McpOAuth.AuthorizationServerMetadataUrls(new Uri("https://auth.example.com/tenant1/")));
            if (Join(McpOAuth.AuthorizationServerMetadataUrls(new Uri("https://auth.example.com"))) != "https://auth.example.com/.well-known/oauth-authorization-server https://auth.example.com/.well-known/openid-configuration") return "issuer without a path";
            if (Join(McpOAuth.ResourceMetadataUrls(new Uri("https://mcp.example.com/v1/mcp?x=1"))) != "https://mcp.example.com/.well-known/oauth-protected-resource/v1/mcp https://mcp.example.com/.well-known/oauth-protected-resource") return "resource metadata URLs";

            if (McpOAuth.Canonical(new Uri("HTTPS://MCP.Example.com:443/Mcp/?x=1#f")) != "https://mcp.example.com/Mcp") return "canonical: " + McpOAuth.Canonical(new Uri("HTTPS://MCP.Example.com:443/Mcp/?x=1#f"));
            var mcp = new Uri("https://mcp.example.com/mcp");
            if (!McpOAuth.ResourceCovers("https://mcp.example.com", mcp) || !McpOAuth.ResourceCovers("https://mcp.example.com/mcp/", mcp)) return "a covering resource refused";
            if (McpOAuth.ResourceCovers("https://mcp.example.com/m", mcp) || McpOAuth.ResourceCovers("https://evil.example.com/", mcp) || McpOAuth.ResourceCovers("https://mcp.example.com:8443/", mcp) || McpOAuth.ResourceCovers("http://mcp.example.com/", mcp))
                return "a resource that doesn't cover the URL accepted";
            if (McpOAuth.Secure(new Uri("http://auth.example.com/token")) || !McpOAuth.Secure(new Uri("http://127.0.0.1:9/token")) || !McpOAuth.Secure(new Uri("https://auth.example.com/token"))) return "https rule";

            if (McpOAuth.DefaultOpenBrowser("https://example.com/authorize")) return "a test run opened a browser";
            if (McpOAuth.Handle("betterpalette://oauth?package_name=Extension&code=x&state=y")) return "took an extension's redirect";
            if (!McpOAuth.Handle("betterpalette://oauth/mcp?code=x&state=nobody")) return "didn't take an MCP redirect (refused, nothing waits)";
            return null;
        });

        Check("mcp oauth: sign-in against the mock (metadata, registration, PKCE, resource, forged redirects, refresh, sign-out, loopback, own client, policy)", () => McpOAuthAgainstMock());
    }

    private static string? McpOAuthAgainstMock()
    {
        if (StartMock("mcp_oauth_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var root = $"http://127.0.0.1:{port}";
        var hub = McpHub.Shared;
        var server = new McpServerConfig { Name = "secure", Url = root + "/mcp" };
        var openBefore = McpOAuth.OpenBrowser;
        var timeoutBefore = McpOAuth.Timeout;
        var policyBefore = ManagedOverlay.Current;
        using var web = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(20) };
        var opened = new List<string>();
        var problems = new List<string>();
        bool forge = false;

        string Get(string url)
        {
            using var response = web.Send(new HttpRequestMessage(HttpMethod.Get, url));
            using var reader = new StreamReader(response.Content.ReadAsStream());
            return reader.ReadToEnd();
        }
        void Control(string path) { using var _ = web.Send(new HttpRequestMessage(HttpMethod.Post, root + path)); }
        List<string> Seen() => JsonNode.Parse(Get(root + "/control/state"))!["seen"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
        int Registered() => JsonNode.Parse(Get(root + "/control/state"))!["registered"]!.GetValue<int>();
        void Problem(string text) { lock (problems) problems.Add(text); }

        // The "browser": GET the authorization URL (the mock approves at once) and hand its redirect back.
        void Browse(string url, bool forged)
        {
            try
            {
                var state = Regex.Match(url, "[?&]state=([^&]+)").Groups[1].Value;
                if (forged)
                {
                    // A redirect with another state, then one with the right state from another issuer: both refused,
                    // and the sign-in keeps waiting for the real one.
                    if (!McpOAuth.Handle("betterpalette://oauth/mcp?code=forged&state=x" + state)) Problem("a forged state wasn't taken");
                    if (!McpOAuth.Handle($"betterpalette://oauth/mcp?code=forged&state={state}&iss=" + Uri.EscapeDataString("http://evil.example"))) Problem("a forged issuer wasn't taken");
                    if (!McpOAuth.IsWaiting(server.Id)) Problem("a forged redirect ended the sign-in");
                }
                using var response = web.Send(new HttpRequestMessage(HttpMethod.Get, url));
                var location = response.Headers.Location?.OriginalString;
                if (location == null)
                {
                    Problem($"authorize: HTTP {(int)response.StatusCode} {new StreamReader(response.Content.ReadAsStream()).ReadToEnd()}");
                    return;
                }
                if (location.StartsWith("betterpalette:", StringComparison.Ordinal))
                {
                    if (!McpOAuth.Handle(location)) Problem("redirect not taken: " + location);
                    return;
                }
                // The loopback listener: a wrong state is answered 400 and changes nothing, then the real redirect.
                using (var bad = web.Send(new HttpRequestMessage(HttpMethod.Get, Regex.Replace(location, "state=[^&]*", "state=wrong"))))
                    if ((int)bad.StatusCode != 400) Problem("loopback, wrong state: HTTP " + (int)bad.StatusCode);
                using var ok = web.Send(new HttpRequestMessage(HttpMethod.Get, location));
                if ((int)ok.StatusCode != 200) Problem("loopback: HTTP " + (int)ok.StatusCode);
            }
            catch (Exception e) { Problem("browser: " + e.Message); }
        }

        string? SignIn()
        {
            var task = McpOAuth.SignIn(server);
            if (!Pump(task, TimeSpan.FromSeconds(40))) return "sign-in timed out";
            lock (problems) { if (problems.Count > 0) return string.Join("; ", problems); }
            return task.IsFaulted ? "sign-in: " + task.Exception!.InnerException!.Message : null;
        }
        string Call(string tool)
        {
            var found = hub.Status(server).Tools.FirstOrDefault(t => t.Name == tool);
            if (found == null) return "no tool " + tool;
            try { return PumpResult(hub.CallAsync(found, new JsonObject())).Text; }
            catch (AggregateException e) { return "failed: " + e.InnerException?.Message; }
        }
        string? Connect()
        {
            if (!Pump(hub.ToolsAsync(server), TimeSpan.FromSeconds(40))) return "connect timed out";
            return hub.Status(server).Running ? null : "connect: " + hub.Status(server).Error;
        }

        try
        {
            McpOAuth.Timeout = TimeSpan.FromSeconds(20);
            McpOAuth.OpenBrowser = url =>
            {
                lock (opened) opened.Add(url);
                bool f = forge;
                Task.Run(() => Browse(url, f));
                return true;
            };

            // Not signed in: the 401 and its challenge.
            Pump(hub.ToolsAsync(server), TimeSpan.FromSeconds(40));
            var refused = hub.Status(server).Error ?? "";
            if (hub.Status(server).Running || !refused.Contains("HTTP 401", StringComparison.Ordinal) || !refused.Contains("needs sign-in", StringComparison.Ordinal)) return "before sign-in: " + refused;
            if (!McpOAuth.NeedsSignIn(server) || McpOAuth.IsSignedIn(server) || !McpOAuth.Describe(server).StartsWith("Needs sign-in", StringComparison.Ordinal)) return "needs sign-in: " + McpOAuth.Describe(server);

            // Sign in: protected resource metadata → authorization server metadata → registration → authorize → token.
            forge = true;
            if (SignIn() is { } first) return first;
            forge = false;
            var authorize = opened.Last();
            foreach (var want in new[] { root + "/as/authorize?", "response_type=code", "client_id=client-1", "code_challenge_method=S256", "code_challenge=",
                "redirect_uri=" + Uri.EscapeDataString(McpOAuth.DeepLinkRedirect), "resource=" + Uri.EscapeDataString(root + "/mcp"), "scope=mcp%3Atools" })
                if (!authorize.Contains(want, StringComparison.Ordinal)) return $"authorization URL has no {want}: {authorize}";
            var seen = Seen();
            if (!seen.Contains("register redirect=betterpalette://oauth/mcp auth=none")) return "registration: " + string.Join(" | ", seen);
            if (!seen.Contains($"token authorization_code pkce=ok resource={root}/mcp") || seen.Any(s => s.Contains("refused", StringComparison.Ordinal))) return "token: " + string.Join(" | ", seen);
            if (!McpOAuth.IsSignedIn(server) || McpOAuth.NeedsSignIn(server) || !McpOAuth.Describe(server).StartsWith("Signed in (OAuth, 127.0.0.1)", StringComparison.Ordinal)) return "after sign-in: " + McpOAuth.Describe(server);

            // The tokens: in secrets.dat only (DPAPI), not in settings.json, an export or any other file.
            var stored = McpOAuth.Load(server.Id)!;
            var access = stored.AccessToken!;
            if (stored.RefreshToken == null || !SecretStore.Has(McpOAuth.StateKey(server.Id))) return "tokens not in the secret store";
            var settings = Settings.Data.Clone();
            settings.McpServers = new() { server };
            if (JsonSerializer.Serialize(settings, Settings.Json).Contains(access, StringComparison.Ordinal)
                || Exchange.Export(Exchange.Kind.Settings, settings, Array.Empty<Snippet>()).Contains(access, StringComparison.Ordinal)) return "a token in settings or an export";
            foreach (var dir in new[] { Settings.Directory, Settings.LocalDirectory }.Distinct().Where(Directory.Exists))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        if (new FileInfo(file).Length > 4 << 20) continue;
                        var bytes = File.ReadAllBytes(file);
                        var text = System.Text.Encoding.UTF8.GetString(bytes);
                        if (text.Contains(access, StringComparison.Ordinal) || text.Contains(stored.RefreshToken, StringComparison.Ordinal)) return "a token in plain text in " + file;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }

            // Connected with the token.
            if (Connect() is { } c1) return c1;
            if (Call("whoami") != "token=" + access) return "whoami: " + Call("whoami");
            if (!McpOAuth.StatusSuffix(server).Contains("signed in", StringComparison.Ordinal)) return "status suffix";

            // The server stops taking the token: a 401, one refresh (with the resource), the call goes through.
            Control("/control/expire");
            var renewed = Call("whoami");
            var second = McpOAuth.Load(server.Id)?.AccessToken;
            if (second == null || second == access || renewed != "token=" + second) return $"refresh on 401: {renewed}";
            if (!Seen().Contains($"token refresh_token resource={root}/mcp")) return "refresh: " + string.Join(" | ", Seen());

            // About to expire: renewed before the request, with no 401 first.
            int unauthorized = Seen().Count(s => s == "mcp 401");
            McpOAuth.ExpireForTest(server.Id);
            hub.Stop(server.Id);
            if (Connect() is { } c2) return c2;
            var third = McpOAuth.Load(server.Id)?.AccessToken;
            if (third == null || third == second || Call("whoami") != "token=" + third) return "refresh before expiry: " + Call("whoami");
            if (Seen().Count(s => s == "mcp 401") != unauthorized) return "the expired token was sent anyway";

            // The refresh token stops working too: the call fails with "needs sign-in" and the tokens are dropped.
            Control("/control/drop");
            var dropped = Call("whoami");
            if (!dropped.Contains("HTTP 401", StringComparison.Ordinal) || !dropped.Contains("needs sign-in", StringComparison.Ordinal)) return "refused refresh: " + dropped;
            if (McpOAuth.IsSignedIn(server) || !McpOAuth.NeedsSignIn(server) || McpOAuth.Load(server.Id)?.RefreshToken != null) return "tokens kept after a refused refresh";

            // Signing in again reuses the registered client.
            if (SignIn() is { } again) return "again: " + again;
            if (Registered() != 1 || !opened.Last().Contains("client_id=client-1", StringComparison.Ordinal)) return "registered twice: " + Registered();

            // Sign out: the secrets go, the tokens are revoked, the connection closes.
            hub.Stop(server.Id);
            if (Connect() is { } c3) return c3;
            if (!Pump(McpOAuth.SignOut(server), TimeSpan.FromSeconds(20))) return "sign-out timed out";
            if (SecretStore.Has(McpOAuth.StateKey(server.Id)) || McpOAuth.IsSignedIn(server) || hub.Status(server).Running) return "after sign-out";
            if (!Seen().Contains("revoke refresh_token client=client-1")) return "revocation: " + string.Join(" | ", Seen());

            // A server that refuses betterpalette:// redirects: registered again with a 127.0.0.1 listener.
            Control("/control/loopback-only");
            if (SignIn() is { } loop) return "loopback: " + loop;
            var redirect = McpOAuth.Load(server.Id)?.RedirectUri ?? "";
            if (!redirect.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) || !redirect.EndsWith("/callback", StringComparison.Ordinal)) return "loopback redirect: " + redirect;
            if (!Seen().Any(s => s.StartsWith("register redirect=http://127.0.0.1:", StringComparison.Ordinal)) || Registered() != 2) return "loopback registration: " + string.Join(" | ", Seen());
            hub.Stop(server.Id);
            if (Connect() is { } c4) return c4;
            if (!Call("whoami").StartsWith("token=access-", StringComparison.Ordinal)) return "loopback token: " + Call("whoami");
            Pump(McpOAuth.SignOut(server), TimeSpan.FromSeconds(20));

            // Your own client ID: no registration, that client in the authorization URL.
            McpOAuth.SetConfiguredClient(server.Id, " preset ", null, loopback: false);
            if (SignIn() is { } own) return "own client: " + own;
            if (Registered() != 2 || !opened.Last().Contains("client_id=preset&", StringComparison.Ordinal) || McpOAuth.Load(server.Id)?.Registered != false) return "own client: " + opened.Last();
            Pump(McpOAuth.SignOut(server), TimeSpan.FromSeconds(20));
            if (McpOAuth.ConfiguredClient(server.Id)?.ClientId != "preset") return "sign-out forgot your client ID";

            // A managed allow-list without this URL: no sign-in starts.
            ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["AllowedMCPServers"] = new[] { "https://mcp.example.com/*" } }));
            int count = opened.Count;
            var blocked = McpOAuth.SignIn(server);
            Pump(blocked, TimeSpan.FromSeconds(10));
            if (!blocked.IsFaulted || blocked.Exception?.InnerException?.Message.Contains("doesn't allow the MCP server", StringComparison.Ordinal) != true || opened.Count != count) return "policy: " + blocked.Exception?.InnerException?.Message;
            ManagedOverlay.Current = policyBefore;

            // Deleting the server forgets everything.
            McpOAuth.Forget(server.Id);
            if (SecretStore.Has(McpOAuth.ClientKey(server.Id)) || SecretStore.Has(McpOAuth.StateKey(server.Id))) return "forget";
            Notes["mcpOAuth"] = $"{Seen().Count} mock events; deep link and loopback redirects; {opened.Count} sign-ins";
            return null;
        }
        finally
        {
            ManagedOverlay.Current = policyBefore;
            McpOAuth.OpenBrowser = openBefore;
            McpOAuth.Timeout = timeoutBefore;
            hub.StopAll();
            McpOAuth.Forget(server.Id);
            StopMock(mock);
        }
    }
}
