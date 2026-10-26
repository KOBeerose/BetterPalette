// Settings → Palette → Appearance: the palette's theme and accent (ROADMAP 6.28, PaletteTheme.cs), built in code with the
// existing card helpers below the translucency card. Keys: windowsPaletteTheme, windowsPaletteAccent.

using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private ComboBox? themeBox, accentBox;

    /// <summary>Once, from BuildFeatureCards.</summary>
    private void BuildThemeCards()
    {
        var s = Settings.Data;
        themeBox = Choice(190, ("system", "Use Windows' mode"), ("light", "Light"), ("dark", "Dark"));
        Pick(themeBox, s.Theme);
        themeBox.SelectionChanged += (_, _) => Change(d => d.Theme = (string)((ComboBoxItem)themeBox.SelectedItem).Tag);
        accentBox = Choice(190, new[] { ("system", "Windows' accent") }.Concat(PaletteTheme.Accents.Select(a => (a.Id, a.Name))).ToArray());
        Pick(accentBox, s.Accent);
        accentBox.SelectionChanged += (_, _) => Change(d => d.Accent = (string)((ComboBoxItem)accentBox.SelectedItem).Tag);
        var theme = Card("Theme", "",
            "Light or dark: as Windows' apps are (Settings → Personalization → Colours), or always one of them. It changes while the palette is closed, so it opens in the new colours.",
            "theme light dark mode appearance colours colors palette night", themeBox);
        var accent = Card("Accent colour", "\uE771",
            "The selected row's mark, the selected tile's ring and links. Windows' accent follows the one you picked in Windows; Graphite keeps the palette grey.",
            "accent colour color highlight selection tint blue purple pink red orange green teal graphite", accentBox);
        int at = CardOf(TranslucencyBox) is { } translucency ? PagePalette.Children.IndexOf(translucency) + 1 : PagePalette.Children.Count;
        PagePalette.Children.Insert(at, accent);
        PagePalette.Children.Insert(at, theme);
    }

    /// <summary>The theme choices as the settings hold them now (RefreshFeatureCards, under `loading`).</summary>
    private void RefreshThemeCards()
    {
        if (themeBox == null || accentBox == null) return;
        Pick(themeBox, Settings.Data.Theme);
        Pick(accentBox, Settings.Data.Accent);
    }
}
