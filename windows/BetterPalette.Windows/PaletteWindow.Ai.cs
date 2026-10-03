// The palette's AI commands (macos/Sources/Palette.swift and Providers.swift): Search Selection, AI commands on the
// selection (aicmd:), agents (agent:), Ask AI about the front window / an area / the screen, the translation card,
// and the chat's tool approvals. Same class as PaletteWindow.xaml.cs, split to keep the files readable.
//
// The palette takes the focus on Windows, so reading the selection hides it first and gives the app you were in
// the focus back (SelectionReader); the palette comes back in the chat once the text is in. Replace Selection
// (Shift+↵) pastes the answer over the selection, which is still selected in that app.

using System.Windows.Input;
using BetterPalette.Core;

namespace BetterPalette;

/// <summary>The AI root commands (macos/Sources/Providers.swift): agents, AI commands, Search Selection, screen awareness.</summary>
internal static class AiCatalog
{
    public static void Add(CoreIndex index, SettingsData s)
    {
        foreach (var a in s.Agents.Where(a => a.Name.Trim().Length > 0)) index.Add(Kind.Command, a.Name, "AI Agent", a.Action, "ai agent assistant chat " + a.Name);
        foreach (var c in s.AiCommands.Where(c => c.Name.Trim().Length > 0)) index.Add(Kind.Command, c.Name, "AI · selected text", c.Action, "ai selection " + c.Name);
        index.Add(Kind.Command, "Search Selection", "BetterPalette · selected text or files", "cmd:selection", "selected text explorer files highlight");
        index.Add(Kind.Command, "Ask AI About Screen Area", "AI · screen", "cmd:ai-area", "screenshot vision see look explain image ai capture region snip");
        index.Add(Kind.Command, "Ask AI About Front Window", "AI · screen", "cmd:ai-window", "screenshot vision see look explain window ai");
        index.Add(Kind.Command, "Ask AI About Screen", "AI · screen", "cmd:ai-screen", "screenshot vision see look explain display monitor ai");
    }

    /// <summary>Segoe glyphs for the Mac's SF Symbol names (the default AI commands' and agents'); anything else gets the AI glyph.</summary>
    public static string Glyph(string symbol) => symbol switch
    {
        "checkmark.bubble" => "",
        "wand.and.stars" => "",
        "arrow.down.right.and.arrow.up.left" => "",
        "briefcase" => "",
        "text.append" => "",
        "questionmark.bubble" => "",
        "character.bubble" => "",
        "person.crop.circle.badge.sparkles" => "",
        _ => "",
    };
}

public partial class PaletteWindow
{
    /// <summary>The chat came from an AI command: Shift+↵ replaces the selection rather than pasting.</summary>
    private bool aiReplacesSelection;

    private static AiCommand? AiCommandFor(string action) => Settings.Data.AiCommands.FirstOrDefault(c => c.Action == action);
    private static AiAgent? AgentFor(string action) => Settings.Data.Agents.FirstOrDefault(a => a.Action == action);

    /// <summary>The row glyph for the AI commands, or null.</summary>
    private static string? AiGlyph(string action) => action switch
    {
        "cmd:selection" => "",
        "cmd:ai-area" => "",
        "cmd:ai-window" => "",
        "cmd:ai-screen" => "",
        _ when action.StartsWith("aicmd:", StringComparison.Ordinal) => AiCatalog.Glyph(AiCommandFor(action)?.Symbol ?? ""),
        _ when action.StartsWith("agent:", StringComparison.Ordinal) => AiCatalog.Glyph(AgentFor(action)?.Symbol ?? ""),
        _ => null,
    };

