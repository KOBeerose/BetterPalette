// User settings: %APPDATA%\BetterPalette\settings.json, the same keys as macos/Sources/Settings.swift
// where they mean something on Windows. Missing keys keep their defaults, unknown keys are kept
// (so one file can carry Mac-only keys without losing them).
//
// One file can serve both OSes (SCOPE: one config, the same shortcuts), so Windows never writes a key
// in a shape the Mac can't decode (the Mac resets an undecodable file to defaults):
//   - hotkeys are {keyCode, modifiers} on the Mac and "Ctrl+Space" strings here, so Windows keeps its own
//     under windowsHotkey / windowsClipboardHotkey and leaves the Mac's hotkey / clipboardHotkey alone;
//   - every Windows-only key starts with "windows";
//   - quicklink ids are upper-case UUIDs, as Swift writes them, so aliases and favourites match across OSes;
//   - app lists (clipboardIgnoredApps) may hold Mac bundle ids: they're ignored here, and the built-in
//     password managers always apply.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed partial class Quicklink // the icon, Arguments() and Clone(): Settings.Extras.cs
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The root-search action, "quicklink:" + the upper-case UUID, as on the Mac.</summary>
    [JsonIgnore] public string Action => "quicklink:" + Id.ToString().ToUpperInvariant();
    public string Name { get; set; } = "";
    /// <summary>A web URL, an app deep link (notion://…, slack://…, ms-settings:…) or a file or folder path
    /// (C:\Projects, ~\Documents, %USERPROFILE%\Downloads, file:///…). "{argument}" is replaced by the typed text;
    /// any other placeholder works too ({date format=…}, {clipboard}, {selection}…, see Placeholders.cs), and
    /// values are percent-encoded in links unless `| raw`.</summary>
    public string Url { get; set; } = "";
    public string Keyword { get; set; } = "";
    /// <summary>The program to open it with (an .exe path); null = the default app. Same key as the Mac's.</summary>
    public string? OpenWith { get; set; }
    /// <summary>Searchable as "#tag" (and the bare word) in root search, as on the Mac.</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>The tags as "work, docs", for the settings grid.</summary>
    [JsonIgnore]
    public string TagsText
    {
        get => string.Join(", ", Tags);
        set => Tags = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.TrimStart('#').ToLowerInvariant()).Where(t => t.Length > 0).Distinct().ToList();
    }

    [JsonIgnore] public bool TakesArgument => Url.Contains("{argument", StringComparison.Ordinal);

    /// <summary>A path rather than a URL: a drive letter, a UNC share, ~, an %ENV% variable or file://.</summary>
    [JsonIgnore]
    public bool IsFile
    {
        get
        {
            var u = Url.Trim();
            return u.StartsWith('~') || u.StartsWith('%') || u.StartsWith(@"\\", StringComparison.Ordinal)
                || u.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                || (u.Length >= 3 && char.IsAsciiLetter(u[0]) && u[1] == ':' && (u[2] == '\\' || u[2] == '/'));
        }
    }

    /// <summary>What to open, with the argument and placeholders filled in (percent-encoded for links, as typed for
    /// paths), as the Mac's target(argument:context:). The default context reads nothing (icons, Copy Link); Open passes the live one.</summary>
    internal string Target(string argument = "", Placeholders.Context? context = null)
    {
        var ctx = (context ?? new Placeholders.Context()) with { FallbackArgument = argument };
        var u = Url.Trim();
        if (IsFile)
        {
            if (u.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(u, UriKind.Absolute, out var file)) u = file.LocalPath;
            if (u.StartsWith('~')) u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + u[1..];
            return Placeholders.Expand(Environment.ExpandEnvironmentVariables(u), ctx).Text;
        }
        return Placeholders.Expand(u, ctx with { Encode = Placeholders.UrlQueryEncode }).Text;
    }

    [JsonIgnore] public bool UsesSelection => Placeholders.Uses("selection", Url);

    /// <summary>Where it points, for the row subtitle: the folder (with ~), the site's host, or the scheme.</summary>
    [JsonIgnore]
    public string Place
    {
        get
        {
            if (IsFile)
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var t = Target();
                return home.Length > 0 && t.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + t[home.Length..] : t;
            }
            if (Uri.TryCreate(Target("x"), UriKind.Absolute, out var uri) && uri.Host.Length > 0) return uri.Host;
            var colon = Url.IndexOf(':');
            return colon > 0 ? Url[..colon] : Url;
        }
    }

    /// <summary>Opens it (with OpenWith when that program exists). The user wrote this link, so any
    /// scheme or path is allowed here, unlike bang URLs (http and https only). `selection`: read by the caller when
    /// the link uses {selection} (UsesSelection), since that needs the app the palette was opened over.</summary>
    public void Open(string argument = "", string selection = "", IReadOnlyDictionary<string, string>? values = null)
    {
        var target = Target(argument, SnippetContext.Live(selection, values)); // `values`: asked {argument}s, by key
        if (target.Length == 0) return;
        System.Diagnostics.ProcessStartInfo start;
        if (!string.IsNullOrWhiteSpace(OpenWith) && File.Exists(OpenWith))
        {
            start = new System.Diagnostics.ProcessStartInfo(OpenWith) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(OpenWith) ?? "" };
            start.ArgumentList.Add(target); // quoted for us
        }
        else
        {
            start = new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true };
        }
        if (ExistingTab.Applies(this, target, Settings.Data) && System.Windows.Application.Current?.Dispatcher is { } ui)
        {
            // A browser window already showing it comes forward instead (ExistingTab.cs); else it opens, a moment later.
            ExistingTab.FocusOrOpen(target, OpenWith, ui, () =>
            {
                try { System.Diagnostics.Process.Start(start)?.Dispose(); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Hud.Show($"Couldn't open {Name}: {e.Message}"); }
            });
            return;
        }
        System.Diagnostics.Process.Start(start)?.Dispose();
    }
}

