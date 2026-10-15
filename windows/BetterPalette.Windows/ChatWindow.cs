// The AI Chat window (Windows first, Raycast's AI Chat): a chat in its own resizable window, beside the palette.
// "Move to Chat Window" (Ctrl+J in the palette's chat) hands the palette's conversation over, even mid-answer; the
// "AI Chat" root command opens it on a new chat. Same chats as the palette (ChatStore): the sidebar lists them
// (Chats, Archived, Recently Deleted), searchable, with pin, archive, delete and restore on right-click.
// In the header: the model (Ctrl+M in the palette), creativity and reasoning effort, and Always on Top
// (`windowsAiChatAlwaysOnTop`). In the conversation: Edit and Branch on each question, Copy on each answer,
// Regenerate on the last; a tool call's approval as buttons; Ctrl+F finds in the chat. Context (AiContext.cs) shows as
// chips above the box, removable; Attach adds a text file or a picture. Enter sends, Shift+Enter adds a line.
//
// The look is the Settings window's (WPF's Fluent theme, SettingsTheme.xaml, Mica). Memory: nothing exists until it's
// first opened, and closing it releases everything (no static reference stays but `current`, cleared on Closed);
// an answer still being written when it closes is stopped and saved as it is.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed class ChatWindow : Window
{
    private static ChatWindow? current;
    internal static ChatWindow? Current => current;

    private AiChat chat;
    private readonly TextBox search;
    private readonly ComboBox filter;
    private readonly StackPanel list; // plain rows, not a ListBox: removed ListBoxItems stayed referenced (UI Automation peers) and kept the closed window alive
    private readonly TextBlock title;
    private readonly TextBlock subtitle;
    private readonly ComboBox model, creativity, reasoning, agent, project;
    private readonly ToggleButton onTop;
    private readonly StackPanel conversation;
    private readonly ScrollViewer scroll;
    private readonly WrapPanel chips;
    private readonly TextBox composer;
    private readonly TextBlock composerHint;
    private readonly Button send;
    private readonly Border editBanner;
    private readonly TextBlock editText;
    private readonly Border findBar;
    private readonly TextBox findBox;
    private readonly TextBlock findCount;
    private readonly DispatcherTimer poll;
    private int editIndex = -1;
    private int findIndex;
    private readonly List<(Run Run, TextBlock Owner)> findRuns = new();
    private bool syncing;
    private bool wasBusy;
    private AiChat.Approval? shownApproval;

    internal AiChat Chat => chat;
    internal int FindCount => findRuns.Count;
    internal int FindIndex => findIndex;

    /// <summary>Opens the window (or brings it back): on `adopt` (the palette's chat, handed over), on a saved chat, or
    /// on the chat it already shows. `show: false` (tests, snapshots) puts it off-screen, never activated.</summary>
    public static ChatWindow Open(AiChat? adopt = null, Guid? chatId = null, string draft = "", bool show = true)
    {
        var w = current ?? new ChatWindow();
        current = w;
        if (adopt != null) w.Adopt(adopt);
        else if (chatId is { } id) w.OpenSaved(id);
        if (draft.Length > 0) { w.composer.Text = draft; w.composer.CaretIndex = draft.Length; }
        if (show)
        {
            if (!w.IsVisible) w.Show();
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            Win32.ForceForeground(new WindowInteropHelper(w).Handle);
            w.Activate();
            w.composer.Focus();
        }
        else if (!w.IsVisible)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -20000;
            w.Top = -20000;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
            w.Show();
        }
        return w;
    }

    private ChatWindow()
    {
        chat = NewChat();
        Title = "AI Chat";
        Width = 1000;
        Height = 700;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ThemeMode = ThemeMode.System;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 14;
        Topmost = Settings.Data.WindowsAiChatAlwaysOnTop;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/SettingsTheme.xaml") });
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush");
        SourceInitialized += (_, _) => Dwm.ApplyMica(new WindowInteropHelper(this).Handle, Dwm.AppsUseDarkTheme());

        // ---- Sidebar: search, which list, the chats, New Chat ----
        search = new TextBox { MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 4, 6, 4), ToolTip = "Search chats" };
        var searchHint = new TextBlock { Text = "Search chats…", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        searchHint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        search.TextChanged += (_, _) => { searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; RenderList(); };
        var searchField = new Grid { Margin = new Thickness(12, 12, 12, 6), Children = { search, searchHint } };
        filter = new ComboBox { Margin = new Thickness(12, 0, 12, 8) };
        foreach (var label in new[] { "Chats", "Archived", "Recently Deleted" }) filter.Items.Add(label);
        filter.SelectedIndex = 0;
        filter.SelectionChanged += (_, _) => RenderList();
        list = new StackPanel { Margin = new Thickness(4, 0, 4, 0), Background = Brushes.Transparent };
        list.ContextMenu = new ContextMenu();
        list.ContextMenuOpening += MenuOpening;
        list.MouseLeftButtonUp += (_, e) =>
        {
            if (RowOf(e.OriginalSource) is not { Tag: Guid id }) return;
            if (CurrentFilter == ChatStore.Filter.Deleted) return; // restore from the menu first
            OpenSaved(id);
        };
        var listScroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var newChat = new Button { Content = "New Chat", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(12, 8, 12, 12), HorizontalAlignment = HorizontalAlignment.Stretch, ToolTip = "Ctrl+N" };
        newChat.Click += (_, _) => StartNew();
        var side = new DockPanel { Width = 270 };
        DockPanel.SetDock(searchField, Dock.Top);
        DockPanel.SetDock(filter, Dock.Top);
        DockPanel.SetDock(newChat, Dock.Bottom);
        side.Children.Add(searchField);
        side.Children.Add(filter);
        side.Children.Add(newChat);
        side.Children.Add(listScroll);

        // ---- Header: title, model, creativity, reasoning, always on top ----
        title = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        subtitle = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        subtitle.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        model = new ComboBox { MinWidth = 180, MaxWidth = 300, ToolTip = "Model for this chat" };
        model.SelectionChanged += (_, _) => { if (!syncing && model.SelectedItem is ComboBoxItem { Tag: string r }) { chat.Model = r; Remember(); RenderHeader(); } };
        creativity = new ComboBox { MinWidth = 170, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Creativity (temperature), sent only where the provider takes it" };
        foreach (var c in AiTuning.Creativities) creativity.Items.Add(new ComboBoxItem { Content = "Creativity: " + AiTuning.CreativityLabel(c), Tag = c });
        creativity.SelectionChanged += (_, _) => { if (!syncing && creativity.SelectedItem is ComboBoxItem { Tag: string v }) { chat.Creativity = v; Remember(); RenderHeader(); } };
        reasoning = new ComboBox { MinWidth = 170, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Reasoning effort: OpenAI-compatible reasoning_effort, Anthropic thinking; not Ollama" };
        foreach (var e in AiTuning.Efforts) reasoning.Items.Add(new ComboBoxItem { Content = "Reasoning: " + AiTuning.EffortLabel(e), Tag = e });
        reasoning.SelectionChanged += (_, _) => { if (!syncing && reasoning.SelectedItem is ComboBoxItem { Tag: string v }) { chat.Reasoning = v; Remember(); RenderHeader(); } };
        agent = new ComboBox { MinWidth = 150, Margin = new Thickness(8, 0, 0, 0), ToolTip = "The agent that answers from the next question (the conversation stays)" };
        agent.SelectionChanged += (_, _) => { if (!syncing && agent.SelectedItem is ComboBoxItem { Tag: var tag }) SetAgent(tag as AiAgent); };
        project = new ComboBox { MinWidth = 150, Margin = new Thickness(8, 0, 0, 0), ToolTip = "The project: its instructions, memory and AGENTS.md / CLAUDE.md go with each question" };
        project.SelectionChanged += (_, _) => { if (!syncing && project.SelectedItem is ComboBoxItem { Tag: var tag }) SetProject(tag as AiProject); };
        onTop = new ToggleButton { Content = "", FontSize = 14, Width = 34, Height = 32, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Always on top", IsChecked = Topmost };
        onTop.SetResourceReference(FontFamilyProperty, "IconFont");
        onTop.Click += (_, _) => SetAlwaysOnTop(onTop.IsChecked == true);
        // Two rows: the chat's name and what answers it, then its settings (one row squeezed the title to nothing).
        var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Children = { model, creativity, reasoning, agent, project } };
        var heading = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } };
        var titleRow = new DockPanel();
        DockPanel.SetDock(onTop, Dock.Right);
        titleRow.Children.Add(onTop);
        titleRow.Children.Add(heading);
        var header = new StackPanel { Margin = new Thickness(20, 12, 16, 10), Children = { titleRow, controls } };

        // ---- Find bar (Ctrl+F) ----
        findBox = new TextBox { Width = 260, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Find in this chat" };
        findBox.TextChanged += (_, _) => { findIndex = 0; RenderConversation(); };
        findBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { StepFind(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1); e.Handled = true; }
            else if (e.Key == Key.Escape) { CloseFind(); e.Handled = true; }
        };
        findCount = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), MinWidth = 90 };
        findCount.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var findRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { findBox, findCount, Small("", "Previous (Shift+Enter)", () => StepFind(-1)), Small("", "Next (Enter)", () => StepFind(1)), Small("", "Close (Esc)", CloseFind) } };
        findBar = new Border { Child = findRow, Padding = new Thickness(20, 6, 16, 6), Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0, 1, 0, 1) };
        findBar.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");

        // ---- The conversation ----
        conversation = new StackPanel { Margin = new Thickness(20, 8, 20, 16) };
        scroll = new ScrollViewer { Content = conversation, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        // ---- Composer: editing banner, chips, the box, Attach and Send ----
        editText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var cancelEdit = new Button { Content = "Cancel", Margin = new Thickness(8, 0, 0, 0) };
        cancelEdit.Click += (_, _) => CancelEdit();
        var editRow = new DockPanel();
        DockPanel.SetDock(cancelEdit, Dock.Right);
        editRow.Children.Add(cancelEdit);
        editRow.Children.Add(editText);
        editBanner = new Border { Child = editRow, Padding = new Thickness(10, 6, 6, 6), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 6), Visibility = Visibility.Collapsed };
        editBanner.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        composer = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8, 8, 8, 8) };
        composer.PreviewKeyDown += ComposerKey;
        composer.TextChanged += (_, _) => composerHint!.Visibility = composer.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        composerHint = new TextBlock { Text = "Ask anything… (Enter sends, Shift+Enter adds a line)", IsHitTestVisible = false, Margin = new Thickness(12, 11, 0, 0) };
        composerHint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        var attach = new Button { Content = "Attach…", MinWidth = 90, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, ToolTip = "A text file or a picture, sent with your next question" };
        attach.Click += (_, _) => AttachFiles();
        send = new Button { Content = "Send", Style = (Style)FindResource("AccentButton"), MinWidth = 90, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
        send.Click += (_, _) => { if (chat.IsStreaming) { chat.Stop(); Render(); } else SendNow(); };
        var box = new Grid { Children = { composer, composerHint } };
        var inputRow = new DockPanel();
        DockPanel.SetDock(send, Dock.Right);
        DockPanel.SetDock(attach, Dock.Right);
        inputRow.Children.Add(send);
        inputRow.Children.Add(attach);
        inputRow.Children.Add(box);
        var bottom = new StackPanel { Margin = new Thickness(20, 8, 20, 16), Children = { editBanner, chips, inputRow } };

        var main = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(findBar, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        main.Children.Add(header);
        main.Children.Add(findBar);
        main.Children.Add(bottom);
        main.Children.Add(scroll);

        var divider = new Border { Width = 1 };
        divider.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(main, 2);
        root.Children.Add(side);
        root.Children.Add(divider);
        root.Children.Add(main);
        Content = root;

        // An answer handed over mid-stream keeps calling the palette's update: this redraws while one is written.
        poll = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
        poll.Tick += (_, _) =>
        {
            bool busy = chat.IsStreaming || chat.PendingApproval != null;
            if (busy || wasBusy) Update();
            wasBusy = busy;
        };
        poll.Start();
        PreviewKeyDown += WindowKey;
        ChatStore.Shared.Changed += StoreChanged;
        Closed += (_, _) =>
        {
            poll.Stop();
            ChatStore.Shared.Changed -= StoreChanged;
            if (chat.IsStreaming || chat.PendingApproval != null) { chat.Stop(); SaveIfDone(force: true); }
            if (current == this) current = null;
        };
        Render();
        RenderList();
    }

    private static AiChat NewChat() => new() { FeatureModel = AiFeatures.ModelFor(AiFeatures.Chat, Settings.Data) };

    private ChatStore.Filter CurrentFilter => filter.SelectedIndex switch { 1 => ChatStore.Filter.Archived, 2 => ChatStore.Filter.Deleted, _ => ChatStore.Filter.Active };

    private void StoreChanged() => Dispatcher.BeginInvoke(RenderList);

    private Button Small(string glyph, string tip, Action click)
    {
        var b = new Button { Content = glyph, ToolTip = tip, Style = (Style)FindResource("IconButton"), Margin = new Thickness(2, 0, 0, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    // ---- Chats -------------------------------------------------------------------------------------------------------

    /// <summary>Takes over the palette's conversation as it is (an answer still streaming goes on streaming here).</summary>
    private void Adopt(AiChat handed)
    {
        if (chat.IsStreaming) { chat.Stop(); SaveIfDone(force: true); }
        chat = handed;
        wasBusy = true; // the next tick redraws and saves, even if the answer ends before it
        if (chat.FeatureModel.Length == 0) chat.FeatureModel = AiFeatures.ModelFor(AiFeatures.Chat, Settings.Data);
        CancelEdit();
        Render();
        RenderList();
    }

    /// <summary>A saved chat into `chat` (its messages, model, agent and settings; screenshots and context aren't kept).</summary>
    internal static void Fill(AiChat target, SavedChatFile file)
    {
        target.Reset();
        target.Attachments.Clear();
        target.Chips.Clear();
        target.Agent = AiAgents.Find(Settings.Data, file.Chat.Agent); // yours or a built-in one (BuiltInAgents.cs)
        target.Model = file.Chat.Model;
        target.Creativity = AiTuning.Normalize(file.Chat.Creativity, AiTuning.Creativities);
        target.Reasoning = AiTuning.Normalize(file.Chat.Reasoning, AiTuning.Efforts);
        target.Project = AiProjects.Find(file.Chat.Project, Settings.Data);
        foreach (var m in file.Messages) target.Messages.Add(new ChatMessage(m.Role == "assistant" ? "assistant" : "user", m.Content) { MissingImages = m.Images, MissingContext = m.Context ?? new List<string>() });
        target.Saved = ChatStore.Shared.Find(file.Chat.Id) ?? file.Chat;
    }

    internal void OpenSaved(Guid id)
    {
        if (chat.Saved?.Id == id) return;
        if (ChatStore.Shared.Load(id) is not { } file) { RenderList(); return; }
        if (chat.IsStreaming || chat.PendingApproval != null) { chat.Stop(); SaveIfDone(force: true); }
        if (file.Chat.IsDeleted) ChatStore.Shared.Restore(id);
        var next = NewChat();
        Fill(next, file);
        chat = next;
        CancelEdit();
        CloseFind();
        Render();
        RenderList();
    }

    internal void StartNew()
    {
        if (chat.IsStreaming || chat.PendingApproval != null) { chat.Stop(); SaveIfDone(force: true); }
        var (m, c, r, p) = (chat.Model, chat.Creativity, chat.Reasoning, chat.Project); // what was picked stays, as in the palette
        chat = NewChat();
        (chat.Model, chat.Creativity, chat.Reasoning, chat.Project) = (m, c, r, p);
        CancelEdit();
        CloseFind();
        Render();
        RenderList();
        composer.Focus();
    }

    /// <summary>A finished answer: the chat is saved (again). `force`: also a cut-short one (closing, switching chats).</summary>
    private void SaveIfDone(bool force = false)
    {
        if (!Settings.Data.AiChatHistory || (!force && (chat.IsStreaming || chat.PendingApproval != null))) return;
        if (chat.Messages.Count < 2 || chat.Messages[^1].Role != "assistant" || chat.Messages[^1].Content.Length == 0) return;
        chat.Saved = ChatStore.Shared.Save(chat.Stamp(chat.Saved ?? new SavedChat()), chat.Messages); // model, agent, tuning, project
    }

    /// <summary>A setting changed on a saved chat: written at once.</summary>
    private void Remember()
    {
        if (chat.Saved is { } saved && ChatStore.Shared.Find(saved.Id) is { IsDeleted: false } && !chat.IsStreaming) SaveIfDone();
    }

    internal void SetAlwaysOnTop(bool on)
    {
        Topmost = on;
        onTop.IsChecked = on;
        if (Settings.Data.WindowsAiChatAlwaysOnTop == on) return;
        var next = Settings.Data.Clone();
        next.WindowsAiChatAlwaysOnTop = on;
        Settings.Update(next);
    }

    // ---- Sending -----------------------------------------------------------------------------------------------------

    internal void SendNow()
    {
        var text = composer.Text.Trim();
        if (text.Length == 0 || chat.IsStreaming) return;
        if (!AiProviders.IsOn(Settings.Data)) { subtitle.Text = "Pick an AI provider in Settings → AI first."; return; }
        composer.Text = "";
        if (editIndex >= 0)
        {
            int index = editIndex;
            CancelEdit();
            chat.EditAndResend(index, text, Update);
        }
        else chat.Send(text, Update);
        Render();
    }

    /// <summary>The chat's update: each streamed chunk (≤ 30 a second), tool steps, approvals and the end.</summary>
    private void Update()
    {
        if (chat.PendingApproval is { } ask && !ReferenceEquals(ask, shownApproval)) { shownApproval = ask; RenderConversation(); return; } // a new question: scrolled into view
        shownApproval = chat.PendingApproval;
        if (chat.IsStreaming || chat.PendingApproval != null) RenderConversation(follow: true);
        else { Render(); SaveIfDone(); }
    }

    private void ComposerKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { SendNow(); e.Handled = true; }
        else if (e.Key == Key.Back && composer.Text.Length == 0 && chat.Chips.Count > 0) { chat.Chips.RemoveAt(chat.Chips.Count - 1); RenderChips(); e.Handled = true; }
        else if (e.Key == Key.Up && composer.Text.Length == 0 && Keyboard.Modifiers == ModifierKeys.None) { BeginEdit(chat.Messages.FindLastIndex(m => m.Role == "user")); e.Handled = true; }
    }

    private void WindowKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control && e.Key == Key.N) { StartNew(); e.Handled = true; }
        else if (mods == ModifierKeys.Control && e.Key == Key.F) { OpenFind(); e.Handled = true; }
        else if (mods == ModifierKeys.Control && e.Key == Key.W) { Close(); e.Handled = true; }
        else if (mods == ModifierKeys.Control && e.Key is Key.OemOpenBrackets or Key.OemCloseBrackets) { StepChat(e.Key == Key.OemOpenBrackets ? -1 : 1); e.Handled = true; }
        else if (e.Key == Key.Escape && mods == ModifierKeys.None)
        {
            if (findBar.Visibility == Visibility.Visible) CloseFind();
            else if (editIndex >= 0) CancelEdit();
            else if (chat.PendingApproval != null) { chat.AnswerApproval(false); Render(); }
            else if (chat.IsStreaming) { chat.Stop(); Render(); }
            e.Handled = true;
        }
    }

    internal void BeginEdit(int index)
    {
        if (index < 0 || index >= chat.Messages.Count || chat.Messages[index].Role != "user" || chat.IsStreaming) return;
        editIndex = index;
        composer.Text = chat.Messages[index].Content;
        composer.CaretIndex = composer.Text.Length;
        editText.Text = $"Editing question {chat.Messages.Take(index + 1).Count(m => m.Role == "user")}: Enter asks it again, and the answers after it are replaced.";
        editBanner.Visibility = Visibility.Visible;
        composer.Focus();
    }

    private void CancelEdit()
    {
        if (editIndex < 0) return;
        editIndex = -1;
        editBanner.Visibility = Visibility.Collapsed;
        composer.Text = "";
    }

    internal void Branch(int index)
    {
        if (chat.Messages.Count == 0 || chat.IsStreaming) return;
        int end = index < 0 ? chat.Messages.Count : Math.Min(chat.Messages.Count, index + (index + 1 < chat.Messages.Count && chat.Messages[index + 1].Role == "assistant" ? 2 : 1));
        var copy = chat.Messages.Take(end).Select(m => new ChatMessage(m.Role, m.Content, m.Images) { MissingImages = m.MissingImages, Chips = m.Chips, MissingContext = m.MissingContext }).ToList();
        var next = NewChat();
        (next.Agent, next.Project) = (chat.Agent, chat.Project);
        (next.Model, next.Creativity, next.Reasoning) = (chat.Model, chat.Creativity, chat.Reasoning);
        next.Messages.AddRange(copy);
        if (Settings.Data.AiChatHistory)
        {
            next.Saved = ChatStore.Shared.Save(new SavedChat
            {
                Title = (chat.Saved?.Title is { Length: > 0 } t ? t : ChatStore.TitleFor(copy.FirstOrDefault(m => m.Role == "user")?.Content ?? "")) + (index < 0 ? " (copy)" : " (branch)"),
                Renamed = true, Model = next.Model.Trim(), Agent = next.Agent?.Id.ToString().ToUpperInvariant() ?? "", AgentName = next.Agent?.Name ?? "",
                Creativity = next.Creativity, Reasoning = next.Reasoning, Project = next.Project?.Key ?? "", ProjectName = next.Project?.Name ?? "",
            }, copy);
        }
        chat = next;
        Render();
        RenderList();
    }

    /// <summary>The chat's project (AiProjects.cs) from the next question on; a saved chat is moved at once.</summary>
    internal void SetProject(AiProject? next)
    {
        if (chat.IsStreaming || chat.Project?.Id == next?.Id) { RenderHeader(); return; }
        chat.Project = next;
        Remember();
        RenderHeader();
        RenderList();
    }

    /// <summary>The agent that answers from the next question (AgentExtras.cs); a saved chat remembers it at once.</summary>
    internal void SetAgent(AiAgent? next)
    {
        if (chat.IsStreaming || chat.Agent?.Id == next?.Id) { RenderHeader(); return; }
        chat.Agent = next;
        Remember();
        RenderHeader();
    }

    /// <summary>Previous / next chat (Ctrl+[ / Ctrl+]): the chat above or below this one in the sidebar's order.</summary>
    internal void StepChat(int step)
    {
        if (ChatStore.Shared.Neighbor(chat.Saved?.Id, step) is not { } next) { subtitle.Text = step < 0 ? "No newer chat" : "No older chat"; return; }
        OpenSaved(next.Id);
    }

    /// <summary>"Regenerate with another model": the picker's models as a menu under the button.</summary>
    private void ModelMenu(Button anchor)
    {
        var s = Settings.Data;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var c in AiModels.Choices(s))
        {
            var item = new MenuItem { Header = c.IsDefault ? $"{AiModels.Describe(chat.FeatureModel, s)} (default)" : $"{c.Model} · {c.Provider}", IsChecked = string.Equals(c.Reference, chat.Model.Trim(), StringComparison.OrdinalIgnoreCase) };
            var reference = c.Reference;
            item.Click += (_, _) => RegenerateWith(reference);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>The last answer again from another model, which becomes the chat's (the new answer replaces the old).</summary>
    internal void RegenerateWith(string reference)
    {
        if (chat.IsStreaming || !chat.Messages.Any(m => m.Role == "user")) return;
        chat.Model = reference.Trim();
        chat.Regenerate(Update);
        Render();
    }

    private void AttachFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Attach to your next question", Multiselect = true, Filter = "Text files and pictures|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        var problems = new List<string>();
        foreach (var file in dialog.FileNames) AddContext(file, problems);
        if (problems.Count > 0) MessageBox.Show(this, string.Join("\n", problems), "AI Chat", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    internal void AddContext(string file, List<string>? problems = null)
    {
        var (chip, problem) = AiContextChip.FromFile(file);
        if (chip != null) chat.Chips.Add(chip); else problems?.Add(problem);
        RenderChips();
    }

    // ---- Find --------------------------------------------------------------------------------------------------------

    internal void OpenFind()
    {
        findBar.Visibility = Visibility.Visible;
        findBox.Focus();
        findBox.SelectAll();
        RenderConversation();
    }

    internal void CloseFind()
    {
        if (findBar.Visibility != Visibility.Visible) return;
        findBar.Visibility = Visibility.Collapsed;
        findBox.Text = "";
        RenderConversation();
        composer.Focus();
    }

    internal void SetFind(string text) { OpenFind(); findBox.Text = text; }

    internal void StepFind(int step)
    {
        if (findRuns.Count == 0) return;
        findIndex = (findIndex + step + findRuns.Count) % findRuns.Count;
        RenderConversation();
    }

    // ---- Drawing -----------------------------------------------------------------------------------------------------

    private void Render()
    {
        RenderHeader();
        RenderConversation();
        RenderChips();
    }

    private void RenderHeader()
    {
        var s = Settings.Data;
        title.Text = chat.Saved?.Title is { Length: > 0 } t ? t : chat.Agent?.Name ?? "New Chat";
        var tuning = AiTuning.Describe(chat.Creativity, chat.Reasoning);
        subtitle.Text = !AiProviders.IsOn(s) ? "AI is off: pick a provider in Settings → AI"
            : $"{chat.ModelLabel(s)}{(tuning.Length > 0 ? " · " + tuning : "")}{(chat.IsStreaming ? " · answering…" : chat.PendingApproval != null ? " · waiting for your OK" : "")}";
        send.Content = chat.IsStreaming ? "Stop" : "Send";
        syncing = true;
        model.Items.Clear();
        model.IsEnabled = !ManagedPolicy.Current.LocksAiModel;
        foreach (var c in AiModels.Choices(s))
            model.Items.Add(new ComboBoxItem { Content = c.IsDefault ? $"{AiModels.Describe(chat.FeatureModel.Length > 0 ? chat.FeatureModel : "", s)} (default)" : $"{c.Model} · {c.Provider}", Tag = c.Reference });
        var pick = chat.Model.Trim();
        var found = model.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, pick, StringComparison.OrdinalIgnoreCase));
        if (found == null && pick.Length > 0) model.Items.Add(found = new ComboBoxItem { Content = AiModels.Describe(pick, s), Tag = pick });
        model.SelectedItem = found ?? model.Items[0];
        creativity.SelectedItem = creativity.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == chat.Creativity);
        reasoning.SelectedItem = reasoning.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == chat.Reasoning);
        agent.Items.Clear();
        agent.Items.Add(new ComboBoxItem { Content = "No agent", Tag = null });
        foreach (var a in AiAgents.All(s).Where(a => a.Name.Trim().Length > 0)) agent.Items.Add(new ComboBoxItem { Content = "Agent: " + a.Name, Tag = a });
        if (chat.Agent is { } current && !AiAgents.All(s).Any(a => a.Id == current.Id)) agent.Items.Add(new ComboBoxItem { Content = "Agent: " + current.Name, Tag = current });
        agent.SelectedItem = agent.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as AiAgent)?.Id == chat.Agent?.Id) ?? agent.Items[0];
        agent.Visibility = agent.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        project.Items.Clear();
        project.Items.Add(new ComboBoxItem { Content = "No project", Tag = null });
        foreach (var p in s.WindowsAiProjects.Where(p => p.Name.Trim().Length > 0)) project.Items.Add(new ComboBoxItem { Content = "📁 " + p.Name, Tag = p });
        project.SelectedItem = project.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as AiProject)?.Id == chat.Project?.Id) ?? project.Items[0];
        project.Visibility = project.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        syncing = false;
    }

    private void RenderConversation(bool follow = false)
    {
        bool atEnd = follow && scroll.VerticalOffset >= scroll.ScrollableHeight - 24;
        conversation.Children.Clear();
        findRuns.Clear();
        var secondary = (Brush)FindResource("TextFillColorSecondaryBrush");
        if (chat.Messages.Count == 0)
        {
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 24, 0, 0), Foreground = secondary, FontSize = 14,
                Text = AiProviders.IsOn(Settings.Data)
                    ? $"Ask anything with {chat.ModelLabel(Settings.Data)}. Your chats are the palette's too (AI Chats).\nEnter sends · Shift+Enter adds a line · ↑ edits your last question · Ctrl+F finds · Ctrl+N starts a new chat · Ctrl+[ / Ctrl+] the previous or next chat · @clipboard, @files, @snippets or @quicklinks lets the AI search them."
                    : "AI is off. Pick a provider in Settings → AI (Ollama keeps everything on this PC)." };
            conversation.Children.Add(hint);
        }
        int last = chat.Messages.FindLastIndex(m => m.Role == "assistant");
        for (int i = 0; i < chat.Messages.Count; i++) conversation.Children.Add(Message(i, i == last, secondary));
        if (chat.PendingApproval is { } ask) conversation.Children.Add(ApprovalCard(ask, secondary));
        HighlightFind();
        if (follow ? atEnd : findRuns.Count == 0) scroll.ScrollToEnd();
        RenderHeader();
    }

    private UIElement Message(int index, bool lastAnswer, Brush secondary)
    {
        var m = chat.Messages[index];
        bool user = m.Role == "user";
        var label = new TextBlock { Text = (user ? "You" : chat.Agent?.Name ?? "AI") + MessageContext(m), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = secondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (user && !chat.IsStreaming)
        {
            buttons.Children.Add(Small("", "Edit and ask again", () => BeginEdit(index)));
            buttons.Children.Add(Small("", "Branch a new chat from here", () => Branch(index)));
        }
        else if (!user && m.Content.Length > 0)
        {
            buttons.Children.Add(Small("", "Copy", () => ClipboardHistory.CopyText(m.Content)));
            if (lastAnswer && !chat.IsStreaming)
            {
                buttons.Children.Add(Small("", "Regenerate", () => { chat.Regenerate(Update); Render(); }));
                if (!ManagedPolicy.Current.LocksAiModel)
                {
                    Button? other = null;
                    other = Small("\uE8AB", "Regenerate with another model", () => ModelMenu(other!));
                    buttons.Children.Add(other);
                }
            }
        }
        var top = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        top.Children.Add(buttons);
        top.Children.Add(label);
        var body = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 2, 0, 0) };
        body.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        if (!user && m.Content.Contains("```", StringComparison.Ordinal)) PaletteWindow.AddAnswerWithCode(body.Inlines, m.Content, secondary, FontSize);
        else PaletteWindow.AddMarkdown(body.Inlines, m.Content.Length == 0 && !user ? "…" : m.Content, FontSize);
        var card = new Border { Padding = new Thickness(14, 10, 14, 12), CornerRadius = new CornerRadius(8), Margin = new Thickness(user ? 60 : 0, 6, user ? 0 : 60, 6), BorderThickness = new Thickness(1), Child = new StackPanel { Children = { top, body } } };
        card.SetResourceReference(Border.BackgroundProperty, user ? "SubtleFillColorSecondaryBrush" : "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return card;
    }

    private static string MessageContext(ChatMessage m)
    {
        var parts = new List<string>();
        int own = m.Images.Count(i => !m.Chips.Any(c => ReferenceEquals(c.Image, i)));
        if (own > 0) parts.Add(own == 1 ? "📎 screenshot" : $"📎 {own} screenshots");
        else if (m.MissingImages > 0 && m.MissingContext.Count == 0) parts.Add("📎 screenshot (not kept)");
        parts.AddRange(m.Chips.Select(c => c.Display));
        parts.AddRange(m.MissingContext.Select(l => "📎 " + l + " (not kept)"));
        return parts.Count == 0 ? "" : " · " + string.Join(" · ", parts);
    }

    private UIElement ApprovalCard(AiChat.Approval ask, Brush secondary)
    {
        var allow = new Button { Content = "Allow", Style = (Style)FindResource("AccentButton"), MinWidth = 90 };
        allow.Click += (_, _) => { chat.AnswerApproval(true); Render(); };
        var always = new Button { Content = "Always allow", MinWidth = 110, Margin = new Thickness(8, 0, 0, 0) };
        always.Click += (_, _) => { chat.AnswerApproval(true, always: true); Render(); };
        var deny = new Button { Content = "Deny", MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        deny.Click += (_, _) => { chat.AnswerApproval(false); Render(); };
        var detail = new TextBlock { Text = ask.Detail, FontFamily = PaletteWindow.CodeFont, FontSize = 12, Foreground = secondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        var card = new Border
        {
            Padding = new Thickness(14, 10, 14, 12), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 6, 0, 6), BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { new TextBlock { Text = $"Allow {ask.Title}?", FontWeight = FontWeights.SemiBold }, detail, new StackPanel { Orientation = Orientation.Horizontal, Children = { allow, always, deny } } } },
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "SystemFillColorCautionBrush");
        return card;
    }

    private void RenderChips()
    {
        chips.Children.Clear();
        foreach (var png in chat.Attachments.ToList())
        {
            var (w, h) = ScreenCapture.PngSize(png);
            chips.Children.Add(ChipView($"📷 Screenshot · {w}×{h}", () => { chat.Attachments.Remove(png); RenderChips(); }));
        }
        foreach (var c in chat.Chips.ToList()) chips.Children.Add(ChipView(c.Display, () => { chat.Chips.Remove(c); RenderChips(); }));
        chips.Visibility = chips.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private Border ChipView(string text, Action remove)
    {
        var x = new Button { Content = "", FontSize = 10, Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Remove: it won't be sent", Style = (Style)FindResource("IconButton") };
        x.Click += (_, _) => remove();
        var label = new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 360, TextTrimming = TextTrimming.CharacterEllipsis };
        var chip = new Border { Padding = new Thickness(10, 2, 4, 2), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 6, 6), BorderThickness = new Thickness(1), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, x } } };
        chip.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        chip.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return chip;
    }

    /// <summary>Find: every match in the messages highlighted, the current one stronger and scrolled to.</summary>
    private void HighlightFind()
    {
        var q = findBar.Visibility == Visibility.Visible ? findBox.Text.Trim() : "";
        if (q.Length == 0) { findCount.Text = ""; return; }
        foreach (var body in conversation.Children.OfType<Border>().Select(b => (b.Child as StackPanel)?.Children.OfType<TextBlock>().LastOrDefault()).OfType<TextBlock>())
        {
            foreach (var inline in body.Inlines.ToList())
            {
                if (inline is not Run run || run.Text.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                var text = run.Text;
                int at = 0;
                while (at < text.Length)
                {
                    int hit = text.IndexOf(q, at, StringComparison.CurrentCultureIgnoreCase);
                    if (hit < 0) { body.Inlines.InsertBefore(run, Like(run, text[at..])); break; }
                    if (hit > at) body.Inlines.InsertBefore(run, Like(run, text[at..hit]));
                    var match = Like(run, text.Substring(hit, q.Length));
                    body.Inlines.InsertBefore(run, match);
                    findRuns.Add((match, body));
                    at = hit + q.Length;
                }
                body.Inlines.Remove(run);
            }
        }
        if (findRuns.Count == 0) { findCount.Text = "No matches"; return; }
        findIndex = Math.Clamp(findIndex, 0, findRuns.Count - 1);
        for (int i = 0; i < findRuns.Count; i++) findRuns[i].Run.SetResourceReference(TextElement.BackgroundProperty, i == findIndex ? "AccentFillColorSecondaryBrush" : "SubtleFillColorTertiaryBrush");
        findRuns[findIndex].Run.SetResourceReference(TextElement.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
        findCount.Text = $"{findIndex + 1} of {findRuns.Count}";
        var (current, owner) = findRuns[findIndex];
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            try
            {
                var rect = current.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                if (rect.IsEmpty || !owner.IsDescendantOf(conversation)) return;
                var y = owner.TranslatePoint(rect.TopLeft, conversation).Y;
                scroll.ScrollToVerticalOffset(Math.Max(0, y - scroll.ViewportHeight / 3));
            }
            catch (InvalidOperationException) { }
        });
    }

    private static Run Like(Run model, string text)
    {
        var run = new Run(text) { FontWeight = model.FontWeight, FontStyle = model.FontStyle, FontFamily = model.FontFamily, FontSize = model.FontSize };
        if (model.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue) run.Foreground = model.Foreground;
        return run;
    }

    // ---- The sidebar -------------------------------------------------------------------------------------------------

    private void RenderList()
    {
        list.Children.Clear();
        var f = CurrentFilter;
        var found = ChatStore.Shared.Search(search.Text.Trim(), f);
        var today = DateTime.Now.Date;
        string? last = null;
        foreach (var c in found)
        {
            var day = c.UpdatedUtc.ToLocalTime().Date;
            var section = f != ChatStore.Filter.Active ? null : c.Pinned ? "Pinned" : day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday" : "Earlier";
            if (section != null && section != last)
            {
                var head = new TextBlock { Text = section, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 10, 0, 2) };
                head.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                list.Children.Add(head);
            }
            last = section;
            var name = new TextBlock { Text = c.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, FontSize = 13 };
            var about = new TextBlock { Text = c.IsDeleted ? DeletedNote(c) : (c.ProjectName.Length > 0 ? $"📁 {c.ProjectName} · " : "") + (c.AgentName.Length > 0 ? $"{c.AgentName} · {c.Preview}" : c.Preview), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
            about.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            var row = new Border { Child = new StackPanel { Children = { name, about } }, Tag = c.Id, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 1, 0, 1), CornerRadius = new CornerRadius(4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            if (c.Id == chat.Saved?.Id) row.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            else
            {
                row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorTertiaryBrush");
                row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            }
            list.Children.Add(row);
        }
        if (found.Count == 0)
        {
            var empty = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 8, 8, 0), FontSize = 12,
                Text = search.Text.Trim().Length > 0 ? "No chats match." : f == ChatStore.Filter.Archived ? "No archived chats." : f == ChatStore.Filter.Deleted ? "Recently Deleted is empty. Deleted chats stay here 30 days." : !Settings.Data.AiChatHistory ? "Chat history is off (Settings → AI)." : "No chats yet." };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            list.Children.Add(empty);
        }
    }

    /// <summary>The chat row an event came from (walking up from what was clicked).</summary>
    private Border? RowOf(object source)
    {
        for (var d = source as DependencyObject; d != null && d != list; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is Border { Tag: Guid } row) return row;
        return null;
    }

    private static string DeletedNote(SavedChat c)
    {
        int left = Math.Max(0, (int)Math.Ceiling(ChatStore.KeepDeletedDays - (DateTime.UtcNow - AiMemory.Reference.AddSeconds(c.Deleted)).TotalDays));
        return $"Deleted · {left} day{(left == 1 ? "" : "s")} left";
    }

    /// <summary>The right-click menu, filled for the chat under the pointer when it opens (one menu for the list).</summary>
    private void MenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (RowOf(e.OriginalSource) is not { Tag: Guid id } || ChatStore.Shared.Find(id) is not { } c) { e.Handled = true; return; }
        Menu(list.ContextMenu, c);
    }

    private void Menu(ContextMenu menu, SavedChat c)
    {
        menu.Items.Clear();
        void Add(string header, Action run) { var i = new MenuItem { Header = header }; i.Click += (_, _) => run(); menu.Items.Add(i); }
        if (c.IsDeleted)
        {
            Add("Restore", () => ChatStore.Shared.Restore(c.Id));
            Add("Delete Permanently", () => { ChatStore.Shared.DeletePermanently(c.Id); if (chat.Saved?.Id == c.Id) StartNew(); });
            return;
        }
        if (!c.Archived) Add(c.Pinned ? "Unpin" : "Pin", () => ChatStore.Shared.SetPinned(c.Id, !c.Pinned));
        Add(c.Archived ? "Unarchive" : "Archive", () => ChatStore.Shared.SetArchived(c.Id, !c.Archived));
        Add("Duplicate", () => { OpenSaved(c.Id); Branch(-1); });
        Add("Delete", () => { ChatStore.Shared.Delete(c.Id); if (chat.Saved?.Id == c.Id) StartNew(); });
    }

    // ---- Tests and snapshots -----------------------------------------------------------------------------------------

    internal string Composer { get => composer.Text; set => composer.Text = value; }
    internal string HeaderText => title.Text + " | " + subtitle.Text;
    internal List<string> ListTitles() => list.Children.OfType<Border>().Where(i => i.Tag is Guid).Select(i => ((TextBlock)((StackPanel)i.Child).Children[0]).Text).ToList();
    internal List<string> ChipTexts() => chips.Children.OfType<Border>().Select(b => ((TextBlock)((StackPanel)b.Child).Children[0]).Text).ToList();
    internal string ConversationText() => string.Join(" | ", conversation.Children.OfType<Border>().Select(b => string.Concat(((StackPanel)b.Child).Children.OfType<TextBlock>().LastOrDefault()?.Inlines.OfType<Run>().Select(r => r.Text) ?? Array.Empty<string>())));
    internal void SetFilter(int index) => filter.SelectedIndex = index;
    internal void SetSearch(string text) => search.Text = text;
    internal bool IsEditing => editIndex >= 0;
    internal void ScrollToEndForSnapshot() { UpdateLayout(); scroll.ScrollToEnd(); }

    /// <summary>The window as a PNG (off-screen windows render too).</summary>
    internal void Snapshot(string file)
    {
        UpdateLayout();
        var root = (FrameworkElement)Content;
        var dpi = VisualTreeHelper.GetDpi(this);
        var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle((Brush)FindResource("SolidBackgroundFillColorBaseBrush"), null, area);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, area);
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: the AI Chat window stays above other windows.</summary>
    public bool WindowsAiChatAlwaysOnTop { get; set; }
}
