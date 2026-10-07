// Ask AI beyond one provider and one answer (ROADMAP 5.3, 5.6; ported from the Windows build's AI.Models.cs):
//   - a model per chat (the picker, ⌘M in a chat), per AI command and per agent: a model of the provider in
//     Settings → AI, one of another provider's ("model@Provider name"), or "apple", this Mac's on-device model;
//   - "Check" in Settings → AI: one tiny request that says whether the endpoint, model and key work;
//   - Regenerate (the last question again) and the fenced code blocks of an answer, for Copy Code Block.
// Every request goes through AIChat.resolve, so a managed policy keeps winning (Managed.swift): its endpoint
// and model, no other provider when it pins one, and nothing sent to a provider it doesn't allow.
// The JSON (aiModels, aiProviders, the references) is the Windows build's, so settings.json stays shared.

import Foundation

/// One more AI provider beside the one in Settings → AI: its own endpoint, models and key (secrets.json,
/// "ai-api-key-<ID>", never settings.json). A chat, AI command or agent picks one of its models as "model@Name".
struct AIProviderConfig: Codable, Equatable, Hashable, Identifiable {
    var id = UUID()
    var name: String
    /// "ollama", "openai" (any OpenAI-compatible endpoint) or "anthropic", as Windows writes it. Kept as text,
    /// so a kind only a newer build knows survives a save here.
    var provider = AIProvider.openai.rawValue
    var baseURL = ""
    var models: [String] = []

    var kind: AIProvider { AIProvider(rawValue: provider.lowercased()) ?? .none }
    var keyName: String { "ai-api-key-" + id.uuidString }
    /// The model a reference to this provider without one ("@Work") uses.
    var firstModel: String { models.map { $0.trimmingCharacters(in: .whitespaces) }.first { !$0.isEmpty } ?? "" }

    init(id: UUID = UUID(), name: String, provider: AIProvider = .openai, baseURL: String = "", models: [String] = []) {
        self.id = id; self.name = name; self.provider = provider.rawValue; self.baseURL = baseURL; self.models = models
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decodeIfPresent(UUID.self, forKey: .id) ?? UUID()
        name = try c.decodeIfPresent(String.self, forKey: .name) ?? ""
        provider = try c.decodeIfPresent(String.self, forKey: .provider) ?? AIProvider.openai.rawValue
        baseURL = try c.decodeIfPresent(String.self, forKey: .baseURL) ?? ""
        models = try c.decodeIfPresent([String].self, forKey: .models) ?? []
    }
}

/// Model references: "" (the default), "gpt-4o" (the main provider's), "gpt-4o@Work" (the provider named Work),
/// "apple" (Apple Intelligence on this Mac; Windows has no on-device model and reads it as a model name).
enum AIModels {
    struct Choice: Equatable {
        let reference: String
        let model: String
        let provider: String
        let isDefault: Bool
    }

    static let apple = "apple"
    static let appleLabel = "Apple Intelligence"

    static func isApple(_ reference: String?) -> Bool { (reference ?? "").trimmingCharacters(in: .whitespaces).lowercased() == apple }

    /// "model@Name" → that provider and the model; anything else is a model of the main provider. The name is
    /// whatever follows the last @, and only counts when a provider has it (model names may contain @ themselves).
    static func parse(_ reference: String?, _ s: SettingsData) -> (provider: AIProviderConfig?, model: String) {
        let r = (reference ?? "").trimmingCharacters(in: .whitespaces)
        if let at = r.lastIndex(of: "@"), at > r.startIndex {
            let name = r[r.index(after: at)...].trimmingCharacters(in: .whitespaces)
            if !name.isEmpty, let p = s.aiProviders.first(where: { $0.name.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(name) == .orderedSame }) {
                return (p, r[..<at].trimmingCharacters(in: .whitespaces))
            }
        }
        return (nil, r)
    }

    static func reference(_ p: AIProviderConfig, _ model: String) -> String {
        model.trimmingCharacters(in: .whitespaces) + "@" + p.name.trimmingCharacters(in: .whitespaces)
    }

    /// The main provider's model when nothing else is picked.
    static func defaultModel(_ s: SettingsData) -> String {
        if s.aiProvider == .apple { return appleLabel }
        let m = s.aiModel.trimmingCharacters(in: .whitespaces)
        return m.isEmpty ? s.aiProvider.defaultModel : m
    }

