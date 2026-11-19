// Zoom the whole screen by holding a modifier and turning the mouse wheel (Alt + scroll), as macOS does with
// "Use scroll gesture with modifier keys to zoom": no window, no fixed steps, anchored on the pointer, in every app.
// Windows only (the Mac has it in System Settings → Accessibility → Zoom). The setting is windowsScreenZoom:
// "" (off, the default), "alt", "ctrl+alt" or "win".
// - The zoom is the Magnification API's full-screen transform (Magnification.dll, what Windows' own Magnifier uses):
//   DWM scales the composed desktop on the GPU at any fractional level. It's a plain enlargement of the pixels,
//   nothing is drawn again at a higher resolution.
// - The view follows the pointer: offset = pointer × (1 - 1/zoom) puts the pointer's desktop position at the same
//   place on the glass, so the zoom grows around the pointer and the view can't leave the desktop.
// - Each wheel notch multiplies the zoom by 1.2 (up to 20×) and a thread eases towards that level once per composed
//   frame (DwmFlush), so a notched wheel still glides. That thread starts with the first zoom and sleeps at 1×.
// - A low-level mouse hook (WH_MOUSE_LL) watches the wheel, with the same rules as Native/KeyHook.cs: installed only
//   while the setting names a modifier, on its own thread with its own message loop, a few comparisons per event and
//   no allocation. It swallows a wheel turn only while exactly the setting's modifiers are held, and passes every
//   move, click and other wheel turn on untouched. After a swallowed turn with Alt or Win held, the dummy key (vkE8)
//   is sent so letting go of Alt doesn't open the app's menu bar and Win doesn't open Start.
// - While a remote desktop or VM is in front (Inhibit.cs) a zoom can't start, so the wheel goes to it; a zoom that
//   is already on can still be turned back down.
// Limits: Windows takes whole pixels for the offset, so at a high zoom the view moves in small steps; the hook sees
// nothing while an elevated window is in front (BetterPalette is never elevated); the secure desktop (UAC, the lock
// screen) isn't magnified.

using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BetterPalette.Native;

/// <summary>The setting and the arithmetic, on their own so --selftest can check them without a hook or a magnifier.</summary>
internal static class ZoomMath
{
    public const byte Ctrl = 1, Alt = 2, Shift = 4, Win = 8;

    public const double StepPerNotch = 1.2, MaxZoom = 20;
    /// <summary>The glide's time constant in seconds: each frame closes 1 - e^(-dt/τ) of what's left.</summary>
    public const double Smoothing = 0.07;

    // The level is kept as ln(zoom), so every notch feels like the same amount at any zoom.
    public static readonly double StepLog = Math.Log(StepPerNotch), MaxLog = Math.Log(MaxZoom);

    /// <summary>The modifiers a windowsScreenZoom value asks for ("alt", "Ctrl+Alt", "win"), or 0: off, or not understood.</summary>
    public static byte Modifiers(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting)) return 0;
        byte mods = 0;
        foreach (var word in setting.Split('+', StringSplitOptions.TrimEntries))
        {
            byte bit = word.ToLowerInvariant() switch
            {
                "ctrl" or "control" => Ctrl,
                "alt" or "option" => Alt,
                "shift" => Shift,
                "win" or "windows" => Win,
                _ => 0,
            };
            if (bit == 0 || (mods & bit) != 0) return 0;
            mods |= bit;
        }
        return mods;
    }

    /// <summary>The value as settings.json holds it: "ctrl+alt"; "" for none.</summary>
    public static string Setting(byte mods) => Join(mods, "+").ToLowerInvariant();

    /// <summary>For people: "Ctrl + Alt".</summary>
    public static string Label(byte mods) => Join(mods, " + ");

    private static string Join(byte mods, string separator)
    {
        var parts = new List<string>(4);
        if ((mods & Ctrl) != 0) parts.Add("Ctrl");
        if ((mods & Alt) != 0) parts.Add("Alt");
        if ((mods & Shift) != 0) parts.Add("Shift");
        if ((mods & Win) != 0) parts.Add("Win");
        return string.Join(separator, parts);
    }

    /// <summary>The level (ln zoom) after a wheel turn: 120 is a notch (a precise wheel sends less), up zooms in.
    /// Held between 1× and MaxZoom; back at 1× it is exactly 0.</summary>
    public static double Scroll(double targetLog, int wheelDelta)
    {
        double next = Math.Clamp(targetLog + wheelDelta / 120.0 * StepLog, 0, MaxLog);
        return next < 0.005 ? 0 : next;
    }

    /// <summary>One frame of the glide, `dt` seconds after the last; lands on the target once it is close.</summary>
    public static double Ease(double currentLog, double targetLog, double dt)
    {
        double next = targetLog + (currentLog - targetLog) * Math.Exp(-dt / Smoothing);
        return Math.Abs(next - targetLog) < 0.0005 ? targetLog : next;
    }

    /// <summary>The transform's offset that keeps the pointer where it is on the glass: (p - offset) × zoom = p.</summary>
    public static (int X, int Y) Offset(int pointerX, int pointerY, double zoom)
    {
        double k = 1 - 1 / zoom;
        return ((int)Math.Round(pointerX * k), (int)Math.Round(pointerY * k));
    }
}

