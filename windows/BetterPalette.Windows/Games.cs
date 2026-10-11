// Game launcher (ROADMAP 6.29, Windows only): installed Steam and Epic Games Store games as root results, started
// through the store's own URL scheme (steam://rungameid/<id>, com.epicgames.launcher://apps/…?action=launch), so the
// launcher does the updates, cloud saves and overlays it would anyway.
//   Steam: the install folder from HKCU\Software\Valve\Steam (SteamPath), its steamapps\libraryfolders.vdf (the
//          current {"libraryfolders": {"0": {"path": …}}} shape and the old {"LibraryFolders": {"1": "D:\\…"}} one),
//          and each library's steamapps\appmanifest_<id>.acf (AppState: appid, name, StateFlags, installdir). Only
//          fully installed apps (StateFlags bit 4), without Steam's redistributables and runtimes.
//   Epic:  %ProgramData%\Epic\EpicGamesLauncher\Data\Manifests\*.item (JSON: DisplayName, AppName, CatalogNamespace,
//          CatalogItemId, InstallLocation), without add-ons (MainGameAppName ≠ AppName) and unfinished installs.
// Read off the UI thread the first time root search is typed into after the palette shows, and dropped when it hides
// (PaletteWindow.Games.cs): nothing is resident while hidden. Read-only: nothing is written to either launcher.

using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace BetterPalette;

internal sealed record Game(string Store, string Id, string Name, string InstallDir, string LaunchUrl)
{
    public const string Prefix = "game:";
    public string Action => $"{Prefix}{(Store == Games.Steam ? "steam" : "epic")}:{Id}";
}

internal static class Games
{
    public const string Steam = "Steam", Epic = "Epic Games";

    /// <summary>Both stores on this PC, Steam first, each sorted by name (any thread).</summary>
    public static List<Game> Scan() => ScanSteam(SteamRoot()).Concat(ScanEpic(EpicManifests)).ToList();

    // ---- Steam ----------------------------------------------------------------------------------------------------

