// MCP client: tools from Model Context Protocol servers for Ask AI (Anthropic, OpenAI-compatible, Ollama).
// Stdio: each enabled server is a process you configured (like Claude Desktop's mcpServers), started on
// first use and kept alive until quit; messages are newline-delimited JSON-RPC 2.0. Servers run as you,
// unsandboxed, since they're your own commands. Remote servers (a URL instead of a command: streamable
// HTTP, or the older HTTP+SSE, with OAuth sign-in) go through MCPHTTP.swift and MCPOAuth.swift. The
// model's tool calls ask first (↵ allow · ⌘↵ always · Esc deny) unless turned off in Settings → AI.
// Environment values and headers (often tokens) live in secrets.json, never in settings.json.

import Foundation

struct MCPServerConfig: Codable, Equatable, Hashable, Identifiable {
    var id = UUID()
    var name: String
    var command: String
    var args: [String] = []
    var enabled = true
    /// A remote server's address (http or https; MCPHTTP.swift); empty for a stdio server.
    var url = ""

    init(id: UUID = UUID(), name: String, command: String = "", args: [String] = [], enabled: Bool = true, url: String = "") {
        self.id = id; self.name = name; self.command = command; self.args = args; self.enabled = enabled; self.url = url
    }

    // Tolerant: files from before `url` keep loading (the Windows build always writes every field).
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decodeIfPresent(UUID.self, forKey: .id) ?? UUID()
        name = try c.decodeIfPresent(String.self, forKey: .name) ?? "server"
        command = try c.decodeIfPresent(String.self, forKey: .command) ?? ""
        args = try c.decodeIfPresent([String].self, forKey: .args) ?? []
        enabled = try c.decodeIfPresent(Bool.self, forKey: .enabled) ?? true
        url = try c.decodeIfPresent(String.self, forKey: .url) ?? ""
    }

    var isRemote: Bool { !url.trimmingCharacters(in: .whitespaces).isEmpty }
    /// What a managed allow-list is matched against: the URL, or the command and its arguments.
    var commandLine: String { isRemote ? url.trimmingCharacters(in: .whitespaces) : ([command] + args).joined(separator: " ") }

    var envKey: String { "mcp-env-\(id.uuidString)" }
    var env: [String: String] {
        get { Self.secretMap(envKey) }
        nonmutating set { Self.setSecretMap(envKey, newValue) }
    }

    /// The headers sent with every request to a remote server (Authorization, an API key…), in secrets.json.
    var headersKey: String { "mcp-headers-\(id.uuidString)" }
    var headers: [String: String] {
        get { Self.secretMap(headersKey) }
        nonmutating set { Self.setSecretMap(headersKey, newValue) }
    }

    private static func secretMap(_ key: String) -> [String: String] {
        SecretStore.get(key).flatMap { try? JSONDecoder().decode([String: String].self, from: Data($0.utf8)) } ?? [:]
    }

    private static func setSecretMap(_ key: String, _ value: [String: String]) {
        if value.isEmpty { SecretStore.set(key, nil) }
        else if let data = try? JSONEncoder().encode(value) { SecretStore.set(key, String(decoding: data, as: UTF8.self)) }
    }
}

struct MCPTool {
    let serverID: UUID
    let server: String
    let name: String
    let description: String
    let schema: [String: Any]

    /// Provider-safe unique name: ^[a-zA-Z0-9_-]{1,64}$.
    var qualified: String {
        func clean(_ s: String) -> String { String(s.map { $0.isLetter && $0.isASCII || $0.isNumber || $0 == "_" || $0 == "-" ? $0 : "_" }) }
        return String((clean(server) + "__" + clean(name)).prefix(64))
    }
}

enum MCPError: LocalizedError {
    case failed(String)
    var errorDescription: String? { if case .failed(let s) = self { return s }; return nil }
}

/// One server: a process (stdio), or a remote one over HTTP (MCPHTTP.swift) when it has a URL.
final class MCPClient: @unchecked Sendable { // pending/buffer/nextID are guarded by `lock`
    let config: MCPServerConfig
    private var process: Process?
    private var input: FileHandle?
    private var remote: MCPHTTP?
    private var buffer = Data()
    private var pending: [Int: CheckedContinuation<[String: Any], Error>] = [:]
    private var nextID = 1
    private let lock = NSLock()
    private(set) var tools: [MCPTool] = []