/// <summary>The wheel hook and the magnifier behind windowsScreenZoom: on while the setting names a modifier.</summary>
internal sealed class ScreenZoom : IDisposable
{
    private readonly object gate = new();
    private readonly AutoResetEvent wake = new(false);
    private double targetLog; // under `gate`; read alone with Volatile
    private volatile int mods;
    private volatile bool quit, unavailable;

    private Thread? hookThread, renderThread;
    private uint hookThreadId;
    private IntPtr hook;
    private Win32.LowLevelKeyboardProc? proc; // kept alive: the OS holds only a raw function pointer
    private Dispatcher? ui;

    // Hook-thread state.
    private static readonly Win32.INPUT[] MaskKey = { Win32.Key(0xE8, false), Win32.Key(0xE8, true) };
    private static readonly int InputSize = Marshal.SizeOf<Win32.INPUT>();
    private bool masked;
    private long maskedAt;

    // What the magnifier was last told, for Diagnostics and the checks.
    private double zoom = 1;
    private float lastReadback = 1, peakReadback = 1;
    private int applied, failures;

    /// <summary>A remote desktop or VM is in front: no zoom starts (one that's on can still be turned down).</summary>
    public volatile bool Paused;

    /// <summary>For --verify-live: after each change, ask Windows what the transform is.</summary>
    public bool TrackReadback { get; set; }

    public bool IsRunning => hookThread != null;
    /// <summary>MagInitialize failed: the wheel is left alone from then on.</summary>
    public bool Unavailable => unavailable;
    public double Zoom => Volatile.Read(ref zoom);
    public float LastReadback => Volatile.Read(ref lastReadback);
    public float PeakReadback => Volatile.Read(ref peakReadback);
    public int Applied => Volatile.Read(ref applied);
    public int Failures => Volatile.Read(ref failures);

    private bool IsZoomed => Volatile.Read(ref targetLog) > 0;

