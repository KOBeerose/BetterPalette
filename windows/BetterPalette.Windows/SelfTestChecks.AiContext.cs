// Self-test checks for context into Ask AI (AiContext.cs, PaletteWindow.AiContext.cs): files (text capped, pictures
// with their media type, folders and binaries refused), clipboard items, the wire shape per provider, chips shown
// and removable before sending, only their names saved, and screen awareness's window text and browser tab (the fake
// browsers of ExtensionBrowser.Fake.cs: the Edge test page, and an InPrivate window that's never read). Against
// scripts/fixtures/ai_chat_mock.py on 127.0.0.1.

using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Extensions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void AiContextChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"bp-ai-context-{Environment.ProcessId}");

        Check("ai context: files (text capped, pictures by type, folders and binaries refused), clipboard items, the wire", () =>
        {
            Directory.CreateDirectory(dir);
            try
            {
                var txt = Path.Combine(dir, "notes.md");
                File.WriteAllText(txt, "# Notes\nThe secret word is pelican.", new UTF8Encoding(true));
                var (chip, problem) = AiContextChip.FromFile(txt);
                if (chip is not { Kind: "file", Text: { } t } || !t.EndsWith("# Notes\nThe secret word is pelican.", StringComparison.Ordinal) || t.Contains('﻿') || chip.Label != "notes.md · 35 characters") return $"text file: {chip?.Label} {problem}";
                var big = Path.Combine(dir, "big.log");
                File.WriteAllText(big, new string('a', 300_000));
                if (AiContextChip.FromFile(big).Chip is not { Text: { } bt, Label: var bl } || bt.Length > AiContextChip.MaxText + 200 || !bl.EndsWith("(the start)", StringComparison.Ordinal)) return "a big file isn't capped";
                var bin = Path.Combine(dir, "data.bin");
                File.WriteAllBytes(bin, new byte[] { 0x50, 0x4B, 3, 4, 0, 0, 1, 2 });
                if (AiContextChip.FromFile(bin).Chip != null || AiContextChip.FromFile(dir).Chip != null || AiContextChip.FromFile(Path.Combine(dir, "gone.txt")).Chip != null) return "a binary, a folder or a missing file was accepted";
                // Pictures: PNG and JPEG keep their type; a BMP becomes a PNG.
                var pixels = new byte[16 * 16 * 4];
                var frame = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgr32, null, pixels, 64);
                foreach (var (name, encoder, want) in new (string, BitmapEncoder, string)[] { ("a.png", new PngBitmapEncoder(), "image/png"), ("b.jpg", new JpegBitmapEncoder(), "image/jpeg"), ("c.bmp", new BmpBitmapEncoder(), "image/png") })
                {
                    encoder.Frames.Add(BitmapFrame.Create(frame));
                    var file = Path.Combine(dir, name);
                    using (var s = File.Create(file)) encoder.Save(s);
                    if (AiContextChip.FromFile(file).Chip is not { Kind: "image", Image: { } img } || AiContextChip.MediaType(img) != want) return $"picture {name}";
                }
                // Clipboard items: text, a picture, copied files.
                var (clip, _) = AiContextChip.FromClip(new ClipItem { Id = 1, Kind = ClipKind.Text, Text = "copied text" }, _ => null);
                if (clip.SingleOrDefault() is not { Kind: "clipboard", Label: "Clipboard · 11 characters", Text: "copied text" }) return "clipboard text";
                var png = ScreenCapture.Png(8, 8, new byte[256]);
                var (pic, _) = AiContextChip.FromClip(new ClipItem { Id = 2, Kind = ClipKind.Image }, id => id == 2 ? png : null);
                if (pic.SingleOrDefault() is not { Label: "Clipboard image · 8×8", Image: not null }) return "clipboard image";
                var (files, _) = AiContextChip.FromClip(new ClipItem { Id = 3, Kind = ClipKind.File, Text = txt + "\n" + bin }, _ => null);
                if (files.Count != 1 || files[0].Kind != "file") return "copied files";
                // On the wire: text chips as context blocks before the question; pictures as image parts with their type.
                var jpg = AiContextChip.FromFile(Path.Combine(dir, "b.jpg")).Chip!;
                var q = new ChatMessage("user", "what's this?", new[] { jpg.Image! }) { Chips = new[] { clip[0], jpg } };
                var wireText = (q.Wire("anthropic")["content"] as JsonArray)!;
                if (wireText[0]!["source"]!["media_type"]!.GetValue<string>() != "image/jpeg") return "anthropic media type";
                if (wireText[1]!["text"]!.GetValue<string>() != "<context source=\"clipboard\" name=\"Clipboard · 11 characters\">\ncopied text\n</context>\n\nwhat's this?") return "context block: " + wireText[1]!["text"];
                if (!(q.Wire("openai")["content"] as JsonArray)![1]!["image_url"]!["url"]!.GetValue<string>().StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal)) return "openai data url";
                if (new ChatMessage("user", "plain").Wire("openai")["content"]!.GetValue<string>() != "plain") return "no context: unchanged";
                return null;
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        });

        Check("ai context: chips before sending (remove, ⌫), Send to AI Chat, window text and browser tab, private windows never read (against the mock)", () => ContextAgainstMock(palette, dir));
    }

    private static string? ContextAgainstMock(PaletteWindow palette, string dir)
    {
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var chat = palette.TestChat;
        var store = ChatStore.Shared;
        var timeout = TimeSpan.FromSeconds(40);
        Directory.CreateDirectory(dir);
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
            Settings.Update(next);
            palette.TestLeaveAi();
            chat = palette.TestChat;

            // ---- Send to AI Chat on a clipboard item: the action, then a chip, nothing sent yet ----
            var clip = new ClipItem { Id = 991_001, Kind = ClipKind.Text, Text = "the meeting moved to 3 pm" };
            palette.TestSelectClip(clip);
            if (!palette.TestAiActions().Contains("Send to AI Chat [Ctrl+Shift+A]")) return "no Send to AI Chat on a clipboard item: " + string.Join(", ", palette.TestAiActions());
            palette.TestKey(Key.A, ModifierKeys.Control | ModifierKeys.Shift);
            if (palette.TestMode != "ai" || chat.Chips.Count != 1 || chat.Messages.Count != 0) return $"clip chip: {palette.TestMode} {chat.Chips.Count}";
            var shown = palette.TestChatText();
            if (!shown.Contains("Goes with your next question", StringComparison.Ordinal)) return "the chip isn't shown: " + shown;
            if (!palette.TestAiActions().Contains("Remove “Clipboard · 25 characters”")) return "no remove action: " + string.Join(", ", palette.TestAiActions());
            // ⌫ on the empty field takes it off; the field and the mode stay.
            palette.TestKey(Key.Back);
            if (chat.Chips.Count != 0 || palette.TestMode != "ai") return "⌫ didn't remove the chip";
            palette.SendClipToAi(clip);
            // A file too.
            var notes = Path.Combine(dir, "plan.txt");
            File.WriteAllText(notes, "Step 1: buy flour. SECRET-FILE-TEXT");
            palette.SendFilesToAi(new[] { notes });
            if (chat.Chips.Count != 2) return "file chip";
            palette.TestSend("summarise these");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 2 && chat.LastAnswer.Length > 0, timeout)) return "answer with context";
            if (!chat.LastAnswer.Contains("context=clipboard,file", StringComparison.Ordinal) || !chat.LastAnswer.EndsWith("last=summarise these", StringComparison.Ordinal)) return "context on the wire: " + chat.LastAnswer;
            if (chat.Chips.Count != 0 || !palette.TestChatText().Contains("You · 📋 Clipboard · 25 characters · 📄 plan.txt", StringComparison.Ordinal)) return "after sending: " + palette.TestChatText();
            var saved = File.ReadAllText(ChatStore.FileFor(chat.Saved!.Id));
            if (saved.Contains("SECRET-FILE-TEXT", StringComparison.Ordinal) || saved.Contains("meeting moved", StringComparison.Ordinal) || !saved.Contains("plan.txt", StringComparison.Ordinal)) return "saved chat: the context's text was kept, or not its name";
            // A follow-up doesn't send the context again (it went with its own question, which stays in the history).
            palette.TestSend("and?");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 4 && chat.LastAnswer.Length > 0, timeout) || !chat.LastAnswer.Contains("context=-", StringComparison.Ordinal)) return "follow-up: " + chat.LastAnswer;
            palette.TestLeaveAi();
            chat = palette.TestChat;

            // ---- Screen awareness: a browser in front (the fake Edge test page) → its address and page ----
            ExtensionBrowser.ResetFake();
            palette.TestAddScreenContext((IntPtr)201);
            if (!PumpUntil(() => chat.Chips.Count == 2, timeout)) return "browser chips: " + string.Join(", ", chat.Chips.Select(c => c.Label));
            if (chat.Chips[0] is not { Kind: "url", Label: "https://example.com/bp-test" } || chat.Chips[1] is not { Kind: "page" } page || !page.Label.StartsWith("BetterPalette Test Page · ", StringComparison.Ordinal)) return "browser chips: " + string.Join(", ", chat.Chips.Select(c => c.Kind + "=" + c.Label));
            palette.TestSend("what is this page?");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 2 && chat.LastAnswer.Length > 0, timeout) || !chat.LastAnswer.Contains("context=url,page", StringComparison.Ordinal) || !chat.LastAnswer.Contains("page=yes", StringComparison.Ordinal)) return "page on the wire: " + chat.LastAnswer;
            palette.TestLeaveAi();
            chat = palette.TestChat;
            // An InPrivate window in front: nothing is read, no chip.
            palette.TestAddScreenContext((IntPtr)202);
            Pump(Task.Delay(2500), TimeSpan.FromSeconds(5));
            if (chat.Chips.Count != 0) return "a private window was read: " + string.Join(", ", chat.Chips.Select(c => c.Label));
            // Any other window: its own text through UI Automation (stubbed here), capped.
            AiContextChip.TestWindowText = h => h == (IntPtr)4242 ? ("notes.txt - Notepad", "Remember the milk. " + new string('x', 30_000)) : null;
            palette.TestAddScreenContext((IntPtr)4242);
            if (!PumpUntil(() => chat.Chips.Count == 1, timeout)) return "window text chip";
            if (chat.Chips[0] is not { Kind: "window", Text: { } wt, Label: var wl } || wt.Length > AiContextChip.MaxWindowText + 100 || !wl.StartsWith($"notes.txt - Notepad · {20_000:N0} characters (cut)", StringComparison.Ordinal)) return "window chip: " + chat.Chips[0].Label;
            palette.TestLeaveAi();
            chat = palette.TestChat;

            // File Explorer in front: its selection as one chip (paths, folders, sizes; never the files' text), removable,
            // and only the chip's name saved; with nothing selected, the folder it shows.
            var sub = Path.Combine(dir, "Invoices");
            Directory.CreateDirectory(sub);
            var report = Path.Combine(dir, "report.txt");
            File.WriteAllText(report, "EXPLORER-FILE-TEXT");
            AiContextChip.TestIsExplorer = h => h == (IntPtr)4343;
            AiContextChip.TestWindowText = _ => ("Explorer window text", "SHOULD-NOT-BE-READ");
            Environment.SetEnvironmentVariable("BP_TEST_FINDER_SELECTION", report + "\n" + sub);
            Environment.SetEnvironmentVariable("BP_TEST_FINDER_FOLDER", dir);
            palette.TestAddScreenContext((IntPtr)4343);
            if (!PumpUntil(() => chat.Chips.Count == 1, timeout)) return "explorer chip";
            if (chat.Chips[0] is not { Kind: "explorer", Label: "2 items selected in Explorer", Text: { } et }
                || !et.Contains(report + " (18 bytes, modified ", StringComparison.Ordinal) || !et.Contains(sub + " (folder)", StringComparison.Ordinal)
                || et.Contains("EXPLORER-FILE-TEXT", StringComparison.Ordinal) || et.Contains("SHOULD-NOT", StringComparison.Ordinal)) return "explorer chip: " + chat.Chips[0].Label + " " + chat.Chips[0].Text;
            palette.TestSend("what are these?");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 2 && chat.LastAnswer.Length > 0, timeout) || !chat.LastAnswer.Contains("context=explorer", StringComparison.Ordinal)) return "selection on the wire: " + chat.LastAnswer;
            var savedSel = File.ReadAllText(ChatStore.FileFor(chat.Saved!.Id));
            if (savedSel.Contains("report.txt (18", StringComparison.Ordinal) || !savedSel.Contains("2 items selected in Explorer", StringComparison.Ordinal)) return "saved chat: the selection's text was kept, or not its name";
            palette.TestLeaveAi();
            chat = palette.TestChat;
            Environment.SetEnvironmentVariable("BP_TEST_FINDER_SELECTION", " "); // nothing selected ("" would unset it)
            palette.TestAddScreenContext((IntPtr)4343);
            if (!PumpUntil(() => chat.Chips.Count == 1, timeout)) return "explorer folder chip";
            if (chat.Chips[0] is not { Kind: "explorer", Text: { } ft, Label: var fl } || !fl.EndsWith(" · open in Explorer", StringComparison.Ordinal) || !ft.EndsWith(dir, StringComparison.Ordinal)) return "explorer folder chip: " + chat.Chips[0].Label;
            Notes["aiContext"] = "clipboard, files, window text, browser tab, explorer selection; private window skipped";
            return null;
        }
        finally
        {
            Environment.SetEnvironmentVariable("BP_TEST_FINDER_SELECTION", null);
            Environment.SetEnvironmentVariable("BP_TEST_FINDER_FOLDER", null);
            AiContextChip.TestIsExplorer = null;
            AiContextChip.TestWindowText = null;
            ExtensionBrowser.ResetFake();
            palette.TestLeaveAi();
            store.DeleteAll(keepPinned: false);
            Settings.Update(before);
            StopMock(mock);
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
