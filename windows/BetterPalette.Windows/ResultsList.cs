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

public sealed class ResultsList : FrameworkElement
{
    private const double RowHeight = 38, CardHeight = 104, SectionHeight = 24, Gap = 1, Inset = 4;
    private const double PadLeft = 11, PadRight = 8, IconColumn = 33, IconSize = 22, AccessoryMax = 200;

    private static readonly Brush Text = Frozen(Color.FromRgb(0xF2, 0xF2, 0xF2));
    private static readonly Brush Secondary = Frozen(Color.FromRgb(0x8E, 0x8E, 0x93));
    private static readonly Brush GlyphBrush = Frozen(Color.FromRgb(0xD1, 0xD1, 0xD6));
    private static readonly Brush Selection = Frozen(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
    private static readonly Brush CapFill = Frozen(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
    private static readonly Pen CapBorder = FrozenPen(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF));
    private static readonly Brush CapText = Frozen(Color.FromArgb(0xD9, 0xF2, 0xF2, 0xF2));
    private static readonly Brush Hairline = Frozen(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Disc = Frozen(Color.FromRgb(0x29, 0x29, 0x29));
    private static readonly Brush DiscSelected = Frozen(Color.FromRgb(0x38, 0x38, 0x38));

    private static readonly Typeface Regular = new(Row.TextFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Medium = new(Row.TextFont, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(Row.TextFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Symbols = new(Row.SymbolFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Emoji = new(Row.EmojiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Dictionary<FontFamily, Typeface> FamilyFaces = new();

    private IReadOnlyList<Row> items = Array.Empty<Row>();
    private double[] tops = Array.Empty<double>(); // tops[i] = where item i starts (its section header, if any)
    private double extent;
    private double offset;
    private int selected = -1;

    public ResultsList()
    {
        Focusable = false;
        ClipToBounds = true;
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
            InvalidateVisual();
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
            InvalidateVisual();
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
        int i = UpperBound(y) - 1;
        if (i < 0 || i >= items.Count) return -1;
        return y >= BodyTop(i) - Gap && y < BodyTop(i) + BodyHeight(i) + Gap ? i : -1;
    }

    private void Measure()
    {
        tops = new double[items.Count];
        double y = 0;
        for (int i = 0; i < items.Count; i++)
        {
            tops[i] = y;
            y += (items[i].Section is null ? 0 : SectionHeight) + Gap + BodyHeight(i) + Gap;
        }
        extent = y;
    }

    private double BodyTop(int i) => tops[i] + (items[i].Section is null ? 0 : SectionHeight) + Gap;
    private double BodyHeight(int i) => items[i].Card is null ? RowHeight : CardHeight;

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
        InvalidateVisual();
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
        SetOffset(offset);
        if (info.WidthChanged) foreach (var r in items) r.DrawCache = null;
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not Row row) return;
        int i = -1;
        // Only redraw when that row is on screen (icons arrive for visible rows; hints are visible rows).
        for (int k = 0; k < items.Count; k++) if (ReferenceEquals(items[k], row)) { i = k; break; }
        if (i >= 0 && BodyTop(i) + BodyHeight(i) >= offset && tops[i] <= offset + ActualHeight) InvalidateVisual();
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
            if (isSelected) dc.DrawRoundedRectangle(Selection, null, box, 8, 8);
            row.RequestIcon(); // first time it's drawn: load its icon (only on-screen rows ever ask)
            if (row.Card is { } card) DrawCard(dc, card, box, isSelected, dip);
            else DrawRow(dc, row, box, dip);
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
        if (cache == null || Math.Abs(cache.Width - titleWidth) > 0.5 || cache.Dip != dip)
        {
            var text = Format(row.Title + row.SubtitleSpaced, FaceFor(row.TitleFont), 14, Text, dip, titleWidth);
            if (row.Subtitle.Length > 0) text.SetForegroundBrush(Secondary, row.Title.Length, row.SubtitleSpaced.Length);
            if (!ReferenceEquals(row.TitleFont, Row.TextFont) && row.Subtitle.Length > 0)
                text.SetFontFamily(Row.TextFont, row.Title.Length, row.SubtitleSpaced.Length);
            row.DrawCache = cache = new RowDrawCache(text, titleWidth, dip);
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

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen FrozenPen(Color c)
    {
        var p = new Pen(Frozen(c), 1);
        p.Freeze();
        return p;
    }
}

/// <summary>A row's laid-out title line, kept until the list's width or DPI changes.</summary>
public sealed record RowDrawCache(FormattedText Title, double Width, double Dip);
