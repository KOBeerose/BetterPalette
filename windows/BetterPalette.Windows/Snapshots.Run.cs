// --snapshot states for Run: a Run row first in root search, the Run mode with history (BetterPalette's and a made-up
// Win+R list), and Ctrl+K on a history line. The test run's own data folder; nothing is run.

using System.Windows.Input;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] RunStates = { "run-root", "run-bare", "run-mode", "run-actions" };

    private static async Task RunRun(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        var states = RunStates.Where(n => only == null || only.Split(',').Contains(n)).ToList();
        if (states.Count == 0) return;
        PathCommands.UseForTest(SelfTestChecks.FakePath());
        RunMru.Fake = new() { "regedit", "control printers", "\\\\nas\\photos" };
        RunHistory.Clear();
        foreach (var line in new[] { "services.msc", "ping 1.1.1.1", "%appdata%\\Code" }) RunHistory.Add(line);
        palette.TestForgetRunMru();
        foreach (var name in states)
        {
            switch (name)
            {
                case "run-root": palette.SnapshotState("services.msc", false); break;
                case "run-bare": palette.SnapshotState("regedit", false); break;
                case "run-mode": palette.TestEnter(Mode.Run, ""); break;
                default:
                    palette.TestEnter(Mode.Run, "p");
                    palette.TestKeyOn("run:ping 1.1.1.1", Key.K, ModifierKeys.Control);
                    break;
            }
            await Task.Delay(300);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(palette, Path.Combine(dir, $"palette-{name}.png"));
            palette.TestKeyOn(null, Key.Escape, ModifierKeys.None);
        }
        PathCommands.UseForTest(null);
    }
}
