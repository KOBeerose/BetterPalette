// --snapshot states for the built-in tile grids (PaletteWindow.Grids.cs): Brand Icons (all, scrolled with a tile
// selected further down, Ctrl+K on one) and Search Screenshots over pictures drawn here into the run's own temp folder
// (all, and text:invoice), so the PNGs look the same on any PC. The "logos" and "screenshots" states in Snapshots.cs
// show the grids too (a search, and this PC's real folder).

using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] GridStates = { "logogrid", "logogrid-scrolled", "logogrid-actions", "screenshotgrid", "screenshotgrid-text" };

    private static async Task RunGrids(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        string? shots = null;
        try
        {
            foreach (var name in GridStates)
            {
                if (only != null && !only.Split(',').Contains(name)) continue;
                if (name.StartsWith("screenshot", StringComparison.Ordinal) && shots == null)
                {
                    shots = Path.Combine(Path.GetTempPath(), "bp-snapshot-shots-" + Environment.ProcessId);
                    var fake = SelfTestChecks.FakeScreenshots(shots, 11, 1600, 1000);
                    var texts = fake.ToDictionary(s => s.Path, _ => ""); // every picture read: the footer shows the count
                    texts[fake[3].Path] = "Invoice 4711\nTotal due 120.00";
                    Screenshots.Shared.UseForTest(fake, texts);
                }
                palette.SnapshotGrid(name);
                await Task.Delay(1200); // the tiles' pictures arrive from the workers
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Save(palette, Path.Combine(dir, $"palette-{name}.png"));
            }
        }
        finally
        {
            if (shots != null) try { Directory.Delete(shots, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

public partial class PaletteWindow
{
    internal void SnapshotGrid(string state)
    {
        switch (state)
        {
            case "logogrid":
                SnapshotState("logo ", false);
                break;
            case "logogrid-scrolled":
                SnapshotState("logo ", false);
                Select(Math.Min(rows.Count - 1, 6 * 9 + 2)); // the tenth line, third tile
                SelectionChanged();
                break;
            case "logogrid-actions":
                SnapshotState("logo github", true);
                break;
            case "screenshotgrid":
                SnapshotCommand("cmd:screenshots", false);
                Select(1);
                SelectionChanged();
                break;
            case "screenshotgrid-text":
                SnapshotCommand("cmd:screenshots", false);
                SearchBox.Text = "text:invoice";
                SearchBox.CaretIndex = SearchBox.Text.Length;
                break;
        }
    }
}
