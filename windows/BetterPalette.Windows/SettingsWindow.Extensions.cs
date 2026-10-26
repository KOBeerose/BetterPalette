// Settings → Raycast Extensions, the overview (the Mac's ExtensionsPage in ExtensionsSettings.swift, in this window's
// PowerToys card style): the Store group, then one clickable row per installed extension (its icon, title, description,
// how many commands are on, a switch for all of them, a chevron to its own page), then the sandbox switch, the pinned Node
// and the folder. Each extension's own page (commands, preferences, what it can do, about) is SettingsWindow.ExtensionPages.cs.
// Built in code (same class as SettingsWindow.xaml.cs), so the XAML is untouched.

using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using BetterPalette.Extensions;

namespace BetterPalette;

public partial class SettingsWindow
{
    private StackPanel PageExtensions = null!;

    /// <summary>The overview row of each extension: its switch and its "3 commands" line, kept in step with its own page.</summary>
    private readonly Dictionary<string, (CheckBox All, TextBlock Count)> overviewRows = new();

    private bool extensionsFilled;

    /// <summary>Called once from the constructor, before the pages are listed: the page itself is filled when it's first
    /// shown or searched (EnsureExtensionsPage), so thirty extensions don't make Settings slower to open.</summary>
    private void BuildExtensionsPage()
    {
        PageExtensions = new PagePanel { Tag = "Raycast Extensions", Visibility = Visibility.Collapsed };
        ((Panel)PageAbout.Parent).Children.Add(PageExtensions);
    }

    private StackPanel EnsureExtensionsPage()
    {
        if (!extensionsFilled) Timed("FillExtensionsPage", FillExtensionsPage);
        return PageExtensions;
    }

    private Style? SettingsStyle(string key) => TryFindResource(key) as Style;

