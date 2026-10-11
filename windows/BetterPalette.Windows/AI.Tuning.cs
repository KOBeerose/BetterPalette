// Chat depth (Windows first, Raycast's AI Chat): creativity and reasoning effort per chat, and a default model per
// AI feature (Quick AI in the palette, the AI Chat window, AI commands, the Translator).
//
// Creativity and reasoning are sent only where the provider and model take them; a chat left on "Default" sends
// neither, so the provider's own defaults apply:
//   - OpenAI-compatible: `temperature` (0-2) and `reasoning_effort` (low, medium, high).
//   - Anthropic: `output_config.effort` with adaptive thinking on Claude 4.6 and later; a `thinking` budget
//     (budget_tokens, with max_tokens above it) on older models (Haiku 4.5, Sonnet/Opus 4.5 and before); `temperature`
//     (0-1) only on models that still take it (4.6 and older) and never alongside thinking.
//   - Ollama: `options.temperature`; no reasoning setting (`think` errors on models that can't think).
// Streamed answers ignore thinking deltas (AiChat.Parse reads `text` deltas only), and the tool loop sends Anthropic's
// content blocks back as they came, thinking blocks included, as the API asks.

using System.Text.Json.Nodes;

namespace BetterPalette;

internal static class AiTuning
{
    /// <summary>"" is Default (nothing sent).</summary>
    public static readonly string[] Creativities = { "", "none", "low", "medium", "high", "maximum" };
    public static readonly string[] Efforts = { "", "low", "medium", "high" };

    public static string Normalize(string? value, string[] allowed) => allowed.Contains((value ?? "").Trim().ToLowerInvariant()) ? (value ?? "").Trim().ToLowerInvariant() : "";

    public static string CreativityLabel(string c) => c switch
    {
        "none" => "None (precise)",
        "low" => "Low",
        "medium" => "Medium",
        "high" => "High",
        "maximum" => "Maximum",
        _ => "Default",
    };

    public static string EffortLabel(string e) => e switch
    {
        "low" => "Low",
        "medium" => "Medium",
        "high" => "High",
        _ => "Default",
    };

    /// <summary>A temperature on the provider's scale: Anthropic 0-1, OpenAI-compatible and Ollama 0-2.</summary>
    public static double? Temperature(string creativity, string provider)
    {
        double? unit = creativity switch { "none" => 0, "low" => 0.25, "medium" => 0.5, "high" => 0.75, "maximum" => 1.0, _ => null };
        if (unit is not { } u) return null;
        return AiProviders.Normalize(provider) == "anthropic" ? u : Math.Round(u * 1.8, 2);
    }

    /// <summary>How an Anthropic model takes its thinking and sampling settings (the API's per-model rules).</summary>
    public enum AnthropicKind
    {
        /// <summary>Thinking by budget_tokens; temperature allowed (Haiku 4.5, Sonnet/Opus 4.5 and earlier).</summary>
        Budget,
        /// <summary>Adaptive thinking with effort; temperature allowed without thinking (Opus 4.6, Sonnet 4.6).</summary>
        Adaptive46,
        /// <summary>Adaptive thinking with effort; no temperature at all (4.7 and later, Claude 5, unknown names).</summary>
        Current,
    }

    public static AnthropicKind Kind(string model)
    {
        var m = model.Trim().ToLowerInvariant();
        if (m.StartsWith("claude-opus-4-6", StringComparison.Ordinal) || m.StartsWith("claude-sonnet-4-6", StringComparison.Ordinal)) return AnthropicKind.Adaptive46;
        string[] budget =
        {
            "claude-3", "claude-2", "claude-instant", "claude-haiku-4-5", "claude-sonnet-4-5", "claude-opus-4-5", "claude-opus-4-1", "claude-opus-4-0",
            "claude-sonnet-4-0", "claude-opus-4-2025", "claude-sonnet-4-2025", "claude-haiku-3",
        };
        return budget.Any(p => m.StartsWith(p, StringComparison.Ordinal)) ? AnthropicKind.Budget : AnthropicKind.Current;
    }

