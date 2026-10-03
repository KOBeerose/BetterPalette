// Snippet keywords typed in any app (";sig"): the Windows side of macos/Sources/Snippets.swift's SnippetExpander tap.
// A low-level keyboard hook (WH_KEYBOARD_LL) turns key presses into characters with ToUnicodeEx and feeds a tiny
// KeywordBuffer (Snippets.cs); a low-level mouse hook only notices clicks, which end the word being typed.
// Same rules as Native/DoubleTap.cs:
// - Installed only while Settings → Snippets → "Expand keywords as I type" is on (snippetExpansion is false by default).
// - Its own thread and message loop, so a busy UI thread never delays anyone's typing; Windows drops a slow hook anyway.
// - Never blocks or swallows a key (always CallNextHookEx) and ignores injected input (our own Backspaces and Ctrl+V).
// - Per key press: a few comparisons, one ToUnicodeEx (with "don't change the keyboard state", so dead keys still work
//   in the app), and a set lookup. A match is handed to the UI thread; nothing is expanded inside the hook.
// Privacy: the buffer holds at most the longest keyword plus two characters, only in memory, and nothing at all
// while BetterPalette itself, a password manager or an app from "Don't expand in" is in front.

using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BetterPalette.Native;

internal sealed class TypingHook : IDisposable
{
    /// <summary>What the hook matches against; swapped whole from the UI thread.</summary>
    private sealed record Config(KeywordTable Table, SnippetOptions Options, HashSet<string> DisabledApps);

    private volatile Config? config;
    private volatile bool clearRequested;
    /// <summary>While an expansion runs (or the palette asks for arguments): keys are ignored and the buffer stays empty.</summary>
    public volatile bool Paused;

    private Thread? thread;
    private uint threadId;
    private IntPtr keyboardHook, mouseHook;
    private Win32.LowLevelKeyboardProc? keyboardProc, mouseProc; // kept alive: the OS holds only raw function pointers
    private Dispatcher? ui;
    private Action<SnippetMatch>? onMatch;

    // Hook-thread state.
    private readonly KeywordBuffer buffer = new();
    private readonly byte[] keyState = new byte[256];
    private readonly char[] chars = new char[8];
    private IntPtr lastForeground;
    private bool appDisabled;
    private readonly uint ownPid = (uint)Environment.ProcessId;

    public bool IsRunning => thread != null;

    /// <summary>New keywords or options; the buffer starts over and the app in front is checked again.</summary>
    public void Update(KeywordTable table, SnippetOptions options, IEnumerable<string> disabledApps)
    {
        config = new Config(table, options, new HashSet<string>(disabledApps, StringComparer.OrdinalIgnoreCase));
        clearRequested = true;
    }

    /// <summary>Forget what was typed (after an expansion).</summary>
    public void Clear() => clearRequested = true;

