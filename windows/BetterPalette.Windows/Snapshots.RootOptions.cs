// --snapshot states for the root search options: compact mode on the empty search, and the list it shows on ↓.
// (Destructive actions in red show in run-actions: Ctrl+K on a run history line.)
// Saved with an explicit viewbox: right after the window shrinks, the root's descendant bounds still say 480 high
// (they're updated on the next render pass), and Save's VisualBrush would squash the full height into the bar.

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
            SaveLaidOut(palette, Path.Combine(dir, $"palette-{name}.png"));
        }
        next = Settings.Data.Clone();
        next.CompactMode = false;
        Settings.Update(next);
        palette.SnapshotState("", false);
    }

    /// <summary>Save, with the brush's viewbox set to the root's laid-out size instead of its content bounds.</summary>
    private static void SaveLaidOut(PaletteWindow palette, string file)
    {
        var root = (FrameworkElement)palette.Content;
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(palette);
        double w = palette.ActualWidth, h = palette.ActualHeight; // the window: the root as scaled by paletteScale
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x2D, 0x33)), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h), Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
