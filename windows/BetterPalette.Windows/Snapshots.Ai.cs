// --snapshot states for the AI ports: AI commands in root search, the translation card, an agent's empty chat,
// and a chat with a screenshot, a tool call and the approval prompt. Made up in the test run's own settings;
// nothing is sent anywhere.

using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] AiStates = { "ai-commands", "translate", "ai-agent", "ai-chat", "ai-code", "ai-chats", "ai-models", "translator", "translator-languages", "ai-find", "ai-deleted", "ai-creativity", "ai-edit" };

    private static async Task RunAi(PaletteWindow palette, Dispatcher dispatcher, string dir, string? only)
    {
        foreach (var name in AiStates)
        {
            if (only != null && !only.Split(',').Contains(name)) continue;
            palette.SnapshotAi(name);
            await Task.Delay(300);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save(palette, Path.Combine(dir, $"palette-{name}.png"));
        }
        palette.TestLeaveAi();
        await RunChatWindow(dispatcher, dir, only); // Snapshots.ChatWindow.cs
    }
}

public partial class PaletteWindow
{
    internal void SnapshotAi(string state)
    {
        TestLeaveAi();
        var next = Settings.Data.Clone();
        next.AiProvider = "anthropic";
        if (next.Agents.Count == 0) next.Agents.Add(new AiAgent { Name = "Editor", Instructions = "You edit my drafts: plain words, short sentences, no filler.", Model = "claude-haiku-5" });
        Settings.Update(next);
        switch (state)
        {
            case "ai-commands":
                SnapshotState("make", false);
                break;
            case "translate":
                Translator.Parse("x in french"); // the language table, now rather than in the background
                Translator.Seed(new Translator.Request("good morning", "fr"), "Bonjour");
                SnapshotState("good morning in french", false);
                break;
            case "ai-agent":
                StartAgent(Settings.Data.Agents[0]);
                break;
            case "ai-chat":
                Enter(Mode.Ai);
                chat.Messages.Add(new ChatMessage("user", "What's wrong in this dialog?", new[] { ScreenCapture.Png(8, 8, new byte[8 * 8 * 4]) }));
                chat.Messages.Add(new ChatMessage("assistant", "The **Save** button is disabled because the name field is empty.\n\n🔧 files · read_file ✓\n\nThe log says `name is required`."));
                chat.Messages.Add(new ChatMessage("user", "Fix it in config.json"));
                chat.Messages.Add(new ChatMessage("assistant", "\n\n🔧 files · write_file"));
                chat.ShowApprovalForSnapshot("files · write_file", "{\"content\":\"{\\\"name\\\": \\\"draft\\\"}\",\"path\":\"C:\\\\Users\\\\me\\\\config.json\"}");
                RenderChat();
                break;
            case "ai-code":
                Enter(Mode.Ai);
                chat.Messages.Add(new ChatMessage("user", "How do I list the ten biggest files in a folder?"));
                chat.Messages.Add(new ChatMessage("assistant", "In **PowerShell**:\n```powershell\nGet-ChildItem -Recurse -File |\n  Sort-Object Length -Descending |\n  Select-Object -First 10 FullName, Length\n```\nOr in `cmd`, by size:\n```\ndir /s /o-s\n```\nThe first one also gives you the full paths."));
                RenderChat();
                OpenActions();
                break;
            case "ai-chats":
                ChatStore.Shared.DeleteAll(keepPinned: false);
                var answer = new ChatMessage("assistant", "Use `git rebase -i` and mark the commits as fixup.");
                ChatStore.Shared.AgeForSnapshot(ChatStore.Shared.Save(new SavedChat(), new[] { new ChatMessage("user", "How do I squash my last three commits?"), answer }).Id, 3);
                ChatStore.Shared.Save(new SavedChat { AgentName = "Editor" }, new[] { new ChatMessage("user", "Tighten this paragraph about the launch"), new ChatMessage("assistant", "The launch went well: sign-ups doubled in a week.") });
                ChatStore.Shared.Save(new SavedChat { Pinned = true, Title = "Trip to Lisbon", Renamed = true }, new[] { new ChatMessage("user", "Plan three days in Lisbon"), new ChatMessage("assistant", "Day 1: Alfama and the castle. Day 2: Belém. Day 3: Sintra.") });
                ChatStore.Shared.Save(new SavedChat(), new[] { new ChatMessage("user", "What's the difference between a mutex and a semaphore?"), new ChatMessage("assistant", "A mutex has one owner; a semaphore counts permits.") });
                ShowAiView(AiView.History);
                break;
            case "ai-models":
                next = Settings.Data.Clone();
                next.AiModels = new() { "claude-opus-5", "claude-haiku-5" };
                next.ExtraProviders = new() { new AiProviderConfig { Name = "Local", Provider = "ollama", Models = new() { "llama3.2", "qwen2.5-coder" } } };
                Settings.Update(next);
                Enter(Mode.Ai);
                chat.Model = "llama3.2@Local";
                ShowAiView(AiView.Models, AiView.Chat);
                break;
            case "translator":
                next = Settings.Data.Clone();
                next.TranslatorLanguages = new() { "fr", "es", "de" };
                Settings.Update(next);
                Translator.Seed(new Translator.Request("Where is the nearest train station?", "fr"), "Où se trouve la gare la plus proche ?");
                OpenTranslator();
                SetQuery("Where is the nearest train station?");
                TranslateNow();
                break;
            case "translator-languages":
                OpenTranslator();
                ShowAiView(AiView.Languages, AiView.Translate);
                break;
            case "ai-find" or "ai-edit" or "ai-creativity":
                // Chat depth (PaletteWindow.ChatDepth.cs): Find with its highlights, Edit, the creativity list.
                Enter(Mode.Ai);
                chat.Messages.Add(new ChatMessage("user", "Which is faster for lookups, a list or a set?"));
                chat.Messages.Add(new ChatMessage("assistant", "A **set**: lookups take constant time on average, while a list checks each item in turn. Use a list when order matters or items repeat."));
                chat.Messages.Add(new ChatMessage("user", "And for a sorted list?"));
                chat.Messages.Add(new ChatMessage("assistant", "A sorted list allows binary search, so a lookup takes logarithmic time: still slower than a set, but the list keeps its order."));
                chat.Creativity = "low";
                chat.Reasoning = "high";
                if (state == "ai-find") { OpenFind(); SetQuery("list"); Refresh(); StepFind(1); }
                else if (state == "ai-edit") BeginEdit(2);
                else ShowOptions("creativity");
                break;
            case "ai-deleted":
                ChatStore.Shared.DeleteAll(keepPinned: false);
                var gone = ChatStore.Shared.Save(new SavedChat(), new[] { new ChatMessage("user", "Draft a reply to the landlord"), new ChatMessage("assistant", "Thanks for the notice. I'll be home on Tuesday after 5 pm.") });
                ChatStore.Shared.Delete(gone.Id);
                ChatStore.Shared.AgeDeletedForTest(gone.Id, 12);
                var recent = ChatStore.Shared.Save(new SavedChat(), new[] { new ChatMessage("user", "Explain this regex: ^\\d{3}-\\d{4}$"), new ChatMessage("assistant", "Three digits, a dash, four digits, and nothing else.") });
                ChatStore.Shared.Delete(recent.Id);
                historyFilter = ChatStore.Filter.Deleted;
                ShowAiView(AiView.History);
                break;
        }
    }
}
