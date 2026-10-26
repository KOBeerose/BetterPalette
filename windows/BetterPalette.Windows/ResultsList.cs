// The results list, custom-drawn (CLAUDE.md: hot surfaces have no per-row view hierarchies). One element
// draws only the rows on screen in OnRender: section headers, rows (icon or glyph, title and grey subtitle
// on one line, a grey accessory or the Ctrl+n keycaps on the right) and two-half answer cards. The metrics
// are the Compact ones the XAML used (Raycast 2's): 38 pt rows, 104 pt cards, 24 pt section headers; the
// palette's ScaleTransform scales them with everything else.
//
// The ListBox it replaces rebuilt a container and a ~25-element template per row on every keystroke:
// 34 ms per keystroke at p50 and 100 ms at p95 on the first PC run (--perf), against a 16 ms budget.

using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace BetterPalette;

public sealed partial class ResultsList : FrameworkElement
{
    private const double RowHeight = 38, CardHeight = 104, SectionHeight = 24, Gap = 1, Inset = 4;
    private const double PadLeft = 11, PadRight = 8, IconColumn = 33, IconSize = 22, AccessoryMax = 200;

    // The colours are the current theme's frozen brushes (PaletteTheme.cs): a field read each, nothing looked up.
    private static PaletteTheme Theme => PaletteTheme.Current;
    private static Brush Text => Theme.Text;
    private static Brush Secondary => Theme.Secondary;
    private static Brush GlyphBrush => Theme.Glyph;
    private static Brush Selection => Theme.Selection;
    private static Brush CapFill => Theme.CapFill;
    private static Pen CapBorder => Theme.CapBorderPen;
    private static Brush CapText => Theme.CapText;
    private static Brush Hairline => Theme.Hairline;
    // The arrow disc between a card's halves: a step off the card under it, selected or not.
    private static Brush Disc => Theme.Disc;
    private static Brush DiscSelected => Theme.DiscSelected;

