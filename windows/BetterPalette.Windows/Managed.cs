// Managed settings for a company rollout (port of macos/Sources/Managed.swift): IT sets policy values with Group
// Policy or Intune (the ADMX template is docs/managed/BetterPalette.admx), and Windows writes them under
//   HKLM\SOFTWARE\Policies\KobeTools\BetterPalette   (computer)
//   HKCU\SOFTWARE\Policies\KobeTools\BetterPalette   (user)
// Both are read; the computer's value wins key by key, as Group Policy does. Users can't write either key without
// admin rights, the counterpart of the Mac's "only keys macOS reports as forced". The value names are the Mac's 13.
// Lists come as a subkey of numbered values (what an ADMX <list> writes), a REG_MULTI_SZ or a comma-separated string.
//
// The policy is read once at launch. It's laid over the user's settings in memory, never written to settings.json:
// remove the policy and the user's own choices come back (ManagedOverlay). It's also checked where each feature
// runs (AI requests, clipboard capture and cleanup; extensions and MCP servers when Windows has them), so a value
// changed some other way still can't get past it.
//
// Windows adds three keys of its own (WindowsKeys, ROADMAP 6.25; the Mac has none of them yet): AIMemory (memory forced off
// or on), AIProviders (the organization's providers, each in settings.json's aiProviders shape, shown read-only beside
// the person's own and never written to settings.json) and AIAPIKey (the key for those providers and for a forced
// provider or endpoint: used for requests only, never logged, shown, written or put in a diagnostics bundle).
//
// Tests never read the real registry: BP_MANAGED_JSON points at a JSON file with the same keys, honoured only in
// test runs (which then ignore the registry) or with BP_HOME set (where the registry still wins key by key).

using System.Text.Json;
using Microsoft.Win32;

namespace BetterPalette;

internal sealed class ManagedPolicy
{
    public bool? AiEnabled { get; private init; }
    /// <summary>Providers the user may pick ("none" is always allowed); null = any. Mac names: apple, ollama, openai, anthropic.</summary>
    public IReadOnlyList<string>? AiAllowedProviders { get; private init; }
    public string? AiProvider { get; private init; }
    public string? AiBaseUrl { get; private init; }
    public string? AiModel { get; private init; }
    public bool? ClipboardHistoryEnabled { get; private init; }
    /// <summary>Retention cap in days (unpinned items).</summary>
    public int? ClipboardMaxDays { get; private init; }
    /// <summary>Added to the user's ignore list; the user can't remove them. Process names here (Mac bundle ids don't apply).</summary>
    public IReadOnlyList<string> ClipboardIgnoredApps { get; private init; } = Array.Empty<string>();
    public bool? ExtensionsEnabled { get; private init; }
    /// <summary>Extension names allowed to run and be installed; null = any.</summary>
    public IReadOnlyList<string>? ExtensionAllowList { get; private init; }
    public bool? ExtensionSandboxRequired { get; private init; }
    public bool? McpEnabled { get; private init; }
    /// <summary>Command lines MCP servers may run (a trailing * matches any rest); null = any.</summary>
    public IReadOnlyList<string>? AllowedMcpServers { get; private init; }
    /// <summary>Windows: AI memory forced off (false) or on (true); null = the person's choice.</summary>
    public bool? AiMemory { get; private init; }
    /// <summary>Windows: the organization's AI providers (ids derived from their names, so a key saved for one stays put).</summary>
    public IReadOnlyList<AiProviderConfig> OrgProviders { get; private init; } = Array.Empty<AiProviderConfig>();
    /// <summary>Windows: the organization's API key for its providers and for a forced provider or endpoint. Never logged.</summary>
    public string? AiKey { get; private init; }
    /// <summary>Where the values came from: "registry", "BP_MANAGED_JSON", or both.</summary>
    public string Source { get; private init; } = "";
    /// <summary>Value names that aren't one of the 13, or had the wrong type (logged, ignored).</summary>
    public IReadOnlyList<string> Ignored { get; private init; } = Array.Empty<string>();