    /// The picker's rows: the default first, the main provider's other models, Apple's on-device model, then each
    /// other provider's. Under a managed policy that pins the model or the endpoint, only what it allows.
    static func choices(_ s: SettingsData, policy: ManagedPolicy = Settings.shared.policy, appleAvailable: Bool = AIProvider.appleAvailable) -> [Choice] {
        let main = s.aiProvider.label
        var out = [Choice(reference: "", model: defaultModel(s), provider: main, isDefault: true)]
        if policy.locksAIModel { return out }
        if s.aiProvider != .apple {
            var seen = Set([out[0].model.lowercased()])
            for m in s.aiModels.map({ $0.trimmingCharacters(in: .whitespaces) }) where !m.isEmpty && seen.insert(m.lowercased()).inserted {
                out.append(Choice(reference: m, model: m, provider: main, isDefault: false))
            }
        }
        if policy.locksAIProvider || policy.locksAIBaseURL { return out }
        if s.aiProvider != .apple, appleAvailable, policy.allowsProvider(.apple) {
            out.append(Choice(reference: apple, model: appleLabel, provider: "On-device", isDefault: false))
        }
        for p in s.aiProviders where !p.name.trimmingCharacters(in: .whitespaces).isEmpty && ![.none, .apple].contains(p.kind) && policy.allowsProvider(p.kind) {
            var seen = Set<String>()
            for m in p.models.map({ $0.trimmingCharacters(in: .whitespaces) }) where !m.isEmpty && seen.insert(m.lowercased()).inserted {
                out.append(Choice(reference: reference(p, m), model: m, provider: p.name.trimmingCharacters(in: .whitespaces), isDefault: false))
            }
        }
        return out
    }

    /// A reference as people read it: "gpt-4o", "gpt-4o · Work", "Apple Intelligence".
    static func describe(_ reference: String?, _ s: SettingsData) -> String {
        if isApple(reference) { return appleLabel }
        let (provider, model) = parse(reference, s)
        if let provider { return (model.isEmpty ? provider.firstModel : model) + " · " + provider.name.trimmingCharacters(in: .whitespaces) }
        return model.isEmpty ? defaultModel(s) : model
    }

    /// "gpt-4o, o3 mini\nclaude" → the names (commas and new lines separate; Settings' model boxes).
    static func split(_ text: String) -> [String] {
        var seen = Set<String>()
        return text.split(whereSeparator: { $0 == "," || $0 == "\n" || $0 == "\r" })
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty && seen.insert($0.lowercased()).inserted }
    }
}

/// Where a request goes: the provider, its endpoint and model, the key, or why it mustn't be sent.
struct AIEndpoint: Equatable {
    var provider: AIProvider
    var base: String
    var model: String
    var key: String
    var blocked: String?
}

extension AIChat {
    /// The model a request uses: the chat's (the picker), else the agent's, else the one in Settings; "model@Name"
    /// picks one of the other providers, "apple" the on-device model. A managed policy wins over all of them:
    /// its endpoint and model, no other provider when it pins one, and no request to a blocked provider.
    static func resolve(_ s: SettingsData, model chatModel: String = "", agent: AIAgent? = nil,
                        override: (provider: AIProvider, base: String, model: String)? = nil,
                        policy: ManagedPolicy = Settings.shared.policy) -> AIEndpoint {
        func blockReason(_ p: AIProvider) -> String? { p == .none ? (policy.aiEnabled == false ? policy.aiBlockReason(.none) : nil) : policy.aiBlockReason(p) }
        if let override {
            let (base, model) = policy.aiEndpoint(base: override.base, model: override.model)
            return AIEndpoint(provider: override.provider, base: base.isEmpty ? override.provider.defaultBaseURL : base,
                              model: model.isEmpty ? override.provider.defaultModel : model,
                              key: override.provider.needsKey ? SecretStore.get("ai-api-key") ?? "" : "", blocked: blockReason(override.provider))
        }
        let trimmed = chatModel.trimmingCharacters(in: .whitespaces)
        let agentModel = agent?.model.trimmingCharacters(in: .whitespaces) ?? ""
        let reference = !trimmed.isEmpty ? trimmed : agentModel
        let pinned = policy.locksAIProvider || policy.locksAIBaseURL
        if AIModels.isApple(reference), !pinned, !policy.locksAIModel {
            return AIEndpoint(provider: .apple, base: "", model: "", key: "", blocked: blockReason(.apple))
        }
        var (extra, chosen) = AIModels.parse(reference, s)
        if extra != nil && pinned { (extra, chosen) = (nil, "") } // the organization's endpoint only
        if extra?.kind == AIProvider.none || extra?.kind == .apple { (extra, chosen) = (nil, "") }
        let provider = extra?.kind ?? s.aiProvider
        if chosen.isEmpty { chosen = extra?.firstModel ?? s.aiModel.trimmingCharacters(in: .whitespaces) }
        let (base, model) = policy.aiEndpoint(base: (extra?.baseURL ?? s.aiBaseURL).trimmingCharacters(in: .whitespaces), model: chosen)
        return AIEndpoint(provider: provider, base: base.isEmpty ? provider.defaultBaseURL : base,
                          model: model.isEmpty ? provider.defaultModel : model,
                          key: provider.needsKey ? SecretStore.get(extra?.keyName ?? "ai-api-key") ?? "" : "",
                          blocked: blockReason(provider))
    }

