// MCP extras (Windows first, Raycast's MCP page): a built-in catalog of popular servers with pre-filled Add forms
// (windows/data/mcp-catalog.json, shipped with the app, never fetched), per-server custom instructions added to the
// system prompt whenever that server's tools are offered (`windowsMcpInstructions`, by server id), and an "Ask
// <server>" root command per enabled server: a chat whose only tools are that server's.

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterPalette;

internal sealed class McpCatalogEntry
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Url { get; set; } = "";
    public string Command { get; set; } = "";
    public List<string> Args { get; set; } = new();
    /// <summary>Header names the server wants (values are yours, typed on its card).</summary>
    public List<string> Headers { get; set; } = new();
    /// <summary>Environment variable names a stdio server needs.</summary>
    public List<string> Env { get; set; } = new();
    [JsonPropertyName("oauth")] public bool OAuth { get; set; }
    public string Setup { get; set; } = "";

    [JsonIgnore] public bool IsRemote => Url.Length > 0;
}

internal static class McpCatalog
{
    private sealed class File_ { public List<McpCatalogEntry> Servers { get; set; } = new(); }

    private static List<McpCatalogEntry>? entries;

    /// <summary>The catalog, read once from the app's data folder (an empty list if it's missing).</summary>
    public static IReadOnlyList<McpCatalogEntry> Entries => entries ??= Load(Path.Combine(Providers.DataDirectory, "mcp-catalog.json"));

    internal static List<McpCatalogEntry> Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return new();
            return JsonSerializer.Deserialize<File_>(File.ReadAllText(file), Settings.Json)?.Servers
                .Where(e => e.Name.Trim().Length > 0 && (Uri.TryCreate(e.Url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps || e.Url.Length == 0 && e.Command.Trim().Length > 0))
                .ToList() ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>A pre-filled server from an entry: off until you've set what it needs and switched it on. A stdio
    /// server's environment names are set with empty values in secrets.dat, for you to fill in.</summary>
    public static McpServerConfig ToConfig(McpCatalogEntry e, IEnumerable<McpServerConfig> existing)
    {
        var name = e.Name;
        for (int i = 2; existing.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)); i++) name = $"{e.Name} {i}";
        var config = new McpServerConfig { Name = name, Url = e.Url, Command = e.IsRemote ? "" : e.Command, Args = e.IsRemote ? new() : e.Args.ToList(), Enabled = false };
        if (!e.IsRemote && e.Env.Count > 0) config.SetEnv(e.Env.ToDictionary(n => n, _ => ""));
        return config;
    }
}

/// <summary>Per-server instructions, and the system prompt's part for the servers whose tools a request offers.</summary>
internal static class McpInstructions
{
    public static string For(Guid server, SettingsData s) => (s.WindowsMcpInstructions.GetValueOrDefault(server.ToString().ToUpperInvariant()) ?? "").Trim();

    /// <summary>"\n\nWhen you use the tools of “docs”: …" for each offered server that has instructions.</summary>
    public static string Addition(IEnumerable<McpTool> tools, SettingsData s)
    {
        var sb = new StringBuilder();
        foreach (var (id, server) in tools.Select(t => (t.ServerId, t.Server)).Distinct())
        {
            if (For(id, s) is { Length: > 0 } text) sb.Append($"\n\nWhen you use the tools of “{server}”: {text}");
        }
        return sb.ToString();
    }
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: instructions per MCP server (key: the server's id, upper-case), sent with its tools.</summary>
    public Dictionary<string, string> WindowsMcpInstructions { get => mcpInstructions; set => mcpInstructions = value ?? new(); }
    private Dictionary<string, string> mcpInstructions = new();
}

internal sealed partial class AiChat
{
    /// <summary>"Ask &lt;server&gt;": only this MCP server's tools are offered (null: every enabled server's).</summary>
    public Guid? OnlyServer { get; set; }

    /// <summary>The MCP tools a request offers: all of them, or only OnlyServer's.</summary>
    private List<McpTool> ScopeTools(List<McpTool> tools) => OnlyServer is { } only ? tools.Where(t => t.ServerId == only).ToList() : tools;
}
