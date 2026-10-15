// Switching agent in the middle of a chat (ROADMAP 6.16, Windows first): Ctrl+G in a chat lists "No agent" and your
// agents; the one picked answers from the next question on, with its instructions, model, skills, MCP scope and
// reasoning (AgentExtras.cs). The conversation so far stays, and a saved chat remembers the new agent at once.
// A view of Mode.Ai like the others (PaletteWindow.Chats.cs).

using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const string AgentPick = "agentpick:";

    private void RefreshAgentPicker()
    {
        var q = Query.Trim();
        void Add(AiAgent? a)
        {
            var title = a?.Name ?? "No agent";
            var about = a == null ? "Plain Ask AI" : (a.Model.Length > 0 ? AiModels.Describe(a.Model, Settings.Data) + " · " : "") + a.Instructions.ReplaceLineEndings(" ");
            if (q.Length > 0 && !title.Contains(q, StringComparison.CurrentCultureIgnoreCase) && !about.Contains(q, StringComparison.CurrentCultureIgnoreCase)) return;
            hits.Add(new Hit(Kind.Command, title, about, AgentPick + (a?.Id.ToString().ToUpperInvariant() ?? "")));
            rows.Add(new Row { Title = title, Subtitle = about.Length > 120 ? about[..119] + "…" : about, Accessory = chat.Agent?.Id == a?.Id ? "Current" : "", Glyph = AiCatalog.Glyph(a?.Symbol ?? "") });
        }
        Add(null);
        foreach (var a in AiAgents.All(Settings.Data).Where(a => a.Name.Trim().Length > 0)) Add(a); // the built-in ones too (BuiltInAgents.cs)
        if (rows.Count == 0) rows.Add(new Row { Title = "No agent named like that", Glyph = GlyphAi });
    }

    private List<PaletteAction> AgentPickActions() =>
        SelectedHit is { } hit && hit.Action.StartsWith(AgentPick, StringComparison.Ordinal)
            ? new() { new(hit.Action.Length == AgentPick.Length ? "Continue Without an Agent" : "Switch to This Agent", "↵", () => SwitchAgent(AgentFor("agent:" + hit.Action[AgentPick.Length..]))) }
            : new();

    /// <summary>The chat goes on with `agent` (null: plain Ask AI). Saved at once when the chat is.</summary>
    internal void SwitchAgent(AiAgent? agent)
    {
        chat.Agent = agent;
        if (chat.Saved is { } saved && ChatStore.Shared.Find(saved.Id) is { IsDeleted: false } && !chat.IsStreaming)
        {
            saved.Agent = agent?.Id.ToString().ToUpperInvariant() ?? "";
            saved.AgentName = agent?.Name ?? "";
            chat.Saved = ChatStore.Shared.Save(saved, chat.Messages);
        }
        LeaveAiList(); // back to the chat, its chip now the agent's name
        if (chat.Messages.Count > 0 && !Settings.IsTestRun) Hud.Show(agent == null ? "No agent from the next question" : $"{agent.Name} answers from the next question");
    }

    /// <summary>Ctrl+G in a chat, when there are agents.</summary>
    private void AddAgentActions(List<PaletteAction> list)
    {
        if (aiView != AiView.Chat || chat.IsStreaming || !AiAgents.All(Settings.Data).Any(a => a.Name.Trim().Length > 0)) return;
        list.Add(new($"Switch Agent… ({chat.Agent?.Name ?? "none"})", "Ctrl+G", () => ShowAiView(AiView.Agents, AiView.Chat)));
    }
}
