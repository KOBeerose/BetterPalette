// Clipboard History extras (ROADMAP 6.17, Windows first):
//   - Copies at the same moment are one entry: a copy recorded within 500 ms of the last one from the same app, while that
//     one was new (not an older item copied again) and isn't pinned, replaces it; copied files add up instead (an app that
//     puts several files on the clipboard in steps). Raycast does this for multi-item copies; Windows' clipboard holds one
//     item, so on Windows the "several items" are bursts of updates. windowsClipboardGroupCopies switches it off.
//   - Delete the last hour or the last 24 hours (unpinned items only, as Delete All Unpinned), the log compacted so their
//     text is gone from disk.
//   - Paste as PNG: an image item as a .png file (with the PNG format beside it), for apps that take files (chat apps,
//     upload fields, Explorer). The file is written in the local data folder (clipboard-png\<id>\), the only time a
//     clipboard picture is on disk unsealed, and deleted after 10 minutes (and on the next start or prune).

using System.Collections.Specialized;
using System.Windows;
using System.Windows.Threading;

namespace BetterPalette;

internal sealed partial class ClipboardHistory
{
    public const int BurstMs = 500;

    /// <summary>Milliseconds, for telling copies apart in time (the self-test steps it).</summary>
    internal Func<long> Clock { get; set; } = () => Environment.TickCount64;

    /// <summary>Whether bursts are grouped: the setting, off in test runs unless a check turns it on for its own store.</summary>
    internal bool? GroupBursts { get; set; }

    private (long Id, long At, string App, bool Added) lastCopy;

    /// <summary>The item a copy at `tick` from `app` joins: the last one recorded, if it was added (not touched) less than
    /// 500 ms ago by the same app and isn't pinned.</summary>
    private ClipItem? BurstPartner(string app, long tick)
    {
        bool on = GroupBursts ?? (!Settings.IsTestRun && Settings.Data.ClipboardGroupCopies);
        if (!on || !lastCopy.Added || lastCopy.App != app || tick - lastCopy.At > BurstMs) return null;
        return items.TryGetValue(lastCopy.Id, out var previous) && !previous.Pinned ? previous : null;
    }

    /// <summary>Deletes the unpinned items copied since `cutoff` (UTC); how many went.</summary>
    public int DeleteSince(DateTime cutoff)
    {
        EnsureLoaded();
        var gone = items.Values.Where(i => !i.Pinned && i.Created >= cutoff).ToList();
        if (gone.Count == 0) return 0;
        foreach (var i in gone)
        {
            items.Remove(i.Id);
            byHash.Remove(i.Hash);
        }
        Compact(); // their images and formats too
        Resort();
        Changed?.Invoke();
        return gone.Count;
    }

    // ---- Paste as PNG ----------------------------------------------------------------------------------

    private string PngDir => Path.Combine(dir, "clipboard-png");
    private DispatcherTimer? pngSweep;

    /// <summary>An image item written as a PNG file named after it, for Paste as PNG and Share; null if it can't be read.</summary>
    public string? PngFile(ClipItem item)
    {
        if (item.Kind != ClipKind.Image || Image(item.Id) is not { } png) return null;
        SweepPngFiles(TimeSpan.FromMinutes(10));
        var name = (item.Title.Length > 0 ? item.Title : item.Text).Trim();
        foreach (var bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, ' ');
        if (name.Length == 0 || name.Length > 80) name = "Image";
        var folder = Path.Combine(PngDir, item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name + ".png");
            File.WriteAllBytes(path, png);
            if (dispatcher != null)
            {
                pngSweep ??= new DispatcherTimer(TimeSpan.FromMinutes(10.5), DispatcherPriority.Background, (_, _) => { pngSweep!.Stop(); SweepPngFiles(TimeSpan.FromMinutes(10)); }, dispatcher);
                pngSweep.Stop();
                pngSweep.Start();
            }
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Deletes the PNG files written for pasting that are older than `age` (all of them with zero).</summary>
    internal void SweepPngFiles(TimeSpan age)
    {
        try
        {
            if (!Directory.Exists(PngDir)) return;
            foreach (var folder in Directory.EnumerateDirectories(PngDir))
            {
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) < age) continue;
                try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>What Paste as PNG puts on the clipboard: the file, and the PNG format for apps that read pictures.</summary>
    internal DataObject? ComposePng(ClipItem item)
    {
        if (PngFile(item) is not { } path || Image(item.Id) is not { } png) return null;
        var data = new DataObject();
        data.SetFileDropList(new StringCollection { path });
        data.SetData("PNG", new MemoryStream(png));
        return data;
    }
}
