// Images for extension Grid tiles (ResultsList.Tiles.cs draws them): what a Grid.Item's `content` is, and a bounded
// cache of the decoded images.
//
// - Only tiles that are drawn ask for an image, so only their files are read or fetched. Remote images follow the
//   row icons' rules (ExtensionIcons.RemoteBytes): the site's bytes are kept on disk, nothing is fetched from a private
//   domain or in a test run.
// - Reading, fetching, decoding and rasterizing happen on a few short-lived worker threads, never on the UI thread:
//   bitmaps are decoded at the size they're drawn, SVG is drawn by SvgLite and rasterized once (a screenful of vector
//   logos re-tessellated on every scroll frame is what would make scrolling stutter).
// - The newest request is served first and the backlog is capped: scrolling through 1,000 tiles loads what is on
//   screen now, not everything that flew past (a tile that comes back on screen asks again).
// - The decoded images are an LRU capped by bytes (24 MB) and dropped when the palette hides or the command ends, so
//   nothing of a grid stays in the hidden app. The workers end after a few idle seconds.

using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BetterPalette.Extensions;

/// <summary>A Grid.Item's content, resolved: a colour, an image to load (key + bytes), or a glyph / emoji drawn as text.
/// `Draw` instead of `Bytes`: the image is made at the pixels asked for, on a worker (the built-in grids: PaletteWindow.Grids.cs).</summary>
internal sealed record ExtTileContent(ExtTileContent.Kinds Kind, Color Color = default, string Key = "", Func<byte[]?>? Bytes = null, string Text = "", Func<int, BitmapSource?>? Draw = null)
{
    public enum Kinds { None, Color, Image, Glyph, Emoji }

    public static readonly ExtTileContent None = new(Kinds.None);

    /// <summary>Raycast's Grid.Item content: an image-like (string, {source}, {fileIcon}), {color}, or {value, tooltip}
    /// around either. Pure: no file is touched here.</summary>
    public static ExtTileContent From(JsonNode? spec, InstalledExtension ext)
    {
        if (spec is JsonObject wrapped && wrapped["source"] == null && wrapped["fileIcon"] == null && wrapped["color"] == null && wrapped["value"] is { } inner) spec = inner;
        switch (spec)
        {
            case JsonValue v when v.TryGetValue<string>(out var s):
                return Resolve(s, s, ext);
            case JsonObject o when o["fileIcon"] != null:
                return new ExtTileContent(Kinds.Glyph, Text: ExtensionIcons.Glyph("blank-document"));
            case JsonObject o when o["color"] is { } color && o["source"] == null:
                return SvgLite.ParseColor(ExtensionIcons.ColorString(color)) is { } c ? new ExtTileContent(Kinds.Color, c) : None;
            case JsonObject o:
                if (ExtensionIcons.Sources(o["source"]) is { } src && Resolve(src.Light, src.Dark, ext) is { Kind: not Kinds.None } found) return found;
                return ExtensionIcons.Sources(o["fallback"]) is { } fb ? Resolve(fb.Light, fb.Dark, ext) : None;
            default:
                return None;
        }
    }

