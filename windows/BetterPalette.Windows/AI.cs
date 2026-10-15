// Ask AI: bring your own provider (port of macos/Sources/AI.swift). Off until set up in Settings → AI.
// Ollama runs locally (nothing leaves the PC); OpenAI-compatible and Anthropic send the chat to that
// provider, and only when you ask. The API key is in secrets.dat, sealed with DPAPI, never in settings.json.
//
// The wire formats are the Mac's exactly: request() and parse(line:) for a streamed chat (Ollama NDJSON on
// /api/chat, OpenAI-compatible SSE on /chat/completions, Anthropic SSE on /v1/messages), ChatMessage.wire for
// screenshots (image parts), and toolRequest()/parseToolTurn() for the non-streamed tool loop: MCP tools
// (Mcp.cs), the load_skill tool (Skills) and the remember tool (AiMemory). Agents add their instructions and model.

using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BetterPalette.Native;

namespace BetterPalette;

internal static class AiProviders
{
    /// <summary>The providers Windows has, in the settings' order ("apple" is Mac-only and counts as off).</summary>
    public static readonly string[] All = { "none", "ollama", "openai", "anthropic", AiCli.Claude, AiCli.Codex };

    public static string Normalize(string? provider) => provider is "ollama" or "openai" or "anthropic" || AiCli.IsCli(provider) ? provider! : "none";

    public static bool IsOn(SettingsData s) => Normalize(s.AiProvider) != "none";

    public static string Label(string provider) => Normalize(provider) switch
    {
        "ollama" => "Ollama (local)",
        "openai" => "OpenAI-compatible",
        "anthropic" => "Anthropic",
        AiCli.Claude or AiCli.Codex => AiCli.Label(provider), // AI.Cli.cs: your own subscription
        _ => "Off",
    };

    public static string DefaultBaseUrl(string provider) => Normalize(provider) switch
    {
        "ollama" => "http://localhost:11434",
        "openai" => "https://api.openai.com/v1",
        "anthropic" => "https://api.anthropic.com",
        _ => "",
    };

    /// <summary>The Mac's defaults (AIProvider.defaultModel).</summary>
    public static string DefaultModel(string provider) => Normalize(provider) switch
    {
        "ollama" => "llama3.2",
        "openai" => "gpt-4o-mini",
        "anthropic" => "claude-sonnet-5-5",
        AiCli.Claude or AiCli.Codex => AiCli.DefaultModel,
        _ => "",
    };

    public static bool NeedsKey(string provider) => Normalize(provider) is "openai" or "anthropic";
}

/// <summary>Small secrets (the AI key, MCP environments) in %LOCALAPPDATA%\BetterPalette\secrets.dat: one JSON object
/// sealed with DPAPI for the current Windows user, with this app's own entropy. Mirrors the Mac's SecretStore
/// (secrets.json, owner-only). Never backed up, never in settings.json.</summary>
internal static class SecretStore
{
    private static readonly byte[] Entropy = "BetterPalette.secrets.v1"u8.ToArray();
    private static readonly object Gate = new();
    private static string FilePath => Path.Combine(Settings.LocalDirectory, "secrets.dat");

    private static Dictionary<string, string> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var plain = Dpapi.Unprotect(File.ReadAllBytes(FilePath), Entropy);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception)
        {
            return new(); // another account's or PC's file: as if empty (saving replaces it)
        }
    }

    public static string? Get(string name) { lock (Gate) return Load().GetValueOrDefault(name); }

    public static bool Has(string name) => !string.IsNullOrEmpty(Get(name));

    /// <summary>Every stored value, for Diagnostics to take out of its bundle (never shown or written anywhere).</summary>
    internal static IReadOnlyCollection<string> AllValues() { lock (Gate) return Load().Values.Where(v => v.Length > 0).ToList(); }

    /// <summary>Sets (or, with null or "", removes) one secret.</summary>
    public static void Set(string name, string? value)
    {
        lock (Gate)
        {
            var all = Load();
            if (string.IsNullOrEmpty(value) ? !all.Remove(name) : all.GetValueOrDefault(name) == value) return; // unchanged
            if (!string.IsNullOrEmpty(value)) all[name] = value;
            Directory.CreateDirectory(Settings.LocalDirectory);
            var tmp = FilePath + ".tmp";
            File.WriteAllBytes(tmp, Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(all), Entropy));
            File.Move(tmp, FilePath, overwrite: true);
        }
    }
}

