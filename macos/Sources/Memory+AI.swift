// AI personalization: an "About you" profile and, if you turn it on, a memory the assistant can add to
// through a built-in `remember` tool ("remember that I prefer metric units"). Both go into the system
// prompt. Facts live in ai-memory.json (owner-only, not part of settings backups); review or delete
// them in Settings → AI.

import Foundation

struct AIMemoryFact: Codable, Identifiable, Equatable {
    var id = UUID()
    var text: String
    var date = Date()
}

final class AIMemory: ObservableObject {
    static let shared = AIMemory()
    static let toolServerID = UUID(uuidString: "5B11E5B1-0000-4000-8000-000000000002")!
    private let file = Settings.directory.appendingPathComponent("ai-memory.json")
    @Published private(set) var facts: [AIMemoryFact] = []

    init() { facts = (try? JSONDecoder().decode([AIMemoryFact].self, from: Data(contentsOf: file))) ?? [] }

    func add(_ text: String) {
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.isEmpty, !facts.contains(where: { $0.text.lowercased() == t.lowercased() }) else { return }
        facts.append(AIMemoryFact(text: String(t.prefix(500))))
        if facts.count > 100 { facts.removeFirst(facts.count - 100) }
        save()
    }

    func remove(_ id: UUID) { facts.removeAll { $0.id == id }; save() }
    func clear() { facts = []; save() }

    private func save() {
        try? JSONEncoder().encode(facts).write(to: file, options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
    }

    /// The profile and remembered facts as system-prompt text (bounded).
    static func systemAddition() -> String {
        let s = Settings.shared.data
        var out = ""
        if !s.aiProfile.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { out += "\n\nAbout the user (from their settings): " + s.aiProfile.prefix(2000) }
        if s.aiMemory, !shared.facts.isEmpty {
            var list = ""
            for f in shared.facts.reversed() where list.count < 3000 { list = "- \(f.text)\n" + list }
            out += "\n\nThings the user asked you to remember:\n" + list
        }
        return out
    }

    static var tool: MCPTool {
        MCPTool(serverID: toolServerID, server: "memory", name: "remember",
                description: "Save a short fact about the user for future chats, only when they ask you to remember something or state a lasting preference.",
                schema: ["type": "object", "properties": ["fact": ["type": "string", "description": "The fact, one sentence"]], "required": ["fact"]])
    }
}
