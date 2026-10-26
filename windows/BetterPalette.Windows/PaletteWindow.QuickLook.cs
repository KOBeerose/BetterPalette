// Quick Look on Ctrl+Y (ROADMAP 5.22; Raycast's ⌘Y): the selected file or clipboard item, large, over the palette's
// list. Pictures at the size they're shown, text files' first 256 KB, a folder's contents, Explorer's thumbnail for the
// rest (a PDF's first page, a video's frame); clipboard text, images, colours and copied files. Files are read on a
// background STA thread, the newest selection winning; nothing is made before the first Ctrl+Y, and the picture is
// dropped when it closes.
//
// Keys: Ctrl+Y or Esc close it; ↑ ↓ (and the grids' arrows) move the selection and it follows; PgUp / PgDn scroll a
// text; any other key closes it and does what it does. Ctrl+Y is Redo in text fields: right after Ctrl+Z, while the
// search has something to redo, it still redoes (Ctrl+Shift+Z always does), and on a row with nothing to preview it
// does nothing new.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Answers;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>What Quick Look shows: a title, a line under it, and a text or a picture (or neither).</summary>
internal sealed record QuickLookContent(string Title, string Info, string? Text = null, ImageSource? Image = null);

/// <summary>Quick Look's reading of files, on any thread (STA for Explorer's thumbnails).</summary>
internal static class QuickLook
{
    public const int MaxText = 256 * 1024;

    private static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp", ".heic", ".heif", ".jxr", ".wdp", ".avif",
    };

    public static QuickLookContent FromPath(string path, int px)
    {
        var name = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;
        try
        {
            if (Directory.Exists(path)) return Folder(path, name);
            if (!File.Exists(path)) return new(name, "Not found");
            var info = new FileInfo(path);
            var facts = $"{Shell.TypeName(path) ?? info.Extension.TrimStart('.').ToUpperInvariant() + " file"} · {Bytes(info.Length)} · modified {info.LastWriteTime.ToString("g", CultureInfo.CurrentCulture)}";
            if (Pictures.Contains(info.Extension) && Picture(path, px) is { } picture)
                return new(name, $"{facts} · {picture.Width} × {picture.Height}", Image: picture.Image);
            if (ReadText(path) is { } text) return new(name, facts, Text: text);
            return new(name, facts, Image: Shell.Thumbnail(path, px));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new(name, e.Message);
        }
    }

    /// <summary>A picture decoded at most `px` on its longer side, with its own size.</summary>
    public static (BitmapSource Image, int Width, int Height)? Picture(string path, int px)
    {
        try
        {
            int w, h;
            using (var stream = File.OpenRead(path))
            {
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                (w, h) = (frame.PixelWidth, frame.PixelHeight);
            }
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad; // the file isn't kept open
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (w >= h) image.DecodePixelWidth = Math.Min(px, w); else image.DecodePixelHeight = Math.Min(px, h);
            image.EndInit();
            image.Freeze();
            return (image, w, h);
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or ArgumentException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The file's start as text (BOM or UTF-8), or null when it looks binary (a NUL in the first 8 KB).</summary>
    public static string? ReadText(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[(int)Math.Min(stream.Length, MaxText)];
        int read = 0, got;
        while (read < buffer.Length && (got = stream.Read(buffer, read, buffer.Length - read)) > 0) read += got;
        if (Array.IndexOf(buffer, (byte)0, 0, Math.Min(read, 8192)) >= 0) return null;
        using var reader = new StreamReader(new MemoryStream(buffer, 0, read), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        return stream.Length > MaxText ? text + "\n…" : text;
    }

    private static QuickLookContent Folder(string path, string name)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var entries = new DirectoryInfo(path).EnumerateFileSystemInfos("*", options).Take(1001).ToList();
        var lines = entries.Take(1000).OrderBy(e => e is FileInfo).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => e is DirectoryInfo ? e.Name + "\\" : e.Name);
        string count = entries.Count > 1000 ? "over 1,000 items" : $"{entries.Count:N0} item{(entries.Count == 1 ? "" : "s")}";
        return new(name, $"Folder · {count} · modified {Directory.GetLastWriteTime(path).ToString("g", CultureInfo.CurrentCulture)}",
            Text: entries.Count == 0 ? "Empty folder" : string.Join("\n", lines));
    }

    public static string Bytes(long n)
    {
        string[] units = { "bytes", "KB", "MB", "GB", "TB" };
        double v = n;
        int u = 0;
        while (v >= 1000 && u < units.Length - 1) { v /= 1000; u++; }
        return u == 0 ? $"{n:N0} bytes" : $"{v.ToString(v < 10 ? "0.#" : "0", CultureInfo.CurrentCulture)} {units[u]}";
    }
}