    /// <summary>Installs the hooks; false when Windows refuses. UI thread.</summary>
    public bool Start(Dispatcher dispatcher, Action<SnippetMatch> match)
    {
        Dispose();
        ui = dispatcher;
        onMatch = match;
        var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            threadId = Win32.GetCurrentThreadId();
            keyboardProc = KeyboardProc;
            mouseProc = MouseProc;
            var module = Win32.GetModuleHandle(null);
            keyboardHook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, keyboardProc, module, 0);
            mouseHook = keyboardHook == IntPtr.Zero ? IntPtr.Zero : Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, mouseProc, module, 0);
            ready.Set();
            if (keyboardHook == IntPtr.Zero) return;
            // The hooks are called from this thread's message loop; WM_QUIT (from Dispose) ends it.
            while (Win32.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { _ = msg; }
            Win32.UnhookWindowsHookEx(keyboardHook);
            if (mouseHook != IntPtr.Zero) Win32.UnhookWindowsHookEx(mouseHook);
            keyboardHook = mouseHook = IntPtr.Zero;
        })
        { IsBackground = true, Name = "BetterPalette snippet keywords", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
        if (keyboardHook != IntPtr.Zero) return true;
        Dispose();
        return false;
    }

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && config is { } cfg)
        {
            int msg = wParam.ToInt32();
            if (msg is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN)
            {
                var info = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
                // An exception here would end the hook thread (and the app); a missed keyword is the worst it may cost.
                try { if ((info.flags & Win32.LLKHF_INJECTED) == 0) KeyDown(info, cfg); }
                catch (Exception) { buffer.Clear(); }
            }
        }
        return Win32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // Clicks move the caret, so they end the word being typed. Moves return at once.
        if (nCode >= 0 && wParam.ToInt32() is Win32.WM_LBUTTONDOWN or Win32.WM_RBUTTONDOWN or Win32.WM_MBUTTONDOWN) buffer.Clear();
        return Win32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private static bool Down(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    private void KeyDown(Win32.KBDLLHOOKSTRUCT info, Config cfg)
    {
        if (clearRequested) { clearRequested = false; buffer.Clear(); lastForeground = IntPtr.Zero; }
        if (Paused) { buffer.Clear(); return; }
        var fg = Win32.GetForegroundWindow();
        uint fgThread = Win32.GetWindowThreadProcessId(fg, out uint pid);
        if (fg != lastForeground)
        {
            // Another window: a new word, and maybe an app where keywords never expand.
            lastForeground = fg;
            buffer.Clear();
            appDisabled = pid == 0 || pid == ownPid || IsDisabled(pid, cfg);
        }
        if (appDisabled) return;

        uint vk = info.vkCode;
        if (DoubleTap.Detector.ModFor(vk) != DoubleTap.Mods.None || vk == Win32.VK_CAPITAL) return; // modifiers alone type nothing
        bool ctrl = Down(Win32.VK_CONTROL), alt = Down(Win32.VK_MENU), shift = Down(Win32.VK_SHIFT);
        bool altGr = ctrl && alt; // Ctrl+Alt is AltGr: it types @ { \ on many layouts
        if (Down(Win32.VK_LWIN) || Down(Win32.VK_RWIN) || (ctrl && !altGr) || (alt && !altGr)) { buffer.Clear(); return; }
        switch (vk)
        {
            case Win32.VK_RETURN or Win32.VK_TAB or Win32.VK_ESCAPE or Win32.VK_LEFT or Win32.VK_RIGHT or Win32.VK_UP or Win32.VK_DOWN
                or Win32.VK_HOME or Win32.VK_END or Win32.VK_PRIOR or Win32.VK_NEXT:
                buffer.Clear();
                return;
            case Win32.VK_BACK:
                buffer.Backspace();
                return;
        }
        Array.Clear(keyState);
        if (shift) keyState[Win32.VK_SHIFT] = 0x80;
        if (altGr) { keyState[Win32.VK_CONTROL] = keyState[Win32.VK_MENU] = keyState[Win32.VK_LCONTROL] = keyState[Win32.VK_RMENU] = 0x80; }
        if ((Win32.GetKeyState(Win32.VK_CAPITAL) & 1) != 0) keyState[Win32.VK_CAPITAL] = 0x01;
        int n = Win32.ToUnicodeEx(vk, info.scanCode, keyState, chars, chars.Length, Win32.TOUNICODE_NO_STATE_CHANGE, Win32.GetKeyboardLayout(fgThread));
        if (n <= 0) return; // a dead key, or a key that types nothing
        var typed = new string(chars, 0, Math.Min(n, chars.Length));
        if (typed.Any(char.IsControl)) return;
        if (buffer.Type(typed, cfg.Table, cfg.Options) is { } match && onMatch is { } fire)
        {
            ui?.BeginInvoke(fire, match); // never do the work inside the hook
        }
    }

    private static bool IsDisabled(uint pid, Config cfg)
    {
        if (cfg.DisabledApps.Count == 0) return false;
        var path = Processes.ImagePath(pid);
        return path != null && cfg.DisabledApps.Contains(Path.GetFileNameWithoutExtension(path));
    }

    public void Dispose()
    {
        if (thread == null) return;
        if (threadId != 0) Win32.PostThreadMessage(threadId, Win32.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        thread.Join(TimeSpan.FromSeconds(1));
        thread = null;
        threadId = 0;
        buffer.Clear();
    }
}
