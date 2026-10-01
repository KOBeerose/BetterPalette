// Colours typed into the search ("#ff8800", "#f80", "rgb(255 136 0)", "hsl(32, 100%, 50%)") show a
// swatch and every format to copy: HEX, RGB, HSL and a CSS variable. A port of
// macos/Sources/ColorFormats.swift (minus the SwiftUI/AppKit rows and the screen picker).
// Pure logic, no WPF: the swatch itself is drawn by the palette from Hit.Detail = "swatch:#RRGGBB".

using System.Globalization;
using BetterPalette.Core;

namespace BetterPalette.Answers;

public static class ColorFormats
{
    /// <summary>sRGB components in 0…1.</summary>
    public readonly record struct Rgb(double R, double G, double B, double A);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static Rgb? Parse(string text)
    {
        var q = text.Trim().ToLowerInvariant();
        if (q.StartsWith('#'))
        {
            var hex = q[1..];
            if (hex.Length is not (3 or 4 or 6 or 8) || !hex.All(Uri.IsHexDigit)) return null;
            var full = hex.Length <= 4 ? string.Concat(hex.Select(c => $"{c}{c}")) : hex;
            if (!ulong.TryParse(full, NumberStyles.HexNumber, Inv, out var v)) return null;
            bool hasAlpha = full.Length == 8;
            int shift = hasAlpha ? 8 : 0;
            return new Rgb(((v >> (16 + shift)) & 0xff) / 255.0, ((v >> (8 + shift)) & 0xff) / 255.0,
                           ((v >> shift) & 0xff) / 255.0, hasAlpha ? (v & 0xff) / 255.0 : 1);
        }
        foreach (var fn in new[] { "rgba", "rgb", "hsla", "hsl" })
        {
            if (!q.StartsWith(fn + "(", StringComparison.Ordinal) || !q.EndsWith(')')) continue;
            var inner = q[(fn.Length + 1)..^1];
            var parts = inner.Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => double.TryParse(p.Replace("%", ""), NumberStyles.Float, Inv, out var d) ? d : (double?)null)
                .Where(d => d != null).Select(d => d!.Value).ToList();
            if (parts.Count < 3) return null;
            double a = parts.Count > 3 ? (parts[3] > 1 ? parts[3] / 100 : parts[3]) : 1;
            if (fn.StartsWith("rgb", StringComparison.Ordinal))
            {
                if (parts.Take(3).Any(p => p < 0 || p > 255)) return null;
                return new Rgb(parts[0] / 255, parts[1] / 255, parts[2] / 255, a);
            }
            return Hsl(parts[0], parts[1] / 100, parts[2] / 100, a);
        }
        return null;
    }

    private static Rgb Hsl(double h, double s, double l, double a)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double hp = ((h % 360) + 360) % 360 / 60;
        double x = c * (1 - Math.Abs(hp % 2 - 1));
        var (r1, g1, b1) = hp switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        double m = l - c / 2;
        return new Rgb(r1 + m, g1 + m, b1 + m, a);
    }

    /// <summary>Swift's .rounded() is "half away from zero"; C#'s default is banker's rounding.</summary>
    private static int Byte(double v) => (int)Math.Round(v * 255, MidpointRounding.AwayFromZero);

    public static string Hex(Rgb c)
    {
        var s = $"#{Byte(c.R):X2}{Byte(c.G):X2}{Byte(c.B):X2}";
        return c.A < 1 ? s + Byte(c.A).ToString("X2", Inv) : s;
    }

    public static List<(string Label, string Value)> Formats(Rgb c)
    {
        int r = Byte(c.R), g = Byte(c.G), b = Byte(c.B);
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)), l = (max + min) / 2;
        double h = 0, s = 0;
        if (max != min)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == c.R ? (c.G - c.B) / d + (c.G < c.B ? 6 : 0) : max == c.G ? (c.B - c.R) / d + 2 : (c.R - c.G) / d + 4;
            h *= 60;
        }
        string Round(double v) => ((int)Math.Round(v, MidpointRounding.AwayFromZero)).ToString(Inv);
        var alpha = c.A < 1 ? " / " + c.A.ToString("0.00", Inv) : "";
        return new()
        {
            ("HEX", Hex(c)),
            ("RGB", $"rgb({r}, {g}, {b}{(c.A < 1 ? ", " + c.A.ToString("0.00", Inv) : "")})"),
            ("HSL", $"hsl({Round(h)}, {Round(s * 100)}%, {Round(l * 100)}%{alpha})"),
            ("CSS variable", $"--color: {Hex(c)};"),
        };
    }

    /// <summary>One row per format; ↵ copies it. The palette draws the swatch from Detail.</summary>
    public static List<Hit> Hits(string query)
    {
        if (Parse(query) is not { } c) return new();
        var swatch = "swatch:" + Hex(c);
        return Formats(c).Select(f => new Hit(Kind.Glance, f.Value, f.Label, "copy:" + f.Value) { Detail = swatch }).ToList();
    }
}
