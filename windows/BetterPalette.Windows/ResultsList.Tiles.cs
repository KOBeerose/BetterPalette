// The results list's tile mode: extension Grid views as real tiles (the Mac's ExtGridView in macos/Sources/Extensions/
// ExtensionGrid.swift). Each tile is a rounded box holding the item's image, colour or glyph, with its title and grey
// subtitle underneath; sections get a header and start a new line; a line's columns, aspect ratio, fit and inset come
// from Raycast's Grid props (per section). Drawn in the same single OnRender pass as rows: no per-tile visuals, and
// only the tiles on screen are drawn, so only their images are ever asked for.
//
// Images are not kept on the rows: `TileImage` is asked for tile i's image at draw time and answers from the caller's
// bounded cache (or null while it loads; the caller invalidates this element when one arrives). 1,000 tiles cost
// their layout arrays and nothing else.
//
// The hooks in ResultsList.cs are one line each: Measure, BodyHeight, IndexAt, Neighbor, Draw, OnRenderSizeChanged.

using System.Windows;
using System.Windows.Media;

namespace BetterPalette;

public sealed partial class ResultsList
{
    /// <summary>One tile's layout (shared by the tiles of a section) and, for a colour tile, its fill.</summary>
    public sealed record Tile(int Columns, double Aspect = 1, bool Fill = false, double Inset = 0, Brush? Color = null);

    private const double TilePad = 12, TileGap = 10, TileHeader = 26, TileTitleHeight = 18, TileSubtitleHeight = 15, TileRadius = 10;
    private static readonly Tile DefaultTile = new(5);
    private static readonly Brush TileTitle = Frozen(Color.FromArgb(0xD9, 0xF2, 0xF2, 0xF2));

    private IReadOnlyList<Tile>? tiles;
    private double[] tileWidths = Array.Empty<double>(), tileHeights = Array.Empty<double>(), tileText = Array.Empty<double>();
    private int[] tileLine = Array.Empty<int>();
    private readonly List<(int First, int Count)> tileLines = new();
    private double tileTallest;

    /// <summary>Non-null: the rows are drawn as tiles, one entry per row (a shorter list repeats its last entry). Set it
    /// before ItemsSource; setting it alone lays the current rows out again.</summary>
    public IReadOnlyList<Tile>? Tiles
    {
        get => tiles;
        set
        {
            if (ReferenceEquals(tiles, value)) return;
            tiles = value;
            Measure();
            offset = Math.Clamp(offset, 0, Math.Max(0, extent - ActualHeight));
            InvalidateVisual();
        }
    }

    /// <summary>The image for tile `index`, to be drawn `side` DIPs wide, or null (none, or still loading). Called for
    /// tiles on screen only, on every draw: it must answer from memory.</summary>
    public Func<int, double, ImageSource?>? TileImage { get; set; }

    /// <summary>Tests: how many tiles the last draw put on screen, and how many of them had their image.</summary>
    public (int Drawn, int WithImage) LastTileDraw { get; private set; }

    private Tile TileAt(int i) => tiles is not { Count: > 0 } list ? DefaultTile : list[Math.Min(i, list.Count - 1)];

    /// <summary>Lines of tiles; a row with a Section starts a new line ("" for a section without a title).</summary>
    private void MeasureTiles()
    {
        int n = items.Count;
        tileWidths = new double[n];
        tileHeights = new double[n];
        tileText = new double[n];
        tileLine = new int[n];
        tileLines.Clear();
        tileTallest = 0;
        double width = ActualWidth > 0 ? ActualWidth : 750;
        double y = 6, w = 0, h = 0, lineTop = y;
        int first = 0, count = 0, columns = 1;

        void CloseLine()
        {
            if (count == 0) return;
            double text = 0;
            for (int k = first; k < first + count; k++)
                text = Math.Max(text, (items[k].Title.Length > 0 ? TileTitleHeight : 0) + (items[k].Subtitle.Length > 0 ? TileSubtitleHeight : 0));
            for (int k = first; k < first + count; k++) tileText[k] = text;
            tileLines.Add((first, count));
            tileTallest = Math.Max(tileTallest, y - lineTop + h + text + TileGap);
            y += h + text + TileGap;
            count = 0;
        }

        for (int i = 0; i < n; i++)
        {
            var style = TileAt(i);
            bool newSection = items[i].Section != null;
            if (newSection || count >= columns) CloseLine();
            if (count == 0)
            {
                lineTop = y;
                if (newSection && items[i].Section!.Length > 0) y += TileHeader;
                columns = Math.Clamp(style.Columns, 1, 8);
                w = Math.Max(24, Math.Floor((width - TilePad * 2 - TileGap * (columns - 1)) / columns));
                h = Math.Max(16, Math.Floor(w / Math.Max(style.Aspect, 0.1)));
                first = i;
            }
            tops[i] = lineTop;
            bodyTops[i] = y;
            lefts[i] = TilePad + count * (w + TileGap);
            tileWidths[i] = w;
            tileHeights[i] = h;
            tileLine[i] = tileLines.Count;
            count++;
        }
        CloseLine();
        extent = y;
    }

    /// <summary>The first tile that can reach `y` (tops are per line and never decrease).</summary>
    private int FirstTileNear(double y) => Math.Max(0, UpperBound(y - tileTallest - 1) - 1);

    private int TileIndexAt(Point p)
    {
        double y = p.Y + offset;
        for (int k = FirstTileNear(y); k < items.Count && tops[k] <= y; k++)
        {
            if (y >= bodyTops[k] && y < bodyTops[k] + tileHeights[k] + tileText[k] && p.X >= lefts[k] && p.X < lefts[k] + tileWidths[k]) return k;
        }
        return -1;
    }

