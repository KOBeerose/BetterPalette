// Platform-side data sources that feed the core's indexes.

import AppKit

enum Providers {
    // MARK: Apps

    static func apps(into index: CoreIndex) -> Int {
        let fm = FileManager.default
        let roots = ["/Applications", "/Applications/Utilities", "/System/Applications", "/System/Applications/Utilities",
                     "/System/Library/CoreServices/Applications", "/System/Cryptexes/App/System/Applications", NSHomeDirectory() + "/Applications"]
        var seen = Set<String>()
        var bundleIDs = Set<String>()
        var count = 0
        func add(_ path: String) {
            let url = URL(fileURLWithPath: path)
            guard seen.insert(url.resolvingSymlinksInPath().path).inserted, !Settings.shared.data.hiddenApps.contains(path) else { return }
            // /Applications/Safari.app and its Cryptexes copy are the same app: dedupe by bundle id.
            if let id = Bundle(url: url)?.bundleIdentifier, !bundleIDs.insert(id).inserted { return }
            count += 1
            var name = (try? url.resourceValues(forKeys: [.localizedNameKey]).localizedName) ?? url.lastPathComponent
            if name.hasSuffix(".app") { name.removeLast(4) }
            let fileName = url.deletingPathExtension().lastPathComponent
            index.add(.app, name, url.path, url.path, keywords: fileName == name ? "" : fileName)
        }
        for root in roots {
            guard let entries = try? fm.contentsOfDirectory(atPath: root) else { continue }
            for entry in entries {
                let path = root + "/" + entry
                if entry.hasSuffix(".app") {
                    add(path)
                } else if !entry.contains("."), let nested = try? fm.contentsOfDirectory(atPath: path) {
                    // Plain folders only (e.g. /Applications/Microsoft Office/), not .bundle/.framework contents.
                    for inner in nested where inner.hasSuffix(".app") { add(path + "/" + inner) }
                }
            }
        }
        return count
    }

    // MARK: System Settings panes

    /// System Settings panes are ExtensionKit extensions on the Settings UI extension point.
    static func settingsPanes(into index: CoreIndex) -> Int {
        let dir = "/System/Library/ExtensionKit/Extensions"
        guard let entries = try? FileManager.default.contentsOfDirectory(atPath: dir) else { return 0 }
        var names = Set<String>()
        for entry in entries where entry.hasSuffix(".appex") {
            guard let bundle = Bundle(path: dir + "/" + entry), let info = bundle.infoDictionary,
                  let attributes = info["EXAppExtensionAttributes"] as? [String: Any],
                  attributes["EXExtensionPointIdentifier"] as? String == "com.apple.Settings.extension.ui",
                  let id = bundle.bundleIdentifier else { continue }
            let localized = bundle.localizedInfoDictionary
            let name = (localized?["CFBundleDisplayName"] ?? info["CFBundleDisplayName"] ?? localized?["CFBundleName"] ?? info["CFBundleName"]) as? String ?? entry
            guard names.insert(name).inserted else { continue }
            index.add(.setting, name, "System Settings", "x-apple.systempreferences:\(id)", keywords: "settings preferences")
        }
        return names.count
    }

    // MARK: Bangs

    /// ReBang's merged DuckDuckGo + Kagi database, bundled at build time: {"b": [[triggers, name, category, rank, url], …]}.
    static func bangs(into index: CoreIndex) -> Int {
        autoreleasepool { loadBangs(into: index) }
    }

    private static func loadBangs(into index: CoreIndex) -> Int {
        guard let url = Bundle.main.url(forResource: "bangs", withExtension: "json"),
              let data = try? Data(contentsOf: url),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let rows = json["b"] as? [[Any]] else { return 0 }
        var count = 0
        for row in rows where row.count >= 5 {
            let triggers: [String]
            if let list = row[0] as? [String] { triggers = list } else if let one = row[0] as? String { triggers = [one] } else { continue }
            guard let name = row[1] as? String, let url = row[4] as? String else { continue }
            index.addBang(triggers: triggers, name: name, url: url, rank: (row[3] as? NSNumber)?.uint32Value ?? 0)
            count += 1
        }
        return count
    }

    // MARK: Commands

