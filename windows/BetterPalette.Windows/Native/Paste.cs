// Paste into the window that was in front before the palette opened: give it the foreground
// back, then synthesize Ctrl+V with SendInput. UIPI drops the input for elevated targets.
// Also the other keys snippets type: Ctrl+C (reading the selection), Backspace and ← (keyword expansion, {cursor}).

using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BetterPalette.Native;

internal static class Paste
{
    /// <summary>Restores `target` and, after it has had a moment to take focus, sends Ctrl+V; then runs `after`.</summary>
    public static void Into(IntPtr target, Dispatcher dispatcher, Action? after = null)
    {
        Focus(target);
        var timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(60) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            SendCtrlV();
            after?.Invoke();
        };
        timer.Start();
    }

    /// <summary>Gives `target` the foreground again (restored if it was minimised).</summary>
    public static void Focus(IntPtr target)
    {
        if (target == IntPtr.Zero || !Win32.IsWindow(target)) return;
        if (Win32.IsIconic(target)) Win32.ShowWindow(target, Win32.SW_RESTORE);
        Win32.ForceForeground(target);
    }

    public static void SendCtrlV() => SendCtrl(Win32.VK_V);

    public static void SendCtrlC() => SendCtrl(Win32.VK_C);

    private static void SendCtrl(ushort key)
    {
        var inputs = new List<Win32.INPUT>();
        // Release modifiers the user may still be holding (Ctrl+1, Shift+Enter, Alt from a hotkey),
        // or the target sees Ctrl+Shift+V / Alt+V instead.
        foreach (var vk in new[] { Win32.VK_SHIFT, Win32.VK_MENU, Win32.VK_LWIN, Win32.VK_RWIN })
        {
            if ((Win32.GetAsyncKeyState(vk) & 0x8000) != 0) inputs.Add(Win32.Key(vk, up: true));
        }
        inputs.Add(Win32.Key(Win32.VK_CONTROL, up: false));
        inputs.Add(Win32.Key(key, up: false));
        inputs.Add(Win32.Key(key, up: true));
        inputs.Add(Win32.Key(Win32.VK_CONTROL, up: true));
        Win32.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Win32.INPUT>());
    }

    /// <summary>`count` presses of one key (Backspace, ←), in a single SendInput so nothing typed lands in between.</summary>
    public static void SendKey(ushort vk, int count, bool extended = false)
    {
        count = Math.Clamp(count, 0, 5000);
        if (count == 0) return;
        var inputs = new Win32.INPUT[count * 2];
        for (int i = 0; i < count; i++)
        {
            inputs[i * 2] = Win32.Key(vk, up: false, extended);
            inputs[i * 2 + 1] = Win32.Key(vk, up: true, extended);
        }
        Win32.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Win32.INPUT>());
    }
}
