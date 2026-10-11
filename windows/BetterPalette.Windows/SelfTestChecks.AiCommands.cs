// Self-test checks for AI commands, Windows first (ROADMAP 6.10; AiCommandExtras.cs, PaletteWindow.AiCommands.cs): the
// word diff, the options' settings shape, creativity and reasoning per command on the wire, Show / Hide Changes, and
// Quick Fix in place with the selection stubbed and the paste captured (no window, no clipboard), against
// scripts/fixtures/ai_chat_mock.py on 127.0.0.1.

using System.Text.Json;
using System.Windows;
using System.Windows.Input;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void AiCommandChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("ai commands: word diff, options kept by command id", () =>
        {
            string Show(List<WordDiff.Part>? parts) => parts == null ? "null" : string.Concat(parts.Select(p => p.Op switch { WordDiff.Op.Removed => $"[-{p.Text}]", WordDiff.Op.Added => $"[+{p.Text}]", _ => p.Text }));
            var fix = WordDiff.Compare("I has teh quick brown fox.", "I have the quick brown fox!");
            if (Show(fix) != "I [-has][+have] [-teh][+the] quick brown fox[-.][+!]") return "diff: " + Show(fix);
            if (WordDiff.Summary(fix!) != "2 words removed, 2 added") return "summary: " + WordDiff.Summary(fix!);
            if (Show(WordDiff.Compare("don't stop", "don't stop now")) != "don't stop[+ now]") return "apostrophe: " + Show(WordDiff.Compare("don't stop", "don't stop now"));
            if (WordDiff.Summary(WordDiff.Compare("same", "same")!) != "No changes" || WordDiff.Summary(WordDiff.Compare("a, b", "a; b")!) != "Only spacing and punctuation changed") return "summaries";
            var many = string.Join(" ", Enumerable.Range(0, 500).Select(i => "w" + i));
            if (WordDiff.Compare("x " + many, "y " + many) is not { Count: 3 }) return "a long text with a small change (the common end is set aside)";
            if (WordDiff.Compare(many, string.Join(" ", Enumerable.Range(0, 500).Select(i => "v" + i))) != null) return "an over-long middle is compared";
            if (AiCommandSettings.PasteText("```\nfixed text\n```") != "fixed text" || AiCommandSettings.PasteText("  plain\n") != "plain") return "paste text";
            var s = new SettingsData();
            var command = new AiCommand { Name = "Fix", Prompt = "Fix" };
            AiCommandSettings.Edit(s, command.Id, o => { o.InPlace = true; o.Creativity = "LOW"; });
            var json = JsonSerializer.SerializeToNode(s, Settings.Json)!["windowsAiCommandOptions"]![command.Id.ToString().ToUpperInvariant()]!.ToJsonString();
            if (json != "{\"inPlace\":true,\"creativity\":\"LOW\",\"reasoning\":\"\"}") return "json: " + json;
            if (AiCommandSettings.For(command, s) is not { InPlace: true, Creativity: "low", Reasoning: "" }) return "read back";
            AiCommandSettings.Edit(s, command.Id, o => { o.InPlace = false; o.Creativity = ""; });
            if (s.WindowsAiCommandOptions.Count != 0 || !new SettingsData().WindowsAiShowChanges) return "defaults removed / show changes on by default";
            return null;
        });

        Check("ai commands: creativity and reasoning per command, Show Changes, Quick Fix in place (against the mock)", () => AiCommandsAgainstMock(palette));
    }

    private static string? AiCommandsAgainstMock(PaletteWindow palette)
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var timeout = TimeSpan.FromSeconds(40);
        var chat = palette.TestChat;
        string? pasted = null;
        try
        {
            var command = new AiCommand { Name = "Fix It", Prompt = "Fix the text below" };
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.McpServers = new();
            next.SkillFolders = new();
            next.AiMemory = false;
            next.AiProfile = "";
            next.Agents = new();
            next.AiCommands = new() { command };
            next.WindowsAiShowChanges = true;
            next.WindowsAiFeatureModels = new() { [AiFeatures.Commands] = "commands-model" };
            AiCommandSettings.Edit(next, command.Id, o => { o.Creativity = "low"; o.Reasoning = "high"; });
            Settings.Update(next);
            palette.TestLeaveAi();

            // ---- In the palette: the command's creativity and reasoning, and the answer against the selection ----
            if (!Pump(palette.BeginAiCommand(command, "teh text"), timeout)) return "timed out";
            if (!chat.LastAnswer.Contains("model=commands-model temperature=0.45 reasoning=high", StringComparison.Ordinal)) return "tuning: " + chat.LastAnswer;
            palette.TestRenderChat();
            var runs = palette.TestChatRuns();
            // The mock's answer ends with the selection itself, so all it shows is words added before it (removals: the check above).
            if (!runs.Any(r => r.Background != null && r.Text.Contains("echo", StringComparison.Ordinal)) || runs.Any(r => r.TextDecorations == TextDecorations.Strikethrough)) return "added words: " + palette.TestChatText();
            if (!palette.TestChatText().Contains("0 words removed,", StringComparison.Ordinal) || !palette.TestChatText().Contains("added · Ctrl+Shift+H shows the answer as it is", StringComparison.Ordinal)) return "no summary: " + palette.TestChatText();
            if (!palette.TestChatActions().Contains("Hide Changes [Ctrl+Shift+H]")) return "actions: " + string.Join(", ", palette.TestChatActions());
            palette.TestKey(Key.H, ModifierKeys.Control | ModifierKeys.Shift);
            if (Settings.Data.WindowsAiShowChanges || palette.TestChatRuns().Any(r => r.Background != null) || palette.TestChatText().Contains("Ctrl+Shift+H shows", StringComparison.Ordinal)) return "Hide Changes";
            if (!palette.TestChatActions().Contains("Show Changes [Ctrl+Shift+H]")) return "Show Changes";
            palette.TestKey(Key.H, ModifierKeys.Control | ModifierKeys.Shift);
            // A follow-up question's answer is drawn as usual.
            palette.TestSend("and again?");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 4 && chat.LastAnswer.Length > 0, timeout)) return "follow-up";
            if (!palette.TestChatText().Contains("last=and again?", StringComparison.Ordinal)) return "follow-up drawn";
            palette.TestLeaveAi();
            if (palette.TestChatActions().Any(a => a.StartsWith("Show Changes", StringComparison.Ordinal) || a.StartsWith("Hide Changes", StringComparison.Ordinal))) return "changes offered in a plain chat";

            // ---- Quick Fix in place: no palette, the answer pasted over the selection ----
            next = Settings.Data.Clone();
            AiCommandSettings.Edit(next, command.Id, o => o.InPlace = true);
            Settings.Update(next);
            SelectionReader.TestStub = () => ("teh text", new List<string>());
            PaletteWindow.TestQuickFixPaste = text => pasted = text;
            Task? run = null;
            palette.TestRunAiCommand(command, t => run = t);
            if (run == null || !Pump(run, timeout)) return "quick fix didn't run";
            if (pasted == null || !pasted.StartsWith("echo model=commands-model temperature=0.45 reasoning=high", StringComparison.Ordinal) || !pasted.EndsWith("---\nteh text", StringComparison.Ordinal)) return "pasted: " + pasted;
            if (chat.Messages.Count != 0 || palette.TestMode == "ai") return "quick fix used the palette's chat";
            // A provider that fails: nothing pasted.
            next = Settings.Data.Clone();
            next.AiBaseUrl = "http://127.0.0.1:9/v1";
            Settings.Update(next);
            pasted = null;
            run = null;
            palette.TestRunAiCommand(command, t => run = t);
            if (run == null || !Pump(run, timeout) || pasted != "") return "a failure pasted: " + pasted;
            Notes["aiCommands"] = "per-command tuning, word diff, Quick Fix in place";
            return null;
        }
        finally
        {
            SelectionReader.TestStub = null;
            PaletteWindow.TestQuickFixPaste = null;
            palette.TestLeaveAi();
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