    static let windowCommands: [(title: String, id: String, keywords: String)] = [
        ("Left Half", "left", "window tile snap"), ("Right Half", "right", "window tile snap"),
        ("Top Half", "top", "window tile snap"), ("Bottom Half", "bottom", "window tile snap"),
        ("Maximize", "maximize", "window fill full"), ("Almost Maximize", "almost", "window fill"),
        ("Center", "center", "window middle"),
        ("First Third", "third1", "window left third"), ("Center Third", "third2", "window middle third"), ("Last Third", "third3", "window right third"),
        ("First Two Thirds", "twothirds1", "window left"), ("Last Two Thirds", "twothirds2", "window right"),
        ("Top Left Quarter", "q1", "window corner"), ("Top Right Quarter", "q2", "window corner"),
        ("Bottom Left Quarter", "q3", "window corner"), ("Bottom Right Quarter", "q4", "window corner"),
        ("Center Half", "centerhalf", "window middle focus"), ("Reasonable Size", "reasonable", "window medium center 60%"),
        ("Next Display", "nextdisplay", "window move monitor screen"), ("Previous Display", "prevdisplay", "window move monitor screen"),
        ("Restore", "restore", "window undo previous size back"), ("Toggle Fullscreen", "fullscreen", "window full screen zoom"),
    ]

