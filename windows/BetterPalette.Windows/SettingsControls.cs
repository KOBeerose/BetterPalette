// Building blocks for the Settings window, in the shape of the Windows Community Toolkit's SettingsCard
// (what PowerToys Settings is made of): an icon, a header, a description and the control on the right.
// Drawn by the templates in SettingsTheme.xaml with the Fluent theme's own brushes, so light and dark mode
// and the accent colour follow Windows. No packages: plain WPF on .NET 10's Fluent theme.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public class SettingsCard : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(string), typeof(SettingsCard), new PropertyMetadata(""));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(nameof(Description), typeof(object), typeof(SettingsCard), new PropertyMetadata(null));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(SettingsCard), new PropertyMetadata(""));
    /// <summary>Extra words the settings search should match ("hotkey shortcut keyboard").</summary>
    public static readonly DependencyProperty KeywordsProperty = DependencyProperty.Register(nameof(Keywords), typeof(string), typeof(SettingsCard), new PropertyMetadata(""));
    /// <summary>Content below the header row, full width (lists, multi-line boxes).</summary>
    public static readonly DependencyProperty BodyProperty = DependencyProperty.Register(nameof(Body), typeof(object), typeof(SettingsCard), new PropertyMetadata(null));

    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public object? Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <summary>A Segoe Fluent Icons code point.</summary>
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string Keywords { get => (string)GetValue(KeywordsProperty); set => SetValue(KeywordsProperty, value); }
    public object? Body { get => GetValue(BodyProperty); set => SetValue(BodyProperty, value); }
}

/// <summary>A left-pane entry: a glyph and a label. The page it opens is its Tag.</summary>
public sealed record NavEntry(string Id, string Title, string Glyph);

/// <summary>A settings-search hit: the card's header, its page, and the card to bring into view.</summary>
public sealed record SettingsSearchHit(string Header, string Page, string Glyph, SettingsCard Card)
{
    public override string ToString() => Header;
}
