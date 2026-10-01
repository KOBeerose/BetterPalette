// Image conversion (Ctrl+K on image files): PNG, JPEG, TIFF, BMP, or half size, written next to the
// original ("pic.png" → "pic.jpg", "pic 2.jpg" if that's taken). Never overwrites, never deletes.
// Port of macos/Sources/ImageConvert.swift, through WIC (System.Windows.Media.Imaging). Runs off the UI thread.
//
// Differences from the Mac: no HEIC output (Windows has no in-box HEIC encoder); JPEG and BMP are
// flattened onto white (they have no alpha); output is 8 bits per channel; metadata (EXIF) isn't copied,
// and EXIF rotation isn't applied.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterPalette;

internal static class ImageConvert
{
    public enum Target { Png, Jpeg, Tiff, Bmp }

    public static string Ext(Target t) => t switch { Target.Jpeg => "jpg", Target.Tiff => "tiff", Target.Bmp => "bmp", _ => "png" };
    public static string Label(Target t) => t.ToString().ToUpperInvariant();

    /// <summary>Extensions WIC decodes on a stock Windows (WebP and HEIC need the Store codecs; they fail cleanly without them).</summary>
    private static readonly HashSet<string> Readable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".tif", ".tiff", ".bmp", ".gif", ".ico", ".jxr", ".wdp", ".webp", ".heic", ".heif",
    };

    /// <summary>By extension only: cheap enough to ask on every selection change.</summary>
    public static bool IsImage(string path) => Readable.Contains(Path.GetExtension(path));

    /// <summary>The target an extension already is (so "Convert to" can leave it out).</summary>
    public static Target? TargetOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => Target.Png,
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => Target.Jpeg,
        ".tif" or ".tiff" => Target.Tiff,
        ".bmp" => Target.Bmp,
        _ => null,
    };

    /// <summary>Converts (and optionally scales) each image; returns the files written. `target` null keeps
    /// the format (PNG when WIC can't write it, e.g. WebP).</summary>
    public static List<string> Convert(IEnumerable<string> files, Target? target, double scale = 1)
    {
        var written = new List<string>();
        foreach (var file in files)
        {
            try
            {
                if (ConvertOne(file, target, scale) is { } output) written.Add(output);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException
                                          or ArgumentException or InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException)
            {
                // Not an image WIC can read, or the folder isn't writable: skip it, the HUD says what was saved.
            }
        }
        return written;
    }

    private static string? ConvertOne(string file, Target? requested, double scale)
    {
        if (!File.Exists(file)) return null;
        BitmapSource frame;
        using (var input = File.OpenRead(file))
        {
            // OnLoad: decode now so the file can be closed; IgnoreColorProfile keeps it to plain sRGB pixels.
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            frame = decoder.Frames[0];
        }
        var target = requested ?? TargetOf(file) ?? Target.Png;
        if (scale < 1)
        {
            int w = Math.Max(1, (int)Math.Round(frame.PixelWidth * scale)), h = Math.Max(1, (int)Math.Round(frame.PixelHeight * scale));
            // TransformedBitmap scales through WIC's IWICBitmapScaler (Fant), one pass, no intermediate copies.
            frame = new TransformedBitmap(frame, new ScaleTransform(w / (double)frame.PixelWidth, h / (double)frame.PixelHeight));
        }
        frame = target is Target.Jpeg or Target.Bmp ? OnWhite(frame) : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        frame.Freeze();

        BitmapEncoder encoder = target switch
        {
            Target.Jpeg => new JpegBitmapEncoder { QualityLevel = 90 },
            Target.Tiff => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
            Target.Bmp => new BmpBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        encoder.Frames.Add(BitmapFrame.Create(frame));

        var dir = Path.GetDirectoryName(file) ?? ".";
        var name = Path.GetFileNameWithoutExtension(file) + (scale < 1 ? $" ({(int)Math.Round(scale * 100)}%)" : "");
        var ext = Ext(target);
        for (int n = 1; n < 1000; n++)
        {
            var output = Path.Combine(dir, (n == 1 ? name : $"{name} {n}") + "." + ext);
            if (File.Exists(output)) continue;
            FileStream stream;
            // CreateNew: if something appeared there since the check, we move on rather than overwrite it.
            try { stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(output)) { continue; }
            using (stream) encoder.Save(stream);
            return output;
        }
        return null;
    }

    /// <summary>Flattens onto white, as JPEG and BMP have no alpha (a straight format conversion would
    /// turn transparent pixels black).</summary>
    private static BitmapSource OnWhite(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var pixels = new byte[(long)stride * h];
        bgra.CopyPixels(pixels, stride, 0);
        var rgb = new byte[(long)w * 3 * h];
        for (long i = 0, o = 0; i < pixels.LongLength; i += 4, o += 3)
        {
            int a = pixels[i + 3];
            // out = c·a + 255·(1 − a), in 0…255 integer maths
            rgb[o] = (byte)((pixels[i] * a + 255 * (255 - a) + 127) / 255);
            rgb[o + 1] = (byte)((pixels[i + 1] * a + 255 * (255 - a) + 127) / 255);
            rgb[o + 2] = (byte)((pixels[i + 2] * a + 255 * (255 - a) + 127) / 255);
        }
        return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, rgb, w * 3);
    }
}
