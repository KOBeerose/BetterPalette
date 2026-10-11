// Share a clipboard item through Windows' share sheet (ROADMAP 6.17): DataTransferManager through its desktop interop
// (IDataTransferManagerInterop, wrapped by the SDK projection's DataTransferManagerInterop), which works in unpackaged
// apps: Chrome's Share uses the same. The sheet sits on a window of the app, and the palette hides, so a transparent
// 1×1 anchor window (click-through, not in the taskbar or Alt+Tab) is shown where the palette was, and closed when the
// sheet gives the focus back, 30 s after a target is chosen, or after 5 minutes.
// What's shared: text as text, a link as a web link and text, a picture as a PNG file and a bitmap (the file written as
// Paste as PNG's), copied files and folders as storage items. Only this file names these WinRT types, so
// Microsoft.Windows.SDK.NET loads the first time something is shared (as Ocr.cs does for OCR).

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace BetterPalette;

internal static class ClipShare
{
    /// <summary>The data package for an item, or null with nothing to share (a picture or files that are gone).</summary>
    internal static async Task<DataPackage?> PackageAsync(ClipItem item, ClipboardHistory history)
    {
        var package = new DataPackage();
        var label = (item.Title.Length > 0 ? item.Title : item.Text).Trim().ReplaceLineEndings(" ");
        package.Properties.Title = label.Length > 60 ? label[..59] + "…" : label.Length > 0 ? label : "Clipboard item";
        package.Properties.Description = "From BetterPalette's clipboard history";
        switch (item.Kind)
        {
            case ClipKind.Image:
                if (history.PngFile(item) is not { } png) return null;
                var picture = await StorageFile.GetFileFromPathAsync(png);
                package.SetStorageItems(new IStorageItem[] { picture });
                package.SetBitmap(RandomAccessStreamReference.CreateFromFile(picture));
                break;
            case ClipKind.File:
                var found = new List<IStorageItem>();
                foreach (var path in item.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (File.Exists(path)) found.Add(await StorageFile.GetFileFromPathAsync(path));
                    else if (Directory.Exists(path)) found.Add(await StorageFolder.GetFolderFromPathAsync(path));
                }
                if (found.Count == 0) return null;
                package.SetStorageItems(found);
                break;
            case ClipKind.Link when Uri.TryCreate(item.Text.Trim(), UriKind.Absolute, out var url):
                package.SetWebLink(url);
                package.SetText(item.Text.Trim());
                break;
            default:
                package.SetText(item.Text);
                break;
        }
        return package;
    }

    /// <summary>Opens the share sheet for an item, anchored near `center` (device-independent units). UI thread.</summary>
    public static async void Share(ClipItem item, ClipboardHistory history, Point center)
    {
        DataPackage? package;
        try { package = await PackageAsync(item, history); }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or FileNotFoundException)
        {
            Hud.Show("Couldn't share that: " + e.Message);
            return;
        }
        if (package == null) { Hud.Show("Nothing left to share in that item"); return; }
        var anchor = new Window
        {
            Width = 1, Height = 1, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = center.X, Top = center.Y, Title = "Share",
        };
        anchor.Show();
        var hwnd = new WindowInteropHelper(anchor).Handle;
        var closeLater = new DispatcherTimer(DispatcherPriority.Background, anchor.Dispatcher) { Interval = TimeSpan.FromMinutes(5) };
        closeLater.Tick += (_, _) => { closeLater.Stop(); anchor.Close(); };
        closeLater.Start();
        anchor.Closed += (_, _) => closeLater.Stop();
        try
        {
            var manager = DataTransferManagerInterop.GetForWindow(hwnd);
            manager.DataRequested += (_, args) => args.Request.Data = package;
            manager.TargetApplicationChosen += (_, _) => anchor.Dispatcher.BeginInvoke(() =>
            {
                closeLater.Stop();
                closeLater.Interval = TimeSpan.FromSeconds(30); // the target may still be reading the package
                closeLater.Start();
            });
            bool away = false;
            anchor.Deactivated += (_, _) => away = true;
            anchor.Activated += (_, _) => { if (away) anchor.Close(); }; // the sheet closed and gave the focus back
            DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        {
            anchor.Close();
            Hud.Show("Windows' share sheet isn't available here: " + e.Message);
        }
    }
}
