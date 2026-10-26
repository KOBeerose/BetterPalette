// Row models, the action type, the background icon loader and the HUD toast.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>One drawn row. Plain properties, change notification only for what changes after the row
/// is built (the lazily loaded icon, the Ctrl number hint): rows are rebuilt on every keystroke, so
/// they stay as small as possible.</summary>
public sealed class Row : INotifyPropertyChanged
{
    public static readonly FontFamily SymbolFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily EmojiFont = new("Segoe UI Emoji");

    public static readonly FontFamily TextFont = new("Segoe UI Variable Text, Segoe UI");

    public string Title { get; init; } = "";
    /// <summary>The title's font: the UI font, or (Search Fonts) the family itself.</summary>
    public FontFamily TitleFont { get; init; } = TextFont;
    public string Subtitle { get; init; } = "";
    public string Accessory { get; init; } = "";
    /// <summary>Drawn instead of an icon: a Segoe Fluent Icons code point, or an emoji.</summary>
    public string Glyph { get; init; } = "";
    public bool GlyphIsEmoji { get; init; }
    public string? Section { get; set; }
    /// <summary>Drawn as a two-half answer card (calculator, conversions, dates, time zones) instead of a row.</summary>
    public Answers.AnswerCard? Card { get; set; }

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

    /// <summary>The drawn title line (ResultsList), laid out once per width.</summary>
    public RowDrawCache? DrawCache { get; set; }

    /// <summary>Loads the icon the first time the row is drawn on screen (ResultsList), so only
    /// the visible rows ever ask the shell for an icon or decrypt a thumbnail.</summary>
    public Action<Row>? LazyIcon { get; init; }
    private bool iconRequested;
    public void RequestIcon()
    {
        if (iconRequested || LazyIcon == null) return;
        iconRequested = true;
        LazyIcon(this);
    }

    private string? numberHint;
    /// <summary>"1"…"9" while Ctrl is held: drawn as Ctrl + n keycaps in place of the accessory.</summary>
    public string? NumberHint
    {
        get => numberHint;
        set
        {
            if (numberHint == value) return;
            numberHint = value;
            PropertyChanged?.Invoke(this, NumberHintChanged);
            PropertyChanged?.Invoke(this, HintVisibilityChanged);
            PropertyChanged?.Invoke(this, AccessoryVisibilityChanged);
        }
    }

    private IReadOnlyList<string>? badges;
    /// <summary>Pills left of the accessory ("CPU 1.2%", "Mem 312 MB"), updated in place while the palette is open.</summary>
    public IReadOnlyList<string>? Badges
    {
        get => badges;
        set
        {
            if (badges == value || (badges != null && value != null && badges.SequenceEqual(value))) return;
            badges = value;
            PropertyChanged?.Invoke(this, BadgesChanged);
        }
    }

    public FontFamily GlyphFont => GlyphIsEmoji ? EmojiFont : SymbolFont;
    public double GlyphSize => GlyphIsEmoji ? 19 : 16;
    public Visibility SectionVisibility => Section is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility GlyphVisibility => icon is null ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>The subtitle shares the title's line, in grey, a little apart (Raycast 2).</summary>
    public string SubtitleSpaced => Subtitle.Length == 0 ? "" : "   " + Subtitle;
    public Visibility RowVisibility => Card is null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CardVisibility => Card is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HintVisibility => numberHint is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility AccessoryVisibility => numberHint is null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LeftLabelVisibility => string.IsNullOrEmpty(Card?.LeftLabel) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility RightLabelVisibility => string.IsNullOrEmpty(Card?.RightLabel) ? Visibility.Collapsed : Visibility.Visible;

