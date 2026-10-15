// Agents, more of Raycast's (ROADMAP 6.16; Windows first): which MCP tools an agent may call (all servers, or chosen
// servers with all or some of their tools: what ROADMAP 2.12 promised), and its reasoning effort (used when the chat
// hasn't picked one). Switching agent in the middle of a chat is in PaletteWindow.Agents.cs and ChatWindow.cs.
//
// Kept in `windowsAgentOptions` (by agent id) rather than on the agent, so the Mac rewriting `agents` can't drop them.
// The agent's "Can use MCP tools" switch still decides first; the scope narrows what that switch lets through.

namespace BetterPalette;

/// <summary>One agent's extra options (Windows first).</summary>
public sealed class AgentOptions
{
    /// <summary>Null: every enabled server's tools. Otherwise server id (upper-case) → its tools' names, or ["*"] for all
    /// of them (tools it adds later too). A server not listed is out.</summary>
    public Dictionary<string, List<string>>? McpScope { get; set; }
    /// <summary>"" (the chat's, else the provider's default) or one of AiTuning.Efforts.</summary>
    public string Reasoning { get; set; } = "";
    /// <summary>Built-in tools (AiLocalTools.cs: "clipboard", "files", "snippets", "quicklinks") offered in every chat with
    /// this agent, as if @-mentioned; null or empty: only when mentioned. The built-in agents' scope (BuiltInAgents.cs).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? BuiltInTools { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public bool IsDefault => McpScope == null && Reasoning.Length == 0 && BuiltInTools is not { Count: > 0 };
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: options per agent (key: the agent's id, upper-case). A missing one is all defaults.</summary>
    public Dictionary<string, AgentOptions> WindowsAgentOptions { get => agentOptions; set => agentOptions = value ?? new(); }
    private Dictionary<string, AgentOptions> agentOptions = new();
}

internal static class AgentSettings
{
    public const string AllTools = "*";

    public static string Key(Guid id) => id.ToString().ToUpperInvariant();

    public static AgentOptions For(AiAgent agent, SettingsData s) =>
        BuiltInAgents.OptionsFor(agent.Id) ?? s.WindowsAgentOptions.GetValueOrDefault(Key(agent.Id)) ?? new AgentOptions(); // a built-in's own (BuiltInAgents.cs)

    public static string Reasoning(AiAgent? agent, SettingsData s) => agent == null ? "" : AiTuning.Normalize(For(agent, s).Reasoning, AiTuning.Efforts);

    /// <summary>Changes one agent's options in `s` (an edit of a settings copy); all-default options are removed.</summary>
    public static void Edit(SettingsData s, Guid id, Action<AgentOptions> edit)
    {
        var key = Key(id);
        var o = s.WindowsAgentOptions.GetValueOrDefault(key) ?? new AgentOptions();
        edit(o);
        if (o.IsDefault) s.WindowsAgentOptions.Remove(key); else s.WindowsAgentOptions[key] = o;
    }

    /// <summary>Whether the agent may call this MCP tool: no scope allows all; else its server must be listed, with "*" or the tool's name.</summary>
    public static bool Allows(AgentOptions o, McpTool tool)
    {
        if (o.McpScope is not { } scope) return true;
        return scope.TryGetValue(Key(tool.ServerId), out var names) && (names.Contains(AllTools) || names.Contains(tool.Name, StringComparer.Ordinal));
    }

    /// <summary>"All MCP tools", "2 servers, 3 tools", "No MCP tools" (the Settings row and the chat's hint).</summary>
    public static string Describe(AgentOptions o)
    {
        if (o.McpScope is not { } scope) return "All MCP tools";
        if (scope.Count == 0 || scope.Values.All(v => v.Count == 0)) return "No MCP tools";
        int servers = scope.Count(p => p.Value.Count > 0), tools = scope.Values.Where(v => !v.Contains(AllTools)).Sum(v => v.Count);
        bool someAll = scope.Values.Any(v => v.Contains(AllTools));
        return $"{servers} server{(servers == 1 ? "" : "s")}" + (tools > 0 ? $", {tools} chosen tool{(tools == 1 ? "" : "s")}" : "") + (someAll && tools > 0 ? " (some with all tools)" : someAll ? ", all their tools" : "");
    }
}

internal sealed partial class AiChat
{
    /// <summary>The reasoning effort sent: the chat's own pick, else its agent's, else none.</summary>
    internal string EffectiveReasoning => Reasoning.Length > 0 ? Reasoning : AgentSettings.Reasoning(Agent, Settings.Data);

    /// <summary>The agent's MCP scope over the tools a request would offer.</summary>
    private List<McpTool> AgentScope(List<McpTool> tools)
    {
        if (Agent == null) return tools;
        var o = AgentSettings.For(Agent, Settings.Data);
        return o.McpScope == null ? tools : tools.Where(t => AgentSettings.Allows(o, t)).ToList();
    }
}
