// Brand Icons mode (the Mac's .logos): simple-icons searched by name, slug and alias, shown as a grid of logo tiles
// with the name under each (PaletteWindow.Grids.cs draws the tiles' images), and Copy SVG, Copy PNG, Paste SVG and
// Copy Brand Colour. The catalogue loads the first time the mode opens.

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
        // Text only: a tile's logo comes from the grid's bounded image cache when the tile is drawn.
        rows = hits.Select(h => new Row { Title = h.Title }).ToList();
        UseGridTiles(rows.Count > 0 ? LogoTiles : null);
        if (rows.Count == 0) rows.Add(new Row { Title = LogoCatalog.All.Count == 0 ? "No logos bundled (build.ps1 packs them from .examples\\simple-icons)" : $"No logo named like “{q}”", Glyph = GlyphSearch });
    }

    /// <summary>The footer pill: how many logos, and the selected one's brand colour and slug (the Mac's preview pane
    /// shows them; the grid has no pane).</summary>
    private string LogoFooter()
    {
        if (LogoCatalog.All.Count == 0 || hits.Count == 0) return "Brand Icons";
        var count = $"{hits.Count:N0} logo{(hits.Count == 1 ? "" : "s")}";
        return SelectedHit is { Kind: Kind.Logo } hit && LogoCatalog.All.TryGetValue(hit.Action[5..], out var logo) ? $"{count} · #{logo.Hex} · {logo.Slug}" : count;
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
