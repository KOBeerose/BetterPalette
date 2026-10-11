// Self-test checks for the rest of chat depth (ROADMAP 6.3): headings and lists in answers (AddMarkdown), Regenerate
// with Model… (Ctrl+Shift+R) and previous / next chat (Ctrl+[ / Ctrl+]) in the palette and the AI Chat window, against
// scripts/fixtures/ai_chat_mock.py on 127.0.0.1 (it echoes the model each request went to).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void ChatExtraChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("ai answers: headings, bullets and rules drawn cheaply; plain text unchanged", () =>
        {
            var block = new TextBlock();
            PaletteWindow.AddMarkdown(block.Inlines, "# Title\nIntro **b**\n- one\n  - two\n1. three\n---", 14);
            var runs = block.Inlines.OfType<Run>().ToList();
            var text = string.Concat(runs.Select(r => r.Text));
            var rule = new string('─', 24);
            if (text != "Title\nIntro b\n• one\n    ◦ two\n1. three\n" + rule) return "text: " + text.Replace("\n", "⏎");
            if (runs[0].Text != "Title" || runs[0].FontWeight != FontWeights.Bold || Math.Abs(runs[0].FontSize - 14 * 1.3) > 0.01) return "heading run";
            if (runs.FirstOrDefault(r => r.Text == "b")?.FontWeight != FontWeights.SemiBold) return "bold inside the text";
            var small = new TextBlock();
            PaletteWindow.AddMarkdown(small.Inlines, "### Step `two`", 0);
            if (small.Inlines.OfType<Run>().Single() is not { Text: "Step two" } h3 || h3.FontWeight != FontWeights.SemiBold) return "h3";
            // No block syntax: one run, exactly as before (**bold** at a line's start isn't a bullet; #hashtag isn't a heading).
            var plain = new TextBlock();
            PaletteWindow.AddMarkdown(plain.Inlines, "a\n**b** c\n#tag", 14);
            if (string.Join("|", plain.Inlines.OfType<Run>().Select(r => r.Text)) != "a\n|b| c\n#tag") return "plain: " + string.Join("|", plain.Inlines.OfType<Run>().Select(r => r.Text));
            return null;
        });

        Check("ai: Regenerate with Model…, previous / next chat (palette and chat window, against the mock)", () => ChatExtrasAgainstMock(palette));
    }

    private static string? ChatExtrasAgainstMock(PaletteWindow palette)
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var store = ChatStore.Shared;
        var timeout = TimeSpan.FromSeconds(40);
        var chat = palette.TestChat;
        bool Done(AiChat c, int count) => PumpUntil(() => !c.IsStreaming && c.Messages.Count == count && c.LastAnswer.Length > 0, timeout);
        ChatWindow? window = null;
        try
        {
            store.DeleteAll(keepPinned: false);
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.AiModels = new() { "second-model" };
            next.McpServers = new();
            next.SkillFolders = new();
            next.AiMemory = false;
            next.AiProfile = "";
            next.AiChatHistory = true;
            next.EscapeCloses = false;
            next.Agents = new();
            next.WindowsAiFeatureModels = new();
            Settings.Update(next);
            palette.TestLeaveAi();

            // ---- Regenerate with Model… (Ctrl+Shift+R): the picker, then the answer again from that model ----
            palette.TestSend("older question");
            if (!Done(chat, 2) || !chat.LastAnswer.Contains("model=main-model", StringComparison.Ordinal)) return "first answer: " + chat.LastAnswer;
            var older = chat.Saved!.Id;
            if (!palette.TestAiActions().Contains("Regenerate with Model… [Ctrl+Shift+R]")) return "no Regenerate with Model: " + string.Join(", ", palette.TestAiActions());
            if (!palette.TestKey(Key.R, ModifierKeys.Control | ModifierKeys.Shift) || palette.TestAiView != "Models" || palette.TestModeChip != "Regenerate with") return $"picker: {palette.TestAiView} {palette.TestModeChip}";
            var rows = palette.TestAiRows();
            int second = rows.FindIndex(r => r.StartsWith("second-model |", StringComparison.Ordinal));
            if (second < 0) return "rows: " + string.Join(" ; ", rows);
            palette.TestSelect(second);
            if (palette.TestAiActions().FirstOrDefault() != "Regenerate with This Model [↵]") return "pick action: " + string.Join(", ", palette.TestAiActions());
            palette.TestKey(Key.Enter);
            if (!Done(chat, 2) || !chat.LastAnswer.Contains("model=second-model", StringComparison.Ordinal) || chat.Model != "second-model" || palette.TestAiView != "Chat") return "regenerated: " + chat.LastAnswer;
            if (store.Load(older)!.Messages.Count != 2 || store.Find(older)!.Model != "second-model") return "not saved with the new model";
            // Esc from the picker regenerates nothing, and the next Ctrl+M is the plain picker again.
            palette.TestKey(Key.R, ModifierKeys.Control | ModifierKeys.Shift);
            palette.TestKey(Key.Escape);
            palette.TestKey(Key.M, ModifierKeys.Control);
            if (palette.TestModeChip != "Model" || chat.IsStreaming) return "Esc from the regenerate picker: " + palette.TestModeChip;
            palette.TestKey(Key.Escape);

            // ---- Previous / next chat (Ctrl+[ / Ctrl+]) in AI Chats' order: newest first ----
            palette.TestKey(Key.N, ModifierKeys.Control);
            palette.TestSend("newer question");
            if (!Done(chat, 2)) return "second chat";
            var newer = chat.Saved!.Id;
            if (newer == older) return "a new chat wasn't saved apart";
            if (!palette.TestKey(Key.OemCloseBrackets, ModifierKeys.Control) || chat.Saved?.Id != older || chat.Messages[0].Content != "older question") return "Ctrl+] to the older chat";
            if (palette.TestKey(Key.OemCloseBrackets, ModifierKeys.Control) && chat.Saved?.Id != older) return "past the last chat";
            palette.TestKey(Key.OemOpenBrackets, ModifierKeys.Control);
            if (chat.Saved?.Id != newer) return "Ctrl+[ back to the newer chat";
            palette.TestKey(Key.OemOpenBrackets, ModifierKeys.Control);
            if (chat.Saved?.Id != newer) return "past the first chat";
            palette.TestKey(Key.N, ModifierKeys.Control);
            palette.TestKey(Key.OemCloseBrackets, ModifierKeys.Control);
            if (chat.Saved?.Id != newer) return "from a new chat, Ctrl+] opens the newest";
            if (!string.Join("|", PaletteWindow.ShortcutSheet.Select(s => s.Keys)).Contains("Ctrl+[ Ctrl+]", StringComparison.Ordinal)) return "not in the shortcut sheet";

            // ---- The AI Chat window: the same keys, and Regenerate with another model ----
            palette.TestLeaveAi();
            window = ChatWindow.Open(chatId: older, show: false);
            window.StepChat(-1);
            if (window.Chat.Saved?.Id != newer) return "window: previous chat";
            window.StepChat(1);
            if (window.Chat.Saved?.Id != older) return "window: next chat";
            window.RegenerateWith("third-model");
            var wc = window.Chat;
            if (!Done(wc, 2) || !wc.LastAnswer.Contains("model=third-model", StringComparison.Ordinal) || wc.Messages.Count != 2) return "window regenerate: " + wc.LastAnswer;
            if (!window.ConversationText().Contains("model=third-model", StringComparison.Ordinal)) return "window not redrawn";
            Notes["chatExtras"] = "headings and lists, regenerate with another model, previous / next chat";
            return null;
        }
        finally
        {
            window?.Close();
            palette.TestLeaveAi();
            store.DeleteAll(keepPinned: false);
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
