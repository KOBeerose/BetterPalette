// Auto Quit extras (ROADMAP 6.20, Windows first):
//   - a default duration for new rules (windowsAutoQuitDefaultMinutes: Ctrl+K on an app, Settings' Add App…);
//   - a pause (windowsAutoQuitPauseForMedia, on): an app playing sound isn't closed, and while any app is using the
//     microphone (a call, a recording) nothing is (Native/AudioSessions.cs and Native/AudioActivity.cs, read only, and only when an app is due);
//   - never File Explorer (nor the rest of the shell) or BetterPalette: such a rule is ignored and never offered.

namespace BetterPalette;

internal sealed partial class AutoQuit
{
    /// <summary>Apps Auto Quit never closes: Explorer and the shell, and BetterPalette itself.</summary>
    public static bool Never(string exePath) =>
        AppWindows.IsShell(Path.GetFileNameWithoutExtension(exePath))
        || Environment.ProcessPath is { } me && string.Equals(Path.GetFullPath(exePath), Path.GetFullPath(me), StringComparison.OrdinalIgnoreCase)
        || Path.GetFileNameWithoutExtension(exePath).Equals("BetterPalette", StringComparison.OrdinalIgnoreCase);

    /// <summary>Of the apps due, the ones kept open by the pause: all of them while `micUsers` apps are on the
    /// microphone, else those with a process playing sound.</summary>
    public static HashSet<string> Paused(IEnumerable<(string Path, IEnumerable<uint> Pids)> due, IReadOnlySet<uint> playing, int micUsers)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, pids) in due)
            if (micUsers > 0 || pids.Any(playing.Contains)) keep.Add(path);
        return keep;
    }

    /// <summary>"30 min", "1 h": the default duration's label, for the Ctrl+K action.</summary>
    public static string Label(double minutes) => minutes >= 60 && minutes % 60 == 0 ? $"{minutes / 60:0} Hour{(minutes == 60 ? "" : "s")}" : $"{minutes:0} Minutes";
}