internal sealed class ChatMessage
{
    public ChatMessage(string role, string content, IReadOnlyList<byte[]>? images = null)
    {
        Role = role;
        Content = content;
        Images = images ?? Array.Empty<byte[]>();
    }

    public string Role { get; }
    public string Content { get; set; }
    /// <summary>PNGs sent with this message (screen awareness); base64 on the wire.</summary>
    public IReadOnlyList<byte[]> Images { get; }
    /// <summary>Screenshots this message had before the chat was saved and reopened (they aren't kept on disk).</summary>
    public int MissingImages { get; init; }
    /// <summary>Context sent with this question (clipboard, files, the window's text, the page: AiContext.cs). Text goes
    /// on the wire before the question; pictures are already in Images. Only the names are saved.</summary>
    public IReadOnlyList<AiContextChip> Chips { get; init; } = Array.Empty<AiContextChip>();
    /// <summary>The names of context a reopened chat had (its text isn't kept).</summary>
    public IReadOnlyList<string> MissingContext { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ContextLabels => Chips.Count == 0 ? MissingContext : Chips.Select(c => c.Label).ToList();

    /// <summary>The Mac's ChatMessage.wire: this message in a provider's format, images included.</summary>
    public JsonObject Wire(string provider)
    {
        var text = AiContextChip.WireText(Chips, Content);
        if (Images.Count == 0) return new JsonObject { ["role"] = Role, ["content"] = text };
        var b64 = Images.Select(i => (Data: Convert.ToBase64String(i), Type: AiContextChip.MediaType(i))).ToList();
        switch (AiProviders.Normalize(provider))
        {
            case "anthropic":
                var parts = new JsonArray();
                foreach (var (data, type) in b64)
                    parts.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = type, ["data"] = data } });
                parts.Add(new JsonObject { ["type"] = "text", ["text"] = text });
                return new JsonObject { ["role"] = Role, ["content"] = parts };
            case "openai":
                var content = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = text } };
                foreach (var (data, type) in b64)
                    content.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:{type};base64," + data } });
                return new JsonObject { ["role"] = Role, ["content"] = content };
            default: // Ollama: an `images` array on the message
                return new JsonObject { ["role"] = Role, ["content"] = text, ["images"] = new JsonArray(b64.Select(d => (JsonNode)JsonValue.Create(d.Data)!).ToArray()) };
        }
    }
}

/// <summary>One conversation. In the app all state is touched on the UI thread only: the network and tool waits are
/// awaited (like the Mac's @MainActor task), so streamed chunks and tool results land back on the UI thread in order.
/// The self-test drives a chat from a worker thread instead, one chat per thread.</summary>
internal sealed partial class AiChat
{
    public const string KeyName = "ai-api-key"; // the Mac's SecretStore name

