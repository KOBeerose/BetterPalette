// --verify-live's check for zooming the screen (Native/ScreenZoom.cs): the real wheel hook installed and removed, and
// the real magnifier taken to 1.44× and back with Windows asked what it shows. The screen does zoom for about a second
// and a half. No key or wheel turn is sent: the zoom is asked for directly, as the hook does on Alt + scroll.

using System.Globalization;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed partial class LiveChecks
{
    private void ZoomChecks()
    {
        Check("screen zoom: the real magnifier to 1.44× and back, the wheel hook in and out", 20, saw =>
        {
            static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            using var zoom = new ScreenZoom { TrackReadback = true };
            if (!zoom.Configure("alt", null)) return "SetWindowsHookEx(WH_MOUSE_LL) failed";
            saw.Add("wheel hook installed (Alt + scroll)");
            zoom.ZoomBy(240); // two notches in
            Thread.Sleep(700);
            if (zoom.Unavailable) return "MagInitialize failed";
            double at = zoom.Zoom;
            float shown = zoom.PeakReadback;
            zoom.ZoomBy(-240);
            Thread.Sleep(800);
            saw.Add($"asked for {F(Math.Pow(ZoomMath.StepPerNotch, 2))}×, reached {F(at)}×, Windows reported {F(shown)}×; back at {F(zoom.Zoom)}× (Windows: {F(zoom.LastReadback)}×)");
            saw.Add($"{zoom.Applied} transforms set, {zoom.Failures} refused");
            if (Math.Abs(at - 1.44) > 0.01) return $"reached {F(at)}× instead of 1.44×";
            if (Math.Abs(shown - 1.44) > 0.01) return $"Windows reported {F(shown)}× at the top";
            if (zoom.Zoom != 1 || zoom.LastReadback != 1) return $"didn't come back to 1× ({F(zoom.Zoom)}×, Windows {F(zoom.LastReadback)}×)";
            if (zoom.Failures > 0) return $"{zoom.Failures} of {zoom.Applied} transforms refused";
            zoom.Configure("", null);
            saw.Add(zoom.IsRunning ? "hook still in" : "hook removed with the setting off");
            return zoom.IsRunning ? "the hook stayed after the setting went off" : null;
        });
    }
}
