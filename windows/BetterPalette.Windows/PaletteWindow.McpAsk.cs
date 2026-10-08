// "Ask <server>" root commands (McpExtras.cs): one per enabled MCP server; opens Ask AI with only that server's tools.

using BetterPalette.Core;

namespace BetterPalette;

internal static class McpAskCatalog
{
    public const string Prefix = "mcpask:";

    public static void Add(CoreIndex index, SettingsData s)
    {
        foreach (var server in McpHub.Runnable(s).Where(c => c.Name.Trim().Length > 0))
            index.Add(Kind.Command, "Ask " + server.Name.Trim(), "AI · MCP server", Prefix + server.Id.ToString().ToUpperInvariant(), "ask mcp server tools ai " + server.Name);
    }
}

public partial class PaletteWindow
{
    /// <summary>Opens the chat on one server's tools; false when `action` isn't an Ask command.</summary>
    private bool OpenMcpAsk(string action)
    {
        if (!action.StartsWith(McpAskCatalog.Prefix, StringComparison.Ordinal)) return false;
        if (!Guid.TryParse(action.AsSpan(McpAskCatalog.Prefix.Length), out var id) || Settings.Data.McpServers.FirstOrDefault(c => c.Id == id) is not { } server) return true;
        if (NeedsProvider()) return true;
        RecordChoice(action);
        LeaveAgent();
        chat.Reset();
        chat.Attachments.Clear();
        chat.Chips.Clear();
        chat.OnlyServer = id;
        EnterChat();
        ModeChipText.Text = "Ask " + server.Name.Trim();
        Placeholder.Text = $"Ask {server.Name.Trim()} anything…";
        RenderChat();
        return true;
    }

    internal bool TestOpenMcpAsk(string action) => OpenMcpAsk(action);
}