    private static readonly PropertyChangedEventArgs IconChanged = new(nameof(Icon));
    private static readonly PropertyChangedEventArgs GlyphVisibilityChanged = new(nameof(GlyphVisibility));
    private static readonly PropertyChangedEventArgs NumberHintChanged = new(nameof(NumberHint));
    private static readonly PropertyChangedEventArgs HintVisibilityChanged = new(nameof(HintVisibility));
    private static readonly PropertyChangedEventArgs AccessoryVisibilityChanged = new(nameof(AccessoryVisibility));
    private static readonly PropertyChangedEventArgs BadgesChanged = new(nameof(Badges));
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>One "Information" line under the clipboard preview: label left, value right. A click copies the value, or
/// opens `Link` when there is one (an extension's Detail.Metadata.Link).</summary>
public sealed record InfoRow(string Label, string Value, string? Link = null)
{
    public bool IsLink => Link != null;
}

/// <summary>An action for the selection. `Shortcut` is written the Windows way ("↵", "Ctrl+↵",
/// "Shift+↵", "Ctrl+Shift+D") and works straight from the list as well as inside Ctrl+K.</summary>
public sealed record PaletteAction(string Title, string Shortcut, Action Run)
{
    /// <summary>One keycap per key: "Ctrl+Shift+D" → Ctrl, Shift, D.</summary>
    public IReadOnlyList<string> Keycaps => Shortcut.Length == 0 ? Array.Empty<string>() : Shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Drawn in red in Ctrl+K: set for an extension's Action.Style.Destructive, else decided by the title (DestructiveActions.cs).</summary>
    public bool? Danger { get; init; }
    public bool Destructive => Danger ?? DestructiveActions.Looks(Title);

    /// <summary>A header drawn above this action in Ctrl+K, where a group starts (ActionSections.cs); null for none.</summary>
    public string? Section { get; init; }
    public Visibility SectionVisibility => Section == null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Whether this key chord is the action's shortcut. Shift/Ctrl/Alt must match exactly.</summary>
    public bool Matches(Key key, ModifierKeys mods)
    {
        if (Shortcut.Length == 0) return false;
        var want = ModifierKeys.None;
        string? keyName = null;
        foreach (var part in Shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part)
            {
                case "Ctrl": want |= ModifierKeys.Control; break;
                case "Shift": want |= ModifierKeys.Shift; break;
                case "Alt": want |= ModifierKeys.Alt; break;
                case "Win": want |= ModifierKeys.Windows; break;
                default: keyName = part; break;
            }
        }
        if (keyName == null || mods != want) return false;
        return keyName switch
        {
            "↵" => key is Key.Enter,
            "Del" => key is Key.Delete,
            "⌫" => key is Key.Back,
            "Tab" => key is Key.Tab,
            "," => key is Key.OemComma,
            "[" => key is Key.OemOpenBrackets, // previous / next AI chat (US layout's keys; the same keys elsewhere)
            "]" => key is Key.OemCloseBrackets,
            _ when keyName.Length == 1 && char.IsAsciiLetter(keyName[0]) => key == Key.A + (char.ToUpperInvariant(keyName[0]) - 'A'),
            _ when keyName.Length == 1 && char.IsAsciiDigit(keyName[0]) => key == Key.D0 + (keyName[0] - '0') || key == Key.NumPad0 + (keyName[0] - '0'),
            _ => false,
        };
    }
}

/// <summary>Shell icons (IShellItemImageFactory) for apps and files, loaded on one STA thread and cached.</summary>
internal sealed class IconLoader : IDisposable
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
        if (queue.IsAddingCompleted) return;
        if (!waiting.TryGetValue(parsingName, out var rows)) waiting[parsingName] = rows = new List<Row>();
        rows.Add(row);
        if (pending.Add(parsingName)) queue.Add(parsingName);
    }

    /// <summary>Ends the loader thread (the palette makes a new loader when its size changes).</summary>
    public void Dispose() => queue.CompleteAdding();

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
        if (Settings.IsTestRun) return; // --selftest is headless: nothing appears on screen
        if (window == null)
        {
            label = new TextBlock { FontSize = 13, FontWeight = FontWeights.Medium, Margin = new Thickness(18, 8, 18, 9) };
            window = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                Topmost = true, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                Focusable = false, IsHitTestVisible = false,
                Content = new Border { CornerRadius = new CornerRadius(17), Child = label, BorderThickness = new Thickness(1) },
            };
            window.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                var ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
                Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TRANSPARENT));
            };
        }
        label!.Text = text;
        // In the palette's theme (PaletteTheme.cs): three frozen brushes, set each time it shows.
        var theme = PaletteTheme.Current;
        var content = (Border)window.Content;
        label.Foreground = theme.Text;
        content.Background = theme.HudFill;
        content.BorderBrush = theme.HudBorder;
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
