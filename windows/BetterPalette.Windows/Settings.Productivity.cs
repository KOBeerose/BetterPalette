// Settings for the productivity extras of ROADMAP Phase 6 (2026-10-11, Windows first). The Mac has none of these keys
// yet, so they start with "windows" (PARITY.md, "Windows first").
//   windowsCalculatorGrouping    bool  the calculator's answer with the region's thousands separators (default on).
//   windowsClipboardGroupCopies  bool  copies from one app within 500 ms are one clipboard entry (default on).

using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed partial class SettingsData
{
    /// <summary>Calculator answers grouped the region's way ("1,234,567.5", "1.234.567,5"); Copy Unformatted Answer drops
    /// the separators. Answers/CalcNumbers.cs.</summary>
    [JsonPropertyName("windowsCalculatorGrouping")] public bool CalculatorGrouping { get; set; } = true;

    /// <summary>Copies from one app within 500 ms of each other are one clipboard entry (ClipboardHistory.Extras.cs).</summary>
    [JsonPropertyName("windowsClipboardGroupCopies")] public bool ClipboardGroupCopies { get; set; } = true;
}
