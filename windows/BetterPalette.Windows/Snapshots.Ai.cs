// --snapshot states for the AI ports: AI commands in root search, the translation card, an agent's empty chat,
// and a chat with a screenshot, a tool call and the approval prompt. Made up in the test run's own settings;
// nothing is sent anywhere.

using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] AiStates = { "ai-commands", "translate", "ai-agent", "ai-chat" };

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
        }
    }
}
