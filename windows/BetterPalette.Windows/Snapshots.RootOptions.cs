// --snapshot states for the root search options: compact mode on the empty search, and the list it shows on ↓.
// (Destructive actions in red show in run-actions: Ctrl+K on a run history line.)

using System.Windows.Input;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] RootOptionStates = { "compact", "compact-down" };

    private static async Task RunRootOptions(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        var states = RootOptionStates.Where(n => only == null || only.Split(',').Contains(n)).ToList();
        if (states.Count == 0) return;
        var next = Settings.Data.Clone();
        next.CompactMode = true;
        Settings.Update(next);
        foreach (var name in states)
        {
            palette.SnapshotState("", false);
            if (name == "compact-down") palette.TestKey(Key.Down);
            await Task.Delay(300);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(palette, Path.Combine(dir, $"palette-{name}.png"));
        }
        next = Settings.Data.Clone();
        next.CompactMode = false;
        Settings.Update(next);
        palette.SnapshotState("", false);
    }
}
