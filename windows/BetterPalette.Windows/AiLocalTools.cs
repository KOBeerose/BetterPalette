// Built-in AI tools (Windows first, Raycast's "AI Extensions"): @clipboard searches the clipboard history, @files
// searches files through Windows Search, @snippets and @quicklinks search your snippets and quicklinks (names,
// keywords, tags and the saved text or link, placeholders unfilled). They're offered to the model like an MCP server's tools (same tool loop,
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
    public static readonly Guid SnippetsId = new("B3E0C1A2-6F1E-4C38-9C3B-1D2A0C1B0003");
    public static readonly Guid QuicklinksId = new("B3E0C1A2-6F1E-4C38-9C3B-1D2A0C1B0004");
    public const string Clipboard = "clipboard", Files = "files", Snippets = "snippets", Quicklinks = "quicklinks";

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

    public static McpTool SnippetsTool { get; } = new(SnippetsId, Snippets, "search",
        "Search the user's text snippets (saved texts they paste by name or keyword). Returns each snippet's name, keyword, tags and text. The texts are templates: {clipboard}, {date}, {argument} and similar placeholders are filled in only when the user pastes one. An empty query lists them all.",
        QueryAndLimit("Words in the name, keyword, tags or text (case-insensitive); empty for all"));

    public static McpTool QuicklinksTool { get; } = new(QuicklinksId, Quicklinks, "search",
        "Search the user's quicklinks (saved links, folders and app links they open by name or keyword). Returns each one's name, keyword, tags and link; {argument} in a link is replaced by what the user types when opening it. An empty query lists them all.",
        QueryAndLimit("Words in the name, keyword, tags or link (case-insensitive); empty for all"));

    private static JsonObject QueryAndLimit(string query) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["query"] = new JsonObject { ["type"] = "string", ["description"] = query },
            ["limit"] = new JsonObject { ["type"] = "integer", ["description"] = "At most this many (1-20, default 10)" },
        },
    };

    public static bool Owns(McpTool tool) => tool.ServerId == ClipboardId || tool.ServerId == FilesId || tool.ServerId == SnippetsId || tool.ServerId == QuicklinksId;

    /// <summary>Whether the clipboard tool may run: clipboard history on (a managed policy that turns it off wins).</summary>
    public static bool ClipboardAllowed(SettingsData s) => s.ClipboardHistory && ManagedPolicy.Current.ClipboardHistoryEnabled != false;

    /// <summary>The built-in tools for a request: those @-mentioned in the chat's questions, switched on in Settings, or in
    /// the chat's agent's scope (AgentOptions.BuiltInTools: the built-in agents', BuiltInAgents.cs).</summary>
    public static List<McpTool> For(IEnumerable<ChatMessage> history, SettingsData s, AiAgent? agent = null)
    {
        var asked = string.Join("\n", history.Where(m => m.Role == "user").Select(m => m.Content));
        var scoped = agent == null ? null : AgentSettings.For(agent, s).BuiltInTools;
        bool Mentioned(string name) => asked.Contains("@" + name, StringComparison.OrdinalIgnoreCase) || s.WindowsAiTools.Contains(name, StringComparer.OrdinalIgnoreCase)
                                       || scoped?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;
        var output = new List<McpTool>();
        if (Mentioned(Clipboard) && ClipboardAllowed(s)) output.Add(ClipboardTool);
        if (Mentioned(Files)) output.Add(FilesTool);
        if (Mentioned(Snippets)) output.Add(SnippetsTool);
        if (Mentioned(Quicklinks)) output.Add(QuicklinksTool);
        return output;
    }

    public static Task<(string Text, bool IsError)> CallAsync(McpTool tool, JsonObject arguments)
    {
        string Str(string key) => arguments[key] is JsonValue v && v.TryGetValue<string>(out var t) ? t : "";
        int limit = arguments["limit"] is JsonValue l && l.TryGetValue<int>(out var n) ? Math.Clamp(n, 1, MaxItems) : 10;
        if (tool.ServerId == ClipboardId) return Task.FromResult(SearchClipboard(Str("query").Trim(), limit, ClipboardHistory.Shared, Settings.Data));
        if (tool.ServerId == SnippetsId) return Task.FromResult(SearchSnippets(Str("query").Trim(), limit, SnippetStore.Shared.All));
        if (tool.ServerId == QuicklinksId) return Task.FromResult(SearchQuicklinks(Str("query").Trim(), limit, Settings.Data.Quicklinks));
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

    /// <summary>Whether every word of `query` is in one of the fields (case-insensitive); an empty query matches all.</summary>
    private static bool Matches(string query, params string[] fields) =>
        query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => fields.Any(f => f.Contains(w, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The snippets tool's answer: pinned first, then the file's order; the text as saved (placeholders unfilled), capped.</summary>
    internal static (string Text, bool IsError) SearchSnippets(string query, int limit, IReadOnlyList<Snippet> all)
    {
        var found = all.Where(x => Matches(query, x.Name, x.Keyword, string.Join(" ", x.Tags), x.Text)).OrderByDescending(x => x.Pinned).Take(limit).ToList();
        if (found.Count == 0) return (query.Length == 0 ? "There are no snippets." : $"No snippet matches “{query}”.", false);
        var sb = new StringBuilder();
        foreach (var x in found)
        {
            Named(sb, x.Name, x.Keyword, x.Tags).Append(":\n").Append(x.Text.Length > MaxItemChars ? x.Text[..MaxItemChars] + "…" : x.Text).Append("\n\n");
            if (sb.Length > MaxResultChars) break;
        }
        return Capped(sb);
    }

    /// <summary>The quicklinks tool's answer: name, keyword, tags and the link as saved (its {argument} unfilled).</summary>
    internal static (string Text, bool IsError) SearchQuicklinks(string query, int limit, IReadOnlyList<Quicklink> all)
    {
        var found = all.Where(q => Matches(query, q.Name, q.Keyword, string.Join(" ", q.Tags), q.Url)).Take(limit).ToList();
        if (found.Count == 0) return (query.Length == 0 ? "There are no quicklinks." : $"No quicklink matches “{query}”.", false);
        var sb = new StringBuilder();
        foreach (var q in found)
        {
            Named(sb, q.Name, q.Keyword, q.Tags).Append(": ").Append(q.Url.Length > MaxItemChars ? q.Url[..MaxItemChars] + "…" : q.Url).Append('\n');
            if (sb.Length > MaxResultChars) break;
        }
        return Capped(sb);
    }

    private static StringBuilder Named(StringBuilder sb, string name, string keyword, List<string> tags) =>
        sb.Append("- “").Append(name).Append('”').Append(keyword.Length > 0 ? $" (keyword {keyword})" : "").Append(tags.Count > 0 ? " #" + string.Join(" #", tags) : "");

    private static (string Text, bool IsError) Capped(StringBuilder sb)
    {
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
    /// <summary>Windows first: built-in AI tools offered in every chat ("clipboard", "files", "snippets", "quicklinks"); otherwise only when @-mentioned.</summary>
    public List<string> WindowsAiTools { get => aiTools; set => aiTools = value ?? new(); }
    private List<string> aiTools = new();

    /// <summary>Windows first: extensions whose AI tools may be offered, when @-mentioned in a chat (Extensions/ExtensionTools.cs). Empty by default.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("windowsExtensionAiTools")]
    public List<string> ExtensionAiTools { get => extensionAiTools; set => extensionAiTools = value ?? new(); }
    private List<string> extensionAiTools = new();
}
