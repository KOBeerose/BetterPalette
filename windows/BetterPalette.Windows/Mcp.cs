// MCP client (port of macos/Sources/MCP.swift): tools from Model Context Protocol servers for Ask AI (Anthropic,
// OpenAI-compatible, Ollama). Stdio: each enabled server is a process you configured (like Claude Desktop's
// mcpServers), started the first time Ask AI needs it and kept until BetterPalette quits. Remote servers (a URL
// instead of a command: streamable HTTP, or the older HTTP+SSE, with OAuth sign-in) go through McpHttp.cs and
// McpOAuth.cs; the Mac has stdio only. Messages are newline-delimited JSON-RPC 2.0: initialize, notifications/initialized, tools/list, tools/call. Servers run as
// you, unsandboxed, since they're your own commands; no console window shows. The model's tool calls ask first
// (↵ allow · Ctrl+↵ always · Esc deny) unless turned off in Settings → AI. Environment values (often tokens) live
// in secrets.dat (DPAPI), never in settings.json.
//
// Windows specifics: a bare command ("npx", "uvx") is looked up on PATH with PATHEXT, and a .cmd/.bat (npx is
// npx.cmd) runs through cmd.exe, since CreateProcess can't start a batch file. The whole process tree is ended on stop.

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BetterPalette;

internal class McpException : Exception
{
    public McpException(string message) : base(message) { }
}

/// <summary>One tool: its server, name, description and JSON schema. ServerId tells MCP tools from the built-in ones.</summary>
internal sealed record McpTool(Guid ServerId, string Server, string Name, string Description, JsonObject Schema)
{
    /// <summary>Provider-safe unique name, ^[a-zA-Z0-9_-]{1,64}$: "server__tool", as on the Mac.</summary>
    public string Qualified
    {
        get
        {
            static string Clean(string s) => new(s.Select(c => char.IsAsciiLetter(c) || char.IsDigit(c) || c is '_' or '-' ? c : '_').ToArray());
            var q = Clean(Server) + "__" + Clean(Name);
            return q.Length > 64 ? q[..64] : q;
        }
    }
}

