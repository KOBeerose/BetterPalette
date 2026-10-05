// Add / edit a quicklink: a small Fluent dialog (ContentDialog-like) over the Settings window.
// Fields as in WinUI: the label above each box. Save is the accent button and needs a name and a link.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BetterPalette.Native;

namespace BetterPalette;

internal static class QuicklinkDialog
{
    /// <summary>Edits `link` in place; true when saved.</summary>
    public static bool Edit(Window owner, Quicklink link, bool isNew)
    {
        var name = new TextBox { Text = link.Name };
        var url = new TextBox { Text = link.Url };
        var keyword = new TextBox { Text = link.Keyword, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        var openWith = new TextBox { Text = link.OpenWith ?? "" };
        var tags = new TextBox { Text = link.TagsText };
        var icon = new TextBox { Text = link.Icon };
        var save = new Button { Content = "Save", MinWidth = 100, IsDefault = true };
        save.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        var cancel = new Button { Content = "Cancel", MinWidth = 100, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };

        var file = new Button { Content = "File…", Margin = new Thickness(8, 0, 0, 0), MinWidth = 72 };
        var folder = new Button { Content = "Folder…", Margin = new Thickness(8, 0, 0, 0), MinWidth = 72 };
        var browse = new Button { Content = "Browse…", Margin = new Thickness(8, 0, 0, 0), MinWidth = 72 };
        var image = new Button { Content = "Image…", Margin = new Thickness(8, 0, 0, 0), MinWidth = 72 };

        var form = new StackPanel { Margin = new Thickness(24, 20, 24, 8) };
        var title = new TextBlock { Text = isNew ? "Add quicklink" : "Edit quicklink", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        form.Children.Add(title);
        form.Children.Add(Field("Name", name, null));
        form.Children.Add(Field("Link", Row(url, file, folder), "https://… with {argument} for what you type, an app link (notion://, ms-settings:…), or a file or folder (C:\\Projects, ~\\Documents). Several are asked one by one: {argument name=\"repo\" default=\"core\"} {argument name=\"state\" options=\"open, closed\"}."));
        form.Children.Add(Field("Keyword", keyword, "Type it, a space and your text in the palette. Optional."));
        form.Children.Add(Field("Open with", Row(openWith, browse), "A program (.exe) to open it in. Empty: the default app."));
        form.Children.Add(Field("Tags", tags, "Comma-separated; search them as #tag."));
        form.Children.Add(Field("Icon", Row(icon, image), "An emoji (🚀) or an image file. Empty: the site's own icon (never fetched for private domains), or the file's."));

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
            Title = isNew ? "Add quicklink" : "Edit quicklink",
            Owner = owner,
            Width = 560,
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

        void UpdateSave() => save.IsEnabled = name.Text.Trim().Length > 0 && url.Text.Trim().Length > 0;
        name.TextChanged += (_, _) => UpdateSave();
        url.TextChanged += (_, _) => UpdateSave();
        UpdateSave();

        string Tilde(string path)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return home.Length > 0 && path.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..] : path;
        }
        file.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Quicklink to a file", CheckFileExists = true };
            if (d.ShowDialog(window) != true) return;
            url.Text = Tilde(d.FileName);
            if (name.Text.Trim().Length == 0) name.Text = Path.GetFileName(d.FileName);
        };
        folder.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "Quicklink to a folder" };
            if (d.ShowDialog(window) != true) return;
            url.Text = Tilde(d.FolderName);
            if (name.Text.Trim().Length == 0) name.Text = Path.GetFileName(d.FolderName.TrimEnd('\\'));
        };
        browse.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Open with", Filter = "Programs (*.exe)|*.exe", CheckFileExists = true };
            if (d.ShowDialog(window) == true) openWith.Text = d.FileName;
        };
        image.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Icon for this quicklink", Filter = "Images (*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.ico;*.jpg;*.jpeg;*.bmp;*.gif", CheckFileExists = true };
            if (d.ShowDialog(window) == true) icon.Text = Tilde(d.FileName);
        };
        save.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => { (name.Text.Length == 0 ? name : url).Focus(); Keyboard.Focus(name.Text.Length == 0 ? name : url); };

        if (window.ShowDialog() != true) return false;
        link.Name = name.Text.Trim();
        link.Url = url.Text.Trim();
        link.Keyword = keyword.Text.Trim().ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal);
        link.OpenWith = string.IsNullOrWhiteSpace(openWith.Text) ? null : openWith.Text.Trim().Trim('"');
        link.TagsText = tags.Text;
        link.Icon = icon.Text.Trim().Trim('"');
        return true;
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

    private static FrameworkElement Row(TextBox box, params Button[] buttons)
    {
        var dock = new DockPanel();
        foreach (var b in Enumerable.Reverse(buttons))
        {
            DockPanel.SetDock(b, Dock.Right);
            dock.Children.Add(b);
        }
        dock.Children.Add(box);
        return dock;
    }
}
