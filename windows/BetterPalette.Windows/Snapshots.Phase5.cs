// --snapshot states for the Phase 5 items: file rows in root search, recent files on the empty search, a quicklink
// among the fallbacks, pinned and toned emoji, an emoji's actions. Made up in the test run's own settings; the file
// rows are a fixed list (system files that exist on any PC, for their icons), so nothing is searched.

using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] Phase5States = { "rootfiles", "recentfiles", "fallbacks", "emoji-pins", "emoji-actions", "favorites-actions" };

    private static async Task RunPhase5(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        foreach (var name in Phase5States)
        {
            if (only != null && !only.Split(',').Contains(name)) continue;
            palette.SnapshotPhase5(name);
            await Task.Delay(700);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(palette, Path.Combine(dir, $"palette-{name}.png"));
        }
    }
}

public partial class PaletteWindow
{
    internal void SnapshotPhase5(string state)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var files = new[] { "win.ini", "system.ini", @"System32\drivers\etc\hosts", "explorer.exe", "notepad.exe", "regedit.exe", "write.exe" }
            .Select(f => Path.Combine(windows, f)).Where(File.Exists).ToList();
        UseRootFilesForTest("win.ini", files, files.Take(4).ToList());
        var next = Settings.Data.Clone();
        next.FallbackCommands = null;
        next.EmojiPins = new();
        next.EmojiSkinTone = "";
        next.Favorites = new();
        switch (state)
        {
            case "rootfiles":
                Settings.Update(next);
                SnapshotState("win.ini", false);
                break;
            case "recentfiles":
                Settings.Update(next);
                SnapshotState("", false);
                break;
            case "fallbacks":
                next.FallbackCommands = new() { next.Quicklinks.FirstOrDefault(q => q.TakesArgument)?.Action ?? "web", "web", "files" };
                Settings.Update(next);
                SnapshotState("lofi beats to study", false);
                break;
            case "emoji-pins":
                next.EmojiPins = new() { "\U0001F680", "\U0001F44D", "\U0001F64F" };
                next.EmojiSkinTone = "medium";
                Settings.Update(next);
                SnapshotState("e ", false);
                break;
            case "emoji-actions":
                next.EmojiSkinTone = "medium-dark";
                Settings.Update(next);
                SnapshotState("e waving hand", true);
                break;
            case "favorites-actions":
                next.Favorites = new() { new RecentItem((int)Core.Kind.Command, "Clipboard History", "BetterPalette", "cmd:clipboard"), new RecentItem((int)Core.Kind.Command, "Search Emoji", "BetterPalette", "cmd:emoji") };
                Settings.Update(next);
                SnapshotState("", false);
                Select(hits.FindIndex(h => h.Action == "cmd:emoji"));
                OpenActions();
                break;
        }
    }
}
