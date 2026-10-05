// Shell COM interop: the AppsFolder (Win32 + Store apps), .lnk targets, and shell-item icons.
// Built-in COM interop ([ComImport]); must be called on an STA thread.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterPalette.Native;

internal static class Shell
{
    public enum SIGDN : uint
    {
        NORMALDISPLAY = 0,
        PARENTRELATIVEPARSING = 0x80018001,
        DESKTOPABSOLUTEPARSING = 0x80028000,
        FILESYSPATH = 0x80058000,
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        void BindToHandler(IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(SIGDN sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IEnumShellItems
    {
        [PreserveSig] int Next(uint celt, [MarshalAs(UnmanagedType.Interface)] out IShellItem? rgelt, out uint pceltFetched);
        void Skip(uint celt);
        void Reset();
        void Clone(out IEnumShellItems ppenum);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int cx, cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, uint flags, out IntPtr phbm);
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass { }

    private static readonly Guid FOLDERID_AppsFolder = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
    private static readonly Guid BHID_EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    private static readonly Guid IID_IShellItem = typeof(IShellItem).GUID;
    private static readonly Guid IID_IEnumShellItems = typeof(IEnumShellItems).GUID;
    private static readonly Guid IID_IShellItemImageFactory = typeof(IShellItemImageFactory).GUID;

    [DllImport("shell32.dll", PreserveSig = true)]
    private static extern int SHGetKnownFolderItem([In] ref Guid rfid, uint flags, IntPtr hToken, [In] ref Guid riid, out IntPtr ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, [In] ref Guid riid, out IntPtr ppv);

    private static string? Name(IShellItem item, SIGDN kind)
    {
        try
        {
            item.GetDisplayName(kind, out IntPtr p);
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }
        catch (COMException) { return null; }
    }

    /// <summary>Every entry of shell:AppsFolder: (display name, parsing name). Store apps have an AUMID
    /// parsing name ("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"); desktop apps a path or a
    /// known-folder path.</summary>
    public static List<(string Name, string Parsing)> AppsFolder()
    {
        var output = new List<(string, string)>();
        Guid folder = FOLDERID_AppsFolder, iid = IID_IShellItem;
        if (SHGetKnownFolderItem(ref folder, 0, IntPtr.Zero, ref iid, out IntPtr pItem) != 0 || pItem == IntPtr.Zero) return output;
        var root = (IShellItem)Marshal.GetObjectForIUnknown(pItem);
        Marshal.Release(pItem);
        try
        {
            Guid bhid = BHID_EnumItems, eiid = IID_IEnumShellItems;
            root.BindToHandler(IntPtr.Zero, ref bhid, ref eiid, out IntPtr pEnum);
            var items = (IEnumShellItems)Marshal.GetObjectForIUnknown(pEnum);
            Marshal.Release(pEnum);
            try
            {
                while (items.Next(1, out IShellItem? child, out uint fetched) == 0 && fetched == 1 && child != null)
                {
                    var name = Name(child, SIGDN.NORMALDISPLAY);
                    var parsing = Name(child, SIGDN.PARENTRELATIVEPARSING);
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(parsing)) output.Add((name, parsing));
                    Marshal.ReleaseComObject(child);
                }
            }
            finally { Marshal.ReleaseComObject(items); }
        }
        catch (COMException) { }
        finally { Marshal.ReleaseComObject(root); }
        return output;
    }

    /// <summary>The target path of a .lnk ("" for advertised/Store shortcuts with no file target).</summary>
    public static string LinkTarget(string lnk) => LinkTarget(lnk, out _);

    /// <summary>The target path and the arguments the shortcut passes it ("--app-id=…", "--launch-product=…").</summary>
    public static string LinkTarget(string lnk, out string arguments)
    {
        arguments = "";
        object? link = null;
        try
        {
            link = new ShellLinkCoClass();
            ((IPersistFile)link).Load(lnk, 0); // STGM_READ
            var sb = new StringBuilder(1024);
            ((IShellLinkW)link).GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4); // SLGP_RAWPATH
            var args = new StringBuilder(2048);
            ((IShellLinkW)link).GetArguments(args, args.Capacity);
            arguments = args.ToString().Trim();
            return Environment.ExpandEnvironmentVariables(sb.ToString());
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or FileNotFoundException or ArgumentException) { return ""; }
        finally { if (link != null) Marshal.ReleaseComObject(link); }
    }

