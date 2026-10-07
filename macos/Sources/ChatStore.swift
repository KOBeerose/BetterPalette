// Saved Ask AI conversations (ROADMAP 5.3; ported from the Windows build's ChatStore.cs): ai-chats/ in the data
// folder, one JSON file per chat plus index.json (the list: titles, dates, a preview). The folder is 0700 and every
// file 0600, written owner-only before it takes its name, like secrets.json. scripts/backup-settings.sh copies
// named files only, so chats are never in a settings backup. Nothing here is read at launch: the index loads the
// first time the chat list opens or a chat is saved, and a chat's messages only when it's opened. Bounded: 200
// chats (the oldest unpinned go first), 400 messages a chat, 200,000 characters a message. Screenshots aren't
// kept, only how many there were. The files are the Windows build's exactly (Swift's own JSON shapes: dates as
// seconds since 2001, upper-case UUIDs), so a chat folder copied between the two opens on either.
// Main thread only, like the palette that uses it.

import Foundation

/// One saved chat as the list shows it.
struct SavedChat: Codable, Equatable, Identifiable {
    var id = UUID()
    var title = ""
    /// Renamed by hand: the title no longer follows the first question.
    var renamed = false
    var pinned = false
    var created = Date()
    var updated = Date()
    /// The chat's own model reference ("" for the default), and its agent's id and name ("" for plain Ask AI).
    var model = ""
    var agent = ""
    var agentName = ""
    /// The start of the last answer, for the list and its search.
    var preview = ""
    var count = 0

    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decode(UUID.self, forKey: .id)
        title = try c.decodeIfPresent(String.self, forKey: .title) ?? ""
        renamed = try c.decodeIfPresent(Bool.self, forKey: .renamed) ?? false
        pinned = try c.decodeIfPresent(Bool.self, forKey: .pinned) ?? false
        created = try c.decodeIfPresent(Date.self, forKey: .created) ?? Date()
        updated = try c.decodeIfPresent(Date.self, forKey: .updated) ?? created
        model = try c.decodeIfPresent(String.self, forKey: .model) ?? ""
        agent = try c.decodeIfPresent(String.self, forKey: .agent) ?? ""
        agentName = try c.decodeIfPresent(String.self, forKey: .agentName) ?? ""
        preview = try c.decodeIfPresent(String.self, forKey: .preview) ?? ""
        count = try c.decodeIfPresent(Int.self, forKey: .count) ?? 0
    }
}

struct SavedMessage: Codable, Equatable {
    var role = "user"
    var content = ""
    /// Screenshots that went with it (not kept).
    var images = 0
}

/// A chat's file: the list entry and the conversation.
struct SavedChatFile: Codable {
    var chat: SavedChat
    var messages: [SavedMessage]
}

final class ChatStore {
    static let maxChats = 200, maxMessages = 400, maxMessageLength = 200_000

    static let shared = ChatStore()

    private var index: [SavedChat]?

    static var folder: URL { Settings.directory.appendingPathComponent("ai-chats", isDirectory: true) }
    private static var indexFile: URL { folder.appendingPathComponent("index.json") }
    static func file(for id: UUID) -> URL { folder.appendingPathComponent(id.uuidString + ".json") }

    /// Whether the index has been read (never at launch: the self-test checks it).
    var isLoaded: Bool { index != nil }

    /// Forgets what was read; the next use reads the folder again (the self-test's "after a restart").
    func unload() { index = nil }

    /// Pinned first, then the most recently used.
    func list() -> [SavedChat] { loaded().sorted { ($0.pinned ? 1 : 0, $0.updated) > ($1.pinned ? 1 : 0, $1.updated) } }

    var count: Int { loaded().count }

    /// Every word of `query` in the title, the agent's name or the preview.
    func search(_ query: String) -> [SavedChat] {
        let words = query.split(separator: " ").map(String.init)
        let all = list()
        guard !words.isEmpty else { return all }
        return all.filter { c in words.allSatisfy { c.title.localizedCaseInsensitiveContains($0) || c.preview.localizedCaseInsensitiveContains($0) || c.agentName.localizedCaseInsensitiveContains($0) } }
    }

    func find(_ id: UUID) -> SavedChat? { loaded().first { $0.id == id } }

    /// A chat's messages, read from its file.
    func load(_ id: UUID) -> SavedChatFile? {
        (try? Data(contentsOf: Self.file(for: id))).flatMap { try? Self.decoder.decode(SavedChatFile.self, from: $0) }
    }

