// Settings cards for the "ops" items, built in code:
//   About → Save diagnostics (Diagnostics.cs).

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private SettingsCard diagnosticsCard = null!;

    private const string DiagnosticsHint = "A .zip for troubleshooting, saved where you choose: version, Windows, your settings without secrets, recent logs, the last self-test and the keyboard hooks' state. Nothing is sent anywhere.";

    /// <summary>Once, from the constructor.</summary>
    private void BuildOpsCards()
    {
        diagnosticsCard = new SettingsCard
        {
            Header = "Diagnostics", Icon = "", Keywords = "diagnostics feedback bug report logs troubleshoot support zip debug hooks",
            Description = DiagnosticsHint,
            Content = MakeButton("Save diagnostics…", SaveDiagnostics),
        };
        var folder = PageAbout.Children.IndexOf(SettingsFolderCard);
        PageAbout.Children.Insert(folder >= 0 ? folder : PageAbout.Children.Count, diagnosticsCard);
    }

    private async void SaveDiagnostics()
    {
        var result = await Diagnostics.SaveAsync(this);
        if (result == null) return;
        diagnosticsCard.Description = result.StartsWith('⚠') ? $"{result} {DiagnosticsHint}" : $"✓ Saved {System.IO.Path.GetFileName(result)}. {DiagnosticsHint}";
    }
}
