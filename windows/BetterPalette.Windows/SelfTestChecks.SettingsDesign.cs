// Self-test for the Settings window's structure and look (research/settings-design.md, ROADMAP 6.34): the pages and
// sidebar groups from shared/settings-pages.json, back and forward, the page header, rows grouped with long
// descriptions moved to the group's footnote, "Find a setting" on rows, Snippets' list and editor (add, edit, delete),
// the light and dark themes, and how long the window takes to open. Windows are shown off-screen, never activated.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void SettingsDesignChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        SettingsWindow Make() => new(() => palette.IndexSummary, () => palette.CommandCatalog);

        Check("settings design: pages and sidebar groups from the shared file", () =>
        {
            var pages = SettingsPages.Windows;
            var order = string.Join(",", pages.Select(p => p.Id));
            if (order != "General,Palette,Commands,Keywords,Import,Privacy,About,Ai,Clipboard,Snippets,Quicklinks,Windows,Extensions") return "order " + order;
            if (pages.First(p => p.Id == "Ai").Group != "Features" || pages[0].Group != "") return "groups";
            if (pages.First(p => p.Id == "Commands").Title != "Commands & Hotkeys" || pages.First(p => p.Id == "Privacy").Title != "Privacy") return "titles (and the windows override)";
            if (pages.Any(p => p.Subtitle.Length == 0 || p.Glyph.Length != 1 || p.Tile is not LinearGradientBrush { IsFrozen: true })) return "a page without its subtitle, glyph or tile";
            return null;
        });

        Check("settings design: navigation, back and forward, the header", () =>
        {
            var w = Make();
            try
            {
                var view = (System.ComponentModel.ICollectionView)w.Nav.ItemsSource;
                var groups = view.Groups.Cast<CollectionViewGroup>().Select(g => (string)g.Name).ToList();
                if (string.Join("|", groups) != "|Features") return "sidebar groups " + string.Join("|", groups);
                w.ShowPage("General");
                w.ShowPage("Snippets");
                w.ShowPage("Commands");
                if (!w.CanGoBack || w.CurrentPage != "Commands") return "history";
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); // bindings
                if (((NavEntry)w.PageHeader.DataContext).Title != "Commands & Hotkeys" || w.HeaderTitle.Text != "Commands & Hotkeys") return "header " + w.HeaderTitle.Text;
                if (w.HeaderSubtitle.Text != SettingsPages.Windows.First(p => p.Id == "Commands").Subtitle) return "subtitle";
                w.GoBack();
                if (w.CurrentPage != "Snippets" || ((NavEntry)w.Nav.SelectedItem).Id != "Snippets") return "back → " + w.CurrentPage;
                w.GoForward();
                if (w.CurrentPage != "Commands") return "forward → " + w.CurrentPage;
                // The commands list moved to Commands & Hotkeys; Set Hotkey… from the palette (still "Keywords") lands there.
                w.ShowPage("Keywords", "Notepad");
                if (w.CurrentPage != "Commands" || w.AliasFilter.Text != "Notepad") return "Set Hotkey… → " + w.CurrentPage;
                var keywords = w.AllCards().Where(c => c.Page.Id == "Keywords").Select(c => c.Card.Header).ToList();
                if (keywords.Contains("Aliases and hotkeys") || !keywords.Contains("Clipboard History")) return "Keywords page: " + string.Join(", ", keywords);
                if (!w.AllCards().Any(c => c.Page.Id == "Commands" && c.Card.Header == "Aliases and hotkeys")) return "no commands list on Commands";
                return null;
            }
            finally { w.Close(); }
        });

        Check("settings design: grouped rows, footnotes, search finds rows", () =>
        {
            var w = Make();
            try
            {
                w.ShowPage("General");
                var cards = w.AllCards().Where(c => c.Page.Id == "General").Select(c => c.Card).ToList();
                var open = cards.First(c => c.Header == "Open BetterPalette");
                var tap = cards.First(c => c.Header == "Double-tap to open");
                var login = cards.First(c => c.Header == "Launch at login");
                if (open.Position != CardPosition.First || tap.Position != CardPosition.Last) return $"Hotkeys group: {open.Position}, {tap.Position}";
                // Longer than a sentence: under the group, labelled; one sentence stays on its row.
                if (!open.DescriptionInFootnote || login.DescriptionInFootnote) return "footnote rule";
                if (tap.Footnote is not StackPanel { Children.Count: 2 } || open.Footnote != null) return "footnote placement";
                if (!SettingsGroups.IsShort("Start BetterPalette when you sign in to Windows.") || SettingsGroups.IsShort("One. Two.")) return "IsShort";
                // A description that changes regroups the page: short again, back on its row.
                open.Description = "Click the box and press a shortcut.";
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                if (open.DescriptionInFootnote || tap.Footnote is not StackPanel { Children.Count: 1 }) return "regroup after a change";
                foreach (var (query, header) in new[] { ("double tap", "Double-tap to open"), ("tray", "Show the tray icon"), ("alias", "Aliases and hotkeys"), ("placeholder", "Snippets") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                return null;
            }
            finally { w.Close(); }
        });

        Check("settings design: snippets list and editor (add, edit, delete)", () =>
        {
            var before = SnippetStore.Shared.All.ToList();
            var w = Make();
            try
            {
                w.ShowPage("Snippets");
                if (w.SnippetRowCount != before.Count || w.SelectedSnippet != before.OrderByDescending(x => x.Pinned).FirstOrDefault()?.Id) return "first selected";
                var id = w.NewSnippet();
                if (SnippetStore.Shared.Find(id)?.Name != "New Snippet" || w.SelectedSnippet != id || w.SnippetRowCount != before.Count + 1) return "add";
                w.TestEditSnippet(name: "Greeting", keyword: ";hi", text: "Hello {argument name=\"who\" default=\"you\"}\r\nBye");
                var s = SnippetStore.Shared.Find(id);
                if (s is not { Name: "Greeting", Keyword: ";hi", Text: "Hello {argument name=\"who\" default=\"you\"}\nBye" }) return $"edit → {s?.Name}/{s?.Keyword}/{s?.Text}";
                if (w.SnippetPreviewText != "Hello you\nBye") return "preview " + w.SnippetPreviewText;
                // An emptied name keeps the one it had; the list shows the new one.
                w.TestEditSnippet(name: " ");
                if (SnippetStore.Shared.Find(id)?.Name != "Greeting") return "empty name";
                w.SnippetFilter.Text = "greet";
                if (w.SnippetRowCount != 1 || w.SelectedSnippet != id) return "filter";
                w.SnippetFilter.Text = "";
                w.DuplicateSnippet(id);
                var copy = SnippetStore.Shared.All.FirstOrDefault(x => x.Name == "Greeting copy");
                if (copy == null || w.SelectedSnippet != copy.Id || copy.Keyword != "") return "duplicate";
                string? asked = null;
                w.SnippetDeleteConfirmation = name => { asked = name; return true; };
                w.DeleteSnippet(copy.Id);
                w.DeleteSnippet(id);
                if (asked != "Greeting" || SnippetStore.Shared.All.Count != before.Count || SnippetStore.Shared.Find(id) != null) return "delete";
                return w.SnippetRowCount == before.Count ? null : $"{w.SnippetRowCount} rows after deleting";
            }
            finally { w.Close(); SnippetStore.Shared.Set(before); }
        });

        Check("settings design: quicklinks list and editor (add, edit, delete)", () =>
        {
            var before = Settings.Data.Quicklinks.Select(q => q.Clone()).ToList();
            var w = Make();
            try
            {
                w.ShowPage("Quicklinks");
                if (w.QuicklinkRowCount != before.Count || w.SelectedQuicklink != before.FirstOrDefault()?.Id) return "first selected";
                var id = w.NewQuicklink();
                if (Settings.Data.Quicklinks.FirstOrDefault(q => q.Id == id) is not { Name: "New Quicklink" } || w.SelectedQuicklink != id) return "add";
                w.TestEditQuicklink(name: "Design Docs", url: "https://example.org/search?q={argument}", keyword: "Dd X");
                if (Settings.Data.Quicklinks.FirstOrDefault(q => q.Id == id) is not { Name: "Design Docs", Keyword: "ddx", Url: "https://example.org/search?q={argument}" }) return "edit";
                // A link being typed without a target isn't saved yet, and stays in the list.
                w.TestEditQuicklink(url: "");
                if (Settings.Data.Quicklinks.Any(q => q.Id == id) || w.QuicklinkRowCount != before.Count + 1) return "empty link";
                w.TestEditQuicklink(url: "https://example.org");
                w.DuplicateQuicklink(id);
                if (Settings.Data.Quicklinks.FirstOrDefault(q => q.Name == "Design Docs copy") is not { Keyword: "" } copy || w.SelectedQuicklink != copy.Id) return "duplicate";
                w.QuicklinkDeleteConfirmation = _ => true;
                w.DeleteQuicklink(copy.Id);
                w.DeleteQuicklink(id);
                return Settings.Data.Quicklinks.Count == before.Count && w.QuicklinkRowCount == before.Count ? null : "delete";
            }
            finally
            {
                w.Close();
                var restore = Settings.Data.Clone();
                restore.Quicklinks = before;
                Settings.Update(restore);
            }
        });

        Check("settings design: light and dark, opened in ≤ 300 ms warm", () =>
        {
            string? problem = null;
            var colours = new List<Color>();
            var times = new List<double>();
            foreach (var theme in new[] { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Dark })
            {
                var sw = Stopwatch.StartNew();
                var w = Make();
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Left = -20000; w.Top = -20000; w.ShowActivated = false; w.ShowInTaskbar = false;
                w.ThemeMode = theme;
                w.Show();
                w.UpdateLayout();
                times.Add(sw.Elapsed.TotalMilliseconds);
                try
                {
                    if (w.TryFindResource("CardBackgroundFillColorDefaultBrush") is SolidColorBrush card) colours.Add(card.Color);
                    else problem ??= "no card brush";
                    if (w.TitleIcon.Source is not { Width: > 0 }) problem ??= "title bar icon";
                }
                finally { w.Close(); }
            }
            if (problem != null) return problem;
            if (colours.Count != 3 || colours[0] == colours[1] || colours[1] != colours[2]) return "the theme's card colour didn't follow light / dark";
            return times[2] <= 300 ? null : $"opened in {times[2]:F0} ms warm (cold {times[0]:F0} ms)";
        });
    }
}
