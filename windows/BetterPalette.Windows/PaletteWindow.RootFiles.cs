// Files in root search and recent files on the empty search (ROADMAP 5.5).
//
// A keystroke never waits on the index. Per keystroke, on the UI thread, this only (1) filters the paths the last
// search returned (60 at most) by the words typed now, so rows don't flicker while typing on, and (2) restarts a
// 150 ms timer. When the timer fires, the query goes to FileSearch's worker thread (the one Search Files uses, so
// one warm connection serves both); when its answer lands, the list is redrawn with the selection kept. Nothing
// is created until the first root search of three letters or more: no thread, no COM, no timer at startup.
//
// Recent files: the shell's Recent folder (%APPDATA%\Microsoft\Windows\Recent, one .lnk per file Explorer or a
// common dialog opened), read on a background STA thread the first time the empty search is shown and again when
// it's older than 20 s. The list on screen is the cached one; it's redrawn only if the folder changed.

using System.Diagnostics;
using System.Windows.Threading;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const string RootFileDetail = "rootfile", RecentFilesSection = "Recent Files";
    private const int RootFileRows = 5, RecentFileRows = 5, RootFileMinLength = 3;

    private DispatcherTimer? rootFileTimer;
    private string rootFilePending = "";
    private string rootFileAsked = "";
    private int rootFileGeneration = -1;
    private (string Query, List<string> Paths) rootFileFound = ("", new());
    private bool rootFilesWired;
    /// <summary>The self-test and --snapshot: searches are answered from here and nothing reaches the index.</summary>
    private bool rootFilesFrozen;

    /// <summary>RefreshRoot's hook, before the fallback rows are placed: the file rows we already have for this
    /// search, and the (debounced) request for fresh ones.</summary>
    private void AddRootFiles(List<Hit> found, string trimmed)
    {
        if (!Settings.Data.RootFileSearch || !WantsRootFiles(trimmed, found))
        {
            rootFileTimer?.Stop();
            return;
        }
        if (rootFileFound.Paths.Count > 0)
        {
            bool same = string.Equals(rootFileFound.Query, trimmed, StringComparison.OrdinalIgnoreCase);
            string[]? words = same ? null : trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int at = found.FindIndex(h => h.Kind == Kind.Web);
            if (at < 0) at = found.Count;
            int added = 0;
            foreach (var path in rootFileFound.Paths)
            {
                if (words != null && !NameHasWords(path, words)) continue; // an older search's rows stay only while they still match
                if (found.Exists(h => string.Equals(h.Action, path, StringComparison.OrdinalIgnoreCase))) continue;
                found.Insert(at + added, FileHit(path) with { Detail = RootFileDetail });
                if (++added == RootFileRows) break;
            }
        }
        if (rootFilesFrozen || hwnd == IntPtr.Zero) return; // no window (--selftest): nothing is scheduled
        if (!string.Equals(trimmed, rootFileAsked, StringComparison.OrdinalIgnoreCase))
        {
            rootFilePending = trimmed;
            rootFileTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => SearchRootFiles(), Dispatcher);
            rootFileTimer.Stop();
            rootFileTimer.Start();
        }
    }

    /// <summary>Words worth sending to the index: three letters or more, and not a bang, a tag, a link with a scheme,
    /// a sum, a conversion or a "keyword argument" for a quicklink. "notes.md" reads as a URL too, and is searched.</summary>
    private static bool WantsRootFiles(string trimmed, List<Hit> found)
    {
        if (trimmed.Length < RootFileMinLength || trimmed[0] is '!' or '#' or '=' or '~' || trimmed.Contains("://", StringComparison.Ordinal)) return false;
        if (found.Count > 0 && (found[0].Kind is Kind.Calc or Kind.Convert ||found[0].Action.Contains('\u001f'))) return false;
        if (found.Count > 0 && found[0].Detail is { } d && (d.StartsWith("card\u001f", StringComparison.Ordinal) || d.StartsWith("swatch:", StringComparison.Ordinal))) return false;
        return true;
    }

    private static bool NameHasWords(string path, string[] words)
    {
        var name = Path.GetFileName(path.AsSpan());
        foreach (var w in words) if (!name.Contains(w, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>The debounce timer fired: the search leaves for the worker thread (never run here).</summary>
    private void SearchRootFiles()
    {
        rootFileTimer?.Stop();
        if (Mode != Mode.Root || !string.Equals(Query.Trim(), rootFilePending, StringComparison.OrdinalIgnoreCase)) return;
        var search = Files;
        if (!rootFilesWired)
        {
            rootFilesWired = true;
            search.Results += OnRootFileResults;
        }
        rootFileAsked = rootFilePending;
        rootFileGeneration = search.Search(rootFileAsked, byContent: false);
    }

    private void OnRootFileResults(int generation, List<string> paths, string? error)
    {
        if (generation != rootFileGeneration) return;
        bool had = rootFileFound.Paths.Count > 0;
        rootFileFound = (rootFileAsked, error == null ? paths : new());
        if (Mode == Mode.Root && (had || rootFileFound.Paths.Count > 0) && string.Equals(Query.Trim(), rootFileAsked, StringComparison.OrdinalIgnoreCase))
        {
            RefreshKeepingSelectedAction();
        }
    }

    /// <summary>Redraws the list for rows that arrived late, with the same result selected (not the same index: rows
    /// may have been added above it).</summary>
    private void RefreshKeepingSelectedAction()
    {
        var selected = SelectedHit?.Action;
        Refresh(keepSelection: true);
        if (selected == null) return;
        int now = hits.FindIndex(h => h.Action == selected);
        if (now >= 0 && now != Results.SelectedIndex)
        {
            Select(now);
            SelectionChanged();
        }
    }

    /// <summary>RefreshRoot's last step: the "Files" header on the first file row.</summary>
    private void LabelRootFiles()
    {
        for (int i = 0; i < hits.Count && i < rows.Count; i++)
        {
            if (hits[i].Kind != Kind.File || hits[i].Detail != RootFileDetail) continue;
            rows[i].Section = "Files";
            return;
        }
    }

    // ---- Recent files (the empty search) ----------------------------------------------------------------

    private List<string> recentFiles = new();
    private DateTime recentFilesRead = DateTime.MinValue;
    private bool recentFilesLoading;
    private List<string>? recentFilesForTest;

    private DispatcherTimer? recentFilesTimer;

    /// <summary>GlanceHits' hook: the cached recent files, and a background re-read when they're stale. The re-read waits
    /// until the empty search has stayed on screen for a moment: started at once, it ran (and its garbage was collected)
    /// just as the first keystrokes after opening were drawn, the slowest of a session (15-40 ms in --perf). Hiding
    /// re-reads too (RecentFilesOnHide), so the list shown on opening is rarely older than the last session.</summary>
    private IEnumerable<Hit> RecentFileGlance()
    {
        if (!Settings.Data.RecentFiles) yield break;
        if (recentFilesForTest == null && hwnd != IntPtr.Zero && !recentFilesLoading && (DateTime.UtcNow - recentFilesRead).TotalSeconds > 20)
        {
            recentFilesTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) =>
            {
                recentFilesTimer!.Stop();
                if (Mode == Mode.Root && Query.Length == 0 && !recentFilesLoading) LoadRecentFiles();
            }, Dispatcher);
            recentFilesTimer.Stop();
            recentFilesTimer.Start();
        }
        foreach (var path in (recentFilesForTest ?? recentFiles).Take(RecentFileRows)) yield return FileHit(path) with { Detail = RecentFilesSection };
    }

    /// <summary>From HidePalette: the files opened during this session are in the list the next opening shows at once.</summary>
    private void RecentFilesOnHide()
    {
        recentFilesTimer?.Stop();
        if (Settings.Data.RecentFiles && recentFilesForTest == null && hwnd != IntPtr.Zero && !recentFilesLoading && (DateTime.UtcNow - recentFilesRead).TotalSeconds > 5) LoadRecentFiles();
    }

    private void LoadRecentFiles()
    {
        recentFilesLoading = true;
        bool hidden = Settings.Data.FileSearchHidden;
        var thread = new Thread(() =>
        {
            var found = RecentFiles.Read(Environment.GetFolderPath(Environment.SpecialFolder.Recent), RecentFileRows, hidden);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                recentFilesLoading = false;
                recentFilesRead = DateTime.UtcNow;
                if (found.SequenceEqual(recentFiles, StringComparer.OrdinalIgnoreCase)) return;
                recentFiles = found;
                if (Mode == Mode.Root && Query.Length == 0) RefreshKeepingSelectedAction();
            });
        })
        { IsBackground = true, Name = "BetterPalette recent files", Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA); // IShellLink
        thread.Start();
    }

    // ---- Self-test and snapshots --------------------------------------------------------------------

    /// <summary>From now on root file search answers `paths` for `query` and the empty search lists `recent`; nothing
    /// reaches Windows Search or the Recent folder.</summary>
    internal void UseRootFilesForTest(string query, List<string> paths, List<string>? recent)
    {
        rootFilesFrozen = true;
        rootFileFound = (query, paths);
        rootFileAsked = query;
        recentFilesForTest = recent;
    }

    /// <summary>A root search as the list would draw it: "§Section" headers and "title [accessory]" rows, in order.</summary>
    internal List<string> TestRootRows(string text)
    {
        TestQuery(text);
        return TestRowList();
    }

    /// <summary>What the file rows cost a keystroke, on the UI thread: AddRootFiles over `rounds` calls with a full
    /// cache (60 paths) and a query that still has to be filtered. Milliseconds: (median, p95, worst).</summary>
    internal (double Median, double P95, double Max) TimeRootFiles(int rounds)
    {
        var saved = (rootFileFound, rootFileAsked, rootFilesFrozen);
        var paths = Enumerable.Range(0, 60).Select(i => $@"C:\Users\me\Documents\Projects\quarterly report {i:00} final.docx").ToList();
        rootFileFound = ("quarterly rep", paths);
        rootFilesFrozen = true;
        var times = new List<double>(rounds);
        var basis = root.Query("quarterly repo");
        for (int i = 0; i < rounds; i++)
        {
            var found = new List<Hit>(basis);
            long t0 = Stopwatch.GetTimestamp();
            AddRootFiles(found, i % 2 == 0 ? "quarterly repo" : "quarterly report 4"); // narrowed: every path's name is checked
            times.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        (rootFileFound, rootFileAsked, rootFilesFrozen) = saved;
        times.Sort();
        return (times[times.Count / 2], times[(int)(times.Count * 0.95)], times[^1]);
    }
}

