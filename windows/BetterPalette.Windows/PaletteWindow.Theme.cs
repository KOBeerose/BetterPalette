// The palette's theme (ROADMAP 6.28, PaletteTheme.cs): swapped when the settings or Windows' app mode or accent change,
// almost always while the palette is hidden (cloaked), so the next show draws in the new colours with nothing left to do
// and no keystroke pays for it. One swap = one merged dictionary replaced (the XAML's DynamicResources re-resolve once),
// the backdrop's tint and dark-mode flag, the custom-drawn list's laid-out text dropped, and the few things built once in
// code (the clipboard filter bar, Quick Look) recoloured or rebuilt on their next use.

using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;

    /// <summary>How many times the theme was swapped (tests: a show or a keystroke never swaps it).</summary>
    internal int ThemeSwaps { get; private set; }

    /// <summary>Makes the theme the settings ask for current, if it isn't already (`force`: at startup).</summary>
    internal void ApplyTheme(bool force = false)
    {
        var next = PaletteTheme.Resolve(Settings.Data);
        if (!force && ReferenceEquals(next, PaletteTheme.Current) && Resources.MergedDictionaries.Count > 0) return;
        ThemeSwaps++;
        var old = PaletteTheme.Current;
        PaletteTheme.Use(next);
        if (Resources.MergedDictionaries.Count == 0) Resources.MergedDictionaries.Add(next.Resources);
        else Resources.MergedDictionaries[0] = next.Resources;
        ApplyBackdrop(Settings.Data.Translucency);
        Results.ThemeChanged(old);
        if (filterSegments.Count > 0) UpdateFilterBar();
        QuickLookThemeChanged();
        gridCache?.Clear(); // brand icons are drawn in a colour that reads on the background (LogoCatalog.DisplayColor)
        if (shown) Refresh(keepSelection: true); // rare: the theme changed with the palette open (inlines in the old colours)
        // Hidden (the usual case): the text the list lays out once and reuses (accessories, headers, glyphs, keycaps) is
        // laid out again in the new colours now, by the warm-up's few queries at idle, not by the next keystrokes.
        else if (!force && typingWarmed)
        {
            typingWarmed = false;
            WarmTyping();
        }
    }

    /// <summary>Windows' app mode or accent changed (Settings → Personalization → Colours): the palette follows when it's
    /// set to. Top-level windows get the broadcast even while cloaked.</summary>
    private IntPtr ThemeHook(IntPtr window, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DWMCOLORIZATIONCOLORCHANGED
            || (msg == Win32.WM_SETTINGCHANGE && lParam != IntPtr.Zero && System.Runtime.InteropServices.Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet"))
        {
            if (Settings.Data.Theme is not ("light" or "dark") || Settings.Data.Accent == "system") Dispatcher.BeginInvoke(() => ApplyTheme());
        }
        return IntPtr.Zero;
    }

    private void HookThemeChanges() => HwndSource.FromHwnd(hwnd)?.AddHook(ThemeHook);

    // ---- Self-test ------------------------------------------------------------------------------------------------

    /// <summary>The brush a XAML key resolves to now, as the window's elements see it.</summary>
    internal Brush? TestThemeBrush(string key) => TryFindResource(key) as Brush;

    /// <summary>The colour an element of the window shows now (SearchBox's text, the action panel's fill…).</summary>
    internal Color? TestElementColor(string name, string property) =>
        (FindName(name) as FrameworkElement)?.GetValue(property switch
        {
            "Foreground" => System.Windows.Controls.Control.ForegroundProperty,
            "Background" => System.Windows.Controls.Border.BackgroundProperty,
            _ => throw new ArgumentException(property),
        }) is SolidColorBrush b ? b.Color : null;

    internal Color RootTint => Root.Background is SolidColorBrush b ? b.Color : Colors.Transparent;
}
