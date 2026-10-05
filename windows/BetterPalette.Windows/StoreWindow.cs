// The Store window (Settings → Raycast Extensions → Browse Store, and ↵ on a row of the palette's Extension Store): the
// Windows side of macos/Sources/StoreView.swift, in the Settings window's card style (SettingsTheme.xaml). Search
// Raycast's store, read what an extension is and does, install, update or uninstall it. The pipeline is
// Extensions/ExtensionStore.cs: the source is downloaded and hash-checked, then scanned, and you see what it can do
// (network, files, programs…) and agree before anything is built by install-extension.ps1.
//
// One window at a time (Open brings it back). Nothing of it stays once closed: downloads waiting for a yes are deleted,
// icons dropped. Network only from here and the palette's Store mode, never at startup.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed class StoreWindow : Window
{
    internal enum PhaseKind { Downloading, Confirm, Installing, Installed, Failed }
    internal sealed record Phase(PhaseKind Kind, string Text = "");

    private static StoreWindow? current;
    internal static StoreWindow? Current => current;

    /// <summary>Tests: what Install would do, instead of running install-extension.ps1 (returns a problem or null).</summary>
    internal static Func<StoreDownload, string?>? InstallOverride { get; set; }
    /// <summary>Tests: answers the uninstall question instead of a message box.</summary>
    internal static Func<string, bool>? UninstallConfirmation { get; set; }

    private readonly TextBox search;
    private readonly TextBlock searchHint;
    private readonly ProgressBar searching;
    private readonly ListBox list;
    private readonly StackPanel detail;
    private readonly DispatcherTimer debounce;
    private List<StoreExtension> results = new();
    private readonly Dictionary<string, Phase> phases = new();
    private readonly Dictionary<string, StoreDownload> downloads = new();
    private readonly Dictionary<string, ImageSource?> icons = new();
    private readonly Dictionary<string, List<Image>> iconWaiters = new();
    private string? selection;
    private string? error;
    private bool loading;
    private int generation;
    private bool rendering;
    /// <summary>Install (download and scan) this one as soon as the listing shows it (the palette's ↵).</summary>
    private string? installWhenListed;

    internal IReadOnlyList<StoreExtension> Results => results;
    internal string? Selection => selection;
    internal string? Error => error;
    internal bool Loading => loading;
    internal Phase? PhaseOf(string name) => phases.GetValueOrDefault(name);
    internal StoreDownload? DownloadOf(string name) => downloads.GetValueOrDefault(name);

    /// <summary>Opens the Store (or brings it back) on a search; `select` picks a result once it's listed, and `install`
    /// starts its install flow (download, scan, then the question).</summary>
    public static StoreWindow Open(string query = "", string? select = null, bool install = false, bool show = true)
    {
        var w = current ?? new StoreWindow();
        current = w;
        if (select != null) { w.selection = select; if (install) w.installWhenListed = select; }
        if (w.search.Text != query) { w.search.Text = query; } // searches (debounced)
        w.Search(debounce: false);
        if (show)
        {
            if (!w.IsVisible) w.Show();
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            Win32.ForceForeground(new WindowInteropHelper(w).Handle);
            w.Activate();
        }
        else if (!w.IsVisible)
        {
            // Tests and snapshots: shown off-screen, never activated.
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -20000;
            w.Top = -20000;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
            w.Show();
        }
        return w;
    }

    private StoreWindow()
    {
        Title = "Extension Store";
        Width = 960;
        Height = 640;
        MinWidth = 720;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ThemeMode = ThemeMode.System;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 14;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/SettingsTheme.xaml") });
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush");
        SourceInitialized += (_, _) => Dwm.ApplyMica(new WindowInteropHelper(this).Handle, Dwm.AppsUseDarkTheme());

        search = new TextBox { MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(34, 4, 8, 4) };
        search.TextChanged += (_, _) => { searchHint!.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Search(debounce: true); };
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) Search(debounce: false); };
        searchHint = new TextBlock { Text = "Search Raycast's store…", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(36, 0, 0, 0) };
        searchHint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        var glass = new TextBlock { Text = "", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 0), FontSize = 14 };
        glass.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        glass.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        searching = new ProgressBar { IsIndeterminate = true, Width = 80, Height = 4, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        var done = new Button { Content = "Done", MinWidth = 80, IsCancel = true };
        done.Click += (_, _) => Close();
        var field = new Grid { Children = { search, glass, searchHint } };
        var top = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };
        DockPanel.SetDock(done, Dock.Right);
        DockPanel.SetDock(searching, Dock.Right);
        top.Children.Add(done);
        top.Children.Add(searching);
        top.Children.Add(field);

        list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(8, 0, 4, 0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.SelectionChanged += (_, _) =>
        {
            if (rendering || list.SelectedItem is not FrameworkElement { Tag: string name }) return;
            selection = name;
            RenderDetail();
        };
        detail = new StackPanel { Margin = new Thickness(24, 8, 24, 24) };
        var detailScroll = new ScrollViewer { Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var divider = new Border { Width = 1 };
        divider.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(detailScroll, 2);
        body.Children.Add(list);
        body.Children.Add(divider);
        body.Children.Add(detailScroll);

        var note = new TextBlock
        {
            Text = "Only the listing comes from Raycast. Each extension is built on this PC from its source on GitHub, every file hash-checked, with no install scripts, and runs in its own sandbox.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(16, 8, 16, 10),
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var footer = new Border { Child = note, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;

        debounce = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
        debounce.Tick += (_, _) => { debounce.Stop(); Load(search.Text); };
        Loaded += (_, _) => { search.Focus(); Keyboard.Focus(search); };
        Closed += (_, _) =>
        {
            debounce.Stop();
            generation++;
            foreach (var d in downloads.Values) ExtensionStore.Discard(d.Work);
            downloads.Clear();
            icons.Clear();
            iconWaiters.Clear();
            if (current == this) current = null;
        };
        RenderList();
        RenderDetail();
    }

    // ---- Listing -----------------------------------------------------------------------------------------------------

    /// <summary>Typing searches after a short pause; only the latest answer is shown.</summary>
    private void Search(bool debounce)
    {
        this.debounce.Stop();
        if (debounce) this.debounce.Start(); else Load(search.Text);
    }

    private void Load(string query)
    {
        if (ExtensionStore.Current == null) { error = ExtensionStore.Offline; RenderList(); RenderDetail(); return; }
        int gen = ++generation;
        loading = true;
        searching.Visibility = Visibility.Visible;
        Task.Run(() =>
        {
            List<StoreExtension>? found = null;
            string? problem = null;
            try { found = ExtensionStore.List(query); }
            catch (Exception e) when (e is StoreException or System.Net.Http.HttpRequestException or TaskCanceledException or IOException) { problem = e is TaskCanceledException ? "The store didn't answer in time." : e.Message; }
            Dispatcher.BeginInvoke(() =>
            {
                if (gen != generation) return;
                loading = false;
                searching.Visibility = Visibility.Collapsed;
                if (found != null)
                {
                    results = found;
                    error = null;
                    // An exact name (Update… from Settings, ↵ in the palette) is selected straight away.
                    if (found.FirstOrDefault(x => x.Name == query.Trim()) is { } exact) selection = exact.Name;
                    else if (selection == null || !found.Any(x => x.Name == selection)) selection = found.FirstOrDefault()?.Name;
                }
                else error = problem;
                RenderList();
                RenderDetail();
                if (installWhenListed is { } wanted && results.FirstOrDefault(x => x.Name == wanted) is { } ext)
                {
                    installWhenListed = null;
                    if (ExtensionStore.InstalledTag(ext) != "Installed" && phases.GetValueOrDefault(ext.Name)?.Kind is null or PhaseKind.Failed) Prepare(ext);
                }
            });
        });
    }

    private StoreExtension? Selected => results.FirstOrDefault(x => x.Name == selection);

    private void RenderList()
    {
        rendering = true;
        try
        {
            list.Items.Clear();
            if (results.Count == 0 && error != null) list.Items.Add(new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8), Style = (Style)FindResource("Caption") });
            foreach (var ext in results)
            {
                var icon = IconImage(ext, 32);
                var title = new TextBlock { Text = ext.Title, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
                title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { title } };
                if (ExtensionStore.InstalledTag(ext) is { } tag) line.Children.Add(Badge(tag, tag == "Update"));
                var description = new TextBlock { Text = ext.Description, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
                description.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                var meta = new TextBlock { Text = $"{ext.Author} · {StoreExtension.Count(ext.Downloads)} installs{(ext.MacOnly ? " · macOS listing" : "")}", FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
                meta.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
                var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { line, description, meta } };
                var row = new DockPanel { Tag = ext.Name, Margin = new Thickness(0, 3, 0, 3) };
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                row.Children.Add(text);
                list.Items.Add(row);
                if (ext.Name == selection) list.SelectedItem = row;
            }
        }
        finally { rendering = false; }
    }

    private FrameworkElement Badge(string text, bool accent)
    {
        var label = new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeights.SemiBold };
        label.SetResourceReference(TextBlock.ForegroundProperty, accent ? "AccentTextFillColorPrimaryBrush" : "SystemFillColorSuccessBrush");
        var border = new Border { Child = label, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        border.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush");
        return border;
    }

    /// <summary>A store icon, fetched off the UI thread once per window (only from the listing's own icon URL).</summary>
    private Image IconImage(StoreExtension ext, double size)
    {
        var image = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        if (ext.IconUrl is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return image;
        if (icons.TryGetValue(url, out var known)) { image.Source = known; return image; }
        if (iconWaiters.TryGetValue(url, out var waiting)) { waiting.Add(image); return image; }
        iconWaiters[url] = new List<Image> { image };
        int gen = generation;
        Task.Run(() =>
        {
            ImageSource? decoded = null;
            try
            {
                var bytes = ExtensionStore.Get(uri);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 112;
                bitmap.StreamSource = new MemoryStream(bytes);
                bitmap.EndInit();
                bitmap.Freeze();
                decoded = bitmap;
            }
            catch (Exception e) when (e is StoreException or System.Net.Http.HttpRequestException or TaskCanceledException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) { }
            Dispatcher.BeginInvoke(() =>
            {
                if (!IsLoaded && !IsVisible && current != this) return;
                icons[url] = decoded;
                foreach (var w in iconWaiters.Remove(url, out var all) ? all : new()) w.Source = decoded;
            });
        });
        return image;
    }

    // ---- Detail ------------------------------------------------------------------------------------------------------

    private TextBlock Text(string text, string style, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, Style = (Style)FindResource(style), TextWrapping = TextWrapping.Wrap };
        if (margin is { } m) t.Margin = m;
        return t;
    }

    private void RenderDetail()
    {
        detail.Children.Clear();
        if (Selected is not { } ext)
        {
            var empty = Text(error ?? (loading ? "Loading…" : "Nothing found"), "Caption", new Thickness(0, 120, 0, 0));
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.TextAlignment = TextAlignment.Center;
            detail.Children.Add(empty);
            return;
        }
        var head = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        var icon = IconImage(ext, 60);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(icon);
        var title = Text(ext.Title, "Body", new Thickness(0, 6, 0, 0));
        title.FontSize = 20;
        title.FontWeight = FontWeights.SemiBold;
        title.TextAlignment = TextAlignment.Center;
        head.Children.Add(title);
        var description = Text(ext.Description, "Caption", new Thickness(0, 4, 0, 0));
        description.TextAlignment = TextAlignment.Center;
        description.MaxWidth = 440;
        head.Children.Add(description);
        var meta = Text($"by {ext.Author}{(ext.AuthorHandle.Length == 0 ? "" : $" (@{ext.AuthorHandle})")} · {StoreExtension.Count(ext.Downloads)} installs · updated {ext.Updated.LocalDateTime:d MMM yyyy}", "Caption", new Thickness(0, 4, 0, 0));
        meta.TextAlignment = TextAlignment.Center;
        meta.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        head.Children.Add(meta);
        head.Children.Add(Buttons(ext));
        detail.Children.Add(head);

        if (ManagedPolicy.Current.ExtensionBlockReason(ext.Name) is { } blocked) detail.Children.Add(Warning(blocked));
        if (ext.KillListed) detail.Children.Add(Warning("Raycast has pulled this extension from the store."));
        if (ext.MacOnly) detail.Children.Add(Text("Its listing names macOS only: commands that use AppleScript or Swift won't work on Windows; the rest usually do.", "Caption", new Thickness(0, 12, 0, 0)));
        Status(ext);

        if (ext.Commands.Count > 0)
        {
            detail.Children.Add(Text("Commands", "GroupHeader"));
            var rows = new StackPanel();
            foreach (var c in ext.Commands)
            {
                var row = new StackPanel();
                row.Children.Add(Text(c.Title + (c.Mode == "menu-bar" ? "  ·  tray menu" : c.Mode == "no-view" ? "  ·  runs without a window" : ""), "Body"));
                if (c.Description.Length > 0) row.Children.Add(Text(c.Description, "Caption"));
                rows.Children.Add(new Border { Style = (Style)FindResource("ListRow"), Child = row });
            }
            detail.Children.Add(new SettingsCard { Header = $"{ext.Commands.Count} command{(ext.Commands.Count == 1 ? "" : "s")}", Icon = "", Body = rows });
        }
        detail.Children.Add(Text("Links", "GroupHeader"));
        if (ext.StoreUrl is { } store) detail.Children.Add(LinkCard("Raycast Store page", store));
        if (ext.SourceUrl is { } source) detail.Children.Add(LinkCard("Source on GitHub", source));
    }

    private SettingsCard LinkCard(string title, string url)
    {
        var open = new Button { Content = "Open", MinWidth = 80 };
        open.Click += (_, _) => { if (url.StartsWith("https://", StringComparison.Ordinal)) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); };
        return new SettingsCard { Header = title, Description = url, Icon = "", Content = open };
    }

    private FrameworkElement Warning(string text)
    {
        var t = Text("⚠ " + text, "Body", new Thickness(0, 12, 0, 0));
        t.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        return t;
    }

    private FrameworkElement Buttons(StoreExtension ext)
    {
        var phase = phases.GetValueOrDefault(ext.Name);
        bool busy = phase?.Kind is PhaseKind.Downloading or PhaseKind.Installing or PhaseKind.Confirm || ManagedPolicy.Current.ExtensionBlockReason(ext.Name) != null;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        var tag = ExtensionStore.InstalledTag(ext);
        Button Accent(string text, Action click, bool enabled)
        {
            var b = new Button { Content = text, MinWidth = 96, IsEnabled = enabled, Margin = new Thickness(4, 0, 4, 0) };
            b.SetResourceReference(StyleProperty, "AccentButton");
            b.Click += (_, _) => click();
            return b;
        }
        Button Plain(string text, Action click, bool enabled)
        {
            var b = new Button { Content = text, MinWidth = 96, IsEnabled = enabled, Margin = new Thickness(4, 0, 4, 0) };
            b.Click += (_, _) => click();
            return b;
        }
        if (tag == null && phase?.Kind != PhaseKind.Installed)
        {
            row.Children.Add(Accent("Install", () => Prepare(ext), !busy && !ext.KillListed));
        }
        else if (tag == "Update" && phase?.Kind != PhaseKind.Installed)
        {
            row.Children.Add(Plain("Uninstall…", () => Uninstall(ext), !busy));
            row.Children.Add(Accent("Update", () => Prepare(ext), !busy && !ext.KillListed));
        }
        else
        {
            var ok = Text("✓ Installed", "Body", new Thickness(0, 0, 8, 0));
            ok.VerticalAlignment = VerticalAlignment.Center;
            ok.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush");
            row.Children.Add(ok);
            row.Children.Add(Plain("Uninstall…", () => Uninstall(ext), !busy));
        }
        return row;
    }

    private void Status(StoreExtension ext)
    {
        switch (phases.GetValueOrDefault(ext.Name))
        {
            case { Kind: PhaseKind.Downloading or PhaseKind.Installing } p:
                var progress = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
                progress.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 80, Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                progress.Children.Add(Text(p.Text, "Caption"));
                detail.Children.Add(progress);
                break;
            case { Kind: PhaseKind.Confirm }:
                if (downloads.GetValueOrDefault(ext.Name) is { } d) { detail.Children.Add(Text(" ", "Caption")); detail.Children.Add(ConfirmCard(ext, d)); }
                break;
            case { Kind: PhaseKind.Installed }:
                var done = Text("✓ Installed. Its commands are in root search now; Settings → Raycast Extensions has its preferences.", "Body", new Thickness(0, 16, 0, 0));
                done.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush");
                detail.Children.Add(done);
                break;
            case { Kind: PhaseKind.Failed } f:
                var again = new Button { Content = "Try Again", MinWidth = 96 };
                again.Click += (_, _) => Prepare(ext);
                var why = new TextBlock { Text = f.Text, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12 };
                why.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                detail.Children.Add(Text(" ", "Caption"));
                detail.Children.Add(new SettingsCard { Header = "Couldn't install", Icon = "", Content = again, Body = why });
                break;
        }
    }

    private static readonly Dictionary<string, (string Glyph, string Label)> CapabilityInfo = new()
    {
        ["network"] = ("", "Talks to the network"), ["fs"] = ("", "Reads and writes files"), ["homedir"] = ("", "Looks in your home folder"),
        ["child_process"] = ("", "Runs other programs"), ["applescript"] = ("", "Runs AppleScript (not on Windows)"),
        ["native"] = ("", "Imports Swift or Rust code (not built here)"), ["clipboard"] = ("", "Uses the clipboard"),
        ["selection"] = ("", "Reads selected text or files"), ["oauth"] = ("", "Signs in with OAuth"), ["ai"] = ("", "Uses AI (your provider)"),
        ["env"] = ("", "Reads environment variables"), ["menubar"] = ("", "A tray-menu command"), ["browser"] = ("", "Reads browser tabs (not on Windows yet)"),
        ["windows"] = ("", "Lists and moves windows"),
    };

    private static string Size(long bytes) => bytes >= 1 << 20 ? $"{bytes / 1048576.0:0.#} MB" : $"{Math.Max(1, bytes / 1024)} KB";

    /// <summary>What the scan found, before anything is built; capabilities new in an update are marked.</summary>
    private SettingsCard ConfirmCard(StoreExtension ext, StoreDownload d)
    {
        var had = (ExtensionRegistry.LockEntry(ext.Name)?["capabilities"] as System.Text.Json.Nodes.JsonArray)?.Select(c => c?.ToString()).ToHashSet() ?? new();
        bool updating = ExtensionStore.InstalledTag(ext) != null;
        var body = new StackPanel();
        if (d.Scan.Capabilities.Count == 0) body.Children.Add(new Border { Style = (Style)FindResource("ListRow"), Child = Text("Nothing notable found in its source", "Body") });
        foreach (var c in d.Scan.Capabilities)
        {
            var (glyph, label) = CapabilityInfo.GetValueOrDefault(c.Key, ("", char.ToUpperInvariant(c.Description.FirstOrDefault()) + string.Concat(c.Description.Skip(1))));
            var g = new TextBlock { Text = glyph, Width = 28, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            g.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            g.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            var files = Text($"{c.Files.Count} file{(c.Files.Count == 1 ? "" : "s")}", "Caption");
            files.VerticalAlignment = VerticalAlignment.Center;
            files.ToolTip = string.Join("\n", c.Files);
            var name = Text(label, "Body");
            name.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel();
            DockPanel.SetDock(g, Dock.Left);
            DockPanel.SetDock(files, Dock.Right);
            row.Children.Add(g);
            row.Children.Add(files);
            var labelLine = new StackPanel { Orientation = Orientation.Horizontal, Children = { name } };
            if (updating && !had.Contains(c.Key)) labelLine.Children.Add(Badge("New", accent: true));
            row.Children.Add(labelLine);
            body.Children.Add(new Border { Style = (Style)FindResource("ListRow"), Child = row });
        }
        foreach (var w in d.Scan.Warnings) body.Children.Add(Text((w.StartsWith("   ", StringComparison.Ordinal) ? "    ↳ " : "⚠ ") + w.Trim(), "Caption", new Thickness(0, 6, 0, 0)));
        body.Children.Add(Text($"Dependencies: {(d.Scan.Dependencies.Count == 0 ? "none" : string.Join(", ", d.Scan.Dependencies))}", "Caption", new Thickness(0, 8, 0, 0)));
        var keys = d.Scan.Capabilities.Select(c => c.Key).ToHashSet();
        var sandbox = !Settings.Data.SandboxExtensions
            ? "The extension sandbox is off (Settings → Raycast Extensions): it would run with your full permissions."
            : keys.Contains("child_process") || keys.Contains("applescript")
                ? "It runs programs, so it runs at low integrity in a Job object instead of an AppContainer: it can read your files but write only its own folders. Treat it as fully trusted."
                : $"It runs in its own AppContainer and Job object: {(keys.Contains("network") ? "the network" : "no network")} and its own folders, plus what's listed here. Never BetterPalette's clipboard history or secrets.";
        body.Children.Add(Text(sandbox, "Caption", new Thickness(0, 6, 0, 0)));
        var cancel = new Button { Content = "Cancel", MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => Cancel(ext.Name);
        var go = new Button { Content = updating ? "Update" : "Install", MinWidth = 96, IsDefault = true };
        go.SetResourceReference(StyleProperty, "AccentButton");
        go.Click += (_, _) => Confirm(ext.Name);
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { cancel, go } });
        return new SettingsCard
        {
            Header = updating ? $"Update {ext.Title}?" : $"Install {ext.Title}?", Icon = "", Tag = "highlight",
            Description = $"{d.Files} files ({Size(d.Bytes)}) from raycast/extensions@{ext.Commit[..7]}, each matching GitHub's hash. It's built on this PC with the pinned toolchain; no install scripts run.",
            Body = body,
        };
    }

    // ---- Install flow ------------------------------------------------------------------------------------------------

    /// <summary>Step 1: download and scan, then wait for your yes.</summary>
    internal void Prepare(StoreExtension ext)
    {
        selection = ext.Name;
        if (ManagedPolicy.Current.ExtensionBlockReason(ext.Name) is { } why) { SetPhase(ext.Name, new Phase(PhaseKind.Failed, why)); return; }
        if (downloads.Remove(ext.Name, out var old)) ExtensionStore.Discard(old.Work);
        SetPhase(ext.Name, new Phase(PhaseKind.Downloading, "Downloading source…"));
        Task.Run(() =>
        {
            try
            {
                var d = ExtensionStore.Download(ext, status => Dispatcher.BeginInvoke(() => { if (phases.GetValueOrDefault(ext.Name)?.Kind == PhaseKind.Downloading) SetPhase(ext.Name, new Phase(PhaseKind.Downloading, status)); }));
                Dispatcher.BeginInvoke(() =>
                {
                    if (current != this) { ExtensionStore.Discard(d.Work); return; }
                    if (ExtensionStore.InstalledTag(ext) != null && ExtensionStore.InstalledTree(ext.Name) == d.Tree)
                    {
                        // Same source tree as what's installed: nothing to update.
                        ExtensionStore.Discard(d.Work);
                        SetPhase(ext.Name, new Phase(PhaseKind.Failed, $"Already up to date: the installed source is identical (tree {d.Tree[..7]})."));
                        return;
                    }
                    downloads[ext.Name] = d;
                    SetPhase(ext.Name, new Phase(PhaseKind.Confirm));
                });
            }
            catch (Exception e) when (e is StoreException or System.Net.Http.HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                Dispatcher.BeginInvoke(() => SetPhase(ext.Name, new Phase(PhaseKind.Failed, e is TaskCanceledException ? "GitHub didn't answer in time." : e.Message)));
            }
        });
    }

    /// <summary>Step 2: you agreed. Build and install off the UI thread.</summary>
    internal void Confirm(string name)
    {
        if (!downloads.Remove(name, out var d)) return;
        if (ManagedPolicy.Current.ExtensionBlockReason(name) is { } why) { ExtensionStore.Discard(d.Work); SetPhase(name, new Phase(PhaseKind.Failed, why)); return; }
        SetPhase(name, new Phase(PhaseKind.Installing, "Starting…"));
        var test = InstallOverride;
        Task.Run(() =>
        {
            string? problem = null;
            try
            {
                if (test != null) { problem = test(d); ExtensionStore.Discard(d.Work); }
                else ExtensionStore.Install(d, status => Dispatcher.BeginInvoke(() => SetPhase(name, new Phase(PhaseKind.Installing, status))));
            }
            catch (Exception e) when (e is StoreException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException) { problem = e.Message; }
            Dispatcher.BeginInvoke(() =>
            {
                if (problem != null) { SetPhase(name, new Phase(PhaseKind.Failed, problem)); return; }
                ExtensionRegistry.Reload();
                ExtensionRegistry.NotifyChanged(); // the palette's root index picks up its commands
                SetPhase(name, new Phase(PhaseKind.Installed));
                RenderList();
                if (test == null) Hud.Show($"Installed {d.Listing.Title}");
            });
        });
    }

    internal void Cancel(string name)
    {
        if (downloads.Remove(name, out var d)) ExtensionStore.Discard(d.Work);
        phases.Remove(name);
        RenderDetail();
    }

    private void Uninstall(StoreExtension ext)
    {
        if (ExtensionRegistry.Installed.FirstOrDefault(i => i.Name == ext.Name) is not { } installed) return;
        var (folders, secrets) = ExtensionRegistry.UninstallPlan(installed);
        var what = $"This removes {installed.Title} and everything it stored:\n\n" + string.Join("\n", folders.Select(f => "• " + f))
                   + "\n• its entry in extensions.lock.json" + (secrets > 0 ? $"\n• {secrets} saved secret{(secrets == 1 ? "" : "s")} (passwords, sign-in tokens)" : "");
        bool yes = UninstallConfirmation?.Invoke(what)
                   ?? MessageBox.Show(this, what, $"Uninstall {installed.Title}?", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        if (!yes) return;
        if (ExtensionRegistry.Uninstall(installed.Name) is { } problem) { SetPhase(ext.Name, new Phase(PhaseKind.Failed, problem)); return; }
        phases.Remove(ext.Name);
        RenderList();
        RenderDetail();
    }

    private void SetPhase(string name, Phase phase)
    {
        phases[name] = phase;
        if (name == selection) RenderDetail();
    }

    // ---- Tests -----------------------------------------------------------------------------------------------------------

    /// <summary>What the detail pane says, as text (headers, buttons, the confirm card), for the self-test.</summary>
    internal string DetailText()
    {
        var parts = new List<string>();
        void Walk(DependencyObject o)
        {
            switch (o)
            {
                case TextBlock t when t.Text.Trim().Length > 0: parts.Add(t.Text.Trim()); break;
                case Button { Content: string s }: parts.Add($"[{s}]"); break;
                case SettingsCard c:
                    parts.Add("{" + c.Header + "}");
                    if (c.Description is string desc) parts.Add(desc);
                    if (c.Body is DependencyObject b) Walk(b);
                    if (c.Content is DependencyObject content) Walk(content);
                    return;
            }
            if (o is Panel panel) foreach (UIElement child in panel.Children) Walk(child);
            else if (o is Border { Child: { } child }) Walk(child);
            else if (o is Decorator { Child: { } inner }) Walk(inner);
        }
        Walk(detail);
        return string.Join(" | ", parts);
    }

    /// <summary>The window as a PNG (off-screen windows render too).</summary>
    internal void Snapshot(string file)
    {
        UpdateLayout();
        var root = (FrameworkElement)Content;
        var dpi = VisualTreeHelper.GetDpi(this);
        var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle((Brush)FindResource("SolidBackgroundFillColorBaseBrush"), null, area);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, area);
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
