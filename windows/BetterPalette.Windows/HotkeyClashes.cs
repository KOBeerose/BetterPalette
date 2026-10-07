// Hotkey clashes (ROADMAP 5.10): two of BetterPalette's own global hotkeys set to the same keys, and hotkeys
// Windows refused to register because another app (or Windows itself) holds them.
//
// BetterPalette's global hotkeys are the main one (windowsHotkey), Clipboard History's (windowsClipboardHotkey,
// while clipboard history is on) and one per command (windowsCommandHotkeys: commands, quicklinks, snippets, AI
// commands, extension commands, window commands). They're compared as key codes, so "ctrl+alt+v" typed into
// settings.json clashes with "Ctrl+Alt+V". The keyboard hook's hotkeys (Native/KeyHook.cs: double-taps, lone taps
// and chords with a side) count too, and so does the Mac's doubleTap for the palette: "RightAlt+Space" overlaps
// "Alt+Space" (right Alt and Space set off both), "RightCtrl" overlaps "Ctrl Ctrl" (a lone tap is half a double-tap).

using BetterPalette.Native;

namespace BetterPalette;

internal static class HotkeyClashes
{
    public const string MainId = "hotkey:main", ClipboardId = "hotkey:clipboard", DoubleTapId = "hotkey:double-tap";

    /// <summary>One hotkey BetterPalette watches for: whose it is (MainId, ClipboardId, DoubleTapId or a command's
    /// action), its name for messages, the keys as the hook sees them, and RegisterHotKey's form when it has one.</summary>
    public sealed record Entry(string Id, string Title, HookHotkey Keys, Hotkey? Plain)
    {
        public string Label => Keys.Label;
    }

    /// <summary>Settings text as either kind: a plain hotkey (as a chord taking either side) or a hook hotkey.</summary>
    public static (HookHotkey Keys, Hotkey? Plain)? Parse(string? text) =>
        Hotkey.Parse(text) is { } plain ? (HookHotkey.FromPlain(plain), plain) : HookHotkey.Parse(text) is { } hook ? (hook, null) : null;

    private static Entry? Make(string id, string title, string? text) => Parse(text) is { } k ? new Entry(id, title, k.Keys, k.Plain) : null;

    /// <summary>What Settings shows: the keys, and what is wrong with them.</summary>
    public sealed record Problem(string Keys, string Message);

    /// <summary>Every hotkey these settings register, in the order they're registered (the first of two equal ones
    /// is the one that works). `titleOf` names a command by its action (null: the action itself is shown).</summary>
    public static List<Entry> All(SettingsData s, Func<string, string?>? titleOf = null)
    {
        var output = new List<Entry>();
        void Add(Entry? e) { if (e != null) output.Add(e); }
        Add(Make(MainId, "Open BetterPalette", s.Hotkey));
        if (HookHotkey.FromMacDoubleTap(s.DoubleTap) is { } tap) output.Add(new(DoubleTapId, "Open BetterPalette", tap, null));
        if (s.ClipboardHistory) Add(Make(ClipboardId, "Clipboard History", s.ClipboardHotkey));
        foreach (var (action, text) in s.CommandHotkeys.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            Add(Make(action, titleOf?.Invoke(action) ?? action, text));
        }
        return output;
    }

    /// <summary>The name of the command these keys would also set off (other than `exceptId`), or null when they're free.</summary>
    public static string? Owner(SettingsData s, string keys, string? exceptId, Func<string, string?>? titleOf = null)
    {
        if (Parse(keys) is not { } wanted) return null;
        return All(s, titleOf).FirstOrDefault(e => Command(e.Id) != Command(exceptId) && e.Keys.Overlaps(wanted.Keys))?.Title;
    }

    /// <summary>Whose hotkey it is: the main hotkey and the Mac's doubleTap both open the palette.</summary>
    private static string? Command(string? id) => id == DoubleTapId ? MainId : id;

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
        var seen = new HashSet<Entry>(ReferenceEqualityComparer.Instance);
        foreach (var e in all)
        {
            if (seen.Contains(e)) continue;
            var same = all.Where(o => !seen.Contains(o) && o.Keys.Overlaps(e.Keys)).ToList();
            seen.UnionWith(same);
            if (same.Select(o => Command(o.Id)).Distinct().Count() < 2) same = new() { e }; // one command, twice: harmless
            if (same.Count > 1 && same.All(o => o.Label == e.Label))
            {
                var others = string.Join(", ", same.Skip(1).Select(o => o.Title));
                output.Add(new(e.Label, $"{e.Label} is set for {same[0].Title} and {others}. Only {same[0].Title} gets it: give the other{(same.Count > 2 ? "s" : "")} different keys."));
            }
            else if (same.Count > 1)
            {
                var list = string.Join(", ", same.Select(o => $"{o.Label} ({o.Title})"));
                output.Add(new(e.Label, $"{list} overlap: one press sets off more than one. Give all but one of them different keys."));
            }
            else if (e.Plain is { } plain && IsRefused(plain))
            {
                output.Add(new(e.Label, $"{e.Label} ({e.Title}) is in use by another app or by Windows, so it does nothing here. Pick other keys, or free them in that app."));
            }
        }
        return output;
    }
}
