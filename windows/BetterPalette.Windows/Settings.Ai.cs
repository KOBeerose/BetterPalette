// The AI settings beyond the provider (macos/Sources/Settings.swift, Palette.swift's AICommand, Skills.swift's
// AIAgent, MCP.swift's MCPServerConfig): AI commands on the selection, agents, MCP servers, skills, the profile
// and memory switch. Same keys and shapes as the Mac. Swift's synthesized decoders need every field of these
// records, so every field is always written; ids are upper-case UUIDs, as Swift writes them.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterPalette;

/// <summary>An AI command on selected text: the prompt gets the selection appended (or put where {selection} is).</summary>
public sealed class AiCommand
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>An SF Symbol name (the Mac draws it); Windows maps the defaults to Segoe glyphs (AiGlyphs).</summary>
    public string Symbol { get; set; } = "sparkles";
    public string Prompt { get; set; } = "";

    [JsonIgnore] public string Action => "aicmd:" + Id.ToString().ToUpperInvariant();

    /// <summary>The Mac's AICommand.defaults, word for word. New ids each time, as on the Mac.</summary>
    public static List<AiCommand> Defaults() => new()
    {
        new() { Name = "Fix Spelling and Grammar", Symbol = "checkmark.bubble", Prompt = "Fix the spelling and grammar of the text below. Keep its meaning, tone and formatting. Reply with the corrected text only." },
        new() { Name = "Improve Writing", Symbol = "wand.and.stars", Prompt = "Rewrite the text below to be clearer and more concise, keeping its meaning and tone. Reply with the rewritten text only." },
        new() { Name = "Make Shorter", Symbol = "arrow.down.right.and.arrow.up.left", Prompt = "Shorten the text below to about half its length, keeping the key points. Reply with the shorter text only." },
        new() { Name = "Make More Professional", Symbol = "briefcase", Prompt = "Rewrite the text below in a professional, friendly tone. Reply with the rewritten text only." },
        new() { Name = "Summarize", Symbol = "text.append", Prompt = "Summarize the text below in 3 short bullet points." },
        new() { Name = "Explain", Symbol = "questionmark.bubble", Prompt = "Explain the text below simply, in a few sentences." },
        new() { Name = "Translate to English", Symbol = "character.bubble", Prompt = "Translate the text below to English. Reply with the translation only." },
        new() { Name = "Translate to French", Symbol = "character.bubble", Prompt = "Translate the text below to French. Reply with the translation only." },
    };
}

/// <summary>A custom AI agent: its own instructions (and optionally model, skills, MCP tools), a root command of its own.</summary>
public sealed class AiAgent
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Symbol { get; set; } = "person.crop.circle.badge.sparkles";
    public string Instructions { get; set; } = "";
    /// <summary>Empty: the model from Settings → AI.</summary>
    public string Model { get; set; } = "";
    public bool UseSkills { get; set; } = true;
    [JsonPropertyName("useMCP")] public bool UseMcp { get; set; } = true;

    [JsonIgnore] public string Action => "agent:" + Id.ToString().ToUpperInvariant();
}

/// <summary>An MCP server over stdio (Claude Desktop's mcpServers entry). Environment values (often tokens) are in
/// secrets.dat under "mcp-env-&lt;ID&gt;", as on the Mac, never in settings.json.</summary>
public sealed class McpServerConfig
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public List<string> Args { get; set; } = new();
    public bool Enabled { get; set; } = true;

    [JsonIgnore] public string EnvKey => "mcp-env-" + Id.ToString().ToUpperInvariant();

    public Dictionary<string, string> Env()
    {
        var raw = SecretStore.Get(EnvKey);
        if (string.IsNullOrEmpty(raw)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public void SetEnv(IReadOnlyDictionary<string, string> env) =>
        SecretStore.Set(EnvKey, env.Count == 0 ? null : JsonSerializer.Serialize(env));

    /// <summary>Same server as configured (a changed one is restarted).</summary>
    public bool SameAs(McpServerConfig o) =>
        o.Id == Id && o.Name == Name && o.Command == Command && o.Enabled == Enabled && o.Args.SequenceEqual(Args);

    public McpServerConfig Copy() => new() { Id = Id, Name = Name, Command = Command, Args = Args.ToList(), Enabled = Enabled };
}

public sealed partial class SettingsData
{
    /// <summary>AI commands on selected text (root commands "aicmd:&lt;ID&gt;").</summary>
    public List<AiCommand> AiCommands { get; set; } = AiCommand.Defaults();
    /// <summary>Custom agents (root commands "agent:&lt;ID&gt;").</summary>
    public List<AiAgent> Agents { get; set; } = new();
    /// <summary>MCP servers whose tools Ask AI can call (Anthropic, OpenAI-compatible, Ollama).</summary>
    public List<McpServerConfig> McpServers { get; set; } = new();
    /// <summary>Ask before each tool call, except tools in McpAlwaysAllow ("server__tool").</summary>
    public bool McpConfirm { get; set; } = true;
    public List<string> McpAlwaysAllow { get; set; } = new();
    /// <summary>Folders scanned for SKILL.md files ("~" is %USERPROFILE%, so the Mac's defaults work here), and skills switched off.</summary>
    public List<string> SkillFolders { get; set; } = Skills.DefaultFolders.ToList();
    public List<string> DisabledSkills { get; set; } = new();
    /// <summary>"About you" for the AI, and whether it may remember facts you tell it (ai-memory.json).</summary>
    public string AiProfile { get; set; } = "";
    public bool AiMemory { get; set; }

    /// <summary>Whether root search needs rebuilding: AI commands and agents are root commands.</summary>
    internal static bool AiIndexChanged(SettingsData a, SettingsData b) =>
        JsonSerializer.Serialize(a.AiCommands, Settings.Json) != JsonSerializer.Serialize(b.AiCommands, Settings.Json)
        || JsonSerializer.Serialize(a.Agents, Settings.Json) != JsonSerializer.Serialize(b.Agents, Settings.Json);
}
