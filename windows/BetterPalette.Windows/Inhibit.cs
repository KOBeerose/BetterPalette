// While a VM or remote desktop is in front, BetterPalette's hotkeys and double-tap step aside so the keys reach
// it (the Mac's inhibitApps). Watches the foreground with an out-of-context WinEvent hook (no polling, nothing
// injected into other processes) and reports when the "inhibited" state changes.

using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed class Inhibit : IDisposable
{
    /// <summary>Remote desktops and VMs (process names): always on the list, whatever settings.json says.</summary>
    public static readonly string[] BuiltIn =
    {
        "mstsc", "msrdc", "Windows365", "vmconnect", "vmware", "vmware-vmx", "vmplayer", "VirtualBoxVM", "Parsec", "parsecd",
        "TeamViewer", "AnyDesk", "rustdesk", "vncviewer", "tvnviewer", "wfica32", "CDViewer", "vmware-view", "Remote Desktop Manager",
    };

    private IntPtr hook;
    private Win32.WinEventProc? callback;
    private readonly Action<string?> changed;
    private string? current;

    /// <summary>`changed` gets the inhibiting process name, or null when hotkeys can come back. UI thread.</summary>
    public Inhibit(Action<string?> changed) => this.changed = changed;

    /// <summary>The process name (no .exe) that inhibits hotkeys, or null.</summary>
    public static string? Match(string process, SettingsData s) =>
        BuiltIn.Concat(s.InhibitApps.Where(a => !a.Contains('.') || a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            .Select(a => a.Replace(".exe", "", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(a => string.Equals(a, process, StringComparison.OrdinalIgnoreCase));

    public void Start()
    {
        if (hook != IntPtr.Zero) return;
        callback = (_, _, hwnd, _, _, _, _) => Update(hwnd);
        hook = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, callback, 0, 0,
            Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
        Update(Win32.GetForegroundWindow());
    }

    private void Update(IntPtr hwnd)
    {
        string? now = null;
        if (hwnd != IntPtr.Zero)
        {
            Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                now = Match(p.ProcessName, Settings.Data);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        }
        if (now == current) return;
        current = now;
        changed(now);
    }

    public bool IsActive => current != null;

    public void Dispose()
    {
        if (hook != IntPtr.Zero) Win32.UnhookWinEvent(hook);
        hook = IntPtr.Zero;
        callback = null;
    }
}
