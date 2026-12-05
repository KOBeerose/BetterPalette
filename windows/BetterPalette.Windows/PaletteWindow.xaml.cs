// The palette window and its controller: modes, keys, actions (mirrors macos/Sources/Palette.swift).
//
// The window is created once at startup and kept "shown but cloaked" (DWMWA_CLOAK), so the hotkey
// only uncloaks an already-rendered window: no WPF first-show cost, no open animation. Hiding uses
// PowerToys Command Palette's trick (cloak, SW_HIDE so Windows picks the next foreground window,
// then SW_SHOWNA while still cloaked): .examples/powertoys/src/modules/cmdpal/Microsoft.CmdPal.UI/MainWindow.xaml.cs:1109-1141.
//
// Keys follow SCOPE's "primary" rule: where the Mac uses ⌘, this uses Ctrl (⌘K → Ctrl+K, ⌘1 → Ctrl+1).
// The Mac's ⌃N / ⌃P move the selection; here Ctrl+N moves down and Ctrl+P moves up, except where
// Ctrl+P is an action's own shortcut (Pin, in clipboard history), because ⌘P is Pin on the Mac.

using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Answers;
using BetterPalette.Core;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>Prompt: the inline question a snippet's {argument}s and Create Snippet ask in the field (the Mac's .prompt).</summary>
public enum Mode { Root, Clipboard, Emoji, CalcHistory, Fonts, Ai, Files, Logos, Prompt, Shortcuts, Windows, Running, Snippets, ScriptOutput, Menu, Screenshots, Displays, Uninstall, Extension, Store, Run, Mixer, Quicklinks, Stocks }

internal static class ModeInfo
{
    /// <summary>The settings key for keywords and the root command that opens the mode (the Mac's Mode.id).</summary>
    public static string Id(this Mode m) => m switch
    {
        Mode.Clipboard => "clipboard",
        Mode.Emoji => "emoji",
        Mode.CalcHistory => "calc-history",
        Mode.Fonts => "fonts",
        Mode.Ai => "ai",
        Mode.Files => "files",
        Mode.Logos => "logos",
        Mode.Shortcuts => "shortcuts",
        Mode.Windows => "windows",
        Mode.Running => "running",
        Mode.Snippets => "snippets",
        Mode.Prompt => "prompt",
        Mode.ScriptOutput => "script-output",
        Mode.Menu => "menu",
        Mode.Screenshots => "screenshots",
        Mode.Displays => "displays",
        Mode.Uninstall => "uninstall",
        Mode.Extension => "extension",
        Mode.Store => "store", // PaletteWindow.Store.cs
        Mode.Run => "run", // PaletteWindow.Run.cs
        Mode.Mixer => "mixer", // PaletteWindow.Mixer.cs
        Mode.Quicklinks => "quicklinks", // PaletteWindow.Productivity.cs
        Mode.Stocks => "stocks", // PaletteWindow.Stocks.cs
        _ => "root",
    };

    public static string Command(this Mode m) => "cmd:" + m.Id();

    public static Mode? ForCommand(string action) => action switch
    {
        "cmd:clipboard" => Mode.Clipboard,
        "cmd:emoji" => Mode.Emoji,
        "cmd:calc-history" => Mode.CalcHistory,
        "cmd:fonts" => Mode.Fonts,
        "cmd:ai" => Mode.Ai,
        "cmd:files" => Mode.Files,
        "cmd:logos" => Mode.Logos,
        "cmd:shortcuts" => Mode.Shortcuts,
        "cmd:windows" => Mode.Windows,
        "cmd:running" => Mode.Running,
        "cmd:snippets" => Mode.Snippets,
        "cmd:menu" => Mode.Menu,
        "cmd:screenshots" => Mode.Screenshots,
        "cmd:displays" => Mode.Displays,
        "cmd:store" => Mode.Store,
        "cmd:run" => Mode.Run,
        "cmd:mixer" => Mode.Mixer,
        "cmd:quicklinks" => Mode.Quicklinks,
        "cmd:stocks" => Mode.Stocks,
        _ => null,
    };

    public static string Placeholder(this Mode m) => m switch
    {
        Mode.Clipboard => "Search clipboard history…",
        Mode.Emoji => "Search emoji…",
        Mode.CalcHistory => "Search past calculations…",
        Mode.Fonts => "Search fonts…",
        Mode.Ai => "Ask anything…",
        Mode.Logos => "Search SVG logos…",
        Mode.Shortcuts => "Search keyboard shortcuts…",
        Mode.Files => "Search files by name… or browse ~\\ C:\\",
        Mode.Windows => "Search windows by title or app…",
        Mode.Running => "Search running apps…",
        Mode.Snippets => "Search snippets…",
        Mode.Menu => "Search menu items…",
        Mode.Screenshots => "Search screenshots by text, name or date…",
        Mode.Displays => "Search resolutions…",
        Mode.Store => "Search Raycast's extension store…",
        Mode.Run => "Type a program, folder, document or command line…",
        Mode.Mixer => "Search apps playing sound, or type a volume (40)…",
        Mode.Quicklinks => "Search quicklinks by name, keyword, link or #tag…",
        Mode.Stocks => "Search a company or a ticker: nvidia, AAPL, s&p 500…",
        Mode.Prompt or Mode.ScriptOutput or Mode.Uninstall => "",
        _ => "Search apps, settings, !bangs, math, 100 usd, 3pm paris in tokyo…",
    };

    public static string Title(this Mode m) => m switch
    {
        Mode.Clipboard => "Clipboard History",
        Mode.Emoji => "Emoji",
        Mode.CalcHistory => "Calculator History",
        Mode.Fonts => "Fonts",
        Mode.Ai => "AI",
        Mode.Files => "Files",
        Mode.Logos => "Brand Icons",
        Mode.Shortcuts => "Keyboard Shortcuts",
        Mode.Windows => "Switch Windows",
        Mode.Running => "Running Applications",
        Mode.Snippets => "Snippets",
        Mode.Menu => "Menu Items",
        Mode.Screenshots => "Screenshots",
        Mode.Displays => "Display Resolution",
        Mode.Uninstall => "Uninstall",
        Mode.Prompt => "",
        Mode.ScriptOutput => "Script",
        Mode.Extension => "Extension",
        Mode.Store => "Extension Store",
        Mode.Run => "Run",
        Mode.Mixer => "Volume Mixer",
        Mode.Quicklinks => "Quicklinks",
        Mode.Stocks => "Stocks",
        _ => "BetterPalette",
    };
}

public sealed record RecentItem(int Kind, string Title, string Subtitle, string Action);

public partial class PaletteWindow : Window
{
    // Segoe Fluent Icons / MDL2 code points.
    private const string GlyphApp = "\uE71D", GlyphSetting = "\uE713", GlyphSearch = "\uE721", GlyphGlobe = "\uE774", GlyphCalc = "\uE8EF",
        GlyphConvert = "\uE8AB", GlyphCommand = "\uE756", GlyphLink = "\uE71B", GlyphClock = "\uE823", GlyphClipboard = "\uE77F",
        GlyphEmoji = "\uE76E", GlyphReload = "\uE72C", GlyphQuit = "\uE711", GlyphText = "\uE8A5", GlyphImage = "\uE91B",
        GlyphFile = "\uE8B7", GlyphColor = "\uE790", GlyphAi = "\uE8BD", GlyphHistory = "\uE81C", GlyphFont = "\uE8D2", GlyphAwake = "\uE706";

    /// <summary>The clipboard type filter, in bar order (the Mac's clipFilters).</summary>
    private static readonly (string Label, ClipKind? Kind)[] ClipFilters =
        { ("All", null), ("Text", ClipKind.Text), ("Link", ClipKind.Link), ("Email", ClipKind.Email), ("Image", ClipKind.Image), ("File", ClipKind.File), ("Color", ClipKind.Color) };

    private IntPtr hwnd;
    private bool cloakWorks;
    private bool shown;
    private IntPtr previousForeground;
    private string? previousAppName;
    private bool previousAppResolved;
    private DateTime hiddenAt = DateTime.MinValue;
    private bool suppressText;
    private double scale = 1.15;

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
    private readonly List<Border> filterSegments = new();

    // Ctrl number hints: shown after Ctrl has been held alone for a beat (no flicker on Ctrl+K, Ctrl+C).
    private readonly DispatcherTimer hintTimer;
    private readonly List<Row> hinted = new();
    private bool hintsSuppressed;

