// "Your own subscription" (research/raycast-manual-gap.md §42; Windows first): Ask AI through a locally installed
// Claude Code CLI (`claude -p --output-format stream-json`) or OpenAI Codex CLI (`codex exec --json`), signed in
// with the person's Claude or ChatGPT seat, so a company on those plans needs no API key.
//
// How a request runs:
//   - the CLI is found on PATH (claude.exe / codex.exe, or an npm shim resolved to `node <package script>`): never
//     through cmd.exe or any shell, arguments as an argv list (ProcessStartInfo.ArgumentList);
//   - the prompt goes in on stdin; the working directory is %LOCALAPPDATA%\BetterPalette\ai-cli, never a repo;
//   - tools are off: Claude Code with `--tools ""` (no built-in tools), `--disallowedTools mcp__*` and
//     `--strict-mcp-config` (none of the person's MCP servers); Codex with the shell tool off, a read-only sandbox,
//     no web search and no MCP servers. Should a tool call show up in the stream all the same, the process tree is
//     killed at once and the chat says so;
//   - no session is kept by the CLI (`--no-session-persistence`, `--ephemeral`): BetterPalette's own chat history
//     sends the earlier turns as text with each question;
//   - the child is in a Job object (kill on close): Esc, a new chat or a newer question kills the whole tree.
// The managed policy applies as for the other providers (AiChat.Resolve): AIEnabled, AIAllowedProviders
// ("claude-code", "codex"), AIProvider and AIModel; a forced AIBaseURL refuses the CLI providers (Managed.cs).

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace BetterPalette;

internal static class AiCli
{
    public const string Claude = "claude-code", Codex = "codex";
    public static readonly string[] All = { Claude, Codex };

    public static bool IsCli(string? provider) => provider is Claude or Codex;

    public static string Label(string provider) => provider == Claude ? "Claude Code (your subscription)" : "Codex CLI (your subscription)";

    /// <summary>The short name in messages ("Claude Code tried to use a tool").</summary>
    public static string Name(string provider) => provider == Claude ? "Claude Code" : "Codex";

    private static string Command(string provider) => provider == Claude ? "claude" : "codex";

    /// <summary>"default" lets the CLI pick (the plan's model); anything else goes to --model / -m.</summary>
    public const string DefaultModel = "default";

    /// <summary>Where the CLI runs: an empty folder of BetterPalette's own, never one of your repos.</summary>
    public static string WorkingDirectory => Path.Combine(Settings.LocalDirectory, "ai-cli");

    /// <summary>Self-test only: provider → a fake CLI (python windows/fixtures/ai-cli/fake_cli.py). Ignored outside a test run.</summary>
    internal static Dictionary<string, Launcher> TestLaunchers { get; } = new();

    /// <summary>How to start a CLI: the program and the arguments that come before ours (node and its script for
    /// an npm shim, powershell for a test fixture).</summary>
    public sealed record Launcher(string Exe, IReadOnlyList<string> Prefix, string Where);

    /// <summary>The CLI for `provider`, or null and why not.</summary>
    public static Launcher? Find(string provider, out string why)
    {
        why = "";
        if (Settings.IsTestRun)
        {
            if (TestLaunchers.TryGetValue(provider, out var fake)) return fake;
            why = $"{Command(provider)} isn't set up for this test run";
            return null; // a test never runs the real CLI
        }
        var name = Command(provider);
        foreach (var dir in SearchFolders())
        {
            var exe = Path.Combine(dir, name + ".exe");
            if (File.Exists(exe)) return new Launcher(exe, Array.Empty<string>(), exe);
            var shim = Path.Combine(dir, name + ".cmd");
            if (!File.Exists(shim)) continue;
            // npm's shim runs node on the package's script through cmd.exe: run that script with node directly.
            var script = provider == Claude
                ? Path.Combine(dir, "node_modules", "@anthropic-ai", "claude-code", "cli.js")
                : Path.Combine(dir, "node_modules", "@openai", "codex", "bin", "codex.js");
            var node = File.Exists(Path.Combine(dir, "node.exe")) ? Path.Combine(dir, "node.exe") : OnPath("node.exe");
            if (File.Exists(script) && node != null) return new Launcher(node, new[] { script }, shim);
            why = $"Found {shim}, but not the script it runs ({script}) or node.exe. BetterPalette doesn't run .cmd files (they need a shell): install the CLI's own .exe, or reinstall the npm package.";
            return null;
        }
        why = provider == Claude
            ? "The claude CLI isn't on PATH. Install Claude Code and sign in once in a terminal (claude), then Check again."
            : "The codex CLI isn't on PATH. Install the Codex CLI and sign in once in a terminal (codex login), then Check again.";
        return null;
    }

