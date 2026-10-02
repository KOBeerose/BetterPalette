// Snippets: named text with an optional trigger keyword (e.g. ";sig"), searchable in the palette,
// pasted on ↵, and optionally expanded as you type anywhere (off by default; needs Input Monitoring).
// Placeholders ({cursor}, {clipboard}, {date format=…}, {argument name=…}, {snippet name=…}…) are
// expanded by Placeholders.swift; this file supplies the live values and does the typing and pasting.

import AppKit
import Carbon.HIToolbox
import Combine

struct Snippet: Codable, Identifiable, Hashable {
    var id = UUID()
    var name: String
    var keyword: String
    var text: String
    var tags: [String] = []
    /// Listed first in Search Snippets.
    var pinned = false

    init(id: UUID = UUID(), name: String, keyword: String, text: String, tags: [String] = [], pinned: Bool = false) {
        self.id = id; self.name = name; self.keyword = keyword; self.text = text; self.tags = tags; self.pinned = pinned
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decodeIfPresent(UUID.self, forKey: .id) ?? UUID()
        name = try c.decode(String.self, forKey: .name)
        keyword = try c.decodeIfPresent(String.self, forKey: .keyword) ?? ""
        text = try c.decode(String.self, forKey: .text)
        tags = try c.decodeIfPresent([String].self, forKey: .tags) ?? []
        pinned = try c.decodeIfPresent(Bool.self, forKey: .pinned) ?? false
    }

    /// The text with its placeholders filled in (arguments take their defaults unless given).
    func expanded(_ context: Placeholders.Context = .live()) -> Placeholders.Result {
        Placeholders.expand(text, context, name: name)
    }

    /// The {argument}s to ask for before inserting it, nested snippets included.
    var arguments: [Placeholders.Argument] { Placeholders.arguments(in: text, snippet: SnippetStore.lookup, name: name) }
    var usesSelection: Bool { Placeholders.uses("selection", in: text, snippet: SnippetStore.lookup) }
}

extension Placeholders.Context {
    /// The real clock, clipboard (older copies from Clipboard History) and snippets. The caller reads
    /// the selection first (that may need ⌘C), and only when the text uses it.
    static func live(selection: String = "", arguments: [String: String] = [:]) -> Placeholders.Context {
        var c = Placeholders.Context()
        c.clipboard = { $0 == 0 ? NSPasteboard.general.string(forType: .string) ?? "" : SnippetStore.olderCopy($0) }
        c.selection = { selection }
        c.snippet = SnippetStore.lookup
        c.arguments = arguments
        return c
    }

    /// Settings and the palette's detail pane: nothing is read; ‹clipboard› and ‹argument› show instead.
    static var preview: Placeholders.Context {
        var c = Placeholders.Context()
        c.preview = true
        c.snippet = SnippetStore.lookup
        return c
    }
}

/// How typed keywords expand (Settings → Snippets → Expansion Options).
struct SnippetOptions: Codable, Equatable {
    enum Mode: String, Codable, CaseIterable, Identifiable {
        case immediately, delimiterKeep, delimiterDiscard
        var id: String { rawValue }
        var label: String {
            switch self {
            case .immediately: "Immediately"
            case .delimiterKeep: "After a space or punctuation (kept)"
            case .delimiterDiscard: "After a space or punctuation (removed)"
            }
        }
    }
    var mode = Mode.immediately
    /// Off: a keyword expands only when the character before it isn't a letter or digit.
    var withinWords = true
    /// Bundle IDs where keywords never expand (password managers by default, as in Raycast).
    var disabledApps = ["com.1password.1password", "com.agilebits.onepassword7", "com.apple.keychainaccess", "com.bitwarden.desktop"]
    /// Seconds between deleting the keyword and pasting, for slow apps.
    var delay = 0.0
    static let delays: [(Double, String)] = [(0, "None"), (0.05, "Short"), (0.15, "Medium"), (0.3, "Long"), (0.6, "Extra Long")]

    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = SnippetOptions()
        mode = try c.decodeIfPresent(Mode.self, forKey: .mode) ?? d.mode
        withinWords = try c.decodeIfPresent(Bool.self, forKey: .withinWords) ?? d.withinWords
        disabledApps = try c.decodeIfPresent([String].self, forKey: .disabledApps) ?? d.disabledApps
        delay = try c.decodeIfPresent(Double.self, forKey: .delay) ?? d.delay
    }
}

final class SnippetStore: ObservableObject {
    static let shared = SnippetStore()
    private let file = Settings.directory.appendingPathComponent("snippets.json")

    @Published var snippets: [Snippet] { didSet { if snippets != oldValue { save() } } }
    /// Set by the palette's "Edit Snippet": Settings → Snippets selects it.
    @Published var editRequest: UUID?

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

