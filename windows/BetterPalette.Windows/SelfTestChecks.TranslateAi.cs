// Self-test check for the translator's Continue in AI Chat (ROADMAP 6.9, PaletteWindow.Translate.cs): the translation
// is seeded (nothing translated for real), then the follow-up question goes to scripts/fixtures/ai_chat_mock.py on
// 127.0.0.1, which echoes the context blocks it received.

using System.Windows.Input;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void TranslateAiChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("translator: Continue in AI Chat (Ctrl+Shift+A) with the original and the translation as context (against the mock)", () =>
        {
            if (StartMock("ai_chat_mock.py") is not { } started) return null;
            var (mock, port) = started;
            var saved = Settings.Data.Clone();
            try
            {
                var next = Settings.Data.Clone();
                next.AiProvider = "openai";
                next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
                next.AiModel = "main-model";
                next.TranslatorLanguages = new() { "fr", "en" };
                next.AiChatHistory = false;
                next.McpServers = new();
                next.SkillFolders = new();
                next.AiMemory = false;
                next.AiProfile = "";
                next.Agents = new();
                Settings.Update(next);
                Translator.Seed(new Translator.Request("good night", "fr"), "Bonne nuit");
                palette.TestLeaveAi();
                palette.TestSend("an earlier question"); // the follow-up starts a chat of its own
                if (!PumpUntil(() => !palette.TestChat.IsStreaming && palette.TestChat.LastAnswer.Length > 0, TimeSpan.FromSeconds(40))) return "earlier chat";
                palette.TestOpenTranslator("");
                palette.TestType("good night");
                palette.TestTranslateNow();
                if (!palette.TestAiActions().Contains("Continue in AI Chat [Ctrl+Shift+A]")) return "actions: " + string.Join(", ", palette.TestAiActions());
                if (!palette.TestKey(Key.A, ModifierKeys.Control | ModifierKeys.Shift)) return "Ctrl+Shift+A";
                var chat = palette.TestChat;
                if (palette.TestAiView != "Chat" || chat.Messages.Count != 0) return $"opened: {palette.TestAiView}, {chat.Messages.Count} messages";
                var labels = string.Join(" | ", chat.Chips.Select(c => c.Display));
                if (labels != "📝 Original · 2 words · 10 characters | 🔤 Translation · " + Translator.LanguageName("fr") + " · 2 words · 10 characters") return "chips: " + labels;
                if (palette.TestPlaceholder != "Ask about the translation…") return "placeholder: " + palette.TestPlaceholder;
                palette.TestSend("why nuit?");
                if (!PumpUntil(() => !chat.IsStreaming && chat.LastAnswer.Length > 0, TimeSpan.FromSeconds(40))) return "timed out";
                if (!chat.LastAnswer.Contains("context=original,translation", StringComparison.Ordinal) || !chat.LastAnswer.EndsWith("last=why nuit?", StringComparison.Ordinal)) return "sent: " + chat.LastAnswer;
                if (chat.Chips.Count != 0 || string.Join(",", chat.Messages[0].ContextLabels) != $"Original · 2 words · 10 characters,Translation · {Translator.LanguageName("fr")} · 2 words · 10 characters") return "context labels on the question";
                // No translation yet: no action.
                palette.TestOpenTranslator("");
                palette.TestType("zz not translated");
                if (palette.TestAiActions().Any(a => a.StartsWith("Continue in AI Chat", StringComparison.Ordinal))) return "offered without a translation";
                Notes["translateAi"] = "original and translation as context chips";
                return null;
            }
            finally
            {
                palette.TestLeaveAi();
                Settings.Update(saved);
                StopMock(mock);
            }
        });
    }
}
