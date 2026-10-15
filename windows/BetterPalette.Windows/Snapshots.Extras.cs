// --snapshot states for ROADMAP 5.8 and 5.9: a quicklink asking for an argument with options ("quicklink-args"),
// clipboard history with a formatted item and an e-mail address under the Emails filter ("clipboard-emails"), and the
// actions of a formatted item ("clipboard-rich"). The data is made up, in the snapshot run's own temp folder.
// --snapshot-settings also writes settings-script-folders.png (the script cards sit below the fold).

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static async Task RunExtras(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        foreach (var name in new[] { "quicklink-args", "clipboard-emails", "clipboard-rich" })
        {
            if (only != null && !only.Split(',').Contains(name)) continue;
            palette.SnapshotExtra(name);
            await Task.Delay(400);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(palette, Path.Combine(dir, $"palette-{name}.png"));
        }
    }
}

public partial class PaletteWindow
{
    internal void SnapshotExtra(string name)
    {
        CloseActions();
        if (name == "quicklink-args")
        {
            var link = new Quicklink { Name = "GitHub Issues", Keyword = "ghi", Icon = "🐙", Url = "https://github.com/{argument name=\"repo\" default=\"core\"}/issues?q=is:{argument name=\"state\" options=\"open, closed, merged\"}" };
            var next = Settings.Data.Clone();
            next.Quicklinks.Add(link);
            Settings.Update(next);
            TestLinkOpener = (_, _) => { };
            Enter(Mode.Root);
            Open(new Hit(Kind.Quicklink, link.Name, "Quicklink", $"{link.Action}\u001fbetterpalette"));
            TestLinkOpener = null;
            return;
        }
        // The shared store in this run's temp folder: a few made-up items, never the clipboard itself.
        var history = ClipboardHistory.Shared;
        if (history.Count == 0)
        {
            history.Insert(ClipKind.Text, "Meeting notes: ship the Windows build on Friday", null, "notepad");
            history.Insert(ClipKind.Link, "https://example.com/docs", null, "msedge");
            history.Insert(ClipKind.Text, "taha@example.com", null, "OUTLOOK");
            history.Insert(ClipKind.Text, "Quarterly results", null, "WINWORD", rich: new RichClip("<b>Quarterly results</b>", @"{\rtf1 Quarterly results}"));
        }
        Enter(Mode.Clipboard);
        if (name == "clipboard-emails") { clipFilter = ClipKind.Email; Refresh(); }
        else OpenActions();
    }
}

public partial class SettingsWindow
{
    /// <summary>The script cards (below the fold of Keywords &amp; Aliases), with a made-up extra folder listed.</summary>
    private void SnapshotExtras(string dir, string page)
    {
        if (page != "Keywords") return;
        loading = true; // show a folder without writing it to the settings
        scriptFoldersList.Children.Clear();
        var row = new System.Windows.Controls.DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var remove = MakeButton("Remove", () => { });
        System.Windows.Controls.DockPanel.SetDock(remove, System.Windows.Controls.Dock.Right);
        row.Children.Add(remove);
        row.Children.Add(new System.Windows.Controls.TextBlock { Text = @"C:\Users\you\Scripts\work", VerticalAlignment = VerticalAlignment.Center }.Styled("Body"));
        scriptFoldersList.Children.Add(row);
        scriptFoldersCard.Body = scriptFoldersList;
        loading = false;
        UpdateLayout();
        var top = scriptsCard.TranslatePoint(new Point(0, 0), PageCommands);
        double w = PageCommands.ActualWidth, h = scriptsCard.ActualHeight + scriptFoldersCard.ActualHeight + 12;
        if (w <= 0 || h <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var bitmap = new RenderTargetBitmap((int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(PageCommands) { Viewbox = new Rect(0, top.Y, w, h), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(dir, "settings-script-folders.png"));
        encoder.Save(file);
    }
}