    /// <summary>Steam's folder: the user's SteamPath, else the machine's InstallPath, else the default; null if none exists.</summary>
    public static string? SteamRoot()
    {
        string? Read(RegistryKey hive, string key, string value)
        {
            try { using var k = hive.OpenSubKey(key); return k?.GetValue(value) as string; }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
        }
        var candidates = new[]
        {
            Read(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            Read(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
        };
        return candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!.Replace('/', '\\')).FirstOrDefault(Directory.Exists);
    }

    /// <summary>Every library's installed games (the Steam folder is always a library).</summary>
    internal static List<Game> ScanSteam(string? root)
    {
        if (root == null) return new();
        var libraries = new List<string> { root };
        try
        {
            var file = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(file)) libraries.AddRange(LibraryFolders(Vdf.Parse(File.ReadAllText(file))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
        var games = new Dictionary<string, Game>();
        foreach (var library in libraries.Select(l => l.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(library, "steamapps");
            IEnumerable<string> manifests;
            try { manifests = Directory.Exists(apps) ? Directory.EnumerateFiles(apps, "appmanifest_*.acf").ToList() : Enumerable.Empty<string>(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var m in manifests)
            {
                try
                {
                    if (SteamGame(Vdf.Parse(File.ReadAllText(m)), apps) is { } game) games.TryAdd(game.Id, game);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }
            }
        }
        return games.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The library paths in libraryfolders.vdf, in either shape.</summary>
    internal static IEnumerable<string> LibraryFolders(Dictionary<string, object> vdf)
    {
        if (vdf.Values.OfType<Dictionary<string, object>>().FirstOrDefault() is not { } folders) yield break; // "libraryfolders" / "LibraryFolders"
        foreach (var (key, value) in folders)
        {
            if (!key.All(char.IsAsciiDigit)) continue; // TimeNextStatsReport, ContentStatsID
            var path = value switch { string s => s, Dictionary<string, object> d => d.GetValueOrDefault("path") as string, _ => null };
            if (!string.IsNullOrWhiteSpace(path)) yield return path.Replace('/', '\\'); // already unescaped ("C:\\Games" → C:\Games)
        }
    }

    /// <summary>Steam's own runtimes and redistributables, which are apps but not games.</summary>
    private static readonly string[] NotGames = { "Steamworks Common Redistributables", "Steam Linux Runtime", "Proton ", "SteamVR Performance Test", "Steam Controller Configs" };
    private static readonly HashSet<string> NotGameIds = new() { "228980", "1070560", "1391110", "1628350", "1493710" };

    internal static Game? SteamGame(Dictionary<string, object> acf, string steamapps)
    {
        if (acf.Values.OfType<Dictionary<string, object>>().FirstOrDefault() is not { } app) return null; // "AppState"
        var id = app.GetValueOrDefault("appid") as string ?? "";
        var name = (app.GetValueOrDefault("name") as string ?? "").Trim();
        if (!id.All(char.IsAsciiDigit) || id.Length == 0 || name.Length == 0 || NotGameIds.Contains(id) || NotGames.Any(n => name.StartsWith(n, StringComparison.OrdinalIgnoreCase))) return null;
        if (!int.TryParse(app.GetValueOrDefault("StateFlags") as string, out var flags) || (flags & 4) == 0) return null; // not fully installed
        var dir = app.GetValueOrDefault("installdir") as string ?? "";
        return new Game(Steam, id, name, dir.Length > 0 ? Path.Combine(steamapps, "common", dir) : "", "steam://rungameid/" + id);
    }

    // ---- Epic -----------------------------------------------------------------------------------------------------

    public static string EpicManifests => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");

    internal static List<Game> ScanEpic(string folder)
    {
        var games = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(folder)) return new();
            foreach (var file in Directory.EnumerateFiles(folder, "*.item"))
            {
                try
                {
                    if (EpicGame(File.ReadAllText(file)) is { } game) games.TryAdd(game.Id, game);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return games.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    internal static Game? EpicGame(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var o = doc.RootElement;
        if (o.ValueKind != JsonValueKind.Object) return null;
        string S(string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        bool B(string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        string app = S("AppName"), ns = S("CatalogNamespace"), item = S("CatalogItemId"), name = S("DisplayName");
        if (app.Length == 0 || ns.Length == 0 || item.Length == 0 || name.Length == 0 || B("bIsIncompleteInstall")) return null;
        if (S("MainGameAppName") is { Length: > 0 } main && !string.Equals(main, app, StringComparison.OrdinalIgnoreCase)) return null; // an add-on
        if (o.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array
            && cats.EnumerateArray().Select(c => c.GetString()).ToList() is var list && list.Contains("addons") && !list.Contains("games")) return null;
        var url = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(app)}?action=launch&silent=true";
        return new Game(Epic, app, name, S("InstallLocation"), url);
    }
}

/// <summary>Valve's KeyValues text format: "key" "value" pairs and "key" { … } blocks, // comments. Keys compare
/// case-insensitively (Steam writes both "LibraryFolders" and "libraryfolders"). Escapes: \\ \" \n \t.</summary>
internal static class Vdf
{
    public static Dictionary<string, object> Parse(string text)
    {
        int i = 0;
        var root = Block(text, ref i, top: true);
        return root;
    }

    private static Dictionary<string, object> Block(string s, ref int i, bool top)
    {
        var output = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var key = Token(s, ref i);
            if (key == null) { if (top) return output; throw new FormatException("an unclosed block"); }
            if (key == "}") { if (top) throw new FormatException("a stray }"); return output; }
            if (key == "{") throw new FormatException("a block without a key");
            var value = Token(s, ref i) ?? throw new FormatException("a key without a value");
            if (value == "}") throw new FormatException("a key without a value");
            output[key] = value == "{" ? Block(s, ref i, top: false) : value;
        }
    }

    /// <summary>The next quoted string, bare word, "{" or "}"; null at the end.</summary>
    private static string? Token(string s, ref int i)
    {
        while (i < s.Length)
        {
            if (char.IsWhiteSpace(s[i])) { i++; continue; }
            if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            break;
        }
        if (i >= s.Length) return null;
        if (s[i] is '{' or '}') return s[i++].ToString();
        var sb = new StringBuilder();
        if (s[i] == '"')
        {
            i++;
            while (i < s.Length && s[i] != '"')
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    i++;
                    sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', _ => s[i] });
                }
                else sb.Append(s[i]);
                i++;
            }
            if (i >= s.Length) throw new FormatException("an unclosed string");
            i++;
            return sb.ToString();
        }
        while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '"')) sb.Append(s[i++]);
        return sb.ToString();
    }
}
