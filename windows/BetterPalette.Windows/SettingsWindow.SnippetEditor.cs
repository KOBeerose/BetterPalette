// Settings → Snippets as master-detail, the Mac's page (macos/Sources/SnippetsSettings.swift, f28624c) drawn the Windows
// way: on the left a searchable list (pinned first, the first line of the text, the keyword as a chip; right-click or
// Delete for Pin, Duplicate, Delete), on the right the selected snippet: its name as a title, the word count, pin /
// duplicate / delete, a "Details" group (Keyword, Tags), the text with "Insert placeholder", the preview (nothing read)
// and the formatting (Snippets.Rich.cs). Saved as you type (half a second after the last key, or on leaving a field),
// as on the Mac; there's no dialog. The palette changing snippets meanwhile (pin, delete, Create Snippet) shows up here.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BetterPalette;

public partial class SettingsWindow
{
    private Guid? selectedSnippet;
    private bool syncingSnippets;
    private TextBox? snippetName, snippetKeyword, snippetTags, snippetText;
    private TextBlock? snippetSummary, snippetPreview;
    private Button? snippetPin;
    private SettingsCard? snippetRichCard;
    private Button? snippetRemoveRich;
    private RichClip? editRich;
    private string editRichText = "";
    private DispatcherTimer? snippetSaveTimer;

    /// <summary>Tests answer "Delete the snippet …?" instead of a message box.</summary>
    internal Func<string, bool>? SnippetDeleteConfirmation { get; set; }

    internal int SnippetRowCount => (SnippetList.ItemsSource as System.Collections.ICollection)?.Count ?? 0;

    /// <summary>The snippet whose editor is open, for the self-test.</summary>
    internal Guid? SelectedSnippet => selectedSnippet;