    private static ExtTileContent Resolve(string light, string dark, InstalledExtension ext)
    {
        var src = dark.Length > 0 ? dark : light; // the palette is dark
        if (src.Length == 0) return None;
        if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return new ExtTileContent(Kinds.Image, Key: "url:" + src, Bytes: () => ExtensionIcons.RemoteBytes(src));
        if (src.StartsWith("data:", StringComparison.Ordinal))
            return new ExtTileContent(Kinds.Image, Key: $"data:{src.Length}:{src.GetHashCode()}", Bytes: () => ExtensionIcons.DataUri(src));
        var path = ExtensionHost.FilePath(src);
        bool absolute = Path.IsPathRooted(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (absolute || ExtensionIcons.ImageExtensions.Contains(extension))
        {
            var file = absolute ? path : Path.Combine(ext.Assets, path);
            // Raycast's convention: icon@dark.png next to icon.png (looked for when the file is read, off the UI thread).
            var alt = !absolute && light == dark ? Path.Combine(ext.Assets, Path.ChangeExtension(path, null) + "@dark" + extension) : null;
            return new ExtTileContent(Kinds.Image, Key: "file:" + file, Bytes: () =>
            {
                if (alt != null && File.Exists(alt)) return File.ReadAllBytes(alt);
                return File.Exists(file) && new FileInfo(file).Length <= 16 << 20 ? File.ReadAllBytes(file) : null;
            });
        }
        if (src.Any(c => c > 127)) return new ExtTileContent(Kinds.Emoji, Text: src);
        return new ExtTileContent(Kinds.Glyph, Text: ExtensionIcons.Glyph(src));
    }
}

/// <summary>The decoded tile images of the grid on screen. UI-thread API; the work runs on its own threads.</summary>
internal sealed class ExtensionTileCache
{
    public const long Budget = 24 << 20;
    private const int MaxWaiting = 96, MaxWorkers = 4, IdleMs = 4000;

    private sealed record Job(string CacheKey, Func<byte[]?>? Bytes, Func<int, BitmapSource?>? Draw, int Px, bool Fill, int Generation);
    private sealed record Entry(string CacheKey, ImageSource Image, long Bytes);

    private readonly Dispatcher ui;
    private readonly Action changed;

    // UI thread only.
    private readonly Dictionary<string, LinkedListNode<Entry>> map = new();
    private readonly LinkedList<Entry> lru = new(); // most recently drawn first
    private readonly HashSet<string> failed = new();
    private long bytes;

    // Shared with the workers.
    private readonly object gate = new();
    private readonly List<Job> waiting = new(); // newest last
    private readonly HashSet<string> wanted = new(); // waiting or being loaded
    private int workers, busy, generation;

    public ExtensionTileCache(Dispatcher ui, Action changed)
    {
        this.ui = ui;
        this.changed = changed;
    }

    public int Count => map.Count;
    public long Bytes => bytes;
    /// <summary>Images decoded since this cache was made (tests).</summary>
    public int Loaded { get; private set; }
    public bool Idle { get { lock (gate) return waiting.Count == 0 && busy == 0 && wanted.Count == 0; } }
    /// <summary>The images that couldn't be read, fetched or decoded (tests).</summary>
    public IReadOnlyCollection<string> FailedKeys => failed;
    public int Workers { get { lock (gate) return workers; } }

    /// <summary>The image for `content` at `px` pixels, or null: not an image, failed, or loading (then `changed` runs
    /// once it's there).</summary>
    public ImageSource? Get(ExtTileContent content, int px, bool fill)
    {
        if (content.Kind != ExtTileContent.Kinds.Image || (content.Bytes == null && content.Draw == null)) return null;
        var key = $"{content.Key}@{px}{(fill ? "f" : "")}";
        if (map.TryGetValue(key, out var node))
        {
            if (node != lru.First) { lru.Remove(node); lru.AddFirst(node); }
            return node.Value.Image;
        }
        if (failed.Contains(key)) return null;
        lock (gate)
        {
            if (!wanted.Add(key))
            {
                // Still waiting and on screen again: back to the front of the queue.
                int at = waiting.FindIndex(j => j.CacheKey == key);
                if (at >= 0 && at < waiting.Count - 1) { var job = waiting[at]; waiting.RemoveAt(at); waiting.Add(job); }
                return null;
            }
            waiting.Add(new Job(key, content.Bytes, content.Draw, px, fill, generation));
            if (waiting.Count > MaxWaiting)
            {
                wanted.Remove(waiting[0].CacheKey); // scrolled past long ago: it asks again if it comes back
                waiting.RemoveAt(0);
            }
            if (workers < MaxWorkers && workers - busy < waiting.Count)
            {
                workers++;
                var thread = new Thread(Work) { IsBackground = true, Name = "BetterPalette tiles", Priority = ThreadPriority.BelowNormal };
                thread.SetApartmentState(ApartmentState.STA); // RenderTargetBitmap
                thread.Start();
            }
            else Monitor.Pulse(gate);
        }
        return null;
    }

