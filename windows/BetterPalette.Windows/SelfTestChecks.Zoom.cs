// Checks for zooming the screen with a modifier and the wheel (Native/ScreenZoom.cs): the setting (off by default,
// windowsScreenZoom, the modifiers it takes), the arithmetic (a notch, the limits, the glide, the pointer anchor on
// one monitor and on one to the left of the primary) and its card in Settings → Window Management. No hook is
// installed and the magnifier is never started here: --verify-live does that for real (LiveChecks.Zoom.cs).

using System.Text.Json;
using System.Windows.Controls;
using BetterPalette.Native;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void ZoomChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("screen zoom: off by default, windowsScreenZoom, the modifiers it takes", () =>
        {
            var d = new SettingsData();
            if (d.ScreenZoom != "" || ZoomMath.Modifiers(d.ScreenZoom) != 0) return "on by default";
            d.ScreenZoom = "ctrl+alt";
            var node = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject();
            if (node["windowsScreenZoom"]?.GetValue<string>() != "ctrl+alt") return "key: " + string.Join(",", node.Select(p => p.Key).Where(k => k.Contains("oom", StringComparison.Ordinal)));
            if (JsonSerializer.Deserialize<SettingsData>("""{"windowsScreenZoom": null}""", Settings.Json)!.ScreenZoom != "") return "null isn't off";
            var cases = new (string Text, byte Mods, string Label)[]
            {
                ("alt", ZoomMath.Alt, "Alt"), ("Alt", ZoomMath.Alt, "Alt"), ("option", ZoomMath.Alt, "Alt"), ("win", ZoomMath.Win, "Win"),
                ("ctrl+alt", ZoomMath.Ctrl | ZoomMath.Alt, "Ctrl + Alt"), ("Alt + Control", ZoomMath.Ctrl | ZoomMath.Alt, "Ctrl + Alt"),
                ("ctrl+shift", ZoomMath.Ctrl | ZoomMath.Shift, "Ctrl + Shift"),
                ("", 0, ""), ("  ", 0, ""), ("scroll", 0, ""), ("alt+", 0, ""), ("alt+alt", 0, ""), ("alt+k", 0, ""),
            };
            foreach (var (text, mods, label) in cases)
            {
                byte got = ZoomMath.Modifiers(text);
                if (got != mods || ZoomMath.Label(got) != label) return $"“{text}” → {got} “{ZoomMath.Label(got)}”";
            }
            return ZoomMath.Setting(ZoomMath.Ctrl | ZoomMath.Alt) == "ctrl+alt" && ZoomMath.Setting(0) == "" ? null : "Setting()";
        });

        Check("screen zoom: a notch, the limits, the glide, the pointer stays put (no hook, no magnifier)", () =>
        {
            static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

            // Three notches in are 1.2³; three out are exactly 1× again. A precise wheel's part-notches add up the same.
            double level = 0;
            for (int i = 0; i < 3; i++) level = ZoomMath.Scroll(level, 120);
            if (!Near(Math.Exp(level), 1.728)) return $"3 notches → {Math.Exp(level)}";
            double fine = 0;
            for (int i = 0; i < 12; i++) fine = ZoomMath.Scroll(fine, 30);
            if (!Near(fine, level)) return $"12 quarter-notches → {Math.Exp(fine)}";
            for (int i = 0; i < 3; i++) level = ZoomMath.Scroll(level, -120);
            if (level != 0) return $"3 back → {level}";
            // Held between 1× and 20×, whatever the wheel does.
            if (ZoomMath.Scroll(0, -1200) != 0) return "under 1×";
            double top = 0;
            for (int i = 0; i < 40; i++) top = ZoomMath.Scroll(top, 120);
            if (!Near(Math.Exp(top), ZoomMath.MaxZoom)) return $"40 notches → {Math.Exp(top)}";
            for (int i = 0; i < 40; i++) top = ZoomMath.Scroll(top, -120);
            if (top != 0) return $"down from the top → {top}";

            // The glide at 144 frames a second: always closer, never past, there within half a second, and it rests at 1×.
            double target = ZoomMath.Scroll(0, 360), current = 0, before;
            int frames = 0;
            while (current != target && frames < 400)
            {
                before = current;
                current = ZoomMath.Ease(current, target, 1 / 144.0);
                frames++;
                if (current <= before || current > target) return $"frame {frames}: {before} → {current}";
            }
            if (frames > 72) return $"{frames} frames to arrive";
            int back = 0;
            while (current != 0 && back < 400) { current = ZoomMath.Ease(current, 0, 1 / 144.0); back++; }
            if (current != 0 || back > 72) return $"back at {current} after {back} frames";
            if (ZoomMath.Ease(0, target, 0) != 0) return "moved in no time";

            // The anchor: (p - offset) × zoom lands within half a zoomed pixel of p, also left of and above the primary monitor.
            foreach (double zoom in new[] { 1.0, 1.2, 1.728, 2, 3.5, 8, 20 })
            {
                foreach (var (px, py) in new[] { (0, 0), (1280, 720), (2559, 1439), (-1920, 300), (5119, -1080) })
                {
                    var (x, y) = ZoomMath.Offset(px, py, zoom);
                    double sx = (px - x) * zoom, sy = (py - y) * zoom;
                    if (Math.Abs(sx - px) > zoom / 2 + 1e-6 || Math.Abs(sy - py) > zoom / 2 + 1e-6) return $"{zoom}× at {px},{py}: offset {x},{y} shows it at {sx:0.#},{sy:0.#}";
                    if (zoom == 1 && (x != 0 || y != 0)) return $"1× has an offset {x},{y}";
                    // The view (the primary's own corner at 0,0) never shows anything outside its monitor's side of the desktop.
                    if (px >= 0 && py >= 0 && (x < 0 || y < 0)) return $"{zoom}× at {px},{py}: the view left the screen ({x},{y})";
                }
            }
            return null;
        });

        Check("screen zoom: its card in Settings → Window Management, found by search", () =>
        {
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            var before = Settings.Data.Clone();
            try
            {
                foreach (var query in new[] { "zoom", "magnify" })
                {
                    if (w.Search(query).FirstOrDefault()?.Header != "Zoom the screen") return $"search \"{query}\" → {w.Search(query).FirstOrDefault()?.Header ?? "nothing"}";
                }
                if (w.AllCards().FirstOrDefault(c => c.Card.Header == "Zoom the screen").Page?.Id != "Windows") return "not on Window Management";
                var box = w.ZoomBox!;
                string Items() => string.Join("|", box.Items.Cast<ComboBoxItem>().Select(i => $"{i.Content}={i.Tag}"));
                if (Items() != "Off=|Alt + scroll=alt|Ctrl + Alt + scroll=ctrl+alt|Win + scroll=win") return Items();
                if ((string)((ComboBoxItem)box.SelectedItem).Tag != "") return "not Off to begin with";
                box.SelectedIndex = 1;
                if (Settings.Data.ScreenZoom != "alt") return $"choosing Alt wrote “{Settings.Data.ScreenZoom}”";
                // A value written by hand is listed and selected instead of showing as Off.
                var custom = Settings.Data.Clone();
                custom.ScreenZoom = "Ctrl+Shift";
                Settings.Update(custom);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                if (!Items().EndsWith("|Ctrl + Shift + scroll=ctrl+shift", StringComparison.Ordinal) || box.SelectedIndex != 4) return "a hand-written value: " + Items();
                if (Settings.Data.ScreenZoom != "Ctrl+Shift") return "showing it rewrote the file's value";
                box.SelectedIndex = 0;
                return Settings.Data.ScreenZoom == "" ? null : $"Off wrote “{Settings.Data.ScreenZoom}”";
            }
            finally
            {
                w.Close();
                Settings.Update(before);
            }
        });
    }
}
