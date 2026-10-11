// AI projects in the palette (ROADMAP 6.13, Windows first; AiProjects.cs): each project is a root command that opens
// a new chat in it; Ctrl+K in a chat → Project… moves the chat into a project (or out of one); AI Chats shows a chat's
// project before its preview and finds chats by project name. A view of Mode.Ai like the others (PaletteWindow.Chats.cs).

using BetterPalette.Core;

namespace BetterPalette;

/// <summary>The projects' root commands.</summary>
internal static class AiProjectCatalog
{
    public static void Add(CoreIndex index, SettingsData s)
    {
        foreach (var p in s.WindowsAiProjects.Where(p => p.Name.Trim().Length > 0))
            index.Add(Kind.Command, p.Name.Trim(), "AI Project", p.Action, "ai project chat chats " + p.Name);
    }
}

public partial class PaletteWindow
{
    private const string ProjectPick = "projectpick:";

    /// <summary>A project's root command: a new chat in it (the agent, if any, is left).</summary>
    private bool OpenAiProject(string action)
    {
        if (!action.StartsWith(AiProjects.Prefix, StringComparison.Ordinal)) return false;
        if (AiProjects.Find(action[AiProjects.Prefix.Length..], Settings.Data) is not { } project) return true;
        if (NeedsProvider()) return true;
        RecordChoice(action);
        StartProjectChat(project);
        return true;
    }

    internal void StartProjectChat(AiProject project)
    {
        LeaveAgent();
        NewChat();
        chat.Project = project;
        ShowAiView(AiView.Chat);
    }

    private void RefreshProjectPicker()
    {
        var q = Query.Trim();
        void Add(AiProject? p)
        {
            var title = p?.Name ?? "No project";
            var about = p == null ? "A chat of its own" : (p.Directory.Trim().Length > 0 ? p.Directory.Trim() + " · " : "") + p.Instructions.ReplaceLineEndings(" ");
            if (q.Length > 0 && !title.Contains(q, StringComparison.CurrentCultureIgnoreCase)) return;
            hits.Add(new Hit(Kind.Command, title, about, ProjectPick + (p?.Key ?? "")));
            rows.Add(new Row { Title = title, Subtitle = about.Length > 120 ? about[..119] + "…" : about, Accessory = chat.Project?.Id == p?.Id ? "Current" : "", Glyph = "" });
        }
        Add(null);
        foreach (var p in Settings.Data.WindowsAiProjects.Where(p => p.Name.Trim().Length > 0)) Add(p);
    }

    private List<PaletteAction> ProjectPickActions() =>
        SelectedHit is { } hit && hit.Action.StartsWith(ProjectPick, StringComparison.Ordinal)
            ? new() { new(hit.Action.Length == ProjectPick.Length ? "Take Out of the Project" : "Move to This Project", "↵", () => MoveChatToProject(AiProjects.Find(hit.Action[ProjectPick.Length..], Settings.Data))) }
            : new();

    /// <summary>The chat belongs to `project` from now on (null: none); a saved chat is moved at once.</summary>
    internal void MoveChatToProject(AiProject? project)
    {
        chat.Project = project;
        if (chat.Saved is { } saved && ChatStore.Shared.Find(saved.Id) is { IsDeleted: false } && !chat.IsStreaming)
            chat.Saved = ChatStore.Shared.Save(chat.Stamp(saved), chat.Messages);
        LeaveAiList();
    }

    internal bool TestOpenAiProject(string action) => OpenAiProject(action);

    /// <summary>Project… in a chat's Ctrl+K, when there are projects.</summary>
    private void AddProjectActions(List<PaletteAction> list)
    {
        if (aiView != AiView.Chat || chat.IsStreaming || Settings.Data.WindowsAiProjects.Count == 0) return;
        list.Add(new($"Project… ({chat.Project?.Name ?? "none"})", "", () => ShowAiView(AiView.Projects, AiView.Chat)));
    }
}
