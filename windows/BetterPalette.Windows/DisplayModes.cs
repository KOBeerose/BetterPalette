// Change Display Resolution (cmd:displays): one row per resolution of each monitor, the current one marked, and named
// presets that set every monitor at once. The Windows side of macos/Sources/Screens.swift's DisplayModes (PARITY item 20).
//
// - Modes come from EnumDisplaySettingsEx per attached display (EnumDisplayDevices); one row per resolution with its
//   highest refresh rate, or the current rate when it's the current resolution (the Mac's rule). Monitor names and
//   stable ids ("\\?\DISPLAY#DEL…") come from DisplayConfig.
// - ↵ tests the mode (CDS_TEST), sets it with CDS_UPDATEREGISTRY, then asks "Keep these display settings?" and puts
//   the old ones back after 15 seconds without an answer, as Windows' own Settings does: a mode a monitor can't show
//   leaves it dark, and the dialog can't be seen then. (The Mac has no such prompt; macOS reverts by itself.)
// - Presets are saved as windowsDisplayPresets (name → monitor id → mode): the Mac's displayPresets key CoreGraphics
//   UUIDs to its own mode ids, which mean nothing here.

using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>A saved mode for one monitor (windowsDisplayPresets).</summary>
public sealed class DisplayModeSpec
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int Frequency { get; set; }
    public int BitsPerPixel { get; set; } = 32;

    [JsonIgnore] public string Label => $"{Width} × {Height}";
}

/// <summary>One row: a monitor and one of its resolutions.</summary>
internal sealed record DisplayOption(string Device, string DisplayKey, string DisplayName, int Width, int Height, int Frequency, int BitsPerPixel, bool IsCurrent, bool IsNative)
{
    public string Label => $"{Width} × {Height}";
    public string Detail => $"{DisplayName}{(Frequency > 1 ? $" · {Frequency} Hz" : "")}{(IsNative ? " · native" : "")}";
    public DisplayModeSpec Spec => new() { Width = Width, Height = Height, Frequency = Frequency, BitsPerPixel = BitsPerPixel };
}

/// <summary>An attached monitor: its GDI device ("\\.\DISPLAY1"), stable key, name and current mode.</summary>
internal sealed record DisplayDevice(string Device, string Key, string Name, bool Primary, DisplayModeSpec Current);

internal static class DisplayModes
{
    // ---- Pure: choosing the rows ----------------------------------------------------------------------

    /// <summary>One mode per resolution: the current one when it's that size, else the highest refresh rate; largest first
    /// (the Mac's options()). 32-bit colour only, and nothing below 640×480.</summary>
    public static List<DisplayOption> Pick(DisplayDevice display, IEnumerable<DisplayModeSpec> modes)
    {
        var usable = modes.Where(m => m.BitsPerPixel >= 32 && m.Width >= 640 && m.Height >= 480).ToList();
        if (usable.Count == 0) return new();
        int maxArea = usable.Max(m => m.Width * m.Height);
        bool IsCurrent(DisplayModeSpec m) => m.Width == display.Current.Width && m.Height == display.Current.Height && m.Frequency == display.Current.Frequency;
        return usable
            .GroupBy(m => (m.Width, m.Height))
            .Select(g => g.OrderByDescending(IsCurrent).ThenByDescending(m => m.Frequency).First())
            .OrderByDescending(m => m.Width).ThenByDescending(m => m.Height)
            .Select(m => new DisplayOption(display.Device, display.Key, display.Name, m.Width, m.Height, m.Frequency, m.BitsPerPixel, IsCurrent(m), m.Width * m.Height == maxArea))
            .ToList();
    }

