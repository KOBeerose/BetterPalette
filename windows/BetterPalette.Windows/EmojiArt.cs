// Colour emoji for WPF, which only draws fonts in one colour. Segoe UI Emoji keeps its colour as COLR/CPAL
// layers: a colour glyph is a stack of ordinary glyphs, each filled with a palette colour. This reads the
// COLR version-0 records (Windows 11's font is COLR v1 but keeps the v0 layers for older renderers, the flat
// look) and the CPAL palette, shapes the emoji with WPF's own TextFormatter (so ZWJ sequences, skin tones
// and keycaps resolve to the font's ligature glyph), and draws each layer's outline in its colour.
//
// Only the small tables are read (about 500 KB: base records, layer records, one palette), never the 7 MB of
// COLR v1 paint data. Images are vector DrawingImages, frozen, made on a background thread and cached.

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;

namespace BetterPalette;

internal static class EmojiArt
{
    private sealed class Tables
    {
        public required Dictionary<ushort, (int First, int Count)> Bases;
        public required (ushort Glyph, ushort Palette)[] Layers;
        public required Color[] Palette;
        public required GlyphTypeface Face;
    }

    private static Tables? tables;
    private static bool loadFailed;
    private static readonly object Gate = new();
    /// <summary>Starting the worker has its own lock: Gate is held while the font tables load (10-20 ms), and the
    /// UI thread must never wait for that.</summary>
    private static readonly object WorkerGate = new();
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new();
    private static readonly BlockingCollection<(string Emoji, Action<ImageSource> Done, Dispatcher Ui)> Queue = new();
    private static Thread? worker;

    /// <summary>The colour image for an emoji, now if it's cached, else `done` runs on the UI thread when it's
    /// drawn. Nothing happens for emoji the font has no colour layers for (the glyph stays monochrome).</summary>
    public static void Request(string emoji, Dispatcher ui, Action<ImageSource> done)
    {
        if (Cache.TryGetValue(emoji, out var hit)) { if (hit != null) done(hit); return; }
        lock (WorkerGate)
        {
            if (worker == null)
            {
                worker = new Thread(Work) { IsBackground = true, Name = "BetterPalette emoji", Priority = ThreadPriority.BelowNormal };
                worker.SetApartmentState(ApartmentState.STA); // RenderTargetBitmap
                worker.Start();
            }
        }
        Queue.Add((emoji, done, ui));
    }

    private static void Work()
    {
        foreach (var (emoji, done, ui) in Queue.GetConsumingEnumerable())
        {
            if (!Cache.TryGetValue(emoji, out var image))
            {
                // The pack made at build time when it has this emoji; drawing it from the font otherwise.
                image = FromPack(emoji) ?? (Draw(emoji) is { } drawing ? Rasterize(drawing, Pixels) : null);
                if (Cache.Count > 2048) Cache.Clear(); // bounded: the emoji mode shows a few hundred at most
                Cache[emoji] = image;
            }
            if (image != null) ui.BeginInvoke(DispatcherPriority.Background, () => done(image));
        }
    }

    // ---- The pack (data\emoji.pngpack + emoji-pack.json), made at build time --------------------------
    //
    // Drawing from the font at run time keeps WPF's native font machinery for Segoe UI Emoji loaded (about 11 MB
    // that stayed after hiding, on the first PC). build.ps1 runs `--render-emoji-pack <data dir>` once instead:
    // every emoji as an 80 px PNG, back to back in one file (memory-mapped), with an index. At run time an emoji
    // is one small PNG decode, on the worker.

    private static Dictionary<string, (long Offset, int Length)>? packIndex;
    private static System.IO.MemoryMappedFiles.MemoryMappedViewAccessor? packView;
    private static bool packTried;

