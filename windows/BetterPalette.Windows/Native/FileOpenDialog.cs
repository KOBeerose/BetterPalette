// The common item dialog (IFileOpenDialog), declared by hand ([ComImport], no package), for Raycast's Form.FilePicker
// on Windows: files or folders (FOS_PICKFOLDERS), one or several (FOS_ALLOWMULTISELECT), hidden files on request
// (FOS_FORCESHOWHIDDEN), file-system paths only (FOS_FORCEFILESYSTEM). Windows' dialog picks files or folders, not
// both: a picker that allows both picks files (Raycast's own default is files). Must run on an STA thread (the UI one).

using System.Runtime.InteropServices;

namespace BetterPalette.Native;

internal static class FileOpenDialog
{
    [Flags]
    public enum Options : uint
    {
        PickFolders = 0x20, ForceFileSystem = 0x40, AllowMultiSelect = 0x200, PathMustExist = 0x800, FileMustExist = 0x1000,
        ForceShowHidden = 0x10000000,
    }

    /// <summary>What a picker asks for, as dialog options (pure, for the self-test).</summary>
    public static Options For(bool multiple, bool folders, bool files, bool hidden)
    {
        var o = Options.ForceFileSystem | Options.PathMustExist;
        o |= folders && !files ? Options.PickFolders : Options.FileMustExist;
        if (multiple) o |= Options.AllowMultiSelect;
        if (hidden) o |= Options.ForceShowHidden;
        return o;
    }

    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint count, IntPtr filterSpec);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(Options options);
        void GetOptions(out Options options);
        void SetDefaultFolder(Shell.IShellItem item);
        void SetFolder(Shell.IShellItem item);
        void GetFolder(out Shell.IShellItem item);
        void GetCurrentSelection(out Shell.IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out Shell.IShellItem item);
        void AddPlace(Shell.IShellItem item, int place);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        void Close(int hr);
        void SetClientGuid([In] ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr filter);
        void GetResults(out IShellItemArray items);
        void GetSelectedItems(out IShellItemArray items);
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, out IntPtr ppv);
        void GetPropertyStore(int flags, [In] ref Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList(IntPtr keyType, [In] ref Guid riid, out IntPtr ppv);
        void GetAttributes(int flags, uint mask, out uint attributes);
        void GetCount(out uint count);
        void GetItemAt(uint index, out Shell.IShellItem item);
        void EnumItems(out IntPtr enumerator);
    }

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialogCoClass { }

    private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

    /// <summary>Shows the dialog over `owner`; the chosen paths, or null if you cancelled.</summary>
    public static List<string>? Show(IntPtr owner, string title, Options options, string? folder = null)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialogCoClass();
        try
        {
            dialog.SetOptions(options);
            if (title.Length > 0) dialog.SetTitle(title);
            if (folder != null && Directory.Exists(folder))
            {
                var iid = typeof(Shell.IShellItem).GUID;
                if (SHCreateItemFromParsingName(folder, IntPtr.Zero, ref iid, out var item) == 0) dialog.SetFolder(item);
            }
            int hr = dialog.Show(owner);
            if (hr == ERROR_CANCELLED) return null;
            Marshal.ThrowExceptionForHR(hr);
            dialog.GetResults(out var results);
            results.GetCount(out uint count);
            var paths = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                results.GetItemAt(i, out var item);
                item.GetDisplayName(Shell.SIGDN.FILESYSPATH, out var p);
                try { if (Marshal.PtrToStringUni(p) is { Length: > 0 } path) paths.Add(path); }
                finally { Marshal.FreeCoTaskMem(p); }
            }
            return paths;
        }
        finally { Marshal.FinalReleaseComObject(dialog); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, [In] ref Guid riid, out Shell.IShellItem item);
}
