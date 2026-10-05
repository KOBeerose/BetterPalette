// Live reload for script commands (ROADMAP 5.21): a FileSystemWatcher per script folder. A script added, saved, renamed
// or deleted asks for one reload, half a second after the last change (editors save in several steps, a git checkout
// touches many files). Only script files count (ScriptCommands.Extensions) and the images their @raycast.icon may name.
// Watchers are replaced when the folders change and disposed with the app.

namespace BetterPalette;

internal sealed class ScriptWatcher : IDisposable
{
    private readonly Action changed;
    private readonly int debounceMs;
    private readonly object gate = new();
    private readonly List<FileSystemWatcher> watchers = new();
    private Timer? timer;
    private List<string> watched = new();
    private bool disposed;

    /// <summary>`changed` runs on a thread-pool thread, once per burst of changes.</summary>
    public ScriptWatcher(Action changed, int debounceMs = 500)
    {
        this.changed = changed;
        this.debounceMs = debounceMs;
    }

    public IReadOnlyList<string> Watched { get { lock (gate) return watched.ToList(); } }

    /// <summary>Watches these folders (the ones that exist) instead of the current ones; the same list again changes nothing.</summary>
    public void Watch(IEnumerable<string> folders)
    {
        var list = folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        lock (gate)
        {
            if (disposed || list.SequenceEqual(watched, StringComparer.OrdinalIgnoreCase)) return;
            Release();
            foreach (var folder in list)
            {
                try
                {
                    var w = new FileSystemWatcher(folder)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        IncludeSubdirectories = false,
                    };
                    w.Created += OnEvent;
                    w.Changed += OnEvent;
                    w.Deleted += OnEvent;
                    w.Renamed += OnRenamed;
                    w.Error += (_, _) => Schedule(); // the buffer overflowed: something changed, reload once
                    w.EnableRaisingEvents = true;
                    watchers.Add(w);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
            }
            watched = list;
        }
    }

    internal static bool IsRelevant(string? path)
    {
        var ext = Path.GetExtension(path ?? "").ToLowerInvariant();
        return ScriptCommands.Extensions.Contains(ext) || ScriptCommands.IconExtensions.Contains(ext);
    }

    private void OnEvent(object sender, FileSystemEventArgs e) { if (IsRelevant(e.FullPath)) Schedule(); }

    private void OnRenamed(object sender, RenamedEventArgs e) { if (IsRelevant(e.FullPath) || IsRelevant(e.OldFullPath)) Schedule(); }

    private void Schedule()
    {
        lock (gate)
        {
            if (disposed) return;
            timer ??= new Timer(_ => Fire(), null, Timeout.Infinite, Timeout.Infinite);
            timer.Change(debounceMs, Timeout.Infinite);
        }
    }

    private void Fire()
    {
        lock (gate) { if (disposed) return; }
        changed();
    }

    private void Release()
    {
        foreach (var w in watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        watchers.Clear();
        watched = new();
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            Release();
            timer?.Dispose();
            timer = null;
        }
    }

    // ---- The app's watcher ----------------------------------------------------------------------------------

    private static ScriptWatcher? shared;

    /// <summary>Starts watching the script folders and keeps up with the settings. `reload` runs on a thread-pool thread.</summary>
    public static void Start(Action reload)
    {
        if (shared != null) return;
        shared = new ScriptWatcher(reload);
        try { Directory.CreateDirectory(ScriptCommands.Directory); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        shared.Watch(ScriptCommands.Directories);
        Settings.Changed += OnSettingsChanged;
    }

    private static void OnSettingsChanged(SettingsData old, SettingsData now)
    {
        if (shared is not { } watcher) return;
        bool folders = old.ScriptsDirectory != now.ScriptsDirectory || !old.ScriptsDirectories.SequenceEqual(now.ScriptsDirectories);
        if (!folders) return;
        // The app reloads the index itself when the main folder changes; the extra folders are this file's.
        if (!old.ScriptsDirectories.SequenceEqual(now.ScriptsDirectories)) watcher.changed();
        watcher.Watch(ScriptCommands.Directories);
    }

    public static void Stop()
    {
        Settings.Changed -= OnSettingsChanged;
        shared?.Dispose();
        shared = null;
    }
}