    /// <summary>The current mode of every display, as a preset (monitor key → mode).</summary>
    public static Dictionary<string, DisplayModeSpec> PresetOf(IEnumerable<DisplayDevice> displays) =>
        displays.GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.First().Current);

    /// <summary>A preset's summary for its row: "2560 × 1440, 1920 × 1080" (connected displays first).</summary>
    public static string Describe(Dictionary<string, DisplayModeSpec> preset, IReadOnlyCollection<DisplayDevice> connected)
    {
        var parts = preset.OrderByDescending(p => connected.Any(d => d.Key == p.Key)).Select(p => p.Value.Label).ToList();
        int missing = preset.Keys.Count(k => connected.All(d => d.Key != k));
        return string.Join(", ", parts) + (missing > 0 ? $" · {missing} not connected" : "");
    }

    // ---- Reading (read-only) --------------------------------------------------------------------------

    /// <summary>Every monitor attached to the desktop (mirroring drivers left out).</summary>
    public static List<DisplayDevice> Displays()
    {
        var names = DesktopNative.MonitorNames();
        var output = new List<DisplayDevice>();
        var adapter = new DesktopNative.DISPLAY_DEVICE { cb = System.Runtime.InteropServices.Marshal.SizeOf<DesktopNative.DISPLAY_DEVICE>() };
        for (uint i = 0; DesktopNative.EnumDisplayDevices(null, i, ref adapter, 0); i++)
        {
            var flags = adapter.StateFlags;
            var device = adapter.DeviceName;
            adapter = new DesktopNative.DISPLAY_DEVICE { cb = adapter.cb };
            if ((flags & DesktopNative.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0 || (flags & DesktopNative.DISPLAY_DEVICE_MIRRORING_DRIVER) != 0) continue;
            var mode = DesktopNative.DEVMODE.New();
            if (!DesktopNative.EnumDisplaySettingsEx(device, DesktopNative.ENUM_CURRENT_SETTINGS, ref mode, 0)) continue;
            var (name, path) = names.TryGetValue(device, out var n) ? n : ("", "");
            if (name.Length == 0) name = MonitorString(device) ?? device.TrimStart('\\', '.');
            output.Add(new DisplayDevice(device, path.Length > 0 ? path : device, name, (flags & DesktopNative.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0, Spec(mode)));
        }
        // The same model twice: tell them apart, as Settings does ("DELL U2720Q (2)").
        return output.GroupBy(d => d.Name).SelectMany(g => g.Count() == 1 ? g : g.Select((d, i) => d with { Name = $"{d.Name} ({i + 1})" }))
            .OrderByDescending(d => d.Primary).ToList();
    }

    private static string? MonitorString(string device)
    {
        var monitor = new DesktopNative.DISPLAY_DEVICE { cb = System.Runtime.InteropServices.Marshal.SizeOf<DesktopNative.DISPLAY_DEVICE>() };
        return DesktopNative.EnumDisplayDevices(device, 0, ref monitor, 0) && !string.IsNullOrWhiteSpace(monitor.DeviceString) ? monitor.DeviceString : null;
    }

    private static DisplayModeSpec Spec(DesktopNative.DEVMODE m) =>
        new() { Width = (int)m.dmPelsWidth, Height = (int)m.dmPelsHeight, Frequency = (int)m.dmDisplayFrequency, BitsPerPixel = (int)m.dmBitsPerPel };

    /// <summary>Every mode the driver offers for a display (in its current orientation).</summary>
    public static List<DisplayModeSpec> Modes(string device)
    {
        var output = new List<DisplayModeSpec>();
        var mode = DesktopNative.DEVMODE.New();
        for (int i = 0; i < 2000 && DesktopNative.EnumDisplaySettingsEx(device, i, ref mode, 0); i++)
        {
            output.Add(Spec(mode));
            mode = DesktopNative.DEVMODE.New();
        }
        return output;
    }

    /// <summary>Every row, for every display.</summary>
    public static (List<DisplayDevice> Displays, List<DisplayOption> Options) Options()
    {
        var displays = Displays();
        return (displays, displays.SelectMany(d => Pick(d, Modes(d.Device))).ToList());
    }

    // ---- Changing (never in the self-test) --------------------------------------------------------------

    private static DesktopNative.DEVMODE ModeFor(string device, DisplayModeSpec spec)
    {
        var mode = DesktopNative.DEVMODE.New();
        DesktopNative.EnumDisplaySettingsEx(device, DesktopNative.ENUM_CURRENT_SETTINGS, ref mode, 0);
        mode.dmPelsWidth = (uint)spec.Width;
        mode.dmPelsHeight = (uint)spec.Height;
        mode.dmBitsPerPel = (uint)spec.BitsPerPixel;
        mode.dmFields = DesktopNative.DM_PELSWIDTH | DesktopNative.DM_PELSHEIGHT | DesktopNative.DM_BITSPERPEL;
        if (spec.Frequency > 1) { mode.dmDisplayFrequency = (uint)spec.Frequency; mode.dmFields |= DesktopNative.DM_DISPLAYFREQUENCY; }
        return mode;
    }

    /// <summary>Asks the driver whether it would take the mode (CDS_TEST): nothing changes. 0 = yes.</summary>
    internal static int Test(string device, DisplayModeSpec spec)
    {
        var test = ModeFor(device, spec);
        return DesktopNative.ChangeDisplaySettingsEx(device, ref test, IntPtr.Zero, DesktopNative.CDS_TEST, IntPtr.Zero);
    }

    /// <summary>Sets modes on several displays at once (queued with CDS_NORESET, then applied together). Each is tested
    /// first. Returns how many changed, or a problem.</summary>
    public static (int Changed, string? Problem) Apply(IReadOnlyList<(string Device, DisplayModeSpec Spec)> changes)
    {
        foreach (var (device, spec) in changes)
        {
            if (Test(device, spec) != DesktopNative.DISP_CHANGE_SUCCESSFUL) return (0, $"{spec.Label} isn't available on that display right now");
        }
        int changed = 0;
        foreach (var (device, spec) in changes)
        {
            var mode = ModeFor(device, spec);
            int r = DesktopNative.ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, DesktopNative.CDS_UPDATEREGISTRY | DesktopNative.CDS_NORESET, IntPtr.Zero);
            if (r == DesktopNative.DISP_CHANGE_SUCCESSFUL || r == DesktopNative.DISP_CHANGE_RESTART) changed++;
        }
        if (changed > 0) DesktopNative.ChangeDisplaySettingsEx(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        return changed == changes.Count ? (changed, null) : (changed, "Windows refused some of the changes");
    }

    /// <summary>A preset's changes for the displays that are connected now.</summary>
    public static List<(string Device, DisplayModeSpec Spec)> Changes(Dictionary<string, DisplayModeSpec> preset, IEnumerable<DisplayDevice> connected) =>
        connected.Where(d => preset.ContainsKey(d.Key)).Select(d => (d.Device, preset[d.Key])).ToList();

    /// <summary>"Keep these display settings?" for 15 seconds; reverts to `before` unless kept (or if the dialog can't be
    /// seen). `after` runs on the UI thread with whether they were kept.</summary>
    public static void ConfirmOrRevert(IReadOnlyList<(string Device, DisplayModeSpec Spec)> before, Action<bool>? after = null)
    {
        int seconds = 15;
        var heading = new TextBlock { Text = "Keep these display settings?", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        void Update() => text.Text = CountdownText(seconds);
        Update();
        var keep = new Button { Content = "Keep changes", IsDefault = true, MinWidth = 120, Margin = new Thickness(0, 0, 8, 0) };
        keep.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        var revert = new Button { Content = "Revert", IsCancel = true, MinWidth = 100 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { keep, revert } };
        var window = new Window
        {
            Title = "Display settings", Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = true, ThemeMode = ThemeMode.System,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 14,
            Content = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Children = { heading, text, buttons } },
        };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/SettingsTheme.xaml") });
        window.SetResourceReference(Window.BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush");
        window.SourceInitialized += (_, _) => Dwm.ApplyMica(new System.Windows.Interop.WindowInteropHelper(window).Handle, Dwm.AppsUseDarkTheme());
        bool kept = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => { seconds--; Update(); if (seconds <= 0) window.Close(); };
        keep.Click += (_, _) => { kept = true; window.Close(); };
        revert.Click += (_, _) => window.Close();
        window.Closed += (_, _) =>
        {
            timer.Stop();
            if (!kept) Apply(before);
            after?.Invoke(kept);
        };
        timer.Start();
        window.Show();
        Win32.ForceForeground(new System.Windows.Interop.WindowInteropHelper(window).Handle);
        window.Activate();
    }

    /// <summary>The 15-second message, for the self-test.</summary>
    internal static string CountdownText(int seconds) => $"Keep these display settings? They go back in {seconds} second{(seconds == 1 ? "" : "s")}.";
}