    @discardableResult
    func add(name: String, text: String, keyword: String = "") -> Snippet {
        let s = Snippet(name: name, keyword: keyword, text: text)
        snippets.append(s)
        return s
    }

    /// {snippet name="…"}: by name, then by keyword, ignoring case.
    static func lookup(_ name: String) -> String? {
        let n = name.lowercased()
        let list = shared.snippets
        return (list.first { $0.name.lowercased() == n } ?? list.first { !$0.keyword.isEmpty && $0.keyword.lowercased() == n })?.text
    }

    /// {clipboard offset=N}: the Nth copy before the newest one in Clipboard History (text only).
    static func olderCopy(_ offset: Int) -> String {
        guard Settings.shared.data.clipboardHistory else { return "" }
        let texts = ClipboardHistory.shared.items(limit: 1000).filter { $0.kind != .image && $0.kind != .file }.sorted { $0.created > $1.created }
        guard texts.indices.contains(offset) else { return "" }
        let c = texts[offset]
        return c.truncated ? ClipboardHistory.shared.fullText(c.id) ?? c.text : c.text
    }
}

/// Puts text into the app in front through the clipboard (⌘V), then moves the caret back to {cursor}.
enum SnippetPaste {
    private static let transient = NSPasteboard.PasteboardType("org.nspasteboard.TransientType")

    /// `restoreClipboard`: keep the paste out of clipboard history and put the previous text back after.
    /// Returns false without the Accessibility permission (the text is then left on the clipboard).
    @discardableResult
    static func paste(_ text: String, caretBack: Int = 0, restoreClipboard: Bool, delay: Double = 0, done: @escaping () -> Void = {}) -> Bool {
        let pb = NSPasteboard.general
        let previous = restoreClipboard ? pb.string(forType: .string) : nil
        let allowed = CGPreflightPostEventAccess()
        let run = {
            pb.clearContents()
            pb.setString(text, forType: .string)
            if restoreClipboard { pb.setString("", forType: transient) }
            guard ClipboardHistory.pasteIntoFrontApp() else { done(); return }
            if caretBack > 0 { DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) { moveCaretBack(caretBack) } }
            guard restoreClipboard else { done(); return }
            // Once the paste has been read.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.35 + delay) {
                pb.clearContents()
                if let previous { pb.setString(previous, forType: .string) }
                pb.setString("", forType: transient)
                done()
            }
        }
        if delay > 0 { DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: run) } else { run() }
        return allowed
    }

    /// ← presses, one per character after {cursor}.
    static func moveCaretBack(_ count: Int) {
        let source = CGEventSource(stateID: .combinedSessionState)
        for _ in 0..<min(count, 5000) {
            for down in [true, false] {
                let e = CGEvent(keyboardEventSource: source, virtualKey: CGKeyCode(kVK_LeftArrow), keyDown: down)
                e?.flags = []
                e?.post(tap: .cghidEventTap)
            }
        }
    }
}

/// Watches typed characters and replaces a snippet keyword with its text.
/// Listen-only event tap: needs Input Monitoring. Skips secure input (password fields).
/// Per keystroke: one character appended to a 64-character buffer and a set lookup on its last
/// character; keywords are only compared when that character can end one.
final class SnippetExpander {
    static let shared = SnippetExpander()
    private var tap: CFMachPort?
    private var source: CFRunLoopSource?
    private var buffer = ""
    private var expanding = false
    /// Keywords, longest first (";sig2" wins over "sig2"), and the characters they end with.
    private var table: [(keyword: String, snippet: Snippet)] = []
    private var lastCharacters: Set<Character> = []
    private var options = SnippetOptions()
    private var appDisabled = false
    private var observers: Set<AnyCancellable> = []
    private var activation: NSObjectProtocol?
    /// A snippet with {argument}s: the palette asks for the values, then pastes it followed by `suffix`.
    var onNeedsArguments: ((Snippet, String) -> Void)?

    var isRunning: Bool { tap != nil }

