// Raycast extensions in the palette (the Mac's Palette.swift "Extension mode" and openExtension): root entries for
// installed commands ("ext:<name>/<command>"), view commands taking over the palette as Mode.Extension, no-view
// commands running headless, Configure Extension, and the extension keyword jump ("svg " → ext:svgl/index, from
// settings.json's keywords as on the Mac). Same class as PaletteWindow.xaml.cs; the hooks there are one line each.
//
// Drawing: list items are ResultsList rows and grid items its tiles (custom-drawn, ResultsList.Tiles.cs; tile images
// come from a bounded cache, ExtensionTiles.cs, that empties when the palette hides);
// Detail markdown and an item's detail go into FlowDocument viewers made here and laid over the palette's own detail
// pane; a password field is typed into a PasswordBox laid over the search field, so it never shows or reaches the
// field's undo history.
//
// Keys: ↵ and Ctrl+↵ run the first two actions, each action's own shortcut works (⌘ → Ctrl), Ctrl+K lists them all,
// Tab / Shift+Tab change the search bar's dropdown (or move between form fields), Esc or Backspace on an empty field
// goes back one view and then out, Ctrl+Shift+, configures the extension, Ctrl+Shift+P pins an item.

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BetterPalette.Core;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private ExtensionSession? extension;
    private readonly List<ExtensionHost> noViewHosts = new();
    private readonly Dictionary<object, ExtensionIcons.Plan> extensionPlans = new(ReferenceEqualityComparer.Instance);
    private FlowDocumentScrollViewer? extensionDetail;   // a Detail view: the whole content area
    private FlowDocumentScrollViewer? extensionSideDetail; // an item's detail: in the preview frame
    private PasswordBox? extensionSecret;
    private bool extensionRefreshing;
    private string? extensionStatus;
    private DispatcherTimer? extensionStatusTimer;
    private DispatcherTimer? extensionStopTimer;

    internal ExtensionSession? RunningExtension => extension;

    /// <summary>Called once from the constructor.</summary>
    private void WireExtensions()
    {
        ExtensionRegistry.Changed += () => ReloadIndexes();
        // After a sign-in in the browser, the command comes back in the palette (ExtensionOAuth.cs).
        ExtensionOAuth.OpenCommand = (action, launch) => OpenExtension(action, launch: launch);
        // An extension being uninstalled from Settings: its command leaves the palette first, so its files are free.
        ExtensionRegistry.Uninstalling += name => { if (extension?.Host.Ext.Name == name) { if (Mode == Mode.Extension) Enter(Mode.Root); else StopExtension(); } };
        // Menu-bar commands (the tray menu): restored a few seconds after launch, and re-checked when extensions change.
        // With none activated this reads a state.json per extension that has a menu-bar command, and starts nothing.
        ExtensionMenuBar.OpenCommand = (action, launch, configure) => OpenExtension(action, configure, launch);
        if (Settings.IsTestRun) return;
        ExtensionRegistry.Changed += () => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => ExtensionMenuBar.Sync(Dispatcher));
        var restore = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        restore.Tick += (_, _) => { restore.Stop(); ExtensionMenuBar.Sync(Dispatcher); };
        restore.Start();
    }

    // ---- Root search ------------------------------------------------------------------------------------------------

    /// <summary>A command's icon in root search: its own (or its extension's) asset, decoded off the UI thread.</summary>
    private Action<Row>? ExtensionCommandIcon(string action)
    {
        if (ExtensionRegistry.Find(action) is not { } found) return null;
        var file = found.Command.Icon ?? found.Ext.Icon;
        if (file == null) return null;
        var plan = ExtensionIcons.For(JsonValue.Create(file), found.Ext, IconPixels(), Dispatcher);
        return plan.Lazy;
    }

    /// <summary>Root search's actions on an extension command: open it, or its preferences (the Mac's ⌘↵).</summary>
    private List<PaletteAction> ExtensionRootActions(Hit hit)
    {
        var list = new List<PaletteAction> { new("Open Command", "↵", () => Open(hit)) };
        // A menu-bar command: Activate / Deactivate Menu Bar Command (the Mac's ⌘K actions).
        list.AddRange(ExtensionMenuBar.PaletteActions(hit.Action, Dispatcher).Select(a => a with { Run = () => { HidePalette(); a.Run(); } }));
        list.Add(new("Configure Extension", "Ctrl+Shift+,", () => { Remember(hit); OpenExtension(hit.Action, configure: true); }));
        return list;
    }

    /// <summary>"svg " in root search jumps into ext:svgl/index when settings.json's keywords say so (the Mac's key).</summary>
    private bool ExtensionKeywordJump(string text)
    {
        int space = text.IndexOf(' ');
        if (space <= 0) return false;
        var word = text[..space];
        foreach (var (key, words) in Settings.Data.Keywords)
        {
            if (!key.StartsWith("ext:", StringComparison.Ordinal) || !words.Any(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase))) continue;
            if (ExtensionRegistry.Find(key) == null) continue;
            var rest = text[(space + 1)..];
            OpenExtension(key);
            if (rest.Length > 0 && Mode == Mode.Extension) { SetQuery(rest); Refresh(); }
            return true;
        }
        return false;
    }

    // ---- Opening ---------------------------------------------------------------------------------------------------

    /// <summary>Opens "ext:&lt;extension&gt;/&lt;command&gt;": a view command takes over the palette, a no-view command runs
    /// headless. `configure`: its preferences form instead of running it.</summary>
    internal void OpenExtension(string action, bool configure = false, ExtLaunchOptions? launch = null)
    {
        if (ExtensionRegistry.Find(action) is not { } found) { Hud.Show("That extension isn't installed any more"); return; }
        var (ext, command) = found;
        if (ManagedPolicy.Current.ExtensionBlockReason(ext.Name) is { } blocked) { Hud.Show(blocked); return; }
        RecordChoice(action);
        // A menu-bar command lives in the tray menu: ↵ activates it (or refreshes it); only its preferences open here.
        if (command.IsMenuBar && !configure) { HidePalette(); ExtensionMenuBar.LaunchFromRoot(action, Dispatcher); return; }
        var host = new ExtensionHost(ext, command, Dispatcher) { LaunchOptions = launch ?? new ExtLaunchOptions() };
        host.OnLaunchCommand = (a, o) => OpenExtension(a, launch: o);
        host.OnPaste = () => Paste.Into(previousForeground, Dispatcher);
        host.SourceWindow = () => previousForeground;
        host.Applications = () => root.Catalog.Where(h => h.Kind == Kind.App)
            .Select(h => new JsonObject { ["id"] = h.Action, ["name"] = h.Title, ["path"] = h.Action }).ToList();
        host.FrontmostApplication = () =>
        {
            if (previousForeground == IntPtr.Zero) return null;
            Win32.GetWindowThreadProcessId(previousForeground, out uint pid);
            var path = Processes.ImagePath(pid);
            return path == null ? null : new JsonObject { ["id"] = path, ["name"] = Processes.WindowAppName(previousForeground) ?? Path.GetFileNameWithoutExtension(path), ["path"] = path };
        };
        host.SelectedText = done =>
        {
            // A Ctrl+C round trip needs the app in front: the palette steps aside for it, then comes back.
            bool wasShown = shown;
            if (wasShown) HidePalette();
            SelectionReader.Read(previousForeground, Dispatcher, text =>
            {
                if (wasShown && Mode == Mode.Extension) ShowPalette(Mode.Extension);
                done(text);
            });
        };
        bool runsHeadless = !command.IsView && !configure && ExtensionRegistry.Preferences(ext, command).Missing.Count == 0
                            && ExtensionRegistry.MissingArguments(command, host.LaunchOptions.Arguments).Count == 0;
        if (runsHeadless)
        {
            HidePalette();
            host.OnFailure = Hud.Show;
            host.Start();
            noViewHosts.RemoveAll(h => !h.IsRunning);
            noViewHosts.Add(host);
            return;
        }
        StopExtension();
        var session = new ExtensionSession(host) { PickFiles = PickExtensionFiles };
        host.OnCloseMainWindow = HidePalette;
        host.OnPopToRoot = () => Enter(Mode.Root);
        host.OnToast = ShowExtensionStatus;
        session.OnChange = reset => ExtensionDidChange(session, reset);
        extension = session;
        extensionPlans.Clear();
        if (!shown) ShowPalette(Mode.Extension); else Enter(Mode.Extension);
        if (configure) session.ShowPreferences(command.IsView ? ExtensionSession.After.Launch : ExtensionSession.After.Close);
        else session.Start(); // asks for missing arguments first
    }

    /// <summary>Leaving Mode.Extension (Esc, another mode, the palette hidden for a while) ends the command's process.</summary>
    private void LeaveExtension(Mode next)
    {
        if (Mode == Mode.Extension && next != Mode.Extension) StopExtension();
    }

    private void StopExtension()
    {
        extensionStopTimer?.Stop();
        extension?.Host.Stop();
        extension = null;
        extensionPlans.Clear();
        ReleaseExtensionTiles(ended: true);
        ExtensionLayout();
    }

    /// <summary>The palette hid while a command was open: its process ends 8 s later unless the palette comes back (the Mac's).</summary>
    private void ExtensionHidden()
    {
        if (Mode != Mode.Extension || extension == null) return;
        ReleaseExtensionTiles(ended: false);
        var session = extension;
        extensionStopTimer?.Stop();
        extensionStopTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(8) };
        extensionStopTimer.Tick += (_, _) =>
        {
            extensionStopTimer?.Stop();
            if (!shown && extension == session && Mode == Mode.Extension) Enter(Mode.Root);
        };
        extensionStopTimer.Start();
    }

    // ---- Drawing -----------------------------------------------------------------------------------------------------

    private void RefreshExtension()
    {
        if (extension is not { } session) { hits = new(); rows = new(); return; }
        // Typing may start a form edit or toggle a checkbox, which asks for a redraw: that one waits until this one is done.
        bool nested = extensionRefreshing;
        extensionRefreshing = true;
        try { session.SetQuery(Query); }
        finally { extensionRefreshing = nested; }
        if (session.ShowsTiles) { RefreshExtensionTiles(session); return; }
        extensionTileItems = null;
        Results.Tiles = null;
        var shownRows = session.Rows();
        rows = shownRows.Select(ExtensionRow).ToList();
        hits = shownRows.Select((r, i) => new Hit(Kind.Command, r.Title, r.Subtitle, "extrow:" + i)).ToList();
    }

    // ---- Grid tiles ----------------------------------------------------------------------------------------------------

    private ExtensionTileCache? extensionTileCache;
    private IReadOnlyList<ExtItem>? extensionTileItems; // the grid's items, in row order, while tiles are on screen
    private readonly Dictionary<ExtItem, ExtTileContent> extensionTileContent = new();
    private static readonly Dictionary<System.Windows.Media.Color, System.Windows.Media.Brush> TileBrushes = new();

    /// <summary>A Grid view: one row per item for the keys and actions, drawn as tiles (ResultsList.Tiles.cs). The rows
    /// carry text only; images come from the bounded tile cache when a tile is drawn.</summary>
    private void RefreshExtensionTiles(ExtensionSession session)
    {
        var items = session.Visible;
        var list = new List<Row>(items.Count);
        var tiles = new List<ResultsList.Tile>(items.Count);
        var found = new List<Hit>(items.Count);
        string? last = null;
        ExtGridStyle? lastStyle = null;
        ResultsList.Tile shared = new(5);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            // A new section starts a new line of tiles, titled or not ("" has no header).
            string? section = i == 0 || item.Section != last ? item.Section ?? "" : null;
            last = item.Section;
            var style = item.Grid ?? session.Current?.GridStyle ?? new ExtGridStyle();
            if (!ReferenceEquals(style, lastStyle)) { shared = new ResultsList.Tile(style.Columns, style.Aspect, style.Fill, style.Inset); lastStyle = style; }
            var content = TileContent(item, session.Host.Ext);
            tiles.Add(content.Kind == ExtTileContent.Kinds.Color ? shared with { Color = TileBrush(content.Color) } : shared);
            bool text = content.Kind is ExtTileContent.Kinds.Glyph or ExtTileContent.Kinds.Emoji;
            bool emoji = content.Kind == ExtTileContent.Kinds.Emoji;
            // An emoji tile gets its colour bitmap the way the emoji grid does (EmojiArt, shared and small), once drawn.
            list.Add(new Row { Title = item.Title, Subtitle = item.Subtitle, Section = section, Glyph = text ? content.Text : "", GlyphIsEmoji = emoji, LazyIcon = emoji ? EmojiIcon(content.Text) : null });
            found.Add(new Hit(Kind.Command, item.Title, item.Subtitle, "extrow:" + i));
        }
        extensionTileItems = items;
        extensionTileCache ??= new ExtensionTileCache(Dispatcher, Results.InvalidateVisual);
        Results.TileImage = ExtensionTileImage;
        Results.Tiles = tiles;
        rows = list;
        hits = found;
    }

    private ExtTileContent TileContent(ExtItem item, InstalledExtension ext)
    {
        if (!extensionTileContent.TryGetValue(item, out var content)) extensionTileContent[item] = content = ExtTileContent.From(item.Icon, ext);
        return content;
    }

    private static System.Windows.Media.Brush TileBrush(System.Windows.Media.Color color)
    {
        if (TileBrushes.TryGetValue(color, out var brush)) return brush;
        if (TileBrushes.Count > 512) TileBrushes.Clear();
        var made = new System.Windows.Media.SolidColorBrush(color);
        made.Freeze();
        return TileBrushes[color] = made;
    }

    /// <summary>ResultsList asks for tile i's image while drawing: from the cache, or null while it loads (the cache
    /// redraws the list when it arrives). Decoded at the pixels it covers: DIPs × the palette's scale × the monitor's DPI.</summary>
    private System.Windows.Media.ImageSource? ExtensionTileImage(int index, double side)
    {
        if (extension is not { } session || extensionTileItems is not { } items || index < 0 || index >= items.Count || extensionTileCache is not { } cache) return null;
        var item = items[index];
        var content = TileContent(item, session.Host.Ext);
        if (content.Kind != ExtTileContent.Kinds.Image) return null;
        double dpi = hwnd != IntPtr.Zero ? Win32.GetDpiForWindow(hwnd) : 96;
        int px = (int)Math.Ceiling(side * scale * dpi / 96.0 / 8) * 8;
        return cache.Get(content, px, item.Grid?.Fill == true);
    }

    /// <summary>The grid's images go when the palette hides or the command ends: nothing of them stays in the hidden app.</summary>
    private void ReleaseExtensionTiles(bool ended)
    {
        extensionTileCache?.Clear();
        extensionTileContent.Clear();
        if (!ended) return;
        extensionTileItems = null;
        extensionTileCache = null;
        Results.TileImage = null;
        Results.Tiles = null;
    }

    private Row ExtensionRow(ExtRow r)
    {
        ExtensionIcons.Plan? plan = null;
        if (r.Icon != null && extension is { } session)
        {
            object key = (object?)r.Item ?? r.Icon;
            if (!extensionPlans.TryGetValue(key, out plan))
            {
                plan = ExtensionIcons.For(r.Icon, session.Host.Ext, IconPixels(), Dispatcher, (path, row) => icons?.Request(path, row));
                extensionPlans[key] = plan;
            }
        }
        var glyph = plan is { Glyph.Length: > 0 } ? plan.Glyph : r.Glyph;
        var row = new Row
        {
            Title = r.Title, Subtitle = r.Subtitle, Accessory = r.Accessory, Section = r.Section,
            Glyph = glyph, GlyphIsEmoji = plan?.Emoji == true, LazyIcon = plan?.Lazy,
        };
        if (plan?.Image != null) row.Icon = plan.Image;
        return row;
    }

    /// <summary>The extension rendered, pushed or popped a view, or a form changed: redraw, keeping the selection unless told
    /// otherwise. Deferred when it happens inside a refresh (typing that starts a form edit).</summary>
    private void ExtensionDidChange(ExtensionSession session, bool reset)
    {
        if (Mode != Mode.Extension || extension != session) return;
        if (extensionRefreshing) { Dispatcher.BeginInvoke(DispatcherPriority.Input, () => ExtensionDidChange(session, reset)); return; }
        extensionRefreshing = true;
        try
        {
            if (Query != session.Query) SetQuery(session.Query);
            Placeholder.Text = session.Placeholder;
            Placeholder.Visibility = Query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ModeChipText.Text = session.Title;
            int keep = Results.SelectedIndex;
            extensionPlans.Clear();
            extensionTileContent.Clear();
            Refresh(keepSelection: !reset);
            int? preferred = reset ? session.TakePreferredSelection() : null;
            if (preferred is { } p || !reset && keep >= 0)
            {
                Select(preferred ?? keep);
                SelectionChanged();
            }
            ExtensionLayout();
        }
        finally { extensionRefreshing = false; }
    }

    /// <summary>Shows the right surfaces for the current view: the list, a full Detail, or the list with an item's detail.</summary>
    private void ExtensionLayout()
    {
        var session = Mode == Mode.Extension ? extension : null;
        bool detail = session?.IsDetailView == true && session.Failure == null;
        bool side = session?.ShowsSideDetail == true;
        if (detail && extensionDetail == null)
        {
            extensionDetail = NewViewer();
            Grid.SetColumnSpan(extensionDetail, 2);
            extensionDetail.Margin = new Thickness(4, 0, 4, 0);
            ContentArea.Children.Insert(ContentArea.Children.IndexOf(ActionPanel), extensionDetail);
        }
        if (side && extensionSideDetail == null)
        {
            extensionSideDetail = NewViewer();
            ((Grid)PreviewFrame.Child).Children.Add(extensionSideDetail);
        }
        if (extensionDetail != null) extensionDetail.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
        if (extensionSideDetail != null) extensionSideDetail.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        if (session == null) { if (extensionSecret != null) EndSecretEdit(); return; }
        Results.Visibility = detail ? Visibility.Collapsed : Visibility.Visible;
        ListColumn.Width = side ? new GridLength(42, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
        DetailColumn.Width = side ? new GridLength(58, GridUnitType.Star) : new GridLength(0);
        Detail.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        if (side)
        {
            DetailText.Visibility = Visibility.Collapsed;
            DetailImage.Source = null;
            PreviewFrame.Visibility = Visibility.Visible;
        }
        if (detail && session.Current is { } screen)
        {
            extensionDetail!.Document = ExtensionMarkdown.Render(screen.Markdown, screen.Metadata, session.Host.Ext, Dispatcher, OpenFromExtension);
        }
        // A password field: typed into a PasswordBox over the search field.
        if (session.Editing is { Field.Kind: ExtFormField.FieldKind.Password } && extensionSecret == null) BeginSecretEdit();
        else if (session.Editing is not { Field.Kind: ExtFormField.FieldKind.Password } && extensionSecret != null) EndSecretEdit();
    }

    private FlowDocumentScrollViewer NewViewer() => new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false, IsToolBarVisible = false, IsSelectionEnabled = false, Visibility = Visibility.Collapsed,
    };

    /// <summary>The file dialog is open over the palette: losing the focus to it doesn't hide the palette.</summary>
    private bool extensionFileDialog;

    /// <summary>Form.FilePicker: Windows' file (or folder) dialog, owned by the palette. Null if you cancelled.</summary>
    private List<string>? PickExtensionFiles(ExtFormField field)
    {
        extensionFileDialog = true;
        try
        {
            var options = FileOpenDialog.For(field.AllowMultiple, field.ChooseDirectories, field.ChooseFiles, field.ShowHidden);
            return FileOpenDialog.Show(hwnd, field.Title, options);
        }
        catch (System.Runtime.InteropServices.COMException e) { ShowExtensionStatus($"Couldn't open the file dialog: {e.Message}", "Failure"); return null; }
        finally
        {
            extensionFileDialog = false;
            if (shown) { Activate(); SearchBox.Focus(); }
        }
    }

    private void OpenFromExtension(string target)
    {
        if (ExtensionHost.Open(target, null) is { } problem) Hud.Show(problem); else HidePalette();
    }

    private void ExtensionSelectionChanged()
    {
        if (extension is not { } session) return;
        int index = Results.SelectedIndex;
        session.SelectionChanged(index);
        if (session.ShowsSideDetail && extensionSideDetail != null)
        {
            var item = session.Item(index);
            extensionSideDetail.Document = ExtensionMarkdown.Render(item?.Detail, Array.Empty<ExtMetaEntry>(), session.Host.Ext, Dispatcher, OpenFromExtension);
            var meta = item?.DetailMetadata.Select(MetaRow).OfType<InfoRow>().ToList() ?? new();
            InfoRows.ItemsSource = meta;
            InfoPanel.Visibility = meta.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static InfoRow? MetaRow(ExtMetaEntry e) => e switch
    {
        ExtMetaEntry.Label l => new InfoRow(l.Title, l.Text),
        ExtMetaEntry.Link k => new InfoRow(k.Title, k.Text, k.Target.Length > 0 ? k.Target : null),
        ExtMetaEntry.Tags t => new InfoRow(t.Title, string.Join(" · ", t.Items)),
        _ => null,
    };

    private string ExtensionFooter() => extensionStatus ?? extension?.Footer ?? "";

    /// <summary>Toasts land in the footer pill while the palette is open, a HUD once it has closed (as on the Mac).</summary>
    private void ShowExtensionStatus(string text, string style)
    {
        if (!shown) { Hud.Show(text); return; }
        extensionStatus = style.Contains("fail", StringComparison.OrdinalIgnoreCase) ? "⚠ " + text : text;
        UpdateFooter();
        extensionStatusTimer?.Stop();
        extensionStatusTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(2.5) };
        extensionStatusTimer.Tick += (_, _) => { extensionStatusTimer?.Stop(); extensionStatus = null; UpdateFooter(); };
        extensionStatusTimer.Start();
    }

    private List<PaletteAction> ExtensionActions() => extension?.Actions(Results.SelectedIndex) ?? new();

    // ---- Keys --------------------------------------------------------------------------------------------------------

    /// <summary>true: handled here; false: not handled, and the focused control gets the key (the password box);
    /// null: not ours, the palette's usual keys apply.</summary>
    private bool? HandleExtensionKey(Key key, ModifierKeys mods)
    {
        if (extension is not { } session) return null;
        if (extensionSecret != null)
        {
            if (key == Key.Enter && mods == ModifierKeys.None) { var secret = extensionSecret.Password; EndSecretEdit(); session.CommitEdit(secret); return true; }
            if (key == Key.Escape) { EndSecretEdit(); session.CancelEdit(); return true; }
            if (key == Key.Tab) { session.SetSecretDraft(extensionSecret.Password); EndSecretEdit(); session.CycleDropdown(mods == ModifierKeys.Shift ? -1 : 1); return true; }
            // Typing, Backspace, arrows, Ctrl+V: the password box's (the search field behind it is empty).
            if ((mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 || IsEditingChord(key, mods)) return false;
        }
        switch (key)
        {
            case Key.Escape when session.CanPop:
                session.PopView();
                return true;
            case Key.Back when mods == ModifierKeys.None && Query.Length == 0 && session.CanPop:
                session.PopView();
                return true;
            case Key.Tab when mods is ModifierKeys.None or ModifierKeys.Shift:
                session.CycleDropdown(mods == ModifierKeys.Shift ? -1 : 1);
                return true;
            // A grid: the arrows move in two dimensions (the field's caret stays put, as in the emoji grid).
            case Key.Left or Key.Right when mods == ModifierKeys.None && session.ShowsTiles:
                Move(key == Key.Right ? 1 : -1);
                return true;
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown when mods == ModifierKeys.None && session.ShowsTiles:
                int to = Results.SelectedIndex;
                for (int step = key is Key.PageUp or Key.PageDown ? 3 : 1; step > 0; step--) to = Results.Neighbor(to, key is Key.Down or Key.PageDown);
                Select(to);
                SelectionChanged();
                return true;
            case Key.Down or Key.Up or Key.PageDown or Key.PageUp when mods == ModifierKeys.None && session.IsDetailView && extensionDetail != null:
                var scroller = FindChild<ScrollViewer>(extensionDetail);
                if (scroller != null)
                {
                    double step = key is Key.PageDown or Key.PageUp ? scroller.ViewportHeight * 0.9 : 40;
                    scroller.ScrollToVerticalOffset(scroller.VerticalOffset + (key is Key.Down or Key.PageDown ? step : -step));
                }
                return true;
        }
        if (mods != ModifierKeys.None && !IsEditingChord(key, mods) && session.ActionMatching(key, mods, Results.SelectedIndex) is { } action)
        {
            action.Run();
            return true;
        }
        return null;
    }

    private void BeginSecretEdit()
    {
        if (SearchBox.Parent is not Grid field) return;
        extensionSecret = new PasswordBox
        {
            FontSize = SearchBox.FontSize, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = SearchBox.Foreground,
            CaretBrush = SearchBox.CaretBrush, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, FocusVisualStyle = null,
        };
        extensionSecret.PasswordChanged += (_, _) =>
        {
            if (extensionSecret == null) return;
            extension?.SetSecretDraft(extensionSecret.Password);
            Placeholder.Visibility = extensionSecret.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        field.Children.Add(extensionSecret);
        SearchBox.Visibility = Visibility.Hidden;
        extensionSecret.Focus();
        Keyboard.Focus(extensionSecret);
    }

    private void EndSecretEdit()
    {
        if (extensionSecret == null) return;
        var box = extensionSecret;
        extensionSecret = null;
        box.Clear();
        if (box.Parent is Grid field) field.Children.Remove(box);
        SearchBox.Visibility = Visibility.Visible;
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
    }

    // ---- Tests --------------------------------------------------------------------------------------------------------

    /// <summary>Runs a command through the real host in this palette (no window shown; --selftest). `pump` waits for
    /// `until` while the dispatcher runs.</summary>
    internal ExtensionSession? TestOpenExtension(string action, Action<string, JsonObject> sideEffects, ExtLaunchOptions? launch = null)
    {
        if (ExtensionRegistry.Find(action) is not { } found) return null;
        StopExtension();
        var host = new ExtensionHost(found.Ext, found.Command, Dispatcher) { SideEffectOverride = sideEffects, LaunchOptions = launch ?? new ExtLaunchOptions() };
        var session = new ExtensionSession(host);
        host.OnPopToRoot = () => Enter(Mode.Root);
        host.OnToast = (_, _) => { };
        session.OnChange = reset => ExtensionDidChange(session, reset);
        extension = session;
        Enter(Mode.Extension);
        session.Start();
        return session;
    }

    internal IReadOnlyList<Row> TestRows => rows;
    // Grid tiles: the layout the list was given, a tile's image as the list would ask for it, and the cache behind it.
    internal IReadOnlyList<ResultsList.Tile>? TestTiles => Results.Tiles;
    internal int TestSelectedIndex => Results.SelectedIndex;
    internal int TestFirstVisibleRow => Results.FirstVisibleIndex;
    internal System.Windows.Media.ImageSource? TestTileImage(int index, double side) => ExtensionTileImage(index, side);
    internal ExtensionTileCache? TestTileCache => extensionTileCache;
    internal void TestReleaseTiles() => ReleaseExtensionTiles(ended: false);
    internal (int Drawn, int WithImage) TestTileDraw => Results.LastTileDraw;
    internal void TestScrollResults(int notches) => Results.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120 * notches) { RoutedEvent = UIElement.MouseWheelEvent });
    internal long TestRenderList()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        Results.InvalidateVisual();
        Results.UpdateLayout();
        return System.Diagnostics.Stopwatch.GetTimestamp() - start;
    }
    internal List<PaletteAction> TestExtensionActions() => Actions();
    internal void TestType(string text) { SearchBox.Text = text; }
    internal bool TestKey(Key key, ModifierKeys mods = ModifierKeys.None) => HandleKey(key, mods, false);

    /// <summary>The password box laid over the field, if one is up, and a way to type into it.</summary>
    internal bool TestSecretBox(out Action<string> type)
    {
        var box = extensionSecret;
        type = text => { if (box != null) box.Password = text; };
        return box != null;
    }
    internal void TestSelect(int index) { Select(index); SelectionChanged(); }
    internal string TestFooter => FooterLeftPillText.Text;
    internal string TestDetailText => extensionDetail?.Document is { } doc && extensionDetail.Visibility == Visibility.Visible ? ExtensionMarkdown.PlainText(doc) : "";
    internal void TestLeaveExtension() => Enter(Mode.Root);
}
