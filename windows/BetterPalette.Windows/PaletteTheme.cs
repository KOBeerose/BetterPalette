// The palette's colours (ROADMAP 6.28, Windows first): light or dark, following Windows' app mode by default, and an
// accent (Windows' own, or a preset) for the selection, focus and links. Everything the palette paints comes from one
// PaletteTheme of frozen brushes and pens:
// - the custom-drawn list (ResultsList) and the code that builds inlines read PaletteTheme.Current's fields directly;
// - the XAML's brushes are DynamicResources into one ResourceDictionary per theme, swapped in one go
//   (PaletteWindow.ApplyTheme), so a change re-resolves the window once. Nothing is looked up per keystroke.
// The theme is swapped when it changes (Settings, or WM_SETTINGCHANGE / WM_DWMCOLORIZATIONCOLORCHANGED from Windows),
// normally while the palette is hidden and cloaked: the next show draws in the new colours with no extra work, and
// a keystroke never pays for a switch. Themes are cached by (light, accent), so switching back allocates nothing.
//
// Dark is the palette as it always was (Raycast's colours). Light is designed for a light background, not inverted:
// text, secondary text, links and red/orange words keep ≥ 4.5:1 against the background and the selection (checked by
// SelfTestChecks.Themes.cs for every accent), the hover overlay is a step under the selection, and the panels are white.
// The accent's shades are Windows' own (AccentPalette: Light2 on dark, Dark1 on light; links Light3 / Dark2, as WinUI's
// AccentFillColorDefault and AccentTextFillColorPrimary) or a preset's, pushed to the contrast they need.
//
// Keys: windowsPaletteTheme ("system" | "light" | "dark"), windowsPaletteAccent ("system" | a preset id). The Mac has no
// theme keys yet (its palette follows the system appearance), so both are Windows-only.

using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;

namespace BetterPalette;

public sealed partial class SettingsData
{
    /// <summary>"system" (Windows' app mode), "light" or "dark".</summary>
    [JsonPropertyName("windowsPaletteTheme")] public string Theme { get; set; } = "system";
    /// <summary>"system" (Windows' accent colour) or one of PaletteTheme.Accents' ids.</summary>
    [JsonPropertyName("windowsPaletteAccent")] public string Accent { get; set; } = "system";
}

public sealed class PaletteTheme
{
    /// <summary>The presets: id, the name in Settings, the base colour (Windows' own accent swatches); graphite is neutral.</summary>
    public static readonly (string Id, string Name, Color Base)[] Accents =
    {
        ("blue", "Blue", Color.FromRgb(0x00, 0x78, 0xD4)),
        ("purple", "Purple", Color.FromRgb(0x87, 0x64, 0xB8)),
        ("pink", "Pink", Color.FromRgb(0xE3, 0x00, 0x8C)),
        ("red", "Red", Color.FromRgb(0xE8, 0x11, 0x23)),
        ("orange", "Orange", Color.FromRgb(0xF7, 0x63, 0x0C)),
        ("green", "Green", Color.FromRgb(0x10, 0x89, 0x3E)),
        ("teal", "Teal", Color.FromRgb(0x03, 0x83, 0x87)),
        ("graphite", "Graphite", Color.FromRgb(0x7A, 0x75, 0x74)),
    };

    private static readonly Dictionary<string, PaletteTheme> made = new();

    /// <summary>The theme the palette draws with now. Set by PaletteWindow.ApplyTheme only.</summary>
    public static PaletteTheme Current { get; private set; } = Make(light: false, Shades("blue"));

    public bool IsLight { get; }
    /// <summary>"light|#RRGGBB…": two themes with the same key look the same.</summary>
    public string Key { get; }

    /// <summary>The window: opaque, and the tint over the acrylic (about 86% dark, 92% light, so text keeps its contrast).</summary>
    public Color Window { get; }
    public Color Tint { get; }
    public Brush Background { get; }
    public Brush TintBrush { get; }

    public Brush Text { get; }
    public Brush Secondary { get; }
    public Brush Tertiary { get; }
    public Brush Placeholder { get; }
    public Brush Glyph { get; }
    public Brush Label80 { get; }
    public Brush CapText { get; }
    public Brush TileTitle { get; }
    public Brush FooterPillText { get; }
    public Brush SectionText { get; }
    public Brush DetailText { get; }

    public Brush Selection { get; }
    /// <summary>The accent mark at the selected row's left edge (WinUI's selection pill); null for graphite.</summary>
    public Brush? Indicator { get; }
    public Brush Hover { get; }
    public Pen HoverRing { get; }
    public Brush CapFill { get; }
    public Brush CapBorder { get; }
    public Pen CapBorderPen { get; }
    public Brush Hairline { get; }
    public Brush Disc { get; }
    public Brush DiscSelected { get; }
    public Brush TileFill { get; }
    public Brush TileSelected { get; }
    /// <summary>The selected tile's ring: the focus, in the accent.</summary>
    public Pen TileRing { get; }

