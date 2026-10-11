// Root commands for the "ops" items (ROADMAP 6.21 onwards): Diagnostics (Diagnostics.cs).

using BetterPalette.Core;

namespace BetterPalette;

internal static class OpsCommands
{
    public static void Add(CoreIndex index, SettingsData s)
    {
        index.Add(Kind.Command, "Diagnostics", "BetterPalette · save a .zip for troubleshooting", "cmd:diagnostics", "diagnostics send feedback bug report logs troubleshoot support zip debug");
        SystemToggles.Add(index, s); // Hibernate, Bluetooth, Wi-Fi, Volume Mixer (SystemToggles.cs)
    }
}

public partial class PaletteWindow
{
    /// <summary>Open()'s hook for these commands. True when handled.</summary>
    private bool OpenOps(Hit hit)
    {
        switch (hit.Action)
        {
            case "cmd:diagnostics":
                RecordChoice(hit.Action);
                Remember(hit);
                HidePalette();
                _ = SaveDiagnostics();
                return true;
            default:
                return false;
        }
    }

    private async Task SaveDiagnostics()
    {
        var result = await Diagnostics.SaveAsync(null);
        if (result == null) return;
        if (result.StartsWith('⚠')) { Hud.Show("Couldn't save diagnostics: " + result[2..]); return; }
        ShowInExplorer(result);
    }
}
