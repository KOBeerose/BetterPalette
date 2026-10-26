// Window commands (off by default, as on the Mac): the Windows side of macos/Sources/WindowCommands.swift,
// with the same `window:` ids, acting on the window the palette was opened over.
// - Geometry is in physical pixels on the monitor's work area (GetMonitorInfo.rcWork: no taskbar), and in
//   the frame you *see*: Windows 10 and 11 windows carry invisible resize borders (about 7 px left, right and
//   bottom), so the frame is DWMWA_EXTENDED_FRAME_BOUNDS, and SetWindowPos gets the borders added back.
// - A minimized or maximized window is restored first (SetWindowPos on a maximized one would only change
//   where it restores to).
// - Running Left/Right/Top/Bottom Half again cycles ½ → ⅓ → ⅔ (Rectangle's habit). Restore puts back the
//   frame from before the first command, until you move the window yourself.
// - windowGap is in DIPs (the Mac's points), scaled by the monitor's DPI.
// - Toggle Fullscreen is Windows' own maximize (SW_MAXIMIZE ↔ SW_RESTORE): Windows apps share no full-screen
//   mode. Maximize fills the work area like the Mac's (with the gap), so Restore can undo it.
// - Windows first (ROADMAP 6.27, 2026-10-14, Raycast's names): fourths (four columns), sixths (three columns, two
//   rows), Maximize Height / Maximize Width (the other side kept), and Move Left / Right / Up / Down, which puts the
//   window against that edge of the work area keeping its size (shrunk only when it's bigger than the area).
// The geometry is pure (Frame in, Frame out) and checked by SelfTestChecks; only Run touches a window.

using System.Globalization;
using System.Runtime.InteropServices;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>A rectangle in pixels, top-left origin (CGRect's role on the Mac).</summary>
internal readonly record struct Frame(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;

    public Frame Inset(double dx, double dy) => new(X + dx, Y + dy, Width - 2 * dx, Height - 2 * dy);

    /// <summary>CGRect.integral: the smallest whole-pixel rectangle that contains this one. Float noise is
    /// ignored first, so a third of 1920 starts at 640, not 639 (1.0 / 3 * 1920 is 639.99999…).</summary>
    public Frame Integral()
    {
        const double noise = 1e-6;
        double x = Math.Floor(X + noise), y = Math.Floor(Y + noise);
        return new(x, y, Math.Ceiling(Right - noise) - x, Math.Ceiling(Bottom - noise) - y);
    }

    public static Frame From(Win32.RECT r) => new(r.Left, r.Top, r.Width, r.Height);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y} {Width}x{Height}");
}

internal static class WindowCommands
{
    /// <summary>The fixed commands, in the Mac's order and words (macos/Sources/Providers.swift windowCommands).</summary>
    public static readonly (string Title, string Id, string Keywords)[] All =
    {
        ("Left Half", "left", "window tile snap"), ("Right Half", "right", "window tile snap"),
        ("Top Half", "top", "window tile snap"), ("Bottom Half", "bottom", "window tile snap"),
        ("Maximize", "maximize", "window fill full"), ("Almost Maximize", "almost", "window fill"),
        ("Center", "center", "window middle"),
        ("First Third", "third1", "window left third"), ("Center Third", "third2", "window middle third"), ("Last Third", "third3", "window right third"),
        ("First Two Thirds", "twothirds1", "window left"), ("Last Two Thirds", "twothirds2", "window right"),
        ("Top Left Quarter", "q1", "window corner"), ("Top Right Quarter", "q2", "window corner"),
        ("Bottom Left Quarter", "q3", "window corner"), ("Bottom Right Quarter", "q4", "window corner"),
        ("Center Half", "centerhalf", "window middle focus"), ("Reasonable Size", "reasonable", "window medium center 60%"),
        ("Next Display", "nextdisplay", "window move monitor screen"), ("Previous Display", "prevdisplay", "window move monitor screen"),
        ("Restore", "restore", "window undo previous size back"), ("Toggle Fullscreen", "fullscreen", "window full screen zoom maximize"),
        // Windows first (ROADMAP 6.27): not on the Mac yet.
        ("First Fourth", "fourth1", "window left quarter column"), ("Second Fourth", "fourth2", "window quarter column"),
        ("Third Fourth", "fourth3", "window quarter column"), ("Last Fourth", "fourth4", "window right quarter column"),
        ("Top Left Sixth", "sixth1", "window corner"), ("Top Center Sixth", "sixth2", "window middle"), ("Top Right Sixth", "sixth3", "window corner"),
        ("Bottom Left Sixth", "sixth4", "window corner"), ("Bottom Center Sixth", "sixth5", "window middle"), ("Bottom Right Sixth", "sixth6", "window corner"),
        ("Maximize Height", "maxheight", "window tall vertical fill stretch"), ("Maximize Width", "maxwidth", "window wide horizontal fill stretch"),
        ("Move Left", "moveleft", "window edge keep size"), ("Move Right", "moveright", "window edge keep size"),
        ("Move Up", "moveup", "window top edge keep size"), ("Move Down", "movedown", "window bottom edge keep size"),
    };

