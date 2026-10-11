// Ask AI beyond one provider and one answer (ROADMAP 5.3, 5.6; Windows first, the Mac has none of it yet):
//   - a model per chat (the picker, Ctrl+M), per AI command and per agent, from the main provider or from one of the
//     other providers in Settings → AI, written "model@Provider name";
//   - "Check" in Settings → AI: one tiny request that says whether the endpoint, model and key work;
//   - Regenerate (the last answer again) and the fenced code blocks of an answer, for Copy Code Block.
// Every request still goes through AiChat.Resolve, so a managed policy keeps winning (Managed.cs).

using System.Diagnostics;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace BetterPalette;

/// <summary>Model references: "" (the default), "gpt-4o" (the main provider's), "gpt-4o@Work" (the provider named Work).</summary>
internal static class AiModels
{
    public sealed record Choice(string Reference, string Model, string Provider, bool IsDefault);

    /// <summary>"model@Name" → that provider and the model; anything else is a model of the main provider. The name
    /// is whatever follows the last @, and only counts when a provider has it (model names may contain @ themselves).</summary>
    public static (AiProviderConfig? Provider, string Model) Parse(string? reference, SettingsData s)
    {
        var r = (reference ?? "").Trim();
        int at = r.LastIndexOf('@');
        if (at > 0)
        {
            var name = r[(at + 1)..].Trim();
            if (name.Length > 0 && s.ExtraProviders.FirstOrDefault(p => string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)) is { } provider)
                return (provider, r[..at].Trim());
        }
        return (null, r);
    }

    public static string Reference(AiProviderConfig provider, string model) => $"{model.Trim()}@{provider.Name.Trim()}";

    /// <summary>The main provider's model when nothing else is picked.</summary>
    public static string DefaultModel(SettingsData s) => s.AiModel.Trim().Length > 0 ? s.AiModel.Trim() : AiProviders.DefaultModel(s.AiProvider);

    /// <summary>The picker's rows: the default first, the main provider's other models, then each other provider's.
    /// Under a managed policy that pins the model or the endpoint, only what it allows.</summary>
    public static List<Choice> Choices(SettingsData s)
    {
        var policy = ManagedPolicy.Current;
        var main = AiProviders.Label(s.AiProvider);
        var output = new List<Choice> { new("", DefaultModel(s), main, true) };
        if (policy.LocksAiModel) return output;
        foreach (var m in s.AiModels.Select(m => m.Trim()).Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!string.Equals(m, output[0].Model, StringComparison.OrdinalIgnoreCase)) output.Add(new(m, m, main, false));
        }
        // The organization's own providers (Managed.cs: AIProviders) stay offered whatever it locks.
        bool locked = policy.LocksAiProvider || policy.LocksAiBaseUrl;
        foreach (var p in s.ExtraProviders.Where(p => p.Name.Trim().Length > 0
                     && (policy.IsManagedProvider(p.Id) ? policy.AiEnabled != false : !locked && policy.AllowsProvider(AiProviders.Normalize(p.Provider)))))
        {
            foreach (var m in p.Models.Select(m => m.Trim()).Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                output.Add(new(Reference(p, m), m, p.Name.Trim(), false));
        }
        return output;
    }

    /// <summary>A reference as people read it: "gpt-4o", or "gpt-4o · Work".</summary>
    public static string Describe(string? reference, SettingsData s)
    {
        var (provider, model) = Parse(reference, s);
        if (provider != null) return (model.Length > 0 ? model : provider.Models.FirstOrDefault() ?? "") + " · " + provider.Name.Trim();
        return model.Length > 0 ? model : DefaultModel(s);
    }

    /// <summary>"gpt-4o, o3 mini\nclaude" → the names (commas and new lines separate; Settings' model boxes).</summary>
    public static List<string> Split(string text) =>
        text.Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

internal sealed partial class AiChat
{
    /// <summary>This chat's model (the picker): "" for the agent's or the default, else a model reference (AiModels).</summary>
    public string Model { get; set; } = "";

    /// <summary>The saved conversation this chat is (ChatStore), once it has been saved or reopened.</summary>
    public SavedChat? Saved { get; set; }