    /// <summary>Drops every image and every pending request (the palette hid, or the command ended).</summary>
    public void Clear()
    {
        lock (gate)
        {
            generation++;
            waiting.Clear();
            wanted.Clear();
        }
        map.Clear();
        lru.Clear();
        failed.Clear();
        bytes = 0;
    }

    private void Work()
    {
        try
        {
            while (true)
            {
                Job job;
                lock (gate)
                {
                    while (waiting.Count == 0)
                    {
                        if (!Monitor.Wait(gate, IdleMs) && waiting.Count == 0) { workers--; return; }
                    }
                    job = waiting[^1];
                    waiting.RemoveAt(waiting.Count - 1);
                    busy++;
                }
                ImageSource? image = null;
                long size = 0;
                try
                {
                    if (job.Draw != null)
                    {
                        if (job.Draw(job.Px) is { } drawn) { if (!drawn.IsFrozen) drawn.Freeze(); (image, size) = (drawn, (long)drawn.PixelWidth * drawn.PixelHeight * 4); }
                    }
                    else if (job.Bytes?.Invoke() is { Length: > 0 } data) (image, size) = Rasterize(data, job.Px, job.Fill);
                }
                catch (Exception)
                {
                    // Whatever a codec or a malformed file throws: the tile stays empty; an image never takes the app down.
                }
                lock (gate) busy--;
                ui.BeginInvoke(DispatcherPriority.Background, () => Arrived(job, image, size));
            }
        }
        finally
        {
            // A thread that made WPF objects owns a Dispatcher: end it with the thread.
            Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
        }
    }

    private void Arrived(Job job, ImageSource? image, long size)
    {
        lock (gate)
        {
            if (job.Generation != generation) return; // cleared meanwhile
            wanted.Remove(job.CacheKey);
        }
        if (image == null)
        {
            if (failed.Count > 4000) failed.Clear();
            failed.Add(job.CacheKey);
            return;
        }
        Loaded++;
        if (map.Remove(job.CacheKey, out var old)) { bytes -= old.Value.Bytes; lru.Remove(old); }
        map[job.CacheKey] = lru.AddFirst(new Entry(job.CacheKey, image, size));
        bytes += size;
        while (bytes > Budget && lru.Last is { } last && last != lru.First)
        {
            lru.RemoveLast();
            map.Remove(last.Value.CacheKey);
            bytes -= last.Value.Bytes;
        }
        changed();
    }

    /// <summary>The bytes as a frozen bitmap about `px` pixels on its longer side (its shorter side for fit: fill), and
    /// what it weighs. SVG is drawn by SvgLite into a px × px bitmap; anything else goes through WIC, scaled while it
    /// decodes. Worker threads only.</summary>
    internal static (ImageSource? Image, long Bytes) Rasterize(byte[] data, int px, bool fill)
    {
        px = Math.Clamp(px, 16, 1024);
        var head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512));
        if (head.Contains("<svg", StringComparison.OrdinalIgnoreCase) || head.TrimStart().StartsWith("<?xml", StringComparison.Ordinal))
        {
            if (SvgLite.Render(Encoding.UTF8.GetString(data), px) is not { } vector) return (null, 0);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawImage(vector, new Rect(0, 0, px, px));
            var target = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.Freeze();
            return (target, (long)px * px * 4);
        }
        // The header first (no pixels decoded), to scale by the right side and never upscale.
        int width, height;
        using (var probe = new MemoryStream(data, writable: false))
        {
            var frame = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            width = frame.PixelWidth;
            height = frame.PixelHeight;
        }
        if (width <= 0 || height <= 0) return (null, 0);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = new MemoryStream(data, writable: false);
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bool byWidth = fill ? width <= height : width >= height;
        if (byWidth) { if (width > px) bitmap.DecodePixelWidth = px; }
        else if (height > px) bitmap.DecodePixelHeight = px;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        bitmap.Freeze();
        return (bitmap, (long)bitmap.PixelWidth * bitmap.PixelHeight * 4);
    }
}
