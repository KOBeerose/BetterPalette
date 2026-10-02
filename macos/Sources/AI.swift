// Ask AI: bring your own provider. Off until configured in Settings → AI.
// Ollama runs locally (nothing leaves the Mac); OpenAI-compatible and Anthropic send the chat to
// that provider. API keys live in secrets.json (owner-only), never in settings.json.

import Foundation
#if canImport(FoundationModels)
import FoundationModels
#endif

enum AIProvider: String, Codable, CaseIterable, Identifiable {
    case none, apple, ollama, openai, anthropic
    var id: String { rawValue }
    var label: String {
        switch self {
        case .none: "Off"
        case .apple: "Apple Intelligence (on-device)"
        case .ollama: "Ollama (local)"
        case .openai: "OpenAI-compatible"
        case .anthropic: "Anthropic"
        }
    }
    var defaultBaseURL: String {
        switch self {
        case .none, .apple: ""
        case .ollama: "http://localhost:11434"
        case .openai: "https://api.openai.com/v1"
        case .anthropic: "https://api.anthropic.com"
        }
    }
    var defaultModel: String {
        switch self {
        case .none, .apple: ""
        case .ollama: "llama3.2"
        case .openai: "gpt-4o-mini"
        case .anthropic: "claude-sonnet-5-5"
        }
    }
    var needsKey: Bool { self == .openai || self == .anthropic }
    var needsEndpoint: Bool { self == .ollama || self == .openai || self == .anthropic }

    /// Apple's on-device model (macOS 26+, Apple Intelligence on). Free, private, no download.
    static var appleAvailable: Bool {
        #if canImport(FoundationModels)
        if #available(macOS 26, *) { if case .available = SystemLanguageModel.default.availability { return true } }
        #endif
        return false
    }
}

struct ChatMessage {
    let role: String
    var content: String
    /// PNGs sent with this message (screen awareness); base64 on the wire.
    var images: [Data] = []

    /// This message in a provider's format, images included.
    func wire(_ provider: AIProvider) -> [String: Any] {
        guard !images.isEmpty else { return ["role": role, "content": content] }
        let b64 = images.map { $0.base64EncodedString() }
        switch provider {
        case .anthropic:
            return ["role": role, "content": b64.map { ["type": "image", "source": ["type": "base64", "media_type": "image/png", "data": $0]] as [String: Any] }
                + [["type": "text", "text": content]]]
        case .openai:
            return ["role": role, "content": [["type": "text", "text": content] as [String: Any]]
                + b64.map { ["type": "image_url", "image_url": ["url": "data:image/png;base64," + $0]] as [String: Any] }]
        default: // Ollama: an `images` array on the message
            return ["role": role, "content": content, "images": b64]
        }
    }
}

final class AIChat {
    private(set) var messages: [ChatMessage] = []
    private var task: Task<Void, Never>?
    var isStreaming: Bool { task != nil }
    var system = "You are the assistant inside BetterPalette, a keyboard launcher. Answer concisely; use Markdown sparingly."
    /// The custom agent this chat runs as (its instructions, model, skills and tools), or nil for plain Ask AI.
    var agent: AIAgent?
    /// Screenshots waiting to go with the next question ("Ask AI About Screen…").
    var attachments: [Data] = []

    /// A tool call waiting for your OK (shown in the chat; ↵ allow · ⌘↵ always · Esc deny).
    struct PendingApproval { let title: String; let detail: String; fileprivate let resolve: (Bool, Bool) -> Void }
    private(set) var pendingApproval: PendingApproval?

    func answerApproval(_ allowed: Bool, always: Bool = false) { pendingApproval?.resolve(allowed, always) }

    func reset() {
        answerApproval(false)
        task?.cancel()
        task = nil
        messages = []
        appleSession = nil
    }

    /// Apple's session keeps its own transcript, so follow-up questions have context.
    private var appleSession: AnyObject?

