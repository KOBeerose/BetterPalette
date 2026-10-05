// Settings for the ROADMAP Phase 5 items that landed on Windows first (5.5 files in root search, 5.17 fallback
// commands, 5.19 emoji extras, 5.24 screenshots). The Mac has none of these keys yet, so each starts with
// "windows" (windows/PARITY.md, "Windows first", lists them for the port). 5.22's "disable a command" reuses the
// Mac's disabledCommands (Settings.cs).

using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed partial class SettingsData
{
    // ---- 5.5 Files ----------------------------------------------------------------------------------

    /// <summary>File results under "Files" in root search (Windows Search, debounced, off the UI thread).</summary>
    [JsonPropertyName("windowsRootFileSearch")] public bool RootFileSearch { get; set; } = true;
    /// <summary>"Recent Files" on the empty search, from the shell's Recent folder.</summary>
    [JsonPropertyName("windowsRecentFiles")] public bool RecentFiles { get; set; } = true;
    /// <summary>Folders file search looks in (root search and Search Files). Empty: the home folder.</summary>
    [JsonPropertyName("windowsFileSearchScopes")] public List<string> FileSearchScopes { get => fileSearchScopes; set => fileSearchScopes = value ?? new(); }
    private List<string> fileSearchScopes = new();
    /// <summary>Hidden files, dot folders and AppData in file search and path browsing.</summary>
    [JsonPropertyName("windowsFileSearchHidden")] public bool FileSearchHidden { get; set; }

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
    /// (files, ai, web).</summary>
    [JsonPropertyName("windowsFallbackCommands")] public List<string>? FallbackCommands { get; set; }

    public static readonly string[] DefaultFallbacks = { "files", "ai", "web" };

    internal IReadOnlyList<string> Fallbacks() => FallbackCommands ?? (IReadOnlyList<string>)DefaultFallbacks;

    // ---- 5.19 Emoji ---------------------------------------------------------------------------------

    /// <summary>The default skin tone: "" (none), "light", "medium-light", "medium", "medium-dark" or "dark".</summary>
    [JsonPropertyName("windowsEmojiSkinTone")] public string EmojiSkinTone { get; set; } = "";
    /// <summary>A tone for one emoji (the emoji without a tone → a tone name, or "none").</summary>
    [JsonPropertyName("windowsEmojiSkinTones")] public Dictionary<string, string> EmojiSkinTones { get => emojiSkinTones; set => emojiSkinTones = value ?? new(); }
    private Dictionary<string, string> emojiSkinTones = new();
    /// <summary>Emoji pinned to the top of the grid, in order.</summary>
    [JsonPropertyName("windowsEmojiPins")] public List<string> EmojiPins { get => emojiPins; set => emojiPins = value ?? new(); }
    private List<string> emojiPins = new();
    /// <summary>Your own search words for an emoji ("🚀" → "ship launch deploy").</summary>
    [JsonPropertyName("windowsEmojiKeywords")] public Dictionary<string, string> EmojiKeywords { get => emojiKeywords; set => emojiKeywords = value ?? new(); }
    private Dictionary<string, string> emojiKeywords = new();

    // ---- 5.24 Screenshots ---------------------------------------------------------------------------

    /// <summary>More folders for Search Screenshots, next to Windows' own Screenshots folder.</summary>
    [JsonPropertyName("windowsScreenshotFolders")] public List<string> ScreenshotFolders { get => screenshotFolders; set => screenshotFolders = value ?? new(); }
    private List<string> screenshotFolders = new();
}
