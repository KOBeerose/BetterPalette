// Chat depth in the palette (Windows first, Raycast's AI Chat): edit an earlier question and run the chat again
// from it, branch a chat from a question (or duplicate it), find in the chat, creativity and reasoning effort per
// chat, archive, and Recently Deleted. Views of Mode.Ai like the others (PaletteWindow.Chats.cs):
//   Questions  your questions in this chat: ↵ edits one, Ctrl+B branches from it, Ctrl+Shift+C copies it;
//   Edit       the question in the field: ↵ drops it and everything after it, then asks it as edited (Raycast's
//              behaviour; Branch keeps the old conversation instead);
//   Find       Ctrl+F: matches highlighted as you type, ↵ / F3 next, Shift+↵ / Shift+F3 previous, Esc back;
//   Options    creativity or reasoning effort for this chat (saved with it, sent only where the provider takes it).
// AI Chats (History) has three lists, Tab between them: the chats, Archived, Recently Deleted (30 days, restorable).

using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    private ChatStore.Filter historyFilter = ChatStore.Filter.Active;
    private int editIndex = -1;
    private string optionKind = "creativity";
    private int findIndex;
    private readonly List<Run> findRuns = new();

    private static readonly Brush FindMatch = Frozen(Color.FromArgb(0x70, 0xFF, 0xD6, 0x0A));
    private static readonly Brush FindCurrent = Frozen(Color.FromRgb(0xFF, 0x9F, 0x0A));

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private string DepthChip(AiView view) => view switch
    {
        AiView.Questions => "Questions",
        AiView.Options => optionKind == "creativity" ? "Creativity" : "Reasoning",
        AiView.Edit => $"Edit question {QuestionNumber(editIndex)}",
        AiView.Find => "Find in Chat",
        _ => "",
    };

    private string DepthPlaceholder(AiView view) => view switch
    {
        AiView.Questions => "Search your questions…",
        AiView.Options => optionKind == "creativity" ? "How creative the answers are…" : "How much the model thinks first…",
        AiView.Edit => "Edit the question; ↵ asks it again from here",
        AiView.Find => "Find in this chat…",
        _ => "",
    };

    private int QuestionNumber(int index) => chat.Messages.Take(Math.Max(0, index) + 1).Count(m => m.Role == "user");

    // ---- Keys --------------------------------------------------------------------------------------------

    /// <summary>Keys for Edit and Find (the conversation stays on screen). null: not one of them.</summary>
    private bool? HandleDepthKey(Key key, ModifierKeys mods)
    {
        if (aiView is not (AiView.Edit or AiView.Find)) return null;
        if (key == Key.Escape && mods == ModifierKeys.None) { LeaveAiList(); return true; }
        if (aiView == AiView.Find)
        {
            if (key == Key.F3) { StepFind(mods == ModifierKeys.Shift ? -1 : 1); return true; }
            if (key == Key.F && mods == ModifierKeys.Control) { SearchBox.SelectAll(); return true; }
        }
        return key is Key.Up or Key.Down or Key.PageUp or Key.PageDown && mods == ModifierKeys.None ? null : false;
    }

    /// <summary>Tab in AI Chats: the chats → Archived → Recently Deleted.</summary>
    private void CycleHistoryFilter(int step)
    {
        historyFilter = (ChatStore.Filter)(((int)historyFilter + step + 3) % 3);
        ModeChipText.Text = HistoryChip();
        Refresh();
    }

    private string HistoryChip() => historyFilter switch
    {
        ChatStore.Filter.Archived => "Archived Chats",
        ChatStore.Filter.Deleted => "Recently Deleted",
        _ => "AI Chats",
    };

    // ---- Rows --------------------------------------------------------------------------------------------

    private void RefreshQuestions()
    {
        var q = Query.Trim();
        for (int i = 0; i < chat.Messages.Count; i++)
        {
            var m = chat.Messages[i];
            if (m.Role != "user") continue;
            if (q.Length > 0 && !m.Content.Contains(q, StringComparison.CurrentCultureIgnoreCase)) continue;
            var answer = i + 1 < chat.Messages.Count && chat.Messages[i + 1].Role == "assistant" ? chat.Messages[i + 1].Content : "";
            var title = m.Content.ReplaceLineEndings(" ").Trim();
            hits.Add(new Hit(Kind.Command, title, answer, "question:" + i));
            rows.Add(new Row { Title = title.Length > 120 ? title[..119] + "…" : title, Subtitle = answer.ReplaceLineEndings(" ").Trim() is var a && a.Length > 120 ? a[..119] + "…" : answer.ReplaceLineEndings(" ").Trim(), Accessory = $"#{QuestionNumber(i)}", Glyph = GlyphAi });
        }
        if (rows.Count == 0) rows.Add(new Row { Title = chat.Messages.Count == 0 ? "No questions in this chat yet" : "No question matches", Glyph = GlyphAi });
    }

    private int SelectedQuestion => SelectedHit is { } hit && hit.Action.StartsWith("question:", StringComparison.Ordinal) && int.TryParse(hit.Action.AsSpan(9), out var i) ? i : -1;

    private List<PaletteAction> QuestionActions()
    {
        int i = SelectedQuestion;
        if (i < 0 || i >= chat.Messages.Count) return new();
        var text = chat.Messages[i].Content;
        return new()
        {
            new("Edit and Ask Again", "↵", () => BeginEdit(i)),
            new("Branch Chat from Here", "Ctrl+B", () => BranchChat(i)),
            new("Copy Question", "Ctrl+Shift+C", () => Copy(text, "Copied the question")),
        };
    }

    private void RefreshOptions()
    {
        var values = optionKind == "creativity" ? AiTuning.Creativities : AiTuning.Efforts;
        var current = optionKind == "creativity" ? chat.Creativity : chat.Reasoning;
        var provider = AiProviders.Normalize(Settings.Data.AiProvider);
        foreach (var v in values)
        {
            var title = optionKind == "creativity" ? AiTuning.CreativityLabel(v) : AiTuning.EffortLabel(v);
            var about = optionKind == "creativity"
                ? v.Length == 0 ? "The provider's own temperature" : $"temperature {AiTuning.Temperature(v, provider)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} (Anthropic: not sent with thinking, nor to Claude 4.7 and later)"
                : v.Length == 0 ? "The model's own default" : provider == "ollama" ? "Not sent to Ollama" : provider == "anthropic" ? "Adaptive thinking at this effort (a thinking budget on older Claude models)" : $"reasoning_effort: {v} (reasoning models only)";
            if (Query.Trim().Length > 0 && !title.Contains(Query.Trim(), StringComparison.CurrentCultureIgnoreCase)) continue;
            hits.Add(new Hit(Kind.Command, title, about, "option:" + v));
            rows.Add(new Row { Title = title, Subtitle = about, Accessory = v == current ? "Current" : "", Glyph = optionKind == "creativity" ? "" : "" });
        }
    }

    private List<PaletteAction> OptionActions() =>
        SelectedHit is { } hit && hit.Action.StartsWith("option:", StringComparison.Ordinal)
            ? new() { new("Use This", "↵", () => PickOption(hit.Action[7..])) }
            : new();

    private void PickOption(string value)
    {
        if (optionKind == "creativity") chat.Creativity = value; else chat.Reasoning = value;
        if (chat.Saved is { } saved && ChatStore.Shared.Find(saved.Id) != null)
        {
            saved.Creativity = chat.Creativity;
            saved.Reasoning = chat.Reasoning;
            chat.Saved = ChatStore.Shared.Save(saved, chat.Messages); // remembered with the chat
        }
        LeaveAiList();
    }

    private void ShowOptions(string kind)
    {
        optionKind = kind;
        ShowAiView(AiView.Options, AiView.Chat);
        var current = kind == "creativity" ? chat.Creativity : chat.Reasoning;
        if (hits.FindIndex(h => h.Action == "option:" + current) is >= 0 and var at) { Select(at); SelectionChanged(); }
    }

    // ---- Edit and Branch ---------------------------------------------------------------------------------

    private void BeginEdit(int index)
    {
        if (index < 0 || index >= chat.Messages.Count || chat.Messages[index].Role != "user") return;
        if (chat.IsStreaming) { Hud.Show("Wait for the answer, or start a new chat"); return; }
        var back = aiView == AiView.Questions ? aiViewBack : AiView.Chat;
        var draft = aiView == AiView.Chat ? Query : aiDraft;
        editIndex = index;
        ShowAiView(AiView.Edit, back ?? AiView.Chat, chat.Messages[index].Content);
        aiDraft = draft; // what was typed in the chat comes back after
        SearchBox.CaretIndex = Query.Length;
    }

    private void EditLastQuestion() => BeginEdit(chat.Messages.FindLastIndex(m => m.Role == "user"));

    private void SendEdit()
    {
        var text = Query.Trim();
        if (text.Length == 0) return;
        int index = editIndex;
        editIndex = -1;
        ShowAiView(AiView.Chat, query: aiDraft);
        chat.EditAndResend(index, text, ChatUpdate);
        RenderChat();
    }

    /// <summary>A new chat with this one's messages up to the answer of question `index` (all of them for Duplicate),
    /// its model and settings; saved and opened. The original stays as it was.</summary>
    internal Guid? BranchChat(int index)
    {
        if (chat.Messages.Count == 0) return null;
        int end = index < 0 ? chat.Messages.Count : Math.Min(chat.Messages.Count, index + (index + 1 < chat.Messages.Count && chat.Messages[index + 1].Role == "assistant" ? 2 : 1));
        var copy = chat.Messages.Take(end).Select(m => new ChatMessage(m.Role, m.Content, m.Images) { MissingImages = m.MissingImages, Chips = m.Chips, MissingContext = m.MissingContext }).ToList();
        var title = (chat.Saved?.Title is { Length: > 0 } t ? t : ChatStore.TitleFor(copy.FirstOrDefault(m => m.Role == "user")?.Content ?? "")) + (index < 0 ? " (copy)" : " (branch)");
        var (agent, project) = (chat.Agent, chat.Project);
        var (model, creativity, reasoning) = (chat.Model, chat.Creativity, chat.Reasoning);
        if (!Settings.Data.AiChatHistory)
        {
            // Nothing is saved: the branch replaces the conversation on screen.
            chat.Reset();
            (chat.Agent, chat.Project) = (agent, project);
            (chat.Model, chat.Creativity, chat.Reasoning) = (model, creativity, reasoning);
            chat.Messages.AddRange(copy);
            ShowAiView(AiView.Chat);
            Hud.Show("Branched (chat history is off: not saved)");
            return null;
        }
        var saved = ChatStore.Shared.Save(new SavedChat
        {
            Title = title, Renamed = true, Model = model.Trim(), Agent = agent?.Id.ToString().ToUpperInvariant() ?? "", AgentName = agent?.Name ?? "",
            Creativity = creativity, Reasoning = reasoning, Project = project?.Key ?? "", ProjectName = project?.Name ?? "",
        }, copy);
        // In memory the pictures and context are still there: keep them for this session.
        chat.Reset();
        (chat.Agent, chat.Project) = (agent, project);
        (chat.Model, chat.Creativity, chat.Reasoning) = (model, creativity, reasoning);
        chat.Messages.AddRange(copy);
        chat.Saved = saved;
        aiReplacesSelection = false;
        ShowAiView(AiView.Chat);
        Hud.Show(index < 0 ? "Duplicated: you're in the copy" : "Branched: you're in the new chat");
        return saved.Id;
    }

    // ---- Find ------------------------------------------------------------------------------------------------

    private void OpenFind()
    {
        if (chat.Messages.Count == 0) { Hud.Show("Nothing to find in yet"); return; }
        findIndex = 0;
        ShowAiView(AiView.Find, AiView.Chat);
    }

    private List<PaletteAction> FindActions() => new()
    {
        new("Next Match", "↵", () => StepFind(1)),
        new("Done", "Ctrl+↵", LeaveAiList),
        new("Previous Match", "Shift+↵", () => StepFind(-1)),
    };

    private void StepFind(int step)
    {
        if (findRuns.Count == 0) return;
        findIndex = (findIndex + step + findRuns.Count) % findRuns.Count;
        RenderChat();
    }

    private string FindFooter() => Query.Trim().Length == 0 ? "Find in Chat" : findRuns.Count == 0 ? "No matches" : $"{findIndex + 1} of {findRuns.Count} match{(findRuns.Count == 1 ? "" : "es")}";

    /// <summary>After RenderChat: in Find, every match of the field's text gets a highlight (the current one stronger)
    /// and the current one is scrolled into view.</summary>
    private void DecorateChat()
    {
        findRuns.Clear();
        if (aiView != AiView.Find) return;
        var q = Query.Trim();
        if (q.Length == 0) { UpdateFooter(); return; }
        foreach (var inline in ChatText.Inlines.ToList())
        {
            if (inline is not Run run || run.Text.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
            var text = run.Text;
            int at = 0;
            while (at < text.Length)
            {
                int hit = text.IndexOf(q, at, StringComparison.CurrentCultureIgnoreCase);
                if (hit < 0) { ChatText.Inlines.InsertBefore(run, Like(run, text[at..])); break; }
                if (hit > at) ChatText.Inlines.InsertBefore(run, Like(run, text[at..hit]));
                var match = Like(run, text.Substring(hit, q.Length));
                ChatText.Inlines.InsertBefore(run, match);
                findRuns.Add(match);
                at = hit + q.Length;
            }
            ChatText.Inlines.Remove(run);
        }
        if (findRuns.Count == 0) { UpdateFooter(); return; }
        findIndex = Math.Clamp(findIndex, 0, findRuns.Count - 1);
        for (int i = 0; i < findRuns.Count; i++)
        {
            findRuns[i].Background = i == findIndex ? FindCurrent : FindMatch;
            if (i == findIndex) findRuns[i].Foreground = Brushes.Black;
        }
        var current = findRuns[findIndex];
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            try
            {
                var rect = current.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                if (!rect.IsEmpty) ChatScroll.ScrollToVerticalOffset(Math.Max(0, rect.Top - ChatScroll.ViewportHeight / 3));
            }
            catch (InvalidOperationException) { } // replaced by a newer render meanwhile
        });
        UpdateFooter();
    }

    private static Run Like(Run model, string text)
    {
        var run = new Run(text) { FontWeight = model.FontWeight, FontStyle = model.FontStyle, FontFamily = model.FontFamily, FontSize = model.FontSize };
        if (model.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue) run.Foreground = model.Foreground; // else it inherits the chat's
        return run;
    }

    // ---- History: archive and Recently Deleted ------------------------------------------------------------------

    private static string DeletedAccessory(SavedChat c)
    {
        var deleted = AiMemory.Reference.AddSeconds(c.Deleted);
        int left = Math.Max(0, (int)Math.Ceiling(ChatStore.KeepDeletedDays - (DateTime.UtcNow - deleted).TotalDays));
        return $"{left} day{(left == 1 ? "" : "s")} left";
    }

    private List<PaletteAction> DeletedChatActions(SavedChat? c)
    {
        var list = new List<PaletteAction>();
        if (c != null)
        {
            list.Add(new("Restore Chat", "↵", () => { ChatStore.Shared.Restore(c.Id); Hud.Show("Restored to AI Chats"); Refresh(keepSelection: true); }));
            list.Add(new("Delete Permanently", "Ctrl+D", () => { ChatStore.Shared.DeletePermanently(c.Id); Refresh(keepSelection: true); }));
        }
        if (ChatStore.Shared.CountOf(ChatStore.Filter.Deleted) > 0)
            list.Add(new("Empty Recently Deleted", "Ctrl+Shift+D", () => { int n = ChatStore.Shared.EmptyDeleted(); Hud.Show($"Deleted {n} chat{(n == 1 ? "" : "s")} for good"); Refresh(); }));
        list.Add(new("Back to AI Chats", "Tab", () => { historyFilter = ChatStore.Filter.Deleted; CycleHistoryFilter(1); }));
        return list;
    }

    private void ArchiveChat(SavedChat c, bool archive)
    {
        ChatStore.Shared.SetArchived(c.Id, archive);
        SyncSaved(c.Id);
        Hud.Show(archive ? "Archived (Tab in AI Chats shows archived chats)" : "Back in AI Chats");
    }

    /// <summary>The conversation's extra actions from this file (Ctrl+K in a chat).</summary>
    private void AddDepthActions(List<PaletteAction> list)
    {
        bool any = chat.Messages.Any(m => m.Role == "user");
        if (any && !chat.IsStreaming)
        {
            list.Add(new("Edit Last Question", "Ctrl+E", EditLastQuestion));
            list.Add(new("Edit or Branch a Question…", "", () => ShowAiView(AiView.Questions, AiView.Chat)));
        }
        if (chat.Messages.Count > 0) list.Add(new("Find in Chat", "Ctrl+F", OpenFind));
        list.Add(new("Move to Chat Window", "Ctrl+J", MoveToChatWindow)); // PaletteWindow.ChatWindow.cs
        if (any && !chat.IsStreaming) list.Add(new("Duplicate Chat", "", () => BranchChat(-1)));
        list.Add(new($"Creativity… ({AiTuning.CreativityLabel(chat.Creativity)})", "", () => ShowOptions("creativity")));
        list.Add(new($"Reasoning Effort… ({AiTuning.EffortLabel(chat.Reasoning)})", "", () => ShowOptions("reasoning")));
        if (chat.Saved is { } saved && ChatStore.Shared.Find(saved.Id) is { IsDeleted: false } live)
        {
            list.Add(new(live.Archived ? "Unarchive Chat" : "Archive Chat", "", () =>
            {
                ArchiveChat(live, !live.Archived);
                if (!live.Archived) StartNewChat(); // archived: out of the way, as in Raycast
            }));
        }
        AddChipActions(list); // remove waiting context (PaletteWindow.AiContext.cs)
    }

    // ---- Self-test ---------------------------------------------------------------------------------------------

    internal int TestFindCount => findRuns.Count;
    /// <summary>Any run without a brush would be invisible (the split runs must inherit the chat's colour).</summary>
    internal bool TestFindInvisibleText => ChatText.Inlines.OfType<Run>().Any(r => r.Foreground == null);
    internal int TestFindIndex => findIndex;
    internal string TestHistoryFilter => historyFilter.ToString();
    internal void TestResetHistoryFilter() => historyFilter = ChatStore.Filter.Active;
}
