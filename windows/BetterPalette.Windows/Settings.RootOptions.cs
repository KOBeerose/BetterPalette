// Root search options from Raycast's settings (research/raycast-manual-gap.md §1 and §6): search sensitivity, compact
// window mode, extra folders to scan for apps, and an app's hotkey hiding it when it's in front. The Mac has none of these
// keys yet, so they start with "windows" (PARITY.md, "Windows first").

using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed partial class SettingsData
{
    /// <summary>How good a fuzzy match must be to show in root search: "low" (everything the core finds, as before),
    /// "medium" (no scattered letters) or "high" (word starts and initials only). RootSensitivity.cs.</summary>
    [JsonPropertyName("windowsSearchSensitivity")] public string SearchSensitivity { get; set; } = "low";

    /// <summary>Only the search bar until you type (Raycast's compact window mode).</summary>
    [JsonPropertyName("windowsCompactMode")] public bool CompactMode { get; set; }

    /// <summary>More folders scanned for apps (shortcuts and programs), on top of the Start Menu. ~ and %VARIABLES% work.</summary>
    [JsonPropertyName("windowsAppFolders")] public List<string> AppFolders { get => appFolders; set => appFolders = value ?? new(); }
    private List<string> appFolders = new();

    /// <summary>An app's own hotkey hides (minimizes) it when it's already the app in front.</summary>
    [JsonPropertyName("windowsAppHotkeyToggles")] public bool AppHotkeyToggles { get; set; } = true;
}
