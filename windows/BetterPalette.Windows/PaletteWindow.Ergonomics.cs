// Root-search ergonomics (ROADMAP 5.22), and the hooks the other Phase 5 files share.
//
// - Disable Command (Ctrl+Shift+D, Raycast's ⇧⌘D): the command leaves root search and the empty search. Kept in the
//   Mac's disabledCommands key (any action id; Raycast extension commands already live there). Settings → Keywords &
//   Aliases → Disabled commands brings one back. On an app, Ctrl+Shift+D is Hide from Search (hiddenApps).
// - Copy Deeplink: betterpalette://run?action=… for any indexed result (DeepLinks.cs runs it).
// - Favourites order: Ctrl+Alt+↑ / Ctrl+Alt+↓ on a favourite on the empty search (Raycast's ⌘⌥↑ ⌘⌥↓).
// - Shift+Esc: back to root search from any mode, whatever Esc is set to do. Raycast's ⌘Esc; Ctrl+Esc opens the
//   Start menu on Windows and never reaches an app.
// - Alt+J / Alt+K: next / previous row. Raycast's ⌃J ⌃K; Ctrl+K is the action panel here, and Ctrl+N / Ctrl+P
//   (already there) do the same.
// - Reset Search History (cmd:reset-history): forgets the past searches ↑ recalls.

