// The Settings window (layout in SettingsWindow.xaml, look in SettingsTheme.xaml). Every change is written
// to settings.json straight away, as on the Mac. Pages: General, Palette, Clipboard, Quicklinks, Snippets, Window
// Management, Keywords & Aliases, AI, About; "Find a setting" searches every card's header, description and keywords.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>One Auto Quit rule: the exe, and how long it may sit unused ("30 min").</summary>
public sealed class AutoQuitRow
{
    public static readonly (string Label, double Minutes)[] ChoiceList = { ("5 min", 5), ("15 min", 15), ("30 min", 30), ("1 h", 60), ("2 h", 120), ("4 h", 240) };
    public IReadOnlyList<string> Choices { get; } = ChoiceList.Select(c => c.Label).ToList();
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public string After { get; set; } = "30 min";
    public double Minutes => ChoiceList.FirstOrDefault(c => c.Label == After) is { Label: not null } c ? c.Minutes : 30;
    public static string LabelFor(double minutes) => ChoiceList.OrderBy(c => Math.Abs(c.Minutes - minutes)).First().Label;
}

/// <summary>A quicklink as listed: glyph, name, where it points, keyword.</summary>
public sealed class QuicklinkRow
{
    public QuicklinkRow(Quicklink link)
    {
        Link = link;
        Glyph = link.IsFile ? (Directory.Exists(SafeTarget(link)) ? "" : "") : link.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "" : "";
        Detail = link.Url + (link.Tags.Count > 0 ? "   ·   " + string.Join(" ", link.Tags.Select(t => "#" + t)) : "")
                 + (string.IsNullOrWhiteSpace(link.OpenWith) ? "" : "   ·   with " + System.IO.Path.GetFileNameWithoutExtension(link.OpenWith));
    }
    private static string SafeTarget(Quicklink l) { try { return l.Target(); } catch (ArgumentException) { return ""; } }
    public Quicklink Link { get; }
    public string Glyph { get; }
    public string Name => Link.Name.Trim().Length > 0 ? Link.Name : "Untitled";
    public string Url => Link.Url;
    public string Keyword => Link.Keyword;
    public Visibility KeywordVisibility => Link.Keyword.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Detail { get; }
}

/// <summary>A custom window layout as edited: its fractions shown as percents ("60").</summary>
public sealed class LayoutRow
{
    public Guid Id { get; init; }
    public string Name { get; set; } = "";
    public string X { get; set; } = "0";
    public string Y { get; set; } = "0";
    public string Width { get; set; } = "50";
    public string Height { get; set; } = "100";

    public static LayoutRow From(WindowLayout l) => new() { Id = l.Id, Name = l.Name, X = Percent(l.X), Y = Percent(l.Y), Width = Percent(l.Width), Height = Percent(l.Height) };

    private static string Percent(double fraction) => Math.Round(fraction * 100, 1).ToString(CultureInfo.CurrentCulture);

    /// <summary>Back to fractions; a box that doesn't hold a number keeps the value it had (`before`).</summary>
    public WindowLayout ToLayout(WindowLayout? before)
    {
        static double Read(string text, double fallback, double min, double max) =>
            double.TryParse(text.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.CurrentCulture, out var p) && double.IsFinite(p) ? Math.Clamp(p / 100, min, max) : fallback;
        return new WindowLayout
        {
            Id = Id, Name = Name.Trim(),
            X = Read(X, before?.X ?? 0, 0, 0.99), Y = Read(Y, before?.Y ?? 0, 0, 0.99),
            Width = Read(Width, before?.Width ?? 0.5, 0.01, 1), Height = Read(Height, before?.Height ?? 1, 0.01, 1),
        };
    }
}

/// <summary>A snippet as listed: pin or quote glyph, name, the first line of its text, keyword.</summary>
public sealed class SnippetRow
{
    internal SnippetRow(Snippet s)
    {
        Id = s.Id;
        Name = s.Name;
        Keyword = s.Keyword;
        Pinned = s.Pinned;
        Glyph = s.Pinned ? "\uE718" : "\uE70B";
        var firstLine = s.Text.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
        FirstLine = firstLine.Length == 0 ? "Empty" : firstLine.Length > 120 ? firstLine[..120] : firstLine;
        Detail = (firstLine.Length > 120 ? firstLine[..120] : firstLine) + (s.Tags.Count > 0 ? "   ·   " + string.Join(" ", s.Tags.Select(t => "#" + t)) : "")
                 + (s.Rich != null ? "   ·   formatted" : "");
    }
    public Guid Id { get; }
    public string Glyph { get; }
    public string Name { get; }
    /// <summary>The name in the list: "Untitled" for an empty one.</summary>
    public string ListName => Name.Trim().Length > 0 ? Name : "Untitled";
    public string Keyword { get; }
    public bool Pinned { get; }
    public Visibility KeywordVisibility => Keyword.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string FirstLine { get; }
    public string Detail { get; }
}

public sealed class AliasRow
{
    public string Title { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Action { get; init; } = "";
    public string Alias { get; set; } = "";
    public string Hotkey { get; set; } = "";
}

public partial class SettingsWindow : Window
{
    /// <summary>The pages in sidebar order, in the Mac's groups, with their titles, subtitles and tiles (shared/settings-pages.json),
    /// then one per installed extension under "Extensions" (SettingsWindow.ExtensionPages.cs). Import and Privacy are built in
    /// SettingsWindow.Parity.cs, Commands in SettingsWindow.Navigation.cs.</summary>
    private IReadOnlyList<NavEntry> Pages => pages ??= SettingsPages.Windows.Concat(ExtensionNavEntries()).ToList();
    private List<NavEntry>? pages;

