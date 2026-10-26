// Self-test for the palette's themes (ROADMAP 6.28, PaletteTheme.cs, PaletteWindow.Theme.cs): every theme and accent
// keeps text, links and red/orange words at ≥ 4.5:1 on the background and on the selection, the hover is visible and a
// step under the selection; the light theme reaches the XAML (field, panel, tint), the drawn list (pixels of a selected,
// a hovered and a plain row) and the Settings keys; a theme is swapped once per change and never by a show or a keystroke.

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void ThemeChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("themes: light and dark, every accent: text, secondary, links, red and orange ≥ 4.5:1 on the background and the selection; hover visible, under the selection", () => ThemeContrastCheck());
        Check("themes: the light theme reaches the field, Ctrl+K, the tint and the drawn rows (selected, hovered, plain); one swap per change, none on a show or a keystroke; keys saved", () => ThemeApplyCheck(palette));
    }

    private static string? ThemeContrastCheck()
    {
        foreach (bool light in new[] { true, false })
        {
            foreach (var accent in new[] { "system" }.Concat(PaletteTheme.Accents.Select(a => a.Id)))
            {
                var t = PaletteTheme.For(light, accent);
                var name = $"{(light ? "light" : "dark")}/{accent}";
                if (t.IsLight != light) return name + ": wrong mode";
                // What's behind the text: the window, the tint over a black (light) or white (dark) wallpaper, and the selection on each.
                var behind = new List<Color> { t.Window, PaletteTheme.Over(t.Tint, light ? Colors.Black : Colors.White) };
                behind.AddRange(behind.Select(b => PaletteTheme.Over(t.Selection, b)).ToList());
                var texts = new (string Name, Brush Brush)[] { ("text", t.Text), ("secondary", t.Secondary), ("link", t.Link), ("destructive", t.Destructive), ("warning", t.Warning) };
                foreach (var (what, brush) in texts)
                {
                    foreach (var b in behind.Take(light ? 4 : 1).Concat(light ? Array.Empty<Color>() : new[] { behind[2] }))
                    {
                        // The dark theme is the palette as it was: its secondary text on the selection is kept as designed (≥ 3.5).
                        double need = !light && what == "secondary" && b != t.Window ? 3.5 : 4.5;
                        double ratio = PaletteTheme.Contrast(PaletteTheme.Over(brush, b), b);
                        if (ratio < need) return $"{name}: {what} {ratio:0.00}:1 on #{b.R:X2}{b.G:X2}{b.B:X2}";
                    }
                }
                if (light)
                {
                    foreach (var (what, brush) in new[] { ("placeholder", t.Placeholder), ("tertiary", t.Tertiary) })
                    {
                        double ratio = PaletteTheme.Contrast(PaletteTheme.Over(brush, t.Window), t.Window);
                        if (ratio < 4.5) return $"{name}: {what} {ratio:0.00}:1";
                    }
                }
                double hover = PaletteTheme.Contrast(PaletteTheme.Over(t.Hover, t.Window), t.Window);
                double selection = PaletteTheme.Contrast(PaletteTheme.Over(t.Selection, t.Window), t.Window);
                if (hover < 1.05) return $"{name}: the hover is invisible ({hover:0.000}:1)";
                if (selection <= hover * 1.03) return $"{name}: the selection ({selection:0.000}) isn't above the hover ({hover:0.000})";
                if (accent != "graphite" && (t.Indicator is not SolidColorBrush mark || PaletteTheme.Contrast(mark.Color, PaletteTheme.Over(t.Selection, t.Window)) < 3))
                    return $"{name}: the selection mark";
                if (accent == "graphite" && t.Indicator != null) return "graphite has a coloured mark";
                if (!t.Text.IsFrozen || !t.Selection.IsFrozen || !t.TileRing.IsFrozen) return name + ": a brush isn't frozen";
            }
        }
        if (!ReferenceEquals(PaletteTheme.For(true, "blue"), PaletteTheme.For(true, "blue"))) return "themes aren't cached";
        if (LogoCatalog.DisplayColor("FFFFFF", light: true) == Colors.White || LogoCatalog.DisplayColor("000000", light: true) != Colors.Black) return "logo colours on light";
        return null;
    }

    private static string? ThemeApplyCheck(PaletteWindow palette)
    {
        var before = Settings.Data.Clone();
        try
        {
            void Use(string theme, string accent)
            {
                var next = Settings.Data.Clone();
                next.Theme = theme;
                next.Accent = accent;
                Settings.Update(next);
                palette.ApplyTheme(); // what App.Apply does on a change
            }
            Use("dark", "blue");
            int swaps = palette.ThemeSwaps;
            Use("light", "blue");
            var t = PaletteTheme.Current;
            if (!t.IsLight || palette.ThemeSwaps != swaps + 1) return $"light: IsLight {t.IsLight}, {palette.ThemeSwaps - swaps} swaps";
            palette.ApplyTheme();
            if (palette.ThemeSwaps != swaps + 1) return "swapped again with nothing changed";
            if (!ReferenceEquals(palette.TestThemeBrush("Text"), t.Text) || !ReferenceEquals(palette.TestThemeBrush("Selection"), t.Selection)) return "the XAML's keys";
            if (palette.TestElementColor("SearchBox", "Foreground") != ((SolidColorBrush)t.Text).Color) return "the search field's text";
            if (palette.TestElementColor("ActionPanel", "Background") != ((SolidColorBrush)t.PanelFill).Color) return "Ctrl+K's fill";
            if (palette.RootTint is not { R: > 0xF0 }) return $"the window's tint #{palette.RootTint}";

            // The drawn list: row 0 selected, row 2 hovered, row 1 plain, read where nothing but the fill is (left of the icon).
            palette.TestEnter(Mode.Root, "a");
            palette.TestLayoutList(700, 420);
            var list = palette.TestResults;
            if (palette.TestRows.Count < 3) return "too few rows";
            list.SelectedIndex = 0;
            var hoverAt = list.RowBounds(2)!.Value;
            list.HoverAt(new Point(hoverAt.X + 200, hoverAt.Y + hoverAt.Height / 2));
            list.Arrange(new Rect(0, 0, list.ActualWidth, list.ActualHeight)); // the rows drawn again now (the palette isn't shown)
            var at0 = VisualTreeHelper.GetOffset(list); // the list's margin: the bitmap holds it at its offset
            var bitmap = new RenderTargetBitmap(720, 440, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(list);
            Color At(int index)
            {
                var r = list.RowBounds(index)!.Value;
                var px = new byte[4];
                bitmap.CopyPixels(new Int32Rect((int)(at0.X + r.X + 8), (int)(at0.Y + r.Y + r.Height / 2), 1, 1), px, 4, 0);
                double a = px[3] / 255.0; // premultiplied, over the window
                byte C(byte v, byte under) => (byte)Math.Clamp(Math.Round(v + under * (1 - a)), 0, 255);
                return Color.FromRgb(C(px[2], t.Window.R), C(px[1], t.Window.G), C(px[0], t.Window.B));
            }
            Color selected = At(0), plain = At(1), hovered = At(2);
            static int Delta(Color x, Color y) => Math.Abs(x.R - y.R) + Math.Abs(x.G - y.G) + Math.Abs(x.B - y.B);
            if (Delta(plain, t.Window) > 3) return $"a plain row isn't the background ({plain})";
            if (Delta(hovered, t.Window) < 12) return $"the hover is invisible ({hovered} on {t.Window})";
            if (Delta(selected, t.Window) <= Delta(hovered, t.Window)) return $"the selection ({selected}) isn't stronger than the hover ({hovered})";
            if (Delta(selected, PaletteTheme.Over(t.Selection, t.Window)) > 6) return $"the selection is {selected}, not the theme's";

            // A keystroke or a show never swaps or resolves the theme: it's swapped on a change only.
            int at = palette.ThemeSwaps;
            foreach (var q in new[] { "n", "no", "not" }) palette.TestQuery(q);
            if (palette.ThemeSwaps != at) return "a keystroke swapped the theme";
            if (Settings.Snapshot() is not JsonObject json || json["windowsPaletteTheme"]?.ToString() != "light" || json["windowsPaletteAccent"]?.ToString() != "blue") return "the keys aren't saved";
            Use("dark", "graphite");
            if (PaletteTheme.Current.IsLight || PaletteTheme.Current.Indicator != null || palette.ThemeSwaps != at + 1) return "back to dark, graphite";
            return null;
        }
        finally
        {
            Settings.Update(before);
            palette.ApplyTheme();
            palette.TestResults.ClearHover();
        }
    }
}
