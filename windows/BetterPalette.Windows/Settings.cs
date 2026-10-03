// User settings: %APPDATA%\BetterPalette\settings.json, the same keys as macos/Sources/Settings.swift
// where they mean something on Windows. Missing keys keep their defaults, unknown keys are kept
// (so one file can carry Mac-only keys without losing them).

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed class Quicklink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>A web URL, an app deep link (notion://…, slack://…, ms-settings:…) or a file or folder path
    /// (C:\Projects, ~\Documents, %USERPROFILE%\Downloads, file:///…). "{argument}" is replaced by the typed text.</summary>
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

    [JsonIgnore] public bool TakesArgument => Url.Contains("{argument}", StringComparison.Ordinal);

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

    /// <summary>What to open, with the argument filled in (percent-encoded for links, as typed for paths).</summary>
    public string Target(string argument = "")
    {
        var u = Url.Trim();
        if (IsFile)
        {
            if (u.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(u, UriKind.Absolute, out var file)) u = file.LocalPath;
            if (u.StartsWith('~')) u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + u[1..];
            return Environment.ExpandEnvironmentVariables(u).Replace("{argument}", argument, StringComparison.Ordinal);
        }
        return u.Replace("{argument}", Uri.EscapeDataString(argument), StringComparison.Ordinal);
    }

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
            if (Uri.TryCreate(Url.Replace("{argument}", "x", StringComparison.Ordinal), UriKind.Absolute, out var uri) && uri.Host.Length > 0) return uri.Host;
            var colon = Url.IndexOf(':');
            return colon > 0 ? Url[..colon] : Url;
        }
    }

    /// <summary>Opens it (with OpenWith when that program exists). The user wrote this link, so any
    /// scheme or path is allowed here, unlike bang URLs (http and https only).</summary>
    public void Open(string argument = "")
    {
        var target = Target(argument);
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
        System.Diagnostics.Process.Start(start)?.Dispose();
    }
}

public sealed class SettingsData
{
    /// <summary>"Ctrl+Space" style; see Native/Hotkey.Parse.</summary>
    public string Hotkey { get; set; } = "Ctrl+Space";
    public string? ClipboardHotkey { get; set; } = "Ctrl+Alt+V";
    public bool ShowTrayIcon { get; set; } = true;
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
    public bool Translucency { get; set; } = true;
    /// <summary>Windows only: draw with the GPU. Off by default: software rendering keeps up with the palette and
    /// saves the driver's ~40 MB while hidden (App.OnStartup). Read at launch.</summary>
    public bool GpuRendering { get; set; }
    /// <summary>action → alias: typing the alias ranks that command first.</summary>
    public Dictionary<string, string> Aliases { get; set; } = new();
    public int ClipboardRetentionDays { get; set; } = 30;
    /// <summary>Process names (without .exe) whose copies are never recorded.</summary>
    public List<string> ClipboardIgnoredApps { get; set; } = new() { "1Password", "KeePass", "KeePassXC", "Bitwarden", "Dashlane", "LastPass", "Enpass", "CredentialUIBroker" };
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
    /// <summary>Auto Quit: app → minutes of not being in front. The Mac keys this by bundle id; Windows uses the
    /// exe's full path (C:\…\app.exe, compared case-insensitively). Bundle-id keys from a Mac file are ignored.</summary>
    public Dictionary<string, double> AutoQuit { get; set; } = new();
    /// <summary>"none" | "ollama" | "openai" | "anthropic" ("apple" is Mac-only and counts as off). The API key is
    /// in secrets.dat (DPAPI), never here.</summary>
    public string AiProvider { get; set; } = "none";
    [JsonPropertyName("aiBaseURL")] public string AiBaseUrl { get; set; } = "";
    public string AiModel { get; set; } = "";

    /// <summary>Keys this build doesn't know (Mac-only settings), written back unchanged.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public static Dictionary<string, List<string>> DefaultKeywords() => new()
    {
        ["clipboard"] = new() { "cb", "clip" },
        ["emoji"] = new() { "e", "emoji" },
        ["ai"] = new() { "ai", "ask" },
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
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Headless runs (--selftest) and BP_HOME get their own folders, never the user's data.</summary>
    public static bool IsTestRun { get; set; }

    private static string Base(Environment.SpecialFolder folder)
    {
        var home = Environment.GetEnvironmentVariable("BP_HOME");
        if (!string.IsNullOrEmpty(home)) return home;
        if (IsTestRun) return Path.Combine(Path.GetTempPath(), "BetterPalette-test");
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
        // A headless test run (no BP_HOME) starts from an empty folder every time, so runs never see each other's data.
        if (IsTestRun && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BP_HOME")) && System.IO.Directory.Exists(Directory))
        {
            try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        System.IO.Directory.CreateDirectory(Directory);
        System.IO.Directory.CreateDirectory(LocalDirectory);
        try
        {
            var text = System.IO.File.ReadAllText(File);
            var data = JsonSerializer.Deserialize<SettingsData>(text, Json) ?? new SettingsData();
            // Keyword lists merge with the defaults, so new modes get their keywords.
            var merged = SettingsData.DefaultKeywords();
            foreach (var (mode, words) in data.Keywords) merged[mode] = words;
            data.Keywords = merged;
            Data = data;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            if (System.IO.File.Exists(File))
            {
                // Keep a broken file for the user instead of overwriting their edits.
                try { System.IO.File.Copy(File, File + ".broken", overwrite: true); } catch (IOException) { }
            }
            Data = new SettingsData();
            Save();
        }
    }

    public static void Update(SettingsData next)
    {
        var old = Data;
        Data = next;
        Save();
        Changed?.Invoke(old, next);
    }

    public static void Save()
    {
        var tmp = File + ".tmp";
        System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Json));
        System.IO.File.Move(tmp, File, overwrite: true);
    }

    /// <summary>For the selftest: the settings as JSON.</summary>
    public static JsonNode? Snapshot() => JsonSerializer.SerializeToNode(Data, Json);
}