    init(config: MCPServerConfig) { self.config = config }

    var isRunning: Bool { remote.map(\.isOpen) ?? (process?.isRunning == true) }

    /// "stdio", "streamable HTTP" or "HTTP+SSE" (Settings shows it).
    var transport: String { remote?.kind ?? "stdio" }

    func start() async throws {
        guard !isRunning else { return }
        if let why = Settings.shared.policy.mcpBlockReason(config) { throw MCPError.failed(why) }
        if config.isRemote { try startRemote() } else { try startProcess() }
        let hello = try await request("initialize", [
            "protocolVersion": "2025-06-18", "capabilities": [String: Any](),
            "clientInfo": ["name": "BetterPalette", "version": Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0"],
        ])
        remote?.protocolVersion = hello["protocolVersion"] as? String ?? "2025-06-18"
        await notify("notifications/initialized")
        let list = try await request("tools/list", [:])
        tools = ((list["tools"] as? [[String: Any]]) ?? []).compactMap { t in
            guard let name = t["name"] as? String else { return nil }
            return MCPTool(serverID: config.id, server: config.name, name: name, description: t["description"] as? String ?? "",
                           schema: t["inputSchema"] as? [String: Any] ?? ["type": "object", "properties": [String: Any]()])
        }
    }

    /// A remote server: nothing is sent until the handshake's first request.
    private func startRemote() throws {
        let text = config.url.trimmingCharacters(in: .whitespaces)
        guard let url = URL(string: text), let scheme = url.scheme?.lowercased(), ["http", "https"].contains(scheme), url.host != nil else {
            throw MCPError.failed("\(config.name): \(text) isn't an http or https address")
        }
        remote?.close()
        remote = MCPHTTP(name: config.name, url: url, headers: config.headers, oauth: config,
                         received: { [weak self] data in self?.handle(data) },
                         closed: { [weak self] reason in self?.failAll(reason) })
    }

    private func startProcess() throws {
        guard !config.command.trimmingCharacters(in: .whitespaces).isEmpty else { throw MCPError.failed("\(config.name) has no command") }
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        p.arguments = [config.command] + config.args
        var env = ProcessInfo.processInfo.environment
        let home = NSHomeDirectory()
        env["PATH"] = ["/opt/homebrew/bin", "/usr/local/bin", "\(home)/.local/bin", "\(home)/.cargo/bin", env["PATH"] ?? "/usr/bin:/bin"].joined(separator: ":")
        for (k, v) in config.env { env[k] = v }
        p.environment = env
        p.currentDirectoryURL = URL(fileURLWithPath: home)
        let stdin = Pipe(), stdout = Pipe()
        p.standardInput = stdin
        p.standardOutput = stdout
        p.standardError = FileHandle.nullDevice
        stdout.fileHandleForReading.readabilityHandler = { [weak self] h in
            let data = h.availableData
            if data.isEmpty { h.readabilityHandler = nil; self?.failAll("\(self?.config.name ?? "MCP server") exited"); return }
            self?.received(data)
        }
        p.terminationHandler = { [weak self] _ in self?.failAll("\(self?.config.name ?? "MCP server") exited") }
        try p.run()
        process = p
        input = stdin.fileHandleForWriting
    }

    /// Calls a tool; returns its text content (other content types are summarised).
    func call(_ name: String, arguments: [String: Any]) async throws -> (text: String, isError: Bool) {
        let result = try await request("tools/call", ["name": name, "arguments": arguments], timeout: 120)
        let parts = (result["content"] as? [[String: Any]] ?? []).map { c -> String in
            switch c["type"] as? String {
            case "text": return c["text"] as? String ?? ""
            case "resource": return ((c["resource"] as? [String: Any])?["text"] as? String) ?? "[resource]"
            case let type?: return "[\(type) content]"
            default: return ""
            }
        }
        var text = parts.joined(separator: "\n")
        if text.isEmpty, let structured = result["structuredContent"], let data = try? JSONSerialization.data(withJSONObject: structured) {
            text = String(decoding: data, as: UTF8.self)
        }
        return (String(text.prefix(40_000)), result["isError"] as? Bool ?? false)
    }

    func stop() {
        process?.terminate()
        process = nil
        remote?.close()
        remote = nil
        failAll("stopped")
    }

    // MARK: JSON-RPC

    private func request(_ method: String, _ params: [String: Any], timeout: TimeInterval = 30) async throws -> [String: Any] {
        let id = lock.withLock { () -> Int in nextID += 1; return nextID - 1 }
        let message: [String: Any] = ["jsonrpc": "2.0", "id": id, "method": method, "params": params]
        let remote = self.remote
        let name = config.name
        return try await withCheckedThrowingContinuation { (c: CheckedContinuation<[String: Any], Error>) in
            lock.withLock { pending[id] = c }
            if let remote {
                // The POST and the wait for its reply share the time limit (the reply may be in the POST's own stream).
                Task.detached { [weak self] in
                    do { try await remote.send(message) }
                    catch let error as MCPError { self?.resolve(id, .failure(error)) }
                    catch { self?.resolve(id, .failure(MCPError.failed("\(name): \(error.localizedDescription)"))) }
                }
            } else {
                write(message)
            }
            DispatchQueue.global().asyncAfter(deadline: .now() + timeout) { [weak self] in
                self?.resolve(id, .failure(MCPError.failed("\(self?.config.name ?? "MCP") timed out on \(method)")))
            }
        }
    }

    private func notify(_ method: String) async {
        let message: [String: Any] = ["jsonrpc": "2.0", "method": method]
        if let remote { try? await remote.send(message) } else { write(message) } // a notification has no reply to miss
    }

    private func write(_ message: [String: Any]) {
        if let remote {
            // Only replies to the server's own requests come this way; nothing waits for them.
            Task.detached { try? await remote.send(message) }
            return
        }
        guard let data = try? JSONSerialization.data(withJSONObject: message) else { return }
        input?.write(data + Data([0x0a]))
    }

    /// Stdio: bytes as they come, split at new lines.
    private func received(_ data: Data) {
        lock.lock()
        buffer.append(data)
        var lines: [Data] = []
        while let nl = buffer.firstIndex(of: 0x0a) {
            lines.append(buffer[buffer.startIndex..<nl])
            buffer.removeSubrange(buffer.startIndex...nl)
        }
        lock.unlock()
        lines.forEach(handle)
    }

    /// One JSON-RPC message (or a batch of them).
    private func handle(_ data: Data) {
        guard let any = try? JSONSerialization.jsonObject(with: data) else { return } // a log line on stdout: not ours
        for json in (any as? [[String: Any]]) ?? [any as? [String: Any]].compactMap({ $0 }) {
            if let id = json["id"] as? Int, json["method"] == nil {
                if let error = json["error"] as? [String: Any] {
                    resolve(id, .failure(MCPError.failed(error["message"] as? String ?? "MCP error")))
                } else {
                    resolve(id, .success(json["result"] as? [String: Any] ?? [:]))
                }
            } else if let id = json["id"], let method = json["method"] as? String {
                // Server → client requests (sampling, roots…) aren't supported: say so instead of hanging it.
                write(["jsonrpc": "2.0", "id": id, "error": ["code": -32601, "message": "\(method) not supported by BetterPalette"]])
            }
        }
    }

    private func resolve(_ id: Int, _ result: Result<[String: Any], Error>) {
        lock.lock()
        let c = pending.removeValue(forKey: id)
        lock.unlock()
        c?.resume(with: result)
    }

    private func failAll(_ reason: String) {
        lock.lock()
        let all = pending
        pending = [:]
        lock.unlock()
        for c in all.values { c.resume(throwing: MCPError.failed(reason)) }
    }
}

/// All configured servers. Main actor: the chat's tool loop runs there too.
@MainActor
final class MCPHub: ObservableObject {
    static let shared = MCPHub()
    private var clients: [UUID: MCPClient] = [:]
    @Published private(set) var lastErrors: [String: String] = [:]
    /// Bumped when a server connects or stops (Settings redraws its status lines).
    @Published private(set) var revision = 0

