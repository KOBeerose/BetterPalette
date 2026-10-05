// Raycast's AI.ask (and @raycast/utils' useAI, which calls it) for extensions, answered by BetterPalette's own AI
// provider (AI.cs: Ollama, OpenAI-compatible or Anthropic, per Settings → AI): a port of macos/Sources/Extensions/
// ExtensionAI.swift. There is no Raycast AI: the extension's `model` and `creativity` are ignored and the configured
// provider answers.
//
// bp-overlay.js sends BP/aiAsk {id, prompt, creativity, model}; the answer streams back as BP/aiChunk {id, text} events
// (deltas) and the request's reply is the whole answer, so both `await AI.ask(…)` and `.on("data")` work.
//
// What keeps it in bounds:
// - only extensions whose install-time scan found AI use may ask (ExtensionHost gates BP/aiAsk on the "ai" capability),
//   and environment.canAccess(AI) says so before they try (bp-overlay-win.js, from BP_CAN_AI);
// - the managed policy (Managed.cs) is checked here and again inside AiChat before anything is sent: AI off, a provider
//   that isn't allowed, and a forced endpoint and model all apply to extensions exactly as they do to Ask AI;
// - a plain chat: no MCP tools, no skills, no memory, no profile. An extension's prompt gets an answer, nothing else of
//   yours; the API key never leaves the host process.

using System.Windows.Threading;

namespace BetterPalette.Extensions;

internal static class ExtensionAI
{
    public sealed class Request
    {
        internal AiChat Chat { get; } = new()
        {
            Plain = true,
            // Not the chat persona: extensions ask for exact formats (JSON, plain paragraphs) and parse them.
            System = "Follow the instructions in the prompt exactly and output only what it asks for. Don't wrap the answer in Markdown code fences unless the prompt asks for Markdown.",
        };
        internal bool Finished { get; set; }
        internal DispatcherTimer? Timer { get; set; }

        public void Cancel()
        {
            Finished = true;
            Timer?.Stop();
            Chat.Reset();
        }
    }

    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(120);

    public const string NotConfigured = "No AI provider is set up in BetterPalette. Pick one in Settings → AI (Ollama runs on this PC).";

    /// <summary>Why an extension can't use AI right now (policy first, then no provider), or null.</summary>
    public static string? Unavailable()
    {
        var provider = AiProviders.Normalize(Settings.Data.AiProvider);
        if (ManagedPolicy.Current.AiBlockReason(provider) is { } why) return why;
        return provider == "none" ? NotConfigured : null;
    }

    /// <summary>environment.canAccess(AI): the scan found AI use, a provider is set up and the policy allows it.</summary>
    public static bool CanAccess(HashSet<string> capabilities) => capabilities.Contains("ai") && Unavailable() == null;

    /// <summary>Asks the configured provider. `chunk` gets each new piece of the answer; `done` the whole answer, or
    /// null and the reason. UI thread in, UI thread out.</summary>
    public static Request Ask(string prompt, Dispatcher ui, Action<string> chunk, Action<string?, string?> done)
    {
        var request = new Request();
        if (Unavailable() is { } why)
        {
            request.Finished = true;
            ui.BeginInvoke(() => done(null, why));
            return request;
        }
        int sent = 0; // characters of the answer already streamed
        var started = DateTime.UtcNow;
        var provider = AiProviders.Normalize(Settings.Data.AiProvider);
        // Small local models sometimes run away (a list that never ends): give up after a while.
        request.Timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = Timeout };
        request.Timer.Tick += (_, _) =>
        {
            if (request.Finished) { request.Timer?.Stop(); return; }
            ExtensionHost.Log($"AI: no complete answer after {(int)Timeout.TotalSeconds} s ({sent} chars so far), giving up");
            request.Cancel();
            done(null, $"The AI provider didn't finish its answer within {(int)Timeout.TotalSeconds} seconds");
        };
        request.Timer.Start();
        request.Chat.Send(prompt, () =>
        {
            if (request.Finished) return;
            var (answer, failure) = Split(request.Chat.LastAnswer);
            if (answer.Length > sent)
            {
                chunk(answer[sent..]);
                sent = answer.Length;
            }
            if (request.Chat.IsStreaming) return;
            request.Finished = true;
            request.Timer?.Stop();
            ExtensionHost.Log($"AI ({provider}): {answer.Length} chars in {(DateTime.UtcNow - started).TotalSeconds:0.0} s{(failure != null ? ", error: " + failure : "")}");
            if (failure != null && answer.Trim().Length == 0) done(null, failure);
            else done(Unfenced(answer, prompt), null);
        });
        return request;
    }

    /// <summary>Small local models wrap "output only JSON" answers in a ```json fence that Raycast's models leave out, and
    /// extensions then fail to parse them. When the whole answer is one fenced block and the prompt didn't ask for
    /// Markdown, return what's inside.</summary>
    public static string Unfenced(string answer, string prompt)
    {
        var t = answer.Trim();
        var p = prompt.ToLowerInvariant();
        int newline = t.IndexOf('\n');
        if (!t.StartsWith("```", StringComparison.Ordinal) || !t.EndsWith("```", StringComparison.Ordinal) || t.Length <= 6 || newline < 0
            || p.Contains("markdown", StringComparison.Ordinal) || p.Contains("```", StringComparison.Ordinal) || t.Split("```").Length != 3) return answer;
        return t[(newline + 1)..^3].Trim();
    }

    /// <summary>AiChat appends provider errors to the answer as "\n\n⚠ …": split them off.</summary>
    internal static (string Answer, string? Error) Split(string text)
    {
        if (text.StartsWith("⚠ ", StringComparison.Ordinal)) return ("", text[2..]);
        int at = text.LastIndexOf("\n\n⚠ ", StringComparison.Ordinal);
        return at < 0 ? (text, null) : (text[..at], text[(at + 4)..]);
    }
}