public partial class PaletteWindow
{
    private Border? quickLook;
    private TextBlock? quickLookTitle, quickLookInfo;
    private TextBox? quickLookText;
    private Image? quickLookImage;
    private int quickLookGeneration;

    internal bool QuickLookOpen => quickLook is { Visibility: Visibility.Visible };

    /// <summary>What Ctrl+Y would show: a clipboard item, or a file's path (root file rows, Files, Screenshots, recents).</summary>
    private object? QuickLookTarget() => SelectedClip is { } clip ? clip : SelectedHit is { Kind: Kind.File } file ? file.Action : null;

    /// <summary>HandleKey's hook, first after the action panel. True when the key was Quick Look's.</summary>
    private bool HandleQuickLookKey(Key key, ModifierKeys mods)
    {
        if (QuickLookOpen)
        {
            if ((key == Key.Y && mods == ModifierKeys.Control) || (key == Key.Escape && mods == ModifierKeys.None)) { CloseQuickLook(); return true; }
            if (mods == ModifierKeys.None && key is Key.PageUp or Key.PageDown && quickLookText is { Visibility: Visibility.Visible } text)
            {
                if (key == Key.PageDown) text.PageDown(); else text.PageUp();
                return true;
            }
            if (mods == ModifierKeys.None && key is Key.Up or Key.Down or Key.Left or Key.Right) return false; // the selection moves; it follows
            CloseQuickLook(); // anything else: closed, and the key does what it does
            return false;
        }
        if (key != Key.Y || mods != ModifierKeys.Control || SearchBox.CanRedo || TestRedoPending || QuickLookTarget() == null) return false;
        OpenQuickLook();
        return true;
    }

    private void OpenQuickLook()
    {
        if (quickLook == null) BuildQuickLook();
        quickLook!.Visibility = Visibility.Visible;
        ShowQuickLook();
    }

    /// <summary>SelectionChanged's hook: an open Quick Look follows the selection, and closes on a row it can't show.</summary>
    private void QuickLookSelectionChanged()
    {
        if (!QuickLookOpen) return;
        if (QuickLookTarget() == null) CloseQuickLook(); else ShowQuickLook();
    }

    /// <summary>Enter's and HidePalette's hook.</summary>
    private void CloseQuickLook()
    {
        if (quickLook == null) return;
        quickLookGeneration++;
        quickLook.Visibility = Visibility.Collapsed;
        quickLookImage!.Source = null;
        quickLookText!.Text = "";
    }

    /// <summary>The theme changed (PaletteWindow.Theme.cs): built again, in the new colours, the next time it opens.</summary>
    private void QuickLookThemeChanged()
    {
        if (quickLook == null) return;
        CloseQuickLook();
        ContentArea.Children.Remove(quickLook);
        quickLook = null;
    }

    private void ShowQuickLook()
    {
        int g = ++quickLookGeneration;
        var dpi = VisualTreeHelper.GetDpi(this);
        int px = (int)Math.Clamp(Math.Max(ContentArea.ActualWidth, ContentArea.ActualHeight) * dpi.DpiScaleX, 256, 2048);
        switch (QuickLookTarget())
        {
            case ClipItem clip when clip.Kind != ClipKind.File:
                Fill(ClipContent(clip, px));
                break;
            case ClipItem clip:
                Load(clip.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "");
                break;
            case string path:
                Load(path);
                break;
        }

        void Load(string path)
        {
            Fill(new(Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path, "Loading…"));
            var thread = new Thread(() =>
            {
                var content = QuickLook.FromPath(path, px);
                Dispatcher.BeginInvoke(() => { if (g == quickLookGeneration && QuickLookOpen) Fill(content); });
            })
            { IsBackground = true, Name = "BetterPalette Quick Look" };
            thread.SetApartmentState(ApartmentState.STA); // Explorer's thumbnails
            thread.Start();
        }
    }

