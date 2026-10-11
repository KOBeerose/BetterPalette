// Commands and root-search ergonomics (the Mac's Palette.swift): per-command hotkeys, Set Alias… (asked in
// the search field with the snippets' prompt, as on the Mac), Set Hotkey… (Settings → Keywords & Aliases), Hide from Search, the
// Keyboard Shortcuts sheet, Alt+↑/↓ section jumps and Shift+Tab (the selected title into the search).

using System.Windows;
using System.Windows.Input;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>Keys for the "Keyboard Shortcuts" sheet (keep in sync with HandleKey and windows/README.md).</summary>
    internal static readonly (string Keys, string What)[] ShortcutSheet =
    {
        ("↵", "Run the main action"), ("Ctrl+↵", "Second action"), ("Shift+↵", "Third action"), ("Ctrl+K", "All actions (type to filter)"),
        ("Ctrl+1–9", "Run a visible row (hold Ctrl to see numbers)"), ("↑ ↓ / Ctrl+P Ctrl+N", "Move the selection"),
        ("Alt+↑ Alt+↓", "Previous / next section"), ("↑ on empty search", "Recall past searches"),
        ("Tab", "Open a mode (cb, e, f…), complete a bang, or Ask AI"), ("Shift+Tab", "Put the selected title in the search"),
        ("Ctrl+Shift+F", "Add to / remove from Favorites"), ("Ctrl+P", "Pin a clipboard item"), ("Ctrl+D", "Delete a clipboard item"),
        ("Ctrl+N", "New AI chat"), ("Ctrl+,", "Settings"), ("⌫ on empty search", "Back to root search"),
        ("Esc", "Clear and leave the mode, then close"), ("Hotkey twice", "Clipboard History"), ("~\\ or C:\\", "Browse folders"),
        ("Right-click a row", "All actions"), ("Ctrl+W", "Close"),
        ("Ctrl+M", "Context menu (Open with, Send to, Properties…)"), ("Drag a row", "Drag the app or file out"), ("Drop files", "Act on the dropped files"),
        ("Shift+Esc", "Back to root search from any mode"), ("Alt+J Alt+K", "Next / previous row (also Ctrl+N Ctrl+P)"), ("Ctrl+Shift+D", "Disable the command, or hide the app"), ("Ctrl+Alt+↑ Ctrl+Alt+↓", "Reorder a favorite"),
        ("Ctrl+Y", "Quick Look: the selected file or clipboard item, large"),
        ("Ctrl+[ Ctrl+]", "Previous / next AI chat (in a chat and the AI Chat window)"), ("Ctrl+Shift+R", "Regenerate the AI answer with another model"),
        ("Ctrl+G", "Switch the AI chat's agent"), ("Ctrl+Shift+H", "Show / hide what an AI command changed"),
        ("F1 / Ctrl+Shift+/", "Open the manual"),
    };

    private void RefreshShortcuts()
    {
        var q = Query.Trim();
        var list = ShortcutSheet.Where(s => q.Length == 0 || s.What.Contains(q, StringComparison.CurrentCultureIgnoreCase) || s.Keys.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        hits = list.Select(s => new Hit(Kind.Command, s.What, "", "shortcut:" + s.Keys)).ToList();
        rows = list.Select(s => new Row { Title = s.What, Accessory = s.Keys, Glyph = "\uE765" }).ToList();
    }

    /// <summary>betterpalette://search?q=…: the palette, root search, with this query typed.</summary>
    public void ShowWithQuery(string query)
    {
        ShowPalette(Mode.Root);
        if (Mode != Mode.Root) Enter(Mode.Root);
        SearchBox.Text = query;
        SearchBox.CaretIndex = query.Length;
    }

    /// <summary>A command's own global hotkey (Settings → Keywords & Aliases): a mode opens the palette in it;
    /// anything else runs straight away, over the app in front.</summary>
    public void RunCommand(string action)
    {
        if (ModeInfo.ForCommand(action) is { } mode) { ShowPalette(mode); return; }
        if (root.Find(action) is not { } hit) { Hud.Show("That command isn't available any more"); return; }
        if (HideAppIfFront(hit)) return; // its hotkey again, while it's in front: hidden (PaletteWindow.RootOptions.cs)
        var fg = Win32.GetForegroundWindow();
        if (fg != hwnd && fg != IntPtr.Zero) { previousForeground = fg; previousAppResolved = false; }
        Open(hit);
    }

    /// <summary>Alt+↑ / Alt+↓: to the previous or next section header (the Mac's ⌥↑ ⌥↓).</summary>
    private void JumpSection(int direction)
    {
        if (rows.Count == 0) return;
        var starts = Enumerable.Range(0, rows.Count).Where(i => rows[i].Section != null).ToList();
        int current = Math.Max(0, Results.SelectedIndex);
        int target;
        if (direction > 0) target = starts.Where(i => i > current).DefaultIfEmpty(rows.Count - 1).First();
        else
        {
            int mine = starts.Where(i => i <= current).DefaultIfEmpty(0).Last();
            target = mine < current ? mine : starts.Where(i => i < current).DefaultIfEmpty(0).Last();
        }
        Select(target);
        SelectionChanged();
    }

    /// <summary>Shift+Tab: the selected row's title becomes the search (to refine it, or to type after it).</summary>
    private void TitleIntoSearch()
    {
        if (SelectedHit is not { } hit || hit.Kind is Kind.Glance or Kind.Calc or Kind.Convert) return;
        SetQuery(hit.Title);
        SearchBox.CaretIndex = Query.Length;
        Refresh();
    }

    /// <summary>Set Alias…, Set Hotkey…, Hide from Search: on root results that are in the index.</summary>
    private void AddCommandActions(List<PaletteAction> list, Hit hit)
    {
        if (root.Find(hit.Action) == null) return;
        var s = Settings.Data;
        var alias = s.Aliases.GetValueOrDefault(hit.Action);
        list.Add(new(alias == null ? "Set Alias…" : $"Change Alias ({alias})…", "", () => Ask($"Alias for {hit.Title}", alias ?? "", null, text =>
        {
            var a = text.ToLowerInvariant();
            var next = Settings.Data.Clone();
            if (a.Length == 0) next.Aliases.Remove(hit.Action); else next.Aliases[hit.Action] = a;
            Settings.Update(next);
            ApplyAliases();
            Hud.Show(a.Length == 0 ? "Alias removed" : $"Type “{a}” for {hit.Title}");
        })));
        if (alias != null) list.Add(new("Remove Alias", "", () => RemoveAliasOrHotkey(hit, alias: true))); // ROADMAP 6.24
        var hotkey = s.CommandHotkeys.GetValueOrDefault(hit.Action);
        list.Add(new(hotkey == null ? "Set Hotkey…" : $"Change Hotkey ({hotkey})…", "", () => { HidePalette(); OpenSettingsPageRequested?.Invoke("Keywords", hit.Title); }));
        if (hotkey != null) list.Add(new("Remove Hotkey", "", () => RemoveAliasOrHotkey(hit, alias: false)));
        if (hit.Kind == Kind.App)
        {
            list.Add(new("Hide from Search", "", () =>
            {
                var next = Settings.Data.Clone();
                if (!next.HiddenApps.Contains(hit.Action, StringComparer.OrdinalIgnoreCase)) next.HiddenApps.Add(hit.Action);
                Settings.Update(next);
                ReloadIndexes(_ => Refresh());
                Hud.Show($"{hit.Title} is hidden (Settings → General → Hidden apps brings it back)");
            }));
        }
    }

    /// <summary>For --selftest: Ctrl+K → Set Alias… on the first result of `query`, answered with `alias`; then
    /// the mode it went through and the first result for the alias. The alias is removed again.</summary>
    internal (string Mode, string Top) TestAliasPrompt(string query, string alias)
    {
        TestQuery(query);
        Results.ItemsSource = rows;
        Results.SelectedIndex = 0;
        var set = Actions().FirstOrDefault(a => a.Title.StartsWith("Set Alias", StringComparison.Ordinal));
        if (set == null) return ("-", "-");
        set.Run();
        var mode = Mode.Id();
        SetQuery(alias);
        Refresh();
        SubmitPrompt(hits[0]);
        var top = TestQuery(alias).FirstOrDefault()?.Title ?? "-";
        var next = Settings.Data.Clone();
        foreach (var k in next.Aliases.Where(a => a.Value == alias).Select(a => a.Key).ToList()) next.Aliases.Remove(k);
        Settings.Update(next);
        ApplyAliases();
        return (mode, top);
    }

    /// <summary>For --selftest: the shortcut sheet filtered by `query`, and where Alt+↓ lands from row 0 of a root query.</summary>
    internal (string Sheet, int Jump) TestSheetAndJump(string sheetQuery, string rootQuery)
    {
        Enter(Mode.Shortcuts);
        SetQuery(sheetQuery);
        RefreshShortcuts();
        var sheet = string.Join(" | ", hits.Select(h => h.Action[9..]));
        Enter(Mode.Root);
        SetQuery(rootQuery);
        Refresh();
        Select(0);
        JumpSection(1);
        return (sheet, Results.SelectedIndex);
    }

    /// <summary>Opens Settings on a page, with its search filled in (Set Hotkey… → the command's row).</summary>
    public event Action<string, string>? OpenSettingsPageRequested;
}
