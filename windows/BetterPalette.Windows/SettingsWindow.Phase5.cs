// Settings cards for the ROADMAP Phase 5 items, built in code so SettingsWindow.xaml stays as it was:
//   General → Activation: "Hotkey conflicts" (5.10), shown only while there is one;
//   General, before Apps: Files (5.5: root results, recent files, folders, hidden files), Fallback commands (5.17),
//     Emoji (5.19: default skin tone, your pinned / keyworded / toned emoji);
//   General → Screenshots: "More screenshot folders" (5.24);
//   Keywords & Aliases, before Aliases: "Disabled commands" (5.22), shown only while there are some.
// The two hotkey boxes on General refuse keys another BetterPalette command already has (RefuseClash).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterPalette;

public partial class SettingsWindow
{
    private StackPanel? p5Conflicts, p5Search, p5Screens, p5Disabled;
    private SettingsCard? conflictsCard, disabledCard, emojiCard, scopesCard;
    private StackPanel? fallbackList, disabledList, emojiList;
    private CheckBox? rootFilesBox, recentFilesBox, hiddenFilesBox;
    private TextBox? scopesBox, shotFoldersBox;
    private ComboBox? skinToneBox;

    /// <summary>Once, from the constructor (after Load, Wire and BuildDesktopCards).</summary>
    private void BuildPhase5Cards()
    {
        var s = Settings.Data;

        // ---- General → Activation: hotkey conflicts ----
        conflictsCard = new SettingsCard { Header = "Shortcut conflicts", Icon = "\uE7BA", Keywords = "hotkey shortcut clash conflict taken in use another app duplicate" };
        p5Conflicts = new StackPanel { Children = { conflictsCard } };
        InsertBefore(PageGeneral, "Startup", p5Conflicts);

        // ---- General: Files, Fallback commands, Emoji (before "Apps") ----
        rootFilesBox = Switch((d, on) => d.RootFileSearch = on);
        recentFilesBox = Switch((d, on) => d.RecentFiles = on);
        hiddenFilesBox = Switch((d, on) => d.FileSearchHidden = on);
        scopesBox = FolderBox(lines => Change(d => d.FileSearchScopes = lines));
        scopesCard = new SettingsCard
        {
            Header = "Folders to search", Icon = "\uE8B7", Keywords = "file search scope folders where location drive index",
            Body = scopesBox,
        };
        fallbackList = new StackPanel();
        skinToneBox = new ComboBox { Width = 190 };
        skinToneBox.Items.Add(new ComboBoxItem { Content = "None  \U0001F44B", Tag = "" });
        foreach (var t in EmojiTones.All) skinToneBox.Items.Add(new ComboBoxItem { Content = $"{t.Label}  {EmojiTones.Apply("\U0001F44B", t.Id)}", Tag = t.Id });
        skinToneBox.SelectionChanged += (_, _) => { if (skinToneBox.SelectedItem is ComboBoxItem item) Change(d => d.EmojiSkinTone = (string)item.Tag); };
        emojiList = new StackPanel();
        emojiCard = new SettingsCard
        {
            Header = "Your emoji", Icon = "\uE734", Keywords = "emoji pin pinned keywords custom skin tone",
            Description = "Emoji you pinned, gave keywords or gave their own skin tone (Ctrl+K on an emoji). Removing one puts it back as it was.",
            Body = emojiList,
        };
        p5Search = new StackPanel
        {
            Children =
            {
                Header("Files and fallbacks"),
                new SettingsCard
                {
                    Header = "Files in root search", Icon = "\uE8B7", Keywords = "file files search root results windows search index documents",
                    Description = "Up to five files under \"Files\", after apps and commands, from Windows Search. The search runs in the background a moment after you stop typing; typing never waits for it.",
                    Content = rootFilesBox,
                },
                new SettingsCard
                {
                    Header = "Recent files on the empty search", Icon = "\uE823", Keywords = "recent files recently opened documents empty search",
                    Description = "The last five files you opened, from Windows' Recent folder.",
                    Content = recentFilesBox,
                },
                scopesCard,
                new SettingsCard
                {
                    Header = "Hidden files", Icon = "\uED1A", Keywords = "hidden files dot folders appdata file search browse",
                    Description = "Also find and browse hidden files, dot folders (.config, .ssh) and AppData. Build output, node_modules and .git stay out.",
                    Content = hiddenFilesBox,
                },
                new SettingsCard
                {
                    Header = "Fallback commands", Icon = "\uE721", Keywords = "fallback commands search files ask ai web search quicklink order bottom",
                    Description = "The rows at the bottom of root search, under “Use … with…”, in this order. Quicklinks that take an {argument} can be fallbacks too.",
                    Body = fallbackList,
                },
                Header("Emoji"),
                new SettingsCard
                {
                    Header = "Default skin tone", Icon = "\uE76E", Keywords = "emoji skin tone colour color hand people",
                    Description = "For emoji of hands and people. One emoji can have its own: Ctrl+K → Skin Tone… on it.",
                    Content = skinToneBox,
                },
                emojiCard,
            },
        };
        InsertBefore(PageGeneral, "Apps", p5Search);

        // ---- General → Screenshots (the group BuildDesktopCards adds at the end) ----
        shotFoldersBox = FolderBox(lines => Change(d => d.ScreenshotFolders = lines));
        p5Screens = new StackPanel
        {
            Children =
            {
                new SettingsCard
                {
                    Header = "More screenshot folders", Icon = "\uE8B7", Keywords = "screenshot folders extra sharex greenshot onedrive pictures",
                    Description = "Folders Search Screenshots and Paste Latest Screenshot also look in, one per line (~ and %VARIABLES% work). In Search Screenshots, name: text: and date: narrow a search: name:invoice, text:total, date:today, date:2026-10.",
                    Body = shotFoldersBox,
                },
            },
        };
        PageGeneral.Children.Add(p5Screens);

        // ---- Keywords & Aliases: disabled commands ----
        disabledList = new StackPanel();
        disabledCard = new SettingsCard
        {
            Header = "Disabled commands", Icon = "\uE8D8", Keywords = "disabled commands hidden enable re-enable switch off",
            Description = "Commands you switched off with Ctrl+Shift+D in root search (Ctrl+K → Disable Command). They're left out of search until enabled again.",
            Body = disabledList,
        };
        p5Disabled = new StackPanel { Children = { Header("Disabled commands"), disabledCard } };
        InsertBefore(PageKeywords, "Aliases", p5Disabled);

        RefreshPhase5();
        Settings.Changed += OnSettingsChangedPhase5;
        HotkeyClashes.Changed += OnHotkeysReported;
        Closed += (_, _) => { Settings.Changed -= OnSettingsChangedPhase5; HotkeyClashes.Changed -= OnHotkeysReported; };
    }

