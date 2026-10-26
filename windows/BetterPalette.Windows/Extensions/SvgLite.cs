// Just enough SVG for extension icons, since WPF draws none: path, rect, circle, ellipse, line, polyline, polygon and
// g, with fill / stroke / opacity / fill-rule / style="" / transform, viewBox scaling (xMidYMid meet), currentColor (as
// the palette's text colour) and gradients (as their first stop's colour). Not drawn: text, images, filters, masks,
// clip paths, <use>. Path data is re-tokenized first, because SVG allows "1.5.5" and "a1 1 0 001 1", which WPF's
// path mini-language doesn't. The Mac decodes SVG with AppKit (ExtIcons.decodable); this stands in for that.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace BetterPalette.Extensions;

internal static partial class SvgLite
{
    /// <summary>The palette's text colour (light on the dark theme, dark on the light one): icons follow the theme.</summary>
    private static Color CurrentColor => PaletteTheme.Current.IconInk;

    private sealed record Style(Brush? Fill, Brush? Stroke, double StrokeWidth, double Opacity, FillRule Rule);

    /// <summary>The SVG as a frozen vector image `size` units square (aspect kept), or null if it can't be read.</summary>
    public static DrawingImage? Render(string svg, double size = 24)
    {
        XElement root;
        try
        {
            using var reader = XmlReader.Create(new StringReader(svg), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            root = XElement.Load(reader);
        }
        catch (XmlException) { return null; }
        if (root.Name.LocalName != "svg") return null;
        var gradients = root.Descendants().Where(e => e.Name.LocalName is "linearGradient" or "radialGradient")
            .Where(e => e.Attribute("id") != null)
            .ToDictionary(e => e.Attribute("id")!.Value, e => e.Elements().FirstOrDefault(s => s.Name.LocalName == "stop") is { } stop ? StopColor(stop) : (Color?)null);
        var box = ViewBox(root);
        if (box.Width <= 0 || box.Height <= 0) return null;
        var group = new DrawingGroup();
        var initial = new Style(Brushes.Black, null, 1, 1, FillRule.Nonzero);
        try { Walk(root, group, initial, gradients); }
        catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException) { return null; }
        if (group.Children.Count == 0) return null;
        double k = Math.Min(size / box.Width, size / box.Height);
        var placed = new DrawingGroup
        {
            Transform = new MatrixTransform(k, 0, 0, k, (size - box.Width * k) / 2 - box.X * k, (size - box.Height * k) / 2 - box.Y * k),
            ClipGeometry = new RectangleGeometry(box),
        };
        placed.Children.Add(group);
        var canvas = new DrawingGroup();
        canvas.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, size, size))));
        canvas.Children.Add(placed);
        var image = new DrawingImage(canvas);
        image.Freeze();
        return image;
    }

    private static Rect ViewBox(XElement root)
    {
        if (root.Attribute("viewBox")?.Value is { } vb)
        {
            var n = Numbers(vb);
            if (n.Count == 4) return new Rect(n[0], n[1], n[2], n[3]);
        }
        double w = Length(root.Attribute("width")?.Value) ?? 24, h = Length(root.Attribute("height")?.Value) ?? 24;
        return new Rect(0, 0, w, h);
    }

    private static double? Length(string? s)
    {
        if (s == null) return null;
        var m = NumberPrefix().Match(s);
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !s.EndsWith('%') ? v : null;
    }

    private static void Walk(XElement element, DrawingGroup into, Style inherited, Dictionary<string, Color?> gradients)
    {
        foreach (var e in element.Elements())
        {
            var name = e.Name.LocalName;
            if (name is "defs" or "clipPath" or "mask" or "symbol" or "title" or "desc" or "metadata" or "style" or "linearGradient" or "radialGradient" or "pattern" or "filter") continue;
            if (Attr(e, "display") == "none" || Attr(e, "visibility") == "hidden") continue;
            var style = Resolve(e, inherited, gradients);
            var transform = e.Attribute("transform")?.Value is { } t ? Transform(t) : null;
            if (name == "g" || name == "a" || name == "svg")
            {
                var group = new DrawingGroup { Opacity = Num(Attr(e, "opacity")) ?? 1 };
                if (transform != null) group.Transform = transform;
                Walk(e, group, style with { Opacity = 1 }, gradients);
                into.Children.Add(group);
                continue;
            }
            Geometry? geometry = name switch
            {
                "path" => e.Attribute("d")?.Value is { } d ? PathData(d, style.Rule) : null,
                "rect" => Rect(e),
                "circle" => new EllipseGeometry(new Point(N(e, "cx"), N(e, "cy")), N(e, "r"), N(e, "r")),
                "ellipse" => new EllipseGeometry(new Point(N(e, "cx"), N(e, "cy")), N(e, "rx"), N(e, "ry")),
                "line" => Poly(new[] { N(e, "x1"), N(e, "y1"), N(e, "x2"), N(e, "y2") }, closed: false),
                "polyline" => Poly(Numbers(e.Attribute("points")?.Value ?? ""), closed: false),
                "polygon" => Poly(Numbers(e.Attribute("points")?.Value ?? ""), closed: true),
                _ => null,
            };
            if (geometry == null) continue;
            if (transform != null) geometry.Transform = transform;
            var pen = style.Stroke != null && style.StrokeWidth > 0 ? new Pen(style.Stroke, style.StrokeWidth) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round } : null;
            Drawing drawing = new GeometryDrawing(style.Fill, pen, geometry);
            if (style.Opacity < 1)
            {
                var faded = new DrawingGroup { Opacity = style.Opacity };
                faded.Children.Add(drawing);
                drawing = faded;
            }
            into.Children.Add(drawing);
        }
    }

    private static Geometry? Rect(XElement e)
    {
        double w = N(e, "width"), h = N(e, "height");
        if (w <= 0 || h <= 0) return null;
        double rx = Num(e.Attribute("rx")?.Value) ?? Num(e.Attribute("ry")?.Value) ?? 0, ry = Num(e.Attribute("ry")?.Value) ?? rx;
        return new RectangleGeometry(new Rect(N(e, "x"), N(e, "y"), w, h), rx, ry);
    }

    private static Geometry? Poly(IReadOnlyList<double> n, bool closed)
    {
        if (n.Count < 4) return null;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(n[0], n[1]), closed, closed);
            for (int i = 2; i + 1 < n.Count; i += 2) c.LineTo(new Point(n[i], n[i + 1]), true, true);
        }
        return g;
    }

    private static double N(XElement e, string attr) => Num(e.Attribute(attr)?.Value) ?? 0;

    private static double? Num(string? s) => s != null && double.TryParse(NumberPrefix().Match(s).Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>An attribute or the same property in style="…".</summary>
    private static string? Attr(XElement e, string name)
    {
        if (e.Attribute("style")?.Value is { } style)
        {
            foreach (var part in style.Split(';'))
            {
                int colon = part.IndexOf(':');
                if (colon > 0 && part[..colon].Trim() == name) return part[(colon + 1)..].Trim();
            }
        }
        return e.Attribute(name)?.Value.Trim();
    }

    private static Style Resolve(XElement e, Style inherited, Dictionary<string, Color?> gradients)
    {
        var fill = Attr(e, "fill") is { } f ? Paint(f, gradients) ?? (f == "none" ? null : inherited.Fill) : inherited.Fill;
        if (Attr(e, "fill") == "none") fill = null;
        var stroke = Attr(e, "stroke") is { } s ? (s == "none" ? null : Paint(s, gradients) ?? inherited.Stroke) : inherited.Stroke;
        double width = Num(Attr(e, "stroke-width")) ?? inherited.StrokeWidth;
        double opacity = Num(Attr(e, "opacity")) ?? 1;
        if (Num(Attr(e, "fill-opacity")) is { } fo && fill is SolidColorBrush fb) fill = WithAlpha(fb.Color, fo);
        if (Num(Attr(e, "stroke-opacity")) is { } so && stroke is SolidColorBrush sb) stroke = WithAlpha(sb.Color, so);
        var rule = Attr(e, "fill-rule") is { } r ? (r == "evenodd" ? FillRule.EvenOdd : FillRule.Nonzero) : inherited.Rule;
        return new Style(fill, stroke, width, inherited.Opacity * opacity, rule);
    }

    private static Brush WithAlpha(Color c, double a)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(c.A * a, 0, 255), c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    private static Brush? Paint(string value, Dictionary<string, Color?> gradients)
    {
        if (value.StartsWith("url(", StringComparison.Ordinal))
        {
            var id = value[4..].Trim(')', ' ', '#', '\'', '"');
            return gradients.GetValueOrDefault(id) is { } g ? Solid(g) : null;
        }
        return ParseColor(value) is { } c ? Solid(c) : null;
    }

    private static Brush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Color? StopColor(XElement stop) =>
        Attr(stop, "stop-color") is { } c && ParseColor(c) is { } color
            ? Num(Attr(stop, "stop-opacity")) is { } o ? Color.FromArgb((byte)Math.Clamp(o * 255, 0, 255), color.R, color.G, color.B) : color
            : null;

    /// <summary>CSS colours: #rgb, #rgba, #rrggbb, #rrggbbaa (CSS order, not WPF's #argb), rgb()/rgba(), names.</summary>
    public static Color? ParseColor(string s)
    {
        s = s.Trim();
        if (s is "none" or "transparent") return Colors.Transparent;
        if (s == "currentColor") return CurrentColor;
        if (s.StartsWith('#'))
        {
            var hex = s[1..];
            if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(c => $"{c}{c}"));
            if ((hex.Length is 6 or 8) && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
            {
                return hex.Length == 6
                    ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v)
                    : Color.FromArgb((byte)v, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8));
            }
            return null;
        }
        if (s.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
        {
            var n = Numbers(s[(s.IndexOf('(') + 1)..]);
            if (n.Count >= 3)
            {
                byte C(double x) => (byte)Math.Clamp(Math.Round(x), 0, 255);
                return Color.FromArgb(n.Count > 3 ? C(n[3] <= 1 ? n[3] * 255 : n[3]) : (byte)255, C(n[0]), C(n[1]), C(n[2]));
            }
            return null;
        }
        try { return ColorConverter.ConvertFromString(s) is Color named ? named : null; }
        catch (FormatException) { return null; }
    }

    private static Transform? Transform(string text)
    {
        var group = new TransformGroup();
        foreach (Match m in TransformPart().Matches(text))
        {
            var n = Numbers(m.Groups[2].Value);
            Transform? t = m.Groups[1].Value switch
            {
                "translate" when n.Count >= 1 => new TranslateTransform(n[0], n.Count > 1 ? n[1] : 0),
                "scale" when n.Count >= 1 => new ScaleTransform(n[0], n.Count > 1 ? n[1] : n[0]),
                "rotate" when n.Count >= 1 => new RotateTransform(n[0], n.Count > 2 ? n[1] : 0, n.Count > 2 ? n[2] : 0),
                "matrix" when n.Count == 6 => new MatrixTransform(n[0], n[1], n[2], n[3], n[4], n[5]),
                _ => null,
            };
            if (t != null) group.Children.Insert(0, t); // SVG applies the rightmost first
        }
        return group.Children.Count == 0 ? null : group;
    }

    private static Geometry? PathData(string d, FillRule rule)
    {
        var normalized = NormalizePath(d);
        if (normalized.Length == 0) return null;
        var geometry = Geometry.Parse((rule == FillRule.EvenOdd ? "F0 " : "F1 ") + normalized);
        return geometry;
    }

    /// <summary>Re-emits SVG path data with every number separated, and arc flags split ("a1 1 0 001 1").</summary>
    internal static string NormalizePath(string d)
    {
        var sb = new StringBuilder();
        int i = 0;
        char command = ' ';
        int argIndex = 0;
        while (i < d.Length)
        {
            char c = d[i];
            if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
            if (char.IsAsciiLetter(c) && c is not ('e' or 'E'))
            {
                command = c;
                argIndex = 0;
                sb.Append(c).Append(' ');
                i++;
                continue;
            }
            // Arc flags (the 4th and 5th of each 7 arguments) are single digits with no separator required.
            if (command is 'a' or 'A' && argIndex % 7 is 3 or 4 && c is '0' or '1')
            {
                sb.Append(c).Append(' ');
                argIndex++;
                i++;
                continue;
            }
            int start = i;
            if (c is '+' or '-') i++;
            bool dot = false, exp = false;
            while (i < d.Length)
            {
                char x = d[i];
                if (char.IsAsciiDigit(x)) { i++; continue; }
                if (x == '.' && !dot && !exp) { dot = true; i++; continue; }
                if (x is 'e' or 'E' && !exp && i + 1 < d.Length) { exp = true; i++; if (d[i] is '+' or '-') i++; continue; }
                break;
            }
            if (i == start) { i++; continue; } // a stray character
            sb.Append(d, start, i - start).Append(' ');
            argIndex++;
        }
        return sb.ToString().Trim();
    }

    private static List<double> Numbers(string s)
    {
        var output = new List<double>();
        foreach (Match m in NumberToken().Matches(s))
        {
            if (double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) output.Add(v);
        }
        return output;
    }

    [GeneratedRegex(@"^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?")]
    private static partial Regex NumberPrefix();

    [GeneratedRegex(@"[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?")]
    private static partial Regex NumberToken();

    [GeneratedRegex(@"(translate|scale|rotate|matrix|skewX|skewY)\s*\(([^)]*)\)")]
    private static partial Regex TransformPart();
}