    /// <summary>Segoe Fluent Icons: displays, restore and fullscreen get their own; every layout shares one.</summary>
    public static string Glyph(string id) => id switch
    {
        _ when id == "save-layout" || id.StartsWith("layout:", StringComparison.Ordinal) => "", // multi-app layouts (WindowLayouts.cs)
        "nextdisplay" or "prevdisplay" => "",
        "restore" => "",
        "fullscreen" => "",
        _ => "",
    };

    // ---- Geometry (pure) ------------------------------------------------------------------------

    /// <summary>Fractions of the work area (x, y from the top-left) for the fixed layouts.</summary>
    public static Frame? Fractions(string id)
    {
        const double third = 1.0 / 3;
        return id switch
        {
            "maximize" => new Frame(0, 0, 1, 1),
            "third1" or "third2" or "third3" => new Frame(third * (id[^1] - '1'), 0, third, 1),
            "twothirds1" => new Frame(0, 0, 2 * third, 1),
            "twothirds2" => new Frame(third, 0, 2 * third, 1),
            "q1" => new Frame(0, 0, 0.5, 0.5),
            "q2" => new Frame(0.5, 0, 0.5, 0.5),
            "q3" => new Frame(0, 0.5, 0.5, 0.5),
            "q4" => new Frame(0.5, 0.5, 0.5, 0.5),
            "centerhalf" => new Frame(0.25, 0, 0.5, 1),
            "fourth1" or "fourth2" or "fourth3" or "fourth4" => new Frame(0.25 * (id[^1] - '1'), 0, 0.25, 1),
            "sixth1" or "sixth2" or "sixth3" or "sixth4" or "sixth5" or "sixth6" => new Frame(third * ((id[^1] - '1') % 3), (id[^1] - '1') / 3 * 0.5, third, 0.5),
            _ => null,
        };
    }

    /// <summary>The order a half steps through when run again on a window already there.</summary>
    public static readonly double[] Cycle = { 1.0 / 2, 1.0 / 3, 2.0 / 3 };

    /// <summary>`f` (fractions) inside `area`, with `gap` pixels between neighbours and at the edges.</summary>
    public static Frame Place(Frame f, Frame area, double gap)
    {
        var inner = area.Inset(gap / 2, gap / 2);
        var r = new Frame(inner.X + inner.Width * f.X, inner.Y + inner.Height * f.Y, inner.Width * f.Width, inner.Height * f.Height);
        return r.Inset(gap / 2, gap / 2).Integral();
    }