    /// <summary>The page shown last, so reopening Settings goes back there (for this run of the app).</summary>
    private static string lastPage = "General";

    private readonly Func<IReadOnlyDictionary<string, int>> summary;
    private readonly Func<IReadOnlyList<Hit>> catalog;
    private readonly ObservableCollection<AutoQuitRow> autoQuitRows = new();
    private List<Quicklink> quicklinks = new();
    private List<AliasRow> aliasRows = new();
    private List<LayoutRow> layoutRows = new();
    private readonly Dictionary<string, TextBox> keywordBoxes = new();
    private bool loading;

    /// <summary>Releases the global hotkeys while a shortcut box records, so the current one can be pressed.</summary>
    public Action<bool>? SuspendHotkeys { get; set; }

    internal SettingsWindow(Func<IReadOnlyDictionary<string, int>> summary, Func<IReadOnlyList<Hit>> catalog)
    {
        this.summary = summary;
        this.catalog = catalog;
        Timed("InitializeComponent", InitializeComponent);
        // The .ico's largest picture for About and the title bar: WPF takes its first (16 px) one and stretches it to a blur.
        try
        {
            var frames = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/BetterPalette.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
            AboutIcon.Source = TitleIcon.Source = frames.OrderByDescending(f => f.PixelWidth).First();
        }
        catch (Exception e) when (e is IOException or NotSupportedException or InvalidOperationException) { }
        Timed("BuildExtensionsPage", BuildExtensionsPage);
        Timed("WireNavigation", WireNavigation); // the sidebar's groups, back and forward, the page header (SettingsWindow.Navigation.cs)
        SourceInitialized += (_, _) => ApplyBackdrop();
        Timed("BuildParityPages", BuildParityPages); // Import, Privacy, Script commands, Welcome Tour, managed settings (SettingsWindow.Parity.cs)
        Timed("Load", Load);
        Timed("Wire", Wire);
        Timed("BuildDesktopCards", BuildDesktopCards);
        Timed("BuildPhase5Cards", BuildPhase5Cards); // files, fallbacks, emoji, hotkey conflicts, disabled commands (SettingsWindow.Phase5.cs)
        Timed("BuildExtras", BuildExtras); // clipboard choices, export, script folders (SettingsWindow.Extras.cs)
        Timed("BuildRunCards", BuildRunCards); // General → Run: Win+R history, run history, custom run commands (SettingsWindow.Run.cs)
        Timed("BuildRootOptionCards", BuildRootOptionCards); // search sensitivity, app folders, app hotkey toggle, compact mode (SettingsWindow.RootOptions.cs)
        Timed("BuildSnippetChoices", BuildSnippetChoices); // Search Snippets' ↵, the expansion sound (SettingsWindow.Snippets.cs)
        Timed("BuildOpsCards", BuildOpsCards); // Diagnostics… (SettingsWindow.Ops.cs)
        Timed("BuildProductivityCards", BuildProductivityCards); // calculator grouping, clipboard, files, emoji, Auto Quit, scripts (SettingsWindow.Productivity.cs)
        Timed("BuildFeatureCards", BuildFeatureCards); // prefer an open tab… (SettingsWindow.Features.cs)
        Timed("BuildCommandsPage", BuildCommandsPage); // aliases, script commands and disabled commands move from Keywords, as the Mac has them (SettingsWindow.Navigation.cs)
        Timed("ApplyManagedLocks", ApplyManagedLocks);
        Timed("WireSnippetEditor", WireSnippetEditor); // Snippets' list and editor (SettingsWindow.SnippetEditor.cs)
        Timed("WireQuicklinkEditor", WireQuicklinkEditor); // Quicklinks' list and editor (SettingsWindow.QuicklinkEditor.cs)
        Timed("ShowPage", () => ShowPage(Pages.Any(p => p.Id == lastPage) ? lastPage : Pages[0].Id, remember: false));
    }

