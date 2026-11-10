// Reading the clipboard with user32 (OpenClipboard, GetClipboardData) instead of WPF's Clipboard.Get*.
//
// Since .NET 10, WPF's reads go through the OLE layer it shares with WinForms (System.Private.Windows.Core): it asks
// the copying app's own IDataObject for each format, an IStream first, and releases whatever STGMEDIUM comes back.
// An app that answers with a bad medium makes ReleaseStgMedium call through a bad pointer, and Control Flow Guard
// ends our process on the spot (FAST_FAIL_GUARD_ICALL_CHECK_FAILURE): no exception, so no catch can help. That is how
// BetterPalette died in the background, minutes or hours after the copy that did it (CrashDumps, 2026-11-08 and 09:
// ClipboardHistory.Capture → Clipboard.GetText → TryGetIStreamData → ReleaseStgMedium). The fixes upstream
// (dotnet/wpf#12003, dotnet/winforms#15237) were closed unmerged. user32 instead hands back memory the system owns,
// so no code of the copying app runs in our process, and it works from any thread.
//
// Writes still use WPF's Clipboard.SetDataObject: that data object is our own.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;

namespace BetterPalette.Native;

/// <summary>The clipboard, open for reading until disposed. Read what's needed and close it: no other app can copy
/// meanwhile. Any thread.</summary>
internal sealed class NativeClipboard : IDisposable
{
    public const uint CF_DIB = 8, CF_UNICODETEXT = 13, CF_HDROP = 15;
    public static readonly uint Html = Win32.RegisterClipboardFormat("HTML Format");
    public static readonly uint Rtf = Win32.RegisterClipboardFormat("Rich Text Format");
    public static readonly uint Png = Win32.RegisterClipboardFormat("PNG");
    public static readonly uint DropEffect = Win32.RegisterClipboardFormat("Preferred DropEffect");
    public static readonly uint Exclude = Win32.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    public static readonly uint CanInclude = Win32.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    public static readonly uint ViewerIgnore = Win32.RegisterClipboardFormat("Clipboard Viewer Ignore");

    private bool open = true;

    private NativeClipboard() { }

    /// <summary>The clipboard, or null while another app keeps it open (try again a little later).</summary>
    public static NativeClipboard? Open()
    {
        for (int i = 0; ; i++)
        {
            if (Win32.OpenClipboard(IntPtr.Zero)) return new NativeClipboard();
            if (i == 2) return null;
            Thread.Sleep(15);
        }
    }

    public void Dispose()
    {
        if (!open) return;
        open = false;
        Win32.CloseClipboard();
    }

    /// <summary>Whether a format is on the clipboard (or can be made from one that is). Needs no Open.</summary>
    public static bool Has(uint format) => Win32.IsClipboardFormatAvailable(format);

    /// <summary>Whether this copy asks clipboard managers to leave it alone (what password managers set).</summary>
    public bool IsExcluded() => Excludes(Has, Bytes);

    /// <summary>ExcludeClipboardContentFromMonitorProcessing or "Clipboard Viewer Ignore" present, or
    /// CanIncludeInClipboardHistory present and not a non-zero DWORD (unreadable counts as no).</summary>
    internal static bool Excludes(Func<uint, bool> has, Func<uint, byte[]?> bytes)
    {
        if (has(Exclude) || has(ViewerIgnore)) return true;
        if (!has(CanInclude)) return false;
        return bytes(CanInclude) is not { Length: >= 4 } dword || BinaryPrimitives.ReadUInt32LittleEndian(dword) == 0;
    }