    public Brush PillFill { get; }
    public Brush PillBorder { get; }
    public Brush HintHover { get; }
    public Brush LeftPillHover { get; }
    public Brush ChipFill { get; }
    public Brush ChipHover { get; }
    public Brush BarFill { get; }
    public Brush BarBorder { get; }
    public Brush SegmentSelected { get; }
    public Brush SegmentHover { get; }
    public Brush PreviewFill { get; }
    public Brush PreviewBorder { get; }
    public Brush InfoRule { get; }
    public Brush PanelFill { get; }
    public Brush PanelBorder { get; }
    public Brush TextSelection { get; }

    public Brush Link { get; }
    public Brush Destructive { get; }
    public Brush Warning { get; }
    public Brush DiffRemoved { get; }
    public Brush DiffAdded { get; }
    public Brush DiffAddedBack { get; }
    public Brush FindMatch { get; }
    public Brush FindCurrent { get; }
    public Brush AiChipFill { get; }
    public Brush AiChipHover { get; }
    public Brush AiChipBorder { get; }
    public Brush AiCloseHover { get; }
    public Brush CodeBack { get; }
    public Pen SwatchBorder { get; }
    public Brush HudFill { get; }
    public Brush HudBorder { get; }
    /// <summary>SVG's currentColor (extension icons drawn in the text colour).</summary>
    public Color IconInk { get; }
    /// <summary>The window's edge on Windows 11 (COLORREF 0x00BBGGRR).</summary>
    public int BorderColorRef { get; }

    /// <summary>XAML's keys (PaletteWindow.xaml's DynamicResources), built once per theme.</summary>
    public ResourceDictionary Resources => resources ??= MakeResources();
    private ResourceDictionary? resources;

    /// <summary>The accent's shades: for a dark background (fill, text) and a light one.</summary>
    internal readonly record struct AccentShades(Color DarkFill, Color DarkText, Color LightFill, Color LightText, bool Neutral, string Id);

    private PaletteTheme(bool light, AccentShades accent)
    {
        IsLight = light;
        Window = light ? Color.FromRgb(0xF9, 0xF9, 0xFB) : Color.FromRgb(0x1C, 0x1C, 0x1E);
        Tint = light ? Color.FromArgb(0xEB, 0xF9, 0xF9, 0xFB) : Color.FromArgb(0xDB, 0x1C, 0x1C, 0x1E);
        Background = B(Window);
        TintBrush = B(Tint);
        // The worst case behind the tint (black or white wallpaper): the background every contrast is checked against.
        var worst = light ? Over(Tint, Colors.Black) : Window;

        // Overlays: white on dark, black on light, at the dark palette's strengths (a little stronger on light, where
        // the eye needs more to see a step).
        Color Veil(byte darkAlpha, byte lightAlpha) => light ? Color.FromArgb(lightAlpha, 0, 0, 0) : Color.FromArgb(darkAlpha, 0xFF, 0xFF, 0xFF);
        var fill = light ? accent.LightFill : accent.DarkFill;
        Selection = B(accent.Neutral ? Veil(0x1A, 0x14) : WithAlpha(fill, light ? (byte)0x24 : (byte)0x30));
        var selected = Over(Selection, worst); // the darkest (light) or the most tinted (dark) a row's background gets
        Indicator = accent.Neutral ? null : B(EnsureContrast(fill, selected, 3));

        // Text: light keeps 4.5:1 on a selected row over the worst wallpaper, whatever the accent; dark is the palette's
        // own greys, its secondary lifted only where a strong accent's selection would take it under 3.5:1.
        Color ink = light ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF2, 0xF2, 0xF2);
        var secondary = light ? EnsureContrast(Color.FromRgb(0x5E, 0x5E, 0x65), selected, 4.5) : EnsureContrast(Color.FromRgb(0x8E, 0x8E, 0x93), selected, 3.5);
        IconInk = ink;
        Text = B(ink);
        Secondary = B(secondary);
        Tertiary = B(light ? EnsureContrast(Color.FromRgb(0x6B, 0x6B, 0x72), worst, 4.5) : Color.FromRgb(0x6C, 0x6C, 0x70));
        Placeholder = B(light ? EnsureContrast(Color.FromRgb(0x6B, 0x6B, 0x72), worst, 4.5) : Color.FromRgb(0x63, 0x63, 0x66));
        Glyph = B(light ? Color.FromRgb(0x3A, 0x3A, 0x3C) : Color.FromRgb(0xD1, 0xD1, 0xD6));
        Label80 = B(WithAlpha(ink, 0xCC));
        CapText = B(WithAlpha(ink, 0xD9));
        TileTitle = B(WithAlpha(ink, 0xD9));
        FooterPillText = B(WithAlpha(ink, 0xBF));
        SectionText = B(light ? secondary : Color.FromRgb(0x8C, 0x8C, 0x8C));
        DetailText = B(light ? Color.FromRgb(0x2C, 0x2C, 0x2E) : Color.FromRgb(0xE5, 0xE5, 0xEA));
        Hover = B(Veil(0x0D, 0x0A));
        HoverRing = P(Veil(0x47, 0x40), 1);
        CapFill = B(Veil(0x12, 0x0A));
        CapBorder = B(Veil(0x29, 0x24));
        CapBorderPen = P(Veil(0x29, 0x24), 1);
        Hairline = B(Veil(0x26, 0x1F));
        Disc = B(light ? Color.FromRgb(0xE8, 0xE8, 0xEC) : Color.FromRgb(0x30, 0x30, 0x32));
        DiscSelected = B(light ? Color.FromRgb(0xD6, 0xD6, 0xDC) : Color.FromRgb(0x4A, 0x4A, 0x4D));
        TileFill = B(Veil(0x0C, 0x08));
        TileSelected = B(Veil(0x17, 0x10));
        TileRing = P(accent.Neutral ? Veil(0xD9, 0xB3) : EnsureContrast(fill, Window, 3), light ? 2 : 1.5);