    /// "What's the capital of France?\nAnd…" → the first line, at most 60 characters.
    static func title(for firstQuestion: String) -> String {
        let line = firstQuestion.components(separatedBy: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.first { !$0.isEmpty } ?? "New Chat"
        return line.count > 60 ? String(line.prefix(59)).trimmingCharacters(in: .whitespaces) + "…" : line
    }

    /// Writes the conversation (new, or over its earlier version) and returns its list entry.
    @discardableResult
    func save(_ chat: SavedChat, messages: [ChatMessage]) -> SavedChat {
        var entry = chat
        let kept = messages.suffix(Self.maxMessages).map { m in
            SavedMessage(role: m.role, content: String(m.content.prefix(Self.maxMessageLength)), images: m.images.count + m.missingImages)
        }
        if !entry.renamed || entry.title.trimmingCharacters(in: .whitespaces).isEmpty {
            entry.title = Self.title(for: kept.first { $0.role == "user" }?.content ?? "")
        }
        let last = kept.last { $0.role == "assistant" && !$0.content.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }?.content.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        entry.preview = String(last.prefix(160)).replacingOccurrences(of: "\r\n", with: " ").replacingOccurrences(of: "\n", with: " ")
        entry.count = kept.count
        entry.updated = Date()
        var all = loaded()
        all.removeAll { $0.id == entry.id }
        all.append(entry)
        Self.write(SavedChatFile(chat: entry, messages: Array(kept)), to: Self.file(for: entry.id))
        prune(&all)
        index = all
        Self.write(all, to: Self.indexFile)
        return entry
    }

    func rename(_ id: UUID, _ title: String) {
        edit(id) { $0.title = title.trimmingCharacters(in: .whitespacesAndNewlines); $0.renamed = !$0.title.isEmpty }
    }

    func setPinned(_ id: UUID, _ pinned: Bool) { edit(id) { $0.pinned = pinned } }

    /// For --snapshot: a chat as if last used `days` ago.
    func ageForSnapshot(_ id: UUID, days: Double) { edit(id) { $0.updated.addTimeInterval(-days * 86400) } }

    /// Changes a list entry, in the index and in the chat's own file (so a rebuilt index agrees).
    private func edit(_ id: UUID, _ change: (inout SavedChat) -> Void) {
        var all = loaded()
        guard let i = all.firstIndex(where: { $0.id == id }) else { return }
        change(&all[i])
        var file = load(id)
        if all[i].title.isEmpty { all[i].title = Self.title(for: file?.messages.first { $0.role == "user" }?.content ?? "") }
        if file != nil {
            file!.chat = all[i]
            Self.write(file!, to: Self.file(for: id))
        }
        index = all
        Self.write(all, to: Self.indexFile)
    }

    func delete(_ id: UUID) {
        var all = loaded()
        all.removeAll { $0.id == id }
        Self.remove(Self.file(for: id))
        index = all
        Self.write(all, to: Self.indexFile)
    }

    /// Deletes every chat, or (keepPinned) all but the pinned ones. Returns how many went.
    @discardableResult
    func deleteAll(keepPinned: Bool) -> Int {
        var all = loaded()
        let gone = all.filter { !keepPinned || !$0.pinned }
        for c in gone { Self.remove(Self.file(for: c.id)) }
        all.removeAll { c in gone.contains { $0.id == c.id } }
        index = all
        Self.write(all, to: Self.indexFile)
        return gone.count
    }

    // MARK: Files

    private static let encoder: JSONEncoder = {
        let e = JSONEncoder()
        e.outputFormatting = [.prettyPrinted, .withoutEscapingSlashes]
        return e
    }()
    private static let decoder = JSONDecoder()

    /// Over the limit: the least recently used unpinned chats go (pinned ones only when nothing else is left).
    private func prune(_ all: inout [SavedChat]) {
        while all.count > Self.maxChats {
            guard let oldest = all.min(by: { ($0.pinned ? 1 : 0, $0.updated) < ($1.pinned ? 1 : 0, $1.updated) }) else { return }
            all.removeAll { $0.id == oldest.id }
            Self.remove(Self.file(for: oldest.id))
        }
    }

    private func loaded() -> [SavedChat] {
        if let index { return index }
        if let data = try? Data(contentsOf: Self.indexFile), let list = try? Self.decoder.decode([SavedChat].self, from: data) {
            index = list
            return list
        }
        // No index, or one that doesn't parse: rebuilt from the chats' own files.
        var rebuilt: [SavedChat] = []
        for url in (try? FileManager.default.contentsOfDirectory(at: Self.folder, includingPropertiesForKeys: nil)) ?? [] where url.pathExtension == "json" {
            guard let id = UUID(uuidString: url.deletingPathExtension().lastPathComponent),
                  let file = (try? Data(contentsOf: url)).flatMap({ try? Self.decoder.decode(SavedChatFile.self, from: $0) }), file.chat.id == id else { continue }
            rebuilt.append(file.chat)
        }
        index = rebuilt
        return rebuilt
    }

    /// Owner-only from the first byte: the temp file is created 0600, then renamed over the old one.
    private static func write<T: Encodable>(_ value: T, to url: URL) {
        guard let data = try? encoder.encode(value) else { return }
        let fm = FileManager.default
        if !fm.fileExists(atPath: folder.path) {
            try? fm.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        }
        try? fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
        let tmp = url.appendingPathExtension("tmp")
        try? fm.removeItem(at: tmp)
        guard fm.createFile(atPath: tmp.path, contents: data, attributes: [.posixPermissions: 0o600]) else { return }
        if Darwin.rename(tmp.path, url.path) != 0 { try? fm.removeItem(at: tmp) }
    }

    /// A deleted chat's file goes to the Trash, like everything BetterPalette deletes, so a slip can be
    /// undone; emptying the Trash removes it for good. Test runs (an isolated data folder) use a test Trash.
    static var trash: (URL) throws -> Void = { url in
        if Settings.isTestRun || ProcessInfo.processInfo.environment["BP_HOME"] != nil {
            let bin = Settings.directory.appendingPathComponent(".test-trash", isDirectory: true)
            try FileManager.default.createDirectory(at: bin, withIntermediateDirectories: true)
            try FileManager.default.moveItem(at: url, to: bin.appendingPathComponent(UUID().uuidString + "-" + url.lastPathComponent))
        } else {
            try FileManager.default.trashItem(at: url, resultingItemURL: nil)
        }
    }
    private static func remove(_ url: URL) {
        guard FileManager.default.fileExists(atPath: url.path) else { return }
        try? trash(url)
    }
}