    private static readonly Typeface Regular = new(Row.TextFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Medium = new(Row.TextFont, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(Row.TextFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Symbols = new(Row.SymbolFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Emoji = new(Row.EmojiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Dictionary<FontFamily, Typeface> FamilyFaces = new();

    private IReadOnlyList<Row> items = Array.Empty<Row>();
    private double[] tops = Array.Empty<double>(); // tops[i] = where item i starts (its section header, if any)
    private double[] bodyTops = Array.Empty<double>(); // where its row or tile starts
    private double[] lefts = Array.Empty<double>();    // where its tile starts (grid); the inset (list)
    private int columns = 1;
    private double tile;
    private const double GridGap = 8, GridHeader = 26;

    /// <summary>1: a list of rows. More: a grid of square tiles, that many per row (the Mac's emoji grid, 8 per row),
    /// each a row's icon (or glyph) centred, a section header starting a new row.</summary>
    public int Columns
    {
        get => columns;
        set
        {
            value = Math.Max(1, value);
            if (value == columns) return;
            columns = value;
            Measure();
            Redraw();
        }
    }
    private double extent;
    private double offset;
    private int selected = -1;

    public ResultsList()
    {
        Focusable = false;
        ClipToBounds = true;
        AddVisualChild(hoverLayer); // the hover highlight (ResultsList.Hover.cs)
    }

    /// <summary>The rows. Setting it scrolls back to the top; the palette selects a row right after.</summary>
    public IReadOnlyList<Row> ItemsSource
    {
        get => items;
        set
        {
            foreach (var r in items) r.PropertyChanged -= OnRowChanged;
            items = value ?? Array.Empty<Row>();
            foreach (var r in items) r.PropertyChanged += OnRowChanged;
            selected = -1;
            Measure();
            offset = 0;
            Redraw();
        }
    }

    public int SelectedIndex
    {
        get => selected;
        set
        {
            int next = items.Count == 0 ? -1 : Math.Clamp(value, -1, items.Count - 1);
            if (next == selected) return;
            selected = next;
            Redraw();
            if (hovered >= 0) DrawHover(); // none on the selected row
        }
    }

    /// <summary>The first row whose body is on screen (for Ctrl+1…9 and the number hints).</summary>
    public int FirstVisibleIndex
    {
        get
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (BodyTop(i) + BodyHeight(i) > offset + 0.5) return i;
            }
            return 0;
        }
    }

    public void ScrollIntoView(int index)
    {
        if (index < 0 || index >= items.Count) return;
        double viewport = ActualHeight;
        // Include the section header when scrolling up, so a group's title stays readable.
        double top = index == 0 ? 0 : tops[index];
        double bottom = BodyTop(index) + BodyHeight(index) + Gap;
        if (top < offset) SetOffset(top);
        else if (bottom > offset + viewport && viewport > 0) SetOffset(bottom - viewport);
    }

    /// <summary>The row under a point (in this element's coordinates), or -1.</summary>
    public int IndexAt(Point p)
    {
        double y = p.Y + offset;
        if (tiles != null) return TileIndexAt(p);
        if (columns > 1)
        {
            for (int k = Math.Max(0, UpperBound(y - tile - GridHeader) - 1); k < items.Count && tops[k] <= y; k++)
            {
                if (y >= bodyTops[k] && y < bodyTops[k] + tile && p.X >= lefts[k] && p.X < lefts[k] + tile) return k;
            }
            return -1;
        }
        int i = UpperBound(y) - 1;
        if (i < 0 || i >= items.Count) return -1;
        return y >= BodyTop(i) - Gap && y < BodyTop(i) + BodyHeight(i) + Gap ? i : -1;
    }

    private void Measure()
    {
        ClearHover(); // the rows moved
        tops = new double[items.Count];
        bodyTops = new double[items.Count];
        lefts = new double[items.Count];
        if (tiles != null) { MeasureTiles(); return; } // ResultsList.Tiles.cs
        if (columns > 1) { MeasureGrid(); return; }
        double y = 0;
        for (int i = 0; i < items.Count; i++)
        {
            tops[i] = y;
            bodyTops[i] = y + (items[i].Section is null ? 0 : SectionHeight) + Gap;
            lefts[i] = Inset;
            y += (items[i].Section is null ? 0 : SectionHeight) + Gap + BodyHeight(i) + Gap;
        }
        extent = y;
    }

    /// <summary>Rows of `columns` tiles; a section header starts a new row (GlyphGrid.relayout on the Mac).</summary>
    private void MeasureGrid()
    {
        double width = ActualWidth > 0 ? ActualWidth : 750;
        tile = Math.Max(24, Math.Floor((width - GridGap * (columns + 1)) / columns));
        double y = 4;
        int col = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Section != null)
            {
                if (col > 0) { y += tile + GridGap; col = 0; }
                tops[i] = y;
                y += GridHeader;
            }
            else tops[i] = y;
            bodyTops[i] = y;
            lefts[i] = GridGap + col * (tile + GridGap);
            if (++col == columns) { col = 0; y += tile + GridGap; }
        }
        if (col > 0) y += tile + GridGap;
        extent = y;
    }

    private double BodyTop(int i) => bodyTops[i];
    private double BodyHeight(int i) => tiles != null ? tileHeights[i] + tileText[i] : columns > 1 ? tile : items[i].Card is null ? RowHeight : CardHeight;

    /// <summary>Grid: the tile above or below (same column, or the last of a shorter row); list: the next row.</summary>
    public int Neighbor(int index, bool down)
    {
        if (index < 0 || index >= items.Count) return items.Count > 0 ? 0 : -1;
        if (tiles != null) return TileNeighbor(index, down);
        if (columns <= 1) return Math.Clamp(index + (down ? 1 : -1), 0, items.Count - 1);
        double rowTop = bodyTops[index];
        int col = (int)Math.Round((lefts[index] - GridGap) / (tile + GridGap));
        if (down)
        {
            int start = index;
            while (start < items.Count && bodyTops[start] == rowTop) start++;
            if (start >= items.Count) return index;
            int end = start;
            while (end < items.Count && bodyTops[end] == bodyTops[start]) end++;
            return Math.Min(start + col, end - 1);
        }
        int first = index;
        while (first > 0 && bodyTops[first - 1] == rowTop) first--;
        if (first == 0) return index;
        int prevStart = first - 1;
        while (prevStart > 0 && bodyTops[prevStart - 1] == bodyTops[first - 1]) prevStart--;
        return Math.Min(prevStart + col, first - 1);
    }

    /// <summary>The number of items starting at or before y (binary search on tops).</summary>
    private int UpperBound(double y)
    {
        int lo = 0, hi = tops.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (tops[mid] <= y) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private void SetOffset(double value)
    {
        double max = Math.Max(0, extent - ActualHeight);
        value = Math.Clamp(value, 0, max);
        if (Math.Abs(value - offset) < 0.01) return;
        offset = value;
        ClearHover();
        Redraw();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        SetOffset(offset - e.Delta / 120.0 * RowHeight * 2.5);
        e.Handled = true;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (info.WidthChanged)
        {
            foreach (var r in items) r.DrawCache = null;
            if (columns > 1 || tiles != null) Measure(); // the tile size follows the width
        }
        SetOffset(offset);
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not Row row) return;
        int i = -1;
        // Only redraw when that row is on screen (icons arrive for visible rows; hints are visible rows).
        for (int k = 0; k < items.Count; k++) if (ReferenceEquals(items[k], row)) { i = k; break; }
        if (i >= 0 && BodyTop(i) + BodyHeight(i) >= offset && tops[i] <= offset + ActualHeight) Redraw();
    }

    protected override void OnRender(DrawingContext dc)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        Draw(dc);
        Perf.Trace?.Invoke("render:list", System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    private void Draw(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height)); // hit-testable everywhere
        if (items.Count == 0 || width <= 0) return;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (tiles != null) { DrawTiles(dc, width, height, dip); return; }
        if (columns > 1) { DrawGrid(dc, width, height, dip); return; }

        for (int i = Math.Max(0, UpperBound(offset) - 1); i < items.Count && tops[i] < offset + height; i++)
        {
            var row = items[i];
            double y = tops[i] - offset;
            if (row.Section is { } section)
            {
                var header = Cached(section, SemiBold, 11, Secondary, dip, width - 14 - 8);
                dc.DrawText(header, new Point(14, y + 6 + (18 - header.Height) / 2));
                y += SectionHeight;
            }
            y += Gap;
            var box = new Rect(Inset, y, Math.Max(0, width - 2 * Inset), BodyHeight(i));
            bool isSelected = i == selected;
            if (isSelected)
            {
                dc.DrawRoundedRectangle(Selection, null, box, 8, 8);
                // The accent's mark at the left edge (WinUI's selection pill): 3 × 16, a little taller on a card.
                double mark = row.Card is null ? 16 : 24;
                if (Theme.Indicator is { } accent) dc.DrawRoundedRectangle(accent, null, new Rect(box.X + 2, box.Y + (box.Height - mark) / 2, 3, mark), 1.5, 1.5);
            }
            row.RequestIcon(); // first time it's drawn: load its icon (only on-screen rows ever ask)
            if (row.Card is { } card) DrawCard(dc, card, box, isSelected, dip);
            else DrawRow(dc, row, box, dip);
        }
    }

