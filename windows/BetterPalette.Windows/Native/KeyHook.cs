// Hotkeys RegisterHotKey can't express (ROADMAP 5.10), for any command's hotkey setting (windowsHotkey,
// windowsClipboardHotkey, windowsCommandHotkeys) and the Mac's doubleTap for the palette:
// - a double-tap of a modifier: "Ctrl Ctrl" (either side), "RightAlt RightAlt" (that side only);
// - a lone tap of one side's modifier: "RightCtrl" (a lone tap of either Ctrl would fire on every Ctrl you let go of);
// - a chord with a side: "RightAlt+Space", "LeftCtrl+Shift+K" (the other side's chord stays the app's).
// A tap is the modifier alone going down and up within 0.3 s with no other key or modifier in between; two taps within
// 0.4 s are a double-tap (macos/Sources/DoubleTap.swift's timings).
//
// One low-level keyboard hook (WH_KEYBOARD_LL) serves them all, installed only while at least one is set. It runs on
// its own thread with its own message loop, so a busy UI thread never delays anyone's typing. The callback looks at
// the virtual-key code, up/down and the time only: a few bit operations per key, no allocation, no text kept. It never
// blocks; it swallows only a sided chord's own key (down and up) when that chord fires, and passes everything else on.
// Injected input (our own pastes, remote tools) is ignored. AltGr's fake left Ctrl (scan code 0x21D) is ignored, so
// AltGr is the right Alt it physically is. After a swallowed chord with Alt or Win held, a dummy key (vkE8, unassigned)
// is sent so letting go of Alt doesn't open the app's menu bar and Win doesn't open Start.

using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BetterPalette.Native;

internal enum HookKind : byte { Chord, Tap, DoubleTap }

