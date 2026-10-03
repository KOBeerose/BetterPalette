// Screen awareness for Ask AI (macos/Sources/ImageText.swift's captureWindow, captureScreen and png): the window
// you were in, or the whole screen it's on, as a PNG for the next question. An area goes through the Snipping
// Tool (ScreenText.CaptureArea), so BetterPalette never sees the rest of the screen, as with the Mac's
// screencapture -i. Nothing is saved to disk and nothing reaches clipboard history.
//
// The window: PrintWindow with PW_RENDERFULLCONTENT (DirectComposition and browser content included, even when
// covered), cropped to the visible frame (DWMWA_EXTENDED_FRAME_BOUNDS, no invisible resize borders); a BitBlt of
// that rect from the screen if PrintWindow fails. The screen: a BitBlt of the monitor the window is on (the Mac
// takes the main display; the window's monitor is what you were looking at).

using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Native;

namespace BetterPalette;

internal static class ScreenCapture
{
    /// <summary>The window's visible frame, BGRA top-down, or null.</summary>
    public static (int Width, int Height, byte[] Pixels)? Window(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd) || !Win32.GetWindowRect(hwnd, out var outer) || outer.Width <= 0 || outer.Height <= 0) return null;
        var frame = Dwm.ExtendedFrame(hwnd, out var f) ? f : outer;
        // PrintWindow draws the whole window rect; the frame sits inside it.
        if (Grab(outer.Width, outer.Height, dc => PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT)) is { } whole && !IsBlank(whole))
        {
            return Crop(whole, outer.Width, outer.Height, frame.Left - outer.Left, frame.Top - outer.Top, frame.Width, frame.Height);
        }
        return Screen(frame);
    }

    /// <summary>The monitor `hwnd` is on (or the primary one), BGRA top-down, or null.</summary>
    public static (int Width, int Height, byte[] Pixels)? Monitor(IntPtr hwnd)
    {
        var monitor = hwnd != IntPtr.Zero && Win32.IsWindow(hwnd)
            ? Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST)
            : Win32.MonitorFromPoint(new Win32.POINT(), MONITOR_DEFAULTTOPRIMARY);
        var info = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        return Win32.GetMonitorInfo(monitor, ref info) ? Screen(info.rcMonitor) : null;
    }

    private static (int, int, byte[])? Screen(Win32.RECT r)
    {
        if (r.Width <= 0 || r.Height <= 0) return null;
        IntPtr screen = Win32.GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        try
        {
            return Grab(r.Width, r.Height, dc => Win32.BitBlt(dc, 0, 0, r.Width, r.Height, screen, r.Left, r.Top, Win32.SRCCOPY | Win32.CAPTUREBLT)) is { } px ? (r.Width, r.Height, px) : null;
        }
        finally { Win32.ReleaseDC(IntPtr.Zero, screen); }
    }

    /// <summary>A 32-bit top-down DIB of w × h that `draw` paints into; its pixels, or null.</summary>
    private static byte[]? Grab(int w, int h, Func<IntPtr, bool> draw)
    {
        IntPtr screen = Win32.GetDC(IntPtr.Zero);
        IntPtr memory = Win32.CreateCompatibleDC(screen);
        Win32.ReleaseDC(IntPtr.Zero, screen);
        if (memory == IntPtr.Zero) return null;
        var header = new Win32.BITMAPINFOHEADER { biSize = Marshal.SizeOf<Win32.BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        IntPtr bitmap = Win32.CreateDIBSection(memory, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) { Win32.DeleteDC(memory); return null; }
        IntPtr old = Win32.SelectObject(memory, bitmap);
        try
        {
            if (!draw(memory)) return null;
            var pixels = new byte[w * h * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            Win32.SelectObject(memory, old);
            Win32.DeleteObject(bitmap);
            Win32.DeleteDC(memory);
        }
    }

    /// <summary>All black: what PrintWindow gives for some protected or GPU-only windows.</summary>
    private static bool IsBlank(byte[] px)
    {
        for (int i = 0; i < px.Length; i += 4 * 97) if (px[i] != 0 || px[i + 1] != 0 || px[i + 2] != 0) return false;
        return true;
    }

    internal static (int, int, byte[])? Crop(byte[] px, int w, int h, int x, int y, int cw, int ch)
    {
        x = Math.Clamp(x, 0, w - 1);
        y = Math.Clamp(y, 0, h - 1);
        cw = Math.Min(cw, w - x);
        ch = Math.Min(ch, h - y);
        if (cw <= 0 || ch <= 0) return null;
        var output = new byte[cw * ch * 4];
        for (int row = 0; row < ch; row++) Buffer.BlockCopy(px, ((y + row) * w + x) * 4, output, row * cw * 4, cw * 4);
        return (cw, ch, output);
    }

    /// <summary>The Mac's ImageText.png: a PNG with the long side at most `maxSide` (what vision models read well; fewer tokens).</summary>
    public static byte[] Png(int width, int height, byte[] bgra, int maxSide = 1568)
    {
        BitmapSource source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, bgra, width * 4);
        double scale = Math.Min(1, maxSide / (double)Math.Max(width, height));
        if (scale < 1)
        {
            var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            source = scaled;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    /// <summary>A PNG from elsewhere (the Snipping Tool) at most `maxSide` on its long side; null if it can't be read.</summary>
    public static byte[]? Fit(byte[] png, int maxSide = 1568)
    {
        try
        {
            using var ms = new MemoryStream(png);
            var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            if (Math.Max(frame.PixelWidth, frame.PixelHeight) <= maxSide) return png;
            var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgr32, null, 0);
            var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
            return Png(bgra.PixelWidth, bgra.PixelHeight, pixels, maxSide);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>A PNG's size, for the self-test and the chat's "📎 screenshot 1568×980".</summary>
    public static (int Width, int Height) PngSize(byte[] png)
    {
        using var ms = new MemoryStream(png);
        var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return (frame.PixelWidth, frame.PixelHeight);
    }

    private const uint PW_RENDERFULLCONTENT = 0x00000002, MONITOR_DEFAULTTOPRIMARY = 1;

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
}