    // The style's own margin (a page title's space below, a group header's space above) unless one is given.
    private TextBlock MakeText(string text, string style, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, Style = SettingsStyle(style), TextWrapping = TextWrapping.Wrap };
        if (margin is { } m) t.Margin = m;
        return t;
    }

    /// <summary>(Re)builds the page from what's installed now, and the sidebar's "Extensions" with it (an install, an
    /// uninstall or an update check changed something).</summary>
    internal void FillExtensionsPage()
    {
        var page = PageExtensions;
        extensionsFilled = true;
        page.Children.Clear();
        overviewRows.Clear();
        page.Children.Add(MakeText("Raycast Extensions", "PageTitle"));
        // Rescanned (a package.json read each): only when the page is first shown or searched, or something changed.
        var installed = ExtensionRegistry.Reload().OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        AddStoreCards(page); // Browse Store, Check for Updates (SettingsWindow.Store.cs)
        page.Children.Add(MakeText("Installed", "GroupHeader"));
        if (installed.Count == 0)
        {
            page.Children.Add(new SettingsCard
            {
                Header = "No extensions installed", Icon = "", Keywords = "raycast extension install store node",
                Description = "Browse the Store above, or build one from source: .\\windows\\install-extension.ps1 svgl.",
            });
        }
        var disabled = Settings.Data.DisabledCommands.ToHashSet(StringComparer.Ordinal);
        foreach (var ext in installed) page.Children.Add(OverviewCard(ext, disabled));
        if (installed.Count > 0)
            page.Children.Add(MakeText("Each one has its own page, under Extensions in the sidebar. Aliases and hotkeys for every command are also on Commands & Hotkeys.", "Footnote", new Thickness(14, 8, 14, 0)));

        page.Children.Add(MakeText("Sandbox", "GroupHeader"));
        var sandbox = new CheckBox { Style = SettingsStyle("ToggleSwitch"), IsChecked = Settings.Data.SandboxExtensions };
        sandbox.Click += (_, _) =>
        {
            var next = Settings.Data.Clone();
            next.SandboxExtensions = sandbox.IsChecked == true;
            Settings.Update(next);
            ForgetExtensionPages(); // their "What it can do" footnotes say whether the sandbox is on
        };
        page.Children.Add(new SettingsCard
        {
            Header = "Run extensions in an AppContainer", Icon = "\uE72E", Keywords = "sandbox appcontainer security isolation job permissions",
            Description = "Each command's Node process runs in its own AppContainer and Job object: it can read only its own folder, write only its "
                          + "support folder, reach the network only if its scan found network use, and never your documents, the clipboard (it asks "
                          + "BetterPalette) or other apps. Extensions that run programs get low integrity instead and are fully trusted. Turn this off "
                          + "only to debug an extension.",
            Content = sandbox,
        });
        var (node, pinned, _) = NodeRuntime.Resolve();
        page.Children.Add(new SettingsCard
        {
            Header = "Node runtime", Icon = "\uE943", Keywords = "node runtime pinned version download sha256",
            Description = pinned
                ? $"Node {NodeRuntime.Version}, pinned and checked by sha256, at {NodeRuntime.Directory}. Your own node is never used."
                : $"Node {NodeRuntime.Version} isn't installed yet: the first run of .\\windows\\install-extension.ps1 downloads it from nodejs.org and checks its sha256 ({NodeRuntime.ArchiveSha256[..12]}…)."
                  + (node != null ? " (Test runs use the installed Node meanwhile.)" : ""),
        });
        var open = new Button { Content = "Open", MinWidth = 80 };
        open.Click += (_, _) =>
        {
            Directory.CreateDirectory(ExtensionRegistry.InstallDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ExtensionRegistry.InstallDirectory}\"") { UseShellExecute = true })?.Dispose();
        };
        page.Children.Add(new SettingsCard
        {
            Header = "Extensions folder", Icon = "\uE8B7", Keywords = "folder extensions lock storage preferences log",
            Description = $"{ExtensionRegistry.InstallDirectory}: bundles, extensions.lock.json (source commits, checksums, capability scans), storage. Log: {ExtensionHost.LogFile}",
            Content = open,
        });
        // The sidebar again only when an extension came or went (SettingsWindow.ExtensionPages.cs).
        if (pages != null && !pages.Where(p => IsExtensionPage(p.Id)).Select(p => p.Id).Order(StringComparer.Ordinal)
                .SequenceEqual(installed.Select(ExtensionPageId).Order(StringComparer.Ordinal))) RefreshExtensionNav();
    }

    /// <summary>One installed extension on the overview: a row that opens its page (the Mac's OverviewRow), with how many of
    /// its commands are on and a switch for all of them. Its search words are its commands' and preferences' too, so
    /// "Find a setting" lands on its page.</summary>
    private SettingsCard OverviewCard(InstalledExtension ext, HashSet<string> disabled)
    {
        var actions = ext.Commands.Select(c => ExtensionRegistry.Action(ext, c)).ToList();
        int on = actions.Count(a => !disabled.Contains(a));
        var all = new CheckBox { Style = SettingsStyle("ToggleSwitch"), IsChecked = on > 0, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(all, $"All of {ext.Title}'s commands");
        var count = new TextBlock { Text = CommandCount(ext, on), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center }.Styled("Caption");
        all.Click += (_, _) => SetExtensionEnabled(ext, all.IsChecked == true);
        overviewRows[ext.Name] = (all, count);
        var prefs = ExtensionRegistry.DeclaredPreferences(ext, null)
            .Concat(ext.Commands.SelectMany(c => ExtensionRegistry.DeclaredPreferences(ext, c).Where(p => p.Command != null))).ToList();
        var card = new SettingsCard
        {
            Header = ext.Title, Icon = "", IsClickEnabled = true,
            Keywords = $"extension raycast {ext.Name} {ext.Author} {ext.Description} {string.Join(' ', ext.Commands.Select(c => c.Title))} {string.Join(' ', prefs.Select(p => p.Title))}",
            Description = OneLine(ext.Description + (ManagedPolicy.Current.ExtensionBlockReason(ext.Name) != null ? " · Blocked by your organization" : "")),
            Content = HStack(count, all),
        };
        card.Click += (_, _) => ShowPage(ExtensionPageId(ext));
        if (PictureFor(ext, ext.Icon) is { } picture) card.SetBinding(SettingsCard.PictureProperty, new Binding(nameof(SettingsPicture.Image)) { Source = picture });
        return card;
    }

    private static string CommandCount(InstalledExtension ext, int on) =>
        ext.Commands.Count == 1 ? (on == 1 ? "1 command" : "1 command, off")
        : on == ext.Commands.Count ? $"{ext.Commands.Count} commands" : on == 0 ? $"{ext.Commands.Count} commands, off" : $"{on} of {ext.Commands.Count} on";

    /// <summary>A secondary line that fits one row: the text up to its first sentence's end, at most 100 characters, trimmed
    /// with an ellipsis, and the whole text as a tooltip.</summary>
    private static TextBlock OneLine(string text)
    {
        var line = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap }.Styled("Caption");
        line.TextWrapping = TextWrapping.NoWrap; // the style wraps captions
        if (text.Length > 60) line.ToolTip = text;
        return line;
    }

    /// <summary>All of an extension's commands on or off (the overview's switch, its page's first row).</summary>
    private void SetExtensionEnabled(InstalledExtension ext, bool on)
    {
        SetCommandsEnabled(ext.Commands.Select(c => ExtensionRegistry.Action(ext, c)), on);
        ExtensionCommandsChanged(ext);
    }

    /// <summary>Its commands were turned on or off somewhere: the overview row and its page (when built) show it.</summary>
    private void ExtensionCommandsChanged(InstalledExtension ext)
    {
        var disabled = Settings.Data.DisabledCommands.ToHashSet(StringComparer.Ordinal);
        int on = ext.Commands.Count(c => !disabled.Contains(ExtensionRegistry.Action(ext, c)));
        if (overviewRows.TryGetValue(ext.Name, out var row))
        {
            row.All.IsChecked = on > 0;
            row.Count.Text = CommandCount(ext, on);
        }
        RefreshExtensionPage(ext, disabled, on);
    }

    private static string IntervalText(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{t.TotalDays:0.#} d" : t.TotalHours >= 1 ? $"{t.TotalHours:0.#} h" : t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0.#} min" : $"{t.TotalSeconds:0} s";

    private FrameworkElement ManageRow(string title, string caption, FrameworkElement control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        label.Children.Add(MakeText(title, "Body"));
        label.Children.Add(MakeText(caption, "Caption"));
        row.Children.Add(label);
        return row;
    }

    /// <summary>Tests answer the confirmation instead of a dialog: (extension, what will go) → uninstall?</summary>
    internal Func<InstalledExtension, string, bool>? UninstallConfirmation { get; set; }

    /// <summary>Uninstall…: says exactly what goes, asks, then removes it and rebuilds the page.</summary>
    internal void ConfirmUninstall(InstalledExtension ext)
    {
        var (folders, secrets) = ExtensionRegistry.UninstallPlan(ext);
        var what = $"This removes {ext.Title} and everything it stored:\n\n" + string.Join("\n", folders.Select(f => "• " + f))
                   + "\n• its entry in extensions.lock.json"
                   + (secrets > 0 ? $"\n• {secrets} saved secret{(secrets == 1 ? "" : "s")} (passwords, sign-in tokens)" : "")
                   + "\n\nIt can be installed again with windows\\install-extension.ps1.";
        bool yes = UninstallConfirmation != null
            ? UninstallConfirmation(ext, what)
            : MessageBox.Show(this, what, $"Uninstall {ext.Title}?", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        if (!yes) return;
        if (ExtensionRegistry.Uninstall(ext.Name) is { } problem)
        {
            if (UninstallConfirmation == null) MessageBox.Show(this, problem, "Uninstall", MessageBoxButton.OK, MessageBoxImage.Error);
            else ExtensionHost.Log($"[{ext.Name}] uninstall: {problem}");
        }
        FillExtensionsPage(); // its sidebar entry and page go too; from its page, back to the overview
    }

    private void SetCommandsEnabled(IEnumerable<string> actions, bool on)
    {
        var next = Settings.Data.Clone();
        foreach (var a in actions)
        {
            next.DisabledCommands.Remove(a);
            if (!on) next.DisabledCommands.Add(a);
        }
        Settings.Update(next);
        ExtensionRegistry.NotifyChanged(); // the root index rebuilds without (or with) them
    }

    /// <summary>Tests: how many extension rows the overview has.</summary>
    internal int ExtensionCardCount => EnsureExtensionsPage().Children.OfType<SettingsCard>().Count(c => c.Icon == "" && c.Header != "No extensions installed");
}
