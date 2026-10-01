// Paste into the window that was in front before the palette opened: give it the foreground
// back, then synthesize Ctrl+V with SendInput. UIPI drops the input for elevated targets.

using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BetterPalette.Native;

internal static class Paste
{
    /// <summary>Restores `target` and, after it has had a moment to take focus, sends Ctrl+V.</summary>
    public static void Into(IntPtr target, Dispatcher dispatcher)
    {
        if (target != IntPtr.Zero && Win32.IsWindow(target))
        {
            if (Win32.IsIconic(target)) Win32.ShowWindow(target, Win32.SW_RESTORE);
            Win32.ForceForeground(target);
        }
        var timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(60) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            SendCtrlV();
        };
        timer.Start();
    }

    public static void SendCtrlV()
    {
        var inputs = new List<Win32.INPUT>();
        // Release modifiers the user may still be holding (Ctrl+1, Shift+Enter, Alt from a hotkey),
        // or the target sees Ctrl+Shift+V / Alt+V instead.
        foreach (var vk in new[] { Win32.VK_SHIFT, Win32.VK_MENU, Win32.VK_LWIN, Win32.VK_RWIN })
        {
            if ((Win32.GetAsyncKeyState(vk) & 0x8000) != 0) inputs.Add(Win32.Key(vk, up: true));
        }
        inputs.Add(Win32.Key(Win32.VK_CONTROL, up: false));
        inputs.Add(Win32.Key(Win32.VK_V, up: false));
        inputs.Add(Win32.Key(Win32.VK_V, up: true));
        inputs.Add(Win32.Key(Win32.VK_CONTROL, up: true));
        Win32.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Win32.INPUT>());
    }
}
