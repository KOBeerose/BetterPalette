// --snapshot state for ROADMAP 6.28 (themes): Search Snippets with the default snippets ("snippets"), one of the states
// the light and dark themes are checked on (--snapshot <dir> [names] light|dark; the others are empty, clipboard,
// actions, emojigrid, ai-chat and hover).

using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static async Task RunThemes(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        if (only != null && !only.Split(',').Contains("snippets")) return;
        palette.SnapshotCommand("cmd:snippets", false);
        await Task.Delay(400);
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Save(palette, Path.Combine(dir, "palette-snippets.png"));
    }
}
