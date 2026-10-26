// The Settings window's structure, the Mac's (research/settings-design.md): the sidebar in its groups ("Features"…) with
// the pages' icon tiles, back and forward (the title bar's back button, Alt+←/→, the mouse's back and forward buttons),
// the page header bound to the page shown, Commands & Hotkeys as a page of its own (the commands list, script commands
// and disabled commands, built on Keywords by older code and moved here), and the coalesced regrouping of rows.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace BetterPalette;

public partial class SettingsWindow
{
    private StackPanel PageCommands = null!;
    private readonly Stack<string> back = new();
    private readonly Stack<string> forward = new();
    private string? currentPage;
    private bool navigating;
    private bool regroupQueued;

    private void WireNavigation()
    {
        ShowNavItems();
        // "Raycast Extensions ›" on an extension's page goes back to the overview, as a breadcrumb does.
        HeaderCrumb.MouseLeftButtonUp += (_, _) => { if (PageHeader.DataContext is NavEntry { Crumb.Length: > 0 }) ShowPage("Extensions"); };
        Nav.SelectionChanged += (_, _) => { if (!navigating && Nav.SelectedItem is NavEntry p) ShowPage(p.Id); };
        BackButton.Click += (_, _) => GoBack();
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System) return;
            if (e.SystemKey == Key.Left) { GoBack(); e.Handled = true; }
            else if (e.SystemKey == Key.Right) { GoForward(); e.Handled = true; }
        };
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.XButton1) { GoBack(); e.Handled = true; }
            else if (e.ChangedButton == MouseButton.XButton2) { GoForward(); e.Handled = true; }
        };
        PageHeader.DataContext = Pages[0];
    }

    /// <summary>The sidebar's entries in their groups (again after an extension comes or goes), the page shown kept selected.</summary>
    private void ShowNavItems()
    {
        var view = new ListCollectionView(Pages.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(NavEntry.Group)));
        navigating = true;
        Nav.ItemsSource = view;
        Nav.SelectedItem = Pages.FirstOrDefault(p => p.Id == currentPage);
        navigating = false;
    }

    internal bool CanGoBack => back.Count > 0;

    internal string? CurrentPage => currentPage;

    internal void GoBack()
    {
        if (back.Count == 0 || currentPage == null) return;
        forward.Push(currentPage);
        ShowPage(back.Pop(), remember: false);
    }

    internal void GoForward()
    {
        if (forward.Count == 0 || currentPage == null) return;
        back.Push(currentPage);
        ShowPage(forward.Pop(), remember: false);
    }

    private void UpdateHistoryButtons()
    {
        BackButton.IsEnabled = back.Count > 0;
        BackButton.ToolTip = back.Count > 0 ? $"Back to {Pages.FirstOrDefault(p => p.Id == back.Peek())?.Title} (Alt+Left)" : "Back (Alt+Left)";
    }

    /// <summary>A card's description, visibility or place changed: regroup the page shown, once, before the next frame.
    /// Other pages are regrouped when they're shown.</summary>
    internal void RequestRegroup()
    {
        if (regroupQueued) return;
        regroupQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            regroupQueued = false;
            if (currentPage != null) SettingsGroups.Apply(PanelFor(currentPage));
        }, DispatcherPriority.Normal);
    }

    /// <summary>The Mac's "Commands & Hotkeys": the commands list with aliases and hotkeys first, then script commands and
    /// disabled commands. Keywords keeps the mode keywords.</summary>
    private void BuildCommandsPage()
    {
        PageCommands = new PagePanel { Tag = "Commands", Visibility = Visibility.Collapsed };
        ((Panel)PageAbout.Parent).Children.Add(PageCommands);
        int from = PageKeywords.Children.IndexOf(KeywordCards) + 1;
        var moving = PageKeywords.Children.Cast<UIElement>().Skip(from).ToList();
        foreach (var element in moving) PageKeywords.Children.Remove(element);
        // The commands list ("Aliases" and its card) leads, as the Mac's commands table does.
        int aliases = moving.FindIndex(e => e is TextBlock { Text: "Aliases" });
        if (aliases >= 0)
        {
            var list = moving.Skip(aliases).Take(2).ToList();
            moving.RemoveRange(aliases, list.Count);
            moving.InsertRange(0, list);
            if (list[0] is TextBlock header) { header.Text = "Commands"; header.Margin = new Thickness(1, 0, 0, 8); }
        }
        foreach (var element in moving) PageCommands.Children.Add(element);
    }
}