    // Ctrl+K: every action for the selection, and what the typed filter leaves.
    private List<PaletteAction> panelAll = new();
    private string actionFilter = "";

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
        ApplyTheme(force: true); // the XAML's colours (PaletteWindow.Theme.cs)
        root = new CoreIndex();
        recents = ReadJson<List<RecentItem>>(RecentsFile) ?? new();
        recentEmoji = ReadJson<List<string>>(RecentEmojiFile) ?? recentEmoji;
        hintTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(150) };
        hintTimer.Tick += (_, _) => { hintTimer.Stop(); ShowHints(); };

        SourceInitialized += OnSourceInitialized;
        Deactivated += (_, _) =>
        {
            HideHints();
            if (menuLoading && Mode == Mode.Menu) return; // reading a WPF app's menus brings it to the front for a moment (StartMenuLoad takes the focus back)
            if (extensionFileDialog) return; // an extension's file dialog is open over the palette (PaletteWindow.Extensions.cs)
            if (Settings.Data.HideOnBlur) HidePalette();
        };
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += OnPreviewKeyUp;
        PreviewTextInput += OnPreviewTextInput;
        SearchBox.TextChanged += (_, _) => OnTextChanged();
        Results.SizeChanged += (_, e) => UpdateFade(e.NewSize.Height);
        WireMouse(); // rows, Ctrl+K, the footer, chips (PaletteWindow.Mouse.cs)
        StockView.RangePicked += PickStockRange; // a click on a range button (PaletteWindow.Stocks.cs)
        SearchRow.MouseLeftButtonDown += OnDragArea;
        Footer.MouseLeftButtonDown += OnDragArea;
        ClipboardHistory.Shared.Changed += () => { if (shown && Mode == Mode.Clipboard) Refresh(keepSelection: true); };
        BuildFilterBar();
        WireDesktop();
        ApplyScale();
        WireExtensions();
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
        HookThemeChanges();
        icons = new IconLoader(Dispatcher, IconPixels());
    }

    /// <summary>Icon bitmaps at the size they're drawn: 22 DIPs × palette scale × the monitor's DPI.</summary>
    private int IconPixels()
    {
        double dpi = hwnd != IntPtr.Zero ? Win32.GetDpiForWindow(hwnd) : 96;
        return Math.Max(16, (int)Math.Round(22 * scale * dpi / 96.0));
    }

    public void ApplyBackdrop(bool translucent)
    {
        var theme = PaletteTheme.Current;
        if (hwnd == IntPtr.Zero) { Root.Background = theme.Background; return; } // no window yet (the self-test): solid
        bool on = Dwm.Apply(hwnd, translucent ? Dwm.Backdrop.Acrylic : Dwm.Backdrop.None, dark: !theme.IsLight, border: theme.BorderColorRef);
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
        {
            target.BackgroundColor = on ? Colors.Transparent : theme.Window;
        }
        // With acrylic behind, a tint of about 86% (92% light; ROADMAP 1.11) keeps text legible on any background; without it, solid.
        Root.Background = on ? theme.TintBrush : theme.Background;
    }

    /// <summary>paletteScale: 1.0 Compact (Raycast's metrics), 1.15 Comfortable, 1.3 Large. The XAML is laid
    /// out at Compact; the window grows and Root gets a ScaleTransform, so text, rows, icons, the footer
    /// and Ctrl+K all scale together. Icons are re-rendered at the new size.</summary>
    public void ApplyScale()
    {
        double s = Settings.Data.PaletteScale;
        if (!(s >= 0.8 && s <= 1.6)) s = 1.15; // also NaN
        double w = Math.Round(760 * s), h = Math.Round(480 * s);
        Width = w;
        Height = h;
        var t = new ScaleTransform(w / 760, h / 480);
        t.Freeze();
        Root.LayoutTransform = t;
        bool changed = Math.Abs(s - scale) > 0.001;
        scale = s;
        if (hwnd != IntPtr.Zero && changed)
        {
            icons?.Dispose();
            icons = new IconLoader(Dispatcher, IconPixels());
            clipThumbs.Clear();
            Refresh(keepSelection: true);
        }
        ReapplyCompact();
    }

    /// <summary>The list's last row fades out over the footer (Raycast 2).</summary>
    private void UpdateFade(double height)
    {
        if (height <= 60) { Results.OpacityMask = null; return; }
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop(Colors.Black, 0));
        brush.GradientStops.Add(new GradientStop(Colors.Black, 1 - 14 / height));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        brush.Freeze();
        Results.OpacityMask = brush;
    }

    /// <summary>Called once at startup: maps the window (cloaked) so WPF renders it before the first hotkey.</summary>
    public void Prewarm()
    {
        Show();
        HideWindowCore();
    }

    private bool IsFrontmost => hwnd != IntPtr.Zero && Win32.GetForegroundWindow() == hwnd;

    /// <summary>The main hotkey. Pressed again on an empty root search it opens Clipboard History,
    /// so Ctrl+Space Ctrl+Space reaches the clipboard. Pressed again after that, it closes.</summary>
    public void PrimaryHotkey()
    {
        SuppressHints();
        if (!shown) { ShowPalette(Mode.Root); return; }
        // Still open behind another window (hideOnBlur off): bring it back instead of closing it.
        if (!IsFrontmost) { ShowPalette(Mode); return; }
        if (Mode == Mode.Root && Query.Length == 0 && Settings.Data.ClipboardHistory) { Enter(Mode.Clipboard); return; }
        HidePalette();
    }

    public void Toggle(Mode requested)
    {
        SuppressHints();
        if (shown && Mode == requested && IsFrontmost) HidePalette(); else ShowPalette(requested);
    }

    public void ShowPalette(Mode requested = Mode.Root)
    {
        EndWarmup();
        var s = Settings.Data;
        // Reopening keeps what you typed (and the mode you were in), selected so typing replaces it.
        bool keep = !shown && requested == Mode.Root && s.KeepQuery && (Mode != Mode.Root || Query.Length > 0)
            && (s.KeepQueryFor <= 0 || (DateTime.UtcNow - hiddenAt).TotalSeconds < s.KeepQueryFor);
        var fg = Win32.GetForegroundWindow();
        if (fg != hwnd && fg != IntPtr.Zero && fg != previousForeground)
        {
            previousForeground = fg;
            previousAppResolved = false; // "Paste to <app>" is named again, lazily
        }
        long t0 = Stopwatch.GetTimestamp();
        if (keep) { Refresh(); if (Mode is Mode.Windows or Mode.Running) LoadWindows(); }
        else if (!shown || Mode != requested) Enter(requested);
        DesktopShown(keep);
        long t1 = Stopwatch.GetTimestamp();
        Position();
        if (cloakWorks) Dwm.Cloak(hwnd, false); else Show();
        long t2 = Stopwatch.GetTimestamp();
        Win32.ForceForeground(hwnd);
        Activate();
        long t3 = Stopwatch.GetTimestamp();
        if (Perf.Trace is { } trace)
        {
            trace("show:content", Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds);
            trace("show:position+uncloak", Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds);
            trace("show:foreground", Stopwatch.GetElapsedTime(t2, t3).TotalMilliseconds);
        }
        shown = true;
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        SearchBox.SelectAll();
    }

    public void HidePalette()
    {
        CloseActions();
        HideHints();
        CloseQuickLook();
        if (!shown) return;
        shown = false;
        hiddenAt = DateTime.UtcNow;
        ExtensionHidden();
        EmojiArt.Release();
        GridsHidden();
        DesktopHidden();
        RecentFilesOnHide();
        GamesHidden(); // the Steam and Epic lists go (PaletteWindow.Games.cs)
        MixerHidden(); // PaletteWindow.Mixer.cs
        StocksHidden(); // PaletteWindow.Stocks.cs
        HideWindowCore();
        TrimWhenIdle();
    }

    private DispatcherTimer? trimTimer;

    /// <summary>Two seconds after hiding (unless it's shown again), one full GC that also decommits: the garbage a
    /// session of typing leaves behind goes back to Windows instead of sitting in the heap until the next session.
    /// Hidden, so its few milliseconds are never on screen; a quick hide-show-hide only pays for the last one.</summary>
    /// <summary>After the Settings window closes: the trim, and a few seconds later (once the finalizers of what the window
    /// left, its HWND, brushes and bitmaps, have run: the first GC only queues them) a second one that also releases the
    /// working set, so the pages the window touched stop counting as resident (Memory.ReleaseWorkingSet). Not while the
    /// palette is up. Measured with --perf: hidden memory after Settings and the palette's next first frame.</summary>
    internal void TrimAfterSettings()
    {
        TrimWhenIdle();
        var again = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.ApplicationIdle, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            if (shown) return;
            Memory.Trim();
            Memory.ReleaseWorkingSet();
        }, Dispatcher);
        again.Start();
    }

    internal void TrimWhenIdle()
    {
        trimTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.ApplicationIdle, (_, _) =>
        {
            trimTimer!.Stop();
            if (shown) return;
            Memory.Trim();
        }, Dispatcher);
        trimTimer.Stop();
        trimTimer.Start();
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
        // The monitor under the mouse, or (showOnActiveScreen, as on the Mac) the one with the window in front.
        var monitor = Settings.Data.ShowOnActiveScreen && previousForeground != IntPtr.Zero
            ? Win32.MonitorFromWindow(previousForeground, Win32.MONITOR_DEFAULTTONEAREST)
            : Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST);
        Win32.GetMonitorInfo(monitor, ref info);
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
        if (e.OriginalSource is DependencyObject d && (IsInside(d, SearchBox) || IsInside(d, FooterHints))) return;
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
            var linkTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var apps = AppCatalog.Snapshot(); // kept between rebuilds: only new or changed shortcuts are read (AppCatalog.cs)
            counts["apps"] = Providers.Apps(index, apps, linkTargets, s.HiddenApps.ToHashSet(StringComparer.OrdinalIgnoreCase));
            if (s.AppFolders.Count > 0) counts["apps"] += AppFolders.Scan(index, s.AppFolders, s.HiddenApps.ToHashSet(StringComparer.OrdinalIgnoreCase), linkTargets);
            if (s.SystemSettings) counts["settings"] = Providers.WindowsSettings(index);
            if (s.Bangs) counts["bangs"] = Providers.Bangs(index);
            Providers.Commands(index, s);
            counts["scripts"] = ScriptCommands.Index(index); // Raycast-format script commands (PaletteWindow.Scripts.cs)
            counts["extensions"] = ExtensionRegistry.Index(index, s);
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
                if (rates is { } r) index.SetRates("EUR", r.Date, WithCrypto(r.Rates)); // with crypto prices when on (CryptoRates.cs)
                else if (cryptoRates.Count > 0) index.SetRates("EUR", "", cryptoRates);
                root = index;
                appTargets = linkTargets;
                indexedApps = apps;
                if (emoji != null && emojiList != null)
                {
                    emojiIndex = emoji;
                    emojiAll = emojiList;
                    emojiNames = emojiList.GroupBy(h => h.Title).ToDictionary(g => g.Key, g => g.First().Subtitle);
                }
                foreach (var (k, v) in counts) loaded[k] = v;
                if (!loaded.ContainsKey("emoji")) loaded["emoji"] = emojiAll.Count;
                if (shown) Refresh();
                else TrimWhenIdle(); // a rebuild while hidden (an app installed, a script saved) leaves ~25 MB resident otherwise
                done?.Invoke(loaded);
            });
        })
        { IsBackground = true, Name = "BetterPalette index" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>The apps the current root index was built from.</summary>
    private AppSnapshot? indexedApps;

    /// <summary>After the Start Menu or the package catalog changed (App.xaml.cs, WatchApps): read the apps again (cheap,
    /// AppCatalog keeps what didn't change) and rebuild the index only if they aren't the ones it holds. An updater
    /// rewriting its own shortcut, or a temp file in the Start Menu, then costs a folder listing and nothing else.</summary>
    public void RefreshAppsIfChanged(Action<bool>? done = null)
    {
        var thread = new Thread(() =>
        {
            var now = AppCatalog.Snapshot();
            Dispatcher.BeginInvoke(() =>
            {
                bool changed = !now.SameApps(indexedApps);
                if (changed) ReloadIndexes(_ => done?.Invoke(true));
                else done?.Invoke(false);
            });
        })
        { IsBackground = true, Name = "BetterPalette apps check" };
        thread.SetApartmentState(ApartmentState.STA); // shell COM for a new shortcut's target
        thread.Start();
    }

    public void ApplyAliases() => root.SetAliases(Settings.Data.Aliases);

    /// <summary>The ECB rates last handed in, so a self-test can put them back.</summary>
    internal (string Date, Dictionary<string, double> Rates)? TestRates => rates;

    public void SetRates(string date, Dictionary<string, double> newRates)
    {
        rates = (date, newRates);
        root.SetRates("EUR", date, WithCrypto(newRates));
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

    /// <summary>Opens a mode, with `query` already typed (one refresh, on what was typed).</summary>
    private void Enter(Mode next, string query = "")
    {
        LeaveExtension(next);
        Mode = next;
        historyCursor = null;
        SetQuery(query);
        Placeholder.Text = next.Placeholder();
        ModeChipText.Text = next.Title();
        ModeChip.Visibility = next == Mode.Root ? Visibility.Collapsed : Visibility.Visible;
        clipFilter = null;
        snippetTag = null;
        if (next != Mode.Ai) aiReplacesSelection = false;
        aiView = AiView.Chat; // Ask AI opens on the conversation; its lists and the translator are views inside it (PaletteWindow.Chats.cs)
        maskedInput = null; // a password prompt's hidden text never outlives it
        CloseActions();
        CloseQuickLook();
        // Clipboard, Snippets, Files and Fonts split into list | preview; Ask AI swaps the list for the conversation. Brand
        // Icons and Screenshots are tile grids (PaletteWindow.Grids.cs).
        bool split = next is Mode.Clipboard or Mode.Fonts or Mode.Files or Mode.Snippets or Mode.Stocks;
        Results.Columns = next == Mode.Emoji ? Settings.Data.EmojiColumnCount : 1; // windowsEmojiColumns (Settings.Productivity.cs)
        LeaveGrid(next);
        ListColumn.Width = split ? new GridLength(42, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
        DetailColumn.Width = split ? new GridLength(58, GridUnitType.Star) : new GridLength(0);
        Detail.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        ClipFilterBar.Visibility = next == Mode.Clipboard ? Visibility.Visible : Visibility.Collapsed;
        FontPreview.Visibility = next == Mode.Fonts ? Visibility.Visible : Visibility.Collapsed;
        if (next == Mode.Fonts) { PreviewFrame.Visibility = Visibility.Collapsed; InfoPanel.Visibility = Visibility.Collapsed; }
        bool isChat = next is Mode.Ai or Mode.ScriptOutput; // a script's full output uses the conversation pane
        Results.Visibility = isChat ? Visibility.Collapsed : Visibility.Visible;
        ChatScroll.Visibility = isChat ? Visibility.Visible : Visibility.Collapsed;
        if (next == Mode.Files) Files.Warm();
        if (next == Mode.Fonts && FontCatalog.Families == null) FontCatalog.Load(Dispatcher, () => { if (Mode == Mode.Fonts) Refresh(); });
        OnEnterDesktop(next);
        OnEnterStocks(next); // the chart in the preview frame (PaletteWindow.Stocks.cs)
        Refresh();
        if (next is Mode.Windows or Mode.Running) LoadWindows(); // the last list is up already; the fresh one replaces it in place
        if (next == Mode.Ai) RenderChat();
        else if (next == Mode.ScriptOutput) RenderScriptOutput();
        UpdateAskHint();
    }

    private void OnTextChanged()
    {
        Placeholder.Visibility = Query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (suppressText) return;
        if (Mode == Mode.Prompt && maskedInput != null) { AbsorbMaskedText(); return; } // a password argument: bullets only
        historyCursor = null;
        UpdateAskHint();
        if (Mode == Mode.Root && Query.Length >= 2 && FileSearch.IsPath(Query))
        {
            var text = Query;
            Enter(Mode.Files);
            SetQuery(text);
            SearchBox.CaretIndex = text.Length;
            Refresh();
            return;
        }
        if (RunJump(Query)) return; // ">" opens the Run mode (PaletteWindow.Run.cs)
        if (StockJump(Query)) return; // "$nvda" opens Stocks (PaletteWindow.Stocks.cs)
        if (Mode == Mode.Root && ExtensionKeywordJump(Query)) return;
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
        foreach (var m in new[] { Mode.Clipboard, Mode.Emoji, Mode.Snippets, Mode.Ai, Mode.CalcHistory, Mode.Fonts, Mode.Files, Mode.Logos, Mode.Windows, Mode.Running, Mode.Menu, Mode.Run, Mode.Stocks })
        {
            if (m == Mode.Clipboard && !Settings.Data.ClipboardHistory) continue;
            if (keywords.TryGetValue(m.Id(), out var words) && words.Any(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase))) return m;
        }
        return null;
    }

    private void Refresh(bool keepSelection = false)
    {
        int keep = Results.SelectedIndex;
        refreshes++; // tests: the mouse never refreshes (PaletteWindow.Mouse.cs)
        hinted.Clear(); // the old rows (and their hints) are gone
        long t0 = Stopwatch.GetTimestamp();
        switch (Mode)
        {
            case Mode.Root: RefreshRoot(); break;
            case Mode.Clipboard: RefreshClipboard(); break;
            case Mode.Emoji: RefreshEmoji(); break;
            case Mode.CalcHistory: RefreshCalcHistory(); break;
            case Mode.Fonts: RefreshFonts(); break;
            case Mode.Files: RefreshFiles(); break;
            case Mode.Logos: RefreshLogos(); break;
            case Mode.Shortcuts: RefreshShortcuts(); break;
            case Mode.Snippets: RefreshSnippets(); break;
            case Mode.Prompt: RefreshPrompt(); break;
            case Mode.Ai or Mode.ScriptOutput: RefreshAi(); break; // the conversation redraws itself (RenderChat), not per keystroke; Ask AI's list views fill rows
            case Mode.Windows: RefreshWindows(); break;
            case Mode.Running: RefreshRunning(); break;
            case Mode.Menu or Mode.Screenshots or Mode.Displays or Mode.Uninstall: RefreshDesktop(); break;
            case Mode.Extension: RefreshExtension(); break;
            case Mode.Store: RefreshStore(); break;
            case Mode.Run: RefreshRun(); break;
            case Mode.Mixer: RefreshMixer(); break;
            case Mode.Quicklinks: RefreshQuicklinks(); break; // PaletteWindow.Productivity.cs
            case Mode.Stocks: RefreshStocks(); break; // PaletteWindow.Stocks.cs
        }
        ApplyStatBadges();
        long t1 = Stopwatch.GetTimestamp();
        Results.ItemsSource = rows;
        Select(keepSelection ? Math.Min(Math.Max(keep, 0), Math.Max(rows.Count - 1, 0)) : 0);
        long t2 = Stopwatch.GetTimestamp();
        SelectionChanged();
        ApplyCompact(); // only the search bar on the empty root search (PaletteWindow.RootOptions.cs)
        if (Perf.Trace is { } trace)
        {
            long t3 = Stopwatch.GetTimestamp();
            trace("refresh:rows", Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds);
            trace("refresh:list", Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds);
            trace("refresh:selection", Stopwatch.GetElapsedTime(t2, t3).TotalMilliseconds);
        }
    }

    /// <summary>The emoji grid (the Mac's, 8 per row): Recently Used, then every emoji under its Unicode group; when
    /// searching, the matches under "Results". The selected emoji's name is in the footer.</summary>
    private void RefreshEmoji()
    {
        bool searching = Query.Trim().Length > 0;
        if (!searching)
        {
            var recent = recentEmoji.Take(16).Select(e => new Hit(Kind.Emoji, e, emojiNames.GetValueOrDefault(e, ""), "emoji:" + e) { Detail = "Recently Used" });
            hits = recent.Concat(emojiAll).ToList();
        }
        else
        {
            hits = emojiIndex.Query(Query, 200).Where(h => h.Kind == Kind.Emoji).ToList();
        }
        AddEmojiExtras(searching); // pinned emoji first; your own keywords (PaletteWindow.Emoji.cs)
        // AI picks for descriptions the names don't cover; the offer to ask when few names match.
        var q = Query.Trim();
        Hit? ask = null;
        if (q.Length >= 3 && AiAvailable())
        {
            if (aiEmoji.TryGetValue(q, out var picks) && picks.Count > 0)
            {
                hits.RemoveAll(h => picks.Contains(h.Title));
                hits.InsertRange(0, picks.Select(e => new Hit(Kind.Emoji, e, emojiNames.GetValueOrDefault(e, "AI pick"), "emoji:" + e) { Detail = "AI Picks" }));
            }
            else if (hits.Count < 6)
            {
                ask = new Hit(Kind.Command, $"Ask AI for emoji: “{q}”", AiProviders.Label(Settings.Data.AiProvider), "emoji-ai:" + q);
                hits.Add(ask);
            }
        }
        rows = new List<Row>(hits.Count);
        string? last = null;
        foreach (var h in hits)
        {
            if (h == ask)
            {
                rows.Add(new Row { Title = h.Title, Glyph = "✨", GlyphIsEmoji = true, Section = h.Title, LazyIcon = EmojiIcon("✨") });
                continue;
            }
            var section = searching ? (h.Detail ?? (last == null || last == "AI Picks" ? "Results" : null)) : (h.Detail ?? "All Emoji");
            rows.Add(new Row { Title = Capitalized(h.Subtitle), Glyph = h.Title, GlyphIsEmoji = true, Section = section != null && section != last ? section : null, LazyIcon = EmojiIcon(h.Title) });
            if (section != null) last = section;
        }
    }

    private void RefreshRoot()
    {
        var s = Settings.Data;
        var trimmed = Query.Trim();
        if (trimmed.Length == 0)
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
        long r0 = Stopwatch.GetTimestamp();
        var found = root.Query(Query);
        CalcNumbers.Apply(found, root, trimmed, s.CalculatorGrouping); // the region's thousands separators (Answers/CalcNumbers.cs)
        CryptoAnswers(found); // coin amounts with their digits (CryptoRates.cs)
        long r1 = Stopwatch.GetTimestamp();
        RemoveDisabled(found); // commands switched off with Ctrl+Shift+D (PaletteWindow.Ergonomics.cs)
        RootSensitivity.Apply(found, trimmed, s, root); // Medium / High drop scattered matches (RootSensitivity.cs)
        var preview = KeywordPreview(Query);
        if (preview.Count > 0)
        {
            found.RemoveAll(f => preview.Any(p => p.Action == f.Action));
            found.InsertRange(0, preview);
        }
        // Quicklinks: "<keyword> <text>" opens that link with the text as {argument}.
        var parts = Query.Split(' ', 2);
        if (parts.Length == 2 && parts[1].Length > 0 && s.Quicklinks.FirstOrDefault(q => q.Keyword.Length > 0 && string.Equals(q.Keyword, parts[0], StringComparison.OrdinalIgnoreCase)) is { } link)
        {
            found.Insert(0, new Hit(Kind.Quicklink, $"{link.Name}: {parts[1]}", "Quicklink", $"{link.Action}\u001f{parts[1]}"));
        }
        // A command and a settings page with the same name: the command is what you meant.
        for (int i = 0; i < found.Count; i++)
        {
            if (found[i].Kind != Kind.System) continue;
            int j = found.FindIndex(h => h.Kind == Kind.Setting && h.Title == found[i].Title);
            if (j >= 0 && j < i) (found[i], found[j]) = (found[j], found[i]);
        }
        // Answers made here rather than in the core: time zones, date maths and discounts, then colours (first).
        if ((WorldClock.Hit(Query) ?? WorldClock.Conversion(Query) ?? DateMath.Hit(Query)) is { } answer) found.Insert(0, answer);
        found.InsertRange(0, ColorFormats.Hits(Query));
        if (s.SystemCommands && SystemCommands.VolumeHit(Query) is { } volume) found.Insert(0, volume); // "volume 40"
        if (TranslationHit(Query) is { } translation) found.Insert(0, translation); // "hello in french"
        if (StockHit(Query) is { } stock) found.Insert(0, stock); // "nvidia stock" (PaletteWindow.Stocks.cs)
        // A result pinned to exactly this search goes first (Ctrl+K → Pin to “q”).
        if (s.QueryPins.TryGetValue(trimmed.ToLowerInvariant(), out var pinnedAction))
        {
            int at = found.FindIndex(h => h.Action == pinnedAction);
            if (at >= 0) { var pinned = found[at]; found.RemoveAt(at); found.Insert(0, pinned); }
            else if (root.Find(pinnedAction) is { } entry) found.Insert(0, entry);
        }
        AddRunRow(found, trimmed);           // "Run “services.msc”" first, a bare program on PATH after the results (PaletteWindow.Run.cs)
        AddGames(found, trimmed);            // Steam and Epic games, read once per session (PaletteWindow.Games.cs)
        AddRootFiles(found, trimmed);        // "Files": what the index returned for this search, never waited for (PaletteWindow.RootFiles.cs)
        ApplyFallbacks(found, trimmed, s);   // "Search Files for “q”", "Ask AI “q”", the web search, chosen quicklinks (PaletteWindow.Fallbacks.cs)
        hits = found.Select(h => h.Kind == Kind.Web ? h with { Subtitle = s.SearchEngineLabel, Action = s.SearchUrl(trimmed) } : h).ToList();
        long r2 = Stopwatch.GetTimestamp();
        rows = new List<Row>(hits.Count);
        bool fallbackShown = false;
        for (int i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            var row = RowFor(hit, null);
            // The top calculator, conversion, date or time-zone answer is a card (input → answer), Raycast style.
            if (i == 0 && preview.Count == 0 && AnswerCards.For(hit, Query) is { } card) row.Card = card;
            if (i == 0 && preview.Count > 0) row.Section = preview[0].Detail;
            if (i == preview.Count && preview.Count > 0) row.Section = "Results";
            if (i == 0 && preview.Count == 0 && row.Card == null && !IsFallback(hit)) row.Section = "Results";
            if (i == 1 && preview.Count == 0 && rows[0].Card != null && !IsFallback(hit)) row.Section = "Results";
            if (IsFallback(hit) && !fallbackShown)
            {
                fallbackShown = true;
                row.Section = $"Use “{trimmed}” with…";
            }
            rows.Add(row);
        }
        LabelRootFiles();
        LabelRunRows();
        if (Perf.Trace is { } trace)
        {
            trace("root:core", Stopwatch.GetElapsedTime(r0, r1).TotalMilliseconds);
            trace("root:answers", Stopwatch.GetElapsedTime(r1, r2).TotalMilliseconds);
            trace("root:rows", Stopwatch.GetElapsedTime(r2).TotalMilliseconds);
        }
    }

    /// <summary>Searching the web is the fallback, shown last under "Use “q” with…".</summary>
    private static bool IsFallback(Hit hit) => hit.Kind == Kind.Web || hit.Detail == FallbackDetail || hit.Action.StartsWith("cmd:ai:", StringComparison.Ordinal) || hit.Action.StartsWith("cmd:files:", StringComparison.Ordinal);

    /// <summary>Typing a keyword alone ("cb", "clip", "e") previews that feature: an entry row saying how
    /// to jump in, plus its first few options, so the sub-options are one ↓ away.</summary>
    private List<Hit> KeywordPreview(string text)
    {
        var word = text.Trim().ToLowerInvariant();
        var s = Settings.Data;
        if (s.Quicklinks.FirstOrDefault(q => q.Keyword.Length > 0 && string.Equals(q.Keyword, word, StringComparison.OrdinalIgnoreCase)) is { } link)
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
        else if (target == Mode.Snippets)
        {
            output.AddRange(SnippetPreviewHits(target.Title()));
        }
        return output;
    }

    private List<Hit> GlanceHits()
    {
        var now = DateTime.Now;
        var day = now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        var time = now.ToString("t", CultureInfo.CurrentCulture);
        // The date and time (showClock, as on the Mac), then favourites, recents and commands.
        var output = new List<Hit>();
        if (Settings.Data.ShowClock) output.Add(new(Kind.Glance, $"{day} · {time}", $"Week {ISOWeek.GetWeekOfYear(now)}", $"copy:{day}, {time}"));
        // Favorites (Ctrl+Shift+F), in the order you added them, then recents that aren't favorites.
        var favorites = Settings.Data.Favorites;
        foreach (var f in favorites) output.Add(new Hit((Kind)f.Kind, f.Title, f.Subtitle, f.Action) { Detail = "Favorites" });
        var favoriteActions = favorites.Select(f => f.Action).ToHashSet();
        var shownRecents = recents.Where(r => !favoriteActions.Contains(r.Action)).Take(6).ToList();
        foreach (var r in shownRecents) output.Add(new Hit((Kind)r.Kind, r.Title, r.Subtitle, r.Action) { Detail = "Recent" });
        output.AddRange(RecentFileGlance()); // the shell's recent files, read off the UI thread (PaletteWindow.RootFiles.cs)
        output.AddRange(DesktopGlance()); // menu items pinned for the app in front, an uninstalled app's leftovers
        var commands = new List<(string, string)> { ("Search Emoji", "cmd:emoji"), ("BetterPalette Settings", "cmd:settings") };
        if (Settings.Data.ClipboardHistory) commands.Insert(0, ("Clipboard History", "cmd:clipboard"));
        foreach (var (title, action) in commands)
        {
            if (!shownRecents.Any(r => r.Action == action) && !favoriteActions.Contains(action)) output.Add(new Hit(Kind.Command, title, "", action) { Detail = "Commands" });
        }
        RemoveDisabled(output);
        return output;
    }

    private static Quicklink? QuicklinkFor(string action)
    {
        if (!action.StartsWith("quicklink:", StringComparison.Ordinal)) return null;
        var id = action.AsSpan(10);
        int sep = id.IndexOf('\u001f');
        if (sep >= 0) id = id[..sep];
        return Guid.TryParse(id, out var guid) ? Settings.Data.Quicklinks.FirstOrDefault(q => q.Id == guid) : null;
    }

    private static string QuicklinkArgument(string action)
    {
        int sep = action.IndexOf('\u001f');
        return sep >= 0 ? action[(sep + 1)..] : "";
    }

    private Row RowFor(Hit hit, string? section)
    {
        if (hit.Kind == Kind.Clipboard && long.TryParse(hit.Action.AsSpan(5), out var id) && inlineClips.TryGetValue(id, out var c))
        {
            return ClipRow(c, section);
        }
        if (IsScript(hit.Action)) return ScriptRow(hit, section);
        if (hit.Kind == Kind.Emoji)
        {
            return new Row { Title = Capitalized(hit.Subtitle), Accessory = "Emoji", Glyph = hit.Title, GlyphIsEmoji = true, Section = section, LazyIcon = EmojiIcon(hit.Title) };
        }
        string accessory = hit.Kind switch
        {
            Kind.App => "Application",
            Kind.Setting => "Settings",
            Kind.Command when hit.Action == "cmd:caffeinate" => Caffeinate.IsOn ? "On" : "Command",
            Kind.Command when hit.Action.StartsWith("cmd:ai:", StringComparison.Ordinal) => "Ask AI",
            Kind.Command when hit.Action.StartsWith("cmd:files:", StringComparison.Ordinal) => "Files",
            Kind.Command when hit.Action.StartsWith("menupin:", StringComparison.Ordinal) => "Menu Item",
            Kind.Command when hit.Action.StartsWith("ext:", StringComparison.Ordinal) => "Extension",
            Kind.Command => ModeInfo.ForCommand(hit.Action) != null ? "Tab to open" : "Command",
            Kind.Bang => "Bang",
            Kind.Quicklink => "Quicklink",
            Kind.Snippet => "Snippet",
            Kind.Calc => "Calculator",
            Kind.Convert => "Convert",
            Kind.Url => "Open URL",
            Kind.Web => "Web Search",
            Kind.System => "System",
            Kind.File => "File",
            Kind.Window => "Window",
            _ => "",
        };
        Action<Row>? lazy = null;
        if (hit.Kind is Kind.App or Kind.File) lazy = r => icons?.Request(hit.Action, r);
        if (hit.Kind == Kind.Command && hit.Action.StartsWith("ext:", StringComparison.Ordinal)) lazy = ExtensionCommandIcon(hit.Action);
        if (QuicklinkFor(hit.Action) is { } link)
        {
            // A folder or file shows its own icon; a link with "Open with" shows that program's.
            if (QuicklinkIconLoader(link) is { } own) lazy = own; // an emoji or an image file of its own
            else if (link.IsFile) { var path = link.Target(); lazy = r => icons?.Request(path, r); }
            else if (!string.IsNullOrWhiteSpace(link.OpenWith)) { var exe = link.OpenWith; lazy = r => icons?.Request(exe, r); }
            else lazy = r => FaviconIcon(link.Target("x"))(r); // the site's own icon (Favicons.cs), never for private domains; worked out only once drawn
        }
        else if (hit.Kind is Kind.Url or Kind.Web or Kind.Bang && hit.Action.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            lazy = FaviconIcon(hit.Action);
        }
        var row = new Row
        {
            Title = hit.Title,
            Subtitle = hit.Kind == Kind.App ? "" : hit.Subtitle,
            Accessory = accessory,
            Glyph = GlyphFor(hit),
            Section = section,
            LazyIcon = lazy,
        };
        if (hit.Detail is { } d && d.StartsWith("swatch:", StringComparison.Ordinal) && ColorFormats.Parse(d[7..]) is { } rgb) row.Icon = Swatch(ToColor(rgb), 22);
        return row;
    }

    /// <summary>The emoji in colour (EmojiArt), drawn once it's on screen; the monochrome glyph until then.</summary>
    private Action<Row> EmojiIcon(string emoji) => r => EmojiArt.Request(EmojiTones.For(Settings.Data, emoji), Dispatcher, image => r.Icon = image);

    private static string GlyphFor(Hit hit) => hit.Kind switch
    {
        Kind.App => GlyphApp,
        Kind.Setting => GlyphSetting,
        Kind.Bang or Kind.Web => GlyphSearch,
        Kind.Url => GlyphGlobe,
        Kind.Calc => GlyphCalc,
        Kind.Convert => GlyphConvert,
        Kind.Quicklink => GlyphLink,
        Kind.Snippet => GlyphSnippet,
        Kind.Glance => GlyphClock,
        Kind.File => GlyphFile,
        Kind.System => SystemCommands.Glyph(hit.Action),
        Kind.Window => WindowCommands.Glyph(hit.Action.StartsWith("window:", StringComparison.Ordinal) ? hit.Action[7..] : ""),
        Kind.Command => hit.Action switch
        {
            "cmd:clipboard" => GlyphClipboard,
            "cmd:emoji" => GlyphEmoji,
            "cmd:settings" => GlyphSetting,
            "cmd:reload" => GlyphReload,
            "cmd:quit" => GlyphQuit,
            "cmd:ai" => GlyphAi,
            "cmd:calc-history" => GlyphHistory,
            "cmd:fonts" => GlyphFont,
            "cmd:snippets" => GlyphSnippet,
            "cmd:snippet-create" => GlyphAdd,
            "cmd:caffeinate" => GlyphAwake,
            "cmd:ocr-clipboard" or "cmd:ocr-screen" => GlyphText,
            "cmd:pick-color" => GlyphColor,
            "cmd:files" => GlyphFile,
            "cmd:logos" => GlyphImage,
            "cmd:shortcuts" => "\uE765",
            _ when hit.Action.StartsWith("cmd:files:", StringComparison.Ordinal) => GlyphFile,
            "cmd:windows" => GlyphWindows,
            "cmd:running" => GlyphRunning,
            "cmd:menu" => GlyphMenu,
            "cmd:screenshots" => GlyphScreenshot,
            "cmd:displays" => GlyphDisplay,
            _ when hit.Action.StartsWith(Game.Prefix, StringComparison.Ordinal) => "",
            "cmd:mixer" => "",
            "cmd:diagnostics" => "",
            "cmd:store" => "",
            "cmd:stocks" => GlyphStock,
            _ when hit.Action.StartsWith("menupin:", StringComparison.Ordinal) => GlyphMenu,
            _ when hit.Action.StartsWith("cmd:ai:", StringComparison.Ordinal) => GlyphAi,
            _ when AiGlyph(hit.Action) is { } aiGlyph => aiGlyph,
            _ => GlyphCommand,
        },
        _ => GlyphCommand,
    };

    // ---- Clipboard mode --------------------------------------------------------------------

    private void BuildFilterBar()
    {
        for (int i = 0; i < ClipFilters.Length; i++)
        {
            int index = i;
            var segment = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 0, 5, 0), // seven segments and the Tab hint fit the list column
                Background = Brushes.Transparent,
                Child = new TextBlock { Text = ClipFilters[i].Label, FontSize = 11.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center },
                Cursor = Cursors.Hand,
            };
            segment.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true; // keep focus in the field, and don't start a window drag
                clipFilter = ClipFilters[index].Kind;
                Refresh();
            };
            // Lit under the pointer, a step under the selected segment's fill.
            segment.MouseEnter += (_, _) => { if (ClipFilters[index].Kind != clipFilter) segment.Background = SegmentHover; };
            segment.MouseLeave += (_, _) => UpdateFilterBar();
            filterSegments.Add(segment);
            ClipFilterSegments.Children.Add(segment);
        }
        UpdateFilterBar();
    }

    private static Brush SegmentSelected => PaletteTheme.Current.SegmentSelected;
    private static Brush SegmentHover => PaletteTheme.Current.SegmentHover;
    private static Brush SegmentText => PaletteTheme.Current.Text;
    private static Brush SegmentDim => PaletteTheme.Current.Secondary;

    private void UpdateFilterBar()
    {
        int selected = Array.FindIndex(ClipFilters, f => f.Kind == clipFilter);
        for (int i = 0; i < filterSegments.Count; i++)
        {
            filterSegments[i].Background = i == selected ? SegmentSelected : Brushes.Transparent;
            ((TextBlock)filterSegments[i].Child).Foreground = i == selected ? SegmentText : SegmentDim;
        }
    }

    private void CycleClipFilter(int step)
    {
        int i = Math.Max(0, Array.FindIndex(ClipFilters, f => f.Kind == clipFilter));
        clipFilter = ClipFilters[(i + step + ClipFilters.Length) % ClipFilters.Length].Kind;
        Refresh();
    }

    private void RefreshClipboard()
    {
        clips = ClipboardHistory.Shared.Items(Query, clipFilter);
        UpdateFilterBar();
        rows = new List<Row>(clips.Count);
        string? last = null;
        var today = DateTime.Now.Date;
        foreach (var c in clips)
        {
            var local = c.Created.ToLocalTime().Date;
            var section = c.Pinned ? "Pinned" : local == today ? "Today" : local == today.AddDays(-1) ? "Yesterday" : "Earlier";
            rows.Add(ClipRow(c, section != last ? section : null));
            last = section;
        }
        hits = new();
        if (rows.Count == 0)
        {
            var empty = Query.Length == 0 && clipFilter == null
                ? (ClipboardHistory.Shared.IsRunning ? "Nothing copied yet" : "Clipboard history is off")
                : "No matches";
            rows.Add(new Row { Title = empty, Glyph = GlyphClipboard });
        }
    }

    private Row ClipRow(ClipItem c, string? section)
    {
        Action<Row>? lazy = c.Kind switch
        {
            ClipKind.Image => r => RequestThumb(c, r),
            ClipKind.File => r => icons?.Request(c.Text.Split('\n')[0], r),
            ClipKind.Link => FaviconIcon(c.Text.Trim()),
            _ => null,
        };
        int stacked = pasteStack.IndexOf(c.Id);
        var row = new Row
        {
            Title = ClipTitle(c),
            Accessory = stacked >= 0 ? $"Stack {stacked + 1}" : Relative(c.Created),
            Glyph = c.Kind switch { ClipKind.Link => GlyphLink, ClipKind.Image => GlyphImage, ClipKind.File => GlyphFile, ClipKind.Color => GlyphColor, _ => GlyphText },
            Section = section,
            LazyIcon = lazy,
        };
        if (c.Kind == ClipKind.Color && ColorFormats.Parse(c.Text) is { } color) row.Icon = Swatch(ToColor(color), 22);
        return row;
    }

    /// <summary>Decrypts and decodes a small thumbnail off the UI thread; only rows on screen ask.</summary>
    private void RequestThumb(ClipItem c, Row row)
    {
        if (clipThumbs.TryGetValue(c.Id, out var cached)) { row.Icon = cached; return; }
        int px = Math.Max(32, IconPixels() * 2);
        Task.Run(() =>
        {
            var png = ClipboardHistory.Shared.Image(c.Id);
            if (png == null) return null;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.StreamSource = new MemoryStream(png);
                bmp.DecodePixelWidth = px;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                return (ImageSource)bmp;
            }
            catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException) { return null; }
        }).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is { } img) { clipThumbs[c.Id] = img; row.Icon = img; }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static string ClipTitle(ClipItem c) => c.Title.Length > 0 ? c.Title : c.Kind switch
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

    private static Color ToColor(ColorFormats.Rgb c)
    {
        static byte B(double v) => (byte)Math.Clamp(Math.Round(v * 255, MidpointRounding.AwayFromZero), 0, 255);
        return Color.FromArgb(B(c.A), B(c.R), B(c.G), B(c.B));
    }

    private static ImageSource Swatch(Color color, double size)
    {
        var rect = new Rect(size * 0.07, size * 0.07, size * 0.86, size * 0.86);
        var drawing = new GeometryDrawing(new SolidColorBrush(color), new Pen(PaletteTheme.Current.SwatchBorder.Brush, Math.Max(1, size / 22)),
            new RectangleGeometry(rect, size * 0.23, size * 0.23));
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
        Results.ScrollIntoView(index);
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
        if (Mode == Mode.Fonts) ShowFontPreview();
        if (Mode == Mode.Files) ShowFileDetail(SelectedHit is { Kind: Kind.File } f ? f.Action : null);
        if (Mode == Mode.Snippets) ShowSnippetDetail();
        if (Mode == Mode.Stocks) ShowStockDetail();
        if (Mode == Mode.Extension) ExtensionSelectionChanged();
        QuickLookSelectionChanged();
        UpdateFooter();
    }

    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");

    private void ShowClipDetail(ClipItem? c)
    {
        DetailImage.Source = null;
        if (c == null)
        {
            // The help is prose: the UI font, not the monospace used for copied text.
            DetailText.FontFamily = Row.TextFont;
            DetailText.FontSize = 13;
            DetailText.Text = clips.Count == 0
                ? (ClipboardHistory.Shared.IsRunning ? "" : "Turn it on in Settings → Clipboard History.\n\n") + "Copy anything and it shows up here.\n\n↵ paste · Ctrl+↵ copy · Shift+↵ paste as plain text\nCtrl+P pin · Ctrl+D delete · Tab filter by type\nCtrl+E edit · Ctrl+R rename · Ctrl+Shift+↵ add to the paste stack\n\nPassword-manager and excluded copies are never recorded."
                : "";
            DetailText.Visibility = Visibility.Visible;
            PreviewFrame.Visibility = clips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            InfoRows.ItemsSource = null;
            InfoPanel.Visibility = Visibility.Collapsed;
            return;
        }
        DetailText.FontFamily = MonoFont;
        DetailText.FontSize = 12;
        PreviewFrame.Visibility = Visibility.Visible;
        var meta = new List<InfoRow> { new("Application", c.AppName.Length == 0 ? "Unknown" : c.AppName), new("Type", c.Kind.ToString()) };
        if (c.Title.Length > 0) meta.Insert(0, new("Name", c.Title));
        switch (c.Kind)
        {
            case ClipKind.Image:
                meta.Add(new("Dimensions", $"{c.Width} × {c.Height}"));
                if (c.Ocr is { Length: > 0 } read) meta.Add(new("Text", $"{read.Split('\n').Length:N0} line{(read.Contains('\n') ? "s" : "")} (Ctrl+Shift+C copies)"));
                break;
            case ClipKind.File: meta.Add(new("Files", c.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ToString(CultureInfo.CurrentCulture))); break;
            default:
                int words = c.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                meta.Add(new("Characters", $"{c.Text.Length:N0} · {words:N0} words"));
                break;
        }
        if (c.Rich != 0) meta.Add(new("Formats", "Text, " + RichClip.Label(c.Rich)));
        meta.Add(new("Copied", c.Created.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        if (c.Pinned) meta.Add(new("Pinned", "Yes"));
        InfoRows.ItemsSource = meta.Take(7).ToList();
        InfoPanel.Visibility = Visibility.Visible;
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
                    bmp.DecodePixelWidth = Math.Clamp(c.Width, 1, 900);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    DetailImage.Source = bmp;
                }
                catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException) { }
            }
        }
        else if (c.Kind == ClipKind.Color && ColorFormats.Parse(c.Text) is { } color)
        {
            DetailText.Visibility = Visibility.Collapsed;
            DetailImage.Source = Swatch(ToColor(color), 200);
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
        FooterPrimary.Visibility = primary.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        FooterPrimaryText.Text = Truncate(primary, 40);
        string left;
        bool pill = Mode != Mode.Root;
        switch (Mode)
        {
            case Mode.Clipboard:
                var label = Array.Find(ClipFilters, f => f.Kind == clipFilter).Label ?? "All";
                left = $"{clips.Count} item{(clips.Count == 1 ? "" : "s")}" + (clipFilter == null ? "" : $" · {label}") + (pasteStack.Count == 0 ? "" : $" · stack {pasteStack.Count}");
                break;
            case Mode.Emoji:
                left = SelectedHit switch { { Kind: Kind.Emoji } e => Capitalized(e.Subtitle), { Kind: Kind.Command } c => c.Subtitle, _ => "Emoji" };
                break;
            case Mode.CalcHistory:
                left = $"{hits.Count} calculation{(hits.Count == 1 ? "" : "s")}";
                break;
            case Mode.Fonts:
                left = FontCatalog.Families == null ? "Loading fonts…" : $"{hits.Count} font{(hits.Count == 1 ? "" : "s")}";
                break;
            case Mode.Ai:
                left = ChatFooter();
                break;
            case Mode.Windows or Mode.Running:
                left = WindowsFooter();
                break;
            case Mode.Snippets:
                left = SnippetFooter();
                break;
            case Mode.Prompt:
                left = "Esc to cancel";
                break;
            case Mode.ScriptOutput:
                left = ScriptFooter();
                break;
            case Mode.Menu or Mode.Screenshots or Mode.Displays or Mode.Uninstall:
                left = DesktopFooter();
                break;
            case Mode.Logos:
                left = LogoFooter(); // PaletteWindow.Grids.cs
                break;
            case Mode.Extension:
                left = ExtensionFooter();
                break;
            case Mode.Store:
                left = StoreFooter();
                break;
            case Mode.Run:
                left = RunFooter();
                break;
            case Mode.Mixer:
                left = MixerFooter(); // PaletteWindow.Mixer.cs
                break;
            case Mode.Stocks:
                left = StockFooter(); // PaletteWindow.Stocks.cs
                break;
            default:
                left = Query.Length == 0 ? $"{Settings.Data.Hotkey} twice for Clipboard" : "";
                break;
        }
        FooterLeftPill.Visibility = pill && left.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FooterLeftText.Visibility = !pill && left.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FooterLeftPillText.Text = left;
        FooterLeftText.Text = left;
        UpdateFooterPillClick(); // clickable where Tab cycles a filter (PaletteWindow.Mouse.cs)
    }

    // ---- Actions -----------------------------------------------------------------------------

    /// <summary>The app the palette was opened over, for "Paste to Notepad". Looked up once per
    /// opening, and only when a clipboard item asks.</summary>
    private string? PreviousAppName()
    {
        if (!previousAppResolved)
        {
            previousAppResolved = true;
            try { previousAppName = Processes.WindowAppName(previousForeground); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { previousAppName = null; }
        }
        return previousAppName;
    }

    /// <summary>Actions for the selection. Index 0 runs on ↵, 1 on Ctrl+↵, 2 on Shift+↵; every action's
    /// shortcut also works straight from the list.</summary>
    private List<PaletteAction> Actions()
    {
        if (Mode == Mode.Ai) return ChatActions();
        var list = BaseActions();
        AddMoreActions(list);
        AddDesktopActions(list);
        AddPhase5Actions(list); // disable, Copy Deeplink, favourites order (PaletteWindow.Ergonomics.cs)
        AddLinkActions(list); // Save as Quicklink (PaletteWindow.Quicklinks.cs)
        AddQuickLookAction(list); // Ctrl+Y (PaletteWindow.QuickLook.cs)
        AddSendToAiAction(list); // Ctrl+Shift+A on clipboard items and files (PaletteWindow.AiContext.cs)
        return list;
    }

    private List<PaletteAction> BaseActions()
    {
        if (Mode is Mode.Windows or Mode.Running) return WindowModeActions();
        if (Mode == Mode.Extension) return ExtensionActions();
        if (Mode == Mode.Store) return StoreActions();
        if (Mode == Mode.Prompt) return PromptActions();
        if (Mode == Mode.ScriptOutput) return ScriptOutputActions();
        if (RunActionsFor(SelectedHit) is { } runActions) return runActions; // Run rows, custom run commands (PaletteWindow.Run.cs)
        if (StockActionsFor(SelectedHit) is { } stockActions) return stockActions; // quotes, root search's price card (PaletteWindow.Stocks.cs)
        if (GameActionsFor(SelectedHit) is { } gameActions) return gameActions; // Steam and Epic games (PaletteWindow.Games.cs)
        if (Mode == Mode.Mixer) return MixerActions(); // PaletteWindow.Mixer.cs
        if (Mode is Mode.Menu or Mode.Displays or Mode.Uninstall) return DesktopModeActions();
        if (Mode == Mode.Clipboard || SelectedHit?.Kind == Kind.Clipboard)
        {
            if (SelectedClip is not { } c) return new();
            var target = PreviousAppName();
            var list = new List<PaletteAction>
            {
                new(target != null ? $"Paste to {target}" : "Paste", "↵", () => PasteClip(c, plain: false)),
                new("Copy to Clipboard", "Ctrl+↵", () => { ClipboardHistory.Shared.Copy(c); HidePalette(); Hud.Show("Copied to clipboard"); }),
                new(c.Kind == ClipKind.Image ? "Paste Text in Image" : "Paste as Plain Text", "Shift+↵", () => PasteClip(c, plain: true)),
            };
            ArrangeClipActions(list, c); // ↵ pastes or copies (a setting), Paste as Rich Text: ClipboardHistory.Rich.cs
            var text = c.Text.Trim();
            if (c.Kind == ClipKind.Link && Uri.TryCreate(text, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
            {
                list.Add(new("Open Link", "Ctrl+O", () => { HidePalette(); ShellOpen(url.AbsoluteUri); }));
            }
            if (c.Kind == ClipKind.File)
            {
                var files = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                list.Add(new("Open", "Ctrl+O", () => { HidePalette(); foreach (var f in files) ShellOpen(f); }));
                if (files.Length > 0) list.Add(new("Show in Explorer", "Ctrl+Shift+O", () => { HidePalette(); ShowInExplorer(files[0]); }));
            }
            AddClipExtras(list, c);
            list.Add(new(c.Pinned ? "Unpin" : "Pin", "Ctrl+P", () => { ClipboardHistory.Shared.SetPinned(c.Id, !c.Pinned); Refresh(keepSelection: true); }));
            if (c.Kind is ClipKind.Text or ClipKind.Link or ClipKind.Color)
            {
                list.Add(new("Save as Snippet", "Ctrl+S", () =>
                {
                    var title = ClipTitle(c);
                    var rich = c.Rich != 0 ? ClipboardHistory.Shared.Rich(c) : null; // keeps its formatting (Snippets.Rich.cs)
                    SnippetStore.Shared.Add(title.Length > 40 ? title[..40] : title, c.Text.ReplaceLineEndings("\n"), rich: rich);
                    Hud.Show(rich != null ? "Saved as snippet, with its formatting" : "Saved as snippet");
                }));
            }
            if (Mode == Mode.Clipboard) list.Add(new("Filter by Type", "Ctrl+T", () => CycleClipFilter(1)));
            list.Add(new("Delete", "Ctrl+D", () => { ClipboardHistory.Shared.Delete(c.Id); clipThumbs.Remove(c.Id); Refresh(keepSelection: true); }));
            list.Add(new("Delete All Unpinned", "Ctrl+Shift+D", () => { ClipboardHistory.Shared.ClearUnpinned(); Refresh(); }));
            AddClipboardMore(list, c); // Paste as PNG, Share…, delete the last hour or day (PaletteWindow.ClipExtras.cs)
            return list;
        }
        if (SelectedHit is not { } hit) return new();
        if (IsScript(hit.Action)) return ScriptActions(hit);
        if (hit.Action.StartsWith("ext:", StringComparison.Ordinal)) return ExtensionRootActions(hit);
        switch (hit.Kind)
        {
            case Kind.App:
                if (hit.Action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return new()
                    {
                        new("Open", "↵", () => Open(hit)),
                        new("Copy App ID", "Ctrl+↵", () => Copy(hit.Action[Providers.AppsFolderPrefix.Length..])),
                        new("Copy Name", "Ctrl+Shift+C", () => Copy(hit.Title)),
                    };
                }
                return new()
                {
                    new("Open", "↵", () => Open(hit)),
                    new("Show in Explorer", "Ctrl+↵", () => { HidePalette(); ShowInExplorer(hit.Action); }),
                    new("Copy Path", "Shift+↵", () => Copy(hit.Action)),
                    new("Copy Name", "Ctrl+Shift+C", () => Copy(hit.Title)),
                    new("Run as Administrator", "Ctrl+Shift+↵", () => Open(hit, admin: true)),
                };
            case Kind.File:
                return FileActions(hit);
            case Kind.Logo:
                return LogoActions(hit);
            case Kind.Calc or Kind.Convert or Kind.Glance:
                var value = hit.Action.StartsWith("copy:", StringComparison.Ordinal) ? hit.Action[5..] : hit.Title;
                var answerActions = new List<PaletteAction> { new($"Copy {value}", "↵", () => Copy(value)), new($"Paste {value}", "Ctrl+↵", () => PasteText(value)) };
                // "1.234.567,5" shown with the region's separators: the same number without them (Answers/CalcNumbers.cs).
                if (hit.Kind == Kind.Calc && CalcNumbers.Format is { } nf && CalcNumbers.Unformatted(value, nf) is var plain && plain != value)
                    answerActions.Insert(1, new("Copy Unformatted Answer", "Ctrl+Shift+↵", () => Copy(plain)));
                // "2*(3+4) = 14", "100 usd = 136.11 CAD": the sum and its answer, for a note or a chat.
                if (Query.Trim() is { Length: > 0 } question && Mode == Mode.Root)
                    answerActions.Add(new("Copy Question and Answer", "Ctrl+Shift+C", () => Copy($"{question} = {value}")));
                return answerActions;
            case Kind.Emoji:
                return EmojiActions(hit); // skin tones, pins, keywords, Paste and Keep Open (PaletteWindow.Emoji.cs)
            case Kind.Setting:
                return new() { new("Open", "↵", () => Open(hit)), new("Copy Command", "Ctrl+↵", () => Copy(hit.Action["setting:".Length..])) };
            case Kind.Snippet:
                if (SnippetStore.Shared.ForAction(hit.Action) is not { } snippet) return new();
                var snippetActions = SnippetActions(snippet);
                if (Mode == Mode.Root) snippetActions[0] = snippetActions[0] with { Run = () => Open(hit) }; // recents and ranking learn it
                return snippetActions;
            case Kind.Quicklink when QuicklinkFor(hit.Action) is { } link:
                var arg = QuicklinkArgument(hit.Action);
                var where = link.Target(arg);
                var quicklink = new List<PaletteAction>
                {
                    new(link.IsFile ? "Open" : where.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "Open in Browser" : "Open", "↵", () => Open(hit)),
                    new(link.IsFile ? "Copy Path" : "Copy Link", "Ctrl+↵", () => Copy(where)),
                };
                if (link.IsFile) quicklink.Add(new("Show in Explorer", "Shift+↵", () => { HidePalette(); ShowInExplorer(where); }));
                quicklink.Add(new("Copy Name", "Ctrl+Shift+C", () => Copy(link.Name))); // ROADMAP 6.24
                return quicklink;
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
        if (index < 0 || index >= list.Count) return;
        NoteUse();
        list[index].Run();
    }

    /// <summary>↵ runs the first action; a modified ↵ runs the action with that shortcut, or by position
    /// (Ctrl+↵ second, Shift+↵ third) when none claims it.</summary>
    private void RunEnter(ModifierKeys mods)
    {
        var list = Actions();
        if (list.Count == 0) return;
        if (mods == ModifierKeys.None) { NoteUse(); list[0].Run(); return; }
        if (list.FirstOrDefault(a => a.Matches(Key.Enter, mods)) is { } match) { NoteUse(); match.Run(); return; }
        int i = mods == ModifierKeys.Control ? 1 : mods == ModifierKeys.Shift ? 2 : -1;
        if (i >= 0 && i < list.Count) { NoteUse(); list[i].Run(); }
    }

    private void Open(Hit hit, bool admin = false)
    {
        if (OpenDesktop(hit) || OpenPhase5(hit) || OpenProductivity(hit) || OpenQuicklinkCommand(hit) || OpenRun(hit, admin) || OpenOps(hit) || OpenGame(hit) || OpenMixer(hit) || OpenStock(hit)) return;
        if (hit.Kind != Kind.Glance) Remember(hit);
        var action = hit.Action;
        if (action.StartsWith("bang:", StringComparison.Ordinal)) { SetQuery("!" + action[5..] + " "); Refresh(); return; }
        if (action == "hint:quicklink") { SetQuery(Query.Trim() + " "); Refresh(); return; }
        if (action.StartsWith("quicklink:", StringComparison.Ordinal))
        {
            if (QuicklinkFor(action) is not { } link) return;
            if (OpenQuicklinkWithArguments(link, action)) return; // several arguments, options, a default: asked one by one
            bool typed = action.Contains('\u001f');
            if (link.TakesArgument && !typed && link.Keyword.Length > 0)
            {
                SetQuery(link.Keyword + " "); // ask for the argument right in the field
                Refresh();
                return;
            }
            RecordChoice(link.Action);
            HidePalette();
            var argument = QuicklinkArgument(action);
            void Go(string selection)
            {
                try { link.Open(argument, selection); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Hud.Show($"Couldn't open {link.Name}: {e.Message}");
                }
            }
            if (link.UsesSelection) SelectionReader.Read(previousForeground, Dispatcher, Go); else Go("");
            return;
        }
        if (action.StartsWith("snippet:", StringComparison.Ordinal))
        {
            if (SnippetStore.Shared.ForAction(action) is not { } snippet) return;
            RecordChoice(action);
            InsertSnippet(snippet);
            return;
        }
        if (action == "cmd:snippet-create") { CreateSnippet(); return; }
        if (OpenAi(action)) return; // Ask AI, AI commands, agents, Search Selection, screen awareness
        if (action.StartsWith("cmd:files:", StringComparison.Ordinal))
        {
            Enter(Mode.Files);
            SetQuery(action[10..]);
            SearchBox.CaretIndex = Query.Length;
            Refresh();
            return;
        }
        if (IsScript(action)) { RunScriptHit(hit); return; }
        if (ModeInfo.ForCommand(action) is { } target) { Enter(target); return; }
        if (action.StartsWith("ext:", StringComparison.Ordinal)) { OpenExtension(action); return; }
        if (action.StartsWith("copy:", StringComparison.Ordinal)) { Copy(action[5..]); return; }
        if (action.StartsWith("cmd:", StringComparison.Ordinal))
        {
            switch (action)
            {
                case "cmd:caffeinate":
                    RecordChoice(action);
                    HidePalette();
                    Hud.Show(Caffeinate.Toggle() ? "Caffeinated: the PC and its display stay awake" : "Caffeinate off");
                    break;
                case "cmd:ocr-clipboard":
                    RecordChoice(action);
                    var png = ClipboardHistory.ReadClipboardImage(); // on the UI thread: the clipboard is STA-only
                    HidePalette();
                    if (png == null) Hud.Show("No image on the clipboard"); else CopyTextFromImages(new[] { png });
                    break;
                case "cmd:ocr-screen":
                    RecordChoice(action);
                    HidePalette();
                    if (Messages == null) break; // --selftest: no message window
                    if (ScreenText.CaptureArea(Messages, Dispatcher, png => CopyTextFromImages(new[] { png })) is { } problem) Hud.Show(problem);
                    break;
                case "cmd:pick-color":
                    RecordChoice(action);
                    HidePalette();
                    PickColor();
                    break;
                case "cmd:settings": HidePalette(); OpenSettingsRequested?.Invoke(); break;
                case "cmd:welcome": HidePalette(); WelcomeTourRequested?.Invoke(); break;
                case "cmd:reload": AppCatalog.Forget(); ReloadIndexes(c => Hud.Show($"Reloaded: {c.GetValueOrDefault("apps")} apps")); break; // a fresh look at every app
                case "cmd:quit": QuitRequested?.Invoke(); break;
            }
            return;
        }
        if (action == WindowLayouts.SaveAction) { RecordChoice(action); SaveCurrentLayout(); return; } // asks for a name (PaletteWindow.Layouts.cs)
        RecordChoice(action);
        HidePalette();
        if (action.StartsWith(WindowLayouts.Prefix, StringComparison.Ordinal)) { WindowLayouts.Run(action, Dispatcher); return; }
        if (action.StartsWith("sys:", StringComparison.Ordinal))
        {
            if (SystemCommands.Run(action[4..], previousForeground) is { } message) Hud.Show(message);
            return;
        }
        if (action.StartsWith("window:", StringComparison.Ordinal))
        {
            // On the window the palette was opened over (hidden first, so that window is in front again).
            if (WindowCommands.Run(action[7..], previousForeground) is { } problem) Hud.Show(problem);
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

    private static void ShellOpen(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Hud.Show(e.Message); }
    }

    private static void ShowInExplorer(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { Hud.Show(e.Message); }
    }

    private void Remember(Hit hit)
    {
        if (hit.Kind is not (Kind.App or Kind.Setting or Kind.Command or Kind.Window or Kind.Quicklink or Kind.System or Kind.Snippet)) return;
        if (hit.Action.StartsWith("hint:", StringComparison.Ordinal) || hit.Action.StartsWith("cmd:ai:", StringComparison.Ordinal)
            || hit.Action.StartsWith("prompt:", StringComparison.Ordinal) || hit.Action.StartsWith("emoji-ai:", StringComparison.Ordinal) || hit.Action == "cmd:snippet-create") return;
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
        // Plain text of an image is the text in it (OCR), not its "Image 1831×770" label, as on the Mac.
        if (plain && c.Kind == ClipKind.Image)
        {
            if (c.Ocr == null) { ClipboardHistory.Shared.RecognizePendingImages(); Hud.Show("Still reading the text in this image: try again in a moment"); return; }
            if (c.Ocr.Length == 0) { Hud.Show("No text found in this image"); return; }
            ClipboardHistory.CopyUnrecorded(c.Ocr);
            HidePalette();
            Paste.Into(previousForeground, Dispatcher);
            return;
        }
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

    // ---- Action panel (Ctrl+K) ---------------------------------------------------------------

    private bool ActionsOpen => ActionPanel.Visibility == Visibility.Visible;

    private void OpenActions()
    {
        HideHints();
        var list = Actions();
        if (list.Count == 0) return;
        panelAll = list;
        actionFilter = "";
        ActionTitle.Text = SelectedClip is { } c ? ClipTitle(c) : SelectedHit?.Title ?? Mode.Title();
        ApplyActionFilter();
        // Long lists scroll inside the panel; it never covers the search field.
        ActionPanel.MaxHeight = Math.Max(120, ContentArea.ActualHeight - 8);
        ActionPanel.Visibility = Visibility.Visible;
        ActionsOpened(); // the mouse's state for the panel (PaletteWindow.Mouse.cs)
        // Raycast crossfades the panel in over a couple of frames; the list behind stays as it is.
        ActionPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(70)));
    }

    private void CloseActions()
    {
        if (ActionPanel.Visibility != Visibility.Visible) return;
        ActionPanel.BeginAnimation(OpacityProperty, null);
        ActionPanel.Visibility = Visibility.Collapsed;
        ActionList.ItemsSource = null;
    }

    /// <summary>Type-to-filter, as in Raycast: every typed word must appear in the action's title.</summary>
    private void ApplyActionFilter()
    {
        var words = actionFilter.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = ActionSections.Arrange(words.Length == 0 ? panelAll : panelAll.Where(a => words.All(w => a.Title.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList());
        ActionList.ItemsSource = shown;
        ActionList.SelectedIndex = shown.Count > 0 ? 0 : -1;
        ActionFilterText.Inlines.Clear();
        if (actionFilter.Length == 0)
        {
            ActionFilterText.Inlines.Add(new Run("Search for actions…") { Foreground = PaletteTheme.Current.Tertiary });
        }
        else
        {
            ActionFilterText.Inlines.Add(new Run(actionFilter));
            if (shown.Count == 0) ActionFilterText.Inlines.Add(new Run("   no matching actions") { Foreground = PaletteTheme.Current.Tertiary, FontSize = 12 });
        }
    }

    private void RunActionFromPanel(int i)
    {
        var list = ActionList.ItemsSource as List<PaletteAction>;
        CloseActions();
        if (list != null && i >= 0 && i < list.Count) { NoteUse(); list[i].Run(); }
    }

    private void MovePanel(int delta)
    {
        if (ActionList.Items.Count == 0) return;
        ActionList.SelectedIndex = Math.Clamp(ActionList.SelectedIndex + delta, 0, ActionList.Items.Count - 1);
        ActionList.ScrollIntoView(ActionList.SelectedItem);
    }

    // ---- Ctrl number hints -------------------------------------------------------------------

    /// <summary>The first row on screen.</summary>
    private int FirstVisibleRow() => Results.FirstVisibleIndex;

    private void ShowHints()
    {
        if (!shown || ActionsOpen || hintsSuppressed || !Keyboard.IsKeyDown(Key.LeftCtrl) && !Keyboard.IsKeyDown(Key.RightCtrl)) return;
        int top = FirstVisibleRow();
        for (int i = 0; i < 9 && top + i < rows.Count; i++)
        {
            rows[top + i].NumberHint = (i + 1).ToString(CultureInfo.InvariantCulture);
            hinted.Add(rows[top + i]);
        }
    }

    private void HideHints()
    {
        hintTimer.Stop();
        foreach (var r in hinted) r.NumberHint = null;
        hinted.Clear();
    }

    /// <summary>The hotkey itself may involve Ctrl (Ctrl+Space): no hints until Ctrl is let go.</summary>
    private void SuppressHints()
    {
        HideHints();
        hintsSuppressed = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    // ---- Keys --------------------------------------------------------------------------------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (RecordHotkeyKeyDown(key, e.IsRepeat, e.Timestamp)) { e.Handled = true; return; } // Record Hotkey… (PaletteWindow.HotkeyRecord.cs)
        var mods = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt | ModifierKeys.Windows);
        e.Handled = HandleKey(key, mods, e.IsRepeat);
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (RecordHotkeyKeyUp(key, e.Timestamp)) { e.Handled = true; return; }
        if (key is Key.LeftCtrl or Key.RightCtrl)
        {
            HideHints();
            if (!Keyboard.IsKeyDown(Key.LeftCtrl) && !Keyboard.IsKeyDown(Key.RightCtrl)) hintsSuppressed = false;
        }
    }

    /// <summary>While Ctrl+K is open, typing filters the actions instead of the search.</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!ActionsOpen) return;
        e.Handled = true;
        if (e.Text.Length == 0 || e.Text.Any(char.IsControl)) return;
        actionFilter += e.Text;
        ApplyActionFilter();
    }

    /// <summary>Text-editing chords stay with the search field even if an action claims the key.</summary>
    /// <summary>Keys the search field keeps (caret moves, select all, copy, paste, undo): never an action's shortcut.</summary>
    internal static bool IsEditingChord(Key key, ModifierKeys mods) =>
        key is Key.Left or Key.Right or Key.Home or Key.End or Key.Back or Key.Delete or Key.Insert
        || (mods == ModifierKeys.Control && key is Key.A or Key.C or Key.V or Key.X or Key.Z or Key.Y)
        || (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key is Key.Z);

    private bool HandleKey(Key key, ModifierKeys mods, bool repeat)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl)
        {
            // Ctrl alone, held for a beat: number hints on the visible rows.
            // (Keyboard.Modifiers may or may not include the Ctrl being pressed yet: accept both.)
            if ((mods & ~ModifierKeys.Control) == ModifierKeys.None && !repeat && !hintsSuppressed && !ActionsOpen) { hintTimer.Stop(); hintTimer.Start(); }
            return false;
        }
        if (key is Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return false;
        HideHints();
        Results.ClearHover(); // the keys have the list until the pointer moves again (ResultsList.Hover.cs)

        if (ActionsOpen) return HandlePanelKey(key, mods);
        if (CompactKey(key, mods)) return true; // ↓ shows the list in compact mode
        if (HandleProductivityKey(key, mods)) return true; // F1, Ctrl+Shift+/: the manual (PaletteWindow.Productivity.cs)
        if (HandleQuickLookKey(key, mods)) return true; // Ctrl+Y (PaletteWindow.QuickLook.cs)
        if (HandlePhase5Key(key, mods)) return true; // Shift+Esc, Alt+J/K, Ctrl+Alt+↑↓, Ctrl+Shift+D on an app
        if (Mode == Mode.Extension && HandleExtensionKey(key, mods) is { } extensionHandled) return extensionHandled;
        if (Mode == Mode.Ai && HandleChatKey(key, mods)) return true;
        if (HandleScriptKey(key, mods)) return true;
        if (HandleRunKey(key, mods)) return true; // Tab in the Run mode
        if (HandleGridKey(key, mods)) return true; // Brand Icons and Screenshots tiles: arrows in two dimensions

        if (mods == ModifierKeys.Alt && key is Key.Up or Key.Down) { JumpSection(key == Key.Down ? 1 : -1); return true; }
        if (mods == ModifierKeys.Shift && key == Key.Tab && Mode is Mode.Root or Mode.Files) { TitleIntoSearch(); return true; }

        switch (key)
        {
            case Key.Escape:
                // Esc clears the text and leaves the mode in one press, then closes; or closes at once (Settings).
                if (Settings.Data.EscapeCloses) HidePalette();
                else if (Mode != Mode.Root || Query.Length > 0) Enter(Mode.Root);
                else HidePalette();
                return true;
            // The emoji grid: arrows move in two dimensions (the field's caret stays put, as on the Mac).
            case Key.Left or Key.Right when Mode == Mode.Emoji && mods == ModifierKeys.None:
                Move(key == Key.Right ? 1 : -1);
                return true;
            case Key.Up or Key.Down when Mode == Mode.Emoji && mods == ModifierKeys.None:
                Select(Results.Neighbor(Results.SelectedIndex, key == Key.Down));
                SelectionChanged();
                return true;
            case Key.Down when mods == ModifierKeys.None: Move(1); return true;
            case Key.Up when mods == ModifierKeys.None: if (!RecallOlderQuery()) Move(-1); return true;
            case Key.PageDown when mods == ModifierKeys.None: Move(8); return true;
            case Key.PageUp when mods == ModifierKeys.None: Move(-8); return true;
            // Ctrl+N moves down (the Mac's ⌃N), except in Search Snippets, where it creates one (the Mac's ⌘N).
            case Key.N when mods == ModifierKeys.Control && Mode == Mode.Snippets: CreateSnippet(); return true;
            case Key.N when mods == ModifierKeys.Control: Move(1); return true;
            case Key.Enter:
                RunEnter(mods);
                return true;
            case Key.Tab when Mode == Mode.Root && mods == ModifierKeys.None:
                if (ModeForKeyword(Query.Trim().ToLowerInvariant()) is { } jump) { Enter(jump); return true; }
                if (SelectedHit is { } hit)
                {
                    if (ModeInfo.ForCommand(hit.Action) is { } target) { Enter(target); return true; }
                    if (hit.Action.StartsWith("bang:", StringComparison.Ordinal) || hit.Action == "hint:quicklink") { Open(hit); return true; }
                }
                // Otherwise Tab asks AI about what you typed ("Ask AI ⇥").
                if (Query.Trim() is { Length: > 0 } question && AiProviders.IsOn(Settings.Data)) { LeaveAgent(); Enter(Mode.Ai); SendAi(question); }
                return true;
            case Key.Tab when Mode == Mode.Files && mods == ModifierKeys.None:
                FilesTab();
                return true;
            case Key.Tab when Mode == Mode.Clipboard:
                CycleClipFilter(mods == ModifierKeys.Shift ? -1 : 1);
                return true;
            case Key.Tab when Mode == Mode.Snippets:
                CycleSnippetTag(mods == ModifierKeys.Shift ? -1 : 1);
                return true;
            case Key.Tab when Mode == Mode.Stocks:
                PickStockRange(stockRange + (mods == ModifierKeys.Shift ? -1 : 1));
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
            }
            // Ctrl+1…9 count from the first visible row, matching the hints shown while Ctrl is held.
            int n = key is >= Key.D1 and <= Key.D9 ? key - Key.D0 : key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad0 : 0;
            if (n > 0)
            {
                int i = FirstVisibleRow() + n - 1;
                if (i < rows.Count)
                {
                    Results.SelectedIndex = i;
                    SelectionChanged();
                    RunAction(0);
                }
                return true;
            }
        }
        // Any action's own shortcut runs it straight from the list (Ctrl+D, Ctrl+O, Ctrl+P, Ctrl+T…), as in Raycast.
        if (mods != ModifierKeys.None && !IsEditingChord(key, mods) && Actions().FirstOrDefault(a => a.Matches(key, mods)) is { } action)
        {
            NoteUse();
            action.Run();
            return true;
        }
        if (key == Key.P && mods == ModifierKeys.Control) { Move(-1); return true; } // the Mac's ⌃P, when Ctrl+P isn't an action here
        return false; // the field handles typing, Ctrl+A/C/X/V/Z, Ctrl+←/→, IME
    }

    private bool HandlePanelKey(Key key, ModifierKeys mods)
    {
        switch (key)
        {
            case Key.Down when mods == ModifierKeys.None:
            case Key.N when mods == ModifierKeys.Control:
                MovePanel(1);
                return true;
            case Key.Up when mods == ModifierKeys.None:
            case Key.P when mods == ModifierKeys.Control:
                MovePanel(-1);
                return true;
            case Key.PageDown: MovePanel(8); return true;
            case Key.PageUp: MovePanel(-8); return true;
            case Key.Enter when mods == ModifierKeys.None:
                RunActionFromPanel(ActionList.SelectedIndex);
                return true;
            case Key.Escape:
                if (actionFilter.Length > 0) { actionFilter = ""; ApplyActionFilter(); } else CloseActions();
                return true;
            case Key.K when mods == ModifierKeys.Control:
                CloseActions();
                return true;
            case Key.Back:
                if (actionFilter.Length > 0) { actionFilter = actionFilter[..^1]; ApplyActionFilter(); }
                return true;
        }
        // An action's own shortcut runs it from the panel too (Ctrl+↵, Shift+↵, Ctrl+D…).
        if (mods != ModifierKeys.None && panelAll.FirstOrDefault(a => a.Matches(key, mods)) is { } action)
        {
            CloseActions();
            NoteUse();
            action.Run();
            return true;
        }
        // Plain (or shifted) keys produce text, which OnPreviewTextInput turns into the filter;
        // everything else is swallowed so the search field behind doesn't change.
        bool typing = mods is ModifierKeys.None or ModifierKeys.Shift
            && key is not (Key.Left or Key.Right or Key.Home or Key.End or Key.Delete or Key.Insert or Key.Tab);
        return !typing;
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

    /// <summary>The first root result for a query, its section header and its answer card, as the list would draw it.</summary>
    public (Hit? Hit, string? Section, AnswerCard? Card) TestAnswer(string text)
    {
        TestQuery(text);
        return (hits.FirstOrDefault(), rows.FirstOrDefault()?.Section, rows.FirstOrDefault()?.Card);
    }

    /// <summary>The section headers in order (blank for none), for --selftest.</summary>
    public List<string> TestSections(string text)
    {
        TestQuery(text);
        return rows.Where(r => r.Section != null).Select(r => r.Section!).ToList();
    }

    /// <summary>For --snapshot: the palette as if `text` had been typed into an empty root search (keyword
    /// jumps and paths included), optionally with Ctrl+K open.</summary>
    internal void SnapshotState(string text, bool actions)
    {
        CloseActions();
        Enter(Mode.Root);
        SearchBox.Text = text;
        SearchBox.CaretIndex = SearchBox.Text.Length;
        if (actions) OpenActions();
    }

    /// <summary>The Ctrl+K list for the first result of a query: "Title [Ctrl+↵]".</summary>
    public List<string> TestActions(string text)
    {
        TestQuery(text);
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Count > 0 ? 0 : -1;
        return Actions().Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{string.Join(" ", a.Keycaps)}]").ToList();
    }
}
