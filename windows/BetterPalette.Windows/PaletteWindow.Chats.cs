// Ask AI's other views (ROADMAP 5.3, 5.6, 5.12; Windows first, the Mac has none of them yet). They live inside
// Mode.Ai rather than as modes of their own, so the palette's core only knows two hooks (Enter resets the view,
// Refresh asks RefreshAi for rows):
//   Chat       the conversation (PaletteWindow.Modes.cs), now saved when an answer ends;
//   History    "AI Chats": the saved conversations, searched as you type. ↵ opens, Ctrl+R renames, Ctrl+P pins,
//              Ctrl+D deletes, Ctrl+N starts a new chat. Ctrl+H from a chat;
//   Models     the model for this chat (Ctrl+M): the default, the main provider's other models, the other
//              providers' models, or any name you type;
//   Translate, Languages   the translator (PaletteWindow.Translate.cs).
// The lists are rows in the custom-drawn results list, like every other list. Also here: Regenerate (Ctrl+R),
// Copy Code Block (Ctrl+Shift+C), and Create AI Command.

using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    private enum AiView { Chat, History, Models, Translate, Languages, Questions, Options, Edit, Find, Agents, Projects } // Questions…Find: PaletteWindow.ChatDepth.cs; Agents: PaletteWindow.Agents.cs; Projects: PaletteWindow.Projects.cs

    private AiView aiView;
    /// <summary>Where Esc (or ⌫ on an empty field) goes back to from a list, and the text that was in the field there.</summary>
    private AiView? aiViewBack;
    private string aiDraft = "";
    /// <summary>The model picker was opened by "Regenerate with Model…": picking one asks the last question again with it.</summary>
    private bool modelRegenerates;

    private static bool IsAiList(AiView view) => view is AiView.History or AiView.Models or AiView.Languages or AiView.Questions or AiView.Options or AiView.Agents or AiView.Projects;

    /// <summary>The conversation, from wherever the palette is (another mode, or one of Ask AI's other views).</summary>
    private void EnterChat()
    {
        if (Mode != Mode.Ai) Enter(Mode.Ai);
        else if (aiView != AiView.Chat) ShowAiView(AiView.Chat);
    }

    /// <summary>Switches Ask AI to one of its views. `back`: where Esc returns (with the text that was typed there).</summary>
    private void ShowAiView(AiView view, AiView? back = null, string? query = null)
    {
        var draft = Mode == Mode.Ai ? Query : "";
        if (Mode != Mode.Ai) Enter(Mode.Ai);
        aiView = view;
        aiViewBack = back;
        if (view != AiView.Models) modelRegenerates = false;
        if (back != null) aiDraft = draft;
        CloseActions();
        bool list = IsAiList(view);
        Results.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        ChatScroll.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
        ModeChipText.Text = view switch
        {
            AiView.History => HistoryChip(),
            AiView.Models => modelRegenerates ? "Regenerate with" : "Model",
            AiView.Agents => "Agent",
            AiView.Projects => "Project",
            AiView.Questions or AiView.Options or AiView.Edit or AiView.Find => DepthChip(view),
            AiView.Translate => "Translate",
            AiView.Languages => pickingSource ? "Translate from" : "Translate into", // PaletteWindow.Translate.cs
            _ => chat.Agent?.Name ?? chat.Project?.Name ?? Mode.Ai.Title(),
        };
        Placeholder.Text = view switch
        {
            AiView.History => "Search chats…",
            AiView.Models => "Pick a model, or type its name…",
            AiView.Agents => "Pick the agent that answers from now on…",
            AiView.Projects => "Move this chat to a project…",
            AiView.Translate => TranslatePlaceholder(),
            AiView.Languages => "Search languages…",
            AiView.Questions or AiView.Options or AiView.Edit or AiView.Find => DepthPlaceholder(view),
            _ => Mode.Ai.Placeholder(),
        };
        SetQuery(query ?? "");
        Refresh();
        if (view == AiView.Models && rows.FindIndex(r => r.Accessory == "Current") is > 0 and var current)
        {
            Select(current); // the picker opens on the model in use
            SelectionChanged();
        }
        if (!list) RenderChat();
    }

    /// <summary>Esc in a list opened from a chat or the translator: back there, with what was typed.</summary>
    private void LeaveAiList()
    {
        var back = aiViewBack ?? AiView.Chat;
        ShowAiView(back, query: aiDraft);
        if (back == AiView.Translate) TranslateNow();
        SearchBox.CaretIndex = Query.Length;
    }

    /// <summary>Rows for Ask AI's list views (the conversation and a script's output have none).</summary>
    private void RefreshAi()
    {
        hits = new();
        rows = new();
        if (Mode != Mode.Ai) return;
        switch (aiView)
        {
            case AiView.History: RefreshChatHistory(); break;
            case AiView.Models: RefreshModels(); break;
            case AiView.Languages: RefreshLanguages(); break;
            case AiView.Translate: TranslateTyped(); break;
            case AiView.Questions: RefreshQuestions(); break; // PaletteWindow.ChatDepth.cs
            case AiView.Options: RefreshOptions(); break;
            case AiView.Agents: RefreshAgentPicker(); break; // PaletteWindow.Agents.cs
            case AiView.Projects: RefreshProjectPicker(); break; // PaletteWindow.Projects.cs
            case AiView.Find: RenderChat(); break; // the highlights follow what's typed
        }
    }

    private List<PaletteAction> AiViewActions() => aiView switch
    {
        AiView.History => ChatHistoryActions(),
        AiView.Models => ModelActions(),
        AiView.Languages => LanguageActions(),
        AiView.Translate => TranslateActions(),
        AiView.Questions => QuestionActions(),
        AiView.Options => OptionActions(),
        AiView.Agents => AgentPickActions(),
        AiView.Projects => ProjectPickActions(),
        AiView.Edit => new() { new("Ask Again from Here", "↵", SendEdit) },
        AiView.Find => FindActions(),
        _ => new(),
    };

    private string AiViewFooter() => aiView switch
    {
        AiView.History => (hits.Count == 0 ? HistoryChip() : $"{hits.Count} chat{(hits.Count == 1 ? "" : "s")}") + (historyFilter == ChatStore.Filter.Deleted ? " · kept 30 days" : ""),
        AiView.Questions => "↵ edit · Ctrl+B branch",
        AiView.Options => optionKind == "creativity" ? "Creativity for this chat" : "Reasoning effort for this chat",
        AiView.Agents => "The conversation stays; the agent answers from the next question",
        AiView.Projects => "The project's instructions, memory and files go with the next question",
        AiView.Edit => "↵ asks it again: the answers after it are replaced",
        AiView.Find => FindFooter(),
        AiView.Models => modelRegenerates ? "The last answer again, from this model (it stays this chat's model)" : "The model for this chat",
        AiView.Languages => $"{hits.Count} language{(hits.Count == 1 ? "" : "s")}",
        AiView.Translate => TranslateFooter(),
        _ => "",
    };

    private void RenderAiView()
    {
        if (aiView == AiView.Translate) RenderTranslator(); else UpdateFooter();
    }

    /// <summary>Keys in Ask AI's views. null: the chat's own keys (↑↓ scroll, Ctrl+N); false: the palette's usual
    /// keys (the lists move the selection, ↵ runs the action); true: done here.</summary>
    private bool? HandleAiViewKey(Key key, ModifierKeys mods)
    {
        switch (aiView)
        {
            case AiView.Chat:
                return null;
            case AiView.Edit or AiView.Find:
                return HandleDepthKey(key, mods); // PaletteWindow.ChatDepth.cs
            case AiView.History when key == Key.Tab && mods is ModifierKeys.None or ModifierKeys.Shift:
                CycleHistoryFilter(mods == ModifierKeys.Shift ? -1 : 1);
                return true;
            case AiView.Translate:
                if (key == Key.Tab && mods is ModifierKeys.None or ModifierKeys.Shift) { CycleLanguage(mods == ModifierKeys.Shift ? -1 : 1); return true; }
                if (key == Key.N && mods == ModifierKeys.Control) return true; // New Chat belongs to the conversation
                return key is Key.Up or Key.Down or Key.PageUp or Key.PageDown ? null : false;
            default:
                if (aiViewBack != null && !Settings.Data.EscapeCloses && (key == Key.Escape || (key == Key.Back && Query.Length == 0 && mods == ModifierKeys.None)))
                {
                    LeaveAiList();
                    return true;
                }
                if (key == Key.N && mods == ModifierKeys.Control && aiView == AiView.History) { StartNewChat(); return true; }
                return false;
        }
    }

    /// <summary>The root commands this file adds; false when `action` isn't one.</summary>
    private bool OpenAiExtra(string action)
    {
        switch (action)
        {
            case "cmd:ai-chats":
                RecordChoice(action);
                historyFilter = ChatStore.Filter.Active;
                ShowAiView(AiView.History);
                return true;
            case "cmd:translate":
                RecordChoice(action);
                OpenTranslator();
                return true;
            case "cmd:ai-chat-window":
                RecordChoice(action);
                OpenChatWindow(); // PaletteWindow.ChatWindow.cs
                return true;
            case "cmd:translate-selection":
                RecordChoice(action);
                TranslateSelection();
                return true;
            case "cmd:aicmd-create":
                CreateAiCommand();
                return true;
            default:
                return false;
        }
    }

    // ---- Saving ------------------------------------------------------------------------------------------

    /// <summary>When an answer has ended: the conversation goes to the chat list (again, over its earlier version).
    /// Not while it streams or waits for a tool approval, not for an AI command's one-off answer, not with history off.</summary>
    private void SaveChatIfDone()
    {
        if (chat.IsStreaming || chat.PendingApproval != null || aiReplacesSelection || !Settings.Data.AiChatHistory) return;
        if (chat.Messages.Count < 2 || chat.Messages[^1].Role != "assistant" || chat.Messages[^1].Content.Length == 0) return;
        chat.Saved = ChatStore.Shared.Save(chat.Stamp(chat.Saved ?? new SavedChat()), chat.Messages); // model, agent, tuning, project
    }

    /// <summary>A saved chat back on screen: its messages (screenshots weren't kept), its model, and its agent if that still exists.</summary>
    internal bool OpenSavedChat(Guid id)
    {
        if (ChatStore.Shared.Load(id) is not { } file) { Hud.Show("That chat's file is gone"); return false; }
        if (file.Chat.IsDeleted) ChatStore.Shared.Restore(id); // opened from Recently Deleted: it's back
        chat.Reset();
        chat.Attachments.Clear();
        chat.Chips.Clear();
        chat.Agent = Settings.Data.Agents.FirstOrDefault(a => a.Id.ToString().ToUpperInvariant() == file.Chat.Agent);
        chat.Model = file.Chat.Model;
        chat.Creativity = AiTuning.Normalize(file.Chat.Creativity, AiTuning.Creativities);
        chat.Reasoning = AiTuning.Normalize(file.Chat.Reasoning, AiTuning.Efforts);
        chat.Project = AiProjects.Find(file.Chat.Project, Settings.Data);
        foreach (var m in file.Messages) chat.Messages.Add(new ChatMessage(m.Role == "assistant" ? "assistant" : "user", m.Content) { MissingImages = m.Images, MissingContext = m.Context ?? new List<string>() });
        chat.Saved = ChatStore.Shared.Find(id) ?? file.Chat;
        aiReplacesSelection = false;
        ShowAiView(AiView.Chat);
        return true;
    }

    private void StartNewChat()
    {
        if (chat.Agent != null) { chat.Reset(); chat.Agent = null; } else NewChat();
        ShowAiView(AiView.Chat);
    }

    // ---- The chat list -----------------------------------------------------------------------------------

    private void RefreshChatHistory()
    {
        var found = ChatStore.Shared.Search(Query.Trim(), historyFilter);
        var today = DateTime.Now.Date;
        string? last = null;
        foreach (var c in found)
        {
            var day = c.UpdatedUtc.ToLocalTime().Date;
            var section = historyFilter != ChatStore.Filter.Active ? null : c.Pinned ? "Pinned" : day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday" : "Earlier";
            var about = c.AgentName.Length > 0 ? (c.Preview.Length > 0 ? $"{c.AgentName} · {c.Preview}" : c.AgentName) : c.Preview;
            if (c.ProjectName.Length > 0) about = $"📁 {c.ProjectName} · {about}"; // AiProjects.cs
            hits.Add(new Hit(Kind.Command, c.Title, about, "chat:" + c.Id.ToString().ToUpperInvariant()));
            rows.Add(new Row { Title = c.Title, Subtitle = about, Accessory = c.IsDeleted ? DeletedAccessory(c) : Relative(c.UpdatedUtc), Glyph = c.IsDeleted ? "" : c.Archived ? "" : c.Pinned ? "" : GlyphAi, Section = section != last ? section : null });
            last = section;
        }
        if (rows.Count > 0) return;
        var empty = Query.Trim().Length > 0 ? "No chats match"
            : historyFilter == ChatStore.Filter.Archived ? "No archived chats (Ctrl+E archives one)"
            : historyFilter == ChatStore.Filter.Deleted ? "Recently Deleted is empty: deleted chats stay here 30 days"
            : !Settings.Data.AiChatHistory ? "Chat history is off (Settings → AI)"
            : "No chats yet: what you ask in Ask AI is kept here";
        rows.Add(new Row { Title = empty, Glyph = GlyphAi });
    }

    private SavedChat? SelectedSavedChat =>
        SelectedHit is { } hit && hit.Action.StartsWith("chat:", StringComparison.Ordinal) && Guid.TryParse(hit.Action.AsSpan(5), out var id) ? ChatStore.Shared.Find(id) : null;

    private List<PaletteAction> ChatHistoryActions()
    {
        var list = new List<PaletteAction>();
        if (historyFilter == ChatStore.Filter.Deleted) return DeletedChatActions(SelectedSavedChat); // PaletteWindow.ChatDepth.cs
        if (SelectedSavedChat is { } c)
        {
            list.Add(new("Open Chat", "↵", () => OpenSavedChat(c.Id)));
            list.Add(new("Rename…", "Ctrl+R", () => RenameChat(c, AiView.History)));
            if (!c.Archived) list.Add(new(c.Pinned ? "Unpin" : "Pin", "Ctrl+P", () => { ChatStore.Shared.SetPinned(c.Id, !c.Pinned); SyncSaved(c.Id); Refresh(keepSelection: true); }));
            list.Add(new(c.Archived ? "Unarchive" : "Archive", "Ctrl+E", () => { ArchiveChat(c, !c.Archived); Refresh(keepSelection: true); }));
            list.Add(new("Delete", "Ctrl+D", () => { DeleteChat(c.Id); Refresh(keepSelection: true); }));
        }
        list.Add(new("New Chat", "Ctrl+N", StartNewChat));
        if (historyFilter == ChatStore.Filter.Active && ChatStore.Shared.CountOf(ChatStore.Filter.Active) > 0)
        {
            list.Add(new("Delete All Unpinned Chats", "Ctrl+Shift+D", () =>
            {
                int gone = ChatStore.Shared.MoveAllToDeleted(keepPinned: true);
                if (chat.Saved is { } open && ChatStore.Shared.Find(open.Id) is not { IsDeleted: false }) chat.Saved = null; // the one on screen is saved again with its next answer
                Hud.Show(gone == 0 ? "Nothing to delete: every chat is pinned" : $"Moved {gone} chat{(gone == 1 ? "" : "s")} to Recently Deleted");
                Refresh();
            }));
        }
        list.Add(new("Show Archived and Recently Deleted", "", () => CycleHistoryFilter(1)));
        return list;
    }

    /// <summary>The chat on screen follows a rename or pin made in the list.</summary>
    private void SyncSaved(Guid id)
    {
        if (chat.Saved?.Id == id) chat.Saved = ChatStore.Shared.Find(id);
    }

    /// <summary>To Recently Deleted (restorable for 30 days).</summary>
    private void DeleteChat(Guid id)
    {
        ChatStore.Shared.Delete(id);
        if (chat.Saved?.Id != id) return;
        var agent = chat.Agent;
        chat.Reset(); // the deleted conversation doesn't stay on screen (it would be saved again)
        chat.Agent = agent;
    }

    /// <summary>The inline prompt, prefilled with the title; an empty name goes back to the first question's.</summary>
    private void RenameChat(SavedChat c, AiView after)
    {
        Ask("Chat name", c.Title, null, name =>
        {
            ChatStore.Shared.Rename(c.Id, name);
            SyncSaved(c.Id);
            ShowAiView(after);
        });
    }

    // ---- The model picker ----------------------------------------------------------------------------------

    private void RefreshModels()
    {
        var s = Settings.Data;
        var q = Query.Trim();
        var current = chat.Model.Trim();
        var agentModel = chat.Agent is { Model.Length: > 0 } agent ? agent : null;
        foreach (var c in AiModels.Choices(s))
        {
            var title = c.IsDefault && agentModel != null ? AiModels.Describe(agentModel.Model, s) : c.Model;
            var subtitle = c.IsDefault ? (agentModel != null ? $"{agentModel.Name}'s model" : $"Default · {c.Provider}") : c.Provider;
            if (q.Length > 0 && !title.Contains(q, StringComparison.OrdinalIgnoreCase) && !subtitle.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            hits.Add(new Hit(Kind.Command, title, subtitle, "model:" + c.Reference));
            rows.Add(new Row { Title = title, Subtitle = subtitle, Accessory = string.Equals(c.Reference, current, StringComparison.OrdinalIgnoreCase) ? "Current" : "", Glyph = "" });
        }
        // Any other name: typed here, it's a model of the main provider (or "model@Provider name").
        if (q.Length > 0 && !ManagedPolicy.Current.LocksAiModel && !hits.Any(h => string.Equals(h.Action[6..], q, StringComparison.OrdinalIgnoreCase) || string.Equals(h.Title, q, StringComparison.OrdinalIgnoreCase)))
        {
            hits.Add(new Hit(Kind.Command, $"Use “{q}”", AiModels.Parse(q, s).Provider?.Name ?? AiProviders.Label(s.AiProvider), "model:" + q));
            rows.Add(new Row { Title = $"Use “{q}”", Subtitle = hits[^1].Subtitle, Glyph = "", Section = rows.Count > 0 ? "Another model" : null });
        }
        if (rows.Count == 0) rows.Add(new Row { Title = "Your organization sets the model", Glyph = "" });
    }

    private List<PaletteAction> ModelActions() =>
        SelectedHit is { } hit && hit.Action.StartsWith("model:", StringComparison.Ordinal)
            ? new() { new(modelRegenerates ? "Regenerate with This Model" : "Use This Model", "↵", () => PickModel(hit.Action[6..])) }
            : new();

    private void PickModel(string reference)
    {
        bool regenerate = modelRegenerates;
        chat.Model = reference.Trim();
        LeaveAiList();
        if (regenerate) RegenerateAnswer(); // the new answer replaces the last one, as Regenerate does
    }

    /// <summary>Ctrl+Shift+R: the model picker, then the last question again with the model picked.</summary>
    private void RegenerateWithModel()
    {
        if (chat.IsStreaming || !chat.Messages.Any(m => m.Role == "user")) return;
        modelRegenerates = true;
        ShowAiView(AiView.Models, AiView.Chat);
    }

    /// <summary>Ctrl+[ / Ctrl+]: the chat above or below this one in AI Chats (ChatStore.Neighbor).</summary>
    private void StepChat(int step)
    {
        if (chat.IsStreaming) { Hud.Show("Wait for the answer first"); return; }
        if (ChatStore.Shared.Neighbor(chat.Saved?.Id, step) is not { } next) { Hud.Show(step < 0 ? "No newer chat" : "No older chat"); return; }
        OpenSavedChat(next.Id);
    }

    // ---- The conversation's extra actions ----------------------------------------------------------------

    private void AddChatActions(List<PaletteAction> list)
    {
        var s = Settings.Data;
        if (!chat.IsStreaming && chat.Messages.Any(m => m.Role == "user"))
        {
            list.Add(new("Regenerate Answer", "Ctrl+R", RegenerateAnswer));
            if (!ManagedPolicy.Current.LocksAiModel) list.Add(new("Regenerate with Model…", "Ctrl+Shift+R", RegenerateWithModel));
        }
        var blocks = AiChat.CodeBlocks(chat.LastAnswer);
        if (blocks.Count == 1)
        {
            list.Add(new("Copy Code Block", "Ctrl+Shift+C", () => Copy(blocks[0].Text, "Copied the code")));
        }
        else if (blocks.Count > 1)
        {
            // Several: Ctrl+Shift+C opens this list on them, numbered as in the answer.
            list.Add(new("Copy Code…", "Ctrl+Shift+C", () =>
            {
                OpenActions();
                actionFilter = "code block";
                ApplyActionFilter();
            }));
            for (int i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                list.Add(new($"Copy Code Block {i + 1}{(block.Language.Length == 0 ? "" : " · " + block.Language)}", "", () => Copy(block.Text, "Copied the code")));
            }
        }
        list.Add(new("Chat History", "Ctrl+H", () => ShowAiView(AiView.History, AiView.Chat)));
        if (Settings.Data.AiChatHistory && !chat.IsStreaming)
        {
            list.Add(new("Previous Chat", "Ctrl+[", () => StepChat(-1)));
            list.Add(new("Next Chat", "Ctrl+]", () => StepChat(1)));
        }
        if (!ManagedPolicy.Current.LocksAiModel) list.Add(new($"Change Model… ({chat.ModelLabel(s)})", "Ctrl+M", () => ShowAiView(AiView.Models, AiView.Chat)));
        if (chat.Saved is { } saved)
        {
            list.Add(new("Rename Chat…", "", () => RenameChat(saved, AiView.Chat)));
            list.Add(new(saved.Pinned ? "Unpin Chat" : "Pin Chat", "", () =>
            {
                ChatStore.Shared.SetPinned(saved.Id, !saved.Pinned);
                SyncSaved(saved.Id);
                Hud.Show(saved.Pinned ? "Unpinned" : "Pinned in AI Chats");
            }));
            list.Add(new("Delete Chat", "", () => { DeleteChat(saved.Id); RenderChat(); }));
        }
        if (!aiReplacesSelection && chat.Messages.FirstOrDefault(m => m.Role == "user") is { } first)
            list.Add(new("Save Question as AI Command…", "", () => CreateAiCommand(first.Content)));
        AddDepthActions(list); // edit, branch, find, creativity, reasoning, archive (PaletteWindow.ChatDepth.cs)
    }

    private void RegenerateAnswer()
    {
        chat.Regenerate(ChatUpdate);
        RenderChat();
    }

    /// <summary>An answer with ``` fences: prose as usual, each block in the code font under "code n · language"
    /// (the number Copy Code Block uses).</summary>
    internal static void AddAnswerWithCode(InlineCollection inlines, string text, Brush secondary, double size = 0)
    {
        int n = 0;
        var segments = AiChat.Segments(text);
        for (int i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (!segment.IsCode)
            {
                AddMarkdown(inlines, segment.Text.Trim('\n'), size);
            }
            else if (segment.Text.Trim().Length > 0)
            {
                n++;
                inlines.Add(new Run($"code {n}{(segment.Language.Length == 0 ? "" : " · " + segment.Language)}") { FontSize = 11, Foreground = secondary });
                inlines.Add(new Run("  ·  ") { FontSize = 11, Foreground = secondary });
                inlines.Add(CopyLink(segment.Text, secondary)); // the mouse's Copy Code Block (PaletteWindow.Mouse.cs)
                inlines.Add(new LineBreak());
                inlines.Add(new Run(segment.Text) { FontFamily = CodeFont, FontSize = 12.5 });
            }
            else continue;
            if (i < segments.Count - 1) inlines.Add(new LineBreak());
        }
    }

    // ---- Create AI Command -------------------------------------------------------------------------------

    /// <summary>Asks for a name, then the instruction (unless it's given: a chat's first question), and adds the
    /// command to Settings → AI. The selection goes after the instruction, or where {selection} is.</summary>
    private void CreateAiCommand(string prompt = "")
    {
        void Add(string name, string text)
        {
            var next = Settings.Data.Clone();
            next.AiCommands.Add(new AiCommand { Name = name, Prompt = text });
            Settings.Update(next);
            Hud.Show($"Created “{name}”: select text, then type its name");
        }
        Ask("AI command name", "", null, name =>
        {
            if (name.Length == 0) { Hud.Show("An AI command needs a name"); return; }
            if (prompt.Trim().Length > 0) { Add(name, prompt.Trim()); return; }
            Ask("Instruction (e.g. Rewrite the text below as a haiku)", "", null, text =>
            {
                if (text.Length == 0) { Hud.Show("An AI command needs an instruction"); return; }
                Add(name, text);
            });
        });
    }

    // ---- Self-test and snapshots ---------------------------------------------------------------------------

    internal string TestAiView => aiView.ToString();

    /// <summary>Opens one of the views as its command or key would: "History", "Models", "Translate", "Languages", "Chat".</summary>
    internal void TestShowAiView(string view, bool fromChat = false)
    {
        var target = Enum.Parse<AiView>(view);
        if (target == AiView.Translate) { translateTarget = Translator.Targets(Settings.Data)[0]; translatePasted = null; translateSource = ""; }
        ShowAiView(target, fromChat ? (target == AiView.Languages ? AiView.Translate : AiView.Chat) : null);
    }

    // TestType, TestKey, TestSelect and TestFooter are PaletteWindow.Extensions.cs's.

    /// <summary>The rows on screen: "Section> Title | Subtitle | Accessory".</summary>
    internal List<string> TestAiRows() => rows.Select(r => $"{(r.Section == null ? "" : r.Section + "> ")}{r.Title} | {r.Subtitle} | {r.Accessory}").ToList();

    /// <summary>The Ctrl+K list for the selection ("Title [Ctrl+R]").</summary>
    internal List<string> TestAiActions() => Actions().Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{a.Shortcut}]").ToList();

    /// <summary>Runs the action whose title starts with `title` for the selection; false when there's none.</summary>
    internal bool TestRunAction(string title)
    {
        if (Actions().FirstOrDefault(a => a.Title.StartsWith(title, StringComparison.Ordinal)) is not { } action) return false;
        action.Run();
        return true;
    }

    /// <summary>Sends a question as ↵ in the chat would (through ChatUpdate, so the answer is saved).</summary>
    internal void TestSend(string text) => SendAi(text);

    internal string TestQueryText => Query;

    internal string TestPlaceholder => Placeholder.Text;

    internal void TestRunAiCommand(AiCommand command, Action<Task> started) => RunAiCommand(command, started);

    internal void TestCreateAiCommand() => CreateAiCommand();
}