/// <summary>A custom window layout: fractions (0…1) of the monitor's work area, y from the top. The Mac's
/// WindowLayout, same keys; every key is always written, because Swift's decoder requires them all.</summary>
public sealed class WindowLayout
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 0.5;
    public double Height { get; set; } = 1;

    /// <summary>The root-search action, "window:custom:" + the upper-case UUID, as on the Mac.</summary>
    [JsonIgnore] public string Action => "window:custom:" + Id.ToString().ToUpperInvariant();
}

public sealed partial class SettingsData
{
    /// <summary>"Ctrl+Space" style; see Native/Hotkey.Parse. Not the Mac's "hotkey" key (a Carbon key code there).</summary>
    [JsonPropertyName("windowsHotkey")] public string Hotkey { get; set; } = "Ctrl+Space";
    [JsonPropertyName("windowsClipboardHotkey")] public string? ClipboardHotkey { get; set; } = "Ctrl+Alt+V";
    /// <summary>The tray icon: the Mac's menu-bar icon, same key.</summary>
    [JsonPropertyName("showMenuBarIcon")] public bool ShowTrayIcon { get; set; } = true;
    public string DefaultCurrency { get; set; } = "CAD";
    /// <summary>duckduckgo | google | rebang</summary>
    public string SearchEngine { get; set; } = "duckduckgo";
    public bool Bangs { get; set; } = true;
    public bool SystemSettings { get; set; } = true;
    public bool SystemCommands { get; set; } = true;
    public bool ClipboardHistory { get; set; } = true;
    /// <summary>Close the palette when you click outside it (Spotlight/Raycast). Off: it stays until Esc.</summary>
    public bool HideOnBlur { get; set; } = true;
    /// <summary>Palette size: 1.0 Compact (Raycast's metrics), 1.15 Comfortable, 1.3 Large.</summary>
    public double PaletteScale { get; set; } = 1.15;
    /// <summary>Reopening shows what you last typed (selected, so typing replaces it); reset after this many seconds (0 = never).</summary>
    public bool KeepQuery { get; set; } = true;
    public double KeepQueryFor { get; set; }
    /// <summary>Esc closes the palette at once (keeping what you typed) instead of clearing it first.</summary>
    public bool EscapeCloses { get; set; }
    /// <summary>Mica/acrylic behind the palette on Windows 11 22H2+ (off: solid dark).</summary>
    [JsonPropertyName("windowsTranslucency")] public bool Translucency { get; set; } = true;
    /// <summary>Windows only: draw with the GPU. Off by default: software rendering keeps up with the palette and
    /// saves the driver's ~40 MB while hidden (App.OnStartup). Read at launch.</summary>
    [JsonPropertyName("windowsGpuRendering")] public bool GpuRendering { get; set; }
    /// <summary>action → "Ctrl+Alt+N": a global hotkey per command (Settings → Keywords & Aliases). The Mac's
    /// commandHotkeys holds Carbon key codes, so Windows keeps its own.</summary>
    [JsonPropertyName("windowsCommandHotkeys")] public Dictionary<string, string> CommandHotkeys { get; set; } = new();
    /// <summary>Apps left out of search (their action: a .lnk path, an exe or shell:AppsFolder\AUMID). Same key as the Mac's.</summary>
    public List<string> HiddenApps { get; set; } = new();
    /// <summary>Open on the monitor of the window in front instead of the one under the mouse. Same key as the Mac's.</summary>
    public bool ShowOnActiveScreen { get; set; }
    /// <summary>The date and time on the empty search. Same key as the Mac's.</summary>
    public bool ShowClock { get; set; } = true;
    /// <summary>Process names (no .exe) in front of which hotkeys and double-tap step aside, on top of Inhibit.BuiltIn
    /// (remote desktops, VMs). Same key as the Mac's, whose bundle ids are ignored here.</summary>
    public List<string> InhibitApps { get; set; } = new();
    /// <summary>action → alias: typing the alias ranks that command first.</summary>
    public Dictionary<string, string> Aliases { get; set; } = new();
    public int ClipboardRetentionDays { get; set; } = 30;
    /// <summary>Process names (without .exe) whose copies are never recorded, on top of BuiltInIgnoredApps.
    /// Entries with a dot (Mac bundle ids such as com.bitwarden.desktop) don't apply here.</summary>
    public List<string> ClipboardIgnoredApps { get; set; } = new();

