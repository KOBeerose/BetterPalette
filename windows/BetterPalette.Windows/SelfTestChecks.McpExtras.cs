// Self-test checks for the MCP extras (McpExtras.cs): the built-in catalog (static, https, no secrets) and its
// pre-filled Add, per-server instructions in the system prompt only when that server's tools are offered, and the
// "Ask <server>" root command scoping a chat to one server. Two stdio servers from scripts/fixtures/mcp_mock.py and
// the AI mock scripts/fixtures/ai_chat_mock.py, on this PC only.

using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void McpExtrasChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("mcp catalog: shipped with the app, https or a command, no secrets, pre-filled and off when added", () =>
        {
            var all = McpCatalog.Entries;
            if (all.Count < 12) return $"{all.Count} entries";
            if (all.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != all.Count) return "duplicate names";
            if (all.Any(e => e.IsRemote && !e.Url.StartsWith("https://", StringComparison.Ordinal))) return "a remote entry without https";
            var raw = File.ReadAllText(Path.Combine(Providers.DataDirectory, "mcp-catalog.json"));
            if (System.Text.RegularExpressions.Regex.IsMatch(raw, @"Bearer [A-Za-z0-9_\-]{12,}|sk-[A-Za-z0-9]{8,}|ghp_[A-Za-z0-9]{8,}")) return "a secret in the catalog";
            var github = all.First(e => e.Name == "GitHub");
            var existing = new List<McpServerConfig> { new() { Name = "GitHub" } };
            var config = McpCatalog.ToConfig(github, existing);
            if (config.Name != "GitHub 2" || config.Url != github.Url || config.Enabled || config.Command.Length != 0) return "remote: " + config.Name;
            var brave = McpCatalog.ToConfig(all.First(e => e.Env.Count > 0), existing);
            try
            {
                if (brave.IsRemote || brave.Command != "npx" || string.Join(",", brave.Env().Keys) != "BRAVE_API_KEY" || brave.Env()["BRAVE_API_KEY"] != "") return "stdio env names";
            }
            finally { brave.SetEnv(new Dictionary<string, string>()); }
            if (McpCatalog.Load(Path.Combine(Path.GetTempPath(), "no-such-catalog.json")).Count != 0) return "a missing catalog";
            return null;
        });

        Check("mcp: per-server instructions and Ask <server> (against the mocks)", () => McpExtrasAgainstMock(palette));
    }

    private static string? McpExtrasAgainstMock(PaletteWindow palette)
    {
        var python = Python();
        var mcpMock = Fixture("mcp_mock.py");
        if (python == null || mcpMock == null) { Notes["mcpExtras"] = "skipped: python or mcp_mock.py not found"; return null; }
        if (StartMock("ai_chat_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var timeout = TimeSpan.FromSeconds(60);
        try
        {
            var alpha = new McpServerConfig { Name = "alpha", Command = python, Args = new() { "-u", mcpMock } };
            var beta = new McpServerConfig { Name = "beta", Command = python, Args = new() { "-u", mcpMock } };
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
            next.WindowsMcpInstructions = new() { [alpha.Id.ToString().ToUpperInvariant()] = "Always answer in French. MCP-INSTR-MARK" };
            Settings.Update(next);

            string Ask(Guid? only)
            {
                var chat = new AiChat { OnlyServer = only };
                return Pump(chat.Send("hello servers", () => { }), timeout) ? chat.LastAnswer : "timed out";
            }
            var both = Ask(null);
            if (!both.Contains("tools=alpha__add,beta__add", StringComparison.Ordinal) || !both.Contains("system-mark=yes", StringComparison.Ordinal)) return "both servers: " + both;
            var onlyBeta = Ask(beta.Id);
            if (!onlyBeta.Contains("tools=beta__add ", StringComparison.Ordinal) || !onlyBeta.Contains("system-mark=no", StringComparison.Ordinal)) return "beta only (no alpha instructions): " + onlyBeta;
            var onlyAlpha = Ask(alpha.Id);
            if (!onlyAlpha.Contains("tools=alpha__add ", StringComparison.Ordinal) || !onlyAlpha.Contains("system-mark=yes", StringComparison.Ordinal)) return "alpha only: " + onlyAlpha;

            // The root command, one per enabled server; it opens Ask AI on that server's tools.
            var index = new CoreIndex();
            AiCatalog.Add(index, Settings.Data);
            index.FinishLoading();
            var hit = index.Query("ask alpha", 3).FirstOrDefault();
            if (hit?.Action != McpAskCatalog.Prefix + alpha.Id.ToString().ToUpperInvariant() || hit.Title != "Ask alpha") return "root command: " + hit?.Title;
            palette.TestLeaveAi();
            if (!palette.TestOpenMcpAsk(hit.Action) || palette.TestChat.OnlyServer != alpha.Id || palette.TestModeChip != "Ask alpha") return "opened: " + palette.TestModeChip;
            palette.TestSend("what can you do?");
            var chat2 = palette.TestChat;
            if (!PumpUntil(() => !chat2.IsStreaming && chat2.LastAnswer.Length > 0, timeout) || !chat2.LastAnswer.Contains("tools=alpha__add ", StringComparison.Ordinal)) return "ask alpha: " + chat2.LastAnswer;
            palette.TestLeaveAi();
            if (palette.TestChat.OnlyServer != null) return "the scope outlived the chat";
            // A disabled server has no command.
            next = Settings.Data.Clone();
            next.McpServers[1].Enabled = false;
            Settings.Update(next);
            var after = new CoreIndex();
            AiCatalog.Add(after, Settings.Data);
            after.FinishLoading();
            if (after.Query("ask beta", 3).Any(h => h.Action.StartsWith(McpAskCatalog.Prefix, StringComparison.Ordinal) && h.Title == "Ask beta")) return "a disabled server's command";
            Notes["mcpExtras"] = "instructions only with their server's tools; Ask <server> scopes the tools";
            return null;
        }
        finally
        {
            palette.TestLeaveAi();
            McpHub.Shared.StopAll();
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
