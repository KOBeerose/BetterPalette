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
    /// <summary>Empty: the model from Settings → AI. Otherwise a model's name, or "model@Provider name" for one of the
    /// other providers (AiModels). Windows first: the Mac ignores the field until it ports ROADMAP 5.12.</summary>
    public string Model { get; set; } = "";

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

/// <summary>An MCP server: over stdio (Claude Desktop's mcpServers entry), or remote when Url is set (streamable HTTP,
/// or the older HTTP+SSE). Environment values and request headers (often tokens) are in secrets.dat under
/// "mcp-env-&lt;ID&gt;" and "mcp-headers-&lt;ID&gt;", never in settings.json.</summary>
public sealed class McpServerConfig
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public List<string> Args { get; set; } = new();
    public bool Enabled { get; set; } = true;
    /// <summary>A remote server's address (http or https); empty for a stdio server. Windows first (ROADMAP 5.7).</summary>
    public string Url { get; set; } = "";

    [JsonIgnore] public string EnvKey => "mcp-env-" + Id.ToString().ToUpperInvariant();
    [JsonIgnore] public string HeadersKey => "mcp-headers-" + Id.ToString().ToUpperInvariant();
    [JsonIgnore] public bool IsRemote => Url.Trim().Length > 0;
    /// <summary>What a managed allow-list is matched against: the URL, or the command and its arguments.</summary>
    [JsonIgnore] public string CommandLine => IsRemote ? Url.Trim() : string.Join(' ', new[] { Command.Trim() }.Concat(Args));

    public Dictionary<string, string> Env()
    {
        var raw = SecretStore.Get(EnvKey);
        if (string.IsNullOrEmpty(raw)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public void SetEnv(IReadOnlyDictionary<string, string> env) =>
        SecretStore.Set(EnvKey, env.Count == 0 ? null : JsonSerializer.Serialize(env));

    /// <summary>The headers sent with every request to a remote server (Authorization, an API key…).</summary>
    public Dictionary<string, string> Headers()
    {
        var raw = SecretStore.Get(HeadersKey);
        if (string.IsNullOrEmpty(raw)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public void SetHeaders(IReadOnlyDictionary<string, string> headers) =>
        SecretStore.Set(HeadersKey, headers.Count == 0 ? null : JsonSerializer.Serialize(headers));

    /// <summary>Same server as configured (a changed one is restarted).</summary>
    public bool SameAs(McpServerConfig o) =>
        o.Id == Id && o.Name == Name && o.Command == Command && o.Enabled == Enabled && o.Url == Url && o.Args.SequenceEqual(Args);

    public McpServerConfig Copy() => new() { Id = Id, Name = Name, Command = Command, Args = Args.ToList(), Enabled = Enabled, Url = Url };
}

/// <summary>One more AI provider beside the one in Settings → AI (ROADMAP 5.6): its own endpoint, models and key
/// (secrets.dat, "ai-api-key-&lt;ID&gt;"). A chat, command or agent picks one of its models as "model@Name".</summary>
public sealed class AiProviderConfig
{
    [JsonConverter(typeof(UpperGuidConverter))]
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>"ollama", "openai" (any OpenAI-compatible endpoint) or "anthropic".</summary>
    public string Provider { get; set; } = "openai";
    [JsonPropertyName("baseURL")] public string BaseUrl { get; set; } = "";
    public List<string> Models { get; set; } = new();

    [JsonIgnore] public string KeyName => "ai-api-key-" + Id.ToString().ToUpperInvariant();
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
    /// <summary>More models of the main provider for the model picker (Ctrl+M in a chat), beside its default.</summary>
    public List<string> AiModels { get; set; } = new();
    /// <summary>Other providers whose models the picker, AI commands and agents can use.</summary>
    [JsonPropertyName("aiProviders")] public List<AiProviderConfig> ExtraProviders { get; set; } = new();
    /// <summary>Keep Ask AI conversations in %LOCALAPPDATA%\BetterPalette\ai-chats (ChatStore), for the chat list.</summary>
    public bool AiChatHistory { get; set; } = true;
    /// <summary>The Translator's target languages, the current one first (codes: "fr"). Empty: your language, then a few common ones.</summary>
    public List<string> TranslatorLanguages { get; set; } = new();

    /// <summary>Whether root search needs rebuilding: AI commands and agents are root commands.</summary>
    internal static bool AiIndexChanged(SettingsData a, SettingsData b) =>
        JsonSerializer.Serialize(a.AiCommands, Settings.Json) != JsonSerializer.Serialize(b.AiCommands, Settings.Json)
        || JsonSerializer.Serialize(a.Agents, Settings.Json) != JsonSerializer.Serialize(b.Agents, Settings.Json)
        || a.ShowBuiltInAgents != b.ShowBuiltInAgents || AiProviders.IsOn(a) != AiProviders.IsOn(b) // the built-in agents (BuiltInAgents.cs)
        || JsonSerializer.Serialize(a.McpServers, Settings.Json) != JsonSerializer.Serialize(b.McpServers, Settings.Json) // "Ask <server>" (McpExtras.cs)
        || JsonSerializer.Serialize(a.WindowsAiProjects.Select(p => p.Name), Settings.Json) != JsonSerializer.Serialize(b.WindowsAiProjects.Select(p => p.Name), Settings.Json); // projects' commands (PaletteWindow.Projects.cs)
}
