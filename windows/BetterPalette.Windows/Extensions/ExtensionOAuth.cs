// OAuth for extensions (Raycast's OAuth.PKCEClient: authorize, getTokens, setTokens, removeTokens), with our own
// redirect and never Raycast's services: a port of macos/Sources/Extensions/ExtensionOAuth.swift.
//
// - The extension builds the authorization URL itself (the runtime's PKCEClient makes the PKCE verifier, the S256
//   challenge and the state; the verifier never leaves its process). bp-overlay.js points its redirect URI at
//   betterpalette://oauth?package_name=Extension (register that with the provider) instead of raycast.com/redirect.
// - authorize opens the URL in the browser and waits (up to 10 minutes) for the redirect, which arrives as a
//   betterpalette:// link (DeepLinks.cs → App.OpenLink → Handle). The `state` in the redirect picks the waiting
//   request; the code goes back to the extension, which exchanges it with the provider and calls setTokens.
// - Raycast's OAuth proxies (*.oauth.raycast.com, which @raycast/utils' built-in providers use) are refused: the
//   extension gets "needs a personal access token" and, if it declares a password preference, its preferences open.
// - Tokens live in the DPAPI SecretStore (secrets.dat) as "ext-oauth:<extension>", one entry per providerId: never in a
//   file the extension's sandbox can read, never in settings.json, never backed up. Uninstalling removes them.
// - Only extensions whose install-time scan found OAuth use may start a sign-in (ExtensionHost gates OAuth/authorize).
//
// While a sign-in waits, the palette has hidden (the browser took the focus) and would stop the command:
// ExtensionHost.Stop() defers itself, and once the tokens are saved the host is stopped and the command opens in the
// palette again (OpenCommand, set by the palette).

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace BetterPalette.Extensions;

internal static class ExtensionOAuth
{
    public const string RedirectUri = "betterpalette://oauth?package_name=Extension";
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    private sealed record Waiting(ExtensionHost Host, string Provider, Action<string?, string?> Done, DispatcherTimer Timer);

    private static readonly Dictionary<string, Waiting> waiting = new(); // state → request (UI thread)
    /// <summary>Hosts that got their code after the palette had let them go: stopped once their tokens are saved.</summary>
    private static readonly HashSet<ExtensionHost> finishing = new();

    /// <summary>Opens a command in the palette again after its sign-in (set by the palette).</summary>
    public static Action<string, ExtLaunchOptions> OpenCommand { get; set; } = (_, _) => { };

    public static bool IsWaiting(ExtensionHost host) => waiting.Values.Any(w => w.Host == host) || finishing.Contains(host);

    /// <summary>The host is going away for good (disposed): nothing waits for it any more.</summary>
    public static void Forget(ExtensionHost host)
    {
        foreach (var key in waiting.Where(kv => kv.Value.Host == host).Select(kv => kv.Key).ToList())
        {
            waiting[key].Timer.Stop();
            waiting.Remove(key);
        }
        finishing.Remove(host);
    }

    // ---- authorize ---------------------------------------------------------------------------------------------------

    /// <summary>Whether `url` goes through one of Raycast's hosted OAuth proxies or redirect pages.</summary>
    public static bool UsesRaycastService(Uri url) =>
        url.Host.Equals("raycast.com", StringComparison.OrdinalIgnoreCase) || url.Host.EndsWith(".raycast.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>Validates and rewrites an authorization URL: Raycast proxies are refused, a Raycast redirect_uri is
    /// replaced by ours. Returns the URL to open and its `state`, or the reason it can't be used.</summary>
    public static (string? Url, string? State, string? Error) Prepare(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http"))
            return (null, null, $"Not an authorization URL: {(text.Length > 80 ? text[..80] : text)}");
        if (UsesRaycastService(url))
            return (null, null, "This extension signs in through Raycast's OAuth service, which BetterPalette doesn't use. It needs a personal access token: set one in Configure Extension (Ctrl+Shift+,).");
        string? state = null;
        var pairs = url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
        for (int i = 0; i < pairs.Count; i++)
        {
            var kv = pairs[i].Split('=', 2);
            var value = Uri.UnescapeDataString((kv.Length > 1 ? kv[1] : "").Replace('+', ' '));
            if (kv[0] == "state") state = value;
            if (kv[0] == "redirect_uri" && Uri.TryCreate(value, UriKind.Absolute, out var redirect)
                && (redirect.Scheme is "raycast" or "com.raycast" or "vicinae" || redirect.Scheme is "https" or "http" && UsesRaycastService(redirect)))
            {
                pairs[i] = "redirect_uri=" + Uri.EscapeDataString(RedirectUri);
            }
        }
        var rebuilt = new UriBuilder(url) { Query = string.Join('&', pairs) };
        return (rebuilt.Uri.AbsoluteUri, state, null);
    }

    public static void Authorize(ExtensionHost host, JsonObject payload, Action<string?, string?> done)
    {
        var provider = payload["client"]?["name"]?.ToString() is { Length: > 0 } name ? name : host.Ext.Title;
        var (url, state, error) = Prepare(payload["url"]?.ToString() ?? "");
        if (url == null)
        {
            ExtensionHost.Log($"[{host.Ext.Name}] OAuth refused: {error}");
            done(null, error);
            // The PAT path: an optional password preference the extension reads instead of signing in.
            if (ExtensionRegistry.DeclaredPreferences(host.Ext, host.Command).Any(p => p.Type == "password")) host.OnOpenPreferences();
            return;
        }
        var key = state ?? "nostate-" + Guid.NewGuid();
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher) { Interval = Timeout };
        timer.Tick += (_, _) => Finish(key, null, $"Signing in to {provider} timed out");
        waiting[key] = new Waiting(host, provider, done, timer);
        timer.Start();
        ExtensionHost.Log($"[{host.Ext.Name}] OAuth: signing in to {provider} at {new Uri(url).Host}");
        if (host.SideEffectOverride is { } capture) { capture("OAuth/authorize", new JsonObject { ["target"] = url }); return; }
        Hud.Show($"Sign in to {provider} in your browser");
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { Finish(key, null, $"Couldn't open the browser: {e.Message}"); }
    }

