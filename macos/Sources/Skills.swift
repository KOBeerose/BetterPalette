// AI skills: folders of SKILL.md files (the Claude / agents convention, also used by Raycast):
//   ~/.claude/skills/<name>/SKILL.md, ~/.config/agents/skills, ~/.agents/skills, plus your own folders.
// Ask AI sees each skill's name and description and loads the full text only when it needs it,
// through a built-in `load_skill` tool (no approval needed: it only reads that file).

import Foundation

struct Skill: Identifiable, Hashable {
    let name: String
    let description: String
    let path: String // the SKILL.md
    var id: String { path }
    var folder: String { (path as NSString).deletingLastPathComponent }
}

enum Skills {
    static let defaultFolders = ["~/.claude/skills", "~/.config/agents/skills", "~/.agents/skills", "~/.config/raycast/skills"]

    /// Every SKILL.md one level down in each folder (or the folder's own SKILL.md), deduplicated by name.
    static func scan(_ folders: [String] = Settings.shared.data.skillFolders) -> [Skill] {
        var seen = Set<String>()
        var out: [Skill] = []
        let fm = FileManager.default
        for folder in folders {
            let root = (folder as NSString).expandingTildeInPath
            var candidates = [(root as NSString).appendingPathComponent("SKILL.md")]
            if let subs = try? fm.contentsOfDirectory(atPath: root) {
                candidates += subs.sorted().map { ((root as NSString).appendingPathComponent($0) as NSString).appendingPathComponent("SKILL.md") }
            }
            for path in candidates where fm.fileExists(atPath: path) {
                guard let skill = parse(path), seen.insert(skill.name.lowercased()).inserted else { continue }
                out.append(skill)
            }
        }
        return out
    }

    /// Reads the YAML front matter's `name` and `description` (falls back to the folder name and first paragraph).
    static func parse(_ path: String) -> Skill? {
        guard let handle = FileHandle(forReadingAtPath: path), let data = try? handle.read(upToCount: 16_384) else { return nil }
        try? handle.close()
        let text = String(decoding: data, as: UTF8.self)
        var name = ((path as NSString).deletingLastPathComponent as NSString).lastPathComponent
        var description = ""
        let lines = text.components(separatedBy: "\n")
        if lines.first?.trimmingCharacters(in: .whitespaces) == "---", let end = lines.dropFirst().firstIndex(where: { $0.trimmingCharacters(in: .whitespaces) == "---" }) {
            for line in lines[1..<end] {
                let parts = line.split(separator: ":", maxSplits: 1).map { $0.trimmingCharacters(in: .whitespaces) }
                guard parts.count == 2 else { continue }
                let value = parts[1].trimmingCharacters(in: CharacterSet(charactersIn: "\"'"))
                if parts[0] == "name", !value.isEmpty { name = value }
                if parts[0] == "description" { description = value }
            }
        }
        if description.isEmpty {
            description = lines.first { !$0.isEmpty && !$0.hasPrefix("#") && !$0.hasPrefix("---") }?.trimmingCharacters(in: .whitespaces) ?? ""
        }
        return Skill(name: name, description: String(description.prefix(400)), path: path)
    }

    static var enabled: [Skill] {
        let off = Set(Settings.shared.data.disabledSkills)
        return scan().filter { !off.contains($0.name) }
    }

    // MARK: The built-in tool

    static let toolServerID = UUID(uuidString: "5B11E5B1-0000-4000-8000-000000000001")!

    static func tool(for skills: [Skill]) -> MCPTool {
        MCPTool(serverID: toolServerID, server: "skills", name: "load_skill",
                description: "Load the full instructions of one of the user's skills before doing a task it covers. Available skills: "
                    + skills.map { "\($0.name): \($0.description)" }.joined(separator: " | "),
                schema: ["type": "object", "properties": ["name": ["type": "string", "description": "The skill's name"]], "required": ["name"]])
    }

    static func load(_ name: String) -> String {
        guard let skill = enabled.first(where: { $0.name.lowercased() == name.lowercased() }),
              let text = try? String(contentsOfFile: skill.path, encoding: .utf8) else { return "No skill named \(name)." }
        return String(text.prefix(60_000))
    }
}

/// A custom AI agent: its own instructions (and optionally model, skills, MCP servers), launched
/// like any command, with an alias or a hotkey (Settings → Commands).
struct AIAgent: Codable, Equatable, Hashable, Identifiable {
    var id = UUID()
    var name: String
    var symbol: String = "person.crop.circle.badge.sparkles"
    var instructions: String
    var model: String = "" // empty: the provider's model from Settings → AI
    var useSkills = true
    var useMCP = true
    var action: String { "agent:" + id.uuidString }
}
