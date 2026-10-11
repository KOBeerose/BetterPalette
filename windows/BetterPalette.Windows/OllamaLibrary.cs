// Ollama's model library in Settings → AI (ROADMAP 6.32): the models installed in the Ollama BetterPalette talks to,
// pulling one with its progress, and deleting one, through Ollama's own local API (GET /api/tags, POST /api/pull
// streamed as JSON lines, DELETE /api/delete). The address is the main provider's when it's Ollama, else the first
// Ollama in Other providers, else http://localhost:11434. Only asked while that card is on screen; nothing else is sent
// anywhere (the pull itself is Ollama fetching from its registry, as `ollama pull` would). Tests use
// scripts/fixtures/ollama_mock.py.

using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BetterPalette;

internal sealed record OllamaModel(string Name, long Size, DateTimeOffset? Modified, string Parameters, string Quantization)
{
    public string Details => string.Join(" · ", new[] { Parameters, Quantization, OllamaLibrary.FormatSize(Size) }.Where(x => x.Length > 0));
}

/// <summary>One line of a pull's progress: "pulling 6a0746a1ec1a", 1.2 of 4.7 GB.</summary>
internal sealed record OllamaPull(string Status, long Completed, long Total)
{
    public string Text => Total > 0 ? $"{Status}: {OllamaLibrary.FormatSize(Completed)} of {OllamaLibrary.FormatSize(Total)} ({Completed * 100 / Math.Max(1, Total)}%)" : Status;
}

internal static class OllamaLibrary
{
    /// <summary>Downloads take as long as they take: no timeout but the caller's cancellation.</summary>
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Whether Settings shows the library: an Ollama provider is set up and the policy allows Ollama.</summary>
    public static bool Applies(SettingsData s) =>
        ManagedPolicy.Current.AllowsProvider("ollama") && (s.AiProvider == "ollama" || s.ExtraProviders.Any(p => p.Provider == "ollama"));

    /// <summary>The Ollama server's root ("http://localhost:11434"), from the settings.</summary>
    public static string BaseUrl(SettingsData s)
    {
        var url = s.AiProvider == "ollama" ? ManagedPolicy.Current.AiEndpoint(s.AiBaseUrl.Trim(), "").BaseUrl
            : s.ExtraProviders.FirstOrDefault(p => p.Provider == "ollama")?.BaseUrl.Trim() ?? "";
        if (url.Length == 0) url = AiProviders.DefaultBaseUrl("ollama");
        url = url.TrimEnd('/');
        if (url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) url = url[..^3]; // the OpenAI-compatible path some people paste
        if (url.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) url = url[..^4];
        return url;
    }

    public static async Task<List<OllamaModel>> ListAsync(string baseUrl, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var response = await Http.GetAsync(baseUrl + "/api/tags", timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var root = JsonNode.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
        var output = new List<OllamaModel>();
        foreach (var m in root?["models"] as JsonArray ?? new JsonArray())
        {
            if (m?["name"]?.GetValue<string>() is not { Length: > 0 } name) continue;
            long size = m["size"] is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;
            DateTimeOffset? modified = DateTimeOffset.TryParse(m["modified_at"]?.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var when) ? when : null;
            output.Add(new OllamaModel(name, size, modified, m["details"]?["parameter_size"]?.GetValue<string>() ?? "", m["details"]?["quantization_level"]?.GetValue<string>() ?? ""));
        }
        return output.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Pulls `model`, reporting each progress line; throws with Ollama's own message when it fails.</summary>
    public static async Task PullAsync(string baseUrl, string model, Action<OllamaPull> progress, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/pull")
        {
            Content = new StringContent(new JsonObject { ["model"] = model, ["stream"] = true }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(ErrorOf(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false)) ?? $"Ollama answered {(int)response.StatusCode}");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false));
        string? line;
        bool done = false;
        while ((line = await reader.ReadLineAsync(token).ConfigureAwait(false)) != null)
        {
            if (line.Trim().Length == 0) continue;
            JsonNode? o;
            try { o = JsonNode.Parse(line); } catch (JsonException) { continue; }
            if (o?["error"]?.GetValue<string>() is { } error) throw new HttpRequestException(error);
            var status = o?["status"]?.GetValue<string>() ?? "";
            long Long(string key) => o?[key] is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;
            progress(new OllamaPull(status, Long("completed"), Long("total")));
            if (status == "success") done = true;
        }
        if (!done) throw new HttpRequestException("The pull stopped before it finished");
    }

    public static async Task DeleteAsync(string baseUrl, string model, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, baseUrl + "/api/delete")
        {
            Content = new StringContent(new JsonObject { ["model"] = model }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(ErrorOf(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false)) ?? $"Ollama answered {(int)response.StatusCode}");
    }

    private static string? ErrorOf(string body)
    {
        try { return JsonNode.Parse(body)?["error"]?.GetValue<string>(); }
        catch (JsonException) { return null; }
    }

    /// <summary>A model name Ollama accepts: "llama3.2", "qwen2.5-coder:7b", "hf.co/user/repo:Q4_K_M".</summary>
    public static bool IsModelName(string name) =>
        name.Length is > 0 and <= 200 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '/');

    public static string FormatSize(long bytes) => bytes switch
    {
        <= 0 => "",
        < 1L << 20 => $"{bytes / 1024.0:0} KB",
        < 1L << 30 => $"{bytes / (1024.0 * 1024):0} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.0} GB",
    };
}
