// Scheduled exports (ROADMAP 6.22, on top of 5.15's Exchange): every day or every week, the settings (as Settings →
// Import & Export → Settings… writes them: no secrets) and the snippets in one file, "BetterPalette backup 2026-10-11
// 0930.json", in a folder you choose; past the newest N, older ones go to the Recycle Bin. Import a File… reads it
// back on either OS (a "settings" export that also has "snippets", which Exchange.Import and Exchange.swift take).
//
// No state of its own: when the last one was made is read from the folder (the newest file's name), so a copy that
// was off, asleep or on another PC catches up at once. Off (the default) costs nothing: no timer, no thread. On, one
// one-shot System.Threading.Timer waits until it's due, an hour at most (sleep and clock changes are caught then);
// the settings and snippets are read on the UI thread, the file is written on the pool.

using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace BetterPalette;

/// <summary>`windowsScheduledExport`: Windows-only (the Mac has no scheduled exports yet).</summary>
public sealed class ExportSchedule
{
    /// <summary>"off" | "daily" | "weekly".</summary>
    public string Every { get; set; } = "off";
    /// <summary>Where the files go; "" = Documents\BetterPalette Backups. ~ and %VARIABLES% work.</summary>
    public string Folder { get; set; } = "";
    /// <summary>How many to keep; older ones go to the Recycle Bin.</summary>
    public int Keep { get; set; } = 10;

    [JsonIgnore] public bool IsOn => Every is "daily" or "weekly";
    [JsonIgnore] public TimeSpan Period => Every == "weekly" ? TimeSpan.FromDays(7) : TimeSpan.FromDays(1);

    public ExportSchedule Clone() => new() { Every = Every, Folder = Folder, Keep = Keep };
}

public sealed partial class SettingsData
{
    [JsonPropertyName("windowsScheduledExport")] public ExportSchedule ScheduledExport { get => scheduledExport; set => scheduledExport = value ?? new(); }
    private ExportSchedule scheduledExport = new();
}

internal static partial class ScheduledExport
{
    public const string Prefix = "BetterPalette backup ";
    private const string Stamp = "yyyy-MM-dd HHmm";
    /// <summary>A file due a little early still counts, so "daily" keeps to about the same time of day.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromHours(1);
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(1);

    [GeneratedRegex(@"^BetterPalette backup (\d{4}-\d{2}-\d{2} \d{4})(?: \d+)?\.json$")]
    private static partial Regex FileName();

    private static readonly object Gate = new();
    private static Timer? timer;
    private static Dispatcher? ui;
    /// <summary>Not at the very start of the app, nor the moment it's switched on: a minute later.</summary>
    private static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(1);

    /// <summary>Whether a timer exists (the self-test: none while off).</summary>
    internal static bool IsArmed { get { lock (Gate) return timer != null; } }

    /// <summary>The last run's problem ("the folder is missing…"), for Settings; null after a good one.</summary>
    public static string? LastError { get; private set; }
    /// <summary>Raised on the UI thread after each run (Settings refreshes its card).</summary>
    public static event Action? Ran;

    /// <summary>Takes a file out of the folder: to the Recycle Bin (the self-test swaps in its own).</summary>
    internal static Action<string> Remove { get; set; } = path =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BetterPalette Backups");

    /// <summary>The folder, expanded; the default when none is set.</summary>
    public static string FolderOf(ExportSchedule s)
    {
        var f = Environment.ExpandEnvironmentVariables(s.Folder.Trim());
        if (f.StartsWith('~')) f = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + f[1..];
        return f.Length > 0 && Path.IsPathFullyQualified(f) ? f : DefaultFolder;
    }

    /// <summary>App start and every settings change (UI thread): a timer while on, none while off.</summary>
    public static void Configure(SettingsData s, Dispatcher dispatcher)
    {
        ui = dispatcher;
        var schedule = s.ScheduledExport.Clone();
        if (!schedule.IsOn)
        {
            lock (Gate)
            {
                timer?.Dispose();
                timer = null;
            }
            return;
        }
        // The folder is read on the pool: it may be a network share that takes its time.
        ThreadPool.QueueUserWorkItem(_ => Arm(schedule, FirstWait));
    }

