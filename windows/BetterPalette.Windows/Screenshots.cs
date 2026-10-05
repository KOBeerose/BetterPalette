// Search Screenshots (cmd:screenshots): the pictures in Windows' Screenshots folder (FOLDERID_Screenshots, where
// Win+PrtScn and the Snipping Tool save), searchable by name, date and the text in them. The Windows side of
// macos/Sources/Screens.swift's Screenshots (PARITY item 18).
//
// - The folder is rescanned each time the mode opens (one directory read, off the UI thread), newest first, 400 at most.
// - Text is read with Ocr.cs on one lowest-priority background thread, newest first, and kept in memory for this run
//   only: screenshots can hold anything, so their text is never written to disk (as on the Mac).
// - Search is the Mac's: every word must be in the file name, the text, or the date written out ("Saturday, October 3, 2026").
// - Thumbnails are decoded small, only for rows on screen, and cached (300 at most).

using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed record Screenshot(string Path, DateTime Modified)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

internal sealed class Screenshots
{
    public static Screenshots Shared { get; } = new();

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".heic", ".tif", ".tiff" };

    /// <summary>UI thread: the scanned list, newest first.</summary>
    public List<Screenshot> Shots { get; private set; } = new();
    public bool Scanned { get; private set; }
    /// <summary>path → recognised text ("" when there's none). Written on the UI thread only.</summary>
    private readonly Dictionary<string, string> text = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> todo = new();
    private readonly HashSet<string> inFlight = new();
    private bool reading;
    /// <summary>No OCR language: the rest is searchable by name and date only.</summary>
    public bool OcrUnavailable { get; private set; }

    public static string Folder =>
        DesktopNative.KnownFolder(DesktopNative.FOLDERID_Screenshots)
        ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    public int Pending => OcrUnavailable ? 0 : Shots.Count(s => !text.ContainsKey(s.Path));
    public string? TextOf(string path) => text.GetValueOrDefault(path);

    /// <summary>Rescans the folder off the UI thread, then reads the new ones' text in the background. `changed` runs on
    /// the UI thread after the scan and every few pictures read.</summary>
    public void Refresh(Dispatcher ui, Action changed)
    {
        if (frozen) return;
        Task.Run(() => Scan(Folder)).ContinueWith(t => ui.BeginInvoke(() =>
        {
            Shots = t.IsCompletedSuccessfully ? t.Result : new();
            Scanned = true;
            changed();
            if (OcrUnavailable) return;
            foreach (var s in Shots) if (!text.ContainsKey(s.Path) && !inFlight.Contains(s.Path) && !todo.Contains(s.Path)) todo.Enqueue(s.Path);
            ReadAll(ui, changed);
        }), TaskScheduler.Default);
    }

    /// <summary>The pictures in `folder`, newest first, 400 at most.</summary>
    internal static List<Screenshot> Scan(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                .Where(f => Extensions.Contains(f.Extension))
                .Select(f => new Screenshot(f.FullName, f.LastWriteTimeUtc))
                .OrderByDescending(s => s.Modified)
                .Take(400)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return new(); }
    }

    /// <summary>What's queued, one picture at a time on one lowest-priority thread with one OCR engine (loading the
    /// language model once, not per picture); the UI hears about it every 8 pictures and at the end.</summary>
    private void ReadAll(Dispatcher ui, Action changed)
    {
        if (reading || todo.Count == 0) return;
        reading = true;
        var batch = todo.ToList();
        todo.Clear();
        inFlight.UnionWith(batch);
        var thread = new Thread(() =>
        {
            global::Windows.Media.Ocr.OcrEngine? engine = null;
            bool unavailable = false;
            int done = 0;
            foreach (var path in batch)
            {
                string found = "";
                try
                {
                    engine ??= Ocr.CreateEngine();
                    found = Ocr.RecognizeAsync(engine, File.ReadAllBytes(path)).GetAwaiter().GetResult();
                }
                catch (Ocr.UnavailableException) { unavailable = true; break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException or InvalidOperationException) { }
                bool tell = ++done % 8 == 0;
                ui.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    text[path] = found;
                    inFlight.Remove(path);
                    if (tell) changed();
                });
            }
            ui.BeginInvoke(DispatcherPriority.Background, () =>
            {
                reading = false;
                inFlight.Clear();
                if (unavailable) { OcrUnavailable = true; todo.Clear(); }
                changed();
                ReadAll(ui, changed); // pictures that arrived meanwhile
            });
        })
        // Normal priority, not Lowest: with every core busy a lowest-priority thread never ran (0 pictures read in 8 s),
        // and the UI thread stalled with it for 6-11 s (--verify-live, 2026-10-05). The recognition itself runs in
        // Windows' own threads; this one mostly waits for it.
        { IsBackground = true, Name = "BetterPalette screenshot OCR" };
        thread.Start();
    }

    private bool frozen;

    /// <summary>For the self-test: these pictures and texts from now on (nothing is scanned or read).</summary>
    internal void UseForTest(List<Screenshot> shots, Dictionary<string, string> texts)
    {
        frozen = true;
        Shots = shots;
        Scanned = true;
        text.Clear();
        foreach (var (path, t) in texts) text[path] = t;
    }

    public List<Screenshot> Search(string query) => Shots.Where(s => Matches(s, TextOf(s.Path) ?? "", query, CultureInfo.CurrentCulture)).ToList();

    /// <summary>The Mac's filter: every word in the name, the text or the date written out in full.</summary>
    internal static bool Matches(Screenshot s, string recognized, string query, CultureInfo culture)
    {
        var words = query.ToLower(culture).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return true;
        // The long date has no weekday in some regions ("3 October 2026" in en-GB, "October 3, 2026" in en-CA): add it, as the Mac's full date has.
        var when = s.Modified.ToLocalTime();
        var hay = (s.Name + " " + recognized + " " + when.ToString("dddd", culture) + " " + when.ToString("D", culture)).ToLower(culture);
        return words.All(w => hay.Contains(w, StringComparison.Ordinal));
    }

    // ---- Thumbnails --------------------------------------------------------------------------------

    private static readonly Dictionary<string, ImageSource> Thumbs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Sets the row's icon from a small decode on the thread pool (cached; only drawn rows ask).</summary>
    public static void Thumbnail(string path, int px, Row row)
    {
        if (Thumbs.TryGetValue(path, out var cached)) { row.Icon = cached; return; }
        Task.Run(() => Decode(path, px)).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully || t.Result is not { } image) return;
            if (Thumbs.Count > 300) Thumbs.Clear();
            Thumbs[path] = image;
            row.Icon = image;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    internal static ImageSource? Decode(string path, int px)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = px;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();
            bmp.Freeze();
            // Rows draw icons in a square: letterbox the picture so it keeps its shape.
            double w = bmp.PixelWidth, h = bmp.PixelHeight, side = Math.Max(w, h);
            if (side <= 0) return null;
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new System.Windows.Rect(0, 0, side, side))));
            group.Children.Add(new ImageDrawing(bmp, new System.Windows.Rect((side - w) / 2, (side - h) / 2, w, h)));
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
    }
}
