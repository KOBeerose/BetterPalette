// The Stocks view's picture (PaletteWindow.Stocks.cs, Stocks.cs): the name and price on top, the closes over the range as a
// line, the range buttons under it. Custom-drawn like ResultsList: one OnRender with the theme's frozen brushes, one
// geometry for the line, nothing per point. Pointing at the line shows that moment's price and time in the header; a
// click on a range picks it (Tab and Shift+Tab do the same from the keyboard). It never takes the focus.

using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace BetterPalette;

internal sealed class StockChart : FrameworkElement
{
    private const double Pad = 14, PlotTop = 76, ButtonHeight = 24;

    private static readonly Typeface Regular = new(Row.TextFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Medium = new(Row.TextFont, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(Row.TextFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private StockSeries? series;
    private string title = "", subtitle = "", message = "";
    private int range;
    private int hover = -1, hoverButton = -1;
    private Rect plot;
    private Rect[] buttons = Array.Empty<Rect>();
    private double[] xs = Array.Empty<double>();

    /// <summary>A range button was clicked: its index in StockQuotes.Ranges.</summary>
    public event Action<int>? RangePicked;

    /// <summary>What to draw: the name line, then the series, or `message` where the chart would be (loading, an error).</summary>
    public void Show(string title, string subtitle, StockSeries? series, string message, int range)
    {
        if (!ReferenceEquals(series, this.series)) hover = -1;
        (this.title, this.subtitle, this.series, this.message, this.range) = (title, subtitle, series, message, range);
        InvalidateVisual();
    }

    internal int TestHover { set { hover = value; InvalidateVisual(); } }
    internal Rect TestButton(int i) => i < buttons.Length ? buttons[i] : Rect.Empty;

    protected override void OnRender(DrawingContext dc)
    {
        var theme = PaletteTheme.Current;
        double w = ActualWidth, h = ActualHeight;
        if (w < 80 || h < 120) return;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // the whole frame answers the pointer

        // The name, then its ticker and exchange in grey.
        var name = Label(title, 13, SemiBold, theme.Text, dip, w - 2 * Pad);
        dc.DrawText(name, new Point(Pad, 12));
        if (subtitle.Length > 0 && w - 2 * Pad - name.Width > 60)
        {
            dc.DrawText(Label(subtitle, 12, Regular, theme.Secondary, dip, w - 2 * Pad - name.Width - 8), new Point(Pad + name.Width + 8, 13));
        }

        // The range buttons along the bottom.
        double bottom = h - 12 - ButtonHeight;
        double each = (w - 2 * Pad) / StockQuotes.Ranges.Length;
        buttons = new Rect[StockQuotes.Ranges.Length];
        for (int i = 0; i < buttons.Length; i++)
        {
            var r = buttons[i] = new Rect(Pad + i * each + 1, bottom, each - 2, ButtonHeight);
            if (i == range) dc.DrawRoundedRectangle(theme.SegmentSelected, null, r, 6, 6);
            else if (i == hoverButton) dc.DrawRoundedRectangle(theme.SegmentHover, null, r, 6, 6);
            var label = Label(StockQuotes.Ranges[i].Label, 12, i == range ? SemiBold : Medium, i == range ? theme.Text : theme.Secondary, dip);
            dc.DrawText(label, new Point(r.X + (r.Width - label.Width) / 2, r.Y + (r.Height - label.Height) / 2));
        }

        plot = new Rect(Pad, PlotTop, Math.Max(10, w - 2 * Pad), Math.Max(10, bottom - 22 - PlotTop));
        if (series is not { } s)
        {
            xs = Array.Empty<double>();
            var note = Label(message, 13, Regular, theme.Secondary, dip, plot.Width, lines: 3);
            note.TextAlignment = TextAlignment.Center;
            dc.DrawText(note, new Point(plot.X, plot.Y + (plot.Height - note.Height) / 2));
            return;
        }

        // The price (or the one pointed at), its change from the range's start, and when.
        bool pointing = hover >= 0 && hover < s.Closes.Length;
        double shown = pointing ? s.Closes[hover] : s.Price;
        double change = shown - s.Reference;
        var tint = change >= 0 ? theme.DiffAdded : theme.DiffRemoved;
        var price = Label(StockQuotes.Price(s, shown), 26, SemiBold, theme.Text, dip);
        dc.DrawText(price, new Point(Pad, 32));
        double x = Pad + price.Width + 5, baseline = 32 + price.Baseline;
        var currency = Label(s.Currency, 12, Medium, theme.Secondary, dip);
        dc.DrawText(currency, new Point(x, baseline - currency.Baseline));
        x += currency.Width + 12;
        double percent = s.Reference == 0 ? 0 : change / s.Reference * 100;
        var delta = Label($"{(change >= 0 ? "▲" : "▼")} {Math.Abs(change).ToString("N" + s.Decimals, CultureInfo.CurrentCulture)} ({Math.Abs(percent).ToString("N2", CultureInfo.CurrentCulture)}%)", 13, SemiBold, tint, dip);
        dc.DrawText(delta, new Point(x, baseline - delta.Baseline));
        x += delta.Width + 8;
        var when = pointing ? Moment(s.Times[hover], range) : StockQuotes.Ranges[range].Caption;
        var caption = Label(when, 12, Regular, theme.Secondary, dip, Math.Max(20, w - Pad - x));
        dc.DrawText(caption, new Point(x, baseline - caption.Baseline));

        if (s.Closes.Length < 2)
        {
            xs = Array.Empty<double>();
            var none = Label("No trades in this range yet", 13, Regular, theme.Secondary, dip, plot.Width);
            none.TextAlignment = TextAlignment.Center;
            dc.DrawText(none, new Point(plot.X, plot.Y + (plot.Height - none.Height) / 2));
            return;
        }

        // Where each close goes. 1D spans the whole session, so an open market's line stops where the day is;
        // longer ranges space the closes evenly (nights and weekends would be gaps).
        double lo = s.Closes.Min(), hi = s.Closes.Max();
        bool day = range == 0;
        if (day) { lo = Math.Min(lo, s.Reference); hi = Math.Max(hi, s.Reference); }
        if (hi - lo < Math.Abs(hi) * 1e-4) { hi += Math.Max(Math.Abs(hi) * 0.01, 0.01); lo -= Math.Max(Math.Abs(lo) * 0.01, 0.01); }
        var high = Label(Format(hi, s), 10.5, Regular, theme.Tertiary, dip);
        var low = Label(Format(lo, s), 10.5, Regular, theme.Tertiary, dip);
        double labels = Math.Max(high.Width, low.Width) + 8;
        var area = new Rect(plot.X, plot.Y + 4, Math.Max(10, plot.Width - labels), Math.Max(10, plot.Height - 8));
        bool bySession = day && s.SessionEnd > s.SessionStart && s.Times[0] >= s.SessionStart - 3600 && s.Times[^1] <= s.SessionEnd + 3600;
        xs = new double[s.Closes.Length];
        for (int i = 0; i < xs.Length; i++)
        {
            double f = bySession ? (s.Times[i] - s.SessionStart) / (double)(s.SessionEnd - s.SessionStart) : i / (double)(xs.Length - 1);
            xs[i] = area.X + Math.Clamp(f, 0, 1) * area.Width;
        }
        double Y(double v) => area.Bottom - (v - lo) / (hi - lo) * area.Height;

        dc.DrawText(high, new Point(area.Right + 8, area.Top - high.Height / 2));
        dc.DrawText(low, new Point(area.Right + 8, area.Bottom - low.Height / 2));
        if (day)
        {
            var dash = new Pen(theme.Tertiary, 1) { DashStyle = new DashStyle(new[] { 2.0, 3.0 }, 0) };
            dash.Freeze();
            dc.DrawLine(dash, new Point(area.X, Y(s.Reference)), new Point(area.Right, Y(s.Reference)));
        }

        var line = new StreamGeometry();
        var fill = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new Point(xs[0], Y(s.Closes[0])), false, false);
            for (int i = 1; i < xs.Length; i++) g.LineTo(new Point(xs[i], Y(s.Closes[i])), true, true);
        }
        using (var g = fill.Open())
        {
            g.BeginFigure(new Point(xs[0], area.Bottom), true, true);
            for (int i = 0; i < xs.Length; i++) g.LineTo(new Point(xs[i], Y(s.Closes[i])), false, false);
            g.LineTo(new Point(xs[^1], area.Bottom), false, false);
        }
        line.Freeze();
        fill.Freeze();
        var color = ((SolidColorBrush)(s.Change >= 0 ? theme.DiffAdded : theme.DiffRemoved)).Color;
        var shade = new LinearGradientBrush(Color.FromArgb(0x50, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        shade.Freeze();
        dc.DrawGeometry(shade, null, fill);
        var pen = new Pen(new SolidColorBrush(color), 1.75) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);

        // Under the line: when the range starts and ends.
        var first = Label(Moment(bySession ? s.SessionStart : s.Times[0], range, axis: true), 10.5, Regular, theme.Tertiary, dip);
        var last = Label(Moment(bySession ? s.SessionEnd : s.Times[^1], range, axis: true), 10.5, Regular, theme.Tertiary, dip);
        dc.DrawText(first, new Point(area.X, plot.Bottom + 3));
        dc.DrawText(last, new Point(area.Right - last.Width, plot.Bottom + 3));

        if (pointing)
        {
            var at = new Point(xs[hover], Y(s.Closes[hover]));
            var rule = new Pen(theme.Tertiary, 1);
            rule.Freeze();
            dc.DrawLine(rule, new Point(at.X, area.Top), new Point(at.X, area.Bottom));
            dc.DrawEllipse(new SolidColorBrush(color), new Pen(theme.Text, 1.5), at, 3.5, 3.5);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        int button = Array.FindIndex(buttons, b => b.Contains(p));
        int point = -1;
        if (xs.Length > 1 && p.Y >= plot.Top && p.Y <= plot.Bottom && p.X >= plot.Left - 4 && p.X <= plot.Right + 4)
        {
            // The nearest close by x: binary search, the xs ascend.
            int i = Array.BinarySearch(xs, p.X);
            if (i < 0) { i = ~i; if (i > 0 && (i == xs.Length || p.X - xs[i - 1] < xs[i] - p.X)) i--; }
            point = Math.Clamp(i, 0, xs.Length - 1);
        }
        Cursor = button >= 0 ? Cursors.Hand : null;
        if (button == hoverButton && point == hover) return;
        (hoverButton, hover) = (button, point);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (hover < 0 && hoverButton < 0) return;
        (hover, hoverButton) = (-1, -1);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        int i = Array.FindIndex(buttons, b => b.Contains(e.GetPosition(this)));
        if (i < 0) return;
        e.Handled = true;
        if (i != range) RangePicked?.Invoke(i);
    }

    private static string Format(double v, StockSeries s) => v.ToString("N" + s.Decimals, CultureInfo.CurrentCulture);

    /// <summary>A close's time in your time zone, as precise as the range: "10:35 AM", "Tue 2:15 PM", "Mar 4", "Mar 2021".</summary>
    internal static string Moment(long unix, int range, bool axis = false)
    {
        var t = DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime();
        var c = CultureInfo.CurrentCulture;
        return range switch
        {
            0 => t.ToString("t", c),
            1 => axis ? t.ToString("ddd", c) : t.ToString("ddd ", c) + t.ToString("t", c),
            2 => axis ? t.ToString("MMM d", c) : t.ToString("MMM d, ", c) + t.ToString("t", c),
            6 or 7 => t.ToString(axis ? "yyyy" : "MMM yyyy", c),
            _ => t.ToString(axis ? "MMM d" : "MMM d, yyyy", c),
        };
    }

    private static FormattedText Label(string text, double size, Typeface face, Brush brush, double dip, double maxWidth = 0, int lines = 1)
    {
        var f = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dip);
        if (maxWidth > 0)
        {
            f.MaxTextWidth = Math.Max(1, maxWidth);
            f.MaxLineCount = lines;
            f.Trimming = TextTrimming.CharacterEllipsis;
        }
        return f;
    }
}
