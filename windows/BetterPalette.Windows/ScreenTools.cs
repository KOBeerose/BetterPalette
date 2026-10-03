// Pick Color and Copy Text from Screen (macos/Sources/ColorFormats.swift's pick, ImageText.swift's captureArea).
//
// Pick Color: the Mac uses the system loupe (NSColorSampler). Windows has none, so each monitor gets a
// full-screen, top-most window showing a BitBlt capture of that monitor (taken once, before the windows
// appear, so the picker never samples itself), with a magnifier loupe that follows the pointer. A click
// picks, Esc or a right-click cancels. The process is per-monitor DPI aware (PerMonitorV2), so captures and
// window rects are in physical pixels and each window shows its capture 1:1.
//
// Copy Text from Screen: the in-box Snipping Tool's area capture (ms-screenclip:) puts the area on the
// clipboard; ClipboardHistory.AwaitNextImage hands it over (and keeps it out of the history), then Ocr.cs
// reads it. Like the Mac's screencapture -i, BetterPalette never sees the rest of the screen.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal static class ScreenText
{
    /// <summary>How long to wait for the Snipping Tool: it has no "cancelled" signal, so Esc there ends in this timeout.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>Opens the Snipping Tool's area capture; `got` receives the PNG, nothing happens on Esc (as on the Mac).
    /// Returns a message for the HUD when the Snipping Tool can't start.</summary>
    public static string? CaptureArea(MessageWindow window, Dispatcher ui, Action<byte[]> got)
    {
        ClipboardHistory.Shared.AwaitNextImage(window, ui, Timeout, got, () => { });
        try
        {
            Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ClipboardHistory.Shared.CancelImageWait();
            return "The Snipping Tool isn't available: install it from the Microsoft Store";
        }
    }
}

internal static class ColorPicker
{
    /// <summary>One monitor's capture: its rect in physical pixels and its pixels (BGRA, top-down, stride = width × 4).</summary>
    internal sealed record Capture(Win32.RECT Bounds, byte[] Pixels)
    {
        public int Width => Bounds.Width;
        public int Height => Bounds.Height;

        /// <summary>"#RRGGBB" of the pixel at (x, y) in this capture, clamped to its edges.</summary>
        public string HexAt(int x, int y)
        {
            x = Math.Clamp(x, 0, Width - 1);
            y = Math.Clamp(y, 0, Height - 1);
            int i = (y * Width + x) * 4;
            return Hex(Pixels[i + 2], Pixels[i + 1], Pixels[i]);
        }

        public Color ColorAt(int x, int y)
        {
            x = Math.Clamp(x, 0, Width - 1);
            y = Math.Clamp(y, 0, Height - 1);
            int i = (y * Width + x) * 4;
            return Color.FromRgb(Pixels[i + 2], Pixels[i + 1], Pixels[i]);
        }
    }

    /// <summary>"#RRGGBB", upper case, as the Mac's ColorFormats.hex writes an opaque colour.</summary>
    public static string Hex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    private static List<Window>? open;

    /// <summary>Shows the picker on every monitor; `done` gets "#RRGGBB", or null on Esc. UI thread.</summary>
    public static void Pick(Action<string?> done)
    {
        if (open != null) return; // already picking
        var captures = CaptureMonitors();
        if (captures.Count == 0) { done(null); return; }
        var windows = new List<Window>();
        open = windows;
        bool finished = false;
        void Finish(string? hex)
        {
            if (finished) return;
            finished = true;
            open = null;
            foreach (var w in windows) w.Close();
            done(hex);
        }
        foreach (var c in captures) windows.Add(Overlay(c, Finish, windows));
        foreach (var w in windows) w.Show();
        // The overlay under the pointer takes the keyboard (Esc).
        Win32.GetCursorPos(out var pt);
        var under = windows.Zip(captures).FirstOrDefault(p => Contains(p.Second.Bounds, pt)).First ?? windows[0];
        var hwnd = new WindowInteropHelper(under).Handle;
        Win32.ForceForeground(hwnd);
        under.Activate();
        under.Focus();
    }

