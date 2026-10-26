// Root search options in Settings (built in code; keys in Settings.RootOptions.cs):
//   General → Search: Search sensitivity (Low / Medium / High);
//   General → Apps: More folders for apps, and App hotkeys hide the app when it's in front;
//   Palette → Appearance: Compact mode.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private ComboBox? sensitivityBox;
    private CheckBox? compactBox, appToggleBox;
    private TextBox? appFoldersBox;
    private StackPanel? optionsSearch, optionsApps, optionsPalette;

    /// <summary>Once, from the constructor.</summary>
    private void BuildRootOptionCards()
    {
        sensitivityBox = new ComboBox { Width = 190 };
        foreach (var (id, label) in new[] { ("low", "Low"), ("medium", "Medium"), ("high", "High") }) sensitivityBox.Items.Add(new ComboBoxItem { Content = label, Tag = id });
        sensitivityBox.SelectionChanged += (_, _) => { if (sensitivityBox.SelectedItem is ComboBoxItem item) Change(d => d.SearchSensitivity = (string)item.Tag); };
        optionsSearch = new StackPanel
        {
            Children =
            {
                new SettingsCard
                {
                    Header = "Search sensitivity", Icon = "\uE71C", Keywords = "search sensitivity fuzzy strict loose matching results noise typos",
                    Description = "How close a match has to be. Low: every match, letters in order anywhere (\"chrm\" finds Chrome). Medium: runs of letters, or word starts (\"clhi\" finds Clipboard History, \"fari\" Safari). High: only word starts and initials (\"vsc\", \"wm\"). An alias you type always finds its command.",
                    Content = sensitivityBox,
                },
            },
        };
        // At the end of the Search group ("Files and fallbacks" is inside its own group's panel, so it can't be found as a header).
        int searchEnd = CardOf(SystemCommandsBox) is { } systemCommands ? PageGeneral.Children.IndexOf(systemCommands) + 1 : 0;
        if (searchEnd > 0) PageGeneral.Children.Insert(searchEnd, optionsSearch);
        else InsertBefore(PageGeneral, "Files and fallbacks", optionsSearch);

        appFoldersBox = FolderBox(lines => Change(d => d.AppFolders = lines));
        appToggleBox = Switch((d, on) => d.AppHotkeyToggles = on);
        optionsApps = new StackPanel
        {
            Children =
            {
                new SettingsCard
                {
                    Header = "More folders for apps", Icon = "\uE8B7", Keywords = "apps applications folders scan portable extra search scopes programs exe shortcuts",
                    Description = "Shortcuts and programs (.exe) in these folders and two levels below show as apps, besides the Start Menu's. One folder per line; ~ and %VARIABLES% work. Installers and updaters are left out.",
                    Body = appFoldersBox,
                },
                new SettingsCard
                {
                    Header = "An app's shortcut hides it when it's in front", Icon = "\uE73F", Keywords = "app hotkey toggle hide minimize visibility front",
                    Description = "Press the hotkey you gave an app (Commands & Hotkeys) while it's the app in front: it's minimized, and you're back where you were. Off: the hotkey opens it again.",
                    Content = appToggleBox,
                },
            },
        };
        InsertBefore(PageGeneral, "Screenshots", optionsApps);

        compactBox = Switch((d, on) => d.CompactMode = on);
        optionsPalette = new StackPanel
        {
            Children =
            {
                new SettingsCard
                {
                    Header = "Compact mode", Icon = "\uE73F", Keywords = "compact window mode search bar only small minimal",
                    Description = "Only the search bar until you type. ↓ shows the list without typing.",
                    Content = compactBox,
                },
            },
        };
        InsertBefore(PagePalette, "Behaviour", optionsPalette);

        RefreshRootOptions();
        Settings.Changed += OnSettingsChangedRootOptions;
        Closed += (_, _) => Settings.Changed -= OnSettingsChangedRootOptions;
    }

    private void OnSettingsChangedRootOptions(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(RefreshRootOptions);

    private void RefreshRootOptions()
    {
        if (sensitivityBox == null) return;
        var s = Settings.Data;
        bool was = loading;
        loading = true;
        sensitivityBox.SelectedItem = sensitivityBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.SearchSensitivity) ?? sensitivityBox.Items[0];
        compactBox!.IsChecked = s.CompactMode;
        appToggleBox!.IsChecked = s.AppHotkeyToggles;
        if (!appFoldersBox!.IsKeyboardFocusWithin) appFoldersBox.Text = string.Join(Environment.NewLine, s.AppFolders);
        loading = was;
    }

    /// <summary>For the self-test: what the controls show ("medium | compact on | toggles off | D:\Apps").</summary>
    internal string RootOptionsSummary()
    {
        RefreshRootOptions();
        return $"{(sensitivityBox!.SelectedItem as ComboBoxItem)?.Tag} | compact {(compactBox!.IsChecked == true ? "on" : "off")} | toggles {(appToggleBox!.IsChecked == true ? "on" : "off")} | {appFoldersBox!.Text.Replace(Environment.NewLine, ",", StringComparison.Ordinal)}";
    }

    /// <summary>--snapshot-settings: the three groups with sample values: settings-options-<name>.png.</summary>
    private void SnapshotRootOptions(string dir)
    {
        if (optionsSearch == null) return;
        var next = Settings.Data.Clone();
        next.SearchSensitivity = "medium";
        next.CompactMode = true;
        next.AppFolders = new() { @"D:\PortableApps", @"~\Tools" };
        Settings.Update(next);
        RefreshRootOptions();
        foreach (var (name, page, panel) in new[] { ("search", "General", optionsSearch), ("apps", "General", optionsApps!), ("palette", "Palette", optionsPalette!) })
        {
            ShowPage(page);
            UpdateLayout();
            SnapshotPanel(panel, Path.Combine(dir, $"settings-options-{name}.png"));
        }
    }
}