    /// <summary>Follows the setting: installs the wheel hook for a modifier, removes it (and any zoom) for none.
    /// False when Windows refuses the hook. UI thread.</summary>
    public bool Configure(string? setting, Dispatcher? dispatcher)
    {
        ui = dispatcher;
        byte wanted = ZoomMath.Modifiers(setting);
        mods = wanted;
        if (wanted == 0) { Stop(); return true; }
        if (hookThread != null) return true;
        var ready = new ManualResetEventSlim();
        hookThread = new Thread(() =>
        {
            hookThreadId = Win32.GetCurrentThreadId();
            proc = HookProc;
            hook = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, proc, Win32.GetModuleHandle(null), 0);
            ready.Set();
            if (hook == IntPtr.Zero) return;
            // The hook is called from this thread's message loop; WM_QUIT (from Stop) ends it.
            while (Win32.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { _ = msg; }
            Win32.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        })
        { IsBackground = true, Name = "BetterPalette screen zoom hook", Priority = ThreadPriority.AboveNormal };
        hookThread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
        if (hook != IntPtr.Zero) return true;
        Stop();
        return false;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // Moves and clicks return at once.
        if (nCode >= 0 && wParam.ToInt32() == Win32.WM_MOUSEWHEEL)
        {
            int wanted = mods;
            if (wanted != 0 && !unavailable && Held() == wanted && (!Paused || IsZoomed))
            {
                // MSLLHOOKSTRUCT: the pointer (8 bytes), then mouseData, whose high word is the wheel's signed delta.
                ZoomBy((short)(Marshal.ReadInt32(lParam, 8) >> 16));
                if ((wanted & (ZoomMath.Alt | ZoomMath.Win)) != 0) Mask();
                return 1;
            }
            masked = false;
        }
        return Win32.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private static int Held()
    {
        int held = 0;
        if (Win32.GetAsyncKeyState(Win32.VK_CONTROL) < 0) held |= ZoomMath.Ctrl;
        if (Win32.GetAsyncKeyState(Win32.VK_MENU) < 0) held |= ZoomMath.Alt;
        if (Win32.GetAsyncKeyState(Win32.VK_SHIFT) < 0) held |= ZoomMath.Shift;
        if (Win32.GetAsyncKeyState(Win32.VK_LWIN) < 0 || Win32.GetAsyncKeyState(Win32.VK_RWIN) < 0) held |= ZoomMath.Win;
        return held;
    }

    /// <summary>The dummy key, once per hold: again only after a wheel turn that wasn't ours, or a quarter second.</summary>
    private void Mask()
    {
        long now = Environment.TickCount64;
        if (masked && now - maskedAt < 250) return;
        masked = true;
        maskedAt = now;
        Win32.SendInput(2, MaskKey, InputSize);
    }

    /// <summary>A wheel turn's worth of zoom (120 = one notch in, -120 = one out), as the hook does on a real turn.</summary>
    public void ZoomBy(int wheelDelta)
    {
        lock (gate)
        {
            targetLog = ZoomMath.Scroll(targetLog, wheelDelta);
            if (renderThread == null && targetLog > 0)
            {
                quit = false;
                renderThread = new Thread(Render) { IsBackground = true, Name = "BetterPalette screen zoom", Priority = ThreadPriority.AboveNormal };
                renderThread.Start();
            }
        }
        wake.Set();
    }

    /// <summary>Back to 1×, gliding.</summary>
    public void Reset()
    {
        lock (gate) targetLog = 0;
        wake.Set();
    }

    private void Render()
    {
        if (!Win32.MagInitialize())
        {
            unavailable = true;
            lock (gate) targetLog = 0;
            ui?.BeginInvoke(() => Hud.Show("Screen zoom isn't available: Windows refused to start its magnifier"));
            return;
        }
        double current = 0;
        float lastZoom = 1;
        int lastX = 0, lastY = 0;
        long last = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!quit)
        {
            double target = Volatile.Read(ref targetLog);
            if (current == 0 && target == 0)
            {
                // At 1×: nothing to do until the wheel turns again.
                wake.WaitOne();
                last = System.Diagnostics.Stopwatch.GetTimestamp();
                continue;
            }
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double dt = Math.Clamp((now - last) / (double)System.Diagnostics.Stopwatch.Frequency, 0, 0.1);
            last = now;
            current = ZoomMath.Ease(current, target, dt);

            float level = 1;
            int x = 0, y = 0;
            if (current > 0)
            {
                double z = Math.Exp(current);
                level = (float)z;
                Win32.GetCursorPos(out var p);
                (x, y) = ZoomMath.Offset(p.X, p.Y, z);
            }
            if (level != lastZoom || x != lastX || y != lastY)
            {
                Apply(level, x, y);
                lastZoom = level;
                lastX = x;
                lastY = y;
            }
            // One change per frame the compositor shows.
            if (Win32.DwmFlush() != 0) Thread.Sleep(4);
        }
        Win32.MagSetFullscreenTransform(1, 0, 0);
        Win32.MagUninitialize();
        Volatile.Write(ref zoom, 1);
    }

    private void Apply(float level, int x, int y)
    {
        Interlocked.Increment(ref applied);
        if (!Win32.MagSetFullscreenTransform(level, x, y)) Interlocked.Increment(ref failures);
        Volatile.Write(ref zoom, level);
        if (TrackReadback && Win32.MagGetFullscreenTransform(out float seen, out _, out _))
        {
            Volatile.Write(ref lastReadback, seen);
            if (seen > peakReadback) Volatile.Write(ref peakReadback, seen);
        }
    }

    /// <summary>The hook out first (so no wheel turn arrives any more), then the zoom back to 1× and its thread ended.</summary>
    private void Stop()
    {
        if (hookThread != null)
        {
            if (hookThreadId != 0) Win32.PostThreadMessage(hookThreadId, Win32.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            hookThread.Join(TimeSpan.FromSeconds(1));
            hookThread = null;
            hookThreadId = 0;
        }
        Thread? render;
        lock (gate)
        {
            render = renderThread;
            renderThread = null;
            targetLog = 0;
            quit = true;
        }
        wake.Set();
        render?.Join(TimeSpan.FromSeconds(1));
    }

    public void Dispose() => Stop();
}
