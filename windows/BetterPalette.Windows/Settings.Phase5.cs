// Settings for the ROADMAP Phase 5 items that landed on Windows first (5.5 files in root search, 5.17 fallback
// commands, 5.19 emoji extras, 5.24 screenshots). The Mac ported them on 2026-10-07 under unprefixed keys in the same
// shapes, and since 2026-10-11 Windows reads and writes those too: a file with only the old windows* keys is read
// through them (Settings.AdoptSharedKeys), and the old keys stay in the file untouched (Extra), so an older Windows
// build still finds its own. 5.22's "disable a command" reuses the Mac's disabledCommands (Settings.cs).

using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed partial class SettingsData
{
    // ---- 5.5 Files ----------------------------------------------------------------------------------

    /// <summary>File results under "Files" in root search (Windows Search, debounced, off the UI thread).</summary>
    [JsonPropertyName("rootFileSearch")] public bool RootFileSearch { get; set; } = true;
    /// <summary>"Recent Files" on the empty search, from the shell's Recent folder.</summary>
    [JsonPropertyName("recentFiles")] public bool RecentFiles { get; set; } = true;
    /// <summary>Folders file search looks in (root search and Search Files), "~" allowed (a Mac path such as ~/Docs
    /// works here too; /Volumes/… doesn't and is skipped). Empty: the home folder.</summary>
    [JsonPropertyName("fileSearchScopes")] public List<string> FileSearchScopes { get => fileSearchScopes; set => fileSearchScopes = value ?? new(); }
    private List<string> fileSearchScopes = new();
    /// <summary>Hidden files, dot folders and AppData in file search and path browsing.</summary>
    [JsonPropertyName("fileSearchHidden")] public bool FileSearchHidden { get; set; }

    /// <summary>The folders to search, expanded (~, %VARS%), existing ones only; the home folder when none is set.</summary>
    internal List<string> FileScopes()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = FileSearchScopes
            .Select(f => Environment.ExpandEnvironmentVariables(f.Trim()))
            .Select(f => f.StartsWith('~') ? home + f[1..] : f)
            .Select(f => f.Replace('/', '\\'))
            .Where(f => Path.IsPathFullyQualified(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return list.Count > 0 ? list : new() { home };
    }

    // ---- 5.17 Fallback commands ---------------------------------------------------------------------

    /// <summary>The rows under "Use “q” with…", in order: "files", "ai", "web", "quicklink:UUID". Null: the default
    /// (files, ai, web), left out of the file as Swift leaves out a nil optional.</summary>
    [JsonPropertyName("fallbackCommands"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? FallbackCommands { get; set; }

    public static readonly string[] DefaultFallbacks = { "files", "ai", "web" };

    internal IReadOnlyList<string> Fallbacks() => FallbackCommands ?? (IReadOnlyList<string>)DefaultFallbacks;

    // ---- 5.19 Emoji ---------------------------------------------------------------------------------

    /// <summary>The default skin tone: "" (none), "light", "medium-light", "medium", "medium-dark" or "dark".</summary>
    [JsonPropertyName("emojiSkinTone")] public string EmojiSkinTone { get; set; } = "";
    /// <summary>A tone for one emoji (the emoji without a tone → a tone name, or "none").</summary>
    [JsonPropertyName("emojiSkinTones")] public Dictionary<string, string> EmojiSkinTones { get => emojiSkinTones; set => emojiSkinTones = value ?? new(); }
    private Dictionary<string, string> emojiSkinTones = new();
    /// <summary>Emoji pinned to the top of the grid, in order.</summary>
    [JsonPropertyName("emojiPins")] public List<string> EmojiPins { get => emojiPins; set => emojiPins = value ?? new(); }
    private List<string> emojiPins = new();
    /// <summary>Your own search words for an emoji ("🚀" → "ship launch deploy").</summary>
    [JsonPropertyName("emojiKeywords")] public Dictionary<string, string> EmojiKeywords { get => emojiKeywords; set => emojiKeywords = value ?? new(); }
    private Dictionary<string, string> emojiKeywords = new();

    // ---- 5.24 Screenshots ---------------------------------------------------------------------------

    /// <summary>More folders for Search Screenshots, next to Windows' own Screenshots folder.</summary>
    [JsonPropertyName("screenshotFolders")] public List<string> ScreenshotFolders { get => screenshotFolders; set => screenshotFolders = value ?? new(); }
    private List<string> screenshotFolders = new();
}

/// <summary>The Mac's unprefixed keys in place of Windows' first ones (windows/PARITY.md, "Windows first").</summary>
internal static class SharedKeys
{
    /// <summary>shared key → the key Windows builds before 2026-10-11 wrote.</summary>
    internal static readonly (string Shared, string Old)[] Pairs =
    {
        ("rootFileSearch", "windowsRootFileSearch"), ("recentFiles", "windowsRecentFiles"),
        ("fileSearchScopes", "windowsFileSearchScopes"), ("fileSearchHidden", "windowsFileSearchHidden"),
        ("fallbackCommands", "windowsFallbackCommands"),
        ("emojiSkinTone", "windowsEmojiSkinTone"), ("emojiSkinTones", "windowsEmojiSkinTones"),
        ("emojiPins", "windowsEmojiPins"), ("emojiKeywords", "windowsEmojiKeywords"),
        ("screenshotFolders", "windowsScreenshotFolders"),
    };

    /// <summary>Settings.Migrate's step: where the shared key is missing, the old one's value is read in its place.
    /// The old key stays where it is (it lands in Extra and is written back as it was): this build never writes it
    /// again, but an older Windows build sharing the file keeps working. `fallbackCommands` is the one optional key
    /// (both OSes leave it out for the default), so a file already written with the shared keys (the Mac's, or this
    /// build's) reads its absence as "the default", not as "look at the old key".</summary>
    internal static void Adopt(JsonObject o)
    {
        bool shared = o.ContainsKey("rootFileSearch") || o.ContainsKey("emojiPins") || o.ContainsKey("screenshotFolders");
        foreach (var (key, old) in Pairs)
        {
            if (o.ContainsKey(key) || !o.TryGetPropertyValue(old, out var value)) continue;
            if (key == "fallbackCommands" && shared) continue;
            o[key] = value?.DeepClone();
        }
    }
}
