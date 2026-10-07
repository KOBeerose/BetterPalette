// `BetterPalette --ai-test <out.json>` (part of the self-test; scripts/test.sh runs it): the AI features ported from
// the Windows build (ROADMAP 5.3, 5.6, 5.7, 5.12, 5.18), checked as the Windows self-test checks them
// (windows/BetterPalette.Windows/SelfTestChecks.Chats.cs and SelfTestChecks.McpOAuth.cs): the chat store (lazy,
// bounded, owner-only, Windows' file shapes), the chat list, Regenerate and code blocks, the model picker and other
// providers, the key check, AI commands with arguments and their own model, Create AI Command, the Translator view,
// remote MCP servers over streamable HTTP and HTTP+SSE with headers, and OAuth sign-in end to end.
// The only requests go to the mocks in scripts/fixtures on 127.0.0.1 (BP_AI_TEST_AI: ai_tools_mock.py's /v1,
// BP_AI_TEST_MCP: mcp_http_mock.py, BP_AI_TEST_OAUTH: mcp_oauth_mock.py) or to 127.0.0.1:9, which refuses at once.
// The palette never shows, nothing is copied or pasted, no browser opens, the selection is a stub. Each check's
// result is "ok" or what went wrong.

import AppKit
import Carbon.HIToolbox

enum AITest {
    /// What the checks found besides pass or fail (timings, what the mocks saw).
    private static var notes: [String: String] = [:]

