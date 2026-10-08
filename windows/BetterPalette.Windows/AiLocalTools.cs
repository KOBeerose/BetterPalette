// Built-in AI tools (Windows first, Raycast's "AI Extensions"): @clipboard searches the clipboard history, @files
// searches files through Windows Search. They're offered to the model like an MCP server's tools (same tool loop,
// same approval prompt, "🔧 clipboard · search" in the answer), but only in a chat where you @-mention one, or when
// it's switched on in Settings → AI → Built-in tools (`windowsAiTools`). Never for an extension's AI.ask.
//
// Policy and privacy: the clipboard tool isn't offered while clipboard history is off (by you or a managed policy,
// whose ClipboardHistoryEnabled is laid over the settings), and it never returns an item copied from a password
// manager or an ignored app (clipboard history doesn't record those in the first place; this checks again). A
// managed AI policy that blocks the provider stops the request before any tool runs. Results go only to your provider.

using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace BetterPalette;

internal static class AiLocalTools
{
    public static readonly Guid ClipboardId = new("B3E0C1A2-6F1E-4C38-9C3B-1D2A0C1B0001");
    public static readonly Guid FilesId = new("B3E0C1A2-6F1E-4C38-9C3B-1D2A0C1B0002");
    public const string Clipboard = "clipboard", Files = "files";

    private const int MaxItems = 20, MaxItemChars = 2_000, MaxResultChars = 20_000;