    var hasServers: Bool { !Self.runnable.isEmpty }

    /// Enabled servers with a command or a URL that a managed profile allows (MCPEnabled, AllowedMCPServers,
    /// matched against a remote server's URL); the others never start.
    nonisolated static var runnable: [MCPServerConfig] {
        let policy = Settings.shared.policy
        return Settings.shared.data.mcpServers.filter {
            $0.enabled && ($0.isRemote || !$0.command.trimmingCharacters(in: .whitespaces).isEmpty) && policy.mcpBlockReason($0) == nil
        }
    }

    /// Starts enabled servers that aren't running (in parallel) and returns every tool. `only`: just that one
    /// (Settings' Connect, enabled or not).
    func tools(only: MCPServerConfig? = nil) async -> [MCPTool] {
        var configs = only.map { [$0] } ?? Self.runnable
        if only == nil {
            for (id, client) in clients where !configs.contains(client.config) { client.stop(); clients[id] = nil }
        }
        // A managed policy wins: MCP switched off, or a server (its command line, or its URL) off the allow-list.
        for config in configs {
            guard let why = Settings.shared.policy.mcpBlockReason(config) else { continue }
            clients.removeValue(forKey: config.id)?.stop()
            lastErrors[config.name] = why
        }
        configs.removeAll { Settings.shared.policy.mcpBlockReason($0) != nil }
        await withTaskGroup(of: Void.self) { group in
            for config in configs {
                if let old = clients[config.id], old.config != config { old.stop(); clients[config.id] = nil }
                let client = clients[config.id] ?? MCPClient(config: config)
                clients[config.id] = client
                guard !client.isRunning else { continue }
                group.addTask {
                    do { try await client.start(); await MainActor.run { self.lastErrors[config.name] = nil } }
                    catch {
                        client.stop()
                        await MainActor.run { self.lastErrors[config.name] = error.localizedDescription }
                    }
                }
            }
        }
        revision += 1
        return configs.compactMap { clients[$0.id] }.filter(\.isRunning).flatMap(\.tools)
    }

