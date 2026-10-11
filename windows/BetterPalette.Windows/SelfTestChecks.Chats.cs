// Self-test checks for the Windows-first AI items (ROADMAP 5.3, 5.6, 5.12, 5.7, 5.18): the chat store (lazy,
// bounded, this account only), the chat list, regenerate and code blocks, the model picker and other providers,
// the key check, AI commands with arguments and their own model, Create AI Command, remote MCP servers over
// streamable HTTP and HTTP+SSE with headers, and the Translator view. The only requests go to the two mocks in
// scripts/fixtures, started here on 127.0.0.1 (or to 127.0.0.1:9, which refuses at once). Nothing is copied,
// pasted or shown.

using System.Diagnostics;
using System.Security.AccessControl;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void AiChatChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        bool loadedAtStart = ChatStore.Shared.IsLoaded;

        Check("chat store: lazy, mac-style shapes, owner-only files, rename, pin, rebuilt index", () =>
        {
            if (loadedAtStart) return "the chat index was read before any chat was opened or saved";
            var store = ChatStore.Shared;
            store.DeleteAll(keepPinned: false);
            var png = ScreenCapture.Png(4, 4, new byte[4 * 4 * 4]);
            var messages = new List<ChatMessage>
            {
                new("user", "  What is BP?\nSecond line", new[] { png }),
                new("assistant", "A launcher.\nWith **chats**."),
            };
            var saved = store.Save(new SavedChat { Model = "gpt@Work", AgentName = "Editor" }, messages);
            if (saved.Title != "What is BP?" || saved.Preview != "A launcher. With **chats**." || saved.Count != 2) return $"entry {saved.Title} | {saved.Preview} | {saved.Count}";
            var file = ChatStore.FileFor(saved.Id);
            if (!File.Exists(file) || !File.Exists(Path.Combine(ChatStore.Folder, "index.json"))) return "files";
            if (Path.GetFileNameWithoutExtension(file) != saved.Id.ToString().ToUpperInvariant()) return "file name " + file;
            var json = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            if (string.Join(",", json["chat"]!.AsObject().Select(p => p.Key)) != "id,title,renamed,pinned,created,updated,model,agent,agentName,preview,count,archived,deleted,creativity,reasoning,project,projectName") return "keys " + string.Join(",", json["chat"]!.AsObject().Select(p => p.Key));
            if (json["chat"]!["updated"]!.GetValue<double>() < 8e8 || json["messages"]![0]!["images"]!.GetValue<int>() != 1 || File.ReadAllText(file).Contains("iVBOR", StringComparison.Ordinal)) return "dates or images";
            foreach (var path in new[] { file, Path.Combine(ChatStore.Folder, "index.json") })
            {
                var acl = new FileInfo(path).GetAccessControl();
                var rules = acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
                if (!acl.AreAccessRulesProtected || rules.Count != 1 || !rules[0].IdentityReference.Equals(System.Security.Principal.WindowsIdentity.GetCurrent().User))
                    return $"acl of {Path.GetFileName(path)}: protected {acl.AreAccessRulesProtected}, {rules.Count} rules";
            }
            var folderAcl = new DirectoryInfo(ChatStore.Folder).GetAccessControl();
            if (!folderAcl.AreAccessRulesProtected) return "the folder inherits its ACL";
            // As after a restart: nothing in memory, the list from index.json, the messages from the chat's file.
            store.Unload();
            if (store.IsLoaded) return "unload";
            var again = store.List().Single();
            var loaded = store.Load(again.Id)!;
            if (again.Model != "gpt@Work" || loaded.Messages.Count != 2 || loaded.Messages[0].Content != "  What is BP?\nSecond line" || loaded.Messages[0].Images != 1) return "reload";
            store.Rename(again.Id, " My chat ");
            store.SetPinned(again.Id, true);
            var edited = store.Find(again.Id)!;
            if (edited.Title != "My chat" || !edited.Renamed || !edited.Pinned || store.Load(again.Id)!.Chat.Title != "My chat") return "rename/pin";
            // A later answer keeps the hand-made title; an emptied one goes back to the first question.
            if (store.Save(edited, messages).Title != "My chat") return "a save renamed it";
            store.Rename(again.Id, "");
            if (store.Find(again.Id)!.Title != "What is BP?" || store.Find(again.Id)!.Renamed) return "empty rename";
            // A lost or broken index is rebuilt from the chats' own files.
            File.WriteAllText(Path.Combine(ChatStore.Folder, "index.json"), "{ not json");
            store.Unload();
            if (store.List().SingleOrDefault() is not { Pinned: true, Title: "What is BP?" }) return "rebuilt index";
            if (store.Search("launcher").Count != 1 || store.Search("editor bp").Count != 1 || store.Search("zebra").Count != 0) return "search";
            store.Delete(again.Id); // to Recently Deleted: the file stays until it's purged
            if (store.Count != 0 || !File.Exists(file) || store.Find(again.Id)?.IsDeleted != true) return "delete";
            store.DeletePermanently(again.Id);
            return store.Find(again.Id) == null && !File.Exists(file) ? null : "delete permanently";
        });

        Check("chat store: bounded (200 chats, 400 messages, long messages cut)", () =>
        {
            var store = ChatStore.Shared;
            store.DeleteAll(keepPinned: false);
            var one = new List<ChatMessage> { new("user", "q"), new("assistant", "a") };
            var pinned = store.Save(new SavedChat { Pinned = true, Updated = 1 }, one);
            var first = store.Save(new SavedChat(), new List<ChatMessage> { new("user", "the oldest unpinned"), new("assistant", "a") });
            for (int i = 0; i < ChatStore.MaxChats; i++) store.Save(new SavedChat(), one);
            if (store.Count != ChatStore.MaxChats) return $"{store.Count} chats";
            if (store.Find(pinned.Id) == null) return "the pinned chat was pruned";
            if (store.Find(first.Id) != null || File.Exists(ChatStore.FileFor(first.Id))) return "the oldest unpinned chat stayed";
            int files = Directory.GetFiles(ChatStore.Folder, "*.json").Length;
            if (files != ChatStore.MaxChats + 1) return $"{files} files";
            if (store.List()[0].Id != pinned.Id) return "pinned isn't first";
            var many = Enumerable.Range(0, ChatStore.MaxMessages + 50).Select(i => new ChatMessage(i % 2 == 0 ? "user" : "assistant", i == ChatStore.MaxMessages + 49 ? new string('x', ChatStore.MaxMessageLength + 10) : "m" + i)).ToList();
            var big = store.Save(new SavedChat(), many);
            var back = store.Load(big.Id)!;
            if (back.Messages.Count != ChatStore.MaxMessages || back.Messages[0].Content != "m50" || back.Messages[^1].Content.Length != ChatStore.MaxMessageLength) return $"messages {back.Messages.Count} {back.Messages[0].Content}";
            if (store.DeleteAll(keepPinned: true) != ChatStore.MaxChats - 1 || store.Count != 1) return "delete all unpinned";
            store.DeleteAll(keepPinned: false);
            return Directory.GetFiles(ChatStore.Folder, "*.json").Length == 1 ? null : "files left behind";
        });

        Check("ai: code blocks, model references, picker choices", () =>
        {
            var blocks = AiChat.CodeBlocks("Run:\n```powershell\nGet-Date\n```\nthen\n```\nline 1\nline 2\n```\ndone");
            if (blocks.Count != 2 || blocks[0].Language != "powershell" || blocks[0].Text != "Get-Date" || blocks[1].Language != "" || blocks[1].Text != "line 1\nline 2") return "blocks";
            var segments = AiChat.Segments("a\n```js\nx()");
            if (segments.Count != 2 || segments[0].IsCode || !segments[1].IsCode || segments[1].Text != "x()" || segments[1].Language != "js") return "a block still streaming";
            if (AiChat.CodeBlocks("no `code` here").Count != 0 || AiChat.CodeBlocks("```\n```").Count != 0) return "no blocks";
            var s = new SettingsData
            {
                AiProvider = "openai", AiModel = "gpt-main", AiModels = new() { "gpt-big", "GPT-MAIN", " ", "gpt-big" },
                ExtraProviders = new() { new AiProviderConfig { Name = "Work", Provider = "anthropic", Models = new() { "claude-x", "claude-y" } }, new AiProviderConfig { Name = "", Models = new() { "nameless" } } },
            };
            var (work, model) = AiModels.Parse("claude-x@work", s);
            if (work?.Name != "Work" || model != "claude-x") return "parse";
            if (AiModels.Parse("user@host-model", s) != (null, "user@host-model") || AiModels.Parse("", s) != (null, "")) return "an @ that names no provider";
            var choices = string.Join(" | ", AiModels.Choices(s).Select(c => $"{c.Reference}={c.Model}/{c.Provider}"));
            if (choices != "=gpt-main/OpenAI-compatible | gpt-big=gpt-big/OpenAI-compatible | claude-x@Work=claude-x/Work | claude-y@Work=claude-y/Work") return choices;
            if (AiModels.Describe("claude-y@Work", s) != "claude-y · Work" || AiModels.Describe("", s) != "gpt-main" || AiModels.Describe("o3", s) != "o3") return "describe";
            if (string.Join("|", AiModels.Split("a, b\nc,,a")) != "a|b|c") return "split";
            // Settings shapes: the new keys, and nothing secret in them.
            var json = JsonSerializer.SerializeToNode(s, Settings.Json)!.AsObject();
            if (string.Join(",", json["aiProviders"]![0]!.AsObject().Select(p => p.Key)) != "id,name,provider,baseURL,models") return "aiProviders keys";
            foreach (var key in new[] { "aiModels", "aiChatHistory", "translatorLanguages" }) if (!json.ContainsKey(key)) return "missing " + key;
            if (!new SettingsData().AiChatHistory || new AiCommand().Model != "" || new McpServerConfig().Url != "") return "defaults";
            if (!s.ExtraProviders[0].KeyName.StartsWith("ai-api-key-", StringComparison.Ordinal) || s.ExtraProviders[0].KeyName == AiChat.KeyName) return "key name";
            return null;
        });

        Check("ai: a managed policy still wins (other providers, the key check, the picker, remote MCP)", () =>
        {
            var before = ManagedOverlay.Current;
            var settings = Settings.Data.Clone();
            try
            {
                var next = Settings.Data.Clone();
                next.AiProvider = "openai";
                next.AiBaseUrl = "http://127.0.0.1:9/v1";
                next.AiModels = new() { "other" };
                next.ExtraProviders = new() { new AiProviderConfig { Name = "Mine", Provider = "anthropic", BaseUrl = "http://127.0.0.1:9", Models = new() { "claude-mine" } } };
                Settings.Update(next);
                if (AiModels.Choices(Settings.Data).Count != 3) return "choices without a policy";
                // Only some providers allowed: a model of another provider is refused before any request.
                ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["AIAllowedProviders"] = "ollama,openai" }));
                var blocked = PumpResult(AiChat.Check("claude-mine@Mine"));
                if (blocked.Ok || !blocked.Message.Contains("doesn't allow Anthropic", StringComparison.Ordinal)) return "blocked provider: " + blocked.Message;
                if (AiModels.Choices(Settings.Data).Any(c => c.Provider == "Mine")) return "a blocked provider is in the picker";
                var chat = new AiChat { Model = "claude-mine@Mine" };
                chat.Send("hello", () => { });
                if (!chat.LastAnswer.StartsWith("⚠ Your organization doesn't allow Anthropic", StringComparison.Ordinal)) return "chat: " + chat.LastAnswer;
                // A pinned endpoint and model: the picker has the one row, and another provider's model goes to the pinned endpoint.
                ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["AIBaseURL"] = "http://127.0.0.1:9/corp", ["AIModel"] = "corp-model" }));
                var only = AiModels.Choices(Settings.Data);
                if (only.Count != 1) return "picker under a pinned model: " + only.Count;
                var (url, model) = AiChat.TestEndpoint("claude-mine@Mine");
                if (url != "http://127.0.0.1:9/corp" || model != "corp-model") return $"endpoint {url} {model}";
                // MCP: off, or a remote server whose URL isn't on the allow-list, never connects.
                var remote = new McpServerConfig { Name = "remote", Url = "http://127.0.0.1:9/mcp" };
                ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["AllowedMCPServers"] = new[] { "https://mcp.example.com/*", "npx -y @example-corp/tools" } }));
                Pump(McpHub.Shared.ToolsAsync(remote), TimeSpan.FromSeconds(10));
                if (McpHub.Shared.Status(remote).Error?.Contains("doesn't allow the MCP server “remote” (http://127.0.0.1:9/mcp)", StringComparison.Ordinal) != true) return "allow-list: " + McpHub.Shared.Status(remote).Error;
                if (ManagedPolicy.Current.McpBlockReason("ok", new McpServerConfig { Url = " https://mcp.example.com/v1 " }.CommandLine) != null) return "an allowed URL was blocked";
                if (new McpServerConfig { Command = "npx", Args = new() { "-y", "@example-corp/tools" } }.CommandLine != "npx -y @example-corp/tools") return "command line";
                ManagedOverlay.Current = new ManagedOverlay(new ManagedPolicy(new Dictionary<string, object> { ["MCPEnabled"] = false }));
                Pump(McpHub.Shared.ToolsAsync(remote), TimeSpan.FromSeconds(10));
                return McpHub.Shared.Status(remote).Error == "MCP servers are turned off by your organization." ? null : "mcp off: " + McpHub.Shared.Status(remote).Error;
            }
            finally
            {
                ManagedOverlay.Current = before;
                Settings.Update(settings);
                McpHub.Shared.StopAll();
            }
        });

        Check("settings window: models, other providers, chat history, a remote MCP server", () =>
        {
            var before = Settings.Data.Clone();
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.ExtraProviders = new() { new AiProviderConfig { Name = "Local", Provider = "ollama", Models = new() { "llama3.2" } } };
            next.McpServers = new() { new McpServerConfig { Name = "docs", Url = "https://mcp.example.com/mcp", Enabled = false } };
            Settings.Update(next);
            ChatStore.Shared.Unload();
            var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            try
            {
                var headers = w.AllCards().Where(c => c.Page.Id == "Ai").Select(c => c.Card.Header).ToList();
                foreach (var want in new[] { "Check the connection", "More models", "Other providers", "Keep chat history", "AI Commands", "MCP servers" })
                    if (!headers.Contains(want)) return $"no “{want}” card in {string.Join(", ", headers)}";
                foreach (var (query, header) in new[] { ("check connection", "Check the connection"), ("chat history", "Keep chat history"), ("other providers", "Other providers"), ("remote", "MCP servers"), ("mcp", "MCP servers"), ("agent", "Agents") })
                {
                    var top = w.Search(query).FirstOrDefault();
                    if (top?.Header != header) return $"search \"{query}\" → {top?.Header ?? "nothing"}";
                }
                return ChatStore.Shared.IsLoaded ? "opening Settings read the chat index" : null;
            }
            finally
            {
                w.Close();
                Settings.Update(before);
            }
        });

        Check("mcp: server-sent events parser", () =>
        {
            var seen = new List<string>();
            var text = ": keep-alive\r\nevent: endpoint\r\ndata: /messages?s=1\r\n\r\ndata: {\"a\":\r\ndata: 1}\r\n\r\nid: 7\r\nevent: message\r\ndata:no space\r\n\r\ndata: last";
            Pump(McpHttp.ReadEvents(new MemoryStream(Encoding.UTF8.GetBytes(text)), (kind, data) => { seen.Add($"{kind}={data}"); return true; }, CancellationToken.None), TimeSpan.FromSeconds(5));
            if (string.Join(" ; ", seen) != "endpoint=/messages?s=1 ; message={\"a\":\n1} ; message=no space ; message=last") return string.Join(" ; ", seen);
            seen.Clear();
            Pump(McpHttp.ReadEvents(new MemoryStream(Encoding.UTF8.GetBytes("data: 1\n\ndata: 2\n\ndata: 3\n\n")), (_, data) => { seen.Add(data); return data != "2"; }, CancellationToken.None), TimeSpan.FromSeconds(5));
            return string.Join(",", seen) == "1,2" ? null : "stop after the reply: " + string.Join(",", seen);
        });

        Check("mcp: remote servers against the mock (streamable HTTP, SSE replies, HTTP+SSE fallback, headers, tool loop)", () => RemoteMcpAgainstMock());

        McpOAuthChecks(Check); // SelfTestChecks.McpOAuth.cs: OAuth sign-in for remote servers

        Check("ai: saved chats, regenerate, code blocks, model picker, key check, AI commands, translator (against the mock)", () => ChatsAgainstMock(palette));

        ChatDepthChecks(Check, palette); // SelfTestChecks.ChatDepth.cs: edit, branch, find, archive, Recently Deleted, tuning, feature models
    }

    private static T PumpResult<T>(Task<T> task, int seconds = 40)
    {
        if (!Pump(task, TimeSpan.FromSeconds(seconds))) throw new TimeoutException("timed out");
        return task.Result;
    }

    /// <summary>Starts a fixture that prints its port; null (with a note) when Python or the fixture is missing.</summary>
    private static (Process Process, int Port)? StartMock(string fixture)
    {
        var python = Python();
        var script = Fixture(fixture);
        if (python == null || script == null)
        {
            Notes[fixture] = $"skipped: python {python ?? "not found"}, fixture {script ?? "not found"}";
            return null;
        }
        var mock = Process.Start(new ProcessStartInfo(python, $"-u \"{script}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        mock.ErrorDataReceived += (_, _) => { };
        mock.BeginErrorReadLine();
        var line = mock.StandardOutput.ReadLineAsync();
        if (line.Wait(TimeSpan.FromSeconds(15)) && int.TryParse(line.Result, out int port)) return (mock, port);
        StopMock(mock);
        throw new InvalidOperationException($"{fixture} didn't start");
    }

    private static void StopMock(Process mock)
    {
        try { mock.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        mock.Dispose();
    }

    private static string? RemoteMcpAgainstMock()
    {
        if (StartMock("mcp_http_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var ai = StartMock("ai_tools_mock.py");
        var before = Settings.Data.Clone();
        var hub = McpHub.Shared;
        var configs = new List<McpServerConfig>();
        var timeout = TimeSpan.FromSeconds(40);
        McpServerConfig Server(string name, string path)
        {
            var c = new McpServerConfig { Name = name, Url = $"http://127.0.0.1:{port}{path}" };
            configs.Add(c);
            return c;
        }
        string Call(McpServerConfig c, string tool, JsonObject args)
        {
            var found = hub.Status(c).Tools.FirstOrDefault(t => t.Name == tool);
            if (found == null) return "no tool " + tool;
            try { return PumpResult(hub.CallAsync(found, args)).Text; }
            catch (AggregateException e) { return "failed: " + e.InnerException?.Message; }
        }
        try
        {
            // Streamable HTTP. Without the header the server wants: its 401, shown as it is.
            var http = Server("remote", "/mcp");
            if (!http.IsRemote || !McpHub.Runnable(new SettingsData { McpServers = new() { http } }).Contains(http)) return "a server with only a URL isn't runnable";
            if (!Pump(hub.ToolsAsync(http), timeout)) return "connect timed out";
            var refused = hub.Status(http);
            if (refused.Running || refused.Error?.Contains("HTTP 401", StringComparison.Ordinal) != true || !refused.Error.Contains("missing X-BP-Test header", StringComparison.Ordinal)) return "no header: " + refused.Error;
            // Headers: in secrets.dat, never in settings.json; sent with every request, with the session and the agreed version.
            http.SetHeaders(new Dictionary<string, string> { ["X-BP-Test"] = "yes", ["Authorization"] = "Bearer t0k-remote" });
            if (JsonSerializer.Serialize(http, Settings.Json).Contains("t0k-remote", StringComparison.Ordinal) || !SecretStore.Has(http.HeadersKey)) return "headers aren't in secrets.dat only";
            if (string.Join(",", JsonSerializer.SerializeToNode(http, Settings.Json)!.AsObject().Select(p => p.Key)) != "id,name,command,args,enabled,url") return "mcpServers keys";
            hub.Stop(http.Id);
            if (!Pump(hub.ToolsAsync(http), timeout)) return "connect timed out";
            var status = hub.Status(http);
            if (!status.Running || string.Join(",", status.Tools.Select(t => t.Name)) != "add,whoami" || hub.Transport(http) != "streamable HTTP") return $"http: {status.Error} {hub.Transport(http)}";
            if (Call(http, "add", new JsonObject { ["a"] = 2, ["b"] = 3 }) != "5") return "add over http";
            var who = Call(http, "whoami", new JsonObject());
            if (who != "http session=bp-session-1 version=2025-06-18 auth=Bearer t0k-remote") return "whoami: " + who;

            // The same server answering each POST with an SSE stream (a notification, then the reply).
            var streamed = Server("streamed", "/mcp?sse=1");
            streamed.SetHeaders(new Dictionary<string, string> { ["X-BP-Test"] = "yes" });
            if (!Pump(hub.ToolsAsync(streamed), timeout) || !hub.Status(streamed).Running) return "sse replies: " + hub.Status(streamed).Error;
            if (Call(streamed, "add", new JsonObject { ["a"] = 20, ["b"] = 22 }) != "42") return "add over an SSE reply";

            // The older HTTP+SSE transport: the POST is refused (405), the GET stream names the endpoint, replies come on the stream.
            var legacy = Server("legacy", "/sse");
            legacy.SetHeaders(new Dictionary<string, string> { ["Authorization"] = "Bearer legacy-key" });
            if (!Pump(hub.ToolsAsync(legacy), timeout) || !hub.Status(legacy).Running) return "http+sse: " + hub.Status(legacy).Error;
            if (hub.Transport(legacy) != "HTTP+SSE" || hub.Status(legacy).Tools.Count != 2) return "http+sse transport " + hub.Transport(legacy);
            if (Call(legacy, "add", new JsonObject { ["a"] = 1, ["b"] = 2 }) != "3") return "add over http+sse";
            var legacyWho = Call(legacy, "whoami", new JsonObject());
            if (!legacyWho.StartsWith("sse stream ", StringComparison.Ordinal) || !legacyWho.EndsWith("auth=Bearer legacy-key", StringComparison.Ordinal)) return "http+sse whoami: " + legacyWho;

            // Not MCP at all, and not a web address.
            var nothing = Server("nothing", "/elsewhere");
            Pump(hub.ToolsAsync(nothing), timeout);
            if (hub.Status(nothing).Running || hub.Status(nothing).Error?.Contains("no MCP endpoint", StringComparison.Ordinal) != true) return "not mcp: " + hub.Status(nothing).Error;
            var bad = new McpServerConfig { Name = "bad", Url = "ftp://example.com/mcp" };
            Pump(hub.ToolsAsync(bad), timeout);
            if (hub.Status(bad).Error?.Contains("isn't an http or https address", StringComparison.Ordinal) != true) return "bad url: " + hub.Status(bad).Error;

            // Ask AI's tool loop with a remote server (the AI mock asks for mock__add).
            if (ai is { } aiMock)
            {
                var named = Server("mock", "/mcp");
                named.SetHeaders(new Dictionary<string, string> { ["X-BP-Test"] = "yes" });
                var next = Settings.Data.Clone();
                next.AiProvider = "openai";
                next.AiBaseUrl = $"http://127.0.0.1:{aiMock.Port}/v1";
                next.AiModel = "mock";
                next.McpServers = new() { named };
                next.McpConfirm = false;
                next.SkillFolders = new();
                next.AiMemory = false;
                next.AiProfile = "";
                Settings.Update(next);
                var chat = new AiChat();
                if (!Pump(chat.Send("What is 2 + 3?", () => { }), TimeSpan.FromSeconds(60))) return "tool loop timed out";
                if (!chat.LastAnswer.Contains("🔧 mock · add ✓", StringComparison.Ordinal) || !chat.LastAnswer.Contains("The sum is 5", StringComparison.Ordinal)) return "tool loop: " + chat.LastAnswer;
            }
            Notes["remoteMcp"] = $"streamable HTTP (JSON and SSE replies) and HTTP+SSE; {who}";
            return null;
        }
        finally
        {
            hub.StopAll();
            foreach (var c in configs) c.SetHeaders(new Dictionary<string, string>());
            Settings.Update(before);
            StopMock(mock);
            if (ai is { } a) StopMock(a.Process);
        }
    }

    private static string? ChatsAgainstMock(PaletteWindow palette)
    {
        if (StartMock("ai_tools_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var before = Settings.Data.Clone();
        var store = ChatStore.Shared;
        var chat = palette.TestChat;
        var locked = new AiProviderConfig { Name = "Locked", Provider = "openai", BaseUrl = $"http://127.0.0.1:{port}/v1", Models = new() { "locked-model" } };
        var timeout = TimeSpan.FromSeconds(40);
        bool Answered() => PumpUntil(() => !chat.IsStreaming && chat.LastAnswer.Length > 0, timeout);
        string Rows() => string.Join(" ; ", palette.TestAiRows());
        try
        {
            store.DeleteAll(keepPinned: false);
            var next = Settings.Data.Clone();
            next.AiProvider = "openai";
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            next.AiModel = "mock";
            next.AiModels = new() { "mock-large" };
            next.ExtraProviders = new() { new AiProviderConfig { Name = "Second", Provider = "openai", BaseUrl = $"http://127.0.0.1:{port}/v1", Models = new() { "second-model" } }, locked };
            next.McpServers = new();
            next.SkillFolders = new();
            next.AiMemory = false;
            next.AiProfile = "";
            next.AiChatHistory = true;
            next.EscapeCloses = false;
            next.Agents = new();
            next.TranslatorLanguages = new() { "fr", "es" };
            Settings.Update(next);
            SecretStore.Set(locked.KeyName, "bp-bad-key");
            palette.TestLeaveAi();

            // ---- 5.3: an answer saves the chat; Regenerate replaces the answer; code blocks are numbered ----
            palette.TestSend("first question\nwith a second line");
            if (!Answered()) return "the first answer timed out";
            if (!chat.LastAnswer.StartsWith("Reply ", StringComparison.Ordinal) || !chat.LastAnswer.EndsWith("to first question\nwith a second line with mock", StringComparison.Ordinal)) return "answer: " + chat.LastAnswer;
            if (chat.Saved is not { Title: "first question" } saved || store.Count != 1) return $"not saved: {chat.Saved?.Title}, {store.Count} chats";
            var firstAnswer = chat.LastAnswer;
            if (!palette.TestAiActions().Contains("Regenerate Answer [Ctrl+R]")) return "no Regenerate: " + string.Join(", ", palette.TestAiActions());
            if (!palette.TestKey(Key.R, ModifierKeys.Control) || !PumpUntil(() => !chat.IsStreaming && chat.LastAnswer.Length > 0 && chat.LastAnswer != firstAnswer, timeout)) return "regenerate timed out";
            if (chat.Messages.Count != 2 || chat.Messages[0].Content != "first question\nwith a second line" || store.Count != 1 || chat.Saved?.Id != saved.Id) return $"regenerate: {chat.Messages.Count} messages, {store.Count} chats";
            if (store.Load(saved.Id)!.Messages[1].Content != chat.LastAnswer) return "the regenerated answer wasn't saved";
            palette.TestSend("show me the code");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 4 && chat.LastAnswer.Length > 0, timeout)) return "the code answer timed out";
            var actions = palette.TestAiActions();
            foreach (var want in new[] { "Send [↵]", "Copy Code… [Ctrl+Shift+C]", "Copy Code Block 1 · python", "Copy Code Block 2", "Chat History [Ctrl+H]", "Change Model… (mock) [Ctrl+M]", "Rename Chat…", "Pin Chat", "Delete Chat", "Save Question as AI Command…" })
                if (!actions.Contains(want)) return $"no “{want}” in {string.Join(", ", actions)}";
            if (actions.IndexOf("Copy Answer [Ctrl+↵]") != 1 || actions.IndexOf("Paste Answer [Shift+↵]") != 2) return "↵ order changed";
            var text = palette.TestChatText();
            if (!text.Contains("code 1 · python", StringComparison.Ordinal) || !text.Contains("print('bp')", StringComparison.Ordinal) || !text.Contains("code 2", StringComparison.Ordinal) || text.Contains("```", StringComparison.Ordinal)) return "code render: " + text;

            // ---- 5.6: the model picker (Ctrl+M), a model of another provider, what was typed comes back ----
            palette.TestType("a draft question");
            if (!palette.TestKey(Key.M, ModifierKeys.Control) || palette.TestAiView != "Models") return "Ctrl+M: " + palette.TestAiView;
            if (Rows() != "mock | Default · OpenAI-compatible | Current ; mock-large | OpenAI-compatible |  ; second-model | Second |  ; locked-model | Locked | ") return "models: " + Rows();
            palette.TestType("second");
            if (Rows() != "second-model | Second |  ; Another model> Use “second” | OpenAI-compatible | ") return "filtered models: " + Rows();
            palette.TestSelect(0);
            if (!palette.TestKey(Key.Enter, ModifierKeys.None) || palette.TestAiView != "Chat" || chat.Model != "second-model@Second") return $"pick: {palette.TestAiView} {chat.Model}";
            if (palette.TestQueryText != "a draft question" || palette.TestFooter != "AI · second-model · Second") return $"after the pick: “{palette.TestQueryText}” {palette.TestFooter}";
            palette.TestSend("which model?");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 6 && chat.LastAnswer.Length > 0, timeout) || !chat.LastAnswer.EndsWith("with second-model", StringComparison.Ordinal)) return "other provider: " + chat.LastAnswer;
            if (store.Find(saved.Id)?.Model != "second-model@Second" || store.Find(saved.Id)?.Count != 6) return "the chat's model wasn't saved";
            // Esc in the picker goes back to the chat; a typed name is a model too.
            palette.TestKey(Key.M, ModifierKeys.Control);
            palette.TestKey(Key.Escape, ModifierKeys.None);
            if (palette.TestAiView != "Chat" || palette.TestMode != "ai" || chat.Model != "second-model@Second") return "Esc in the picker";
            palette.TestKey(Key.M, ModifierKeys.Control);
            palette.TestType("typed-model");
            palette.TestSelect(0);
            palette.TestKey(Key.Enter, ModifierKeys.None);
            if (chat.Model != "typed-model") return "typed model: " + chat.Model;

            // ---- 5.3: New Chat keeps the model; the list: search, pin, rename, open, delete ----
            palette.TestKey(Key.N, ModifierKeys.Control);
            if (chat.Messages.Count != 0 || chat.Saved != null || chat.Model != "typed-model") return "new chat";
            palette.TestSend("another topic");
            if (!Answered() || store.Count != 2 || !chat.LastAnswer.EndsWith("with typed-model", StringComparison.Ordinal)) return $"second chat: {store.Count} chats, {chat.LastAnswer}";
            var second = chat.Saved!.Id;
            if (!palette.TestKey(Key.H, ModifierKeys.Control) || palette.TestAiView != "History" || palette.TestModeChip != "AI Chats") return "Ctrl+H";
            var listed = palette.TestAiRows();
            if (listed.Count != 2 || !listed[0].StartsWith("Today> another topic | Reply ", StringComparison.Ordinal) || !listed[1].StartsWith("first question | Reply ", StringComparison.Ordinal) || palette.TestFooter != "2 chats") return "list: " + Rows();
            palette.TestType("first");
            if (palette.TestAiRows().Count != 1) return "search: " + Rows();
            palette.TestSelect(0);
            var listActions = string.Join(", ", palette.TestAiActions());
            if (listActions != "Open Chat [↵], Rename… [Ctrl+R], Pin [Ctrl+P], Archive [Ctrl+E], Delete [Ctrl+D], New Chat [Ctrl+N], Delete All Unpinned Chats [Ctrl+Shift+D], Show Archived and Recently Deleted") return "list actions: " + listActions;
            palette.TestKey(Key.P, ModifierKeys.Control);
            palette.TestType("");
            if (!palette.TestAiRows()[0].StartsWith("Pinned> first question", StringComparison.Ordinal) || !palette.TestAiRows()[1].StartsWith("Today> another topic", StringComparison.Ordinal)) return "pin: " + Rows();
            palette.TestSelect(0);
            palette.TestKey(Key.R, ModifierKeys.Control);
            if (palette.TestMode != "prompt" || palette.TestModeChip != "Chat name" || palette.TestQueryText != "first question") return $"rename prompt: {palette.TestMode} {palette.TestModeChip} “{palette.TestQueryText}”";
            if (!palette.TestAnswerPrompt("Renamed chat") || palette.TestAiView != "History" || !palette.TestAiRows()[0].StartsWith("Pinned> Renamed chat", StringComparison.Ordinal)) return "rename: " + Rows();
            // As after a restart: the list and the conversation come from disk.
            store.Unload();
            palette.TestType("renamed");
            palette.TestSelect(0);
            palette.TestKey(Key.Enter, ModifierKeys.None);
            if (palette.TestAiView != "Chat" || chat.Messages.Count != 6 || chat.Model != "second-model@Second" || chat.Saved?.Title != "Renamed chat" || chat.Messages[5].Role != "assistant") return $"open: {palette.TestAiView}, {chat.Messages.Count} messages, {chat.Model}";
            if (!palette.TestChatText().Contains("which model?", StringComparison.Ordinal)) return "the opened chat isn't drawn";
            palette.TestSend("and again?");
            if (!PumpUntil(() => !chat.IsStreaming && chat.Messages.Count == 8 && chat.LastAnswer.Length > 0, timeout) || store.Count != 2 || store.Find(saved.Id)?.Count != 8 || store.Find(saved.Id)?.Title != "Renamed chat") return "continuing a saved chat";
            // Esc in the list (opened from a chat) goes back to it; Ctrl+D deletes the selected chat.
            palette.TestKey(Key.H, ModifierKeys.Control);
            palette.TestKey(Key.Escape, ModifierKeys.None);
            if (palette.TestAiView != "Chat" || chat.Messages.Count != 8) return "Esc in the list";
            palette.TestKey(Key.H, ModifierKeys.Control);
            palette.TestType("another");
            palette.TestSelect(0);
            palette.TestKey(Key.D, ModifierKeys.Control);
            if (store.Count != 1 || store.Find(second)?.IsDeleted != true || !File.Exists(ChatStore.FileFor(second))) return "delete (to Recently Deleted)";
            // The root command, and history switched off: nothing new is written.
            if (palette.TestQuery("ai chats").FirstOrDefault()?.Action != "cmd:ai-chats") return "no AI Chats command";
            palette.TestLeaveAi();
            next = Settings.Data.Clone();
            next.AiChatHistory = false;
            Settings.Update(next);
            palette.TestSend("not kept");
            if (!Answered() || store.Count != 1 || chat.Saved != null) return "saved with history off";
            next = Settings.Data.Clone();
            next.AiChatHistory = true;
            Settings.Update(next);
            palette.TestLeaveAi();

            // ---- 5.6: the key check ----
            var ok = PumpResult(AiChat.Check());
            if (!ok.Ok || !ok.Message.StartsWith("Works: mock answered in ", StringComparison.Ordinal) || !ok.Message.EndsWith("(127.0.0.1).", StringComparison.Ordinal)) return "check: " + ok.Message;
            var badKey = PumpResult(AiChat.Check("locked-model@Locked"));
            if (badKey.Ok || !badKey.Message.Contains("HTTP 401", StringComparison.Ordinal) || !badKey.Message.Contains("Incorrect API key", StringComparison.Ordinal)) return "bad key: " + badKey.Message;
            if (!PumpResult(AiChat.Check("second-model@Second")).Message.StartsWith("Works: second-model", StringComparison.Ordinal)) return "check of another provider";
            next = Settings.Data.Clone();
            next.AiBaseUrl = "http://127.0.0.1:9/v1";
            Settings.Update(next);
            var down = PumpResult(AiChat.Check());
            if (down.Ok || down.Message.Length == 0) return "check of a dead endpoint";
            next = Settings.Data.Clone();
            next.AiBaseUrl = $"http://127.0.0.1:{port}/v1";
            Settings.Update(next);

            // ---- 5.12: an AI command with an {argument} and its own model; Create AI Command ----
            if (PaletteWindow.AiCommandNeedsSelection("Summarize {clipboard}") || !PaletteWindow.AiCommandNeedsSelection("Fix {selection} like {clipboard}") || !PaletteWindow.AiCommandNeedsSelection("Translate to {argument name=language}")) return "which prompts need a selection";
            var clip = Placeholders.Expand("Sum up {clipboard | trim} for {argument name=who}", new Placeholders.Context { Clipboard = _ => " copied text ", Arguments = new Dictionary<string, string> { ["who"] = "Sam" } }).Text;
            if (clip != "Sum up copied text for Sam") return "{clipboard} and {argument}: " + clip;
            var tone = new AiCommand { Name = "Tone", Prompt = "Rewrite in a {argument name=tone options=\"formal, casual\"} tone", Model = "second-model@Second" };
            Task? run = null;
            SelectionReader.TestStub = () => ("stub text", new List<string>());
            try
            {
                palette.TestRunAiCommand(tone, t => run = t);
                if (palette.TestMode != "prompt" || palette.TestModeChip != "Tone" || palette.TestRowCount != 2) return $"argument prompt: {palette.TestMode} {palette.TestModeChip} {palette.TestRowCount}";
                if (!palette.TestAnswerPrompt("casual") || run == null) return "the command didn't start";
                if (chat.Messages[0].Content != "Rewrite in a casual tone\n\n---\nstub text") return "prompt: " + chat.Messages[0].Content;
                if (!Pump(run, timeout) || !chat.LastAnswer.EndsWith("with second-model", StringComparison.Ordinal)) return "the command's model: " + chat.LastAnswer;
                if (palette.TestModeChip != "Tone" || !palette.TestAiActions().Contains("Replace Selection [Shift+↵]") || store.Count != 1) return "command chat";
                // No selection, a prompt that doesn't need one: the prompt alone.
                SelectionReader.TestStub = () => ("", new List<string>());
                run = null;
                palette.TestRunAiCommand(new AiCommand { Name = "Clip", Prompt = "Say {uuid | uppercase} about {clipboard offset=99}" }, t => run = t);
                if (run == null || chat.Messages[0].Content.Contains("---", StringComparison.Ordinal) || !chat.Messages[0].Content.StartsWith("Say ", StringComparison.Ordinal)) return "no selection: " + (run == null ? "didn't start" : chat.Messages[0].Content);
                Pump(run, timeout);
                run = null;
                palette.TestRunAiCommand(new AiCommand { Name = "Needs", Prompt = "Fix the text below" }, t => run = t);
                if (run != null) return "a command ran without the selection it needs";
            }
            finally { SelectionReader.TestStub = null; }
            palette.TestLeaveAi();
            if (palette.TestQuery("create ai command").FirstOrDefault()?.Action != "cmd:aicmd-create") return "no Create AI Command";
            int commands = Settings.Data.AiCommands.Count;
            palette.TestCreateAiCommand();
            if (palette.TestModeChip != "AI command name" || !palette.TestAnswerPrompt("Haiku") || palette.TestMode != "prompt" || !palette.TestAnswerPrompt("Rewrite the text below as a haiku")) return "create prompts";
            var made = Settings.Data.AiCommands.Last();
            if (Settings.Data.AiCommands.Count != commands + 1 || made.Name != "Haiku" || made.Prompt != "Rewrite the text below as a haiku" || made.Model != "") return "created: " + made.Name;
            var index = new Core.CoreIndex();
            AiCatalog.Add(index, Settings.Data);
            index.FinishLoading();
            if (index.Query("haiku", 3).FirstOrDefault()?.Action != made.Action) return "the new command isn't a root command";

            // ---- 5.18: the Translator view ----
            var french = Translator.LanguageName("fr");
            if (palette.TestQuery("translate").All(h => h.Action != "cmd:translate")) return "no Translate command";
            palette.TestOpenTranslator("");
            if (palette.TestAiView != "Translate" || palette.TestModeChip != "Translate" || palette.TestPlaceholder != $"Text to translate into {french}…" || palette.TestTranslateTarget != "fr") return $"translator: {palette.TestAiView} {palette.TestPlaceholder}";
            if (palette.TestAiActions()[0] != "Translate Clipboard [↵]" || !palette.TestChatText().Contains("Type or paste text", StringComparison.Ordinal)) return "empty translator: " + string.Join(", ", palette.TestAiActions());
            palette.TestType("good night");
            if (palette.TestAiActions()[0] != "Translate [↵]") return "before translating: " + palette.TestAiActions()[0];
            palette.TestTranslateNow();
            if (palette.TestFooter != $"Translate · {french} · translating…") return "footer: " + palette.TestFooter;
            if (!PumpUntil(() => palette.TestChatText().Contains("Bonjour (mock)", StringComparison.Ordinal), timeout)) return "translation timed out: " + palette.TestChatText();
            var translated = palette.TestAiActions();
            if (translated[0] != "Copy Translation [↵]" || !translated[1].EndsWith("[Ctrl+↵]", StringComparison.Ordinal) || !translated[1].StartsWith("Paste", StringComparison.Ordinal)
                || !translated.Contains($"Change Language… ({french}) [Ctrl+L]") || !translated.Contains("Next Language [Tab]")) return "translated actions: " + string.Join(", ", translated);
            if (!palette.TestChatText().Contains("Originalgood night", StringComparison.Ordinal) || palette.TestFooter != $"Translate · {french}") return "translator text: " + palette.TestChatText();
            // Typing again: the old translation isn't offered for the new text.
            palette.TestType("good night all");
            if (palette.TestAiActions()[0] != "Translate [↵]") return "a stale translation is offered";
            palette.TestType("good night");
            // Tab: the next language; Ctrl+L: every language, the picked one remembered first.
            palette.TestKey(Key.Tab, ModifierKeys.None);
            if (palette.TestTranslateTarget != "es" || !PumpUntil(() => palette.TestChatText().Contains("Hola (mock)", StringComparison.Ordinal), timeout)) return "Tab: " + palette.TestTranslateTarget;
            if (!palette.TestKey(Key.L, ModifierKeys.Control) || palette.TestAiView != "Languages") return "Ctrl+L";
            var languages = palette.TestAiRows();
            if (languages.Count < 50 || !languages[0].StartsWith("Your languages> ", StringComparison.Ordinal) || !languages[1].EndsWith("| es | Current", StringComparison.Ordinal) || !languages[2].StartsWith("All languages> ", StringComparison.Ordinal)) return "languages: " + string.Join(" ; ", languages.Take(3));
            palette.TestType(Translator.LanguageName("de"));
            palette.TestSelect(0);
            if (!palette.TestAiRows()[0].EndsWith("| de | ", StringComparison.Ordinal)) return "language search: " + Rows();
            palette.TestKey(Key.Enter, ModifierKeys.None);
            if (palette.TestAiView != "Translate" || palette.TestTranslateTarget != "de" || palette.TestQueryText != "good night" || string.Join(",", Settings.Data.TranslatorLanguages) != "de,fr,es") return $"picked: {palette.TestAiView} {palette.TestTranslateTarget} “{palette.TestQueryText}” {string.Join(",", Settings.Data.TranslatorLanguages)}";
            // Esc in the language list goes back to the translator; Esc there leaves it.
            palette.TestKey(Key.L, ModifierKeys.Control);
            palette.TestKey(Key.Escape, ModifierKeys.None);
            if (palette.TestAiView != "Translate" || palette.TestQueryText != "good night") return "Esc in the language list";
            // Opened on a text (Translate Selection): translated at once, not in the field.
            palette.TestLeaveAi();
            next = Settings.Data.Clone();
            next.TranslatorLanguages = new() { "fr" };
            Settings.Update(next);
            palette.TestOpenTranslator("good night");
            if (palette.TestQueryText != "" || !palette.TestChatText().Contains("Bonjour (mock)", StringComparison.Ordinal) || palette.TestAiActions()[0] != "Copy Translation [↵]") return "translate a given text: " + palette.TestChatText();
            if (store.Count != 1) return "the translator saved a chat";
            // The chat that was open is still there after the translator.
            Notes["aiChats"] = $"{store.Count} chat kept, {ok.Message}";
            return null;
        }
        finally
        {
            SelectionReader.TestStub = null;
            palette.TestLeaveAi();
            SecretStore.Set(locked.KeyName, null);
            store.DeleteAll(keepPinned: false);
            Settings.Update(before);
            StopMock(mock);
        }
    }
}