    /// Sends `prompt`, streaming the answer. `update` runs on the main queue for every chunk and at the end.
    func send(_ prompt: String, override: (provider: AIProvider, base: String, model: String)? = nil, update: @escaping () -> Void) {
        var s = Settings.shared.data
        if let override { s.aiProvider = override.provider; s.aiBaseURL = override.base; s.aiModel = override.model }
        if let agent, !agent.model.isEmpty { s.aiModel = agent.model }
        (s.aiBaseURL, s.aiModel) = Settings.shared.policy.aiEndpoint(base: s.aiBaseURL, model: s.aiModel)
        guard s.aiProvider != .none || Settings.shared.policy.aiEnabled == false else { return }
        answerApproval(false)
        task?.cancel()
        messages.append(ChatMessage(role: "user", content: prompt, images: attachments))
        attachments = []
        // Managed settings: nothing goes to a provider the organization turned off or didn't allow.
        if let why = Settings.shared.policy.aiBlockReason(s.aiProvider) {
            messages.append(ChatMessage(role: "assistant", content: "⚠️ \(why)"))
            update()
            return
        }
        if s.aiProvider == .apple, !(messages.last?.images.isEmpty ?? true) {
            messages.append(ChatMessage(role: "assistant", content: "⚠️ Apple's on-device model can't see images. Pick Anthropic, an OpenAI-compatible provider or an Ollama vision model in Settings → AI."))
            update()
            return
        }
        messages.append(ChatMessage(role: "assistant", content: ""))
        let history = Array(messages.dropLast())
        var system = self.system
        if let agent, !agent.instructions.isEmpty { system += "\n\nYou are \(agent.name). " + agent.instructions }
        system += AIMemory.systemAddition()
        if s.aiProvider == .apple {
            sendApple(prompt, system: system, update: update)
            return
        }
        let useMCP = (agent?.useMCP ?? true) && !MCPHub.runnable.isEmpty
        let skills = (agent?.useSkills ?? true) ? Skills.enabled : []
        let useTools = override == nil && [.anthropic, .openai, .ollama].contains(s.aiProvider) && (useMCP || !skills.isEmpty || s.aiMemory)
        // Runs on the main actor: network waits suspend it, and all chat state stays on one thread.
        task = Task { @MainActor [weak self] in
            var last = Date.distantPast
            do {
                // MCP tools: a non-streamed tool loop; without tools, the usual stream.
                if useTools {
                    var tools = useMCP ? await MCPHub.shared.tools() : []
                    if !skills.isEmpty { tools.append(Skills.tool(for: skills)) }
                    if s.aiMemory { tools.append(AIMemory.tool) }
                    if !tools.isEmpty {
                        try await self?.runToolLoop(s, tools: tools, system: system, history: history, update: update)
                        self?.task = nil
                        update()
                        return
                    }
                }
                let request = try Self.request(provider: s.aiProvider, base: s.aiBaseURL.isEmpty ? s.aiProvider.defaultBaseURL : s.aiBaseURL,
                                               model: s.aiModel.isEmpty ? s.aiProvider.defaultModel : s.aiModel,
                                               system: system, history: history)
                let (bytes, response) = try await URLSession.shared.bytes(for: request)
                if let http = response as? HTTPURLResponse, http.statusCode != 200 {
                    var body = ""
                    for try await line in bytes.lines { body += line; if body.count > 400 { break } }
                    throw NSError(domain: "AI", code: http.statusCode, userInfo: [NSLocalizedDescriptionKey: "HTTP \(http.statusCode): \(body.prefix(300))"])
                }
                for try await line in bytes.lines {
                    guard let chunk = Self.parse(line: line, provider: s.aiProvider), !chunk.isEmpty else { continue }
                    self?.appendToAnswer(chunk)
                    // Redraw at most ~30 times a second while streaming.
                    if Date().timeIntervalSince(last) > 0.033 { last = Date(); update() }
                }
            } catch is CancellationError {
            } catch {
                self?.appendToAnswer("\n\n⚠️ \(error.localizedDescription)")
            }
            self?.task = nil
            update()
        }
    }