/// <summary>The shell's Recent folder: the files behind its newest shortcuts.</summary>
internal static class RecentFiles
{
    /// <summary>Up to `count` existing files, newest first. Folders, network paths (a dead share would hang the read),
    /// duplicates and, unless `hidden`, dot folders and AppData are left out. Call on an STA thread.</summary>
    public static List<string> Read(string folder, int count, bool hidden)
    {
        var output = new List<string>();
        try
        {
            // The newest 60 links, without a FileInfo per link or a sort of them all (the folder holds a thousand or
            // more): a path is only made for a link newer than the 60th kept so far.
            var newest = new PriorityQueue<string, long>(61);
            var entries = new System.IO.Enumeration.FileSystemEnumerable<(string? Path, long At)>(folder,
                (ref System.IO.Enumeration.FileSystemEntry e) =>
                {
                    long at = e.LastWriteTimeUtc.UtcTicks;
                    return (newest.Count == 60 && newest.TryPeek(out _, out long oldest) && at <= oldest ? null : e.ToFullPath(), at);
                },
                new EnumerationOptions { IgnoreInaccessible = true })
            {
                ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.IsDirectory && e.FileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase),
            };
            foreach (var (path, at) in entries)
            {
                if (path == null) continue;
                newest.Enqueue(path, at);
                if (newest.Count > 60) newest.Dequeue();
            }
            var links = new List<string>(newest.Count);
            while (newest.TryDequeue(out var path, out _)) links.Add(path);
            links.Reverse(); // newest first
            foreach (var link in links)
            {
                var target = Shell.LinkTarget(link);
                if (target.Length == 0 || target.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(target)) continue;
                if (!FileSearch.Useful(target, hidden) || Settings.Data.ExcludedFromFiles(target) || output.Contains(target, StringComparer.OrdinalIgnoreCase) || !File.Exists(target)) continue;
                output.Add(target);
                if (output.Count == count) break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
        return output;
    }
}
