// Hotkey clashes (ROADMAP 5.10): two of BetterPalette's own global hotkeys set to the same keys, and hotkeys
// Windows refused to register because another app (or Windows itself) holds them.
//
// BetterPalette's global hotkeys are the main one (windowsHotkey), Clipboard History's (windowsClipboardHotkey,
// while clipboard history is on) and one per command (windowsCommandHotkeys: commands, quicklinks, snippets, AI
// commands, extension commands, window commands). They're compared as key codes, so "ctrl+alt+v" typed into
// settings.json clashes with "Ctrl+Alt+V".

using BetterPalette.Native;

namespace BetterPalette;

internal static class HotkeyClashes
{
    public const string MainId = "hotkey:main", ClipboardId = "hotkey:clipboard";

    /// <summary>One hotkey BetterPalette registers: whose it is (MainId, ClipboardId or a command's action), its
    /// name for messages, and the keys.</summary>
    public sealed record Entry(string Id, string Title, Hotkey Keys);

    /// <summary>What Settings shows: the keys, and what is wrong with them.</summary>
    public sealed record Problem(string Keys, string Message);

    /// <summary>Every hotkey these settings register, in the order they're registered (the first of two equal ones
    /// is the one that works). `titleOf` names a command by its action (null: the action itself is shown).</summary>
    public static List<Entry> All(SettingsData s, Func<string, string?>? titleOf = null)
    {
        var output = new List<Entry>();
        if (Hotkey.Parse(s.Hotkey) is { } main) output.Add(new(MainId, "Open BetterPalette", main));
        if (s.ClipboardHistory && Hotkey.Parse(s.ClipboardHotkey) is { } clip) output.Add(new(ClipboardId, "Clipboard History", clip));
        foreach (var (action, text) in s.CommandHotkeys.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (Hotkey.Parse(text) is { } keys) output.Add(new(action, titleOf?.Invoke(action) ?? action, keys));
        }
        return output;
    }

    private static bool Same(Hotkey a, Hotkey b) => a.Modifiers == b.Modifiers && a.VirtualKey == b.VirtualKey;

    /// <summary>The name of the command that already has these keys (other than `exceptId`), or null when they're free.</summary>
    public static string? Owner(SettingsData s, string keys, string? exceptId, Func<string, string?>? titleOf = null)
    {
        if (Hotkey.Parse(keys) is not { } wanted) return null;
        return All(s, titleOf).FirstOrDefault(e => e.Id != exceptId && Same(e.Keys, wanted))?.Title;
    }

    // ---- Refused by Windows -------------------------------------------------------------------------

    private static readonly HashSet<(uint Modifiers, uint Key)> refused = new();

    /// <summary>Raised (on the thread that registered) when a hotkey starts or stops being refused.</summary>
    public static event Action? Changed;

    /// <summary>MessageWindow.RegisterHotkey's report: Windows took the hotkey (`ok`), or said it's already registered.</summary>
    public static void Report(Hotkey keys, bool ok)
    {
        bool changed;
        lock (refused) changed = ok ? refused.Remove((keys.Modifiers, keys.VirtualKey)) : refused.Add((keys.Modifiers, keys.VirtualKey));
        if (changed) Changed?.Invoke();
    }

    public static bool IsRefused(Hotkey keys)
    {
        lock (refused) return refused.Contains((keys.Modifiers, keys.VirtualKey));
    }

    /// <summary>For the self-test.</summary>
    internal static void ForgetRefused()
    {
        lock (refused) refused.Clear();
    }

    /// <summary>Everything wrong with these settings' hotkeys: the same keys on two commands (only the first one
    /// registered works), then keys Windows refused because something else has them.</summary>
    public static List<Problem> Problems(SettingsData s, Func<string, string?>? titleOf = null)
    {
        var all = All(s, titleOf);
        var output = new List<Problem>();
        var seen = new HashSet<(uint, uint)>();
        foreach (var e in all)
        {
            if (!seen.Add((e.Keys.Modifiers, e.Keys.VirtualKey))) continue;
            var same = all.Where(o => Same(o.Keys, e.Keys)).ToList();
            if (same.Count > 1)
            {
                var others = string.Join(", ", same.Skip(1).Select(o => o.Title));
                output.Add(new(e.Keys.Label, $"{e.Keys.Label} is set for {same[0].Title} and {others}. Only {same[0].Title} gets it: give the other{(same.Count > 2 ? "s" : "")} different keys."));
            }
            else if (IsRefused(e.Keys))
            {
                output.Add(new(e.Keys.Label, $"{e.Keys.Label} ({e.Title}) is in use by another app or by Windows, so it does nothing here. Pick other keys, or free them in that app."));
            }
        }
        return output;
    }
}