/// <summary>A hotkey the keyboard hook watches for. `Sides` holds two bits per modifier (Ctrl, Alt, Shift, Win: left
/// bit then right bit): for a chord, both bits = either side, one bit = that side only, none = not held; for a tap or a
/// double-tap, the one modifier's bits. `VirtualKey` is the chord's key (0 for taps).</summary>
internal readonly record struct HookHotkey(HookKind Kind, byte Sides, uint VirtualKey, string Label)
{
    public const byte LCtrl = 1, RCtrl = 2, LAlt = 4, RAlt = 8, LShift = 16, RShift = 32, LWin = 64, RWin = 128;
    public const byte Ctrl = LCtrl | RCtrl, Alt = LAlt | RAlt, Shift = LShift | RShift, Win = LWin | RWin;
    private static readonly string[] Names = { "Ctrl", "Alt", "Shift", "Win" };

    /// <summary>The side bit of a modifier's virtual-key code (low-level hooks report sided codes), or 0.</summary>
    public static byte SideOf(uint vk) => vk switch
    {
        0xA2 => LCtrl, 0xA3 => RCtrl, 0xA4 => LAlt, 0xA5 => RAlt, 0xA0 => LShift, 0xA1 => RShift, 0x5B => LWin, 0x5C => RWin,
        0x11 => LCtrl, 0x12 => LAlt, 0x10 => LShift, // unsided codes (some injected or remapped input): counted as left
        _ => 0,
    };

    /// <summary>"RightAlt", "Ctrl", "LeftShift" for one modifier's bits.</summary>
    public static string ModifierName(byte bits)
    {
        for (int c = 0; c < 4; c++)
        {
            int b = (bits >> (2 * c)) & 3;
            if (b != 0) return (b == 1 ? "Left" : b == 2 ? "Right" : "") + Names[c];
        }
        return "";
    }

    /// <summary>One modifier word: "ctrl"/"control", "alt", "shift", "win"/"windows", with "left"/"l" or "right"/"r"
    /// before it ("RightAlt", "rctrl"). The bits it stands for, or 0.</summary>
    private static byte Modifier(string word)
    {
        var w = word.ToLowerInvariant();
        int side = 3;
        if (w.StartsWith("left", StringComparison.Ordinal)) { side = 1; w = w[4..]; }
        else if (w.StartsWith("right", StringComparison.Ordinal)) { side = 2; w = w[5..]; }
        else if (w.Length > 1 && w[0] is 'l' or 'r' && w[1..] is "ctrl" or "alt" or "shift" or "win") { side = w[0] == 'l' ? 1 : 2; w = w[1..]; }
        int c = w switch { "ctrl" or "control" => 0, "alt" or "option" => 1, "shift" => 2, "win" or "windows" => 3, _ => -1 };
        return c < 0 ? (byte)0 : (byte)(side << (2 * c));
    }

    /// <summary>A hook hotkey from settings text: "Ctrl Ctrl", "RightAlt RightAlt", "RightCtrl", "RightAlt+Space",
    /// "LeftCtrl+Shift+K". Null for plain hotkeys ("Ctrl+Alt+V": RegisterHotKey's, see Hotkey.Parse) and nonsense.</summary>
    public static HookHotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 2 && !t.Contains('+'))
        {
            // A double-tap: the same modifier twice ("Ctrl Ctrl"; "LeftCtrl RightCtrl" is either side).
            byte a = Modifier(words[0]), b = Modifier(words[1]);
            if (a == 0 || b == 0 || Category(a) != Category(b)) return null;
            byte bits = (byte)(a | b);
            return new HookHotkey(HookKind.DoubleTap, bits, 0, $"{ModifierName(bits)} {ModifierName(bits)}");
        }
        var parts = t.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            // A lone tap: one side's modifier only.
            byte bits = Modifier(parts[0]);
            if (bits == 0 || IsEither(bits)) return null;
            return new HookHotkey(HookKind.Tap, bits, 0, ModifierName(bits));
        }
        byte sides = 0;
        bool sided = false;
        string? key = null;
        foreach (var p in parts)
        {
            byte bits = Modifier(p);
            if (bits == 0)
            {
                if (key != null) return null;
                key = p;
                continue;
            }
            if ((sides & Mask(bits)) != 0) return null; // the same modifier twice
            sides |= bits;
            sided |= !IsEither(bits);
        }
        if (!sided || key == null || sides == 0) return null; // no side: a plain hotkey
        // The key, through the plain parser ("Space", "K", "F12", "5").
        if (Hotkey.Parse("Ctrl+" + key) is not { } plain) return null;
        return new HookHotkey(HookKind.Chord, sides, plain.VirtualKey, Format(sides, plain.Label["Ctrl+".Length..]));
    }

    /// <summary>"RightCtrl+Shift+K": the modifiers in the plain order (Ctrl, Alt, Shift, Win), then the key.</summary>
    public static string Format(byte sides, string key)
    {
        var parts = new List<string>();
        for (int c = 0; c < 4; c++)
        {
            byte bits = (byte)(sides & (3 << (2 * c)));
            if (bits != 0) parts.Add(ModifierName(bits));
        }
        parts.Add(key);
        return string.Join("+", parts);
    }

    /// <summary>A plain hotkey as a chord that takes either side of each modifier (for overlap tests).</summary>
    public static HookHotkey FromPlain(Hotkey plain)
    {
        byte sides = 0;
        if ((plain.Modifiers & Win32.MOD_CONTROL) != 0) sides |= Ctrl;
        if ((plain.Modifiers & Win32.MOD_ALT) != 0) sides |= Alt;
        if ((plain.Modifiers & Win32.MOD_SHIFT) != 0) sides |= Shift;
        if ((plain.Modifiers & Win32.MOD_WIN) != 0) sides |= Win;
        return new HookHotkey(HookKind.Chord, sides, plain.VirtualKey, plain.Label);
    }

    /// <summary>The Mac's doubleTap ("control", "option", "shift") as a double-tap of either side.</summary>
    public static HookHotkey? FromMacDoubleTap(string? setting) => setting switch
    {
        "control" => new HookHotkey(HookKind.DoubleTap, Ctrl, 0, "Ctrl Ctrl"),
        "option" => new HookHotkey(HookKind.DoubleTap, Alt, 0, "Alt Alt"),
        "shift" => new HookHotkey(HookKind.DoubleTap, Shift, 0, "Shift Shift"),
        _ => null,
    };

    private static int Category(byte bits) => bits switch { <= 3 => 0, <= 15 => 1, <= 63 => 2, _ => 3 };
    private static byte Mask(byte bits) => (byte)(3 << (2 * Category(bits)));
    private static bool IsEither(byte bits) => bits == Mask(bits);

    /// <summary>Whether one key press can set off both: the same key and modifiers with a side in common (a plain
    /// hotkey takes either side), or taps of the same modifier with a side in common (a lone tap is also half of a
    /// double-tap).</summary>
    public bool Overlaps(HookHotkey other)
    {
        if (Kind == HookKind.Chord || other.Kind == HookKind.Chord)
        {
            if (Kind != other.Kind || VirtualKey != other.VirtualKey) return false;
            for (int c = 0; c < 4; c++)
            {
                int a = (Sides >> (2 * c)) & 3, b = (other.Sides >> (2 * c)) & 3;
                if ((a == 0) != (b == 0) || (a != 0 && (a & b) == 0)) return false;
            }
            return true;
        }
        return (Sides & other.Sides) != 0;
    }

    /// <summary>Whether the held modifiers (side bits) are what this chord asks for.</summary>
    public bool ChordMatches(byte held)
    {
        for (int c = 0; c < 4; c++)
        {
            int want = (Sides >> (2 * c)) & 3, have = (held >> (2 * c)) & 3;
            if (want == 3 ? have == 0 : have != want) return false;
        }
        return true;
    }

    public override string ToString() => Label;
}

