// Paste Latest Screenshot (ROADMAP 5.24, cmd:paste-screenshot): the newest picture in the Screenshots folder (and
// the extra folders from Settings) goes onto the clipboard as an image and is pasted into the app you were in.
// The folder is read and the picture decoded off the UI thread. The filters (name: text: date:) and the extra
// folders are in Screenshots.cs.

using System.Windows.Media.Imaging;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private void PasteLatestScreenshot()
    {
        var folders = Screenshots.Folders(Settings.Data);
        var target = previousForeground;
        HidePalette();
        Task.Run(() => LatestScreenshot.Read(folders)).ContinueWith(t =>
        {
            var (name, png) = t.IsCompletedSuccessfully ? t.Result : (null, null);
            if (png == null)
            {
                Hud.Show(name == null ? $"No screenshots in {FileSearch.Tilde(folders[0])}" : $"Couldn't read {name}");
                return;
            }
            ClipboardHistory.CopyPng(png);
            Paste.Into(target, Dispatcher);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}

internal static class LatestScreenshot
{
    /// <summary>The newest screenshot's name and its picture as PNG bytes: (null, null) when there's none, (name, null)
    /// when it can't be read. Not for the UI thread.</summary>
    public static (string? Name, byte[]? Png) Read(IReadOnlyList<string> folders)
    {
        if (Screenshots.Latest(folders) is not { } shot) return (null, null);
        try
        {
            if (shot.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return (shot.Name, File.ReadAllBytes(shot.Path));
            // Anything else (JPEG from other capture tools, BMP…) is re-encoded, so the clipboard gets a PNG either way.
            var frame = BitmapDecoder.Create(new Uri(shot.Path), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return (shot.Name, stream.ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return (shot.Name, null);
        }
    }
}
