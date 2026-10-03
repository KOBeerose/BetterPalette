// Edit… and Rename… for a clipboard item (macos/Sources/ClipboardHistory.swift's ClipEditor, Palette.swift's
// ask): small Fluent windows in the QuicklinkDialog style. Not modal: a modal window would disable the palette
// until it closes. Ctrl+↵ saves the editor (⌘↵ on the Mac), ↵ saves a name, Esc cancels either.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BetterPalette.Native;

namespace BetterPalette;

internal static class ClipDialogs
{
    private static Window? editor;

    /// <summary>The full text in an editor; Save writes it back (encrypted), then `saved` runs.</summary>
    public static void Edit(ClipItem item, Action saved)
    {
        editor?.Close();
        var box = new TextBox
        {
            Text = item.Text, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        var window = Dialog("Edit Clipboard Item", box, "Ctrl+↵ saves · Esc cancels", width: 600, height: 420, out var save);
        editor = window;
        window.Closed += (_, _) => { if (editor == window) editor = null; };
        save.Click += (_, _) =>
        {
            ClipboardHistory.Shared.UpdateText(item.Id, box.Text);
            window.Close();
            Hud.Show("Saved");
            saved();
        };
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
        };
        Present(window, box);
        box.CaretIndex = box.Text.Length;
    }

    /// <summary>Asks for a name ("" clears it); `saved` runs after it's stored.</summary>
    public static void Rename(ClipItem item, Action saved)
    {
        var box = new TextBox { Text = item.Title };
        var window = Dialog("Rename Clipboard Item", box, "A name shown instead of the content, and searchable. Empty: none.", width: 440, height: null, out var save);
        save.IsDefault = true; // ↵
        save.Click += (_, _) =>
        {
            ClipboardHistory.Shared.Rename(item.Id, box.Text);
            window.Close();
            saved();
        };
        Present(window, box);
        box.SelectAll();
    }

    private static Window Dialog(string title, TextBox box, string hint, double width, double? height, out Button save)
    {
        save = new Button { Content = "Save", MinWidth = 100 };
        save.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        var cancel = new Button { Content = "Cancel", MinWidth = 100, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };

        var heading = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var caption = new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var form = new DockPanel { Margin = new Thickness(24, 20, 24, 12) };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(caption, Dock.Bottom);
        form.Children.Add(heading);
        form.Children.Add(caption);
        form.Children.Add(box);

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
            Title = title,
            Width = width,
            ResizeMode = height == null ? ResizeMode.NoResize : ResizeMode.CanResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 14,
            Content = root,
            ThemeMode = ThemeMode.System,
            Topmost = true,
        };
        if (height is { } h) window.Height = h; else window.SizeToContent = SizeToContent.Height;
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/SettingsTheme.xaml") });
        window.SetResourceReference(Window.BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush");
        window.SourceInitialized += (_, _) => Dwm.ApplyMica(new WindowInteropHelper(window).Handle, Dwm.AppsUseDarkTheme());
        cancel.Click += (_, _) => window.Close();
        return window;
    }

    /// <summary>Shows it in front with the field focused (the palette has just hidden, so we may take the foreground).</summary>
    private static void Present(Window window, TextBox box)
    {
        window.Show();
        Win32.ForceForeground(new WindowInteropHelper(window).Handle);
        window.Activate();
        box.Focus();
        Keyboard.Focus(box);
    }
}