    public const string RegistryPath = @"SOFTWARE\Policies\KobeTools\BetterPalette";
    public const string Note = "Managed by your organization";
    public static readonly string[] Keys =
    {
        "AIEnabled", "AIAllowedProviders", "AIProvider", "AIBaseURL", "AIModel", "ClipboardHistoryEnabled", "ClipboardMaxDays",
        "ClipboardIgnoredApps", "ExtensionsEnabled", "ExtensionAllowList", "ExtensionSandboxRequired", "MCPEnabled", "AllowedMCPServers",
    };
    /// <summary>Windows-only value names (the Mac's Managed.swift doesn't read them yet).</summary>
    public static readonly string[] WindowsKeys = { "AIMemory", "AIProviders", "AIAPIKey" };
    private static readonly string[] ProviderNames = { "apple", "ollama", "openai", "anthropic", AiCli.Claude, AiCli.Codex };

    public static ManagedPolicy None { get; } = new(new Dictionary<string, object>());

    /// <summary>The policy in force (read at launch).</summary>
    public static ManagedPolicy Current => ManagedOverlay.Current.Policy;

    public bool IsActive => AiEnabled != null || AiAllowedProviders != null || AiProvider != null || AiBaseUrl != null || AiModel != null
        || ClipboardHistoryEnabled != null || ClipboardMaxDays != null || ClipboardIgnoredApps.Count > 0 || ExtensionsEnabled != null
        || ExtensionAllowList != null || ExtensionSandboxRequired != null || McpEnabled != null || AllowedMcpServers != null
        || AiMemory != null || OrgProviders.Count > 0 || AiKey != null;

    /// <summary>Values by name: bool, int/long, string, or a list of strings (string[] / List / JsonElement array).
    /// Unknown names and wrong types are ignored.</summary>
    public ManagedPolicy(IReadOnlyDictionary<string, object> values, string source = "")
    {
        var ignored = new List<string>();
        bool? Bool(string k)
        {
            if (!values.TryGetValue(k, out var v)) return null;
            switch (v)
            {
                case bool b: return b;
                case int i: return i != 0;
                case long l: return l != 0;
                case string s when s.Trim() is "1" or "true" or "True": return true;
                case string s when s.Trim() is "0" or "false" or "False": return false;
                default: ignored.Add(k); return null;
            }
        }
        int? Int(string k)
        {
            if (!values.TryGetValue(k, out var v)) return null;
            long? n = v switch { int i => i, long l => l, string s when long.TryParse(s.Trim(), out var p) => p, _ => null };
            if (n == null) ignored.Add(k);
            return n is >= 1 and <= 100_000 ? (int)n : null;
        }
        string? Text(string k)
        {
            if (!values.TryGetValue(k, out var v)) return null;
            if (v is not string s) { ignored.Add(k); return null; }
            return s.Trim().Length == 0 ? null : s.Trim();
        }
        List<string>? Strings(string k)
        {
            if (!values.TryGetValue(k, out var v)) return null;
            IEnumerable<string>? raw = v switch
            {
                string s => s.Split(','),
                IEnumerable<string> list => list,
                _ => null,
            };
            if (raw == null) { ignored.Add(k); return null; }
            return raw.Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }
        string? Ignore(string k) { ignored.Add(k); return null; }
        Source = source;
        AiEnabled = Bool("AIEnabled");
        AiAllowedProviders = Strings("AIAllowedProviders")?.Select(p => p.ToLowerInvariant()).Where(p => ProviderNames.Contains(p)).Distinct().ToList();
        AiProvider = Text("AIProvider")?.ToLowerInvariant() is { } p && ProviderNames.Contains(p) ? p : null;
        AiBaseUrl = Text("AIBaseURL");
        AiModel = Text("AIModel");
        ClipboardHistoryEnabled = Bool("ClipboardHistoryEnabled");
        ClipboardMaxDays = Int("ClipboardMaxDays");
        ClipboardIgnoredApps = Strings("ClipboardIgnoredApps") ?? new List<string>();
        ExtensionsEnabled = Bool("ExtensionsEnabled");
        ExtensionAllowList = Strings("ExtensionAllowList");
        ExtensionSandboxRequired = Bool("ExtensionSandboxRequired");
        McpEnabled = Bool("MCPEnabled");
        AllowedMcpServers = Strings("AllowedMCPServers");
        AiMemory = Bool("AIMemory");
        OrgProviders = ManagedProviders(values.GetValueOrDefault("AIProviders"), ignored);
        AiKey = values.TryGetValue("AIAPIKey", out var key) ? key is string k && k.Trim().Length > 0 ? k.Trim() : Ignore("AIAPIKey") : null;
        ignored.AddRange(values.Keys.Where(k => !Keys.Contains(k) && !WindowsKeys.Contains(k)));
        Ignored = ignored;
    }

