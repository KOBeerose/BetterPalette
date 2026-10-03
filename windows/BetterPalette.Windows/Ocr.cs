// OCR through Windows.Media.Ocr (the Mac uses Vision): "Copy Text from Clipboard Image" and "Copy Text (OCR)"
// on images. WinRT comes from the Windows SDK target framework's projections (no NuGet package).
//
// Everything that names a WinRT type lives in this file, so Microsoft.Windows.SDK.NET.dll (about 25 MB)
// is only loaded the first time you run OCR, never at startup or while typing.
//
// QR codes: Windows has no in-box decoder (Windows.Devices.PointOfService's barcode scanner needs a
// scanner device), so "Scan QR Code" isn't ported.

using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace BetterPalette;

internal static class Ocr
{
    public sealed class UnavailableException : Exception
    {
        public UnavailableException() : base("No OCR language is installed: add one in Settings → Time & language → Language & region (with “Optical character recognition”)") { }
    }

    /// <summary>The recognised text, one line per line, or "" when there's none. Throws UnavailableException
    /// when no installed language supports OCR. Call from a background thread.</summary>
    public static Task<string> RecognizeAsync(byte[] encodedImage) => RecognizeAsync(CreateEngine(), encodedImage);

    /// <summary>The engine for the user's profile languages, in order (e.g. English, then French), as Windows' Snipping
    /// Tool does. Reuse it for a batch: creating one loads the language model.</summary>
    public static OcrEngine CreateEngine() => OcrEngine.TryCreateFromUserProfileLanguages() ?? throw new UnavailableException();

    public static async Task<string> RecognizeAsync(OcrEngine engine, byte[] encodedImage)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(encodedImage);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream(); // keep the stream open after the writer is disposed
        }
        stream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(stream);
        // OcrEngine refuses images larger than OcrEngine.MaxImageDimension on either side; scale those down, keeping the aspect.
        uint w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight, max = OcrEngine.MaxImageDimension;
        var transform = new BitmapTransform();
        if (w > max || h > max)
        {
            double f = Math.Min((double)max / w, (double)max / h);
            transform.ScaledWidth = Math.Max(1, (uint)(w * f));
            transform.ScaledHeight = Math.Max(1, (uint)(h * f));
            transform.InterpolationMode = BitmapInterpolationMode.Fant;
        }
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join("\n", result.Lines.Select(l => l.Text)).Trim();
    }

    /// <summary>The language the engine would use ("en-US"), or null: for --selftest.</summary>
    public static string? EngineLanguage() => OcrEngine.TryCreateFromUserProfileLanguages()?.RecognizerLanguage?.LanguageTag;
}