    /// <summary>Adds this chat's creativity and reasoning effort to a request body (streamed or not). Returns what
    /// was sent, for the self-test ("temperature=0.5 reasoning_effort=high").</summary>
    public static string Apply(JsonObject body, string provider, string model, string creativity, string effort)
    {
        creativity = Normalize(creativity, Creativities);
        effort = Normalize(effort, Efforts);
        var sent = new List<string>();
        var temperature = Temperature(creativity, provider);
        switch (AiProviders.Normalize(provider))
        {
            case "openai":
                if (temperature is { } t) { body["temperature"] = t; sent.Add($"temperature={t}"); }
                if (effort.Length > 0) { body["reasoning_effort"] = effort; sent.Add("reasoning_effort=" + effort); }
                break;
            case "ollama":
                if (temperature is { } ot)
                {
                    var options = body["options"] as JsonObject ?? new JsonObject();
                    options["temperature"] = ot;
                    body["options"] = options;
                    sent.Add($"options.temperature={ot}");
                }
                break;
            case "anthropic":
                var kind = Kind(model);
                int max = body["max_tokens"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 4096;
                if (effort.Length > 0 && kind == AnthropicKind.Budget)
                {
                    int budget = effort switch { "low" => 2048, "medium" => 6144, _ => 12288 };
                    body["thinking"] = new JsonObject { ["type"] = "enabled", ["budget_tokens"] = budget };
                    body["max_tokens"] = Math.Max(max, budget + 4096); // must be above the budget
                    sent.Add($"thinking.budget_tokens={budget}");
                }
                else if (effort.Length > 0)
                {
                    body["thinking"] = new JsonObject { ["type"] = "adaptive" };
                    body["output_config"] = new JsonObject { ["effort"] = effort };
                    body["max_tokens"] = Math.Max(max, 16000); // thinking counts toward max_tokens
                    sent.Add("output_config.effort=" + effort);
                }
                // Sampling: never with thinking on, never on models that refuse it.
                if (temperature is { } at && effort.Length == 0 && kind != AnthropicKind.Current) { body["temperature"] = at; sent.Add($"temperature={at}"); }
                break;
        }
        return string.Join(" ", sent);
    }

    /// <summary>What the footer and the chat window say: "creativity low · reasoning high", or "".</summary>
    public static string Describe(string creativity, string effort)
    {
        var parts = new List<string>();
        if (Normalize(creativity, Creativities) is { Length: > 0 } c) parts.Add("creativity " + c);
        if (Normalize(effort, Efforts) is { Length: > 0 } e) parts.Add("reasoning " + e);
        return string.Join(" · ", parts);
    }
}

/// <summary>The default model of each AI feature (Settings → AI → Default models). "" is the provider's model.</summary>
internal static class AiFeatures
{
    public const string QuickAi = "quick", Chat = "chat", Commands = "commands", Translator = "translator";

    public static readonly (string Id, string Label, string Help)[] All =
    {
        (QuickAi, "Quick AI", "Ask AI in the palette (Tab from root search, the fallback row)"),
        (Chat, "AI Chat", "New chats in the chat window"),
        (Commands, "AI Commands", "Commands on selected text without a model of their own"),
        (Translator, "Translator", "Translate, Translate Selection and the translation card"),
    };

    /// <summary>The model reference for a feature, or "" for the provider's (a managed policy pinning the model wins anyway).</summary>
    public static string ModelFor(string feature, SettingsData s) =>
        (s.WindowsAiFeatureModels.GetValueOrDefault(feature) ?? "").Trim();
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: the default model per AI feature ("quick", "chat", "commands", "translator"), as model
    /// references (AiModels); a missing or empty one is the provider's model.</summary>
    public Dictionary<string, string> WindowsAiFeatureModels { get => featureModels; set => featureModels = value ?? new(); }
    private Dictionary<string, string> featureModels = new();
}

internal sealed partial class AiChat
{
    /// <summary>Creativity ("", none, low, medium, high, maximum) and reasoning effort ("", low, medium, high) for this chat.</summary>
    public string Creativity { get; set; } = "";
    public string Reasoning { get; set; } = "";

    /// <summary>The feature's default model, used when neither the chat nor its agent picks one (AiFeatures).</summary>
    public string FeatureModel { get; set; } = "";

    /// <summary>The model reference a question would use before the provider's default: the chat's, its agent's, the feature's.</summary>
    internal string ModelReference => Model.Trim().Length > 0 ? Model : Agent is { Model.Length: > 0 } a ? a.Model : FeatureModel;

    /// <summary>The body tweaks for this chat (AI.cs calls it on every request it builds).</summary>
    private void Tune(JsonObject body, string provider, string model) => AiTuning.Apply(body, provider, model, Creativity, EffectiveReasoning); // the agent's effort when the chat has none (AgentExtras.cs)
}
