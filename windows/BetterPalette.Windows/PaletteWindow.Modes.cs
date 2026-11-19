// The palette's newer modes and actions, ported from macos/Sources/Palette.swift: Calculator History,
// query history (↑), query pins, favourites, Reset Ranking, Search Fonts, Ask AI, Auto Quit from Ctrl+K,
// image conversion and OCR, clipboard Edit/Rename/paste stack/Copy Text, Pick Color. Same class as
// PaletteWindow.xaml.cs, split only to keep files readable.
//
// Clipboard shortcuts are the Mac's with ⌘ → Ctrl, none of them a text-editing chord (Ctrl+A/C/V/X/Z stay with
// the field): Edit… Ctrl+E, Rename… Ctrl+R, Copy Text Ctrl+Shift+C, Add to Paste Stack Ctrl+Shift+↵,
// Paste Stack Alt+↵ (⌥↵).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private int? historyCursor;
    private AiChat chat = new(); // not readonly: Move to Chat Window hands it over (ChatWindow.cs)
    /// <summary>Start Menu shortcut → its exe (built with the index), so Ctrl+K never resolves a .lnk on the UI thread.</summary>
    private Dictionary<string, string> appTargets = new(StringComparer.OrdinalIgnoreCase);
    private List<FontEntry> fontShown = new();
    /// <summary>Clipboard items to paste together, in the order added (the Mac's paste stack). Lives until pasted or cleared.</summary>
    private readonly List<long> pasteStack = new();

    /// <summary>The app's message window (WM_CLIPBOARDUPDATE for Copy Text from Screen); null in --selftest.</summary>
    internal MessageWindow? Messages { get; set; }

    private static readonly HashSet<Kind> FavoriteKinds = new() { Kind.App, Kind.Setting, Kind.Command, Kind.System, Kind.Window, Kind.Quicklink, Kind.Snippet };
    private static readonly HashSet<Kind> PinKinds = new() { Kind.App, Kind.Setting, Kind.Command, Kind.System, Kind.Window, Kind.Quicklink, Kind.Snippet, Kind.File };

    // ---- Calculator and query history ------------------------------------------------------------

    /// <summary>Before an action runs from root search: the search goes into query history, and a calculator,
    /// conversion or answer-card result into Calculator History (the Mac's runAction).</summary>
    private void NoteUse()
    {
        if (Mode != Mode.Root) return;
        var q = Query.Trim();
        if (q.Length == 0) return;
        History.RememberQuery(q);
        // A stock's price card is a quote, not a calculation (PaletteWindow.Stocks.cs).
        if (SelectedHit is { } hit && (hit.Kind is Kind.Calc or Kind.Convert || hit.Detail?.StartsWith("card\u001f", StringComparison.Ordinal) == true)
            && !hit.Action.StartsWith(StockPrefix, StringComparison.Ordinal))
        {
            History.RememberCalculation(q, hit.Title);
        }
    }

    /// <summary>↑ on the first row of an empty (or recalled) root search steps back through past searches, like a shell.</summary>
    private bool RecallOlderQuery()
    {
        if (Mode != Mode.Root || Results.SelectedIndex > 0 || (Query.Length > 0 && historyCursor == null)) return false;
        var past = History.Queries;
        int next = (historyCursor ?? -1) + 1;
        if (next >= past.Count) return historyCursor != null;
        SetQuery(past[next]);
        Refresh();
        historyCursor = next;
        UpdateAskHint();
        return true;
    }

    private void RefreshCalcHistory()
    {
        var q = Query.Trim();
        var list = History.Calculations.Where(c => q.Length == 0 || c.Expression.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                                    || c.Result.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        hits = list.Select(c => new Hit(Kind.Glance, c.Result, c.Expression, "copy:" + c.Result)).ToList();
        rows = list.Select(c => new Row { Title = c.Result, Subtitle = c.Expression, Accessory = Relative(c.Date), Glyph = GlyphCalc }).ToList();
        if (rows.Count == 0)
        {
            rows.Add(new Row { Title = History.Calculations.Count == 0 ? "No calculations yet: answers you copy or paste land here" : "No matches", Glyph = GlyphHistory });
        }
    }

    // ---- Search Fonts -------------------------------------------------------------------------------

    private void RefreshFonts()
    {
        var all = FontCatalog.Families;
        if (all == null)
        {
            hits = new();
            fontShown = new();
            rows = new() { new Row { Title = "Loading fonts…", Glyph = GlyphFont } };
            return;
        }
        var q = Query.Trim();
        fontShown = q.Length == 0 ? all.ToList() : all.Where(f => f.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        hits = fontShown.Select(f => new Hit(Kind.Glance, f.Name, "", "copy:" + f.Name)).ToList();
        // Each title is drawn in its own family; WPF loads the glyphs only for the rows on screen.
        rows = fontShown.Select(f => new Row
        {
            Title = f.Name,
            TitleFont = FontCatalog.Family(f),
            Accessory = f.Styles > 0 ? $"{f.Styles} style{(f.Styles == 1 ? "" : "s")}" : "",
            Glyph = GlyphFont,
        }).ToList();
        if (rows.Count == 0) rows.Add(new Row { Title = $"No fonts named like “{q}”", Glyph = GlyphFont });
    }

    /// <summary>The family's name in its own font, then each style (up to ten) on a sample line, as on the Mac.</summary>
    private void ShowFontPreview()
    {
        FontPreviewPanel.Children.Clear();
        int i = Results.SelectedIndex;
        if (i < 0 || i >= fontShown.Count) return;
        var entry = fontShown[i];
        var family = FontCatalog.Family(entry);
        var secondary = PaletteTheme.Current.Secondary;
        FontPreviewPanel.Children.Add(new TextBlock { Text = entry.Name, FontFamily = family, FontSize = 26, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        foreach (var (style, weight, slant, stretch) in FontCatalog.Styles(entry))
        {
            FontPreviewPanel.Children.Add(new TextBlock { Text = style, FontFamily = Row.TextFont, FontSize = 11, FontWeight = FontWeights.Medium, Foreground = secondary });
            FontPreviewPanel.Children.Add(new TextBlock
            {
                Text = "The quick brown fox jumps over the lazy dog 0123456789",
                FontFamily = family, FontWeight = weight, FontStyle = slant, FontStretch = stretch, FontSize = 15,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 12),
            });
        }
        FontPreview.ScrollToHome();
    }

    // ---- Ask AI -------------------------------------------------------------------------------------

    /// <summary>"Ask AI ⇥" at the right of the field while typing in root with a provider set.</summary>
    private void UpdateAskHint()
    {
        bool show = Mode == Mode.Root && Query.Trim().Length > 0 && AiProviders.IsOn(Settings.Data);
        AskHint.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private List<PaletteAction> ChatActions()
    {
        if (aiView != AiView.Chat) return AiViewActions(); // the chat list, the model picker, the translator (PaletteWindow.Chats.cs)
        var answer = chat.LastAnswer;
        var list = new List<PaletteAction>
        {
            new("Send", "↵", () => SendAi(Query)),
            new("Copy Answer", "Ctrl+↵", () => { if (answer.Length > 0) Copy(answer); }),
            new(aiReplacesSelection ? "Replace Selection" : "Paste Answer", "Shift+↵", () => { if (answer.Length > 0) PasteText(answer); }),
            new("New Chat", "Ctrl+N", NewChat),
        };
        AddChatActions(list); // Regenerate, Copy Code Block, Chat History, Change Model…
        AddChangesAction(list); // an AI command's Show / Hide Changes (PaletteWindow.AiCommands.cs)
        AddAgentActions(list); // Switch Agent… (PaletteWindow.Agents.cs)
        AddProjectActions(list); // Project… (PaletteWindow.Projects.cs)
        return list;
    }

    private void NewChat()
    {
        var (model, creativity, reasoning, project) = (chat.Model, chat.Creativity, chat.Reasoning, chat.Project); // what you picked stays for the next chat
        chat.Reset();
        (chat.Model, chat.Creativity, chat.Reasoning, chat.Project) = (model, creativity, reasoning, project);
        aiReplacesSelection = false;
        RenderChat();
    }

    /// <summary>In the chat, ↑↓ and PgUp/PgDn scroll the conversation; Ctrl+N starts over; a tool call waiting for
    /// approval takes ↵, Ctrl+↵ and Esc. The rest is the usual keys.</summary>
    private bool HandleChatKey(Key key, ModifierKeys mods)
    {
        if (HandleApprovalKey(key, mods)) return true;
        if (HandleAiViewKey(key, mods) is { } handled) return handled; // PaletteWindow.Chats.cs
        switch (key)
        {
            case Key.Up when mods == ModifierKeys.None: ChatScroll.ScrollToVerticalOffset(ChatScroll.VerticalOffset - 48); return true;
            case Key.Down when mods == ModifierKeys.None: ChatScroll.ScrollToVerticalOffset(ChatScroll.VerticalOffset + 48); return true;
            case Key.PageUp: ChatScroll.PageUp(); return true;
            case Key.PageDown: ChatScroll.PageDown(); return true;
            case Key.N when mods == ModifierKeys.Control: NewChat(); return true;
            case Key.Back when mods == ModifierKeys.None && Query.Length == 0 && RemoveLastChip(): return true; // PaletteWindow.AiContext.cs
            default: return false;
        }
    }

    private void SendAi(string text)
    {
        var prompt = text.Trim();
        if (prompt.Length == 0) return;
        if (!AiProviders.IsOn(Settings.Data))
        {
            HidePalette();
            OpenSettingsRequested?.Invoke();
            Hud.Show("Pick an AI provider first (Settings → AI)");
            return;
        }
        EnterChat();
        SetQuery("");
        chat.FeatureModel = AiFeatures.ModelFor(aiReplacesSelection ? AiFeatures.Commands : AiFeatures.QuickAi, Settings.Data); // AI.Tuning.cs
        chat.Send(prompt, ChatUpdate);
        RenderChat();
    }

    /// <summary>Redraws the conversation (on each streamed chunk, at most ~30 times a second, never per keystroke).</summary>
    private void RenderChat()
    {
        if (aiView is not (AiView.Chat or AiView.Edit or AiView.Find)) { RenderAiView(); return; } // the translator draws here; the lists don't
        var inlines = ChatText.Inlines;
        inlines.Clear();
        var secondary = PaletteTheme.Current.Secondary;
        if (chat.Messages.Count == 0)
        {
            var provider = Settings.Data.AiProvider;
            var hint = AiProviders.IsOn(Settings.Data)
                ? $"Ask anything with {AiProviders.Label(provider)}. ↵ sends · Ctrl+↵ copies the answer · Shift+↵ pastes it · Ctrl+N starts over.\nCtrl+H opens your earlier chats · Ctrl+M picks the model · Ctrl+R asks again."
                : "AI is off. Pick a provider in Settings → AI (Ollama keeps everything on this PC).";
            if (chat.Agent is { } agent)
            {
                var about = agent.Instructions.Length > 300 ? agent.Instructions[..300] : agent.Instructions;
                var model = chat.Model.Trim().Length > 0 ? AiModels.Describe(chat.Model, Settings.Data) : agent.Model;
                hint = $"{agent.Name}{(model.Length == 0 ? "" : " · " + model)}\n{about}\n\n" + hint;
            }
            if (chat.Project is { } project) hint = $"📁 {project.Name}{(project.Directory.Trim().Length > 0 ? " · " + project.Directory.Trim() : "")}: its instructions, memory and AGENTS.md / CLAUDE.md go with each question.\n\n" + hint;
            if (chat.Attachments.Count > 0) hint = "📎 Screenshot attached. Ask your question about it.\n\n" + hint;
            inlines.Add(new Run(hint) { Foreground = secondary });
        }
        foreach (var m in chat.Messages)
        {
            inlines.Add(new Run((m.Role == "user" ? "You" : "AI") + MessageAttachments(m)) { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = secondary }); // PaletteWindow.AiContext.cs
            inlines.Add(new LineBreak());
            if (AddCommandChanges(inlines, m, secondary)) { } // an AI command's answer against the selection (PaletteWindow.AiCommands.cs)
            else if (m.Role == "assistant" && m.Content.Contains("```", StringComparison.Ordinal)) AddAnswerWithCode(inlines, m.Content, secondary, ChatText.FontSize); // fenced blocks, numbered
            else AddMarkdown(inlines, m.Content.Length == 0 && m.Role == "assistant" ? "…" : m.Content, ChatText.FontSize);
            inlines.Add(new LineBreak());
            inlines.Add(new LineBreak());
        }
        if (chat.PendingApproval is { } ask)
        {
            // The Mac's approval prompt: what would run, its arguments, and the keys.
            inlines.Add(new Run($"Allow {ask.Title}?") { FontWeight = FontWeights.SemiBold, Foreground = PaletteTheme.Current.Warning });
            inlines.Add(new LineBreak());
            inlines.Add(new Run(ask.Detail) { FontFamily = CodeFont, FontSize = 11.5, Foreground = secondary });
            inlines.Add(new LineBreak());
            inlines.Add(new Run("↵ Allow · Ctrl+↵ Always allow this tool · Esc Deny"));
        }
        AddChipsToChat(inlines, secondary); // context waiting for the next question (PaletteWindow.AiContext.cs)
        ChatScroll.ScrollToEnd();
        UpdateFooter();
        DecorateChat(); // Find's highlights (PaletteWindow.ChatDepth.cs)
    }

    internal static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    /// <summary>Markdown, cheaply: **bold** and `code` inline (as on the Mac), and by line # headings (bold; a little
    /// larger when `size` is the text's size), - * + list items as bullets indented by level, and --- as a rule.
    /// Numbered lists stay as typed. Everything else as typed; no HTML engine, a few runs per answer.</summary>
    internal static void AddMarkdown(InlineCollection inlines, string text, double size = 0)
    {
        var lines = text.Split('\n');
        var plain = new System.Text.StringBuilder();
        bool blocks = false;
        for (int n = 0; n < lines.Length; n++)
        {
            if (n > 0) plain.Append('\n');
            var line = lines[n];
            var (level, rest) = MarkdownLine(line);
            if (level > 0)
            {
                // A heading: what came before, then the heading in its own run (inline marks dropped).
                blocks = true;
                if (plain.Length > 0) { AddInline(inlines, plain.ToString()); plain.Clear(); }
                var title = rest.Replace("**", "").Replace("`", "");
                var run = new Run(title) { FontWeight = level <= 2 ? FontWeights.Bold : FontWeights.SemiBold };
                if (size > 0) run.FontSize = size * (level == 1 ? 1.3 : level == 2 ? 1.15 : 1.0);
                inlines.Add(run);
                continue;
            }
            if (rest != line) blocks = true;
            plain.Append(rest);
        }
        if (!blocks) { AddInline(inlines, text); return; } // nothing by line: the text exactly as before
        if (plain.Length > 0) AddInline(inlines, plain.ToString());
    }

    /// <summary>One line's block form: (heading level, its text), or (0, the line as shown: a bullet, a rule, or as is).</summary>
    internal static (int Level, string Text) MarkdownLine(string line)
    {
        int indent = 0;
        while (indent < line.Length && line[indent] == ' ') indent++;
        var body = line.AsSpan(indent).TrimEnd('\r');
        if (indent <= 3 && body.Length > 1 && body[0] == '#')
        {
            int hashes = 0;
            while (hashes < body.Length && body[hashes] == '#') hashes++;
            if (hashes <= 6 && hashes < body.Length && body[hashes] == ' ') return (hashes, body[(hashes + 1)..].Trim().TrimEnd('#').TrimEnd().ToString());
        }
        if (body.Length >= 2 && body[0] is '-' or '*' or '+' && body[1] == ' ')
            return (0, new string(' ', indent / 2 * 4) + (indent >= 2 ? "◦ " : "• ") + body[2..].ToString());
        if (indent <= 3 && body.Length >= 3 && (body.Trim().ToString() is var rule) && rule.Length >= 3 && rule.All(c => c == rule[0]) && rule[0] is '-' or '*' or '_')
            return (0, new string('─', 24));
        return (0, line);
    }

    /// <summary>Inline Markdown only, as on the Mac: **bold** and `code`; everything else as typed.</summary>
    private static void AddInline(InlineCollection inlines, string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            int bold = text.IndexOf("**", i, StringComparison.Ordinal), code = text.IndexOf('`', i);
            int next = bold < 0 ? code : code < 0 ? bold : Math.Min(bold, code);
            if (next < 0) { inlines.Add(new Run(text[i..])); return; }
            bool isBold = next == bold;
            int open = next + (isBold ? 2 : 1);
            int close = isBold ? text.IndexOf("**", open, StringComparison.Ordinal) : text.IndexOf('`', open);
            if (close < 0) { inlines.Add(new Run(text[i..])); return; } // unclosed (still streaming): plain
            if (next > i) inlines.Add(new Run(text[i..next]));
            var inner = text[open..close];
            inlines.Add(isBold ? new Run(inner) { FontWeight = FontWeights.SemiBold } : new Run(inner) { FontFamily = CodeFont, FontSize = 12.5 });
            i = close + (isBold ? 2 : 1);
        }
    }

    // ---- Clipboard extras: Edit, Copy Text, paste stack, Rename -------------------------------------

    /// <summary>The Mac's clipboard actions after Open/Show (Palette.swift, clipboard branch of actions()).</summary>
    private void AddClipExtras(List<PaletteAction> list, ClipItem c)
    {
        if (c.Kind is ClipKind.Text or ClipKind.Link or ClipKind.Color)
        {
            list.Add(new("Edit…", "Ctrl+E", () =>
            {
                HidePalette();
                ClipDialogs.Edit(c, () => { });
            }));
        }
        if (c.Kind == ClipKind.Image && c.Ocr is { Length: > 0 } read)
        {
            list.Add(new("Copy Text", "Ctrl+Shift+C", () => Copy(read, "Copied the text in the image")));
        }
        bool stacked = pasteStack.Contains(c.Id);
        list.Add(new(stacked ? "Remove from Paste Stack" : "Add to Paste Stack", "Ctrl+Shift+↵", () =>
        {
            if (stacked) pasteStack.Remove(c.Id); else pasteStack.Add(c.Id);
            Hud.Show(pasteStack.Count == 0 ? "Paste stack empty" : $"Paste stack: {pasteStack.Count} item{(pasteStack.Count == 1 ? "" : "s")} · Alt+↵ pastes them");
            Refresh(keepSelection: true);
        }));
        if (pasteStack.Count > 0)
        {
            list.Add(new($"Paste Stack ({pasteStack.Count})", "Alt+↵", PasteStackNow));
            list.Add(new("Clear Paste Stack", "", () => { pasteStack.Clear(); Refresh(keepSelection: true); }));
        }
        list.Add(new(c.Title.Length == 0 ? "Rename…" : $"Rename ({c.Title})…", "Ctrl+R", () =>
        {
            HidePalette();
            ClipDialogs.Rename(c, () => ShowPalette(Mode.Clipboard));
        }));
    }

    /// <summary>The stack's texts joined one per line (an image gives the text in it), pasted once into the app you
    /// were in; not recorded as a new item. Then the stack is empty.</summary>
    private void PasteStackNow()
    {
        var joined = PasteStackText();
        if (joined.Length == 0) { Hud.Show("Nothing to paste in the stack"); return; }
        pasteStack.Clear();
        ClipboardHistory.CopyUnrecorded(joined);
        HidePalette();
        Paste.Into(previousForeground, Dispatcher);
    }

    private string PasteStackText() => StackText(pasteStack, ClipboardHistory.Shared.Get);

    internal static string StackText(IEnumerable<long> ids, Func<long, ClipItem?> get) => string.Join("\n", ids
        .Select(get)
        .Select(c => c == null ? null : c.Kind == ClipKind.Image ? (c.Ocr is { Length: > 0 } t ? t : null) : c.Text)
        .Where(t => t != null));

    // ---- Pick Color ---------------------------------------------------------------------------------

    /// <summary>The colour under a click anywhere on screen: copies its HEX and opens the palette on it, so every
    /// other format is one ↵ away (as on the Mac).</summary>
    private void PickColor()
    {
        // Let the palette leave the screen (DWM drops the cloaked window on its next frame) before the capture.
        var wait = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(150) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            ColorPicker.Pick(hex =>
            {
                if (hex == null) return;
                ClipboardHistory.CopyText(hex);
                Hud.Show($"Copied {hex}");
                ShowWithQuery(hex);
            });
        };
        wait.Start();
    }


    // ---- More actions -----------------------------------------------------------------------------

    /// <summary>Actions every result kind can get: favourites, pins, Reset Ranking, Auto Quit, images, fonts.</summary>
    private void AddMoreActions(List<PaletteAction> list)
    {
        var hit = SelectedHit;
        var s = Settings.Data;
        if (Mode == Mode.Root && hit != null && !hit.Action.StartsWith("cmd:ai:", StringComparison.Ordinal)
            && !hit.Action.StartsWith("hint:", StringComparison.Ordinal) && !hit.Action.Contains('\u001f'))
        {
            if (FavoriteKinds.Contains(hit.Kind))
            {
                bool favorite = s.Favorites.Any(f => f.Action == hit.Action);
                list.Add(new(favorite ? "Remove from Favorites" : "Add to Favorites", "Ctrl+Shift+F", () => ToggleFavorite(hit, favorite)));
            }
            var key = Query.Trim().ToLowerInvariant();
            if (key.Length > 0 && PinKinds.Contains(hit.Kind))
            {
                bool pinned = s.QueryPins.TryGetValue(key, out var current) && current == hit.Action;
                list.Add(new(pinned ? $"Unpin from “{key}”" : $"Pin to “{key}”", "", () =>
                {
                    var next = Settings.Data.Clone();
                    if (pinned) next.QueryPins.Remove(key); else next.QueryPins[key] = hit.Action;
                    Settings.Update(next);
                    Hud.Show(pinned ? "Unpinned" : $"“{key}” now opens {hit.Title} first");
                    Refresh();
                }));
            }
            AddCommandActions(list, hit);
            if (root.Find(hit.Action) != null) list.Add(new("Reset Ranking", "", () => ResetRanking(hit)));
            if (Query.Length == 0 && recents.Any(r => r.Action == hit.Action))
            {
                list.Add(new("Remove from Recents", "", () =>
                {
                    recents.RemoveAll(r => r.Action == hit.Action);
                    WriteJson(RecentsFile, recents);
                    Refresh(keepSelection: true);
                }));
            }
        }
        // Auto Quit, keyed by the exe (Store apps share one frame host process, so they can't have one).
        if (hit is { Kind: Kind.App } app && !app.Action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase)
            && (app.Action.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app.Action : appTargets.GetValueOrDefault(app.Action)) is { } exe
            && !AutoQuit.Never(exe)) // never Explorer or BetterPalette (AppControl.AutoQuit.cs)
        {
            var rule = s.AutoQuit.Keys.FirstOrDefault(k => string.Equals(k, exe, StringComparison.OrdinalIgnoreCase));
            var wait = s.AutoQuitDefault; // windowsAutoQuitDefaultMinutes
            var label = AutoQuit.Label(wait);
            list.Add(new(rule != null ? "Stop Auto Quit" : $"Auto Quit After {label} Unused", "", () =>
            {
                var next = Settings.Data.Clone();
                if (rule != null) next.AutoQuit.Remove(rule); else next.AutoQuit[exe] = wait;
                Settings.Update(next);
                Hud.Show(rule != null ? $"Auto Quit off for {app.Title}" : $"{app.Title} closes after {label.ToLowerInvariant()} unused (Settings → General)");
            }));
        }
        // Images: OCR, convert, resize. Clipboard images and image files (copied files, file quicklinks).
        List<string>? imageFiles = null;
        if (SelectedClip is { } clip)
        {
            if (clip.Kind == ClipKind.Image && clip.Ocr == null) // not read in the background yet (else: Copy Text, Ctrl+Shift+C)
            {
                long id = clip.Id;
                list.Add(new("Copy Text (OCR)", "", () => CopyTextFromImages(new Func<byte[]?>[] { () => ClipboardHistory.Shared.Image(id) })));
            }
            else if (clip.Kind == ClipKind.File)
            {
                imageFiles = clip.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(ImageConvert.IsImage).ToList();
            }
        }
        else if (hit != null && QuicklinkFor(hit.Action) is { IsFile: true } link && ImageConvert.IsImage(link.Target()))
        {
            imageFiles = new() { link.Target() };
        }
        if (imageFiles is { Count: > 0 } images)
        {
            list.Add(new("Copy Text (OCR)", "", () => CopyTextFromImages(images.Select(f => (Func<byte[]?>)(() => File.Exists(f) ? File.ReadAllBytes(f) : null)).ToList())));
            foreach (var t in Enum.GetValues<ImageConvert.Target>())
            {
                if (images.All(f => ImageConvert.TargetOf(f) == t)) continue; // already that format
                list.Add(new($"Convert to {ImageConvert.Label(t)}", "", () => ConvertImages(images, t, 1)));
            }
            list.Add(new("Resize to 50%", "", () => ConvertImages(images, null, 0.5)));
        }
        if (Mode == Mode.Fonts && hit != null)
        {
            var name = hit.Title;
            list.Add(new("Copy CSS font-family", "Ctrl+Shift+C", () => Copy($"font-family: \"{name}\";")));
            list.Add(new("Open Fonts Settings", "", () => { HidePalette(); ShellOpen("ms-settings:fonts"); }));
        }
    }

    private void ToggleFavorite(Hit hit, bool isFavorite)
    {
        var next = Settings.Data.Clone();
        if (isFavorite) next.Favorites.RemoveAll(f => f.Action == hit.Action);
        else next.Favorites.Add(new RecentItem((int)hit.Kind, hit.Title, hit.Subtitle, hit.Action));
        Settings.Update(next);
        Hud.Show(isFavorite ? "Removed from Favorites" : "Added to Favorites");
        Refresh(keepSelection: true);
    }

    /// <summary>Forgets how often and for which searches a result was picked, and drops it from recents. The core
    /// only merges imported history, so the index is rebuilt from the filtered file.</summary>
    private void ResetRanking(Hit hit)
    {
        var kept = root.Frecency.Split('\n').Where(line =>
        {
            if (line.Length == 0) return false;
            var f = line.Split('\t');
            return f[0] != hit.Action && !(f[0] == "q" && f.Length == 4 && f[2] == hit.Action);
        });
        try { File.WriteAllText(FrecencyFile, string.Join("\n", kept) + "\n"); } catch (IOException) { }
        recents.RemoveAll(r => r.Action == hit.Action);
        WriteJson(RecentsFile, recents);
        ReloadIndexes();
        Hud.Show($"Ranking reset for {hit.Title}");
    }

    /// <summary>OCR in the background (Windows.Media.Ocr); the text is copied, as on the Mac.</summary>
    private void CopyTextFromImages(IReadOnlyList<Func<byte[]?>> sources)
    {
        HidePalette();
        Hud.Show("Reading text…");
        Task.Run(async () =>
        {
            var parts = new List<string>();
            foreach (var source in sources)
            {
                var bytes = source();
                if (bytes == null) continue;
                var text = await Ocr.RecognizeAsync(bytes).ConfigureAwait(false);
                if (text.Length > 0) parts.Add(text);
            }
            return string.Join("\n\n", parts);
        }).ContinueWith(t =>
        {
            if (t.IsFaulted)
            {
                var e = t.Exception!.GetBaseException();
                Hud.Show(e is Ocr.UnavailableException ? e.Message : $"Couldn't read that image ({e.Message})");
                return;
            }
            var text = t.Result;
            if (text.Length == 0) { Hud.Show("No text found"); return; }
            ClipboardHistory.CopyText(text);
            int lines = text.Split('\n').Length;
            Hud.Show($"Copied {lines} line{(lines == 1 ? "" : "s")} of text");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void CopyTextFromImages(IEnumerable<byte[]> images) => CopyTextFromImages(images.Select(b => (Func<byte[]?>)(() => b)).ToList());

    /// <summary>Converts next to the originals in the background, then shows the first new file in Explorer.</summary>
    private void ConvertImages(List<string> files, ImageConvert.Target? target, double scale)
    {
        HidePalette();
        Hud.Show($"Converting {files.Count} image{(files.Count == 1 ? "" : "s")}…");
        Task.Run(() => ImageConvert.Convert(files, target, scale)).ContinueWith(t =>
        {
            var written = t.IsCompletedSuccessfully ? t.Result : new List<string>();
            Hud.Show(written.Count == 0 ? "Couldn't convert that image" : "Saved " + string.Join(", ", written.Select(Path.GetFileName)));
            if (written.Count > 0) ShowInExplorer(written[0]);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ---- Self-test -------------------------------------------------------------------------------

    /// <summary>Calculator and query history, pins, favourites and Reset Ranking, through the real code paths
    /// (no action is run, so the clipboard is never touched). Uses the test run's own data folder.</summary>
    public Dictionary<string, string> TestHistoryAndPins()
    {
        var output = new Dictionary<string, string>();
        History.ForgetLoaded();
        // Calculator History: "using" the top answer records it, newest first.
        foreach (var q in new[] { "2*(3+4)", "5 km to mi" })
        {
            TestQuery(q);
            Results.ItemsSource = rows;
            Results.SelectedIndex = 0;
            NoteUse();
        }
        Enter(Mode.CalcHistory);
        output["calcHistory"] = $"{hits.Count} " + string.Join(", ", hits.Select(h => $"{h.Title} [{h.Subtitle}]"));
        SetQuery("3+4");
        Refresh();
        output["calcHistory:3+4"] = string.Join(", ", hits.Select(h => h.Title));
        output["calcFile"] = File.Exists(History.CalcFile) || History.Calculations.Count > 0 ? "ok" : "missing";
        // Query history: ↑ on the empty root search recalls the last search, ↑ again the one before.
        Enter(Mode.Root);
        Results.ItemsSource = rows;
        Results.SelectedIndex = 0;
        HandleKey(Key.Up, ModifierKeys.None, false);
        var first = Query;
        HandleKey(Key.Up, ModifierKeys.None, false);
        output["queryHistory"] = $"{first} → {Query}";
        // Query pins: typing exactly the pinned search puts that action first.
        var next = Settings.Data.Clone();
        next.QueryPins["zzpin"] = "cmd:settings";
        Settings.Update(next);
        output["pin"] = TestQuery("zzpin").FirstOrDefault()?.Action ?? "-";
        next = Settings.Data.Clone();
        next.QueryPins.Remove("zzpin");
        // Favourites: on the empty search, in their own section, and no longer under Commands.
        next.Favorites.Add(new RecentItem((int)Kind.Command, "BetterPalette Settings", "BetterPalette", "cmd:settings"));
        Settings.Update(next);
        TestQuery("");
        output["favorites"] = string.Join(", ", hits.Where(h => h.Action == "cmd:settings").Select(h => h.Detail));
        next = Settings.Data.Clone();
        next.Favorites.Clear();
        Settings.Update(next);
        // Reset Ranking: three picks for "zzrank" are taught, then forgotten (checked in the file the index reloads from).
        if (root.Catalog.FirstOrDefault(h => h.Kind == Kind.App) is { } someApp)
        {
            for (int i = 0; i < 3; i++) root.RecordChoice("zzrank", someApp.Action);
            bool before = root.Frecency.Contains("zzrank", StringComparison.Ordinal);
            ResetRanking(someApp);
            var file = File.Exists(FrecencyFile) ? File.ReadAllText(FrecencyFile) : "";
            output["resetRanking"] = $"{before} → {file.Contains("zzrank", StringComparison.Ordinal) || file.Contains(someApp.Action + "\t", StringComparison.Ordinal)}";
        }
        Enter(Mode.Root);
        return output;
    }

    /// <summary>Search Fonts with `query`: "count first-family [styles]".</summary>
    public string TestFonts(string query)
    {
        FontCatalog.LoadNow();
        Enter(Mode.Fonts);
        SetQuery(query);
        RefreshFonts();
        var firstFont = fontShown.FirstOrDefault();
        var styles = firstFont == null ? "" : string.Join("/", FontCatalog.Styles(firstFont, 4).Select(x => x.Style));
        var result = $"{hits.Count} {firstFont?.Name ?? "-"} [{styles}]";
        Enter(Mode.Root);
        return result;
    }

    /// <summary>The Ctrl+K titles for a fake clipboard item (image files), without touching the real history.</summary>
    public List<string> TestImageActions(string path)
    {
        Enter(Mode.Root);
        var fake = new ClipItem { Id = -42, Kind = ClipKind.File, Text = path, Created = DateTime.UtcNow };
        inlineClips[fake.Id] = fake;
        hits = new() { new Hit(Kind.Clipboard, Path.GetFileName(path), "", "clip:" + fake.Id) };
        rows = new() { new Row { Title = Path.GetFileName(path) } };
        Results.ItemsSource = rows;
        Results.SelectedIndex = 0;
        var titles = Actions().Select(a => a.Title).Where(t => t.StartsWith("Convert", StringComparison.Ordinal) || t.StartsWith("Resize", StringComparison.Ordinal) || t.Contains("OCR", StringComparison.Ordinal)).ToList();
        inlineClips.Remove(fake.Id);
        return titles;
    }

    /// <summary>The Ctrl+K list for a fake clipboard item ("Title [Ctrl+E]"), with `stacked` ids in the paste stack and
    /// the text the stack would paste; never touches the real history or clipboard.</summary>
    internal (List<string> Actions, string StackText, string Title) TestClipActions(ClipItem fake, params ClipItem[] stacked)
    {
        Enter(Mode.Root);
        pasteStack.Clear();
        pasteStack.AddRange(stacked.Select(s => s.Id));
        inlineClips[fake.Id] = fake;
        hits = new() { new Hit(Kind.Clipboard, ClipTitle(fake), "", "clip:" + fake.Id) };
        rows = new() { ClipRow(fake, null) };
        Results.ItemsSource = rows;
        Results.SelectedIndex = 0;
        var actions = Actions().Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{a.Shortcut}]").ToList();
        // The stack's text, from the fakes rather than the shared history.
        var byId = stacked.ToDictionary(s => s.Id);
        var text = StackText(pasteStack, byId.GetValueOrDefault);
        var title = rows[0].Title + " · " + rows[0].Accessory;
        pasteStack.Clear();
        inlineClips.Remove(fake.Id);
        return (actions, text, title);
    }

    /// <summary>Root search with the AI fallback: the section headers and where "Ask AI" lands.</summary>
    public string TestAskAi(string query)
    {
        TestQuery(query);
        UpdateAskHint();
        var ask = hits.FindIndex(h => h.Action.StartsWith("cmd:ai:", StringComparison.Ordinal));
        var web = hits.FindIndex(h => h.Kind == Kind.Web);
        var section = ask >= 0 && ask < rows.Count ? rows[ask].Section : null;
        return ask < 0 ? "no Ask AI row" : $"Ask AI at {ask}, web at {web}, section {section ?? "-"}, hint {AskHint.Visibility}";
    }

    /// <summary>The chat pane's text after a fake exchange (no network): the Markdown spans and the actions.</summary>
    public string TestChatRender()
    {
        Enter(Mode.Ai);
        chat.Messages.Add(new ChatMessage("user", "hello"));
        chat.Messages.Add(new ChatMessage("assistant", "Hi **there**, run `ls`."));
        RenderChat();
        var runs = ChatText.Inlines.OfType<Run>().Select(r => r.FontWeight == FontWeights.SemiBold ? $"<b>{r.Text}</b>" : r.FontFamily == CodeFont ? $"<code>{r.Text}</code>" : r.Text);
        var text = string.Concat(runs);
        var actions = string.Join(", ", ChatActions().Select(a => $"{a.Title} [{a.Shortcut}]"));
        chat.Reset();
        Enter(Mode.Root);
        return $"{text} | {actions}";
    }
}