    /// <summary>Where command `id` puts a window now at `frame` on a monitor whose work area is `area`.</summary>
    public static Frame? Target(string id, Frame frame, Frame area, double gap = 0, Frame? custom = null)
    {
        switch (id)
        {
            case "left" or "right" or "top" or "bottom":
                Frame Side(double s) => id switch
                {
                    "left" => new Frame(0, 0, s, 1),
                    "right" => new Frame(1 - s, 0, s, 1),
                    "top" => new Frame(0, 0, 1, s),
                    _ => new Frame(0, 1 - s, 1, s),
                };
                int i = Array.FindIndex(Cycle, s => Near(Place(Side(s), area, gap), frame));
                return Place(Side(i >= 0 ? Cycle[(i + 1) % Cycle.Length] : Cycle[0]), area, gap);
            case "almost":
                return area.Inset(area.Width * 0.05, area.Height * 0.05).Integral();
            case "center":
                return new Frame(area.MidX - frame.Width / 2, area.MidY - frame.Height / 2, frame.Width, frame.Height).Integral();
            case "reasonable":
                return new Frame(area.MidX - area.Width * 0.3, area.MidY - area.Height * 0.35, area.Width * 0.6, area.Height * 0.7).Integral();
            case "maxheight" or "maxwidth":
            {
                var full = Place(new Frame(0, 0, 1, 1), area, gap);
                return id == "maxheight" ? new Frame(frame.X, full.Y, frame.Width, full.Height).Integral() : new Frame(full.X, frame.Y, full.Width, frame.Height).Integral();
            }
            case "moveleft" or "moveright" or "moveup" or "movedown":
            {
                var inner = area.Inset(gap, gap);
                double w = Math.Min(frame.Width, inner.Width), h = Math.Min(frame.Height, inner.Height);
                double x = Math.Clamp(frame.X, inner.X, inner.Right - w), y = Math.Clamp(frame.Y, inner.Y, inner.Bottom - h);
                return (id switch
                {
                    "moveleft" => new Frame(inner.X, y, w, h),
                    "moveright" => new Frame(inner.Right - w, y, w, h),
                    "moveup" => new Frame(x, inner.Y, w, h),
                    _ => new Frame(x, inner.Bottom - h, w, h),
                }).Integral();
            }
            default:
                return (custom ?? Fractions(id)) is { } f ? Place(f, area, gap) : null;
        }
    }

    /// <summary>The same relative position on another monitor, shrunk to fit.</summary>
    public static Frame Moved(Frame frame, Frame from, Frame to)
    {
        double rx = (frame.X - from.X) / from.Width, ry = (frame.Y - from.Y) / from.Height;
        return new Frame(to.X + rx * to.Width, to.Y + ry * to.Height, Math.Min(frame.Width, to.Width), Math.Min(frame.Height, to.Height)).Integral();
    }

    /// <summary>Next or previous monitor, ordered left to right (then top to bottom); null with one monitor.</summary>
    public static Frame? OtherDisplay(IReadOnlyList<Frame> workAreas, Frame current, bool next)
    {
        var order = workAreas.OrderBy(a => a.X).ThenBy(a => a.Y).ToList();
        int i = order.IndexOf(current);
        if (order.Count < 2 || i < 0) return null;
        return order[(i + (next ? 1 : order.Count - 1)) % order.Count];
    }

    /// <summary>Apps round sizes (terminals snap to their character grid), so "already there" is approximate.</summary>
    public static bool Near(Frame a, Frame b) =>
        Math.Abs(a.X - b.X) <= 8 && Math.Abs(a.Y - b.Y) <= 8 && Math.Abs(a.Width - b.Width) <= 24 && Math.Abs(a.Height - b.Height) <= 24;

    /// <summary>The SetWindowPos rectangle that makes the *visible* frame `target`: the invisible borders
    /// (GetWindowRect minus DWMWA_EXTENDED_FRAME_BOUNDS) are added back on every side.</summary>
    public static Win32.RECT ToWindowRect(Frame target, Win32.RECT window, Win32.RECT visible)
    {
        int left = visible.Left - window.Left, top = visible.Top - window.Top;
        int right = window.Right - visible.Right, bottom = window.Bottom - visible.Bottom;
        return new Win32.RECT
        {
            Left = (int)target.X - left, Top = (int)target.Y - top,
            Right = (int)target.Right + right, Bottom = (int)target.Bottom + bottom,
        };
    }

    // ---- Running a command ----------------------------------------------------------------------

    /// <summary>Frames to go back to (Restore), and the frame each window was last given.</summary>
    private static readonly Dictionary<IntPtr, Frame> previous = new(), lastSet = new();

