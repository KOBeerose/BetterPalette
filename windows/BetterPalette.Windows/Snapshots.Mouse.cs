// --snapshot states for the mouse (PaletteWindow.Mouse.cs): a hovered row with the footer's Actions hint lit, a hovered
// emoji tile, and AI context chips with their ×. The pointer isn't real: the hover goes through ResultsList.HoverAt, and
// the hint's lit background (an IsMouseOver trigger) is set by hand for the picture.

using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] MouseStates = { "hover", "hover-grid", "chips" };

    private static async Task RunMouse(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        foreach (var name in MouseStates.Where(n => only == null || only.Split(',').Contains(n)))
        {
            var list = palette.TestResults;
            switch (name)
            {
                case "hover":
                    palette.SnapshotState("notepad", false);
                    break;
                case "hover-grid":
                    palette.SnapshotState("e ", false);
                    break;
                default:
                    palette.TestEnter(Mode.Ai, "");
                    palette.TestChat.Chips.Add(new AiContextChip("clipboard", "Clipboard · 25 characters", "the meeting moved to 3 pm"));
                    palette.TestChat.Chips.Add(new AiContextChip("file", "plan.txt", "Step 1"));
                    palette.TestRenderChat();
                    break;
            }
            await Task.Delay(600);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (name != "chips")
            {
                // The second row (or tile): find its middle as the pointer would, through IndexAt.
                Point? at = null;
                for (double y = 2; y < list.ActualHeight && at == null; y += 3)
                    for (double x = 2; x < list.ActualWidth && at == null; x += 3)
                        if (list.IndexAt(new Point(x, y)) == 1) at = new Point(x + 8, y + 8);
                if (at is { } p) list.HoverAt(p);
            }
            var actions = palette.TestFooterActionsButton;
            if (name == "hover") actions.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(palette, Path.Combine(dir, $"palette-{name}.png"));
            actions.ClearValue(System.Windows.Controls.Border.BackgroundProperty);
            list.ClearHover();
            if (name == "chips") palette.TestLeaveAi();
        }
    }
}
