// Built-in agents (ROADMAP 6.16, Raycast's preset agents; Windows first): Writer, Coder and Researcher, each with its
// instructions and a tool scope (which built-in tools it's always offered, whether it may use skills and MCP tools,
// and its reasoning effort). They're listed with your own agents (root search, Ctrl+G in a chat, the chat window's
// agent box) while AI is set up and `windowsBuiltInAgents` is on (the default), and live in code only: nothing is
// written to settings.json, so the Mac's `agents` never sees them.
//
// They can't be edited in place. Settings → AI → Built-in agents → Edit a Copy adds an ordinary agent of yours with the
// same name, instructions, model and options (a new id; options in windowsAgentOptions), and from then on your copy is
// listed instead: a built-in is hidden whenever one of your agents has its name. Nothing here ever changes, replaces
// or removes an agent of yours.

namespace BetterPalette;

internal static class BuiltInAgents
{
    private sealed record Preset(AiAgent Agent, AgentOptions Options);

    private static readonly Preset[] presets =
    {
        new(new AiAgent
        {
            Id = new Guid("B3E0C1A2-6F1E-4C38-9C3B-1D2A0C1B0101"), Name = "Writer", Symbol = "pencil", UseSkills = true, UseMcp = false,
            Instructions = "You help me write: drafts, rewrites, emails and messages. Match my tone, use plain words and short sentences, cut filler, and keep my formatting. When I give you a text, give back the improved text first, then at most two short notes on what you changed. Ask one question when what I want is unclear.",
        }, new AgentOptions { McpScope = new(), BuiltInTools = new() { AiLocalTools.Snippets, AiLocalTools.Clipboard } }),
        new(new AiAgent
        {
            Id = new Guid("B3E0C1A2-6F1E-4C38-9C3B-1D2A0C1B0102"), Name = "Coder", Symbol = "chevron.left.forwardslash.chevron.right", UseSkills = true, UseMcp = true,
            Instructions = "You are a senior software engineer. Answer with working code first, in fenced blocks with the language named, then a short explanation. Prefer the standard library and the project's existing style; point out bugs, edge cases and security problems you notice. Say so when you're unsure instead of guessing an API.",
        }, new AgentOptions { Reasoning = "medium", BuiltInTools = new() { AiLocalTools.Files, AiLocalTools.Clipboard } }),
        new(new AiAgent
        {
            Id = new Guid("B3E0C1A2-6F1E-4C38-9C3B-1D2A0C1B0103"), Name = "Researcher", Symbol = "magnifyingglass", UseSkills = true, UseMcp = true,
            Instructions = "You research questions carefully. Break the question down, use the tools you have to look things up, and separate what you found from what you infer. Cite where each fact came from (a tool, a file, a link), give the answer first and the details after, and say plainly what you couldn't find.",
        }, new AgentOptions { Reasoning = "high", BuiltInTools = new() { AiLocalTools.Files, AiLocalTools.Quicklinks, AiLocalTools.Clipboard } }),
    };

    /// <summary>Every preset (for Settings), whether shown or not.</summary>
    public static IEnumerable<AiAgent> Presets => presets.Select(p => p.Agent);

    public static bool IsBuiltIn(Guid id) => presets.Any(p => p.Agent.Id == id);

    /// <summary>A preset's own options (scope, reasoning, built-in tools), or null for an agent of yours.</summary>
    public static AgentOptions? OptionsFor(Guid id) => presets.FirstOrDefault(p => p.Agent.Id == id)?.Options;

    /// <summary>The one of yours that a preset gives way to: same name, ignoring case.</summary>
    public static AiAgent? CopyOf(AiAgent preset, SettingsData s) =>
        s.Agents.FirstOrDefault(a => a.Name.Trim().Equals(preset.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The presets listed with your agents: AI set up, the switch on, none of yours with the same name.</summary>
    public static IEnumerable<AiAgent> Shown(SettingsData s) =>
        s.ShowBuiltInAgents && AiProviders.IsOn(s) ? Presets.Where(p => CopyOf(p, s) == null) : Enumerable.Empty<AiAgent>();

    /// <summary>Adds an editable copy of `preset` to `s` (a settings copy being edited): a new agent of yours with its
    /// name (numbered if taken), instructions and options. Returns it.</summary>
    public static AiAgent AddCopy(SettingsData s, Guid presetId)
    {
        var p = presets.First(x => x.Agent.Id == presetId);
        var name = p.Agent.Name;
        for (int n = 2; s.Agents.Any(a => a.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)); n++) name = $"{p.Agent.Name} {n}";
        var copy = new AiAgent { Name = name, Symbol = p.Agent.Symbol, Instructions = p.Agent.Instructions, Model = p.Agent.Model, UseSkills = p.Agent.UseSkills, UseMcp = p.Agent.UseMcp };
        s.Agents.Add(copy);
        AgentSettings.Edit(s, copy.Id, o =>
        {
            o.McpScope = p.Options.McpScope?.ToDictionary(e => e.Key, e => e.Value.ToList());
            o.Reasoning = p.Options.Reasoning;
            o.BuiltInTools = p.Options.BuiltInTools?.ToList();
        });
        return copy;
    }
}

/// <summary>Your agents and the built-in ones shown with them, for every place that lists or finds agents.</summary>
internal static class AiAgents
{
    public static IEnumerable<AiAgent> All(SettingsData s) => s.Agents.Concat(BuiltInAgents.Shown(s));

    /// <summary>By id (a saved chat's "agent"): yours, else a built-in one, even if it's hidden now (the chat goes on with it).</summary>
    public static AiAgent? Find(SettingsData s, string id) =>
        s.Agents.FirstOrDefault(a => a.Id.ToString().ToUpperInvariant() == id) ?? BuiltInAgents.Presets.FirstOrDefault(a => a.Id.ToString().ToUpperInvariant() == id);
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: list the built-in agents (Writer, Coder, Researcher) with yours. On by default.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("windowsBuiltInAgents")]
    public bool ShowBuiltInAgents { get; set; } = true;
}