    /// The model a question would go to now, as people read it (the footer, the empty chat's hint).
    func modelLabel(_ s: SettingsData) -> String {
        AIModels.describe(model.trimmingCharacters(in: .whitespaces).isEmpty ? agent?.model : model, s)
    }

    /// Settings → AI → Check: one tiny request to the endpoint a chat with `reference` would use. Says what
    /// answered and how fast, or the error as the provider gave it. Nothing is kept.
    @MainActor
    static func check(_ reference: String = "") async -> (ok: Bool, message: String) {
        let e = resolve(Settings.shared.data, model: reference)
        if e.provider == .none { return (false, e.blocked ?? "Pick a provider first.") }
        if let blocked = e.blocked { return (false, blocked) }
        if e.provider == .apple {
            return AIProvider.appleAvailable ? (true, "Works: Apple Intelligence is ready on this Mac.") : (false, "Apple Intelligence isn't available (it needs macOS 26 with Apple Intelligence on).")
        }
        if e.provider.needsKey, e.key.isEmpty, e.base.trimmingCharacters(in: CharacterSet(charactersIn: "/")) == e.provider.defaultBaseURL.trimmingCharacters(in: CharacterSet(charactersIn: "/")) {
            return (false, "No API key saved yet.")
        }
        let started = Date()
        do {
            var request = try toolRequest(provider: e.provider, base: e.base, model: e.model, system: "This is a connection test. Reply with OK.",
                                          wire: [["role": "user", "content": "Reply with OK."]], tools: [], key: e.key)
            request.timeoutInterval = 30
            if e.provider == .anthropic, let body = request.httpBody, var json = try JSONSerialization.jsonObject(with: body) as? [String: Any] {
                json["max_tokens"] = 16
                request.httpBody = try JSONSerialization.data(withJSONObject: json)
            }
            let (data, response) = try await URLSession.shared.data(for: request)
            if let http = response as? HTTPURLResponse, http.statusCode != 200 {
                return (false, "HTTP \(http.statusCode): \(String(decoding: data.prefix(300), as: UTF8.self))")
            }
            guard let json = try JSONSerialization.jsonObject(with: data) as? [String: Any], parseToolTurn(json, provider: e.provider) != nil else {
                return (false, "Unexpected response from \(e.provider.label).")
            }
            let ms = Int(Date().timeIntervalSince(started) * 1000)
            return (true, "Works: \(e.model) answered in \(ms.formatted()) ms (\(URL(string: e.base)?.host ?? e.base)).")
        } catch let error as URLError where error.code == .timedOut {
            return (false, "No answer in 30 seconds.")
        } catch {
            return (false, error.localizedDescription)
        }
    }

    // MARK: Fenced code blocks

    /// A stretch of an answer: prose, or one fenced code block (its language, when the fence names one).
    struct Segment: Equatable {
        let isCode: Bool
        let language: String
        let text: String
    }

    /// Splits Markdown at its ``` fences. A block still open at the end (the answer is streaming) is code too.
    static func segments(_ markdown: String) -> [Segment] {
        var out: [Segment] = []
        var current: [String] = []
        var inCode = false
        var language = ""
        func flush(_ code: Bool) {
            if current.isEmpty && !code { return }
            let text = current.joined(separator: "\n")
            if code || !text.isEmpty { out.append(Segment(isCode: code, language: code ? language : "", text: text)) }
            current = []
        }
        for line in markdown.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n") {
            let trimmed = line.drop { $0 == " " || $0 == "\t" }
            if trimmed.hasPrefix("```") {
                flush(inCode)
                language = inCode ? "" : trimmed.dropFirst(3).trimmingCharacters(in: .whitespaces)
                inCode.toggle()
                continue
            }
            current.append(line)
        }
        flush(inCode)
        return out
    }

    /// The code blocks of an answer, in order.
    static func codeBlocks(_ markdown: String) -> [Segment] {
        segments(markdown).filter { $0.isCode && !$0.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    }
}
