// Brand Icons mode (the Mac's .logos): simple-icons searched by name, slug and alias, each row with its
// logo, a large preview with Name / Slug / Colour / Also known as / Source, and Copy SVG, Copy PNG,
// Paste SVG and Copy Brand Colour. The catalogue loads the first time the mode opens.

using System.Windows;
using System.Windows.Media;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    private CoreIndex? logoIndex;
    private List<Hit> logoAll = new();

    private void EnsureLogos()
    {
        if (logoIndex != null) return;
        var index = new CoreIndex();
        int count = LogoCatalog.Load(index);
        index.FinishLoading();
        logoIndex = index;
        loaded["logos"] = count;
        logoAll = LogoCatalog.All.Values.OrderBy(l => l.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(l => new Hit(Kind.Logo, l.Title, $"#{l.Hex} · {l.Slug}", "logo:" + l.Slug)).ToList();
    }

    private void RefreshLogos()
    {
        EnsureLogos();
        var q = Query.Trim();
        hits = q.Length == 0 ? logoAll : logoIndex!.Query(q, 200).Where(h => h.Kind == Kind.Logo).ToList();
        rows = hits.Select(LogoRow).ToList();
        if (rows.Count == 0) rows.Add(new Row { Title = LogoCatalog.All.Count == 0 ? "No logos bundled (build.ps1 packs them from .examples\\simple-icons)" : $"No logo named like “{q}”", Glyph = GlyphSearch });
    }

    private Row LogoRow(Hit hit)
    {
        var slug = hit.Action[5..];
        return new Row
        {
            Title = hit.Title, // the colour and slug are in the preview, as on the Mac
            Glyph = GlyphImage,
            LazyIcon = r =>
            {
                // Parsed at background priority, so typing never waits for a screenful of paths.
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
                {
                    if (LogoCatalog.All.TryGetValue(slug, out var logo) && LogoCatalog.Image(slug, LogoCatalog.DisplayColor(logo.Hex)) is { } image) r.Icon = image;
                });
            },
        };
    }

    private void ShowLogoDetail(Hit? hit)
    {
        DetailText.Visibility = Visibility.Collapsed;
        if (hit == null || !LogoCatalog.All.TryGetValue(hit.Action[5..], out var logo))
        {
            PreviewFrame.Visibility = Visibility.Collapsed;
            InfoPanel.Visibility = Visibility.Collapsed;
            return;
        }
        PreviewFrame.Visibility = Visibility.Visible;
        DetailImage.Source = LogoCatalog.Image(logo.Slug, LogoCatalog.DisplayColor(logo.Hex));
        InfoRows.ItemsSource = new List<InfoRow>
        {
            new("Name", logo.Title), new("Slug", logo.Slug), new("Colour", "#" + logo.Hex),
            new("Also known as", logo.Aliases.Length == 0 ? "—" : string.Join(", ", logo.Aliases)),
            new("Source", "simple-icons (CC0) · logos are trademarks of their owners"),
        };
        InfoPanel.Visibility = Visibility.Visible;
    }

    private List<PaletteAction> LogoActions(Hit hit)
    {
        var slug = hit.Action[5..];
        var hex = LogoCatalog.All.TryGetValue(slug, out var logo) ? logo.Hex : "";
        return new()
        {
            new("Copy SVG", "↵", () => { if (LogoCatalog.Svg(slug) is { } svg) Copy(svg, "SVG copied"); }),
            new("Copy PNG (512 px)", "Ctrl+↵", () =>
            {
                if (LogoCatalog.Png(slug, 512, hex) is not { } png) return;
                ClipboardHistory.CopyPng(png);
                HidePalette();
                Hud.Show("PNG copied");
            }),
            new("Paste SVG", "Shift+↵", () => { if (LogoCatalog.Svg(slug) is { } svg) PasteText(svg); }),
            new($"Copy Brand Colour #{hex}", "", () => Copy("#" + hex)),
        };
    }
}
