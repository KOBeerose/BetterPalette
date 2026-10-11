// Games in root search (Games.cs, ROADMAP 6.29). The libraries are read on the pool the first time root search gets
// two letters after the palette shows, and the list is dropped when it hides, so nothing stays resident. Per keystroke
// only the list in memory is filtered (a few hundred names at most). A game whose name starts with what's typed comes
// first (after a result whose title starts the same way, an app), others after the results; one Start Menu shortcut
// with the same name (Steam's .url shortcuts) wins over the game row.

using System.Text.Json.Serialization;
using BetterPalette.Core;

namespace BetterPalette;

public sealed partial class SettingsData
{
    /// <summary>Installed Steam and Epic games in root search (Windows only).</summary>
    [JsonPropertyName("windowsGames")] public bool Games { get; set; } = true;
}

public partial class PaletteWindow
{
    private const int GameRows = 5, GameMinLength = 2;
    private List<Game>? games;
    private bool gamesLoading;
    private int gamesGeneration;
    /// <summary>The self-test's list: used instead of the real libraries, never released.</summary>
    private List<Game>? gamesForTest;

    /// <summary>RefreshRoot's hook, before the file rows.</summary>
    private void AddGames(List<Hit> found, string trimmed)
    {
        if (!Settings.Data.Games || trimmed.Length < GameMinLength || trimmed[0] is '!' or '#' or '>' or '=' or '~') return;
        if (found.Count > 0 && (found[0].Kind is Kind.Calc or Kind.Convert || found[0].Action.Contains('\u001f'))) return;
        var list = gamesForTest ?? games;
        if (list == null) { LoadGames(); return; }
        var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int strongAt = found.Count > 0 && found[0].Title.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        int weakAt = found.FindIndex(h => h.Kind == Kind.Web || h.Kind == Kind.File || IsFallback(h));
        if (weakAt < 0) weakAt = found.Count;
        int added = 0;
        foreach (var g in list)
        {
            int match = GameMatch(g.Name, trimmed, words);
            if (match == 0 || found.Exists(h => SameName(h.Title, g.Name))) continue;
            var hit = new Hit(Kind.Command, g.Name, g.Store, Game.Prefix + g.LaunchUrl);
            if (match == 2) { found.Insert(Math.Min(strongAt++, found.Count), hit); weakAt++; }
            else found.Insert(Math.Min(weakAt++, found.Count), hit);
            if (++added == GameRows) break;
        }
    }

    /// <summary>2: the name starts with what's typed; 1: every word typed starts a word of the name; 0: no match.</summary>
    internal static int GameMatch(string name, string trimmed, string[] words)
    {
        var clean = new string(name.Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray());
        if (name.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) || clean.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)) return 2;
        var nameWords = clean.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.All(w => nameWords.Any(n => n.StartsWith(w, StringComparison.OrdinalIgnoreCase))) ? 1 : 0;
    }

    /// <summary>"Rocket League" (a shortcut) and "Rocket League®" (the store's name) are the same game.</summary>
    private static bool SameName(string a, string b) =>
        a.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).SequenceEqual(b.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));

    private void LoadGames()
    {
        if (gamesLoading || hwnd == IntPtr.Zero) return; // no window (--selftest): only the test's list
        gamesLoading = true;
        int generation = gamesGeneration;
        Task.Run(Games.Scan).ContinueWith(t =>
        {
            gamesLoading = false;
            if (generation != gamesGeneration || !shown) return; // hidden meanwhile: dropped
            games = t.IsCompletedSuccessfully ? t.Result : new();
            if (games.Count > 0 && Mode == Mode.Root && Query.Trim().Length >= GameMinLength) RefreshKeepingSelectedAction();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>HidePalette's hook: the list goes; the next session reads the libraries again (games come and go).</summary>
    private void GamesHidden()
    {
        games = null;
        gamesGeneration++;
    }

    private static bool IsGame(string action) => action.StartsWith(Game.Prefix, StringComparison.Ordinal);

    /// <summary>Open's hook: the store's own launch link (it updates and syncs as it would from its library).</summary>
    private bool OpenGame(Hit hit)
    {
        if (!IsGame(hit.Action)) return false;
        RecordChoice(hit.Action);
        Remember(hit);
        HidePalette();
        ShellOpen(hit.Action[Game.Prefix.Length..]);
        return true;
    }

    /// <summary>BaseActions' hook: Launch, and the install folder when the library said where it is.</summary>
    private List<PaletteAction>? GameActionsFor(Hit? hit)
    {
        if (hit == null || !IsGame(hit.Action)) return null;
        var url = hit.Action[Game.Prefix.Length..];
        var list = new List<PaletteAction> { new("Launch Game", "↵", () => OpenGame(hit)) };
        if ((gamesForTest ?? games)?.FirstOrDefault(g => g.LaunchUrl == url) is { InstallDir.Length: > 0 } g && Directory.Exists(g.InstallDir))
            list.Add(new("Show Install Folder", "Ctrl+↵", () => { HidePalette(); OpenFolderPath(g.InstallDir); }));
        list.Add(new("Copy Launch Link", "Ctrl+Shift+C", () => Copy(url, "Copied the launch link")));
        return list;
    }

    private static void OpenFolderPath(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Hud.Show(e.Message); }
    }

    internal void UseGamesForTest(List<Game>? list) => gamesForTest = list;
    internal bool TestGamesReleased => games == null;
    internal List<string> TestGameActions(string action) => GameActionsFor(new Hit(Kind.Command, "", "", action))?.Select(a => a.Title).ToList() ?? new();
}