    private static Brush TileFill => Theme.TileFill;
    private static Brush TileSelected => Theme.TileSelected;
    private static Pen TileRing => Theme.TileRing; // the focus: the accent

    /// <summary>Tiles with the icon (or glyph) centred at 42% of the tile, headers above their rows, the selected
    /// tile filled a little more and ringed (GlyphGrid.draw on the Mac).</summary>
    private void DrawGrid(DrawingContext dc, double width, double height, double dip)
    {
        int start = Math.Max(0, UpperBound(offset - tile - GridHeader) - 1);
        double glyph = Math.Round(tile * 0.42), radius = 10;
        for (int i = start; i < items.Count && tops[i] < offset + height; i++)
        {
            if (bodyTops[i] + tile < offset) continue;
            var row = items[i];
            if (row.Section is { } section)
            {
                var header = Cached(section, SemiBold, 11.5, Secondary, dip, width - 2 * GridGap);
                dc.DrawText(header, new Point(GridGap + 2, tops[i] - offset + 6));
            }
            var r = new Rect(lefts[i], bodyTops[i] - offset, tile, tile);
            bool isSelected = i == selected;
            dc.DrawRoundedRectangle(isSelected ? TileSelected : TileFill, null, r, radius, radius);
            if (isSelected) dc.DrawRoundedRectangle(null, TileRing, new Rect(r.X + 0.75, r.Y + 0.75, r.Width - 1.5, r.Height - 1.5), radius, radius);
            row.RequestIcon();
            double side = glyph * 1.3;
            if (row.Icon is { } icon) dc.DrawImage(icon, new Rect(r.X + (tile - side) / 2, r.Y + (tile - side) / 2, side, side));
            // An emoji whose bitmap hasn't arrived yet stays an empty tile for a frame or two (as on the Mac): laying out
            // a screenful of emoji as text costs ~1 ms each, which is what opening the grid would wait for.
            else if (row.Glyph.Length > 0 && !row.GlyphIsEmoji)
            {
                var g = Cached(row.Glyph, Symbols, glyph, GlyphBrush, dip, tile);
                dc.DrawText(g, new Point(r.X + (tile - g.WidthIncludingTrailingWhitespace) / 2, r.Y + (tile - g.Height) / 2));
            }
        }
    }

