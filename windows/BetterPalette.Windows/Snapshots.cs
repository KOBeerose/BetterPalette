// BetterPalette.exe --snapshot <dir>: the palette in a set of states, each written to <dir>\palette-<name>.png
// (the Mac's --snapshot). Rendered from the cloaked window with RenderTargetBitmap: nothing appears on screen
// and nothing takes the focus, so it's safe to run while someone uses the PC. Own temp data folder.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly (string Name, string Text, bool Actions, int WaitMs)[] States =
    {
        ("empty", "", false, 300),
        ("notepad", "notepad", false, 900),
        ("calc", "2*(3+4)", false, 200),
        ("convert", "5 km to mi", false, 200),
        ("timezone", "3pm paris in tokyo", false, 200),
        ("colour", "#ff8800", false, 200),
        ("bang", "!yt lofi", false, 200),
        ("actions", "notepad", true, 600),
        ("files", "f report", false, 2500),
        ("browse", "~\\", false, 900),
        ("clipboard", "cb ", false, 400),
        ("emoji", "e heart", false, 300),
        ("emojigrid", "e ", false, 700),
        ("fonts", "Search Fonts", false, 300),
        ("logos", "logo git", false, 700),
        // Opened by their command: Search Menu Items shows a made-up Notepad's menus; displays and screenshots are this PC's.
        ("menu", "cmd:menu", false, 300),
        ("menu-actions", "cmd:menu", true, 300),
        ("displays", "cmd:displays", false, 1200),
        ("screenshots", "cmd:screenshots", false, 2500),
        ("running", "cmd:running", false, 1800), // with the CPU and memory pills
        ("stocks", "$nvda", false, 2500), // asks Yahoo Finance (Stocks.cs)
        ("stock-card", "nvda stock", false, 300), // the answers "$nvda" cached: snapshots never refresh a hidden root search
    };

    public static async Task Run(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        Directory.CreateDirectory(dir);
        foreach (var (name, text, actions, wait) in States)
        {
            if (only != null && !only.Split(',').Contains(name)) continue;
            if (text.StartsWith("cmd:", StringComparison.Ordinal)) palette.SnapshotCommand(text, actions); else palette.SnapshotState(text, actions);
            await Task.Delay(wait); // icons, thumbnails and file search arrive asynchronously
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(palette, Path.Combine(dir, $"palette-{name}.png"));
        }
        await RunAi(palette, dispatcher, dir, only); // Snapshots.Ai.cs
        await RunPhase5(palette, dispatcher, dir, only); // Snapshots.Phase5.cs
        await RunExtras(palette, dispatcher, dir, only); // quicklink arguments, rich clipboard, emails: Snapshots.Extras.cs
        await RunGrids(palette, dispatcher, dir, only); // Brand Icons and Screenshots as tile grids: Snapshots.Grids.cs
        await RunQuickLook(palette, dispatcher, dir, only); // Ctrl+Y on a text file, a picture, a folder: Snapshots.Keys.cs
        await RunRun(palette, dispatcher, dir, only); // Run rows, the Run mode, Ctrl+K on a history line: Snapshots.Run.cs
        await RunRootOptions(palette, dispatcher, dir, only); // compact mode: Snapshots.RootOptions.cs
        await RunMouse(palette, dispatcher, dir, only); // a hovered row and tile, the footer's lit hint, chips' ×: Snapshots.Mouse.cs
        await RunThemes(palette, dispatcher, dir, only); // Search Snippets, for the light and dark themes: Snapshots.Themes.cs
    }

    private static Brush Desktop => new SolidColorBrush(PaletteTheme.Current.IsLight ? Color.FromRgb(0xD3, 0xD8, 0xE0) : Color.FromRgb(0x2B, 0x2D, 0x33));

    private static void Save(PaletteWindow palette, string file)
    {
        var root = (FrameworkElement)palette.Content;
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(palette);
        double w = root.ActualWidth, h = root.ActualHeight;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // What the acrylic would show behind the tint: a dark desktop, or a light one under the light theme.
            dc.DrawRectangle(Desktop, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