/// <summary>The hook's state machine on its own, so it can be fed synthetic key events (--selftest).</summary>
internal sealed class KeyHookMatcher
{
    private byte held, tap, lastTap;
    private uint tapDownAt, lastTapAt;
    private readonly bool[] swallowedDown = new bool[256];

    /// <summary>One key event (`t` in milliseconds, the hook's tick time). Returns the index in `keys` of the hotkey it
    /// sets off, or -1; `swallow` when the key must not reach the app (a sided chord's key, down then up). While not
    /// `armed`, the modifiers are still followed but nothing fires or is swallowed.</summary>
    public int Feed(HookHotkey[] keys, uint vk, uint scanCode, bool down, uint t, out bool swallow, bool armed = true)
    {
        swallow = false;
        if (vk == 0xA2 && (scanCode & 0x200) != 0) return -1; // AltGr's fake left Ctrl
        byte side = HookHotkey.SideOf(vk);
        if (side != 0)
        {
            if (down)
            {
                if ((held & side) != 0) return -1; // auto-repeat
                held |= side;
                if (held == side) { tap = side; tapDownAt = t; }
                else { tap = 0; lastTap = 0; } // a chord of modifiers (Ctrl+Shift): not a tap
                return -1;
            }
            held &= (byte)~side;
            bool tapped = tap == side && held == 0 && unchecked(t - tapDownAt) < 300;
            tap = 0;
            return tapped && armed ? Tapped(keys, side, t) : -1;
        }
        if (vk > 255) return -1;
        if (!down)
        {
            if (swallowedDown[vk]) { swallowedDown[vk] = false; swallow = true; }
            return -1;
        }
        tap = 0;
        lastTap = 0; // another key in between: not a tap
        if (held == 0 || !armed) return -1;
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i].Kind == HookKind.Chord && keys[i].VirtualKey == vk && keys[i].ChordMatches(held))
            {
                swallowedDown[vk] = true;
                swallow = true;
                return i;
            }
        }
        return -1;
    }

    /// <summary>Alt or Win is down: a swallowed chord needs the dummy key so their release does nothing.</summary>
    public bool NeedsMask => (held & (HookHotkey.Alt | HookHotkey.Win)) != 0;

    private int Tapped(HookHotkey[] keys, byte side, uint t)
    {
        bool twice = lastTap != 0 && unchecked(t - lastTapAt) < 400;
        int fired = -1;
        for (int i = 0; i < keys.Length && fired < 0; i++)
        {
            var k = keys[i];
            if (k.Kind == HookKind.DoubleTap && twice && (k.Sides & side) != 0 && (k.Sides & lastTap) != 0) fired = i;
        }
        if (fired >= 0) { lastTap = 0; return fired; }
        lastTap = side;
        lastTapAt = t;
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i].Kind == HookKind.Tap && (keys[i].Sides & side) != 0) return i;
        }
        return -1;
    }
}

