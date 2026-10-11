// File search through Windows Search, and path browsing (mirrors macos/Sources/FileSearch.swift).
//
// The index is queried with its SQL dialect through ADO (ADODB.Connection, the in-box COM object, late
// bound through IDispatch with Type.InvokeMember, not `dynamic`: the C# binder loaded Microsoft.CSharp and
// System.Linq.Expressions and compiled its call sites on the first search, a burst of allocations and code that
// stayed): the Search.CollatorDSO provider PowerToys Run reaches through the System.Data.OleDb package
// (.examples/powertoys/src/modules/launcher/Plugins/Microsoft.Plugin.Indexer/SearchHelper/WindowsSearchAPI.cs:127), with no package here.
// Names: CONTAINS(System.FileName, '"word*"'), the full-text index on file names (about 40-90 ms warm),
// then a LIKE '%word%' pass when that finds few (slower, but it catches the middle of words). Contents:
// CONTAINS(*, …). Noise paths (AppData, node_modules, dot folders, build output) are dropped here: the same
// filters in SQL took 1-5 s. One worker thread (STA, for COM) keeps the connection warm; the newest query
// wins and older ones are dropped.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BetterPalette;

internal sealed class FileSearch : IDisposable
{
    private static readonly string[] Noise =
    {
        @"\AppData\", @"\node_modules\", @"\.git\", @"\target\release\", @"\target\debug\", @"\build\intermediates\",
        @"\obj\Debug\", @"\obj\Release\", @"\bin\Debug\", @"\bin\Release\", @"\__pycache__\", @"\$Recycle.Bin\",
    };

    private readonly BlockingCollection<(int Generation, string Text, bool ByContent)> queue = new();
    private readonly Dispatcher ui;
    private int generation;
    private object? connection;

    /// <summary>Results for the newest query, on the UI thread: (generation, paths, error or null).</summary>
    public event Action<int, List<string>, string?>? Results;