    static func commands(into index: CoreIndex, settings: SettingsData) {
        index.add(.command, "Clipboard History", "BetterPalette", "cmd:clipboard", keywords: "paste history copy")
        index.add(.command, "Search Emoji", "BetterPalette", "cmd:emoji", keywords: "emoji symbols smiley")
        index.add(.command, "Search Brand Icons", "BetterPalette", "cmd:logos", keywords: "svg logo icon brand svgl")
        index.add(.command, "My Schedule", "BetterPalette", "cmd:calendar", keywords: "calendar meetings events agenda join zoom meet teams webex")
        index.add(.command, "Create Event", "Calendar", "cmd:create-event", keywords: "calendar new add event meeting appointment schedule")
        for span in Availability.Span.allCases {
            index.add(.command, "Copy Availability for \(span.title)", "Calendar", span.action, keywords: "calendar free slots availability available busy share times")
        }
        index.add(.command, "Search Menu Items", "BetterPalette", "cmd:menu", keywords: "menu bar commands actions")
        index.add(.command, "Running Applications", "BetterPalette", "cmd:running", keywords: "quit switch hide force apps")
        index.add(.command, "Switch Windows", "BetterPalette", "cmd:windows", keywords: "window switcher focus raise minimise minimize close tab alt")
        for a in settings.agents {
            index.add(.command, a.name, "AI Agent", a.action, keywords: "ai agent assistant chat " + a.name)
        }
        for c in settings.aiCommands {
            index.add(.command, c.name, "AI · selected text", "aicmd:\(c.id.uuidString)", keywords: "ai selection " + c.name)
        }
        index.add(.command, "Confetti", "BetterPalette", "cmd:confetti", keywords: "celebrate party 🎉")
        index.add(.command, "Ask AI", "BetterPalette", "cmd:ai", keywords: "chat gpt llm claude ollama assistant")
        index.add(.command, "AI Chats", "AI · saved conversations", "cmd:ai-chats", keywords: "chat history conversations previous past ask ai")
        index.add(.command, "Translate", "AI · translator", "cmd:translate", keywords: "translator translation language french english spanish german")
        index.add(.command, "Translate Selection", "AI · selected text", "cmd:translate-selection", keywords: "translator translation language selected text")
        index.add(.command, "Create AI Command", "AI · selected text", "cmd:aicmd-create", keywords: "new add ai command prompt instruction")
        index.add(.command, "Search Snippets", "BetterPalette", "cmd:snippets", keywords: "snippet text expand template")
        index.add(.command, "Create Snippet", "BetterPalette · from the clipboard", "cmd:snippet-create", keywords: "new snippet add save text template")
        for s in SnippetStore.shared.snippets {
            index.add(.snippet, s.name, s.keyword.isEmpty ? "Snippet" : "Snippet · \(s.keyword)", "snippet:\(s.id.uuidString)",
                      keywords: ([s.keyword] + s.tags.map { "#" + $0 } + [String(s.text.prefix(80))]).joined(separator: " "))
        }
        index.add(.command, "Search Files", "BetterPalette", "cmd:files", keywords: "find spotlight documents finder")
        index.add(.command, "Create Quicklink from Browser Tab", "BetterPalette · Safari, Chrome, Arc, Firefox", Palette.quicklinkFromTab, keywords: "quicklink bookmark save tab url link browser page add new")
        index.add(.command, "Search Selection", "BetterPalette · selected text or files", "cmd:selection", keywords: "selected text finder files highlight")
        index.add(.command, "Copy Text from Screen", "BetterPalette · OCR", "cmd:ocr-screen", keywords: "ocr read recognize text image screenshot capture extract")
        index.add(.command, "Scan QR Code on Screen", "BetterPalette", "cmd:qr-screen", keywords: "qr barcode decode scan code reader")
        index.add(.command, "Copy Text from Clipboard Image", "BetterPalette · OCR", "cmd:ocr-clipboard", keywords: "ocr read recognize text image extract")
        index.add(.command, "Scan QR Code in Clipboard Image", "BetterPalette", "cmd:qr-clipboard", keywords: "qr barcode decode scan")
        index.add(.command, "Pick Color", "BetterPalette", "cmd:pick-color", keywords: "colour color picker eyedropper sample hex rgb")
        index.add(.command, "Calculator History", "BetterPalette", "cmd:calc-history", keywords: "calc math results past conversions history")
        index.add(.command, "Ask AI About Screen Area", "AI · screen", "cmd:ai-area", keywords: "screenshot vision see look explain image ai capture region")
        index.add(.command, "Ask AI About Front Window", "AI · screen", "cmd:ai-window", keywords: "screenshot vision see look explain window ai")
        index.add(.command, "Ask AI About Screen", "AI · screen", "cmd:ai-screen", keywords: "screenshot vision see look explain display ai")
        index.add(.command, "Search Fonts", "BetterPalette", "cmd:fonts", keywords: "font typeface family typography")
        index.add(.command, "Caffeinate", "BetterPalette · keep awake", "cmd:caffeinate", keywords: "awake sleep prevent amphetamine coffee display")
        index.add(.command, "Change Display Resolution", "BetterPalette", "cmd:displays", keywords: "screen resolution scaled hidpi monitor refresh rate")
        index.add(.command, "Search Screenshots", "BetterPalette · by text in them", "cmd:screenshots", keywords: "screenshot capture find ocr image text")
        index.add(.command, "Paste Latest Screenshot", "BetterPalette", "cmd:paste-screenshot", keywords: "screenshot paste last newest recent image capture")
        index.add(.command, "Search Contacts", "BetterPalette", "cmd:contacts", keywords: "people person email phone call address book")
        index.add(.command, "Keyboard Shortcuts", "BetterPalette", "cmd:shortcuts", keywords: "hotkeys keys cheat sheet help")
        index.add(.command, "BetterPalette Settings", "BetterPalette", "cmd:settings", keywords: "preferences config")
        index.add(.command, "Extension Store", "BetterPalette", "cmd:store", keywords: "store install raycast extensions browse plugins")
        index.add(.command, "Reload BetterPalette", "BetterPalette", "cmd:reload", keywords: "refresh index")
        index.add(.command, "Reset Search History", "BetterPalette", "cmd:reset-history", keywords: "clear forget past searches query history recall")
        index.add(.command, "Quit BetterPalette", "BetterPalette", "cmd:quit", keywords: "exit")
        if settings.systemCommands {
            for c in SystemCommands.all { index.add(.system, c.title, "System", "sys:\(c.id)", keywords: c.keywords) }
        }
        if settings.windowCommands {
            for c in windowCommands { index.add(.window, c.title, "Window", "window:\(c.id)", keywords: c.keywords) }
            for l in settings.customLayouts { index.add(.window, l.name, "Window · custom", "window:custom:\(l.id.uuidString)", keywords: "window layout custom") }
        }
        for q in settings.quicklinks {
            let place = q.isFile ? q.url.replacingOccurrences(of: NSHomeDirectory(), with: "~") : (URL(string: q.url)?.host ?? q.url.components(separatedBy: "://").first ?? "")
            let subtitle = q.takesArgument && !q.keyword.isEmpty ? "Quicklink · \(q.keyword) <query>" : "Quicklink · \(place)"
            index.add(.quicklink, q.name, subtitle, "quicklink:\(q.id.uuidString)", keywords: ([q.keyword] + q.tags.map { "#" + $0 } + q.tags).joined(separator: " "))
        }
        // Installed Raycast extensions (scripts/install-extension.sh): one root entry per command.
        // Switched-off commands are indexed but hidden, so the Enabled checkbox needn't rebuild.
        // Extensions a managed profile blocks stay out of search (Settings → Raycast Extensions says why).
        index.setHidden(Set(settings.disabledCommands))
        for ext in ExtensionRegistry.reload() where ManagedPolicy.shared.extensionBlockReason(ext.name) == nil {
            for c in ext.commands {
                index.add(.command, c.title, ext.title, ExtensionRegistry.action(ext, c), keywords: ([ext.name, ext.title] + c.keywords).joined(separator: " "))
            }
        }
    }

