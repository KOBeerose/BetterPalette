// The built-in tile grids: Brand Icons (PARITY 21) and Search Screenshots (ROADMAP 5.24, PARITY 18). Both are drawn by
// ResultsList's tile mode (ResultsList.Tiles.cs), the one extension Grid views use, in the look of the Mac's svgl grid
// (macos/Sources/Extensions/ExtensionGrid.swift): rounded tiles with the picture inside and the name under it, the
// selected tile ringed, ← → ↑ ↓ moving in two dimensions. No per-tile visuals; only tiles on screen are drawn.
//
// - Rows carry text only. A tile's picture is asked for when the tile is drawn (GridTileImage) and made on the tile
//   workers (ExtensionTileCache): a logo's outline rendered in its colour at the tile's pixels, a screenshot's
//   Explorer thumbnail (else the file decoded small). Never on the UI thread, newest request first.
// - The pictures are an LRU capped at 24 MB, emptied when the palette hides or the mode is left; the workers end after
//   a few idle seconds; the parsed logo outlines go on hide too. Nothing of a grid stays in the hidden app.
// - Hooks elsewhere, one line each: Enter (LeaveGrid), HandleKey (HandleGridKey), HidePalette (GridsHidden),
//   UpdateFooter / DesktopFooter (LogoFooter, ScreenshotFooter), RefreshLogos / RefreshScreenshots (UseGridTiles).

using System.Windows.Input;
using System.Windows.Media;
using BetterPalette.Core;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>Brand Icons: 6 square tiles a line, the logo at about half the tile (svgl's grid on the Mac).</summary>
    private static readonly ResultsList.Tile[] LogoTiles = { new(6, 1, Fill: false, Inset: 0.26) };
    /// <summary>Screenshots: 4 tiles a line at 16:10, the whole picture shown (contain), a thin margin.</summary>
    private static readonly ResultsList.Tile[] ShotTiles = { new(4, 16 / 10.0, Fill: false, Inset: 0.04) };

    private ExtensionTileCache? gridCache;
    private bool builtInGrid; // Results.Tiles is one of ours (not an extension's)

    /// <summary>The refreshes' hook: these tiles (LogoTiles / ShotTiles) for the rows about to be shown, or null for a
    /// list (the "nothing found" row).</summary>
    private void UseGridTiles(ResultsList.Tile[]? style)
    {
        if (style == null)
        {
            if (!builtInGrid) return;
            builtInGrid = false;
            Results.TileImage = null;
            Results.Tiles = null;
            return;
        }
        gridCache ??= new ExtensionTileCache(Dispatcher, Results.InvalidateVisual);
        builtInGrid = true;
        Results.TileImage = GridTileImage;
        Results.Tiles = style;
    }

    /// <summary>Enter's hook: leaving Brand Icons or Screenshots for another mode drops the tiles and their pictures.</summary>
    private void LeaveGrid(Mode next)
    {
        if (next is Mode.Logos or Mode.Screenshots) { gridCache?.Clear(); return; } // the other grid's pictures
        UseGridTiles(null);
        gridCache?.Clear();
    }

    /// <summary>HidePalette's hook: nothing of a grid stays in the hidden app.</summary>
    private void GridsHidden()
    {
        gridCache?.Clear();
        LogoCatalog.Trim();
    }

    /// <summary>ResultsList asks for tile i's picture while drawing: from the cache, or null while it's made (the cache
    /// redraws the list when it arrives). Made at the pixels it covers: DIPs × the palette's scale × the monitor's DPI.</summary>
    private ImageSource? GridTileImage(int index, double side)
    {
        if (!builtInGrid || gridCache is not { } cache || index < 0 || index >= hits.Count) return null;
        var hit = hits[index];
        ExtTileContent? content = (Mode, hit.Kind) switch
        {
            (Mode.Logos, Kind.Logo) => LogoTileContent(hit.Action[5..]),
            (Mode.Screenshots, Kind.File) => ShotTileContent(hit.Action),
            _ => null,
        };
        if (content == null) return null;
        double dpi = hwnd != IntPtr.Zero ? Win32.GetDpiForWindow(hwnd) : 96;
        int px = (int)Math.Ceiling(side * scale * dpi / 96.0 / 8) * 8;
        return cache.Get(content, px, fill: false);
    }

    private static ExtTileContent LogoTileContent(string slug) =>
        new(ExtTileContent.Kinds.Image, Key: "logo:" + slug, Draw: px => LogoCatalog.Bitmap(slug, px));

    private static ExtTileContent ShotTileContent(string path) =>
        new(ExtTileContent.Kinds.Image, Key: "shot:" + path, Draw: px => Screenshots.Tile(path, px));

    /// <summary>HandleKey's hook: in a built-in tile grid ← → step through the tiles (the caret stays put, as in the emoji
    /// grid), ↑ ↓ go to the nearest tile in the line above or below, PgUp / PgDn three lines.</summary>
    private bool HandleGridKey(Key key, ModifierKeys mods)
    {
        if (!builtInGrid || Results.Tiles == null || mods != ModifierKeys.None || Mode is not (Mode.Logos or Mode.Screenshots)) return false;
        switch (key)
        {
            case Key.Left or Key.Right:
                Move(key == Key.Right ? 1 : -1);
                return true;
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown:
                int to = Results.SelectedIndex;
                for (int step = key is Key.PageUp or Key.PageDown ? 3 : 1; step > 0; step--) to = Results.Neighbor(to, key is Key.Down or Key.PageDown);
                Select(to);
                SelectionChanged();
                return true;
        }
        return false;
    }

    /// <summary>The footer pill in Screenshots: the reading progress, else the count and whether the selected picture
    /// has text (the list's preview pane said so; the grid has none).</summary>
    private string ScreenshotFooter()
    {
        var s = Screenshots.Shared;
        if (s.OcrUnavailable) return $"{s.Shots.Count} screenshots · no OCR language: names and dates only";
        if (s.Pending is > 0 and var n) return $"Reading text in {n} screenshot{(n == 1 ? "" : "s")}…";
        var count = hits.Count == s.Shots.Count ? $"{s.Shots.Count} screenshots" : $"{hits.Count} of {s.Shots.Count} screenshots";
        if (SelectedHit is not { Kind: Kind.File } shot || s.TextOf(shot.Action) is not { } text) return count;
        int lines = text.Length == 0 ? 0 : text.Split('\n').Length;
        return lines == 0 ? $"{count} · no text in this one" : $"{count} · {lines:N0} line{(lines == 1 ? "" : "s")} of text (Ctrl+K copies it)";
    }

    // ---- Self-test ----------------------------------------------------------------------------------------------

    internal ExtensionTileCache? TestGridCache => gridCache;
    internal ImageSource? TestGridTileImage(int index, double side) => GridTileImage(index, side);
    internal void TestGridsHidden() => GridsHidden();
}