    private static BitmapSource? FromPack(string emoji)
    {
        if (!packTried)
        {
            packTried = true;
            try
            {
                var json = Path.Combine(Providers.DataDirectory, "emoji-pack.json");
                var file = Path.Combine(Providers.DataDirectory, "emoji.pngpack");
                if (File.Exists(json) && File.Exists(file))
                {
                    var map = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, long[]>>(File.ReadAllText(json)) ?? new();
                    packIndex = map.Where(kv => kv.Value.Length == 2).ToDictionary(kv => kv.Key, kv => (kv.Value[0], (int)kv.Value[1]));
                    var mapped = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateFromFile(file, FileMode.Open, null, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);
                    packView = mapped.CreateViewAccessor(0, 0, System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { packIndex = null; }
        }
        if (packIndex == null || packView == null || !packIndex.TryGetValue(emoji, out var at)) return null;
        var png = new byte[at.Length];
        packView.ReadArray(at.Offset, png, 0, png.Length);
        try
        {
            var frame = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException) { return null; }
    }

    /// <summary>--render-emoji-pack: draws every emoji (in colour, from the font) into dir\emoji.pngpack and its index.</summary>
    public static int RenderPack(IEnumerable<string> emoji, string dir)
    {
        var index = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
        using (var pack = File.Create(Path.Combine(dir, "emoji.pngpack")))
        {
            var face = Load()?.Face;
            foreach (var e in emoji.Distinct())
            {
                // Not in the font at all (an emoji newer than this Windows): noted with an empty entry, which FromPack
                // skips and MissingFromFont lists, so it's left out of the grid instead of showing as an empty tile.
                if (face != null && !face.CharacterToGlyphMap.ContainsKey(e.EnumerateRunes().First().Value)) { index[e] = Array.Empty<long>(); continue; }
                if (Draw(e) is not { } drawing) continue;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(Rasterize(drawing, Pixels)));
                using var buffer = new MemoryStream();
                encoder.Save(buffer);
                index[e] = new[] { pack.Position, buffer.Length };
                buffer.Position = 0;
                buffer.CopyTo(pack);
            }
        }
        File.WriteAllText(Path.Combine(dir, "emoji-pack.json"), System.Text.Json.JsonSerializer.Serialize(index));
        return index.Count(kv => kv.Value.Length == 2);
    }

    /// <summary>The emoji the build found no glyph for in this PC's emoji font (none when there's no pack). Index thread.</summary>
    public static HashSet<string> MissingFromFont()
    {
        try
        {
            var json = Path.Combine(Providers.DataDirectory, "emoji-pack.json");
            if (!File.Exists(json)) return new();
            var map = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, long[]>>(File.ReadAllText(json)) ?? new();
            return map.Where(kv => kv.Value.Length == 0).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return new(); }
    }

    /// <summary>Lets go of the font tables, the face and the cached bitmaps (the palette was hidden): the Mac clears its
    /// glyph cache on hide too. They're read again (10-20 ms, on the worker) the next time Emoji opens.</summary>
    public static void Release()
    {
        Cache.Clear();
        lock (Gate) { tables = null; }
    }

    /// <summary>The bitmap size: the emoji grid draws a tile's emoji at about 46 pt × palette scale × display scaling
    /// (≈ 80 px at 150%, Comfortable); the list's 22 pt icons scale down from it.</summary>
    private const int Pixels = 80;

    /// <summary>Rasterised once on the worker: an 80 px bitmap is about 25 KB and draws as one image, where the vector
    /// form kept dozens of outlines per emoji in memory and filled them again on every frame (about 7 MB and 20 ms
    /// more when opening Emoji on the first PC).</summary>
    private static BitmapSource Rasterize(DrawingImage drawing, int px)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawImage(drawing, new Rect(0, 0, px, px));
        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>A vector image of the emoji in colour, or null (no colour layers, or no font).</summary>
    internal static DrawingImage? Draw(string emoji)
    {
        var t = Load();
        if (t == null) return null;
        var glyphs = Shape(emoji, t.Face);
        if (glyphs.Count == 0) return null;
        var group = new DrawingGroup();
        bool coloured = false;
        double x = 0;
        foreach (var (glyph, advance) in glyphs)
        {
            if (t.Bases.TryGetValue(glyph, out var range))
            {
                for (int i = range.First; i < range.First + range.Count && i < t.Layers.Length; i++)
                {
                    var (layerGlyph, paletteIndex) = t.Layers[i];
                    var colour = paletteIndex == 0xFFFF || paletteIndex >= t.Palette.Length ? Colors.Black : t.Palette[paletteIndex];
                    AddGlyph(group, t.Face, layerGlyph, x, colour);
                }
                coloured = true;
            }
            else
            {
                AddGlyph(group, t.Face, glyph, x, Color.FromRgb(0xD1, 0xD1, 0xD6));
            }
            x += advance;
        }
        if (!coloured) return null;
        // A square em box, centred, so every emoji keeps its proportions when drawn into a square icon.
        double w = Math.Max(x, 0.01) * 100, h = t.Face.Height * 100, side = Math.Max(w, h);
        group.Transform = new TranslateTransform((side - w) / 2, (side - h) / 2);
        var framed = new DrawingGroup();
        framed.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, side, side))));
        framed.Children.Add(group);
        framed.Freeze();
        var image = new DrawingImage(framed);
        image.Freeze();
        return image;
    }

    private static void AddGlyph(DrawingGroup group, GlyphTypeface face, ushort glyph, double x, Color colour)
    {
        // Outlines in em units (size 1), baseline at the font's ascent so the emoji sits in its em box.
        var outline = face.GetGlyphOutline(glyph, 100, 100);
        if (outline.IsEmpty()) return;
        var placed = outline.Clone();
        placed.Transform = new TranslateTransform(x * 100, face.Baseline * 100);
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        var drawing = new GeometryDrawing(brush, null, placed);
        drawing.Freeze();
        group.Children.Add(drawing);
    }

    /// <summary>The font's glyphs for the string after shaping (ligatures for ZWJ sequences, skin tones, keycaps).</summary>
    private static List<(ushort Glyph, double Advance)> Shape(string text, GlyphTypeface face)
    {
        var output = new List<(ushort, double)>();
        var source = new EmojiSource(text);
        using var line = TextFormatter.Create(TextFormattingMode.Ideal).FormatLine(source, 0, 10000, new EmojiParagraph(), null);
        foreach (var run in line.GetIndexedGlyphRuns() ?? Enumerable.Empty<IndexedGlyphRun>())
        {
            var glyphRun = run.GlyphRun;
            if (glyphRun.GlyphTypeface.FontUri != face.FontUri) return new(); // fell back to another font: not ours to colour
            for (int i = 0; i < glyphRun.GlyphIndices.Count; i++)
            {
                output.Add((glyphRun.GlyphIndices[i], glyphRun.AdvanceWidths[i] / glyphRun.FontRenderingEmSize));
            }
        }
        return output;
    }

    private static Tables? Load()
    {
        if (tables != null || loadFailed) return tables;
        lock (Gate)
        {
            if (tables != null || loadFailed) return tables;
            try
            {
                var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf");
                var face = new GlyphTypeface(new Uri(path));
                using var file = File.OpenRead(path);
                var directory = TableDirectory(file);
                if (!directory.TryGetValue("COLR", out var colr) || !directory.TryGetValue("CPAL", out var cpal)) { loadFailed = true; return null; }

                var head = Read(file, colr.Offset, 14);
                int baseCount = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(2));
                long baseOffset = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(4));
                long layerOffset = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(8));
                int layerCount = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(12));
                var bases = new Dictionary<ushort, (int, int)>(baseCount);
                var baseBytes = Read(file, colr.Offset + baseOffset, baseCount * 6);
                for (int i = 0; i < baseCount; i++)
                {
                    var r = baseBytes.AsSpan(i * 6);
                    bases[BinaryPrimitives.ReadUInt16BigEndian(r)] = (BinaryPrimitives.ReadUInt16BigEndian(r[2..]), BinaryPrimitives.ReadUInt16BigEndian(r[4..]));
                }
                var layers = new (ushort, ushort)[layerCount];
                var layerBytes = Read(file, colr.Offset + layerOffset, layerCount * 4);
                for (int i = 0; i < layerCount; i++)
                {
                    var r = layerBytes.AsSpan(i * 4);
                    layers[i] = (BinaryPrimitives.ReadUInt16BigEndian(r), BinaryPrimitives.ReadUInt16BigEndian(r[2..]));
                }

                var cpalHead = Read(file, cpal.Offset, 12);
                int entries = BinaryPrimitives.ReadUInt16BigEndian(cpalHead.AsSpan(2));
                long colourOffset = BinaryPrimitives.ReadUInt32BigEndian(cpalHead.AsSpan(8));
                int firstOfPalette0 = BinaryPrimitives.ReadUInt16BigEndian(Read(file, cpal.Offset + 12, 2));
                var colourBytes = Read(file, cpal.Offset + colourOffset + firstOfPalette0 * 4L, entries * 4);
                var palette = new Color[entries];
                for (int i = 0; i < entries; i++) palette[i] = Color.FromArgb(colourBytes[i * 4 + 3], colourBytes[i * 4 + 2], colourBytes[i * 4 + 1], colourBytes[i * 4]); // BGRA

                tables = new Tables { Bases = bases, Layers = layers, Palette = palette, Face = face };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or FileFormatException or NotSupportedException)
            {
                loadFailed = true;
            }
            return tables;
        }
    }

    private static Dictionary<string, (long Offset, long Length)> TableDirectory(FileStream file)
    {
        var head = Read(file, 0, 12);
        int count = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(4));
        var records = Read(file, 12, count * 16);
        var output = new Dictionary<string, (long, long)>();
        for (int i = 0; i < count; i++)
        {
            var r = records.AsSpan(i * 16);
            var tag = System.Text.Encoding.ASCII.GetString(r[..4]);
            output[tag] = (BinaryPrimitives.ReadUInt32BigEndian(r[8..]), BinaryPrimitives.ReadUInt32BigEndian(r[12..]));
        }
        return output;
    }

    private static byte[] Read(FileStream file, long offset, int length)
    {
        var buffer = new byte[length];
        file.Seek(offset, SeekOrigin.Begin);
        file.ReadExactly(buffer);
        return buffer;
    }

    // ---- A one-run text source for TextFormatter -------------------------------------------------

    private sealed class EmojiSource(string text) : TextSource
    {
        private static readonly EmojiProperties Properties = new();

        public override TextRun GetTextRun(int index) =>
            index < text.Length ? new TextCharacters(text, index, text.Length - index, Properties) : new TextEndOfParagraph(1);

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit) =>
            new(0, new CultureSpecificCharacterBufferRange(CultureInfo.InvariantCulture, CharacterBufferRange.Empty));

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) => index;
    }

    private sealed class EmojiProperties : TextRunProperties
    {
        private static readonly Typeface Emoji = new(Row.EmojiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        public override Typeface Typeface => Emoji;
        public override double FontRenderingEmSize => 64;
        public override double FontHintingEmSize => 64;
        public override TextDecorationCollection? TextDecorations => null;
        public override Brush ForegroundBrush => Brushes.Black;
        public override Brush? BackgroundBrush => null;
        public override CultureInfo CultureInfo => CultureInfo.InvariantCulture;
        public override TextEffectCollection? TextEffects => null;
    }

    private sealed class EmojiParagraph : TextParagraphProperties
    {
        private static readonly EmojiProperties Run = new();
        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;
        public override TextAlignment TextAlignment => TextAlignment.Left;
        public override double LineHeight => 0;
        public override bool FirstLineInParagraph => true;
        public override TextRunProperties DefaultTextRunProperties => Run;
        public override TextWrapping TextWrapping => TextWrapping.NoWrap;
        public override TextMarkerProperties? TextMarkerProperties => null;
        public override double Indent => 0;
    }
}
