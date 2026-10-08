// --snapshot states for the AI Chat window (ChatWindow.cs), off-screen in light and dark: a chat with code, context
// chips waiting, a tool approval and the sidebar (chat-window-light.png, chat-window-dark.png), and Find
// (chat-window-find.png). Made up in the test run's own settings; nothing is sent.

using System.Windows;
using System.Windows.Threading;

namespace BetterPalette;

internal static partial class Snapshots
{
    private static readonly string[] ChatWindowStates = { "chat-window-light", "chat-window-dark", "chat-window-find" };

    private static async Task RunChatWindow(Dispatcher dispatcher, string dir, string? only)
    {
        foreach (var name in ChatWindowStates)
        {
            if (only != null && !only.Split(',').Contains(name)) continue;
            var w = MadeUpChatWindow(name == "chat-window-dark" ? ThemeMode.Dark : ThemeMode.Light);
            if (name == "chat-window-find") w.SetFind("lisbon");
            await Task.Delay(300);
            if (name != "chat-window-find") w.ScrollToEndForSnapshot(); // the theme switch re-templates the scroller
            await Task.Delay(200);
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            w.Snapshot(Path.Combine(dir, $"{name}.png"));
            w.Close();
        }
        ChatStore.Shared.DeleteAll(keepPinned: false);
    }

    private static ChatWindow MadeUpChatWindow(ThemeMode theme)
    {
        var next = Settings.Data.Clone();
        next.AiProvider = "anthropic";
        next.AiModel = "claude-sonnet-5-5";
        Settings.Update(next);
        var store = ChatStore.Shared;
        store.DeleteAll(keepPinned: false);
        store.Save(new SavedChat { Pinned = true, Title = "Trip to Lisbon", Renamed = true }, new[] { new ChatMessage("user", "Plan three days in Lisbon"), new ChatMessage("assistant", "Day 1: Alfama and the castle.") });
        store.Save(new SavedChat(), new[] { new ChatMessage("user", "How do I squash my last three commits?"), new ChatMessage("assistant", "Use `git rebase -i HEAD~3`.") });
        var chat = new AiChat { Creativity = "low", Reasoning = "high" };
        chat.Messages.Add(new ChatMessage("user", "Which neighbourhoods should I stay in, in Lisbon?") { Chips = new[] { new AiContextChip("page", "Lisbon travel guide · 12,480 characters", "…") } });
        chat.Messages.Add(new ChatMessage("assistant", "**Baixa** and **Chiado** are central and flat; **Alfama** is charming but hilly. For a script that lists hotels from the page:\n```python\nfor hotel in hotels:\n    print(hotel.name)\n```\nLisbon's trams reach all three."));
        chat.Messages.Add(new ChatMessage("user", "Save the shortlist to my notes"));
        chat.Messages.Add(new ChatMessage("assistant", "🔧 notes · write_note"));
        chat.ShowApprovalForSnapshot("notes · write_note", "{\"title\":\"Lisbon\",\"text\":\"Baixa, Chiado, Alfama\"}");
        chat.Saved = store.Save(new SavedChat { Title = "Where to stay in Lisbon", Renamed = true }, chat.Messages);
        chat.Chips.Add(new AiContextChip("clipboard", "Clipboard · 214 characters", "…"));
        chat.Chips.Add(new AiContextChip("image", "map.png · 1200×800", Image: ScreenCapture.Png(4, 4, new byte[64])));
        var w = ChatWindow.Open(adopt: chat, draft: "And for food?", show: false);
        w.ThemeMode = theme;
        return w;
    }
}