    // ---- Loading ----------------------------------------------------------------------------------------

    /// <summary>A place policy values are read from: the value (or list) under a name, or null when it isn't set.</summary>
    public delegate object? ValueSource(string name);

    /// <summary>At launch: BP_MANAGED_JSON (test runs, BP_HOME) and the registry (never in a test run), the registry winning.</summary>
    public static ManagedPolicy Load() =>
        Load(name => Environment.GetEnvironmentVariable(name), Settings.IsTestRun, Settings.IsTestRun ? null : RegistrySources());

    /// <summary>`registry`: the computer's source first, then the user's (the first that has a value wins).</summary>
    public static ManagedPolicy Load(Func<string, string?> env, bool isTestRun, IReadOnlyList<ValueSource>? registry)
    {
        var values = new Dictionary<string, object>();
        var sources = new List<string>();
        bool overrideAllowed = isTestRun || !string.IsNullOrEmpty(env("BP_HOME"));
        if (overrideAllowed && env("BP_MANAGED_JSON") is { Length: > 0 } path)
        {
            if (FromJson(path) is { } json) { foreach (var (k, v) in json) values[k] = v; sources.Add("BP_MANAGED_JSON"); }
            else Log($"BP_MANAGED_JSON {path} isn't a JSON object; ignored");
        }
        if (registry != null)
        {
            bool any = false;
            foreach (var key in Keys.Concat(WindowsKeys))
            {
                foreach (var source in registry)
                {
                    if (source(key) is not { } v) continue;
                    values[key] = v;
                    any = true;
                    break;
                }
            }
            if (any) sources.Add("registry");
        }
        var policy = new ManagedPolicy(values, string.Join(" + ", sources));
        if (policy.IsActive) Log($"managed settings from {policy.Source}: {policy.Summary}");
        foreach (var k in policy.Ignored) Log($"managed setting {k} isn't one BetterPalette knows (or has the wrong type); ignored");
        return policy;
    }