/// <summary>One server: a process (stdio), or a remote one over HTTP (McpHttp.cs) when it has a URL.</summary>
internal sealed class McpClient : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<int, TaskCompletionSource<JsonObject>> pending = new();
    private Process? process;
    private StreamWriter? input;
    private McpHttp? remote;
    private int nextId = 1;

    public McpClient(McpServerConfig config) { Config = config; }

    public McpServerConfig Config { get; }
    public List<McpTool> Tools { get; private set; } = new();

    /// <summary>The stdio server's process id, 0 for none (the self-test checks Stop ends it).</summary>
    public int ProcessId
    {
        get
        {
            try { return process is { HasExited: false } p ? p.Id : 0; }
            catch (InvalidOperationException) { return 0; }
        }
    }

    /// <summary>"stdio", "streamable HTTP" or "HTTP+SSE" (Settings shows it).</summary>
    public string Transport => remote?.Kind ?? "stdio";

    public bool IsRunning
    {
        get
        {
            if (remote is { } r) return r.IsOpen;
            try { return process is { HasExited: false }; }
            catch (InvalidOperationException) { return false; }
        }
    }

    /// <summary>The program and argument string to start: PATH and PATHEXT for bare names, cmd.exe for batch files.</summary>
    internal static (string File, string Arguments) Resolve(string command, IReadOnlyList<string> args, string? pathVariable = null)
    {
        var located = Locate(command.Trim(), pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "");
        var file = located ?? command.Trim();
        if (file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            // /s with the whole line in one more pair of quotes: cmd strips just those, the rest stays as quoted.
            var line = string.Join(' ', new[] { file }.Concat(args).Select(QuoteForCmd));
            return (Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{line}\"");
        }
        return (file, string.Join(' ', args.Select(Quote)));
    }

    private static string? Locate(string command, string pathVariable)
    {
        if (command.Length == 0) return null;
        var extensions = Path.HasExtension(command) ? new[] { "" }
            : (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries).Prepend("").ToArray();
        IEnumerable<string> dirs = Path.IsPathRooted(command) || command.Contains('\\') || command.Contains('/')
            ? new[] { "" }
            : pathVariable.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var dir in dirs)
        {
            foreach (var ext in extensions)
            {
                var candidate = dir.Length == 0 ? command + ext : Path.Combine(dir, command + ext);
                // A name with no extension found as such is a Unix script (npm ships "npx" next to "npx.cmd"): skip it.
                if (ext.Length == 0 && !Path.HasExtension(candidate)) continue;
                try { if (File.Exists(candidate)) return Path.GetFullPath(candidate); }
                catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { }
            }
        }
        return null;
    }

    /// <summary>One argument as CommandLineToArgvW reads it back.</summary>
    internal static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"')) return arg;
        var sb = new StringBuilder("\"");
        int slashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            slashes = 0;
            sb.Append(c);
        }
        sb.Append('\\', slashes * 2).Append('"');
        return sb.ToString();
    }

    private static string QuoteForCmd(string arg) => arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || "\"&|<>^()%!".Contains(c)) ? arg : "\"" + arg.Replace("\"", "\"\"") + "\"";

    public async Task StartAsync()
    {
        if (IsRunning) return;
        if (Config.IsRemote) StartRemote(); else StartProcess();
        var hello = await Request("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "BetterPalette", ["version"] = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0" },
        });
        if (remote is { } r) r.ProtocolVersion = hello["protocolVersion"] is JsonValue v && v.TryGetValue<string>(out var version) ? version : "2025-06-18";
        await Notify("notifications/initialized");
        var list = await Request("tools/list", new JsonObject());
        Tools = (list["tools"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Where(t => t["name"] is JsonValue)
            .Select(t => new McpTool(Config.Id, Config.Name, t["name"]!.GetValue<string>(),
                t["description"] is JsonValue d && d.TryGetValue<string>(out var desc) ? desc : "",
                t["inputSchema"] is JsonObject schema ? (JsonObject)schema.DeepClone() : new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() }))
            .ToList();
    }

    /// <summary>A remote server: nothing is sent until the handshake's first request.</summary>
    private void StartRemote()
    {
        if (!Uri.TryCreate(Config.Url.Trim(), UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            throw new McpException($"{Config.Name}: {Config.Url.Trim()} isn't an http or https address");
        remote?.Dispose();
        remote = new McpHttp(Config.Name, url, Config.Headers(), Received, FailAll, Config); // signed in: its OAuth token (McpOAuth.cs)
    }

    private void StartProcess()
    {
        if (Config.Command.Trim().Length == 0) throw new McpException($"{Config.Name} has no command");
        var (file, arguments) = Resolve(Config.Command, Config.Args);
        var start = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var (k, v) in Config.Env()) start.Environment[k] = v;
        Process p;
        try { p = Process.Start(start) ?? throw new McpException($"{Config.Name} didn't start"); }
        catch (System.ComponentModel.Win32Exception e) { throw new McpException($"{Config.Name}: couldn't run {Config.Command} ({e.Message})"); }
        process = p;
        input = p.StandardInput;
        input.AutoFlush = true;
        p.ErrorDataReceived += (_, _) => { }; // drained, so a chatty server never blocks on a full stderr pipe
        p.BeginErrorReadLine();
        var reader = p.StandardOutput;
        var thread = new Thread(() =>
        {
            try
            {
                while (reader.ReadLine() is { } line) Received(line);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
            FailAll($"{Config.Name} exited");
        })
        { IsBackground = true, Name = "MCP " + Config.Name };
        thread.Start();
    }

    /// <summary>Calls a tool; returns its text content (other content types are summarised), at most 40,000 characters.</summary>
    public async Task<(string Text, bool IsError)> CallAsync(string name, JsonObject arguments)
    {
        var result = await Request("tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments.DeepClone() }, TimeSpan.FromSeconds(120));
        var parts = (result["content"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(c => (c["type"] as JsonValue)?.GetValue<string>() switch
        {
            "text" => (c["text"] as JsonValue)?.GetValue<string>() ?? "",
            "resource" => (c["resource"]?["text"] as JsonValue)?.GetValue<string>() ?? "[resource]",
            { } type => $"[{type} content]",
            null => "",
        });
        var text = string.Join("\n", parts);
        if (text.Length == 0 && result["structuredContent"] is { } structured) text = structured.ToJsonString();
        bool isError = result["isError"] is JsonValue e && e.TryGetValue<bool>(out var b) && b;
        return (text.Length > 40_000 ? text[..40_000] : text, isError);
    }

    public void Stop()
    {
        var r = remote;
        remote = null;
        r?.Dispose();
        var p = process;
        process = null;
        try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        p?.Dispose();
        FailAll("stopped");
    }

    public void Dispose() => Stop();

    // ---- JSON-RPC ---------------------------------------------------------------------------------

    private async Task<JsonObject> Request(string method, JsonObject parameters, TimeSpan? timeout = null)
    {
        var done = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id;
        lock (gate)
        {
            id = nextId++;
            pending[id] = done;
        }
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters };
        var limit = timeout ?? TimeSpan.FromSeconds(30);
        try
        {
            if (remote is { } r)
            {
                // The POST and the wait for its reply share the time limit (the reply may be in the POST's own stream).
                using var cts = new CancellationTokenSource(limit);
                try
                {
                    await r.Send(message, cts.Token);
                    return await done.Task.WaitAsync(cts.Token);
                }
                catch (OperationCanceledException) { throw new TimeoutException(); }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException or IOException) { throw new McpException($"{Config.Name}: {e.Message}"); }
            }
            Write(message);
            return await done.Task.WaitAsync(limit);
        }
        catch (TimeoutException)
        {
            throw new McpException($"{Config.Name} timed out on {method}");
        }
        finally
        {
            lock (gate) pending.Remove(id);
        }
    }

    private async Task Notify(string method)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (remote is not { } r) { Write(message); return; }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await r.Send(message, cts.Token); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or IOException or OperationCanceledException or McpException) { } // a notification has no reply to miss
    }

    private void Write(JsonObject message)
    {
        if (remote is { } r)
        {
            // Only replies to the server's own requests come this way; nothing waits for them.
            _ = r.Send(message, CancellationToken.None).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            return;
        }
        var line = message.ToJsonString();
        lock (gate)
        {
            try { input?.Write(line + "\n"); }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }
    }

    private void Received(string line)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(line); }
        catch (JsonException) { return; } // a log line on stdout: not ours
        if (node is JsonArray batch) { foreach (var item in batch.OfType<JsonObject>()) Handle(item); }
        else if (node is JsonObject one) Handle(one);
    }

    private void Handle(JsonObject json)
    {
        if (json["id"] is JsonValue idValue && json["method"] == null)
        {
            if (!idValue.TryGetValue<int>(out var id)) return;
            TaskCompletionSource<JsonObject>? waiter;
            lock (gate) { if (pending.Remove(id, out waiter) == false) return; }
            if (json["error"] is JsonObject error) waiter!.TrySetException(new McpException((error["message"] as JsonValue)?.GetValue<string>() ?? "MCP error"));
            else waiter!.TrySetResult(json["result"] as JsonObject ?? new JsonObject());
        }
        else if (json["id"] is { } rid && json["method"] is JsonValue m)
        {
            // Server → client requests (sampling, roots…) aren't supported: say so instead of leaving it hanging.
            Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = rid.DeepClone(), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = $"{m} not supported by BetterPalette" } });
        }
    }

    private void FailAll(string reason)
    {
        List<TaskCompletionSource<JsonObject>> all;
        lock (gate)
        {
            all = pending.Values.ToList();
            pending.Clear();
        }
        foreach (var w in all) w.TrySetException(new McpException(reason));
    }
}

