// Double-tap a modifier (Ctrl Ctrl, Alt Alt, Shift Shift) to open the palette: port of
// macos/Sources/DoubleTap.swift. A tap is the modifier alone going down and up within 0.3 s with no other
// key or modifier in between; two taps within 0.4 s fire.
//
// The setting (doubleTap, the Mac's key) and this detector stay; the watching is Native/KeyHook.cs's low-level
// keyboard hook, which also serves per-command double-taps and left/right hotkeys (ROADMAP 5.10), with the same
// timings. Alt Alt also toggles the focused app's menu bar (Windows does that on a lone Alt); Ctrl Ctrl is the
// quietest choice.

namespace BetterPalette.Native;

internal static class DoubleTap
{
    [Flags]
    public enum Mods { None = 0, Control = 1, Alt = 2, Shift = 4, Win = 8 }

    /// <summary>"control" | "option" (the Mac's ⌥ is Alt here) | "shift"; anything else ("", "command") is off.</summary>
    public static Mods Parse(string? setting) => setting switch
    {
        "control" => Mods.Control,
        "option" => Mods.Alt,
        "shift" => Mods.Shift,
        _ => Mods.None,
    };

    /// <summary>The detector on its own, so it can be tested with synthetic timings (--selftest).</summary>
    public sealed class Detector
    {
        private readonly Mods key;
        private Mods held;
        private uint? downAt, lastTapAt;

        public Detector(Mods key) { this.key = key; }

        /// <summary>The modifier a virtual-key code is (left/right variants included), or None for any other key.</summary>
        public static Mods ModFor(uint vk) => vk switch
        {
            0x10 or 0xA0 or 0xA1 => Mods.Shift,   // VK_SHIFT, VK_LSHIFT, VK_RSHIFT
            0x11 or 0xA2 or 0xA3 => Mods.Control, // VK_CONTROL, VK_LCONTROL, VK_RCONTROL
            0x12 or 0xA4 or 0xA5 => Mods.Alt,     // VK_MENU, VK_LMENU, VK_RMENU
            0x5B or 0x5C => Mods.Win,             // VK_LWIN, VK_RWIN
            _ => Mods.None,
        };

        /// <summary>Feed every key event (`t` in milliseconds, the hook's tick time); true on the second tap.</summary>
        public bool Feed(uint vk, bool down, uint t)
        {
            var mod = ModFor(vk);
            if (mod == Mods.None)
            {
                if (down) { downAt = null; lastTapAt = null; } // another key in between: not a tap
                return false;
            }
            held = down ? held | mod : held & ~mod;
            if (held != Mods.None && held != key) { downAt = null; lastTapAt = null; return false; } // a chord (Ctrl+Shift, AltGr)
            if (held == key)
            {
                if (down && downAt == null) downAt = t; // auto-repeat downs keep the first time
                return false;
            }
            // Released: everything is up again.
            if (mod != key || downAt is not { } d || unchecked(t - d) >= 300) { downAt = null; return false; }
            downAt = null;
            if (lastTapAt is { } last && unchecked(t - last) < 400) { lastTapAt = null; return true; }
            lastTapAt = t;
            return false;
        }
    }
}
