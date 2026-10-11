// Self-test checks for Stop and Restart on an MCP server's card (ROADMAP 6.6, Mcp.cs: StopByHand, RestartAsync): a
// stdio server (scripts/fixtures/mcp_mock.py) and a remote one (scripts/fixtures/mcp_http_mock.py, streamable HTTP),
// on this PC only. Stop ends the process or closes the session and keeps Ask AI from starting it again; Restart
// (or Connect) starts it afresh; the card's status line says which.

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void McpControlChecks(Action<string, Func<string?>> Check)
    {
        Check("mcp: Stop and Restart on a server's card, stdio and streamable HTTP (against the mocks)", McpControlAgainstMocks);
    }

    private static string? McpControlAgainstMocks()
    {
        var python = Python();
        var stdioMock = Fixture("mcp_mock.py");
        if (python == null || stdioMock == null) { Notes["mcpControl"] = "skipped: python or mcp_mock.py not found"; return null; }
        if (StartMock("mcp_http_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var hub = McpHub.Shared;
        var timeout = TimeSpan.FromSeconds(40);
        var local = new McpServerConfig { Name = "local", Command = python, Args = new() { "-u", stdioMock } };
        var remote = new McpServerConfig { Name = "remote", Url = $"http://127.0.0.1:{port}/mcp" };
        static bool Exited(int pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                return p.WaitForExit(5000);
            }
            catch (ArgumentException) { return true; } // already gone
        }
        try
        {
            remote.SetHeaders(new Dictionary<string, string> { ["X-BP-Test"] = "yes" });
            var next = Settings.Data.Clone();
            next.McpServers = new() { local, remote };
            Settings.Update(next);

            // ---- stdio: Stop ends the process and keeps it stopped; Restart starts a new one ----
            if (!Pump(hub.ToolsAsync(local), timeout) || !hub.Status(local).Running) return "stdio start: " + hub.Status(local).Error;
            int first = hub.ProcessId(local.Id);
            if (first == 0) return "no process id";
            hub.StopByHand(local.Id);
            if (hub.Status(local).Running || !hub.IsStopped(local.Id) || !Exited(first)) return "stdio stop";
            if (!SettingsWindow.McpStatus(local).StartsWith("Stopped", StringComparison.Ordinal)) return "status line: " + SettingsWindow.McpStatus(local);
            var tools = PumpResult(hub.ToolsAsync()); // what Ask AI does before a question
            if (tools.Any(t => t.ServerId == local.Id) || hub.Status(local).Running) return "Ask AI started a stopped server";
            if (!Pump(hub.RestartAsync(local), timeout) || !hub.Status(local).Running || hub.IsStopped(local.Id) || hub.Status(local).Tools.Count != 1) return "stdio restart: " + hub.Status(local).Error;
            int second = hub.ProcessId(local.Id);
            if (second == 0 || second == first) return "restart reused the process";
            if (!SettingsWindow.McpStatus(local).StartsWith("Running · 1 tool", StringComparison.Ordinal)) return "status after restart: " + SettingsWindow.McpStatus(local);
            // Restart while it runs: a new process, the old one ended.
            if (!Pump(hub.RestartAsync(local), timeout) || hub.ProcessId(local.Id) is var third && (third == second || third == 0) || !Exited(second)) return "restart a running server";
            if (PumpResult(hub.CallAsync(hub.Status(local).Tools[0], new JsonObject { ["a"] = 2, ["b"] = 3 })).Text != "5") return "a call after restart";

            // ---- streamable HTTP: Stop closes the session; Restart connects again ----
            if (!Pump(hub.ToolsAsync(remote), timeout) || !hub.Status(remote).Running || hub.Transport(remote) != "streamable HTTP") return "http start: " + hub.Status(remote).Error;
            hub.StopByHand(remote.Id);
            if (hub.Status(remote).Running || hub.Transport(remote) != null || !hub.IsStopped(remote.Id)) return "http stop";
            tools = PumpResult(hub.ToolsAsync());
            if (tools.Any(t => t.ServerId == remote.Id) || !tools.Any(t => t.ServerId == local.Id)) return "Ask AI with one server stopped: " + string.Join(",", tools.Select(t => t.Qualified));
            if (!SettingsWindow.McpStatus(remote).StartsWith("Stopped", StringComparison.Ordinal)) return "http status line: " + SettingsWindow.McpStatus(remote);
            if (!Pump(hub.RestartAsync(remote), timeout) || !hub.Status(remote).Running || hub.Status(remote).Tools.Count != 2) return "http restart: " + hub.Status(remote).Error;
            if (!SettingsWindow.McpStatus(remote).StartsWith("Connected · streamable HTTP", StringComparison.Ordinal)) return "http status after restart: " + SettingsWindow.McpStatus(remote);
            var add = hub.Status(remote).Tools.First(t => t.Name == "add");
            if (PumpResult(hub.CallAsync(add, new JsonObject { ["a"] = 20, ["b"] = 22 })).Text != "42") return "a call after the http restart";
            // Connect starts a stopped server too.
            hub.StopByHand(remote.Id);
            if (!Pump(hub.ToolsAsync(remote), timeout) || !hub.Status(remote).Running || hub.IsStopped(remote.Id)) return "connect after stop";
            Notes["mcpControl"] = "stop and restart: stdio (new process each time) and streamable HTTP";
            return null;
        }
        finally
        {
            hub.StopAll();
            remote.SetHeaders(new Dictionary<string, string>());
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
