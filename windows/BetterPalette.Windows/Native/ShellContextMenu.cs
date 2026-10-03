// Explorer's context menu for a file, folder or app (Ctrl+M, the Mac's âŒ˜M): the shell's own IContextMenu for the
// item (IShellItem â†’ BHID_SFUIObject), so Open with, Send to, Share, Properties and every shell extension are there,
// followed by the palette's Ctrl+K actions, as the Mac's menu is Finder's items then âŒ˜K's.
//
// Submenus that the shell fills as they open (Open with, Send to) need WM_INITMENUPOPUP, WM_MEASUREITEM, WM_DRAWITEM
// and WM_MENUCHAR passed to IContextMenu2/3 while the menu is up: a hook on the palette's window does that.
// The idea follows .examples/flow/Plugins/Flow.Launcher.Plugin.Explorer/Helper/ShellContextMenu.cs:489-566 (MIT); the
// code is our own, through IShellItem instead of IShellFolder and PIDLs.

using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace BetterPalette.Native;

internal static class ShellContextMenu
{
    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cch);
    }

    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cch);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cch);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd, lpVerb, lpParameters, lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon, lpTitle, lpVerbW, lpParametersW;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpDirectoryW;
        public IntPtr lpTitleW;
        public Win32.POINT ptInvoke;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out Shell.IShellItem item);

    private static readonly Guid BHID_SFUIObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
    private const uint FirstShellId = 1, LastShellId = 0x7EFF, FirstExtraId = 0x7F00;
    private const uint CMF_NORMAL = 0x0, CMF_EXPLORE = 0x4, CMF_EXTENDEDVERBS = 0x100;
    private const uint CMIC_MASK_UNICODE = 0x4000, CMIC_MASK_PTINVOKE = 0x20000000, CMIC_MASK_SHIFT_DOWN = 0x10000000, CMIC_MASK_CONTROL_DOWN = 0x40000000;
    private const int WM_INITMENUPOPUP = 0x0117, WM_DRAWITEM = 0x002B, WM_MEASUREITEM = 0x002C, WM_MENUCHAR = 0x0120;

    /// <summary>For the self-test: how many items the shell puts in the menu for `path`. Builds it, never shows or runs it.</summary>
    public static int CountItems(string path)
    {
        Shell.IShellItem? item = null;
        IContextMenu? menu = null;
        IntPtr hmenu = IntPtr.Zero;
        try
        {
            var iid = typeof(Shell.IShellItem).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
            Guid bhid = BHID_SFUIObject, menuIid = typeof(IContextMenu).GUID;
            item.BindToHandler(IntPtr.Zero, ref bhid, ref menuIid, out var pMenu);
            menu = (IContextMenu)Marshal.GetObjectForIUnknown(pMenu);
            Marshal.Release(pMenu);
            hmenu = Win32.CreatePopupMenu();
            return menu.QueryContextMenu(hmenu, 0, FirstShellId, LastShellId, CMF_NORMAL) < 0 ? -1 : DesktopNative.GetMenuItemCount(hmenu);
        }
        finally
        {
            if (hmenu != IntPtr.Zero) Win32.DestroyMenu(hmenu);
            if (menu != null) Marshal.ReleaseComObject(menu);
            if (item != null) Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>What was picked: a shell command (already run, after `beforeInvoke`), one of `extra` (its index), or nothing.</summary>
    public readonly record struct Choice(bool Shell, int Extra);

    /// <summary>Shows the menu at (x, y) in screen pixels, owned by `owner` (which must be in front). Shift adds the
    /// extended verbs, as in Explorer. UI thread.</summary>
    public static Choice? Show(IntPtr owner, string path, int x, int y, IReadOnlyList<string> extra, bool extended, Action beforeInvoke)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return null;
        Shell.IShellItem? item = null;
        IContextMenu? menu = null;
        IntPtr hmenu = IntPtr.Zero;
        HwndSource? source = null;
        HwndSourceHook? hook = null;
        try
        {
            var iid = typeof(Shell.IShellItem).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
            Guid bhid = BHID_SFUIObject, menuIid = typeof(IContextMenu).GUID;
            item.BindToHandler(IntPtr.Zero, ref bhid, ref menuIid, out var pMenu);
            menu = (IContextMenu)Marshal.GetObjectForIUnknown(pMenu);
            Marshal.Release(pMenu);
            hmenu = Win32.CreatePopupMenu();
            if (menu.QueryContextMenu(hmenu, 0, FirstShellId, LastShellId, CMF_NORMAL | CMF_EXPLORE | (extended ? CMF_EXTENDEDVERBS : 0)) < 0) return null;
            if (extra.Count > 0)
            {
                if (DesktopNative.GetMenuItemCount(hmenu) > 0) Win32.AppendMenu(hmenu, Win32.MF_SEPARATOR, UIntPtr.Zero, null);
                for (int i = 0; i < extra.Count; i++) Win32.AppendMenu(hmenu, Win32.MF_STRING, (UIntPtr)(FirstExtraId + (uint)i), extra[i]);
            }
            var menu2 = menu as IContextMenu2;
            var menu3 = menu as IContextMenu3;
            source = HwndSource.FromHwnd(owner);
            hook = (IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg is not (WM_INITMENUPOPUP or WM_DRAWITEM or WM_MEASUREITEM or WM_MENUCHAR)) return IntPtr.Zero;
                if (menu3 != null && menu3.HandleMenuMsg2((uint)msg, wParam, lParam, out var result) == 0) { handled = true; return result; }
                if (menu2 != null && msg != WM_MENUCHAR && menu2.HandleMenuMsg((uint)msg, wParam, lParam) == 0) { handled = true; }
                return IntPtr.Zero;
            };
            source?.AddHook(hook);
            uint cmd = Win32.TrackPopupMenuEx(hmenu, Win32.TPM_RETURNCMD | Win32.TPM_RIGHTBUTTON, x, y, owner, IntPtr.Zero);
            Win32.PostMessage(owner, (uint)Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero); // lets the menu close properly (KB 135788)
            if (cmd == 0) return new Choice(false, -1);
            if (cmd >= FirstExtraId) return new Choice(false, (int)(cmd - FirstExtraId));
            beforeInvoke();
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE | (extended ? CMIC_MASK_SHIFT_DOWN : 0)
                        | ((Win32.GetAsyncKeyState(Win32.VK_CONTROL) & 0x8000) != 0 ? CMIC_MASK_CONTROL_DOWN : 0),
                hwnd = owner,
                lpVerb = (IntPtr)(cmd - FirstShellId),
                lpVerbW = (IntPtr)(cmd - FirstShellId),
                lpDirectoryW = Path.GetDirectoryName(path),
                nShow = 1, // SW_SHOWNORMAL
                ptInvoke = new Win32.POINT { X = x, Y = y },
            };
            menu.InvokeCommand(ref info);
            return new Choice(true, -1);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or FileNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (hook != null) source?.RemoveHook(hook);
            if (hmenu != IntPtr.Zero) Win32.DestroyMenu(hmenu);
            if (menu != null) Marshal.ReleaseComObject(menu);
            if (item != null) Marshal.ReleaseComObject(item);
        }
    }
}