    private static void DrawRow(DrawingContext dc, Row row, Rect box, double dip)
    {
        double x = box.X + PadLeft;
        double midY = box.Y + box.Height / 2;
        if (row.Icon is { } icon)
        {
            dc.DrawImage(icon, new Rect(x, midY - IconSize / 2, IconSize, IconSize));
        }
        else if (row.Glyph.Length > 0)
        {
            var glyph = Cached(row.Glyph, row.GlyphIsEmoji ? Emoji : Symbols, row.GlyphSize, GlyphBrush, dip, IconSize + 8);
            dc.DrawText(glyph, new Point(x + (IconSize - glyph.WidthIncludingTrailingWhitespace) / 2, midY - glyph.Height / 2));
        }

        double right = box.Right - PadRight;
        if (row.NumberHint is { } hint)
        {
            right = DrawCap(dc, hint, right, midY, dip, 20);
            right = DrawCap(dc, "Ctrl", right - 3, midY, dip, 20);
        }
        else
        {
            if (row.Accessory.Length > 0)
            {
                var accessory = Cached(row.Accessory, Regular, 13, Secondary, dip, AccessoryMax);
                right -= accessory.WidthIncludingTrailingWhitespace;
                dc.DrawText(accessory, new Point(right, midY - accessory.Height / 2));
                right -= 8;
            }
            // CPU and memory pills (AppStats), right to left, as the Mac draws Wox-style tails.
            if (row.Badges is { Count: > 0 } badges)
            {
                for (int b = badges.Count - 1; b >= 0; b--) right = DrawPill(dc, badges[b], right, midY, dip) - 5;
            }
        }

        double titleX = x + IconColumn;
        double titleWidth = right - 12 - titleX;
        if (titleWidth <= 4) return;
        var cache = row.DrawCache;
        if (cache == null || Math.Abs(cache.Width - titleWidth) > 0.5 || cache.Dip != dip || cache.Theme != Theme)
        {
            var text = Format(row.Title + row.SubtitleSpaced, FaceFor(row.TitleFont), 14, Text, dip, titleWidth);
            if (row.Subtitle.Length > 0) text.SetForegroundBrush(Secondary, row.Title.Length, row.SubtitleSpaced.Length);
            if (!ReferenceEquals(row.TitleFont, Row.TextFont) && row.Subtitle.Length > 0)
                text.SetFontFamily(Row.TextFont, row.Title.Length, row.SubtitleSpaced.Length);
            row.DrawCache = cache = new RowDrawCache(text, titleWidth, dip, Theme);
        }
        dc.DrawText(cache.Title, new Point(titleX, midY - cache.Title.Height / 2 - 0.5));
    }

    private static void DrawCard(DrawingContext dc, Answers.AnswerCard card, Rect box, bool isSelected, double dip)
    {
        double half = box.Width / 2;
        for (int side = 0; side < 2; side++)
        {
            string value = side == 0 ? card.Left : card.Right;
            string label = side == 0 ? card.LeftLabel : card.RightLabel;
            double colX = box.X + side * half + 16, colWidth = Math.Max(0, half - 32);
            var big = Format(value, Medium, 24, Text, dip, colWidth);
            big.TextAlignment = TextAlignment.Center;
            dc.DrawText(big, new Point(colX, box.Y + 22 + (32 - big.Height) / 2));
            if (!string.IsNullOrEmpty(label))
            {
                var t = Format(label, Medium, 11, Secondary, dip, Math.Max(0, colWidth - 16));
                double w = Math.Min(colWidth, t.WidthIncludingTrailingWhitespace + 16);
                var pill = new Rect(colX + (colWidth - w) / 2, box.Y + 64, w, 20);
                dc.DrawRoundedRectangle(CapFill, CapBorder, Inflate(pill), 4.5, 4.5);
                dc.DrawText(t, new Point(pill.X + 8, pill.Y + (20 - t.Height) / 2));
            }
        }
        double cx = box.X + half;
        dc.DrawRectangle(Hairline, null, new Rect(cx - 0.5, box.Y + 14, 1, Math.Max(0, box.Height - 28)));
        double cy = box.Y + box.Height / 2;
        dc.DrawEllipse(isSelected ? DiscSelected : Disc, null, new Point(cx, cy), 14, 14);
        var arrow = Cached("→", SemiBold, 15, Secondary, dip, 28);
        dc.DrawText(arrow, new Point(cx - arrow.WidthIncludingTrailingWhitespace / 2, cy - arrow.Height / 2 - 1));
    }

