// The palette window and its controller: modes, keys, actions (mirrors macos/Sources/Palette.swift).
//
// The window is created once at startup and kept "shown but cloaked" (DWMWA_CLOAK), so the hotkey
// only uncloaks an already-rendered window: no WPF first-show cost, no open animation. Hiding uses
// PowerToys Command Palette's trick (cloak, SW_HIDE so Windows picks the next foreground window,
// then SW_SHOWNA while still cloaked): .examples/powertoys/src/modules/cmdpal/Microsoft.CmdPal.UI/MainWindow.xaml.cs:1109-1141.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public enum Mode { Root, Clipboard, Emoji }

internal static class ModeInfo
{
    public static string Id(this Mode m) => m switch { Mode.Clipboard => "clipboard", Mode.Emoji => "emoji", _ => "root" };
    public static string Command(this Mode m) => "cmd:" + m.Id();
    public static Mode? ForCommand(string action) => action switch { "cmd:clipboard" => Mode.Clipboard, "cmd:emoji" => Mode.Emoji, _ => null };

    public static string Placeholder(this Mode m) => m switch
    {
        Mode.Clipboard => "Search clipboard history…",
        Mode.Emoji => "Search emoji…",
        _ => "Search apps, settings, !bangs, math, 100 usd, 5 km to mi…",
    };

    public static string Title(this Mode m) => m switch { Mode.Clipboard => "Clipboard History", Mode.Emoji => "Emoji", _ => "BetterPalette" };
}

public sealed record RecentItem(int Kind, string Title, string Subtitle, string Action);

public partial class PaletteWindow : Window
{
    // Segoe Fluent Icons / MDL2 code points.
    private const string GlyphApp = "\uE71D", GlyphSetting = "\uE713", GlyphSearch = "\uE721", GlyphGlobe = "\uE774", GlyphCalc = "\uE8EF",
        GlyphConvert = "\uE8AB", GlyphCommand = "\uE756", GlyphLink = "\uE71B", GlyphClock = "\uE823", GlyphClipboard = "\uE77F",
        GlyphEmoji = "\uE76E", GlyphReload = "\uE72C", GlyphQuit = "\uE711", GlyphText = "\uE8A5", GlyphImage = "\uE91B",
        GlyphFile = "\uE8B7", GlyphColor = "\uE790";

    private IntPtr hwnd;
    private bool cloakWorks;
    private bool shown;
    private IntPtr previousForeground;
    private bool suppressText;

    public Mode Mode { get; private set; } = Mode.Root;
    private CoreIndex root;
    private CoreIndex emojiIndex = new();
    private List<Hit> emojiAll = new();
    private Dictionary<string, string> emojiNames = new();
    private List<Hit> hits = new();
    private List<Row> rows = new();
    private List<ClipItem> clips = new();
    private ClipKind? clipFilter;
    private readonly Dictionary<long, ClipItem> inlineClips = new();
    private readonly Dictionary<long, ImageSource> clipThumbs = new();
    private List<RecentItem> recents = new();
    private List<string> recentEmoji = new() { "👍", "❤️", "😂", "🙏", "✅" };
    private (string Date, Dictionary<string, double> Rates)? rates;
    private readonly Dictionary<string, int> loaded = new();
    private IconLoader? icons;
    private int reloadGeneration;

    private static string RecentsFile => Path.Combine(Settings.LocalDirectory, "recents.json");
    private static string RecentEmojiFile => Path.Combine(Settings.LocalDirectory, "recent-emoji.json");
    private static string FrecencyFile => Path.Combine(Settings.LocalDirectory, "frecency.tsv");

    public event Action? OpenSettingsRequested;
    public event Action? QuitRequested;

    public IReadOnlyDictionary<string, int> IndexSummary => loaded;
    public IReadOnlyList<Hit> CommandCatalog => root.Catalog;
    public CoreIndex RootIndex => root;
    public CoreIndex EmojiIndex => emojiIndex;
    public bool IsShown => shown;

    public PaletteWindow()
    {
        InitializeComponent();
        root = new CoreIndex();
        recents = ReadJson<List<RecentItem>>(RecentsFile) ?? new();
        recentEmoji = ReadJson<List<string>>(RecentEmojiFile) ?? recentEmoji;

        SourceInitialized += OnSourceInitialized;
        Deactivated += (_, _) => HidePalette();
        PreviewKeyDown += OnPreviewKeyDown;
        SearchBox.TextChanged += (_, _) => OnTextChanged();
        Results.PreviewMouseLeftButtonDown += OnResultsMouseDown;
        ActionList.PreviewMouseLeftButtonDown += OnActionsMouseDown;
        SearchRow.MouseLeftButtonDown += OnDragArea;
        Footer.MouseLeftButtonDown += OnDragArea;
        ClipboardHistory.Shared.Changed += () => { if (shown && Mode == Mode.Clipboard) Refresh(keepSelection: true); };
        Enter(Mode.Root);
    }

