// Settings → Raycast Extensions (the Mac's ExtensionsSettings.swift, in this window's PowerToys card style): one card per
// installed extension with a switch for all its commands, its commands with a checkbox each (the Mac's
// disabledCommands), its preferences (saved straight away; passwords into the DPAPI SecretStore, never into
// preferences.json), and what its install-time scan found; then the sandbox switch, the pinned Node and the folder.
// Built in code (same class as SettingsWindow.xaml.cs), so the XAML is untouched.

using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using BetterPalette.Extensions;

namespace BetterPalette;

public partial class SettingsWindow
{
    private StackPanel PageExtensions = null!;

    /// <summary>Called once from the constructor, before the pages are listed.</summary>
    private void BuildExtensionsPage()
    {
        PageExtensions = new StackPanel { Tag = "Raycast Extensions", Visibility = Visibility.Collapsed };
        ((Panel)PageAbout.Parent).Children.Add(PageExtensions);
        FillExtensionsPage();
    }

    private Style? SettingsStyle(string key) => TryFindResource(key) as Style;

    // The style's own margin (a page title's space below, a group header's space above) unless one is given.
    private TextBlock MakeText(string text, string style, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, Style = SettingsStyle(style), TextWrapping = TextWrapping.Wrap };
        if (margin is { } m) t.Margin = m;
        return t;
    }

    /// <summary>(Re)builds the page from what's installed now.</summary>
    internal void FillExtensionsPage()
    {
        var page = PageExtensions;
        page.Children.Clear();
        page.Children.Add(MakeText("Raycast Extensions", "PageTitle"));
        var installed = ExtensionRegistry.Reload().OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        AddStoreCards(page); // Browse Store, Check for Updates (SettingsWindow.Store.cs)
        page.Children.Add(MakeText("Installed", "GroupHeader"));
        if (installed.Count == 0)
        {
            page.Children.Add(new SettingsCard
            {
                Header = "No extensions installed", Icon = "", Keywords = "raycast extension install store node",
                Description = "Build one from source at a pinned commit: .\\windows\\install-extension.ps1 <name> (for example svgl). Its commands then show up in search.",
            });
        }
        var disabled = Settings.Data.DisabledCommands.ToHashSet(StringComparer.Ordinal);
        foreach (var ext in installed) page.Children.Add(ExtensionCard(ext, disabled));

        page.Children.Add(MakeText("Sandbox", "GroupHeader"));
        var sandbox = new CheckBox { Style = SettingsStyle("ToggleSwitch"), IsChecked = Settings.Data.SandboxExtensions };
        sandbox.Click += (_, _) =>
        {
            var next = Settings.Data.Clone();
            next.SandboxExtensions = sandbox.IsChecked == true;
            Settings.Update(next);
        };
        page.Children.Add(new SettingsCard
        {
            Header = "Run extensions in an AppContainer", Icon = "", Keywords = "sandbox appcontainer security isolation job permissions",
            Description = "Each command's Node process runs in its own AppContainer and Job object: it can read only its own folder, write only its "
                          + "support folder, reach the network only if its scan found network use, and never your documents, the clipboard (it asks "
                          + "BetterPalette) or other apps. Extensions that run programs get low integrity instead and are fully trusted. Turn this off "
                          + "only to debug an extension.",
            Content = sandbox,
        });
        var (node, pinned, _) = NodeRuntime.Resolve();
        page.Children.Add(new SettingsCard
        {
            Header = "Node runtime", Icon = "", Keywords = "node runtime pinned version download sha256",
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
            Header = "Extensions folder", Icon = "", Keywords = "folder extensions lock storage preferences log",
            Description = $"{ExtensionRegistry.InstallDirectory}: bundles, extensions.lock.json (source commits, checksums, capability scans), storage. Log: {ExtensionHost.LogFile}",
            Content = open,
        });
    }

    private SettingsCard ExtensionCard(InstalledExtension ext, HashSet<string> disabled)
    {
        var caps = ExtensionRegistry.Capabilities(ext.Name);
        var actions = ext.Commands.Select(c => ExtensionRegistry.Action(ext, c)).ToList();
        var all = new CheckBox { Style = SettingsStyle("ToggleSwitch"), IsChecked = actions.Any(a => !disabled.Contains(a)), ToolTip = "All its commands" };
        var body = new StackPanel();
        var boxes = new List<(CheckBox Box, string Action)>();
        foreach (var c in ext.Commands)
        {
            var action = ExtensionRegistry.Action(ext, c);
            var box = new CheckBox { IsChecked = !disabled.Contains(action), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Show in search" };
            boxes.Add((box, action));
            box.Click += (_, _) => SetCommandsEnabled(new[] { action }, box.IsChecked == true);
            var mode = c.Mode switch
            {
                "no-view" => "runs without a window",
                "menu-bar" => "menu bar: a submenu of the tray menu" + (ExtensionMenuBar.IsActivated(ext, c) ? ", activated" : " once activated (↵ in search)")
                              + (c.Interval is { } every ? $", refreshed every {IntervalText(every < MenuBarCommand.MinimumInterval ? MenuBarCommand.MinimumInterval : every)}" : ""),
                _ => "opens in the palette",
            };
            var row = new DockPanel();
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(MakeText(c.Title, "Body"));
            label.Children.Add(MakeText($"{c.Name} · {mode}", "Caption"));
            row.Children.Add(label);
            body.Children.Add(new Border { Style = SettingsStyle("ListRow"), Child = row });
        }
        all.Click += (_, _) =>
        {
            bool on = all.IsChecked == true;
            foreach (var (box, _) in boxes) if (box.IsEnabled) box.IsChecked = on;
            SetCommandsEnabled(actions, on);
        };
        var prefs = ExtensionRegistry.DeclaredPreferences(ext, null)
            .Concat(ext.Commands.SelectMany(c => ExtensionRegistry.DeclaredPreferences(ext, c).Where(p => p.Command != null))).ToList();
        if (prefs.Count > 0)
        {
            body.Children.Add(MakeText("Preferences", "Caption", new Thickness(0, 12, 0, 2)));
            var stored = ExtensionRegistry.StoredPreferences(ext);
            foreach (var p in prefs) body.Children.Add(new Border { Style = SettingsStyle("ListRow"), Child = PreferenceRow(ext, p, stored.GetValueOrDefault(p.Name) ?? p.InitialValue) });
        }
        // Sign out (the tokens of an OAuth sign-in) and Uninstall.
        if (ExtensionOAuth.HasTokens(ext.Name))
        {
            var signOut = new Button { Content = "Sign Out", MinWidth = 96 };
            signOut.Click += (_, _) => { ExtensionOAuth.RemoveAll(ext.Name); FillExtensionsPage(); };
            body.Children.Add(new Border { Style = SettingsStyle("ListRow"), Child = ManageRow("Signed in", "Its sign-in tokens are kept encrypted with Windows DPAPI, outside its sandbox.", signOut) });
        }
        var uninstall = new Button { Content = "Uninstall…", MinWidth = 96 };
        uninstall.Click += (_, _) => ConfirmUninstall(ext);
        body.Children.Add(new Border
        {
            Style = SettingsStyle("ListRow"),
            Child = ManageRow("Uninstall", "Removes its folder, its entry in extensions.lock.json, its preferences, stored data, passwords and sign-in tokens.", uninstall),
        });
        var blocked = ManagedPolicy.Current.ExtensionBlockReason(ext.Name);
        var scan = caps.Count == 0 ? "nothing notable" : string.Join(", ", caps.Order());
        var trust = caps.Contains("child_process") || caps.Contains("applescript")
            ? "Runs programs: fully trusted, low integrity instead of an AppContainer."
            : $"Sandboxed: {(caps.Contains("network") ? "network on" : "no network")}, its own folder only.";
        var source = ExtensionRegistry.LockEntry(ext.Name)?["source"]?["commit"]?.ToString();
        return new SettingsCard
        {
            Header = ext.Title, Icon = "",
            Keywords = $"extension raycast {ext.Name} {string.Join(' ', ext.Commands.Select(c => c.Title))} {string.Join(' ', prefs.Select(p => p.Title))}",
            Description = $"{ext.Description}{(ext.Author.Length > 0 ? $" · by {ext.Author}" : "")}\nScan: {scan}. {trust}"
                          + (source != null ? $" Built from {source[..Math.Min(12, source.Length)]}." : "")
                          + (ext.DeclaresWindows ? "" : " Its manifest lists only macOS: some commands may not work here.")
                          + (blocked != null ? "\n" + blocked : ""),
            Content = all,
            Body = body,
        };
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
        FillExtensionsPage();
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

    /// <summary>One preference: the label on the left, the control on the right, saved when it changes.</summary>
    private FrameworkElement PreferenceRow(InstalledExtension ext, ExtPreference p, JsonNode? value)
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
        control.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        label.Children.Add(MakeText(p.Title + (p.Required ? " *" : ""), "Body"));
        var caption = (p.Command != null ? $"{p.Command} · " : "") + p.Description + (p.Type == "password" ? " (kept encrypted with Windows DPAPI)" : "");
        if (caption.Length > 0) label.Children.Add(MakeText(caption, "Caption"));
        row.Children.Add(label);
        return row;
    }

    /// <summary>Tests: how many extension cards the page has.</summary>
    internal int ExtensionCardCount => PageExtensions.Children.OfType<SettingsCard>().Count(c => c.Icon == "" && c.Header != "No extensions installed");
}
