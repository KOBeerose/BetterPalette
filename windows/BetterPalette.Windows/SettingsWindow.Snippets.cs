// Settings → Snippets, Windows first (Snippets.Rich.cs): what ↵ does in Search Snippets, and a sound after a typed
// keyword expands. Built in code, in the page's own cards, so the XAML stays as it was.

using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private ComboBox snippetPrimaryBox = null!;
    private ComboBox snippetSoundBox = null!;

    private void BuildSnippetChoices()
    {
        var s = Settings.Data;
        bool wasLoading = loading;
        loading = true;
        snippetPrimaryBox = new ComboBox { Width = 190 };
        foreach (var (tag, label) in new[] { (SettingsData.SnippetPrimaryPaste, "Paste"), (SettingsData.SnippetPrimaryCopy, "Copy") })
            snippetPrimaryBox.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
        Pick(snippetPrimaryBox, s.WindowsSnippetPrimaryAction);
        snippetPrimaryBox.SelectionChanged += (_, _) => Change(d => d.WindowsSnippetPrimaryAction = (string)((ComboBoxItem)snippetPrimaryBox.SelectedItem).Tag);
        var primary = new SettingsCard
        {
            Header = "Primary action", Icon = "", Keywords = "enter return paste copy primary action default snippet search snippets",
            Description = "↵ on a snippet in Search Snippets pastes it into the app in front, or copies it; Ctrl+↵ does the other. A formatted snippet also has Paste as Plain Text (Shift+↵).",
            Content = snippetPrimaryBox,
        };

        snippetSoundBox = new ComboBox { Width = 190 };
        foreach (var (tag, label) in SnippetSound.Choices) snippetSoundBox.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
        Pick(snippetSoundBox, s.WindowsSnippetSound);
        snippetSoundBox.SelectionChanged += (_, _) =>
        {
            var name = (string)((ComboBoxItem)snippetSoundBox.SelectedItem).Tag;
            Change(d => d.WindowsSnippetSound = name);
            if (!loading) SnippetSound.Play(name); // what it sounds like
        };
        var sound = new SettingsCard
        {
            Header = "Sound after expanding", Icon = "", Keywords = "sound completion beep ding expansion keyword audio",
            Description = "Plays one of Windows' sounds (Settings → System → Sound → More sound settings) when a typed keyword has been replaced.",
            Content = snippetSoundBox,
        };

        // Under the snippet list, and in Expansion after its first card.
        int list = PageSnippets.Children.IndexOf(CardOf(AddSnippet) ?? (System.Windows.UIElement)PageSnippets.Children[1]);
        PageSnippets.Children.Insert(list + 1, primary);
        int expand = CardOf(SnippetExpansionBox) is { } e ? PageSnippets.Children.IndexOf(e) + 1 : PageSnippets.Children.Count;
        PageSnippets.Children.Insert(expand, sound);
        loading = wasLoading;
    }
}
