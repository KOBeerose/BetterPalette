// Self-test checks for chat depth (Windows first): creativity and reasoning on the wire per provider and model, the
// default model per feature, edit and re-run, branch and duplicate, find in chat, archive and Recently Deleted (with
// the 30-day purge), against scripts/fixtures/ai_chat_mock.py on 127.0.0.1 (it echoes what each request carried).

using System.Text.Json.Nodes;
using System.Windows.Input;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void ChatDepthChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        ChatWindowChecks(Check, palette, ChatWindow.Current != null); // SelfTestChecks.ChatWindow.cs
        AiContextChecks(Check, palette); // SelfTestChecks.AiContext.cs
        AiToolChecks(Check); // SelfTestChecks.AiTools.cs
        McpExtrasChecks(Check, palette); // SelfTestChecks.McpExtras.cs
        Check("ai: creativity and reasoning effort on the wire (OpenAI-compatible, Anthropic by model, Ollama)", () =>
        {
            string Sent(string provider, string model, string creativity, string effort, int max = 2048)
            {
                var body = new JsonObject { ["model"] = model, ["max_tokens"] = max };
                AiTuning.Apply(body, provider, model, creativity, effort);
                body.Remove("model");
                return body.ToJsonString();
            }
            var checks = new (string Got, string Want)[]
            {
                (Sent("openai", "gpt-4o", "", ""), "{\"max_tokens\":2048}"),
                (Sent("openai", "o3", "high", "medium"), "{\"max_tokens\":2048,\"temperature\":1.35,\"reasoning_effort\":\"medium\"}"),
                (Sent("ollama", "llama3.2", "none", "high"), "{\"max_tokens\":2048,\"options\":{\"temperature\":0}}"),
                // Claude 5 and 4.7+: effort with adaptive thinking; never a temperature.
                (Sent("anthropic", "claude-sonnet-5-5", "high", "high"), "{\"max_tokens\":16000,\"thinking\":{\"type\":\"adaptive\"},\"output_config\":{\"effort\":\"high\"}}"),
                (Sent("anthropic", "claude-opus-4-8", "maximum", ""), "{\"max_tokens\":2048}"),
                // 4.6: a temperature without thinking; adaptive with effort.
                (Sent("anthropic", "claude-opus-4-6", "low", ""), "{\"max_tokens\":2048,\"temperature\":0.25}"),
                (Sent("anthropic", "claude-sonnet-4-6", "low", "low"), "{\"max_tokens\":16000,\"thinking\":{\"type\":\"adaptive\"},\"output_config\":{\"effort\":\"low\"}}"),
                // Older models: a thinking budget below max_tokens, and no temperature alongside it.
                (Sent("anthropic", "claude-haiku-4-5", "high", "medium"), "{\"max_tokens\":10240,\"thinking\":{\"type\":\"enabled\",\"budget_tokens\":6144}}"),
                (Sent("anthropic", "claude-3-5-sonnet-latest", "medium", ""), "{\"max_tokens\":2048,\"temperature\":0.5}"),
            };
            foreach (var (got, want) in checks) if (got != want) return $"{got} ≠ {want}";
            if (AiTuning.Normalize("HIGH", AiTuning.Efforts) != "high" || AiTuning.Normalize("extreme", AiTuning.Efforts) != "") return "normalize";
            if (AiTuning.Describe("low", "high") != "creativity low · reasoning high" || AiTuning.Describe("", "") != "") return "describe";
            return null;
        });

        Check("chat store: Recently Deleted (soft delete, restore, 30-day purge), archive, context names only", () =>
        {
            var store = ChatStore.Shared;
            store.DeleteAll(keepPinned: false);
            var q = new ChatMessage("user", "with context") { Chips = new[] { new AiContextChip("clipboard", "Clipboard · 6 characters", "SECRET-CLIP") } };
            var a = store.Save(new SavedChat { Creativity = "low", Reasoning = "high" }, new List<ChatMessage> { q, new("assistant", "ok") });
            var b = store.Save(new SavedChat(), new List<ChatMessage> { new("user", "second"), new("assistant", "ok") });
            var raw = File.ReadAllText(ChatStore.FileFor(a.Id));
            if (raw.Contains("SECRET-CLIP", StringComparison.Ordinal) || !raw.Contains("Clipboard · 6 characters", StringComparison.Ordinal)) return "context: the text was kept, or not its name";
            if (store.Load(a.Id)!.Messages[0].Context?.SingleOrDefault() != "Clipboard · 6 characters" || store.Load(a.Id)!.Chat.Creativity != "low") return "context name or creativity not saved";
            store.SetArchived(b.Id, true);
            if (store.List().Count != 1 || store.List(ChatStore.Filter.Archived).SingleOrDefault()?.Id != b.Id || store.Count != 2) return "archive";
            store.Delete(a.Id);
            if (store.List().Count != 0 || store.List(ChatStore.Filter.Deleted).SingleOrDefault()?.Id != a.Id || store.Count != 1 || !File.Exists(ChatStore.FileFor(a.Id))) return "soft delete";
            if (store.Search("context", ChatStore.Filter.Deleted).Count != 1 || store.Search("context").Count != 0) return "search by filter";
            store.Restore(a.Id);
            if (store.List().SingleOrDefault()?.Id != a.Id || store.Find(a.Id)!.IsDeleted) return "restore";
            store.Delete(a.Id);
            store.Delete(b.Id);
            store.AgeDeletedForTest(a.Id, 31);
            store.AgeDeletedForTest(b.Id, 29);
            store.Unload(); // as at the next start: the purge runs when the index is read
            if (store.List(ChatStore.Filter.Deleted).Select(c => c.Id).SingleOrDefault() != b.Id || File.Exists(ChatStore.FileFor(a.Id))) return "30-day purge";
            if (store.MoveAllToDeleted(keepPinned: true) != 0 || store.EmptyDeleted() != 1 || File.Exists(ChatStore.FileFor(b.Id))) return "empty Recently Deleted";
            return null;
        });

        Check("ai: chat depth in the palette (feature models, creativity, edit, branch, find, archive, Recently Deleted) against the mock", () => ChatDepthAgainstMock(palette));
    }

    private static string? ChatDepthAgainstMock(PaletteWindow palette)
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var store = ChatStore.Shared;
        var chat = palette.TestChat;
        var timeout = TimeSpan.FromSeconds(40);
        bool Done(int count) => PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == count && chat.LastAnswer.Length > 0, timeout);
        string Rows() => string.Join(" ; ", palette.TestAiRows());
        try
        {
            store.DeleteAll(keepPinned: false);
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.McpServers = new();
            next.SkillFolders = new();
            next.AiMemory = false;
            next.AiProfile = "";
            next.AiChatHistory = true;
            next.EscapeCloses = false;
            next.Agents = new();
            next.WindowsAiFeatureModels = new() { [AiFeatures.QuickAi] = "quick-model", [AiFeatures.Commands] = "commands-model", [AiFeatures.Translator] = "translator-model" };
            Settings.Update(next);
            palette.TestLeaveAi();
            palette.TestResetHistoryFilter();

            // ---- Default model per feature ----
            palette.TestSend("first question");
            if (!Done(2) || !chat.LastAnswer.Contains("model=quick-model temperature=- reasoning=-", StringComparison.Ordinal)) return "quick ai model: " + chat.LastAnswer;
            var translated = PumpResult(AiChat.Quick("say hi", feature: AiFeatures.Translator));
            if (!translated.Contains("model=translator-model", StringComparison.Ordinal)) return "translator model: " + translated;
            if (!PumpResult(AiChat.Quick("say hi")).Contains("model=quick-model", StringComparison.Ordinal)) return "quick helper model";
            var first = chat.Saved!.Id;

            // ---- Creativity and reasoning: picked from Ctrl+K, sent, shown, saved with the chat ----
            if (!palette.TestRunAction("Creativity…") || palette.TestAiView != "Options") return "creativity view: " + palette.TestAiView;
            var options = palette.TestAiRows();
            int high = options.FindIndex(r => r.StartsWith("High |", StringComparison.Ordinal));
            if (options.Count != 6 || !options[0].EndsWith("| Current", StringComparison.Ordinal) || high < 0) return "creativity rows: " + Rows();
            palette.TestSelect(high);
            palette.TestKey(Key.Enter);
            if (chat.Creativity != "high" || palette.TestAiView != "Chat") return "creativity pick";
            palette.TestRunAction("Reasoning Effort…");
            palette.TestType("high");
            palette.TestSelect(0);
            palette.TestKey(Key.Enter);
            if (chat.Reasoning != "high" || !palette.TestFooter.EndsWith("creativity high · reasoning high", StringComparison.Ordinal)) return "reasoning pick: " + palette.TestFooter;
            if (store.Find(first) is not { Creativity: "high", Reasoning: "high" }) return "tuning not saved with the chat";
            palette.TestSend("second question");
            if (!Done(4) || !chat.LastAnswer.Contains("temperature=1.35 reasoning=high", StringComparison.Ordinal)) return "tuning on the wire: " + chat.LastAnswer;

            // ---- Edit the last question (Ctrl+E): it and its answer go, the edited one is asked ----
            palette.TestType("a draft");
            if (!palette.TestKey(Key.E, ModifierKeys.Control) || palette.TestAiView != "Edit" || palette.TestQueryText != "second question" || palette.TestModeChip != "Edit question 2") return $"edit: {palette.TestAiView} “{palette.TestQueryText}” {palette.TestModeChip}";
            palette.TestType("second question, edited");
            palette.TestKey(Key.Enter);
            if (!Done(4) || chat.Messages[2].Content != "second question, edited" || !chat.LastAnswer.EndsWith("last=second question, edited", StringComparison.Ordinal)) return "edit and re-run: " + chat.LastAnswer;
            if (palette.TestAiView != "Chat" || palette.TestQueryText != "a draft") return $"after the edit: {palette.TestAiView} “{palette.TestQueryText}”";
            if (store.Load(first)!.Messages.Count != 4 || store.Load(first)!.Messages[2].Content != "second question, edited") return "the edit wasn't saved";
            // Esc in Edit goes back with nothing changed.
            palette.TestKey(Key.E, ModifierKeys.Control);
            palette.TestKey(Key.Escape);
            if (palette.TestAiView != "Chat" || chat.Messages.Count != 4 || palette.TestQueryText != "a draft") return "Esc in Edit";
            palette.TestType("");

            // ---- Questions list: edit an earlier one, or branch from it ----
            if (!palette.TestRunAction("Edit or Branch a Question…") || palette.TestAiView != "Questions") return "questions view";
            if (Rows() is var q && (!q.StartsWith("first question | echo ", StringComparison.Ordinal) || palette.TestAiRows().Count != 2)) return "questions: " + Rows();
            palette.TestSelect(0);
            if (string.Join(", ", palette.TestAiActions()) != "Edit and Ask Again [↵], Branch Chat from Here [Ctrl+B], Copy Question [Ctrl+Shift+C]") return "question actions: " + string.Join(", ", palette.TestAiActions());
            palette.TestKey(Key.B, ModifierKeys.Control);
            if (store.Count != 2 || chat.Saved?.Id == first || chat.Messages.Count != 2 || chat.Saved?.Title != "first question (branch)" || chat.Creativity != "high") return $"branch: {store.Count} chats, {chat.Messages.Count} messages, {chat.Saved?.Title}";
            if (store.Load(first)!.Messages.Count != 4) return "the branch changed the original";
            var branch = chat.Saved!.Id;
            palette.TestRunAction("Duplicate Chat");
            if (store.Count != 3 || chat.Saved?.Title != "first question (branch) (copy)" || chat.Messages.Count != 2) return "duplicate: " + chat.Saved?.Title;
            var copy = chat.Saved!.Id;

            // ---- Find (Ctrl+F): highlights, next and previous, Esc back ----
            palette.TestKey(Key.F, ModifierKeys.Control);
            if (palette.TestAiView != "Find" || palette.TestModeChip != "Find in Chat") return "find view";
            palette.TestType("question");
            int matches = palette.TestFindCount;
            if (palette.TestFindInvisibleText) return "find left text without a colour";
            if (matches < 2 || palette.TestFindIndex != 0 || palette.TestFooter != $"1 of {matches} matches") return $"find: {matches} {palette.TestFooter}";
            palette.TestKey(Key.Enter);
            if (palette.TestFindIndex != 1) return "next match";
            palette.TestKey(Key.Enter, ModifierKeys.Shift);
            palette.TestKey(Key.Enter, ModifierKeys.Shift);
            if (palette.TestFindIndex != matches - 1) return "previous match wraps";
            palette.TestType("zebra-not-there");
            if (palette.TestFindCount != 0 || palette.TestFooter != "No matches") return "no matches";
            palette.TestKey(Key.Escape);
            if (palette.TestAiView != "Chat" || palette.TestFindCount != 0) return "Esc in find";

            // ---- AI Chats: archive (Ctrl+E), Tab to Archived and Recently Deleted, restore ----
            palette.TestKey(Key.H, ModifierKeys.Control);
            palette.TestType("copy");
            palette.TestSelect(0);
            var listActions = string.Join(", ", palette.TestAiActions());
            if (listActions != "Open Chat [↵], Rename… [Ctrl+R], Pin [Ctrl+P], Archive [Ctrl+E], Delete [Ctrl+D], New Chat [Ctrl+N], Delete All Unpinned Chats [Ctrl+Shift+D], Show Archived and Recently Deleted") return "list actions: " + listActions;
            palette.TestKey(Key.E, ModifierKeys.Control);
            if (store.Find(copy)?.Archived != true || store.CountOf(ChatStore.Filter.Active) != 2) return "archive: " + Rows();
            palette.TestType("");
            palette.TestKey(Key.Tab);
            if (palette.TestHistoryFilter != "Archived" || palette.TestModeChip != "Archived Chats" || palette.TestAiRows().Count != 1 || !palette.TestAiRows()[0].StartsWith("first question (branch) (copy)", StringComparison.Ordinal)) return "archived list: " + Rows();
            palette.TestSelect(0);
            palette.TestKey(Key.D, ModifierKeys.Control);
            if (store.Find(copy)?.IsDeleted != true || !File.Exists(ChatStore.FileFor(copy))) return "delete from archived";
            palette.TestKey(Key.Tab);
            if (palette.TestHistoryFilter != "Deleted" || palette.TestAiRows().Count != 1 || !palette.TestAiRows()[0].EndsWith("| 30 days left", StringComparison.Ordinal)) return "recently deleted: " + Rows();
            palette.TestSelect(0);
            if (!string.Join(", ", palette.TestAiActions()).StartsWith("Restore Chat [↵], Delete Permanently [Ctrl+D], Empty Recently Deleted [Ctrl+Shift+D]", StringComparison.Ordinal)) return "deleted actions: " + string.Join(", ", palette.TestAiActions());
            palette.TestKey(Key.Enter);
            if (store.Find(copy) is not { IsDeleted: false, Archived: false } || palette.TestAiRows().Count != 1) return "restore: " + Rows();
            palette.TestKey(Key.Tab);
            if (palette.TestHistoryFilter != "Active" || palette.TestAiRows().Count != 3) return "back to the chats: " + Rows();
            // Delete All Unpinned moves them to Recently Deleted; Empty Recently Deleted removes the files.
            palette.TestKey(Key.D, ModifierKeys.Control | ModifierKeys.Shift);
            if (store.CountOf(ChatStore.Filter.Deleted) != 3 || store.Count != 0 || !File.Exists(ChatStore.FileFor(branch))) return "delete all unpinned";
            palette.TestKey(Key.Tab);
            palette.TestKey(Key.Tab);
            palette.TestKey(Key.D, ModifierKeys.Control | ModifierKeys.Shift);
            if (store.CountOf(ChatStore.Filter.Deleted) != 0 || File.Exists(ChatStore.FileFor(branch)) || File.Exists(ChatStore.FileFor(first))) return "empty recently deleted";
            palette.TestResetHistoryFilter();
            palette.TestLeaveAi();

            // ---- AI commands use their feature's model ----
            var run = palette.BeginAiCommand(new AiCommand { Name = "Fix", Prompt = "Fix the text below" }, "teh text");
            if (!Pump(run, timeout) || !chat.LastAnswer.Contains("model=commands-model", StringComparison.Ordinal)) return "commands model: " + chat.LastAnswer;
            palette.TestLeaveAi();

            // ---- Anthropic: adaptive thinking with effort, streamed (thinking deltas are left out of the answer) ----
            next = Settings.Data.Clone();
            next.AiProvider = "anthropic";
            next.AiBaseUrl = $"http://127.0.0.1:{port}";
            next.AiModel = "claude-sonnet-5-5";
            next.WindowsAiFeatureModels = new();
            Settings.Update(next);
            var claude = new AiChat { Reasoning = "high", Creativity = "high" };
            if (!Pump(claude.Send("think hard", () => { }), timeout)) return "anthropic timed out";
            if (!claude.LastAnswer.StartsWith("echo model=claude-sonnet-5-5 temperature=- reasoning=- thinking=adaptive effort=high max_tokens=16000", StringComparison.Ordinal) || claude.LastAnswer.Contains("hmm", StringComparison.Ordinal)) return "anthropic: " + claude.LastAnswer;
            var old = new AiChat { Model = "claude-haiku-4-5", Reasoning = "low" };
            if (!Pump(old.Send("think a little", () => { }), timeout) || !old.LastAnswer.Contains("thinking=enabled:2048 effort=- max_tokens=6144", StringComparison.Ordinal)) return "anthropic budget: " + old.LastAnswer;
            Notes["chatDepth"] = "edit, branch, duplicate, find, archive, Recently Deleted, tuning, feature models";
            return null;
        }
        finally
        {
            palette.TestResetHistoryFilter();
            palette.TestLeaveAi();
            store.DeleteAll(keepPinned: false);
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
