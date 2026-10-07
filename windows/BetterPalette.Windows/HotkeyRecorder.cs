// What a hotkey box records (ROADMAP 5.10), from the keys pressed in it:
// - a chord: "Ctrl+Alt+V" (RegisterHotKey's), or "RightAlt+Space" when a modifier is held on the right only. The left
//   side is what hands do without thinking, so a left modifier records as either side; "LeftCtrl+K" can be typed into
//   settings.json. AltGr (left Ctrl + right Alt together) records as Ctrl+Alt, which is what Windows makes of it.
// - a double-tap: a modifier tapped twice alone, "Ctrl Ctrl"; "RightAlt RightAlt" when both taps were on the right.
// - a lone tap of a right-side modifier, "RightCtrl", once 0.4 s pass without a second tap (Expire). A lone left tap
//   records nothing: it would go off at every Ctrl you let go of.
// Taps use Native/KeyHook.cs's timings: down and up within 0.3 s, two taps within 0.4 s. Pure, so the self-test feeds it.

using System.Windows.Input;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed class HotkeyRecorder
{
    private byte held, tap, lastTap;
    private uint tapDownAt, lastTapAt;

    /// <summary>A right-side modifier tapped once, waiting to see if a second tap makes it a double-tap.</summary>
    public byte PendingTap { get; private set; }

    public void Reset() => (held, tap, lastTap, PendingTap) = ((byte)0, (byte)0, (byte)0, (byte)0);

    public static byte SideOf(Key key) => key switch
    {
        Key.LeftCtrl => HookHotkey.LCtrl, Key.RightCtrl => HookHotkey.RCtrl, Key.LeftAlt => HookHotkey.LAlt, Key.RightAlt => HookHotkey.RAlt,
        Key.LeftShift => HookHotkey.LShift, Key.RightShift => HookHotkey.RShift, Key.LWin => HookHotkey.LWin, Key.RWin => HookHotkey.RWin,
        _ => 0,
    };

    private static bool IsRight(byte side) => (side & (HookHotkey.RCtrl | HookHotkey.RAlt | HookHotkey.RShift | HookHotkey.RWin)) != 0;

    /// <summary>The modifiers held right now, as side bits (Keyboard.IsKeyDown).</summary>
    public static byte Held()
    {
        byte bits = 0;
        foreach (var key in new[] { Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt, Key.LeftShift, Key.RightShift, Key.LWin, Key.RWin })
        {
            if (Keyboard.IsKeyDown(key)) bits |= SideOf(key);
        }
        return bits;
    }

    /// <summary>A key went down at `t` (ms) with `heldNow` modifiers: a chord's text, or null (a modifier, or none held).</summary>
    public string? Down(Key key, uint t, byte heldNow)
    {
        byte side = SideOf(key);
        if (side != 0)
        {
            if ((held & side) != 0) return null; // auto-repeat
            held |= side;
            if (held == side) { tap = side; tapDownAt = t; }
            else { tap = 0; lastTap = 0; PendingTap = 0; }
            return null;
        }
        tap = 0;
        lastTap = 0;
        PendingTap = 0;
        return Chord(key, heldNow);
    }

    /// <summary>A key came up at `t`: a double-tap's text, or null.</summary>
    public string? Up(Key key, uint t)
    {
        byte side = SideOf(key);
        if (side == 0) return null;
        held &= (byte)~side;
        bool tapped = tap == side && held == 0 && unchecked(t - tapDownAt) < 300;
        tap = 0;
        if (!tapped) return null;
        if (lastTap != 0 && SameModifier(lastTap, side) && unchecked(t - lastTapAt) < 400)
        {
            byte bits = lastTap == side && IsRight(side) ? side : Both(side);
            lastTap = 0;
            PendingTap = 0;
            var name = HookHotkey.ModifierName(bits);
            return $"{name} {name}";
        }
        lastTap = side;
        lastTapAt = t;
        PendingTap = IsRight(side) ? side : (byte)0;
        return null;
    }

    /// <summary>At `t`, after a right-side tap: its lone-tap text once no second tap can come, else null.</summary>
    public string? Expire(uint t)
    {
        if (PendingTap == 0 || tap != 0 || lastTap != PendingTap || unchecked(t - lastTapAt) < 400) return null;
        var name = HookHotkey.ModifierName(PendingTap);
        Reset();
        return name;
    }

    private static byte Both(byte side) => side switch
    {
        HookHotkey.LCtrl or HookHotkey.RCtrl => HookHotkey.Ctrl,
        HookHotkey.LAlt or HookHotkey.RAlt => HookHotkey.Alt,
        HookHotkey.LShift or HookHotkey.RShift => HookHotkey.Shift,
        _ => HookHotkey.Win,
    };

    private static bool SameModifier(byte a, byte b) => Both(a) == Both(b);

    /// <summary>"Ctrl+Alt+V" or "RightAlt+Space" for `key` with these modifiers held; null without one, or for a key
    /// a hotkey can't use.</summary>
    public static string? Chord(Key key, byte heldNow)
    {
        if ((heldNow & HookHotkey.LCtrl) != 0 && (heldNow & HookHotkey.RAlt) != 0) heldNow |= HookHotkey.Ctrl | HookHotkey.Alt; // AltGr
        byte sides = 0;
        bool sided = false;
        for (int c = 0; c < 4; c++)
        {
            int b = (heldNow >> (2 * c)) & 3;
            if (b == 0) continue;
            sides |= (byte)((b == 2 ? 2 : 3) << (2 * c)); // right only keeps its side; left or both is either
            sided |= b == 2;
        }
        if (sides == 0) return null;
        uint mods = 0;
        if ((sides & HookHotkey.Ctrl) != 0) mods |= Win32.MOD_CONTROL;
        if ((sides & HookHotkey.Alt) != 0) mods |= Win32.MOD_ALT;
        if ((sides & HookHotkey.Shift) != 0) mods |= Win32.MOD_SHIFT;
        if ((sides & HookHotkey.Win) != 0) mods |= Win32.MOD_WIN;
        if (Hotkey.Parse(Hotkey.Format(mods, key)) is not { } plain) return null;
        if (!sided) return plain.Label;
        var text = HookHotkey.Format(sides, Hotkey.Format(Win32.MOD_CONTROL, key)["Ctrl+".Length..]);
        return HookHotkey.Parse(text)?.Label;
    }
}