    private QuickLookContent ClipContent(ClipItem c, int px)
    {
        var title = c.Title.Length > 0 ? c.Title : c.Kind switch { ClipKind.Image => "Image", ClipKind.Link => "Link", ClipKind.Color => "Colour", _ => "Text" };
        var copied = "copied " + c.Created.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) + (c.AppName.Length > 0 ? " from " + c.AppName : "");
        switch (c.Kind)
        {
            case ClipKind.Image:
                BitmapSource? image = null;
                if (ClipboardHistory.Shared.Image(c.Id) is { } png)
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.StreamSource = new MemoryStream(png);
                        bmp.DecodePixelWidth = Math.Clamp(c.Width, 1, px);
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        image = bmp;
                    }
                    catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException) { }
                }
                return new(title, $"Image · {c.Width} × {c.Height} · {copied}", Image: image);
            case ClipKind.Color when ColorFormats.Parse(c.Text) is { } color:
                return new(c.Text, $"Colour · {copied}", Image: Swatch(ToColor(color), 240));
            default:
                int words = c.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                return new(title, $"{c.Text.Length:N0} characters · {words:N0} words · {copied}", Text: c.Text);
        }
    }

    private void Fill(QuickLookContent content)
    {
        quickLookTitle!.Text = content.Title;
        quickLookInfo!.Text = content.Info;
        quickLookImage!.Source = content.Image;
        quickLookText!.Text = content.Text ?? "";
        quickLookText.ScrollToHome();
        quickLookText.Visibility = content.Text != null ? Visibility.Visible : Visibility.Collapsed;
        quickLookImage.Visibility = content.Image != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildQuickLook()
    {
        var secondary = PaletteTheme.Current.Secondary;
        quickLookTitle = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = PaletteTheme.Current.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var hint = new TextBlock { Text = "Ctrl+Y or Esc closes", FontSize = 11.5, Foreground = secondary, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(hint, Dock.Right);
        var top = new DockPanel { Margin = new Thickness(16, 10, 14, 6), Children = { hint, quickLookTitle } };
        quickLookInfo = new TextBlock { FontSize = 12, Foreground = secondary, Margin = new Thickness(16, 4, 14, 10), TextTrimming = TextTrimming.CharacterEllipsis };
        quickLookText = new TextBox
        {
            IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = PaletteTheme.Current.DetailText,
            FontFamily = MonoFont, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Focusable = false, IsTabStop = false, Margin = new Thickness(10, 0, 8, 0),
        };
        quickLookImage = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(12, 0, 12, 0) };
        RenderOptions.SetBitmapScalingMode(quickLookImage, BitmapScalingMode.HighQuality);
        var body = new Border
        {
            Margin = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(8), Background = PaletteTheme.Current.PreviewFill,
            Child = new Grid { Children = { quickLookImage, quickLookText } },
        };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(quickLookInfo, Dock.Bottom);
        quickLook = new Border
        {
            Margin = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Background = PaletteTheme.Current.Background, BorderBrush = PaletteTheme.Current.PanelBorder,
            Child = new DockPanel { Children = { top, quickLookInfo, body } },
            Visibility = Visibility.Collapsed,
        };
        Grid.SetColumnSpan(quickLook, 2);
        ContentArea.Children.Insert(ContentArea.Children.IndexOf(ActionPanel), quickLook); // under the action panel
    }

    /// <summary>Ctrl+K's "Quick Look" on a row it can show (Actions' hook).</summary>
    private void AddQuickLookAction(List<PaletteAction> list)
    {
        if (QuickLookTarget() != null && Mode != Mode.Extension) list.Add(new("Quick Look", "Ctrl+Y", OpenQuickLook));
    }

    // ---- Self-test --------------------------------------------------------------------------------------

    internal string TestQuickLookState => QuickLookOpen ? $"open|{quickLookTitle!.Text}|{(quickLookText!.Visibility == Visibility.Visible ? "text" : "")}{(quickLookImage!.Visibility == Visibility.Visible ? "image" : "")}" : "closed";

    /// <summary>Root search with one clipboard item selected (as an inline clip row).</summary>
    internal void TestSelectClip(ClipItem fake)
    {
        Enter(Mode.Root);
        inlineClips[fake.Id] = fake;
        hits = new() { new Hit(Kind.Clipboard, ClipTitle(fake), "", "clip:" + fake.Id) };
        rows = new() { ClipRow(fake, null) };
        Results.ItemsSource = rows;
        Results.SelectedIndex = 0;
    }

    /// <summary>The self-test's stand-in for "the field has something to redo" (an unfocused, cloaked TextBox keeps
    /// no undo stack to test with).</summary>
    internal bool TestRedoPending { get; set; }
}