    /// <summary>A JSON object with the policy's keys, as bool / number / string / array of strings.</summary>
    public static Dictionary<string, object>? FromJson(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var output = new Dictionary<string, object>();
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                object? v = p.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number when p.Value.TryGetInt64(out var n) => n,
                    JsonValueKind.String => p.Value.GetString(),
                    JsonValueKind.Array when p.Value.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.Object) => p.Value.GetRawText(), // AIProviders
                    JsonValueKind.Array => p.Value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray(),
                    _ => null,
                };
                if (v != null) output[p.Name] = v;
            }
            return output;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>HKLM then HKCU, read-only (64-bit view: the app is x64).</summary>
    internal static List<ValueSource> RegistrySources() => new() { name => ReadRegistry(Registry.LocalMachine, name), name => ReadRegistry(Registry.CurrentUser, name) };

    private static object? ReadRegistry(RegistryKey hive, string name)
    {
        try
        {
            using var key = hive.OpenSubKey(RegistryPath, writable: false);
            if (key == null) return null;
            // An ADMX <list>: a subkey of the same name holding "1", "2", … (any value names; numbers in order).
            using (var list = key.OpenSubKey(name, writable: false))
            {
                // An empty subkey (a list policy switched off can leave one) means not set.
                if (list != null && list.ValueCount > 0)
                {
                    return list.GetValueNames()
                        .OrderBy(n => int.TryParse(n, out var i) ? i : int.MaxValue).ThenBy(n => n, StringComparer.Ordinal)
                        .Select(n => list.GetValue(n)?.ToString() ?? "").Where(v => v.Length > 0).ToArray();
                }
            }
            return key.GetValue(name) switch
            {
                int i => i,
                long l => l,
                string s => s,
                string[] multi => multi,
                _ => null,
            };
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    private static void Log(string line) => System.Diagnostics.Trace.WriteLine("BetterPalette: " + line);

    /// <summary>One line for logs and the About page.</summary>
    public string Summary
    {
        get
        {
            static string N(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";
            var parts = new List<string>();
            if (AiEnabled is { } ai) parts.Add($"AI {(ai ? "on" : "off")}");
            if (AiAllowedProviders is { } allowed) parts.Add("AI providers: " + string.Join(", ", allowed));
            if (AiProvider != null) parts.Add("AI provider: " + AiProvider);
            if (AiBaseUrl != null) parts.Add("AI base URL");
            if (AiModel != null) parts.Add("AI model");
            if (ClipboardHistoryEnabled is { } clip) parts.Add($"clipboard {(clip ? "on" : "off")}");
            if (ClipboardMaxDays is { } days) parts.Add($"clipboard ≤ {days} days");
            if (ClipboardIgnoredApps.Count > 0) parts.Add(N(ClipboardIgnoredApps.Count, "ignored app"));
            if (ExtensionsEnabled is { } ext) parts.Add($"extensions {(ext ? "on" : "off")}");
            if (ExtensionAllowList is { } list) parts.Add(N(list.Count, "allowed extension"));
            if (ExtensionSandboxRequired == true) parts.Add("sandbox required");
            if (McpEnabled is { } mcp) parts.Add($"MCP {(mcp ? "on" : "off")}");
            if (AllowedMcpServers is { } servers) parts.Add(N(servers.Count, "allowed MCP server"));
            if (AiMemory is { } memory) parts.Add($"AI memory {(memory ? "on" : "off")}");
            if (OrgProviders.Count > 0) parts.Add(N(OrgProviders.Count, "AI provider") + " supplied");
            if (AiKey != null) parts.Add("AI key supplied"); // never the key itself
            return string.Join(" · ", parts);
        }
    }

    // ---- Settings overlay ---------------------------------------------------------------------------------

    /// <summary>Lays the policy over settings (idempotent), as the Mac's apply(to:).</summary>
    public void Apply(SettingsData d)
    {
        if (AiEnabled == false) d.AiProvider = "none";
        else if (AiProvider is { } p && AllowsProvider(p)) d.AiProvider = p;
        else if (!AllowsProvider(d.AiProvider)) d.AiProvider = AiAllowedProviders?.FirstOrDefault(a => AiProviders.Normalize(a) != "none") ?? "none";
        if (AiBaseUrl != null) d.AiBaseUrl = AiBaseUrl;
        if (AiModel != null) d.AiModel = AiModel;
        if (ClipboardHistoryEnabled is { } on) d.ClipboardHistory = on;
        if (AiMemory is { } memory) d.AiMemory = memory;
        if (OrgProviders.Count > 0)
        {
            // The organization's providers first, as the policy has them; a person's own provider of the same name is
            // set aside (one name, one provider: "model@Name" must stay unambiguous). ForFile brings it back.
            d.ExtraProviders.RemoveAll(p => IsManagedProvider(p.Id) || OrgProviders.Any(m => string.Equals(m.Name.Trim(), p.Name.Trim(), StringComparison.OrdinalIgnoreCase)));
            d.ExtraProviders.InsertRange(0, OrgProviders.Select(Copy));
        }
        if (ClipboardMaxDays is { } cap)
        {
            // The cap wins over "keep forever" too (Settings.Extras.cs): forever becomes the cap itself.
            d.ClipboardRetentionDays = d.ClipboardKeepForever ? cap : Math.Min(d.ClipboardRetentionDays, cap);
            d.ClipboardKeepForever = false;
        }
    }

    // ---- Locks (Settings window) ----------------------------------------------------------------------

    public bool LocksAiProvider => AiEnabled == false || (AiProvider != null && AllowsProvider(AiProvider));
    public bool LocksAiBaseUrl => AiBaseUrl != null;
    public bool LocksAiModel => AiModel != null;
    public bool LocksClipboardHistory => ClipboardHistoryEnabled != null;
    public bool LocksAiMemory => AiMemory != null;

    /// <summary>One of the organization's providers (read-only in Settings, never in settings.json).</summary>
    public bool IsManagedProvider(Guid id) => OrgProviders.Any(p => p.Id == id);

    /// <summary>The key a request uses: the organization's for its own providers and for its forced provider or endpoint
    /// (extra == null: the main provider), else null (the secret store's, as before).</summary>
    public string? KeyFor(AiProviderConfig? extra) =>
        AiKey == null ? null
        : extra != null ? (IsManagedProvider(extra.Id) ? AiKey : null)
        : AiProvider != null || AiBaseUrl != null ? AiKey : null;

    private static AiProviderConfig Copy(AiProviderConfig p) => new() { Id = p.Id, Name = p.Name, Provider = p.Provider, BaseUrl = p.BaseUrl, Models = p.Models.ToList() };

    /// <summary>AIProviders: a JSON array of providers (a string), or a list whose entries are one provider each (an
    /// ADMX list, a REG_MULTI_SZ), each {"name", "provider": ollama | openai | anthropic, "baseURL", "models"}.</summary>
    private static IReadOnlyList<AiProviderConfig> ManagedProviders(object? value, List<string> ignored)
    {
        if (value == null) return Array.Empty<AiProviderConfig>();
        var objects = new List<JsonElement>();
        try
        {
            IEnumerable<string> texts = value switch { string s => new[] { s }, IEnumerable<string> list => list, _ => Array.Empty<string>() };
            foreach (var text in texts)
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind == JsonValueKind.Array) objects.AddRange(doc.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => e.Clone()));
                else if (doc.RootElement.ValueKind == JsonValueKind.Object) objects.Add(doc.RootElement.Clone());
            }
        }
        catch (JsonException) { ignored.Add("AIProviders"); return Array.Empty<AiProviderConfig>(); }
        var output = new List<AiProviderConfig>();
        foreach (var o in objects)
        {
            string Field(string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            var name = Field("name");
            var provider = Field("provider").ToLowerInvariant();
            var baseUrl = Field("baseURL");
            if (name.Length == 0 || provider is not ("ollama" or "openai" or "anthropic") || output.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                || baseUrl.Length > 0 && !(Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)))
            {
                ignored.Add("AIProviders"); // that entry; the others still count
                continue;
            }
            var models = o.TryGetProperty("models", out var m) && m.ValueKind == JsonValueKind.Array
                ? m.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!.Trim()).Where(x => x.Length > 0).ToList() : new List<string>();
            // A stable id from the name: a key the person saves for it (secrets.dat, ai-api-key-<ID>) survives a relaunch.
            var id = new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("BetterPalette managed provider:" + name.ToLowerInvariant())));
            output.Add(new AiProviderConfig { Id = id, Name = name, Provider = provider, BaseUrl = baseUrl, Models = models });
        }
        return output;
    }

    // ---- Checks where features run --------------------------------------------------------------------

    public bool AllowsProvider(string provider)
    {
        var p = provider.ToLowerInvariant();
        if (p is "none" or "") return true;
        if (AiEnabled == false) return false;
        return AiAllowedProviders?.Contains(p) ?? true;
    }

    /// <summary>Why an AI request to `provider` must not be sent, or null.</summary>
    public string? AiBlockReason(string provider)
    {
        if (AiEnabled == false) return "AI is turned off by your organization.";
        if (AiBaseUrl != null && AiCli.IsCli(provider)) return $"Your organization sends AI requests to its own endpoint, so {AiProviders.Label(provider)} can't be used.";
        if (AllowsProvider(provider)) return null;
        var allowed = string.Join(", ", (AiAllowedProviders ?? Array.Empty<string>()).Select(AiProviders.Label));
        return $"Your organization doesn't allow {AiProviders.Label(provider)} for AI{(allowed.Length == 0 ? "" : ". Allowed: " + allowed)}.";
    }

    /// <summary>The endpoint and model a request must use: a forced base URL and model win.</summary>
    public (string BaseUrl, string Model) AiEndpoint(string baseUrl, string model) => (AiBaseUrl ?? baseUrl, AiModel ?? model);

    /// <summary>Copies from this process (name without .exe) are never recorded. Entries with a dot (Mac bundle ids) don't apply.</summary>
    public bool IgnoresClipboard(string process) =>
        ClipboardIgnoredApps.Where(a => !a.Contains('.') || a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Any(a => string.Equals(a.Replace(".exe", "", StringComparison.OrdinalIgnoreCase), process, StringComparison.OrdinalIgnoreCase));

    public int ClipboardRetention(int userDays) => ClipboardMaxDays is { } cap ? Math.Min(userDays, cap) : userDays;

    /// <summary>With "keep forever" (Settings.Extras.cs): null is no age limit, which a cap never allows.</summary>
    public int? ClipboardRetention(int userDays, bool forever) => SettingsData.ClipboardRetentionFor(forever, userDays, ClipboardMaxDays);

    /// <summary>Why extension `name` can't run or be installed, or null (for when Windows runs Raycast extensions).</summary>
    public string? ExtensionBlockReason(string name)
    {
        if (ExtensionsEnabled == false) return "Raycast extensions are turned off by your organization.";
        if (ExtensionAllowList is { } list && !list.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            return $"Your organization doesn't allow the “{name}” extension. Ask IT to add it to the allow-list.";
        return null;
    }

    /// <summary>Why the MCP server `name` running `commandLine` (command and arguments joined by spaces) must not start, or null.</summary>
    public string? McpBlockReason(string name, string commandLine)
    {
        if (McpEnabled == false) return "MCP servers are turned off by your organization.";
        if (AllowedMcpServers is not { } list) return null;
        bool ok = list.Any(pattern => pattern.EndsWith('*') ? commandLine.StartsWith(pattern[..^1], StringComparison.Ordinal) : commandLine == pattern);
        return ok ? null : $"Your organization doesn't allow the MCP server “{name}” ({commandLine}).";
    }
}

/// <summary>The policy laid over settings: Settings.Data is the user's values with the policy applied; settings.json
/// keeps the user's own values for the fields the policy overrides (the Mac's userValues / managedValues).</summary>
internal sealed class ManagedOverlay
{
    private static ManagedOverlay? current;
    /// <summary>Created on first use (Settings.Load), after Settings.IsTestRun is set.</summary>
    public static ManagedOverlay Current { get => current ??= new ManagedOverlay(ManagedPolicy.Load()); internal set => current = value; }

    public ManagedPolicy Policy { get; }
    private SettingsData? user, managed;

    public ManagedOverlay(ManagedPolicy policy) { Policy = policy; }

    /// <summary>At load: the decoded settings become the effective ones.</summary>
    public SettingsData Begin(SettingsData decoded)
    {
        if (!Policy.IsActive) return decoded;
        user = decoded.Clone();
        Policy.Apply(decoded);
        managed = decoded.Clone();
        return decoded;
    }

    /// <summary>Every update: locked values snap back.</summary>
    public SettingsData Enforce(SettingsData next)
    {
        if (Policy.IsActive) Policy.Apply(next);
        return next;
    }

    /// <summary>What settings.json gets: for each field the policy may change, the user's own value, unless the user changed it
    /// themselves (then it's theirs, and not locked).</summary>
    public SettingsData ForFile(SettingsData effective)
    {
        if (!Policy.IsActive || user == null || managed == null) return effective;
        var output = effective.Clone();
        void Keep<T>(Func<SettingsData, T> get, Action<SettingsData, T> set)
        {
            var now = get(output);
            if (EqualityComparer<T>.Default.Equals(now, get(managed))) set(output, get(user));
            else { set(user, now); set(managed, now); }
        }
        Keep(d => d.AiProvider, (d, v) => d.AiProvider = v);
        Keep(d => d.AiBaseUrl, (d, v) => d.AiBaseUrl = v);
        Keep(d => d.AiModel, (d, v) => d.AiModel = v);
        Keep(d => d.ClipboardHistory, (d, v) => d.ClipboardHistory = v);
        Keep(d => d.AiMemory, (d, v) => d.AiMemory = v);
        // The organization's providers are the policy's, never the file's; the person's own ones it set aside come back.
        if (Policy.OrgProviders.Count > 0)
        {
            output.ExtraProviders.RemoveAll(p => Policy.IsManagedProvider(p.Id));
            foreach (var mine in user.ExtraProviders.Where(p => !Policy.IsManagedProvider(p.Id) && output.ExtraProviders.All(o => o.Id != p.Id)
                         && Policy.OrgProviders.Any(m => string.Equals(m.Name.Trim(), p.Name.Trim(), StringComparison.OrdinalIgnoreCase))))
                output.ExtraProviders.Add(mine);
        }
        // A number of days the user picked under the policy also ends their "keep forever" (the policy itself turns it off).
        bool pickedDays = output.ClipboardRetentionDays != managed.ClipboardRetentionDays;
        Keep(d => d.ClipboardRetentionDays, (d, v) => d.ClipboardRetentionDays = v);
        if (pickedDays) user.ClipboardKeepForever = managed.ClipboardKeepForever = output.ClipboardKeepForever;
        else Keep(d => d.ClipboardKeepForever, (d, v) => d.ClipboardKeepForever = v);
        return output;
    }
}
