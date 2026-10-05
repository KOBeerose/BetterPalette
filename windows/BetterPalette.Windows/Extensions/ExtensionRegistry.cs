// Installed Raycast extensions (built from source by windows/install-extension.ps1) and their commands: a port of
// macos/Sources/Extensions/ExtensionRegistry.swift.
//
// Layout, under %LOCALAPPDATA%\BetterPalette (Settings.LocalDirectory; a test run's own temp folder, or $BP_HOME):
//   extensions\<name>\package.json      the extension's manifest, unchanged
//   extensions\<name>\<command>.js      one esbuild bundle per command
//   extensions\<name>\assets\           icons and other assets (the runtime's environment.assetsPath)
//   extensions\<name>\storage.json      LocalStorage (written by ExtensionHost, never by the extension itself)
//   extensions\<name>\preferences.json  preference values; password preferences are NOT here but in the DPAPI
//                                       SecretStore (secrets.dat) as "ext:<name>:<preference>"
//   extensions\<name>\state.json        palette state: stored dropdown and form values
//   extensions\extensions.lock.json     source commit, bundle sha256s and capability scan per extension
//   support\<name>\                     the runtime's environment.supportPath (Cache, the extension's own files)
//   runtime\node-v22.23.1\node.exe      the pinned Node (NodeRuntime.cs); always the real one, even in test runs

using System.Text.Json;
using System.Text.Json.Nodes;
using BetterPalette.Core;

namespace BetterPalette.Extensions;

