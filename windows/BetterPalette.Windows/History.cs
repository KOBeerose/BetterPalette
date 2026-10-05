// Calculator History (answers you copied or pasted, last 100) and query history (↑ on an empty search,
// last 50), as on the Mac (macos/Sources/Palette.swift, "Calculator history" and "Query history").
// Both live in %LOCALAPPDATA%\BetterPalette (calc-history.json, query-history.json) and are written off
// the UI thread from a snapshot, so recording one never costs a keystroke.

using System.Text.Json;

namespace BetterPalette;

/// <summary>One calculation you used. The Mac writes the same keys; its date is seconds since 2001, this one
/// is ISO 8601 (the files are per machine, never shared).</summary>
public sealed record Calculation(string Expression, string Result, DateTime Date);

internal static class History
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly object WriteLock = new();

    public static string CalcFile => Path.Combine(Settings.LocalDirectory, "calc-history.json");
    public static string QueryFile => Path.Combine(Settings.LocalDirectory, "query-history.json");

    private static List<Calculation>? calculations;
    private static List<string>? queries;

    /// <summary>Newest first.</summary>
    public static IReadOnlyList<Calculation> Calculations => calculations ??= Read<List<Calculation>>(CalcFile) ?? new();

    /// <summary>Newest first.</summary>
    public static IReadOnlyList<string> Queries => queries ??= Read<List<string>>(QueryFile) ?? new();

    /// <summary>Keeps one entry per expression, the newest on top, 100 at most.</summary>
    public static void RememberCalculation(string expression, string result)
    {
        expression = expression.Trim();
        if (expression.Length == 0 || result.Length == 0) return;
        var list = Calculations as List<Calculation> ?? new List<Calculation>(Calculations);
        list.RemoveAll(c => c.Expression == expression);
        list.Insert(0, new Calculation(expression, result, DateTime.UtcNow));
        if (list.Count > 100) list.RemoveRange(100, list.Count - 100);
        calculations = list;
        WriteSoon(CalcFile, list.ToList());
    }

    /// <summary>Searches of two characters or more, deduped, the newest on top, 50 at most.</summary>
    public static void RememberQuery(string text)
    {
        var q = text.Trim();
        if (q.Length < 2) return;
        var list = Queries as List<string> ?? new List<string>(Queries);
        if (list.Count > 0 && list[0] == q) return; // nothing changes: skip the write
        list.Remove(q);
        list.Insert(0, q);
        if (list.Count > 50) list.RemoveRange(50, list.Count - 50);
        queries = list;
        WriteSoon(QueryFile, list.ToList());
    }

    /// <summary>Reset Search History: forgets every past search (↑ on the empty search has nothing to recall).</summary>
    public static void ClearQueries()
    {
        queries = new List<string>();
        WriteSoon(QueryFile, new List<string>());
    }

    /// <summary>For the self-test, which runs in its own data folder.</summary>
    public static void ForgetLoaded()
    {
        calculations = null;
        queries = null;
    }

    private static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static readonly Dictionary<string, long> Latest = new();
    private static long version;

    private static void WriteSoon<T>(string path, T snapshot)
    {
        long mine;
        lock (WriteLock) Latest[path] = mine = ++version;
        Task.Run(() =>
        {
            lock (WriteLock) // two quick writes of the same file must not interleave, and only the newest lands
            {
                if (Latest[path] != mine) return;
                try
                {
                    var tmp = path + ".tmp";
                    File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, Json));
                    File.Move(tmp, path, overwrite: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        });
    }
}
