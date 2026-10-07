// The palette's side of the AI Chat window (ChatWindow.cs): Move to Chat Window (Ctrl+J in a chat) hands the
// conversation over as it is, mid-answer included, with what was typed; the "AI Chat" root command opens the window.

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>Tests and snapshots: open the window off-screen instead of showing it.</summary>
    internal static bool ChatWindowOffscreen { get; set; }

    private void MoveToChatWindow()
    {
        SaveChatIfDone();
        var moving = chat;
        var draft = aiView == AiView.Chat ? Query : "";
        chat = new AiChat(); // the palette starts afresh; the old chat lives on in the window
        aiReplacesSelection = false;
        if (Mode == Mode.Ai) { SetQuery(""); RenderChat(); }
        HidePalette();
        ChatWindow.Open(adopt: moving, draft: draft, show: !ChatWindowOffscreen && !Settings.IsTestRun);
    }

    private void OpenChatWindow()
    {
        HidePalette();
        ChatWindow.Open(show: !ChatWindowOffscreen && !Settings.IsTestRun);
    }

    internal void TestMoveToChatWindow() => MoveToChatWindow();
}