    private func sendApple(_ prompt: String, system: String, update: @escaping () -> Void) {
        #if canImport(FoundationModels)
        if #available(macOS 26, *) {
            // A session answering already (a previous, cancelled question) traps if asked again: start a fresh one.
            var session = (appleSession as? LanguageModelSession) ?? LanguageModelSession(instructions: system)
            if session.isResponding { session = LanguageModelSession(instructions: system) }
            appleSession = session
            task = Task { @MainActor [weak self] in
                var last = Date.distantPast
                do {
                    // Each streamed element is the answer so far (a snapshot, not a delta).
                    for try await partial in session.streamResponse(to: prompt) {
                        self?.setAnswer(partial.content)
                        if Date().timeIntervalSince(last) > 0.033 { last = Date(); update() }
                    }
                } catch is CancellationError {
                } catch {
                    self?.appendToAnswer("\n\n⚠️ \(error.localizedDescription)")
                }
                self?.task = nil
                update()
            }
            return
        }
        #endif
        appendToAnswer("⚠️ Apple Intelligence needs macOS 26 with Apple Intelligence turned on.")
        update()
    }

    private func setAnswer(_ text: String) {
        guard !messages.isEmpty else { return }
        messages[messages.count - 1].content = text
    }

    private func appendToAnswer(_ text: String) {
        guard !messages.isEmpty else { return }
        messages[messages.count - 1].content += text
    }

    var lastAnswer: String { messages.last { $0.role == "assistant" }?.content ?? "" }

    /// One question, one answer, no history or streaming (translation and other quick helpers).
    @MainActor
    static func quick(_ prompt: String, system: String = "You are a precise assistant. Follow the instruction exactly.") async throws -> String {
        var s = Settings.shared.data
        if let why = Settings.shared.policy.aiBlockReason(s.aiProvider) { throw MCPError.failed(why) }
        (s.aiBaseURL, s.aiModel) = Settings.shared.policy.aiEndpoint(base: s.aiBaseURL, model: s.aiModel)
        if s.aiProvider == .apple {
            #if canImport(FoundationModels)
            if #available(macOS 26, *) {
                return try await LanguageModelSession(instructions: system).respond(to: prompt).content.trimmingCharacters(in: .whitespacesAndNewlines)
            }
            #endif
            throw MCPError.failed("Apple Intelligence needs macOS 26")
        }
        let request = try toolRequest(provider: s.aiProvider, base: s.aiBaseURL.isEmpty ? s.aiProvider.defaultBaseURL : s.aiBaseURL,
                                      model: s.aiModel.isEmpty ? s.aiProvider.defaultModel : s.aiModel, system: system,
                                      wire: [["role": "user", "content": prompt]], tools: [])
        let (data, _) = try await URLSession.shared.data(for: request)
        guard let json = try JSONSerialization.jsonObject(with: data) as? [String: Any], let turn = parseToolTurn(json, provider: s.aiProvider) else {
            throw MCPError.failed("Unexpected response")
        }
        return turn.text.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    // MARK: MCP tool loop

    struct ToolCall { let id: String; let name: String; let arguments: [String: Any] }
    struct ToolTurn { let text: String; let calls: [ToolCall]; let assistantMessage: [String: Any] }

    @MainActor
    private func runToolLoop(_ s: SettingsData, tools: [MCPTool], system: String, history: [ChatMessage], update: @escaping () -> Void) async throws {
        let provider = s.aiProvider
        let base = s.aiBaseURL.isEmpty ? provider.defaultBaseURL : s.aiBaseURL
        let model = s.aiModel.isEmpty ? provider.defaultModel : s.aiModel
        var wire: [[String: Any]] = history.map { $0.wire(provider) }
        let byName = Dictionary(tools.map { ($0.qualified, $0) }, uniquingKeysWith: { a, _ in a })
        let toolSystem = system + " You can call tools from the user's MCP servers when they help; say briefly what you found."
        for _ in 0..<8 {
            try Task.checkCancellation()
            let request = try Self.toolRequest(provider: provider, base: base, model: model, system: toolSystem, wire: wire, tools: tools)
            let (data, response) = try await URLSession.shared.data(for: request)
            if let http = response as? HTTPURLResponse, http.statusCode != 200 {
                throw MCPError.failed("HTTP \(http.statusCode): \(String(decoding: data.prefix(300), as: UTF8.self))")
            }
            guard let json = try JSONSerialization.jsonObject(with: data) as? [String: Any], let turn = Self.parseToolTurn(json, provider: provider) else {
                throw MCPError.failed("Unexpected response from \(provider.label)")
            }
            if !turn.text.isEmpty { appendToAnswer(turn.text); update() }
            if turn.calls.isEmpty { return }
            wire.append(turn.assistantMessage)
            var anthropicResults: [[String: Any]] = []
            for call in turn.calls {
                var text = "Unknown tool \(call.name)", isError = true
                if let tool = byName[call.name], tool.serverID == Skills.toolServerID {
                    // Reading a skill file needs no approval.
                    let name = call.arguments["name"] as? String ?? ""
                    text = Skills.load(name)
                    isError = text.hasPrefix("No skill named")
                    appendToAnswer("\n\n📘 Using skill \(name)\n\n")
                    update()
                } else if let tool = byName[call.name], tool.serverID == AIMemory.toolServerID {
                    let fact = call.arguments["fact"] as? String ?? ""
                    AIMemory.shared.add(fact)
                    text = "Saved."
                    isError = false
                    appendToAnswer("\n\n🧠 Remembered: \(fact)\n\n")
                    update()
                } else if let tool = byName[call.name] {
                    let args = (try? JSONSerialization.data(withJSONObject: call.arguments, options: [.sortedKeys])).map { String(decoding: $0, as: UTF8.self) } ?? "{}"
                    appendToAnswer("\n\n🔧 \(tool.server) · \(tool.name)")
                    update()
                    let live = Settings.shared.data
                    let allowed = !live.mcpConfirm || live.mcpAlwaysAllow.contains(tool.qualified)
                        ? true : await approve(title: "\(tool.server) · \(tool.name)", detail: String(args.prefix(400)), key: tool.qualified, update: update)
                    if !allowed {
                        text = "The user declined this tool call."
                        appendToAnswer(" — declined")
                    } else {
                        do {
                            (text, isError) = try await MCPHub.shared.call(tool, arguments: call.arguments)
                            appendToAnswer(isError ? " — returned an error" : " ✓")
                        } catch {
                            text = error.localizedDescription
                            appendToAnswer(" — failed: \(text)")
                        }
                    }
                    appendToAnswer("\n\n")
                    update()
                }
                switch provider {
                case .anthropic: anthropicResults.append(["type": "tool_result", "tool_use_id": call.id, "content": text, "is_error": isError])
                case .openai: wire.append(["role": "tool", "tool_call_id": call.id, "content": text])
                default: wire.append(["role": "tool", "content": text, "tool_name": call.name])
                }
            }
            if provider == .anthropic { wire.append(["role": "user", "content": anthropicResults]) }
        }
        appendToAnswer("\n\n⚠️ Stopped after 8 rounds of tool calls.")
    }

    @MainActor
    private func approve(title: String, detail: String, key: String, update: @escaping () -> Void) async -> Bool {
        await withCheckedContinuation { c in
            pendingApproval = PendingApproval(title: title, detail: detail) { [weak self] allowed, always in
                guard self?.pendingApproval != nil else { return }
                self?.pendingApproval = nil
                if allowed && always && !Settings.shared.data.mcpAlwaysAllow.contains(key) { Settings.shared.data.mcpAlwaysAllow.append(key) }
                c.resume(returning: allowed)
            }
            update()
        }
    }

    static func toolRequest(provider: AIProvider, base: String, model: String, system: String, wire: [[String: Any]], tools: [MCPTool]) throws -> URLRequest {
        let trimmed = base.hasSuffix("/") ? String(base.dropLast()) : base
        var headers = ["Content-Type": "application/json"]
        let functions = tools.map { ["type": "function", "function": ["name": $0.qualified, "description": String($0.description.prefix(1024)), "parameters": $0.schema]] as [String: Any] }
        var body: [String: Any]
        let url: URL?
        switch provider {
        case .anthropic:
            url = URL(string: trimmed + "/v1/messages")
            body = ["model": model, "max_tokens": 4096, "system": system, "messages": wire]
            if !tools.isEmpty { body["tools"] = tools.map { ["name": $0.qualified, "description": String($0.description.prefix(1024)), "input_schema": $0.schema] as [String: Any] } }
            headers["x-api-key"] = SecretStore.get("ai-api-key") ?? ""
            headers["anthropic-version"] = "2023-06-01"
        case .openai:
            url = URL(string: trimmed + "/chat/completions")
            body = ["model": model, "messages": [["role": "system", "content": system]] + wire]
            if !tools.isEmpty { body["tools"] = functions }
            headers["Authorization"] = "Bearer \(SecretStore.get("ai-api-key") ?? "")"
        case .ollama:
            url = URL(string: trimmed + "/api/chat")
            body = ["model": model, "stream": false, "messages": [["role": "system", "content": system]] + wire]
            if !tools.isEmpty { body["tools"] = functions }
        case .none, .apple:
            throw MCPError.failed("Tools need Anthropic, an OpenAI-compatible provider or Ollama")
        }
        guard let url else { throw MCPError.failed("Bad base URL \(base)") }
        var r = URLRequest(url: url, timeoutInterval: 180)
        r.httpMethod = "POST"
        for (k, v) in headers { r.setValue(v, forHTTPHeaderField: k) }
        r.httpBody = try JSONSerialization.data(withJSONObject: body)
        return r
    }

    /// A non-streamed reply → its text, tool calls, and the assistant message to send back verbatim.
    static func parseToolTurn(_ json: [String: Any], provider: AIProvider) -> ToolTurn? {
        func object(_ v: Any?) -> [String: Any] {
            if let d = v as? [String: Any] { return d }
            if let s = v as? String, let d = try? JSONSerialization.jsonObject(with: Data(s.utf8)) as? [String: Any] { return d }
            return [:]
        }
        switch provider {
        case .anthropic:
            guard let content = json["content"] as? [[String: Any]] else { return nil }
            let text = content.filter { $0["type"] as? String == "text" }.compactMap { $0["text"] as? String }.joined()
            let calls = content.filter { $0["type"] as? String == "tool_use" }.compactMap { b -> ToolCall? in
                guard let id = b["id"] as? String, let name = b["name"] as? String else { return nil }
                return ToolCall(id: id, name: name, arguments: object(b["input"]))
            }
            return ToolTurn(text: text, calls: calls, assistantMessage: ["role": "assistant", "content": content])
        case .openai, .ollama:
            let message = provider == .openai ? ((json["choices"] as? [[String: Any]])?.first?["message"] as? [String: Any]) : json["message"] as? [String: Any]
            guard let message else { return nil }
            let calls = (message["tool_calls"] as? [[String: Any]] ?? []).compactMap { c -> ToolCall? in
                guard let f = c["function"] as? [String: Any], let name = f["name"] as? String else { return nil }
                return ToolCall(id: c["id"] as? String ?? UUID().uuidString, name: name, arguments: object(f["arguments"]))
            }
            var echo: [String: Any] = ["role": "assistant", "content": message["content"] as? String ?? ""]
            if let raw = message["tool_calls"] { echo["tool_calls"] = raw }
            return ToolTurn(text: message["content"] as? String ?? "", calls: calls, assistantMessage: echo)
        case .none, .apple: return nil
        }
    }

    // MARK: Wire formats

    private static func request(provider: AIProvider, base: String, model: String, system: String, history: [ChatMessage]) throws -> URLRequest {
        let trimmed = base.hasSuffix("/") ? String(base.dropLast()) : base
        let turns = history.map { $0.wire(provider) }
        var body: [String: Any]
        var url: URL?
        var headers = ["Content-Type": "application/json"]
        switch provider {
        case .ollama:
            url = URL(string: trimmed + "/api/chat")
            body = ["model": model, "stream": true, "messages": [["role": "system", "content": system]] + turns]
        case .openai:
            url = URL(string: trimmed + "/chat/completions")
            body = ["model": model, "stream": true, "messages": [["role": "system", "content": system]] + turns]
            headers["Authorization"] = "Bearer \(SecretStore.get("ai-api-key") ?? "")"
        case .anthropic:
            url = URL(string: trimmed + "/v1/messages")
            body = ["model": model, "stream": true, "max_tokens": 2048, "system": system, "messages": turns]
            headers["x-api-key"] = SecretStore.get("ai-api-key") ?? ""
            headers["anthropic-version"] = "2023-06-01"
        case .none, .apple:
            throw NSError(domain: "AI", code: 0, userInfo: [NSLocalizedDescriptionKey: "AI is off"])
        }
        guard let url else { throw NSError(domain: "AI", code: 0, userInfo: [NSLocalizedDescriptionKey: "Bad base URL \(base)"]) }
        var r = URLRequest(url: url, timeoutInterval: 120)
        r.httpMethod = "POST"
        for (k, v) in headers { r.setValue(v, forHTTPHeaderField: k) }
        r.httpBody = try JSONSerialization.data(withJSONObject: body)
        return r
    }

    /// One streamed line → text delta. Ollama sends NDJSON; OpenAI and Anthropic send SSE "data:" lines.
    static func parse(line: String, provider: AIProvider) -> String? {
        var payload = line.trimmingCharacters(in: .whitespaces)
        if provider != .ollama {
            guard payload.hasPrefix("data:") else { return nil }
            payload = payload.dropFirst(5).trimmingCharacters(in: .whitespaces)
            if payload == "[DONE]" { return nil }
        }
        guard let data = payload.data(using: .utf8), let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        switch provider {
        case .ollama: return (json["message"] as? [String: Any])?["content"] as? String
        case .openai: return (((json["choices"] as? [[String: Any]])?.first)?["delta"] as? [String: Any])?["content"] as? String
        case .anthropic:
            guard json["type"] as? String == "content_block_delta" else { return nil }
            return (json["delta"] as? [String: Any])?["text"] as? String
        case .none, .apple: return nil
        }
    }
}
