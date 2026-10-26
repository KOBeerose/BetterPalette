// Settings → an installed Raycast extension's own page: one sidebar entry per extension under "Extensions", as the Mac
// has them (macos/Sources/ExtensionsSettings.swift: ExtensionSidebarSection, ExtensionPage). The header is its icon, its
// title after "Raycast Extensions ›" and its description; then a switch for all its commands (PowerToys' "Enable …" row,
// where the Mac has a toolbar switch), its preferences, its commands (alias, hotkey, on or off, and a command's own
// preferences under a chevron), what its install-time scan found, and where it came from (author, installed, source,
// updates, folder, sign out, uninstall).
//
// A page is built the first time it's shown (ExtensionPanel), so thirty extensions cost thirty sidebar rows when Settings
// opens, not thirty pages. Icons are decoded off the UI thread and arrive when ready (SettingsPicture); the window keeps
// them, not a process-wide cache, so they go when it closes.

using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using BetterPalette.Extensions;

namespace BetterPalette;

public partial class SettingsWindow
{
    /// <summary>The pages built so far, by page id ("ext:svgl").</summary>
    private readonly Dictionary<string, PagePanel> extensionPages = new(StringComparer.Ordinal);
    /// <summary>Per built page: refreshes its "Enable" row and command boxes after a change made elsewhere.</summary>
    private readonly Dictionary<string, Action<HashSet<string>, int>> extensionPageRefresh = new(StringComparer.Ordinal);
    /// <summary>Icons by file, decoded once per window.</summary>
    private readonly Dictionary<string, (SettingsPicture Picture, InstalledExtension Ext, string Icon)> pictures = new(StringComparer.OrdinalIgnoreCase);

    private const string ExtensionPagePrefix = "ext:";

    private static string ExtensionPageId(InstalledExtension ext) => ExtensionPagePrefix + ext.Name;

    private static bool IsExtensionPage(string id) => id.StartsWith(ExtensionPagePrefix, StringComparison.Ordinal);

    /// <summary>The sidebar's "Extensions" group: one entry per installed extension, by title, with its icon.</summary>
    private IEnumerable<NavEntry> ExtensionNavEntries()
    {
        var overview = SettingsPages.Windows.First(p => p.Id == "Extensions");
        foreach (var ext in ExtensionRegistry.Installed.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            yield return new NavEntry(ExtensionPageId(ext), ext.Title, overview.Glyph)
            {
                Group = "Extensions", Crumb = overview.Title, Tile = overview.Tile,
                Subtitle = ext.Description.Length > 0 ? ext.Description : $"{ext.Commands.Count} command{(ext.Commands.Count == 1 ? "" : "s")}",
                Keywords = $"{ext.Name} {ext.Author}", Picture = PictureFor(ext, ext.Icon),
            };
        }
    }

    /// <summary>The sidebar again after an install or uninstall: the pages of extensions that went are dropped, and one
    /// shown that went leaves for the overview.</summary>
    private void RefreshExtensionNav()
    {
        if (Nav.ItemsSource == null) return; // still being built: WireNavigation lists them
        ForgetExtensionPages();
        pages = null;
        ShowNavItems();
        if (currentPage != null && IsExtensionPage(currentPage))
        {
            var id = currentPage;
            currentPage = null; // shown again, rebuilt
            ShowPage(Pages.Any(p => p.Id == id) ? id : "Extensions", remember: false);
        }
    }

    /// <summary>Drops the built pages; each is built again when next shown (with what changed: a scan, the sandbox switch).</summary>
    private void ForgetExtensionPages()
    {
        foreach (var page in extensionPages.Values) (page.Parent as Panel)?.Children.Remove(page);
        extensionPages.Clear();
        extensionPageRefresh.Clear();
        if (currentPage != null && IsExtensionPage(currentPage) && IsLoaded)
        {
            var id = currentPage;
            Dispatcher.BeginInvoke(() => { if (currentPage == id && !extensionPages.ContainsKey(id)) { currentPage = null; ShowPage(id, remember: false); } });
        }
    }

    /// <summary>An extension's page, built the first time it's asked for; the overview if it isn't installed any more.</summary>
    private StackPanel ExtensionPanel(string id)
    {
        if (extensionPages.TryGetValue(id, out var built)) return built;
        var ext = ExtensionRegistry.Installed.FirstOrDefault(e => ExtensionPageId(e) == id);
        if (ext == null) return PageExtensions;
        var page = new PagePanel { Tag = ext.Title, Visibility = Visibility.Collapsed };
        Timed("ExtensionPage", () => FillExtensionPage(page, ext));
        ((Panel)PageAbout.Parent).Children.Add(page);
        extensionPages[id] = page;
        return page;
    }

