// Context chips in the palette's chat (AiContext.cs): what goes with the next question, drawn under the
// conversation as chips, each removable (its ×, Ctrl+K → Remove …, or ⌫ on an empty field takes the last one off).
// Sent questions show the names of what went with them.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>" · 📎 screenshot · 📋 Clipboard · 1,204 characters" after "You" on a question.</summary>
    private static string MessageAttachments(ChatMessage m)
    {
        var parts = new List<string>();
        int own = m.Images.Count(i => !m.Chips.Any(c => ReferenceEquals(c.Image, i)));
        if (own > 0) parts.Add(own == 1 ? "📎 screenshot" : $"📎 {own} screenshots");
        else if (m.MissingImages > 0 && m.MissingContext.Count == 0) parts.Add("📎 screenshot (not kept)");
        parts.AddRange(m.Chips.Select(c => c.Display));
        parts.AddRange(m.MissingContext.Select(l => "📎 " + l + " (not kept)"));
        return parts.Count == 0 ? "" : " · " + string.Join(" · ", parts);
    }

    /// <summary>The chips waiting for the next question, under the conversation.</summary>
    private void AddChipsToChat(InlineCollection inlines, Brush secondary)
    {
        if (chat.Chips.Count == 0 && chat.Attachments.Count == 0) return;
        if (chat.Messages.Count > 0 || chat.PendingApproval != null) inlines.Add(new LineBreak());
        else if (inlines.Count > 0) { inlines.Add(new LineBreak()); inlines.Add(new LineBreak()); } // under the empty chat's hint, not run on
        inlines.Add(new Run("Goes with your next question (× or Ctrl+K to remove):") { FontSize = 12, Foreground = secondary });
        inlines.Add(new LineBreak());
        foreach (var png in chat.Attachments.ToList())
        {
            var (w, h) = ScreenCapture.PngSize(png);
            inlines.Add(Chip($"📷 Screenshot · {w}×{h}", () => { chat.Attachments.Remove(png); RenderChat(); }));
        }
        foreach (var c in chat.Chips.ToList()) inlines.Add(Chip(c.Display, () => { chat.Chips.Remove(c); RenderChat(); }));
    }

    private static readonly Brush ChipFill = Frozen(new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ChipHover = Frozen(new SolidColorBrush(Color.FromArgb(0x42, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush ChipBorder = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CloseHover = Frozen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));

    /// <summary>A chip, lit under the pointer, with a × that takes it off (as Ctrl+K → Remove … does).</summary>
    private static InlineUIContainer Chip(string text, Action remove)
    {
        var label = new TextBlock { Text = text, FontSize = 12, Foreground = SegmentText, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420, VerticalAlignment = VerticalAlignment.Center };
        var close = new Border
        {
            Child = new TextBlock { Text = "×", FontSize = 13, Foreground = SegmentDim, Margin = new Thickness(0, -2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center },
            Width = 16, Height = 16, CornerRadius = new CornerRadius(4), Margin = new Thickness(5, 0, -3, 0), Background = Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Remove",
        };
        close.MouseEnter += (_, _) => close.Background = CloseHover;
        close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
        close.MouseLeftButtonDown += (_, e) => { e.Handled = true; remove(); }; // handled: the field keeps the keys
        var border = new Border
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, close } },
            CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 4, 6, 0),
            Background = ChipFill, BorderBrush = ChipBorder, BorderThickness = new Thickness(1),
        };
        border.MouseEnter += (_, _) => border.Background = ChipHover;
        border.MouseLeave += (_, _) => border.Background = ChipFill;
        return new InlineUIContainer(border) { BaselineAlignment = BaselineAlignment.Center };
    }

    /// <summary>Remove actions for the waiting context (Ctrl+K in the chat).</summary>
    private void AddChipActions(List<PaletteAction> list)
    {
        foreach (var c in chat.Chips.ToList()) list.Add(new($"Remove “{c.Label}”", "", () => { chat.Chips.Remove(c); RenderChat(); }));
        if (chat.Attachments.Count > 0) list.Add(new("Remove the Screenshot", "", () => { chat.Attachments.Clear(); RenderChat(); }));
        if (chat.Chips.Count + chat.Attachments.Count > 1) list.Add(new("Remove All Context", "", () => { chat.Chips.Clear(); chat.Attachments.Clear(); RenderChat(); }));
    }

    // ---- Send to AI Chat (Ctrl+Shift+A) on clipboard items and files ---------------------------------------------

    /// <summary>The action on a clipboard item or a file row (root search's Files, Search Files, Search Screenshots).</summary>
    private void AddSendToAiAction(List<PaletteAction> list)
    {
        if (Mode == Mode.Ai || !AiAvailable()) return;
        if (SelectedClip is { } clip)
        {
            list.Add(new("Send to AI Chat", "Ctrl+Shift+A", () => SendClipToAi(clip)));
            return;
        }
        if (SelectedHit is { Kind: Kind.File } hit && File.Exists(hit.Action))
            list.Add(new("Send to AI Chat", "Ctrl+Shift+A", () => SendFilesToAi(new[] { hit.Action })));
    }

    internal void SendClipToAi(ClipItem clip)
    {
        var (found, problem) = AiContextChip.FromClip(clip, ClipboardHistory.Shared.Image);
        if (found.Count == 0) { Hud.Show(problem ?? "Nothing to send"); return; }
        AddChipsAndOpenChat(found);
    }

    internal void SendFilesToAi(IEnumerable<string> paths)
    {
        var found = new List<AiContextChip>();
        string? problem = null;
        foreach (var path in paths)
        {
            var (chip, why) = AiContextChip.FromFile(path);
            if (chip != null) found.Add(chip); else problem ??= why;
        }
        if (found.Count == 0) { Hud.Show(problem ?? "Nothing to send"); return; }
        if (problem != null && !Settings.IsTestRun) Hud.Show(problem);
        AddChipsAndOpenChat(found);
    }

    /// <summary>Into the chat with the chips waiting: nothing is sent until you ask your question.</summary>
    private void AddChipsAndOpenChat(List<AiContextChip> found)
    {
        LeaveAgent();
        EnterChat();
        chat.Chips.AddRange(found);
        Placeholder.Text = "Ask about " + (found.Count == 1 ? found[0].Label : $"these {found.Count} items") + "…";
        RenderChat();
    }

    // ---- Screen awareness: the front window's text, a browser's tab ---------------------------------------------

    /// <summary>With Ask AI About Front Window / Screen: the window's own text, or (a browser) the active tab's address
    /// and page, or (File Explorer) its selection, read in the background and added as chips when they arrive.
    /// Private browser windows give nothing.</summary>
    private void AddScreenContext(IntPtr target)
    {
        var chatNow = chat;
        void Add(List<AiContextChip> found)
        {
            if (found.Count == 0 || !ReferenceEquals(chat, chatNow)) return;
            chat.Chips.AddRange(found.Where(f => !chat.Chips.Any(c => c.Kind == f.Kind && c.Label == f.Label)));
            if (Mode == Mode.Ai) RenderChat();
        }
        if (AiContextChip.IsBrowser(target))
        {
            AiContextChip.BrowserTab(target, (found, _) => Dispatcher.BeginInvoke(() => Add(found)));
            return;
        }
        if (AiContextChip.IsExplorer(target))
        {
            // File Explorer: what's selected in it (else the folder it shows), names and sizes only; never its window text.
            Extensions.ExplorerSelection.ReadWithFolder(target, Dispatcher, (paths, folder, _) =>
            {
                if (paths == null) return;
                Task.Run(() => AiContextChip.FromExplorer(paths, folder)).ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is { } chip) Dispatcher.BeginInvoke(() => Add(new List<AiContextChip> { chip }));
                }, TaskScheduler.Default);
            });
            return;
        }
        Task.Run(() => AiContextChip.WindowText(target, TimeSpan.FromSeconds(3))).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is { } chip) Dispatcher.BeginInvoke(() => Add(new List<AiContextChip> { chip }));
        }, TaskScheduler.Default);
    }

    internal void TestAddScreenContext(IntPtr target) => AddScreenContext(target);

    /// <summary>⌫ on an empty field in the chat takes the last chip off (then, with none left, leaves Ask AI as usual).</summary>
    private bool RemoveLastChip()
    {
        if (chat.Chips.Count > 0) chat.Chips.RemoveAt(chat.Chips.Count - 1);
        else if (chat.Attachments.Count > 0) chat.Attachments.Clear();
        else return false;
        RenderChat();
        return true;
    }
}