using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    // ---- Disabled commands ------------------------------------------------------------------------------

    private List<string>? disabledSource;
    private HashSet<string> disabledSet = new();

    /// <summary>disabledCommands as a set, rebuilt only when the settings object changed (not per keystroke).</summary>
    private HashSet<string> DisabledCommands()
    {
        var list = Settings.Data.DisabledCommands;
        if (!ReferenceEquals(list, disabledSource))
        {
            disabledSource = list;
            disabledSet = list.ToHashSet(StringComparer.Ordinal);
        }
        return disabledSet;
    }

    /// <summary>RefreshRoot's and GlanceHits' hook: disabled commands are never listed.</summary>
    private void RemoveDisabled(List<Hit> found)
    {
        var disabled = DisabledCommands();
        if (disabled.Count > 0) found.RemoveAll(h => disabled.Contains(h.Action));
    }

    /// <summary>Commands, system and window commands, settings pages, quicklinks and snippets can be switched off. Not
    /// apps (Hide from Search), and not Settings itself, where they're switched back on.</summary>
    private static bool CanDisable(Hit hit) =>
        hit.Kind is Kind.Command or Kind.System or Kind.Window or Kind.Setting or Kind.Quicklink or Kind.Snippet
        && hit.Action != "cmd:settings" && !hit.Action.Contains('\u001f');

    private void DisableCommand(Hit hit)
    {
        var next = Settings.Data.Clone();
        if (!next.DisabledCommands.Contains(hit.Action)) next.DisabledCommands.Add(hit.Action);
        next.Favorites.RemoveAll(f => f.Action == hit.Action);
        Settings.Update(next);
        recents.RemoveAll(r => r.Action == hit.Action);
        WriteJson(RecentsFile, recents);
        Hud.Show($"{hit.Title} is disabled (Settings → Commands & Hotkeys → Disabled commands brings it back)");
        Refresh(keepSelection: true);
    }

    internal static string DeepLinkFor(string action) => $"{DeepLinks.Scheme}://run?action={Uri.EscapeDataString(action)}";

    // ---- Hooks ------------------------------------------------------------------------------------------

    /// <summary>Actions()' hook, after every other action.</summary>
    private void AddPhase5Actions(List<PaletteAction> list)
    {
        if (Mode != Mode.Root || SelectedHit is not { } hit) return;
        if (Query.Length == 0 && Settings.Data.Favorites.FindIndex(f => f.Action == hit.Action) is >= 0 and var at)
        {
            if (at > 0) list.Add(new("Move Up in Favorites", "Ctrl+Alt+↑", () => MoveFavorite(hit.Action, -1)));
            if (at < Settings.Data.Favorites.Count - 1) list.Add(new("Move Down in Favorites", "Ctrl+Alt+↓", () => MoveFavorite(hit.Action, 1)));
        }
        if (hit.Action.Contains('\u001f') || root.Find(hit.Action) == null) return;
        list.Add(new("Copy Deeplink", "", () => Copy(DeepLinkFor(hit.Action), "Copied the deeplink")));
        // A snippet's Duplicate keeps Ctrl+Shift+D; Disable is then in Ctrl+K only.
        bool taken = list.Exists(a => a.Shortcut == "Ctrl+Shift+D");
        if (CanDisable(hit)) list.Add(new("Disable Command", taken ? "" : "Ctrl+Shift+D", () => DisableCommand(hit)));
    }

    /// <summary>Open()'s hook: the commands these files add. True when handled.</summary>
    private bool OpenPhase5(Hit hit)
    {
        switch (hit.Action)
        {
            case "cmd:reset-history":
                History.ClearQueries();
                historyCursor = null;
                HidePalette();
                Hud.Show("Search history cleared");
                return true;
            case "cmd:paste-screenshot":
                RecordChoice(hit.Action);
                Remember(hit);
                PasteLatestScreenshot();
                return true;
            default:
                return false;
        }
    }

    /// <summary>HandleKey's hook, before the mode's own keys. True when the key was used.</summary>
    private bool HandlePhase5Key(Key key, ModifierKeys mods)
    {
        if (key == Key.Escape && mods == ModifierKeys.Shift)
        {
            if (Mode != Mode.Root || Query.Length > 0) Enter(Mode.Root);
            return true;
        }
        // The chat and an extension's view keep their own navigation.
        if (Mode is Mode.Ai or Mode.ScriptOutput or Mode.Extension) return false;
        if (mods == ModifierKeys.Alt && key is Key.J or Key.K)
        {
            Move(key == Key.J ? 1 : -1);
            return true;
        }
        if (Mode != Mode.Root || SelectedHit is not { } hit) return false;
        if (mods == (ModifierKeys.Control | ModifierKeys.Alt) && key is Key.Up or Key.Down)
        {
            if (Query.Length > 0 || !Settings.Data.Favorites.Exists(f => f.Action == hit.Action)) return false;
            MoveFavorite(hit.Action, key == Key.Down ? 1 : -1);
            return true;
        }
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.D && hit.Kind == Kind.App
            && Actions().FirstOrDefault(a => a.Title == "Hide from Search") is { } hide)
        {
            hide.Run();
            return true;
        }
        return false;
    }

    // ---- Favourites order -------------------------------------------------------------------------------

    private void MoveFavorite(string action, int delta)
    {
        var next = Settings.Data.Clone();
        int from = next.Favorites.FindIndex(f => f.Action == action);
        int to = from + delta;
        if (from < 0 || to < 0 || to >= next.Favorites.Count) return;
        (next.Favorites[from], next.Favorites[to]) = (next.Favorites[to], next.Favorites[from]);
        Settings.Update(next);
        Refresh(keepSelection: true);
        int row = hits.FindIndex(h => h.Action == action);
        if (row >= 0) { Select(row); SelectionChanged(); }
    }

    // ---- Self-test --------------------------------------------------------------------------------------

    /// <summary>Selects the row with this action in the list as it is now and presses a key: whether it was handled.</summary>
    internal bool TestKeyOn(string? action, Key key, ModifierKeys mods)
    {
        Results.ItemsSource = rows;
        if (action != null)
        {
            int at = hits.FindIndex(h => h.Action == action);
            if (at < 0) return false;
            Results.SelectedIndex = at;
        }
        return HandleKey(key, mods, false);
    }

    /// <summary>The Ctrl+K list for the row with this action, as "Title [Shortcut]".</summary>
    internal List<string> TestActionsOn(string action)
    {
        Results.ItemsSource = rows;
        int at = hits.FindIndex(h => h.Action == action);
        if (at < 0) return new();
        Results.SelectedIndex = at;
        return Actions().Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{a.Shortcut}]").ToList();
    }

    /// <summary>Runs the action titled `title` (or starting with it) on the row with this action. False when there's none.</summary>
    internal bool TestRunAction(string action, string title)
    {
        Results.ItemsSource = rows;
        int at = hits.FindIndex(h => h.Action == action);
        if (at < 0) return false;
        Results.SelectedIndex = at;
        if (Actions().FirstOrDefault(a => a.Title.StartsWith(title, StringComparison.Ordinal)) is not { } found) return false;
        found.Run();
        return true;
    }

    internal string TestState => $"{Mode.Id()}|{Query}|{Results.SelectedIndex}";
    internal IReadOnlyList<Hit> TestHits => hits;

    /// <summary>Opens a mode with a query typed, as a keyword jump would.</summary>
    internal void TestEnter(Mode mode, string query)
    {
        Enter(mode);
        if (query.Length > 0) { SetQuery(query); Refresh(); }
        Results.ItemsSource = rows;
    }
}

/// <summary>The root commands the Phase 5 items add (Providers.Commands' hook).</summary>
internal static class Phase5Commands
{
    public static void Add(CoreIndex index)
    {
        index.Add(Kind.Command, "Reset Search History", "BetterPalette", "cmd:reset-history", "clear forget past searches query history recall");
        index.Add(Kind.Command, "Paste Latest Screenshot", "BetterPalette", "cmd:paste-screenshot", "screenshot newest last capture snip paste image");
    }
}