/// <summary>All configured servers.</summary>
internal sealed class McpHub
{
    public static McpHub Shared { get; } = new();

    private readonly object gate = new();
    private readonly Dictionary<Guid, McpClient> clients = new();
    private readonly Dictionary<string, string> lastErrors = new();
    /// <summary>Servers stopped with Stop on their card: Ask AI doesn't start them again until Restart or Connect (or
    /// the next launch of BetterPalette; it isn't saved, unlike the card's switch).</summary>
    private readonly HashSet<Guid> stopped = new();

    /// <summary>Enabled servers with a command or a URL; the others never start.</summary>
    public static List<McpServerConfig> Runnable(SettingsData s) => s.McpServers.Where(c => c.Enabled && (c.IsRemote || c.Command.Trim().Length > 0)).ToList();

    public string? LastError(string name) { lock (gate) return lastErrors.GetValueOrDefault(name); }

    /// <summary>"stdio", "streamable HTTP" or "HTTP+SSE" for a connected server, else null.</summary>
    public string? Transport(McpServerConfig config)
    {
        lock (gate) return clients.GetValueOrDefault(config.Id) is { IsRunning: true } client ? client.Transport : null;
    }

    /// <summary>Stops one server (its headers or environment changed, or it was removed); it starts again when next needed.</summary>
    public void Stop(Guid id)
    {
        McpClient? client;
        lock (gate) { if (!clients.Remove(id, out client)) return; }
        client.Stop();
    }

    /// <summary>Stop on the card: the process ended (stdio) or the connection closed (remote), and it stays stopped.</summary>
    public void StopByHand(Guid id)
    {
        lock (gate) stopped.Add(id);
        Stop(id);
    }

    /// <summary>Stopped with Stop and not started since.</summary>
    public bool IsStopped(Guid id) { lock (gate) return stopped.Contains(id); }

    /// <summary>Restart on the card: stopped if it runs, then started again with the settings as they are now (a stdio
    /// server gets a new process, a remote one a new session); its last error is forgotten.</summary>
    public async Task RestartAsync(McpServerConfig config)
    {
        Stop(config.Id);
        lock (gate) lastErrors.Remove(config.Name);
        await ToolsAsync(config); // Connect's path: it also forgets the Stop
    }