    public static McpTool ClipboardTool { get; } = new(ClipboardId, Clipboard, "search",
        "Search the user's clipboard history (things they copied recently), newest first. Returns each item's kind, when and where it was copied, and its text (the text read from a copied picture for images). An empty query lists the latest items.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["query"] = new JsonObject { ["type"] = "string", ["description"] = "Words to look for (case-insensitive); empty for the latest items" },
                ["limit"] = new JsonObject { ["type"] = "integer", ["description"] = "At most this many items (1-20, default 10)" },
            },
        });

    public static McpTool FilesTool { get; } = new(FilesId, Files, "search",
        "Search the user's files on this PC through Windows Search (indexed folders). Returns full paths with their size and date. Set contents to true to search inside documents instead of names.",
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["query"] = new JsonObject { ["type"] = "string", ["description"] = "Words in the file name (or its contents)" },
                ["contents"] = new JsonObject { ["type"] = "boolean", ["description"] = "Search inside files rather than their names" },
            },
            ["required"] = new JsonArray("query"),
        });

    public static bool Owns(McpTool tool) => tool.ServerId == ClipboardId || tool.ServerId == FilesId;

    /// <summary>Whether the clipboard tool may run: clipboard history on (a managed policy that turns it off wins).</summary>
    public static bool ClipboardAllowed(SettingsData s) => s.ClipboardHistory && ManagedPolicy.Current.ClipboardHistoryEnabled != false;

    /// <summary>The built-in tools for a request: those @-mentioned in the chat's questions, or switched on in Settings.</summary>
    public static List<McpTool> For(IEnumerable<ChatMessage> history, SettingsData s)
    {
        var asked = string.Join("\n", history.Where(m => m.Role == "user").Select(m => m.Content));
        bool Mentioned(string name) => asked.Contains("@" + name, StringComparison.OrdinalIgnoreCase) || s.WindowsAiTools.Contains(name, StringComparer.OrdinalIgnoreCase);
        var output = new List<McpTool>();
        if (Mentioned(Clipboard) && ClipboardAllowed(s)) output.Add(ClipboardTool);
        if (Mentioned(Files)) output.Add(FilesTool);
        return output;
    }

    public static Task<(string Text, bool IsError)> CallAsync(McpTool tool, JsonObject arguments)
    {
        string Str(string key) => arguments[key] is JsonValue v && v.TryGetValue<string>(out var t) ? t : "";
        if (tool.ServerId == ClipboardId)
        {
            int limit = arguments["limit"] is JsonValue l && l.TryGetValue<int>(out var n) ? Math.Clamp(n, 1, MaxItems) : 10;
            return Task.FromResult(SearchClipboard(Str("query").Trim(), limit, ClipboardHistory.Shared, Settings.Data));
        }
        bool contents = arguments["contents"] is JsonValue c && c.TryGetValue<bool>(out var b) && b;
        return SearchFiles(Str("query").Trim(), contents);
    }

    /// <summary>The clipboard tool's answer (the self-test gives it its own history).</summary>
    internal static (string Text, bool IsError) SearchClipboard(string query, int limit, ClipboardHistory history, SettingsData s)
    {
        if (!ClipboardAllowed(s)) return ("Clipboard history is off, so it can't be searched.", true);
        var policy = ManagedPolicy.Current;
        var found = history.Items(query, null, 300)
            .Where(i => !s.IgnoresClipboardFrom(i.AppName) && !policy.IgnoresClipboard(i.AppName)) // password managers, ignored apps: never
            .Take(limit).ToList();
        if (found.Count == 0) return (query.Length == 0 ? "The clipboard history is empty." : $"Nothing in the clipboard history matches “{query}”.", false);
        var sb = new StringBuilder();
        foreach (var i in found)
        {
            var text = i.Kind == ClipKind.Image ? $"[picture {i.Width}×{i.Height}]" + (i.Ocr is { Length: > 0 } ocr ? " text in it: " + ocr : "") : i.Text;
            if (text.Length > MaxItemChars) text = text[..MaxItemChars] + "…";
            sb.Append("- ").Append(i.Kind.ToString().ToLowerInvariant()).Append(", copied ").Append(i.Created.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture))
              .Append(i.AppName.Length > 0 ? " from " + i.AppName : "").Append(i.Title.Length > 0 ? $" (named “{i.Title}”)" : "").Append(":\n").Append(text).Append("\n\n");
            if (sb.Length > MaxResultChars) break;
        }
        var result = sb.ToString().TrimEnd();
        return (result.Length > MaxResultChars ? result[..MaxResultChars] : result, false);
    }

    /// <summary>For the self-test: answers instead of Windows Search.</summary>
    internal static Func<string, bool, List<string>>? TestFileSearch { get; set; }

    private static Task<(string Text, bool IsError)> SearchFiles(string query, bool contents)
    {
        if (query.Length == 0) return Task.FromResult(("Say what to look for.", true));
        var done = new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                List<string> paths;
                if (TestFileSearch is { } stub) paths = stub(query, contents);
                else
                {
                    using var search = new FileSearch(Dispatcher.CurrentDispatcher); // ADO over Windows Search, on its own STA thread
                    paths = search.QueryNow(query, contents);
                }
                done.TrySetResult((Describe(query, paths), false));
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or ArgumentException or MissingMemberException or System.Reflection.TargetInvocationException)
            {
                done.TrySetResult(("Windows Search isn't available (the Windows Search service is off, or nothing is indexed).", true));
            }
        }) { IsBackground = true, Name = "BetterPalette AI file search" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    internal static string Describe(string query, List<string> paths)
    {
        if (paths.Count == 0) return $"No indexed files match “{query}”.";
        var sb = new StringBuilder();
        foreach (var p in paths.Take(MaxItems))
        {
            sb.Append("- ").Append(p);
            try
            {
                if (File.Exists(p)) { var f = new FileInfo(p); sb.Append($" ({(f.Length < 1024 * 1024 ? $"{Math.Max(1, f.Length / 1024)} KB" : $"{f.Length / (1024.0 * 1024):0.#} MB")}, modified {f.LastWriteTime:yyyy-MM-dd})"); }
                else if (Directory.Exists(p)) sb.Append(" (folder)");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            sb.Append('\n');
        }
        if (paths.Count > MaxItems) sb.Append($"… and {paths.Count - MaxItems} more\n");
        return sb.ToString().TrimEnd();
    }
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: built-in AI tools offered in every chat ("clipboard", "files"); otherwise only when @-mentioned.</summary>
    public List<string> WindowsAiTools { get => aiTools; set => aiTools = value ?? new(); }
    private List<string> aiTools = new();
}
