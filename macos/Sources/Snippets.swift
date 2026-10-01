// Snippets: named text with an optional trigger keyword (e.g. ";sig"), searchable in the palette,
// pasted on ↵, and optionally expanded as you type anywhere (off by default; needs Input Monitoring).
// Placeholders: {date} {time} {datetime} {clipboard} {uuid}

import AppKit
import Carbon.HIToolbox
import Combine

struct Snippet: Codable, Identifiable, Hashable {
    var id = UUID()
    var name: String
    var keyword: String
    var text: String
    var tags: [String] = []

    init(id: UUID = UUID(), name: String, keyword: String, text: String, tags: [String] = []) {
        self.id = id; self.name = name; self.keyword = keyword; self.text = text; self.tags = tags
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decodeIfPresent(UUID.self, forKey: .id) ?? UUID()
        name = try c.decode(String.self, forKey: .name)
        keyword = try c.decodeIfPresent(String.self, forKey: .keyword) ?? ""
        text = try c.decode(String.self, forKey: .text)
        tags = try c.decodeIfPresent([String].self, forKey: .tags) ?? []
    }

    func expanded() -> String {
        let now = Date()
        return text
            .replacingOccurrences(of: "{datetime}", with: now.formatted(date: .abbreviated, time: .shortened))
            .replacingOccurrences(of: "{date}", with: now.formatted(date: .abbreviated, time: .omitted))
            .replacingOccurrences(of: "{time}", with: now.formatted(date: .omitted, time: .shortened))
            .replacingOccurrences(of: "{clipboard}", with: NSPasteboard.general.string(forType: .string) ?? "")
            .replacingOccurrences(of: "{uuid}", with: UUID().uuidString.lowercased())
    }
}

final class SnippetStore: ObservableObject {
    static let shared = SnippetStore()
    private let file = Settings.directory.appendingPathComponent("snippets.json")

    @Published var snippets: [Snippet] { didSet { if snippets != oldValue { save() } } }

    private init() {
        if let data = try? Data(contentsOf: file), let list = try? JSONDecoder().decode([Snippet].self, from: data) {
            snippets = list
        } else {
            snippets = [
                Snippet(name: "Today's date", keyword: ";date", text: "{date}"),
                Snippet(name: "Shrug", keyword: ";shrug", text: "¯\\_(ツ)_/¯"),
            ]
            save()
        }
    }

    private func save() {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try? encoder.encode(snippets).write(to: file, options: .atomic)
    }

    func add(name: String, text: String) {
        snippets.append(Snippet(name: name, keyword: "", text: text))
    }
}

/// Watches typed characters and replaces a snippet keyword with its text.
/// Listen-only event tap: needs Input Monitoring. Skips secure input (password fields).
final class SnippetExpander {
    static let shared = SnippetExpander()
    private var tap: CFMachPort?
    private var source: CFRunLoopSource?
    private var buffer = ""
    private var expanding = false

    var isRunning: Bool { tap != nil }

    @discardableResult
    func start() -> Bool {
        guard tap == nil else { return true }
        let mask = CGEventMask(1 << CGEventType.keyDown.rawValue)
        guard let tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .listenOnly, eventsOfInterest: mask,
                                          callback: { _, type, event, _ in
                                              if type == .keyDown { SnippetExpander.shared.handle(event) }
                                              // The system disables slow taps; re-enable instead of going deaf.
                                              if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput, let t = SnippetExpander.shared.tap { CGEvent.tapEnable(tap: t, enable: true) }
                                              return Unmanaged.passUnretained(event)
                                          }, userInfo: nil) else { return false }
        self.tap = tap
        source = CFMachPortCreateRunLoopSource(nil, tap, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
        return true
    }

    func stop() {
        if let tap { CGEvent.tapEnable(tap: tap, enable: false); CFMachPortInvalidate(tap) }
        if let source { CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes) }
        tap = nil
        source = nil
        buffer = ""
    }

    /// True while an app from Settings' inhibit list (a VM, a remote desktop) is in front.
    static var inhibited = false

    private func handle(_ event: CGEvent) {
        guard !expanding, !Self.inhibited, !IsSecureEventInputEnabled() else { buffer = ""; return }
        let flags = event.flags.intersection([.maskCommand, .maskControl, .maskAlternate])
        let keyCode = Int(event.getIntegerValueField(.keyboardEventKeycode))
        if !flags.isEmpty || [kVK_Return, kVK_Tab, kVK_Escape, kVK_LeftArrow, kVK_RightArrow, kVK_UpArrow, kVK_DownArrow].contains(keyCode) {
            buffer = ""
            return
        }
        if keyCode == kVK_Delete { buffer = String(buffer.dropLast()); return }
        var length = 0
        var chars = [UniChar](repeating: 0, count: 4)
        event.keyboardGetUnicodeString(maxStringLength: 4, actualStringLength: &length, unicodeString: &chars)
        guard length > 0 else { return }
        buffer += String(utf16CodeUnits: chars, count: length)
        if buffer.count > 64 { buffer = String(buffer.suffix(64)) }
        guard let snippet = SnippetStore.shared.snippets.first(where: { !$0.keyword.isEmpty && buffer.hasSuffix($0.keyword) }) else { return }
        buffer = ""
        // Let the keystroke that completed the keyword land first, then replace it.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.03) { self.expand(snippet) }
    }

    private func expand(_ snippet: Snippet) {
        expanding = true
        let pb = NSPasteboard.general
        let previous = pb.string(forType: .string)
        let source = CGEventSource(stateID: .combinedSessionState)
        for _ in 0..<snippet.keyword.count {
            for down in [true, false] { CGEvent(keyboardEventSource: source, virtualKey: CGKeyCode(kVK_Delete), keyDown: down)?.post(tap: .cghidEventTap) }
        }
        pb.clearContents()
        pb.setString(snippet.expanded(), forType: .string)
        pb.setString("", forType: NSPasteboard.PasteboardType("org.nspasteboard.TransientType")) // keep it out of clipboard history
        _ = ClipboardHistory.pasteIntoFrontApp()
        // Restore what was on the clipboard once the paste has been read.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) {
            pb.clearContents()
            if let previous { pb.setString(previous, forType: .string) }
            pb.setString("", forType: NSPasteboard.PasteboardType("org.nspasteboard.TransientType"))
            self.expanding = false
        }
    }
}