    private static IEnumerable<string> SearchFolders()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var extra = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"), // Claude Code's native installer
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"),       // npm -g
        };
        foreach (var raw in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Concat(extra))
        {
            var dir = raw.Trim().Trim('"');
            if (dir.Length == 0 || !Path.IsPathFullyQualified(dir) || !seen.Add(dir)) continue; // never "." or a relative entry
            yield return dir;
        }
    }

    private static string? OnPath(string file) =>
        SearchFolders().Select(d => Path.Combine(d, file)).FirstOrDefault(File.Exists);

    /// <summary>Our arguments (after the launcher's prefix): streaming output, no tools, no MCP servers, no session.</summary>
    public static List<string> Arguments(string provider, string model, string system)
    {
        var m = model.Trim();
        bool pick = m.Length > 0 && !m.Equals(DefaultModel, StringComparison.OrdinalIgnoreCase);
        if (provider == Claude)
        {
            var args = new List<string>
            {
                "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages", "--input-format", "text",
                "--tools", "",                     // no built-in tools at all (Bash, Edit, Read, WebFetch…)
                "--disallowedTools", "mcp__*",     // nor MCP tools
                "--strict-mcp-config",             // and none of the person's MCP servers is started
                "--no-session-persistence", "--disable-slash-commands",
                "--system-prompt", system,
            };
            if (pick) { args.Add("--model"); args.Add(m); }
            return args;
        }
        var codex = new List<string>
        {
            "exec", "--json", "--skip-git-repo-check", "--ephemeral", "--color", "never",
            "--sandbox", "read-only",
            "-c", "features.shell_tool=false", "-c", "features.unified_exec=false",
            "-c", "web_search=\"disabled\"", "-c", "mcp_servers={}", "-c", "approval_policy=\"never\"",
            "--cd", WorkingDirectory,
        };
        if (pick) { codex.Add("-m"); codex.Add(m); }
        codex.Add("-"); // the prompt comes on stdin
        return codex;
    }

    /// <summary>What goes on stdin: the question, after the earlier turns (the CLI keeps no session). Codex has no
    /// system-prompt flag, so its instructions lead the text.</summary>
    public static string Prompt(string provider, string system, IReadOnlyList<ChatMessage> history)
    {
        var sb = new StringBuilder();
        if (provider == Codex) sb.Append("Instructions: ").Append(system).Append("\n\n");
        var turns = history.Where(m => m.Role is "user" or "assistant").ToList();
        var last = turns.Count > 0 && turns[^1].Role == "user" ? turns[^1] : null;
        var earlier = last == null ? turns : turns.Take(turns.Count - 1).ToList();
        if (earlier.Count > 0)
        {
            sb.Append("The conversation so far:\n\n");
            foreach (var m in earlier) sb.Append(m.Role == "user" ? "User: " : "Assistant: ").Append(m.Content.Trim()).Append("\n\n");
            sb.Append("Answer the user's new message:\n\n");
        }
        sb.Append(last?.Content ?? "");
        return sb.ToString();
    }

    // ---- The output stream ----------------------------------------------------------------------------------

    /// <summary>What one run has seen so far.</summary>
    public sealed class StreamState
    {
        public bool Streamed;                  // text deltas arrived (the whole-message events then repeat them)
        public readonly StringBuilder Text = new();
        public readonly Dictionary<string, int> ItemLengths = new(); // Codex: characters of each agent message already passed on
    }

    /// <summary>One line of output → new answer text, an error, or a tool the CLI tried to use. Claude Code's
    /// stream-json: `stream_event` deltas (--include-partial-messages), `assistant` messages, `result`. Codex's
    /// --json: `item.*` events with agent_message / command_execution / file_change / mcp_tool_call / web_search
    /// items, `turn.failed`, `error`; and the older `{"msg": {...}}` events.</summary>
    public static (string? Delta, string? Error, string? Tool) ParseLine(string provider, string line, StreamState st)
    {
        var text = line.Trim();
        if (text.Length == 0 || text[0] != '{') return (null, null, null);
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            return provider == Claude ? ParseClaude(root, st) : ParseCodex(root, st);
        }
        catch (JsonException) { return (null, null, null); }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static JsonElement Obj(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    private static (string?, string?, string?) Emit(StreamState st, string? delta)
    {
        if (string.IsNullOrEmpty(delta)) return (null, null, null);
        st.Text.Append(delta);
        return (delta, null, null);
    }

    private static (string?, string?, string?) ParseClaude(JsonElement root, StreamState st)
    {
        switch (Str(root, "type"))
        {
            case "stream_event":
            {
                var ev = Obj(root, "event");
                var kind = Str(ev, "type");
                if (kind == "content_block_start" && Str(Obj(ev, "content_block"), "type") is "tool_use" or "server_tool_use" or "mcp_tool_use")
                    return (null, null, Str(Obj(ev, "content_block"), "name") ?? "a tool");
                if (kind == "content_block_delta" && Str(Obj(ev, "delta"), "type") == "text_delta")
                {
                    st.Streamed = true;
                    return Emit(st, Str(Obj(ev, "delta"), "text"));
                }
                return (null, null, null);
            }
            case "assistant":
            {
                var message = Obj(root, "message");
                if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return (null, null, null);
                var sb = new StringBuilder();
                foreach (var block in content.EnumerateArray())
                {
                    var type = Str(block, "type");
                    if (type is "tool_use" or "server_tool_use" or "mcp_tool_use") return (null, null, Str(block, "name") ?? "a tool");
                    if (type == "text") sb.Append(Str(block, "text"));
                }
                // Without partial messages (an older CLI) the whole message is the answer; with them it repeats the deltas.
                return st.Streamed ? (null, null, null) : Emit(st, sb.ToString());
            }
            case "result":
            {
                var result = Str(root, "result") ?? "";
                bool failed = (root.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True) || (Str(root, "subtype") is { } sub && sub != "success");
                if (failed) return (null, result.Length > 0 ? result : "Claude Code stopped: " + (Str(root, "subtype") ?? "error"), null);
                return st.Text.Length == 0 ? Emit(st, result) : (null, null, null);
            }
            default:
                return (null, null, null);
        }
    }

    private static (string?, string?, string?) ParseCodex(JsonElement root, StreamState st)
    {
        var type = Str(root, "type");
        if (type is "item.started" or "item.updated" or "item.completed")
        {
            var item = Obj(root, "item");
            var kind = Str(item, "type") ?? Str(item, "item_type");
            if (kind is "command_execution" or "file_change" or "mcp_tool_call" or "web_search")
                return (null, null, kind.Replace('_', ' '));
            if (kind is not ("agent_message" or "assistant_message")) return (null, null, null);
            var id = Str(item, "id") ?? "";
            var full = Str(item, "text") ?? "";
            bool known = st.ItemLengths.TryGetValue(id, out var had);
            if (full.Length <= had) { if (!known) st.ItemLengths[id] = 0; return (null, null, null); }
            var piece = full[had..];
            if (!known && st.Text.Length > 0) piece = "\n\n" + piece; // a second message in the same answer
            st.ItemLengths[id] = full.Length;
            return Emit(st, piece);
        }
        if (type == "turn.failed") return (null, Str(Obj(root, "error"), "message") ?? "Codex couldn't finish the turn", null);
        if (type == "error") return (null, Str(root, "message") ?? "Codex reported an error", null);
        // The older event shape: {"id": "0", "msg": {"type": "agent_message_delta", "delta": "…"}}.
        var msg = Obj(root, "msg");
        switch (Str(msg, "type"))
        {
            case "agent_message_delta": st.Streamed = true; return Emit(st, Str(msg, "delta"));
            case "agent_message": return st.Streamed ? (null, null, null) : Emit(st, Str(msg, "message"));
            case "exec_command_begin" or "patch_apply_begin" or "mcp_tool_call_begin" or "web_search_begin": return (null, null, Str(msg, "type")!.Replace("_begin", "").Replace('_', ' '));
            case "error" or "stream_error": return (null, Str(msg, "message") ?? "Codex reported an error", null);
            default: return (null, null, null);
        }
    }

    // ---- Running it -----------------------------------------------------------------------------------------

    /// <summary>Runs one question to the end. `append` gets each new piece of the answer (on the caller's context).
    /// Throws with the CLI's own message when it fails; cancelling `token` kills the process tree.</summary>
    public static async Task Run(string provider, string model, string system, IReadOnlyList<ChatMessage> history, Action<string> append, CancellationToken token)
    {
        var launcher = Find(provider, out var why) ?? throw new InvalidOperationException(why);
        Directory.CreateDirectory(WorkingDirectory);
        var start = new ProcessStartInfo(launcher.Exe)
        {
            UseShellExecute = false, // no shell: the program itself, argv as a list
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            StandardInputEncoding = new UTF8Encoding(false),
            WorkingDirectory = WorkingDirectory,
        };
        foreach (var a in launcher.Prefix.Concat(Arguments(provider, model, system))) start.ArgumentList.Add(a);
        start.Environment["NO_COLOR"] = "1";

        using var job = new KillJob();
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{Name(provider)} didn't start");
        job.Add(process);
        var errors = new StringBuilder();
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (errors) { if (errors.Length < 4000) errors.AppendLine(e.Data); } };
        process.BeginErrorReadLine();
        using var kill = token.Register(job.Kill);
        string? error = null, tool = null;
        try
        {
            try
            {
                await process.StandardInput.WriteAsync(Prompt(provider, system, history).AsMemory(), token);
                process.StandardInput.Close(); // end of the prompt
            }
            catch (IOException) { } // it exited before reading (a bad flag, not signed in): its output says why
            var state = new StreamState();
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                var (delta, failure, used) = ParseLine(provider, line, state);
                if (delta != null) append(delta);
                if (failure != null) error ??= failure;
                if (used != null) { tool = used; job.Kill(); break; }
            }
        }
        catch (IOException) when (token.IsCancellationRequested) { }
        token.ThrowIfCancellationRequested();
        if (tool != null) throw new InvalidOperationException($"{Name(provider)} tried to use a tool ({tool}), so BetterPalette stopped it. This provider answers with text only.");
        using (var grace = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            try { await process.WaitForExitAsync(grace.Token); } catch (OperationCanceledException) { job.Kill(); }
        }
        if (error != null) throw new InvalidOperationException(error.Trim());
        if (process.HasExited && process.ExitCode != 0)
        {
            string tail;
            lock (errors) tail = errors.ToString().Trim();
            if (tail.Length > 400) tail = "…" + tail[^400..];
            throw new InvalidOperationException($"{Name(provider)} exited with code {process.ExitCode}{(tail.Length > 0 ? ": " + tail : "")}");
        }
    }

    /// <summary>Settings → AI → Check for a CLI provider: one tiny question, the time it took, or why it failed.</summary>
    public static async Task<(bool Ok, string Message)> Check(string provider, string model)
    {
        if (Find(provider, out var why) is not { } launcher) return (false, why);
        var clock = Stopwatch.StartNew();
        var answer = new StringBuilder();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await Run(provider, model, "This is a connection test. Reply with OK.", new[] { new ChatMessage("user", "Reply with OK.") }, d => answer.Append(d), timeout.Token);
            if (answer.ToString().Trim().Length == 0) return (false, $"{Name(provider)} answered with nothing.");
            return (true, $"Works: {Name(provider)} answered in {clock.ElapsedMilliseconds:N0} ms ({launcher.Where}).");
        }
        catch (OperationCanceledException) { return (false, $"No answer from {Name(provider)} in 90 seconds."); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>Settings: whether each CLI is there, as one line.</summary>
    public static string Status(string provider) =>
        Find(provider, out var why) is { } l ? $"Found: {l.Where}" : why;

    /// <summary>A Job object that kills everything in it when told to, or when it's closed (BetterPalette exiting too).</summary>
    private sealed class KillJob : IDisposable
    {
        private readonly SafeFileHandle handle;

        public KillJob()
        {
            handle = CreateJobObjectW(IntPtr.Zero, null);
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObject");
            var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION { BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION { LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE } };
            if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, ref limits, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "job limits");
        }

        public void Add(Process p)
        {
            // Before the CLI has had time to start anything of its own; if it fails, Kill falls back to the tree.
            if (!AssignProcessToJobObject(handle, p.Handle)) fallback = p;
        }

        private Process? fallback;

        public void Kill()
        {
            if (!handle.IsClosed) TerminateJobObject(handle, 1);
            try { if (fallback is { HasExited: false }) fallback.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (Win32Exception) { }
        }

        public void Dispose() => handle.Dispose(); // kill on close: whatever is left goes too

        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
    }
}