    private static void Arm(ExportSchedule schedule, TimeSpan atLeast)
    {
        var wait = Wait(Last(FolderOf(schedule)), schedule, DateTime.Now);
        if (wait < atLeast) wait = atLeast;
        lock (Gate)
        {
            if (!Settings.Data.ScheduledExport.IsOn) return; // switched off meanwhile
            timer ??= new Timer(_ => Tick());
            timer.Change(wait, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>How long until the next one: now when none was ever made or it's due, else until it is, an hour at most.</summary>
    internal static TimeSpan Wait(DateTime? last, ExportSchedule s, DateTime now)
    {
        if (last is not { } at) return TimeSpan.Zero;
        var due = at + s.Period - Slack - now;
        return due <= TimeSpan.Zero ? TimeSpan.Zero : due < MaxWait ? due : MaxWait;
    }

    private static void Tick()
    {
        // The current settings and snippets, read where they live; then the file, here on the pool.
        if (ui is not { } dispatcher) return;
        dispatcher.BeginInvoke(() =>
        {
            var s = Settings.Data;
            if (!s.ScheduledExport.IsOn) return;
            var schedule = s.ScheduledExport.Clone();
            var snippets = SnippetStore.Shared.All.ToList();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var folder = FolderOf(schedule);
                if (Wait(Last(folder), schedule, DateTime.Now) == TimeSpan.Zero) Run(s, snippets, schedule, DateTime.Now);
                Arm(schedule, TimeSpan.Zero);
                dispatcher.BeginInvoke(() => Ran?.Invoke());
            });
        });
    }

    /// <summary>Writes one now and prunes past `Keep` (any thread). Returns the file, or null (LastError says why).</summary>
    internal static string? Run(SettingsData s, IReadOnlyList<Snippet> snippets, ExportSchedule schedule, DateTime now)
    {
        var folder = FolderOf(schedule);
        try
        {
            // The default folder is made; one you chose must exist (an unplugged drive isn't recreated on C:).
            if (folder == DefaultFolder) Directory.CreateDirectory(folder);
            else if (!Directory.Exists(folder)) { LastError = $"{folder} isn't there"; return null; }
            var name = Prefix + now.ToString(Stamp, CultureInfo.InvariantCulture);
            var path = Path.Combine(folder, name + ".json");
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} {i}.json");
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, Exchange.ExportBackup(s, snippets));
            File.Move(tmp, path);
            Prune(folder, Math.Max(1, schedule.Keep));
            LastError = null;
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LastError = e.Message;
            return null;
        }
    }

    /// <summary>The scheduled files in a folder, newest first (by the time in their names; others are never touched).</summary>
    internal static List<(string Path, DateTime At)> Files(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return new();
            return Directory.EnumerateFiles(folder, Prefix + "*.json")
                .Select(p => (Path: p, Match: FileName().Match(System.IO.Path.GetFileName(p))))
                .Where(x => x.Match.Success && DateTime.TryParseExact(x.Match.Groups[1].Value, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                .Select(x => (x.Path, At: DateTime.ParseExact(x.Match.Groups[1].Value, Stamp, CultureInfo.InvariantCulture)))
                .OrderByDescending(x => x.At).ThenByDescending(x => x.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    internal static DateTime? Last(string folder) => Files(folder) is { Count: > 0 } files ? files[0].At : null;

    private static void Prune(string folder, int keep)
    {
        foreach (var (path, _) in Files(folder).Skip(keep))
        {
            try { Remove(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { }
        }
    }

    /// <summary>For Settings: "Last: today 09:30 · next: tomorrow around 09:30" (reads the folder: call off the UI thread).</summary>
    internal static string Status(ExportSchedule s, DateTime now)
    {
        if (!s.IsOn) return "Off.";
        var last = Last(FolderOf(s));
        string When(DateTime t) => (t.Date == now.Date ? "today" : t.Date == now.Date.AddDays(-1) ? "yesterday" : t.Date == now.Date.AddDays(1) ? "tomorrow" : t.ToString("ddd d MMM", CultureInfo.CurrentCulture)) + " " + t.ToString("HH:mm", CultureInfo.CurrentCulture);
        var text = last is { } at ? $"Last: {When(at)} · next: {When(at + s.Period)} or soon after." : "None yet: the first is made a minute after it's switched on or BetterPalette starts.";
        return LastError is { } error ? $"⚠ {error}. {text}" : text;
    }
}