    private void RefreshExtensionPage(InstalledExtension ext, HashSet<string> disabled, int on)
    {
        if (extensionPageRefresh.TryGetValue(ExtensionPageId(ext), out var refresh)) refresh(disabled, on);
    }

    private void FillExtensionPage(PagePanel page, InstalledExtension ext)
    {
        var s = Settings.Data;
        var disabled = s.DisabledCommands.ToHashSet(StringComparer.Ordinal);
        int on = ext.Commands.Count(c => !disabled.Contains(ExtensionRegistry.Action(ext, c)));
        page.Children.Add(MakeText(ext.Title, "PageTitle"));

        // All its commands, on or off.
        var all = new CheckBox { Style = SettingsStyle("ToggleSwitch"), IsChecked = on > 0 };
        AutomationProperties.SetName(all, $"Enable {ext.Title}");
        var enable = new SettingsCard
        {
            Header = $"Enable {ext.Title}", Icon = "", Keywords = "enable disable turn on off all commands extension",
            Description = EnabledText(ext, on), Content = all,
        };
        all.Click += (_, _) => SetExtensionEnabled(ext, all.IsChecked == true);
        page.Children.Add(enable);
        if (ManagedPolicy.Current.ExtensionBlockReason(ext.Name) is { } blocked)
            page.Children.Add(new SettingsCard { Header = "Blocked by your organization", Icon = "", Keywords = "managed policy blocked", Description = blocked });
        if (!ext.DeclaresWindows)
            page.Children.Add(new SettingsCard { Header = "Made for macOS", Icon = "", Keywords = "macos platform windows", Description = "Its manifest lists only macOS: some commands may not work here." });

        // Its own preferences (the Mac's first card), saved as they change.
        var shared = ExtensionRegistry.DeclaredPreferences(ext, null).ToList();
        var stored = ExtensionRegistry.StoredPreferences(ext);
        if (shared.Count > 0)
        {
            page.Children.Add(MakeText("Preferences", "GroupHeader"));
            foreach (var p in shared) page.Children.Add(PreferenceCard(ext, p, stored.GetValueOrDefault(p.Name) ?? p.InitialValue));
        }

        // Its commands: alias, hotkey and a checkbox each; a command's own preferences under a chevron.
        page.Children.Add(MakeText("Commands", "GroupHeader"));
        var boxes = new List<(CheckBox Box, string Action)>();
        foreach (var c in ext.Commands)
        {
            var action = ExtensionRegistry.Action(ext, c);
            var box = new CheckBox { IsChecked = !disabled.Contains(action), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), ToolTip = "Show in search" };
            AutomationProperties.SetName(box, $"Show {c.Title} in search");
            box.Click += (_, _) => { SetCommandsEnabled(new[] { action }, box.IsChecked == true); ExtensionCommandsChanged(ext); };
            boxes.Add((box, action));
            var row = aliasRows.FirstOrDefault(r => r.Action == action)
                      ?? new AliasRow { Title = c.Title, Action = action, Alias = s.Aliases.GetValueOrDefault(action, ""), Hotkey = s.CommandHotkeys.GetValueOrDefault(action, "") };
            var controls = HStack(CommandAliasBox(row, c.Title), CommandHotkeyBox(row, c.Title), box);
            var card = new SettingsCard
            {
                Header = c.Title, Icon = "", Content = controls,
                Description = OneLine(CommandLine(ext, c)),
                Keywords = $"command alias hotkey {c.Name} {string.Join(' ', c.Keywords)}",
            };
            if (PictureFor(ext, c.Icon ?? ext.Icon) is { } picture) card.SetBinding(SettingsCard.PictureProperty, new Binding(nameof(SettingsPicture.Image)) { Source = picture });
            var own = ExtensionRegistry.DeclaredPreferences(ext, c).Where(p => p.Command != null).ToList();
            if (own.Count > 0)
            {
                // Raycast's "Title ›": the command's preferences open below it.
                var body = new StackPanel();
                foreach (var p in own) body.Children.Add(new Border { Style = SettingsStyle("ListRow"), Child = PreferenceRow(ext, p, stored.GetValueOrDefault(p.Name) ?? p.InitialValue) });
                var expand = new Button { Style = SettingsStyle("IconButton"), Content = "", FontSize = 12, Margin = new Thickness(8, 0, -8, 0), ToolTip = "Its preferences" };
                AutomationProperties.SetName(expand, $"{c.Title}'s preferences");
                expand.Click += (_, _) =>
                {
                    bool open = card.Body == null;
                    card.Body = open ? body : null;
                    expand.Content = open ? "" : "";
                };
                controls.Children.Add(expand);
            }
            page.Children.Add(card);
        }

