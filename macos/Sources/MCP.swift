// MCP client: tools from Model Context Protocol servers for Ask AI (Anthropic, OpenAI-compatible, Ollama).
// Stdio transport only: each enabled server is a process you configured (like Claude Desktop's
// mcpServers), started on first use and kept alive until quit. Messages are newline-delimited
// JSON-RPC 2.0. Servers run as you, unsandboxed, since they're your own commands. The model's tool
// calls ask first (↵ allow · ⌘↵ always · Esc deny) unless turned off in Settings → AI.
// Environment values (often tokens) live in secrets.json, never in settings.json.

import Foundation

struct MCPServerConfig: Codable, Equatable, Hashable, Identifiable {
    var id = UUID()
    var name: String
    var command: String
    var args: [String] = []
    var enabled = true

    var envKey: String { "mcp-env-\(id.uuidString)" }
    var env: [String: String] {
        get { SecretStore.get(envKey).flatMap { try? JSONDecoder().decode([String: String].self, from: Data($0.utf8)) } ?? [:] }
        nonmutating set {
            if newValue.isEmpty { SecretStore.set(envKey, nil) }
            else if let data = try? JSONEncoder().encode(newValue) { SecretStore.set(envKey, String(decoding: data, as: UTF8.self)) }
        }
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

/// One server process.
final class MCPClient: @unchecked Sendable { // pending/buffer/nextID are guarded by `lock`
    let config: MCPServerConfig
    private var process: Process?
    private var input: FileHandle?
    private var buffer = Data()
    private var pending: [Int: CheckedContinuation<[String: Any], Error>] = [:]
    private var nextID = 1
    private let lock = NSLock()
    private(set) var tools: [MCPTool] = []

    init(config: MCPServerConfig) { self.config = config }

    var isRunning: Bool { process?.isRunning == true }

    func start() async throws {
        guard !isRunning else { return }
        if let why = Settings.shared.policy.mcpBlockReason(config) { throw MCPError.failed(why) }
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
        _ = try await request("initialize", [
            "protocolVersion": "2025-06-18", "capabilities": [String: Any](),
            "clientInfo": ["name": "BetterPalette", "version": Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0"],
        ])
        notify("notifications/initialized")
        let list = try await request("tools/list", [:])
        tools = ((list["tools"] as? [[String: Any]]) ?? []).compactMap { t in
            guard let name = t["name"] as? String else { return nil }
            return MCPTool(serverID: config.id, server: config.name, name: name, description: t["description"] as? String ?? "",
                           schema: t["inputSchema"] as? [String: Any] ?? ["type": "object", "properties": [String: Any]()])
        }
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
        failAll("stopped")
    }

    // MARK: JSON-RPC

    private func request(_ method: String, _ params: [String: Any], timeout: TimeInterval = 30) async throws -> [String: Any] {
        let id = lock.withLock { () -> Int in nextID += 1; return nextID - 1 }
        let message: [String: Any] = ["jsonrpc": "2.0", "id": id, "method": method, "params": params]
        return try await withCheckedThrowingContinuation { (c: CheckedContinuation<[String: Any], Error>) in
            lock.withLock { pending[id] = c }
            write(message)
            DispatchQueue.global().asyncAfter(deadline: .now() + timeout) { [weak self] in
                self?.resolve(id, .failure(MCPError.failed("\(self?.config.name ?? "MCP") timed out on \(method)")))
            }
        }
    }

    private func notify(_ method: String) { write(["jsonrpc": "2.0", "method": method]) }

    private func write(_ message: [String: Any]) {
        guard let data = try? JSONSerialization.data(withJSONObject: message) else { return }
        input?.write(data + Data([0x0a]))
    }

    private func received(_ data: Data) {
        lock.lock()
        buffer.append(data)
        var lines: [Data] = []
        while let nl = buffer.firstIndex(of: 0x0a) {
            lines.append(buffer[buffer.startIndex..<nl])
            buffer.removeSubrange(buffer.startIndex...nl)
        }
        lock.unlock()
        for line in lines {
            guard let json = try? JSONSerialization.jsonObject(with: line) as? [String: Any] else { continue }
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
final class MCPHub {
    static let shared = MCPHub()
    private var clients: [UUID: MCPClient] = [:]
    private(set) var lastErrors: [String: String] = [:]

    var hasServers: Bool { !Self.runnable.isEmpty }

    /// Enabled servers a managed profile allows (MCPEnabled, AllowedMCPServers); the others never start.
    nonisolated static var runnable: [MCPServerConfig] {
        let policy = Settings.shared.policy
        return Settings.shared.data.mcpServers.filter { $0.enabled && policy.mcpBlockReason($0) == nil }
    }

    /// Starts enabled servers that aren't running (in parallel) and returns every tool.
    func tools() async -> [MCPTool] {
        let configs = Self.runnable
        for (id, client) in clients where !configs.contains(client.config) { client.stop(); clients[id] = nil }
        await withTaskGroup(of: Void.self) { group in
            for config in configs {
                let client = clients[config.id] ?? MCPClient(config: config)
                clients[config.id] = client
                guard !client.isRunning else { continue }
                group.addTask {
                    do { try await client.start(); await MainActor.run { self.lastErrors[config.name] = nil } }
                    catch { await MainActor.run { self.lastErrors[config.name] = error.localizedDescription } }
                }
            }
        }
        return configs.compactMap { clients[$0.id] }.filter(\.isRunning).flatMap(\.tools)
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
            guard let command = s["command"] as? String else { return nil } // remote (url) servers aren't supported
            return (MCPServerConfig(name: name, command: command, args: s["args"] as? [String] ?? []), s["env"] as? [String: String] ?? [:])
        }
    }
}