    static func runIfRequested(_ delegate: AppDelegate) -> Bool {
        guard let i = CommandLine.arguments.firstIndex(of: "--ai-test") else { return false }
        let out = CommandLine.arguments.indices.contains(i + 1) ? CommandLine.arguments[i + 1] : "/dev/stdout"
        let loadedAtStart = ChatStore.shared.isLoaded
        Task { @MainActor in
            var checks: [String: String] = [:]
            notes = [:]
            func check(_ name: String, _ body: () async -> String?) async {
                let started = Date()
                let problem = await body()
                checks[name] = problem ?? "ok"
                notes[name + " (s)"] = String(format: "%.1f", Date().timeIntervalSince(started))
            }
            let env = ProcessInfo.processInfo.environment
            let p = delegate.palette
            await check("chat store: lazy, Windows' shapes, owner-only files, rename, pin, rebuilt index") { chatStore(loadedAtStart) }
            await check("chat store: bounded (200 chats, 400 messages, long messages cut)") { chatStoreBounds() }
            await check("ai: code blocks, model references, picker choices, settings shapes") { modelsAndShapes(env["BP_AI_TEST_FIXTURE"]) }
            await check("ai: a managed policy still wins (other providers, the picker, Apple, remote MCP)") { policyWins() }
            await check("mcp: server-sent events parser") { sseParser() }
            await check("mcp oauth: challenges, discovery URLs, canonical resource, https only") { oauthUnits() }
            if let mcp = env["BP_AI_TEST_MCP"] {
                await check("mcp: remote servers against the mock (streamable HTTP, SSE replies, HTTP+SSE fallback, headers, tool loop)") { await remoteMCP(mcp, ai: env["BP_AI_TEST_AI"]) }
            }
            if let oauth = env["BP_AI_TEST_OAUTH"] {
                await check("mcp oauth: sign-in against the mock (metadata, registration, PKCE, resource, forged redirects, refresh, sign-out, loopback, own client, policy)") { await oauthFlow(oauth) }
            }
            if let ai = env["BP_AI_TEST_AI"] {
                await check("ai: saved chats, regenerate, code blocks, model picker, key check, AI commands, translator (against the mock)") { await palette(p, ai) }
            }
            let report: [String: Any] = ["checks": checks, "notes": notes]
            if let data = try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys]) { FileManager.default.createFile(atPath: out, contents: data) }
            MCPHub.shared.stopAll()
            NSApp.terminate(nil)
        }
        return true
    }

    // MARK: Helpers

    @MainActor
    private static func until(_ seconds: Double = 40, _ done: () -> Bool) async -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end {
            if done() { return true }
            try? await Task.sleep(nanoseconds: 30_000_000)
        }
        return done()
    }

    private static func mode(_ path: String) -> Int { ((try? FileManager.default.attributesOfItem(atPath: path)[.posixPermissions]) as? NSNumber)?.intValue ?? -1 }

    private static func pngData() -> Data { ImageText.png(CGImage.testPattern) ?? Data([0x89, 0x50]) }

    // MARK: 5.3 the chat store

    private static func chatStore(_ loadedAtStart: Bool) -> String? {
        if loadedAtStart { return "the chat index was read at launch" }
        let store = ChatStore.shared
        store.deleteAll(keepPinned: false)
        let messages = [ChatMessage(role: "user", content: "  What is BP?\nSecond line", images: [pngData()]), ChatMessage(role: "assistant", content: "A launcher.\nWith **chats**.")]
        var draft = SavedChat()
        draft.model = "gpt@Work"
        draft.agentName = "Editor"
        let saved = store.save(draft, messages: messages)
        if saved.title != "What is BP?" || saved.preview != "A launcher. With **chats**." || saved.count != 2 { return "entry \(saved.title) | \(saved.preview) | \(saved.count)" }
        let file = ChatStore.file(for: saved.id), index = ChatStore.folder.appendingPathComponent("index.json")
        guard FileManager.default.fileExists(atPath: file.path), FileManager.default.fileExists(atPath: index.path) else { return "files" }
        if file.deletingPathExtension().lastPathComponent != saved.id.uuidString.uppercased() { return "file name " + file.lastPathComponent }
        guard let raw = try? Data(contentsOf: file), let json = try? JSONSerialization.jsonObject(with: raw) as? [String: Any],
              let chat = json["chat"] as? [String: Any], let msgs = json["messages"] as? [[String: Any]] else { return "json" }
        let keys = Set(chat.keys), want: Set = ["id", "title", "renamed", "pinned", "created", "updated", "model", "agent", "agentName", "preview", "count"]
        if keys != want { return "keys \(keys.sorted())" }
        if ((chat["updated"] as? Double) ?? 0) < 8e8 || (msgs.first?["images"] as? Int) != 1 || String(decoding: raw, as: UTF8.self).contains("iVBOR") { return "dates or images" }
        if Set(msgs.first?.keys.map { $0 } ?? []) != ["role", "content", "images"] { return "message keys" }
        for path in [file.path, index.path] where mode(path) != 0o600 { return "\(path) is \(String(mode(path), radix: 8)), not 600" }
        if mode(ChatStore.folder.path) != 0o700 { return "the folder is \(String(mode(ChatStore.folder.path), radix: 8))" }
        // As after a restart: nothing in memory, the list from index.json, the messages from the chat's file.
        store.unload()
        if store.isLoaded { return "unload" }
        guard let again = store.list().first, store.count == 1, let loaded = store.load(again.id) else { return "reload" }
        if again.model != "gpt@Work" || loaded.messages.count != 2 || loaded.messages[0].content != "  What is BP?\nSecond line" || loaded.messages[0].images != 1 { return "reload content" }
        store.rename(again.id, " My chat ")
        store.setPinned(again.id, true)
        guard let edited = store.find(again.id) else { return "find" }
        if edited.title != "My chat" || !edited.renamed || !edited.pinned || store.load(again.id)?.chat.title != "My chat" { return "rename/pin" }
        // A later answer keeps the hand-made title; an emptied one goes back to the first question.
        if store.save(edited, messages: messages).title != "My chat" { return "a save renamed it" }
        store.rename(again.id, "")
        if store.find(again.id)?.title != "What is BP?" || store.find(again.id)?.renamed != false { return "empty rename" }
        // A lost or broken index is rebuilt from the chats' own files.
        try? Data("{ not json".utf8).write(to: index)
        store.unload()
        guard store.list().count == 1, store.list().first?.pinned == true, store.list().first?.title == "What is BP?" else { return "rebuilt index" }
        if store.search("launcher").count != 1 || store.search("editor bp").count != 1 || store.search("zebra").count != 0 { return "search" }
        // A chat the Windows build wrote (its JsonSerializer, the same shapes) opens here.
        let windowsID = UUID()
        let windows = """
        {"chat":{"id":"\(windowsID.uuidString)","title":"From Windows","renamed":false,"pinned":false,"created":812000000.5,"updated":812000100.25,"model":"gpt-x@Work","agent":"","agentName":"","preview":"Hi","count":2},
         "messages":[{"role":"user","content":"Hello from the PC","images":0},{"role":"assistant","content":"Hi","images":0}]}
        """
        FileManager.default.createFile(atPath: ChatStore.file(for: windowsID).path, contents: Data(windows.utf8), attributes: [.posixPermissions: 0o600])
        try? FileManager.default.removeItem(at: index)
        store.unload()
        guard let pc = store.find(windowsID), pc.title == "From Windows", store.load(windowsID)?.messages.first?.content == "Hello from the PC",
              abs(pc.updated.timeIntervalSinceReferenceDate - 812000100.25) < 0.01 else { return "a Windows chat file didn't load" }
        store.delete(windowsID)
        store.delete(again.id)
        return store.count == 0 && !FileManager.default.fileExists(atPath: file.path) ? nil : "delete"
    }

    private static func chatStoreBounds() -> String? {
        let store = ChatStore.shared
        store.deleteAll(keepPinned: false)
        let one = [ChatMessage(role: "user", content: "q"), ChatMessage(role: "assistant", content: "a")]
        var p = SavedChat()
        p.pinned = true
        let pinned = store.save(p, messages: one)
        let first = store.save(SavedChat(), messages: [ChatMessage(role: "user", content: "the oldest unpinned"), ChatMessage(role: "assistant", content: "a")])
        for _ in 0..<ChatStore.maxChats { store.save(SavedChat(), messages: one) }
        if store.count != ChatStore.maxChats { return "\(store.count) chats" }
        if store.find(pinned.id) == nil { return "the pinned chat was pruned" }
        if store.find(first.id) != nil || FileManager.default.fileExists(atPath: ChatStore.file(for: first.id).path) { return "the oldest unpinned chat stayed" }
        let files = ((try? FileManager.default.contentsOfDirectory(atPath: ChatStore.folder.path)) ?? []).filter { $0.hasSuffix(".json") }.count
        if files != ChatStore.maxChats + 1 { return "\(files) files" }
        if store.list().first?.id != pinned.id { return "pinned isn't first" }
        let many = (0..<(ChatStore.maxMessages + 50)).map { i in
            ChatMessage(role: i % 2 == 0 ? "user" : "assistant", content: i == ChatStore.maxMessages + 49 ? String(repeating: "x", count: ChatStore.maxMessageLength + 10) : "m\(i)")
        }
        let big = store.save(SavedChat(), messages: many)
        guard let back = store.load(big.id) else { return "load" }
        if back.messages.count != ChatStore.maxMessages || back.messages.first?.content != "m50" || back.messages.last?.content.count != ChatStore.maxMessageLength { return "messages \(back.messages.count)" }
        if store.deleteAll(keepPinned: true) != ChatStore.maxChats - 1 || store.count != 1 { return "delete all unpinned" }
        store.deleteAll(keepPinned: false)
        let left = ((try? FileManager.default.contentsOfDirectory(atPath: ChatStore.folder.path)) ?? []).filter { $0.hasSuffix(".json") }
        return left == ["index.json"] ? nil : "files left behind: \(left.count)"
    }

    // MARK: 5.6 models and providers

    private static func modelsAndShapes(_ fixture: String?) -> String? {
        let blocks = AIChat.codeBlocks("Run:\n```bash\ndate\n```\nthen\n```\nline 1\nline 2\n```\ndone")
        if blocks.count != 2 || blocks[0].language != "bash" || blocks[0].text != "date" || !blocks[1].language.isEmpty || blocks[1].text != "line 1\nline 2" { return "blocks" }
        let open = AIChat.segments("a\n```js\nx()")
        if open.count != 2 || open[0].isCode || !open[1].isCode || open[1].text != "x()" || open[1].language != "js" { return "a block still streaming" }
        if !AIChat.codeBlocks("no `code` here").isEmpty || !AIChat.codeBlocks("```\n```").isEmpty { return "no blocks" }
        var s = SettingsData()
        s.aiProvider = .openai
        s.aiModel = "gpt-main"
        s.aiModels = ["gpt-big", "GPT-MAIN", " ", "gpt-big"]
        s.aiProviders = [AIProviderConfig(name: "Work", provider: .anthropic, models: ["claude-x", "claude-y"]), AIProviderConfig(name: "", models: ["nameless"])]
        let (work, model) = AIModels.parse("claude-x@work", s)
        if work?.name != "Work" || model != "claude-x" { return "parse" }
        if AIModels.parse("user@host-model", s).provider != nil || AIModels.parse("user@host-model", s).model != "user@host-model" || AIModels.parse("", s).model != "" { return "an @ that names no provider" }
        func joined(_ c: [AIModels.Choice]) -> String { c.map { "\($0.reference)=\($0.model)/\($0.provider)" }.joined(separator: " | ") }
        let plain = joined(AIModels.choices(s, policy: ManagedPolicy(), appleAvailable: false))
        if plain != "=gpt-main/OpenAI-compatible | gpt-big=gpt-big/OpenAI-compatible | claude-x@Work=claude-x/Work | claude-y@Work=claude-y/Work" { return plain }
        // Apple's on-device model has its place in the picker when this Mac has it, after the main provider's.
        let withApple = joined(AIModels.choices(s, policy: ManagedPolicy(), appleAvailable: true))
        if withApple != "=gpt-main/OpenAI-compatible | gpt-big=gpt-big/OpenAI-compatible | apple=Apple Intelligence/On-device | claude-x@Work=claude-x/Work | claude-y@Work=claude-y/Work" { return "apple: " + withApple }
        var onDevice = s
        onDevice.aiProvider = .apple
        if joined(AIModels.choices(onDevice, policy: ManagedPolicy(), appleAvailable: true)) != "=Apple Intelligence/Apple Intelligence (on-device) | claude-x@Work=claude-x/Work | claude-y@Work=claude-y/Work" { return "apple main: " + joined(AIModels.choices(onDevice, policy: ManagedPolicy(), appleAvailable: true)) }
        if AIModels.describe("claude-y@Work", s) != "claude-y · Work" || AIModels.describe("", s) != "gpt-main" || AIModels.describe("o3", s) != "o3" || AIModels.describe("apple", s) != "Apple Intelligence" { return "describe" }
        if AIModels.split("a, b\nc,,a") != ["a", "b", "c"] { return "split" }
        // Where a request goes: another provider's endpoint and model, Apple's model, an agent's model.
        s.aiProviders[0].baseURL = "https://work.example/api"
        let e = AIChat.resolve(s, model: "claude-y@Work", policy: ManagedPolicy())
        if e.provider != .anthropic || e.base != "https://work.example/api" || e.model != "claude-y" { return "resolve other: \(e)" }
        if AIChat.resolve(s, model: " @Work", policy: ManagedPolicy()).model != "@Work" { return "an @ at the start names no provider (as on Windows)" }
        if AIChat.resolve(s, model: "apple", policy: ManagedPolicy()).provider != .apple { return "resolve apple" }
        let agent = AIAgent(name: "A", instructions: "", model: "claude-x@Work")
        if AIChat.resolve(s, agent: agent, policy: ManagedPolicy()).model != "claude-x" || AIChat.resolve(s, model: "o3", agent: agent, policy: ManagedPolicy()).model != "o3" { return "agent's model, or the chat's over it" }
        if AIChat.resolve(s, policy: ManagedPolicy()).base != AIProvider.openai.defaultBaseURL { return "default endpoint" }
        // Settings shapes: the Windows build's keys, and nothing secret in them.
        guard let data = try? JSONEncoder().encode(s), let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return "encode" }
        if Set(((json["aiProviders"] as? [[String: Any]])?.first ?? [:]).keys) != ["id", "name", "provider", "baseURL", "models"] { return "aiProviders keys" }
        for key in ["aiModels", "aiChatHistory", "translatorLanguages", "aiProviders"] where json[key] == nil { return "missing " + key }
        if !((json["aiCommands"] as? [[String: Any]])?.allSatisfy { $0["model"] is String } ?? false) { return "aiCommands[].model" }
        let remote = MCPServerConfig(name: "r", url: "https://x.test/mcp")
        guard let rj = (try? JSONEncoder().encode(remote)).flatMap({ try? JSONSerialization.jsonObject(with: $0) as? [String: Any] }) else { return "mcp encode" }
        if Set(rj.keys) != ["id", "name", "command", "args", "enabled", "url"] { return "mcpServers keys \(rj.keys.sorted())" }
        if !SettingsData().aiChatHistory || !AICommand(name: "x", prompt: "y").model.isEmpty || !MCPServerConfig(name: "x").url.isEmpty || !SettingsData().translatorLanguages.isEmpty { return "defaults" }
        // Files from before these keys keep loading.
        let old = #"{"aiCommands": [{"id": "0B5E4E36-6E0B-4B49-9E7E-3C7D8A5D2D11", "name": "Old", "symbol": "sparkles", "prompt": "p"}], "mcpServers": [{"id": "1B5E4E36-6E0B-4B49-9E7E-3C7D8A5D2D11", "name": "s", "command": "npx", "args": [], "enabled": true}]}"#
        guard let decoded = try? JSONDecoder().decode(SettingsData.self, from: Data(old.utf8)), decoded.aiCommands.first?.model == "", decoded.mcpServers.first?.url == "", decoded.aiChatHistory else { return "older files" }
        if !s.aiProviders[0].keyName.hasPrefix("ai-api-key-") || s.aiProviders[0].keyName == "ai-api-key" { return "key name" }
        // The settings file the Windows build wrote: its providers, models and remote servers mean the same here.
        if let fixture, let w = (try? Data(contentsOf: URL(fileURLWithPath: fixture))).flatMap({ try? JSONDecoder().decode(SettingsData.self, from: $0) }) {
            if w.aiProviders.first?.name != "Work" || w.aiProviders.first?.kind != .openai || w.aiCommands.first?.model != "gpt-x@Work" || !(w.mcpServers.first?.isRemote ?? false)
                || AIChat.resolve(w, model: w.aiCommands[0].model, policy: ManagedPolicy()).base != "https://llm.example.com/v1" || Translator.targets(w) != ["fr"] { return "the Windows settings fixture" }
        }
        return nil
    }

    private static func policyWins() -> String? {
        var s = SettingsData()
        s.aiProvider = .openai
        s.aiBaseURL = "http://127.0.0.1:9/v1"
        s.aiModels = ["other"]
        s.aiProviders = [AIProviderConfig(name: "Mine", provider: .anthropic, baseURL: "http://127.0.0.1:9", models: ["claude-mine"])]
        if AIModels.choices(s, policy: ManagedPolicy(), appleAvailable: true).count != 4 { return "choices without a policy" }
        // Only some providers allowed: a model of another provider is refused before any request, and isn't offered.
        let some = ManagedPolicy(["AIAllowedProviders": "ollama,openai"])
        if !(AIChat.resolve(s, model: "claude-mine@Mine", policy: some).blocked ?? "").contains("doesn't allow Anthropic") { return "blocked provider" }
        if AIModels.choices(s, policy: some, appleAvailable: true).contains(where: { $0.provider == "Mine" || $0.reference == "apple" }) { return "a blocked provider is in the picker" }
        if !(AIChat.resolve(s, model: "apple", policy: some).blocked ?? "").contains("doesn't allow Apple") { return "apple when it isn't allowed" }
        // A pinned endpoint and model: the picker has the one row, and another provider's model goes to the pinned endpoint.
        let pinned = ManagedPolicy(["AIBaseURL": "http://127.0.0.1:9/corp", "AIModel": "corp-model"])
        if AIModels.choices(s, policy: pinned, appleAvailable: true).count != 1 { return "picker under a pinned model" }
        let e = AIChat.resolve(s, model: "claude-mine@Mine", policy: pinned)
        if e.base != "http://127.0.0.1:9/corp" || e.model != "corp-model" || e.provider != .openai { return "endpoint \(e.base) \(e.model)" }
        if AIChat.resolve(s, model: "apple", policy: pinned).provider == .apple { return "apple past a pinned model" }
        // MCP: a remote server's URL is what the allow-list is matched against.
        let remote = MCPServerConfig(name: "remote", url: "http://127.0.0.1:9/mcp")
        let list = ManagedPolicy(["AllowedMCPServers": ["https://mcp.example.com/*", "npx -y @example-corp/tools"]])
        if list.mcpBlockReason(remote) != "Your organization doesn't allow the MCP server “remote” (http://127.0.0.1:9/mcp)." { return "allow-list: \(list.mcpBlockReason(remote) ?? "allowed")" }
        if list.mcpBlockReason(MCPServerConfig(name: "ok", url: " https://mcp.example.com/v1 ")) != nil { return "an allowed URL was blocked" }
        if MCPServerConfig(name: "c", command: "npx", args: ["-y", "@example-corp/tools"]).commandLine != "npx -y @example-corp/tools" || list.mcpBlockReason(MCPServerConfig(name: "c", command: "npx", args: ["-y", "@example-corp/tools"])) != nil { return "command line" }
        if ManagedPolicy(["MCPEnabled": false]).mcpBlockReason(remote) != "MCP servers are turned off by your organization." { return "mcp off" }
        return nil
    }

    // MARK: 5.7 remote MCP

    private static func sseParser() -> String? {
        var seen: [String] = []
        SSEParser.events(in: ": keep-alive\r\nevent: endpoint\r\ndata: /messages?s=1\r\n\r\ndata: {\"a\":\r\ndata: 1}\r\n\r\nid: 7\r\nevent: message\r\ndata:no space\r\n\r\ndata: last") { seen.append("\($0)=\($1)"); return true }
        if seen.joined(separator: " ; ") != "endpoint=/messages?s=1 ; message={\"a\":\n1} ; message=no space ; message=last" { return seen.joined(separator: " ; ") }
        seen = []
        SSEParser.events(in: "data: 1\n\ndata: 2\n\ndata: 3\n\n") { seen.append($1); return $1 != "2" }
        return seen == ["1", "2"] ? nil : "stop after the reply: \(seen)"
    }

    @MainActor
    private static func remoteMCP(_ root: String, ai: String?) async -> String? {
        let hub = MCPHub.shared
        let before = Settings.shared.data
        var configs: [MCPServerConfig] = []
        func server(_ name: String, _ path: String) -> MCPServerConfig {
            let c = MCPServerConfig(name: name, url: root + path)
            configs.append(c)
            return c
        }
        func call(_ c: MCPServerConfig, _ tool: String, _ args: [String: Any] = [:]) async -> String {
            guard let t = hub.status(c).tools.first(where: { $0.name == tool }) else { return "no tool \(tool)" }
            do { return try await hub.call(t, arguments: args).text } catch { return "failed: \(error.localizedDescription)" }
        }
        defer {
            hub.stopAll()
            for c in configs { c.headers = [:] }
            Settings.shared.data = before
        }
        // Streamable HTTP. Without the header the server wants: its 401, shown as it is.
        let http = server("remote", "/mcp")
        if !http.isRemote { return "a server with only a URL isn't remote" }
        _ = await hub.tools(only: http)
        let refused = hub.status(http)
        if refused.running || !(refused.error ?? "").contains("HTTP 401") || !(refused.error ?? "").contains("missing X-BP-Test header") { return "no header: \(refused.error ?? "-")" }
        // Headers: in secrets.json, never in settings.json; sent with every request, with the session and the agreed version.
        http.headers = ["X-BP-Test": "yes", "Authorization": "Bearer t0k-remote"]
        Settings.shared.data.mcpServers = [http]
        let settingsFile = (try? String(contentsOf: Settings.directory.appendingPathComponent("settings.json"), encoding: .utf8)) ?? ""
        if settingsFile.contains("t0k-remote") || SecretStore.get(http.headersKey) == nil { return "headers aren't in secrets.json only" }
        hub.stop(http.id)
        _ = await hub.tools(only: http)
        let status = hub.status(http)
        if !status.running || status.tools.map(\.name) != ["add", "whoami"] || hub.transport(http) != "streamable HTTP" { return "http: \(status.error ?? "-") \(hub.transport(http) ?? "-")" }
        if await call(http, "add", ["a": 2, "b": 3]) != "5" { return "add over http" }
        let who = await call(http, "whoami")
        if who != "http session=bp-session-1 version=2025-06-18 auth=Bearer t0k-remote" { return "whoami: " + who }
        if !hub.statusText(http).hasPrefix("Connected · streamable HTTP · 2 tools\n• add: Add two numbers") { return "status line: " + hub.statusText(http) }

        // The same server answering each POST with an SSE stream (a notification, then the reply).
        let streamed = server("streamed", "/mcp?sse=1")
        streamed.headers = ["X-BP-Test": "yes"]
        _ = await hub.tools(only: streamed)
        if !hub.status(streamed).running { return "sse replies: \(hub.status(streamed).error ?? "-")" }
        if await call(streamed, "add", ["a": 20, "b": 22]) != "42" { return "add over an SSE reply" }

        // The older HTTP+SSE transport: the POST is refused (405), the GET stream names the endpoint, replies come on the stream.
        let legacy = server("legacy", "/sse")
        legacy.headers = ["Authorization": "Bearer legacy-key"]
        _ = await hub.tools(only: legacy)
        if !hub.status(legacy).running { return "http+sse: \(hub.status(legacy).error ?? "-")" }
        if hub.transport(legacy) != "HTTP+SSE" || hub.status(legacy).tools.count != 2 { return "http+sse transport \(hub.transport(legacy) ?? "-")" }
        if await call(legacy, "add", ["a": 1, "b": 2]) != "3" { return "add over http+sse" }
        let legacyWho = await call(legacy, "whoami")
        if !legacyWho.hasPrefix("sse stream ") || !legacyWho.hasSuffix("auth=Bearer legacy-key") { return "http+sse whoami: " + legacyWho }

        // Not MCP at all, and not a web address.
        let nothing = server("nothing", "/elsewhere")
        _ = await hub.tools(only: nothing)
        if hub.status(nothing).running || !(hub.status(nothing).error ?? "").contains("no MCP endpoint") { return "not mcp: \(hub.status(nothing).error ?? "-")" }
        let bad = MCPServerConfig(name: "bad", url: "ftp://example.com/mcp")
        _ = await hub.tools(only: bad)
        if !(hub.status(bad).error ?? "").contains("isn't an http or https address") { return "bad url: \(hub.status(bad).error ?? "-")" }

        // Ask AI's tool loop with a remote server (the AI mock asks for mock__add).
        if let ai {
            let named = server("mock", "/mcp")
            named.headers = ["X-BP-Test": "yes"]
            var s = Settings.shared.data
            s.aiProvider = .openai
            s.aiBaseURL = ai
            s.aiModel = "mock"
            s.mcpServers = [named]
            s.mcpConfirm = false
            s.skillFolders = []
            s.aiMemory = false
            s.aiProfile = ""
            Settings.shared.data = s
            let chat = AIChat()
            chat.send("What is 2 + 3?") {}
            if !(await until(60) { !chat.isStreaming && chat.lastAnswer.contains("The sum is") }) { return "tool loop timed out: " + chat.lastAnswer }
            if !chat.lastAnswer.contains("🔧 mock · add ✓") || !chat.lastAnswer.contains("The sum is 5") { return "tool loop: " + chat.lastAnswer }
        }
        notes["remoteMcp"] = "streamable HTTP (JSON and SSE replies) and HTTP+SSE; \(who)"
        return nil
    }

    // MARK: 5.7 OAuth

    private static func oauthUnits() -> String? {
        let p = MCPOAuth.bearerParams("Basic realm=\"x\", Bearer resource_metadata=\"https://mcp.example.com/.well-known/oauth-protected-resource\", scope=\"files:read files:write\", error=\"invalid_token\", Negotiate abc==")
        if p == nil || p!.count != 3 || p!["resource_metadata"] != "https://mcp.example.com/.well-known/oauth-protected-resource" || p!["scope"] != "files:read files:write" || p!["error"] != "invalid_token" {
            return "bearer params: \(p ?? [:])"
        }
        if MCPOAuth.bearerParams("Basic realm=\"x\"") != nil { return "a Basic challenge read as Bearer" }
        if MCPOAuth.bearerParams("bearer") != [:] { return "a bare Bearer" }
        let quoted = MCPOAuth.bearerParams("Bearer realm=\"a\\\"b, c\", scope=s1")
        if quoted?["realm"] != "a\"b, c" || quoted?["scope"] != "s1" { return "quoted: \(quoted ?? [:])" }
        func join(_ urls: [URL]) -> String { urls.map(\.absoluteString).joined(separator: " ") }
        if join(MCPOAuth.authorizationServerMetadataURLs(URL(string: "https://auth.example.com/tenant1/")!)) != "https://auth.example.com/.well-known/oauth-authorization-server/tenant1 https://auth.example.com/.well-known/openid-configuration/tenant1 https://auth.example.com/tenant1/.well-known/openid-configuration" {
            return "issuer with a path: " + join(MCPOAuth.authorizationServerMetadataURLs(URL(string: "https://auth.example.com/tenant1/")!))
        }
        if join(MCPOAuth.authorizationServerMetadataURLs(URL(string: "https://auth.example.com")!)) != "https://auth.example.com/.well-known/oauth-authorization-server https://auth.example.com/.well-known/openid-configuration" { return "issuer without a path" }
        if join(MCPOAuth.resourceMetadataURLs(URL(string: "https://mcp.example.com/v1/mcp?x=1")!)) != "https://mcp.example.com/.well-known/oauth-protected-resource/v1/mcp https://mcp.example.com/.well-known/oauth-protected-resource" { return "resource metadata URLs" }
        if MCPOAuth.canonical(URL(string: "HTTPS://MCP.Example.com:443/Mcp/?x=1#f")!) != "https://mcp.example.com/Mcp" { return "canonical: " + MCPOAuth.canonical(URL(string: "HTTPS://MCP.Example.com:443/Mcp/?x=1#f")!) }
        let mcp = URL(string: "https://mcp.example.com/mcp")!
        if !MCPOAuth.resourceCovers("https://mcp.example.com", mcp) || !MCPOAuth.resourceCovers("https://mcp.example.com/mcp/", mcp) { return "a covering resource refused" }
        if MCPOAuth.resourceCovers("https://mcp.example.com/m", mcp) || MCPOAuth.resourceCovers("https://evil.example.com/", mcp) || MCPOAuth.resourceCovers("https://mcp.example.com:8443/", mcp) || MCPOAuth.resourceCovers("http://mcp.example.com/", mcp) {
            return "a resource that doesn't cover the URL accepted"
        }
        if MCPOAuth.secure(URL(string: "http://auth.example.com/token")!) || !MCPOAuth.secure(URL(string: "http://127.0.0.1:9/token")!) || !MCPOAuth.secure(URL(string: "https://auth.example.com/token")!) { return "https rule" }
        if MCPOAuth.defaultOpenBrowser(URL(string: "https://example.com/authorize")!) { return "a test run opened a browser" }
        if MCPOAuth.handle(URL(string: "betterpalette://oauth?package_name=Extension&code=x&state=y")!) { return "took an extension's redirect" }
        if !MCPOAuth.handle(URL(string: "betterpalette://oauth/mcp?code=x&state=nobody")!) { return "didn't take an MCP redirect (refused, nothing waits)" }
        return nil
    }

    @MainActor
    private static func oauthFlow(_ root: String) async -> String? {
        let hub = MCPHub.shared
        let server = MCPServerConfig(name: "secure", url: root + "/mcp")
        let openBefore = MCPOAuth.openBrowser, timeoutBefore = MCPOAuth.timeout
        let web = NoRedirects.session(timeout: 20)
        let problems = OneShotList()
        var opened: [String] = []
        var forge = false
        func get(_ url: String) async -> (Int, String?, Data) {
            guard let u = URL(string: url), let (data, response) = try? await web.data(from: u), let r = response as? HTTPURLResponse else { return (0, nil, Data()) }
            return (r.statusCode, r.value(forHTTPHeaderField: "Location"), data)
        }
        func control(_ path: String) async {
            var r = URLRequest(url: URL(string: root + path)!)
            r.httpMethod = "POST"
            _ = try? await web.data(for: r)
        }
        func state() async -> [String: Any] { (try? JSONSerialization.jsonObject(with: await get(root + "/control/state").2) as? [String: Any]) ?? [:] }
        func seen() async -> [String] { await state()["seen"] as? [String] ?? [] }
        func registered() async -> Int { await state()["registered"] as? Int ?? -1 }

        // The "browser": GET the authorization URL (the mock approves at once) and hand its redirect back.
        func browse(_ url: String, forged: Bool) async {
            let st = URLComponents(string: url)?.queryItems?.first { $0.name == "state" }?.value ?? ""
            if forged {
                // A redirect with another state, then one with the right state from another issuer: both refused,
                // and the sign-in keeps waiting for the real one.
                if !MCPOAuth.handle(URL(string: "betterpalette://oauth/mcp?code=forged&state=x" + st)!) { problems.add("a forged state wasn't taken") }
                if !MCPOAuth.handle(URL(string: "betterpalette://oauth/mcp?code=forged&state=\(st)&iss=http%3A%2F%2Fevil.example")!) { problems.add("a forged issuer wasn't taken") }
                if !MCPOAuth.isWaiting(server.id) { problems.add("a forged redirect ended the sign-in") }
            }
            let (status, location, body) = await get(url)
            guard let location else { problems.add("authorize: HTTP \(status) \(String(decoding: body, as: UTF8.self))"); return }
            if location.hasPrefix("betterpalette:") {
                if !MCPOAuth.handle(URL(string: location)!) { problems.add("redirect not taken: " + location) }
                return
            }
            // The loopback listener: a wrong state is answered 400 and changes nothing, then the real redirect.
            let wrong = location.replacingOccurrences(of: "state=" + (URLComponents(string: location)?.queryItems?.first { $0.name == "state" }?.value ?? ""), with: "state=wrong")
            if await get(wrong).0 != 400 { problems.add("loopback, wrong state wasn't refused") }
            if await get(location).0 != 200 { problems.add("loopback: the redirect wasn't taken") }
        }
        func signIn() async -> String? {
            do { try await MCPOAuth.signIn(server) } catch { return "sign-in: " + error.localizedDescription + " " + problems.text }
            return problems.text.isEmpty ? nil : problems.text
        }
        func call(_ tool: String) async -> String {
            guard let t = hub.status(server).tools.first(where: { $0.name == tool }) else { return "no tool \(tool)" }
            do { return try await hub.call(t, arguments: [:]).text } catch { return "failed: " + error.localizedDescription }
        }
        func connect() async -> String? {
            _ = await hub.tools(only: server)
            return hub.status(server).running ? nil : "connect: \(hub.status(server).error ?? "-")"
        }
        MCPOAuth.timeout = 20
        MCPOAuth.openBrowser = { url in
            opened.append(url.absoluteString)
            let f = forge
            Task { @MainActor in await browse(url.absoluteString, forged: f) }
            return true
        }
        defer {
            MCPOAuth.openBrowser = openBefore
            MCPOAuth.timeout = timeoutBefore
            hub.stopAll()
            MCPOAuth.forget(server.id)
        }

        // Not signed in: the 401 and its challenge.
        _ = await hub.tools(only: server)
        let refused = hub.status(server).error ?? ""
        if hub.status(server).running || !refused.contains("HTTP 401") || !refused.contains("needs sign-in") { return "before sign-in: " + refused }
        if !MCPOAuth.needsSignIn(server) || MCPOAuth.isSignedIn(server) || !MCPOAuth.describe(server).hasPrefix("Needs sign-in") { return "needs sign-in: " + MCPOAuth.describe(server) }

        // Sign in: protected resource metadata → authorization server metadata → registration → authorize → token.
        forge = true
        if let first = await signIn() { return first }
        forge = false
        let authorize = opened.last ?? ""
        let unreserved = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
        for want in [root + "/as/authorize?", "response_type=code", "client_id=client-1", "code_challenge_method=S256", "code_challenge=",
                     "redirect_uri=" + (MCPOAuth.deepLinkRedirect.addingPercentEncoding(withAllowedCharacters: unreserved) ?? ""),
                     "resource=" + ((root + "/mcp").addingPercentEncoding(withAllowedCharacters: unreserved) ?? ""), "scope=mcp%3Atools"] where !authorize.contains(want) {
            return "authorization URL has no \(want): \(authorize)"
        }
        var events = await seen()
        if !events.contains("register redirect=betterpalette://oauth/mcp auth=none") { return "registration: " + events.joined(separator: " | ") }
        if !events.contains("token authorization_code pkce=ok resource=\(root)/mcp") || events.contains(where: { $0.contains("refused") }) { return "token: " + events.joined(separator: " | ") }
        if !MCPOAuth.isSignedIn(server) || MCPOAuth.needsSignIn(server) || !MCPOAuth.describe(server).hasPrefix("Signed in (OAuth, 127.0.0.1)") { return "after sign-in: " + MCPOAuth.describe(server) }

        // The tokens: in secrets.json (owner-only) only, never in settings.json or any other file.
        guard let stored = MCPOAuth.load(server.id), let access = stored.accessToken, let refreshToken = stored.refreshToken else { return "tokens not in the secret store" }
        Settings.shared.data.mcpServers = [server]
        let secrets = Settings.directory.appendingPathComponent("secrets.json")
        if mode(secrets.path) != 0o600 { return "secrets.json isn't owner-only" }
        for url in (FileManager.default.enumerator(at: Settings.directory, includingPropertiesForKeys: nil)?.allObjects as? [URL]) ?? [] where url.lastPathComponent != "secrets.json" {
            guard let data = try? Data(contentsOf: url), data.count < 4 << 20 else { continue }
            let text = String(decoding: data, as: UTF8.self)
            if text.contains(access) || text.contains(refreshToken) { return "a token in " + url.lastPathComponent }
        }
        Settings.shared.data.mcpServers = []

        // Connected with the token.
        if let c1 = await connect() { return c1 }
        if await call("whoami") != "token=" + access { return "whoami: " + (await call("whoami")) }
        if !MCPOAuth.statusSuffix(server).contains("signed in") || !hub.statusText(server).hasPrefix("Connected · streamable HTTP · signed in · 2 tools") { return "status: " + hub.statusText(server) }

        // The server stops taking the token: a 401, one refresh (with the resource), the call goes through.
        await control("/control/expire")
        let renewed = await call("whoami")
        let second = MCPOAuth.load(server.id)?.accessToken
        if second == nil || second == access || renewed != "token=" + (second ?? "") { return "refresh on 401: " + renewed }
        if !(await seen()).contains("token refresh_token resource=\(root)/mcp") { return "refresh: " + (await seen()).joined(separator: " | ") }

        // About to expire: renewed before the request, with no 401 first.
        let unauthorized = (await seen()).filter { $0 == "mcp 401" }.count
        MCPOAuth.expireForTest(server.id)
        hub.stop(server.id)
        if let c2 = await connect() { return c2 }
        let third = MCPOAuth.load(server.id)?.accessToken
        let thirdWho = await call("whoami")
        if third == nil || third == second || thirdWho != "token=" + (third ?? "") { return "refresh before expiry: " + thirdWho }
        if (await seen()).filter({ $0 == "mcp 401" }).count != unauthorized { return "the expired token was sent anyway" }

        // The refresh token stops working too: the call fails with "needs sign-in" and the tokens are dropped.
        await control("/control/drop")
        let dropped = await call("whoami")
        if !dropped.contains("HTTP 401") || !dropped.contains("needs sign-in") { return "refused refresh: " + dropped }
        if MCPOAuth.isSignedIn(server) || !MCPOAuth.needsSignIn(server) || MCPOAuth.load(server.id)?.refreshToken != nil { return "tokens kept after a refused refresh" }

        // Signing in again reuses the registered client.
        if let again = await signIn() { return "again: " + again }
        if await registered() != 1 || !(opened.last ?? "").contains("client_id=client-1") { return "registered twice: \(await registered())" }

        // Sign out: the secrets go, the tokens are revoked, the connection closes.
        hub.stop(server.id)
        if let c3 = await connect() { return c3 }
        await MCPOAuth.signOut(server)
        if SecretStore.get(MCPOAuth.stateKey(server.id)) != nil || MCPOAuth.isSignedIn(server) || hub.status(server).running { return "after sign-out" }
        events = await seen()
        if !events.contains("revoke refresh_token client=client-1") { return "revocation: " + events.joined(separator: " | ") }

        // A server that refuses betterpalette:// redirects: registered again with a 127.0.0.1 listener.
        await control("/control/loopback-only")
        if let loop = await signIn() { return "loopback: " + loop }
        let redirect = MCPOAuth.load(server.id)?.redirectUri ?? ""
        if !redirect.hasPrefix("http://127.0.0.1:") || !redirect.hasSuffix("/callback") { return "loopback redirect: " + redirect }
        let loopEvents = await seen(), loopRegistered = await registered()
        if !loopEvents.contains(where: { $0.hasPrefix("register redirect=http://127.0.0.1:") }) || loopRegistered != 2 { return "loopback registration" }
        hub.stop(server.id)
        if let c4 = await connect() { return c4 }
        if !(await call("whoami")).hasPrefix("token=access-") { return "loopback token: " + (await call("whoami")) }
        await MCPOAuth.signOut(server)

        // Your own client ID: no registration, that client in the authorization URL.
        MCPOAuth.setConfiguredClient(server.id, clientId: " preset ", secret: nil, loopback: false)
        if let own = await signIn() { return "own client: " + own }
        if (await registered()) != 2 || !(opened.last ?? "").contains("client_id=preset&") || MCPOAuth.load(server.id)?.registered != false { return "own client: " + (opened.last ?? "") }
        await MCPOAuth.signOut(server)
        if MCPOAuth.configuredClient(server.id)?.clientId != "preset" { return "sign-out forgot your client ID" }

        // Deleting the server forgets everything.
        MCPOAuth.forget(server.id)
        if SecretStore.get(MCPOAuth.clientKey(server.id)) != nil || SecretStore.get(MCPOAuth.stateKey(server.id)) != nil { return "forget" }
        notes["mcpOAuth"] = "\((await seen()).count) mock events; deep link and loopback redirects; \(opened.count) sign-ins"
        return nil
    }

    /// Problems found off the main flow (the simulated browser).
    private final class OneShotList {
        private var items: [String] = []
        func add(_ s: String) { items.append(s) }
        var text: String { items.joined(separator: "; ") }
    }

    // MARK: 5.3, 5.6, 5.12, 5.18 in the palette

    @MainActor
    private static func palette(_ p: Palette, _ ai: String) async -> String? {
        let before = Settings.shared.data
        let store = ChatStore.shared
        let chat = p.chatForTests
        let locked = AIProviderConfig(name: "Locked", provider: .openai, baseURL: ai, models: ["locked-model"])
        func rows() -> String { p.aiRowsForTests().joined(separator: " ; ") }
        func answered(_ count: Int? = nil) async -> Bool { await until { !chat.isStreaming && !chat.lastAnswer.isEmpty && (count == nil || chat.messages.count == count) } }
        func key(_ code: Int, _ chars: String = "", _ flags: NSEvent.ModifierFlags = []) { p.keyForTests(code, chars, flags) }
        defer {
            Selection.testStub = nil
            Translator.onDevice = true
            p.leaveAIForTests()
            SecretStore.set(locked.keyName, nil)
            store.deleteAll(keepPinned: false)
            Settings.shared.data = before
        }
        store.deleteAll(keepPinned: false)
        var s = Settings.shared.data
        s.aiProvider = .openai
        s.aiBaseURL = ai
        s.aiModel = "mock"
        s.aiModels = ["mock-large"]
        s.aiProviders = [AIProviderConfig(name: "Second", provider: .openai, baseURL: ai, models: ["second-model"]), locked]
        s.mcpServers = []
        s.skillFolders = []
        s.aiMemory = false
        s.aiProfile = ""
        s.aiChatHistory = true
        s.escapeCloses = false
        s.agents = []
        s.translatorLanguages = ["fr", "es"]
        Settings.shared.data = s
        SecretStore.set(locked.keyName, "bp-bad-key")
        p.leaveAIForTests()

        // ---- 5.3: an answer saves the chat; Regenerate replaces the answer; code blocks are numbered ----
        p.sendAI("first question\nwith a second line")
        if !(await answered()) { return "the first answer timed out" }
        if !chat.lastAnswer.hasPrefix("Reply ") || !chat.lastAnswer.hasSuffix("to first question\nwith a second line with mock") { return "answer: " + chat.lastAnswer }
        guard let saved = chat.saved, saved.title == "first question", store.count == 1 else { return "not saved: \(chat.saved?.title ?? "-"), \(store.count) chats" }
        let firstAnswer = chat.lastAnswer
        if !p.actionsForTests().contains("Regenerate Answer [⌘R]") { return "no Regenerate: " + p.actionsForTests().joined(separator: ", ") }
        key(kVK_ANSI_R, "r", .command)
        if !(await until { !chat.isStreaming && !chat.lastAnswer.isEmpty && chat.lastAnswer != firstAnswer }) { return "regenerate timed out" }
        if chat.messages.count != 2 || chat.messages[0].content != "first question\nwith a second line" || store.count != 1 || chat.saved?.id != saved.id { return "regenerate: \(chat.messages.count) messages, \(store.count) chats" }
        if store.load(saved.id)?.messages[1].content != chat.lastAnswer { return "the regenerated answer wasn't saved" }
        p.sendAI("show me the code")
        if !(await answered(4)) { return "the code answer timed out" }
        let actions = p.actionsForTests()
        for want in ["Send [↵]", "Copy Code… [⌘⇧C]", "Copy Code Block 1 · python", "Copy Code Block 2", "Chat History [⌘H]", "Change Model… (mock) [⌘M]", "Rename Chat…", "Pin Chat", "Delete Chat", "Save Question as AI Command…"] where !actions.contains(want) {
            return "no “\(want)” in \(actions.joined(separator: ", "))"
        }
        if actions.firstIndex(of: "Copy Answer [⌘↵]") != 1 || actions.firstIndex(of: "Paste Answer [⇧↵]") != 2 { return "↵ order changed" }
        let text = p.detailTextForTests()
        if !text.contains("code 1 · python") || !text.contains("print('bp')") || !text.contains("code 2") || text.contains("```") { return "code render: " + text }

        // ---- 5.6: the model picker (⌘M), a model of another provider, what was typed comes back ----
        p.typeForTest("a draft question")
        key(kVK_ANSI_M, "m", .command)
        if p.aiViewForTests != .models { return "⌘M: \(p.aiViewForTests)" }
        let apple = AIProvider.appleAvailable ? "Apple Intelligence | On-device |  ; " : ""
        if rows() != "mock | Default · OpenAI-compatible | Current ; mock-large | OpenAI-compatible |  ; \(apple)second-model | Second |  ; locked-model | Locked | " { return "models: " + rows() }
        p.typeForTest("second")
        if rows() != "second-model | Second |  ; Another model> Use “second” | OpenAI-compatible | " { return "filtered models: " + rows() }
        p.selectForTests(0)
        key(kVK_Return, "\r")
        if p.aiViewForTests != .chat || chat.model != "second-model@Second" { return "pick: \(p.aiViewForTests) \(chat.model)" }
        if p.queryForTests != "a draft question" || p.footerForTests != "AI · second-model · Second" { return "after the pick: “\(p.queryForTests)” \(p.footerForTests)" }
        p.sendAI("which model?")
        if !(await answered(6)) || !chat.lastAnswer.hasSuffix("with second-model") { return "other provider: " + chat.lastAnswer }
        if store.find(saved.id)?.model != "second-model@Second" || store.find(saved.id)?.count != 6 { return "the chat's model wasn't saved" }
        // Esc in the picker goes back to the chat; a typed name is a model too.
        key(kVK_ANSI_M, "m", .command)
        key(kVK_Escape, "\u{1b}")
        if p.aiViewForTests != .chat || p.mode != .ai || chat.model != "second-model@Second" { return "Esc in the picker" }
        key(kVK_ANSI_M, "m", .command)
        p.typeForTest("typed-model")
        p.selectForTests(0)
        key(kVK_Return, "\r")
        if chat.model != "typed-model" { return "typed model: " + chat.model }

        // ---- 5.3: New Chat keeps the model; the list: search, pin, rename, open, delete ----
        key(kVK_ANSI_N, "n", .command)
        if !chat.messages.isEmpty || chat.saved != nil || chat.model != "typed-model" { return "new chat" }
        p.sendAI("another topic")
        if !(await answered()) || store.count != 2 || !chat.lastAnswer.hasSuffix("with typed-model") { return "second chat: \(store.count) chats, \(chat.lastAnswer)" }
        guard let second = chat.saved?.id else { return "second chat not saved" }
        key(kVK_ANSI_H, "h", .command)
        if p.aiViewForTests != .history || p.modeChipForTests != "AI Chats" { return "⌘H: \(p.aiViewForTests) \(p.modeChipForTests)" }
        let listed = p.aiRowsForTests()
        if listed.count != 2 || !listed[0].hasPrefix("Today> another topic | Reply ") || !listed[1].hasPrefix("first question | Reply ") || p.footerForTests != "2 chats" { return "list: " + rows() + " / " + p.footerForTests }
        if !p.detailTextForTests().contains("another topic") { return "no preview of the selected chat: " + p.detailTextForTests() }
        p.typeForTest("first")
        if p.aiRowsForTests().count != 1 { return "search: " + rows() }
        p.selectForTests(0)
        let listActions = p.actionsForTests().joined(separator: ", ")
        if listActions != "Open Chat [↵], Rename… [⌘R], Pin [⌘P], Delete [⌃X], New Chat [⌘N], Delete All Unpinned Chats [⌃⇧X]" { return "list actions: " + listActions }
        key(kVK_ANSI_P, "p", .command)
        p.typeForTest("")
        if !(p.aiRowsForTests().first ?? "").hasPrefix("Pinned> first question") || !(p.aiRowsForTests().dropFirst().first ?? "").hasPrefix("Today> another topic") { return "pin: " + rows() }
        p.selectForTests(0)
        key(kVK_ANSI_R, "r", .command)
        if p.mode != .prompt || p.modeChipForTests != "Chat name" || p.queryForTests != "first question" { return "rename prompt: \(p.mode.id) \(p.modeChipForTests) “\(p.queryForTests)”" }
        if !p.answerPromptForTests("Renamed chat") || p.aiViewForTests != .history || !(p.aiRowsForTests().first ?? "").hasPrefix("Pinned> Renamed chat") { return "rename: " + rows() }
        // As after a restart: the list and the conversation come from disk.
        store.unload()
        p.typeForTest("renamed")
        p.selectForTests(0)
        key(kVK_Return, "\r")
        if p.aiViewForTests != .chat || chat.messages.count != 6 || chat.model != "second-model@Second" || chat.saved?.title != "Renamed chat" || chat.messages[5].role != "assistant" {
            return "open: \(p.aiViewForTests), \(chat.messages.count) messages, \(chat.model)"
        }
        if !p.detailTextForTests().contains("which model?") { return "the opened chat isn't drawn" }
        p.sendAI("and again?")
        if !(await answered(8)) || store.count != 2 || store.find(saved.id)?.count != 8 || store.find(saved.id)?.title != "Renamed chat" { return "continuing a saved chat" }
        // Esc in the list (opened from a chat) goes back to it; ⌃X deletes the selected chat.
        key(kVK_ANSI_H, "h", .command)
        key(kVK_Escape, "\u{1b}")
        if p.aiViewForTests != .chat || chat.messages.count != 8 { return "Esc in the list" }
        key(kVK_ANSI_H, "h", .command)
        p.typeForTest("another")
        p.selectForTests(0)
        key(kVK_ANSI_X, "x", .control)
        if store.count != 1 || store.find(second) != nil || FileManager.default.fileExists(atPath: ChatStore.file(for: second).path) { return "delete" }
        // The root command, and history switched off: nothing new is written.
        if p.rootIndex.query("ai chats").first?.action != "cmd:ai-chats" { return "no AI Chats command" }
        p.leaveAIForTests()
        Settings.shared.data.aiChatHistory = false
        p.sendAI("not kept")
        if !(await answered()) || store.count != 1 || chat.saved != nil { return "saved with history off" }
        Settings.shared.data.aiChatHistory = true
        p.leaveAIForTests()

        // ---- 5.6: the key check ----
        let ok = await AIChat.check()
        if !ok.ok || !ok.message.hasPrefix("Works: mock answered in ") || !ok.message.hasSuffix("(127.0.0.1).") { return "check: " + ok.message }
        let badKey = await AIChat.check("locked-model@Locked")
        if badKey.ok || !badKey.message.contains("HTTP 401") || !badKey.message.contains("Incorrect API key") { return "bad key: " + badKey.message }
        if !(await AIChat.check("second-model@Second")).message.hasPrefix("Works: second-model") { return "check of another provider" }
        Settings.shared.data.aiBaseURL = "http://127.0.0.1:9/v1"
        let down = await AIChat.check()
        if down.ok || down.message.isEmpty { return "check of a dead endpoint" }
        Settings.shared.data.aiBaseURL = ai

        // ---- 5.12: an AI command with an {argument} and its own model; Create AI Command ----
        if AICommand.needsSelection("Summarize {clipboard}") || !AICommand.needsSelection("Fix {selection} like {clipboard}") || !AICommand.needsSelection("Translate to {argument name=language}") { return "which prompts need a selection" }
        var ctx = Placeholders.Context()
        ctx.clipboard = { _ in " copied text " }
        ctx.arguments = ["who": "Sam"]
        let clip = Placeholders.expand("Sum up {clipboard | trim} for {argument name=who}", ctx).text
        if clip != "Sum up copied text for Sam" { return "{clipboard} and {argument}: " + clip }
        let tone = AICommand(name: "Tone", prompt: "Rewrite in a {argument name=tone options=\"formal, casual\"} tone", model: "second-model@Second")
        var selectionRead = false
        Selection.testStub = { selectionRead = true; return "stub text" }
        p.runAICommand(tone)
        if p.mode != .prompt || p.modeChipForTests != "Tone" || p.aiRowsForTests().count != 2 || selectionRead { return "argument prompt: \(p.mode.id) \(p.modeChipForTests) \(rows()) read:\(selectionRead)" }
        if !p.answerPromptForTests("casual") { return "the command didn't start" }
        if chat.messages.first?.content != "Rewrite in a casual tone\n\n---\nstub text" { return "prompt: \(chat.messages.first?.content ?? "-")" }
        if !(await answered()) || !chat.lastAnswer.hasSuffix("with second-model") { return "the command's model: " + chat.lastAnswer }
        if p.modeChipForTests != "Tone" || !p.actionsForTests().contains("Replace Selection [⇧↵]") || store.count != 1 { return "command chat: \(p.modeChipForTests) \(store.count)" }
        // No selection, a prompt that doesn't need one: the prompt alone.
        Selection.testStub = { "" }
        p.runAICommand(AICommand(name: "Clip", prompt: "Say {uuid | uppercase} about {clipboard offset=99}"))
        if !(chat.messages.first?.content ?? "").hasPrefix("Say ") || (chat.messages.first?.content ?? "").contains("---") { return "no selection: \(chat.messages.first?.content ?? "-")" }
        _ = await answered()
        p.runAICommand(AICommand(name: "Needs", prompt: "Fix the text below"))
        if !(chat.messages.first?.content ?? "").hasPrefix("Say ") { return "a command ran without the selection it needs" }
        Selection.testStub = nil
        p.leaveAIForTests()
        if p.rootIndex.query("create ai command").first?.action != "cmd:aicmd-create" { return "no Create AI Command" }
        let commands = Settings.shared.data.aiCommands.count
        p.createAICommand()
        if p.modeChipForTests != "AI command name" || !p.answerPromptForTests("Haiku") || p.mode != .prompt || !p.answerPromptForTests("Rewrite the text below as a haiku") { return "create prompts" }
        guard let made = Settings.shared.data.aiCommands.last, Settings.shared.data.aiCommands.count == commands + 1, made.name == "Haiku",
              made.prompt == "Rewrite the text below as a haiku", made.model.isEmpty else { return "created: \(Settings.shared.data.aiCommands.last?.name ?? "-")" }
        if p.rootIndex.query("haiku").first?.action != "aicmd:" + made.id.uuidString { return "the new command isn't a root command" }

        // ---- 5.18: the Translator view (the AI path; on-device translation has its own check in --selftest) ----
        Translator.onDevice = false
        let french = Translator.languageName("fr")
        if !p.rootIndex.query("translate").contains(where: { $0.action == "cmd:translate" }) { return "no Translate command" }
        p.openTranslator()
        if p.aiViewForTests != .translate || p.modeChipForTests != "Translate" || p.placeholderForTests != "Text to translate into \(french)…" || p.translateTargetForTests != "fr" { return "translator: \(p.aiViewForTests) \(p.placeholderForTests)" }
        if p.actionsForTests().first != "Translate Clipboard [↵]" || !p.detailTextForTests().contains("Type or paste text") { return "empty translator: " + p.actionsForTests().joined(separator: ", ") }
        p.typeForTest("good night")
        if p.actionsForTests().first != "Translate [↵]" { return "before translating: \(p.actionsForTests().first ?? "-")" }
        p.translateNow()
        if p.footerForTests != "Translate · \(french) · translating…" { return "footer: " + p.footerForTests }
        if !(await until { p.detailTextForTests().contains("Bonjour (mock)") }) { return "translation timed out: " + p.detailTextForTests() }
        let translated = p.actionsForTests()
        if translated.first != "Copy Translation [↵]" || !(translated.dropFirst().first ?? "").hasSuffix("[⌘↵]") || !(translated.dropFirst().first ?? "").hasPrefix("Paste")
            || !translated.contains("Change Language… (\(french)) [⌘L]") || !translated.contains("Next Language [⇥]") || !translated.contains("Copy Original and Translation [⌘⇧C]") {
            return "translated actions: " + translated.joined(separator: ", ")
        }
        if !p.detailTextForTests().contains("Original good night") || p.footerForTests != "Translate · \(french)" { return "translator text: " + p.detailTextForTests() + " / " + p.footerForTests }
        // Typing again: the old translation isn't offered for the new text.
        p.typeForTest("good night all")
        if p.actionsForTests().first != "Translate [↵]" { return "a stale translation is offered" }
        p.typeForTest("good night")
        // ⇥: the next language; ⌘L: every language, the picked one remembered first.
        key(kVK_Tab, "\t")
        if p.translateTargetForTests != "es" { return "⇥: " + p.translateTargetForTests }
        if !(await until { p.detailTextForTests().contains("Hola (mock)") }) { return "Spanish: " + p.detailTextForTests() }
        key(kVK_ANSI_L, "l", .command)
        if p.aiViewForTests != .languages { return "⌘L" }
        let languages = p.aiRowsForTests()
        if languages.count < 50 || !languages[0].hasPrefix("Your languages> ") || !languages[1].hasSuffix("| es | Current") || !languages[2].hasPrefix("All languages> ") { return "languages: " + languages.prefix(3).joined(separator: " ; ") }
        p.typeForTest(Translator.languageName("de"))
        p.selectForTests(0)
        if !(p.aiRowsForTests().first ?? "").hasSuffix("| de | ") { return "language search: " + rows() }
        key(kVK_Return, "\r")
        if p.aiViewForTests != .translate || p.translateTargetForTests != "de" || p.queryForTests != "good night" || Settings.shared.data.translatorLanguages != ["de", "fr", "es"] {
            return "picked: \(p.aiViewForTests) \(p.translateTargetForTests) “\(p.queryForTests)” \(Settings.shared.data.translatorLanguages)"
        }
        // Esc in the language list goes back to the translator.
        key(kVK_ANSI_L, "l", .command)
        key(kVK_Escape, "\u{1b}")
        if p.aiViewForTests != .translate || p.queryForTests != "good night" { return "Esc in the language list" }
        // Opened on a text (Translate Selection): translated at once, not in the field.
        p.leaveAIForTests()
        Settings.shared.data.translatorLanguages = ["fr"]
        p.openTranslator("good night")
        if !p.queryForTests.isEmpty || !p.detailTextForTests().contains("Bonjour (mock)") || p.actionsForTests().first != "Copy Translation [↵]" { return "translate a given text: " + p.detailTextForTests() }
        if store.count != 1 { return "the translator saved a chat" }
        return nil
    }
}