    private static bool Contains(Win32.RECT r, Win32.POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    /// <summary>Every monitor, BitBlt'd from the screen DC (CAPTUREBLT includes layered windows) into a 32-bit DIB.</summary>
    internal static List<Capture> CaptureMonitors()
    {
        var rects = new List<Win32.RECT>();
        Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref Win32.RECT r, IntPtr data) => { rects.Add(r); return true; }, IntPtr.Zero);
        var output = new List<Capture>();
        IntPtr screen = Win32.GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return output;
        try
        {
            foreach (var r in rects)
            {
                if (r.Width <= 0 || r.Height <= 0) continue;
                if (Grab(screen, r) is { } pixels) output.Add(new Capture(r, pixels));
            }
        }
        finally { Win32.ReleaseDC(IntPtr.Zero, screen); }
        return output;
    }

    private static byte[]? Grab(IntPtr screen, Win32.RECT r)
    {
        IntPtr memory = Win32.CreateCompatibleDC(screen);
        if (memory == IntPtr.Zero) return null;
        var header = new Win32.BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<Win32.BITMAPINFOHEADER>(), biWidth = r.Width, biHeight = -r.Height, // negative: top-down rows
            biPlanes = 1, biBitCount = 32, biCompression = 0, // BI_RGB
        };
        IntPtr bitmap = Win32.CreateDIBSection(memory, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) { Win32.DeleteDC(memory); return null; }
        IntPtr old = Win32.SelectObject(memory, bitmap);
        try
        {
            if (!Win32.BitBlt(memory, 0, 0, r.Width, r.Height, screen, r.Left, r.Top, Win32.SRCCOPY | Win32.CAPTUREBLT)) return null;
            var pixels = new byte[r.Width * r.Height * 4];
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

    private static Window Overlay(Capture capture, Action<string?> finish, List<Window> all)
    {
        var image = new Image
        {
            Source = Frozen(BitmapSource.Create(capture.Width, capture.Height, 96, 96, PixelFormats.Bgr32, null, capture.Pixels, capture.Width * 4)),
            Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        var loupe = new Loupe(capture) { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var canvas = new Canvas { IsHitTestVisible = false };
        canvas.Children.Add(loupe);
        var root = new Grid { Cursor = Cursors.Cross };
        root.Children.Add(image);
        root.Children.Add(canvas);
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
            Background = Brushes.Black, Content = root, Title = "Pick Color", ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, // placed on the monitor in SourceInitialized, before it shows
        };
        void Place()
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var b = capture.Bounds;
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, Win32.SWP_NOACTIVATE);
        }
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
            Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr((ex | Win32.WS_EX_TOOLWINDOW) & ~Win32.WS_EX_APPWINDOW));
            Place();
        };
        // Moving onto a monitor with another DPI rescales the window (WM_DPICHANGED): put it back on the exact rect.
        window.DpiChanged += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.Send, Place);
        window.Loaded += (_, _) => Place();

        void Track()
        {
            Win32.GetCursorPos(out var pt);
            if (!Contains(capture.Bounds, pt)) { loupe.Visibility = Visibility.Collapsed; return; }
            loupe.Center = (pt.X - capture.Bounds.Left, pt.Y - capture.Bounds.Top);
            // Beside the pointer, flipped near the right and bottom edges so it stays on screen.
            var at = Mouse.GetPosition(root);
            double x = at.X + 20, y = at.Y + 20;
            if (x + Loupe.Size > root.ActualWidth) x = at.X - 20 - Loupe.Size;
            if (y + Loupe.Size + Loupe.Label > root.ActualHeight) y = at.Y - 20 - Loupe.Size - Loupe.Label;
            Canvas.SetLeft(loupe, x);
            Canvas.SetTop(loupe, y);
            loupe.Visibility = Visibility.Visible;
            loupe.InvalidateVisual();
        }
        window.MouseMove += (_, _) => Track();
        window.MouseEnter += (_, _) => { Track(); if (!window.IsActive) window.Activate(); };
        window.MouseLeave += (_, _) => loupe.Visibility = Visibility.Collapsed;
        window.ContentRendered += (_, _) => Track();
        window.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Win32.GetCursorPos(out var pt);
            finish(capture.HexAt(pt.X - capture.Bounds.Left, pt.Y - capture.Bounds.Top));
        };
        window.MouseRightButtonDown += (_, e) => { e.Handled = true; finish(null); };
        window.KeyDown += (_, e) =>
        {
            Win32.GetCursorPos(out var pt);
            switch (e.Key)
            {
                case Key.Escape: finish(null); break;
                case Key.Enter or Key.Space: finish(capture.HexAt(pt.X - capture.Bounds.Left, pt.Y - capture.Bounds.Top)); break;
                // Arrows nudge the pointer one pixel, for the exact pixel.
                case Key.Left: Win32.SetCursorPos(pt.X - 1, pt.Y); Track(); break;
                case Key.Right: Win32.SetCursorPos(pt.X + 1, pt.Y); Track(); break;
                case Key.Up: Win32.SetCursorPos(pt.X, pt.Y - 1); Track(); break;
                case Key.Down: Win32.SetCursorPos(pt.X, pt.Y + 1); Track(); break;
                default: return;
            }
            e.Handled = true;
        };
        // Another app took the focus (Alt+Tab, a notification): give up rather than cover the screens.
        window.Deactivated += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var fg = Win32.GetForegroundWindow();
            if (!all.Any(w => new WindowInteropHelper(w).Handle == fg)) finish(null);
        });
        return window;
    }

    private static BitmapSource Frozen(BitmapSource b) { b.Freeze(); return b; }

    /// <summary>The loupe for pixel (x, y) of `capture`, rendered off-screen at 96 DPI (--selftest; nothing is shown).</summary>
    internal static BitmapSource RenderLoupe(Capture capture, int x, int y)
    {
        var loupe = new Loupe(capture) { Center = (x, y) };
        loupe.Measure(new Size(Loupe.Size, Loupe.Size + Loupe.Label));
        loupe.Arrange(new Rect(0, 0, Loupe.Size, Loupe.Size + Loupe.Label));
        var bitmap = new RenderTargetBitmap((int)Loupe.Size, (int)(Loupe.Size + Loupe.Label), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(loupe);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The magnifier: 15 × 15 captured pixels drawn as cells, the centre one outlined, the hex below.</summary>
    private sealed class Loupe : FrameworkElement
    {
        public const double Size = 150, Label = 30;
        private const int Cells = 15;
        private readonly Capture capture;
        public (int X, int Y) Center { get; set; }

        private static readonly Pen GridPen = MakePen(Color.FromArgb(0x26, 0, 0, 0), 1);
        private static readonly Pen Outer = MakePen(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF), 2);
        private static readonly Pen CenterLight = MakePen(Colors.White, 2);
        private static readonly Pen CenterDark = MakePen(Colors.Black, 1);
        private static readonly Brush LabelBack = Freeze(new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x1C, 0x1E)));
        private static readonly Typeface Face = new("Segoe UI Variable Text, Segoe UI");

        public Loupe(Capture capture)
        {
            this.capture = capture;
            Width = Size;
            Height = Size + Label;
        }

        private static Pen MakePen(Color c, double w) { var p = new Pen(new SolidColorBrush(c), w); p.Freeze(); return p; }
        private static Brush Freeze(Brush b) { b.Freeze(); return b; }

        protected override void OnRender(DrawingContext dc)
        {
            double cell = Size / Cells;
            var clip = new RectangleGeometry(new Rect(0, 0, Size, Size), 12, 12);
            dc.PushClip(clip);
            int half = Cells / 2;
            for (int row = 0; row < Cells; row++)
            {
                for (int col = 0; col < Cells; col++)
                {
                    var brush = new SolidColorBrush(capture.ColorAt(Center.X - half + col, Center.Y - half + row));
                    brush.Freeze();
                    dc.DrawRectangle(brush, GridPen, new Rect(col * cell, row * cell, cell, cell));
                }
            }
            dc.Pop();
            dc.DrawGeometry(null, Outer, clip);
            var middle = new Rect(half * cell, half * cell, cell, cell);
            dc.DrawRectangle(null, CenterLight, middle);
            middle.Inflate(1.5, 1.5);
            dc.DrawRectangle(null, CenterDark, middle);

            var hex = capture.HexAt(Center.X, Center.Y);
            var text = new FormattedText(hex, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 13, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double swatch = 12, w = swatch + 6 + text.Width + 20, x = (Size - w) / 2, y = Size + 6;
            dc.DrawRoundedRectangle(LabelBack, null, new Rect(x, y, w, Label - 6), 8, 8);
            var fill = new SolidColorBrush(capture.ColorAt(Center.X, Center.Y));
            fill.Freeze();
            dc.DrawRoundedRectangle(fill, MakePen(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF), 1), new Rect(x + 10, y + (Label - 6 - swatch) / 2, swatch, swatch), 3, 3);
            dc.DrawText(text, new Point(x + 10 + swatch + 6, y + (Label - 6 - text.Height) / 2));
        }
    }
}
