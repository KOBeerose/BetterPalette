// Platform-side data sources that feed the core's indexes.

import AppKit
import IOKit.ps

enum Providers {
    // MARK: Apps

    /// Where apps are looked for. `AppWatcher` watches the same folders.
    static var appRoots: [String] {
        ["/Applications", "/Applications/Utilities", "/System/Applications", "/System/Applications/Utilities",
         "/System/Library/CoreServices/Applications", "/System/Cryptexes/App/System/Applications",
         NSHomeDirectory() + "/Applications"] + (testAppRoot.map { [$0] } ?? [])
    }
    /// One more folder, inside the isolated test profile: the self-test installs apps there, never in ~/Applications.
    static var testAppRoot: String?

    /// Every .app in `appRoots`, one level of plain folders deep, sorted: what `apps(into:)` looks at, without
    /// opening a bundle. Cheap enough to compare against on a change (`AppWatcher`).
    static func appPaths() -> [String] {
        let fm = FileManager.default
        var out: [String] = []
        for root in appRoots {
            guard let entries = try? fm.contentsOfDirectory(atPath: root) else { continue }
            for entry in entries {
                let path = root + "/" + entry
                if entry.hasSuffix(".app") {
                    out.append(path)
                } else if !entry.contains("."), let nested = try? fm.contentsOfDirectory(atPath: path) {
                    for inner in nested where inner.hasSuffix(".app") { out.append(path + "/" + inner) }
                }
            }
        }
        return out.sorted()
    }

    static func apps(into index: CoreIndex) -> Int {
        let fm = FileManager.default
        let roots = appRoots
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
        AppWatcher.shared.indexed(appPaths())
        return count
    }

    // MARK: System Settings panes

    /// System Settings panes are ExtensionKit extensions on the Settings UI extension point.
    static func settingsPanes(into index: CoreIndex) -> Int {
        let panes = settingsPaneBundles()
        for pane in panes {
            index.add(.setting, pane.name, "System Settings", "x-apple.systempreferences:\(pane.id)", keywords: "settings preferences")
        }
        return panes.count
    }

    /// The options inside the panes, once `loadSettingOptions()` has read them: appended to a built index, no rebuild.
    static func settingOptions(into index: CoreIndex) {
        for o in settingOptionsCache ?? [] { index.addSettingOption(o.title, o.subtitle, o.action, keywords: o.keywords) }
    }

    private static func settingsPaneBundles() -> [(bundle: Bundle, id: String, name: String)] {
        let dir = "/System/Library/ExtensionKit/Extensions"
        guard let entries = try? FileManager.default.contentsOfDirectory(atPath: dir) else { return [] }
        var names = Set<String>()
        var panes: [(bundle: Bundle, id: String, name: String)] = []
        for entry in entries where entry.hasSuffix(".appex") {
            guard let bundle = Bundle(path: dir + "/" + entry), let info = bundle.infoDictionary,
                  let attributes = info["EXAppExtensionAttributes"] as? [String: Any],
                  attributes["EXExtensionPointIdentifier"] as? String == "com.apple.Settings.extension.ui",
                  let id = bundle.bundleIdentifier else { continue }
            let localized = bundle.localizedInfoDictionary
            let name = sidebarName(bundle, attributes)
                ?? (localized?["CFBundleDisplayName"] ?? info["CFBundleDisplayName"] ?? localized?["CFBundleName"] ?? info["CFBundleName"]) as? String ?? entry
            guard names.insert(name).inserted else { continue }
            panes.append((bundle, id, name))
        }
        return panes
    }

    /// The name System Settings' sidebar shows, when the bundle's own is an identifier ("PowerPreferences" is
    /// Battery on a Mac with a battery, Energy without).
    private static func sidebarName(_ bundle: Bundle, _ attributes: [String: Any]) -> String? {
        let settings = attributes["SettingsExtensionAttributes"] as? [String: Any]
        let representations = settings?["representations"] as? [[String: Any]] ?? []
        let battery = !((IOPSCopyPowerSourcesList(IOPSCopyPowerSourcesInfo().takeRetainedValue()).takeRetainedValue() as [CFTypeRef]).isEmpty)
        let chosen = representations.first { ($0["predicate"] as? String)?.contains("battery == YES") == battery }
            ?? representations.first
        guard let key = chosen?["sidebar-name"] as? String else { return nil }
        let name = bundle.localizedString(forKey: key, value: nil, table: nil)
        return name == key ? nil : name
    }

    typealias SettingsEntry = (title: String, anchor: String, keywords: String)
    typealias SettingOption = (title: String, subtitle: String, action: String, keywords: String)

    /// What System Settings' own search finds inside the panes; nil until loaded. Main thread only.
    static var settingOptionsCache: [SettingOption]?

    /// About 200 ms of reading plists, so the palette runs it off the main thread once per launch.
    static func loadSettingOptions() -> [SettingOption] {
        settingsPaneBundles().flatMap { pane in
            settingsEntries(bundle: pane.bundle, pane: pane.name).map { e in
                (e.title, "System Settings › \(pane.name)", "x-apple.systempreferences:\(pane.id)\(e.anchor)", e.keywords)
            }
        }
    }

