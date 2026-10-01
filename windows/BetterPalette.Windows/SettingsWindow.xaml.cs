// A minimal settings window (General, Clipboard, Quicklinks, Keywords, About). Standard WPF
// controls; every change is written to settings.json straight away, as on the Mac.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class SettingsWindow : Window
{
    public sealed class KeywordRow
    {
        public string Mode { get; init; } = "";
        public string Words { get; set; } = "";
    }

    /// <summary>One Auto Quit rule: the exe, and how long it may sit unused ("30 min").</summary>
    public sealed class AutoQuitRow
    {
        public string Path { get; init; } = "";
        public string Name { get; init; } = "";
        public string After { get; set; } = "30 min";
    }

    private static readonly (string Label, double Minutes)[] AutoQuitChoices = { ("5 min", 5), ("15 min", 15), ("30 min", 30), ("1 h", 60), ("2 h", 120), ("4 h", 240) };

    private static string AfterLabel(double minutes) =>
        AutoQuitChoices.OrderBy(c => Math.Abs(c.Minutes - minutes)).First().Label;

    public sealed class AliasRow
    {
        public string Title { get; init; } = "";
        public string Kind { get; init; } = "";
        public string Action { get; init; } = "";
        public string Alias { get; set; } = "";
    }

    private readonly Func<IReadOnlyDictionary<string, int>> summary;
    private readonly Func<IReadOnlyList<Hit>> catalog;
    private readonly ObservableCollection<Quicklink> quicklinks = new();
    private readonly List<KeywordRow> keywordRows = new();
    private List<AliasRow> aliasRows = new();
    private readonly ObservableCollection<AutoQuitRow> autoQuitRows = new();
    private bool loading;

    /// <summary>Releases the global hotkeys while a shortcut box records, so the current one can be pressed.</summary>
    public Action<bool>? SuspendHotkeys { get; set; }

    internal SettingsWindow(Func<IReadOnlyDictionary<string, int>> summary, Func<IReadOnlyList<Hit>> catalog)
    {
        this.summary = summary;
        this.catalog = catalog;
        InitializeComponent();
        Load();
        Wire();
        Closing += (_, _) => Commit();
    }

    private void Load()
    {
        loading = true;
        var s = Settings.Data;
        HotkeyBox.Text = s.Hotkey;
        ClipHotkeyBox.Text = s.ClipboardHotkey ?? "";
        CurrencyBox.Text = s.DefaultCurrency;
        EngineBox.SelectedItem = EngineBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.SearchEngine) ?? EngineBox.Items[0];
        BangsBox.IsChecked = s.Bangs;
        SettingsPagesBox.IsChecked = s.SystemSettings;
        SystemCommandsBox.IsChecked = s.SystemCommands;
        ScaleBox.SelectedItem = ScaleBox.Items.Cast<ComboBoxItem>().OrderBy(i => Math.Abs(double.Parse((string)i.Tag, System.Globalization.CultureInfo.InvariantCulture) - s.PaletteScale)).First();
        HideOnBlurBox.IsChecked = s.HideOnBlur;
        EscapeClosesBox.IsChecked = s.EscapeCloses;
        KeepQueryBox.IsChecked = s.KeepQuery;
        KeepQueryForBox.SelectedItem = KeepQueryForBox.Items.Cast<ComboBoxItem>().OrderBy(i => Math.Abs(double.Parse((string)i.Tag, System.Globalization.CultureInfo.InvariantCulture) - s.KeepQueryFor)).First();
        UpdatePaletteHints(s);
        TranslucencyBox.IsChecked = s.Translucency;
        TranslucencyBox.IsEnabled = Dwm.SupportsBackdrop;
        TrayBox.IsChecked = s.ShowTrayIcon;
        DoubleTapBox.SelectedItem = DoubleTapBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.DoubleTap) ?? DoubleTapBox.Items[0];
        AutoQuitAfterColumn.ItemsSource = AutoQuitChoices.Select(c => c.Label).ToList();
        autoQuitRows.Clear();
        foreach (var (path, minutes) in AutoQuit.Rules(s).OrderBy(r => System.IO.Path.GetFileName(r.Key), StringComparer.CurrentCultureIgnoreCase))
        {
            autoQuitRows.Add(new AutoQuitRow { Path = path, Name = AppName(path), After = AfterLabel(minutes) });
        }
        AutoQuitGrid.ItemsSource = autoQuitRows;
        AiProviderBox.SelectedItem = AiProviderBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == AiProviders.Normalize(s.AiProvider)) ?? AiProviderBox.Items[0];
        AiBaseUrlBox.Text = s.AiBaseUrl;
        AiModelBox.Text = s.AiModel;
        UpdateAiHints(s);
        LoginBox.IsChecked = App.LaunchAtLogin;
        ClipboardBox.IsChecked = s.ClipboardHistory;
        RetentionBox.Text = s.ClipboardRetentionDays.ToString(System.Globalization.CultureInfo.InvariantCulture);
        IgnoredBox.Text = string.Join(Environment.NewLine, s.ClipboardIgnoredApps);

        quicklinks.Clear();
        foreach (var q in s.Quicklinks) quicklinks.Add(new Quicklink { Id = q.Id, Name = q.Name, Keyword = q.Keyword, Url = q.Url, OpenWith = q.OpenWith, Tags = q.Tags.ToList() });
        QuicklinkGrid.ItemsSource = quicklinks;

        keywordRows.Clear();
        foreach (var (mode, words) in s.Keywords.Where(k => k.Key is "clipboard" or "emoji" or "ai" or "calc-history" or "fonts")) keywordRows.Add(new KeywordRow { Mode = mode, Words = string.Join(", ", words) });
        KeywordGrid.ItemsSource = keywordRows;

        aliasRows = catalog()
            .GroupBy(h => h.Action).Select(g => g.First())
            .OrderBy(h => h.Kind).ThenBy(h => h.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(h => new AliasRow { Title = h.Title, Kind = h.Kind.ToString(), Action = h.Action, Alias = s.Aliases.GetValueOrDefault(h.Action, "") })
            .ToList();
        AliasGrid.ItemsSource = aliasRows;

        var counts = summary();
        VersionText.Text = $"Version {typeof(App).Assembly.GetName().Version} · .NET {Environment.Version} · Windows build {Environment.OSVersion.Version.Build}";
        CountsText.Text = $"{counts.GetValueOrDefault("apps")} apps · {counts.GetValueOrDefault("settings")} settings pages · {counts.GetValueOrDefault("bangs")} bangs · " +
                          $"{counts.GetValueOrDefault("emoji")} emoji · {ClipboardHistory.Shared.Count} clipboard items · indexed in {counts.GetValueOrDefault("ms")} ms";
        FoldersText.Text = $"Settings  {Settings.Directory}\nData      {Settings.LocalDirectory}\nApp       {AppContext.BaseDirectory}";
        ClipboardInfo.Text = $"Stored encrypted in {Path.Combine(Settings.LocalDirectory, "clipboard.db")}.";
        loading = false;
    }

    private void Wire()
    {
        Recorder(HotkeyBox, text => Change(s => s.Hotkey = text));
        Recorder(ClipHotkeyBox, text => Change(s => s.ClipboardHotkey = text));
        HotkeyReset.Click += (_, _) => { HotkeyBox.Text = "Ctrl+Space"; Change(s => s.Hotkey = "Ctrl+Space"); };
        ClipHotkeyClear.Click += (_, _) => { ClipHotkeyBox.Text = ""; Change(s => s.ClipboardHotkey = null); };
        CurrencyBox.LostFocus += (_, _) => { if (CurrencyBox.Text.Trim().Length == 3) Change(s => s.DefaultCurrency = CurrencyBox.Text.Trim().ToUpperInvariant()); };
        EngineBox.SelectionChanged += (_, _) => Change(s => s.SearchEngine = (string)((ComboBoxItem)EngineBox.SelectedItem).Tag);
        BangsBox.Click += (_, _) => Change(s => s.Bangs = BangsBox.IsChecked == true);
        SettingsPagesBox.Click += (_, _) => Change(s => s.SystemSettings = SettingsPagesBox.IsChecked == true);
        SystemCommandsBox.Click += (_, _) => Change(s => s.SystemCommands = SystemCommandsBox.IsChecked == true);
        ScaleBox.SelectionChanged += (_, _) => Change(s => s.PaletteScale = double.Parse((string)((ComboBoxItem)ScaleBox.SelectedItem).Tag, System.Globalization.CultureInfo.InvariantCulture));
        HideOnBlurBox.Click += (_, _) => Change(s => s.HideOnBlur = HideOnBlurBox.IsChecked == true);
        EscapeClosesBox.Click += (_, _) => { Change(s => s.EscapeCloses = EscapeClosesBox.IsChecked == true); UpdatePaletteHints(Settings.Data); };
        KeepQueryBox.Click += (_, _) => { Change(s => s.KeepQuery = KeepQueryBox.IsChecked == true); UpdatePaletteHints(Settings.Data); };
        KeepQueryForBox.SelectionChanged += (_, _) => Change(s => s.KeepQueryFor = double.Parse((string)((ComboBoxItem)KeepQueryForBox.SelectedItem).Tag, System.Globalization.CultureInfo.InvariantCulture));
        TranslucencyBox.Click += (_, _) => Change(s => s.Translucency = TranslucencyBox.IsChecked == true);
        TrayBox.Click += (_, _) => Change(s => s.ShowTrayIcon = TrayBox.IsChecked == true);
        DoubleTapBox.SelectionChanged += (_, _) => Change(s => s.DoubleTap = (string)((ComboBoxItem)DoubleTapBox.SelectedItem).Tag);
        AddAutoQuit.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Auto Quit an app", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            };
            if (dialog.ShowDialog(this) != true) return;
            if (!autoQuitRows.Any(r => string.Equals(r.Path, dialog.FileName, StringComparison.OrdinalIgnoreCase)))
            {
                autoQuitRows.Add(new AutoQuitRow { Path = dialog.FileName, Name = AppName(dialog.FileName) });
            }
            CommitAutoQuit();
        };
        RemoveAutoQuit.Click += (_, _) => { if (AutoQuitGrid.SelectedItem is AutoQuitRow r) { autoQuitRows.Remove(r); CommitAutoQuit(); } };
        AutoQuitGrid.CellEditEnding += (_, _) => Dispatcher.BeginInvoke(CommitAutoQuit);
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
        ClipboardBox.Click += (_, _) => Change(s => s.ClipboardHistory = ClipboardBox.IsChecked == true);
        RetentionBox.LostFocus += (_, _) =>
        {
            if (int.TryParse(RetentionBox.Text, out var days) && days is > 0 and <= 3650) Change(s => s.ClipboardRetentionDays = days);
        };
        IgnoredBox.LostFocus += (_, _) => Change(s => s.ClipboardIgnoredApps = IgnoredBox.Text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        ClearClipboard.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Delete every unpinned clipboard item?", "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
            {
                ClipboardHistory.Shared.ClearUnpinned();
            }
        };
        AddQuicklink.Click += (_, _) =>
        {
            var q = new Quicklink { Name = "New Quicklink", Keyword = "", Url = "https://example.com/search?q={argument}" };
            quicklinks.Add(q);
            QuicklinkGrid.SelectedItem = q;
            QuicklinkGrid.ScrollIntoView(q);
        };
        RemoveQuicklink.Click += (_, _) => { if (QuicklinkGrid.SelectedItem is Quicklink q) { quicklinks.Remove(q); Commit(); } };
        ChooseFileLink.Click += (_, _) => PickForQuicklink(folder: false);
        ChooseFolderLink.Click += (_, _) => PickForQuicklink(folder: true);
        ChooseOpenWith.Click += (_, _) =>
        {
            if (QuicklinkGrid.SelectedItem is not Quicklink q) { MessageBox.Show(this, "Select a quicklink first.", "BetterPalette"); return; }
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = $"Open “{q.Name}” with", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true };
            if (dialog.ShowDialog(this) != true) return;
            q.OpenWith = dialog.FileName;
            QuicklinkGrid.Items.Refresh();
            Commit();
        };
        QuicklinkGrid.RowEditEnding += (_, _) => Dispatcher.BeginInvoke(Commit);
        KeywordGrid.RowEditEnding += (_, _) => Dispatcher.BeginInvoke(Commit);
        AliasGrid.RowEditEnding += (_, _) => Dispatcher.BeginInvoke(Commit);
        AliasFilter.TextChanged += (_, _) =>
        {
            var f = AliasFilter.Text.Trim();
            AliasGrid.ItemsSource = f.Length == 0 ? aliasRows : aliasRows.Where(r => r.Title.Contains(f, StringComparison.CurrentCultureIgnoreCase) || r.Alias.Contains(f, StringComparison.CurrentCultureIgnoreCase)).ToList();
        };
        OpenSettingsFolder.Click += (_, _) => OpenFolder(Settings.Directory);
        OpenDataFolder.Click += (_, _) => OpenFolder(Settings.LocalDirectory);
    }

    private void UpdateAiHints(SettingsData s)
    {
        var provider = AiProviders.Normalize(s.AiProvider);
        AiDetails.IsEnabled = provider != "none";
        AiDefaultsHint.Text = provider == "none" ? "" : $"Empty uses {AiProviders.DefaultBaseUrl(provider)} and {AiProviders.DefaultModel(provider)}.";
        AiKeyRow.Visibility = AiProviders.NeedsKey(provider) ? Visibility.Visible : Visibility.Collapsed;
        AiKeyStatus.Visibility = AiKeyRow.Visibility;
        AiKeyStatus.Text = SecretStore.Has(AiChat.KeyName) ? "A key is saved (sealed with DPAPI). Saving a new one replaces it." : "No key saved yet.";
    }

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

    /// <summary>Writes the Auto Quit grid back, keeping keys this build can't use (a Mac file's bundle ids).</summary>
    private void CommitAutoQuit()
    {
        if (loading) return;
        AutoQuitGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Change(s =>
        {
            var kept = s.AutoQuit.Where(r => !(Path.IsPathFullyQualified(r.Key) && r.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                .ToDictionary(r => r.Key, r => r.Value);
            foreach (var row in autoQuitRows)
            {
                kept[row.Path] = AutoQuitChoices.FirstOrDefault(c => c.Label == row.After) is { Label: not null } c ? c.Minutes : 30;
            }
            s.AutoQuit = kept;
        });
    }

    private void UpdatePaletteHints(SettingsData s)
    {
        KeepQueryForRow.IsEnabled = s.KeepQuery;
        EscapeHint.Text = s.EscapeCloses
            ? "Esc closes the palette; your text and mode stay for next time."
            : "Esc clears the search and leaves any mode (cb, e…) in one press; Esc on an empty search closes."
              + (s.KeepQuery ? " The last search comes back selected, so typing replaces it." : "");
    }

    /// <summary>Fills the selected quicklink (or a new one) with a file or folder path, written with ~ for the home folder.</summary>
    private void PickForQuicklink(bool folder)
    {
        string? path;
        if (folder)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Quicklink to a folder" };
            path = dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        }
        else
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Quicklink to a file", CheckFileExists = true };
            path = dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }
        if (string.IsNullOrEmpty(path)) return;
        if (QuicklinkGrid.SelectedItem is not Quicklink q)
        {
            q = new Quicklink { Name = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path, Keyword = "" };
            quicklinks.Add(q);
            QuicklinkGrid.SelectedItem = q;
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        q.Url = home.Length > 0 && path.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..] : path;
        if (q.Name == "New Quicklink") q.Name = Path.GetFileName(path.TrimEnd('\\'));
        QuicklinkGrid.Items.Refresh();
        Commit();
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
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            if (key == Key.Escape) { box.Text = before; Keyboard.ClearFocus(); FocusManager.SetFocusedElement(this, this); return; }
            uint mods = 0;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= Win32.MOD_CONTROL;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= Win32.MOD_ALT;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= Win32.MOD_SHIFT;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= Win32.MOD_WIN;
            if (mods == 0) return; // a global hotkey needs a modifier
            var text = Hotkey.Format(mods, key);
            if (Hotkey.Parse(text) == null) return;
            box.Text = text;
            before = text;
            set(text);
            Keyboard.ClearFocus();
        };
    }

    private void Change(Action<SettingsData> edit)
    {
        if (loading) return;
        var next = Settings.Data.Clone();
        edit(next);
        Settings.Update(next);
    }

    /// <summary>Writes the grids (quicklinks, keywords, aliases) back.</summary>
    private void Commit()
    {
        if (loading) return;
        QuicklinkGrid.CommitEdit(DataGridEditingUnit.Row, true);
        KeywordGrid.CommitEdit(DataGridEditingUnit.Row, true);
        AliasGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Change(s =>
        {
            s.Quicklinks = quicklinks.Where(q => q.Name.Trim().Length > 0 && q.Url.Trim().Length > 0)
                .Select(q => new Quicklink
                {
                    Id = q.Id, Name = q.Name.Trim(), Keyword = q.Keyword.Trim(), Url = q.Url.Trim(),
                    OpenWith = string.IsNullOrWhiteSpace(q.OpenWith) ? null : q.OpenWith.Trim().Trim('"'), Tags = q.Tags.ToList(),
                }).ToList();
            foreach (var row in keywordRows)
            {
                s.Keywords[row.Mode] = row.Words.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(w => w.ToLowerInvariant()).Where(w => !w.Contains(' ')).Distinct().ToList();
            }
            var aliases = new Dictionary<string, string>(s.Aliases.Where(a => !aliasRows.Any(r => r.Action == a.Key))); // keep aliases for things not indexed now
            foreach (var r in aliasRows.Where(r => r.Alias.Trim().Length > 0)) aliases[r.Action] = r.Alias.Trim();
            s.Aliases = aliases;
        });
    }

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SuspendHotkeys?.Invoke(false);
        base.OnClosing(e);
    }
}