    private void WireSnippetEditor()
    {
        AddSnippet.Click += (_, _) => NewSnippet();
        AddSnippetEmpty.Click += (_, _) => NewSnippet();
        SnippetFilter.TextChanged += (_, _) =>
        {
            SnippetFilterPlaceholder.Visibility = SnippetFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            LoadSnippets();
        };
        SnippetList.SelectionChanged += (_, _) =>
        {
            if (syncingSnippets || SnippetList.SelectedItem is not SnippetRow row || row.Id == selectedSnippet) return;
            CommitSnippet();
            ShowSnippet(row.Id);
        };
        SnippetList.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete && SnippetList.SelectedItem is SnippetRow row) { DeleteSnippet(row.Id); e.Handled = true; }
        };
        SnippetList.ContextMenuOpening += (_, e) =>
        {
            if (SnippetList.SelectedItem is not SnippetRow row) { e.Handled = true; return; }
            var menu = SnippetList.ContextMenu;
            menu.Items.Clear();
            menu.Items.Add(MenuEntry(row.Pinned ? "Unpin" : "Pin", "", () => TogglePin(row.Id)));
            menu.Items.Add(MenuEntry("Duplicate", "", () => DuplicateSnippet(row.Id)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry("Delete", "", () => DeleteSnippet(row.Id)));
        };
        SnippetList.ContextMenu = new ContextMenu(); // filled as it opens, for the row under the mouse
        // The palette (pin, duplicate, delete, Create Snippet) changes snippets while this window is open.
        Action reload = () => Dispatcher.BeginInvoke(LoadSnippets);
        SnippetStore.Shared.Changed += reload;
        Closed += (_, _) => SnippetStore.Shared.Changed -= reload;
        // The list and editor fill the window's height (less the header and the card's own row), within reason.
        ContentScroll.SizeChanged += (_, _) => SnippetMaster.Height = Math.Clamp(ContentScroll.ViewportHeight - 200, 420, 900);
    }

    private static MenuItem MenuEntry(string header, string glyph, Action click)
    {
        var item = new MenuItem { Header = header, Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 } };
        item.Click += (_, _) => click();
        return item;
    }

    /// <summary>The list from the store (pinned first, then as made; filtered by every word typed), keeping the selection.</summary>
    private void LoadSnippets()
    {
        var words = SnippetFilter.Text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = SnippetStore.Shared.All.OrderByDescending(s => s.Pinned) // stable: otherwise as made
            .Where(s => words.Length == 0 || words.All(w => Haystack(s).Contains(w, StringComparison.Ordinal)))
            .Select(s => new SnippetRow(s)).ToList();
        syncingSnippets = true;
        SnippetList.ItemsSource = shown;
        var keep = shown.FirstOrDefault(r => r.Id == selectedSnippet) ?? shown.FirstOrDefault();
        SnippetList.SelectedItem = keep;
        syncingSnippets = false;
        SnippetNoMatch.Text = $"No snippets match “{SnippetFilter.Text.Trim()}”";
        SnippetNoMatch.Visibility = shown.Count == 0 && words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (keep?.Id != selectedSnippet || snippetText == null) ShowSnippet(keep?.Id);
        else if (SnippetStore.Shared.Find(keep!.Id) is { } stored && !SnippetEditor.IsKeyboardFocusWithin && !SameAsEditor(stored)) ShowSnippet(keep.Id); // changed elsewhere
        else UpdateSnippetChrome();
    }

    private static string Haystack(Snippet s) => string.Join(' ', new[] { s.Name, s.Keyword, s.Text }.Concat(s.Tags.Select(t => "#" + t))).ToLowerInvariant();

    /// <summary>The editor for one snippet (or the empty state).</summary>
    private void ShowSnippet(Guid? id)
    {
        if (id != selectedSnippet) CommitSnippet(); // the one being left (not after a change made elsewhere: that would undo it)
        snippetSaveTimer?.Stop();
        selectedSnippet = id;
        SnippetEditor.Children.Clear();
        snippetName = snippetKeyword = snippetTags = snippetText = null;
        var s = id is { } i ? SnippetStore.Shared.Find(i) : null;
        SnippetEditorScroll.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
        SnippetEmpty.Visibility = s == null ? Visibility.Visible : Visibility.Collapsed;
        SnippetEmptyText.Text = SnippetStore.Shared.All.Count == 0 ? "No snippets yet" : "Select a snippet";
        if (s == null) return;
        editRich = s.Rich;
        editRichText = s.Text;

        // Name as the title; pin, duplicate, delete on the right; the word count under it.
        snippetName = new TextBox { Text = s.Name, FontSize = 20, FontWeight = FontWeights.SemiBold, Padding = new Thickness(6, 2, 6, 3), VerticalContentAlignment = VerticalAlignment.Center };
        snippetName.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        snippetPin = IconButton(s.Pinned ? "" : "", s.Pinned ? "Unpin" : "Pin: listed first in Search Snippets", () => TogglePin(s.Id));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        actions.Children.Add(snippetPin);
        actions.Children.Add(IconButton("", "Duplicate", () => DuplicateSnippet(s.Id)));
        actions.Children.Add(IconButton("", "Delete", () => DeleteSnippet(s.Id)));
        var title = new DockPanel();
        DockPanel.SetDock(actions, Dock.Right);
        title.Children.Add(actions);
        title.Children.Add(snippetName);
        SnippetEditor.Children.Add(title);
        snippetSummary = new TextBlock { Margin = new Thickness(7, 4, 0, 0) }.Styled("Caption");
        SnippetEditor.Children.Add(snippetSummary);

        // Details: keyword and tags, each with its one-line hint (the Mac's FieldRow).
        snippetKeyword = new TextBox { Text = s.Keyword, Width = 200, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13 };
        snippetTags = new TextBox { Text = string.Join(", ", s.Tags), Width = 200, ToolTip = "Comma-separated: email, work" };
        SnippetEditor.Children.Add(new TextBlock { Text = "Details", Margin = new Thickness(1, 20, 0, 8) }.Styled("GroupHeader"));
        var details = new StackPanel
        {
            Children =
            {
                new SettingsCard { Header = "Keyword", Description = "Typed anywhere, it's replaced by the text.", Content = snippetKeyword },
                new SettingsCard { Header = "Tags", Description = "Filter Search Snippets with #tag.", Content = snippetTags },
            },
        };
        SettingsGroups.Apply(details);
        SnippetEditor.Children.Add(details);

        // The text, with placeholders inserted at the cursor.
        var insert = new Button { Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6), ToolTip = "Inserted where the cursor is" };
        var insertLabel = new StackPanel { Orientation = Orientation.Horizontal };
        insertLabel.Children.Add(new TextBlock { Text = "{ }", FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        insertLabel.Children.Add(new TextBlock { Text = "Insert placeholder", FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        insertLabel.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) });
        insert.Content = insertLabel;
        insert.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = insert, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var (label, token) in SnippetDialog.PlaceholderMenu) menu.Items.Add(MenuEntry(label, "", () => InsertPlaceholder(token)));
            menu.IsOpen = true;
        };
        SnippetEditor.Children.Add(HeaderRow("Text", insert));
        snippetText = new TextBox
        {
            Text = s.Text.ReplaceLineEndings("\r\n"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 200, MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, Padding = new Thickness(10, 8, 10, 8),
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        SnippetEditor.Children.Add(snippetText);

        // What it pastes now: nothing is read (‹clipboard›, an argument's default or name).
        var previewNote = new TextBlock { Text = "What it pastes now; arguments use their defaults", VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8) }.Styled("Caption");
        SnippetEditor.Children.Add(HeaderRow("Preview", previewNote));
        snippetPreview = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 10, 14, 10), FontSize = 13 };
        snippetPreview.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var dashes = new Rectangle { RadiusX = 4, RadiusY = 4, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 } };
        dashes.SetResourceReference(Shape.StrokeProperty, "ControlStrongStrokeColorDefaultBrush");
        dashes.SetResourceReference(Shape.FillProperty, "SubtleFillColorTertiaryBrush");
        SnippetEditor.Children.Add(new Grid { Children = { dashes, snippetPreview }, MinHeight = 40 });

        // Formatting (Windows first): a copied rich text kept with the snippet until its text changes.
        snippetRemoveRich = new Button { Content = "Remove", MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        snippetRemoveRich.Click += (_, _) => { editRich = null; CommitSnippet(); UpdateSnippetChrome(); };
        var fromClipboard = new Button { Content = "Use clipboard's", MinWidth = 80, ToolTip = "Copy formatted text (from Word, a browser…) first" };
        fromClipboard.Click += (_, _) => UseFormattedClipboard();
        snippetRichCard = new SettingsCard { Header = "Formatting", Content = HStack(fromClipboard, snippetRemoveRich) };
        SnippetEditor.Children.Add(new TextBlock { Text = "Formatting" }.Styled("GroupHeader"));
        var rich = new StackPanel { Children = { snippetRichCard } };
        SettingsGroups.Apply(rich);
        SnippetEditor.Children.Add(rich);

        snippetName.TextChanged += (_, _) => { QueueSnippetSave(); UpdateSnippetChrome(); };
        snippetText.TextChanged += (_, _) => { QueueSnippetSave(); UpdateSnippetChrome(); };
        snippetKeyword.TextChanged += (_, _) => QueueSnippetSave();
        snippetTags.TextChanged += (_, _) => QueueSnippetSave();
        foreach (var box in new[] { snippetName, snippetKeyword, snippetTags, snippetText }) box.LostKeyboardFocus += (_, _) => CommitSnippet();
        UpdateSnippetChrome();
    }

    private FrameworkElement HeaderRow(string title, FrameworkElement right)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(new TextBlock { Text = title }.Styled("GroupHeader"));
        return row;
    }

    /// <summary>The summary line, the pin button, the preview and the formatting state, from what's in the editor.</summary>
    private void UpdateSnippetChrome()
    {
        if (snippetText == null || snippetName == null || selectedSnippet is not { } id || SnippetStore.Shared.Find(id) is not { } s) return;
        var text = snippetText.Text.ReplaceLineEndings("\n");
        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        int args = Placeholders.Arguments(text, SnippetStore.Lookup, snippetName.Text.Trim()).Count;
        snippetSummary!.Text = (s.Pinned ? "Pinned · " : "") + $"{words} word{(words == 1 ? "" : "s")}" + (args > 0 ? $" · asks for {args} argument{(args == 1 ? "" : "s")}" : "")
                               + (editRich != null && text == editRichText ? " · formatted" : "");
        snippetPin!.Content = s.Pinned ? "" : "";
        snippetPin.ToolTip = s.Pinned ? "Unpin" : "Pin: listed first in Search Snippets";
        snippetPreview!.Text = Placeholders.Expand(text, SnippetContext.Preview, snippetName.Text.Trim()).Text;
        bool edited = editRich != null && text != editRichText;
        snippetRichCard!.Description = editRich == null ? "Plain text. Copy formatted text and use the clipboard's to keep its look."
            : edited ? "You changed the text: the formatting goes when it's saved (it would no longer match)."
            : $"Pastes with its formatting ({RichClip.Label(editRich.Flags)}) where the app takes it; Shift+↵ in Search Snippets pastes plain text.";
        snippetRemoveRich!.IsEnabled = editRich != null;
    }

    private void QueueSnippetSave()
    {
        snippetSaveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => CommitSnippet(), Dispatcher);
        snippetSaveTimer.Stop();
        snippetSaveTimer.Start();
    }

    /// <summary>Writes the editor back to snippets.json, if anything changed. An emptied name keeps the one it had.</summary>
    internal void CommitSnippet()
    {
        snippetSaveTimer?.Stop();
        if (selectedSnippet is not { } id || snippetText == null || SnippetStore.Shared.Find(id) is not { } s) return;
        var edited = FromEditor(s);
        if (!Same(s, edited)) SnippetStore.Shared.Put(edited);
    }

    private Snippet FromEditor(Snippet s)
    {
        var text = snippetText!.Text.ReplaceLineEndings("\n"); // the Mac's line endings, so one snippets.json reads the same on both
        var name = snippetName!.Text.Trim();
        return (s with
        {
            Name = name.Length > 0 ? name : s.Name,
            Keyword = snippetKeyword!.Text.Trim(),
            Tags = Snippet.ParseTags(snippetTags!.Text),
            Text = text,
        }).WithRich(text == editRichText ? editRich : null);
    }

    private bool SameAsEditor(Snippet stored) => Same(stored, FromEditor(stored));

    private static bool Same(Snippet a, Snippet b) =>
        a.Name == b.Name && a.Keyword == b.Keyword && a.Text == b.Text && a.Tags.SequenceEqual(b.Tags) && a.WindowsHtml == b.WindowsHtml && a.WindowsRtf == b.WindowsRtf;

    private void InsertPlaceholder(string token)
    {
        if (snippetText == null) return;
        int at = snippetText.SelectionStart;
        snippetText.SelectedText = token;
        snippetText.CaretIndex = at + token.Length;
        snippetText.Focus();
    }

    private void UseFormattedClipboard()
    {
        RichClip? found = null;
        try { found = RichClip.Read(Clipboard.GetDataObject()); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException) { }
        var plain = ClipboardHistory.ReadText().ReplaceLineEndings("\n");
        if (found == null || plain.Trim().Length == 0) { snippetRichCard!.Description = "The clipboard has no formatted text: copy some first."; return; }
        editRich = found;
        editRichText = plain;
        snippetText!.Text = plain.ReplaceLineEndings("\r\n");
        CommitSnippet();
        UpdateSnippetChrome();
    }

    /// <summary>"New snippet": added straight away and selected, its name ready to type over (the Mac's +).</summary>
    internal Guid NewSnippet()
    {
        CommitSnippet();
        var s = new Snippet { Name = "New Snippet" };
        SnippetStore.Shared.Put(s);
        SelectSnippet(s.Id);
        Dispatcher.BeginInvoke(() => { snippetName?.Focus(); snippetName?.SelectAll(); }, DispatcherPriority.Loaded);
        return s.Id;
    }

    private void SelectSnippet(Guid id)
    {
        selectedSnippet = id;
        if (SnippetFilter.Text.Length > 0) SnippetFilter.Text = ""; // reloads
        LoadSnippets();
        if (snippetText == null || selectedSnippet != id) ShowSnippet(id);
    }

    private void TogglePin(Guid id)
    {
        CommitSnippet();
        if (SnippetStore.Shared.Find(id) is { } s) SnippetStore.Shared.Put(s with { Pinned = !s.Pinned });
        LoadSnippets();
    }

    internal void DuplicateSnippet(Guid id)
    {
        CommitSnippet();
        if (SnippetStore.Shared.Find(id) is not { } s) return;
        var copy = new Snippet { Name = s.Name + " copy", Text = s.Text, Tags = s.Tags.ToList() }.WithRich(s.Rich);
        SnippetStore.Shared.Put(copy);
        SelectSnippet(copy.Id);
    }

    /// <summary>Asks, removes it, and selects the one after it (or before, at the end).</summary>
    internal void DeleteSnippet(Guid id)
    {
        if (SnippetStore.Shared.Find(id) is not { } s) return;
        var name = s.Name.Trim().Length > 0 ? s.Name : "Untitled";
        bool yes = SnippetDeleteConfirmation?.Invoke(name)
                   ?? MessageBox.Show(this, $"Delete the snippet “{name}”?", "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
        if (!yes) return;
        var order = (SnippetList.ItemsSource as IEnumerable<SnippetRow> ?? Array.Empty<SnippetRow>()).Select(r => r.Id).ToList();
        int at = order.IndexOf(id);
        Guid? next = at >= 0 && at + 1 < order.Count ? order[at + 1] : at > 0 ? order[at - 1] : null;
        snippetText = null; // nothing to commit for it
        SnippetStore.Shared.Remove(id);
        selectedSnippet = next;
        LoadSnippets();
    }

    /// <summary>Settings → Snippets with that snippet's editor open, the cursor in its text (the palette's "Edit Snippet…").</summary>
    internal void EditSnippet(Guid id)
    {
        ShowPage("Snippets");
        SelectSnippet(id);
        Dispatcher.BeginInvoke(() => { SnippetsCard.BringIntoView(); snippetText?.Focus(); }, DispatcherPriority.Loaded);
    }

    /// <summary>For the self-test: types into the open editor's fields (null leaves one as it is), then saves.</summary>
    internal void TestEditSnippet(string? name = null, string? keyword = null, string? text = null)
    {
        if (name != null) snippetName!.Text = name;
        if (keyword != null) snippetKeyword!.Text = keyword;
        if (text != null) snippetText!.Text = text;
        CommitSnippet();
    }

    /// <summary>For the self-test: the preview under the editor.</summary>
    internal string SnippetPreviewText => snippetPreview?.Text ?? "";
}
