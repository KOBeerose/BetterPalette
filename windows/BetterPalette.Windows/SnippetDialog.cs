// Add / edit a snippet: the same Fluent dialog as QuicklinkDialog.cs. Name, keyword, tags, the text with an
// "Insert placeholder" menu (the Mac's list, macos/Sources/SettingsWindow.swift SnippetsPage.placeholders), and a live
// preview that reads nothing (‹clipboard›, ‹selection›, an argument's default or name).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BetterPalette.Native;

namespace BetterPalette;

internal static class SnippetDialog
{
    public static readonly (string Label, string Token)[] PlaceholderMenu =
    {
        ("Cursor position", "{cursor}"), ("Clipboard", "{clipboard}"), ("Previous clipboard item", "{clipboard offset=1}"),
        ("Selected text", "{selection}"), ("Date", "{date}"), ("Time", "{time}"), ("Date and time", "{datetime}"), ("Weekday", "{day}"),
        ("Custom date (in 3 days)", "{date format=\"yyyy-MM-dd\" offset=\"+3d\"}"), ("Argument", "{argument name=\"name\" default=\"\"}"),
        ("Argument with options", "{argument name=\"tone\" options=\"friendly, formal\"}"), ("Another snippet", "{snippet name=\"\"}"),
        ("UUID", "{uuid}"), ("Clipboard, trimmed and uppercased", "{clipboard | trim | uppercase}"),
        ("Calculation", "{calculator \"2*(3+4)\"}"), ("Browser tab (Markdown)", "{browser-tab}"), ("Browser tab (text)", "{browser-tab format=\"text\"}"),
        ("Browser tab address", "{browser-tab format=\"url\"}"),
    };