    /// <summary>For the self-test: a stdio server's process id (0 when it has none).</summary>
    internal int ProcessId(Guid id) { lock (gate) return clients.GetValueOrDefault(id)?.ProcessId ?? 0; }

    /// <summary>A server's state for Settings: running with its tools, its last error, or not started.</summary>
    public (bool Running, List<McpTool> Tools, string? Error) Status(McpServerConfig config)
    {
        lock (gate)
        {
            var client = clients.GetValueOrDefault(config.Id);
            bool running = client != null && client.IsRunning && client.Config.SameAs(config);
            return (running, running ? client!.Tools.ToList() : new(), lastErrors.GetValueOrDefault(config.Name));
        }
    }

    /// <summary>Starts enabled servers that aren't running (in parallel) and returns every tool. `only`: just that one (Settings' Connect).</summary>
    public async Task<List<McpTool>> ToolsAsync(McpServerConfig? only = null)
    {
        var configs = only != null ? new List<McpServerConfig> { only } : Runnable(Settings.Data);
        var starting = new List<(McpServerConfig Config, McpClient Client)>();
        lock (gate)
        {
            // Connect or Restart starts a stopped server; Ask AI leaves it stopped.
            if (only != null) stopped.Remove(only.Id);
            else configs.RemoveAll(c => stopped.Contains(c.Id));
            // Servers removed or changed since: stopped (a changed one starts again below).
            if (only == null)
            {
                foreach (var (id, client) in clients.ToList())
                {
                    if (configs.Any(c => c.SameAs(client.Config))) continue;
                    client.Stop();
                    clients.Remove(id);
                }
            }
            foreach (var config in configs)
            {
                // A managed policy (Managed.cs) wins: MCP switched off, or a server (its command line, or its URL) off the allow-list.
                if (ManagedPolicy.Current.McpBlockReason(config.Name, config.CommandLine) is { } blocked)
                {
                    if (clients.Remove(config.Id, out var running)) running.Stop();
                    lastErrors[config.Name] = blocked;
                    continue;
                }
                if (clients.TryGetValue(config.Id, out var existing) && !existing.Config.SameAs(config)) { existing.Stop(); clients.Remove(config.Id); }
                if (!clients.TryGetValue(config.Id, out var client)) clients[config.Id] = client = new McpClient(config.Copy());
                if (!client.IsRunning) starting.Add((config, client));
            }
        }
        await Task.WhenAll(starting.Select(async s =>
        {
            try
            {
                await s.Client.StartAsync();
                lock (gate) lastErrors.Remove(s.Config.Name);
            }
            catch (Exception e) when (e is McpException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                s.Client.Stop();
                lock (gate) lastErrors[s.Config.Name] = e.Message;
            }
        }));
        lock (gate)
        {
            return configs.Select(c => clients.GetValueOrDefault(c.Id)).Where(c => c != null && c.IsRunning).SelectMany(c => c!.Tools).ToList();
        }
    }

    public Task<(string Text, bool IsError)> CallAsync(McpTool tool, JsonObject arguments)
    {
        McpClient? client;
        lock (gate) client = clients.GetValueOrDefault(tool.ServerId);
        if (client == null || !client.IsRunning) throw new McpException($"{tool.Server} isn't running");
        return client.CallAsync(tool.Name, arguments);
    }

    public void StopAll()
    {
        List<McpClient> all;
        lock (gate)
        {
            all = clients.Values.ToList();
            clients.Clear();
        }
        foreach (var c in all) c.Stop();
    }

    /// <summary>%APPDATA%\Claude\claude_desktop_config.json's mcpServers (read only), so servers you already use come
    /// over in one click: (config, env) pairs. Its remote (url) entries aren't imported: add those with "Add remote server".</summary>
    public static List<(McpServerConfig Config, Dictionary<string, string> Env)> ImportFromClaudeDesktop(string? file = null)
    {
        file ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude_desktop_config.json");
        var output = new List<(McpServerConfig, Dictionary<string, string>)>();
        try
        {
            if (!File.Exists(file)) return output;
            if (JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })?["mcpServers"] is not JsonObject servers) return output;
            foreach (var (name, value) in servers.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (value is not JsonObject s || s["command"] is not JsonValue c || !c.TryGetValue<string>(out var command)) continue;
                var args = (s["args"] as JsonArray ?? new JsonArray()).Select(a => a is JsonValue v && v.TryGetValue<string>(out var t) ? t : null).OfType<string>().ToList();
                var env = new Dictionary<string, string>();
                if (s["env"] is JsonObject e)
                {
                    foreach (var (k, v) in e) if (v is JsonValue ev && ev.TryGetValue<string>(out var t)) env[k] = t;
                }
                output.Add((new McpServerConfig { Name = name, Command = command, Args = args }, env));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return output;
    }
}
