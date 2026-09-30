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

struct ChatMessage { let role: String; var content: String }

final class AIChat {
    private(set) var messages: [ChatMessage] = []
    private var task: Task<Void, Never>?
    var isStreaming: Bool { task != nil }
    private let system = "You are the assistant inside BetterPalette, a keyboard launcher. Answer concisely; use Markdown sparingly."

    func reset() {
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
        guard s.aiProvider != .none else { return }
        task?.cancel()
        messages.append(ChatMessage(role: "user", content: prompt))
        messages.append(ChatMessage(role: "assistant", content: ""))
        let history = Array(messages.dropLast())
        let system = self.system
        if s.aiProvider == .apple {
            sendApple(prompt, system: system, update: update)
            return
        }
        // Runs on the main actor: network waits suspend it, and all chat state stays on one thread.
        task = Task { @MainActor [weak self] in
            var last = Date.distantPast
            do {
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
            let session = (appleSession as? LanguageModelSession) ?? LanguageModelSession(instructions: system)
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

    // MARK: Wire formats

    private static func request(provider: AIProvider, base: String, model: String, system: String, history: [ChatMessage]) throws -> URLRequest {
        let trimmed = base.hasSuffix("/") ? String(base.dropLast()) : base
        let turns = history.map { ["role": $0.role, "content": $0.content] }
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
