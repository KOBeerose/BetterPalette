// Settings cards for the productivity extras of 2026-10-11 (keys in Settings.Productivity.cs), built in code so the XAML
// stays as it was:
//   General → Search: Thousands separators (the calculator's answers);
//   Clipboard History: copies at the same moment are one item;
//   General → Files: left out of file search;
//   General → Emoji: primary action, emoji a line;
//   General → Apps: Auto Quit's default duration and its pause for sound and calls.

using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private CheckBox? groupingBox, groupCopiesBox;
    private TextBox? excludedBox;
    private ComboBox? emojiPrimaryBox, emojiColumnsBox, autoQuitDefaultBox;
    private CheckBox? autoQuitPauseBox;

    /// <summary>For the self-test: the Auto Quit controls ("60 off").</summary>
    internal string AutoQuitChoicesSummary()
    {
        RefreshProductivity();
        return $"{(autoQuitDefaultBox!.SelectedItem as ComboBoxItem)?.Tag} {(autoQuitPauseBox!.IsChecked == true ? "on" : "off")}";
    }

    /// <summary>For the self-test: what the emoji controls show ("copy 10").</summary>
    internal string EmojiChoicesSummary()
    {
        RefreshProductivity();
        return $"{(emojiPrimaryBox!.SelectedItem as ComboBoxItem)?.Tag} {(emojiColumnsBox!.SelectedItem as ComboBoxItem)?.Tag}";
    }

    /// <summary>Once, from the constructor.</summary>
    private void BuildProductivityCards()
    {
        bool was = loading;
        loading = true;
        groupingBox = Switch((d, on) => d.CalculatorGrouping = on);
        var grouping = new SettingsCard
        {
            Header = "Thousands separators in answers", Icon = "", Keywords = "calculator thousands separators grouping digits region format comma point unformatted",
            Description = "The calculator shows \"1,234,567.5\" the way your region writes numbers (Settings → Time & language → Region), and reads numbers typed that way. Copy Unformatted Answer (Ctrl+Shift+↵) copies it without the separators.",
            Content = groupingBox,
        };
        int at = CardOf(CurrencyBox) is { } currency ? PageGeneral.Children.IndexOf(currency) + 1 : PageGeneral.Children.Count;
        PageGeneral.Children.Insert(at, grouping);

        groupCopiesBox = Switch((d, on) => d.ClipboardGroupCopies = on);
        InsertBefore(PageClipboard, "Privacy", new SettingsCard // in the History group
        {
            Header = "Copies at the same moment are one item", Icon = "", Keywords = "group simultaneous copies burst merge duplicate items clipboard",
            Description = "When an app copies several times within half a second, only the last copy is kept (copied files add up). Off: every copy is its own item.",
            Content = groupCopiesBox,
        });
        excludedBox = FolderBox(lines => Change(d => d.FileSearchExcluded = lines));
        var excluded = new SettingsCard
        {
            Header = "Left out of file search", Icon = "", Keywords = "exclude index ignore hide files folders file search private",
            Description = "Files and folders (and what's under them) that root search, Search Files, Recent Files and @files never show. One per line; ~ and %VARIABLES% work. Exclude from Index in Ctrl+K on a file adds one. Windows Search's own index is left as it is.",
            Body = excludedBox,
        };
        if (scopesCard?.Parent is Panel files) files.Children.Insert(files.Children.IndexOf(scopesCard) + 1, excluded);
        else PageGeneral.Children.Add(excluded);

        emojiPrimaryBox = Choice(190, (SettingsData.PrimaryPaste, "Paste"), (SettingsData.PrimaryCopy, "Copy"));
        emojiPrimaryBox.SelectionChanged += (_, _) => { if (emojiPrimaryBox.SelectedItem is ComboBoxItem item) Change(d => d.EmojiPrimaryAction = (string)item.Tag); };
        emojiColumnsBox = Choice(190, Enumerable.Range(6, 5).Select(n => (n.ToString(System.Globalization.CultureInfo.InvariantCulture), n == 8 ? "8 (default)" : n.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray());
        emojiColumnsBox.SelectionChanged += (_, _) => { if (emojiColumnsBox.SelectedItem is ComboBoxItem item) Change(d => d.EmojiColumns = int.Parse((string)item.Tag, System.Globalization.CultureInfo.InvariantCulture)); };
        var emojiCards = new[]
        {
            new SettingsCard
            {
                Header = "Primary action", Icon = "", Keywords = "emoji enter return paste copy primary action default",
                Description = "↵ on an emoji pastes it into the app in front, or copies it; Ctrl+↵ does the other. Shift+↵ pastes and keeps the grid open.",
                Content = emojiPrimaryBox,
            },
            new SettingsCard
            {
                Header = "Emoji a line", Icon = "", Keywords = "emoji grid columns size bigger smaller tiles per row",
                Description = "How many emoji the grid shows a line: fewer are bigger.",
                Content = emojiColumnsBox,
            },
        };
        if (emojiCard?.Parent is Panel emojiGroup)
        {
            int e = emojiGroup.Children.IndexOf(emojiCard);
            foreach (var card in emojiCards) emojiGroup.Children.Insert(e++, card);
        }
        else foreach (var card in emojiCards) PageGeneral.Children.Add(card);

        autoQuitDefaultBox = Choice(190, AutoQuitRow.ChoiceList.Select(c => (c.Minutes.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Label)).ToArray());
        autoQuitDefaultBox.SelectionChanged += (_, _) => { if (autoQuitDefaultBox.SelectedItem is ComboBoxItem item) Change(d => d.AutoQuitDefaultMinutes = double.Parse((string)item.Tag, System.Globalization.CultureInfo.InvariantCulture)); };
        autoQuitPauseBox = Switch((d, on) => d.AutoQuitPauseForMedia = on);
        var autoQuitCards = new[]
        {
            new SettingsCard
            {
                Header = "Auto Quit after, for new apps", Icon = "", Keywords = "auto quit default duration minutes hours idle unused",
                Description = "How long an app you add (here, or Ctrl+K → Auto Quit on an app) may go unused. Each app's own time can be changed above.",
                Content = autoQuitDefaultBox,
            },
            new SettingsCard
            {
                Header = "Not while playing sound or on a call", Icon = "", Keywords = "auto quit pause media music video playing microphone call recording meeting",
                Description = "An app playing sound isn't closed, and nothing is while an app is using the microphone. File Explorer and BetterPalette are never closed.",
                Content = autoQuitPauseBox,
            },
        };
        int quitAt = CardOf(AddAutoQuit) is { } quitCard && quitCard.Parent is Panel quitPanel ? quitPanel.Children.IndexOf(quitCard) + 1 : -1;
        if (quitAt > 0 && CardOf(AddAutoQuit)!.Parent is Panel generalPanel) foreach (var card in autoQuitCards) generalPanel.Children.Insert(quitAt++, card);
        else foreach (var card in autoQuitCards) PageGeneral.Children.Add(card);

        RefreshProductivity();
        Settings.Changed += OnSettingsChangedProductivity;
        Closed += (_, _) => Settings.Changed -= OnSettingsChangedProductivity;
        loading = was;
    }

    private void OnSettingsChangedProductivity(SettingsData old, SettingsData next) => Dispatcher.BeginInvoke(RefreshProductivity);

    private void RefreshProductivity()
    {
        if (groupingBox == null) return;
        var s = Settings.Data;
        bool was = loading;
        loading = true;
        groupingBox.IsChecked = s.CalculatorGrouping;
        groupCopiesBox!.IsChecked = s.ClipboardGroupCopies;
        if (!excludedBox!.IsKeyboardFocusWithin) excludedBox.Text = string.Join(Environment.NewLine, s.FileSearchExcluded);
        Pick(emojiPrimaryBox!, s.EmojiPrimaryAction);
        Pick(emojiColumnsBox!, s.EmojiColumnCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Pick(autoQuitDefaultBox!, s.AutoQuitDefault.ToString(System.Globalization.CultureInfo.InvariantCulture));
        autoQuitPauseBox!.IsChecked = s.AutoQuitPauseForMedia;
        loading = was;
    }
}