    /// A server's state for Settings: connected with its tools, its last error, or not started.
    func status(_ config: MCPServerConfig) -> (running: Bool, tools: [MCPTool], error: String?) {
        let client = clients[config.id]
        let running = client?.isRunning == true && client?.config == config
        return (running, running ? client!.tools : [], lastErrors[config.name])
    }

    /// "stdio", "streamable HTTP" or "HTTP+SSE" for a connected server, else nil.
    func transport(_ config: MCPServerConfig) -> String? { clients[config.id].flatMap { $0.isRunning ? $0.transport : nil } }

    /// The status line Settings shows: connected (over which transport, signed in or not) with a line per tool.
    func statusText(_ config: MCPServerConfig) -> String {
        let (running, tools, error) = status(config)
        if running {
            let head = config.isRemote ? "Connected · \(transport(config) ?? "HTTP")\(MCPOAuth.statusSuffix(config))" : "Running"
            func line(_ t: String) -> String {
                let one = t.replacingOccurrences(of: "\n", with: " ").trimmingCharacters(in: .whitespaces)
                return one.count > 90 ? String(one.prefix(89)) + "…" : one
            }
            return "\(head) · \(tools.count) tool\(tools.count == 1 ? "" : "s")"
                + tools.prefix(40).map { "\n• \($0.name)" + ($0.description.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "" : ": " + line($0.description)) }.joined()
                + (tools.count > 40 ? "\n… and \(tools.count - 40) more" : "")
        }
        if let error { return "⚠️ " + error }
        if !config.enabled { return "Off" }
        return config.isRemote ? "Connects when Ask AI needs it (Connect to try it now)" : "Starts when Ask AI needs it (Connect to try it now)"
    }

    /// Stops one server (its headers or sign-in changed, or it was removed); it starts again when next needed.
    func stop(_ id: UUID) {
        clients.removeValue(forKey: id)?.stop()
        revision += 1
    }

    func call(_ tool: MCPTool, arguments: [String: Any]) async throws -> (text: String, isError: Bool) {
        guard let client = clients[tool.serverID], client.isRunning else { throw MCPError.failed("\(tool.server) isn't running") }
        return try await client.call(tool.name, arguments: arguments)
    }

    func stopAll() { clients.values.forEach { $0.stop() }; clients = [:] }

    /// Claude Desktop's `mcpServers`, so servers you already use come over in one click.
    static func importFromClaudeDesktop() -> [(MCPServerConfig, [String: String])] {
        let url = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/Claude/claude_desktop_config.json")
        guard let data = try? Data(contentsOf: url), let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let servers = json["mcpServers"] as? [String: [String: Any]] else { return [] }
        return servers.sorted { $0.key < $1.key }.compactMap { name, s in
            guard let command = s["command"] as? String else { return nil } // add remote ones with Add Remote Server
            return (MCPServerConfig(name: name, command: command, args: s["args"] as? [String] ?? []), s["env"] as? [String: String] ?? [:])
        }
    }
}
