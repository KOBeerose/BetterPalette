// settings.json and snippets.json are shared with the Windows build (and with newer or older Mac
// builds, through the settings backup). Each build writes keys the other doesn't know: Windows keeps
// the Mac's (JsonExtensionData), and this keeps Windows'. On every save the file is re-read and merged
// into what this build encodes:
// - a key or field only the file has is kept, unless it's one of this build's own optional keys
//   (Swift leaves a nil optional out, so its absence means "cleared", not "unknown");
// - records (the top level, quicklinks, AI commands, agents, MCP servers, layouts, snippets…) are
//   merged field by field, array elements matched by "id";
// - maps (aliases, hotkeys, keywords…) and plain values are this build's: a missing entry was removed.

import Foundation

enum JSONPassthrough {
    /// Which keys of an object are records to merge into, and which of this build's keys are optional.
    struct Shape {
        var optional: Set<String> = []
        var records: [String: Shape] = [:]
    }

    static let quicklink = Shape(optional: ["openWith"])
    static let settings = Shape(optional: ["clipboardHotkey", "palettePosition", "fallbackCommands"], records: [
        "quicklinks": quicklink, "aiCommands": Shape(), "agents": Shape(), "mcpServers": Shape(), "customLayouts": Shape(),
        "snippetOptions": Shape(), "aiProviders": Shape(),
    ])
    static let snippet = Shape()

    /// `fresh` (what this build encodes) with what only `disk` (the file now) has.
    static func merge(_ fresh: Any, _ disk: Any?, _ shape: Shape) -> Any {
        switch (fresh, disk) {
        case (let f as [String: Any], let d as [String: Any]): return mergeObject(f, d, shape)
        case (let f as [Any], let d as [Any]): return mergeArray(f, d, shape)
        default: return fresh
        }
    }

    private static func mergeObject(_ fresh: [String: Any], _ disk: [String: Any], _ shape: Shape) -> [String: Any] {
        var out = fresh
        for (key, value) in disk where fresh[key] == nil && !shape.optional.contains(key) { out[key] = value }
        for (key, sub) in shape.records { if let f = fresh[key], let d = disk[key] { out[key] = merge(f, d, sub) } }
        return out
    }

    /// Elements matched by id (case-insensitively: Swift writes upper-case UUIDs, others may not). An
    /// element only on disk was deleted here, so it stays deleted.
    private static func mergeArray(_ fresh: [Any], _ disk: [Any], _ shape: Shape) -> [Any] {
        var byID: [String: [String: Any]] = [:]
        for case let d as [String: Any] in disk { if let id = d["id"] as? String { byID[id.uppercased()] = d } }
        return fresh.map { element in
            guard let f = element as? [String: Any], let id = f["id"] as? String, let d = byID[id.uppercased()] else { return element }
            return mergeObject(f, d, shape)
        }
    }

    /// Encodes `value`, merges what the file at `url` has that this build doesn't, and writes it atomically.
    static func write<T: Encodable>(_ value: T, to url: URL, shape: Shape) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        let data = try encoder.encode(value)
        guard let disk = (try? Data(contentsOf: url)).flatMap({ try? JSONSerialization.jsonObject(with: $0) }),
              let fresh = try? JSONSerialization.jsonObject(with: data) else {
            try data.write(to: url, options: .atomic)
            return
        }
        let merged = merge(fresh, disk, shape)
        try JSONSerialization.data(withJSONObject: merged, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]).write(to: url, options: .atomic)
    }

    /// Writes keys this build doesn't know into the file as they are (an import from the other build's
    /// export): later saves keep them, as they keep any key only the file has.
    static func addKeys(_ extra: [String: Any], to url: URL) throws {
        guard var disk = (try? Data(contentsOf: url)).flatMap({ try? JSONSerialization.jsonObject(with: $0) }) as? [String: Any] else { return }
        disk.merge(extra) { _, new in new }
        try JSONSerialization.data(withJSONObject: disk, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]).write(to: url, options: .atomic)
    }

    /// A file that exists but doesn't decode is kept beside it ("settings.unreadable-<date>.json") before
    /// defaults are written over it, so nothing is lost to a shape this build doesn't expect.
    static func setAside(_ url: URL) {
        guard FileManager.default.fileExists(atPath: url.path) else { return }
        let stamp = ISO8601DateFormatter().string(from: Date()).replacingOccurrences(of: ":", with: "-")
        let aside = url.deletingPathExtension().appendingPathExtension("unreadable-\(stamp).json")
        try? FileManager.default.copyItem(at: url, to: aside)
        NSLog("BetterPalette: \(url.lastPathComponent) didn't decode; kept as \(aside.lastPathComponent)")
    }
}

/// `--settings-passthrough <out.json>` (scripts/test.sh, with BP_HOME holding a settings.json the Windows
/// build wrote): loads it, changes one alias the way Settings does, saves, puts it back, and reports
/// which of the file's keys and fields didn't survive.
enum SettingsPassthroughTest {
    static func runIfRequested() {
        guard let i = CommandLine.arguments.firstIndex(of: "--settings-passthrough"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let out = CommandLine.arguments[i + 1]
        let file = Settings.directory.appendingPathComponent("settings.json")
        let before = (try? Data(contentsOf: file)).flatMap { try? JSONSerialization.jsonObject(with: $0) } as? [String: Any] ?? [:]
        Settings.shared.data.aliases["passthrough:test"] = "zz"
        Settings.shared.data.aliases["passthrough:test"] = nil
        let after = (try? Data(contentsOf: file)).flatMap { try? JSONSerialization.jsonObject(with: $0) } as? [String: Any] ?? [:]
        // A null written by the other build means the same as no key (Swift leaves nil optionals out).
        var lost: [String] = before.filter { after[$0.key] == nil && !($0.value is NSNull) }.map(\.key).sorted()
        // Fields inside the records, by id.
        for key in ["quicklinks", "aiCommands", "agents", "mcpServers", "customLayouts", "aiProviders"] {
            let a = Dictionary((after[key] as? [[String: Any]] ?? []).compactMap { e in (e["id"] as? String).map { ($0.uppercased(), e) } }) { x, _ in x }
            for e in before[key] as? [[String: Any]] ?? [] {
                guard let id = (e["id"] as? String)?.uppercased() else { continue }
                guard let kept = a[id] else { lost.append("\(key)[\(id)]"); continue }
                for (field, value) in e where kept[field] == nil && !(value is NSNull) { lost.append("\(key)[\(id)].\(field)") }
            }
        }
        let report: [String: Any] = ["keys_before": before.count, "keys_after": after.count, "lost": lost,
                                     "alias_cleared": (after["aliases"] as? [String: String])?["passthrough:test"] == nil]
        if let data = try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys]) { FileManager.default.createFile(atPath: out, contents: data) }
        exit(0)
    }
}