        // What its install-time scan found.
        var caps = ExtensionRegistry.Capabilities(ext.Name);
        page.Children.Add(MakeText("What it can do", "GroupHeader"));
        if (caps.Count == 0) page.Children.Add(new SettingsCard { Header = "Nothing notable found", Icon = "", Keywords = "capabilities scan permissions" });
        foreach (var key in caps.Order(StringComparer.Ordinal))
        {
            var (glyph, label) = CapabilityInfo(key);
            page.Children.Add(new SettingsCard { Header = label, Icon = glyph, Keywords = "capabilities scan permissions " + key });
        }
        bool trusted = caps.Contains("child_process") || caps.Contains("applescript");
        page.Children.Add(MakeText(!s.SandboxExtensions
            ? "Found by scanning its source when it was installed. The extension sandbox is off (Raycast Extensions → Sandbox), so it runs with your full permissions."
            : trusted
                ? "Found by scanning its source when it was installed. It runs other programs, so it's fully trusted and runs at low integrity instead of in an AppContainer."
                : "Found by scanning its source when it was installed. It runs in its own AppContainer: its own folder, the network only if listed here, never your documents, BetterPalette's clipboard history or secrets.",
            "Footnote", new Thickness(14, 8, 14, 0)));

        // About: where it came from, and managing it.
        page.Children.Add(MakeText("About", "GroupHeader"));
        var lockEntry = ExtensionRegistry.LockEntry(ext.Name);
        if (ext.Author.Length > 0) page.Children.Add(InfoCard("Author", "", Value(ext.Author)));
        if (DateTimeOffset.TryParse(lockEntry?["installed_at"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
            page.Children.Add(InfoCard("Installed", "", Value(at.LocalDateTime.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture))));
        if (lockEntry?["source"]?["commit"]?.ToString() is { Length: > 0 } commit)
            page.Children.Add(InfoCard("Source", "", SourceLink(ext, lockEntry["source"]!, commit)));
        page.Children.Add(InfoCard("Updates", "", UpdateStatus(ext)));
        var folder = new Button { Content = "Open", MinWidth = 80 };
        folder.Click += (_, _) => OpenFolder(ext.Dir);
        page.Children.Add(InfoCard("Folder", "", folder));
        if (ExtensionOAuth.HasTokens(ext.Name))
        {
            var signOut = new Button { Content = "Sign out", MinWidth = 96 };
            signOut.Click += (_, _) => { ExtensionOAuth.RemoveAll(ext.Name); ForgetExtensionPages(); };
            page.Children.Add(new SettingsCard { Header = "Signed in", Icon = "", Keywords = "sign out oauth token", Description = "Its sign-in tokens are kept encrypted with Windows DPAPI, outside its sandbox.", Content = signOut });
        }
        var uninstall = new Button { Content = "Uninstall…", MinWidth = 96 };
        uninstall.Click += (_, _) => ConfirmUninstall(ext);
        page.Children.Add(new SettingsCard
        {
            Header = "Uninstall", Icon = "", Keywords = "uninstall remove delete extension",
            Description = "Removes it with its preferences, stored data, passwords and sign-in tokens.", Content = uninstall,
        });

        extensionPageRefresh[ExtensionPageId(ext)] = (off, count) =>
        {
            all.IsChecked = count > 0;
            enable.Description = EnabledText(ext, count);
            foreach (var (box, action) in boxes) box.IsChecked = !off.Contains(action);
        };
    }

    private static string EnabledText(InstalledExtension ext, int on) =>
        on == 0 ? "Its commands are left out of search." : on == ext.Commands.Count ? (on == 1 ? "Its command is in search." : $"All {on} of its commands are in search.") : $"{on} of its {ext.Commands.Count} commands are in search.";

    /// <summary>A command's secondary line: its description, and what kind it is when it isn't a plain one.</summary>
    private static string CommandLine(InstalledExtension ext, ExtensionCommand c)
    {
        var description = c.Manifest["description"]?.ToString() ?? c.Subtitle;
        var kind = c.Mode switch
        {
            "no-view" => c.Interval is { } every ? $"Runs every {IntervalText(every)}" : "",
            "menu-bar" => "Tray menu" + (ExtensionMenuBar.IsActivated(ext, c) ? ", activated" : " once activated")
                          + (c.Interval is { } every ? $", every {IntervalText(every < MenuBarCommand.MinimumInterval ? MenuBarCommand.MinimumInterval : every)}" : ""),
            _ => "",
        };
        return kind.Length == 0 ? description : description.Length == 0 ? kind : $"{kind} · {description}";
    }

    /// <summary>A command's alias box (the Mac's AliasBox): "Alias" until there's one; saved on leaving it.</summary>
    private FrameworkElement CommandAliasBox(AliasRow row, string title)
    {
        var box = new TextBox { DataContext = row, VerticalContentAlignment = VerticalAlignment.Center };
        box.SetBinding(TextBox.TextProperty, new Binding(nameof(AliasRow.Alias)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
        box.LostFocus += OnAliasEdited;
        AutomationProperties.SetName(box, $"Alias for {title}");
        return WithPlaceholder(box, "Alias", 104);
    }

    /// <summary>A command's hotkey box (the Mac's HotkeyBox): click, then press the keys; Backspace clears (OnHotkeyBoxLoaded).</summary>
    private FrameworkElement CommandHotkeyBox(AliasRow row, string title)
    {
        var box = new TextBox
        {
            DataContext = row, Text = row.Hotkey, IsReadOnly = true, IsReadOnlyCaretVisible = false, TextAlignment = TextAlignment.Center,
            ToolTip = "Hotkey: click, then press the keys", Margin = new Thickness(8, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center,
        };
        box.Loaded += OnHotkeyBoxLoaded;
        AutomationProperties.SetName(box, $"Hotkey for {title}");
        return WithPlaceholder(box, "Hotkey", 128);
    }

    /// <summary>A text box with its placeholder drawn over it while it's empty (the Mac's "Add Alias", "Record Hotkey").</summary>
    private static FrameworkElement WithPlaceholder(TextBox box, string placeholder, double width)
    {
        var hint = new TextBlock { Text = placeholder, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(box.Margin.Left + 11, 0, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        if (box.TextAlignment == TextAlignment.Center) { hint.HorizontalAlignment = HorizontalAlignment.Center; hint.Margin = new Thickness(box.Margin.Left, 0, 0, 0); }
        void Update() => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) => Update();
        Update();
        var grid = new Grid { Width = width + box.Margin.Left, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(box);
        grid.Children.Add(hint);
        return grid;
    }

    private SettingsCard InfoCard(string header, string icon, FrameworkElement value) =>
        new() { Header = header, Icon = icon, Keywords = "about extension " + header.ToLowerInvariant(), Content = value };

    private static TextBlock Value(string text) => new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Caption");

    /// <summary>raycast/extensions@abc1234, a link to that folder at that commit on GitHub (opened in the browser only when
    /// clicked); plain text when the commit isn't one.</summary>
    private static FrameworkElement SourceLink(InstalledExtension ext, JsonNode source, string commit)
    {
        var label = $"raycast/extensions@{commit[..Math.Min(7, commit.Length)]}";
        if (!System.Text.RegularExpressions.Regex.IsMatch(commit, "^[0-9a-f]{40}$")) return Value(label);
        var path = source["repo_path"]?.ToString() is { } p && p.StartsWith("extensions/", StringComparison.Ordinal) ? p : "extensions/" + ext.Name;
        var url = $"https://github.com/raycast/extensions/tree/{commit}/{path}";
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(label + " ↗")) { NavigateUri = new Uri(url), ToolTip = url };
        link.RequestNavigate += (_, e) => { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); e.Handled = true; };
        var text = new TextBlock(link) { VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.StyleProperty, "Body");
        return text;
    }

    /// <summary>Updates: what the last check found, or a button to check this one now (the Mac's updateStatus).</summary>
    private FrameworkElement UpdateStatus(InstalledExtension ext)
    {
        if (storeUpdates?.GetValueOrDefault(ext.Name) is { } known)
        {
            if (known.State == ExtensionStore.UpdateState.Available && known.Listing != null)
            {
                var update = new Button { Content = "Update…", MinWidth = 96 };
                update.SetResourceReference(StyleProperty, "AccentButton");
                update.Click += (_, _) => StoreWindow.Open(ext.Name, select: ext.Name, install: true);
                return update;
            }
            return Value(known.Error != null ? "Couldn't check: " + known.Error : known.State == ExtensionStore.UpdateState.UpToDate ? "Up to date" : "Not in the Store");
        }
        var check = new Button { Content = checkingUpdates ? "Checking…" : "Check for updates", MinWidth = 140, IsEnabled = !checkingUpdates };
        check.Click += (_, _) => CheckExtensionUpdates(new[] { ext });
        return check;
    }

    /// <summary>What a capability from the install-time scan means, in a few words (the Mac's ExtCapability).</summary>
    private static (string Glyph, string Label) CapabilityInfo(string key) => key switch
    {
        "network" => ("", "Talks to the network"),
        "fs" => ("", "Reads and writes files"),
        "homedir" => ("", "Looks in your user folder"),
        "child_process" => ("", "Runs other programs"),
        "applescript" => ("", "Runs AppleScript (not on Windows)"),
        "native" => ("", "Includes native code"),
        "clipboard" => ("", "Uses the clipboard"),
        "selection" => ("", "Reads selected text and Explorer's selection"),
        "oauth" => ("", "Signs in to a service (OAuth)"),
        "ai" => ("", "Asks AI (your provider)"),
        "env" => ("", "Reads environment variables"),
        "menubar" => ("", "Adds a tray menu"),
        "browser" => ("", "Reads browser tabs and pages"),
        "windows" => ("", "Lists and moves windows"),
        _ => ("", key),
    };

    // ---- Preferences ------------------------------------------------------------------------------------------------

    /// <summary>One of its preferences as a row: the title (and description) on the left, the control on the right.</summary>
    private SettingsCard PreferenceCard(InstalledExtension ext, ExtPreference p, JsonNode? value)
    {
        var description = p.Description.Trim();
        if (p.Type == "password" && !description.Contains("DPAPI", StringComparison.Ordinal)) description += (description.Length > 0 ? " · " : "") + "Kept encrypted with Windows DPAPI";
        return new SettingsCard
        {
            Header = (p.Type == "checkbox" ? p.Label ?? p.Title : p.Title.Length > 0 ? p.Title : p.Name) + (p.Required ? " (required)" : ""),
            Icon = p.Type switch { "password" => "", "checkbox" => "", "dropdown" => "", _ => "" },
            Description = description.Length > 0 ? description : null,
            Keywords = $"preference {p.Name}",
            Content = PreferenceControl(ext, p, value),
        };
    }

    /// <summary>A command's preference, inside its row's body: the label on the left, the control on the right.</summary>
    private FrameworkElement PreferenceRow(InstalledExtension ext, ExtPreference p, JsonNode? value)
    {
        var control = PreferenceControl(ext, p, value);
        var row = new DockPanel();
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        label.Children.Add(MakeText(p.Title + (p.Required ? " (required)" : ""), "Body"));
        var caption = p.Description + (p.Type == "password" ? " (kept encrypted with Windows DPAPI)" : "");
        if (caption.Trim().Length > 0) label.Children.Add(MakeText(caption.Trim(), "Caption"));
        row.Children.Add(label);
        return row;
    }

    /// <summary>A preference's control, saved when it changes (passwords into the DPAPI SecretStore, never preferences.json).</summary>
    private FrameworkElement PreferenceControl(InstalledExtension ext, ExtPreference p, JsonNode? value)
    {
        void Save(JsonNode? v) => ExtensionRegistry.SavePreferences(ext, new Dictionary<string, JsonNode?> { [p.Name] = v });
        FrameworkElement control;
        switch (p.Type)
        {
            case "checkbox":
                var check = new CheckBox { Style = SettingsStyle("ToggleSwitch"), IsChecked = ExtFormField.IsOn(value) };
                check.Click += (_, _) => Save(JsonValue.Create(check.IsChecked == true));
                control = check;
                break;
            case "dropdown":
                var combo = new ComboBox { Width = 220, ItemsSource = p.Options.Select(o => o.Title).ToList() };
                combo.SelectedIndex = Math.Max(0, p.Options.ToList().FindIndex(o => o.Value == value?.ToString()));
                combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) Save(JsonValue.Create(p.Options[combo.SelectedIndex].Value)); };
                control = combo;
                break;
            case "password":
                var secret = new PasswordBox { Width = 260, Password = value?.ToString() ?? "" };
                secret.LostFocus += (_, _) => Save(JsonValue.Create(secret.Password));
                control = secret;
                break;
            default:
                var box = new TextBox { Width = 260, Text = value?.ToString() ?? "" };
                box.LostFocus += (_, _) => Save(JsonValue.Create(box.Text));
                box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Save(JsonValue.Create(box.Text)); };
                control = box;
                break;
        }
        AutomationProperties.SetName(control, p.Title.Length > 0 ? p.Title : p.Name);
        control.VerticalAlignment = VerticalAlignment.Center;
        return control;
    }

    // ---- Icons ------------------------------------------------------------------------------------------------------

    /// <summary>An extension's (or a command's) icon file as a picture, decoding off the UI thread; null when it has none
    /// that's a file (the tile or glyph stays).</summary>
    private SettingsPicture? PictureFor(InstalledExtension ext, string? icon)
    {
        if (icon == null || IconFile(ext, icon, dark: false) is not { } file) return null;
        if (pictures.TryGetValue(file, out var known)) return known.Picture;
        var picture = new SettingsPicture();
        pictures[file] = (picture, ext, icon);
        if (IsLoaded) DecodePicture(picture, ext, icon, wait: false);
        else if (!picturesQueued)
        {
            // Opening: after the first frame, so thirty decodes don't compete with it.
            picturesQueued = true;
            ContentRendered += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                foreach (var (p, e, i) in pictures.Values) if (p.Image == null) DecodePicture(p, e, i, wait: false);
            }, DispatcherPriority.Background);
        }
        return picture;
    }

    private bool picturesQueued;

    /// <summary>Settings' icons are 48 px at most (the page header), drawn on a 200 % screen.</summary>
    private const int PicturePixels = 96;

    private void DecodePicture(SettingsPicture picture, InstalledExtension ext, string icon, bool wait)
    {
        var file = IconFile(ext, icon, DarkTheme) ?? IconFile(ext, icon, dark: false);
        if (file == null) return;
        var ui = Dispatcher;
        var work = Task.Run(() =>
        {
            try { return ExtensionIcons.Decode(File.ReadAllBytes(file), PicturePixels); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException) { return null; }
        });
        if (wait) { picture.Image = work.Result; return; }
        work.ContinueWith(t => { if (t.Result is { } image) ui.BeginInvoke(DispatcherPriority.Background, () => picture.Image = image); }, TaskScheduler.Default);
    }

    /// <summary>A file in its assets (Raycast's name@dark.png next to name.png for a dark background), or an absolute path.</summary>
    private static string? IconFile(InstalledExtension ext, string icon, bool dark)
    {
        var path = ExtensionHost.FilePath(icon);
        if (!Path.IsPathRooted(path) && !ExtensionIcons.ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant())) return null;
        var file = Path.IsPathRooted(path) ? path : Path.Combine(ext.Assets, path);
        if (dark && !Path.IsPathRooted(path))
        {
            var alt = Path.Combine(ext.Assets, Path.ChangeExtension(path, null) + "@dark" + Path.GetExtension(path));
            if (File.Exists(alt)) return alt;
        }
        return File.Exists(file) ? file : null;
    }

    /// <summary>Whether the window draws dark: its own theme, or Windows' app mode.</summary>
    private bool DarkTheme => ThemeMode == ThemeMode.Dark || (ThemeMode != ThemeMode.Light && Native.Dwm.AppsUseDarkTheme());

    /// <summary>Snapshots: every icon decoded now, for the theme set after the window was made.</summary>
    private void DecodePicturesNow()
    {
        foreach (var (picture, ext, icon) in pictures.Values) DecodePicture(picture, ext, icon, wait: true);
    }

    /// <summary>--perf: how many sidebar entries were made (the sidebar is virtualized: those on screen).</summary>
    internal int RealizedNavItems()
    {
        int count = 0;
        void Walk(DependencyObject d)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
                if (child is ListBoxItem) count++;
                else Walk(child);
            }
        }
        Walk(Nav);
        return count;
    }

    /// <summary>Tests: the extension pages built so far.</summary>
    internal int BuiltExtensionPages => extensionPages.Count;

    /// <summary>Tests: an extension page's cards, by header (built on asking).</summary>
    internal List<SettingsCard> ExtensionPageCards(string name) =>
        Descendants<SettingsCard>(ExtensionPanel(ExtensionPagePrefix + name)).ToList();
}
