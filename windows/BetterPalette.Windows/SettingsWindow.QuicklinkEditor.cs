// Settings → Quicklinks as master-detail, the Mac's page (macos/Sources/SettingsWindow.swift, QuicklinksPage): the links on
// the left (keyword as a chip; right-click or Delete for Duplicate and Delete), the selected one's fields on the right:
// its name as a title, then link (with File… and Folder…), keyword, open with, tags and icon. Saved as you type, as on
// the Mac; a link without a name or a target isn't written to settings.json until it has both. QuicklinkDialog.cs stays
// for the palette's own "Create Quicklink".

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BetterPalette;

public partial class SettingsWindow
{
    private Guid? selectedQuicklink;
    private bool syncingQuicklinks;
    private TextBox? linkName, linkUrl, linkKeyword, linkOpenWith, linkTags, linkIcon;
    private DispatcherTimer? quicklinkSaveTimer;

    /// <summary>Tests answer "Delete the quicklink …?" instead of a message box.</summary>
    internal Func<string, bool>? QuicklinkDeleteConfirmation { get; set; }

    internal Guid? SelectedQuicklink => selectedQuicklink;

    internal int QuicklinkRowCount => (QuicklinkList.ItemsSource as System.Collections.ICollection)?.Count ?? 0;

    private void WireQuicklinkEditor()
    {
        AddQuicklink.Click += (_, _) => NewQuicklink();
        QuicklinkList.SelectionChanged += (_, _) =>
        {
            if (syncingQuicklinks || QuicklinkList.SelectedItem is not QuicklinkRow row || row.Link.Id == selectedQuicklink) return;
            CommitQuicklink();
            ShowQuicklink(row.Link.Id);
        };
        QuicklinkList.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete && QuicklinkList.SelectedItem is QuicklinkRow row) { DeleteQuicklink(row.Link.Id); e.Handled = true; }
        };
        QuicklinkList.ContextMenu = new ContextMenu(); // filled as it opens, for the row under the mouse
        QuicklinkList.ContextMenuOpening += (_, e) =>
        {
            if (QuicklinkList.SelectedItem is not QuicklinkRow row) { e.Handled = true; return; }
            var menu = QuicklinkList.ContextMenu;
            menu.Items.Clear();
            menu.Items.Add(MenuEntry("Duplicate", "\uE8C8", () => DuplicateQuicklink(row.Link.Id)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry("Delete", "\uE74D", () => DeleteQuicklink(row.Link.Id)));
        };
        ContentScroll.SizeChanged += (_, _) => QuicklinkMaster.Height = Math.Clamp(ContentScroll.ViewportHeight - 200, 420, 900);
    }

    /// <summary>The list from `quicklinks`, keeping the selection; the editor follows when the selection moves.</summary>
    private void ShowQuicklinkRows()
    {
        var rows = quicklinks.Select(q => new QuicklinkRow(q)).ToList();
        syncingQuicklinks = true;
        QuicklinkList.ItemsSource = rows;
        var keep = rows.FirstOrDefault(r => r.Link.Id == selectedQuicklink) ?? rows.FirstOrDefault();
        QuicklinkList.SelectedItem = keep;
        syncingQuicklinks = false;
        if (keep?.Link.Id != selectedQuicklink || linkUrl == null) ShowQuicklink(keep?.Link.Id);
    }

    private void ShowQuicklink(Guid? id)
    {
        quicklinkSaveTimer?.Stop();
        selectedQuicklink = id;
        QuicklinkEditor.Children.Clear();
        linkName = linkUrl = linkKeyword = linkOpenWith = linkTags = linkIcon = null;
        var q = quicklinks.FirstOrDefault(x => x.Id == id);
        QuicklinkEditorScroll.Visibility = q == null ? Visibility.Collapsed : Visibility.Visible;
        QuicklinkEmpty.Visibility = q == null ? Visibility.Visible : Visibility.Collapsed;
        if (q == null) return;

        linkName = new TextBox { Text = q.Name, FontSize = 20, FontWeight = FontWeights.SemiBold, Padding = new Thickness(6, 2, 6, 3), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        actions.Children.Add(IconButton("\uE8C8", "Duplicate", () => DuplicateQuicklink(q.Id)));
        actions.Children.Add(IconButton("\uE74D", "Delete", () => DeleteQuicklink(q.Id)));
        var title = new DockPanel();
        DockPanel.SetDock(actions, Dock.Right);
        title.Children.Add(actions);
        title.Children.Add(linkName);
        QuicklinkEditor.Children.Add(title);

        linkUrl = new TextBox { Text = q.Url };
        linkKeyword = new TextBox { Text = q.Keyword, Width = 200, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13 };
        linkOpenWith = new TextBox { Text = q.OpenWith ?? "" };
        linkTags = new TextBox { Text = q.TagsText, Width = 200, ToolTip = "Comma-separated: work, docs" };
        linkIcon = new TextBox { Text = q.Icon };
        var file = MakeButton("File…", () => PickTarget(folder: false));
        var folder = MakeButton("Folder…", () => PickTarget(folder: true));
        var browse = MakeButton("Browse…", () =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Open with", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true };
            if (d.ShowDialog(this) == true) linkOpenWith!.Text = d.FileName;
        });
        var image = MakeButton("Image…", () =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Icon for this quicklink", Filter = "Images (*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif", CheckFileExists = true };
            if (d.ShowDialog(this) == true) linkIcon!.Text = Tilde(d.FileName);
        });
        QuicklinkEditor.Children.Add(new TextBlock { Text = "Details", Margin = new Thickness(1, 20, 0, 8) }.Styled("GroupHeader"));
        var details = new StackPanel
        {
            Children =
            {
                new SettingsCard
                {
                    Header = "Link", Body = FieldRow(linkUrl, file, folder),
                    Description = "https://… with {argument} for what you type, an app link (notion://, ms-settings:…), or a file or folder (C:\\Projects, ~\\Documents). "
                                  + "Several are asked one by one: {argument name=\"repo\" default=\"core\"} {argument name=\"state\" options=\"open, closed\"}.",
                },
                new SettingsCard { Header = "Keyword", Description = "Then a space and your text.", Content = linkKeyword },
                new SettingsCard { Header = "Open with", Description = "A program (.exe) to open it in; empty: the default app.", Body = FieldRow(linkOpenWith, browse) },
                new SettingsCard { Header = "Tags", Description = "Search them as #tag.", Content = linkTags },
                new SettingsCard { Header = "Icon", Description = "An emoji (🚀) or an image file; empty: the site's own icon, never for private domains.", Body = FieldRow(linkIcon, image) },
            },
        };
        SettingsGroups.Apply(details);
        QuicklinkEditor.Children.Add(details);

        foreach (var box in new[] { linkName, linkUrl, linkKeyword, linkOpenWith, linkTags, linkIcon })
        {
            box.TextChanged += (_, _) => QueueQuicklinkSave();
            box.LostKeyboardFocus += (_, _) => CommitQuicklink();
        }
    }

    private static FrameworkElement FieldRow(TextBox box, params Button[] buttons)
    {
        var dock = new DockPanel { Margin = new Thickness(0, -4, 0, 0) };
        foreach (var b in Enumerable.Reverse(buttons))
        {
            DockPanel.SetDock(b, Dock.Right);
            dock.Children.Add(b);
        }
        dock.Children.Add(box);
        return dock;
    }

    private static string Tilde(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 0 && path.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..] : path;
    }

    private void PickTarget(bool folder)
    {
        string? picked = null;
        if (folder)
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "Quicklink to a folder" };
            if (d.ShowDialog(this) == true) picked = d.FolderName;
        }
        else
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Quicklink to a file", CheckFileExists = true };
            if (d.ShowDialog(this) == true) picked = d.FileName;
        }
        if (picked == null || linkUrl == null || linkName == null) return;
        linkUrl.Text = Tilde(picked);
        if (linkName.Text.Trim().Length == 0 || linkName.Text == "New Quicklink") linkName.Text = Path.GetFileName(picked.TrimEnd('\\'));
        CommitQuicklink();
    }

    private void QueueQuicklinkSave()
    {
        quicklinkSaveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => CommitQuicklink(), Dispatcher);
        quicklinkSaveTimer.Stop();
        quicklinkSaveTimer.Start();
    }

    /// <summary>The editor's fields into the selected quicklink, then settings.json (QuicklinkDialog's rules for each field).</summary>
    internal void CommitQuicklink()
    {
        quicklinkSaveTimer?.Stop();
        if (linkUrl == null || quicklinks.FirstOrDefault(x => x.Id == selectedQuicklink) is not { } q) return;
        var name = linkName!.Text.Trim();
        var url = linkUrl.Text.Trim();
        var keyword = linkKeyword!.Text.Trim().ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal);
        var openWith = string.IsNullOrWhiteSpace(linkOpenWith!.Text) ? null : linkOpenWith.Text.Trim().Trim('"');
        var icon = linkIcon!.Text.Trim().Trim('"');
        if (q.Name == name && q.Url == url && q.Keyword == keyword && q.OpenWith == openWith && q.TagsText == linkTags!.Text && q.Icon == icon) return;
        q.Name = name;
        q.Url = url;
        q.Keyword = keyword;
        q.OpenWith = openWith;
        q.TagsText = linkTags!.Text;
        q.Icon = icon;
        CommitQuicklinks();
    }

    /// <summary>"New quicklink": added straight away, selected, its name ready to type over (the Mac's +, with its example link).</summary>
    internal Guid NewQuicklink()
    {
        CommitQuicklink();
        var q = new Quicklink { Name = "New Quicklink", Url = "https://example.com/search?q={argument}", Keyword = "" };
        quicklinks.Add(q);
        selectedQuicklink = q.Id;
        CommitQuicklinks();
        Dispatcher.BeginInvoke(() => { linkName?.Focus(); linkName?.SelectAll(); }, DispatcherPriority.Loaded);
        return q.Id;
    }

    internal void DuplicateQuicklink(Guid id)
    {
        CommitQuicklink();
        if (quicklinks.FirstOrDefault(x => x.Id == id) is not { } q) return;
        var copy = Copy(q);
        copy.Id = Guid.NewGuid();
        copy.Name = q.Name + " copy";
        copy.Keyword = "";
        quicklinks.Insert(quicklinks.IndexOf(q) + 1, copy);
        selectedQuicklink = copy.Id;
        CommitQuicklinks();
    }

    internal void DeleteQuicklink(Guid id)
    {
        if (quicklinks.FirstOrDefault(x => x.Id == id) is not { } q) return;
        var name = q.Name.Trim().Length > 0 ? q.Name : "Untitled";
        bool yes = QuicklinkDeleteConfirmation?.Invoke(name)
                   ?? MessageBox.Show(this, $"Delete the quicklink “{name}”?", "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
        if (!yes) return;
        int at = quicklinks.IndexOf(q);
        quicklinks.Remove(q);
        selectedQuicklink = at < quicklinks.Count ? quicklinks[at].Id : quicklinks.LastOrDefault()?.Id;
        linkUrl = null; // nothing to commit for it
        CommitQuicklinks();
    }

    /// <summary>For the self-test: types into the open editor's fields (null leaves one as it is), then saves.</summary>
    internal void TestEditQuicklink(string? name = null, string? url = null, string? keyword = null)
    {
        if (name != null) linkName!.Text = name;
        if (url != null) linkUrl!.Text = url;
        if (keyword != null) linkKeyword!.Text = keyword;
        CommitQuicklink();
    }
}