    /// <summary>The edited copy of `snippet` when saved, else null.</summary>
    public static Snippet? Edit(Window owner, Snippet snippet, bool isNew)
    {
        var name = new TextBox { Text = snippet.Name };
        var keyword = new TextBox { Text = snippet.Keyword, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        var tags = new TextBox { Text = string.Join(", ", snippet.Tags) };
        var text = new TextBox
        {
            Text = snippet.Text.ReplaceLineEndings("\r\n"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 180,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13,
        };
        var insert = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 6) };
        insert.Items.Add(new ComboBoxItem { Content = "Insert placeholder…", IsEnabled = false });
        foreach (var (label, token) in PlaceholderMenu) insert.Items.Add(new ComboBoxItem { Content = label, Tag = token });
        insert.SelectedIndex = 0;
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = text.FontFamily, FontSize = 13, MaxHeight = 140 };
        preview.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var previewFrame = new Border { Child = preview, Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
        previewFrame.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        previewFrame.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var save = new Button { Content = "Save", MinWidth = 100, IsDefault = true };
        save.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        var cancel = new Button { Content = "Cancel", MinWidth = 100, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };

        var form = new StackPanel { Margin = new Thickness(24, 20, 24, 8) };
        var title = new TextBlock { Text = isNew ? "Add snippet" : "Edit snippet", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        form.Children.Add(title);
        form.Children.Add(Field("Name", name, null));
        form.Children.Add(Field("Keyword", keyword, "Type it anywhere to expand it (Settings → Snippets → Expand keywords as I type), e.g. ;sig. Optional."));
        form.Children.Add(Field("Tags", tags, "Comma-separated, such as email, work; search them as #email."));
        var textHeader = new DockPanel();
        DockPanel.SetDock(insert, Dock.Right);
        textHeader.Children.Add(insert);
        var textLabel = new TextBlock { Text = "Text", VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) };
        textLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        textHeader.Children.Add(textLabel);
        var textPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        textPanel.Children.Add(textHeader);
        textPanel.Children.Add(text);
        form.Children.Add(textPanel);
        form.Children.Add(Field("Preview", previewFrame, "Nothing is read for it: the clipboard shows as ‹clipboard›, an argument as its default or name."));
        // Rich text (Snippets.Rich.cs): the text above stays what you edit; the formatting rides along until the text changes.
        RichClip? rich = snippet.Rich;
        string richText = snippet.Text.ReplaceLineEndings("\n");
        var richStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        richStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var fromClipboard = new Button { Content = "Use formatted text from clipboard", Margin = new Thickness(12, 0, 0, 0) };
        var removeRich = new Button { Content = "Remove formatting", Margin = new Thickness(8, 0, 0, 0) };
        var richRow = new DockPanel();
        DockPanel.SetDock(removeRich, Dock.Right);
        DockPanel.SetDock(fromClipboard, Dock.Right);
        richRow.Children.Add(removeRich);
        richRow.Children.Add(fromClipboard);
        richRow.Children.Add(richStatus);
        form.Children.Add(Field("Formatting", richRow, null));
        void UpdateRich()
        {
            bool edited = rich != null && text.Text.ReplaceLineEndings("\n") != richText;
            richStatus.Text = rich == null ? "Plain text. Copy formatted text (from Word, a browser…) and use it here to keep its look."
                : edited ? "You changed the text: saving removes the formatting (it would no longer match)."
                : $"Pastes with its formatting ({RichClip.Label(rich.Flags)}) where the app takes it; Shift+↵ in Search Snippets pastes plain text.";
            removeRich.IsEnabled = rich != null;
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 12, 24, 20) };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        var footer = new Border { Child = buttons, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        footer.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(form);

        var window = new Window
        {
            Title = isNew ? "Add snippet" : "Edit snippet",
            Owner = owner,
            Width = 600,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = owner.FontFamily,
            FontSize = 14,
            Content = root,
            ThemeMode = ThemeMode.System,
        };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/SettingsTheme.xaml") });
        window.SetResourceReference(Window.BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush");
        window.SourceInitialized += (_, _) => Dwm.ApplyMica(new WindowInteropHelper(window).Handle, Dwm.AppsUseDarkTheme());

        void Update()
        {
            save.IsEnabled = name.Text.Trim().Length > 0;
            preview.Text = Placeholders.Expand(text.Text.ReplaceLineEndings("\n"), SnippetContext.Preview, name.Text.Trim()).Text;
        }
        name.TextChanged += (_, _) => Update();
        text.TextChanged += (_, _) => { Update(); UpdateRich(); };
        Update();
        UpdateRich();
        fromClipboard.Click += (_, _) =>
        {
            RichClip? found = null;
            try { found = RichClip.Read(Clipboard.GetDataObject()); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException) { }
            var plain = ClipboardHistory.ReadText().ReplaceLineEndings("\n");
            if (found == null || plain.Trim().Length == 0) { richStatus.Text = "The clipboard has no formatted text: copy some first."; return; }
            rich = found;
            richText = plain;
            text.Text = plain.ReplaceLineEndings("\r\n");
            UpdateRich();
        };
        removeRich.Click += (_, _) => { rich = null; UpdateRich(); };
        insert.SelectionChanged += (_, _) =>
        {
            if (insert.SelectedItem is not ComboBoxItem { Tag: string token }) return;
            int at = text.CaretIndex;
            text.Text = text.Text.Insert(at, token);
            text.CaretIndex = at + token.Length;
            insert.SelectedIndex = 0;
            text.Focus();
        };
        save.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) =>
        {
            var first = isNew ? name : text;
            first.Focus();
            Keyboard.Focus(first);
            if (isNew) name.SelectAll();
        };

        if (window.ShowDialog() != true) return null;
        var finalText = text.Text.ReplaceLineEndings("\n");
        return (snippet with
        {
            Name = name.Text.Trim(),
            Keyword = keyword.Text.Trim(),
            Tags = Snippet.ParseTags(tags.Text),
            // The Mac's line endings, so one snippets.json reads the same on both.
            Text = finalText,
        }).WithRich(finalText == richText ? rich : null);
    }

    private static FrameworkElement Field(string label, FrameworkElement input, string? hint)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var header = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) };
        header.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        panel.Children.Add(header);
        panel.Children.Add(input);
        if (hint != null)
        {
            var caption = new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            panel.Children.Add(caption);
        }
        return panel;
    }
}