    /// <summary>Runs `id` on `hwnd` (UI thread). Returns a message for the HUD when it can't.</summary>
    public static string? Run(string id, IntPtr hwnd)
    {
        if (!IsMovable(hwnd)) return "No window to move: open BetterPalette over one";
        if (Win32.IsHungAppWindow(hwnd)) return "That window isn't responding";
        Forget();
        if (id == "fullscreen")
        {
            Win32.ShowWindow(hwnd, Win32.IsZoomed(hwnd) ? Win32.SW_RESTORE : Win32.SW_MAXIMIZE);
            return null;
        }
        if (Win32.IsIconic(hwnd) || Win32.IsZoomed(hwnd)) Win32.ShowWindow(hwnd, Win32.SW_RESTORE);
        if (id == "restore")
        {
            if (!previous.Remove(hwnd, out var old)) return "Nothing to restore for this window";
            lastSet.Remove(hwnd);
            return Set(hwnd, old);
        }
        if (VisibleFrame(hwnd) is not { } frame) return "Couldn't read the window frame";
        var monitor = Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST);
        var area = WorkArea(monitor);
        Frame target;
        if (id is "nextdisplay" or "prevdisplay")
        {
            if (OtherDisplay(WorkAreas(), area, id == "nextdisplay") is not { } other) return "Only one display";
            target = Moved(frame, area, other);
        }
        else
        {
            Frame? custom = null;
            if (id.StartsWith("custom:", StringComparison.Ordinal))
            {
                var layout = Guid.TryParse(id.AsSpan(7), out var g) ? Settings.Data.CustomLayouts.FirstOrDefault(l => l.Id == g) : null;
                if (layout == null) return "That layout was removed";
                custom = new Frame(layout.X, layout.Y, layout.Width, layout.Height);
            }
            double gap = Math.Clamp(Settings.Data.WindowGap, 0, 100) * Dpi(monitor) / 96.0;
            if (Target(id, frame, area, gap, custom) is not { } t) return "Unknown window command";
            target = t;
        }
        // Remember where it was before our first move, unless it's still where we last put it.
        if (!lastSet.TryGetValue(hwnd, out var last) || !Near(last, frame)) previous[hwnd] = frame;
        var problem = Set(hwnd, target);
        lastSet[hwnd] = VisibleFrame(hwnd) ?? target;
        return problem;
    }

    /// <summary>A top-level window of another app; not the desktop or the taskbar.</summary>
    internal static bool IsMovable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd) || !Win32.IsWindowVisible(hwnd)) return false;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == (uint)Environment.ProcessId) return false;
        var name = new char[64];
        int n = Win32.GetClassName(hwnd, name, name.Length);
        return new string(name, 0, Math.Max(0, n)) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    internal static Frame? VisibleFrame(IntPtr hwnd)
    {
        if (Dwm.ExtendedFrame(hwnd, out var r)) return Frame.From(r);
        return Win32.GetWindowRect(hwnd, out var w) && w.Width > 0 ? Frame.From(w) : null;
    }

    internal static string? Set(IntPtr hwnd, Frame target)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!Win32.GetWindowRect(hwnd, out var outer)) return "That window is gone";
            var visible = Dwm.ExtendedFrame(hwnd, out var ext) ? ext : outer;
            var r = ToWindowRect(target, outer, visible);
            if (!Win32.SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER))
            {
                return "Windows doesn't let BetterPalette move that window (it runs as administrator?)";
            }
            // Moving onto a monitor with another scale makes the app rescale itself (WM_DPICHANGED) and its
            // borders change with it: one more pass puts it where it was meant to go (the Mac sets size twice too).
            if (VisibleFrame(hwnd) is { } now && Near(now, target)) break;
        }
        return null;
    }

    private static Frame WorkArea(IntPtr monitor)
    {
        var info = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        Win32.GetMonitorInfo(monitor, ref info);
        return Frame.From(info.rcWork);
    }

    internal static List<Frame> WorkAreas()
    {
        var output = new List<Frame>();
        Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref Win32.RECT _, IntPtr _) => { output.Add(WorkArea(m)); return true; }, IntPtr.Zero);
        return output;
    }

    private static uint Dpi(IntPtr monitor) => Win32.GetDpiForMonitor(monitor, 0, out uint x, out _) == 0 && x > 0 ? x : 96;

    /// <summary>Drops closed windows, so the two maps don't grow with every window ever tiled.</summary>
    private static void Forget()
    {
        if (previous.Count + lastSet.Count < 64) return;
        foreach (var h in previous.Keys.Concat(lastSet.Keys).Where(h => !Win32.IsWindow(h)).ToList()) { previous.Remove(h); lastSet.Remove(h); }
    }
}