    @discardableResult
    func start() -> Bool {
        guard tap == nil else { return true }
        // Clicks move the caret, so they end the word being typed.
        let mask = CGEventMask(1 << CGEventType.keyDown.rawValue) | CGEventMask(1 << CGEventType.leftMouseDown.rawValue) | CGEventMask(1 << CGEventType.rightMouseDown.rawValue)
        guard let tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .listenOnly, eventsOfInterest: mask,
                                          callback: { _, type, event, _ in
                                              if type == .keyDown { SnippetExpander.shared.handle(event) }
                                              if type == .leftMouseDown || type == .rightMouseDown { SnippetExpander.shared.buffer = "" }
                                              // The system disables slow taps; re-enable instead of going deaf.
                                              if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput, let t = SnippetExpander.shared.tap { CGEvent.tapEnable(tap: t, enable: true) }
                                              return Unmanaged.passUnretained(event)
                                          }, userInfo: nil) else { return false }
        self.tap = tap
        source = CFMachPortCreateRunLoopSource(nil, tap, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
        SnippetStore.shared.$snippets.sink { [unowned self] in rebuild($0) }.store(in: &observers)
        Settings.shared.$data.map(\.snippetOptions).removeDuplicates().sink { [unowned self] in
            options = $0
            updateApp(NSWorkspace.shared.frontmostApplication)
        }.store(in: &observers)
        activation = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [unowned self] note in
            updateApp(note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)
        }
        return true
    }

    func stop() {
        if let tap { CGEvent.tapEnable(tap: tap, enable: false); CFMachPortInvalidate(tap) }
        if let source { CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes) }
        if let activation { NSWorkspace.shared.notificationCenter.removeObserver(activation) }
        observers.removeAll()
        activation = nil
        tap = nil
        source = nil
        buffer = ""
    }

    /// True while an app from Settings' inhibit list (a VM, a remote desktop) is in front.
    static var inhibited = false

    private func rebuild(_ snippets: [Snippet]) {
        table = snippets.filter { !$0.keyword.isEmpty }.map { ($0.keyword, $0) }.sorted { $0.keyword.count > $1.keyword.count }
        lastCharacters = Set(table.compactMap(\.keyword.last))
    }

    private func updateApp(_ app: NSRunningApplication?) {
        appDisabled = app?.bundleIdentifier.map(options.disabledApps.contains) ?? false
        buffer = ""
    }

    private func handle(_ event: CGEvent) {
        guard !expanding, !Self.inhibited, !appDisabled, !IsSecureEventInputEnabled() else { buffer = ""; return }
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
        let typed = String(utf16CodeUnits: chars, count: length)
        buffer += typed
        if buffer.count > 64 { buffer = String(buffer.suffix(64)) }
        // Cheap reject: the keyword's last character must be the one just typed (or the one before a delimiter).
        let end = options.mode == .immediately ? buffer.last : buffer.dropLast().last
        guard let end, lastCharacters.contains(end), let match = Self.match(buffer: buffer, typed: typed, table: table, options: options) else { return }
        buffer = ""
        // Let the keystroke that completed the keyword land first, then replace it.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.03) { self.expand(match) }
    }

    struct Match: Equatable {
        let snippet: Snippet
        /// Characters to delete: the keyword, plus the delimiter after it.
        let delete: Int
        /// Typed again after the text (a kept delimiter).
        let suffix: String
    }

    static func isDelimiter(_ c: Character) -> Bool { c == " " || c.isPunctuation || c.isSymbol }

    /// The snippet whose keyword `buffer` ends with (pure, so the self-test covers every mode).
    static func match(buffer: String, typed: String, table: [(keyword: String, snippet: Snippet)], options: SnippetOptions) -> Match? {
        var text = Substring(buffer)
        var delimiter: Character?
        if options.mode != .immediately {
            guard typed.count == 1, let d = typed.first, isDelimiter(d) else { return nil }
            delimiter = d
            text = text.dropLast()
        }
        for (keyword, snippet) in table where text.hasSuffix(keyword) {
            if !options.withinWords {
                let start = text.index(text.endIndex, offsetBy: -keyword.count)
                if start > text.startIndex, text[text.index(before: start)].isLetter || text[text.index(before: start)].isNumber { continue }
            }
            guard let delimiter else { return Match(snippet: snippet, delete: keyword.count, suffix: "") }
            return Match(snippet: snippet, delete: keyword.count + 1, suffix: options.mode == .delimiterKeep ? String(delimiter) : "")
        }
        return nil
    }

    private func expand(_ m: Match) {
        expanding = true
        let source = CGEventSource(stateID: .combinedSessionState)
        for _ in 0..<m.delete {
            for down in [true, false] { CGEvent(keyboardEventSource: source, virtualKey: CGKeyCode(kVK_Delete), keyDown: down)?.post(tap: .cghidEventTap) }
        }
        let s = m.snippet
        if !s.arguments.isEmpty, let ask = onNeedsArguments {
            // The palette takes the keyboard to ask; let the deletions land in the app first.
            expanding = false
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.05 + options.delay) { ask(s, m.suffix) }
            return
        }
        // While typing there's rarely a selection; read it without ⌘C (some editors copy the whole line).
        let selection = s.usesSelection ? Selection.viaAccessibility(NSWorkspace.shared.frontmostApplication) ?? "" : ""
        let r = s.expanded(.live(selection: selection)) // before the clipboard is replaced, for {clipboard}
        SnippetPaste.paste(r.text + m.suffix, caretBack: r.cursor == nil ? 0 : r.afterCursor + m.suffix.count, restoreClipboard: true, delay: options.delay) {
            self.expanding = false
        }
    }
}
