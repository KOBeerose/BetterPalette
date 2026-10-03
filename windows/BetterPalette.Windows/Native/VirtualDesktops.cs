// Virtual desktops for Switch Windows: IVirtualDesktopManager, the documented shell interface (shobjidl_core.h),
// declared by hand with [ComImport] (no packages). Only "is this window on the desktop you're looking at?";
// the undocumented IVirtualDesktopManagerInternal (desktop names, switching) changes between Windows builds.
// Same declaration as PowerToys' Window Walker (.examples/powertoys/src/modules/cmdpal/ext/
// Microsoft.CmdPal.Ext.WindowWalker/Helpers/IVirtualDesktopManager.cs:14-26, CVirtualDesktopManager.cs:13-15).

using System.Runtime.InteropServices;

namespace BetterPalette.Native;

[ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IVirtualDesktopManager
{
    [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, out int onCurrentDesktop);
    [PreserveSig] int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
    [PreserveSig] int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
}

/// <summary>One COM object per enumeration (Switch Windows' background pass); free-threaded, so the thread
/// pool's MTA is fine.</summary>
internal sealed class VirtualDesktops : IDisposable
{
    [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    private class VirtualDesktopManagerClass { }

    private IVirtualDesktopManager? manager;

    public VirtualDesktops()
    {
        try { manager = (IVirtualDesktopManager)new VirtualDesktopManagerClass(); }
        catch (Exception e) when (e is COMException or InvalidCastException) { manager = null; } // Explorer not running, or Server Core
    }

    /// <summary>True on the current desktop, false on another one, null when Windows can't say.</summary>
    public bool? IsOnCurrentDesktop(IntPtr hwnd)
    {
        if (manager == null) return null;
        return manager.IsWindowOnCurrentVirtualDesktop(hwnd, out int on) == 0 ? on != 0 : null;
    }

    public void Dispose()
    {
        if (manager != null) Marshal.ReleaseComObject(manager);
        manager = null;
    }
}
