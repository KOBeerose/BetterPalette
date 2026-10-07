// Self-test for "your own subscription" (AI.Cli.cs): Claude Code and Codex CLIs as AI providers. Only a FAKE CLI runs
// here (python windows/fixtures/ai-cli/fake_cli.py through AiCli.TestLaunchers, honoured in test runs only): it prints
// canned stream-json / JSONL and records its command line, working directory and stdin. The real claude/codex never run.

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void CliChecks(Action<string, Func<string?>> Check)
    {
        Check("ai cli: settings.json keeps the Mac's aiProvider", () =>
        {
            var d = new SettingsData { AiProvider = "anthropic" };
            var o = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject();
            if (o["aiProvider"]?.GetValue<string>() != "anthropic" || o.ContainsKey("windowsAiProvider")) return "plain provider: " + o["aiProvider"];
            var c = d.Clone();
            c.AiProvider = AiCli.Claude;
            o = JsonSerializer.SerializeToNode(c, Settings.Json)!.AsObject();
            if (o["aiProvider"]?.GetValue<string>() != "anthropic") return "the Mac would read " + o["aiProvider"];
            if (o["windowsAiProvider"]?.GetValue<string>() != AiCli.Claude) return "windowsAiProvider " + o["windowsAiProvider"];
            var back = o.Deserialize<SettingsData>(Settings.Json)!;
            if (back.AiProvider != AiCli.Claude || !AiProviders.IsOn(back)) return "read back as " + back.AiProvider;
            back.AiProvider = "ollama";
            o = JsonSerializer.SerializeToNode(back, Settings.Json)!.AsObject();
            if (o["aiProvider"]?.GetValue<string>() != "ollama" || o.ContainsKey("windowsAiProvider")) return "switching back";
            var mac = JsonNode.Parse("""{"aiProvider": "openai", "windowsAiProvider": "codex"}""")!.Deserialize<SettingsData>(Settings.Json)!;
            if (mac.AiProvider != AiCli.Codex) return "windowsAiProvider not applied";
            if (AiProviders.Label(AiCli.Codex) != "Codex CLI (your subscription)" || AiProviders.NeedsKey(AiCli.Claude)) return "label / key";
            return null;
        });

        Check("ai cli: arguments (no shell, no tools, stdin prompt)", () =>
        {
            var a = AiCli.Arguments(AiCli.Claude, "default", "Be brief");
            int tools = a.IndexOf("--tools");
            if (tools < 0 || a[tools + 1] != "") return "--tools \"\" missing";
            int deny = a.IndexOf("--disallowedTools");
            if (deny < 0 || a[deny + 1] != "mcp__*") return "--disallowedTools mcp__* missing";
            foreach (var flag in new[] { "-p", "--strict-mcp-config", "--no-session-persistence", "--include-partial-messages", "--verbose" })
                if (!a.Contains(flag)) return "missing " + flag;
            if (a[a.IndexOf("--output-format") + 1] != "stream-json" || a[a.IndexOf("--system-prompt") + 1] != "Be brief") return "output / system";
            if (a.Contains("--model")) return "default model passed";
            if (!AiCli.Arguments(AiCli.Claude, "opus", "x").SkipWhile(x => x != "--model").Skip(1).FirstOrDefault()!.Equals("opus")) return "--model opus";
            var c = AiCli.Arguments(AiCli.Codex, "gpt-5", "x");
            if (c[0] != "exec" || c[^1] != "-" || !c.Contains("--json") || !c.Contains("--ephemeral") || !c.Contains("--skip-git-repo-check")) return "codex basics: " + string.Join(" ", c);
            if (c[c.IndexOf("--sandbox") + 1] != "read-only" || !c.Contains("features.shell_tool=false") || !c.Contains("mcp_servers={}")) return "codex tools";
            if (c[c.IndexOf("--cd") + 1] != AiCli.WorkingDirectory || c[c.IndexOf("-m") + 1] != "gpt-5") return "codex cd / model";
            foreach (var bad in new[] { "--dangerously-skip-permissions", "bypassPermissions", "danger-full-access", "workspace-write", "--full-auto" })
                if (a.Concat(c).Any(x => x.Contains(bad, StringComparison.Ordinal))) return "unsafe flag " + bad;
            if (!AiCli.WorkingDirectory.StartsWith(Settings.LocalDirectory, StringComparison.OrdinalIgnoreCase)) return "working directory " + AiCli.WorkingDirectory;
            return null;
        });

        Check("ai cli: prompt carries the earlier turns", () =>
        {
            var one = AiCli.Prompt(AiCli.Claude, "sys", new[] { new ChatMessage("user", "Hi") });
            if (one != "Hi") return "single: " + one;
            var many = AiCli.Prompt(AiCli.Codex, "Be brief", new[] { new ChatMessage("user", "Hi"), new ChatMessage("assistant", "Hello!"), new ChatMessage("user", "And?") });
            if (!many.StartsWith("Instructions: Be brief", StringComparison.Ordinal) || !many.Contains("User: Hi") || !many.Contains("Assistant: Hello!") || !many.EndsWith("And?", StringComparison.Ordinal))
                return "transcript: " + many;
            return null;
        });

        Check("ai cli: stream parsing", () =>
        {
            string Feed(string provider, params string[] lines)
            {
                var st = new AiCli.StreamState();
                var parts = new List<string>();
                foreach (var l in lines)
                {
                    var (d, e, t) = AiCli.ParseLine(provider, l, st);
                    if (d != null) parts.Add(d);
                    if (e != null) parts.Add("E:" + e);
                    if (t != null) parts.Add("T:" + t);
                }
                return string.Join("|", parts);
            }
            var partial = Feed(AiCli.Claude,
                """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Hel"}}}""",
                """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"lo"}}}""",
                """{"type":"assistant","message":{"content":[{"type":"text","text":"Hello"}]}}""",
                """{"type":"result","subtype":"success","is_error":false,"result":"Hello"}""", "not json", "");
            if (partial != "Hel|lo") return "partial: " + partial;
            var whole = Feed(AiCli.Claude, """{"type":"assistant","message":{"content":[{"type":"text","text":"Hello"}]}}""", """{"type":"result","subtype":"success","result":"Hello"}""");
            if (whole != "Hello") return "whole: " + whole;
            var resultOnly = Feed(AiCli.Claude, """{"type":"result","subtype":"success","result":"Only"}""");
            if (resultOnly != "Only") return "result only: " + resultOnly;
            var tool = Feed(AiCli.Claude, """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Read","input":{}}]}}""");
            if (tool != "T:Read") return "tool: " + tool;
            var err = Feed(AiCli.Claude, """{"type":"result","subtype":"error_max_turns","is_error":true}""");
            if (err != "E:Claude Code stopped: error_max_turns") return "error: " + err;
            var codex = Feed(AiCli.Codex,
                """{"type":"item.updated","item":{"id":"a","type":"agent_message","text":"Hel"}}""",
                """{"type":"item.completed","item":{"id":"a","type":"agent_message","text":"Hello"}}""",
                """{"type":"item.completed","item":{"id":"b","type":"agent_message","text":"Again"}}""",
                """{"type":"item.completed","item":{"id":"r","type":"reasoning","text":"hmm"}}""");
            if (codex != "Hel|lo|\n\nAgain") return "codex: " + codex.Replace("\n", "\\n");
            var codexTool = Feed(AiCli.Codex, """{"type":"item.started","item":{"id":"c","type":"command_execution","command":"dir"}}""");
            if (codexTool != "T:command execution") return "codex tool: " + codexTool;
            var legacy = Feed(AiCli.Codex, """{"id":"0","msg":{"type":"agent_message_delta","delta":"Hi"}}""", """{"id":"0","msg":{"type":"agent_message","message":"Hi"}}""",
                """{"id":"0","msg":{"type":"exec_command_begin","command":["dir"]}}""");
            if (legacy != "Hi|T:exec command") return "codex legacy: " + legacy;
            var failed = Feed(AiCli.Codex, """{"type":"turn.failed","error":{"message":"limit"}}""");
            if (failed != "E:limit") return "codex failed: " + failed;
            return null;
        });

        Check("ai cli: managed policy", () =>
        {
            var before = ManagedOverlay.Current;
            try
            {
                var p = new ManagedPolicy(new Dictionary<string, object> { ["AIAllowedProviders"] = "anthropic" });
                if (p.AiBlockReason(AiCli.Claude) == null) return "an allow list without claude-code let it through";
                p = new ManagedPolicy(new Dictionary<string, object> { ["AIAllowedProviders"] = "claude-code,ollama" });
                if (p.AiBlockReason(AiCli.Claude) != null || p.AiBlockReason(AiCli.Codex) == null) return "claude-code allowed / codex refused";
                p = new ManagedPolicy(new Dictionary<string, object> { ["AIBaseURL"] = "https://ai.example.com/v1" });
                if (p.AiBlockReason(AiCli.Codex) == null) return "a forced endpoint still allowed the CLI";
                p = new ManagedPolicy(new Dictionary<string, object> { ["AIEnabled"] = false });
                if (p.AiBlockReason(AiCli.Claude) == null) return "AI off";
                p = new ManagedPolicy(new Dictionary<string, object> { ["AIProvider"] = "codex" });
                if (p.AiProvider != AiCli.Codex) return "AIProvider codex not read";
                // A chat under a policy that refuses it says so and starts nothing.
                var chat = new AiChat();
                var saved = Settings.Data.Clone();
                var next = Settings.Data.Clone();
                next.AiProvider = AiCli.Claude;
                Settings.Update(next); // before the policy, which would move it to an allowed provider
                ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["AIAllowedProviders"] = "ollama" }));
                try
                {
                    chat.Send("hi", () => { }).Wait(5000);
                    if (!chat.LastAnswer.StartsWith("⚠ ", StringComparison.Ordinal)) return "blocked chat answered: " + chat.LastAnswer;
                }
                finally { ManagedOverlay.Current = before; Settings.Update(saved); }
                return null;
            }
            finally { ManagedOverlay.Current = before; }
        });

        var python = Python();
        var fake = CliFixture("fake_cli.py");
        if (python == null || fake == null) { Notes["aiCli"] = $"skipped: python {python ?? "not found"}, fixture {fake ?? "not found"}"; return; }
        var claude = new AiCli.Launcher(python, new[] { "-u", fake, "claude" }, fake);
        var codex = new AiCli.Launcher(python, new[] { "-u", fake, "codex" }, fake);

        var log = Path.Combine(Settings.LocalDirectory, "fake-cli.json");
        JsonObject? Log() { try { return JsonNode.Parse(File.ReadAllText(log)) as JsonObject; } catch (Exception e) when (e is IOException or JsonException) { return null; } }
        static bool Alive(int pid)
        {
            if (pid <= 0) return false;
            try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch (ArgumentException) { return false; } catch (InvalidOperationException) { return false; }
        }

        /// <summary>One question to `provider` through the real chat code, the fake CLI in `mode`.</summary>
        string? Ask(string provider, string mode, string question, Func<AiChat, string?> verify, AiChat? chat = null, Action<AiChat>? whileRunning = null, int seconds = 45)
        {
            var saved = Settings.Data.Clone();
            AiCli.TestLaunchers[AiCli.Claude] = claude;
            AiCli.TestLaunchers[AiCli.Codex] = codex;
            Environment.SetEnvironmentVariable("BP_FAKE_CLI_MODE", mode);
            Environment.SetEnvironmentVariable("BP_FAKE_CLI_LOG", log);
            try
            {
                File.Delete(log);
                var next = Settings.Data.Clone();
                next.AiProvider = provider;
                next.AiModel = "";
                Settings.Update(next);
                chat ??= new AiChat();
                var c = chat;
                var task = Task.Run(() => c.Send(question, () => { }));
                whileRunning?.Invoke(c);
                if (!task.Wait(TimeSpan.FromSeconds(seconds))) return "no answer in time: " + c.LastAnswer;
                return verify(c);
            }
            finally
            {
                Environment.SetEnvironmentVariable("BP_FAKE_CLI_MODE", null);
                Environment.SetEnvironmentVariable("BP_FAKE_CLI_LOG", null);
                Settings.Update(saved);
            }
        }

        Check("ai cli: claude code end to end (fake)", () =>
        {
            var chat = new AiChat();
            var why = Ask(AiCli.Claude, "ok", "Salut, ça va ?", c =>
            {
                if (c.LastAnswer != "Bonjour from the fake CLI ✓") return "answer: " + c.LastAnswer;
                var l = Log();
                if (l == null) return "the fake recorded nothing";
                var cwd = l["cwd"]?.GetValue<string>() ?? "";
                if (!string.Equals(cwd.TrimEnd('\\'), AiCli.WorkingDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return "cwd " + cwd;
                if (l["stdin"]?.GetValue<string>() != "Salut, ça va ?") return "stdin " + l["stdin"];
                var line = l["commandLine"]?.GetValue<string>() ?? "";
                if (!line.Contains("--tools \"\"", StringComparison.Ordinal) || !line.Contains("--strict-mcp-config", StringComparison.Ordinal)) return "command line " + line;
                if (line.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase) || line.Contains("Salut", StringComparison.Ordinal)) return "a shell or the prompt on the command line: " + line;
                return null;
            }, chat);
            if (why != null) return why;
            // The second question sends the first turn along (the CLI keeps no session).
            return Ask(AiCli.Claude, "ok", "Encore", c =>
            {
                var stdin = Log()?["stdin"]?.GetValue<string>() ?? "";
                if (!stdin.Contains("User: Salut, ça va ?") || !stdin.Contains("Assistant: Bonjour from the fake CLI ✓") || !stdin.EndsWith("Encore", StringComparison.Ordinal)) return "history: " + stdin;
                return c.Messages.Count == 4 ? null : "messages " + c.Messages.Count;
            }, chat);
        });

        Check("ai cli: a tool call kills the fake", () =>
        {
            var clock = Stopwatch.StartNew();
            return Ask(AiCli.Claude, "tool", "list my files", c =>
            {
                if (!c.LastAnswer.Contains("tried to use a tool (Bash)", StringComparison.Ordinal)) return "answer: " + c.LastAnswer;
                if (clock.Elapsed > TimeSpan.FromSeconds(30)) return $"took {clock.Elapsed.TotalSeconds:N0} s";
                var pid = Log()?["pid"]?.GetValue<int>() ?? 0;
                for (int i = 0; i < 50 && Alive(pid); i++) Thread.Sleep(100);
                return Alive(pid) ? "the fake still runs" : null;
            });
        });

        Check("ai cli: cancel kills the process tree", () =>
        {
            int pid = 0, child = 0;
            var why = Ask(AiCli.Claude, "slow", "take your time", c => c.IsStreaming ? "still streaming" : null, whileRunning: c =>
            {
                for (int i = 0; i < 300 && (child == 0 || !c.LastAnswer.Contains("Thinking", StringComparison.Ordinal)); i++)
                {
                    Thread.Sleep(100);
                    var l = Log();
                    pid = l?["pid"]?.GetValue<int>() ?? 0;
                    child = l?["childPid"]?.GetValue<int>() ?? 0;
                }
                c.Reset(); // Esc / a new chat
            });
            if (why != null) return why;
            if (pid == 0 || child == 0) return "the fake never started its child";
            for (int i = 0; i < 50 && (Alive(pid) || Alive(child)); i++) Thread.Sleep(100);
            return Alive(pid) ? "the fake still runs" : Alive(child) ? "its child still runs" : null;
        });

        Check("ai cli: claude code error shown", () =>
            Ask(AiCli.Claude, "error", "hi", c => c.LastAnswer.Contains("Invalid API key · Please run /login", StringComparison.Ordinal) ? null : "answer: " + c.LastAnswer));

        Check("ai cli: codex end to end (fake)", () =>
            Ask(AiCli.Codex, "ok", "Hi", c =>
            {
                if (c.LastAnswer != "Hello from Codex ✓") return "answer: " + c.LastAnswer;
                var l = Log();
                var stdin = l?["stdin"]?.GetValue<string>() ?? "";
                if (!stdin.StartsWith("Instructions: ", StringComparison.Ordinal) || !stdin.EndsWith("Hi", StringComparison.Ordinal)) return "stdin " + stdin;
                var line = l?["commandLine"]?.GetValue<string>() ?? "";
                return line.Contains("features.shell_tool=false", StringComparison.Ordinal) && line.Contains("read-only", StringComparison.Ordinal) ? null : "command line " + line;
            }));

        Check("ai cli: codex tool and error", () =>
            Ask(AiCli.Codex, "tool", "Hi", c => c.LastAnswer.Contains("tried to use a tool (command execution)", StringComparison.Ordinal) ? null : "tool: " + c.LastAnswer)
            ?? Ask(AiCli.Codex, "error", "Hi", c => c.LastAnswer.Contains("You have hit your usage limit.", StringComparison.Ordinal) ? null : "error: " + c.LastAnswer));

        Check("ai cli: check and quick", () =>
        {
            var saved = Settings.Data.Clone();
            AiCli.TestLaunchers[AiCli.Codex] = codex;
            try
            {
                var next = Settings.Data.Clone();
                next.AiProvider = AiCli.Codex;
                Settings.Update(next);
                var (ok, message) = Task.Run(() => AiChat.Check("")).Result;
                if (!ok || !message.StartsWith("Works: Codex answered", StringComparison.Ordinal)) return "check: " + message;
                var quick = Task.Run(() => AiChat.Quick("hi")).Result;
                if (quick != "Hello from Codex ✓") return "quick: " + quick;
                AiCli.TestLaunchers.Clear();
                (ok, message) = Task.Run(() => AiChat.Check("")).Result;
                return ok ? "checked a CLI that isn't there" : null;
            }
            finally { AiCli.TestLaunchers.Clear(); Settings.Update(saved); }
        });
    }

    /// <summary>windows\fixtures\ai-cli\name, from the repo above windows\dist.</summary>
    private static string? CliFixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            foreach (var f in new[] { Path.Combine(dir.FullName, "fixtures", "ai-cli", name), Path.Combine(dir.FullName, "windows", "fixtures", "ai-cli", name) })
                if (File.Exists(f)) return f;
        }
        return null;
    }
}
