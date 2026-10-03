// Ask AI: bring your own provider (port of macos/Sources/AI.swift, basics only: no tools, MCP, skills,
// agents or images on Windows yet). Off until set up in Settings → AI.
// Ollama runs locally (nothing leaves the PC); OpenAI-compatible and Anthropic send the chat to that
// provider, and only when you ask. The API key is in secrets.dat, sealed with DPAPI, never in settings.json.
//
// The wire formats are the Mac's request() and parse(line:) exactly: Ollama NDJSON on /api/chat,
// OpenAI-compatible SSE on /chat/completions, Anthropic SSE on /v1/messages.

using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BetterPalette.Native;

namespace BetterPalette;

internal static class AiProviders
{
    /// <summary>The providers Windows has, in the settings' order ("apple" is Mac-only and counts as off).</summary>
    public static readonly string[] All = { "none", "ollama", "openai", "anthropic" };

    public static string Normalize(string? provider) => provider is "ollama" or "openai" or "anthropic" ? provider : "none";

    public static bool IsOn(SettingsData s) => Normalize(s.AiProvider) != "none";

    public static string Label(string provider) => Normalize(provider) switch
    {
        "ollama" => "Ollama (local)",
        "openai" => "OpenAI-compatible",
        "anthropic" => "Anthropic",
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
        _ => "",
    };

    public static bool NeedsKey(string provider) => Normalize(provider) is "openai" or "anthropic";
}

/// <summary>Small secrets (the AI key) in %LOCALAPPDATA%\BetterPalette\secrets.dat: one JSON object sealed
/// with DPAPI for the current Windows user, with this app's own entropy. Mirrors the Mac's SecretStore
/// (secrets.json, owner-only). Never backed up, never in settings.json.</summary>
internal static class SecretStore
{
    private static readonly byte[] Entropy = "BetterPalette.secrets.v1"u8.ToArray();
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

    public static string? Get(string name) => Load().GetValueOrDefault(name);

    public static bool Has(string name) => !string.IsNullOrEmpty(Get(name));

    /// <summary>Sets (or, with null or "", removes) one secret.</summary>
    public static void Set(string name, string? value)
    {
        var all = Load();
        if (string.IsNullOrEmpty(value)) all.Remove(name); else all[name] = value;
        Directory.CreateDirectory(Settings.LocalDirectory);
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(all), Entropy));
        File.Move(tmp, FilePath, overwrite: true);
    }
}

internal sealed class ChatMessage
{
    public ChatMessage(string role, string content) { Role = role; Content = content; }
    public string Role { get; }
    public string Content { get; set; }
}

/// <summary>One conversation. All state is touched on the UI thread only: the network waits are awaited
/// (like the Mac's @MainActor task), so streamed chunks land back on the UI thread in order.</summary>
internal sealed class AiChat
{
    public const string KeyName = "ai-api-key"; // the Mac's SecretStore name

    private static HttpClient? http;
    private static HttpClient Http => http ??= new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(120), // until the headers arrive (the Mac's timeoutInterval)
    };

    private CancellationTokenSource? cts;

    public List<ChatMessage> Messages { get; } = new();
    public bool IsStreaming => cts != null;
    public string System { get; set; } = "You are the assistant inside BetterPalette, a keyboard launcher. Answer concisely; use Markdown sparingly.";

    public string LastAnswer => Messages.LastOrDefault(m => m.Role == "assistant")?.Content ?? "";

    public void Reset()
    {
        cts?.Cancel();
        cts = null;
        Messages.Clear();
    }

    /// <summary>Sends `prompt` and streams the answer. `update` runs on the UI thread for chunks (at most
    /// ~30 times a second) and once at the end.</summary>
    public void Send(string prompt, Action update)
    {
        var s = Settings.Data;
        var provider = AiProviders.Normalize(s.AiProvider);
        if (provider == "none") return;
        cts?.Cancel();
        Messages.Add(new ChatMessage("user", prompt));
        var answer = new ChatMessage("assistant", "");
        Messages.Add(answer);
        var history = Messages.Take(Messages.Count - 1).Select(m => (m.Role, m.Content)).ToList();
        // A managed policy (Managed.cs) is checked here too, whatever the settings say: no request to a blocked provider.
        if (ManagedPolicy.Current.AiBlockReason(provider) is { } blocked) { answer.Content = "⚠ " + blocked; update(); return; }
        var mine = cts = new CancellationTokenSource();
        var (forcedBase, forcedModel) = ManagedPolicy.Current.AiEndpoint(s.AiBaseUrl.Trim(), s.AiModel.Trim());
        var baseUrl = forcedBase.Length > 0 ? forcedBase : AiProviders.DefaultBaseUrl(provider);
        var model = forcedModel.Length > 0 ? forcedModel : AiProviders.DefaultModel(provider);
        var key = AiProviders.NeedsKey(provider) ? SecretStore.Get(KeyName) ?? "" : "";
        _ = Stream(provider, baseUrl, model, history, key, answer, mine, update);
    }

    private async Task Stream(string provider, string baseUrl, string model, List<(string Role, string Content)> history, string key,
        ChatMessage answer, CancellationTokenSource mine, Action update)
    {
        var token = mine.Token;
        long last = 0;
        try
        {
            var (url, headers, body) = Request(provider, baseUrl, model, System, history, key);
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(token);
                throw new HttpRequestException($"HTTP {(int)response.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
            }
            using var stream = await response.Content.ReadAsStreamAsync(token);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (await reader.ReadLineAsync(token) is { } line)
            {
                if (Parse(line, provider) is not { Length: > 0 } chunk) continue;
                answer.Content += chunk;
                if (Environment.TickCount64 - last > 33) { last = Environment.TickCount64; update(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // New chat, or a newer question: this answer stops here.
        }
        catch (Exception e)
        {
            // Network, HTTP status, timeout, bad URL: shown in the chat rather than lost in an unobserved task.
            answer.Content += (answer.Content.Length > 0 ? "\n\n" : "") + "⚠ " + e.Message;
        }
        finally
        {
            if (cts == mine) cts = null;
            mine.Dispose();
        }
        update();
    }

    /// <summary>The Mac's request(): URL, headers and JSON body for a streamed chat.</summary>
    public static (Uri Url, List<(string Name, string Value)> Headers, JsonObject Body) Request(string provider, string baseUrl, string model, string system,
        IEnumerable<(string Role, string Content)> history, string apiKey)
    {
        var trimmed = baseUrl.EndsWith('/') ? baseUrl[..^1] : baseUrl;
        var list = history.ToList();
        // A JsonNode has one parent, so each array gets its own nodes.
        JsonArray Turns(bool withSystem)
        {
            var all = new JsonArray();
            if (withSystem) all.Add(new JsonObject { ["role"] = "system", ["content"] = system });
            foreach (var (role, content) in list) all.Add(new JsonObject { ["role"] = role, ["content"] = content });
            return all;
        }
        var headers = new List<(string, string)>();
        string path;
        JsonObject body;
        switch (AiProviders.Normalize(provider))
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
        if (!Uri.TryCreate(trimmed + path, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw new UriFormatException($"Bad base URL {baseUrl}");
        }
        return (url, headers, body);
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
