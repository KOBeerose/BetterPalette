// Row models, the action type, the background icon loader and the HUD toast.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>One drawn row. Plain properties, one PropertyChanged for the lazily loaded icon:
/// rows are rebuilt on every keystroke, so they stay as small as possible.</summary>
public sealed class Row : INotifyPropertyChanged
{
    public static readonly FontFamily SymbolFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily EmojiFont = new("Segoe UI Emoji");

    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string Accessory { get; init; } = "";
    /// <summary>Drawn instead of an icon: a Segoe Fluent Icons code point, or an emoji.</summary>
    public string Glyph { get; init; } = "";
    public bool GlyphIsEmoji { get; init; }
    public string? Section { get; set; }

    private ImageSource? icon;
    public ImageSource? Icon
    {
        get => icon;
        set
        {
            icon = value;
            PropertyChanged?.Invoke(this, IconChanged);
            PropertyChanged?.Invoke(this, GlyphVisibilityChanged);
        }
    }

    public FontFamily GlyphFont => GlyphIsEmoji ? EmojiFont : SymbolFont;
    public double GlyphSize => GlyphIsEmoji ? 19 : 16;
    public Visibility SectionVisibility => Section is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility GlyphVisibility => icon is null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SubtitleVisibility => Subtitle.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private static readonly PropertyChangedEventArgs IconChanged = new(nameof(Icon));
    private static readonly PropertyChangedEventArgs GlyphVisibilityChanged = new(nameof(GlyphVisibility));
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed record PaletteAction(string Title, string Shortcut, Action Run);

/// <summary>Shell icons (IShellItemImageFactory) for apps and files, loaded on one STA thread and cached.</summary>
internal sealed class IconLoader
{
    private readonly Dictionary<string, ImageSource?> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly BlockingCollection<string> queue = new();
    private readonly HashSet<string> pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Row>> waiting = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dispatcher ui;
    private readonly int px;

    public IconLoader(Dispatcher ui, int px)
    {
        this.ui = ui;
        this.px = px;
        var thread = new Thread(Work) { IsBackground = true, Name = "BetterPalette icons", Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Sets `row.Icon` now if cached, otherwise when loaded. Call on the UI thread.</summary>
    public void Request(string parsingName, Row row)
    {
        if (cache.TryGetValue(parsingName, out var hit)) { if (hit != null) row.Icon = hit; return; }
        if (!waiting.TryGetValue(parsingName, out var rows)) waiting[parsingName] = rows = new List<Row>();
        rows.Add(row);
        if (pending.Add(parsingName)) queue.Add(parsingName);
    }

    private void Work()
    {
        foreach (var key in queue.GetConsumingEnumerable())
        {
            BitmapSource? image = null;
            try { image = Shell.Icon(key, px); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or ArgumentException) { }
            ui.BeginInvoke(DispatcherPriority.Background, () =>
            {
                cache[key] = image;
                pending.Remove(key);
                if (waiting.Remove(key, out var rows) && image != null)
                {
                    foreach (var r in rows) r.Icon = image;
                }
            });
        }
    }
}

/// <summary>"Copied to clipboard": a small toast near the bottom of the screen that never takes focus.</summary>
internal static class Hud
{
    private static Window? window;
    private static TextBlock? label;
    private static DispatcherTimer? timer;

    public static void Show(string text)
    {
        if (window == null)
        {
            label = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)), FontSize = 13, FontWeight = FontWeights.Medium, Margin = new Thickness(18, 8, 18, 9) };
            window = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                Topmost = true, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                Focusable = false, IsHitTestVisible = false,
                Content = new Border { Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x26, 0x26, 0x28)), CornerRadius = new CornerRadius(17), Child = label,
                                       BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1) },
            };
            window.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                var ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
                Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TRANSPARENT));
            };
        }
        label!.Text = text;
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var area = SystemParameters.WorkArea; // primary monitor, in DIPs
        window.Left = area.Left + (area.Width - content.DesiredSize.Width) / 2;
        window.Top = area.Bottom - content.DesiredSize.Height - 80;
        window.Show();
        timer?.Stop();
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
        timer.Tick += (_, _) => { timer.Stop(); window.Hide(); };
        timer.Start();
    }
}