    private static HttpClient? http;
    internal static HttpClient Http => http ??= new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(180), // the Mac's timeoutInterval for tool requests (120 for a stream's headers)
    };

    private CancellationTokenSource? cts;
    private Action<bool, bool>? approvalWait;

    public List<ChatMessage> Messages { get; } = new();
    public bool IsStreaming => cts != null;
    public string System { get; set; } = "You are the assistant inside BetterPalette, a keyboard launcher. Answer concisely; use Markdown sparingly.";
    /// <summary>The custom agent this chat runs as (its instructions, model, skills and tools), or null for plain Ask AI.</summary>
    public AiAgent? Agent { get; set; }
    /// <summary>A streamed answer and nothing else: no MCP tools, skills, memory or profile (AI.ask from an extension).</summary>
    public bool Plain { get; set; }
    /// <summary>Screenshots waiting to go with the next question ("Ask AI About Screen…").</summary>
    public List<byte[]> Attachments { get; } = new();

    /// <summary>A tool call waiting for your OK (shown in the chat; ↵ allow · Ctrl+↵ always · Esc deny).</summary>
    public sealed record Approval(string Title, string Detail);
    public Approval? PendingApproval { get; private set; }

    public string LastAnswer => Messages.LastOrDefault(m => m.Role == "assistant")?.Content ?? "";

    /// <summary>For --snapshot: the approval prompt as it shows while a tool call waits.</summary>
    internal void ShowApprovalForSnapshot(string title, string detail) => PendingApproval = new Approval(title, detail);

    public void AnswerApproval(bool allowed, bool always = false)
    {
        var resolve = approvalWait;
        if (resolve == null) return;
        approvalWait = null;
        PendingApproval = null;
        resolve(allowed, always);
    }

    public void Reset()
    {
        AnswerApproval(false);
        PendingApproval = null;
        cts?.Cancel();
        cts = null;
        Messages.Clear();
        Model = "";
        Creativity = Reasoning = ""; // AI.Tuning.cs
        OnlyServer = null; // McpExtras.cs
        Project = null; // AiProjects.cs
        Saved = null;
    }

    private readonly record struct Endpoint(string Provider, string BaseUrl, string Model, string Key, string? Blocked = null);

    /// <summary>Where a request goes. The model is this chat's (the picker), else the agent's, else the one in Settings;
    /// "model@Name" picks one of the other providers (AI.Models.cs). A managed policy (Managed.cs) wins over all of
    /// them: its endpoint and model, no other provider when it pins one, and no request to a blocked provider.</summary>
    private Endpoint Resolve(SettingsData s)
    {
        var policy = ManagedPolicy.Current;
        var reference = ModelReference; // the chat's, its agent's, else its feature's default (AI.Tuning.cs)
        var (extra, chosen) = AiModels.Parse(reference, s);
        // The organization's endpoint only, or one of the providers it supplies (Managed.cs: AIProviders).
        bool orgProvider = extra != null && policy.IsManagedProvider(extra.Id);
        if (extra != null && !orgProvider && (policy.LocksAiProvider || policy.LocksAiBaseUrl)) (extra, chosen) = (null, "");
        var provider = AiProviders.Normalize(extra != null ? extra.Provider : s.AiProvider);
        if (chosen.Length == 0) chosen = extra != null ? extra.Models.FirstOrDefault(m => m.Trim().Length > 0)?.Trim() ?? "" : s.AiModel.Trim();
        var (baseUrl, model) = orgProvider ? (extra!.BaseUrl.Trim(), chosen) : policy.AiEndpoint((extra != null ? extra.BaseUrl : s.AiBaseUrl).Trim(), chosen);
        return new Endpoint(provider,
            baseUrl.Length > 0 ? baseUrl : AiProviders.DefaultBaseUrl(provider),
            model.Length > 0 ? model : AiProviders.DefaultModel(provider),
            AiProviders.NeedsKey(provider) ? policy.KeyFor(extra) ?? SecretStore.Get(extra != null ? extra.KeyName : KeyName) ?? "" : "",
            provider == "none" ? null : policy.AiEnabled == false || !orgProvider ? policy.AiBlockReason(provider) : null);
    }

    /// <summary>Sends `prompt` (with any attachments) and answers it: a stream, or the tool loop when there are MCP
    /// servers, skills or memory. `update` runs for chunks (at most ~30 times a second), for tool steps, when a tool
    /// call waits for approval, and once at the end. The task is for the self-test; the app doesn't wait on it.</summary>
    public Task Send(string prompt, Action update)
    {
        var s = Settings.Data;
        var e = Resolve(s);
        if (e.Provider == "none") return Task.CompletedTask;
        AnswerApproval(false);
        cts?.Cancel();
        var chips = Chips.ToList(); // context shown as chips (AiContext.cs): its pictures go with the screenshots
        Messages.Add(new ChatMessage("user", prompt, Attachments.Concat(chips.Where(c => c.Image != null).Select(c => c.Image!)).ToList()) { Chips = chips });
        Attachments.Clear();
        Chips.Clear();
        var answer = new ChatMessage("assistant", "");
        Messages.Add(answer);
        var history = Messages.Take(Messages.Count - 1).ToList();
        if (e.Blocked is { } blocked) { answer.Content = "⚠ " + blocked; update(); return Task.CompletedTask; }
        var system = System;
        if (Agent is { Instructions.Length: > 0 } agent) system += $"\n\nYou are {agent.Name}. " + agent.Instructions;
        if (!Plain) system += AiMemory.SystemAddition(s);
        bool useMcp = !Plain && (Agent?.UseMcp ?? true) && McpHub.Runnable(s).Count > 0
                      && !(Agent != null && AgentSettings.For(Agent, s).McpScope is { Count: 0 }); // an agent scoped to no server starts none
        var skills = !Plain && (Agent?.UseSkills ?? true) ? Skills.Enabled(s) : new List<Skill>();
        var mine = cts = new CancellationTokenSource();
        // A project's instructions, memory and AGENTS.md / CLAUDE.md: files, so read on a worker thread (AiProjects.cs).
        var project = !Plain && Project is { } p ? Task.Run(() => AiProjects.SystemAddition(p)) : null;
        if (AiCli.IsCli(e.Provider)) return project == null ? RunCli(e.Provider, e.Model, system, history, answer, mine, update) : RunCliInProject(project, e.Provider, e.Model, system, history, answer, mine, update); // AI.Cli.cs
        return Run(e, system, history, useMcp, skills, !Plain && s.AiMemory, answer, mine, update, project);
    }

    private async Task RunCliInProject(Task<string> project, string provider, string model, string system, List<ChatMessage> history, ChatMessage answer, CancellationTokenSource mine, Action update) =>
        await RunCli(provider, model, system + await project, history, answer, mine, update);

    private async Task Run(Endpoint e, string system, List<ChatMessage> history, bool useMcp, List<Skill> skills, bool memory,
        ChatMessage answer, CancellationTokenSource mine, Action update, Task<string>? project = null)
    {
        var token = mine.Token;
        try
        {
            if (project != null) system += await project;
            // Tools: a non-streamed tool loop; without any, the usual stream.
            var tools = useMcp ? AgentScope(ScopeTools(await McpHub.Shared.ToolsAsync())) : new List<McpTool>(); // "Ask <server>": its tools only (McpExtras.cs); the agent's scope (AgentExtras.cs)
            if (!Plain) tools.AddRange(AiLocalTools.For(history, Settings.Data, Agent)); // @clipboard, @files, @snippets, @quicklinks, the agent's (AiLocalTools.cs)
            if (!Plain) tools.AddRange(Extensions.ExtensionTools.For(history, Settings.Data)); // an allowed extension's tools, when @-mentioned (ExtensionTools.cs)
            if (skills.Count > 0) tools.Add(Skills.Tool(skills));
            if (memory) tools.Add(AiMemory.Tool);
            if (tools.Count > 0) await ToolLoop(e, tools, system, history, answer, token, update);
            else await Stream(e, system, history, answer, token, update);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // New chat, or a newer question: this answer stops here.
        }
        catch (Exception ex)
        {
            // Network, HTTP status, timeout, bad URL, a server that died: shown in the chat rather than lost.
            answer.Content += (answer.Content.Length > 0 ? "\n\n" : "") + "⚠ " + ex.Message;
        }
        finally
        {
            if (cts == mine) cts = null;
            mine.Dispose();
        }
        update();
    }

    private async Task Stream(Endpoint e, string system, List<ChatMessage> history, ChatMessage answer, CancellationToken token, Action update)
    {
        long last = 0;
        var (url, headers, body) = Request(e.Provider, e.BaseUrl, e.Model, system, history, e.Key);
        Tune(body, e.Provider, e.Model); // creativity and reasoning effort (AI.Tuning.cs)
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(120)); // until the headers arrive (the Mac's timeoutInterval)
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        timeout.CancelAfter(Timeout.InfiniteTimeSpan);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(token);
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
        }
        using var stream = await response.Content.ReadAsStreamAsync(token);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (Parse(line, e.Provider) is not { Length: > 0 } chunk) continue;
            answer.Content += chunk;
            if (Environment.TickCount64 - last > 33) { last = Environment.TickCount64; update(); }
        }
    }

    // ---- The tool loop (the Mac's runToolLoop) ------------------------------------------------------

    public sealed record ToolCall(string Id, string Name, JsonObject Arguments);
    public sealed record ToolTurn(string Text, List<ToolCall> Calls, JsonObject AssistantMessage);

    private async Task ToolLoop(Endpoint e, List<McpTool> tools, string system, List<ChatMessage> history, ChatMessage answer, CancellationToken token, Action update)
    {
        var wire = new JsonArray(history.Select(m => (JsonNode)m.Wire(e.Provider)).ToArray());
        var byName = new Dictionary<string, McpTool>();
        foreach (var t in tools) byName.TryAdd(t.Qualified, t);
        var toolSystem = system + " You can call tools from the user's MCP servers when they help; say briefly what you found."
            + McpInstructions.Addition(tools, Settings.Data); // per-server instructions (McpExtras.cs)
        for (int round = 0; round < 8; round++)
        {
            token.ThrowIfCancellationRequested();
            var request = ToolRequest(e.Provider, e.BaseUrl, e.Model, toolSystem, wire, tools, e.Key);
            Tune(request.Body, e.Provider, e.Model); // creativity and reasoning effort (AI.Tuning.cs)
            var json = await PostJson(request, token);
            var turn = ParseToolTurn(json, e.Provider) ?? throw new InvalidDataException($"Unexpected response from {AiProviders.Label(e.Provider)}");
            if (turn.Text.Length > 0) { answer.Content += turn.Text; update(); }
            if (turn.Calls.Count == 0) return;
            wire.Add(turn.AssistantMessage);
            var anthropicResults = new JsonArray();
            foreach (var call in turn.Calls)
            {
                string text = $"Unknown tool {call.Name}";
                bool isError = true;
                if (byName.TryGetValue(call.Name, out var tool) && tool.ServerId == Skills.ToolServerId)
                {
                    // Reading a skill file needs no approval.
                    var name = call.Arguments["name"]?.GetValueKind() == JsonValueKind.String ? call.Arguments["name"]!.GetValue<string>() : "";
                    text = Skills.Load(name);
                    isError = text.StartsWith("No skill named", StringComparison.Ordinal);
                    answer.Content += $"\n\n📘 Using skill {name}\n\n";
                    update();
                }
                else if (tool != null && tool.ServerId == AiMemory.ToolServerId)
                {
                    var fact = call.Arguments["fact"]?.GetValueKind() == JsonValueKind.String ? call.Arguments["fact"]!.GetValue<string>() : "";
                    if (Project is { } inProject) ProjectMemory.Append(inProject.Id, fact); else AiMemory.Shared.Add(fact); // a project's chat: its memory
                    text = "Saved.";
                    isError = false;
                    answer.Content += Project is { } remembered ? $"\n\n🧠 Remembered for {remembered.Name}: {fact}\n\n" : $"\n\n🧠 Remembered: {fact}\n\n";
                    update();
                }
                else if (tool != null)
                {
                    var args = SortedJson(call.Arguments);
                    answer.Content += $"\n\n🔧 {tool.Server} · {tool.Name}";
                    update();
                    var live = Settings.Data;
                    bool allowed = !live.McpConfirm || live.McpAlwaysAllow.Contains(tool.Qualified)
                        || await Approve($"{tool.Server} · {tool.Name}", args.Length > 400 ? args[..400] : args, tool.Qualified, update);
                    token.ThrowIfCancellationRequested();
                    if (!allowed)
                    {
                        text = "The user declined this tool call.";
                        answer.Content += " — declined";
                    }
                    else
                    {
                        try
                        {
                            (text, isError) = AiLocalTools.Owns(tool) ? await AiLocalTools.CallAsync(tool, call.Arguments)
                                : Extensions.ExtensionTools.Owns(tool) ? await Extensions.ExtensionTools.CallAsync(tool, call.Arguments) // in the extension's sandboxed host
                                : await McpHub.Shared.CallAsync(tool, call.Arguments);
                            answer.Content += isError ? " — returned an error" : " ✓";
                        }
                        catch (Exception ex) when (ex is McpException or IOException or InvalidOperationException or TimeoutException)
                        {
                            text = ex.Message;
                            answer.Content += $" — failed: {text}";
                        }
                    }
                    answer.Content += "\n\n";
                    update();
                }
                switch (e.Provider)
                {
                    case "anthropic": anthropicResults.Add(new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = call.Id, ["content"] = text, ["is_error"] = isError }); break;
                    case "openai": wire.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = call.Id, ["content"] = text }); break;
                    default: wire.Add(new JsonObject { ["role"] = "tool", ["content"] = text, ["tool_name"] = call.Name }); break;
                }
            }
            if (e.Provider == "anthropic") wire.Add(new JsonObject { ["role"] = "user", ["content"] = anthropicResults });
        }
        answer.Content += "\n\n⚠ Stopped after 8 rounds of tool calls.";
    }

    /// <summary>Waits for ↵ (allow), Ctrl+↵ (always allow this tool) or Esc (deny), as on the Mac.</summary>
    private Task<bool> Approve(string title, string detail, string key, Action update)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        approvalWait = (allowed, always) =>
        {
            if (allowed && always && !Settings.Data.McpAlwaysAllow.Contains(key))
            {
                var next = Settings.Data.Clone();
                next.McpAlwaysAllow.Add(key);
                Settings.Update(next);
            }
            done.TrySetResult(allowed);
        };
        PendingApproval = new Approval(title, detail);
        update();
        return done.Task;
    }

    /// <summary>Tool arguments as the Mac shows them (JSONSerialization .sortedKeys).</summary>
    internal static string SortedJson(JsonObject o)
    {
        static JsonNode? Sort(JsonNode? n) => n switch
        {
            JsonObject obj => new JsonObject(obj.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))),
            JsonArray arr => new JsonArray(arr.Select(Sort).ToArray()),
            null => null,
            _ => n.DeepClone(),
        };
        return Sort(o)!.ToJsonString(new JsonSerializerOptions { Encoder = global::System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    private static async Task<JsonObject> PostJson((Uri Url, List<(string Name, string Value)> Headers, JsonObject Body) r, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, r.Url) { Content = new StringContent(r.Body.ToJsonString(), Encoding.UTF8, "application/json") };
        foreach (var (name, value) in r.Headers) request.Headers.TryAddWithoutValidation(name, value);
        using var response = await Http.SendAsync(request, token);
        var text = await response.Content.ReadAsStringAsync(token);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)response.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
        try { return JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("Unexpected response"); }
        catch (JsonException) { throw new InvalidDataException("Unexpected response"); }
    }

    /// <summary>One question, one answer, no history, no tools (the translation card and other quick helpers).</summary>
    public static async Task<string> Quick(string prompt, string system = "You are a precise assistant. Follow the instruction exactly.", CancellationToken token = default, string feature = AiFeatures.QuickAi)
    {
        var s = Settings.Data;
        var e = new AiChat { FeatureModel = AiFeatures.ModelFor(feature, s) }.Resolve(s); // the feature's default model (AI.Tuning.cs)
        if (e.Provider == "none") throw new InvalidOperationException("AI is off");
        if (e.Blocked is { } blocked) throw new InvalidOperationException(blocked);
        if (AiCli.IsCli(e.Provider)) return await QuickCli(e.Provider, e.Model, prompt, system, token); // AI.Cli.cs
        var wire = new JsonArray { new JsonObject { ["role"] = "user", ["content"] = prompt } };
        var json = await PostJson(ToolRequest(e.Provider, e.BaseUrl, e.Model, system, wire, Array.Empty<McpTool>(), e.Key), token);
        var turn = ParseToolTurn(json, e.Provider) ?? throw new InvalidDataException("Unexpected response");
        return turn.Text.Trim();
    }

    /// <summary>The Mac's toolRequest(): a non-streamed request with tools (none for Quick).</summary>
    public static (Uri Url, List<(string Name, string Value)> Headers, JsonObject Body) ToolRequest(string provider, string baseUrl, string model, string system,
        JsonArray wire, IReadOnlyList<McpTool> tools, string apiKey)
    {
        var trimmed = baseUrl.EndsWith('/') ? baseUrl[..^1] : baseUrl;
        static string Describe(McpTool t) => t.Description.Length > 1024 ? t.Description[..1024] : t.Description;
        JsonArray Functions() => new(tools.Select(t => (JsonNode)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = t.Qualified, ["description"] = Describe(t), ["parameters"] = t.Schema.DeepClone() },
        }).ToArray());
        JsonArray WithSystem()
        {
            var all = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
            foreach (var m in wire) all.Add(m?.DeepClone());
            return all;
        }
        var headers = new List<(string, string)>();
        string path;
        JsonObject body;
        switch (AiProviders.Normalize(provider))
        {
            case "anthropic":
                path = "/v1/messages";
                body = new JsonObject { ["model"] = model, ["max_tokens"] = 4096, ["system"] = system, ["messages"] = wire.DeepClone() };
                if (tools.Count > 0)
                {
                    body["tools"] = new JsonArray(tools.Select(t => (JsonNode)new JsonObject { ["name"] = t.Qualified, ["description"] = Describe(t), ["input_schema"] = t.Schema.DeepClone() }).ToArray());
                }
                headers.Add(("x-api-key", apiKey));
                headers.Add(("anthropic-version", "2023-06-01"));
                break;
            case "openai":
                path = "/chat/completions";
                body = new JsonObject { ["model"] = model, ["messages"] = WithSystem() };
                if (tools.Count > 0) body["tools"] = Functions();
                headers.Add(("Authorization", "Bearer " + apiKey));
                break;
            case "ollama":
                path = "/api/chat";
                body = new JsonObject { ["model"] = model, ["stream"] = false, ["messages"] = WithSystem() };
                if (tools.Count > 0) body["tools"] = Functions();
                break;
            default:
                throw new InvalidOperationException("Tools need Anthropic, an OpenAI-compatible provider or Ollama");
        }
        return (CheckedUrl(trimmed + path, baseUrl), headers, body);
    }

    /// <summary>The Mac's parseToolTurn(): a non-streamed reply → its text, tool calls, and the assistant message to send back verbatim.</summary>
    public static ToolTurn? ParseToolTurn(JsonObject json, string provider)
    {
        static JsonObject Object(JsonNode? v)
        {
            if (v is JsonObject o) return (JsonObject)o.DeepClone();
            if (v is JsonValue s && s.TryGetValue<string>(out var text))
            {
                try { if (JsonNode.Parse(text) is JsonObject parsed) return parsed; } catch (JsonException) { }
            }
            return new JsonObject();
        }
        static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        switch (AiProviders.Normalize(provider))
        {
            case "anthropic":
            {
                if (json["content"] is not JsonArray content) return null;
                var text = string.Concat(content.OfType<JsonObject>().Where(b => Str(b["type"]) == "text").Select(b => Str(b["text"]) ?? ""));
                var calls = content.OfType<JsonObject>().Where(b => Str(b["type"]) == "tool_use")
                    .Select(b => Str(b["id"]) is { } id && Str(b["name"]) is { } name ? new ToolCall(id, name, Object(b["input"])) : null)
                    .OfType<ToolCall>().ToList();
                return new ToolTurn(text, calls, new JsonObject { ["role"] = "assistant", ["content"] = content.DeepClone() });
            }
            case "openai" or "ollama":
            {
                var message = provider == "openai" ? (json["choices"] as JsonArray)?.FirstOrDefault()?["message"] as JsonObject : json["message"] as JsonObject;
                if (message == null) return null;
                var calls = (message["tool_calls"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                    .Select(c => c["function"] is JsonObject f && Str(f["name"]) is { } name ? new ToolCall(Str(c["id"]) ?? Guid.NewGuid().ToString().ToUpperInvariant(), name, Object(f["arguments"])) : null)
                    .OfType<ToolCall>().ToList();
                var text = Str(message["content"]) ?? "";
                var echo = new JsonObject { ["role"] = "assistant", ["content"] = text };
                if (message["tool_calls"] is { } raw) echo["tool_calls"] = raw.DeepClone();
                return new ToolTurn(text, calls, echo);
            }
            default:
                return null;
        }
    }

    // ---- Wire formats for a streamed chat ------------------------------------------------------------

    /// <summary>The Mac's request(), text-only turns (the self-test's wire-format report).</summary>
    public static (Uri Url, List<(string Name, string Value)> Headers, JsonObject Body) Request(string provider, string baseUrl, string model, string system,
        IEnumerable<(string Role, string Content)> history, string apiKey) =>
        Request(provider, baseUrl, model, system, history.Select(t => new ChatMessage(t.Role, t.Content)), apiKey);

    /// <summary>The Mac's request(): URL, headers and JSON body for a streamed chat, screenshots as image parts.</summary>
    public static (Uri Url, List<(string Name, string Value)> Headers, JsonObject Body) Request(string provider, string baseUrl, string model, string system,
        IEnumerable<ChatMessage> history, string apiKey)
    {
        provider = AiProviders.Normalize(provider);
        var trimmed = baseUrl.EndsWith('/') ? baseUrl[..^1] : baseUrl;
        var list = history.ToList();
        // A JsonNode has one parent, so each array gets its own nodes.
        JsonArray Turns(bool withSystem)
        {
            var all = new JsonArray();
            if (withSystem) all.Add(new JsonObject { ["role"] = "system", ["content"] = system });
            foreach (var m in list) all.Add(m.Wire(provider));
            return all;
        }
        var headers = new List<(string, string)>();
        string path;
        JsonObject body;
        switch (provider)
        {
            case "ollama":
                path = "/api/chat";
                body = new JsonObject { ["model"] = model, ["stream"] = true, ["messages"] = Turns(withSystem: true) };
                break;
            case "openai":
                path = "/chat/completions";
                body = new JsonObject { ["model"] = model, ["stream"] = true, ["messages"] = Turns(withSystem: true) };
                headers.Add(("Authorization", "Bearer " + apiKey));
                break;
            case "anthropic":
                path = "/v1/messages";
                body = new JsonObject { ["model"] = model, ["stream"] = true, ["max_tokens"] = 2048, ["system"] = system, ["messages"] = Turns(withSystem: false) };
                headers.Add(("x-api-key", apiKey));
                headers.Add(("anthropic-version", "2023-06-01"));
                break;
            default:
                throw new InvalidOperationException("AI is off");
        }
        return (CheckedUrl(trimmed + path, baseUrl), headers, body);
    }

    private static Uri CheckedUrl(string text, string baseUrl)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw new UriFormatException($"Bad base URL {baseUrl}");
        }
        return url;
    }

    /// <summary>The Mac's parse(line:): one streamed line → its text delta. Ollama sends NDJSON; OpenAI and
    /// Anthropic send SSE "data:" lines.</summary>
    public static string? Parse(string line, string provider)
    {
        provider = AiProviders.Normalize(provider);
        var payload = line.Trim();
        if (provider != "ollama")
        {
            if (!payload.StartsWith("data:", StringComparison.Ordinal)) return null;
            payload = payload[5..].Trim();
            if (payload == "[DONE]") return null;
        }
        if (payload.Length == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            switch (provider)
            {
                case "ollama":
                    return root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                case "openai":
                    if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) return null;
                    var first = choices[0];
                    return first.ValueKind == JsonValueKind.Object && first.TryGetProperty("delta", out var d) && d.ValueKind == JsonValueKind.Object
                        && d.TryGetProperty("content", out var dc) && dc.ValueKind == JsonValueKind.String ? dc.GetString() : null;
                case "anthropic":
                    if (!root.TryGetProperty("type", out var type) || type.GetString() != "content_block_delta") return null;
                    return root.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object && delta.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                default:
                    return null;
            }
        }
        catch (JsonException) { return null; }
    }
}