internal sealed partial class AiChat
{
    /// <summary>Send's path for a CLI provider (AI.cs): the answer streams in from the CLI's output; no MCP tools,
    /// skills or memory tool (the CLI's tools are off).</summary>
    private async Task RunCli(string provider, string model, string system, List<ChatMessage> history, ChatMessage answer, CancellationTokenSource mine, Action update)
    {
        var token = mine.Token;
        long last = 0;
        try
        {
            if (history.Any(m => m.Images.Count > 0))
            {
                answer.Content += $"⚠ Screenshots aren't sent to {AiCli.Name(provider)}: it gets the text only.\n\n";
                update();
            }
            await AiCli.Run(provider, model, system, history, chunk =>
            {
                answer.Content += chunk;
                if (Environment.TickCount64 - last > 33) { last = Environment.TickCount64; update(); }
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            answer.Content += (answer.Content.Length > 0 ? "\n\n" : "") + "⚠ " + ex.Message;
        }
        finally
        {
            if (cts == mine) cts = null;
            mine.Dispose();
        }
        update();
    }

    /// <summary>AiChat.Quick through a CLI provider.</summary>
    private static async Task<string> QuickCli(string provider, string model, string prompt, string system, CancellationToken token)
    {
        var answer = new StringBuilder();
        await AiCli.Run(provider, model, system, new[] { new ChatMessage("user", prompt) }, d => answer.Append(d), token);
        return answer.ToString().Trim();
    }
}

/// <summary>settings.json: the Mac's AIProvider enum has no CLI providers and its decoder would fail on one, so a
/// CLI choice is written as `windowsAiProvider` and `aiProvider` keeps the last provider the Mac knows.</summary>
public sealed partial class SettingsData : IJsonOnDeserialized
{
    private string macAiProvider = "none";
    private string? windowsAiProvider;

    [JsonInclude, JsonPropertyName("aiProvider")]
    private string AiProviderForFile
    {
        get => AiCli.IsCli(AiProvider) ? macAiProvider : AiProvider;
        set { AiProvider = value; macAiProvider = value; }
    }

    /// <summary>"claude-code" or "codex" while one is the provider on Windows; absent otherwise.</summary>
    [JsonPropertyName("windowsAiProvider"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WindowsAiProvider
    {
        get => AiCli.IsCli(AiProvider) ? AiProvider : null;
        set => windowsAiProvider = value;
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (AiCli.IsCli(windowsAiProvider)) AiProvider = windowsAiProvider!;
    }
}