    /// <summary>Password managers and the Windows credential prompt: never recorded, whatever the file says
    /// (a settings.json from the Mac carries bundle ids instead).</summary>
    public static readonly string[] BuiltInIgnoredApps = { "1Password", "KeePass", "KeePassXC", "Bitwarden", "Dashlane", "LastPass", "Enpass", "CredentialUIBroker", "Keeper", "RoboForm", "NordPass", "ProtonPass" };

    /// <summary>Whether copies from this process (name without .exe) are never recorded.</summary>
    public bool IgnoresClipboardFrom(string process) =>
        BuiltInIgnoredApps.Concat(ClipboardIgnoredApps.Where(a => !a.Contains('.') || a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            .Any(a => string.Equals(a.Replace(".exe", "", StringComparison.OrdinalIgnoreCase), process, StringComparison.OrdinalIgnoreCase));
    public List<Quicklink> Quicklinks { get; set; } = new()
    {
        new Quicklink { Name = "Search DuckDuckGo", Url = "https://duckduckgo.com/?q={argument}", Keyword = "ddg" },
        new Quicklink { Name = "Search Google", Url = "https://google.com/search?q={argument}", Keyword = "google" },
    };
    /// <summary>Typing one of these and a space (or Tab) jumps into that mode: "cb cats" searches the clipboard.</summary>
    public Dictionary<string, List<string>> Keywords { get; set; } = DefaultKeywords();
    /// <summary>Where the user dragged the palette: its top-centre as fractions of the monitor's work area.</summary>
    public List<double>? PalettePosition { get; set; }
    /// <summary>A search pinned to a result: typing exactly this (trimmed, lowercased) puts that action first.</summary>
    public Dictionary<string, string> QueryPins { get; set; } = new();
    /// <summary>Pinned to the empty search, in order (Ctrl+Shift+F on a result). Same shape as the Mac's RecentItem.</summary>
    public List<RecentItem> Favorites { get; set; } = new();
    /// <summary>Double-tap this modifier to open the palette: "" (off), "control", "option" (Alt here) or "shift".
    /// The Mac's "command" has no Windows equivalent and is treated as off.</summary>
    public string DoubleTap { get; set; } = "";
    /// <summary>Windows only: hold these and turn the mouse wheel to zoom the whole screen around the pointer
    /// (Native/ScreenZoom.cs): "" (off), "alt", "ctrl+alt" or "win". A low-level mouse hook while it's set.</summary>
    [JsonPropertyName("windowsScreenZoom")] public string ScreenZoom { get => screenZoom; set => screenZoom = value ?? ""; }
    private string screenZoom = "";
    /// <summary>Auto Quit: app → minutes of not being in front. The Mac keys this by bundle id; Windows uses the
    /// exe's full path (C:\…\app.exe, compared case-insensitively). Bundle-id keys from a Mac file are ignored.</summary>
    public Dictionary<string, double> AutoQuit { get; set; } = new();
    /// <summary>"none" | "ollama" | "openai" | "anthropic" ("apple" is Mac-only and counts as off). The API key is
    /// in secrets.dat (DPAPI), never here.</summary>
    [JsonIgnore] public string AiProvider { get; set; } = "none"; // written as aiProvider / windowsAiProvider (AI.Cli.cs)
    [JsonPropertyName("aiBaseURL")] public string AiBaseUrl { get; set; } = "";
    public string AiModel { get; set; } = "";
    /// <summary>Window commands (Left Half, Maximize, Next Display…) in root search. Off by default, as on the Mac.</summary>
    public bool WindowCommands { get; set; }
    /// <summary>Between tiled windows and around the work area's edge: DIPs here, points on the Mac (the same at 100%).</summary>
    public double WindowGap { get; set; }
    public List<WindowLayout> CustomLayouts { get; set; } = new();
    /// <summary>Process names (without .exe) that Quit All Applications and Quit All Except Frontmost leave running.
    /// The Mac keeps bundle ids here; entries with a dot don't apply on Windows.</summary>
    public List<string> QuitExcludedApps { get; set; } = new();

    /// <summary>Whether Quit All leaves this process (name without .exe) running.</summary>
    public bool KeepsRunningOnQuitAll(string process) =>
        QuitExcludedApps.Where(a => !a.Contains('.') || a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Any(a => string.Equals(a.Replace(".exe", "", StringComparison.OrdinalIgnoreCase), process, StringComparison.OrdinalIgnoreCase));
    /// <summary>Snippet keywords expand as you type in any app (a low-level keyboard hook while on). Off by default, as on the Mac.</summary>
    public bool SnippetExpansion { get; set; }
    /// <summary>When and where keywords expand: the Mac's {mode, withinWords, disabledApps, delay}.</summary>
    public SnippetOptions SnippetOptions { get => snippetOptions; set => snippetOptions = value ?? new(); }
    private SnippetOptions snippetOptions = new();
    /// <summary>The welcome tour has been seen (Onboarding.cs). Same key as the Mac's.</summary>
    public bool OnboardingDone { get; set; }
    /// <summary>Folder with Raycast-format script commands; empty = %APPDATA%\BetterPalette\scripts. Same key as the Mac's
    /// (a Mac path such as ~/Scripts is read as %USERPROFILE%\Scripts).</summary>
    public string ScriptsDirectory { get; set; } = "";
    /// <summary>Hosts whose favicons are never fetched (Favicons.cs): "acme" any host with that label, "corp.com" it and its
    /// subdomains, "!acme.example.com" an exception. Same key and default as the Mac's.</summary>
    public List<string> PrivateDomains { get => privateDomains; set => privateDomains = value ?? new(); }
    private List<string> privateDomains = new() { "acme", "!acme.example.com" };
    /// <summary>CPU and memory pills on app rows, sampled only while the palette is open. The Mac's key and default.</summary>
    public bool AppStats { get; set; } = true;
    /// <summary>Menu items pinned per app: app → menu paths ("File › Export › PDF…"). The Mac's key; Windows keys apps
    /// by process name ("notepad"), the Mac by bundle id (with dots), so both live side by side in one file.</summary>
    public Dictionary<string, List<string>> MenuPins { get; set; } = new();
    /// <summary>Named display presets: name → display (the monitor's device path) → mode. Windows only: the Mac's
    /// displayPresets keys CoreGraphics display UUIDs to mode ids, which mean nothing here (kept in Extra).</summary>
    [JsonPropertyName("windowsDisplayPresets")] public Dictionary<string, Dictionary<string, DisplayModeSpec>> DisplayPresets { get; set; } = new();
    /// <summary>Raycast extension commands switched off in Settings → Raycast Extensions ("ext:name/cmd"). Same key as the Mac's.</summary>
    public List<string> DisabledCommands { get; set; } = new();
    /// <summary>Items pinned to the top of an extension command's list ("ext:name/cmd" → item ids). Same key as the Mac's.</summary>
    public Dictionary<string, List<string>> ExtensionPins { get; set; } = new();
    /// <summary>Run each extension's Node in an AppContainer (Extensions/ExtensionSandbox.cs). Same key as the Mac's.</summary>
    public bool SandboxExtensions { get; set; } = true;

    /// <summary>Keys this build doesn't know (Mac-only settings), written back unchanged.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public static Dictionary<string, List<string>> DefaultKeywords() => new()
    {
        ["clipboard"] = new() { "cb", "clip" },
        ["emoji"] = new() { "e", "emoji" },
        ["ai"] = new() { "ai", "ask" },
        ["files"] = new() { "f", "find" },
        ["logos"] = new() { "logo", "brand", "icons" },
        ["windows"] = new() { "win" },
        ["running"] = new() { "ra", "running", "quit" },
        ["snippets"] = new() { "sn", "snip" },
        ["menu"] = new() { "m", "menu" },
        ["run"] = new() { "run" },
        ["stocks"] = new() { "stock", "stocks" }, // "stock nvidia" (PaletteWindow.Stocks.cs)
    };

    public SettingsData Clone() => JsonSerializer.Deserialize<SettingsData>(JsonSerializer.Serialize(this, Settings.Json), Settings.Json)!;

    public string SearchUrl(string query)
    {
        var q = Uri.EscapeDataString(query);
        return SearchEngine switch
        {
            "google" => $"https://www.google.com/search?q={q}",
            "rebang" => $"https://bang.kobeerose.workers.dev/?q={q}",
            _ => $"https://duckduckgo.com/?q={q}",
        };
    }

    public string SearchEngineLabel => SearchEngine switch
    {
        "google" => "Google",
        "rebang" => "ReBang",
        _ => "DuckDuckGo",
    };
}

public static class Settings
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // "Ctrl+Space", not "Ctrl\u002BSpace"
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Headless runs (--selftest) and BP_HOME get their own folders, never the user's data.</summary>
    public static bool IsTestRun { get; set; }

    private static string Base(Environment.SpecialFolder folder)
    {
        var home = Environment.GetEnvironmentVariable("BP_HOME");
        if (!string.IsNullOrEmpty(home)) return home;
        // One folder per test run, so runs side by side (worktrees, test.ps1 while the app is open) never share data.
        if (IsTestRun) return Path.Combine(Path.GetTempPath(), $"BetterPalette-test-{Environment.ProcessId}");
        return Path.Combine(Environment.GetFolderPath(folder), "BetterPalette");
    }

    /// <summary>%APPDATA%\BetterPalette: settings.json (roams, gets backed up).</summary>
    public static string Directory => Base(Environment.SpecialFolder.ApplicationData);

    /// <summary>%LOCALAPPDATA%\BetterPalette: clipboard, frecency, recents, currency cache (this machine only).</summary>
    public static string LocalDirectory => Base(Environment.SpecialFolder.LocalApplicationData);

    private static string File => Path.Combine(Directory, "settings.json");

    public static SettingsData Data { get; private set; } = new();

    public static event Action<SettingsData, SettingsData>? Changed;

    public static void Load()
    {
        // A headless test run (no BP_HOME) starts from an empty folder of its own, and clears what earlier runs left.
        if (IsTestRun && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BP_HOME")))
        {
            foreach (var stale in System.IO.Directory.EnumerateDirectories(Path.GetTempPath(), "BetterPalette-test-*"))
            {
                if (stale == Directory || System.IO.Directory.GetLastWriteTimeUtc(stale) > DateTime.UtcNow.AddHours(-1)) continue;
                try { System.IO.Directory.Delete(stale, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            if (System.IO.Directory.Exists(Directory))
            {
                try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        System.IO.Directory.CreateDirectory(Directory);
        System.IO.Directory.CreateDirectory(LocalDirectory);
        try
        {
            var text = System.IO.File.ReadAllText(File);
            var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                ?? throw new JsonException("settings.json is not an object");
            Migrate(node);
            var data = node.Deserialize<SettingsData>(Json) ?? new SettingsData();
            // Keyword lists merge with the defaults, so new modes get their keywords.
            var merged = SettingsData.DefaultKeywords();
            foreach (var (mode, words) in data.Keywords) merged[mode] = words;
            data.Keywords = merged;
            Data = ManagedOverlay.Current.Begin(data); // a managed policy (Managed.cs) laid over the user's values
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            if (System.IO.File.Exists(File))
            {
                // Keep a broken file for the user instead of overwriting their edits.
                try { System.IO.File.Copy(File, File + ".broken", overwrite: true); } catch (IOException) { }
            }
            Data = ManagedOverlay.Current.Begin(new SettingsData());
            Save();
        }
    }

    /// <summary>Older Windows files and Mac files, brought to the shared shape before decoding.</summary>
    internal static void Migrate(JsonObject o)
    {
        // Windows builds before 2026-10-03 wrote "Ctrl+Space" strings into the Mac's keys.
        void Move(string from, string to)
        {
            if (o[from] is JsonValue v && v.TryGetValue<string>(out _))
            {
                if (!o.ContainsKey(to)) o[to] = v.DeepClone();
                o.Remove(from);
            }
        }
        Move("hotkey", "windowsHotkey");
        Move("clipboardHotkey", "windowsClipboardHotkey");
        SharedKeys.Adopt(o); // the Mac's rootFileSearch, emojiPins… read from windows* keys when missing (Settings.Phase5.cs)
        foreach (var (from, to) in new[] { ("showTrayIcon", "showMenuBarIcon"), ("translucency", "windowsTranslucency") })
        {
            if (o[from] is { } value) { if (!o.ContainsKey(to)) o[to] = value.DeepClone(); o.Remove(from); }
        }
        // Actions written by older Windows builds: lower-case quicklink ids, and sys:signout (the Mac's sys:logout).
        static string Fix(string action) =>
            action == "sys:signout" ? "sys:logout"
            : action.StartsWith("quicklink:", StringComparison.Ordinal) ? "quicklink:" + action[10..].ToUpperInvariant()
            : action;
        if (o["aliases"] is JsonObject aliases)
        {
            foreach (var key in aliases.Select(p => p.Key).ToList())
            {
                var fixedKey = Fix(key);
                if (fixedKey == key) continue;
                var value = aliases[key]?.DeepClone();
                aliases.Remove(key);
                aliases[fixedKey] = value;
            }
        }
        if (o["queryPins"] is JsonObject pins)
        {
            foreach (var key in pins.Select(p => p.Key).ToList())
            {
                if (pins[key] is JsonValue v && v.TryGetValue<string>(out var a) && Fix(a) != a) pins[key] = Fix(a);
            }
        }
        if (o["favorites"] is JsonArray favorites)
        {
            foreach (var f in favorites.OfType<JsonObject>())
            {
                if (f["action"] is JsonValue v && v.TryGetValue<string>(out var a) && Fix(a) != a) f["action"] = Fix(a);
            }
        }
    }

    public static void Update(SettingsData next)
    {
        var old = Data;
        Data = ManagedOverlay.Current.Enforce(next); // a locked value set from anywhere snaps back to the policy
        Save();
        Changed?.Invoke(old, next);
    }

    public static void Save()
    {
        var tmp = File + ".tmp";
        // The user's own values for the fields a policy overrides: removing the policy brings them back.
        System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(ManagedOverlay.Current.ForFile(Data), Json));
        System.IO.File.Move(tmp, File, overwrite: true);
    }

    /// <summary>A test run's folder goes with it (App.OnExit).</summary>
    public static void RemoveTestFolder()
    {
        if (!IsTestRun || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BP_HOME"))) return;
        try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>For the selftest: the settings as JSON.</summary>
    public static JsonNode? Snapshot() => JsonSerializer.SerializeToNode(Data, Json);
}

/// <summary>UUIDs as Swift's JSONEncoder writes them: upper case.</summary>
public sealed class UpperGuidConverter : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Guid.TryParse(reader.GetString(), out var g) ? g : Guid.NewGuid();

    public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString().ToUpperInvariant());
}
