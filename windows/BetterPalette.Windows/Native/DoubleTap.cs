// Double-tap a modifier (Ctrl Ctrl, Alt Alt, Shift Shift) to open the palette: port of
// macos/Sources/DoubleTap.swift. A tap is the modifier alone going down and up within 0.3 s with no other
// key or modifier in between; two taps within 0.4 s fire.
//
// Windows has no "modifier changed" event for other apps' input, so this uses a low-level keyboard hook
// (WH_KEYBOARD_LL). Kept cheap and safe:
// - Installed only while Settings → General → Double-tap is on (doubleTap is "" by default).
// - It runs on its own thread with its own message loop, so a busy UI thread (or a GC on it) never delays
//   anyone's typing; Windows drops a hook that is slow anyway (LowLevelHooksTimeout).
// - The callback looks at the virtual-key code and up/down only, keeps no text, never blocks or swallows
//   a key (always CallNextHookEx), and ignores injected input (our own Ctrl+V paste, remote tools).
// Alt Alt also toggles the focused app's menu bar (Windows does that on a lone Alt); Ctrl Ctrl is the
// quietest choice.

using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BetterPalette.Native;

internal sealed class DoubleTap : IDisposable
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

    private Thread? thread;
    private uint threadId;
    private IntPtr hook;
    private Win32.LowLevelKeyboardProc? proc; // kept alive: the OS holds only a raw function pointer
    private Detector? detector;
    private Dispatcher? ui;
    private Action? onFire;

    public bool IsRunning => thread != null;

    /// <summary>Installs the hook for `key` (or removes it for None). UI thread.</summary>
    public void Configure(Mods key, Dispatcher dispatcher, Action fire)
    {
        Dispose();
        if (key == Mods.None) return;
        ui = dispatcher;
        onFire = fire;
        detector = new Detector(key);
        var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            threadId = Win32.GetCurrentThreadId();
            proc = HookProc;
            hook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, proc, Win32.GetModuleHandle(null), 0);
            ready.Set();
            if (hook == IntPtr.Zero) return;
            // The hook is called from this thread's message loop; WM_QUIT (from Dispose) ends it.
            while (Win32.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { _ = msg; }
            Win32.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        })
        { IsBackground = true, Name = "BetterPalette double-tap", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
        if (hook == IntPtr.Zero) Hud.Show("Couldn't watch for the double-tap (SetWindowsHookEx failed)");
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var d = detector; // Dispose may clear it from the UI thread
        if (nCode >= 0 && d != null)
        {
            var info = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();
            bool down = msg is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
            bool up = msg is Win32.WM_KEYUP or Win32.WM_SYSKEYUP;
            if ((info.flags & Win32.LLKHF_INJECTED) == 0 && (down || up) && d.Feed(info.vkCode, down, info.time))
            {
                var fire = onFire;
                if (fire != null) ui?.BeginInvoke(fire); // never do the work inside the hook
            }
        }
        return Win32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (thread == null) return;
        if (threadId != 0) Win32.PostThreadMessage(threadId, Win32.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        thread.Join(TimeSpan.FromSeconds(1));
        thread = null;
        threadId = 0;
        detector = null;
    }
}
