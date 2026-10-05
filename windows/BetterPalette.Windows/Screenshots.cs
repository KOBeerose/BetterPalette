// Search Screenshots (cmd:screenshots): the pictures in Windows' Screenshots folder (FOLDERID_Screenshots, where
// Win+PrtScn and the Snipping Tool save), searchable by name, date and the text in them. The Windows side of
// macos/Sources/Screens.swift's Screenshots (PARITY item 18).
//
// - The folder is rescanned each time the mode opens (one directory read, off the UI thread), newest first, 400 at most.
// - Text is read with Ocr.cs on one lowest-priority background thread, newest first, and kept in memory for this run
//   only: screenshots can hold anything, so their text is never written to disk (as on the Mac).
// - Search is the Mac's: every word must be in the file name, the text, or the date written out ("Saturday, October 3, 2026").
// - The mode is a grid of thumbnails (PaletteWindow.Grids.cs): only tiles on screen ask for theirs, made off the UI
//   thread into the grid's bounded cache, which is emptied when the palette hides.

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
        var folders = Folders(Settings.Data);
        Task.Run(() => ScanAll(folders)).ContinueWith(t => ui.BeginInvoke(() =>
        {
            Shots = t.IsCompletedSuccessfully ? t.Result : new();
            Scanned = true;
            changed();
            if (OcrUnavailable) return;
            foreach (var s in Shots) if (!text.ContainsKey(s.Path) && !inFlight.Contains(s.Path) && !todo.Contains(s.Path)) todo.Enqueue(s.Path);
            ReadAll(ui, changed);
        }), TaskScheduler.Default);
    }

    /// <summary>Windows' Screenshots folder, then the extra ones from Settings (windowsScreenshotFolders: ShareX,
    /// Greenshot, a OneDrive folder…), with ~ and %VARS% expanded and duplicates dropped.</summary>
    internal static List<string> Folders(SettingsData s)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var output = new List<string> { Folder };
        foreach (var raw in s.ScreenshotFolders)
        {
            var f = Environment.ExpandEnvironmentVariables(raw.Trim()).Replace('/', '\\');
            if (f.StartsWith('~')) f = home + f[1..];
            f = f.TrimEnd('\\');
            if (Path.IsPathFullyQualified(f) && !output.Contains(f, StringComparer.OrdinalIgnoreCase)) output.Add(f);
        }
        return output;
    }

    /// <summary>The pictures in every folder (each read on its own; a missing one is skipped), newest first, 400 at most.</summary>
    internal static List<Screenshot> ScanAll(IReadOnlyList<string> folders) =>
        folders.Count == 1 ? Scan(folders[0]) : folders.SelectMany(Scan).OrderByDescending(s => s.Modified).Take(400).ToList();

    /// <summary>The newest picture in these folders, or null. One directory read each: call off the UI thread.</summary>
    internal static Screenshot? Latest(IReadOnlyList<string> folders) => ScanAll(folders).FirstOrDefault();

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

    public List<Screenshot> Search(string query)
    {
        var terms = Terms(query, CultureInfo.CurrentCulture);
        if (terms.Count == 0) return Shots.ToList();
        var now = DateTime.Now;
        return Shots.Where(s => Matches(s, TextOf(s.Path) ?? "", terms, CultureInfo.CurrentCulture, now)).ToList();
    }

    /// <summary>The Mac's filter: every word in the name, the text or the date written out in full. And (ROADMAP 5.24)
    /// `name:`, `text:` and `date:` in front of a word look only there: "name:invoice", "text:total",
    /// "date:today", "date:yesterday", "date:2026-10", "date:october", "date:friday". Quotes keep words together
    /// (text:"total due").</summary>
    internal static bool Matches(Screenshot s, string recognized, string query, CultureInfo culture, DateTime? now = null) =>
        Matches(s, recognized, Terms(query, culture), culture, now ?? DateTime.Now);

    private static bool Matches(Screenshot s, string recognized, List<(string? Field, string Value)> terms, CultureInfo culture, DateTime now)
    {
        if (terms.Count == 0) return true;
        var local = s.Modified.ToLocalTime();
        // The long date has no weekday in some regions ("3 October 2026" in en-GB, "October 3, 2026" in en-CA): add it, as the Mac's full date has.
        string name = s.Name.ToLower(culture), text = recognized.ToLower(culture), date = (local.ToString("dddd", culture) + " " + local.ToString("D", culture)).ToLower(culture);
        foreach (var (field, value) in terms)
        {
            bool ok = field switch
            {
                "name" => name.Contains(value, StringComparison.Ordinal),
                "text" => text.Contains(value, StringComparison.Ordinal),
                "date" => DateMatches(local, date, value, now),
                _ => name.Contains(value, StringComparison.Ordinal) || text.Contains(value, StringComparison.Ordinal) || date.Contains(value, StringComparison.Ordinal),
            };
            if (!ok) return false;
        }
        return true;
    }

    /// <summary>The query as (field, lower-cased value) terms; field is "name", "text", "date" or null (anywhere). A
    /// filter with nothing after it yet ("name:") is left out, so the list doesn't empty while it's typed.</summary>
    internal static List<(string? Field, string Value)> Terms(string query, CultureInfo culture)
    {
        var output = new List<(string?, string)>();
        int i = 0;
        while (i < query.Length)
        {
            if (char.IsWhiteSpace(query[i])) { i++; continue; }
            string? field = null;
            foreach (var f in new[] { "name", "text", "date" })
            {
                if (string.Compare(query, i, f + ":", 0, f.Length + 1, StringComparison.OrdinalIgnoreCase) == 0) { field = f; i += f.Length + 1; break; }
            }
            int start = i;
            string value;
            if (i < query.Length && query[i] == '"')
            {
                int close = query.IndexOf('"', i + 1);
                value = close < 0 ? query[(i + 1)..] : query[(i + 1)..close];
                i = close < 0 ? query.Length : close + 1;
            }
            else
            {
                while (i < query.Length && !char.IsWhiteSpace(query[i])) i++;
                value = query[start..i];
            }
            value = value.Trim().ToLower(culture);
            if (value.Length > 0) output.Add((field, value));
        }
        return output;
    }

    /// <summary>date: today, yesterday, a year / year-month / year-month-day (2026, 2026-10, 2026-10-03), or part of
    /// the date written out ("october", "friday", "october 3" in quotes).</summary>
    private static bool DateMatches(DateTime local, string written, string value, DateTime now)
    {
        if (value == "today") return local.Date == now.Date;
        if (value == "yesterday") return local.Date == now.Date.AddDays(-1);
        var parts = value.Split('-');
        if (parts.Length <= 3 && parts[0].Length == 4 && parts.All(p => p.Length is > 0 and <= 4 && p.All(char.IsAsciiDigit)))
        {
            var n = parts.Select(int.Parse).ToArray();
            return n[0] == local.Year && (n.Length < 2 || n[1] == local.Month) && (n.Length < 3 || n[2] == local.Day);
        }
        return written.Contains(value, StringComparison.Ordinal);
    }

    // ---- Thumbnails --------------------------------------------------------------------------------

    /// <summary>The grid's tile picture (PaletteWindow.Grids.cs, on a tile worker): Explorer's thumbnail, which its cache
    /// usually has already, else the file decoded at `px` wide. Null when it can't be read.</summary>
    internal static BitmapSource? Tile(string path, int px)
    {
        if (!File.Exists(path)) return null;
        if (Shell.Thumbnail(path, px) is { } shell) return shell;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 64 << 20) return null;
            return global::BetterPalette.Extensions.ExtensionTileCache.Rasterize(File.ReadAllBytes(path), px, fill: false).Image as BitmapSource;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return null; }
    }

    /// <summary>A small letterboxed picture (--verify-live reads a few this way).</summary>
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