    public FileSearch(Dispatcher ui)
    {
        this.ui = ui;
        var thread = new Thread(Work) { IsBackground = true, Name = "BetterPalette file search", Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Starts a search; returns its generation (Results reports the same number).</summary>
    public int Search(string text, bool byContent)
    {
        int g = Interlocked.Increment(ref generation);
        if (!queue.IsAddingCompleted) queue.Add((g, text, byContent));
        return g;
    }

    /// <summary>Opens the connection ahead of the first search (the provider takes a few seconds cold).</summary>
    public void Warm()
    {
        if (!queue.IsAddingCompleted) queue.Add((0, "", false));
    }

    public void Dispose() => queue.CompleteAdding();

    private void Work()
    {
        foreach (var (g, text, byContent) in queue.GetConsumingEnumerable())
        {
            if (g != Volatile.Read(ref generation) && g != 0) continue; // superseded while waiting
            List<string> found = new();
            string? error = null;
            try
            {
                connection ??= Open();
                if (g != 0) found = Query(text, byContent, g);
            }
            catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or MissingMemberException or System.Reflection.TargetInvocationException)
            {
                connection = null;
                error = "Windows Search isn't available (the Windows Search service is off, or this folder isn't indexed)";
            }
            if (g == 0 || g != Volatile.Read(ref generation)) continue;
            ui.BeginInvoke(() => Results?.Invoke(g, found, error));
        }
        try { if (connection != null) Call(connection, "Close"); } catch (Exception e) when (e is COMException or System.Reflection.TargetInvocationException) { }
    }

    /// <summary>For --selftest: one query on the calling thread (STA), the same code path as the worker.</summary>
    internal List<string> QueryNow(string text, bool byContent)
    {
        connection ??= Open();
        return Query(text, byContent, Volatile.Read(ref generation));
    }

    private static object Open()
    {
        var type = Type.GetTypeFromProgID("ADODB.Connection") ?? throw new COMException("ADO is not registered");
        var c = Activator.CreateInstance(type)!;
        Call(c, "Open", "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
        return c;
    }

    // IDispatch calls on the ADO objects.
    private static object? Call(object target, string name, params object?[] args) =>
        target.GetType().InvokeMember(name, System.Reflection.BindingFlags.InvokeMethod, null, target, args);

    private static object? Get(object target, string name, params object?[] args) =>
        target.GetType().InvokeMember(name, System.Reflection.BindingFlags.GetProperty, null, target, args);

    private List<string> Query(string text, bool byContent, int g)
    {
        var words = Words(text);
        var output = new List<string>();
        if (words.Count == 0) return output;
        Read(Sql(words, byContent ? "content" : "name"), output, g);
        // Few by word prefix: also look inside names ("adme" finds README.md), as Spotlight's *word* does.
        if (!byContent && output.Count < 10 && words.Any(w => w.Length >= 3) && g == Volatile.Read(ref generation))
        {
            Read(Sql(words, "like"), output, g);
        }
        return output;
    }

    private void Read(string sql, List<string> output, int g)
    {
        var type = Type.GetTypeFromProgID("ADODB.Recordset") ?? throw new COMException("ADO is not registered");
        var rs = Activator.CreateInstance(type)!;
        object? fields = null, field = null;
        try
        {
            Call(rs, "Open", sql, connection);
            fields = Get(rs, "Fields")!;
            field = Get(fields, "Item", 0)!; // the one column; Value follows the current row
            while (!(bool)Get(rs, "EOF")! && output.Count < 60)
            {
                if (g != Volatile.Read(ref generation)) break;
                if (Get(field, "Value") is string path && Useful(path) && !output.Contains(path, StringComparer.OrdinalIgnoreCase)) output.Add(path);
                Call(rs, "MoveNext");
            }
            Call(rs, "Close");
        }
        finally
        {
            // Released now, not when the GC gets to them: they hold the provider's rowset and its results.
            if (field != null) Marshal.FinalReleaseComObject(field);
            if (fields != null) Marshal.FinalReleaseComObject(fields);
            Marshal.FinalReleaseComObject(rs);
        }
    }

    /// <summary>The words of a query, stripped of what the SQL dialect would read as syntax.</summary>
    internal static List<string> Words(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(c => c is not ('\'' or '"' or '*' or '%' or '[' or ']' or '(' or ')')).ToArray()))
            .Where(w => w.Length > 0).Take(6).ToList();

    /// <summary>The SQL for a query: "name" (word prefixes in file names), "like" (anywhere in the name) or "content".</summary>
    internal static string Sql(IReadOnlyList<string> words, string kind)
    {
        // The folders from Settings (windowsFileSearchScopes); the home folder when none is set.
        var scopes = Settings.Data.FileScopes().Select(f => $"SCOPE='file:{f.Replace('\\', '/').Replace("'", "''")}'").ToList();
        var scope = scopes.Count == 1 ? scopes[0] : "(" + string.Join(" OR ", scopes) + ")";
        string where = kind switch
        {
            "content" => $"CONTAINS(*, '{string.Join(" AND ", words.Select(w => $"\"{w}*\""))}')",
            "like" => string.Join(" AND ", words.Select(w => $"System.FileName LIKE '%{w}%'")),
            _ => $"CONTAINS(System.FileName, '{string.Join(" AND ", words.Select(w => $"\"{w}*\""))}')",
        };
        return $"SELECT TOP 200 System.ItemPathDisplay FROM SystemIndex WHERE {scope} AND {where} ORDER BY System.DateModified DESC";
    }

    /// <summary>Not caches, app data, dependency folders, build output or anything under a dot folder.</summary>
    internal static bool Useful(string path) => Useful(path, Settings.Data.FileSearchHidden) && !Settings.Data.ExcludedFromFiles(path);

    /// <summary>`hidden` (windowsFileSearchHidden): dot folders and AppData are results too; dependency folders,
    /// build output and .git never are.</summary>
    internal static bool Useful(string path, bool hidden) =>
        !Noise.Any(n => path.Contains(n, StringComparison.OrdinalIgnoreCase) && !(hidden && n == @"\AppData\"))
        && (hidden || !path.Contains(@"\.", StringComparison.Ordinal));

    // ---- Paths ----------------------------------------------------------------------------------

    /// <summary>A path to browse rather than words to search: ~, ~\…, C:\…, \\server\share\….</summary>
    public static bool IsPath(string text) =>
        text == "~" || text.StartsWith(@"~\", StringComparison.Ordinal) || text.StartsWith("~/", StringComparison.Ordinal)
        || text.StartsWith(@"\\", StringComparison.Ordinal)
        || (text.Length >= 3 && char.IsAsciiLetter(text[0]) && text[1] == ':' && text[2] is '\\' or '/');

    public static string Expand(string text)
    {
        var t = text.Replace('/', '\\');
        if (t.StartsWith('~')) t = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + t[1..];
        return t;
    }

    /// <summary>The folder a browsed path lists ("~\Doc" → the home folder), or null when it isn't one.</summary>
    public static string? BrowseFolder(string text)
    {
        var expanded = Expand(text);
        bool endsWithSlash = expanded.EndsWith('\\') || text == "~";
        string dir = endsWithSlash ? expanded : Path.GetDirectoryName(expanded) ?? expanded;
        return string.IsNullOrEmpty(dir) || !Directory.Exists(dir) ? null : dir;
    }

    /// <summary>The folder's entries starting with the last part, folders first, hidden and system ones left out; by name,
    /// or newest first when that folder is sorted by date (windowsFolderSort, FileExtras.cs).</summary>
    public static List<string> Browse(string text)
    {
        var expanded = Expand(text);
        bool endsWithSlash = expanded.EndsWith('\\') || text == "~";
        string dir = endsWithSlash ? expanded : Path.GetDirectoryName(expanded) ?? expanded;
        string partial = endsWithSlash ? "" : Path.GetFileName(expanded);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return new();
        try
        {
            bool hidden = Settings.Data.FileSearchHidden;
            bool byDate = Settings.Data.SortsByDate(dir);
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = hidden ? FileAttributes.System : FileAttributes.Hidden | FileAttributes.System };
            var entries = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options)
                .Where(e => partial.Length == 0 || e.Name.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
                .Where(e => hidden || !e.Name.StartsWith('.') || partial.StartsWith('.')) // dot folders, as the Mac hides them
                .OrderBy(e => e is DirectoryInfo ? 0 : 1);
            return (byDate ? entries.ThenByDescending(e => e.LastWriteTimeUtc) : entries.ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
                .Take(200)
                .Select(e => e.FullName)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new(); }
    }

    /// <summary>A path written with ~ for the home folder, as the palette shows it.</summary>
    public static string Tilde(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 0 && path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..] : path;
    }
}