internal sealed class ExtensionCommand
{
    public required string Name { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    /// <summary>"view" | "no-view" | "menu-bar".</summary>
    public string Mode { get; init; } = "view";
    public IReadOnlyList<string> Keywords { get; init; } = Array.Empty<string>();
    public string? Icon { get; init; }
    public JsonObject Manifest { get; init; } = new();

    public bool IsView => Mode == "view";
    public bool IsMenuBar => Mode == "menu-bar";

    /// <summary>The manifest's background `interval` ("10s", "5m", "1h", "1d"), or null.</summary>
    public TimeSpan? Interval
    {
        get
        {
            if (Manifest["interval"]?.ToString() is not { Length: > 1 } raw) return null;
            if (!double.TryParse(raw[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) || n <= 0) return null;
            return raw[^1] switch { 's' => TimeSpan.FromSeconds(n), 'm' => TimeSpan.FromMinutes(n), 'h' => TimeSpan.FromHours(n), 'd' => TimeSpan.FromDays(n), _ => null };
        }
    }
}

internal sealed class InstalledExtension
{
    public required string Name { get; init; }
    public required string Title { get; init; }
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string? Icon { get; init; }
    public required string Dir { get; init; }
    public required IReadOnlyList<ExtensionCommand> Commands { get; init; }
    public JsonObject Manifest { get; init; } = new();

    public string Assets => Path.Combine(Dir, "assets");
    public string Bundle(ExtensionCommand c) => Path.Combine(Dir, c.Name + ".js");
    /// <summary>The manifest's platforms: an extension that lists only macOS probably won't work here.</summary>
    public bool DeclaresWindows => Manifest["platforms"] is not JsonArray a || a.Any(p => string.Equals(p?.GetValue<string>(), "Windows", StringComparison.OrdinalIgnoreCase));
}

internal static class ExtensionRegistry
{
    /// <summary>The folder the runtime calls vicinae_path: support\ and extensions\ live under it.</summary>
    public static string Root => Settings.LocalDirectory;
    public static string InstallDirectory => Path.Combine(Root, "extensions");
    public static string SupportDirectory(string name) => Path.Combine(Root, "support", name);
    public static string LockFile => Path.Combine(InstallDirectory, "extensions.lock.json");

    /// <summary>Where an extension's own data (storage.json, preferences.json, state.json) lives: its folder.</summary>
    public static string DataDirectory(string name)
    {
        var dir = Path.Combine(InstallDirectory, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static List<InstalledExtension> installed = new();
    public static IReadOnlyList<InstalledExtension> Installed => installed;

    /// <summary>An extension was installed, switched on or off, or its preferences changed: the root index rebuilds.</summary>
    public static event Action? Changed;
    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>Rescans the install folder (a few package.json reads); called on every index rebuild, off the UI thread.</summary>
    public static IReadOnlyList<InstalledExtension> Reload()
    {
        var found = new List<InstalledExtension>();
        if (Directory.Exists(InstallDirectory))
        {
            foreach (var dir in Directory.EnumerateDirectories(InstallDirectory).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (Load(dir) is { } ext) found.Add(ext);
            }
        }
        installed = found;
        return found;
    }

    /// <summary>One extension folder, or null if it has no manifest or no built command.</summary>
    public static InstalledExtension? Load(string dir)
    {
        try
        {
            var pkg = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "package.json"))) as JsonObject;
            if (pkg == null) return null;
            var name = Path.GetFileName(dir);
            var title = Str(pkg, "title") ?? name;
            var commands = new List<ExtensionCommand>();
            foreach (var c in (pkg["commands"] as JsonArray ?? new()).OfType<JsonObject>())
            {
                if (Str(c, "name") is not { } cmd) continue;
                var mode = Str(c, "mode") ?? "view";
                if (mode is not ("view" or "no-view" or "menu-bar") || !File.Exists(Path.Combine(dir, cmd + ".js"))) continue;
                commands.Add(new ExtensionCommand
                {
                    Name = cmd, Title = Str(c, "title") ?? cmd, Subtitle = Str(c, "subtitle") ?? title, Mode = mode,
                    Keywords = (c["keywords"] as JsonArray ?? new()).Select(k => k?.ToString() ?? "").Where(k => k.Length > 0).ToList(),
                    Icon = Str(c, "icon"), Manifest = c,
                });
            }
            if (commands.Count == 0) return null;
            return new InstalledExtension
            {
                Name = name, Title = title, Author = Str(pkg, "author") ?? "", Description = Str(pkg, "description") ?? "",
                Icon = Str(pkg, "icon"), Dir = dir, Commands = commands, Manifest = pkg,
            };
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static string Action(InstalledExtension ext, ExtensionCommand c) => $"ext:{ext.Name}/{c.Name}";

    /// <summary>"ext:svgl/index" → the extension and command, if still installed.</summary>
    public static (InstalledExtension Ext, ExtensionCommand Command)? Find(string action)
    {
        if (!action.StartsWith("ext:", StringComparison.Ordinal)) return null;
        var parts = action[4..].Split('/', 2);
        if (parts.Length != 2) return null;
        if (installed.Count == 0) Reload();
        var ext = installed.FirstOrDefault(e => e.Name == parts[0]);
        var cmd = ext?.Commands.FirstOrDefault(c => c.Name == parts[1]);
        return ext != null && cmd != null ? (ext, cmd) : null;
    }

    /// <summary>Root search: one entry per command, the extension's title as subtitle (as on the Mac). Commands switched
    /// off in Settings (the Mac's disabledCommands) stay out, and so does everything of an extension the managed policy
    /// doesn't allow. ↵ on a menu-bar command puts it in the tray menu (ExtensionMenuBar.cs).</summary>
    public static int Index(CoreIndex index, SettingsData settings)
    {
        int n = 0;
        var disabled = settings.DisabledCommands.ToHashSet(StringComparer.Ordinal);
        foreach (var ext in Reload())
        {
            if (ManagedPolicy.Current.ExtensionBlockReason(ext.Name) != null) continue;
            foreach (var c in ext.Commands)
            {
                var action = Action(ext, c);
                if (disabled.Contains(action)) continue;
                index.Add(Kind.Command, c.Title, ext.Title, action, string.Join(' ', new[] { ext.Name, ext.Title }.Concat(c.Keywords)));
                n++;
            }
        }
        return n;
    }

    // ---- Uninstalling -----------------------------------------------------------------------------------

    /// <summary>Raised before an extension's files go, so whatever is running from them stops first (the palette).</summary>
    public static event Action<string>? Uninstalling;

    /// <summary>What Uninstall removes, for the confirmation: the folders that exist and how many secrets.</summary>
    public static (List<string> Folders, int Secrets) UninstallPlan(InstalledExtension ext)
    {
        var folders = new[] { ext.Dir, SupportDirectory(ext.Name) }.Where(Directory.Exists).ToList();
        int secrets = AllDeclared(ext).Count(p => p.Type == "password" && SecretStore.Has(SecretName(ext, p.Name))) + (ExtensionOAuth.HasTokens(ext.Name) ? 1 : 0);
        return (folders, secrets);
    }

    /// <summary>Removes an extension for good: its folder (bundles, assets, preferences.json, storage.json, state.json),
    /// its support folder, its entry in extensions.lock.json, its password preferences and sign-in tokens in the DPAPI
    /// SecretStore, its switches and pins in settings.json, its menu-bar commands and its AppContainer profile. Nothing
    /// outside BetterPalette's own extensions\ and support\ folders is touched. Returns a problem, or null.</summary>
    public static string? Uninstall(string name)
    {
        // A plain folder name, directly under extensions\: never a path that could point elsewhere.
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return $"“{name}” isn't an extension name";
        var dir = Path.Combine(InstallDirectory, name);
        if (!Path.GetFullPath(dir).Equals(Path.Combine(Path.GetFullPath(InstallDirectory), name), StringComparison.OrdinalIgnoreCase)) return $"“{name}” isn't an extension name";
        var ext = installed.FirstOrDefault(e => e.Name == name) ?? (Directory.Exists(dir) ? Load(dir) : null);
        if (ext == null && !Directory.Exists(dir) && LockEntry(name) == null) return $"{name} isn't installed";
        Uninstalling?.Invoke(name);
        ExtensionMenuBar.DropExtension(name);
        var secrets = ext == null ? new List<string>() : AllDeclared(ext).Where(p => p.Type == "password").Select(p => SecretName(ext, p.Name)).ToList();
        string? problem = null;
        foreach (var folder in new[] { dir, SupportDirectory(name) })
        {
            // A command that was just stopped may hold its files for a moment.
            for (int attempt = 0; Directory.Exists(folder); attempt++)
            {
                try { Directory.Delete(folder, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= 4) { problem = $"Couldn't remove {folder}: {e.Message}"; break; }
                    Thread.Sleep(250);
                }
            }
        }
        if (problem != null) { Reload(); NotifyChanged(); return problem; }
        try
        {
            if (File.Exists(LockFile) && JsonNode.Parse(File.ReadAllText(LockFile)) is JsonObject lockJson && lockJson["extensions"] is JsonObject all && all.Remove(name))
            {
                var tmp = LockFile + ".tmp";
                File.WriteAllText(tmp, lockJson.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, LockFile, overwrite: true);
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { problem = $"Couldn't update {LockFile}: {e.Message}"; }
        foreach (var secret in secrets) SecretStore.Set(secret, null);
        ExtensionOAuth.RemoveAll(name);
        var prefix = $"ext:{name}/";
        var data = Settings.Data;
        if (data.DisabledCommands.Any(a => a.StartsWith(prefix, StringComparison.Ordinal)) || data.ExtensionPins.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var next = data.Clone();
            next.DisabledCommands.RemoveAll(a => a.StartsWith(prefix, StringComparison.Ordinal));
            foreach (var key in next.ExtensionPins.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList()) next.ExtensionPins.Remove(key);
            Settings.Update(next);
        }
        ExtensionSandbox.DeleteProfile(SandboxPolicy.ContainerFor(name));
        ExtensionHost.Log($"[{name}] uninstalled{(problem != null ? ": " + problem : "")}");
        Reload();
        NotifyChanged();
        return problem;
    }

    // ---- extensions.lock.json ---------------------------------------------------------------------------

    public static JsonObject? LockEntry(string name)
    {
        try { return (JsonNode.Parse(File.ReadAllText(LockFile)) as JsonObject)?["extensions"]?[name] as JsonObject; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The install-time capability scan (scripts/extension-scan.py keys): network, fs, homedir, child_process…</summary>
    public static HashSet<string> Capabilities(string name) =>
        (LockEntry(name)?["capabilities"] as JsonArray ?? new()).Select(c => c?.ToString() ?? "").Where(c => c.Length > 0).ToHashSet(StringComparer.Ordinal);

    // ---- state.json: small string values the palette keeps per extension ----------------------------------

    private static string StateFile(string name) => Path.Combine(DataDirectory(name), "state.json");

    public static Dictionary<string, string> State(string name)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StateFile(name))) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public static void SetState(string name, string key, string? value)
    {
        var state = State(name);
        if (value == null) state.Remove(key); else state[key] = value;
        try { File.WriteAllText(StateFile(name), JsonSerializer.Serialize(state)); } catch (IOException) { }
    }

    // ---- Preferences ------------------------------------------------------------------------------------

    public static string PreferencesFile(InstalledExtension ext) => Path.Combine(DataDirectory(ext.Name), "preferences.json");

    public static string SecretName(InstalledExtension ext, string preference) => $"ext:{ext.Name}:{preference}";

    /// <summary>The preferences a command can read: the extension's own, then the command's (manifest order).</summary>
    public static List<ExtPreference> DeclaredPreferences(InstalledExtension ext, ExtensionCommand? command)
    {
        var own = (ext.Manifest["preferences"] as JsonArray ?? new()).OfType<JsonObject>().Select(p => ExtPreference.From(p, null)).OfType<ExtPreference>();
        var cmd = (command?.Manifest["preferences"] as JsonArray ?? new()).OfType<JsonObject>().Select(p => ExtPreference.From(p, command!.Name)).OfType<ExtPreference>();
        return own.Concat(cmd).ToList();
    }

    /// <summary>preferences.json (no secrets) plus the password preferences from the SecretStore.</summary>
    public static Dictionary<string, JsonNode?> StoredPreferences(InstalledExtension ext)
    {
        var values = new Dictionary<string, JsonNode?>();
        try
        {
            if (JsonNode.Parse(File.ReadAllText(PreferencesFile(ext))) is JsonObject o)
            {
                foreach (var (k, v) in o) values[k] = v?.DeepClone();
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        foreach (var p in AllDeclared(ext).Where(p => p.Type == "password"))
        {
            if (SecretStore.Get(SecretName(ext, p.Name)) is { Length: > 0 } secret) values[p.Name] = secret;
        }
        return values;
    }

    private static IEnumerable<ExtPreference> AllDeclared(InstalledExtension ext) =>
        DeclaredPreferences(ext, null).Concat(ext.Commands.SelectMany(c => DeclaredPreferences(ext, c).Where(p => p.Command != null)));

    /// <summary>Merges `values` into preferences.json; password preferences go to the DPAPI SecretStore instead, and are
    /// never written to the file (a value already there from an older build is removed).</summary>
    public static bool SavePreferences(InstalledExtension ext, IReadOnlyDictionary<string, JsonNode?> values)
    {
        var passwords = AllDeclared(ext).Where(p => p.Type == "password").Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var file = new JsonObject();
        try
        {
            if (JsonNode.Parse(File.ReadAllText(PreferencesFile(ext))) is JsonObject o)
            {
                foreach (var (k, v) in o) file[k] = v?.DeepClone();
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        foreach (var (k, v) in values)
        {
            if (passwords.Contains(k))
            {
                SecretStore.Set(SecretName(ext, k), v?.ToString());
                file.Remove(k);
            }
            else
            {
                file[k] = v?.DeepClone();
            }
        }
        foreach (var k in passwords) file.Remove(k);
        try
        {
            var path = PreferencesFile(ext);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, file.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>getPreferenceValues(): manifest defaults (extension and command level), overridden by stored values,
    /// and the titles of required preferences that have none.</summary>
    public static (JsonObject Values, List<string> Missing) Preferences(InstalledExtension ext, ExtensionCommand command)
    {
        var values = new JsonObject();
        var declared = DeclaredPreferences(ext, command);
        foreach (var p in declared) if (p.InitialValue is { } v) values[p.Name] = v.DeepClone();
        foreach (var (k, v) in StoredPreferences(ext)) values[k] = v?.DeepClone();
        var missing = declared.Where(p => p.Required && !ExtPreference.HasValue(values[p.Name])).Select(p => p.Title).ToList();
        return (values, missing);
    }

    /// <summary>A command's manifest `arguments` (Raycast shows them as inputs next to the command's name).</summary>
    public static List<ExtPreference> DeclaredArguments(ExtensionCommand command) =>
        (command.Manifest["arguments"] as JsonArray ?? new()).OfType<JsonObject>().Select(a =>
        {
            var json = (JsonObject)a.DeepClone();
            json["title"] = (a["placeholder"] ?? a["name"])?.DeepClone();
            json.Remove("placeholder");
            if (json["type"]?.ToString() == "text") json["type"] = "textfield";
            return ExtPreference.From(json, command.Name);
        }).OfType<ExtPreference>().ToList();

    public static List<string> MissingArguments(ExtensionCommand command, JsonObject given) =>
        DeclaredArguments(command).Where(a => a.Required && !ExtPreference.HasValue(given[a.Name])).Select(a => a.Title).ToList();
}

/// <summary>One manifest preference (Raycast's `preferences` array, extension or command level).</summary>
internal sealed class ExtPreference
{
    public required string Name { get; init; }
    public required string Title { get; init; }
    public string Description { get; init; } = "";
    /// <summary>textfield | password | checkbox | dropdown | appPicker | file | directory</summary>
    public string Type { get; init; } = "textfield";
    public bool Required { get; init; }
    public JsonNode? DefaultValue { get; init; }
    public string? Placeholder { get; init; }
    public string? Label { get; init; }
    public IReadOnlyList<(string Title, string Value)> Options { get; init; } = Array.Empty<(string, string)>();
    /// <summary>null: shared by the whole extension.</summary>
    public string? Command { get; init; }

    public static ExtPreference? From(JsonObject json, string? command)
    {
        if (json["name"]?.ToString() is not { Length: > 0 } name) return null;
        var options = new List<(string, string)>();
        foreach (var d in (json["data"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            if (d["value"] is not JsonValue v) continue;
            var value = v.ToString();
            options.Add((d["title"]?.ToString() ?? value, value));
        }
        return new ExtPreference
        {
            Name = name,
            Title = json["title"]?.ToString() ?? json["label"]?.ToString() ?? name,
            Description = json["description"]?.ToString() ?? "",
            Type = json["type"]?.ToString() ?? "textfield",
            Required = json["required"] is JsonValue r && r.TryGetValue<bool>(out var b) && b,
            DefaultValue = (json["default"] ?? json["defaultValue"])?.DeepClone(),
            Placeholder = json["placeholder"]?.ToString(),
            Label = json["label"]?.ToString(),
            Options = options,
            Command = command,
        };
    }

    /// <summary>The value before the user sets one: the manifest default, false for checkboxes, the first option for
    /// dropdowns, "" for optional text (required text stays missing).</summary>
    public JsonNode? InitialValue => DefaultValue?.DeepClone() ?? Type switch
    {
        "checkbox" => JsonValue.Create(false),
        "dropdown" => Options.Count > 0 ? JsonValue.Create(Options[0].Value) : Required ? null : JsonValue.Create(""),
        _ => Required ? null : JsonValue.Create(""),
    };

    public static bool HasValue(JsonNode? v) => v switch
    {
        null => false,
        JsonArray a => a.Count > 0,
        JsonValue s when s.TryGetValue<string>(out var str) => str.Length > 0,
        _ => true,
    };
}