    /// <summary>The model a question would go to now, as people read it (the footer, the empty chat's hint).</summary>
    public string ModelLabel(SettingsData s) => AiModels.Describe(ModelReference, s);

    /// <summary>Asks the last question again: its answer (and anything after it) is dropped, screenshots go again.</summary>
    public Task Regenerate(Action update)
    {
        if (IsStreaming) return Task.CompletedTask;
        int at = Messages.FindLastIndex(m => m.Role == "user");
        if (at < 0) return Task.CompletedTask;
        var question = Messages[at];
        Messages.RemoveRange(at, Messages.Count - at);
        RestoreContext(question); // its screenshots and context chips go again (AiContext.cs)
        return Send(question.Content, update);
    }

    /// <summary>Settings → AI → Check: one tiny request to the endpoint a chat with `modelReference` would use. Says
    /// what answered and how fast, or the error as the provider gave it. Nothing is kept.</summary>
    public static async Task<(bool Ok, string Message)> Check(string modelReference = "")
    {
        var e = new AiChat { Model = modelReference }.Resolve(Settings.Data);
        if (e.Provider == "none") return (false, "Pick a provider first.");
        if (e.Blocked is { } blocked) return (false, blocked);
        if (AiCli.IsCli(e.Provider)) return await AiCli.Check(e.Provider, e.Model); // AI.Cli.cs: one question to the CLI
        if (AiProviders.NeedsKey(e.Provider) && e.Key.Length == 0 && e.BaseUrl.TrimEnd('/') == AiProviders.DefaultBaseUrl(e.Provider))
            return (false, "No API key saved yet.");
        var wire = new JsonArray { new JsonObject { ["role"] = "user", ["content"] = "Reply with OK." } };
        var clock = Stopwatch.StartNew();
        try
        {
            var request = ToolRequest(e.Provider, e.BaseUrl, e.Model, "This is a connection test. Reply with OK.", wire, Array.Empty<McpTool>(), e.Key);
            if (e.Provider == "anthropic") request.Body["max_tokens"] = 16;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var json = await PostJson(request, timeout.Token);
            if (ParseToolTurn(json, e.Provider) == null) return (false, $"Unexpected response from {AiProviders.Label(e.Provider)}.");
            return (true, $"Works: {e.Model} answered in {clock.ElapsedMilliseconds:N0} ms ({new Uri(e.BaseUrl).Host}).");
        }
        catch (OperationCanceledException) { return (false, "No answer in 30 seconds."); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or UriFormatException or InvalidOperationException or IOException)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>For the self-test: where a chat with `modelReference` would send its request.</summary>
    internal static (string BaseUrl, string Model) TestEndpoint(string modelReference)
    {
        var e = new AiChat { Model = modelReference }.Resolve(Settings.Data);
        return (e.BaseUrl, e.Model);
    }

    // ---- Fenced code blocks ----------------------------------------------------------------------------

    /// <summary>A stretch of an answer: prose, or one fenced code block (its language, when the fence names one).</summary>
    public readonly record struct Segment(bool IsCode, string Language, string Text);

    /// <summary>Splits Markdown at its ``` fences. A block still open at the end (the answer is streaming) is code too.</summary>
    public static List<Segment> Segments(string markdown)
    {
        var output = new List<Segment>();
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var current = new List<string>();
        bool inCode = false;
        string language = "";
        void Flush(bool code)
        {
            if (current.Count == 0 && !code) return;
            var text = string.Join("\n", current);
            if (code || text.Length > 0) output.Add(new Segment(code, code ? language : "", text));
            current.Clear();
        }
        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                Flush(inCode);
                language = inCode ? "" : trimmed[3..].Trim();
                inCode = !inCode;
                continue;
            }
            current.Add(line);
        }
        Flush(inCode);
        return output;
    }

    /// <summary>The code blocks of an answer, in order.</summary>
    public static List<Segment> CodeBlocks(string markdown) => Segments(markdown).Where(s => s.IsCode && s.Text.Trim().Length > 0).ToList();
}
