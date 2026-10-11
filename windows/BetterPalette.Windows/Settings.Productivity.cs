// Settings for the productivity extras of ROADMAP Phase 6 (2026-10-11, Windows first). The Mac has none of these keys
// yet, so they start with "windows" (PARITY.md, "Windows first").
//   windowsCalculatorGrouping    bool  the calculator's answer with the region's thousands separators (default on).
//   windowsClipboardGroupCopies  bool  copies from one app within 500 ms are one clipboard entry (default on).
//   windowsFileSearchExcluded    [path]           left out of file search, with what's under them (Exclude from Index).
//   windowsFolderSort            {path: "date"}   browsed folders sorted newest first (by name when absent).
//   windowsEmojiColumns          int    emoji a line in the grid, 6–10 (8).
//   windowsEmojiPrimaryAction    string "paste" (default) | "copy": what ↵ does on an emoji.

using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed partial class SettingsData
{
    /// <summary>Calculator answers grouped the region's way ("1,234,567.5", "1.234.567,5"); Copy Unformatted Answer drops
    /// the separators. Answers/CalcNumbers.cs.</summary>
    [JsonPropertyName("windowsCalculatorGrouping")] public bool CalculatorGrouping { get; set; } = true;

    /// <summary>Copies from one app within 500 ms of each other are one clipboard entry (ClipboardHistory.Extras.cs).</summary>
    [JsonPropertyName("windowsClipboardGroupCopies")] public bool ClipboardGroupCopies { get; set; } = true;

    /// <summary>Files and folders left out of file search (root search's Files, Search Files, Recent Files, @files), with
    /// what's under them; ~ and %VARIABLES% work. Exclude from Index adds to it. FileExtras.cs.</summary>
    [JsonPropertyName("windowsFileSearchExcluded")] public List<string> FileSearchExcluded { get => fileSearchExcluded; set => fileSearchExcluded = value ?? new(); }
    private List<string> fileSearchExcluded = new();

    /// <summary>How a browsed folder is sorted, by its lower-case path: "date" (newest first); absent is by name.</summary>
    [JsonPropertyName("windowsFolderSort")] public Dictionary<string, string> FolderSort { get => folderSort; set => folderSort = value ?? new(); }
    private Dictionary<string, string> folderSort = new();

    /// <summary>Emoji a line in the emoji grid: 6 to 10 (8, the Mac's, by default).</summary>
    [JsonPropertyName("windowsEmojiColumns")] public int EmojiColumns { get; set; } = 8;

    [JsonIgnore] public int EmojiColumnCount => Math.Clamp(EmojiColumns, 6, 10);

    /// <summary>What ↵ does on an emoji: "paste" (default) into the app you were in, or "copy"; Ctrl+↵ does the other.</summary>
    [JsonPropertyName("windowsEmojiPrimaryAction")]
    public string EmojiPrimaryAction { get => emojiPrimaryAction; set => emojiPrimaryAction = value == PrimaryCopy ? PrimaryCopy : PrimaryPaste; }
    private string emojiPrimaryAction = PrimaryPaste;

    /// <summary>Whether `path` is excluded from file search, or is under an excluded folder.</summary>
    internal bool ExcludedFromFiles(string path)
    {
        foreach (var entry in FileSearchExcluded)
        {
            var x = FileExtras.ExpandFolder(entry);
            if (x.Length > 0 && (path.Equals(x, StringComparison.OrdinalIgnoreCase) || path.Length > x.Length && path.StartsWith(x, StringComparison.OrdinalIgnoreCase) && (path[x.Length] == '\\' || x.EndsWith('\\')))) return true;
        }
        return false;
    }

    /// <summary>Whether a browsed folder is sorted by date (newest first) rather than by name.</summary>
    internal bool SortsByDate(string folder) => FolderSort.TryGetValue(FileExtras.FolderKey(folder), out var how) && how == "date";
}
