// Clipboard History's extra actions (ROADMAP 6.17; ClipboardHistory.Extras.cs, ClipShare.cs): Paste as PNG on pictures,
// Share… through Windows' share sheet, and deleting the last hour or the last 24 hours.

using System.Windows;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>Called last for a clipboard item's Ctrl+K list.</summary>
    private void AddClipboardMore(List<PaletteAction> list, ClipItem c)
    {
        if (c.Kind == ClipKind.Image)
        {
            int after = list.FindIndex(a => a.Title.StartsWith("Paste Text in Image", StringComparison.Ordinal));
            list.Insert(after >= 0 ? after + 1 : list.Count, new("Paste as PNG", "", () => PasteAsPng(c)));
        }
        list.Add(new("Share…", "", () =>
        {
            var center = new Point(Left + ActualWidth / 2, Top + 120);
            HidePalette();
            ClipShare.Share(c, ClipboardHistory.Shared, center);
        }));
        list.Add(new("Delete Items from the Last Hour", "", () => DeleteRecentClips(TimeSpan.FromHours(1), "hour")));
        list.Add(new("Delete Items from the Last 24 Hours", "", () => DeleteRecentClips(TimeSpan.FromDays(1), "24 hours")));
    }

    /// <summary>The picture as a .png file (and the PNG format), pasted into the app you were in; not recorded again.</summary>
    private void PasteAsPng(ClipItem c)
    {
        if (ClipboardHistory.Shared.ComposePng(c) is not { } data) { Hud.Show("Couldn't read that picture"); return; }
        ClipboardHistory.SetClipboard(data);
        HidePalette();
        Paste.Into(previousForeground, Dispatcher);
    }

    private void DeleteRecentClips(TimeSpan span, string what)
    {
        int n = ClipboardHistory.Shared.DeleteSince(DateTime.UtcNow - span);
        clipThumbs.Clear();
        Hud.Show(n == 0 ? $"Nothing copied in the last {what} (pinned items stay)" : $"Deleted {n} item{(n == 1 ? "" : "s")} from the last {what}");
        Refresh();
    }
}