    // ---- Window ------------------------------------------------------------------------------

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        // A tool window: no taskbar button, not in Alt+Tab.
        var ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr((ex | Win32.WS_EX_TOOLWINDOW) & ~Win32.WS_EX_APPWINDOW));
        // Cloak before the first show, so creating the window never flashes it.
        cloakWorks = Dwm.Cloak(hwnd, true);
        ApplyBackdrop(Settings.Data.Translucency);
        icons = new IconLoader(Dispatcher, (int)Math.Round(24 * Win32.GetDpiForWindow(hwnd) / 96.0));
    }

    public void ApplyBackdrop(bool translucent)
    {
        if (hwnd == IntPtr.Zero) return;
        bool on = Dwm.Apply(hwnd, translucent ? Dwm.Backdrop.Acrylic : Dwm.Backdrop.None);
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
        {
            target.BackgroundColor = on ? Colors.Transparent : Color.FromRgb(0x1C, 0x1C, 0x1E);
        }
        // With acrylic behind, a translucent tint keeps text contrast; without it, solid dark.
        Root.Background = new SolidColorBrush(on ? Color.FromArgb(0xB8, 0x1C, 0x1C, 0x1E) : Color.FromRgb(0x1C, 0x1C, 0x1E));
    }

    /// <summary>Called once at startup: maps the window (cloaked) so WPF renders it before the first hotkey.</summary>
    public void Prewarm()
    {
        Show();
        HideWindowCore();
    }

    /// <summary>The main hotkey. Pressed again on an empty root search it opens Clipboard History,
    /// so Ctrl+Space Ctrl+Space reaches the clipboard. Pressed again after that, it closes.</summary>
    public void PrimaryHotkey()
    {
        if (!shown) { ShowPalette(Mode.Root); return; }
        if (Mode == Mode.Root && Query.Length == 0 && Settings.Data.ClipboardHistory) { Enter(Mode.Clipboard); return; }
        HidePalette();
    }

    public void Toggle(Mode requested)
    {
        if (shown && Mode == requested) HidePalette(); else ShowPalette(requested);
    }

    public void ShowPalette(Mode requested = Mode.Root)
    {
        if (!shown || Mode != requested) Enter(requested);
        var fg = Win32.GetForegroundWindow();
        if (fg != hwnd && fg != IntPtr.Zero) previousForeground = fg;
        Position();
        if (cloakWorks) Dwm.Cloak(hwnd, false); else Show();
        Win32.ForceForeground(hwnd);
        Activate();
        shown = true;
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        SearchBox.SelectAll();
    }

    public void HidePalette()
    {
        CloseActions();
        if (!shown) return;
        shown = false;
        HideWindowCore();
    }

    private void HideWindowCore()
    {
        if (cloakWorks)
        {
            Dwm.Cloak(hwnd, true);
            Win32.ShowWindow(hwnd, Win32.SW_HIDE);   // the OS hands the foreground to the right window
            Win32.ShowWindow(hwnd, Win32.SW_SHOWNA); // mapped again, still cloaked: next show is instant
        }
        else
        {
            Hide();
        }
    }

    /// <summary>Spotlight's spot on the monitor under the mouse: centred, top edge a fifth of the way
    /// down; or where the user dragged it (fractions of the work area, measured like the Mac).</summary>
    private void Position()
    {
        Win32.GetCursorPos(out var pt);
        var info = new Win32.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32.MONITORINFO>() };
        Win32.GetMonitorInfo(Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST), ref info);
        var work = info.rcWork;
        // Move onto that monitor first so WPF adopts its DPI (and resizes), then measure in pixels.
        Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, work.Left, work.Top, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        Win32.GetWindowRect(hwnd, out var r);
        double centerX = work.Left + work.Width / 2.0;
        double top = work.Top + work.Height * 0.2;
        if (Settings.Data.PalettePosition is { Count: 2 } p)
        {
            centerX = work.Left + work.Width * p[0];
            top = work.Bottom - work.Height * p[1];
        }
        int x = (int)Math.Clamp(centerX - r.Width / 2.0, work.Left, Math.Max(work.Left, work.Right - r.Width));
        int y = (int)Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - r.Height));
        Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, x, y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    private void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && IsInside(d, SearchBox)) return;
        try { DragMove(); } catch (InvalidOperationException) { return; }
        // Remember the spot, relative to that monitor's work area.
        Win32.GetWindowRect(hwnd, out var r);
        var info = new Win32.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32.MONITORINFO>() };
        Win32.GetMonitorInfo(Win32.MonitorFromPoint(new Win32.POINT { X = r.Left + r.Width / 2, Y = r.Top }, Win32.MONITOR_DEFAULTTONEAREST), ref info);
        var w = info.rcWork;
        if (w.Width <= 0 || w.Height <= 0) return;
        var next = Settings.Data.Clone();
        next.PalettePosition = new() { (r.Left + r.Width / 2.0 - w.Left) / w.Width, (w.Bottom - r.Top) / (double)w.Height };
        Settings.Update(next);
    }

    public void ResetPosition()
    {
        var next = Settings.Data.Clone();
        next.PalettePosition = null;
        Settings.Update(next);
    }

    private static bool IsInside(DependencyObject? d, DependencyObject ancestor)
    {
        while (d != null)
        {
            if (d == ancestor) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    // ---- Indexes -----------------------------------------------------------------------------

    /// <summary>Rebuilds the root index on a background STA thread (shell COM), then swaps it in.</summary>
    public void ReloadIndexes(Action<IReadOnlyDictionary<string, int>>? done = null)
    {
        var s = Settings.Data.Clone();
        bool needEmoji = emojiAll.Count == 0;
        int generation = ++reloadGeneration;
        var thread = new Thread(() =>
        {
            var counts = new Dictionary<string, int>();
            var index = new CoreIndex();
            var sw = Stopwatch.StartNew();
            counts["apps"] = Providers.Apps(index);
            if (s.SystemSettings) counts["settings"] = Providers.WindowsSettings(index);
            if (s.Bangs) counts["bangs"] = Providers.Bangs(index);
            Providers.Commands(index, s);
            index.FinishLoading();
            index.SetDefaultCurrency(s.DefaultCurrency);
            index.Frecency = File.Exists(FrecencyFile) ? File.ReadAllText(FrecencyFile) : "";
            index.SetAliases(s.Aliases);
            CoreIndex? emoji = null;
            List<Hit>? emojiList = null;
            if (needEmoji)
            {
                emoji = new CoreIndex();
                emojiList = Providers.Emoji(emoji);
                emoji.FinishLoading();
                counts["emoji"] = emojiList.Count;
            }
            counts["ms"] = (int)sw.ElapsedMilliseconds;
            Dispatcher.BeginInvoke(() =>
            {
                if (generation != reloadGeneration) return; // a newer reload is on its way
                if (rates is { } r) index.SetRates("EUR", r.Date, r.Rates);
                root = index;
                if (emoji != null && emojiList != null)
                {
                    emojiIndex = emoji;
                    emojiAll = emojiList;
                    emojiNames = emojiList.GroupBy(h => h.Title).ToDictionary(g => g.Key, g => g.First().Subtitle);
                }
                foreach (var (k, v) in counts) loaded[k] = v;
                if (!loaded.ContainsKey("emoji")) loaded["emoji"] = emojiAll.Count;
                if (shown) Refresh();
                done?.Invoke(loaded);
            });
        })
        { IsBackground = true, Name = "BetterPalette index" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public void ApplyAliases() => root.SetAliases(Settings.Data.Aliases);

    public void SetRates(string date, Dictionary<string, double> newRates)
    {
        rates = (date, newRates);
        root.SetRates("EUR", date, newRates);
        if (shown) Refresh();
    }

    public void SetDefaultCurrency(string code)
    {
        root.SetDefaultCurrency(code);
        if (shown) Refresh();
    }

    // ---- Modes and query ---------------------------------------------------------------------

    private string Query => SearchBox.Text;

    private void SetQuery(string text)
    {
        suppressText = true;
        SearchBox.Text = text;
        SearchBox.CaretIndex = text.Length;
        suppressText = false;
        Placeholder.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Enter(Mode next)
    {
        Mode = next;
        SetQuery("");
        Placeholder.Text = next.Placeholder();
        ModeChipText.Text = next.Title();
        ModeChip.Visibility = next == Mode.Root ? Visibility.Collapsed : Visibility.Visible;
        clipFilter = null;
        CloseActions();
        bool split = next == Mode.Clipboard;
        ListColumn.Width = split ? new GridLength(42, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
        DetailColumn.Width = split ? new GridLength(58, GridUnitType.Star) : new GridLength(0);
        Detail.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private void OnTextChanged()
    {
        Placeholder.Visibility = Query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (suppressText) return;
        if (Mode == Mode.Root && KeywordJump(Query) is { } jump)
        {
            Enter(jump.Mode);
            SetQuery(jump.Remainder);
            Refresh();
            return;
        }
        Refresh();
    }

    /// <summary>"cb cats" → (Clipboard, "cats"): a mode keyword followed by a space.</summary>
    private (Mode Mode, string Remainder)? KeywordJump(string text)
    {
        int space = text.IndexOf(' ');
        if (space <= 0) return null;
        var target = ModeForKeyword(text[..space].ToLowerInvariant());
        return target is { } m ? (m, text[(space + 1)..]) : null;
    }

    private static Mode? ModeForKeyword(string word)
    {
        var keywords = Settings.Data.Keywords;
        foreach (var m in new[] { Mode.Clipboard, Mode.Emoji })
        {
            if (m == Mode.Clipboard && !Settings.Data.ClipboardHistory) continue;
            if (keywords.TryGetValue(m.Id(), out var words) && words.Any(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase))) return m;
        }
        return null;
    }

    private void Refresh(bool keepSelection = false)
    {
        int keep = Results.SelectedIndex;
        switch (Mode)
        {
            case Mode.Root: RefreshRoot(); break;
            case Mode.Clipboard: RefreshClipboard(); break;
            case Mode.Emoji: RefreshEmoji(); break;
        }
        Results.ItemsSource = rows;
        Select(keepSelection ? Math.Min(Math.Max(keep, 0), Math.Max(rows.Count - 1, 0)) : 0);
        SelectionChanged();
    }

    private void RefreshEmoji()
    {
        if (Query.Trim().Length == 0)
        {
            var recent = recentEmoji.Select(e => new Hit(Kind.Emoji, e, emojiNames.GetValueOrDefault(e, ""), "emoji:" + e) { Detail = "Recent" });
            hits = recent.Concat(emojiAll.Where(h => !recentEmoji.Contains(h.Title))).ToList();
        }
        else
        {
            hits = emojiIndex.Query(Query, 200).Where(h => h.Kind == Kind.Emoji).ToList();
        }
        rows = new List<Row>(hits.Count);
        string? last = null;
        foreach (var h in hits)
        {
            var section = Query.Trim().Length == 0 ? (h.Detail ?? "All Emoji") : null;
            rows.Add(new Row { Title = Capitalized(h.Subtitle), Glyph = h.Title, GlyphIsEmoji = true, Section = section != last ? section : null });
            last = section;
        }
    }

    private void RefreshRoot()
    {
        var s = Settings.Data;
        if (Query.Trim().Length == 0)
        {
            hits = GlanceHits();
            rows = new List<Row>(hits.Count);
            string? last = null;
            foreach (var hit in hits)
            {
                var section = hit.Kind == Kind.Glance ? "Today" : hit.Detail ?? "";
                var row = RowFor(hit, section != last ? section : null);
                last = section;
                rows.Add(row);
            }
            return;
        }
        var found = root.Query(Query);
        var preview = KeywordPreview(Query);
        if (preview.Count > 0)
        {
            found.RemoveAll(f => preview.Any(p => p.Action == f.Action));
            found.InsertRange(0, preview);
        }
        // Quicklinks: "<keyword> <text>" becomes a search on that site.
        var parts = Query.Split(' ', 2);
        if (parts.Length == 2 && parts[1].Length > 0 && s.Quicklinks.FirstOrDefault(q => string.Equals(q.Keyword, parts[0], StringComparison.OrdinalIgnoreCase)) is { } link)
        {
            found.Insert(0, new Hit(Kind.Quicklink, $"{link.Name}: {parts[1]}", "Quicklink", link.Url.Replace("{argument}", Uri.EscapeDataString(parts[1]))));
        }
        // A command and a settings page with the same name: the command is what you meant.
        for (int i = 0; i < found.Count; i++)
        {
            if (found[i].Kind != Kind.System) continue;
            int j = found.FindIndex(h => h.Kind == Kind.Setting && h.Title == found[i].Title);
            if (j >= 0 && j < i) (found[i], found[j]) = (found[j], found[i]);
        }
        hits = found.Select(h => h.Kind == Kind.Web ? h with { Subtitle = s.SearchEngineLabel, Action = s.SearchUrl(Query.Trim()) } : h).ToList();
        rows = new List<Row>(hits.Count);
        for (int i = 0; i < hits.Count; i++)
        {
            string? section = null;
            if (preview.Count > 0 && i == 0) section = preview[0].Detail;
            if (preview.Count > 0 && i == preview.Count) section = "Results";
            rows.Add(RowFor(hits[i], section));
        }
    }

    /// <summary>Typing a keyword alone ("cb", "clip", "e") previews that feature: an entry row saying how
    /// to jump in, plus its first few options, so the sub-options are one ↓ away.</summary>
    private List<Hit> KeywordPreview(string text)
    {
        var word = text.Trim().ToLowerInvariant();
        var s = Settings.Data;
        if (s.Quicklinks.FirstOrDefault(q => string.Equals(q.Keyword, word, StringComparison.OrdinalIgnoreCase)) is { } link)
        {
            return new() { new Hit(Kind.Quicklink, link.Name, "type a space, then your search", "hint:quicklink") { Detail = "Quicklink" } };
        }
        if (ModeForKeyword(word) is not { } target) return new();
        var output = new List<Hit> { new(Kind.Command, target.Title(), "Space or Tab to search", target.Command()) { Detail = target.Title() } };
        if (word.Length < 2) return output; // single letters are too common to hijack the list
        if (target == Mode.Clipboard)
        {
            foreach (var c in ClipboardHistory.Shared.Items(limit: 5))
            {
                inlineClips[c.Id] = c;
                output.Add(new Hit(Kind.Clipboard, ClipTitle(c), Relative(c.Created), "clip:" + c.Id) { Detail = target.Title() });
            }
        }
        else if (target == Mode.Emoji)
        {
            foreach (var e in recentEmoji.Take(5)) output.Add(new Hit(Kind.Emoji, e, emojiNames.GetValueOrDefault(e, ""), "emoji:" + e) { Detail = target.Title() });
        }
        return output;
    }

    private List<Hit> GlanceHits()
    {
        var now = DateTime.Now;
        var day = now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        var time = now.ToString("t", CultureInfo.CurrentCulture);
        var output = new List<Hit> { new(Kind.Glance, $"{day} · {time}", $"Week {ISOWeek.GetWeekOfYear(now)}", $"copy:{day}, {time}") };
        foreach (var r in recents.Take(6)) output.Add(new Hit((Kind)r.Kind, r.Title, r.Subtitle, r.Action) { Detail = "Recent" });
        var commands = new List<(string, string)> { ("Search Emoji", "cmd:emoji"), ("BetterPalette Settings", "cmd:settings") };
        if (Settings.Data.ClipboardHistory) commands.Insert(0, ("Clipboard History", "cmd:clipboard"));
        foreach (var (title, action) in commands)
        {
            if (!recents.Take(6).Any(r => r.Action == action)) output.Add(new Hit(Kind.Command, title, "", action) { Detail = "Commands" });
        }
        return output;
    }

    private Row RowFor(Hit hit, string? section)
    {
        if (hit.Kind == Kind.Clipboard && long.TryParse(hit.Action.AsSpan(5), out var id) && inlineClips.TryGetValue(id, out var c))
        {
            return ClipRow(c, section);
        }
        if (hit.Kind == Kind.Emoji)
        {
            return new Row { Title = Capitalized(hit.Subtitle), Accessory = "Emoji", Glyph = hit.Title, GlyphIsEmoji = true, Section = section };
        }
        string accessory = hit.Kind switch
        {
            Kind.App => "Application",
            Kind.Setting => "Settings",
            Kind.Command => ModeInfo.ForCommand(hit.Action) != null ? "Tab to open" : "Command",
            Kind.Bang => "Bang",
            Kind.Quicklink => "Quicklink",
            Kind.Calc => "Calculator",
            Kind.Convert => "Convert",
            Kind.Url => "Open URL",
            Kind.Web => "Web Search",
            Kind.System => "System",
            _ => "",
        };
        var row = new Row
        {
            Title = hit.Title,
            Subtitle = hit.Kind == Kind.App ? "" : hit.Subtitle,
            Accessory = accessory,
            Glyph = GlyphFor(hit),
            Section = section,
        };
        if (hit.Kind == Kind.App) icons?.Request(hit.Action, row);
        return row;
    }

    private static string GlyphFor(Hit hit) => hit.Kind switch
    {
        Kind.App => GlyphApp,
        Kind.Setting => GlyphSetting,
        Kind.Bang or Kind.Web => GlyphSearch,
        Kind.Url => GlyphGlobe,
        Kind.Calc => GlyphCalc,
        Kind.Convert => GlyphConvert,
        Kind.Quicklink => GlyphLink,
        Kind.Glance => GlyphClock,
        Kind.System => SystemCommands.All.FirstOrDefault(c => "sys:" + c.Id == hit.Action)?.Glyph ?? GlyphCommand,
        Kind.Command => hit.Action switch
        {
            "cmd:clipboard" => GlyphClipboard,
            "cmd:emoji" => GlyphEmoji,
            "cmd:settings" => GlyphSetting,
            "cmd:reload" => GlyphReload,
            "cmd:quit" => GlyphQuit,
            _ => GlyphCommand,
        },
        _ => GlyphCommand,
    };

    // ---- Clipboard mode --------------------------------------------------------------------

    private void RefreshClipboard()
    {
        clips = ClipboardHistory.Shared.Items(Query, clipFilter);
        rows = new List<Row>(clips.Count);
        string? last = null;
        var today = DateTime.Now.Date;
        foreach (var c in clips)
        {
            var local = c.Created.ToLocalTime().Date;
            var section = c.Pinned ? "Pinned" : local == today ? "Today" : local == today.AddDays(-1) ? "Yesterday" : "Earlier";
            rows.Add(ClipRow(c, section != last ? section : null, rows.Count < 40));
            last = section;
        }
        hits = new();
        if (rows.Count == 0)
        {
            var empty = Query.Length == 0 && clipFilter == null
                ? (ClipboardHistory.Shared.IsRunning ? "Nothing copied yet" : "Clipboard history is off (Settings → Clipboard)")
                : "No matches";
            rows.Add(new Row { Title = empty, Glyph = GlyphClipboard });
        }
    }

    private Row ClipRow(ClipItem c, string? section, bool thumbnail = true)
    {
        var row = new Row
        {
            Title = ClipTitle(c),
            Accessory = Relative(c.Created),
            Glyph = c.Kind switch { ClipKind.Link => GlyphLink, ClipKind.Image => GlyphImage, ClipKind.File => GlyphFile, ClipKind.Color => GlyphColor, _ => GlyphText },
            Section = section,
        };
        if (c.Kind == ClipKind.Color && ParseColor(c.Text) is { } color) row.Icon = Swatch(color, 24);
        else if (c.Kind == ClipKind.Image && thumbnail) RequestThumb(c, row);
        else if (c.Kind == ClipKind.File) icons?.Request(c.Text.Split('\n')[0], row);
        return row;
    }

    private void RequestThumb(ClipItem c, Row row)
    {
        if (clipThumbs.TryGetValue(c.Id, out var cached)) { row.Icon = cached; return; }
        int px = 48;
        Task.Run(() =>
        {
            var png = ClipboardHistory.Shared.Image(c.Id);
            if (png == null) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new MemoryStream(png);
            bmp.DecodePixelWidth = px;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return (ImageSource)bmp;
        }).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is { } img) { clipThumbs[c.Id] = img; row.Icon = img; }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static string ClipTitle(ClipItem c) => c.Kind switch
    {
        ClipKind.Image => c.Text,
        ClipKind.File => string.Join(", ", c.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFileName)),
        _ => Truncate(c.Text.Trim().Split('\n', 2)[0].TrimEnd('\r'), 160),
    };

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];

    private static string Relative(DateTime utc)
    {
        var s = (DateTime.UtcNow - utc).TotalSeconds;
        if (s < 60) return "now";
        if (s < 3600) return $"{(int)(s / 60)}m";
        if (s < 86400) return $"{(int)(s / 3600)}h";
        return utc.ToLocalTime().ToString("MMM d", CultureInfo.CurrentCulture);
    }

    private static Color? ParseColor(string text)
    {
        var t = text.Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t.Select(ch => $"{ch}{ch}"));
        if (t.Length != 6 || !int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    private static ImageSource Swatch(Color color, double size)
    {
        var drawing = new GeometryDrawing(new SolidColorBrush(color), null, new RectangleGeometry(new Rect(size * 0.12, size * 0.12, size * 0.76, size * 0.76), size * 0.2, size * 0.2));
        var image = new DrawingImage(new DrawingGroup { Children = { new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, size, size))), drawing } });
        image.Freeze();
        return image;
    }

    // ---- Selection and detail ----------------------------------------------------------------

    private Hit? SelectedHit => Mode == Mode.Clipboard ? null : (Results.SelectedIndex >= 0 && Results.SelectedIndex < hits.Count ? hits[Results.SelectedIndex] : null);

    private ClipItem? SelectedClip
    {
        get
        {
            if (Mode == Mode.Clipboard) return Results.SelectedIndex >= 0 && Results.SelectedIndex < clips.Count ? clips[Results.SelectedIndex] : null;
            if (SelectedHit is { Kind: Kind.Clipboard } hit && long.TryParse(hit.Action.AsSpan(5), out var id)) return inlineClips.GetValueOrDefault(id);
            return null;
        }
    }

    private void Select(int index)
    {
        if (rows.Count == 0) { Results.SelectedIndex = -1; return; }
        index = Math.Clamp(index, 0, rows.Count - 1);
        Results.SelectedIndex = index;
        Results.ScrollIntoView(rows[index]);
    }

    private void Move(int delta)
    {
        if (rows.Count == 0) return;
        Select(Results.SelectedIndex + delta);
        SelectionChanged();
    }

    private void SelectionChanged()
    {
        if (Mode == Mode.Clipboard) ShowClipDetail(SelectedClip);
        UpdateFooter();
    }

    private void ShowClipDetail(ClipItem? c)
    {
        DetailImage.Source = null;
        DetailMeta.Inlines.Clear();
        if (c == null)
        {
            DetailText.Text = clips.Count == 0
                ? "Copy anything and it shows up here.\n\n↵ paste · Ctrl+↵ copy · Shift+↵ paste as plain text\nCtrl+P pin · Ctrl+D delete · Tab filter by type\n\nPassword-manager and excluded copies are never recorded."
                : "";
            DetailText.Visibility = Visibility.Visible;
            DetailSeparator.Visibility = Visibility.Collapsed;
            return;
        }
        var meta = new List<(string, string)> { ("Application", c.AppName.Length == 0 ? "Unknown" : c.AppName), ("Type", c.Kind.ToString()) };
        switch (c.Kind)
        {
            case ClipKind.Image: meta.Add(("Dimensions", $"{c.Width} × {c.Height}")); break;
            case ClipKind.File: meta.Add(("Files", c.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ToString(CultureInfo.CurrentCulture))); break;
            default:
                int words = c.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                meta.Add(("Characters", $"{c.Text.Length:N0} · {words:N0} words"));
                break;
        }
        meta.Add(("Copied", c.Created.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        if (c.Pinned) meta.Add(("Pinned", "Yes"));
        for (int i = 0; i < meta.Count; i++)
        {
            DetailMeta.Inlines.Add(new Run(meta[i].Item1 + "  ") { Foreground = (Brush)FindResource("Secondary"), FontWeight = FontWeights.Medium });
            DetailMeta.Inlines.Add(new Run(meta[i].Item2));
            if (i < meta.Count - 1) DetailMeta.Inlines.Add(new LineBreak());
        }
        DetailSeparator.Visibility = Visibility.Visible;
        if (c.Kind == ClipKind.Image)
        {
            DetailText.Visibility = Visibility.Collapsed;
            var png = ClipboardHistory.Shared.Image(c.Id);
            if (png != null)
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.StreamSource = new MemoryStream(png);
                    bmp.DecodePixelWidth = Math.Min(c.Width, 900);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    DetailImage.Source = bmp;
                }
                catch (Exception e) when (e is NotSupportedException or FileFormatException) { }
            }
        }
        else if (c.Kind == ClipKind.Color && ParseColor(c.Text) is { } color)
        {
            DetailText.Visibility = Visibility.Collapsed;
            DetailImage.Source = Swatch(color, 200);
        }
        else
        {
            DetailText.Visibility = Visibility.Visible;
            DetailText.Text = Truncate(c.Text, 20_000);
            DetailText.ScrollToHome();
        }
    }

    private void UpdateFooter()
    {
        var primary = Actions().FirstOrDefault()?.Title ?? "";
        FooterLeft.Text = Mode switch
        {
            Mode.Clipboard => $"Clipboard · {clipFilter?.ToString() ?? "All"}  (Tab to filter)",
            Mode.Emoji => "Emoji",
            _ => Query.Length == 0
                ? $"{Settings.Data.Hotkey} again: Clipboard  ·  {string.Join(" / ", Settings.Data.Keywords.Values.Select(v => v.FirstOrDefault()).Where(v => v != null))} + space: jump in"
                : "BetterPalette",
        };
        FooterRight.Text = primary.Length == 0 ? "Ctrl+K Actions" : $"↵ {Truncate(primary, 40)}    Ctrl+K Actions";
    }

    // ---- Actions -----------------------------------------------------------------------------

    /// <summary>Actions for the selection. Index 0 runs on ↵, 1 on Ctrl+↵, 2 on Shift+↵.</summary>
    private List<PaletteAction> Actions()
    {
        if (Mode == Mode.Clipboard || SelectedHit?.Kind == Kind.Clipboard)
        {
            if (SelectedClip is not { } c) return new();
            return new()
            {
                new("Paste", "↵", () => PasteClip(c, plain: false)),
                new("Copy to Clipboard", "Ctrl+↵", () => { ClipboardHistory.Shared.Copy(c); HidePalette(); Hud.Show("Copied to clipboard"); }),
                new("Paste as Plain Text", "Shift+↵", () => PasteClip(c, plain: true)),
                new(c.Pinned ? "Unpin" : "Pin", "Ctrl+P", () => { ClipboardHistory.Shared.SetPinned(c.Id, !c.Pinned); Refresh(keepSelection: true); }),
                new("Delete", "Ctrl+D", () => { ClipboardHistory.Shared.Delete(c.Id); clipThumbs.Remove(c.Id); Refresh(keepSelection: true); }),
                new("Delete All Unpinned", "Ctrl+Shift+D", () => { ClipboardHistory.Shared.ClearUnpinned(); Refresh(); }),
            };
        }
        if (SelectedHit is not { } hit) return new();
        switch (hit.Kind)
        {
            case Kind.App:
                if (hit.Action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return new()
                    {
                        new("Open", "↵", () => Open(hit)),
                        new("Copy App ID", "Ctrl+↵", () => Copy(hit.Action[Providers.AppsFolderPrefix.Length..])),
                    };
                }
                return new()
                {
                    new("Open", "↵", () => Open(hit)),
                    new("Show in Explorer", "Ctrl+↵", () => { HidePalette(); ShowInExplorer(hit.Action); }),
                    new("Copy Path", "Shift+↵", () => Copy(hit.Action)),
                    new("Run as Administrator", "", () => Open(hit, admin: true)),
                };
            case Kind.Calc or Kind.Convert or Kind.Glance:
                var value = hit.Action.StartsWith("copy:", StringComparison.Ordinal) ? hit.Action[5..] : hit.Title;
                return new() { new($"Copy {value}", "↵", () => Copy(value)), new($"Paste {value}", "Ctrl+↵", () => PasteText(value)) };
            case Kind.Emoji:
                return new()
                {
                    new($"Paste {hit.Title}", "↵", () => { RememberEmoji(hit.Title); PasteText(hit.Title); }),
                    new($"Copy {hit.Title}", "Ctrl+↵", () => { RememberEmoji(hit.Title); Copy(hit.Title); }),
                };
            case Kind.Setting:
                return new() { new("Open", "↵", () => Open(hit)), new("Copy Command", "Ctrl+↵", () => Copy(hit.Action["setting:".Length..])) };
            case Kind.Url or Kind.Web or Kind.Bang or Kind.Quicklink:
                if (!hit.Action.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return new() { new("Open", "↵", () => Open(hit)) };
                return new() { new("Open in Browser", "↵", () => Open(hit)), new("Copy URL", "Ctrl+↵", () => Copy(hit.Action)) };
            default:
                return new() { new("Run", "↵", () => Open(hit)) };
        }
    }

    private void RunAction(int index)
    {
        var list = Actions();
        if (index >= 0 && index < list.Count) list[index].Run();
    }

    private void RunNamed(params string[] titles) => Actions().FirstOrDefault(a => titles.Contains(a.Title))?.Run();

    private void Open(Hit hit, bool admin = false)
    {
        if (hit.Kind != Kind.Glance) Remember(hit);
        var action = hit.Action;
        if (action.StartsWith("bang:", StringComparison.Ordinal)) { SetQuery("!" + action[5..] + " "); Refresh(); return; }
        if (action == "hint:quicklink") { SetQuery(Query.Trim() + " "); Refresh(); return; }
        if (action.StartsWith("quicklink:", StringComparison.Ordinal))
        {
            var link = Settings.Data.Quicklinks.FirstOrDefault(q => "quicklink:" + q.Id == action);
            if (link != null) { SetQuery(link.Keyword + " "); Refresh(); }
            return;
        }
        if (ModeInfo.ForCommand(action) is { } target) { Enter(target); return; }
        if (action.StartsWith("copy:", StringComparison.Ordinal)) { Copy(action[5..]); return; }
        if (action.StartsWith("cmd:", StringComparison.Ordinal))
        {
            switch (action)
            {
                case "cmd:settings": HidePalette(); OpenSettingsRequested?.Invoke(); break;
                case "cmd:reload": ReloadIndexes(c => Hud.Show($"Reloaded: {c.GetValueOrDefault("apps")} apps")); break;
                case "cmd:quit": QuitRequested?.Invoke(); break;
            }
            return;
        }
        RecordChoice(action);
        HidePalette();
        if (action.StartsWith("sys:", StringComparison.Ordinal))
        {
            if (SystemCommands.Run(action[4..]) is { } message) Hud.Show(message);
            return;
        }
        Launch(hit, admin);
    }

    private void RecordChoice(string action)
    {
        if (Query.Trim().Length > 0) root.RecordChoice(Query, action); else root.RecordLaunch(action);
        try { File.WriteAllText(FrecencyFile, root.Frecency); } catch (IOException) { }
    }

    private static void Launch(Hit hit, bool admin)
    {
        try
        {
            switch (hit.Kind)
            {
                case Kind.App when hit.Action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase):
                    Process.Start(new ProcessStartInfo("explorer.exe", hit.Action) { UseShellExecute = true })?.Dispose();
                    break;
                case Kind.App:
                    var start = new ProcessStartInfo(hit.Action) { UseShellExecute = true, Verb = admin ? "runas" : "" };
                    if (hit.Action.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) start.WorkingDirectory = Path.GetDirectoryName(hit.Action) ?? "";
                    Process.Start(start)?.Dispose();
                    break;
                case Kind.Setting:
                    Providers.OpenSetting(hit.Action["setting:".Length..]);
                    break;
                default:
                    // Only web links: a bang database entry must never be able to launch a program.
                    if (Uri.TryCreate(hit.Action, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    {
                        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
                    }
                    break;
            }
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            if (e.NativeErrorCode != 1223) Hud.Show($"Couldn't open {hit.Title}: {e.Message}"); // 1223: the user cancelled UAC
        }
    }

    private static void ShowInExplorer(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { Hud.Show(e.Message); }
    }

    private void Remember(Hit hit)
    {
        if (hit.Kind is not (Kind.App or Kind.Setting or Kind.Command or Kind.Window or Kind.Quicklink or Kind.System)) return;
        if (hit.Action.StartsWith("hint:", StringComparison.Ordinal)) return;
        recents.RemoveAll(r => r.Action == hit.Action);
        recents.Insert(0, new RecentItem((int)hit.Kind, hit.Title, hit.Subtitle, hit.Action));
        if (recents.Count > 12) recents.RemoveRange(12, recents.Count - 12);
        WriteJson(RecentsFile, recents);
    }

    private void RememberEmoji(string e)
    {
        recentEmoji.Remove(e);
        recentEmoji.Insert(0, e);
        if (recentEmoji.Count > 16) recentEmoji.RemoveRange(16, recentEmoji.Count - 16);
        WriteJson(RecentEmojiFile, recentEmoji);
    }

    private void Copy(string text, string label = "Copied to clipboard")
    {
        ClipboardHistory.CopyText(text);
        HidePalette();
        Hud.Show(label);
    }

    private void PasteText(string text)
    {
        ClipboardHistory.CopyText(text);
        HidePalette();
        Paste.Into(previousForeground, Dispatcher);
    }

    private void PasteClip(ClipItem c, bool plain)
    {
        ClipboardHistory.Shared.Copy(c, plainText: plain);
        HidePalette();
        Paste.Into(previousForeground, Dispatcher);
    }

    /// <summary>Runs a root command straight from a tray menu item.</summary>
    public void Run(string action)
    {
        var hit = root.Catalog.FirstOrDefault(h => h.Action == action);
        if (hit != null) Open(hit);
    }

    // ---- Action panel ------------------------------------------------------------------------

    private bool ActionsOpen => ActionPanel.Visibility == Visibility.Visible;

    private void OpenActions()
    {
        var list = Actions();
        if (list.Count == 0) return;
        ActionList.ItemsSource = list;
        ActionList.SelectedIndex = 0;
        ActionPanel.Visibility = Visibility.Visible;
    }

    private void CloseActions() => ActionPanel.Visibility = Visibility.Collapsed;

    private void RunActionFromPanel(int i)
    {
        var list = ActionList.ItemsSource as List<PaletteAction>;
        CloseActions();
        if (list != null && i >= 0 && i < list.Count) list[i].Run();
    }

    // ---- Mouse -------------------------------------------------------------------------------

    private void OnResultsMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Results, (DependencyObject)e.OriginalSource) is not ListBoxItem item) return;
        int index = Results.ItemContainerGenerator.IndexFromContainer(item);
        if (index < 0) return;
        e.Handled = true; // keep keyboard focus in the search field
        CloseActions();
        Results.SelectedIndex = index;
        SelectionChanged();
        if (e.ClickCount >= 2) RunAction(0);
    }

    private void OnActionsMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ActionList, (DependencyObject)e.OriginalSource) is not ListBoxItem item) return;
        e.Handled = true;
        RunActionFromPanel(ActionList.ItemContainerGenerator.IndexFromContainer(item));
    }

    // ---- Keys --------------------------------------------------------------------------------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt | ModifierKeys.Windows);
        e.Handled = HandleKey(key, mods);
    }

    private bool HandleKey(Key key, ModifierKeys mods)
    {
        if (ActionsOpen)
        {
            switch (key)
            {
                case Key.Down: ActionList.SelectedIndex = Math.Min(ActionList.SelectedIndex + 1, ActionList.Items.Count - 1); break;
                case Key.Up: ActionList.SelectedIndex = Math.Max(ActionList.SelectedIndex - 1, 0); break;
                case Key.Enter: RunActionFromPanel(ActionList.SelectedIndex); break;
                case Key.Escape: CloseActions(); break;
                case Key.K when mods == ModifierKeys.Control: CloseActions(); break;
                case Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt: return false;
            }
            if (ActionList.SelectedItem != null) ActionList.ScrollIntoView(ActionList.SelectedItem);
            return true;
        }

        switch (key)
        {
            case Key.Escape:
                if (Query.Length > 0) { SetQuery(""); Refresh(); }
                else if (Mode != Mode.Root) Enter(Mode.Root);
                else HidePalette();
                return true;
            case Key.Down when mods == ModifierKeys.None: Move(1); return true;
            case Key.Up when mods == ModifierKeys.None: Move(-1); return true;
            case Key.PageDown when mods == ModifierKeys.None: Move(8); return true;
            case Key.PageUp when mods == ModifierKeys.None: Move(-8); return true;
            case Key.Enter:
                RunAction(mods == ModifierKeys.Control ? 1 : mods == ModifierKeys.Shift ? 2 : 0);
                return true;
            case Key.Tab when Mode == Mode.Root && mods == ModifierKeys.None:
                if (ModeForKeyword(Query.Trim().ToLowerInvariant()) is { } jump) { Enter(jump); return true; }
                if (SelectedHit is { } hit)
                {
                    if (ModeInfo.ForCommand(hit.Action) is { } target) { Enter(target); return true; }
                    if (hit.Action.StartsWith("bang:", StringComparison.Ordinal) || hit.Action == "hint:quicklink") { Open(hit); return true; }
                }
                return true;
            case Key.Tab when Mode == Mode.Clipboard:
                var order = new ClipKind?[] { null, ClipKind.Text, ClipKind.Link, ClipKind.Image, ClipKind.File, ClipKind.Color };
                int i = Array.IndexOf(order, clipFilter);
                clipFilter = order[(Math.Max(i, 0) + (mods == ModifierKeys.Shift ? order.Length - 1 : 1)) % order.Length];
                Refresh();
                return true;
            case Key.Tab:
                return true; // never move focus out of the field
            case Key.Back when Query.Length == 0 && Mode != Mode.Root && mods == ModifierKeys.None:
                Enter(Mode.Root);
                return true;
        }

        if (mods == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.K: OpenActions(); return true;
                case Key.OemComma: HidePalette(); OpenSettingsRequested?.Invoke(); return true;
                case Key.W: HidePalette(); return true;
                case Key.P when Mode == Mode.Clipboard: RunNamed("Pin", "Unpin"); return true;
                case Key.D when Mode == Mode.Clipboard: RunNamed("Delete"); return true;
            }
            int n = key is >= Key.D1 and <= Key.D9 ? key - Key.D0 : key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad0 : 0;
            if (n > 0 && rows.Count >= n)
            {
                Results.SelectedIndex = n - 1;
                RunAction(0);
                return true;
            }
        }
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.D && Mode == Mode.Clipboard) { RunNamed("Delete All Unpinned"); return true; }
        return false; // the field handles typing, Ctrl+A/C/X/V/Z, Ctrl+←/→, IME
    }

    // ---- Helpers -----------------------------------------------------------------------------

    private static string Capitalized(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];

    private static T? ReadJson<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    private static void WriteJson<T>(string path, T value)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(value)); }
        catch (IOException) { }
    }

    /// <summary>Set by the app when quitting; until then Alt+F4 only hides the palette.</summary>
    public bool AllowClose { get; set; }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!AllowClose) { e.Cancel = true; HidePalette(); }
        base.OnClosing(e);
    }

    // ---- Selftest ----------------------------------------------------------------------------

    /// <summary>Top results for a query, for --selftest (no window needed).</summary>
    public List<Hit> TestQuery(string text, Mode mode = Mode.Root)
    {
        if (mode == Mode.Emoji) return emojiIndex.Query(text, 5);
        Enter(Mode.Root);
        SetQuery(text);
        RefreshRoot();
        return hits.Take(5).ToList();
    }
}
