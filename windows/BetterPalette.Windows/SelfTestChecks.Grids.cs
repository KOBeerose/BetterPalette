// Checks for the built-in tile grids (PaletteWindow.Grids.cs): Brand Icons and Search Screenshots as tiles, and the
// emoji grid as the real mode draws it. Layout, ← → ↑ ↓ in two dimensions, filtering, pictures made lazily off the UI
// thread into the bounded cache, and the cache emptied on hide. The screenshots are pictures this check draws into its
// own temp folder (deleted afterwards); nothing else on disk is read, nothing is pasted, no key reaches another app.

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Core;
using BetterPalette.Extensions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void GridChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        string Keys(params Key[] keys)
        {
            var path = new List<int>();
            foreach (var key in keys) { palette.TestKey(key); path.Add(palette.TestSelectedIndex); }
            return string.Join(",", path);
        }

        Check("grids: brand icons (tiles, arrows in two dimensions, filtering, lazy bounded pictures, emptied on hide)", () =>
        {
            try
            {
                palette.TestEnter(Mode.Logos, "");
                int total = LogoCatalog.All.Count;
                if (total == 0) { Notes["logoGrid"] = "skipped: no logos bundled (build.ps1 -SimpleIcons)"; return null; }
                var tiles = palette.TestTiles;
                if (palette.TestRows.Count != total || tiles is not { Count: 1 } || tiles[0] is not { Columns: 6, Aspect: 1, Fill: false }) return $"{palette.TestRows.Count} rows of {total}, tiles {tiles?.FirstOrDefault()}";
                if (palette.TestRows.Take(20).Any(r => r.Title.Length == 0 || r.Icon != null || r.Glyph.Length > 0)) return "tile rows should carry their name only";
                // Lines of 6: → along, ↓ the same column, ← back, ↑ up; ← at the very first tile stays; PgDn three lines.
                palette.TestSelect(0);
                var path = Keys(Key.Right, Key.Down, Key.Down, Key.Left, Key.Up, Key.Up, Key.Left, Key.Left, Key.PageDown, Key.PageUp);
                if (path != "1,7,13,12,6,0,0,0,18,0") return "arrows: " + path;
                if (!palette.TestQueryText.Equals("", StringComparison.Ordinal)) return "the arrows typed into the field";
                if (!palette.TestFooter.Contains($"{total:N0} logos · #", StringComparison.Ordinal)) return "footer " + palette.TestFooter;

                // Nothing is drawn until a tile asks; then off the UI thread, at the tile's pixels, in the logo's colour.
                var cache = palette.TestGridCache;
                if (cache == null) return "no tile cache";
                if (cache.Count != 0) return "pictures before any tile was drawn";
                palette.TestType("github");
                int github = palette.TestHits.ToList().FindIndex(h => h.Action == "logo:github");
                if (github < 0 || palette.TestTiles == null) return "“github” → " + string.Join(", ", palette.TestHits.Take(3).Select(h => h.Action));
                if (palette.TestGridTileImage(github, 64) != null) return "a picture was there before it was made";
                var first = System.Diagnostics.Stopwatch.StartNew();
                if (!ExtensionTesting.Pump(() => cache.Idle && cache.Count > 0, 10000)) return "the logo wasn't drawn";
                long firstMs = first.ElapsedMilliseconds;
                if (palette.TestGridTileImage(github, 64) is not BitmapSource logo || !logo.IsFrozen || logo.PixelWidth != logo.PixelHeight || logo.PixelWidth < 48) return "not a square frozen bitmap at the tile's size";
                // GitHub is black: drawn light on the dark palette (LogoCatalog.DisplayColor), and something is drawn at all.
                var px = new byte[logo.PixelWidth * logo.PixelHeight * 4];
                new FormatConvertedBitmap(logo, PixelFormats.Pbgra32, null, 0).CopyPixels(px, logo.PixelWidth * 4, 0);
                int ink = 0, light = 0;
                for (int i = 0; i < px.Length; i += 4) { if (px[i + 3] > 200) { ink++; if (px[i + 2] > 180) light++; } }
                if (ink < px.Length / 4 / 10 || light < ink * 9 / 10) return $"logo pixels: {ink} drawn, {light} light";

                // Filtering keeps tiles; nothing found is a row again.
                palette.TestType("git");
                if (palette.TestTiles == null || palette.TestRows.Count is 0 or > 200 || palette.TestRows[0].Title != "Git") return $"“git” → {palette.TestRows.Count} rows, first {palette.TestRows.FirstOrDefault()?.Title}";
                palette.TestType("zzqqxx");
                if (palette.TestTiles != null || palette.TestRows.Count != 1) return "“nothing found” is still tiles";
                palette.TestType("");
                if (palette.TestTiles == null || palette.TestRows.Count != total) return "back to all logos";

                // The actions are unchanged.
                var actions = palette.TestActionsOn("logo:github");
                foreach (var want in new[] { "Copy SVG [↵]", "Copy PNG (512 px) [Ctrl+↵]", "Paste SVG [Shift+↵]", "Copy Brand Colour #181717" })
                    if (!actions.Contains(want)) return $"no “{want}” in {string.Join(", ", actions)}";

                // Bounded: 180 logos at a large size are several times the budget; the cache stays under it.
                int loadedBefore = cache.Loaded;
                for (int round = 0; round < 9; round++)
                {
                    for (int i = round * 20; i < round * 20 + 20; i++) palette.TestGridTileImage(i, 300);
                    ExtensionTesting.Pump(() => cache.Idle, 10000);
                }
                int made = cache.Loaded - loadedBefore;
                Notes["logoGrid"] = $"{total} logos; the first picture in {firstMs} ms; {made} pictures made at 300 DIPs, {cache.Count} kept, {cache.Bytes / 1048576.0:0.0} MB of {ExtensionTileCache.Budget >> 20} MB";
                if (made < 150) return $"only {made} of 180 logos drawn";
                if (cache.Bytes > ExtensionTileCache.Budget || cache.Count >= made) return $"not bounded: {cache.Count} pictures, {cache.Bytes >> 20} MB";
                if (LogoCatalog.CachedOutlines == 0) return "no outlines parsed";
                // A keystroke's work in the grid: the rows, their layout (3,464 tiles for the empty search) and one draw of
                // the tiles on screen. Median against the 16 ms budget (the PC may be busy); the worst is noted.
                var times = new List<double>();
                foreach (var q in new[] { "g", "gi", "git", "gi", "g", "", "s", "sl", "sla", "slack", "", "m", "mi", "" })
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    palette.TestType(q);
                    palette.TestRenderList();
                    times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                }
                times.Sort();
                Notes["logoGridKeystroke"] = $"median {times[times.Count / 2]:0.0} ms, worst {times[^1]:0.0} ms over {times.Count} keystrokes (rows, layout, one draw)";
                if (times[times.Count / 2] > 16) return $"a keystroke takes {times[times.Count / 2]:0.0} ms (median)";
                // Hidden: the pictures and the parsed outlines go.
                palette.TestGridsHidden();
                if (cache.Count != 0 || cache.Bytes != 0 || LogoCatalog.CachedOutlines != 0) return $"kept after hiding: {cache.Count} pictures, {LogoCatalog.CachedOutlines} outlines";
                palette.TestEnter(Mode.Root, "");
                if (palette.TestTiles != null) return "tiles left behind in root search";
                return ExtensionTesting.Pump(() => cache.Workers == 0, 8000) ? null : "the tile workers didn't end";
            }
            finally { palette.TestEnter(Mode.Root, ""); }
        });

        Check("grids: screenshots (thumbnails, arrows, name: text: date:, bounded, emptied on hide)", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "bp-grid-shots-" + Guid.NewGuid().ToString("N"));
            try
            {
                // 10 pictures, 1600×1000 (so a few at full size pass the 24 MB budget), newest first, one a day.
                var shots = FakeScreenshots(dir, 10, 1600, 1000);
                var texts = new Dictionary<string, string> { [shots[3].Path] = "Invoice 4711\nTotal due 120.00" };
                foreach (var s in shots) texts.TryAdd(s.Path, "");
                Screenshots.Shared.UseForTest(shots, texts);
                palette.TestEnter(Mode.Screenshots, "");
                var tiles = palette.TestTiles;
                if (palette.TestRows.Count != 10 || tiles is not { Count: 1 } || tiles[0] is not { Columns: 4, Fill: false } || Math.Abs(tiles[0].Aspect - 1.6) > 1e-9) return $"{palette.TestRows.Count} rows, tiles {tiles?.FirstOrDefault()}";
                if (palette.TestRows[0].Title != shots[0].Name || palette.TestRows[0].Subtitle.Length == 0) return $"tile text {palette.TestRows[0].Title} / {palette.TestRows[0].Subtitle}";
                // Lines of 4, 4, 2: ↓ from the second tile lands on the last line's nearest (9), ↓ again stays.
                palette.TestSelect(0);
                var path = Keys(Key.Right, Key.Down, Key.Down, Key.Down, Key.Up, Key.Left, Key.Up, Key.PageDown);
                if (path != "1,5,9,9,5,4,0,8") return "arrows: " + path;
                if (!palette.TestFooter.Contains("10 screenshots", StringComparison.Ordinal)) return "footer " + palette.TestFooter;
                palette.TestSelect(3);
                if (!palette.TestFooter.Contains("2 lines of text", StringComparison.Ordinal)) return "footer on the invoice: " + palette.TestFooter;

                // Thumbnails: none until drawn; then made off the UI thread at about the tile's width, the right way up.
                var cache = palette.TestGridCache!;
                if (cache.Count != 0) return "pictures before any tile was drawn";
                if (palette.TestGridTileImage(0, 160) != null) return "a thumbnail was there before it was made";
                if (!ExtensionTesting.Pump(() => cache.Idle && cache.Count > 0, 15000)) return "no thumbnail made";
                if (palette.TestGridTileImage(0, 160) is not BitmapSource thumb || !thumb.IsFrozen) return "no frozen thumbnail";
                double ratio = (double)thumb.PixelWidth / thumb.PixelHeight;
                if (thumb.PixelWidth < 100 || thumb.PixelWidth > 1024 || Math.Abs(ratio - 1.6) > 0.08) return $"thumbnail {thumb.PixelWidth}×{thumb.PixelHeight}";
                var top = Pixel(thumb, 0.5, 0.04);
                var bottom = Pixel(thumb, 0.5, 0.9);
                if (top.B < 150 || top.R > 120 || bottom.R < 200 || bottom.G < 200) return $"thumbnail pixels: top {top}, bottom {bottom} (upside down or not decoded)";

                // Filters keep working and keep the grid.
                foreach (var (query, want) in new[] { ("text:invoice", shots[3].Name), ("name:shot-07", shots[7].Name), ("date:yesterday", shots[1].Name), ("invoice", shots[3].Name) })
                {
                    palette.TestType(query);
                    var got = string.Join(",", palette.TestRows.Select(r => r.Title));
                    if (got != want || palette.TestTiles == null) return $"“{query}” → {got} ({(palette.TestTiles == null ? "a list" : "tiles")})";
                }
                palette.TestType("text:zzqq");
                if (palette.TestTiles != null || palette.TestRows.Count != 1 || palette.TestRows[0].Title != "No screenshots match") return "nothing found: " + palette.TestRows.FirstOrDefault()?.Title;
                palette.TestType("");
                var actions = palette.TestActionsOn(shots[3].Path);
                if (!actions.Contains("Open [↵]") || !actions.Contains("Copy Text in Screenshot") || !actions.Contains("Show Context Menu… [Ctrl+M]")) return "actions: " + string.Join(", ", actions);

                // Bounded: every picture at full size is far over the budget.
                int before = cache.Loaded;
                for (int i = 0; i < 10; i++) palette.TestGridTileImage(i, 1400);
                if (!ExtensionTesting.Pump(() => cache.Idle, 20000)) return "large thumbnails never finished";
                Notes["screenshotGrid"] = $"{cache.Loaded - before} of 10 made at 1400 DIPs, {cache.Count} kept, {cache.Bytes / 1048576.0:0.0} MB of {ExtensionTileCache.Budget >> 20} MB";
                if (cache.Bytes > ExtensionTileCache.Budget) return $"not bounded: {cache.Bytes >> 20} MB";
                palette.TestGridsHidden();
                if (cache.Count != 0 || cache.Bytes != 0) return "thumbnails kept after hiding";
                palette.TestEnter(Mode.Root, "");
                return palette.TestTiles == null ? null : "tiles left behind in root search";
            }
            finally
            {
                palette.TestEnter(Mode.Root, "");
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        });

        Check("grids: emoji mode (8 a line, sections, arrows in two dimensions, field untouched)", () =>
        {
            try
            {
                palette.TestEnter(Mode.Emoji, "");
                var rows = palette.TestRows;
                if (rows.Count < 1900 || palette.TestTiles != null) return $"{rows.Count} emoji, tiles {palette.TestTiles != null}";
                var sections = rows.Where(r => r.Section != null).Select(r => r.Section!).ToList();
                if (!sections.Contains("Smileys & Emotion") || sections[^1] != "Flags" || sections.Count < 9) return "sections: " + string.Join(", ", sections);
                int smileys = rows.ToList().FindIndex(r => r.Section == "Smileys & Emotion");
                palette.TestSelect(smileys);
                var path = Keys(Key.Right, Key.Down, Key.Left, Key.Up);
                var want = string.Join(",", smileys + 1, smileys + 9, smileys + 8, smileys);
                if (path != want) return $"arrows from {smileys}: {path}, not {want}";
                if (palette.TestQueryText.Length != 0) return "the arrows typed into the field";
                return palette.TestFooter.Length > 0 ? null : "no emoji name in the footer";
            }
            finally { palette.TestEnter(Mode.Root, ""); }
        });
    }

    private static (byte R, byte G, byte B) Pixel(BitmapSource image, double fx, double fy)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int x = (int)(fx * (bgra.PixelWidth - 1)), y = (int)(fy * (bgra.PixelHeight - 1));
        var px = new byte[4];
        bgra.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0);
        return (px[2], px[1], px[0]);
    }

    /// <summary>`count` made-up screenshots in `dir` ("shot-00.png" newest, a day apart): a blue title bar on top, grey
    /// "text" lines, a light body. For the grid checks and the --snapshot states.</summary>
    internal static List<Screenshot> FakeScreenshots(string dir, int count, int width, int height)
    {
        Directory.CreateDirectory(dir);
        var output = new List<Screenshot>();
        var face = new Typeface(Row.TextFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var noon = DateTime.Today.AddHours(12); // a day apart at noon: "today" and "yesterday" whatever the time now
        for (int i = 0; i < count; i++)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                double k = width / 1600.0;
                byte tint = (byte)(225 + i * 3 % 30);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(tint, tint, (byte)Math.Min(255, tint + 8))), null, new Rect(0, 0, width, height));
                var accents = new[] { Color.FromRgb(0x25, 0x63, 0xEB), Color.FromRgb(0x0E, 0x76, 0x90), Color.FromRgb(0x4F, 0x46, 0xE5), Color.FromRgb(0x1D, 0x4E, 0xD8) };
                dc.DrawRectangle(new SolidColorBrush(accents[i % accents.Length]), null, new Rect(0, 0, width, height * 0.09));
                var title = new FormattedText(i == 3 ? "Invoice 4711" : $"Window {i + 1}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 44 * k, Brushes.White, 1);
                dc.DrawText(title, new Point(36 * k, (height * 0.09 - title.Height) / 2));
                var bar = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
                for (int line = 0; line < 9; line++)
                {
                    double w = width * (0.35 + ((line * 7 + i * 3) % 10) / 20.0);
                    dc.DrawRoundedRectangle(bar, null, new Rect(60 * k, height * (0.17 + line * 0.06), w, height * 0.022), 6 * k, 6 * k);
                }
                if (i % 3 == 1) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)), null, new Rect(width * 0.62, height * 0.2, width * 0.3, height * 0.32), 18 * k, 18 * k);
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var path = Path.Combine(dir, $"shot-{i:00}.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
            var when = noon.AddDays(-i);
            File.SetLastWriteTime(path, when);
            output.Add(new Screenshot(path, when.ToUniversalTime()));
        }
        return output;
    }
}