    /// <summary>A keycap whose right edge is at `right`; returns its left edge.</summary>
    private static double DrawCap(DrawingContext dc, string text, double right, double midY, double dip, double minWidth)
    {
        var t = Cached(text, Medium, 11, CapText, dip, 80);
        double w = Math.Max(minWidth, t.WidthIncludingTrailingWhitespace + 10);
        var cap = new Rect(right - w, midY - 9, w, 18);
        dc.DrawRoundedRectangle(CapFill, CapBorder, Inflate(cap), 4.5, 4.5);
        dc.DrawText(t, new Point(cap.X + (w - t.WidthIncludingTrailingWhitespace) / 2, midY - t.Height / 2));
        return cap.X;
    }

    /// <summary>A grey pill ("CPU 1.2%") whose right edge is at `right`; returns its left edge.</summary>
    private static double DrawPill(DrawingContext dc, string text, double right, double midY, double dip)
    {
        var t = Cached(text, Medium, 11, Secondary, dip, 120);
        double w = t.WidthIncludingTrailingWhitespace + 14;
        var pill = new Rect(right - w, midY - 9, w, 18);
        dc.DrawRoundedRectangle(CapFill, CapBorder, Inflate(pill), 9, 9);
        dc.DrawText(t, new Point(pill.X + 7, midY - t.Height / 2));
        return pill.X;
    }

    /// <summary>Where row `index` is drawn, in this element's coordinates (it may be off screen), or null.</summary>
    public Rect? RowBounds(int index)
    {
        if (index < 0 || index >= items.Count) return null;
        return new Rect(Inset, BodyTop(index) - offset, Math.Max(0, ActualWidth - 2 * Inset), BodyHeight(index));
    }

    /// <summary>Half a pixel in, so a 1 px border is drawn inside the rectangle (like a WPF Border).</summary>
    private static Rect Inflate(Rect r) => new(r.X + 0.5, r.Y + 0.5, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1));

    /// <summary>Accessories ("Application"), section headers, glyphs and keycaps repeat on every row and
    /// keystroke: laid out once per (text, style, width, DPI) and reused. Bounded.</summary>
    private static readonly Dictionary<(string, Typeface, double, Brush, double, double), FormattedText> Shared = new();

    private static FormattedText Cached(string text, Typeface face, double size, Brush brush, double dip, double maxWidth)
    {
        var key = (text, face, size, brush, dip, maxWidth);
        if (Shared.TryGetValue(key, out var t)) return t;
        if (Shared.Count > 4096) Shared.Clear();
        return Shared[key] = Format(text, face, size, brush, dip, maxWidth);
    }

    private static FormattedText Format(string text, Typeface face, double size, Brush brush, double dip, double maxWidth)
    {
        var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dip)
        {
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        if (maxWidth > 0) t.MaxTextWidth = maxWidth;
        return t;
    }

    private static Typeface FaceFor(FontFamily family)
    {
        if (ReferenceEquals(family, Row.TextFont)) return Regular;
        if (!FamilyFaces.TryGetValue(family, out var face))
        {
            if (FamilyFaces.Count > 512) FamilyFaces.Clear(); // Search Fonts: one per family, bounded
            FamilyFaces[family] = face = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        }
        return face;
    }

    /// <summary>The theme changed (PaletteWindow.ApplyTheme, normally while hidden): the text laid out in the old colours
    /// goes and the list is drawn again in the new ones. Rows not on screen notice by themselves (RowDrawCache.Theme).
    /// The shared text (accessories, headers, glyphs, keycaps) is laid out again in the new colours at idle, a few
    /// milliseconds at a time, so the keystrokes after a switch find it ready.</summary>
    public void ThemeChanged(PaletteTheme old)
    {
        var again = Shared.Keys.ToList();
        Shared.Clear();
        foreach (var r in items) r.DrawCache = null;
        Redraw();
        if (hovered >= 0) DrawHover();
        var now = Theme;
        if (again.Count == 0 || ReferenceEquals(old, now)) return;
        var map = new Dictionary<Brush, Brush>
        {
            [old.Text] = now.Text, [old.Secondary] = now.Secondary, [old.Glyph] = now.Glyph, [old.CapText] = now.CapText, [old.TileTitle] = now.TileTitle,
        };
        int next = 0;
        void Step()
        {
            if (!ReferenceEquals(Theme, now)) return; // switched again meanwhile
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (; next < again.Count && System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < 4; next++)
            {
                var (text, face, size, brush, dip, width) = again[next];
                if (map.TryGetValue(brush, out var mapped)) Cached(text, face, size, mapped, dip, width);
            }
            if (next < again.Count) Dispatcher.BeginInvoke(Step, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        Dispatcher.BeginInvoke(Step, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
}

/// <summary>A row's laid-out title line, kept until the list's width, DPI or theme changes.</summary>
public sealed record RowDrawCache(FormattedText Title, double Width, double Dip, PaletteTheme Theme);
