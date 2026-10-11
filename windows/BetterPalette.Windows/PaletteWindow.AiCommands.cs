// AI commands in the palette, Windows first (ROADMAP 6.10, AiCommandExtras.cs): Quick Fix in place (the answer pasted
// over the selection without the palette coming up), and the answer's changes against the selection, marked word by
// word (removed: struck through in red; added: green), Ctrl+Shift+H to show the answer as it is.

using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>The selection an AI command ran on: what its answer is compared with.</summary>
    private string aiCommandSelection = "";
    private (string Before, string After, List<WordDiff.Part>? Parts)? diffCache;

    private static readonly Brush DiffRemoved = Frozen(Color.FromRgb(0xFF, 0x7B, 0x72));
    private static readonly Brush DiffAdded = Frozen(Color.FromRgb(0x7E, 0xE7, 0x87));
    private static readonly Brush DiffAddedBack = Frozen(Color.FromArgb(0x30, 0x2E, 0xA0, 0x43));

    /// <summary>For the self-test: what Quick Fix would paste, instead of pasting it.</summary>
    internal static Action<string>? TestQuickFixPaste { get; set; }

    /// <summary>Quick Fix: the command's answer, asked without the palette (no tools, no history), pasted over the
    /// selection that's still selected in `target`, and the clipboard put back. A failure is said in the HUD and
    /// nothing is pasted.</summary>
    internal async Task QuickFix(AiCommand command, string selection, IReadOnlyDictionary<string, string>? arguments, IntPtr target)
    {
        var options = AiCommandSettings.For(command, Settings.Data);
        var fixer = new AiChat
        {
            Plain = true, Model = command.Model.Trim(), FeatureModel = AiFeatures.ModelFor(AiFeatures.Commands, Settings.Data),
            Creativity = options.Creativity, Reasoning = options.Reasoning,
        };
        if (!Settings.IsTestRun) Hud.Show($"{command.Name}…");
        await fixer.Send(AiCommandPrompt(command, selection, arguments), () => { });
        var answer = fixer.LastAnswer;
        int problem = answer.StartsWith('⚠') ? 0 : answer.LastIndexOf("\n\n⚠ ", StringComparison.Ordinal);
        if (problem >= 0 || answer.Trim().Length == 0)
        {
            var why = problem >= 0 ? answer[problem..].Trim().TrimStart('⚠').Trim() : "no answer";
            if (!Settings.IsTestRun) Hud.Show($"{command.Name}: {why}");
            TestQuickFixPaste?.Invoke("");
            return;
        }
        var text = AiCommandSettings.PasteText(answer);
        if (TestQuickFixPaste is { } test) { test(text); return; }
        SnippetPaste.Paste(text, 0, restoreClipboard: true, 0, target, Dispatcher, () => Hud.Show($"{command.Name}: replaced (Ctrl+Z undoes it)"));
    }

    /// <summary>Whether this message is an AI command's finished answer to show against the selection.</summary>
    private bool ShowsChanges(ChatMessage m) =>
        aiReplacesSelection && Settings.Data.WindowsAiShowChanges && aiCommandSelection.Trim().Length > 0 && chat.Messages.Count >= 2
        && ReferenceEquals(m, chat.Messages[1]) && m.Role == "assistant" && m.Content.Length > 0
        && !(chat.IsStreaming && ReferenceEquals(m, chat.Messages[^1])) && !m.Content.Contains("```", StringComparison.Ordinal);

    /// <summary>The answer as changes to the selection, then a line saying how many. False: drawn as usual instead.</summary>
    private bool AddCommandChanges(InlineCollection inlines, ChatMessage m, Brush secondary)
    {
        if (!ShowsChanges(m)) return false;
        if (diffCache is not { } cached || cached.Before != aiCommandSelection || cached.After != m.Content)
            diffCache = cached = (aiCommandSelection, m.Content, WordDiff.Compare(aiCommandSelection.Trim(), m.Content.Trim()));
        if (cached.Parts is not { } parts)
        {
            AddMarkdown(inlines, m.Content, ChatText.FontSize);
            inlines.Add(new LineBreak());
            inlines.Add(new Run("Too long to show what changed.") { FontSize = 11, Foreground = secondary });
            return true;
        }
        foreach (var p in parts)
        {
            switch (p.Op)
            {
                case WordDiff.Op.Same: inlines.Add(new Run(p.Text)); break;
                case WordDiff.Op.Removed when p.Text.Trim().Length > 0: inlines.Add(new Run(p.Text) { Foreground = DiffRemoved, TextDecorations = TextDecorations.Strikethrough }); break;
                case WordDiff.Op.Added: inlines.Add(new Run(p.Text) { Foreground = DiffAdded, Background = DiffAddedBack }); break;
            }
        }
        inlines.Add(new LineBreak());
        inlines.Add(new Run($"{WordDiff.Summary(parts)} · Ctrl+Shift+H shows the answer as it is") { FontSize = 11, Foreground = secondary });
        return true;
    }

    internal List<Run> TestChatRuns() => ChatText.Inlines.OfType<Run>().ToList();

    /// <summary>Show / Hide Changes (Ctrl+Shift+H) on an AI command's answer; remembered (`windowsAiShowChanges`).</summary>
    private void AddChangesAction(List<PaletteAction> list)
    {
        if (!aiReplacesSelection || aiCommandSelection.Trim().Length == 0 || chat.Messages.Count < 2) return;
        bool on = Settings.Data.WindowsAiShowChanges;
        list.Add(new(on ? "Hide Changes" : "Show Changes", "Ctrl+Shift+H", () =>
        {
            var next = Settings.Data.Clone();
            next.WindowsAiShowChanges = !on;
            Settings.Update(next);
            RenderChat();
        }));
    }
}