    // ---- The redirect ------------------------------------------------------------------------------------------------

    /// <summary>betterpalette://oauth?code=…&amp;state=… (or ?error=…). True if it was an OAuth redirect.</summary>
    public static bool Handle(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var url) || !url.Scheme.Equals(DeepLinks.Scheme, StringComparison.OrdinalIgnoreCase)
            || !url.Host.Equals("oauth", StringComparison.OrdinalIgnoreCase)) return false;
        var query = new Dictionary<string, string>();
        foreach (var pair in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            query[kv[0]] = Uri.UnescapeDataString((kv.Length > 1 ? kv[1] : "").Replace('+', ' '));
        }
        // The state picks the request; a provider that drops it still works when only one sign-in is waiting.
        var key = query.TryGetValue("state", out var state) && waiting.ContainsKey(state) ? state : waiting.Count == 1 ? waiting.Keys.First() : null;
        if (key == null)
        {
            Hud.Show("No sign-in is waiting for this redirect");
            return true;
        }
        if (query.TryGetValue("code", out var code) && code.Length > 0) Finish(key, code, null);
        else
        {
            var reason = string.Join(": ", new[] { query.GetValueOrDefault("error"), query.GetValueOrDefault("error_description") }.Where(s => !string.IsNullOrEmpty(s)));
            Finish(key, null, reason.Length == 0 ? "The provider sent no authorization code" : reason);
        }
        return true;
    }

    private static void Finish(string key, string? code, string? error)
    {
        if (!waiting.Remove(key, out var w)) return;
        w.Timer.Stop();
        bool deferred = w.Host.StopDeferred;
        if (deferred && code != null) finishing.Add(w.Host); // before the reply: Stop() keeps deferring until the tokens are in
        w.Done(code, error);
        if (!deferred) return;
        // The palette let go of this command while we waited: let it exchange the code and save the tokens (or give it
        // 30 s), then stop it and open the command again.
        if (code == null) { w.Host.Stop(); return; }
        After(TimeSpan.FromSeconds(30), () => Reopen(w.Host));
    }

    /// <summary>OAuth/setTokens arrived from `host`.</summary>
    public static void TokensSaved(ExtensionHost host)
    {
        if (finishing.Contains(host)) After(TimeSpan.FromSeconds(1), () => Reopen(host)); // let it finish its own follow-up
    }

    private static void Reopen(ExtensionHost host)
    {
        if (!finishing.Remove(host)) return;
        host.Stop();
        if (Settings.IsTestRun || !host.Command.IsView) return;
        OpenCommand(ExtensionRegistry.Action(host.Ext, host.Command), host.LaunchOptions);
    }

    private static void After(TimeSpan delay, Action work)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher) { Interval = delay };
        timer.Tick += (_, _) => { timer.Stop(); work(); };
        timer.Start();
    }

    // ---- Tokens (DPAPI SecretStore) ----------------------------------------------------------------------------------

    public static string SecretName(string extension) => "ext-oauth:" + extension;

    private static JsonObject All(InstalledExtension ext)
    {
        try { return SecretStore.Get(SecretName(ext.Name)) is { Length: > 0 } json ? JsonNode.Parse(json) as JsonObject ?? new() : new(); }
        catch (JsonException) { return new(); }
    }

    private static string Key(string? provider) => string.IsNullOrEmpty(provider) ? "default" : provider;

    /// <summary>The TokenSet for getTokens (updatedAt in seconds), or null.</summary>
    public static JsonNode? Tokens(InstalledExtension ext, string? provider) => All(ext)[Key(provider)]?.DeepClone();

    public static bool SetTokens(InstalledExtension ext, JsonObject payload)
    {
        if (payload["accessToken"] is not JsonValue a || !a.TryGetValue<string>(out var access)) return false;
        var set = new JsonObject { ["accessToken"] = access, ["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        foreach (var k in new[] { "refreshToken", "idToken", "scope" })
        {
            if (payload[k] is JsonValue v && v.TryGetValue<string>(out var s)) set[k] = s;
        }
        if (payload["expiresIn"] is JsonValue e && e.TryGetValue<double>(out var seconds)) set["expiresIn"] = (long)seconds;
        var all = All(ext);
        all[Key(payload["providerId"]?.ToString())] = set;
        return Write(ext, all);
    }

    public static void RemoveTokens(InstalledExtension ext, string? provider)
    {
        var all = All(ext);
        if (all.Remove(Key(provider))) Write(ext, all);
    }

    /// <summary>Every token of an extension (uninstall, or signing it out from Settings).</summary>
    public static void RemoveAll(string extension) => SecretStore.Set(SecretName(extension), null);

    public static bool HasTokens(string extension) => SecretStore.Has(SecretName(extension));

    private static bool Write(InstalledExtension ext, JsonObject all)
    {
        try
        {
            SecretStore.Set(SecretName(ext.Name), all.Count == 0 ? null : all.ToJsonString());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
    }
}