    // MARK: Emoji

    /// macOS ships its emoji picker's English names; fall back to Unicode scalar names.
    static func emoji(into index: CoreIndex) -> Int {
        let path = "/System/Library/PrivateFrameworks/CoreEmoji.framework/Versions/A/Resources/en.lproj/AppleName.strings"
        var names: [String: String] = [:]
        if let dict = NSDictionary(contentsOfFile: path) as? [String: String] { names = dict }
        if names.isEmpty {
            for range in [0x1F300...0x1FAFF, 0x2600...0x27BF] {
                for value in range {
                    guard let scalar = Unicode.Scalar(value), scalar.properties.isEmojiPresentation, let name = scalar.properties.name else { continue }
                    names[String(scalar)] = name.lowercased()
                }
            }
        }
        // Unicode's keywords ("smileys", "celebration"…) make search find more than the name.
        var keywords: [String: String] = [:]
        for e in emojiOrder() { keywords[e.emoji] = e.keywords }
        for (emoji, name) in names {
            index.add(.emoji, emoji, name, "emoji:\(emoji)", keywords: name + " " + (keywords[emoji] ?? ""))
        }
        return names.count
    }

    struct OrderedEmoji { let emoji: String; let name: String; let group: String; let keywords: String }

    /// Unicode's emoji-test.txt order (smileys first, flags last), with a group per emoji for section headers.
    static func emojiOrder() -> [OrderedEmoji] {
        guard let url = Bundle.main.url(forResource: "emoji", withExtension: "tsv"), let text = try? String(contentsOf: url, encoding: .utf8) else { return [] }
        let groups: [(String, String)] = [("smileys", "Smileys & Emotion"), ("people", "People & Body"), ("body", "People & Body"), ("animals", "Animals & Nature"),
                                          ("nature", "Animals & Nature"), ("food", "Food & Drink"), ("drink", "Food & Drink"), ("travel", "Travel & Places"),
                                          ("places", "Travel & Places"), ("activities", "Activities"), ("objects", "Objects"), ("symbols", "Symbols"), ("flags", "Flags")]
        return text.split(separator: "\n").compactMap { line in
            guard !line.hasPrefix("#") else { return nil }
            let f = line.split(separator: "\t", omittingEmptySubsequences: false).map(String.init)
            guard f.count >= 3 else { return nil }
            let words = Set(f[2].split(separator: " ").map(String.init))
            let group = groups.first { words.contains($0.0) }?.1 ?? "Other"
            return OrderedEmoji(emoji: f[0], name: f[1], group: group, keywords: f[2])
        }
    }

    // MARK: SVG logos (simple-icons, CC0, bundled at build time)

    struct Logo: Decodable { let slug: String; let title: String; let hex: String; let aliases: [String]?; let o: Int?; let n: Int? }

    /// logos.svgpack (every SVG back to back, memory-mapped) and where each slug sits in it.
    private static var pack: Data?
    private static var packRanges: [String: Range<Int>] = [:]
    private static let packLock = NSLock()

    static func logos(into index: CoreIndex) -> [String: Logo] {
        guard let url = Bundle.main.url(forResource: "logos", withExtension: "json"),
              let data = try? Data(contentsOf: url),
              let list = try? JSONDecoder().decode([Logo].self, from: data) else { return [:] }
        var ranges: [String: Range<Int>] = [:]
        for logo in list { if let o = logo.o, let n = logo.n { ranges[logo.slug] = o..<(o + n) } }
        let mapped = Bundle.main.url(forResource: "logos", withExtension: "svgpack").flatMap { try? Data(contentsOf: $0, options: .alwaysMapped) }
        packLock.lock()
        pack = mapped
        packRanges = ranges
        packLock.unlock()
        var bySlug: [String: Logo] = [:]
        for logo in list {
            bySlug[logo.slug] = logo
            index.add(.logo, logo.title, "#\(logo.hex) · \(logo.slug)", "logo:\(logo.slug)", keywords: ([logo.slug] + (logo.aliases ?? [])).joined(separator: " "))
        }
        return bySlug
    }

    static func logoSVG(_ slug: String) -> String? {
        packLock.lock()
        defer { packLock.unlock() }
        guard let pack, let r = packRanges[slug], r.upperBound <= pack.count else { return nil }
        return String(data: pack.subdata(in: r), encoding: .utf8)
    }
}