    /// Two sources, both in the pane's bundle:
    /// - `<pane>.searchTerms`: the sections System Settings' search lists ("Spelling and prediction"), each under the
    ///   anchor that deep-links to it (`…extension?Privacy_Accessibility`), with its search words;
    /// - the strings tables: the option labels themselves ("Show inline predictive text"), kept when they read like a
    ///   setting (starting with Show, Use, Allow…; English only) and linked to the section sharing a word with them,
    ///   or to the pane.
    private static func settingsEntries(bundle: Bundle, pane: String) -> [SettingsEntry] {
        var entries: [SettingsEntry] = []
        var titles = Set([pane.lowercased()])
        var sections: [(anchor: String, words: Set<String>)] = []
        let paneWords = settingWords(pane)
        for path in bundle.paths(forResourcesOfType: "searchTerms", inDirectory: nil) {
            guard let terms = NSDictionary(contentsOfFile: path) as? [String: Any] else { continue }
            for (key, value) in terms {
                let anchor = "?" + (key.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? key)
                for string in (value as? [String: Any])?["localizableStrings"] as? [[String: Any]] ?? [] {
                    guard let title = string["title"] as? String, !title.isEmpty else { continue }
                    let words = string["index"] as? String ?? ""
                    sections.append((anchor, settingWords(title + " " + words).subtracting(paneWords)))
                    guard titles.insert(title.lowercased()).inserted else { continue }
                    entries.append((title, anchor, "\(words) \(pane)"))
                }
            }
        }
        // A word few sections share says more: "inline" links to Spelling, "predictive text" is in Touch Bar too.
        var spread: [String: Double] = [:]
        for section in sections { for word in section.words { spread[word, default: 0] += 1 } }
        func weight(_ section: (anchor: String, words: Set<String>), _ words: Set<String>) -> Double {
            section.words.intersection(words).reduce(0) { $0 + 1 / spread[$1, default: 1] }
        }
        let tables = (try? FileManager.default.contentsOfDirectory(atPath: bundle.resourcePath ?? ""))?
            .filter { $0.hasSuffix(".loctable") && !$0.hasPrefix("InfoPlist") && !$0.contains("Shortcut") } ?? []
        for table in tables.sorted() {
            guard let all = NSDictionary(contentsOfFile: bundle.resourcePath! + "/" + table) as? [String: Any],
                  let language = Bundle.preferredLocalizations(from: Array(all.keys)).first,
                  let strings = all[language] as? [String: Any] else { continue }
            for case let label as String in strings.values where looksLikeSetting(label) {
                guard titles.insert(label.lowercased()).inserted else { continue }
                let words = settingWords(label).subtracting(paneWords)
                let best = sections.max { weight($0, words) < weight($1, words) }
                let anchor = best.map { $0.words.isDisjoint(with: words) ? "" : $0.anchor } ?? ""
                entries.append((label, anchor, pane))
            }
        }
        return entries
    }

    private static let settingVerbs: Set<String> = [
        "show", "use", "allow", "automatically", "turn", "enable", "ask", "prefer", "require", "play", "hide", "display",
        "correct", "capitalize", "add", "click", "tap", "reduce", "increase", "dim", "limit", "start", "prevent", "wake",
        "put", "share", "open", "keep", "remember", "shake", "swipe", "zoom", "invert", "speak", "announce", "flash", "optimize",
    ]

    /// Proper words that stay capitalised inside a sentence-case label ("Automatically hide and show the Dock").
    private static let properWords: Set<String> = [
        "Mac", "Dock", "Siri", "Bluetooth", "Wi-Fi", "Touch", "ID", "Night", "Shift", "Apple", "Mission", "Control", "Stage",
        "Manager", "Focus", "FaceTime", "iPhone", "iCloud", "Spotlight", "Finder", "Safari", "AirDrop", "AirPlay", "Handoff",
    ]
    /// Strings tables also hold undo names ("Change Dock position"), states and prompts.
    private static let notSettings = ["Change ", "No ", "Press ", "Select ", "Requires "]

    /// "Show inline predictive text", "Natural scrolling", "Tap to click"; not "Don’t Allow", "Restore Defaults" or
    /// "%@ is on". English labels only.
    private static func looksLikeSetting(_ label: String) -> Bool {
        let words = label.split(separator: " ")
        guard let first = words.first, first.first?.isUppercase == true, !label.contains("%"),
              !notSettings.contains(where: label.hasPrefix),
              label.allSatisfy({ $0.isLetter || $0.isNumber || " ’'-,&".contains($0) }) else { return false }
        if (3...10).contains(words.count), settingVerbs.contains(first.lowercased()) { return true }
        // Sentence case, as Apple writes option labels (Title Case is for buttons).
        return (2...5).contains(words.count)
            && words.dropFirst().allSatisfy { $0.first?.isLowercase == true || properWords.contains(String($0)) || $0.allSatisfy(\.isUppercase) }
    }

    /// Lower-cased words of four letters or more, for linking a label to its section.
    private static func settingWords(_ text: String) -> Set<String> {
        Set(text.lowercased().split { !$0.isLetter }.filter { $0.count >= 4 }.map(String.init))
    }

    // MARK: Bangs

    /// The bang list bundled at build time (shared/bangs.json, Kagi's bangs; BANGS_JSON picks another):
    /// {"b": [[triggers, name, category, rank, url], …]}.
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