    /// <summary>A memory format's bytes (as many as the system allocated, so text may have trailing zeros), or null.</summary>
    public byte[]? Bytes(uint format)
    {
        var h = Win32.GetClipboardData(format);
        if (h == IntPtr.Zero) return null;
        var p = Win32.GlobalLock(h);
        if (p == IntPtr.Zero) return null;
        try
        {
            ulong size = Win32.GlobalSize(h).ToUInt64();
            if (size > (ulong)Array.MaxLength) return null;
            var bytes = new byte[size];
            Marshal.Copy(p, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { Win32.GlobalUnlock(h); }
    }

    /// <summary>The text (CF_UNICODETEXT; Windows makes it from ANSI text too), or null.</summary>
    public string? Text() => Bytes(CF_UNICODETEXT) is { } b ? UpToNull(Encoding.Unicode.GetString(b, 0, b.Length & ~1)) : null;

    /// <summary>A UTF-8 text format (HTML Format, Rich Text Format), or null.</summary>
    public string? Utf8(uint format) => Bytes(format) is { } b ? DecodeUtf8(b) : null;

    /// <summary>The copied files and folders (CF_HDROP), or an empty list.</summary>
    public List<string> Files() => Bytes(CF_HDROP) is { } b ? ParseDrop(b) : new();

    /// <summary>A copied image's data: the "PNG" format (browsers and Office put one with real alpha) and, unless that
    /// is a PNG, the CF_DIB to fall back on (Windows makes one from any bitmap). Decode after closing, the DIB with DecodeDib.</summary>
    public (byte[]? Png, byte[]? Dib) Image()
    {
        var png = Bytes(Png);
        return png != null && png.AsSpan().StartsWith(PngSignature) ? (png, null) : (png, Bytes(CF_DIB));
    }

    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    internal static string DecodeUtf8(byte[] bytes) => UpToNull(Encoding.UTF8.GetString(bytes));

    private static string UpToNull(string s) => s.IndexOf('\0') is var end and >= 0 ? s[..end] : s;

    /// <summary>A CF_HDROP's paths: a DROPFILES header (offset of the list, point, non-client flag, wide flag), then
    /// null-terminated names ending with an empty one.</summary>
    internal static List<string> ParseDrop(byte[] drop)
    {
        var files = new List<string>();
        if (drop.Length < 20) return files;
        int offset = BinaryPrimitives.ReadInt32LittleEndian(drop);
        bool wide = BinaryPrimitives.ReadInt32LittleEndian(drop.AsSpan(16)) != 0;
        if (offset < 20 || offset >= drop.Length) return files;
        string names;
        if (wide) names = Encoding.Unicode.GetString(drop, offset, (drop.Length - offset) & ~1);
        else
        {
            // Old apps write the system's ANSI code page, which only the OS can decode here.
            var handle = GCHandle.Alloc(drop, GCHandleType.Pinned);
            try { names = Marshal.PtrToStringAnsi(handle.AddrOfPinnedObject() + offset, drop.Length - offset); }
            finally { handle.Free(); }
        }
        foreach (var name in names.Split('\0'))
        {
            if (name.Length == 0) break;
            files.Add(name);
        }
        return files;
    }

    /// <summary>A CF_DIB (a BITMAPINFO and its pixels, without the file header a .bmp has) as an image, or null.</summary>
    internal static BitmapSource? DecodeDib(byte[] dib)
    {
        const int BI_BITFIELDS = 3, BI_ALPHABITFIELDS = 6;
        if (dib.Length < 40) return null;
        int header = BinaryPrimitives.ReadInt32LittleEndian(dib);
        if (header < 40 || header > dib.Length) return null; // BITMAPINFOHEADER or a later version; nobody copies OS/2's
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(16));
        uint used = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(32));
        // The colour masks follow a plain BITMAPINFOHEADER (later headers hold them), then the palette.
        int masks = header != 40 ? 0 : compression == BI_BITFIELDS ? 12 : compression == BI_ALPHABITFIELDS ? 16 : 0;
        long colors = used != 0 ? used : bits is > 0 and <= 8 ? 1L << bits : 0;
        long pixels = header + masks + colors * 4;
        if (pixels >= dib.Length) return null;
        var bmp = new byte[14 + dib.Length];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), (int)(14 + pixels));
        dib.CopyTo(bmp, 14);
        try
        {
            var frame = BitmapDecoder.Create(new MemoryStream(bmp), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or OverflowException or COMException) { return null; }
    }
}