    /// <summary>↓ ↑: the tile nearest in the next or previous line (lines may have different columns).</summary>
    private int TileNeighbor(int index, bool down)
    {
        int line = tileLine[index] + (down ? 1 : -1);
        if (line < 0 || line >= tileLines.Count) return index;
        double x = lefts[index] + tileWidths[index] / 2;
        var (first, count) = tileLines[line];
        int best = first;
        for (int k = first; k < first + count; k++)
        {
            if (Math.Abs(lefts[k] + tileWidths[k] / 2 - x) < Math.Abs(lefts[best] + tileWidths[best] / 2 - x)) best = k;
        }
        return best;
    }

    private ImageSource? TimedImage(int index, double side, ref long ticks)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var image = TileImage?.Invoke(index, side);
        ticks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        return image;
    }

    private void DrawTiles(DrawingContext dc, double width, double height, double dip)
    {
        int drawn = 0, withImage = 0;
        long imageTicks = 0, textTicks = 0;
        for (int i = FirstTileNear(offset); i < items.Count && tops[i] < offset + height; i++)
        {
            var row = items[i];
            if (row.Section is { Length: > 0 } section && tops[i] + TileHeader > offset)
            {
                var header = Cached(section, SemiBold, 11.5, Secondary, dip, width - 2 * TilePad);
                dc.DrawText(header, new Point(TilePad + 2, tops[i] - offset + 7));
            }
            if (bodyTops[i] + tileHeights[i] + tileText[i] < offset) continue;
            var style = TileAt(i);
            var frame = new Rect(lefts[i], bodyTops[i] - offset, tileWidths[i], tileHeights[i]);
            bool isSelected = i == selected;
            dc.DrawRoundedRectangle(isSelected ? TileSelected : TileFill, null, frame, TileRadius, TileRadius);
            drawn++;

            row.RequestIcon(); // an emoji tile's colour bitmap; image tiles go through TileImage instead
            double inset = Math.Max(Math.Floor(Math.Min(frame.Width, frame.Height) * style.Inset), 2);
            var content = new Rect(frame.X + inset, frame.Y + inset, Math.Max(0, frame.Width - 2 * inset), Math.Max(0, frame.Height - 2 * inset));
            if (style.Color is { } color)
            {
                dc.DrawRoundedRectangle(color, null, content, 7, 7);
                withImage++;
            }
            else if (content.Width > 4 && content.Height > 4 && TimedImage(i, Math.Max(content.Width, content.Height), ref imageTicks) is { } image && image.Width > 0 && image.Height > 0)
            {
                // contain: the whole image inside the content box; fill: the box covered, the overflow clipped to the tile.
                double k = style.Fill ? Math.Max(content.Width / image.Width, content.Height / image.Height) : Math.Min(content.Width / image.Width, content.Height / image.Height);
                double iw = image.Width * k, ih = image.Height * k;
                var target = new Rect(content.X + (content.Width - iw) / 2, content.Y + (content.Height - ih) / 2, iw, ih);
                if (style.Fill) dc.PushClip(new RectangleGeometry(new Rect(frame.X + 1, frame.Y + 1, frame.Width - 2, frame.Height - 2), TileRadius - 1, TileRadius - 1));
                dc.DrawImage(image, target);
                if (style.Fill) dc.Pop();
                withImage++;
            }
            else if (row.Icon is { } icon)
            {
                double side = Math.Min(content.Width, content.Height) * 0.5;
                dc.DrawImage(icon, new Rect(frame.X + (frame.Width - side) / 2, frame.Y + (frame.Height - side) / 2, side, side));
            }
            else if (row.Glyph.Length > 0)
            {
                double size = Math.Round(Math.Min(frame.Width, frame.Height) * (row.GlyphIsEmoji ? 0.42 : 0.34));
                var g = Cached(row.Glyph, row.GlyphIsEmoji ? Emoji : Symbols, size, GlyphBrush, dip, frame.Width);
                dc.DrawText(g, new Point(frame.X + (frame.Width - g.WidthIncludingTrailingWhitespace) / 2, frame.Y + (frame.Height - g.Height) / 2));
            }
            if (isSelected) dc.DrawRoundedRectangle(null, TileRing, new Rect(frame.X + 0.75, frame.Y + 0.75, frame.Width - 1.5, frame.Height - 1.5), TileRadius, TileRadius);

            long textStart = System.Diagnostics.Stopwatch.GetTimestamp();
            double ty = frame.Bottom + 3;
            if (row.Title.Length > 0)
            {
                var title = Cached(row.Title, Medium, 12, isSelected ? Text : TileTitle, dip, Math.Max(8, frame.Width - 4));
                dc.DrawText(title, new Point(frame.X + 2, ty));
                ty += TileTitleHeight - 2;
            }
            if (row.Subtitle.Length > 0)
            {
                var subtitle = Cached(row.Subtitle, Regular, 11, Secondary, dip, Math.Max(8, frame.Width - 4));
                dc.DrawText(subtitle, new Point(frame.X + 2, ty));
            }
            textTicks += System.Diagnostics.Stopwatch.GetTimestamp() - textStart;
        }
        LastTileDraw = (drawn, withImage);
        if (Perf.Trace is { } trace)
        {
            trace("tiles:image", System.Diagnostics.Stopwatch.GetElapsedTime(0, imageTicks).TotalMilliseconds);
            trace("tiles:text", System.Diagnostics.Stopwatch.GetElapsedTime(0, textTicks).TotalMilliseconds);
        }
    }
}