    private const uint SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    /// <summary>A shell icon for a path or "shell:AppsFolder\AUMID", as a frozen bitmap with alpha.</summary>
    public static BitmapSource? Icon(string parsingName, int px)
    {
        Guid iid = IID_IShellItemImageFactory;
        if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out IntPtr pFactory) != 0 || pFactory == IntPtr.Zero) return null;
        var factory = (IShellItemImageFactory)Marshal.GetObjectForIUnknown(pFactory);
        Marshal.Release(pFactory);
        IntPtr hbm = IntPtr.Zero;
        try
        {
            if (factory.GetImage(new SIZE { cx = px, cy = px }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hbm) != 0 || hbm == IntPtr.Zero) return null;
            return FromHBitmap(hbm);
        }
        finally
        {
            if (hbm != IntPtr.Zero) Win32.DeleteObject(hbm);
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>The thumbnail Explorer shows for a file (a picture, a PDF's first page…), else its icon. STA thread.</summary>
    public static BitmapSource? Thumbnail(string path, int px)
    {
        Guid iid = IID_IShellItemImageFactory;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out IntPtr pFactory) != 0 || pFactory == IntPtr.Zero) return null;
        var factory = (IShellItemImageFactory)Marshal.GetObjectForIUnknown(pFactory);
        Marshal.Release(pFactory);
        IntPtr hbm = IntPtr.Zero;
        try
        {
            if (factory.GetImage(new SIZE { cx = px, cy = px }, SIIGBF_BIGGERSIZEOK, out hbm) != 0 || hbm == IntPtr.Zero) return null;
            return FromHBitmap(hbm);
        }
        catch (COMException) { return null; }
        finally
        {
            if (hbm != IntPtr.Zero) Win32.DeleteObject(hbm);
            Marshal.ReleaseComObject(factory);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, ref SHFILEINFOW psfi, uint cbFileInfo, uint uFlags);

    /// <summary>Explorer's "Type" column for a file ("PDF Document", "Text Document").</summary>
    public static string? TypeName(string path)
    {
        const uint SHGFI_TYPENAME = 0x400;
        var info = new SHFILEINFOW();
        return SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFOW>(), SHGFI_TYPENAME) != IntPtr.Zero && !string.IsNullOrEmpty(info.szTypeName) ? info.szTypeName : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OPENASINFO
    {
        public string pcszFile;
        public string? pcszClass;
        public uint oaifInFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHOpenWithDialog(IntPtr hwndParent, ref OPENASINFO poainfo);

    /// <summary>Windows' own "How do you want to open this file?" dialog, which then opens it.</summary>
    public static void OpenWith(string path)
    {
        const uint OAIF_ALLOW_REGISTRATION = 0x1, OAIF_EXEC = 0x4;
        var info = new OPENASINFO { pcszFile = path, oaifInFlags = OAIF_ALLOW_REGISTRATION | OAIF_EXEC };
        SHOpenWithDialog(IntPtr.Zero, ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO32
    {
        public Win32.BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFO32 info, uint usage);

    /// <summary>Copies a 32-bpp DIB section keeping its (premultiplied) alpha, which
    /// Imaging.CreateBitmapSourceFromHBitmap drops. GetDIBits writes the rows top-down whichever way the section
    /// holds them: icons come bottom-up, pictures' thumbnails top-down, and BITMAP's height doesn't say which.</summary>
    private static BitmapSource? FromHBitmap(IntPtr hbm)
    {
        if (Win32.GetObject(hbm, Marshal.SizeOf<Win32.BITMAP>(), out var bm) == 0 || bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) return null;
        int w = bm.bmWidth, h = Math.Abs(bm.bmHeight), stride = w * 4;
        var pixels = new byte[stride * h];
        var info = new BITMAPINFO32 { bmiHeader = new Win32.BITMAPINFOHEADER { biSize = Marshal.SizeOf<Win32.BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 } };
        var dc = Win32.GetDC(IntPtr.Zero);
        try { if (GetDIBits(dc, hbm, 0, (uint)h, pixels, ref info, 0) != h) return null; }
        finally { Win32.ReleaseDC(IntPtr.Zero, dc); }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    public static ImageSource? FromIcoFile(string path, int px)
    {
        try
        {
            var decoder = new IconBitmapDecoder(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - px)).First();
            frame.Freeze();
            return frame;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException) { return null; }
    }

}
