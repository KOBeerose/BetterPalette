// --selftest checks for Settings' page per installed extension (SettingsWindow.ExtensionPages.cs, ROADMAP 6.34), run
// with the extension checks (Extensions/ExtensionChecks.cs) while the fixture extension is installed:
//   - the sidebar's "Extensions" group lists it with its icon, and its page isn't built until it's shown
//   - the page: header with the breadcrumb, Enable, Preferences, Commands (alias, hotkey, on/off), What it can do, About
//   - turning a command off on its page shows on the overview's row, and the overview's switch on the page
//   - "Find a setting" on one of its commands opens its page; an alias typed on the page is saved

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using BetterPalette.Extensions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    internal static void ExtensionSettingsPages(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("settings window: a page per installed extension (sidebar, built when shown, commands, preferences, about)", () =>
        {
            var before = Settings.Data.Clone();
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var view = (System.ComponentModel.ICollectionView)w.Nav.ItemsSource;
                var groups = view.Groups.Cast<CollectionViewGroup>().Select(g => (string)g.Name).ToList();
                if (string.Join("|", groups) != "|Features|Extensions") return "sidebar groups " + string.Join("|", groups);
                var entry = view.Cast<NavEntry>().FirstOrDefault(p => p.Id == "ext:bp-fixture");
                if (entry is not { Title: "BP Fixture", Group: "Extensions", Crumb: "Raycast Extensions", Picture: not null }) return "sidebar entry " + entry?.Title;
                if (w.BuiltExtensionPages != 0) return "an extension's page was built on opening";
                // "Find a setting" on a command's name lands on the overview's row, which opens the page.
                var hit = w.Search("Fixture Grid").FirstOrDefault();
                if (hit?.Header != "BP Fixture" || !hit.Card.IsClickEnabled) return "search → " + hit?.Header;
                w.ShowPage("General");
                hit.Card.PerformClick();
                if (w.CurrentPage != "ext:bp-fixture" || w.BuiltExtensionPages != 1) return $"the row opened {w.CurrentPage}";
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                if (w.HeaderTitle.Text != "BP Fixture" || w.HeaderCrumb.Visibility != Visibility.Visible) return "header " + w.HeaderTitle.Text;
                var cards = w.ExtensionPageCards("bp-fixture");
                var headers = cards.Select(c => c.Header).ToList();
                foreach (var want in new[] { "Enable BP Fixture", "Greeting", "API Token", "Fixture List", "Fixture Menu", "Nothing notable found", "Author", "Updates", "Folder", "Uninstall" })
                    if (!headers.Contains(want)) return $"no “{want}” row (has {string.Join(", ", headers)})";
                var list = cards.First(c => c.Header == "Fixture List");
                // Turned off on its page: in the settings, and on the overview's row.
                var box = LogicalDescendants<CheckBox>(list).Last();
                box.IsChecked = false;
                box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                if (!Settings.Data.DisabledCommands.Contains("ext:bp-fixture/list")) return "a command's checkbox didn't turn it off";
                var overview = w.AllCards().First(c => c.Page.Id == "Extensions" && c.Card.Header == "BP Fixture").Card;
                if (!LogicalDescendants<TextBlock>(overview).Any(t => t.Text == "12 of 13 on")) return "the overview's row didn't follow";
                if (cards.First(c => c.Header == "Enable BP Fixture").Description as string != "12 of its 13 commands are in search.") return "the Enable row didn't follow";
                // An alias typed on the page.
                var alias = LogicalDescendants<TextBox>(list).First();
                alias.Text = "fxl";
                alias.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
                alias.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                if (Settings.Data.Aliases.GetValueOrDefault("ext:bp-fixture/list") != "fxl") return "alias not saved";
                // The overview's switch turns them all back on, and the page shows it.
                var all = LogicalDescendants<CheckBox>(overview).Last();
                all.IsChecked = true;
                all.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                if (Settings.Data.DisabledCommands.Any(a => a.StartsWith("ext:bp-fixture/", StringComparison.Ordinal)) || box.IsChecked != true) return "the overview's switch";
                // A command's own preferences open under a chevron (none in the fixture: its preferences are the extension's).
                return null;
            }
            finally
            {
                w.Close();
                var restore = Settings.Data.Clone();
                restore.DisabledCommands = before.DisabledCommands;
                restore.Aliases = before.Aliases;
                Settings.Update(restore);
                ExtensionRegistry.NotifyChanged();
            }
        });
    }

    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T t) yield return t;
            foreach (var d in LogicalDescendants<T>(child)) yield return d;
        }
    }
}