    /// <summary>--perf: how long each part of building the window takes (Perf.Trace, "settings:<part>").</summary>
    private static void Timed(string name, Action build)
    {
        if (Perf.Trace is not { } trace) { build(); return; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        build();
        trace("settings:" + name, sw.Elapsed.TotalMilliseconds);
    }

    // ---- Window chrome: Mica, light/dark caption buttons that follow Windows ------------------------

    private void ApplyBackdrop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        bool mica = Dwm.ApplyMica(hwnd, Dwm.AppsUseDarkTheme());
        if (HwndSource.FromHwnd(hwnd) is { } source)
        {
            if (source.CompositionTarget is { } target) target.BackgroundColor = mica ? Colors.Transparent : SystemColors.WindowColor;
            source.AddHook(WndProc);
        }
        // Without Mica (Windows 10, or 21H2), a solid base colour from the theme.
        if (!mica) SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_SETTINGCHANGE = 0x001A;
        // "ImmersiveColorSet": the app mode (light/dark) changed; the Fluent theme restyles itself, the caption buttons don't.
        if (msg == WM_SETTINGCHANGE && lParam != IntPtr.Zero && System.Runtime.InteropServices.Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
        {
            Dwm.ApplyMica(hwnd, Dwm.AppsUseDarkTheme());
        }
        return IntPtr.Zero;
    }

    // ---- Pages and search ---------------------------------------------------------------------------

    private IEnumerable<StackPanel> PagePanels() =>
        new[] { PageGeneral, PagePalette, PageClipboard, PageQuicklinks, PageSnippets, PageWindows, PageCommands, PageKeywords, PageAi, PageExtensions, PageImport, PagePrivacy, PageAbout }
            .Concat(extensionPages.Values);

    /// <summary>A page's panel; an extension's is built the first time it's asked for (SettingsWindow.ExtensionPages.cs).</summary>
    private StackPanel PanelFor(string id) => id switch
    {
        _ when IsExtensionPage(id) => ExtensionPanel(id),
        "Palette" => PagePalette,
        "Clipboard" => PageClipboard,
        "Quicklinks" => PageQuicklinks,
        "Snippets" => PageSnippets,
        "Windows" => PageWindows,
        "Commands" => PageCommands,
        "Keywords" => PageKeywords,
        "Ai" => PageAi,
        "Extensions" => EnsureExtensionsPage(),
        "Import" => PageImport,
        "Privacy" => PagePrivacy,
        "About" => PageAbout,
        _ => PageGeneral,
    };

    /// <summary>A page, with the commands list filtered (Ctrl+K → Set Hotkey… lands on the command's row). The commands
    /// list was on "Keywords" before it had a page of its own: that id with a filter still lands there.</summary>
    public void ShowPage(string id, string? filter)
    {
        if (filter != null && id == "Keywords") id = "Commands";
        ShowPage(id);
        if (filter != null && id == "Commands") { AliasFilter.Text = filter; AliasList.ScrollIntoView(AliasList.Items.Count > 0 ? AliasList.Items[0] : null); }
    }

    public void ShowPage(string id) => ShowPage(id, remember: true);

    /// <summary>Shows a page: its panel, its header, its groups; `remember` puts the page left on the back stack.</summary>
    private void ShowPage(string id, bool remember)
    {
        if (IsExtensionPage(id) && !Pages.Any(p => p.Id == id)) id = "Extensions"; // uninstalled since (back, a link)
        var panel = PanelFor(id);
        if (panel == PageAi) EnsureAiSections();
        var entry = Pages.FirstOrDefault(p => p.Id == id) ?? Pages[0];
        if (remember && currentPage != null && currentPage != entry.Id) { back.Push(currentPage); forward.Clear(); }
        foreach (var p in PagePanels()) p.Visibility = p == panel ? Visibility.Visible : Visibility.Collapsed;
        currentPage = entry.Id;
        lastPage = entry.Id;
        PageHeader.DataContext = entry;
        SettingsGroups.Apply(panel);
        ContentScroll.ScrollToTop();
        if (!Equals(Nav.SelectedItem, entry)) { navigating = true; Nav.SelectedItem = entry; navigating = false; }
        UpdateHistoryButtons();
        LayOutProgressively(panel);
    }

    private bool snapshotting;
    private PagePanel? revealAfterFirstFrame;

    /// <summary>A long page (General has some 70 rows, each a Fluent template) is laid out a screenful first and the rest
    /// a moment after that frame (PagePanel): opening Settings or switching to a page costs one short layout pass, not one
    /// over every row. On opening, the rest follows the window's first frame.</summary>
    private void LayOutProgressively(StackPanel panel)
    {
        if (panel is not PagePanel page) return;
        if (snapshotting) { page.Reveal(); return; }
        page.Defer(Math.Max(ContentScroll.ActualHeight, Height - 100)); // a screenful below the header
        if (IsLoaded) Dispatcher.BeginInvoke(page.Reveal, System.Windows.Threading.DispatcherPriority.Background);
        else if (revealAfterFirstFrame == null)
        {
            revealAfterFirstFrame = page;
            ContentRendered += (_, _) => Dispatcher.BeginInvoke(() => { if (PanelFor(currentPage ?? "General") is PagePanel shown) shown.Reveal(); }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>The whole of the page shown, laid out now (before bringing a row into view).</summary>
    private void RevealPage()
    {
        if (currentPage != null && PanelFor(currentPage) is PagePanel page) page.Reveal();
    }

    /// <summary>Every card, with the page it's on (for "Find a setting" and the self-test).</summary>
    internal List<(NavEntry Page, SettingsCard Card)> AllCards()
    {
        EnsureAiSections();
        var output = new List<(NavEntry, SettingsCard)>();
        foreach (var page in Pages)
        {
            // An extension's page only once built: its row on Raycast Extensions carries its words until then.
            var panel = IsExtensionPage(page.Id) ? extensionPages.GetValueOrDefault(page.Id) : PanelFor(page.Id);
            if (panel != null) // null only while the window is being built
                foreach (var card in Descendants<SettingsCard>(panel)) output.Add((page, card));
        }
        return output;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    private void OnSearchChanged()
    {
        var text = SearchBox.Text.Trim();
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchGlyph.Visibility = SearchPlaceholder.Visibility; // the Fluent box shows its own clear button once there's text
        if (text.Length == 0) { SearchPopup.IsOpen = false; return; }
        var hits = Search(text);
        SearchResults.ItemsSource = hits.Count > 0 ? hits : new List<SettingsSearchHit>();
        SearchPopup.IsOpen = hits.Count > 0;
        if (hits.Count > 0) SearchResults.SelectedIndex = 0;
    }

    internal List<SettingsSearchHit> Search(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return AllCards()
            .Where(c => !IsExtensionPage(c.Page.Id)) // an extension's row on the overview stands for its page, built or not
            .Select(c => (c.Page, c.Card, Score: Score(c.Card, words)))
            .Where(c => c.Score > 0)
            .OrderByDescending(c => c.Score)
            .Take(12)
            .Select(c => new SettingsSearchHit(c.Card.Header, c.Page.Title, c.Card.Icon.Length > 0 ? c.Card.Icon : c.Page.Glyph, c.Card))
            .ToList();
    }

    /// <summary>Every word must appear in the header, keywords or description; header matches count most, then the
    /// keywords (chosen for search) over the description (which may mention other things in passing).</summary>
    private static int Score(SettingsCard card, string[] words)
    {
        string header = card.Header, keywords = card.Keywords, description = card.Description as string ?? "";
        int score = 0;
        foreach (var w in words)
        {
            if (header.Contains(w, StringComparison.CurrentCultureIgnoreCase)) score += header.StartsWith(w, StringComparison.CurrentCultureIgnoreCase) ? 4 : 3;
            else if (keywords.Contains(w, StringComparison.CurrentCultureIgnoreCase)) score += 2;
            else if (description.Contains(w, StringComparison.CurrentCultureIgnoreCase)) score += 1;
            else return 0;
        }
        return score;
    }

    private void OpenSearchHit(SettingsSearchHit? hit)
    {
        if (hit == null) return;
        SearchPopup.IsOpen = false;
        if (hit.Card.IsClickEnabled) { hit.Card.PerformClick(); return; } // an extension's row: its page
        var page = AllCards().FirstOrDefault(c => c.Card == hit.Card).Page;
        if (page != null) ShowPage(page.Id);
        RevealPage();
        // Bring the card into view and outline it in the accent colour for a moment.
        Dispatcher.BeginInvoke(() =>
        {
            hit.Card.BringIntoView();
            hit.Card.Tag = "highlight";
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            timer.Tick += (_, _) => { timer.Stop(); hit.Card.Tag = null; };
            timer.Start();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---- Load ---------------------------------------------------------------------------------------

    private void Load()
    {
        loading = true;
        var s = Settings.Data;
        HotkeyBox.Text = s.Hotkey;
        ClipHotkeyBox.Text = s.ClipboardHotkey ?? "";
        CurrencyBox.Text = s.DefaultCurrency;
        Pick(EngineBox, s.SearchEngine);
        BangsBox.IsChecked = s.Bangs;
        SettingsPagesBox.IsChecked = s.SystemSettings;
        SystemCommandsBox.IsChecked = s.SystemCommands;
        QuitExcludedBox.Text = string.Join(Environment.NewLine, s.QuitExcludedApps.Where(IsWindowsAppName));
        PickNearest(ScaleBox, s.PaletteScale);
        HideOnBlurBox.IsChecked = s.HideOnBlur;
        EscapeClosesBox.IsChecked = s.EscapeCloses;
        KeepQueryBox.IsChecked = s.KeepQuery;
        PickNearest(KeepQueryForBox, s.KeepQueryFor);
        UpdatePaletteHints(s);
        TranslucencyBox.IsChecked = s.Translucency;
        TranslucencyCard.IsEnabled = Dwm.SupportsBackdrop;
        GpuBox.IsChecked = s.GpuRendering;
        ActiveScreenBox.IsChecked = s.ShowOnActiveScreen;
        ClockBox.IsChecked = s.ShowClock;
        HiddenAppsList.ItemsSource = s.HiddenApps.ToList();
        HiddenAppsCard.Visibility = s.HiddenApps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TrayBox.IsChecked = s.ShowTrayIcon;
        Pick(DoubleTapBox, s.DoubleTap);
        autoQuitRows.Clear();
        foreach (var (path, minutes) in AutoQuit.Rules(s).OrderBy(r => Path.GetFileName(r.Key), StringComparer.CurrentCultureIgnoreCase))
        {
            autoQuitRows.Add(new AutoQuitRow { Path = path, Name = AppName(path), After = AutoQuitRow.LabelFor(minutes) });
        }
        AutoQuitList.ItemsSource = autoQuitRows;
        Pick(AiProviderBox, AiProviders.Normalize(s.AiProvider));
        AiBaseUrlBox.Text = s.AiBaseUrl;
        AiModelBox.Text = s.AiModel;
        UpdateAiHints(s);
        // AI Commands, Agents, Personalization, Skills, MCP servers (SettingsWindow.Ai.cs): built when the AI page is first
        // shown or a search looks at every card (EnsureAiSections), not on opening.
        LoginBox.IsChecked = App.LaunchAtLogin;
        ClipboardBox.IsChecked = s.ClipboardHistory;
        PickNearest(RetentionBox, s.ClipboardRetentionDays);
        IgnoredBox.Text = string.Join(Environment.NewLine, s.ClipboardIgnoredApps);
        WindowCommandsBox.IsChecked = s.WindowCommands;
        PickNearest(WindowGapBox, s.WindowGap);
        layoutRows = s.CustomLayouts.Select(LayoutRow.From).ToList();
        LayoutList.ItemsSource = layoutRows;
        UpdateWindowHints(s);

        quicklinks = s.Quicklinks.Select(Copy).ToList();
        ShowQuicklinkRows();

        Timed("LoadSnippets", LoadSnippets);
        SnippetExpansionBox.IsChecked = s.SnippetExpansion;
        Pick(SnippetModeBox, s.SnippetOptions.Mode);
        SnippetWithinWordsBox.IsChecked = s.SnippetOptions.WithinWords;
        PickNearest(SnippetDelayBox, s.SnippetOptions.DelaySeconds);
        SnippetDisabledBox.Text = string.Join(Environment.NewLine, s.SnippetOptions.DisabledApps.Where(SnippetOptions.IsWindowsApp));

        BuildKeywordCards(s);
        Timed("aliasRows", () => aliasRows = catalog()
            .GroupBy(h => h.Action).Select(g => g.First())
            .OrderBy(h => h.Kind).ThenBy(h => h.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(h => new AliasRow { Title = h.Title, Kind = KindLabel(h.Kind), Action = h.Action, Alias = s.Aliases.GetValueOrDefault(h.Action, ""), Hotkey = s.CommandHotkeys.GetValueOrDefault(h.Action, "") })
            .ToList());
        AliasList.ItemsSource = aliasRows;

        IReadOnlyDictionary<string, int> counts = new Dictionary<string, int>();
        Timed("summary", () => counts = summary());
        VersionText.Text = $"Version {typeof(App).Assembly.GetName().Version?.ToString(3)} · .NET {Environment.Version} · Windows build {Environment.OSVersion.Version.Build}";
        CountsText.Text = $"{counts.GetValueOrDefault("apps")} apps · {counts.GetValueOrDefault("settings")} settings pages · {counts.GetValueOrDefault("bangs"):N0} bangs · " +
                          $"{counts.GetValueOrDefault("emoji"):N0} emoji · {ClipboardHistory.Shared.Count} clipboard items · indexed in {counts.GetValueOrDefault("ms")} ms";
        SettingsFolderCard.Description = Settings.Directory;
        DataFolderCard.Description = Settings.LocalDirectory;
        ClipboardStorageCard.Description = $"Stored encrypted (AES-256-GCM, its key sealed with DPAPI) in {Path.Combine(Settings.LocalDirectory, "clipboard.db")}.";
        loading = false;
    }

    private static string KindLabel(Kind k) => k switch
    {
        Kind.App => "App",
        Kind.Setting => "Settings page",
        Kind.Command => "Command",
        Kind.System => "System",
        Kind.Quicklink => "Quicklink",
        Kind.Window => "Window",
        _ => k.ToString(),
    };

    // A ComboBox or a SegmentedControl: their items (ComboBoxItem, SegmentedItem) are ListBoxItems with the value in Tag.
    private static void Pick(System.Windows.Controls.Primitives.Selector box, string tag) =>
        box.SelectedItem = box.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? box.Items[0];

    private static void PickNearest(System.Windows.Controls.Primitives.Selector box, double value) =>
        box.SelectedItem = box.Items.Cast<ListBoxItem>().OrderBy(i => Math.Abs(TagNumber(i) - value)).First();

    private static double TagNumber(object item) => double.Parse((string)((ListBoxItem)item).Tag, System.Globalization.CultureInfo.InvariantCulture);

    private static Quicklink Copy(Quicklink q) => q.Clone(); // every field, the icon and unknown keys included

    private static readonly (string Mode, string Title, string Glyph, string Hint)[] KeywordModes =
    {
        ("clipboard", "Clipboard History", "", "\"cb cats\" searches what you copied"),
        ("emoji", "Emoji", "", "\"e heart\" finds ❤️"),
        ("ai", "Ask AI", "", "\"ai what is 2+2\" asks your AI provider"),
        ("calc-history", "Calculator History", "", "Past answers you copied or pasted"),
        ("fonts", "Search Fonts", "", "Every installed font family"),
        ("logos", "Brand Icons", "\uE91B", "\"logo github\" finds simple-icons logos"),
        ("files", "Search Files", "", "\"f report\" searches file names with Windows Search"),
        ("windows", "Switch Windows", "", "\"win code\" finds your editor's windows"),
        ("running", "Running Applications", "", "\"ra\" lists the apps with windows, to switch or quit"),
        ("snippets", "Search Snippets", "", "\"sn sig\" finds your signature"),
        ("menu", "Search Menu Items", "", "\"m save\" runs File › Save in the app you were in"),
        ("run", "Run", "", "\"run regedit\" runs it, as Win+R does; \">\" typed first works too"),
        ("stocks", "Stocks", "","\"stock nvidia\" charts it from Yahoo Finance; \"$nvda\" typed first works too"),
    };

    private void BuildKeywordCards(SettingsData s)
    {
        KeywordCards.Children.Clear();
        keywordBoxes.Clear();
        foreach (var (mode, title, glyph, hint) in KeywordModes)
        {
            var box = new TextBox { Width = 240, Text = string.Join(", ", s.Keywords.GetValueOrDefault(mode) ?? new()) };
            box.LostFocus += (_, _) => Change(next =>
            {
                next.Keywords[mode] = box.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(w => w.ToLowerInvariant()).Where(w => !w.Contains(' ')).Distinct().ToList();
            });
            keywordBoxes[mode] = box;
            KeywordCards.Children.Add(new SettingsCard { Header = title, Icon = glyph, Description = hint, Keywords = "keyword " + mode, Content = box });
        }
    }

    // ---- Wire ---------------------------------------------------------------------------------------

    private void Wire()
    {
        SearchBox.TextChanged += (_, _) => OnSearchChanged();
        // Ctrl+F / Ctrl+E: "Find a setting", as in Windows Settings and Explorer.
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.F or Key.E) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        };
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            if (!SearchPopup.IsOpen) return;
            switch (e.Key)
            {
                case Key.Down: SearchResults.SelectedIndex = Math.Min(SearchResults.SelectedIndex + 1, SearchResults.Items.Count - 1); e.Handled = true; break;
                case Key.Up: SearchResults.SelectedIndex = Math.Max(SearchResults.SelectedIndex - 1, 0); e.Handled = true; break;
                case Key.Enter: OpenSearchHit(SearchResults.SelectedItem as SettingsSearchHit); e.Handled = true; break;
                case Key.Escape: SearchPopup.IsOpen = false; e.Handled = true; break;
            }
        };
        SearchResults.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(SearchResults, (DependencyObject)e.OriginalSource) is ListBoxItem item) OpenSearchHit(item.DataContext as SettingsSearchHit);
        };

        Recorder(HotkeyBox, text => Change(s => s.Hotkey = text));
        Recorder(ClipHotkeyBox, text => Change(s => s.ClipboardHotkey = text));
        HotkeyReset.Click += (_, _) => { HotkeyBox.Text = "Ctrl+Space"; Change(s => s.Hotkey = "Ctrl+Space"); };
        ClipHotkeyClear.Click += (_, _) => { ClipHotkeyBox.Text = ""; Change(s => s.ClipboardHotkey = null); };
        CurrencyBox.LostFocus += (_, _) => { if (CurrencyBox.Text.Trim().Length == 3) Change(s => s.DefaultCurrency = CurrencyBox.Text.Trim().ToUpperInvariant()); };
        EngineBox.SelectionChanged += (_, _) => Change(s => s.SearchEngine = (string)((ComboBoxItem)EngineBox.SelectedItem).Tag);
        Toggle(BangsBox, (s, on) => s.Bangs = on);
        Toggle(SettingsPagesBox, (s, on) => s.SystemSettings = on);
        Toggle(SystemCommandsBox, (s, on) => s.SystemCommands = on);
        // A shared settings.json's Mac bundle ids aren't shown, and are kept when the list is edited here.
        QuitExcludedBox.LostFocus += (_, _) => Change(s => s.QuitExcludedApps = s.QuitExcludedApps.Where(a => !IsWindowsAppName(a))
            .Concat(QuitExcludedBox.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        ScaleBox.SelectionChanged += (_, _) => Change(s => s.PaletteScale = TagNumber(ScaleBox.SelectedItem));
        Toggle(HideOnBlurBox, (s, on) => s.HideOnBlur = on);
        Toggle(EscapeClosesBox, (s, on) => s.EscapeCloses = on, () => UpdatePaletteHints(Settings.Data));
        Toggle(KeepQueryBox, (s, on) => s.KeepQuery = on, () => UpdatePaletteHints(Settings.Data));
        KeepQueryForBox.SelectionChanged += (_, _) => Change(s => s.KeepQueryFor = TagNumber(KeepQueryForBox.SelectedItem));
        Toggle(TranslucencyBox, (s, on) => s.Translucency = on);
        Toggle(GpuBox, (s, on) => s.GpuRendering = on);
        Toggle(ActiveScreenBox, (s, on) => s.ShowOnActiveScreen = on);
        Toggle(ClockBox, (s, on) => s.ShowClock = on);
        UnhideAll.Click += (_, _) => { Change(s => s.HiddenApps = new()); RefreshHiddenApps(); };
        Toggle(TrayBox, (s, on) => s.ShowTrayIcon = on);
        DoubleTapBox.SelectionChanged += (_, _) => Change(s => s.DoubleTap = (string)((ComboBoxItem)DoubleTapBox.SelectedItem).Tag);
        AddAutoQuit.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Auto Quit an app", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            };
            if (dialog.ShowDialog(this) != true) return;
            if (AutoQuit.Never(dialog.FileName)) { MessageBox.Show(this, "Auto Quit never closes File Explorer, the rest of Windows' shell or BetterPalette.", "Auto Quit"); return; }
            if (!autoQuitRows.Any(r => string.Equals(r.Path, dialog.FileName, StringComparison.OrdinalIgnoreCase)))
            {
                // The default duration (windowsAutoQuitDefaultMinutes, SettingsWindow.Productivity.cs).
                autoQuitRows.Add(new AutoQuitRow { Path = dialog.FileName, Name = AppName(dialog.FileName), After = AutoQuitRow.LabelFor(Settings.Data.AutoQuitDefault) });
            }
            CommitAutoQuit();
        };
        AiProviderBox.SelectionChanged += (_, _) =>
        {
            Change(s => s.AiProvider = (string)((ComboBoxItem)AiProviderBox.SelectedItem).Tag);
            UpdateAiHints(Settings.Data);
        };
        AiBaseUrlBox.LostFocus += (_, _) => Change(s => s.AiBaseUrl = AiBaseUrlBox.Text.Trim());
        AiModelBox.LostFocus += (_, _) => Change(s => s.AiModel = AiModelBox.Text.Trim());
        AiKeySave.Click += (_, _) =>
        {
            if (AiKeyBox.Password.Trim().Length == 0) return;
            SecretStore.Set(AiChat.KeyName, AiKeyBox.Password.Trim());
            AiKeyBox.Clear();
            UpdateAiHints(Settings.Data);
        };
        AiKeyRemove.Click += (_, _) =>
        {
            SecretStore.Set(AiChat.KeyName, null);
            AiKeyBox.Clear();
            UpdateAiHints(Settings.Data);
        };
        LoginBox.Click += (_, _) => App.LaunchAtLogin = LoginBox.IsChecked == true;
        ResetPosition.Click += (_, _) => Change(s => s.PalettePosition = null);
        Toggle(ClipboardBox, (s, on) => s.ClipboardHistory = on);
        RetentionBox.SelectionChanged += (_, _) => Change(s => SetRetention(s, TagNumber(RetentionBox.SelectedItem))); // days, or Unlimited
        IgnoredBox.LostFocus += (_, _) => Change(s => s.ClipboardIgnoredApps = IgnoredBox.Text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        ClearClipboard.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Delete every unpinned clipboard item?", "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
            {
                ClipboardHistory.Shared.ClearUnpinned();
            }
        };
        Toggle(SnippetExpansionBox, (s, on) => s.SnippetExpansion = on);
        SnippetModeBox.SelectionChanged += (_, _) => Change(s => s.SnippetOptions.Mode = (string)((ComboBoxItem)SnippetModeBox.SelectedItem).Tag);
        Toggle(SnippetWithinWordsBox, (s, on) => s.SnippetOptions.WithinWords = on);
        SnippetDelayBox.SelectionChanged += (_, _) => Change(s => s.SnippetOptions.Delay = TagNumber(SnippetDelayBox.SelectedItem));
        // Windows entries from the box, the Mac's bundle ids kept as they were.
        SnippetDisabledBox.LostFocus += (_, _) => Change(s => s.SnippetOptions.DisabledApps = s.SnippetOptions.DisabledApps.Where(a => !SnippetOptions.IsWindowsApp(a))
            .Concat(SnippetDisabledBox.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        AliasFilter.TextChanged += (_, _) =>
        {
            AliasPlaceholder.Visibility = AliasFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var f = AliasFilter.Text.Trim();
            AliasList.ItemsSource = f.Length == 0 ? aliasRows : aliasRows.Where(r => r.Title.Contains(f, StringComparison.CurrentCultureIgnoreCase) || r.Alias.Contains(f, StringComparison.CurrentCultureIgnoreCase)).ToList();
        };
        Toggle(WindowCommandsBox, (s, on) => s.WindowCommands = on, () => UpdateWindowHints(Settings.Data));
        WindowGapBox.SelectionChanged += (_, _) => Change(s => s.WindowGap = TagNumber(WindowGapBox.SelectedItem));
        AddLayout.Click += (_, _) =>
        {
            layoutRows.Add(LayoutRow.From(new WindowLayout { Name = "Left 60%", X = 0, Y = 0, Width = 0.6, Height = 1 }));
            LayoutList.ItemsSource = layoutRows.ToList();
            CommitLayouts();
        };
        OpenSettingsFolder.Click += (_, _) => OpenFolder(Settings.Directory);
        OpenDataFolder.Click += (_, _) => OpenFolder(Settings.LocalDirectory);
    }

    private void Toggle(CheckBox box, Action<SettingsData, bool> set, Action? after = null) =>
        box.Click += (_, _) => { Change(s => set(s, box.IsChecked == true)); after?.Invoke(); };

    // ---- Lists (handlers named in the XAML templates) -----------------------------------------------

    private void OnRemoveAutoQuit(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is AutoQuitRow row) { autoQuitRows.Remove(row); CommitAutoQuit(); }
    }

    private void OnAutoQuitChanged(object sender, SelectionChangedEventArgs e) => Dispatcher.BeginInvoke(CommitAutoQuit);

    private void OnUnhideApp(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string action) return;
        Change(s => s.HiddenApps.RemoveAll(a => string.Equals(a, action, StringComparison.OrdinalIgnoreCase)));
        RefreshHiddenApps();
    }

    private void RefreshHiddenApps()
    {
        HiddenAppsList.ItemsSource = Settings.Data.HiddenApps.ToList();
        HiddenAppsCard.Visibility = Settings.Data.HiddenApps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A command's hotkey box (recycled by the list): records like the main hotkey; Backspace or Delete clears.</summary>
    private void OnHotkeyBoxLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box || box.Tag is "wired") return;
        box.Tag = "wired";
        box.GotKeyboardFocus += (_, _) => { box.Text = "Press keys…"; SuspendHotkeys?.Invoke(true); };
        box.LostKeyboardFocus += (_, _) => { box.Text = (box.DataContext as AliasRow)?.Hotkey ?? ""; SuspendHotkeys?.Invoke(false); };
        box.PreviewKeyDown += (_, ev) =>
        {
            ev.Handled = true;
            if (box.DataContext is not AliasRow) return;
            var key = ev.Key == Key.System ? ev.SystemKey : ev.Key;
            if (key == Key.Escape) { Keyboard.ClearFocus(); return; }
            if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Back or Key.Delete) { Accept(""); return; }
            // A chord; modifiers alone are followed for double-taps (SettingsWindow.Hotkeys.cs).
            if (RecordDown(box, key, ev.Timestamp) is { } text) Accept(text);
        };
        WireTapRecording(box, Accept);

        void Accept(string text)
        {
            if (box.DataContext is not AliasRow row) return;
            // One hotkey, one command: the main and clipboard hotkeys and other commands keep theirs (overlaps too:
            // "RightAlt+K" against "Alt+K", "RightCtrl" against "Ctrl Ctrl").
            if (text.Length > 0 && HotkeyClashes.Owner(Settings.Data, text, row.Action, CommandTitle) is { } owner) { box.Text = $"Used by {owner}"; return; }
            row.Hotkey = text;
            Change(s => { if (text.Length == 0) s.CommandHotkeys.Remove(row.Action); else s.CommandHotkeys[row.Action] = text; });
            Keyboard.ClearFocus();
        }
    }

    private void OnRemoveLayout(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not LayoutRow row) return;
        layoutRows.Remove(row);
        LayoutList.ItemsSource = layoutRows.ToList();
        CommitLayouts();
    }

    /// <summary>Any box in a layout row: written back on leaving it (the list isn't rebuilt, so Tab moves on normally).</summary>
    private void OnLayoutEdited(object sender, RoutedEventArgs e) => CommitLayouts();

    /// <summary>Writes the layouts back, keeping the ones a Mac file had in the same order.</summary>
    private void CommitLayouts() =>
        Change(s => s.CustomLayouts = layoutRows.Select(r => r.ToLayout(s.CustomLayouts.FirstOrDefault(l => l.Id == r.Id))).ToList());

    private void OnAliasEdited(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AliasRow row) return;
        Change(s =>
        {
            var alias = row.Alias.Trim();
            if (alias.Length == 0) s.Aliases.Remove(row.Action); else s.Aliases[row.Action] = alias;
        });
    }

    /// <summary>Writes the quicklinks back (a link without a name or a target isn't saved yet) and redraws the list (SettingsWindow.QuicklinkEditor.cs).</summary>
    private void CommitQuicklinks()
    {
        Change(s => s.Quicklinks = quicklinks.Where(q => q.Name.Trim().Length > 0 && q.Url.Trim().Length > 0).Select(Copy).ToList());
        ShowQuicklinkRows();
    }

    /// <summary>Writes the Auto Quit rules back, keeping keys this build can't use (a Mac file's bundle ids).</summary>
    private void CommitAutoQuit()
    {
        if (loading) return;
        Change(s =>
        {
            var kept = s.AutoQuit.Where(r => !(Path.IsPathFullyQualified(r.Key) && r.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                .ToDictionary(r => r.Key, r => r.Value);
            foreach (var row in autoQuitRows) kept[row.Path] = row.Minutes;
            s.AutoQuit = kept;
        });
    }

    // ---- Hints --------------------------------------------------------------------------------------

    private void UpdateAiHints(SettingsData s)
    {
        var provider = AiProviders.Normalize(s.AiProvider);
        AiDetails.IsEnabled = provider != "none";
        AiBaseUrlCard.Description = provider == "none" ? "Pick a provider first." : $"Empty uses {AiProviders.DefaultBaseUrl(provider)} and {AiProviders.DefaultModel(provider)}.";
        AiKeyRow.Visibility = AiProviders.NeedsKey(provider) ? Visibility.Visible : Visibility.Collapsed;
        AiKeyRow.Description = SecretStore.Has(AiChat.KeyName) ? "A key is saved (sealed with DPAPI). Saving a new one replaces it." : "No key saved yet.";
        UpdateCliHints(provider); // SettingsWindow.AiCli.cs: Claude Code / Codex CLI
    }

    /// <summary>The gap and layouts only matter with window commands on (the Mac hides them; here they're disabled, and dim).</summary>
    private void UpdateWindowHints(SettingsData s)
    {
        WindowDetails.IsEnabled = s.WindowCommands;
    }

    private void UpdatePaletteHints(SettingsData s)
    {
        KeepQueryForRow.IsEnabled = s.KeepQuery;
        EscapeCard.Description = s.EscapeCloses
            ? "Esc closes the palette; your text and mode stay for next time."
            : "Off: Esc clears the search and leaves any mode (cb, e…) in one press; Esc on an empty search closes.";
    }

    /// <summary>A Windows process name ("notepad", "Code.exe") rather than a Mac bundle id (com.apple.Safari).</summary>
    private static bool IsWindowsAppName(string app) => !app.Contains('.') || app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>The exe's description ("Notepad"), else its file name.</summary>
    private static string AppName(string path)
    {
        try
        {
            var d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(d) && d.Length <= 40) return d;
        }
        catch (FileNotFoundException) { }
        return Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>A read-only box that turns the next key combination into "Ctrl+Alt+V".</summary>
    private void Recorder(TextBox box, Action<string> set)
    {
        string before = "";
        box.GotKeyboardFocus += (_, _) => { before = box.Text; box.Text = "Press a shortcut…"; SuspendHotkeys?.Invoke(true); };
        box.LostKeyboardFocus += (_, _) => { if (box.Text == "Press a shortcut…") box.Text = before; SuspendHotkeys?.Invoke(false); };
        box.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { box.Text = before; Keyboard.ClearFocus(); FocusManager.SetFocusedElement(this, this); return; }
            // A chord (a global hotkey needs a modifier); modifiers alone are followed for double-taps (SettingsWindow.Hotkeys.cs).
            if (RecordDown(box, key, e.Timestamp) is { } text) Accept(text);
        };
        WireTapRecording(box, Accept);

        void Accept(string text)
        {
            if (RefuseClash(box, text)) return; // another BetterPalette command has these keys (SettingsWindow.Phase5.cs)
            box.Text = text;
            before = text;
            set(text);
            Keyboard.ClearFocus();
        }
    }

    private void Change(Action<SettingsData> edit)
    {
        if (loading) return;
        var next = Settings.Data.Clone();
        edit(next);
        Settings.Update(next);
    }

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // A text box being edited (keywords, ignored apps, AI fields) commits on LostFocus: move focus first.
        FocusManager.SetFocusedElement(this, this);
        Keyboard.ClearFocus();
        SuspendHotkeys?.Invoke(false);
        base.OnClosing(e);
    }

    // ---- Snapshots (--snapshot-settings dir): every page as a PNG, for checking the layout ---------

    /// <summary>Renders each page to dir\settings-<page>.png on the theme's solid base colour.</summary>
    internal void Snapshot(string dir)
    {
        Directory.CreateDirectory(dir);
        snapshotting = true; // every page laid out whole
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        DecodePicturesNow(); // extension icons, for the theme set after the window was made
        foreach (var page in Pages)
        {
            ShowPage(page.Id);
            UpdateLayout();
            var root = (FrameworkElement)Content;
            var dpi = VisualTreeHelper.GetDpi(this);
            var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            }
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(dir, $"settings-{page.Id.ToLowerInvariant().Replace(':', '-')}.png"));
            encoder.Save(file);
            if (page.Id == "Ai") SnapshotAiSections(dir); // the sections below the fold, at full height
            SnapshotExtras(dir, page.Id); // the script cards, below the fold too
            SnapshotWhole(Path.Combine(dir, "whole"), page.Id);
        }
        SnapshotPhase5(dir);
        SnapshotRun(dir);
        SnapshotRootOptions(dir);
        SnapshotCli(dir); // SettingsWindow.AiCli.cs
    }

    /// <summary>dir\settings-<page>.png: the page's rows at their full height, below the fold too (no header).</summary>
    private void SnapshotWhole(string dir, string id)
    {
        var panel = PanelFor(id);
        double w = panel.ActualWidth, h = panel.ActualHeight;
        if (w <= 0 || h <= 0) return;
        Directory.CreateDirectory(dir);
        var dpi = VisualTreeHelper.GetDpi(this);
        var bitmap = new RenderTargetBitmap((int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(panel), null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(dir, $"settings-{id.ToLowerInvariant().Replace(':', '-')}.png"));
        encoder.Save(file);
    }
}