    /// <summary>Runs an AI action from Open(); false when `action` isn't one.</summary>
    private bool OpenAi(string action)
    {
        if (action.StartsWith("cmd:ai:", StringComparison.Ordinal)) { LeaveAgent(); Enter(Mode.Ai); SendAi(action[7..]); return true; }
        if (action == "cmd:ai") { LeaveAgent(); Enter(Mode.Ai); return true; }
        if (action.StartsWith("emoji-ai:", StringComparison.Ordinal)) { FetchAiEmoji(action[9..]); return true; }
        if (action.StartsWith("aicmd:", StringComparison.Ordinal))
        {
            if (AiCommandFor(action) is not { } command) return true;
            RecordChoice(action);
            RunAiCommand(command);
            return true;
        }
        if (action.StartsWith("agent:", StringComparison.Ordinal))
        {
            if (AgentFor(action) is not { } agent) return true;
            RecordChoice(action);
            StartAgent(agent);
            return true;
        }
        switch (action)
        {
            case "cmd:selection":
                RecordChoice(action);
                SearchSelection();
                return true;
            case "cmd:ai-area" or "cmd:ai-window" or "cmd:ai-screen":
                RecordChoice(action);
                AskAboutScreen(action);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Plain Ask AI after an agent chat: drop the agent (and its conversation), as on the Mac.</summary>
    private void LeaveAgent()
    {
        aiReplacesSelection = false;
        if (chat.Agent == null) return;
        chat.Reset();
        chat.Agent = null;
    }

    private bool NeedsProvider()
    {
        if (AiProviders.IsOn(Settings.Data)) return false;
        HidePalette();
        OpenSettingsRequested?.Invoke();
        Hud.Show("Pick an AI provider first (Settings → AI)");
        return true;
    }

    private void ChatUpdate()
    {
        if (Mode == Mode.Ai) RenderChat(); else UpdateFooter();
    }

    // ---- AI commands and agents ---------------------------------------------------------------------

    /// <summary>Runs an AI command on the selection in the app you were in; the answer can replace it (Shift+↵).</summary>
    private void RunAiCommand(AiCommand command)
    {
        if (NeedsProvider()) return;
        var target = previousForeground;
        var app = PreviousAppName() ?? "an app";
        HidePalette();
        SelectionReader.Read(target, Dispatcher, text =>
        {
            if (text.Trim().Length == 0) { Hud.Show($"Select some text in {app} first"); return; }
            ShowPalette(Mode.Ai);
            BeginAiCommand(command, text);
        });
    }

    /// <summary>The chat part of an AI command, once the selection is in (the self-test calls it with a made-up selection).</summary>
    internal Task BeginAiCommand(AiCommand command, string selection)
    {
        chat.Reset();
        chat.Agent = null;
        if (Mode != Mode.Ai) Enter(Mode.Ai);
        aiReplacesSelection = true;
        ModeChipText.Text = command.Name;
        // Placeholders work in prompts; {selection} puts the text there instead of after the prompt.
        var prompt = Placeholders.Expand(command.Prompt, SnippetContext.Live(selection)).Text;
        var task = chat.Send(Placeholders.Uses("selection", command.Prompt) ? prompt : $"{prompt}\n\n---\n{selection}", ChatUpdate);
        RenderChat();
        return task;
    }

    private void StartAgent(AiAgent agent)
    {
        chat.Reset();
        chat.Agent = agent;
        aiReplacesSelection = false;
        if (Mode != Mode.Ai) Enter(Mode.Ai);
        ModeChipText.Text = agent.Name;
        RenderChat();
    }

    // ---- Search Selection -----------------------------------------------------------------------------

    /// <summary>The selected text becomes the search (convert, calculate, bang, web); files copied from Explorer
    /// become file rows with their actions.</summary>
    private void SearchSelection()
    {
        var target = previousForeground;
        HidePalette();
        SelectionReader.Capture(target, Dispatcher, (text, files) =>
        {
            if (files.Count > 0) { ShowPalette(Mode.Files); ShowSelectedFiles(files); return; }
            var t = text.Trim();
            if (t.Length == 0) { Hud.Show("Nothing selected"); return; }
            ShowWithQuery(t.Length > 500 ? t[..500] : t);
        });
    }

    /// <summary>Selected files as file results (the Mac's showDroppedFiles), until you type.</summary>
    internal void ShowSelectedFiles(List<string> files)
    {
        if (Mode != Mode.Files) Enter(Mode.Files);
        ModeChipText.Text = files.Count == 1 ? "Selected File" : $"{files.Count} Files";
        hits = files.Select(FileHit).ToList();
        rows = hits.Select(FileRow).ToList();
        Results.ItemsSource = rows;
        Select(0);
        SelectionChanged();
    }

    // ---- Screen awareness ------------------------------------------------------------------------------

    /// <summary>Ask AI About Front Window / Screen Area / Screen: the screenshot waits in the chat for your question.</summary>
    private void AskAboutScreen(string action)
    {
        if (NeedsProvider()) return;
        var target = previousForeground;
        HidePalette();
        if (action == "cmd:ai-area")
        {
            if (Messages == null) return; // --selftest: no message window
            if (ScreenText.CaptureArea(Messages, Dispatcher, png => AttachScreenshot(ScreenCapture.Fit(png))) is { } problem) Hud.Show(problem);
            return;
        }
        // Let the palette leave the screen (DWM drops the cloaked window on its next frame) before the shot.
        SnippetPaste.After(Dispatcher, 150, () =>
        {
            var shot = action == "cmd:ai-window" ? ScreenCapture.Window(target) ?? ScreenCapture.Monitor(target) : ScreenCapture.Monitor(target);
            if (shot is not { } s) { Hud.Show("Couldn't capture the screen"); return; }
            AttachScreenshot(ScreenCapture.Png(s.Width, s.Height, s.Pixels));
        });
    }

    private void AttachScreenshot(byte[]? png)
    {
        if (png == null) { Hud.Show("Couldn't read that screenshot"); return; }
        ShowPalette(Mode.Ai);
        AttachForNextQuestion(png);
    }

    internal void AttachForNextQuestion(byte[] png)
    {
        if (Mode != Mode.Ai) Enter(Mode.Ai);
        chat.Attachments.Clear();
        chat.Attachments.Add(png);
        Placeholder.Text = "Ask about this screenshot…";
        RenderChat();
    }

    // ---- Chat: footer and tool approvals -----------------------------------------------------------------

    private string ChatFooter() =>
        chat.PendingApproval != null ? "AI · waiting for your OK to run a tool"
        : chat.IsStreaming ? "AI · answering…"
        : $"AI · {AiProviders.Label(Settings.Data.AiProvider)}";

    /// <summary>A tool call waiting for approval: ↵ allows, Ctrl+↵ always allows that tool, Esc denies.</summary>
    private bool HandleApprovalKey(Key key, ModifierKeys mods)
    {
        if (chat.PendingApproval == null) return false;
        if (key == Key.Enter) { chat.AnswerApproval(true, always: mods == ModifierKeys.Control); RenderChat(); return true; }
        if (key == Key.Escape) { chat.AnswerApproval(false); RenderChat(); return true; }
        return false;
    }

    // ---- Translation card ----------------------------------------------------------------------------

    /// <summary>"good morning in french": the card, refreshed when the translation lands while that search is still up.</summary>
    private Hit? TranslationHit(string query) => Translator.RootHit(query, () =>
    {
        if (shown && Mode == Mode.Root && Query == query) Refresh(keepSelection: true);
    });

    // ---- Self-test -------------------------------------------------------------------------------------

    /// <summary>The chat pane as text (runs: bold, code, the rest), with the footer's left text.</summary>
    internal string TestChatText() =>
        string.Concat(ChatText.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)).Replace("\n", " ") + " | " + ChatFooter();

    internal AiChat TestChat => chat;

    internal void TestRenderChat() => RenderChat();

    internal string TestModeChip => ModeChipText.Text;

    internal string TestMode => Mode.Id();

    internal int TestRowCount => rows.Count;

    /// <summary>The Ctrl+K titles in the chat, e.g. "Replace Selection [Shift+↵]".</summary>
    internal List<string> TestChatActions() => ChatActions().Select(a => $"{a.Title} [{a.Shortcut}]").ToList();

    /// <summary>Opens an AI root command by action without the palette on screen: agents, and the provider check.</summary>
    internal void TestOpenAgent(string action)
    {
        if (AgentFor(action) is { } agent) StartAgent(agent);
    }

    internal bool TestApprovalKey(Key key, ModifierKeys mods) => HandleApprovalKey(key, mods);

    internal void TestLeaveAi()
    {
        LeaveAgent();
        chat.Reset();
        chat.Attachments.Clear();
        Enter(Mode.Root);
    }

    // "Ask AI for emoji" (the Mac's fetchAIEmoji, macos/Sources/Palette.swift): picks for what the names don't cover
    // ("celebrating a launch"), kept for the session per query and shown first in the grid.
    private readonly Dictionary<string, List<string>> aiEmoji = new(StringComparer.OrdinalIgnoreCase);

    private static bool AiAvailable()
    {
        var provider = AiProviders.Normalize(Settings.Data.AiProvider);
        return provider != "none" && ManagedPolicy.Current.AiBlockReason(provider) == null;
    }

    internal async void FetchAiEmoji(string q)
    {
        string answer;
        try { answer = await AiChat.Quick($"List up to 8 emoji that best express: {q}. Reply with only the emoji characters separated by spaces."); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or InvalidOperationException or InvalidDataException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (!Settings.IsTestRun) Hud.Show("Couldn't ask AI: " + e.Message);
            return;
        }
        var picks = answer.Split(new[] { ' ', ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Where(IsEmoji).Distinct().Take(8).ToList();
        aiEmoji[q.Trim()] = picks;
        if (picks.Count == 0 && !Settings.IsTestRun) Hud.Show("No emoji suggestions");
        if (Mode == Mode.Emoji) Refresh();
    }

    /// <summary>A pictograph, not a word or a digit the model added ("1.", "Sure").</summary>
    private static bool IsEmoji(string s) => s.EnumerateRunes().Any(r => r.Value >= 0x1F000 || r.Value is >= 0x2190 and <= 0x2BFF);

    internal IReadOnlyList<string> TestAiEmoji(string q) => aiEmoji.GetValueOrDefault(q) ?? new List<string>();
}