        PillFill = B(Veil(0x0F, 0x08));
        PillBorder = B(Veil(0x1A, 0x14));
        HintHover = B(Veil(0x14, 0x0F));
        LeftPillHover = B(Veil(0x1F, 0x14));
        ChipFill = B(Veil(0x1A, 0x0F));
        ChipHover = B(Veil(0x2E, 0x1A));
        BarFill = B(Veil(0x0D, 0x0D));
        BarBorder = B(Veil(0x1A, 0x14));
        SegmentSelected = B(light ? Colors.White : Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        SegmentHover = B(Veil(0x10, 0x0A));
        PreviewFill = B(Veil(0x09, 0x05));
        PreviewBorder = B(Veil(0x1A, 0x14));
        InfoRule = B(Veil(0x14, 0x12));
        PanelFill = B(light ? Color.FromArgb(0xFC, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xFA, 0x21, 0x21, 0x21));
        PanelBorder = B(Veil(0x24, 0x1F));
        TextSelection = B(fill);

        Link = B(EnsureContrast(light ? accent.LightText : accent.DarkText, selected, 4.5));
        Destructive = B(EnsureContrast(light ? Color.FromRgb(0xC4, 0x2B, 0x1C) : Color.FromRgb(0xFF, 0x6B, 0x63), selected, 4.5));
        Warning = B(EnsureContrast(light ? Color.FromRgb(0x9D, 0x5D, 0x00) : Color.FromRgb(0xFF, 0x9F, 0x0A), selected, 4.5));
        DiffRemoved = B(light ? Color.FromRgb(0xC4, 0x2B, 0x1C) : Color.FromRgb(0xFF, 0x7B, 0x72));
        DiffAdded = B(light ? Color.FromRgb(0x0F, 0x6B, 0x26) : Color.FromRgb(0x7E, 0xE7, 0x87));
        DiffAddedBack = B(light ? Color.FromArgb(0x24, 0x2E, 0xA0, 0x43) : Color.FromArgb(0x30, 0x2E, 0xA0, 0x43));
        FindMatch = B(light ? Color.FromArgb(0x80, 0xFF, 0xD6, 0x0A) : Color.FromArgb(0x70, 0xFF, 0xD6, 0x0A));
        FindCurrent = B(Color.FromRgb(0xFF, 0x9F, 0x0A));
        AiChipFill = B(Veil(0x2E, 0x0F));
        AiChipHover = B(Veil(0x42, 0x1A));
        AiChipBorder = B(Veil(0x40, 0x26));
        AiCloseHover = B(Veil(0x33, 0x1A));
        CodeBack = B(Veil(0x14, 0x0D));
        SwatchBorder = P(Veil(0x40, 0x33), 1);
        HudFill = B(light ? Color.FromArgb(0xF5, 0xFB, 0xFB, 0xFD) : Color.FromArgb(0xF0, 0x26, 0x26, 0x28));
        HudBorder = B(Veil(0x30, 0x1F));
        BorderColorRef = light ? 0x00D5D5D5 : 0x00303030;
        Key = $"{(light ? "light" : "dark")}|{accent.Id}|{Hex(accent.DarkFill)}{Hex(accent.LightFill)}";
    }

