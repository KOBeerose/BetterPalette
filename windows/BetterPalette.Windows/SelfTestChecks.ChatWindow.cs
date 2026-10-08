// Self-test checks for the AI Chat window (ChatWindow.cs): never created at startup, Move to Chat Window hands the
// palette's conversation over (mid-answer too), sending, editing, find, branch, an attached file, always on top, and
// that closing it releases the window. Off-screen, against scripts/fixtures/ai_chat_mock.py.

using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void ChatWindowChecks(Action<string, Func<string?>> Check, PaletteWindow palette, bool openedAtStart)
    {
        Check("ai chat window: lazy, Move to Chat Window, send, edit, find, branch, attach, always on top, released on close (against the mock)", () =>
        {
            if (openedAtStart) return "the chat window existed before anything opened it";
            return ChatWindowAgainstMock(palette);
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference BareWindow(bool fluent)
    {
        var w = new System.Windows.Window { Left = -20000, Top = -20000, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Width = 100, Height = 100 };
        if (fluent) w.ThemeMode = System.Windows.ThemeMode.System;
        w.Show();
        w.Close();
        return new WeakReference(w);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Fresh(Action<ChatWindow> act)
    {
        var w = ChatWindow.Open(show: false);
        act(w);
        Pump(Task.Delay(200), TimeSpan.FromSeconds(1));
        w.Close();
        return new WeakReference(w);
    }

    private static bool FreshLeaks(Action<ChatWindow> act) => Leaks(Fresh(act));

    private static bool BareWindowLeaks(bool fluent) => Leaks(BareWindow(fluent));

    private static bool Leaks(WeakReference weak)
    {
        for (int i = 0; i < 5 && weak.IsAlive; i++)
        {
            Pump(Task.Delay(100), TimeSpan.FromSeconds(1));
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return weak.IsAlive;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CloseChatWindow()
    {
        var w = ChatWindow.Current!;
        var weak = new WeakReference(w);
        w.Close();
        return weak;
    }

    private static string? ChatWindowAgainstMock(PaletteWindow palette)
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var store = ChatStore.Shared;
        var timeout = TimeSpan.FromSeconds(40);
        var text = Path.Combine(Path.GetTempPath(), $"bp-chat-window-{Environment.ProcessId}.txt");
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
            next.Agents = new();
            next.WindowsAiFeatureModels = new() { [AiFeatures.Chat] = "chat-model" };
            next.WindowsAiChatAlwaysOnTop = false;
            Settings.Update(next);
            palette.TestLeaveAi();

            // ---- Move to Chat Window: the conversation and the draft go over, the palette starts afresh ----
            var first = palette.TestChat;
            palette.TestSend("hello window");
            if (!PumpUntil(() => !first.IsStreaming && first.Messages.Count == 2 && first.LastAnswer.Length > 0, timeout)) return "first answer";
            palette.TestType("a draft");
            if (!palette.TestAiActions().Contains("Move to Chat Window [Ctrl+J]")) return "no Move to Chat Window: " + string.Join(", ", palette.TestAiActions());
            palette.TestKey(Key.J, ModifierKeys.Control);
            var w = ChatWindow.Current;
            if (w == null) return "Ctrl+J opened no window";
            if (!ReferenceEquals(w.Chat, first) || palette.TestChat.Messages.Count != 0 || ReferenceEquals(palette.TestChat, first)) return "the chat wasn't handed over";
            if (w.Composer != "a draft" || !w.HeaderText.StartsWith("hello window | ", StringComparison.Ordinal)) return $"window: “{w.Composer}” {w.HeaderText}";
            if (!w.ListTitles().Contains("hello window")) return "sidebar: " + string.Join(", ", w.ListTitles());

            // ---- Sending from the window: its feature's model for a new chat, saved when the answer ends ----
            w.StartNew();
            w.Composer = "from the window";
            w.SendNow();
            if (!PumpUntil(() => !w.Chat.IsStreaming && w.Chat.Messages.Count == 2 && w.Chat.LastAnswer.Length > 0, timeout)) return "window answer";
            if (!w.Chat.LastAnswer.Contains("model=chat-model", StringComparison.Ordinal)) return "window model: " + w.Chat.LastAnswer;
            if (!PumpUntil(() => w.Chat.Saved != null, timeout) || store.Count != 2) return $"not saved: {store.Count}";
            var windowChat = w.Chat.Saved!.Id;
            w.Composer = "second question";
            w.SendNow();
            if (!PumpUntil(() => !w.Chat.IsStreaming && w.Chat.Messages.Count == 4 && w.Chat.LastAnswer.Length > 0, timeout)) return "second answer";
            // Edit (↑ in an empty box, or the pencil): the question and what follows are replaced.
            w.BeginEdit(2);
            if (!w.IsEditing || w.Composer != "second question") return "edit";
            w.Composer = "second, edited";
            w.SendNow();
            if (!PumpUntil(() => !w.Chat.IsStreaming && w.Chat.Messages.Count == 4 && w.Chat.LastAnswer.EndsWith("last=second, edited", StringComparison.Ordinal), timeout)) return "edit and re-run: " + w.Chat.LastAnswer;
            if (!PumpUntil(() => store.Load(windowChat)?.Messages.ElementAtOrDefault(2)?.Content == "second, edited", timeout)) return "the edit wasn't saved";
            // Find.
            w.SetFind("edited");
            if (w.FindCount < 2) return "find: " + w.FindCount;
            w.StepFind(1);
            if (w.FindIndex != 1) return "find next";
            w.CloseFind();
            // Branch from the first question.
            w.Branch(0);
            if (w.Chat.Messages.Count != 2 || store.Count != 3 || !w.ListTitles().Contains("from the window (branch)")) return "branch: " + string.Join(", ", w.ListTitles());
            // An attached text file goes as context, shown as a chip until sent.
            File.WriteAllText(text, "The secret word is pelican.");
            w.AddContext(text);
            if (w.ChipTexts().SingleOrDefault()?.StartsWith("📄 bp-chat-window-", StringComparison.Ordinal) != true) return "chip: " + string.Join(", ", w.ChipTexts());
            w.Composer = "what is in the file?";
            w.SendNow();
            if (!PumpUntil(() => !w.Chat.IsStreaming && w.Chat.Messages.Count == 4 && w.Chat.LastAnswer.Length > 0, timeout)) return "file answer";
            if (!w.Chat.LastAnswer.Contains("context=file", StringComparison.Ordinal) || w.ChipTexts().Count != 0) return "file context: " + w.Chat.LastAnswer;
            // A handed-over chat still streaming keeps streaming in the window, and is saved there when it ends.
            palette.TestSend("streaming handover");
            palette.TestMoveToChatWindow();
            var moved = w.Chat;
            if (!PumpUntil(() => !moved.IsStreaming && moved.Messages.Count == 2 && moved.LastAnswer.Length > 0 && moved.Saved != null, timeout)) return $"mid-answer handover: streaming {moved.IsStreaming}, {moved.Messages.Count} messages, saved {moved.Saved != null}, same {ReferenceEquals(moved, palette.TestChat)}, answer {moved.LastAnswer}";
            if (store.Find(moved.Saved!.Id)?.Title != "streaming handover") return "handover not saved";
            // Always on top: the window and the setting.
            w.SetAlwaysOnTop(true);
            if (!w.Topmost || !Settings.Data.WindowsAiChatAlwaysOnTop) return "always on top";
            w.SetAlwaysOnTop(false);
            w = null!; // no reference of ours keeps it alive

            // ---- Closing releases it ----
            var weak = CloseChatWindow();
            if (ChatWindow.Current != null) return "still current after closing";
            for (int i = 0; i < 5 && weak.IsAlive; i++)
            {
                Pump(Task.Delay(100), TimeSpan.FromSeconds(1));
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            if (weak.IsAlive) return $"the closed window is still in memory (a bare window: {BareWindowLeaks(false)}, with Fluent: {BareWindowLeaks(true)}, a fresh chat window: {FreshLeaks(x => x.StartNew())})";
            Notes["chatWindow"] = "handover, send, edit, find, branch, attach, released on close";
            return null;
        }
        finally
        {
            ChatWindow.Current?.Close();
            try { File.Delete(text); } catch (IOException) { }
            palette.TestLeaveAi();
            store.DeleteAll(keepPinned: false);
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