/// <summary>The low-level keyboard hook behind the hook hotkeys: on while any is set.</summary>
internal sealed class KeyHook : IDisposable
{
    /// <summary>What the hook watches: the hotkeys and, at the same index, what each does (on the UI thread).</summary>
    private sealed record Table(HookHotkey[] Keys, Action[] Fire);

    private volatile Table table = new(Array.Empty<HookHotkey>(), Array.Empty<Action>());
    private readonly KeyHookMatcher matcher = new(); // used on the hook's thread only
    private Thread? thread;
    private uint threadId;
    private IntPtr hook;
    private Win32.LowLevelKeyboardProc? proc; // kept alive: the OS holds only a raw function pointer
    private Dispatcher? ui;

    /// <summary>Nothing fires and nothing is swallowed (a remote desktop or VM in front, a hotkey being recorded).</summary>
    public volatile bool Paused;

    public bool IsRunning => thread != null;
    public int Count => table.Keys.Length;

    /// <summary>Watches for these (replacing the last set); installs the hook for the first, removes it with none. UI thread.</summary>
    public void Configure(IReadOnlyList<(HookHotkey Keys, Action Fire)> list, Dispatcher dispatcher)
    {
        ui = dispatcher;
        table = new Table(list.Select(b => b.Keys).ToArray(), list.Select(b => b.Fire).ToArray());
        if (list.Count == 0) { Stop(); return; }
        if (thread != null) return;
        var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            threadId = Win32.GetCurrentThreadId();
            proc = HookProc;
            hook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, proc, Win32.GetModuleHandle(null), 0);
            ready.Set();
            if (hook == IntPtr.Zero) return;
            // The hook is called from this thread's message loop; WM_QUIT (from Stop) ends it.
            while (Win32.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { _ = msg; }
            Win32.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        })
        { IsBackground = true, Name = "BetterPalette key hook", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
        if (hook == IntPtr.Zero) Hud.Show("Couldn't watch the keyboard for double-taps and left/right hotkeys (SetWindowsHookEx failed)");
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();
            bool down = msg is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
            bool up = msg is Win32.WM_KEYUP or Win32.WM_SYSKEYUP;
            if ((info.flags & Win32.LLKHF_INJECTED) == 0 && (down || up))
            {
                var t = table;
                int fired = matcher.Feed(t.Keys, info.vkCode, info.scanCode, down, info.time, out bool swallow, armed: !Paused);
                if (fired >= 0)
                {
                    if (swallow && matcher.NeedsMask) Win32.SendInput(2, new[] { Win32.Key(0xE8, false), Win32.Key(0xE8, true) }, Marshal.SizeOf<Win32.INPUT>());
                    ui?.BeginInvoke(t.Fire[fired]); // never do the work inside the hook
                }
                if (swallow) return 1;
            }
        }
        return Win32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private void Stop()
    {
        if (thread == null) return;
        if (threadId != 0) Win32.PostThreadMessage(threadId, Win32.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        thread.Join(TimeSpan.FromSeconds(1));
        thread = null;
        threadId = 0;
    }

    public void Dispose() => Stop();
}