    private void OnSettingsChangedPhase5(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(RefreshPhase5);

    private void OnHotkeysReported() => Dispatcher.BeginInvoke(RefreshPhase5);

    private CheckBox Switch(Action<SettingsData, bool> set)
    {
        var box = new CheckBox();
        box.SetResourceReference(StyleProperty, "ToggleSwitch");
        box.Click += (_, _) => Change(d => set(d, box.IsChecked == true));
        return box;
    }

    /// <summary>A box of folders, one per line; written back when the focus leaves it.</summary>
    private static TextBox FolderBox(Action<List<string>> commit)
    {
        var box = new TextBox
        {
            AcceptsReturn = true, Height = 72, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13,
        };
        box.LostFocus += (_, _) => commit(box.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Trim('"')).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        return box;
    }

    private string? CommandTitle(string action) => catalog().FirstOrDefault(h => h.Action == action)?.Title;

    /// <summary>Every Phase 5 control from the settings as they are now (they also change from the palette).</summary>
    private void RefreshPhase5()
    {
        if (conflictsCard == null) return;
        var s = Settings.Data;
        bool was = loading;
        loading = true; // setting a control must not write the settings back
        rootFilesBox!.IsChecked = s.RootFileSearch;
        recentFilesBox!.IsChecked = s.RecentFiles;
        hiddenFilesBox!.IsChecked = s.FileSearchHidden;
        if (!scopesBox!.IsKeyboardFocusWithin) scopesBox.Text = string.Join(Environment.NewLine, s.FileSearchScopes);
        scopesCard!.Description = $"One folder per line (~ and %VARIABLES% work), for root search and Search Files. Empty: your home folder ({Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}). Only folders Windows indexes return results.";
        if (!shotFoldersBox!.IsKeyboardFocusWithin) shotFoldersBox.Text = string.Join(Environment.NewLine, s.ScreenshotFolders);
        skinToneBox!.SelectedItem = skinToneBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.EmojiSkinTone) ?? skinToneBox.Items[0];
        loading = was;

        // Hotkey conflicts.
        var problems = HotkeyClashes.Problems(s, CommandTitle);
        conflictsCard.Description = string.Join("\n", problems.Select(p => p.Message));
        p5Conflicts!.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Fallback commands: a switch and up / down per row.
        var items = FallbackCatalog.Items(s);
        fallbackList!.Children.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            int index = i;
            var item = items[i];
            var on = new CheckBox { IsChecked = item.On, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            on.SetResourceReference(StyleProperty, "ToggleSwitch");
            on.Click += (_, _) => CommitFallbacks(items.Select((x, n) => n == index ? x with { On = on.IsChecked == true } : x).ToList());
            int lastOn = items.FindLastIndex(x => x.On);
            var up = IconButton("\uE70E", "Move up", () => CommitFallbacks(Swapped(items, index, index - 1)));
            var down = IconButton("\uE70D", "Move down", () => CommitFallbacks(Swapped(items, index, index + 1)));
            up.IsEnabled = item.On && index > 0;
            down.IsEnabled = item.On && index < lastOn;
            fallbackList.Children.Add(Phase5Row(item.Title, item.Detail, on, down, up));
        }

        // Your emoji: pins, keywords and tones, one row per emoji.
        emojiList!.Children.Clear();
        foreach (var emoji in s.EmojiPins.Concat(s.EmojiKeywords.Keys).Concat(s.EmojiSkinTones.Keys).Distinct().ToList())
        {
            var parts = new List<string>();
            if (s.EmojiPins.Contains(emoji)) parts.Add("Pinned");
            if (s.EmojiKeywords.TryGetValue(emoji, out var words)) parts.Add("Keywords: " + words);
            if (s.EmojiSkinTones.TryGetValue(emoji, out var tone)) parts.Add("Skin tone: " + EmojiTones.Label(tone).ToLowerInvariant());
            string e = emoji;
            var remove = IconButton("\uE74D", "Remove", () => Change(d =>
            {
                d.EmojiPins.Remove(e);
                d.EmojiKeywords.Remove(e);
                d.EmojiSkinTones.Remove(e);
            }));
            emojiList.Children.Add(Phase5Row(EmojiTones.For(s, emoji), string.Join("  ·  ", parts), remove));
        }
        emojiCard!.Visibility = emojiList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Disabled commands (Raycast extension commands are switched on their own page).
        disabledList!.Children.Clear();
        foreach (var action in s.DisabledCommands.Where(a => !a.StartsWith("ext:", StringComparison.Ordinal)))
        {
            string a = action;
            var enable = new Button { Content = "Enable", MinWidth = 80 };
            enable.Click += (_, _) => Change(d => d.DisabledCommands.Remove(a));
            disabledList.Children.Add(Phase5Row(CommandTitle(action) ?? action, action, enable));
        }
        p5Disabled!.Visibility = disabledList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static List<FallbackCatalog.Item> Swapped(List<FallbackCatalog.Item> items, int a, int b)
    {
        var copy = items.ToList();
        if (a >= 0 && b >= 0 && a < copy.Count && b < copy.Count) (copy[a], copy[b]) = (copy[b], copy[a]);
        return copy;
    }

    private void CommitFallbacks(List<FallbackCatalog.Item> items) => Change(d => d.FallbackCommands = FallbackCatalog.ToSetting(items));

    private Button IconButton(string glyph, string tip, Action click)
    {
        var button = new Button { Content = glyph, ToolTip = tip };
        button.SetResourceReference(StyleProperty, "IconButton");
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A list row in a card's body: title and caption on the left, the controls docked right (first = rightmost).</summary>
    private static Border Phase5Row(string title, string detail, params UIElement[] right)
    {
        var dock = new DockPanel();
        foreach (var control in right)
        {
            DockPanel.SetDock(control, Dock.Right);
            dock.Children.Add(control);
        }
        var name = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap }.Styled("Body");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name } };
        if (detail.Length > 0) text.Children.Add(new TextBlock { Text = detail, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap }.Styled("Caption"));
        dock.Children.Add(text);
        var row = new Border { Child = dock };
        row.SetResourceReference(StyleProperty, "ListRow");
        return row;
    }

    // ---- The hotkey boxes: no two commands on the same keys ---------------------------------------------

    private readonly Dictionary<SettingsCard, object?> clashNotes = new();

    /// <summary>Recorder's hook: true (and a note under the card) when another BetterPalette command already has
    /// these keys, so they're not taken. The box keeps recording.</summary>
    private bool RefuseClash(TextBox box, string keys)
    {
        var card = CardOf(box);
        if (card != null && clashNotes.Remove(card, out var before)) card.Description = before;
        var id = ReferenceEquals(box, HotkeyBox) ? HotkeyClashes.MainId : HotkeyClashes.ClipboardId;
        if (ClashOwner(keys, id) is not { } owner) return false;
        if (card != null)
        {
            clashNotes[card] = card.Description;
            card.Description = $"{card.Description as string}\n{keys} is already the hotkey for {owner}. Press other keys, or Esc.";
            box.LostKeyboardFocus -= ClearClashNote;
            box.LostKeyboardFocus += ClearClashNote;
        }
        return true;
    }

    private void ClearClashNote(object sender, RoutedEventArgs e)
    {
        if (CardOf(sender as DependencyObject) is { } card && clashNotes.Remove(card, out var before)) card.Description = before;
    }

    /// <summary>Who has these keys, other than the hotkey `id` being set (also for the self-test).</summary>
    internal string? ClashOwner(string keys, string id) => HotkeyClashes.Owner(Settings.Data, keys, id, CommandTitle);

    // ---- Self-test and snapshots ------------------------------------------------------------------------

    /// <summary>For the self-test: what the Phase 5 cards show ("conflicts 1 | fallbacks Search Files+,Ask AI+,… | emoji 2 | disabled 1").</summary>
    internal string Phase5Summary()
    {
        RefreshPhase5();
        string Titles(StackPanel? list) => string.Join(",", list?.Children.OfType<Border>().Select(b =>
        {
            var dock = (DockPanel)b.Child;
            var title = dock.Children.OfType<StackPanel>().First().Children.OfType<TextBlock>().First().Text;
            var toggle = dock.Children.OfType<CheckBox>().FirstOrDefault();
            return toggle == null ? title : title + (toggle.IsChecked == true ? "+" : "-");
        }) ?? Array.Empty<string>());
        return $"conflicts {(p5Conflicts!.Visibility == Visibility.Visible ? conflictsCard!.Description : "none")} | fallbacks {Titles(fallbackList)} | emoji {Titles(emojiList)} | disabled {Titles(disabledList)}";
    }

    /// <summary>--snapshot-settings: the Phase 5 cards with sample values (a clash, a quicklink fallback, emoji, a
    /// disabled command), each group at its full height: settings-phase5-<name>.png. The test run's own settings.</summary>
    private void SnapshotPhase5(string dir)
    {
        var next = Settings.Data.Clone();
        next.ClipboardHotkey = next.Hotkey;
        next.FallbackCommands = new() { "files", next.Quicklinks.FirstOrDefault(q => q.TakesArgument)?.Action ?? "web", "web" };
        next.EmojiPins = new() { "\U0001F44D", "\U0001F680" };
        next.EmojiKeywords = new() { ["\U0001F680"] = "ship launch deploy" };
        next.EmojiSkinTones = new() { ["\U0001F44B"] = "dark" };
        next.EmojiSkinTone = "medium";
        next.DisabledCommands = new() { "cmd:fonts", "sys:sleep" };
        next.FileSearchScopes = new() { @"~\Documents", @"D:\Projects" };
        Settings.Update(next);
        RefreshPhase5();
        foreach (var (name, page, panel) in new[] { ("conflicts", "General", p5Conflicts), ("search", "General", p5Search), ("screenshots", "General", p5Screens), ("disabled", "Keywords", p5Disabled) })
        {
            if (panel == null) continue;
            ShowPage(page);
            UpdateLayout();
            double w = panel.ActualWidth, h = panel.ActualHeight;
            if (w <= 0 || h <= 0) continue;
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
            using var file = File.Create(Path.Combine(dir, $"settings-phase5-{name}.png"));
            encoder.Save(file);
        }
    }
}