    private ResourceDictionary MakeResources()
    {
        var d = new ResourceDictionary
        {
            ["Text"] = Text, ["Secondary"] = Secondary, ["Tertiary"] = Tertiary, ["Placeholder"] = Placeholder, ["Label80"] = Label80,
            ["CapInk"] = CapText,["FooterPillText"] = FooterPillText, ["SectionText"] = SectionText, ["DetailText"] = DetailText,
            ["Hairline"] = Hairline, ["Selection"] = Selection, ["Indicator"] = Indicator ?? Brushes.Transparent,
            ["CapFill"] = CapFill, ["CapBorder"] = CapBorder, ["PillFill"] = PillFill, ["PillBorder"] = PillBorder,
            ["HintHover"] = HintHover, ["LeftPillHover"] = LeftPillHover, ["ChipFill"] = ChipFill, ["ChipHover"] = ChipHover,
            ["BarFill"] = BarFill, ["BarBorder"] = BarBorder, ["PreviewFill"] = PreviewFill, ["PreviewBorder"] = PreviewBorder,
            ["InfoRule"] = InfoRule, ["PanelFill"] = PanelFill, ["PanelBorder"] = PanelBorder, ["TextSelection"] = TextSelection,
            ["Link"] = Link, ["Destructive"] = Destructive,
        };
        return d;
    }

    // ---- Choosing ---------------------------------------------------------------------------------------------------

    /// <summary>The theme the settings ask for now (Windows' app mode and accent read from the registry: microseconds).
    /// Test runs never follow the PC: "system" is dark with the blue accent there, so their pictures and pixels are stable.</summary>
    public static PaletteTheme Resolve(SettingsData s)
    {
        bool light = s.Theme switch
        {
            "light" => true,
            "dark" => false,
            _ => !Settings.IsTestRun && !Native.Dwm.AppsUseDarkTheme(),
        };
        return For(light, s.Accent);
    }

    public static PaletteTheme For(bool light, string accent) => Make(light, Shades(accent));

    private static PaletteTheme Make(bool light, AccentShades shades)
    {
        var key = $"{light}|{shades}";
        lock (made)
        {
            if (made.TryGetValue(key, out var theme)) return theme;
            if (made.Count > 16) made.Clear(); // the accent changed many times (Windows' own): only a few are ever live
            return made[key] = new PaletteTheme(light, shades);
        }
    }

    /// <summary>Makes `theme` the current one (PaletteWindow.ApplyTheme, which also swaps the XAML's dictionary).</summary>
    internal static void Use(PaletteTheme theme) => Current = theme;

    internal static AccentShades Shades(string accent)
    {
        if (accent == "system" || Accents.All(a => a.Id != accent))
        {
            if (!Settings.IsTestRun && SystemAccent() is { } system) return system;
            accent = "blue";
        }
        var (id, _, c) = Accents.First(a => a.Id == accent);
        // Windows' shades are lighter and darker steps of the same hue; mixing with white and black is close enough.
        return new AccentShades(Mix(c, Colors.White, 0.4), Mix(c, Colors.White, 0.6), Mix(c, Colors.Black, 0.12), Mix(c, Colors.Black, 0.4), id == "graphite", id);
    }

    /// <summary>Windows' accent palette (Settings → Personalization → Colours): 8 RGBA entries, Light3 … Dark3.</summary>
    private static AccentShades? SystemAccent()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (key?.GetValue("AccentPalette") is not byte[] { Length: >= 32 } p) return null;
            Color At(int i) => Color.FromRgb(p[i * 4], p[i * 4 + 1], p[i * 4 + 2]);
            return new AccentShades(At(1), At(0), At(4), At(5), false, "system");
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    // ---- Colour arithmetic (WCAG 2) --------------------------------------------------------------------------------

    public static double Luminance(Color c)
    {
        static double L(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }

    public static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>`top` composited over an opaque `under`.</summary>
    public static Color Over(Color top, Color under)
    {
        double a = top.A / 255.0;
        static byte C(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
        return Color.FromRgb(C(top.R * a + under.R * (1 - a)), C(top.G * a + under.G * (1 - a)), C(top.B * a + under.B * (1 - a)));
    }

    public static Color Over(Brush top, Color under) => top is SolidColorBrush s ? Over(s.Color, under) : under;

    public static Color Mix(Color a, Color b, double k) =>
        Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * k), (byte)Math.Round(a.G + (b.G - a.G) * k), (byte)Math.Round(a.B + (b.B - a.B) * k));

    /// <summary>`c`, pushed towards black (on a light background) or white (on a dark one) until it reaches `ratio`.</summary>
    public static Color EnsureContrast(Color c, Color background, double ratio)
    {
        var towards = Luminance(background) > 0.18 ? Colors.Black : Colors.White;
        for (int step = 0; step <= 20; step++)
        {
            var candidate = Mix(c, towards, step / 20.0);
            if (Contrast(candidate, background) >= ratio) return candidate;
        }
        return towards;
    }

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static string Hex(Color c) => $"{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Brush B(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen P(Color c, double thickness)
    {
        var p = new Pen(B(c), thickness);
        p.Freeze();
        return p;
    }
}
