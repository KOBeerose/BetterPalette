// Self-test checks for agents, Windows first (ROADMAP 6.16; AgentExtras.cs, PaletteWindow.Agents.cs): an agent's MCP
// scope (servers, single tools, "*"), its reasoning effort, and switching agent in the middle of a chat, in the palette
// (Ctrl+G) and the AI Chat window. Two stdio servers from scripts/fixtures/mcp_mock.py and the AI mock
// scripts/fixtures/ai_chat_mock.py (it echoes the tools offered and whether the system prompt had MCP-INSTR-MARK).

using System.Text.Json;
using System.Windows.Input;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void AgentChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("agents: MCP scope rules and settings shape", () =>
        {
            var alpha = Guid.NewGuid();
            var beta = Guid.NewGuid();
            McpTool Tool(Guid server, string name) => new(server, server == alpha ? "alpha" : "beta", name, "", new System.Text.Json.Nodes.JsonObject());
            var all = new AgentOptions();
            var some = new AgentOptions { McpScope = new() { [AgentSettings.Key(alpha)] = new() { "add" }, [AgentSettings.Key(beta)] = new() { "*" } } };
            if (!AgentSettings.Allows(all, Tool(alpha, "x")) || !AgentSettings.Allows(some, Tool(alpha, "add")) || AgentSettings.Allows(some, Tool(alpha, "sub")) || !AgentSettings.Allows(some, Tool(beta, "anything"))) return "allows";
            if (AgentSettings.Allows(new AgentOptions { McpScope = new() }, Tool(alpha, "add"))) return "an empty scope allows";
            if (AgentSettings.Describe(all) != "All MCP tools" || AgentSettings.Describe(new AgentOptions { McpScope = new() }) != "No MCP tools" || AgentSettings.Describe(some) != "2 servers, 1 chosen tool (some with all tools)") return "describe: " + AgentSettings.Describe(some);
            var s = new SettingsData();
            var agent = new AiAgent { Name = "A" };
            AgentSettings.Edit(s, agent.Id, o => { o.Reasoning = "high"; o.McpScope = new() { ["X"] = new() { "*" } }; });
            var json = JsonSerializer.SerializeToNode(s, Settings.Json)!["windowsAgentOptions"]![AgentSettings.Key(agent.Id)]!.ToJsonString();
            if (json != "{\"mcpScope\":{\"X\":[\"*\"]},\"reasoning\":\"high\"}") return "json: " + json;
            if (AgentSettings.Reasoning(agent, s) != "high" || AgentSettings.Reasoning(null, s) != "") return "reasoning";
            AgentSettings.Edit(s, agent.Id, o => { o.Reasoning = ""; o.McpScope = null; });
            return s.WindowsAgentOptions.Count == 0 ? null : "defaults not removed";
        });

        Check("agents: per-tool MCP scope, reasoning, switching agent mid-chat (palette and chat window, against the mocks)", () => AgentsAgainstMocks(palette));
    }

    private static string? AgentsAgainstMocks(PaletteWindow palette)
    {
        var python = Python();
        var mcpMock = Fixture("mcp_mock.py");
        if (python == null || mcpMock == null) { Notes["agents"] = "skipped: python or mcp_mock.py not found"; return null; }
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var store = ChatStore.Shared;
        var timeout = TimeSpan.FromSeconds(60);
        ChatWindow? window = null;
        try
        {
            store.DeleteAll(keepPinned: false);
            var alpha = new McpServerConfig { Name = "alpha", Command = python, Args = new() { "-u", mcpMock } };
            var beta = new McpServerConfig { Name = "beta", Command = python, Args = new() { "-u", mcpMock } };
            var scoped = new AiAgent { Name = "Scoped", Instructions = "Be brief." };
            var marked = new AiAgent { Name = "Marked", Instructions = "MCP-INSTR-MARK" };
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "main-model";
            next.McpServers = new() { alpha, beta };
            next.McpConfirm = false;
            next.SkillFolders = new();
            next.AiMemory = false;
            next.AiProfile = "";
            next.WindowsAiTools = new();
            next.WindowsMcpInstructions = new();
            next.AiChatHistory = true;
            next.EscapeCloses = false;
            next.Agents = new() { scoped, marked };
            next.ShowBuiltInAgents = false; // only these two in the picker (the built-in ones: SelfTestChecks.Features.cs)
            AgentSettings.Edit(next, scoped.Id, o => { o.Reasoning = "high"; o.McpScope = new() { [AgentSettings.Key(beta.Id)] = new() { "add" } }; });
            Settings.Update(next);

            string Ask(AiAgent? agent, string reasoning = "")
            {
                var c = new AiChat { Agent = agent, Reasoning = reasoning };
                return Pump(c.Send("hello agent", () => { }), timeout) ? c.LastAnswer : "timed out";
            }
            // The scope: beta's add only; without an agent, both servers.
            var one = Ask(scoped);
            if (!one.Contains("reasoning=high", StringComparison.Ordinal) || !one.Contains("tools=beta__add ", StringComparison.Ordinal)) return "scoped: " + one;
            if (!Ask(scoped, "low").Contains("reasoning=low", StringComparison.Ordinal)) return "the chat's own effort wins";
            if (!Ask(null).Contains("tools=alpha__add,beta__add ", StringComparison.Ordinal)) return "no agent: all tools";
            next = Settings.Data.Clone();
            AgentSettings.Edit(next, scoped.Id, o => o.McpScope = new() { [AgentSettings.Key(alpha.Id)] = new() { "*" }, [AgentSettings.Key(beta.Id)] = new() { "nothing-like-it" } });
            Settings.Update(next);
            if (!Ask(scoped).Contains("tools=alpha__add ", StringComparison.Ordinal)) return "all of alpha, none of beta: " + Ask(scoped);
            next = Settings.Data.Clone();
            AgentSettings.Edit(next, scoped.Id, o => o.McpScope = new());
            Settings.Update(next);
            if (!Ask(scoped).Contains("tools=- ", StringComparison.Ordinal)) return "no MCP tools: " + Ask(scoped);
            if (!Ask(marked).Contains("tools=alpha__add,beta__add ", StringComparison.Ordinal)) return "an agent with no scope";

            // ---- Switch agent mid-chat in the palette (Ctrl+G) ----
            palette.TestLeaveAi();
            palette.TestOpenAgent(scoped.Action);
            palette.TestSend("first");
            var chat = palette.TestChat;
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 2 && chat.LastAnswer.Length > 0, timeout)) return "agent chat";
            if (!chat.LastAnswer.Contains("system-mark=no", StringComparison.Ordinal)) return "first answer: " + chat.LastAnswer;
            var id = chat.Saved!.Id;
            if (!palette.TestAiActions().Contains("Switch Agent… (Scoped) [Ctrl+G]")) return "actions: " + string.Join(", ", palette.TestAiActions());
            if (!palette.TestKey(Key.G, ModifierKeys.Control) || palette.TestAiView != "Agents" || palette.TestModeChip != "Agent") return "picker: " + palette.TestAiView;
            var rows = palette.TestAiRows();
            if (rows.Count != 3 || !rows[0].StartsWith("No agent | Plain Ask AI", StringComparison.Ordinal) || !rows[1].EndsWith("| Current", StringComparison.Ordinal)) return "rows: " + string.Join(" ; ", rows);
            palette.TestSelect(2);
            palette.TestKey(Key.Enter);
            if (chat.Agent?.Id != marked.Id || chat.Messages.Count != 2 || palette.TestAiView != "Chat" || palette.TestModeChip != "Marked") return $"switched: {chat.Agent?.Name} {palette.TestModeChip}";
            if (store.Find(id) is not { AgentName: "Marked" }) return "the saved chat kept the old agent";
            palette.TestSend("second");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 4 && chat.LastAnswer.Length > 0, timeout) || !chat.LastAnswer.Contains("system-mark=yes", StringComparison.Ordinal)) return "after the switch: " + chat.LastAnswer;
            // Back to no agent.
            palette.TestKey(Key.G, ModifierKeys.Control);
            palette.TestSelect(0);
            palette.TestKey(Key.Enter);
            if (chat.Agent != null || chat.Messages.Count != 4) return "no agent";

            // ---- The chat window's agent box ----
            palette.TestLeaveAi();
            window = ChatWindow.Open(chatId: id, show: false);
            window.SetAgent(marked);
            if (window.Chat.Agent?.Id != marked.Id || store.Find(id)?.AgentName != "Marked") return "window: agent not set or saved";
            window.SetAgent(null);
            if (window.Chat.Agent != null || store.Find(id)?.AgentName != "") return "window: back to no agent";
            Notes["agents"] = "per-tool MCP scope, reasoning, switch mid-chat";
            return null;
        }
        finally
        {
            window?.Close();
            palette.TestLeaveAi();
            McpHub.Shared.StopAll();
            store.DeleteAll(keepPinned: false);
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
