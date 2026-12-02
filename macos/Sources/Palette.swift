// The palette window and its controller: modes, keys, actions.

import AppKit
import Carbon.HIToolbox
import QuickLookThumbnailing

enum Mode: Equatable, CaseIterable {
    case root, clipboard, emoji, logos, files, snippets, ai, menu, running, calendar, scriptArgument, scriptOutput, prompt, shortcuts, calcHistory, fonts, uninstall, displays, screenshots, contacts
    case windows // Switch Windows (SwitchWindows.swift)
    case extensionCommand // a running Raycast extension command (Extensions/ExtensionView.swift)

    /// Settings key for keywords, and the root command that opens the mode.
    var id: String {
        switch self {
        case .root: "root"
        case .clipboard: "clipboard"
        case .emoji: "emoji"
        case .logos: "logos"
        case .files: "files"
        case .snippets: "snippets"
        case .ai: "ai"
        case .menu: "menu"
        case .running: "running"
        case .calendar: "calendar"
        case .scriptArgument: "script-argument"
        case .scriptOutput: "script-output"
        case .prompt: "prompt"
        case .shortcuts: "shortcuts"
        case .calcHistory: "calc-history"
        case .fonts: "fonts"
        case .uninstall: "uninstall"
        case .displays: "displays"
        case .screenshots: "screenshots"
        case .contacts: "contacts"
        case .windows: "windows"
        case .extensionCommand: "extension"
        }
    }

    var command: String { "cmd:" + id }

    static func forCommand(_ action: String) -> Mode? { allCases.first { $0 != .root && $0.command == action } }

    var placeholder: String {
        switch self {
        case .root: "Search, calculate, ask anything…"
        case .clipboard: "Search clipboard history…"
        case .emoji: "Search emoji…"
        case .logos: "Search SVG logos…"
        case .files: "Search files by name…"
        case .snippets: "Search snippets…"
        case .ai: "Ask anything…"
        case .menu: "Search menu items…"
        case .running: "Search running apps…"
        case .calendar: "Search today's and tomorrow's events, or type one to add it…"
        case .scriptArgument: "Argument…"
        case .scriptOutput: ""
        case .prompt: ""
        case .shortcuts: "Search keyboard shortcuts…"
        case .calcHistory: "Search past calculations…"
        case .fonts: "Search fonts…"
        case .uninstall: ""
        case .displays: "Search resolutions…"
        case .screenshots: "Search screenshots by text, name or date…"
        case .contacts: "Search contacts…"
        case .windows: "Search windows by title or app…"
        case .extensionCommand: "Search…"
        }
    }

    var title: String {
        switch self {
        case .root: "BetterPalette"
        case .clipboard: "Clipboard History"
        case .emoji: "Emoji"
        case .logos: "Brand Icons (simple-icons)"
        case .files: "Files"
        case .snippets: "Snippets"
        case .ai: "AI"
        case .menu: "Menu Items"
        case .running: "Running Apps"
        case .calendar: "My Schedule"
        case .scriptArgument, .scriptOutput: "Script"
        case .prompt: ""
        case .shortcuts: "Keyboard Shortcuts"
        case .calcHistory: "Calculator History"
        case .fonts: "Fonts"
        case .uninstall: "Uninstall"
        case .displays: "Display Resolution"
        case .screenshots: "Screenshots"
        case .contacts: "Contacts"
        case .windows: "Switch Windows"
        case .extensionCommand: "Extension"
        }
    }
}

struct RecentItem: Codable, Equatable, Hashable { let kind: Int; let title: String; let subtitle: String; let action: String }

/// An AI command on the selected text ("Fix Spelling and Grammar"): name, SF Symbol, instruction.
struct AICommand: Codable, Equatable, Hashable, Identifiable {
    var id = UUID()
    var name: String
    var symbol: String = "sparkles"
    var prompt: String
    /// Empty: the model from Settings → AI. Otherwise a model's name, "model@Name" for one of the other
    /// providers, or "apple" for the on-device model (AI+Models.swift).
    var model = ""

    init(id: UUID = UUID(), name: String, symbol: String = "sparkles", prompt: String, model: String = "") {
        self.id = id; self.name = name; self.symbol = symbol; self.prompt = prompt; self.model = model
    }

    // Tolerant: files from before `model` keep loading.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decodeIfPresent(UUID.self, forKey: .id) ?? UUID()
        name = try c.decode(String.self, forKey: .name)
        symbol = try c.decodeIfPresent(String.self, forKey: .symbol) ?? "sparkles"
        prompt = try c.decodeIfPresent(String.self, forKey: .prompt) ?? ""
        model = try c.decodeIfPresent(String.self, forKey: .model) ?? ""
    }

    /// The selection is needed unless the prompt reads the clipboard instead ("Summarize {clipboard}").
    static func needsSelection(_ prompt: String) -> Bool {
        Placeholders.uses("selection", in: prompt, snippet: SnippetStore.lookup) || !Placeholders.uses("clipboard", in: prompt, snippet: SnippetStore.lookup)
    }

    static let defaults: [AICommand] = [
        AICommand(name: "Fix Spelling and Grammar", symbol: "checkmark.bubble", prompt: "Fix the spelling and grammar of the text below. Keep its meaning, tone and formatting. Reply with the corrected text only."),
        AICommand(name: "Improve Writing", symbol: "wand.and.stars", prompt: "Rewrite the text below to be clearer and more concise, keeping its meaning and tone. Reply with the rewritten text only."),
        AICommand(name: "Make Shorter", symbol: "arrow.down.right.and.arrow.up.left", prompt: "Shorten the text below to about half its length, keeping the key points. Reply with the shorter text only."),
        AICommand(name: "Make More Professional", symbol: "briefcase", prompt: "Rewrite the text below in a professional, friendly tone. Reply with the rewritten text only."),
        AICommand(name: "Summarize", symbol: "text.append", prompt: "Summarize the text below in 3 short bullet points."),
        AICommand(name: "Explain", symbol: "questionmark.bubble", prompt: "Explain the text below simply, in a few sentences."),
        AICommand(name: "Translate to English", symbol: "character.bubble", prompt: "Translate the text below to English. Reply with the translation only."),
        AICommand(name: "Translate to French", symbol: "character.bubble", prompt: "Translate the text below to French. Reply with the translation only."),
    ]
}

final class Palette: NSObject, NSTextFieldDelegate, NSWindowDelegate {
    let panel: LauncherPanel
    let field = NSTextField()
    let modeChip = ModeChip(labelWithString: "") // a click goes back as Esc would (goBack)
    let results = ResultsView()
    private let grid = TileGridView() // extension Grid views, Brand Icons, Screenshots; mirrors results.selected
    /// Brand Icons' and Screenshots' tiles (the grid's source in those modes), and the screenshots' thumbnails.
    private let tiles = TileList()
    private let shotThumbs = TileImageCache()
    private static let logoTiles = ExtGridStyle(columns: 6, aspect: 1, fill: false, inset: 0.26)
    private static let shotTiles = ExtGridStyle(columns: 4, aspect: 1.6, fill: false, inset: 0.04)
    private let emojiGrid = GlyphGrid() // the emoji mode's tiles; mirrors results.selected
    let detail = DetailView()
    let actionPanel = ActionPanelView()
    let footer = FooterView()
    /// Date and time in the search bar's top-right corner on the empty search (Settings → General → Palette).
    private let clock = NSTextField(labelWithString: "")
    private var clockTimer: Timer?
    private let askHint: FooterView = { let v = FooterView(); v.plain = true; v.hints = [.init(label: "Ask AI", keys: ["⇥"])]; v.isHidden = true; return v }()
    private let content = NSView()

    private(set) var mode: Mode = .root
    private var root = CoreIndex()
    private let emojiIndex = CoreIndex()
    private let logoIndex = CoreIndex()
    private var emojiAll: [Hit] = []
    private var logoMeta: [String: Providers.Logo] = [:]
    private var logoAll: [Hit] = []
    var hits: [Hit] = []
    let chat = AIChat()
    /// Files in root search and recent files (RootFiles.swift), Quick Look on ⌘Y (QuickLook.swift).
    let rootFiles = RootFilesState()
    let quickLook = QuickLookController()
    private var menuCommands: [MenuCommand] = []
    private var agenda: [AgendaEvent] = []
    /// What My Schedule's text reads as an event, for its Create row.
    private var calendarDraft: EventDraft?
    private var scripts: [ScriptCommand] = []
    private var pendingScript: ScriptCommand?
    /// `inline` scripts: last output line per script, and when it ran.
    private var inlineOutput: [String: (text: String, at: Date)] = [:]
    private var inlineRunning = Set<String>()
    private var scriptOutputText = ""
    private var menuIndex = CoreIndex()
    private var menuApp: NSRunningApplication?
    private var menuLoading = false
    private var extensionView: ExtensionView?
    private var extensionStop: DispatchWorkItem?
    private var inlineClips: [Int64: ClipItem] = [:]
    private var recentEmoji: [String] = UserDefaults.standard.stringArray(forKey: "recentEmoji") ?? ["👍", "❤️", "😂", "🙏", "✅"]
    private var emojiNames: [String: String] = [:]
    private let fileSearch = FileSearch()
    private var fileDebounce: DispatchWorkItem?
    private var clips: [ClipItem] = []
    private var clipFilter: ClipItem.Kind? = nil
    private let clipFilterBar = FilterBar()
    private static let clipFilters: [(String, ClipItem.Kind?)] = [("All", nil), ("Text", .text), ("Link", .link), ("Email", .email), ("Image", .image), ("File", .file), ("Color", .color)]
    private var snippetTag: String? = nil
    /// Clipboard items queued with ⌘⇧↵, pasted together with ⌥↵ (in the order added).
    private var pasteStack: [Int64] = []
    private var fontFamilies: [String] = []
    private var aiEmoji: [String: [String]] = [:]
    private var uninstallItems: [Uninstaller.Item] = []
    private var displayOptions: [DisplayModes.Option] = []
    private var uninstallName = ""
    private var clipThumbs: [Int64: NSImage] = [:]
    private var recents: [RecentItem] = []
    private let recentsFile = Settings.directory.appendingPathComponent("recents.json")
    private let frecencyFile = Settings.directory.appendingPathComponent("frecency.tsv")
    private var rates: (date: String, rates: [String: Double])?
    private var loaded: [String: Int] = [:]
    var onOpenSettings: () -> Void = {}
    var onOpenStore: () -> Void = {}
    /// Menu-bar state changed (Caffeinate).
    var onStatusChange: () -> Void = {}
    var onOpenSettingsPage: (SettingsPage) -> Void = { _ in }
    /// The inline text prompt (.prompt mode): what ↵ does with the typed text.
    private var pendingPrompt: (title: String, submit: (String) -> Void)?
    /// Choices for the prompt (a snippet's {argument options=…}), listed as rows to pick from.
    private var promptOptions: [String] = []
    /// Per option: a line under it and an icon (Create Event's calendars: the event, the calendar's colour).
    private var promptDetails: [String: String] = [:]
    private var promptIcons: [String: NSImage] = [:]
    /// An emoji to draw on each choice's row instead of an icon (Skin Tone…: the emoji in that tone).
    private var promptGlyphs: [String] = []
    var onQuit: () -> Void = {}

    private var activity: NSObjectProtocol?
    // Set by applyScale() from Settings → General → Palette size.
    private var width: CGFloat = 760, height: CGFloat = 480, fieldHeight: CGFloat = 66, footerHeight: CGFloat = 40
    private var scale: CGFloat = 1

    override init() {
        panel = LauncherPanel(contentRect: NSRect(x: 0, y: 0, width: width, height: height),
                              styleMask: [.nonactivatingPanel, .borderless, .fullSizeContentView], backing: .buffered, defer: false)
        super.init()
        buildWindow()
        recents = (try? JSONDecoder().decode([RecentItem].self, from: Data(contentsOf: recentsFile))) ?? []
        fileSearch.onResults = { [unowned self] in if self.mode == .files { self.showFiles() } }
        panel.quickLook = quickLook
        quickLook.level = panel.level
        quickLook.item = { [unowned self] in self.quickLookURL() }
        quickLook.keyHandler = { [unowned self] in self.handleKey($0) }
        quickLook.sourceFrame = { [unowned self] in
            guard let r = self.results.rect(of: self.results.selected) else { return .zero }
            return self.panel.convertToScreen(self.results.convert(NSRect(x: r.minX + 10, y: r.minY + 4, width: r.height - 8, height: r.height - 8), to: nil))
        }
    }

    /// What ⌘Y previews: a clipboard item (as a file), or a file row (root search's files, Recent Files, Files, Screenshots).
    func quickLookURL() -> URL? {
        if let c = selectedClip { return quickLook.file(for: c) }
        if let hit = selectedHit, hit.kind == .file { return URL(fileURLWithPath: hit.action) }
        return nil
    }

    // MARK: Indexes

    /// The options inside System Settings panes are read in the background, then appended to the root index.
    private var loadingSettingOptions = false

    func reloadIndexes() {
        let s = Settings.shared.data
        let index = CoreIndex()
        loaded["apps"] = Providers.apps(into: index)
        if s.systemSettings {
            loaded["settings"] = Providers.settingsPanes(into: index)
            Providers.settingOptions(into: index)
        }
        if s.systemSettings, Providers.settingOptionsCache == nil, !loadingSettingOptions {
            loadingSettingOptions = true
            DispatchQueue.global(qos: .utility).async { [weak self] in
                let options = Providers.loadSettingOptions()
                DispatchQueue.main.async {
                    guard Providers.settingOptionsCache == nil else { return } // already in (the self-test sets it)
                    Providers.settingOptionsCache = options
                    // Into whichever root index is current (a rebuild in between already has them if it ran after).
                    if let self, Settings.shared.data.systemSettings { Providers.settingOptions(into: self.root) }
                }
            }
        }
        if s.bangs { loaded["bangs"] = Providers.bangs(into: index) }
        Providers.commands(into: index, settings: s)
        if !Settings.isTestRun { ScriptCommands.installExampleIfEmpty() }
        scripts = ScriptCommands.scan()
        for c in scripts { index.add(.command, c.title, c.package == "Script" ? "Script" : "\(c.package) · Script", c.action, keywords: "script") }
        loaded["scripts"] = scripts.count
        ExtensionMenuBar.shared.sync { [weak self] action, launch, configure in self?.show(mode: .root); self?.openExtension(action, configure: configure, launch: launch) }
        index.finishLoading()
        index.setDefaultCurrency(s.defaultCurrency)
        if let rates { index.setRates(base: "EUR", date: rates.date, rates: rates.rates) }
        // Ranking history survives rebuilds and relaunches.
        index.frecency = (try? String(contentsOf: frecencyFile, encoding: .utf8)) ?? ""
        index.setAliases(s.aliases)
        root = index
        if emojiAll.isEmpty {
            loaded["emoji"] = Providers.emoji(into: emojiIndex)
            emojiIndex.finishLoading()
            let path = "/System/Library/PrivateFrameworks/CoreEmoji.framework/Versions/A/Resources/en.lproj/AppleName.strings"
            let names = (NSDictionary(contentsOfFile: path) as? [String: String]) ?? [:]
            emojiNames = names
            // Unicode's order and groups (smileys first); anything Apple names that the list lacks goes last.
            let ordered = Providers.emojiOrder()
            // Only emoji this macOS can draw (Apple names every one it supports): newer Unicode ones show as "?".
            emojiAll = ordered.filter { names.isEmpty || names[$0.emoji] != nil }.map { e in
                var h = Hit(kind: .emoji, title: e.emoji, subtitle: names[e.emoji] ?? e.name, action: "emoji:\(e.emoji)")
                h.detail = e.group
                return h
            }
            if emojiAll.isEmpty {
                emojiAll = names.sorted { $0.key.unicodeScalars.first!.value < $1.key.unicodeScalars.first!.value }
                    .map { Hit(kind: .emoji, title: $0.key, subtitle: $0.value, action: "emoji:\($0.key)") }
            }
        }
        if panel.isVisible { refresh() }
        Icons.prewarm(root.catalog.filter { $0.kind == .app }.map(\.action) + ["/System/Applications/System Settings.app"])
        ExtensionRegistry.prewarmIcons()
        // Parsed JSON is autoreleased: release pages once the current pool has drained.
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { Memory.releaseFreedPages() }
    }

    /// Live reload (ScriptWatcher): re-reads the script folders' headers and rebuilds the index only when what
    /// search shows changed (a saved script body, or a file that isn't a script, costs a scan and nothing else).
    func reloadScriptsIfChanged() {
        guard ScriptCommands.signature(ScriptCommands.scan()) != ScriptCommands.signature(scripts) else { return }
        reloadIndexes()
    }

    var indexSummary: [String: Int] { loadLogos(); return loaded } // Settings → About shows every count
    /// Everything that can get an alias or hotkey (Settings → Commands).
    var commandCatalog: [Hit] { root.catalog }

    func applyAliases() { root.setAliases(Settings.shared.data.aliases) }

    /// Runs a command straight from its own hotkey: apps, system/window commands, snippets and URLs
    /// run without showing the palette; modes and extensions open it.
    func runFromHotkey(_ action: String) {
        guard let hit = root.catalog.first(where: { $0.action == action }) ?? extensionHit(action) else { return }
        if let target = Mode.forCommand(action) { show(mode: target); return }
        if action.hasPrefix("ext:") { show(mode: .root); open(hit); return }
        if hit.kind == .snippet, let s = snippet(for: hit) { insertSnippet(s); return }
        open(hit)
    }

    private func extensionHit(_ action: String) -> Hit? {
        action.hasPrefix("ext:") ? Hit(kind: .command, title: action, subtitle: "", action: action) : nil
    }
    var rootIndex: CoreIndex { root }
    var emojiIndexForTests: CoreIndex { emojiIndex }
    var logoIndexForTests: CoreIndex { loadLogos(); return logoIndex }

    /// Brand Icons load the first time they're used (about 15 ms), not at launch: 3,464 logos in the
    /// index, their metadata and the sorted list are ~2 MB that most sessions never need.
    private func loadLogos() {
        guard logoMeta.isEmpty else { return }
        logoMeta = Providers.logos(into: logoIndex)
        logoIndex.finishLoading()
        loaded["logos"] = logoMeta.count
        logoAll = logoMeta.values.sorted { $0.title.lowercased() < $1.title.lowercased() }
            .map { Hit(kind: .logo, title: $0.title, subtitle: "#\($0.hex) · \($0.slug)", action: "logo:\($0.slug)") }
    }

    func setRates(date: String, rates: [String: Double]) {
        self.rates = (date, rates)
        root.setRates(base: "EUR", date: date, rates: rates)
        if panel.isVisible { refresh() }
    }

    func setDefaultCurrency(_ code: String) {
        root.setDefaultCurrency(code)
        if panel.isVisible { refresh() }
    }

    // MARK: Window

    private func buildWindow() {
        panel.level = .floating
        panel.isFloatingPanel = true
        panel.hidesOnDeactivate = false
        panel.becomesKeyOnlyIfNeeded = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient, .ignoresCycle]
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.isMovable = true
        panel.isMovableByWindowBackground = true // drag by the search row or footer, like Spotlight
        panel.animationBehavior = .none
        panel.delegate = self
        panel.keyHandler = { [unowned self] in self.handleKey($0) }
        footer.onClick = { [unowned self] in self.press($0.keys) }
        // The rest of the palette with the mouse (ROADMAP 6.33): what a click does is what the keys do.
        footer.onLeftClick = { [unowned self] in self.press(["⇥"]) } // only where ⇥ cycles the pill's filter (updateFooter)
        askHint.onClick = { [unowned self] in self.press($0.keys) } // "Ask AI ⇥"
        clipFilterBar.onHint = { [unowned self] in self.press(["⇥"]) }
        modeChip.onClick = { [unowned self] in self.goBack() }
        // With the actions open, a click anywhere else closes them (and does nothing else), as in Raycast.
        panel.mouseDownHandler = { [unowned self] event in
            guard self.actionsOpen else { return false }
            if self.actionPanel.bounds.contains(self.actionPanel.convert(event.locationInWindow, from: nil)) { return false }
            self.closeActions()
            return true
        }
        panel.onInput = { [unowned self] event in InputLatency.shared.record(event, in: self.panel.contentView ?? self.results) }

        let blur = NSVisualEffectView(frame: NSRect(x: 0, y: 0, width: width, height: height))
        blur.material = .popover
        blur.blendingMode = .behindWindow
        blur.state = .active
        blur.maskImage = PanelChrome.mask(radius: 18) // a layer corner radius leaks the blur at the corners
        blur.addSubview(PanelChrome(frame: blur.bounds, kind: .tint, radius: 18))
        panel.contentView = blur

        modeChip.font = .systemFont(ofSize: 12, weight: .semibold)
        modeChip.textColor = .secondaryLabelColor
        modeChip.frame = NSRect(x: 18, y: height - fieldHeight + 21, width: 0, height: 18)

        field.isBordered = false
        field.drawsBackground = false
        field.focusRingType = .none
        field.font = .systemFont(ofSize: 19)
        field.textColor = .labelColor
        field.delegate = self
        field.cell?.usesSingleLineMode = true
        field.cell?.isScrollable = true
        field.cell?.wraps = false
        let separator = NSBox(frame: NSRect(x: 0, y: height - fieldHeight, width: width, height: 1))
        separator.boxType = .separator
        separator.isHidden = true // Raycast 2: no rule under the search field

        content.frame = NSRect(x: 0, y: footerHeight, width: width, height: height - fieldHeight - footerHeight)
        results.clipsToBounds = true
        results.onActivate = { [unowned self] in self.runAction(0) }
        results.onSelect = { [unowned self] _ in self.selectionChanged() }
        footer.frame = NSRect(x: 0, y: 0, width: width, height: footerHeight)
        actionPanel.isHidden = true
        actionPanel.onActivate = { [unowned self] i in self.runActionFromPanel(i) }

        for v in [modeChip, field, askHint, clock, separator, content, footer, actionPanel] as [NSView] { blur.addSubview(v) }
        clock.isHidden = true
        clock.alignment = .right
        content.addSubview(results)
        content.addSubview(grid)
        grid.onSelect = { [unowned self] in self.results.selected = $0 }
        grid.onActivate = { [unowned self] in self.runAction(0) }
        grid.onContextMenu = { [unowned self] _ in self.openActions() } // right-click = ⌘K, as on the list
        grid.dragURL = { [unowned self] i in self.mode == .screenshots && self.hits.indices.contains(i) ? URL(fileURLWithPath: self.hits[i].action) : nil }
        shotThumbs.onReady = { [weak self] in self?.gridPictureLanded() }
        content.addSubview(detail)
        content.addSubview(clipFilterBar)
        content.addSubview(emojiGrid)
        emojiGrid.isHidden = true
        emojiGrid.clipsToBounds = true
        emojiGrid.onSelect = { [unowned self] in self.results.selected = $0 }
        emojiGrid.onActivate = { [unowned self] in self.runAction(0) }
        clipFilterBar.items = Self.clipFilters.map(\.0)
        clipFilterBar.isHidden = true
        clipFilterBar.onSelect = { [unowned self] i in
            if self.mode == .files { self.fileSearch.byContent = i == 1 } else { self.clipFilter = Self.clipFilters[i].1 }
            self.refresh()
        }
        blur.addSubview(PanelChrome(frame: blur.bounds, kind: .border, radius: 18))
        results.onContextMenu = { [unowned self] _ in self.openActions() } // right-click = ⌘K, as in Raycast and Wox
        results.dragURL = { [unowned self] i in
            guard self.mode != .clipboard, self.hits.indices.contains(i) else { return nil }
            let hit = self.hits[i]
            return hit.kind == .app || hit.kind == .file ? URL(fileURLWithPath: hit.action) : nil
        }
        results.onDropFiles = { [unowned self] in self.showDroppedFiles($0) }
        panel.onFlagsChanged = { [unowned self] in self.modifiersChanged($0) }
        AppStats.shared.onUpdate = { [weak self] in self?.refreshStatBadges() }
        CalendarAgenda.shared.onUpdate = { [weak self] in
            guard let self, self.panel.isVisible, self.mode == .root, self.query.isEmpty else { return }
            self.refresh() // the "Up Next" meeting appeared, moved or ended
        }
        if !Settings.isTestRun { CalendarAgenda.shared.refresh() }
        applyScale()
    }

    // MARK: ⌘ number hints, app stats

    private var numbersWork: DispatchWorkItem?

    /// Holding ⌘ alone shows ⌘1…⌘9 on the visible rows after a beat (no flicker on quick ⌘K / ⌘C).
    private func modifiersChanged(_ flags: NSEvent.ModifierFlags) {
        numbersWork?.cancel()
        guard flags.intersection([.command, .shift, .control, .option]) == .command, !actionsOpen, !results.isHidden else {
            results.showNumbers = false
            return
        }
        let work = DispatchWorkItem { [weak self] in self?.results.showNumbers = true }
        numbersWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15, execute: work)
    }

    private func statBadges(for hit: Hit) -> [String] {
        guard Settings.shared.data.appStats else { return [] }
        let path: String?
        if hit.kind == .app { path = hit.action }
        else if hit.action.hasPrefix("run:"), let pid = Int32(hit.action.dropFirst(4)) { path = NSRunningApplication(processIdentifier: pid)?.bundleURL?.path }
        else { path = nil }
        return path.flatMap { AppStats.shared.stat(forPath: $0) }.map(AppStats.badges) ?? []
    }

    /// New samples: update the pills in place (no re-query, selection and scroll kept).
    private func refreshStatBadges() {
        guard panel.isVisible, mode == .root || mode == .running, hits.count == results.rows.count else { return }
        var rows = results.rows
        var changed = false
        for i in hits.indices {
            let badges = statBadges(for: hits[i])
            if rows[i].badges != badges { rows[i].badges = badges; changed = true }
        }
        if changed { results.setRows(rows, keepingSelection: results.selected) }
    }

    // MARK: Context menu (⌘M, right-click)

    private final class MenuHandler: NSObject {
        let run: () -> Void
        init(_ run: @escaping () -> Void) { self.run = run }
        @objc func fire() { run() }
    }

    private func menuItem(_ title: String, image: NSImage? = nil, shortcut: String = "", _ run: @escaping () -> Void) -> NSMenuItem {
        let handler = MenuHandler(run)
        let item = NSMenuItem(title: title, action: #selector(MenuHandler.fire), keyEquivalent: "")
        item.target = handler
        item.representedObject = handler // the item keeps its handler alive
        item.image = image
        // "⌘⇧↵" → key equivalent, shown on the right and live while the menu is open.
        var mods: NSEvent.ModifierFlags = []
        var key = shortcut
        for (symbol, flag) in [("⌘", NSEvent.ModifierFlags.command), ("⇧", .shift), ("⌥", .option), ("⌃", .control)] where key.contains(symbol) {
            mods.insert(flag)
            key = key.replacingOccurrences(of: symbol, with: "")
        }
        let keys = ["↵": "\r", "⌫": "\u{8}", "⇥": "\t", "↑": "\u{F700}", "↓": "\u{F701}"]
        if let k = keys[key] ?? (key.count == 1 ? key.lowercased() : nil) {
            item.keyEquivalent = k
            item.keyEquivalentModifierMask = mods
        }
        return item
    }

    /// The file behind the selection: an app, a file result, a running app, a copied file.
    private var selectedFileURL: URL? {
        if let c = selectedClip, c.kind == .file, let first = c.text.split(separator: "\n").first { return URL(fileURLWithPath: String(first)) }
        guard let hit = selectedHit else { return nil }
        if hit.kind == .app || hit.kind == .file { return URL(fileURLWithPath: hit.action) }
        if hit.action.hasPrefix("run:"), let pid = Int32(hit.action.dropFirst(4)) { return NSRunningApplication(processIdentifier: pid)?.bundleURL }
        return nil
    }

    /// Finder-style items for a file (Open With, Show in Finder, Share, Move to Trash…), then the ⌘K actions.
    func contextMenu() -> NSMenu {
        let menu = NSMenu()
        menu.autoenablesItems = false
        if let url = selectedFileURL, FileManager.default.fileExists(atPath: url.path) {
            let isApp = url.pathExtension == "app"
            if !isApp {
                let apps = NSWorkspace.shared.urlsForApplications(toOpen: url)
                if !apps.isEmpty {
                    let preferred = NSWorkspace.shared.urlForApplication(toOpen: url)
                    let sub = NSMenu()
                    for app in apps.prefix(16) {
                        let name = FileManager.default.displayName(atPath: app.path).replacingOccurrences(of: ".app", with: "")
                        sub.addItem(menuItem(name + (app == preferred ? " (default)" : ""), image: Icons.thumbnail(NSWorkspace.shared.icon(forFile: app.path), points: 16)) { [unowned self] in
                            self.hide()
                            NSWorkspace.shared.open([url], withApplicationAt: app, configuration: NSWorkspace.OpenConfiguration())
                        })
                    }
                    let item = NSMenuItem(title: "Open With", action: nil, keyEquivalent: "")
                    item.submenu = sub
                    menu.addItem(item)
                }
            }
            menu.addItem(menuItem("Show in Finder") { [unowned self] in self.hide(); NSWorkspace.shared.activateFileViewerSelecting([url]) })
            menu.addItem(menuItem("Copy Path") { [unowned self] in self.copy(url.path, label: "Copied path") })
            menu.addItem(menuItem("Copy Name") { [unowned self] in self.copy(url.lastPathComponent, label: "Copied name") })
            let share = NSSharingServicePicker(items: [url]).standardShareMenuItem
            menu.addItem(share)
            if FileManager.default.isDeletableFile(atPath: url.path), !url.path.hasPrefix("/System/") {
                menu.addItem(.separator())
                menu.addItem(menuItem("Move to Trash") { [unowned self] in
                    NSWorkspace.shared.recycle([url]) { _, error in
                        HUD.show(error == nil ? "Moved “\(url.lastPathComponent)” to Trash" : "Couldn't move to Trash")
                        if error == nil { self.refresh() }
                    }
                })
            }
        }
        let list = actions()
        if !list.isEmpty {
            if menu.numberOfItems > 0 { menu.addItem(.separator()) }
            for a in list { menu.addItem(menuItem(a.title, shortcut: a.shortcut, a.run)) }
        }
        return menu
    }

    private func showContextMenu() {
        guard !results.isHidden || !grid.isHidden, results.rows.indices.contains(results.selected) else { return }
        numbersWork?.cancel()
        results.showNumbers = false
        closeActions()
        let menu = contextMenu()
        guard menu.numberOfItems > 0 else { return }
        if !grid.isHidden, let r = grid.rect(of: results.selected) { menu.popUp(positioning: nil, at: NSPoint(x: r.minX + 8, y: r.maxY - 4), in: grid); return }
        let r = results.rect(of: results.selected) ?? NSRect(x: 0, y: 0, width: results.bounds.width, height: results.rowHeight)
        menu.popUp(positioning: nil, at: NSPoint(x: r.minX + 48, y: r.maxY - 4), in: results)
    }

    /// Palette size: Compact is Raycast's metrics; Comfortable and Large scale everything (window, text, rows, icons).
    func applyScale() {
        let s = CGFloat(Settings.shared.data.paletteScale)
        scale = s
        width = round(760 * s)
        height = round(480 * s)
        fieldHeight = round(66 * s) // a roomy search row: easy to grab and drag
        footerHeight = round(40 * s)
        panel.setContentSize(NSSize(width: width, height: height))
        panel.contentView?.frame = NSRect(x: 0, y: 0, width: width, height: height)
        field.font = .systemFont(ofSize: round(19 * s))
        modeChip.font = .systemFont(ofSize: round(12 * s), weight: .semibold)
        content.frame = NSRect(x: 0, y: footerHeight, width: width, height: height - fieldHeight - footerHeight)
        footer.frame = NSRect(x: 0, y: 0, width: width, height: footerHeight)
        results.scale = s
        emojiGrid.scale = s
        clipFilterBar.scale = s
        actionPanel.scale = s
        footer.scale = s
        askHint.scale = s
        layoutContent()
        panel.invalidateShadow()
    }

    func layoutContent() {
        let extDetail = mode == .extensionCommand && extensionView?.isDetailView == true
        let aiPane = mode == .ai && !aiView.isList // the conversation or the translator; the chat list previews beside itself
        let split = mode == .clipboard || mode == .snippets || mode == .files || mode == .fonts || (mode == .extensionCommand && extensionView?.showsSideDetail == true)
            || (mode == .ai && aiView == .history)
        let h = content.bounds.height
        let listWidth = split ? floor(width * 0.42) : width
        results.frame = NSRect(x: 4, y: 4, width: listWidth - 8, height: h - 8)
        clipFilterBar.isHidden = mode != .clipboard && !(mode == .files && !FileSearch.isPath(query))
        clipFilterBar.items = mode == .files ? ["Name", "Contents"] : Self.clipFilters.map(\.0)
        clipFilterBar.selected = mode == .files ? (fileSearch.byContent ? 1 : 0) : (Self.clipFilters.firstIndex { $0.1 == clipFilter } ?? 0)
        if !clipFilterBar.isHidden {
            let barH = round(26 * scale)
            clipFilterBar.scale = scale
            clipFilterBar.frame = NSRect(x: 12, y: h - barH - 2, width: listWidth - 20, height: barH)
            results.frame.size.height -= barH + 6
        }
        detail.frame = NSRect(x: listWidth, y: 0, width: width - listWidth, height: h)
        detail.isHidden = !split
        let extGrid = mode == .extensionCommand && extensionView?.showsGrid == true
        let builtInGrid = mode == .logos || mode == .screenshots
        grid.frame = results.frame
        grid.isHidden = !extGrid && !builtInGrid
        results.isHidden = aiPane || mode == .scriptOutput || mode == .emoji || extDetail || extGrid || builtInGrid
        emojiGrid.isHidden = mode != .emoji
        emojiGrid.frame = NSRect(x: 4, y: 4, width: width - 8, height: h - 8)
        if aiPane || mode == .scriptOutput || extDetail { detail.frame = NSRect(x: 0, y: 0, width: width, height: h); detail.isHidden = false }
        let chipWidth = mode == .root ? 0 : ceil(modeChip.attributedStringValue.size().width) + 14
        modeChip.frame.size.width = chipWidth
        let clockWidth: CGFloat = clock.isHidden ? 0 : ceil(clock.attributedStringValue.size().width) + 8
        let hintWidth: CGFloat = askHint.isHidden ? clockWidth : round(96 * scale)
        let fieldFont = field.font ?? .systemFont(ofSize: 19)
        let fh = ceil(fieldFont.ascender - fieldFont.descender + fieldFont.leading) + 6
        let fieldY = height - fieldHeight + floor((fieldHeight - fh) / 2) + 2
        field.frame = NSRect(x: 18 + chipWidth, y: fieldY, width: width - 36 - chipWidth - hintWidth, height: fh)
        modeChip.frame = NSRect(x: 18, y: fieldY + floor((fh - round(18 * scale)) / 2), width: chipWidth, height: round(18 * scale))
        panel.invalidateCursorRects(for: modeChip) // its hand cursor follows its width
        askHint.frame = NSRect(x: width - 18 - hintWidth, y: fieldY + floor((fh - round(30 * scale)) / 2), width: hintWidth, height: round(30 * scale))
        let ch = ceil(clock.attributedStringValue.size().height)
        clock.frame = NSRect(x: width - 18 - clockWidth, y: fieldY + floor((fh - ch) / 2), width: clockWidth, height: ch)
    }

    // MARK: Show / hide

    /// The main hotkey. Pressed again on an empty root search it opens Clipboard History,
    /// so ⌘Space ⌘Space reaches the clipboard without moving a finger. Pressed again after that, it closes.
    func primaryHotkey() {
        if !panel.isVisible { show(mode: .root); return }
        if mode == .root && query.isEmpty { enter(.clipboard); return }
        hide()
    }

    func toggle(mode requested: Mode = .root) {
        if panel.isVisible && mode == requested { hide() } else { show(mode: requested) }
    }

    func show(mode requested: Mode = .root, query initial: String? = nil) {
        // An app installed while FSEvents wasn't looking (AppWatcher): checked off the main thread, at most
        // every few minutes.
        AppWatcher.shared.checkIfStale()
        // Reopening keeps what you typed (and the mode you were in), selected so typing replaces it.
        let s = Settings.shared.data
        let keep = !panel.isVisible && requested == .root && initial == nil && s.keepQuery && keepOnNextShow && (mode != .root || !query.isEmpty)
            && (s.keepQueryFor <= 0 || Date().timeIntervalSince(hiddenAt) < s.keepQueryFor) && mode != .prompt
        if keep {
            refresh()
        } else if !panel.isVisible || mode != requested {
            enter(requested)
        }
        if let initial { field.stringValue = initial; controlTextDidChange(Notification(name: NSControl.textDidChangeNotification)) }
        let mouse = NSEvent.mouseLocation
        let screen = (Settings.shared.data.showOnActiveScreen ? Self.activeWindowScreen() : nil)
            ?? NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main!
        let frame = screen.visibleFrame
        // Spotlight's spot: horizontally centred, top edge about a fifth of the way down.
        // After a drag, the user's spot (stored relative to the screen, so it works on any display).
        var top = frame.maxY - frame.height * 0.2
        var centerX = frame.midX
        if let p = Settings.shared.data.palettePosition, p.count == 2 {
            centerX = frame.minX + frame.width * p[0]
            top = frame.minY + frame.height * p[1]
        }
        let x = min(max(frame.minX, centerX - width / 2), frame.maxX - width)
        let y = min(max(frame.minY, top - height), frame.maxY - height)
        positioning = true
        panel.setFrameOrigin(NSPoint(x: x, y: y))
        positioning = false
        // Accessory apps get App Nap when idle; opt out while the panel is on screen.
        if activity == nil { activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .latencyCritical], reason: "palette visible") }
        panel.makeKeyAndOrderFront(nil)
        TileGridView.warmFonts()
        panel.makeFirstResponder(field)
        field.currentEditor()?.selectAll(nil)
        panel.invalidateShadow()
        if Settings.shared.data.appStats { AppStats.shared.start() }
        if !Settings.isTestRun { CalendarAgenda.shared.refresh() } // for the next open, or onUpdate if it changed
        updateClock()
        updateAskHint()
        clockTimer?.invalidate()
        clockTimer = Timer.scheduledTimer(withTimeInterval: 15, repeats: true) { [weak self] _ in self?.updateClock() }
    }

    /// The screen holding the frontmost app's front window (window bounds need no permission).
    static func activeWindowScreen() -> NSScreen? {
        guard let pid = NSWorkspace.shared.frontmostApplication?.processIdentifier,
              let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]],
              let info = list.first(where: { ($0[kCGWindowOwnerPID as String] as? pid_t) == pid && ($0[kCGWindowLayer as String] as? Int) == 0 }),
              let dict = info[kCGWindowBounds as String] as? NSDictionary, let r = CGRect(dictionaryRepresentation: dict),
              let primary = NSScreen.screens.first else { return nil }
        let center = NSPoint(x: r.midX, y: primary.frame.maxY - r.midY) // CG is top-left based
        return NSScreen.screens.first { NSMouseInRect(center, $0.frame, false) }
    }

    private var hiddenAt = Date.distantPast
    /// Something ran from the palette (a result, an action) since it last changed mode: closing then
    /// means you're done, so the next open starts fresh. Closing without having run anything (Esc, a click
    /// elsewhere) keeps what you typed, as "Reopen with what you last typed" says.
    private var ranSinceEnter = false
    private var keepOnNextShow = false

    func hide() {
        // Once per close: ordering out makes the panel resign key, which calls hide() again.
        if panel.isVisible {
            keepOnNextShow = !ranSinceEnter
            ranSinceEnter = false
        }
        hiddenAt = Date()
        footer.status = nil
        closeActions()
        quickLook.close()
        recentFilesOnHide()
        numbersWork?.cancel()
        results.showNumbers = false
        panel.orderOut(nil)
        AppStats.shared.stop()
        GlyphGrid.clearCache() // emoji bitmaps are cheap to redo; memory while hidden isn't
        ExtIcons.trim(keep: 60) // the last screenful of extension icons, for an instant reopen
        Icons.dropLogoThumbnails()
        shotThumbs.clear() // screenshot thumbnails too: nothing of a grid stays in the hidden app
        if mode == .logos || mode == .screenshots { DispatchQueue.main.asyncAfter(deadline: .now() + 1) { Memory.releaseFreedPages() } }
        clockTimer?.invalidate()
        clockTimer = nil
        if let a = activity { ProcessInfo.processInfo.endActivity(a); activity = nil }
        // Let a running extension finish what it started (e.g. fetch, then copy), then end its process.
        if mode == .extensionCommand {
            extensionStop?.cancel()
            let work = DispatchWorkItem { [weak self] in if let self, !self.panel.isVisible, self.mode == .extensionCommand { self.enter(.root) } }
            extensionStop = work
            DispatchQueue.main.asyncAfter(deadline: .now() + 8, execute: work)
        }
    }

    func windowDidResignKey(_ notification: Notification) {
        numbersWork?.cancel()
        results.showNumbers = false
        // Quick Look's panel takes the key window as it opens (or when clicked): that isn't leaving the palette.
        // The palette takes the keyboard back, so typing and ↑ ↓ stay its own; anything else is a real blur.
        if quickLook.isOpen {
            DispatchQueue.main.async { [weak self] in
                guard let self, self.panel.isVisible else { return }
                if let ql = QuickLookController.existing, ql.isKeyWindow { self.panel.makeKey(); return }
                if !self.panel.isKeyWindow, Settings.shared.data.hideOnBlur { self.hide() }
            }
            return
        }
        if Settings.shared.data.hideOnBlur { hide() }
    }

    private var positioning = false

    /// The user dragged the palette: remember where (relative to that screen's visible frame).
    func windowDidMove(_ notification: Notification) {
        guard !positioning, panel.isVisible, let screen = panel.screen else { return }
        let f = screen.visibleFrame
        Settings.shared.data.palettePosition = [Double((panel.frame.midX - f.minX) / f.width), Double((panel.frame.maxY - f.minY) / f.height)]
    }

    func resetPosition() {
        Settings.shared.data.palettePosition = nil
        if panel.isVisible { show(mode: mode) }
    }

    private func loadMenus() {
        menuApp = NSWorkspace.shared.frontmostApplication
        menuCommands = []
        menuIndex = CoreIndex()
        menuLoading = true
        let app = menuApp
        // Walking a big app's menus takes 50-300 ms of AX calls: keep it off the main thread.
        DispatchQueue.global(qos: .userInitiated).async {
            let items = MenuItems.load(for: app)
            DispatchQueue.main.async { [weak self] in
                guard let self, self.mode == .menu else { return }
                self.menuLoading = false
                self.menuCommands = items ?? []
                let index = CoreIndex()
                for (i, m) in self.menuCommands.enumerated() { index.add(.command, m.title, m.path, "menu:\(i)", keywords: m.path) }
                index.finishLoading()
                self.menuIndex = index
                if items == nil { self.menuCommands = [] ; self.menuDenied = true } else { self.menuDenied = false }
                self.refresh()
            }
        }
    }

    private var menuDenied = false

    /// Switch Windows: the last list shows at once; the fresh one (AX, off the main thread) replaces it in place.
    private func loadWindows(after delay: Double = 0) {
        SwitchWindows.reload(after: delay) { [weak self] in
            guard let self, self.mode == .windows else { return }
            self.refreshWindows(keepingSelection: true)
        }
    }

    private func refreshWindows(keepingSelection: Bool) {
        if SwitchWindows.denied {
            hits = [Hit(kind: .command, title: "Allow Accessibility to switch windows", subtitle: "Privacy & Security → Accessibility", action: "cmd:accessibility")]
            results.rows = [Row(title: hits[0].title, subtitle: hits[0].subtitle, icon: Icons.symbol("lock.shield"))]
            return
        }
        let list = SwitchWindows.search(SwitchWindows.cached, query)
        let selectedAction = selectedHit?.action
        hits = list.map { Hit(kind: .command, title: $0.displayTitle, subtitle: $0.app, action: "winid:" + $0.id) }
        let keep = hits.firstIndex { $0.action == selectedAction } ?? results.selected
        let rows = list.isEmpty
            ? [Row(title: !SwitchWindows.loadedOnce ? "Reading windows…" : query.isEmpty ? "No windows open" : "No windows match", subtitle: "", icon: Icons.symbol("macwindow"))]
            : SwitchWindows.rows(list)
        if keepingSelection { results.setRows(rows, keepingSelection: keep) } else { results.rows = rows }
    }

    private func loadAgenda() {
        let cal = CalendarAgenda.shared
        if cal.authorized { agenda = cal.upcoming(); return }
        agenda = []
        cal.requestAccess { [weak self] granted in
            guard let self, self.mode == .calendar else { return }
            self.agenda = granted ? cal.upcoming() : []
            self.refresh()
        }
    }

    func enter(_ newMode: Mode) {
        ranSinceEnter = false // e.g. ↵ on "Search Notion": you're in it, not done
        historyCursor = nil
        quickLook.close()
        if newMode == .displays { displayOptions = [] }
        // Fonts installed or removed since the last look: the family list is a quick system call, read on entry.
        if newMode == .fonts { fontFamilies = [] }
        if newMode == .contacts { ContactsSearch.shared.load { [weak self] in if self?.mode == .contacts { self?.refresh() } } }
        if newMode == .screenshots {
            // The last scan shows at once; the new one (off the main thread) and the text read since land in place.
            Screenshots.shared.onProgress = { [weak self] in if self?.mode == .screenshots, self?.panel.isVisible == true { self?.refreshScreenshots(keepingSelection: true) } }
            Screenshots.shared.refresh()
        }
        // Leaving a grid drops its pictures (the other grid's too).
        if newMode != mode && (mode == .screenshots || mode == .logos) { shotThumbs.clear(); Icons.dropLogoThumbnails() }
        defer { updateAskHint() }
        if newMode == .calendar { loadAgenda() }
        if newMode != .ai { aiReplacesSelection = false }
        // Ask AI opens on the conversation (its other views are PaletteAI.swift's).
        aiView = .chat
        aiViewBack = nil
        chatPreview = nil
        translateTimer?.cancel()
        if newMode == .menu { loadMenus() }
        if newMode == .windows { loadWindows() }
        if mode == .extensionCommand && newMode != .extensionCommand { stopExtension() }
        mode = newMode
        field.stringValue = ""
        field.placeholderString = newMode == .extensionCommand ? extensionView?.placeholder : newMode.placeholder
        modeChip.stringValue = newMode == .root ? "" : newMode == .extensionCommand ? extensionView?.host.command.title ?? newMode.title : newMode.title
        clipFilter = nil
        snippetTag = nil
        closeActions()
        layoutContent()
        refresh()
    }

    // MARK: Query

    func controlTextDidChange(_ obj: Notification) {
        historyCursor = nil
        defer { updateAskHint() }
        // "~/" or "/" in root search browses that path in Files.
        if mode == .root, FileSearch.isPath(query), query.count >= 2 {
            let text = query
            enter(.files)
            field.stringValue = text
            field.currentEditor()?.moveToEndOfDocument(nil)
            refresh()
            return
        }
        if mode == .files { layoutContent() } // the Name/Contents bar hides while browsing a path
        if mode == .root, let (target, rest) = keywordJump(query) {
            enter(target)
            field.stringValue = rest
            field.currentEditor()?.moveToEndOfDocument(nil)
            refresh()
            return
        }
        if mode == .root, let space = query.firstIndex(of: " "), let action = extensionAction(forKeyword: query[..<space].lowercased()) {
            let rest = String(query[query.index(after: space)...])
            openExtension(action)
            if mode == .extensionCommand, !rest.isEmpty { field.stringValue = rest; field.currentEditor()?.moveToEndOfDocument(nil); refresh() }
            return
        }
        refresh()
    }

    /// "cb cats" → (.clipboard, "cats"): a mode keyword followed by a space.
    private func keywordJump(_ text: String) -> (Mode, String)? {
        guard let space = text.firstIndex(of: " ") else { return nil }
        let word = text[..<space].lowercased()
        guard let target = mode(forKeyword: word) else { return nil }
        return (target, String(text[text.index(after: space)...]))
    }

    /// "svg" → "ext:svgl/index": keywords can open an installed extension command too.
    private func extensionAction(forKeyword word: String) -> String? {
        Settings.shared.data.keywords.first { $0.key.hasPrefix("ext:") && $0.value.contains(word) && ExtensionRegistry.find($0.key) != nil }?.key
    }

    private func mode(forKeyword word: String) -> Mode? {
        let keywords = Settings.shared.data.keywords
        return Mode.allCases.first { $0 != .root && (keywords[$0.id] ?? []).contains(word) }
    }

    var query: String { field.stringValue }

    func refresh() {
        switch mode {
        case .root: refreshRoot()
        case .clipboard: refreshClipboard()
        case .emoji:
            let s = Settings.shared.data
            var cells: [GlyphGrid.Cell]
            if query.isEmpty {
                // Pinned, then recently used, then everything in Unicode's groups.
                let pinned = s.emojiPins.map(emojiHit)
                let recent = recentEmoji.prefix(16).map(emojiHit)
                hits = pinned + recent + emojiAll
                cells = hits.map { GlyphGrid.Cell(glyph: $0.title, section: nil) }
                // One header per Unicode group ("Smileys & Emotion", "People & Body"…).
                var last: String?
                for i in emojiAll.indices {
                    let g = emojiAll[i].detail ?? "All Emoji"
                    if g != last { cells[pinned.count + recent.count + i].section = g; last = g }
                }
                if !recent.isEmpty { cells[pinned.count].section = "Recently Used" }
                if !pinned.isEmpty { cells[0].section = "Pinned" }
            } else {
                hits = rankEmoji(emojiIndex.query(query, limit: 200).filter { $0.kind == .emoji })
                // Emoji whose own keywords match come first, ahead of what the names found.
                let mine = EmojiTones.byKeyword(s.emojiKeywords, query)
                if !mine.isEmpty {
                    let own = Set(mine)
                    hits.removeAll { own.contains($0.title) }
                    hits = mine.map { e in Hit(kind: .emoji, title: e, subtitle: emojiNames[e] ?? s.emojiKeywords[e] ?? "", action: "emoji:" + e) } + hits
                }
                cells = hits.map { GlyphGrid.Cell(glyph: $0.title, section: nil) }
                if !cells.isEmpty { cells[0].section = "Results" }
            }
            // Skin tones are applied as the tiles are drawn (hits keep the emoji without one).
            if !s.emojiSkinTone.isEmpty || !s.emojiSkinTones.isEmpty {
                for i in cells.indices { cells[i].glyph = EmojiTones.forEmoji(s, cells[i].glyph) }
            }
            var rows = zip(hits, cells).map { Row(title: $0.subtitle.capitalizedFirst, subtitle: "", glyph: $1.glyph) }
            // AI picks for descriptions the names don't cover ("celebrating a launch").
            let q = query.trimmingCharacters(in: .whitespaces)
            if q.count >= 3, s.aiProvider != .none {
                if let picks = aiEmoji[q.lowercased()], !picks.isEmpty {
                    let aiHits = picks.map { Hit(kind: .emoji, title: $0, subtitle: emojiNames[$0] ?? "AI pick", action: "emoji:" + $0) }
                    var aiRows = aiHits.map { Row(title: $0.subtitle.capitalizedFirst, subtitle: "", accessory: "AI", glyph: $0.title) }
                    aiRows[0].section = "AI picks"
                    if !rows.isEmpty { rows[0].section = "Matches" }
                    hits = aiHits + hits
                    rows = aiRows + rows
                    var aiCells = picks.map { GlyphGrid.Cell(glyph: $0, section: nil) }
                    aiCells[0].section = "AI Picks"
                    cells = aiCells + cells
                } else if hits.count < 6 {
                    hits.append(Hit(kind: .command, title: "Ask AI for emoji: “\(q)”", subtitle: "", action: "emoji-ai:" + q))
                    rows.append(Row(title: "Ask AI for emoji: “\(q)”", subtitle: s.aiProvider.label, icon: Icons.symbol("sparkles")))
                    cells.append(GlyphGrid.Cell(glyph: "✨", section: "Ask AI for emoji: “\(q)”"))
                }
            }
            results.rows = rows
            emojiGrid.cells = cells
            results.selected = 0
            emojiGrid.selected = 0
        case .files:
            fileDebounce?.cancel()
            if FileSearch.isPath(query) {
                // Path browsing: list the folder now; ⇥ steps into the selected folder.
                let home = NSHomeDirectory()
                hits = FileSearch.browse(query).map { url in
                    Hit(kind: .file, title: url.lastPathComponent + (url.hasDirectoryPath ? "/" : ""), subtitle: url.deletingLastPathComponent().path.replacingOccurrences(of: home, with: "~"), action: url.path)
                }
                results.rows = hits.isEmpty ? [Row(title: "Nothing here", subtitle: "", icon: Icons.symbol("folder"))]
                    : hits.map { h in Row(title: h.title, subtitle: "", lazyIcon: { Icons.file(h.action) }) }
                break
            }
            let q = query
            let work = DispatchWorkItem { [weak self] in self?.fileSearch.search(q) }
            fileDebounce = work
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.12, execute: work)
            if q.trimmingCharacters(in: .whitespaces).count < 2 { hits = []; results.rows = [] }
        case .ai:
            refreshAI() // the conversation, the chat list, the model picker or the translator (PaletteAI.swift)
        case .menu:
            let appName = menuApp?.localizedName ?? "the app"
            if menuDenied {
                hits = [Hit(kind: .command, title: "Allow Accessibility to search \(appName)'s menus", subtitle: "Privacy & Security → Accessibility", action: "cmd:accessibility")]
            } else if query.isEmpty {
                hits = menuCommands.prefix(300).enumerated().map { Hit(kind: .command, title: $0.element.title, subtitle: $0.element.path, action: "menu:\($0.offset)") }
            } else {
                hits = menuIndex.query(query, limit: 80).filter { $0.action.hasPrefix("menu:") }
            }
            // Pinned items for this app come first.
            let pins = Set(menuApp?.bundleIdentifier.flatMap { Settings.shared.data.menuPins[$0] } ?? [])
            if !pins.isEmpty {
                let (pinned, rest) = (hits.filter { pins.contains($0.subtitle) }, hits.filter { !pins.contains($0.subtitle) })
                hits = pinned + rest
            }
            let icon = menuApp?.icon.map { Icons.thumbnail($0) }
            var lastPinned: Bool?
            results.rows = menuLoading ? [Row(title: "Reading \(appName)'s menus…", subtitle: "", icon: icon)] : hits.map { hit in
                let i = Int(hit.action.dropFirst(5)) ?? -1
                let m = menuCommands.indices.contains(i) ? menuCommands[i] : nil
                let parent = m.map { $0.path.components(separatedBy: " › ").dropLast().joined(separator: " › ") } ?? hit.subtitle
                var row = Row(title: hit.title, subtitle: parent, accessory: m?.shortcut ?? "", icon: icon)
                let isPinned = pins.contains(hit.subtitle)
                if !pins.isEmpty, isPinned != lastPinned { row.section = isPinned ? "Pinned" : "\(appName) Menus"; lastPinned = isPinned }
                return row
            }
        case .prompt:
            let title = pendingPrompt?.title ?? ""
            let options = promptOptions.filter { query.isEmpty || $0.localizedCaseInsensitiveContains(query) }
            if !options.isEmpty {
                hits = options.map { Hit(kind: .command, title: $0, subtitle: promptDetails[$0] ?? "", action: "prompt:option:" + $0) }
                results.rows = hits.map { hit in
                    let glyph = promptOptions.firstIndex(of: hit.title).flatMap { promptGlyphs.indices.contains($0) ? promptGlyphs[$0] : nil }
                    return glyph.map { Row(title: hit.title, subtitle: hit.subtitle, glyph: $0) } ?? Row(title: hit.title, subtitle: hit.subtitle, icon: promptIcons[hit.title] ?? Icons.symbol("list.bullet"))
                }
                break
            }
            hits = [Hit(kind: .command, title: query.isEmpty ? title : "\(title): “\(query)”", subtitle: query.isEmpty ? "Type, then ↵ · Esc to cancel" : "↵ to save", action: "prompt:submit")]
            results.rows = hits.map { Row(title: $0.title, subtitle: $0.subtitle, icon: Icons.symbol("character.cursor.ibeam")) }
        case .displays:
            if displayOptions.isEmpty { displayOptions = DisplayModes.options() }
            let q = query.lowercased()
            let list = displayOptions.enumerated().filter { q.isEmpty || ($0.element.label + " " + $0.element.detail).lowercased().contains(q) }
            let presets = Settings.shared.data.displayPresets.keys.sorted().filter { q.isEmpty || $0.lowercased().contains(q) }
            hits = presets.map { Hit(kind: .command, title: $0, subtitle: "Preset", action: "displaypreset:" + $0) }
                + list.map { Hit(kind: .command, title: $0.element.label, subtitle: $0.element.detail, action: "display:\($0.offset)") }
            var lastDisplay: String?
            var presetRows = presets.map { Row(title: $0, subtitle: "", accessory: "Preset", icon: Icons.symbol("rectangle.on.rectangle")) }
            if !presetRows.isEmpty { presetRows[0].section = "Presets" }
            results.rows = presetRows + list.map { i, o in
                var r = Row(title: o.label, subtitle: o.detail.components(separatedBy: " · ").dropFirst().joined(separator: " · "), accessory: o.isCurrent ? "Current" : "",
                            icon: Icons.symbol(o.isCurrent ? "checkmark.circle.fill" : "display"))
                if o.displayName != lastDisplay { r.section = o.displayName; lastDisplay = o.displayName }
                return r
            }
        case .contacts:
            let c = ContactsSearch.shared
            let people = c.search(query)
            hits = people.map { Hit(kind: .command, title: $0.name, subtitle: $0.company, action: "person:" + $0.id) }
            results.rows = c.denied ? [Row(title: "Allow Contacts access to search people", subtitle: "Privacy & Security → Contacts", icon: Icons.symbol("person.crop.circle.badge.exclamationmark"))]
                : people.isEmpty ? [Row(title: c.people.isEmpty ? "Reading contacts…" : "No one matches", subtitle: "", icon: Icons.symbol("person.crop.circle"))]
                : people.map { p in Row(title: p.name, subtitle: p.company, accessory: p.emails.first ?? p.phones.first ?? "", lazyIcon: { c.avatar(p) }) }
            if c.denied { hits = [Hit(kind: .command, title: "Open Privacy Settings", subtitle: "", action: "cmd:contacts-access")] }
        case .screenshots:
            refreshScreenshots(keepingSelection: false)
        case .uninstall:
            let checked = uninstallItems.filter(\.checked)
            let total = ByteCountFormatter.string(fromByteCount: checked.map(\.size).reduce(0, +), countStyle: .file)
            let measuring = uninstallItems.contains { $0.size == 0 }
            hits = [Hit(kind: .command, title: "Move \(checked.count) item\(checked.count == 1 ? "" : "s") to Trash", subtitle: measuring ? "measuring…" : total, action: "uninstall:go")]
                + uninstallItems.indices.map { Hit(kind: .command, title: uninstallItems[$0].url.lastPathComponent, subtitle: uninstallItems[$0].url.deletingLastPathComponent().path.replacingOccurrences(of: NSHomeDirectory(), with: "~"), action: "uninstall:\($0)") }
            var rows = [Row(title: hits[0].title, subtitle: hits[0].subtitle, accessory: "↵", icon: Icons.symbol("trash"))]
            for (i, item) in uninstallItems.enumerated() {
                var r = Row(title: item.url.lastPathComponent, subtitle: hits[i + 1].subtitle,
                            accessory: (item.checked ? "☑︎  " : "☐  ") + (item.size > 0 ? ByteCountFormatter.string(fromByteCount: item.size, countStyle: .file) : "…"),
                            icon: NSWorkspace.shared.icon(forFile: item.url.path))
                if i == 0 { r.section = "\(uninstallName) and its files · ↵ toggles an item" }
                rows.append(r)
            }
            results.setRows(rows, keepingSelection: results.selected)
        case .fonts:
            if fontFamilies.isEmpty { fontFamilies = NSFontManager.shared.availableFontFamilies.filter { !$0.hasPrefix(".") } }
            let q = query.lowercased()
            let list = fontFamilies.filter { q.isEmpty || $0.lowercased().contains(q) }
            hits = list.map { Hit(kind: .glance, title: $0, subtitle: "", action: "copy:" + $0) }
            results.rows = list.isEmpty ? [Row(title: "No fonts named like “\(query)”", subtitle: "", icon: Icons.symbol("textformat"))]
                : list.map { family in
                    Row(title: family, subtitle: "", accessory: "\(NSFontManager.shared.availableMembers(ofFontFamily: family)?.count ?? 0) styles",
                        icon: Icons.symbol("textformat"), fontFamily: family)
                }
        case .calcHistory:
            let q = query.lowercased()
            let list = calcHistory.filter { q.isEmpty || $0.expression.lowercased().contains(q) || $0.result.lowercased().contains(q) }
            hits = list.map { Hit(kind: .glance, title: $0.result, subtitle: $0.expression, action: "copy:" + $0.result) }
            results.rows = list.isEmpty ? [Row(title: calcHistory.isEmpty ? "No calculations yet: answers you copy or paste land here" : "No matches", subtitle: "", icon: Icons.symbol("function"))]
                : list.map { Row(title: $0.result, subtitle: $0.expression, accessory: relative($0.date), icon: Icons.symbol("equal.square")) }
        case .shortcuts:
            let q = query.lowercased()
            let list = Self.shortcutSheet.filter { q.isEmpty || $0.1.lowercased().contains(q) || $0.0.lowercased().contains(q) }
            hits = list.map { Hit(kind: .command, title: $0.1, subtitle: "", action: "shortcut:" + $0.0) }
            results.rows = list.map { Row(title: $0.1, subtitle: "", accessory: $0.0, icon: Icons.symbol("keyboard")) }
        case .scriptArgument:
            hits = pendingScript.map { s in
                let needs = s.arguments.first.map { $0.optional ? "" : " (needs \($0.placeholder))" } ?? ""
                return [Hit(kind: .command, title: "Run \(s.title)", subtitle: query.isEmpty ? "↵ to run" + needs : "with “\(query)”", action: s.action)]
            } ?? []
            results.rows = hits.map { Row(title: $0.title, subtitle: $0.subtitle, icon: Icons.symbol("terminal")) }
        case .scriptOutput:
            hits = []
            results.rows = []
            detail.showAttributed(NSAttributedString(string: scriptOutputText.isEmpty ? "(no output)" : scriptOutputText,
                                                     attributes: [.font: NSFont.monospacedSystemFont(ofSize: 12, weight: .regular), .foregroundColor: NSColor.labelColor]), scrollToEnd: false)
        case .calendar:
            let q = query.lowercased()
            var list: [(Hit, Row)] = []
            // Typed an event ("lunch with sam tomorrow 1pm"): adding it comes first; ↵ asks which calendar.
            calendarDraft = q.isEmpty ? nil : EventParser.parse(query, minutes: Settings.shared.data.newEventMinutes)
            if let draft = calendarDraft {
                var row = Row(title: "Create “\(draft.title)”", subtitle: draft.when(), accessory: "↵ Add to Calendar", icon: Icons.symbol("calendar.badge.plus"))
                row.section = "New Event"
                list.append((Hit(kind: .command, title: row.title, subtitle: row.subtitle, action: "calendar:create"), row))
            }
            let events = agenda.filter { q.isEmpty || $0.title.lowercased().contains(q) || $0.calendar.lowercased().contains(q) || $0.location.lowercased().contains(q) }
            if !CalendarAgenda.shared.authorized {
                let hit = Hit(kind: .command, title: "Allow Calendar access to see your schedule", subtitle: "Privacy & Security → Calendars", action: "cmd:calendar-access")
                list.append((hit, Row(title: hit.title, subtitle: hit.subtitle, icon: Icons.symbol("calendar.badge.exclamationmark"))))
            } else if events.isEmpty && calendarDraft == nil {
                list.append((Hit(kind: .command, title: "", subtitle: "", action: "shortcut:none"),
                             Row(title: q.isEmpty ? "Nothing left today or tomorrow" : "No matching events", subtitle: q.isEmpty ? "" : "Type a time to add one: “\(query) tomorrow 3pm”", icon: Icons.symbol("calendar"))))
            } else {
                let cal = Calendar.current
                var last: String?
                for e in events {
                    let section = cal.isDateInToday(e.start) || e.start < Date() ? "Today" : cal.isDateInTomorrow(e.start) ? "Tomorrow" : e.start.formatted(.dateTime.weekday(.wide))
                    var row = Row(title: e.title, subtitle: CalendarAgenda.timeLabel(e) + (e.location.isEmpty || e.meetingURL != nil ? "" : " · \(e.location)"),
                                  accessory: e.meeting.map { "↵ Join \($0.provider)" } ?? e.calendar, icon: Self.colorDot(e.color))
                    switch e.invitation {
                    case .pending: row.badges = ["Invited"]
                    case .declined: row.badges = ["Declined"]
                    case .tentative: row.badges = ["Maybe"]
                    default: break
                    }
                    if section != last { row.section = section; last = section }
                    list.append((Hit(kind: .command, title: e.title, subtitle: CalendarAgenda.timeLabel(e), action: "event:\(e.id)"), row))
                }
            }
            // Copy Availability: on the empty search, or when the words ask for it ("free tomorrow").
            let words = q.split(separator: " ")
            var first = true
            for span in Availability.Span.allCases {
                let vocabulary = ("copy availability available free time slots share when " + span.title).lowercased().split(separator: " ")
                guard calendarDraft == nil, q.isEmpty || words.allSatisfy({ w in vocabulary.contains { $0.hasPrefix(w) } }) else { continue }
                var row = Row(title: "Copy Availability for \(span.title)", subtitle: span == .week ? "Free slots, Monday to Friday" : "Free slots as text, to paste in a message",
                              icon: Icons.symbol("calendar.badge.clock"))
                if first { row.section = "Share When You're Free"; first = false }
                list.append((Hit(kind: .command, title: row.title, subtitle: row.subtitle, action: span.action), row))
            }
            hits = list.map(\.0)
            results.rows = list.map(\.1)
        case .windows: refreshWindows(keepingSelection: false)
        case .running:
            let q = query.lowercased()
            let apps = RunningApps.list().filter { q.isEmpty || ($0.localizedName ?? "").lowercased().contains(q) }
            hits = apps.map { Hit(kind: .command, title: $0.localizedName ?? "?", subtitle: $0.isHidden ? "Hidden" : ($0.isActive ? "Active" : ""), action: "run:\($0.processIdentifier)") }
            results.rows = zip(apps, hits).map { app, hit in Row(title: hit.title, subtitle: hit.subtitle, icon: app.icon.map { Icons.thumbnail($0) }, badges: statBadges(for: hit)) }
        case .snippets:
            let q = query.lowercased()
            let list = SnippetStore.shared.snippets
                .filter { snippetTag == nil || $0.tags.contains(snippetTag!) }
                .filter { q.isEmpty || $0.name.lowercased().contains(q) || $0.keyword.lowercased().contains(q) || $0.text.lowercased().contains(q) || $0.tags.contains { "#" + $0 == q || $0 == q } }
            let shown = list.filter(\.pinned) + list.filter { !$0.pinned } // pinned first, as in Raycast
            hits = shown.map { Hit(kind: .snippet, title: $0.name, subtitle: $0.keyword, action: "snippet:\($0.id.uuidString)") }
            var rows = zip(shown, hits).map { s, hit in Row(title: hit.title, subtitle: hit.subtitle, accessory: s.pinned ? "Pinned" : "", icon: Icons.symbol(s.pinned ? "pin" : "text.quote")) }
            if shown.first?.pinned == true, let i = shown.firstIndex(where: { !$0.pinned }) { rows[0].section = "Pinned"; rows[i].section = "Snippets" }
            if hits.isEmpty, !q.isEmpty {
                hits = [Hit(kind: .command, title: "Create Snippet “\(query)”", subtitle: "↵ to name it", action: "cmd:snippet-create")]
                rows = [Row(title: hits[0].title, subtitle: hits[0].subtitle, icon: Icons.symbol("plus.square"))]
            }
            results.rows = rows.isEmpty ? [Row(title: SnippetStore.shared.snippets.isEmpty ? "No snippets yet: type one and ↵, or ⌘N" : "No matches", subtitle: "", icon: Icons.symbol("text.quote"))] : rows
        case .extensionCommand:
            hits = []
            extensionView?.setQuery(query)
            results.rows = extensionView?.rows() ?? []
        case .logos:
            loadLogos()
            hits = query.isEmpty ? logoAll : logoIndex.query(query, limit: 200).filter { $0.kind == .logo }
            // A grid of logo tiles with the name under each. Text only: a tile's logo is asked for when it's
            // drawn (Icons' renderer, newest first, with its PNG cache), so 3,400 tiles cost their layout and no more.
            results.rows = hits.map { Row(title: $0.title, subtitle: "") }
            tiles.set(hits.map { GridTile(title: $0.title, style: Self.logoTiles) },
                      empty: logoMeta.isEmpty ? ("No logos bundled", "The build packs them from .examples/simple-icons") : ("No logo named like “\(query)”", "Names, slugs and aliases are searched"))
            tiles.image = { [unowned self] i, side in
                guard self.hits.indices.contains(i) else { return nil }
                let slug = String(self.hits[i].action.dropFirst(5))
                // Sizes rounded to 8 points, so a slightly different palette size reuses the same pictures.
                return Icons.logoThumbnail(slug: slug, hex: self.logoMeta[slug]?.hex ?? "888888", points: ceil(side / 8) * 8) { [weak self] in self?.logoRendered() }
            }
            // Near-black brand colours are drawn in the label colour, so they show in both appearances.
            tiles.template = { [unowned self] i in
                guard self.hits.indices.contains(i), let hex = self.logoMeta[String(self.hits[i].action.dropFirst(5))]?.hex else { return false }
                return (NSColor(hex: hex)?.brightnessComponentSafe ?? 1) < 0.2
            }
        }
        results.selected = mode == .extensionCommand ? extensionView?.takePreferredSelection() ?? 0 : 0
        selectionChanged()
        updateFooter()
    }

    /// `keeping`: rows that changed under the user (files arrived, a favourite moved) keep this result selected and the scroll.
    func refreshRoot(keeping: String? = nil) {
        let s = Settings.shared.data
        func show(_ rows: [Row]) {
            if let keeping { results.setRows(rows, keepingSelection: hits.firstIndex { $0.action == keeping } ?? results.selected) } else { results.rows = rows }
        }
        if query.trimmingCharacters(in: .whitespaces).isEmpty {
            hits = glanceHits()
            var rows: [Row] = []
            var lastSection: String?
            for hit in hits {
                let section = hit.detail ?? (hit.kind == .glance ? "Up Next" : "")
                var row = row(for: hit)
                if section != lastSection { row.section = section; lastSection = section }
                rows.append(row)
            }
            show(rows)
            return
        }
        var found = root.query(query)
        let preview = keywordPreview(query)
        if !preview.isEmpty {
            found.removeAll { p in preview.contains { $0.action == p.action } }
            found.insert(contentsOf: preview, at: 0)
        }
        // Quicklinks: "<keyword> <text>" becomes a search on that site.
        let parts = query.split(separator: " ", maxSplits: 1).map(String.init)
        if parts.count == 2, let link = s.quicklinks.first(where: { $0.keyword.lowercased() == parts[0].lowercased() }) {
            let q = parts[1].addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? parts[1]
            _ = q
            found.insert(Hit(kind: .quicklink, title: "\(link.name): \(parts[1])", subtitle: "Quicklink", action: "quicklink:\(link.id.uuidString)\u{1f}\(parts[1])"), at: 0)
        }
        // A command and a settings pane with the same name ("Lock Screen"): the command is what you meant.
        for (i, hit) in found.enumerated() where hit.kind == .system {
            if let j = found.firstIndex(where: { $0.kind == .setting && $0.title == hit.title }), j < i { found.swapAt(i, j) }
        }
        if let clock = WorldClock.hit(for: query) ?? WorldClock.conversion(for: query) ?? DateMath.hit(for: query) { found.insert(clock, at: 0) }
        if s.systemCommands, let volume = SystemCommands.volumeHit(for: query) { found.insert(volume, at: 0) } // "volume 40"
        found.insert(contentsOf: ColorFormats.hits(for: query), at: 0)
        if let t = Translator.parse(query) {
            let q = query
            let text = Translator.translation(t) { [weak self] in if let self, self.panel.isVisible, self.mode == .root, self.query == q { self.refresh() } } ?? "Translating…"
            var h = Hit(kind: .glance, title: text, subtitle: "Translation · \(Translator.languageName(t.target))", action: "copy:" + text)
            h.detail = WorldClock.card(left: t.text, leftLabel: "Original", right: text, rightLabel: Translator.languageName(t.target))
            found.insert(h, at: 0)
        }
        // A result pinned to exactly this search goes first.
        if let action = s.queryPins[query.trimmingCharacters(in: .whitespaces).lowercased()] {
            if let i = found.firstIndex(where: { $0.action == action }) { found.insert(found.remove(at: i), at: 0) }
            else if let pinned = root.catalog.first(where: { $0.action == action }) { found.insert(pinned, at: 0) }
        }
        let trimmed = query.trimmingCharacters(in: .whitespaces)
        addRootFiles(&found, trimmed)       // "Files": what Spotlight returned for this search, never waited for (RootFiles.swift)
        applyFallbacks(&found, trimmed, s)  // Search Files, Ask AI, the web search, chosen quicklinks, in your order (Fallbacks.swift)
        hits = found.map { hit in
            guard hit.kind == .web else { return hit }
            return Hit(kind: .web, title: hit.title, subtitle: s.searchEngine.label, action: s.searchEngine.url(for: query))
        }
        var rows: [Row] = []
        var fallbackShown = false
        for (i, hit) in hits.enumerated() {
            var r = row(for: hit)
            // The top calculator or conversion answer is a card (input → answer), Raycast style.
            if i == 0, preview.isEmpty, let card = answerCard(for: hit) { r.card = card }
            if i == 0, !preview.isEmpty { r.section = preview[0].detail }
            if i == preview.count, !preview.isEmpty { r.section = "Results" }
            if i == 0, preview.isEmpty, r.card == nil, !isFallback(hit) { r.section = "Results" }
            if i == 1, preview.isEmpty, rows.first?.card != nil, !isFallback(hit) { r.section = "Results" }
            if isFallback(hit), !fallbackShown {
                fallbackShown = true
                r.section = "Use “\(query.trimmingCharacters(in: .whitespaces))” with…"
            }
            rows.append(r)
        }
        labelRootFiles(&rows)
        show(rows)
        updateAskHint()
    }

    private static let unitNames: [String: String] = [
        "km": "Kilometres", "m": "Metres", "cm": "Centimetres", "mm": "Millimetres", "mi": "Miles", "ft": "Feet", "in": "Inches", "yd": "Yards",
        "kg": "Kilograms", "g": "Grams", "lb": "Pounds", "oz": "Ounces", "°C": "Celsius", "°F": "Fahrenheit", "K": "Kelvin",
        "l": "Litres", "L": "Litres", "ml": "Millilitres", "gal": "Gallons", "B": "Bytes", "KB": "Kilobytes", "MB": "Megabytes", "GB": "Gigabytes",
        "TB": "Terabytes", "KiB": "Kibibytes", "MiB": "Mebibytes", "GiB": "Gibibytes", "TiB": "Tebibytes", "km/h": "Kilometres per hour", "mph": "Miles per hour",
        "s": "Seconds", "min": "Minutes", "h": "Hours", "d": "Days",
    ]

    /// "100 USD = 141.83 CAD" → card halves with the currency or unit names as labels.
    private func answerCard(for hit: Hit) -> AnswerCard? {
        func label(_ amount: String) -> String {
            guard let unit = amount.split(separator: " ").last.map(String.init), amount.contains(" ") else { return "" }
            if unit.count == 3, unit == unit.uppercased(), let name = Locale.current.localizedString(forCurrencyCode: unit) { return name }
            return Self.unitNames[unit] ?? unit
        }
        if let d = hit.detail, d.hasPrefix("card\u{1f}") {
            let f = d.components(separatedBy: "\u{1f}")
            if f.count == 5 { return AnswerCard(left: f[1], leftLabel: f[2], right: f[3], rightLabel: f[4]) }
        }
        switch hit.kind {
        case .calc:
            let expr = hit.subtitle.hasPrefix("= ") ? String(hit.subtitle.dropFirst(2)) : query
            return AnswerCard(left: expr, leftLabel: "Expression", right: hit.title, rightLabel: "Result")
        case .convert:
            let from = hit.subtitle.components(separatedBy: " = ").first ?? query
            let note = hit.subtitle.components(separatedBy: " · ").dropFirst().first ?? ""
            let right = label(hit.title)
            return AnswerCard(left: from, leftLabel: label(from), right: hit.title, rightLabel: note.isEmpty ? right : "\(right) · \(note)")
        default: return nil
        }
    }

    /// "Ask AI ⇥" at the right of the search field while typing in root (Raycast's "Quick AI ⇥").
    private func updateAskHint() {
        let empty = query.trimmingCharacters(in: .whitespaces).isEmpty
        // Only for the AI keyword ("ai", "ask"): ⇥ there goes into Ask AI; elsewhere ⇥ opens the result.
        let show = mode == .root && !empty && Settings.shared.data.aiProvider != .none
            && mode(forKeyword: query.trimmingCharacters(in: .whitespaces).lowercased()) == .ai
        let showClock = mode == .root && empty && Settings.shared.data.showClock
        var changed = false
        if askHint.isHidden == show { askHint.isHidden = !show; changed = true }
        if clock.isHidden == showClock { clock.isHidden = !showClock; if showClock { updateClock() }; changed = true }
        if changed { layoutContent() }
    }

    /// "🕐 Thu, Oct 1 · 02:58", refreshed while the palette is open.
    private func updateClock() {
        let now = Date()
        let text = now.formatted(.dateTime.weekday(.abbreviated).month(.abbreviated).day()) + " · " + now.formatted(.dateTime.hour().minute())
        let font = NSFont.systemFont(ofSize: round(14 * scale), weight: .medium)
        let s = NSMutableAttributedString()
        if let symbol = NSImage(systemSymbolName: "clock", accessibilityDescription: nil)?.withSymbolConfiguration(.init(pointSize: round(12 * scale), weight: .medium)) {
            let a = NSTextAttachment()
            a.image = symbol
            a.bounds = NSRect(x: 0, y: -2, width: symbol.size.width, height: symbol.size.height)
            s.append(NSAttributedString(attachment: a))
            s.append(NSAttributedString(string: "  "))
        }
        s.append(NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: NSColor.secondaryLabelColor]))
        s.addAttribute(.foregroundColor, value: NSColor.secondaryLabelColor, range: NSRange(location: 0, length: s.length))
        if clock.attributedStringValue != s { clock.attributedStringValue = s; if !clock.isHidden { layoutContent() } }
    }

    /// Typing a keyword alone ("cb", "clip", "logo") previews that feature: an entry row saying how
    /// to jump in, plus its first few options, so the sub-options are one ↓ away.
    private func keywordPreview(_ text: String) -> [Hit] {
        let word = text.trimmingCharacters(in: .whitespaces).lowercased()
        let s = Settings.shared.data
        // Only links that take what's typed after the keyword; the others are plain results.
        if let link = s.quicklinks.first(where: { $0.keyword.lowercased() == word && $0.takesArgument }) {
            let args = link.arguments
            let then = args.count > 1 ? "then the \(args[0].name.lowercased()); the rest is asked" : "then your search"
            var h = Hit(kind: .quicklink, title: link.name, subtitle: "type a space, \(then)", action: "hint:quicklink")
            h.detail = "Quicklink"
            return [h]
        }
        if let action = extensionAction(forKeyword: word), let (ext, command) = ExtensionRegistry.find(action) {
            var entry = Hit(kind: .command, title: command.title, subtitle: "Space or ⇥ to search", action: action)
            entry.detail = ext.title
            return [entry]
        }
        guard let target = mode(forKeyword: word) else { return [] }
        // Single letters are too common to hijack the list; show just the entry row.
        var entry = Hit(kind: .command, title: target.title, subtitle: "Space or ⇥ to search", action: target.command)
        entry.detail = target.title
        var out = [entry]
        guard word.count >= 2 else { return out }
        switch target {
        case .clipboard where s.clipboardHistory:
            for c in ClipboardHistory.shared.items(limit: 5) {
                inlineClips[c.id] = c
                var h = Hit(kind: .clipboard, title: clipTitle(c), subtitle: relative(c.created), action: "clip:\(c.id)")
                h.detail = target.title
                out.append(h)
            }
        case .emoji:
            for e in recentEmoji.prefix(5) {
                var h = Hit(kind: .emoji, title: e, subtitle: emojiNames[e] ?? "", action: "emoji:\(e)")
                h.detail = target.title
                out.append(h)
            }
        default: break
        }
        return out
    }

    /// A favicon arrived: rebuild root rows in place without moving the selection.
    private func redrawRowsKeepingSelection() {
        guard panel.isVisible, mode == .root, !query.isEmpty else { return }
        let keep = results.selected
        let sections = results.rows.map(\.section)
        var rows = hits.map(row(for:))
        for i in rows.indices where i < sections.count { rows[i].section = sections[i] }
        results.setRows(rows, keepingSelection: keep)
    }

    private func glanceHits() -> [Hit] {
        // Most recent first (the date and time live in the search bar's corner now).
        var out: [Hit] = []
        let favoriteActions = Set(Settings.shared.data.favorites.map(\.action))
        for r in recents.filter({ !favoriteActions.contains($0.action) }).prefix(6) {
            var h = Hit(kind: Kind(rawValue: r.kind) ?? .app, title: r.title, subtitle: r.subtitle, action: r.action)
            h.detail = "Recent"
            out.append(h)
        }
        for f in Settings.shared.data.favorites {
            var h = Hit(kind: Kind(rawValue: f.kind) ?? .app, title: f.title, subtitle: f.subtitle, action: f.action)
            h.detail = "Favorites"
            out.append(h)
        }
        if CalendarAgenda.shared.authorized, let next = CalendarAgenda.shared.next() {
            agenda = [next]
            var h = Hit(kind: .glance, title: next.title, subtitle: CalendarAgenda.timeLabel(next) + (next.meetingURL != nil ? " · ↵ to join" : ""), action: "event:\(next.id)")
            h.detail = "Up Next"
            out.append(h)
        }
        // Menu items you pinned for the app in front ("commands for this app").
        if let app = NSWorkspace.shared.frontmostApplication, let bundle = app.bundleIdentifier, let pins = Settings.shared.data.menuPins[bundle] {
            for path in pins.prefix(6) {
                var h = Hit(kind: .command, title: path.components(separatedBy: " › ").last ?? path, subtitle: path, action: "menupin:" + path)
                h.detail = app.localizedName ?? "This App"
                out.append(h)
            }
        }
        out += recentFileHits() // Spotlight's last-opened files, read off the main thread (RootFiles.swift)
        for (title, action) in [("Clipboard History", "cmd:clipboard"), ("Search Emoji", "cmd:emoji"), ("Search Brand Icons", "cmd:logos"), ("BetterPalette Settings", "cmd:settings")]
        where !recents.prefix(6).contains(where: { $0.action == action }) && !favoriteActions.contains(action) {
            var h = Hit(kind: .command, title: title, subtitle: "", action: action)
            h.detail = "Commands"
            out.append(h)
        }
        // Commands switched off with ⇧⌘D (Ergonomics.swift) are never listed.
        let disabled = Settings.shared.data.disabledCommands
        if !disabled.isEmpty { out.removeAll { disabled.contains($0.action) } }
        return out
    }

    private func row(for hit: Hit) -> Row {
        let accessory: String
        switch hit.kind {
        case .app: accessory = "Application"
        case .setting: accessory = "System Settings"
        case .command: accessory = "Command"
        case .window: accessory = "Window"
        case .bang: accessory = "Bang"
        case .quicklink: accessory = "Quicklink"
        case .calc: accessory = "Calculator"
        case .convert: accessory = "Convert"
        case .url: accessory = "Open URL"
        case .web: accessory = "Web Search"
        case .glance: accessory = ""
        case .file: accessory = "File"
        case .system: accessory = "System"
        case .snippet: accessory = "Snippet"
        default: accessory = ""
        }
        if hit.kind == .clipboard, let id = Int64(hit.action.dropFirst(5)), let c = inlineClips[id] {
            return Row(title: clipTitle(c), subtitle: "", accessory: relative(c.created), icon: clipIcon(c))
        }
        if hit.kind == .emoji { return Row(title: hit.subtitle.capitalizedFirst, subtitle: "", accessory: "Emoji", glyph: EmojiTones.forEmoji(Settings.shared.data, hit.title)) }
        // Root search's files and Recent Files: the icon is made when the row is drawn, not per keystroke.
        if hit.kind == .file { let path = hit.action; return Row(title: hit.title, subtitle: hit.subtitle, accessory: "File", lazyIcon: { Icons.file(path) }) }
        if hit.action.hasPrefix("menupin:") {
            let parent = hit.subtitle.components(separatedBy: " › ").dropLast().joined(separator: " › ")
            return Row(title: hit.title, subtitle: parent, accessory: "Menu Item", icon: NSWorkspace.shared.frontmostApplication?.icon.map { Icons.thumbnail($0) })
        }
        if hit.action.hasPrefix("script:") {
            let script = scripts.first { $0.action == hit.action }
            let glyph = script?.icon
            if let script, script.mode == "inline" {
                refreshInline(script)
                let out = inlineOutput[script.action]?.text
                return Row(title: hit.title, subtitle: out ?? "…", accessory: "Script", icon: glyph == nil ? Icons.symbol("terminal") : nil, glyph: glyph)
            }
            return Row(title: hit.title, subtitle: hit.subtitle, accessory: "Script", icon: glyph == nil ? Icons.symbol("terminal") : nil, glyph: glyph)
        }
        let subtitle = hit.kind == .app ? "" : hit.subtitle
        var icon = Icons.forHit(hit)
        var glyph: String?
        if let d = hit.detail, d.hasPrefix("swatch:") { icon = ColorFormats.swatch(String(d.dropFirst(7))) }
        if hit.kind == .quicklink, hit.action == "hint:quicklink", let link = Settings.shared.data.quicklinks.first(where: { $0.name == hit.title }),
           let own = quicklinkIcon(link) {
            icon = own.icon; glyph = own.glyph // the keyword's hint row wears the link's own icon too
        } else if hit.kind == .quicklink, hit.action.hasPrefix("quicklink:"),
           let link = Settings.shared.data.quicklinks.first(where: { hit.action.dropFirst(10).hasPrefix($0.id.uuidString) }) {
            if let own = quicklinkIcon(link) { icon = own.icon; glyph = own.glyph }
            else if link.isFile, let target = link.target() { icon = NSWorkspace.shared.icon(forFile: target.path) }
            else if let app = link.openWith { icon = NSWorkspace.shared.icon(forFile: app) }
            else if let target = link.target(), target.scheme?.hasPrefix("http") == true {
                icon = Favicons.icon(for: target.absoluteString) { [weak self] in self?.redrawRowsKeepingSelection() } ?? icon
            } else if let target = link.target(), let app = NSWorkspace.shared.urlForApplication(toOpen: target) { icon = NSWorkspace.shared.icon(forFile: app.path) }
        }
        if [.url, .web, .quicklink, .bang].contains(hit.kind), hit.action.hasPrefix("http") {
            icon = Favicons.icon(for: hit.action) { [weak self] in self?.redrawRowsKeepingSelection() } ?? icon
        }
        var accessory2 = accessory
        if hit.kind == .command, Mode.forCommand(hit.action) != nil { accessory2 = "⇥ Open" }
        return Row(title: hit.title, subtitle: subtitle, accessory: accessory2, icon: glyph == nil ? icon : nil, glyph: glyph, badges: hit.kind == .app ? statBadges(for: hit) : [])
    }

    /// Types `text` into the current mode exactly as the field would (performance tests).
    /// Mode, search text and row count, for --perf-live's report.
    var perfState: String { "\(mode.id) \"\(query)\" rows=\(results.rows.count) first=\(panel.firstResponder.map { String(describing: type(of: $0)) } ?? "-")" }

    func typeForTest(_ text: String) {
        field.stringValue = text
        controlTextDidChange(Notification(name: NSControl.textDidChangeNotification))
    }

    /// Self-test: the ⌘K list for the row with this action, as "Title [Shortcut]" (nil: no such row).
    func actionTitlesForTest(on action: String) -> [String]? {
        guard let i = hits.firstIndex(where: { $0.action == action }) else { return nil }
        results.selected = i
        return actions().map { $0.shortcut.isEmpty ? $0.title : "\($0.title) [\($0.shortcut)]" }
    }

    /// Self-test: runs the action titled `title` (or starting with it) on the row with this action.
    func runActionForTest(on action: String, titled title: String) -> Bool {
        guard let i = hits.firstIndex(where: { $0.action == action }) else { return false }
        results.selected = i
        guard let a = actions().first(where: { $0.title.hasPrefix(title) }) else { return false }
        a.run()
        return true
    }

    /// Self-test: a key pressed on the row with this action (nil: the selection as it is), through handleKey.
    func keyForTest(_ keyCode: Int, _ flags: NSEvent.ModifierFlags = [], chars: String, on action: String? = nil) -> Bool {
        if let action {
            guard let i = hits.firstIndex(where: { $0.action == action }) else { return false }
            results.selected = i
        }
        let arrows = [kVK_UpArrow, kVK_DownArrow, kVK_LeftArrow, kVK_RightArrow].contains(keyCode)
        guard let e = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags.union(arrows ? [.numericPad, .function] : []), timestamp: 0,
                                       windowNumber: panel.windowNumber, context: nil, characters: chars, charactersIgnoringModifiers: chars,
                                       isARepeat: false, keyCode: UInt16(keyCode)) else { return false }
        return handleKey(e)
    }

    /// Mode, search text and selected row: "root||0".
    var stateForTest: String { "\(mode.id)|\(query)|\(results.selected)" }

    /// Puts the palette in a given state without showing it (snapshots and tests).
    func showNumbersForSnapshot(_ on: Bool) { results.showNumbers = on }
    func statusForSnapshot(_ text: String?, _ kind: FooterView.StatusKind = .progress) { footer.status = text.map { ($0, kind) } }
    /// Draws the list once offscreen, so lazy icons and text layout count in timings.
    func scrollResultsForTest(to row: Int) {
        if mode == .emoji { emojiGrid.selected = min(row, max(0, emojiGrid.cells.count - 1)) } else { results.selected = min(row, max(0, results.rows.count - 1)) }
    }

    func renderResultsForTest() {
        let view: NSView = mode == .emoji ? emojiGrid : !grid.isHidden ? grid : results
        if let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) { view.cacheDisplay(in: view.bounds, to: rep) }
    }

    /// Self-test: query pins, the inline alias prompt from ⌘K, the shortcuts sheet, dropped files.
    func selfTestInteractions() -> [String: String] {
        var out: [String: String] = [:]
        Settings.shared.data.queryPins["zzpin"] = "cmd:settings"
        prepareSnapshot(mode: .root, query: "zzpin", actions: false)
        out["pin"] = hits.first?.action ?? "-"
        Settings.shared.data.queryPins["zzpin"] = nil
        prepareSnapshot(mode: .root, query: "safari", actions: false)
        if let set = actions().first(where: { $0.title.hasPrefix("Set Alias") }) {
            set.run()
            out["prompt_mode"] = mode.id
            typeForTest("sfz")
            runAction(0)
            prepareSnapshot(mode: .root, query: "sfz", actions: false)
            out["alias"] = hits.first?.title ?? "-"
            Settings.shared.data.aliases = Settings.shared.data.aliases.filter { $0.value != "sfz" }
            applyAliases()
        }
        // Snippet arguments are asked in the field (options as rows, defaults prefilled); pin and delete from the list.
        let form = Snippet(name: "BP Form", keyword: "", text: "{argument name=\"tone\" options=\"happy, sad\"} {argument name=\"who\" default=\"Bob\"}{cursor}!")
        var formResult = "-"
        insertSnippet(form) { formResult = "\($0.text)|\($0.afterCursor)" }
        let firstPrompt = "\(mode.id) \(hits.map(\.title).joined(separator: ","))"
        results.selected = 1
        runAction(0)
        let secondPrompt = "\(modeChip.stringValue) \(query)"
        runAction(0)
        out["snippet_form"] = "\(firstPrompt) | \(secondPrompt) | \(formResult)"
        let pinMe = SnippetStore.shared.add(name: "BP Pin Me", text: "pinned text")
        prepareSnapshot(mode: .snippets, query: "bp pin me", actions: false)
        actions().first { $0.title == "Pin Snippet" }?.run()
        prepareSnapshot(mode: .snippets, query: "", actions: false)
        let pinned = "\(hits.first?.title ?? "-") \(results.rows.first?.section ?? "-")"
        actions().first { $0.title == "Delete Snippet…" }?.run()
        let confirm = "\(mode.id) \(hits.map(\.title).joined(separator: ","))"
        runAction(0)
        out["snippet_pin_delete"] = "\(pinned) | \(confirm) | deleted:\(!SnippetStore.shared.snippets.contains { $0.id == pinMe.id }) \(mode.id)"
        SnippetStore.shared.snippets.removeAll { $0.id == pinMe.id }
        if let safari = root.catalog.first(where: { $0.kind == .app && $0.title == "Safari" }) {
            for _ in 0..<3 { root.recordChoice(query: "zzrank", action: safari.action) }
            let before = root.frecency.contains("zzrank")
            resetRanking(safari)
            out["reset_ranking"] = "\(before) → \(root.frecency.contains("zzrank") || root.frecency.contains(safari.action))"
        }
        let locked = (CGSessionCopyCurrentDictionary() as? [String: Any])?["CGSSessionScreenIsLocked"] as? Bool ?? false
        out["active_screen"] = Self.activeWindowScreen() != nil ? "found" : locked ? "locked" : "none"
        // Answer cards and colour formats (built in refreshRoot, not the core).
        for q in ["3pm paris in tokyo", "paris vs tokyo", "diff new york paris", "#ff8800", "hsl(32, 100%, 50%)", "100 usd", "days until 25 dec", "days since 1 jan", "today + 3 weeks", "25% off 399", "in 45 days", "3 weeks ago", "days between 1 mar and 30 jun", "friday + 10 days"] {
            prepareSnapshot(mode: .root, query: q, actions: false)
            let first = hits.first
            out["answer:" + q] = (first.map { "\($0.title) [\($0.subtitle)]" } ?? "-") + (results.rows.first?.card != nil ? " card" : "")
        }
        // Fonts mode, menu pins for the app in front, Caffeinate, image conversion.
        prepareSnapshot(mode: .fonts, query: "helvetica", actions: false)
        out["fonts"] = "\(hits.count) \(hits.first?.title ?? "-")"
        // Switch Windows on its fixture (SwitchWindows.FakeWorld): order, sections, search, ↵ and ⌘↵ recorded, nothing moved.
        if let fake = SwitchWindows.fake {
            prepareSnapshot(mode: .windows, query: "", actions: false)
            let count = hits.count, first = hits.first?.title ?? "-", sections = results.rows.compactMap(\.section).joined(separator: "/")
            prepareSnapshot(mode: .windows, query: "raycast", actions: false)
            let found = hits.map(\.title).joined(separator: "|")
            prepareSnapshot(mode: .windows, query: "groc", actions: false)
            actions().first?.run() // Switch to Window, on a minimised one
            prepareSnapshot(mode: .windows, query: "zsh", actions: false)
            actions().first { $0.title == "Minimise" }?.run()
            out["switch_windows"] = "\(count) first=\(first) sections=\(sections) raycast=\(found) log=\(fake.log.joined(separator: ","))"
        }
        if let bundle = NSWorkspace.shared.frontmostApplication?.bundleIdentifier {
            Settings.shared.data.menuPins[bundle] = ["File › BP Test Item"]
            prepareSnapshot(mode: .root, query: "", actions: false)
            out["menu_pin_glance"] = hits.first { $0.action.hasPrefix("menupin:") }.map { "\($0.title) [\($0.detail ?? "")]" } ?? "-"
            Settings.shared.data.menuPins[bundle] = nil
        }
        out["caffeinate"] = "\(Caffeinate.toggle()) \(Caffeinate.toggle())"
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("bp-convert-\(UUID().uuidString)")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let src = dir.appendingPathComponent("pic.png")
        if let png = ImageText.png(CGImage.testPattern) { try? png.write(to: src) }
        let jpg = ImageConvert.convert([src], to: .jpeg)
        let half = ImageConvert.convert([src], to: nil, scale: 0.5)
        let again = ImageConvert.convert([src], to: .jpeg)
        let names: [String] = (jpg + half + again).map { $0.lastPathComponent }
        let halfWidth: String = half.first.flatMap { ImageText.cgImage(file: $0) }.map { "\($0.width)px" } ?? "-"
        out["convert"] = names.joined(separator: ",") + " " + halfWidth
        try? FileManager.default.removeItem(at: dir)
        // Uninstall: a throwaway app with a leftover cache folder is found (nothing is trashed here).
        let fakeID = "dev.kobetools.bptest.uninstall"
        let fakeApp = FileManager.default.temporaryDirectory.appendingPathComponent("BPUninstallTest.app")
        try? FileManager.default.createDirectory(at: fakeApp.appendingPathComponent("Contents"), withIntermediateDirectories: true)
        try? "<?xml version=\"1.0\"?><plist version=\"1.0\"><dict><key>CFBundleIdentifier</key><string>\(fakeID)</string></dict></plist>"
            .write(to: fakeApp.appendingPathComponent("Contents/Info.plist"), atomically: true, encoding: .utf8)
        let fakeCache = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Caches/\(fakeID)")
        try? FileManager.default.createDirectory(at: fakeCache, withIntermediateDirectories: true)
        out["uninstall_items"] = Uninstaller.items(for: fakeApp.path).map { $0.url.lastPathComponent }.joined(separator: ",")
            + " system:\(Uninstaller.canUninstall("/System/Applications/Calculator.app"))"
        try? FileManager.default.removeItem(at: fakeCache)
        try? FileManager.default.removeItem(at: fakeApp)
        // Clipboard edit: the new text is stored (sealed) and found by search.
        ClipboardHistory.shared.importItem(SQLiteRead.MaccyItem(text: "bp edit me", png: nil, app: "", date: Date(), pinned: false))
        ClipboardHistory.shared.reloadNow()
        if let c = ClipboardHistory.shared.items(query: "bp edit me").first {
            ClipboardHistory.shared.updateText(c.id, kind: c.kind, "bp edited text")
            out["clip_edit"] = (ClipboardHistory.shared.fullText(c.id) ?? "-") + " found:\(!ClipboardHistory.shared.items(query: "bp edited").isEmpty)"
            ClipboardHistory.shared.rename(c.id, "BP Named Clip")
            out["clip_rename"] = ClipboardHistory.shared.items(query: "BP Named Clip").first.map { $0.id == c.id ? $0.title : "-" } ?? "-"
            ClipboardHistory.shared.delete(c.id)
        }
        prepareSnapshot(mode: .root, query: "bp inline script", actions: false)
        out["inline_script"] = results.rows.first.map { "\($0.title) [\($0.subtitle)]" } ?? "-"
        // Path browsing: "/Appl" lists /Applications; "~/" typed in root switches to Files.
        prepareSnapshot(mode: .files, query: "/Appl", actions: false)
        out["browse"] = hits.first?.title ?? "-"
        prepareSnapshot(mode: .root, query: "~/", actions: false)
        out["browse_from_root"] = "\(mode.id) \(hits.count > 0)"
        prepareSnapshot(mode: .root, query: "", actions: false)
        // Display modes are listed (never switched in a test); screenshot folder is scanned.
        let modes = DisplayModes.options()
        out["display_modes"] = "\(modes.count) current:\(modes.filter(\.isCurrent).count) preset:\(DisplayModes.currentPreset().count)"
        prepareSnapshot(mode: .screenshots, query: "", actions: false)
        out["screenshots_mode"] = "\(results.rows.count > 0)"
        // Quicklinks to folders open the folder (and are indexed even without a keyword).
        let folder = Quicklink(name: "BP Home Folder", url: "~", keyword: "")
        Settings.shared.data.quicklinks.append(folder)
        reloadIndexes()
        prepareSnapshot(mode: .root, query: "bp home folder", actions: false)
        out["quicklink_folder"] = (hits.first?.action == "quicklink:\(folder.id.uuidString)" ? "indexed " : "missing ") + (folder.target()?.path ?? "-")
        Settings.shared.data.quicklinks.removeAll { $0.id == folder.id }
        prepareSnapshot(mode: .shortcuts, query: "context", actions: false)
        out["shortcuts"] = hits.first?.title ?? "-"
        showDroppedFiles([URL(fileURLWithPath: "/Applications/Safari.app"), URL(fileURLWithPath: NSHomeDirectory())])
        out["dropped"] = "\(hits.count) \(mode.id) \(contextMenu().items.map(\.title).prefix(4).joined(separator: ","))"
        prepareSnapshot(mode: .root, query: "", actions: false)
        return out
    }
    // MARK: Self-test: emoji extras and the built-in grids (SelfTestPhase5.swift has the pure parts)

    /// Answers the prompt that is open (Skin Tone…, keywords, an alias): picks the choice starting with
    /// `text`, or types it and submits. False when no prompt is open or no choice matches.
    func answerPromptForTest(_ text: String) -> Bool {
        guard mode == .prompt else { return false }
        if let i = hits.firstIndex(where: { $0.action.hasPrefix("prompt:option:" + text) }) { results.selected = i; runAction(0); return true }
        if hits.first?.action.hasPrefix("prompt:option:") == true { return false }
        typeForTest(text)
        runAction(0)
        return true
    }

    private func actionNamesForTest() -> [String] { actions().map { $0.shortcut.isEmpty ? $0.title : "\($0.title) [\($0.shortcut)]" } }

    /// Key presses through the palette's own key handling; the selection after each.
    private func keysForTest(_ codes: [Int]) -> String {
        let chars = [123: "\u{F702}", 124: "\u{F703}", 125: "\u{F701}", 126: "\u{F700}", 116: "\u{F72C}", 121: "\u{F72D}"]
        return codes.map { code in
            if let e = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: code >= 123 ? [.numericPad, .function] : [.function], timestamp: 0,
                                        windowNumber: panel.windowNumber, context: nil, characters: chars[code] ?? "", charactersIgnoringModifiers: chars[code] ?? "",
                                        isARepeat: false, keyCode: UInt16(code)) { _ = handleKey(e) }
            return String(results.selected)
        }.joined(separator: ",")
    }

    /// Pins, your own keywords, the default and one emoji's own skin tone (asked in the field, each choice in
    /// its tone), the actions, and Paste and Keep Open's way back (nothing is pasted). "ok" or what went wrong.
    func selfTestEmojiExtras() -> String {
        let rocket = "\u{1F680}", wave = "\u{1F44B}"
        let saved = Settings.shared.data
        defer {
            Settings.shared.data.emojiPins = saved.emojiPins
            Settings.shared.data.emojiKeywords = saved.emojiKeywords
            Settings.shared.data.emojiSkinTone = saved.emojiSkinTone
            Settings.shared.data.emojiSkinTones = saved.emojiSkinTones
            prepareSnapshot(mode: .root, query: "", actions: false)
        }
        func select(_ e: String) -> Bool {
            guard let i = hits.firstIndex(where: { $0.action == "emoji:" + e }) else { return false }
            emojiGrid.selected = i
            results.selected = i
            return true
        }
        Settings.shared.data.emojiPins = [rocket]
        Settings.shared.data.emojiKeywords = [rocket: "zzship launch"]
        Settings.shared.data.emojiSkinTone = "medium"
        Settings.shared.data.emojiSkinTones = [:]
        prepareSnapshot(mode: .emoji, query: "", actions: false)
        let cells = emojiGrid.cells
        guard cells.count > 2, cells[0].section == "Pinned", cells[0].glyph == rocket, cells[1].section != nil else {
            return "grid: " + cells.prefix(3).map { "\($0.section ?? "-") \($0.glyph)" }.joined(separator: " / ")
        }
        if let i = hits.firstIndex(where: { $0.action == "emoji:" + wave }), cells[i].glyph != wave + "\u{1F3FD}" { return "tile drawn without its tone: " + EmojiTones.codePoints(cells[i].glyph) }
        prepareSnapshot(mode: .emoji, query: "zzship", actions: false)
        guard emojiGrid.cells.first?.section == "Results", emojiGrid.cells.first?.glyph == rocket else { return "by keyword: " + (emojiGrid.cells.first?.glyph ?? "nothing") }

        prepareSnapshot(mode: .emoji, query: "waving hand", actions: false)
        guard select(wave) else { return "no waving hand for “waving hand”" }
        let names = actionNamesForTest()
        for want in ["Paste \(wave)\u{1F3FD} [↵]", "Copy \(wave)\u{1F3FD} [⌘↵]", "Paste and Keep Open [⇧↵]", "Skin Tone… [⌘T]", "Pin Emoji [⌘⇧P]", "Add Keywords…", "Copy Code Point [⌘⇧C]"] where !names.contains(want) {
            return "no “\(want)” in " + names.joined(separator: ", ")
        }
        // One emoji's own tone, picked in the field; afterwards the grid is back on the same search.
        actions().first { $0.title == "Skin Tone…" }?.run()
        guard mode == .prompt, results.rows.count == 7, results.rows[2].glyph == wave + "\u{1F3FB}" else { return "Skin Tone… didn't ask: \(mode.id) \(results.rows.map { $0.glyph ?? $0.title })" }
        guard answerPromptForTest("Dark"), Settings.shared.data.emojiSkinTones[wave] == "dark" else { return "tone not saved: \(Settings.shared.data.emojiSkinTones)" }
        guard mode == .emoji, query == "waving hand", selectedHit?.action == "emoji:" + wave else { return "after the prompt: \(mode.id) “\(query)” \(selectedHit?.title ?? "-")" }
        guard actionNamesForTest().contains("Paste \(wave)\u{1F3FF} [↵]") else { return "the emoji's own tone isn't used" }
        actions().first { $0.title == "Skin Tone…" }?.run()
        guard answerPromptForTest("Default"), Settings.shared.data.emojiSkinTones[wave] == nil else { return "Default didn't clear the emoji's tone" }
        // Pin and keywords from ⌘K.
        _ = select(wave)
        actions().first { $0.title == "Pin Emoji" }?.run()
        guard Settings.shared.data.emojiPins == [rocket, wave] else { return "pin: " + Settings.shared.data.emojiPins.joined() }
        guard selectedHit?.action == "emoji:" + wave, actionNamesForTest().contains("Unpin Emoji [⌘⇧P]") else { return "no Unpin on the pinned emoji" }
        actions().first { $0.title == "Add Keywords…" }?.run()
        guard answerPromptForTest("Hello, zzhi"), Settings.shared.data.emojiKeywords[wave] == "hello zzhi" else { return "keywords: " + (Settings.shared.data.emojiKeywords[wave] ?? "none") }
        prepareSnapshot(mode: .emoji, query: "zzhi", actions: false)
        guard hits.first?.action == "emoji:" + wave else { return "the new keyword doesn't find it" }
        guard actionNamesForTest().contains(where: { $0.hasPrefix("Edit Keywords (hello zzhi)…") }) else { return "no Edit Keywords" }
        // Paste and Keep Open comes back to the same search and tile (here from root search, nothing pasted).
        prepareSnapshot(mode: .emoji, query: "wav", actions: false)
        guard let at = hits.firstIndex(where: { $0.action == "emoji:" + wave }) else { return "no waving hand for “wav”" }
        enter(.root)
        returnToEmoji(mode: .emoji, query: "wav", raw: wave, index: at)
        guard mode == .emoji, query == "wav", results.selected == at, emojiGrid.selected == at else { return "back after pasting: \(mode.id) “\(query)” \(results.selected)/\(at)" }
        // Root search draws and pastes it in the tone too.
        guard row(for: emojiHit(wave)).glyph == wave + "\u{1F3FD}" else { return "root row without its tone" }
        let keys = (try? JSONSerialization.jsonObject(with: JSONEncoder().encode(Settings.shared.data))) as? [String: Any] ?? [:]
        for k in ["emojiSkinTone", "emojiSkinTones", "emojiPins", "emojiKeywords", "screenshotFolders"] where keys[k] == nil { return "no key " + k }
        return "ok"
    }

    private var gridTest: [String: String] = [:]
    private var gridTestDir: URL?

    /// The screenshot grid's first half, at launch: 10 made-up screenshots (TestFixtures) as tiles, the
    /// layout, the arrows, the footer, and the first draw asking for thumbnails. They're made on the
    /// tile workers while the self-test waits; selfTestGrids checks what landed.
    func selfTestGridsStart() {
        let dir = TestFixtures.screenshots(count: 10)
        gridTestDir = dir
        let shots = Screenshots.scan([dir], filterFirst: false)
        var texts = Dictionary(uniqueKeysWithValues: shots.map { ($0.url.path, "") })
        if shots.count == 10 { texts[shots[3].url.path] = "Invoice 4711\nTotal due 120.00" }
        Screenshots.shared.useForTest(shots, texts: texts)
        prepareSnapshot(mode: .screenshots, query: "", actions: false)
        let style = tiles.tiles.first?.style
        gridTest["shots_layout"] = "\(tiles.tileCount) tiles, \(grid.tileCount) laid out, \(style?.columns ?? 0) a line at \(style?.aspect ?? 0), grid \(grid.isHidden ? "hidden" : "shown"), list \(results.isHidden ? "hidden" : "shown")"
        gridTest["shots_text"] = "\(tiles.tiles.first?.title ?? "-") | \(tiles.tiles.first?.subtitle ?? "-")"
        // Lines of 4, 4, 2: ↓ from the second tile lands on the last line's nearest (9), ↓ again stays.
        results.selected = 0
        gridTest["shots_arrows"] = keysForTest([124, 125, 125, 125, 126, 123, 126, 121])
        results.selected = 0
        gridTest["shots_footer"] = footer.left
        results.selected = 3
        gridTest["shots_footer_text"] = footer.left
        results.selected = 0
        // Nothing until a tile is drawn; the draw asks, and the pictures are made off the main thread.
        let before = shotThumbs.count
        renderResultsForTest()
        gridTest["shots_first_draw"] = "\(before) before, \(grid.lastDraw.drawn) drawn, \(grid.lastDraw.withImage) with a picture, workers busy: \(!shotThumbs.idle)"
    }

    /// The rest, once the thumbnails had time to land: their size and orientation, the filters keeping the
    /// grid, the bound, emptied on hide; then Brand Icons as a grid: tiles, arrows, footer, filtering,
    /// actions, the bounded logo cache, a keystroke's cost, emptied on hide.
    func selfTestGrids() -> [String: String] {
        var out = gridTest
        defer {
            if let dir = gridTestDir { try? FileManager.default.removeItem(at: dir) }
            prepareSnapshot(mode: .root, query: "", actions: false)
        }
        // Screenshots: the thumbnails that landed, about the tile's width, 16:10 and the right way up.
        renderResultsForTest()
        out["shots_landed"] = "\(shotThumbs.count) made, \(grid.lastDraw.withImage) of \(grid.lastDraw.drawn) drawn with a picture"
        if let first = hits.first, let cg = shotThumbs.cached(keyPrefix: first.action + "@")?.cgImage(forProposedRect: nil, context: nil, hints: nil) {
            let top = TestFixtures.pixel(cg, x: 0.5, y: 0.03), bottom = TestFixtures.pixel(cg, x: 0.5, y: 0.97)
            let upright = top.b > 150 && top.r < 120 && bottom.r > 200 && bottom.g > 200
            out["shots_thumbnail"] = String(format: "%d×%d ratio %.2f %@", cg.width, cg.height, Double(cg.width) / Double(cg.height), upright ? "upright" : "top \(top) bottom \(bottom)")
        } else { out["shots_thumbnail"] = "none" }
        // The filters keep the grid.
        var filters: [String] = []
        for q in ["text:invoice", "name:shot-07", "date:yesterday", "invoice", "date:today"] {
            typeForTest(q)
            filters.append("\(q)=\(hits.map(\.title).joined(separator: "+"))\(grid.isHidden ? " (list)" : "")")
        }
        typeForTest("zzqqxx")
        filters.append("nothing=\(tiles.tileEmptyText?.title ?? "-")")
        out["shots_filters"] = filters.joined(separator: " ")
        typeForTest("")
        // Bounded: ten 1 MB thumbnails into a 2 MB cache (made on the spot here).
        let small = TileImageCache(budget: 2 << 20)
        TileImageCache.inline = true
        let space = Icons.displaySpace()
        for h in hits { _ = small.image(h.action) { TileImageCache.thumbnail(URL(fileURLWithPath: h.action), pixels: 640, space: space) } }
        TileImageCache.inline = false
        out["shots_bounded"] = "\(small.made) made, \(small.count) kept, \(small.bytes <= small.budget ? "within" : "over") \(small.budget >> 20) MB"
        hide()
        out["shots_hidden"] = "\(shotThumbs.count) pictures, \(Icons.logoCacheState.count) logos"
        out["paste_latest_command"] = root.catalog.contains { $0.action == "cmd:paste-screenshot" } ? "indexed" : "missing"

        // Brand Icons: 6 square tiles a line, the name under each.
        prepareSnapshot(mode: .logos, query: "", actions: false)
        let total = logoMeta.count
        let style = tiles.tiles.first?.style
        out["logos_layout"] = "\(tiles.tileCount) of \(total) tiles, \(results.rows.count) rows, \(style?.columns ?? 0) a line at \(style?.aspect ?? 0), grid \(grid.isHidden ? "hidden" : "shown"), names \(tiles.tiles.prefix(20).allSatisfy { !$0.title.isEmpty } ? "under each" : "missing")"
        // → along, ↓ the same column, ← back, ↑ up; ← at the first tile stays (the caret doesn't move); ⇟ three lines.
        results.selected = 0
        out["logos_arrows"] = keysForTest([124, 125, 125, 123, 126, 126, 123, 123, 121, 116]) + " field:“\(query)”"
        out["logos_footer"] = footer.left
        typeForTest("github")
        if let i = hits.firstIndex(where: { $0.action == "logo:github" }) {
            results.selected = i
            out["logos_github"] = "template:\(tiles.tileIsTemplate(at: i)) footer:\(footer.left) actions:" + actionNamesForTest().prefix(4).joined(separator: ", ")
        } else { out["logos_github"] = "not found" }
        typeForTest("git")
        out["logos_git"] = "\(hits.first?.title ?? "-") \(tiles.tileCount) tiles"
        typeForTest("zzqqxx")
        out["logos_nothing"] = "\(tiles.tileCount) \(tiles.tileEmptyText?.title ?? "-")"
        typeForTest("")
        // Bounded: 130 logos at 120 points (about 30 MB as bitmaps) into the 24 MB cache, rendered on the spot here.
        Icons.renderLogosInline = true
        for i in 0..<min(130, tiles.tileCount) { _ = tiles.tileImage(at: i, side: 120) }
        Icons.renderLogosInline = false
        let logos = Icons.logoCacheState
        out["logos_bounded"] = "\(logos.count) kept, \(String(format: "%.1f", Double(logos.bytes) / 1048576)) MB, \(logos.bytes <= Icons.logoBudget ? "within" : "over") \(Icons.logoBudget >> 20) MB"
        // A keystroke's work in the grid: the rows, their layout (3,400 tiles for the empty search) and one draw.
        var times: [Double] = []
        for q in ["g", "gi", "git", "gi", "g", "", "s", "sl", "sla", "slack", "", "m", "mi", ""] {
            let t0 = CACurrentMediaTime()
            typeForTest(q)
            renderResultsForTest()
            times.append((CACurrentMediaTime() - t0) * 1000)
        }
        times.sort()
        out["logos_keystroke_ms"] = String(format: "median %.1f worst %.1f", times[times.count / 2], times.last ?? 0)
        hide()
        out["logos_hidden"] = "\(Icons.logoCacheState.count) logos"
        prepareSnapshot(mode: .root, query: "", actions: false)
        out["root_after"] = grid.isHidden && !results.isHidden ? "list" : "grid left behind"
        return out
    }

    /// --snapshot: the emoji grid's Skin Tone… prompt for the waving hand (each choice drawn in its tone).
    func prepareSkinToneSnapshot() {
        prepareSnapshot(mode: .emoji, query: "waving hand", actions: false)
        if let i = hits.firstIndex(where: { $0.action == "emoji:\u{1F44B}" }) { emojiGrid.selected = i; results.selected = i }
        actions().first { $0.title == "Skin Tone…" }?.run()
    }

    func filterActionsForSnapshot(_ text: String) { actionPanel.filter = text }

    /// The selection's actions as "Title [shortcut]" (self-test).
    private var actionLabels: [String] { actions().map { "\($0.title) [\($0.shortcut)]" } }

    /// Self-test for the rich clipboard and Quicklinks 2.0 (ROADMAP 5.8, 5.9), through the real code paths with
    /// nothing pasted or opened and no browser asked: the clipboard store is the test run's own, the pasteboard a
    /// private one, the links' targets are recorded and the browser tab is made up. Settings are put back.
    func selfTestPortReport() -> [String: String] {
        var out: [String: String] = [:]
        let before = Settings.shared.data
        let history = ClipboardHistory.shared
        defer {
            testLinkOpener = nil
            testBrowserTab = nil
            Settings.shared.data = before
            enter(.root)
        }

        // ---- 5.8 rich clipboard: kept sealed, restored on paste, dropped on edit ----
        let html = Data("<b>BP Bonjour é RICHSECRET</b>".utf8), rtf = Data(#"{\rtf1\ansi{\b BP Bonjour RICHSECRET}}"#.utf8)
        history.insert(kind: .text, text: "BP Bonjour", image: nil, appName: "Pages", appBundle: "com.apple.iWork.Pages", rich: RichClip(html: html, rtf: rtf))
        history.insert(kind: .text, text: "BP plain words", image: nil, appName: "TextEdit", appBundle: "com.apple.TextEdit")
        let item = history.items(query: "BP Bonjour").first, plain = history.items(query: "BP plain words").first
        let stored = ["clipboard.sqlite", "clipboard.sqlite-wal"].map { Settings.directory.appendingPathComponent($0) }
            .compactMap { try? Data(contentsOf: $0) }.contains { $0.range(of: Data("RICHSECRET".utf8)) != nil }
        let pb = NSPasteboard(name: NSPasteboard.Name("bp-selftest-\(UUID().uuidString)"))
        defer { pb.releaseGlobally() }
        var pasted = "-"
        if let item {
            history.copy(item, to: pb)
            let rich = pb.data(forType: .html) == html && pb.data(forType: .rtf) == rtf && pb.string(forType: .string) == "BP Bonjour"
            history.copy(item, plainText: true, to: pb)
            pasted = "rich:\(rich) plain:\(pb.data(forType: .html) == nil && pb.data(forType: .rtf) == nil && pb.string(forType: .string) == "BP Bonjour")"
        }
        // The same text copied again: formatted, it takes the new formats; plain, it keeps them.
        history.insert(kind: .text, text: "BP plain words", image: nil, appName: "Safari", appBundle: "com.apple.Safari", rich: RichClip(html: html, rtf: nil))
        history.insert(kind: .text, text: "BP Bonjour", image: nil, appName: "TextEdit", appBundle: "com.apple.TextEdit")
        let again = (history.items(query: "BP plain words").first?.rich ?? -1, history.items(query: "BP Bonjour").first?.rich ?? -1)
        var edited = "-"
        if let item {
            history.updateText(item.id, kind: .text, "BP Bonjour edited")
            let e = history.items(query: "BP Bonjour edited").first
            edited = "\(e?.rich ?? -1) \(e.flatMap { history.rich($0) } == nil)"
        }
        out["rich_store"] = "flags \(item?.rich ?? -1) \(plain?.rich ?? -1) · sealed:\(!stored) · \(pasted) · again \(again.0) \(again.1) · edited \(edited)"

        // Reading the pasteboard: an ordinary copy's formats, nothing from concealed or password-manager copies.
        func copy(_ extra: [String] = []) -> NSPasteboard {
            pb.clearContents()
            pb.declareTypes([.string, .html, .rtf] + extra.map { NSPasteboard.PasteboardType($0) }, owner: nil)
            pb.setString("x", forType: .string)
            pb.setData(html, forType: .html)
            pb.setData(rtf, forType: .rtf)
            for t in extra { pb.setData(Data([1]), forType: NSPasteboard.PasteboardType(t)) }
            return pb
        }
        let big = Data(repeating: UInt8(ascii: "x"), count: RichClip.maxBytes + 1)
        out["rich_read"] = [
            RichClip.read(copy()) == RichClip(html: html, rtf: rtf),
            RichClip.read(copy(["org.nspasteboard.ConcealedType"])) == nil,
            RichClip.read(copy(["org.nspasteboard.TransientType"])) == nil,
            RichClip.read(copy(["com.agilebits.onepassword"])) == nil,
            RichClip.make(html: big, rtf: rtf) == RichClip(html: nil, rtf: rtf),
            RichClip.make(html: Data(repeating: 65, count: 700_000), rtf: Data(repeating: 66, count: 400_000))?.rtf == nil,
            RichClip.make(html: big, rtf: nil) == nil, RichClip.make(html: Data("  \n".utf8), rtf: nil) == nil,
            RichClip.decode(RichClip(html: html, rtf: rtf).encode() ?? Data()) == RichClip(html: html, rtf: rtf),
        ].map { $0 ? "1" : "0" }.joined()

        // Emails filter: one address and nothing else; the Text filter still has it.
        let yes = ["taha@example.com", "  first.last+tag@sub.example.co.uk \n", "mailto:someone@example.org"].filter { !ClipboardHistory.isEmail($0) }
        let no = ["hello", "a@b", "see taha@example.com", "@example.com", "x@y.z w", "https://user@example.com/", "a@b.c, d@e.f"].filter(ClipboardHistory.isEmail)
        history.insert(kind: .text, text: "bp-mail@example.com", image: nil, appName: "Mail", appBundle: "com.apple.mail")
        let emails = history.items(kind: .email).map(\.text)
        out["emails"] = "missed:\(yes.count) wrong:\(no.count) filter:\(emails.contains("bp-mail@example.com") && !emails.contains("BP plain words")) text:\(history.items(query: "bp-mail", kind: .text).count)"

        // Actions: ↵ pastes (or copies, with the setting), ⇧↵ plain, ⌘⇧V rich when the item has formats.
        func clipActions(_ q: String) -> [String] { prepareSnapshot(mode: .clipboard, query: q, actions: false); return Array(actionLabels.prefix(4)) }
        let defaultOrder = clipActions("BP plain words"), plainOrder = clipActions("bp-mail")
        Settings.shared.data.clipboardPrimaryAction = .copy
        let copyFirst = clipActions("BP plain words")
        Settings.shared.data.clipboardPrimaryAction = .paste
        func short(_ a: [String]) -> String { a.map { $0.replacingOccurrences(of: #"^Paste to .*? \["#, with: "Paste [", options: .regularExpression) }.joined(separator: ", ") }
        out["clip_actions"] = "\(short(defaultOrder)) | \(plainOrder.contains { $0.hasPrefix("Paste as Rich Text") }) | \(short(Array(copyFirst.prefix(2))))"
        // OCR in the background: scheduled when idle, never when off.
        Settings.shared.data.clipboardOcr = .off
        history.recognizeWhenIdle()
        let off = history.ocrScheduled
        Settings.shared.data.clipboardOcr = .idle
        history.recognizeWhenIdle(after: 30)
        out["ocr_setting"] = "off:\(off) idle:\(history.ocrScheduled)"
        Settings.shared.data.clipboardOcr = .off
        history.recognizeWhenIdle() // cancels the one above
        Settings.shared.data.clipboardOcr = before.clipboardOcr

        // Keep forever: an old item survives a prune with it, and goes without it.
        history.insert(kind: .text, text: "BP old item", image: nil, appName: "", appBundle: "")
        if let old = history.items(query: "BP old item").first {
            history.setCreated(old.id, Date().addingTimeInterval(-400 * 86400))
            Settings.shared.data.clipboardKeepForever = true
            history.prune()
            let kept = !history.items(query: "BP old item").isEmpty
            Settings.shared.data.clipboardKeepForever = false
            Settings.shared.data.clipboardRetentionDays = 365
            history.prune()
            out["keep_forever"] = "kept:\(kept) pruned:\(history.items(query: "BP old item").isEmpty)"
        }
        for c in history.items(query: "BP ") + history.items(query: "bp-mail") { history.delete(c.id) }

        // ---- 5.9 quicklinks: several arguments, browser tab, save as quicklink, icons ----
        var opened: [String] = []
        testLinkOpener = { _, target in opened.append(target?.absoluteString ?? "-") }
        let multi = Quicklink(name: "BP Issues", url: "https://example.com/{argument name=\"repo\" default=\"core\"}/issues?state={argument name=\"state\" options=\"open, closed\"}&q={argument name=\"text\"}", keyword: "bpi")
        let single = Quicklink(name: "BP Plain", url: "https://example.com/s?q={argument}", keyword: "bpp")
        let bare = Quicklink(name: "BP Bare", url: "https://example.com/b?q={argument}", keyword: "")
        let iconic = Quicklink(name: "BP Rocket Link", url: "https://rocket.example.com", keyword: "", icon: "🚀")
        Settings.shared.data.quicklinks += [multi, single, bare, iconic]
        reloadIndexes()

        // ↵ on the link: repo (default prefilled), then state (options as rows), then text.
        enter(.root)
        var steps: [String] = []
        open(Hit(kind: .quicklink, title: multi.name, subtitle: "Quicklink", action: "quicklink:" + multi.id.uuidString))
        steps.append("\(mode.id) \(modeChip.stringValue)=\(query)")
        runAction(0)
        steps.append("\(modeChip.stringValue): \(hits.map(\.title).joined(separator: ","))")
        results.selected = hits.firstIndex { $0.title == "closed" } ?? 0
        runAction(0)
        steps.append(modeChip.stringValue)
        typeForTest("a b&c")
        runAction(0)
        out["ql_asked"] = steps.joined(separator: " | ") + " → " + opened.joined(separator: " ")

        // "bpi web": the typed text is the first argument; the rest is asked.
        opened = []
        enter(.root)
        open(Hit(kind: .quicklink, title: "BP Issues: web", subtitle: "Quicklink", action: "quicklink:\(multi.id.uuidString)\u{1f}web"))
        let firstAsked = modeChip.stringValue
        runAction(0) // state: open
        runAction(0) // text: empty
        out["ql_typed"] = "\(firstAsked) → \(opened.joined(separator: " "))"

        // One plain argument and a keyword: as before (the keyword and a space in the field). No keyword: asked.
        opened = []
        enter(.root)
        let plainResult = "\(openQuicklinkWithArguments(single, typed: nil)) \(openQuicklinkWithArguments(single, typed: "x")) \(opened.count)"
        open(Hit(kind: .quicklink, title: bare.name, subtitle: "Quicklink", action: "quicklink:" + bare.id.uuidString))
        let bareAsked = "\(mode.id) \(modeChip.stringValue)"
        typeForTest("zz top")
        runAction(0)
        out["ql_plain"] = "\(plainResult) | \(bareAsked) → \(opened.joined(separator: " "))"

        // Create Quicklink from Browser Tab, with a made-up tab.
        testBrowserTab = { BrowserTab.Page(url: "https://docs.example.org/guide", title: "The Guide") }
        enter(.root)
        open(Hit(kind: .command, title: "Create Quicklink from Browser Tab", subtitle: "", action: Self.quicklinkFromTab))
        let namePrompt = "\(modeChip.stringValue)=\(query)"
        runAction(0)
        typeForTest("BPI") // taken by the link above (keywords compare without case): saved without one
        runAction(0)
        let saved = Settings.shared.data.quicklinks.first { $0.url == "https://docs.example.org/guide" }
        enter(.root)
        open(Hit(kind: .command, title: "Create Quicklink from Browser Tab", subtitle: "", action: Self.quicklinkFromTab)) // the same tab again: nothing asked
        out["ql_tab"] = "\(namePrompt) → \(saved?.name ?? "-") [\(saved?.keyword ?? "-")] again:\(mode.id) \(Settings.shared.data.quicklinks.filter { $0.url == "https://docs.example.org/guide" }.count)"

        // Save as Quicklink on a URL row (⌘S) and on a clipboard link.
        prepareSnapshot(mode: .root, query: "https://bp-save.example.net/page", actions: false)
        let urlActions = actionLabels.filter { $0.contains("Quicklink") }.joined(separator: ", ")
        actions().first { $0.title == "Save as Quicklink" }?.run()
        let hostPrompt = query
        runAction(0)
        typeForTest("bps")
        runAction(0)
        let fromRow = Settings.shared.data.quicklinks.first { $0.keyword == "bps" }
        history.insert(kind: .link, text: "https://bp-cliplink.example.com/x", image: nil, appName: "Safari", appBundle: "com.apple.Safari")
        prepareSnapshot(mode: .clipboard, query: "bp-cliplink", actions: false)
        let clipLink = actionLabels.contains("Save as Quicklink []")
        for c in history.items(query: "bp-cliplink") { history.delete(c.id) }
        out["ql_save"] = "\(urlActions) | \(hostPrompt) → \(fromRow?.name ?? "-") \(fromRow?.url ?? "-") | clipboard link:\(clipLink)"

        // Icons: an emoji is drawn as the row's glyph; an image file gets its own; anything else is automatic.
        prepareSnapshot(mode: .root, query: "bp rocket link", actions: false)
        let glyph = results.rows.first.map { "\($0.title) glyph:\($0.glyph ?? "-")" } ?? "-"
        let kinds = ["🚀", "~/Pictures/x.png", "", "rocket", "https://x.test/i.png", "1️⃣", "C:\\icons\\x.png", "/tmp/x.ICNS"].map { icon -> String in
            let q = Quicklink(name: "i", url: "https://x.test", keyword: "", icon: icon)
            return q.iconEmoji != nil ? "emoji" : q.iconFile != nil ? "file" : "auto"
        }
        out["ql_icons"] = "\(glyph) | \(kinds.joined(separator: " ")) | \(Quicklink(name: "i", url: "", keyword: "", icon: "~/Pictures/gh.png").iconFile == NSHomeDirectory() + "/Pictures/gh.png")"
        out["ql_command"] = root.catalog.contains { $0.action == Self.quicklinkFromTab } ? "indexed" : "missing"

        // ---- 5.15, the live path: Import a File… with a Windows settings export ----
        // Applied to the settings, its Windows-only keys written into settings.json, the old file kept beside it.
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("bp-exchange-\(UUID().uuidString)")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let exportFile = dir.appendingPathComponent("BetterPalette settings 2026-10-07.json")
        let export: [String: Any] = [Exchange.marker: "settings", "version": 1, "settings": ["defaultCurrency": "JPY", "windowsOnlyKey": ["a": 1], "apiKey": "PLANTED"]]
        try? JSONSerialization.data(withJSONObject: export).write(to: exportFile)
        let outcome = Importers.importFile(exportFile)
        let file = Settings.directory.appendingPathComponent("settings.json")
        let written = (try? Data(contentsOf: file)).flatMap { try? JSONSerialization.jsonObject(with: $0) } as? [String: Any] ?? [:]
        out["import_live"] = "\(outcome.status): \(outcome.detail) · \(Settings.shared.data.defaultCurrency) kept:\((written["windowsOnlyKey"] as? [String: Any])?["a"] as? Int == 1)"
            + " planted:\(written["apiKey"] != nil) backup:\(FileManager.default.fileExists(atPath: file.path + ".before-import"))"
        try? FileManager.default.removeItem(at: dir)
        return out
    }

    /// `--snapshot` states for 5.8 and 5.9: a formatted clipboard item, the Email filter, a quicklink asking
    /// for its second argument, and a quicklink with an emoji icon. Test runs only (their own clipboard store).
    func prepareSnapshotExtras(_ name: String) {
        let history = ClipboardHistory.shared
        switch name {
        case "clipboard-rich", "clipboard-emails":
            if history.items(query: "Quarterly results").isEmpty {
                history.insert(kind: .text, text: "taha@example.com", image: nil, appName: "Mail", appBundle: "com.apple.mail")
                history.insert(kind: .text, text: "Quarterly results", image: nil, appName: "Pages", appBundle: "com.apple.iWork.Pages",
                               rich: RichClip(html: Data("<b>Quarterly results</b>".utf8), rtf: Data(#"{\rtf1 Quarterly results}"#.utf8)))
            }
            prepareSnapshot(mode: .clipboard, query: "", actions: false)
            clipFilter = name == "clipboard-emails" ? .email : nil
            refresh()
            results.selected = clips.firstIndex { $0.text == (name == "clipboard-emails" ? "taha@example.com" : "Quarterly results") } ?? 0
            selectionChanged()
        case "quicklink-args":
            let link = Settings.shared.data.quicklinks.first { $0.name == "GitHub Issues" } ?? {
                let q = Quicklink(name: "GitHub Issues", url: "https://github.com/{argument name=\"repo\" default=\"kobetools/betterpalette\"}/issues?q=is:{argument name=\"state\" options=\"open, closed, all\"}", keyword: "ghi", icon: "🐙")
                Settings.shared.data.quicklinks.append(q)
                return q
            }()
            testLinkOpener = { _, _ in }
            enter(.root)
            open(Hit(kind: .quicklink, title: link.name, subtitle: "Quicklink", action: "quicklink:" + link.id.uuidString))
            runAction(0) // the repo's default: on to the state, options as rows
        case "quicklink-icon":
            testLinkOpener = nil
            if !Settings.shared.data.quicklinks.contains(where: { $0.name == "Launch Checklist" }) {
                Settings.shared.data.quicklinks.append(Quicklink(name: "Launch Checklist", url: "https://notion.so/launch", keyword: "launch", icon: "🚀"))
                reloadIndexes()
            }
            prepareSnapshot(mode: .root, query: "launch", actions: false)
        default: break
        }
    }

    func prepareSnapshot(mode newMode: Mode, query text: String, actions: Bool) {
        if !(newMode == .extensionCommand && mode == .extensionCommand) { enter(newMode) } // keep a running extension
        closeActions()
        field.stringValue = text
        controlTextDidChange(Notification(name: NSControl.textDidChangeNotification))
        if actions { openActions() }
    }

    // MARK: Extension mode

    var runningExtension: ExtensionView? { extensionView }

    /// Opens "ext:<extension>/<command>": view commands take over the palette, no-view commands run headless.
    /// `configure`: show the command's preferences form instead of running it (⌘K → Configure Extension).
    func openExtension(_ action: String, configure: Bool = false, launch: ExtLaunchOptions = ExtLaunchOptions()) {
        guard let (ext, command) = ExtensionRegistry.find(action) else { HUD.show("That extension isn't installed any more"); return }
        if let why = Settings.shared.policy.extensionBlockReason(ext.name) { HUD.show(why); return } // managed allow-list
        if command.isMenuBar && !configure && ExtensionRegistry.preferences(ext, command).missing.isEmpty { hide(); ExtensionMenuBar.shared.launchFromRoot(action); return }
        let host = ExtensionHost(extension: ext, command: command)
        host.launchOptions = launch
        host.onLaunchCommand = { [weak self] action, options in self?.openExtension(action, launch: options) }
        // No-view commands run headless, unless they need preferences filled in first.
        if !command.isView && !configure && ExtensionRegistry.preferences(ext, command).missing.isEmpty
            && ExtensionRegistry.missingArguments(command, launch.arguments).isEmpty {
            hide()
            host.onFailure = { HUD.show($0) }
            host.start()
            noViewHosts.append(host)
            noViewHosts.removeAll { !$0.isRunning && $0 !== host }
            return
        }
        stopExtension()
        let view = ExtensionView(host: host)
        host.onCloseMainWindow = { [weak self] in self?.hide() }
        host.onPopToRoot = { [weak self] in self?.enter(.root) }
        host.onToast = { [weak self] text, style in
            // Toasts land in the footer pill while the palette is open (animated ones spin), a HUD after it closes.
            guard let self else { return }
            let st = style.lowercased() // Vicinae sends "Dynamic"; Raycast's names are ANIMATED / SUCCESS / FAILURE
            self.showStatus(text, ["dynamic", "animated"].contains(st) ? .progress : st.contains("fail") ? .failure : .success)
        }
        view.onChange = { [weak self, weak view] reset in if let view, self?.extensionView === view { self?.extensionDidChange(reset: reset) } }
        ExtIcons.onLoaded = { [weak self] in self?.results.needsDisplay = true; self?.grid.needsDisplay = true }
        view.searchField = field
        extensionView = view
        enter(.extensionCommand)
        if configure { view.showPreferences(after: command.isView ? .launch : .close) } else { view.start() } // asks for missing arguments first
    }

    private var noViewHosts: [ExtensionHost] = []

    private func stopExtension() {
        extensionStop?.cancel()
        extensionStop = nil
        extensionView?.host.stop()
        extensionView = nil
    }

    /// The extension rendered (or pushed/popped a view): redraw rows, keeping the selection unless told otherwise.
    private func extensionDidChange(reset: Bool) {
        guard mode == .extensionCommand, let ext = extensionView else { return }
        if field.stringValue != ext.query { field.stringValue = ext.query }
        field.placeholderString = ext.placeholder
        let chip = ext.title
        if modeChip.stringValue != chip { modeChip.stringValue = chip }
        layoutContent()
        let rows = ext.rows()
        if reset {
            results.rows = rows
            results.selected = ext.takePreferredSelection() ?? 0
        } else {
            results.setRows(rows, keepingSelection: results.selected)
        }
        selectionChanged()
    }

    // MARK: Files mode

    private var thumbRequest: QLThumbnailGenerator.Request?
    private var fileThumbs: [String: NSImage] = [:]

    /// Icon at once, then a Quick Look thumbnail (cancelled if the selection moves on), plus details.
    private func showFilePreview(_ url: URL) {
        let path = url.path
        let values = try? url.resourceValues(forKeys: [.fileSizeKey, .totalFileAllocatedSizeKey, .contentModificationDateKey, .localizedTypeDescriptionKey, .isDirectoryKey])
        var size = ""
        if values?.isDirectory == true {
            let count = (try? FileManager.default.contentsOfDirectory(atPath: path).filter { !$0.hasPrefix(".") }.count) ?? 0
            size = "\(count) item\(count == 1 ? "" : "s")"
        } else if let bytes = values?.fileSize ?? values?.totalFileAllocatedSize {
            size = ByteCountFormatter.string(fromByteCount: Int64(bytes), countStyle: .file)
        }
        let meta: [(String, String)] = [
            ("Kind", values?.localizedTypeDescription ?? ""), ("Size", size),
            ("Modified", values?.contentModificationDate?.formatted(date: .abbreviated, time: .shortened) ?? ""),
            ("Where", url.deletingLastPathComponent().path.replacingOccurrences(of: NSHomeDirectory(), with: "~")),
        ]
        detail.show(text: nil, image: fileThumbs[path] ?? NSWorkspace.shared.icon(forFile: path), meta: meta)
        if let r = thumbRequest { QLThumbnailGenerator.shared.cancel(r) }
        guard fileThumbs[path] == nil else { return }
        let scale = panel.backingScaleFactor
        let request = QLThumbnailGenerator.Request(fileAt: url, size: CGSize(width: 260, height: 220), scale: scale, representationTypes: .thumbnail)
        thumbRequest = request
        QLThumbnailGenerator.shared.generateBestRepresentation(for: request) { [weak self] rep, _ in
            guard let image = rep?.nsImage else { return }
            DispatchQueue.main.async {
                guard let self else { return }
                if self.fileThumbs.count > 40 { self.fileThumbs.removeAll() }
                self.fileThumbs[path] = image
                if self.mode == .files, self.selectedHit?.action == path { self.detail.show(text: nil, image: image, meta: meta) }
            }
        }
    }

    private func showFiles() {
        let home = NSHomeDirectory()
        hits = fileSearch.results.map { url in
            let parent = url.deletingLastPathComponent().path.replacingOccurrences(of: home, with: "~")
            return Hit(kind: .file, title: url.lastPathComponent, subtitle: parent, action: url.path)
        }
        results.rows = hits.map { Row(title: $0.title, subtitle: $0.subtitle, icon: Icons.file($0.action)) }
        if hits.isEmpty && query.count >= 2 { results.rows = [Row(title: "No files named like “\(query)”", subtitle: "", icon: Icons.symbol("doc.questionmark"))] }
        results.selected = 0
        selectionChanged() // also when row 0 was already selected: preview the new first file
    }

    // MARK: Clipboard mode

    private func refreshClipboard() {
        clips = ClipboardHistory.shared.items(query: query, kind: clipFilter)
        clipFilterBar.selected = Self.clipFilters.firstIndex { $0.1 == clipFilter } ?? 0
        results.rows = clipRows()
    }

    private func cycleClipFilter(_ step: Int) {
        let order = Self.clipFilters.map(\.1)
        let i = order.firstIndex(where: { $0 == clipFilter }) ?? 0
        clipFilter = order[(i + step + order.count) % order.count]
        refresh()
    }

    private func clipRows() -> [Row] {
        let cal = Calendar.current
        var rows: [Row] = []
        var lastSection: String?
        for c in clips {
            let section = c.pinned ? "Pinned" : cal.isDateInToday(c.created) ? "Today" : cal.isDateInYesterday(c.created) ? "Yesterday" : "Earlier"
            var row = Row(title: clipTitle(c), subtitle: "", accessory: relative(c.created), icon: clipIcon(c))
            if let n = pasteStack.firstIndex(of: c.id) { row.badges = ["Stack \(n + 1)"] }
            if section != lastSection { row.section = section; lastSection = section }
            rows.append(row)
        }
        if rows.isEmpty {
            let empty = query.isEmpty && clipFilter == nil ? "Nothing copied yet" : "No matches"
            rows = [Row(title: empty, subtitle: "", icon: Icons.symbol("list.clipboard"))]
        }
        return rows
    }

    private func clipTitle(_ c: ClipItem) -> String {
        if !c.title.isEmpty { return c.title }
        switch c.kind {
        case .image: return c.text
        case .file: return c.text.split(separator: "\n").map { ($0 as NSString).lastPathComponent }.joined(separator: ", ")
        default:
            let line = c.text.trimmingCharacters(in: .whitespacesAndNewlines).split(separator: "\n", maxSplits: 1).first.map(String.init) ?? ""
            return String(line.prefix(160))
        }
    }

    private func clipIcon(_ c: ClipItem) -> NSImage? {
        switch c.kind {
        case .text, .email: return Icons.app(bundleID: c.appBundle) ?? Icons.symbol(c.isEmail ? "envelope" : "doc.plaintext")
        case .link:
            // The site's own favicon (never for private domains), else the app it was copied from.
            let link = c.text.trimmingCharacters(in: .whitespacesAndNewlines)
            if link.hasPrefix("http"), let icon = Favicons.icon(for: link, loaded: { [weak self] in
                guard let self, self.mode == .clipboard, self.panel.isVisible else { return }
                self.results.setRows(self.clipRows(), keepingSelection: self.results.selected)
            }) { return icon }
            return Icons.app(bundleID: c.appBundle) ?? Icons.symbol("link")
        case .file: return Icons.file(String(c.text.split(separator: "\n").first ?? ""))
        case .color:
            let color = NSColor(hex: c.text.trimmingCharacters(in: .whitespacesAndNewlines)) ?? .gray
            return NSImage(size: NSSize(width: 24, height: 24), flipped: false) { r in
                color.setFill(); NSBezierPath(roundedRect: r.insetBy(dx: 3, dy: 3), xRadius: 5, yRadius: 5).fill(); return true
            }
        case .image:
            if let t = clipThumbs[c.id] { return t }
            guard let data = ClipboardHistory.shared.image(c.id), let img = NSImage(data: data) else { return Icons.symbol("photo") }
            let t = Icons.thumbnail(img)
            clipThumbs[c.id] = t
            return t
        }
    }

    func relative(_ date: Date) -> String {
        let s = Date().timeIntervalSince(date)
        if s < 60 { return "now" }
        if s < 3600 { return "\(Int(s / 60))m" }
        if s < 86400 { return "\(Int(s / 3600))h" }
        return date.formatted(.dateTime.month(.abbreviated).day())
    }

    // MARK: Selection and detail

    var selectedHit: Hit? { mode == .clipboard ? nil : hits.indices.contains(results.selected) ? hits[results.selected] : nil }
    var selectedClip: ClipItem? {
        if mode == .clipboard { return clips.indices.contains(results.selected) ? clips[results.selected] : nil }
        guard let hit = selectedHit, hit.kind == .clipboard, let id = Int64(hit.action.dropFirst(5)) else { return nil }
        return inlineClips[id]
    }

    func selectionChanged() {
        defer { quickLook.selectionChanged() } // an open preview follows the selection
        if mode == .clipboard, let c = selectedClip {
            var meta: [(String, String)] = [("Application", c.appName.isEmpty ? "Unknown" : c.appName), ("Type", c.isEmail ? "Email" : c.kind.rawValue.capitalized)]
            if c.rich != 0 { meta.append(("Formats", "Text, " + RichClip.label(c.rich))) }
            switch c.kind {
            case .image:
                meta.append(("Dimensions", "\(c.width) × \(c.height)"))
                // Whether text was found in it (on-device OCR): what Copy OCR Text and searching it rely on.
                let words = c.ocr.split { $0.isWhitespace || $0.isNewline }.count
                meta.append(("Text (OCR)", !c.ocr.isEmpty ? "\(words) word\(words == 1 ? "" : "s") detected" : !c.ocrPending ? "None found" : Settings.shared.data.clipboardOcr == .off ? "Not read (Settings → Clipboard History)" : "Detecting…"))
            case .file: meta.append(("Files", "\(c.text.split(separator: "\n").count)"))
            default:
                let words = c.text.split { $0.isWhitespace || $0.isNewline }.count
                meta.append(("Characters", c.truncated ? "\(c.text.count)+ (long)" : "\(c.text.count) · \(words) words"))
            }
            meta.append(("Copied", c.created.formatted(date: .abbreviated, time: .shortened)))
            if c.pinned { meta.append(("Pinned", "Yes")) }
            var image = c.kind == .image ? ClipboardHistory.shared.image(c.id).flatMap(NSImage.init(data:)) : nil
            if c.kind == .color, let color = NSColor(hex: c.text.trimmingCharacters(in: .whitespacesAndNewlines)) {
                image = NSImage(size: NSSize(width: 200, height: 200), flipped: false) { r in
                    color.setFill(); NSBezierPath(roundedRect: r.insetBy(dx: 10, dy: 10), xRadius: 18, yRadius: 18).fill(); return true
                }
            }
            let preview = c.truncated ? c.text + "\n\n… (preview; the full text is pasted)" : c.text
            detail.show(text: c.kind == .image || c.kind == .color ? nil : preview, image: image, meta: meta)
        } else if mode == .clipboard {
            let keys = Settings.shared.data.clipboardPrimaryAction == .copy ? "↵ copy · ⌘↵ paste" : "↵ paste · ⌘↵ copy"
            let hint = "Copy anything and it shows up here.\n\n\(keys) · ⇧↵ paste as plain text\n⌘P pin · ⌃X delete · ⇥ filter by type\n\nPasswords and concealed copies are never recorded."
            detail.show(text: clips.isEmpty ? hint : nil, image: nil, meta: [])
        } else if mode == .snippets, let hit = selectedHit, let s = snippet(for: hit) {
            let args = s.arguments.map(\.name).joined(separator: ", ")
            detail.show(text: s.expanded(.preview).text, image: nil, meta: [("Name", s.name), ("Keyword", s.keyword.isEmpty ? "none" : s.keyword)]
                + (args.isEmpty ? [] : [("Asks for", args)]) + (s.tags.isEmpty ? [] : [("Tags", s.tags.joined(separator: ", "))]))
        } else if mode == .extensionCommand, let ext = extensionView {
            ext.selectionChanged(to: results.selected)
            if !grid.isHidden { grid.sync(ext, selected: results.selected) }
            if ext.isDetailView || ext.showsSideDetail {
                detail.showAttributed(ext.detailAttributed(at: results.selected, width: detail.bounds.width - 32), scrollToEnd: false)
            }
        } else if mode == .ai, aiView == .history {
            showChatPreview()
        } else if mode == .fonts, let hit = selectedHit {
            detail.showAttributed(Self.fontSample(hit.title), scrollToEnd: false)
        } else if mode == .logos || mode == .screenshots {
            grid.sync(tiles, selected: results.selected) // the colour and slug, or the text found, are in the footer
        } else if mode == .files {
            if let hit = selectedHit, hit.kind == .file { showFilePreview(URL(fileURLWithPath: hit.action)) } else { detail.show(text: nil, image: nil, meta: []) }
        }
        updateFooter()
    }

    func updateFooter() {
        let primary = actions().first?.title ?? ""
        switch mode {
        case .clipboard:
            let filter = clipFilter?.rawValue.capitalized ?? "All"
            footer.left = "\(clips.count) item\(clips.count == 1 ? "" : "s")" + (clipFilter == nil ? "" : " · \(filter)") + (pasteStack.isEmpty ? "" : " · stack \(pasteStack.count)")
        case .root: footer.left = query.isEmpty ? "\(Settings.shared.data.mainHotkeyLabel) twice for Clipboard" : ""
        case .ai: footer.left = aiFooter
        case .extensionCommand: footer.left = extensionView?.footer ?? ""
        case .emoji:
            footer.left = selectedHit.map { $0.kind == .emoji ? ($0.subtitle.isEmpty ? $0.title : $0.subtitle.capitalizedFirst) : $0.title } ?? ""
        case .screenshots: footer.left = screenshotFooter()
        case .logos:
            let count = "\(hits.count.formatted()) logo\(hits.count == 1 ? "" : "s")"
            // The colour and slug the list's preview pane used to show.
            if let hit = selectedHit, hit.kind == .logo, let m = logoMeta[String(hit.action.dropFirst(5))] { footer.left = "\(count) · #\(m.hex) · \(m.slug)" } else { footer.left = count }
        case .windows:
            let slow = SwitchWindows.unresponsive
            let total = SwitchWindows.cached.count
            footer.left = !slow.isEmpty ? "Not answering: " + slow.joined(separator: ", ") : query.isEmpty ? "\(total) windows" : "\(hits.count) of \(total) windows"
        case .snippets: footer.left = "Snippets · " + (snippetTag.map { "#" + $0 } ?? "All") + (SnippetStore.shared.snippets.contains { !$0.tags.isEmpty } ? "  (⇥ to filter)" : "")
        default: footer.left = "" // the mode's name is already in the search field
        }
        var hints: [FooterView.Hint] = []
        if !primary.isEmpty { hints.append(.init(label: primary, keys: ["↵"])) }
        if selectedFileURL != nil { hints.append(.init(label: "Context Menu", keys: ["⌘", "M"])) }
        // Clipboard: the next most useful action is one glance away, as in Wox's footer.
        if mode == .clipboard, let c = selectedClip {
            // Hovering it shows the text that was found.
            if c.kind == .image, !c.ocr.isEmpty { hints.append(.init(label: "Copy OCR Text", keys: ["⌘", "⇧", "C"], preview: String(c.ocr.trimmingCharacters(in: .whitespacesAndNewlines).prefix(800)))) }
            else { hints.append(.init(label: Settings.shared.data.clipboardPrimaryAction == .copy ? "Paste" : "Copy", keys: ["⌘", "↵"])) }
        }
        hints.append(.init(label: "Actions", keys: ["⌘", "K"]))
        footer.hints = hints
        footer.leftPill = mode != .root
        footer.leftClickable = footerPillCycles
    }

    /// The modes whose ⇥ cycles a filter the footer's left pill names: there the pill is a button that presses ⇥.
    var footerPillCycles: Bool {
        switch mode {
        case .clipboard: return true
        case .snippets: return SnippetStore.shared.snippets.contains { !$0.tags.isEmpty }
        case .ai: return aiView == .translate // ⇥ changes the language
        case .extensionCommand: return extensionView?.dropdownLabel != nil
        default: return false
        }
    }

    /// The mode chip clicked: back where Esc goes (out of an extension's pushed view, an Ask AI list, a mode), but
    /// never closing the palette: with "Esc closes it at once" on, back to root search as ⌘Esc does.
    func goBack() {
        guard mode != .root else { return }
        press(Settings.shared.data.escapeCloses ? ["⌘", "⎋"] : ["⎋"])
    }

    // MARK: Actions

    /// Actions for the selection. Index 0 runs on ↵, 1 on ⌘↵, 2 on ⇧↵.
    func actions() -> [PaletteAction] {
        var list = baseActions()
        // A screenshot: the picture itself onto the clipboard or into the app you were in, and the text read from it.
        if mode == .screenshots, let hit = selectedHit, hit.kind == .file {
            let url = URL(fileURLWithPath: hit.action)
            list.append(PaletteAction(title: "Paste Image", shortcut: "") { [unowned self] in self.putImageFile(url, paste: true) })
            list.append(PaletteAction(title: "Copy Image", shortcut: "") { [unowned self] in self.putImageFile(url, paste: false) })
            if let text = Screenshots.shared.textOf(hit.action), !text.isEmpty {
                list.append(PaletteAction(title: "Copy Text in Screenshot", shortcut: "") { [unowned self] in self.copy(text, label: "Copied the text in the screenshot") })
            }
        }
        // Any command-like result can be pinned to the empty search.
        if mode == .root, let hit = selectedHit, [.app, .setting, .command, .system, .window, .quicklink, .snippet].contains(hit.kind),
           !hit.action.hasPrefix("cmd:files:"), !hit.action.hasPrefix("cmd:ai:") {
            let isFavorite = Settings.shared.data.favorites.contains { $0.action == hit.action }
            list.append(PaletteAction(title: isFavorite ? "Remove from Favorites" : "Add to Favorites", shortcut: "⌘⇧F") { [unowned self] in
                if isFavorite { Settings.shared.data.favorites.removeAll { $0.action == hit.action } }
                else { Settings.shared.data.favorites.append(RecentItem(kind: hit.kind.rawValue, title: hit.title, subtitle: hit.subtitle, action: hit.action)) }
                HUD.show(isFavorite ? "Removed from Favorites" : "Added to Favorites")
                self.refresh()
            })
        }
        let pinnable: Set<Kind> = [.app, .setting, .command, .system, .window, .quicklink, .snippet, .file]
        if mode == .root, !query.trimmingCharacters(in: .whitespaces).isEmpty, let hit = selectedHit, pinnable.contains(hit.kind),
           !hit.action.hasPrefix("cmd:files:"), !hit.action.hasPrefix("cmd:ai:") {
            let key = query.trimmingCharacters(in: .whitespaces).lowercased()
            let pinned = Settings.shared.data.queryPins[key] == hit.action
            list.append(PaletteAction(title: pinned ? "Unpin from “\(key)”" : "Pin to “\(key)”", shortcut: "") { [unowned self] in
                Settings.shared.data.queryPins[key] = pinned ? nil : hit.action
                HUD.show(pinned ? "Unpinned" : "“\(key)” now opens \(hit.title) first")
                self.refresh()
            })
        }
        if mode == .root, let hit = selectedHit, root.catalog.contains(where: { $0.action == hit.action }) {
            let current = Settings.shared.data.aliases[hit.action] // keyed by action
            list.append(PaletteAction(title: current == nil ? "Set Alias…" : "Change Alias (\(current!))…", shortcut: "") { [unowned self] in
                self.ask("Alias for \(hit.title)") { alias in
                    let a = alias.lowercased()
                    Settings.shared.data.aliases[hit.action] = a.isEmpty ? nil : a
                    self.applyAliases()
                    HUD.show(a.isEmpty ? "Alias removed" : "Type “\(a)” for \(hit.title)")
                }
            })
            list.append(PaletteAction(title: "Set Hotkey…", shortcut: "") { [unowned self] in self.hide(); self.onOpenSettingsPage(.commands) })
            list.append(PaletteAction(title: "Reset Ranking", shortcut: "") { [unowned self] in self.resetRanking(hit) })
        }
        let isImage = (selectedClip?.kind == .image) || (selectedHit.map { $0.kind == .file && ImageText.isImage(URL(fileURLWithPath: $0.action)) } ?? false)
        if isImage {
            // Read now, on demand; a clipboard image whose text is already known has Copy OCR Text (⌘⇧C) instead.
            if selectedClip.map({ $0.kind != .image || $0.ocr.isEmpty }) ?? true {
                list.append(PaletteAction(title: "Copy OCR Text", shortcut: "") { [unowned self] in if let image = self.selectedImage { self.hide(); self.readImage(image, qr: false) } })
            }
            list.append(PaletteAction(title: "Scan QR Code", shortcut: "") { [unowned self] in if let image = self.selectedImage { self.hide(); self.readImage(image, qr: true) } })
        }
        // Image files: convert or resize, written next to the original.
        if let hit = selectedHit, hit.kind == .file, ImageText.isImage(URL(fileURLWithPath: hit.action)) {
            let url = URL(fileURLWithPath: hit.action)
            let targets = ImageConvert.Target.allCases.filter { $0.ext != url.pathExtension.lowercased() && !($0 == .jpeg && url.pathExtension.lowercased() == "jpeg") }
            for t in targets {
                list.append(PaletteAction(title: "Convert to \(t.label)", shortcut: "") { [unowned self] in self.convertImages([url], to: t, scale: 1) })
            }
            list.append(PaletteAction(title: "Resize to 50%", shortcut: "") { [unowned self] in self.convertImages([url], to: nil, scale: 0.5) })
        }
        if mode == .fonts, let hit = selectedHit {
            list.append(PaletteAction(title: "Copy CSS font-family", shortcut: "⌘⇧C") { [unowned self] in self.copy("font-family: \"\(hit.title)\";") })
            list.append(PaletteAction(title: "Open Font Book", shortcut: "") { [unowned self] in
                self.hide()
                if let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.apple.FontBook") { NSWorkspace.shared.openApplication(at: app, configuration: .init()) }
            })
        }
        if mode == .root, query.isEmpty, let hit = selectedHit, recents.contains(where: { $0.action == hit.action }) {
            list.append(PaletteAction(title: "Remove from Recents", shortcut: "") { [unowned self] in
                self.recents.removeAll { $0.action == hit.action }
                try? JSONEncoder().encode(self.recents).write(to: self.recentsFile, options: .atomic)
                self.refresh()
            })
        }
        ergonomicActions(&list) // favourites order, Copy Deeplink, Disable Command (Ergonomics.swift)
        if mode != .extensionCommand, selectedClip != nil || selectedHit?.kind == .file || quickLook.isOpen { // (the file for a clip is only written on ⌘Y)
            list.append(PaletteAction(title: quickLook.isOpen ? "Close Quick Look" : "Quick Look", shortcut: "⌘Y") { [unowned self] in self.toggleQuickLook() })
        }
        return list
    }

    /// ⌘Y: the real Quick Look panel for the selection (QuickLook.swift); only while the palette is on screen.
    func toggleQuickLook() {
        if quickLook.isOpen { quickLook.close(); return }
        guard panel.isVisible else { return }
        closeActions()
        quickLook.level = panel.level
        quickLook.open()
    }

    private func baseActions() -> [PaletteAction] {
        if let hit = selectedHit, hit.action.hasPrefix("person:"), let p = ContactsSearch.shared.people.first(where: { "person:" + $0.id == hit.action }) {
            var list: [PaletteAction] = []
            if let email = p.emails.first {
                list.append(PaletteAction(title: "Copy \(email)", shortcut: "↵") { [unowned self] in self.copy(email) })
                list.append(PaletteAction(title: "Send Email", shortcut: "⌘↵") { [unowned self] in self.hide(); if let u = URL(string: "mailto:" + email) { NSWorkspace.shared.open(u) } })
            }
            for phone in p.phones.prefix(2) {
                let digits = phone.filter { $0.isNumber || $0 == "+" }
                list.append(PaletteAction(title: "Copy \(phone)", shortcut: list.isEmpty ? "↵" : "") { [unowned self] in self.copy(phone) })
                list.append(PaletteAction(title: "Call \(phone)", shortcut: "") { [unowned self] in self.hide(); if let u = URL(string: "tel:" + digits) { NSWorkspace.shared.open(u) } })
                list.append(PaletteAction(title: "FaceTime", shortcut: "") { [unowned self] in self.hide(); if let u = URL(string: "facetime:" + digits) { NSWorkspace.shared.open(u) } })
            }
            for email in p.emails.dropFirst().prefix(2) { list.append(PaletteAction(title: "Copy \(email)", shortcut: "") { [unowned self] in self.copy(email) }) }
            list.append(PaletteAction(title: "Copy Name", shortcut: "⌘⇧C") { [unowned self] in self.copy(p.name) })
            list.append(PaletteAction(title: "Open in Contacts", shortcut: "⌘O") { [unowned self] in self.hide(); if let u = URL(string: "addressbook://\(p.id)") { NSWorkspace.shared.open(u) } })
            return list
        }
        if mode == .displays, let hit = selectedHit {
            var list: [PaletteAction] = []
            if hit.action.hasPrefix("display:") {
                list.append(PaletteAction(title: "Switch to \(hit.title)", shortcut: "↵") { [unowned self] in self.open(hit) })
            } else if hit.action.hasPrefix("displaypreset:") {
                list.append(PaletteAction(title: "Load Preset “\(hit.title)”", shortcut: "↵") { [unowned self] in self.open(hit) })
                list.append(PaletteAction(title: "Delete Preset", shortcut: "⌘D") { [unowned self] in Settings.shared.data.displayPresets[hit.title] = nil; self.refresh() })
            }
            list.append(PaletteAction(title: "Save Current Resolutions as Preset…", shortcut: "⌘S") { [unowned self] in
                let current = DisplayModes.currentPreset()
                self.ask("Preset name") { name in
                    guard !name.isEmpty else { return }
                    Settings.shared.data.displayPresets[name] = current
                    HUD.show("Saved display preset “\(name)”")
                }
            })
            return list
        }
        if mode == .uninstall, let hit = selectedHit {
            return [PaletteAction(title: hit.action == "uninstall:go" ? hit.title : "Include / Exclude", shortcut: "↵") { [unowned self] in self.open(hit) }]
        }
        if mode == .extensionCommand { return extensionView?.actions(at: results.selected) ?? [] }
        if let hit = selectedHit, hit.action.hasPrefix("menu:"), let i = Int(hit.action.dropFirst(5)), menuCommands.indices.contains(i) {
            let item = menuCommands[i]
            var list = [PaletteAction(title: "Run “\(item.title)”", shortcut: item.shortcut.isEmpty ? "↵" : "↵  (\(item.shortcut))") { [unowned self] in
                self.hide()
                if !MenuItems.press(item) { HUD.show("Couldn't run that menu item") }
            }]
            if let bundle = menuApp?.bundleIdentifier {
                let pinned = Settings.shared.data.menuPins[bundle]?.contains(item.path) == true
                let appName = menuApp?.localizedName ?? "this app"
                list.append(PaletteAction(title: pinned ? "Unpin" : "Pin to Top for \(appName)", shortcut: "⌘⇧P") { [unowned self] in
                    var pins = Settings.shared.data.menuPins[bundle] ?? []
                    if pinned { pins.removeAll { $0 == item.path } } else { pins.append(item.path) }
                    Settings.shared.data.menuPins[bundle] = pins.isEmpty ? nil : pins
                    HUD.show(pinned ? "Unpinned" : "Pinned: shows first here, and on the empty search while \(appName) is in front")
                    self.refresh()
                })
            }
            return list
        }
        if let hit = selectedHit, hit.action.hasPrefix("event:"), let e = agenda.first(where: { "event:" + $0.id == hit.action }) {
            var list: [PaletteAction] = []
            if let link = e.meeting {
                list.append(PaletteAction(title: "Join \(link.provider) Meeting", shortcut: "↵") { [unowned self] in self.hide(); NSWorkspace.shared.open(link.url) })
                list.append(PaletteAction(title: "Copy Meeting Link", shortcut: "⌘↵") { [unowned self] in self.copy(link.url.absoluteString) })
            }
            // Answering happens in Calendar: EventKit can't change your reply (CalendarActions.swift).
            if e.invitation != .none {
                list.append(PaletteAction(title: e.invitation == .pending ? "Respond to Invitation in Calendar" : "Change Your Reply in Calendar", shortcut: "⌘R") { [unowned self] in
                    self.hide(); CalendarAgenda.openInCalendar(e)
                })
            }
            list.append(PaletteAction(title: "Open in Calendar", shortcut: e.meetingURL == nil ? "↵" : "⌘O") { [unowned self] in self.hide(); CalendarAgenda.openInCalendar(e) })
            list.append(PaletteAction(title: "Copy Details", shortcut: "") { [unowned self] in
                self.copy("\(e.title)\n\(CalendarAgenda.timeLabel(e))\(e.location.isEmpty ? "" : "\n" + e.location)\(e.meetingURL.map { "\n" + $0.absoluteString } ?? "")")
            })
            return list
        }
        if mode == .windows, let hit = selectedHit, let w = SwitchWindows.window(for: hit.action) {
            // Switching and full screen leave the palette; the rest keep it open on the updated list.
            func act(_ a: SwitchWindows.Action, leave: Bool = false) -> () -> Void {
                { [unowned self] in
                    if leave { self.hide() }
                    SwitchWindows.perform(a, w) { [weak self] message in
                        if let message { HUD.show(message) }
                        if !leave { self?.loadWindows(after: a == .quit || a == .close ? 0.4 : 0.1) }
                    }
                }
            }
            return [
                PaletteAction(title: "Switch to Window", shortcut: "↵", run: act(.focus, leave: true)),
                PaletteAction(title: w.minimized ? "Unminimise" : "Minimise", shortcut: "⌘↵", run: act(w.minimized ? .unminimize : .minimize)),
                PaletteAction(title: "Toggle Fullscreen", shortcut: "⇧↵", run: act(.fullscreen, leave: true)),
                PaletteAction(title: "Close Window", shortcut: "⌘⇧W", run: act(.close)),
                PaletteAction(title: "Quit \(w.app)", shortcut: "⌘Q", run: act(.quit)),
                PaletteAction(title: "Hide \(w.app)", shortcut: "⌘H", run: act(.hide)),
                PaletteAction(title: "Copy Title", shortcut: "⌘⇧C") { [unowned self] in self.copy(w.displayTitle) },
            ]
        }
        if let hit = selectedHit, hit.action.hasPrefix("run:"), let pid = Int32(hit.action.dropFirst(4)), let app = NSRunningApplication(processIdentifier: pid) {
            return [
                PaletteAction(title: "Switch to \(hit.title)", shortcut: "↵") { [unowned self] in self.hide(); app.activate() },
                PaletteAction(title: "Quit \(hit.title)", shortcut: "⌘↵") { [unowned self] in app.terminate(); DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { self.refresh() } },
                PaletteAction(title: app.isHidden ? "Unhide" : "Hide", shortcut: "⇧↵") { [unowned self] in _ = app.isHidden ? app.unhide() : app.hide(); self.refresh() },
                PaletteAction(title: "Force Quit \(hit.title)", shortcut: "") { [unowned self] in app.forceTerminate(); DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { self.refresh() } },
            ]
        }
        if mode == .scriptOutput {
            let text = scriptOutputText
            return [PaletteAction(title: "Copy Output", shortcut: "↵") { [unowned self] in self.copy(text) }]
        }
        if mode == .ai { return aiActions() } // the chat, the chat list, the model picker, the translator (PaletteAI.swift)
        if mode == .clipboard || selectedHit?.kind == .clipboard {
            guard let c = selectedClip else { return [] }
            // "Paste to Claude": the app you were in is still frontmost (the palette doesn't activate).
            let target = NSWorkspace.shared.frontmostApplication.flatMap { $0.bundleIdentifier == Bundle.main.bundleIdentifier ? nil : $0.localizedName }
            var list = [
                PaletteAction(title: target.map { "Paste to \($0)" } ?? "Paste", shortcut: "↵") { [unowned self] in self.pasteClip(c, plain: false) },
                PaletteAction(title: "Copy to Clipboard", shortcut: "⌘↵") { [unowned self] in ClipboardHistory.shared.copy(c); self.hide(); HUD.show("Copied to clipboard") },
                PaletteAction(title: c.kind == .image ? "Paste Text in Image" : "Paste as Plain Text", shortcut: "⇧↵") { [unowned self] in self.pasteClip(c, plain: true) },
            ]
            arrangeClipActions(&list, c)
            let text = c.text.trimmingCharacters(in: .whitespacesAndNewlines)
            if c.kind == .link, let url = URL(string: text) {
                list.append(PaletteAction(title: "Open Link", shortcut: "⌘O") { [unowned self] in self.hide(); NSWorkspace.shared.open(url) })
                if ["http", "https"].contains(url.scheme?.lowercased() ?? "") {
                    list.append(PaletteAction(title: "Save as Quicklink", shortcut: "") { [unowned self] in
                        self.saveQuicklinkFlow(url: text, suggestedName: c.title.isEmpty ? BrowserTab.hostName(text) : c.title)
                    })
                }
            }
            if c.kind == .file {
                let urls = text.split(separator: "\n").map { URL(fileURLWithPath: String($0)) }
                list.append(PaletteAction(title: "Open", shortcut: "⌘O") { [unowned self] in self.hide(); urls.forEach { NSWorkspace.shared.open($0) } })
                list.append(PaletteAction(title: "Show in Finder", shortcut: "⌘⇧O") { [unowned self] in self.hide(); NSWorkspace.shared.activateFileViewerSelecting(urls) })
            }
            if c.kind == .text || c.kind == .link || c.kind == .color {
                list.append(PaletteAction(title: "Edit…", shortcut: "⌘E") { [unowned self] in
                    self.hide()
                    ClipEditor.shared.edit(c) {}
                })
            }
            if c.kind == .image, !c.ocr.isEmpty {
                list.append(PaletteAction(title: "Copy OCR Text", shortcut: "⌘⇧C") { [unowned self] in self.copy(c.ocr, label: "Copied the text in the image") })
            }
            let stacked = pasteStack.contains(c.id)
            list.append(PaletteAction(title: stacked ? "Remove from Paste Stack" : "Add to Paste Stack", shortcut: "⌘⇧↵") { [unowned self] in
                if stacked { self.pasteStack.removeAll { $0 == c.id } } else { self.pasteStack.append(c.id) }
                self.showStatus(self.pasteStack.isEmpty ? "Paste stack empty" : "Paste stack: \(self.pasteStack.count) item\(self.pasteStack.count == 1 ? "" : "s") · ⌥↵ pastes them", .success)
                self.results.setRows(self.clipRows(), keepingSelection: self.results.selected)
            })
            if !pasteStack.isEmpty {
                list.append(PaletteAction(title: "Paste Stack (\(pasteStack.count))", shortcut: "⌥↵") { [unowned self] in self.pasteStackNow() })
                list.append(PaletteAction(title: "Clear Paste Stack", shortcut: "") { [unowned self] in
                    self.pasteStack = []
                    self.results.setRows(self.clipRows(), keepingSelection: self.results.selected)
                })
            }
            list.append(PaletteAction(title: c.title.isEmpty ? "Rename…" : "Rename (\(c.title))…", shortcut: "⌘R") { [unowned self] in
                self.ask("Name for this item") { name in
                    ClipboardHistory.shared.rename(c.id, name)
                    self.enter(.clipboard)
                }
            })
            list += [
                PaletteAction(title: "Save as Snippet", shortcut: "⌘S") { [unowned self] in
                    SnippetStore.shared.add(name: String(self.clipTitle(c).prefix(40)), text: c.text); HUD.show("Saved as snippet")
                },
                PaletteAction(title: c.pinned ? "Unpin" : "Pin", shortcut: "⌘P") { [unowned self] in ClipboardHistory.shared.setPinned(c.id, !c.pinned); self.refresh() },
                PaletteAction(title: "Filter by Type", shortcut: "⌘T") { [unowned self] in self.cycleClipFilter(1) },
                PaletteAction(title: "Delete", shortcut: "⌘D") { [unowned self] in ClipboardHistory.shared.delete(c.id); self.refresh() },
                PaletteAction(title: "Delete All Unpinned", shortcut: "⌃⇧X") { [unowned self] in ClipboardHistory.shared.clearUnpinned(); self.refresh() },
            ]
            return list
        }
        guard let hit = selectedHit else { return [] }
        switch hit.kind {
        case .app, .file:
            let url = URL(fileURLWithPath: hit.action)
            var list = [
                PaletteAction(title: "Open", shortcut: "↵") { [unowned self] in self.open(hit) },
                PaletteAction(title: "Show in Finder", shortcut: "⌘↵") { [unowned self] in NSWorkspace.shared.activateFileViewerSelecting([url]); self.hide() },
                PaletteAction(title: "Copy Path", shortcut: "⇧↵") { [unowned self] in self.copy(hit.action) },
                PaletteAction(title: "Copy Name", shortcut: "⌘⇧C") { [unowned self] in self.copy(url.deletingPathExtension().lastPathComponent) },
                PaletteAction(title: "Show Info in Finder", shortcut: "⌘I") { [unowned self] in
                    self.hide()
                    _ = SystemCommands.appleScript("tell application \"Finder\"\nactivate\nopen information window of (POSIX file \"\(hit.action)\" as alias)\nend tell")
                },
            ]
            if hit.kind == .app {
                list.append(PaletteAction(title: "Show Package Contents", shortcut: "⌥⌘I") { [unowned self] in
                    self.hide(); NSWorkspace.shared.activateFileViewerSelecting([url.appendingPathComponent("Contents")])
                })
                let running = Self.bundleID(hit.action).map { NSRunningApplication.runningApplications(withBundleIdentifier: $0) } ?? []
                if !running.isEmpty {
                    list.append(PaletteAction(title: "Quit \(hit.title)", shortcut: "⌘Q") { [unowned self] in running.forEach { $0.terminate() }; HUD.show("Quitting \(hit.title)"); self.refreshSoon() })
                    list.append(PaletteAction(title: "Hide \(hit.title)", shortcut: "⌘H") { running.forEach { $0.hide() } })
                    list.append(PaletteAction(title: "Force Quit \(hit.title)", shortcut: "⌥⌘Q") { [unowned self] in running.forEach { $0.forceTerminate() }; self.refreshSoon() })
                }
                if let id = Self.bundleID(hit.action), !id.isEmpty {
                    let on = Settings.shared.data.autoQuit[id] != nil
                    list.append(PaletteAction(title: on ? "Stop Auto Quit" : "Auto Quit After 30 Minutes Unused", shortcut: "") {
                        Settings.shared.data.autoQuit[id] = on ? nil : 30
                        HUD.show(on ? "Auto Quit off for \(hit.title)" : "\(hit.title) quits after 30 minutes unused (Settings → General)")
                    })
                }
                if Uninstaller.canUninstall(hit.action) {
                    list.append(PaletteAction(title: "Uninstall \(hit.title)…", shortcut: "") { [unowned self] in self.startUninstall(hit) })
                }
                list.append(PaletteAction(title: "Hide from Search", shortcut: "⌘⇧D") { [unowned self] in
                    Settings.shared.data.hiddenApps.append(hit.action)
                    HUD.show("\(hit.title) hidden from search (Settings → General to undo)")
                    self.reloadIndexes()
                })
                list.append(PaletteAction(title: "Reindex Apps", shortcut: "") { [unowned self] in
                    self.reloadIndexes(); HUD.show("Reindexed \(self.loaded["apps"] ?? 0) apps")
                })
            }
            return list
        case .calc, .convert, .glance:
            let value = hit.action.hasPrefix("copy:") ? String(hit.action.dropFirst(5)) : hit.title
            var list = [
                PaletteAction(title: "Copy \(value)", shortcut: "↵") { [unowned self] in self.copy(value) },
                PaletteAction(title: "Paste \(value)", shortcut: "⌘↵") { [unowned self] in self.paste(value) },
            ]
            // "2*(3+4) = 14", "100 usd = 136.11 CAD": the question and its answer, for a note or a chat.
            let question = query.trimmingCharacters(in: .whitespaces)
            if mode == .root, !question.isEmpty {
                list.append(PaletteAction(title: "Copy Question and Answer", shortcut: "⌘⇧C") { [unowned self] in
                    if hit.kind != .glance || hit.detail?.hasPrefix("card\u{1f}") == true { self.rememberCalculation(expression: question, result: hit.title) }
                    self.copy(Self.questionAndAnswer(question, value))
                })
            }
            return list
        case .emoji:
            return emojiActions(hit)
        case .logo:
            let slug = String(hit.action.dropFirst(5))
            return [
                PaletteAction(title: "Copy SVG", shortcut: "↵") { [unowned self] in if let svg = Providers.logoSVG(slug) { self.copy(svg, label: "SVG copied") } },
                PaletteAction(title: "Copy PNG (512 px)", shortcut: "⌘↵") { [unowned self] in self.copyLogoPNG(slug) },
                PaletteAction(title: "Paste SVG", shortcut: "⇧↵") { [unowned self] in if let svg = Providers.logoSVG(slug) { self.paste(svg) } },
                PaletteAction(title: "Copy Brand Colour #\(logoMeta[slug]?.hex ?? "")", shortcut: "") { [unowned self] in self.copy("#" + (self.logoMeta[slug]?.hex ?? "")) },
            ]
        case .setting, .url, .web, .bang, .quicklink:
            var list = [
                PaletteAction(title: hit.kind == .setting ? "Open" : "Open in Browser", shortcut: "↵") { [unowned self] in self.open(hit) },
                PaletteAction(title: "Copy URL", shortcut: "⌘↵") { [unowned self] in
                    let link = Settings.shared.data.quicklinks.first { hit.action.dropFirst(10).hasPrefix($0.id.uuidString) }
                    self.copy(hit.action.hasPrefix("quicklink:") ? (link?.target()?.absoluteString ?? "") : hit.action)
                },
            ]
            // A typed address becomes a quicklink in two prompts (name, keyword).
            if hit.kind == .url, mode == .root, let scheme = URL(string: hit.action)?.scheme?.lowercased(), ["http", "https"].contains(scheme) {
                list.append(PaletteAction(title: "Save as Quicklink", shortcut: "⌘S") { [unowned self] in
                    self.saveQuicklinkFlow(url: hit.action, suggestedName: BrowserTab.hostName(hit.action))
                })
            }
            return list
        case .snippet:
            guard let s = snippet(for: hit) else { return [] }
            let store = SnippetStore.shared
            return [
                PaletteAction(title: "Paste Snippet", shortcut: "↵") { [unowned self] in self.insertSnippet(s) },
                PaletteAction(title: "Copy Snippet", shortcut: "⌘↵") { [unowned self] in self.insertSnippet(s, copyOnly: true) },
                PaletteAction(title: s.pinned ? "Unpin Snippet" : "Pin Snippet", shortcut: "⌘P") { [unowned self] in
                    if let i = store.snippets.firstIndex(where: { $0.id == s.id }) { store.snippets[i].pinned.toggle() }
                    self.refresh()
                },
                PaletteAction(title: "Edit Snippet…", shortcut: "⌘E") { [unowned self] in
                    store.editRequest = s.id
                    self.hide()
                    self.onOpenSettingsPage(.snippets)
                },
                PaletteAction(title: "Duplicate Snippet", shortcut: "⌘D") { [unowned self] in
                    store.snippets.append(Snippet(name: s.name + " copy", keyword: "", text: s.text, tags: s.tags))
                    self.refresh()
                },
                PaletteAction(title: "Create Snippet…", shortcut: "⌘N") { [unowned self] in self.createSnippet() },
                PaletteAction(title: "Delete Snippet…", shortcut: "⌃X") { [unowned self] in
                    self.ask("Delete “\(s.name)”?", options: ["Delete Snippet", "Cancel"]) { choice in
                        let delete = choice == "Delete Snippet"
                        if delete { store.snippets.removeAll { $0.id == s.id } }
                        self.enter(.snippets)
                        if delete { self.showStatus("Deleted “\(s.name)”", .success) }
                    }
                },
            ]
        case .command, .window, .clipboard, .system:
            if hit.action.hasPrefix("ext:") {
                return [PaletteAction(title: "Run", shortcut: "↵") { [unowned self] in self.open(hit) },
                        PaletteAction(title: "Configure Extension", shortcut: "⌘↵") { [unowned self] in self.openExtension(hit.action, configure: true) }]
                    + ExtensionMenuBar.paletteActions(for: hit.action)
            }
            if hit.action == "calendar:create" { return [PaletteAction(title: "Add to Calendar…", shortcut: "↵") { [unowned self] in self.open(hit) }] }
            if hit.action.hasPrefix("cmd:availability:") { return [PaletteAction(title: "Copy Availability", shortcut: "↵") { [unowned self] in self.open(hit) }] }
            return [PaletteAction(title: "Run", shortcut: "↵") { [unowned self] in self.open(hit) }]
        }
    }

    /// What Copy Question and Answer copies: "2*(3+4) = 14".
    static func questionAndAnswer(_ question: String, _ answer: String) -> String { "\(question) = \(answer)" }

    /// The value an answer row copies (its "copy:" action, or its title), for the self-test.
    func answerValueForTest() -> String? {
        guard let hit = hits.first, [.calc, .convert, .glance].contains(hit.kind) else { return nil }
        return hit.action.hasPrefix("copy:") ? String(hit.action.dropFirst(5)) : hit.title
    }

    func runAction(_ index: Int) {
        let list = actions()
        guard list.indices.contains(index) else { return }
        ranSinceEnter = true
        if mode == .root { rememberQuery(query) }
        if mode == .root, let hit = selectedHit, hit.kind == .calc || hit.kind == .convert || hit.detail?.hasPrefix("card\u{1f}") == true {
            rememberCalculation(expression: query.trimmingCharacters(in: .whitespaces), result: hit.title)
        }
        list[index].run()
    }

    /// Forgets how often and for which searches a result was picked (and drops it from recents).
    private func resetRanking(_ hit: Hit) {
        let action = Substring(hit.action)
        let kept = root.frecency.split(separator: "\n").filter { line in
            let f = line.split(separator: "\t", omittingEmptySubsequences: false)
            return f.first != action && !(f.first == "q" && f.count == 4 && f[2] == action)
        }
        try? kept.joined(separator: "\n").write(to: frecencyFile, atomically: true, encoding: .utf8)
        recents.removeAll { $0.action == hit.action }
        try? JSONEncoder().encode(recents).write(to: recentsFile, options: .atomic)
        reloadIndexes() // the core only merges imported history, so rebuild from the filtered file
        HUD.show("Ranking reset for \(hit.title)")
    }

    /// OCR (copies the text) or QR decoding (copies the payload; a link opens the palette on it, never by itself).
    func readImage(_ image: CGImage, qr: Bool) {
        ImageText.analyze(image) { [weak self] r in
            guard let self else { return }
            let pb = NSPasteboard.general
            if qr {
                guard let code = r.codes.first else { HUD.show(r.text.isEmpty ? "No QR code found" : "No QR code found (there's text: try Copy Text)"); return }
                pb.clearContents()
                pb.setString(code, forType: .string)
                if let url = URL(string: code), let scheme = url.scheme, ["http", "https"].contains(scheme.lowercased()) {
                    self.show(mode: .root, query: code) // "Open …" is the first row; ↵ opens it
                }
                HUD.show(r.codes.count > 1 ? "\(r.codes.count) codes found, the first is copied" : "QR code copied: \(code.prefix(60))")
            } else {
                guard !r.text.isEmpty else { HUD.show(r.codes.isEmpty ? "No text found" : "No text, but there's a QR code: try Scan QR Code"); return }
                pb.clearContents()
                pb.setString(r.text, forType: .string)
                let lines = r.text.split(separator: "\n").count
                HUD.show("Copied \(lines) line\(lines == 1 ? "" : "s") of text")
            }
        }
    }

    /// The image behind the selection: an image clip, or an image file result.
    private var selectedImage: CGImage? {
        if let c = selectedClip, c.kind == .image { return ClipboardHistory.shared.image(c.id).flatMap(ImageText.cgImage) }
        if let hit = selectedHit, hit.kind == .file, ImageText.isImage(URL(fileURLWithPath: hit.action)) { return ImageText.cgImage(file: URL(fileURLWithPath: hit.action)) }
        return nil
    }

    private static var bundleIDs: [String: String] = [:]
    /// Bundle id for an app path, cached (reading Info.plist on every selection change shows up in typing latency).
    static func bundleID(_ path: String) -> String? {
        if let id = bundleIDs[path] { return id }
        let id = Bundle(url: URL(fileURLWithPath: path))?.bundleIdentifier
        bundleIDs[path] = id ?? ""
        return id
    }

    /// Each style of a family, set in that style.
    static func fontSample(_ family: String) -> NSAttributedString {
        let out = NSMutableAttributedString()
        out.append(NSAttributedString(string: family + "\n\n", attributes: [.font: NSFont(name: family, size: 26) ?? NSFontManager.shared.font(withFamily: family, traits: [], weight: 5, size: 26) ?? .systemFont(ofSize: 26), .foregroundColor: NSColor.labelColor]))
        for member in (NSFontManager.shared.availableMembers(ofFontFamily: family) ?? []).prefix(10) {
            guard let name = member.first as? String, let style = member[1] as? String, let font = NSFont(name: name, size: 15) else { continue }
            out.append(NSAttributedString(string: style + "\n", attributes: [.font: NSFont.systemFont(ofSize: 11, weight: .medium), .foregroundColor: NSColor.secondaryLabelColor]))
            out.append(NSAttributedString(string: "The quick brown fox jumps over the lazy dog 0123456789\n\n", attributes: [.font: font, .foregroundColor: NSColor.labelColor]))
        }
        return out
    }

    /// Converts in the background; progress and the result show as a HUD.
    private func convertImages(_ urls: [URL], to target: ImageConvert.Target?, scale: Double) {
        // Raycast style: the palette stays, the footer pill says what's happening, then the result.
        showStatus("Converting \(urls.count) image\(urls.count == 1 ? "" : "s")…", .progress)
        DispatchQueue.global(qos: .userInitiated).async {
            let written = ImageConvert.convert(urls, to: target, scale: scale)
            DispatchQueue.main.async { [weak self] in
                if written.isEmpty { self?.showStatus("Couldn't convert that image", .failure) }
                else { self?.showStatus("Saved \(written.map(\.lastPathComponent).joined(separator: ", "))", .success) }
            }
        }
    }

    private var statusClear: DispatchWorkItem?
    /// Progress and results in the footer's left pill while the palette is open; a HUD otherwise.
    func showStatus(_ text: String, _ kind: FooterView.StatusKind) {
        statusClear?.cancel()
        guard panel.isVisible else { if kind != .progress { HUD.show(text) }; return }
        footer.status = (text, kind)
        guard kind != .progress else { return }
        let work = DispatchWorkItem { [weak self] in self?.footer.status = nil }
        statusClear = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 3, execute: work)
    }

    /// Lists the app and its leftovers (sizes measured in the background), all checked.
    private func startUninstall(_ hit: Hit) {
        uninstallName = hit.title
        uninstallItems = Uninstaller.items(for: hit.action)
        enter(.uninstall)
        modeChip.stringValue = "Uninstall \(hit.title)"
        layoutContent()
        let urls = uninstallItems.map(\.url)
        DispatchQueue.global(qos: .userInitiated).async {
            let sizes = urls.map { max(1, Uninstaller.size(of: $0)) }
            DispatchQueue.main.async { [weak self] in
                guard let self, self.uninstallItems.map(\.url) == urls else { return }
                for i in sizes.indices { self.uninstallItems[i].size = sizes[i] }
                if self.mode == .uninstall { self.refresh() }
            }
        }
    }

    func fetchAIEmoji(_ q: String) {
        Task { @MainActor [weak self] in
            let answer = (try? await AIChat.quick("List up to 8 emoji that best express: \(q). Reply with only the emoji characters separated by spaces.")) ?? ""
            let parts: [String] = answer.split(whereSeparator: { $0 == " " || $0 == "," || $0 == "\n" }).map { String($0) }
            let picks = parts.filter(Self.isEmoji)
            guard let self else { return }
            self.aiEmoji[q.lowercased()] = Array(picks.prefix(8))
            if picks.isEmpty, !Settings.isTestRun { HUD.show("No emoji suggestions") }
            if self.mode == .emoji { self.refresh() }
        }
    }

    private static func isEmoji(_ s: String) -> Bool {
        s.unicodeScalars.contains { u in u.properties.isEmojiPresentation || (u.properties.isEmoji && u.value > 0x238C) }
    }

    func aiEmojiForTests(_ q: String) -> [String] { aiEmoji[q.lowercased()] ?? [] }

    private var logoRedraw: DispatchWorkItem?
    /// Logos finish rendering in bursts: redraw the list once per burst, not per logo.
    private func logoRendered() {
        guard logoRedraw == nil else { return }
        let work = DispatchWorkItem { [weak self] in self?.logoRedraw = nil; if self?.mode == .logos { self?.grid.needsDisplay = true } }
        logoRedraw = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.03, execute: work)
    }

    // MARK: Emoji extras (ROADMAP 5.19; the pure part is EmojiExtras.swift)

    /// An emoji as a result, keyed (as recents, pins, keywords and tones are) by the emoji without a tone.
    private func emojiHit(_ e: String) -> Hit { Hit(kind: .emoji, title: e, subtitle: emojiNames[e] ?? "", action: "emoji:" + e) }

    /// The emoji grid's actions (and emoji rows' in root search): pasted and copied in its skin tone.
    private func emojiActions(_ hit: Hit) -> [PaletteAction] {
        let s = Settings.shared.data
        let raw = hit.title, emoji = EmojiTones.forEmoji(s, raw)
        var list = [
            PaletteAction(title: "Paste \(emoji)", shortcut: "↵") { [unowned self] in self.rememberEmoji(raw); self.paste(emoji) },
            PaletteAction(title: "Copy \(emoji)", shortcut: "⌘↵") { [unowned self] in self.rememberEmoji(raw); self.copy(emoji) },
            PaletteAction(title: "Paste and Keep Open", shortcut: "⇧↵") { [unowned self] in self.pasteEmojiKeepingOpen(raw, emoji) },
        ]
        if EmojiTones.takes(raw) { list.append(PaletteAction(title: "Skin Tone…", shortcut: "⌘T") { [unowned self] in self.askSkinTone(raw) }) }
        let pinned = s.emojiPins.contains(raw)
        list.append(PaletteAction(title: pinned ? "Unpin Emoji" : "Pin Emoji", shortcut: "⌘⇧P") { [unowned self] in
            let (m, q, index) = (self.mode, self.query, self.results.selected)
            if pinned { Settings.shared.data.emojiPins.removeAll { $0 == raw } } else { Settings.shared.data.emojiPins.append(raw) }
            self.returnToEmoji(mode: m, query: q, raw: raw, index: index)
            self.showStatus(pinned ? "Unpinned \(emoji)" : "Pinned \(emoji) to the top of the grid", .success)
        })
        let words = s.emojiKeywords[raw] ?? ""
        list.append(PaletteAction(title: words.isEmpty ? "Add Keywords…" : "Edit Keywords (\(words))…", shortcut: "") { [unowned self] in self.askEmojiKeywords(raw) })
        let points = EmojiTones.codePoints(emoji)
        list.append(PaletteAction(title: "Copy Code Point", shortcut: "⌘⇧C") { [unowned self] in self.copy(points, label: "Copied \(points)") })
        return list
    }

    /// Pastes into the app you were in, then brings the palette back as it was (the same search, the same
    /// tile), to paste another.
    private func pasteEmojiKeepingOpen(_ raw: String, _ emoji: String) {
        let (m, q, index) = (mode, query, results.selected)
        rememberEmoji(raw)
        paste(emoji)
        // Let the app take the ⌘V before the palette is in front again.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { [weak self] in
            self?.show(mode: m == .emoji ? .emoji : .root)
            self?.returnToEmoji(mode: m, query: q, raw: raw, index: index)
        }
    }

    /// Back in `mode` with `query` typed and the emoji selected again: its tile nearest to where it was
    /// (using it may have added it to Recently Used, a line up; pinning adds it to the top).
    private func returnToEmoji(mode m: Mode, query q: String, raw: String, index: Int) {
        let target: Mode = m == .emoji ? .emoji : .root
        if mode != target { enter(target) }
        field.stringValue = q
        refresh()
        field.currentEditor()?.moveToEndOfDocument(nil)
        let action = "emoji:" + raw
        let near = (max(0, index - 1)...max(0, index + 1)).first { hits.indices.contains($0) && hits[$0].action == action }
        guard let at = near ?? hits.lastIndex(where: { $0.action == action }) else { return }
        if mode == .emoji { emojiGrid.selected = at } else { results.selected = at }
    }

    /// This one emoji's tone, picked from rows in the field (each drawn in its tone); Default follows Settings.
    private func askSkinTone(_ raw: String) {
        let (m, q, index) = (mode, query, results.selected)
        let s = Settings.shared.data
        let usual = s.emojiSkinTone.isEmpty ? "none" : EmojiTones.label(s.emojiSkinTone).lowercased()
        let options: [(text: String, tone: String?, glyph: String)] = [("Default (\(usual), from Settings)", nil, EmojiTones.apply(raw, s.emojiSkinTone)), ("None", "none", raw)]
            + EmojiTones.all.map { ($0.label, $0.id, EmojiTones.apply(raw, $0.id)) }
        let current = options.first { $0.tone == s.emojiSkinTones[raw] }?.text ?? options[0].text
        ask("Skin tone for \(raw)", initial: current, options: options.map(\.text), glyphs: options.map(\.glyph)) { [weak self] text in
            if let picked = options.first(where: { $0.text == text }) { Settings.shared.data.emojiSkinTones[raw] = picked.tone }
            self?.returnToEmoji(mode: m, query: q, raw: raw, index: index)
        }
    }

    /// Your own search words for one emoji, typed in the field; empty removes them.
    private func askEmojiKeywords(_ raw: String) {
        let (m, q, index) = (mode, query, results.selected)
        ask("Keywords for \(raw)", initial: Settings.shared.data.emojiKeywords[raw] ?? "") { [weak self] text in
            let words = EmojiTones.normalizedKeywords(text)
            Settings.shared.data.emojiKeywords[raw] = words.isEmpty ? nil : words
            self?.returnToEmoji(mode: m, query: q, raw: raw, index: index)
            self?.showStatus(words.isEmpty ? "Keywords removed from \(raw)" : "“\(words.split(separator: " ")[0])” now finds \(raw)", .success)
        }
    }

    // MARK: Screenshots (ROADMAP 5.24; the folders, filters and OCR are in Screens.swift)

    /// The grid of thumbnails, 4 a line with the name and date under each. `keepingSelection`: the scan
    /// or the text read since landed; the selection and scroll stay, and nothing is laid out again
    /// unless what's shown changed.
    private func refreshScreenshots(keepingSelection: Bool) {
        let s = Screenshots.shared
        let shots = s.search(query)
        if keepingSelection, shots.map(\.url.path) == hits.map(\.action) { updateFooter(); return }
        let kept = keepingSelection ? selectedHit?.action : nil
        hits = shots.map { Hit(kind: .file, title: $0.name, subtitle: $0.label, action: $0.url.path) }
        let rows = hits.map { Row(title: $0.title, subtitle: $0.subtitle) }
        let folder = (s.currentFolders.first?.path ?? Screenshots.systemFolder.path).replacingOccurrences(of: NSHomeDirectory(), with: "~")
        let pending = s.pending
        let empty: (String, String)? = !s.scanned ? nil
            : s.shots.isEmpty ? ("No screenshots in \(folder)", "Add the folders other capture apps save to in Settings → General → Screenshots")
            : ("No screenshots match", pending > 0 ? "Reading text in \(pending) more…" : "name: text: date: look in one place — date:today, date:2026-10, text:\"total due\"")
        tiles.set(hits.map { GridTile(title: $0.title, subtitle: $0.subtitle, style: Self.shotTiles, pictureRadius: 5) }, empty: empty)
        let space = Icons.displaySpace()
        tiles.image = { [unowned self] i, side in
            guard self.hits.indices.contains(i) else { return nil }
            let path = self.hits[i].action
            // At the pixels the tile covers, in steps of 32 so a resize reuses them.
            let px = Int(ceil(side * self.panel.backingScaleFactor / 32) * 32)
            return self.shotThumbs.image("\(path)@\(px)") { TileImageCache.thumbnail(URL(fileURLWithPath: path), pixels: px, space: space) }
        }
        tiles.template = { _ in false }
        guard keepingSelection else { results.rows = rows; return } // refresh() selects the first and syncs
        results.setRows(rows, keepingSelection: kept.flatMap { k in hits.firstIndex { $0.action == k } } ?? 0)
        selectionChanged()
    }

    /// The footer pill in Screenshots: the reading progress, else the count and whether the selected
    /// one has text (the list's preview pane said so; the grid has none).
    private func screenshotFooter() -> String {
        let s = Screenshots.shared
        let pending = s.pending
        if pending > 0 { return "Reading text in \(pending) screenshot\(pending == 1 ? "" : "s")…" }
        let count = hits.count == s.shots.count ? "\(s.shots.count) screenshot\(s.shots.count == 1 ? "" : "s")" : "\(hits.count) of \(s.shots.count) screenshots"
        guard let hit = selectedHit, hit.kind == .file, let text = s.textOf(hit.action) else { return count }
        let lines = text.split(separator: "\n").count
        return lines == 0 ? "\(count) · no text in this one" : "\(count) · \(lines) line\(lines == 1 ? "" : "s") of text (⌘K copies it)"
    }

    private var gridRedrawQueued = false
    /// Thumbnails land in bursts: redraw the grid once a frame, not once a picture.
    private func gridPictureLanded() {
        guard !gridRedrawQueued else { return }
        gridRedrawQueued = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.016) { [weak self] in
            guard let self else { return }
            self.gridRedrawQueued = false
            if !self.grid.isHidden { self.grid.needsDisplay = true }
        }
    }

    /// A picture file onto the clipboard as an image (PNG and TIFF, read and converted off the main thread),
    /// then pasted into the app you were in, or only copied. It's a file already, so it stays out of the history.
    private func putImageFile(_ url: URL, paste: Bool) {
        hide()
        DispatchQueue.global(qos: .userInitiated).async {
            let png = Screenshots.png(url)
            let tiff = png.flatMap { NSBitmapImageRep(data: $0)?.tiffRepresentation }
            DispatchQueue.main.async { [weak self] in
                guard let png else { HUD.show("Couldn't read \(url.lastPathComponent)"); return }
                ClipboardHistory.shared.ignoreUntil = Date().addingTimeInterval(1)
                let pb = NSPasteboard.general
                pb.clearContents()
                pb.setData(png, forType: .png)
                if let tiff { pb.setData(tiff, forType: .tiff) }
                if paste { self?.pasteOrExplain() } else { HUD.show("Image copied") }
            }
        }
    }

    /// Paste Latest Screenshot (cmd:paste-screenshot): the newest picture in the screenshot folders,
    /// pasted as an image into the app you were in. The folders are read off the main thread.
    private func pasteLatestScreenshot() {
        let folders = Screenshots.shared.currentFolders, filtered = !Settings.isTestRun
        hide()
        DispatchQueue.global(qos: .userInitiated).async {
            let latest = Screenshots.scan(folders, filterFirst: filtered).first
            DispatchQueue.main.async { [weak self] in
                guard let latest else {
                    HUD.show("No screenshots in \((folders.first?.path ?? "").replacingOccurrences(of: NSHomeDirectory(), with: "~"))")
                    return
                }
                self?.putImageFile(latest.url, paste: true)
            }
        }
    }

    /// Emoji whose name has a word starting with what you typed come first ("point" → the pointing hands,
    /// not "down-pointing triangle"), then Unicode's order (smileys and people before symbols), as Raycast does.
    private func rankEmoji(_ found: [Hit]) -> [Hit] {
        let words = query.lowercased().split(separator: " ").map(String.init)
        guard let first = words.first else { return found }
        if emojiRank.isEmpty { for (i, h) in emojiAll.enumerated() { emojiRank[h.title] = i } }
        func tier(_ h: Hit) -> Int {
            let nameWords = h.subtitle.lowercased().split(separator: " ")
            if nameWords.contains(where: { $0 == first }) { return 0 }        // the whole word
            if nameWords.contains(where: { $0.hasPrefix(first) }) { return 1 } // a word starting with it
            return 2                                                         // inside a word ("down-pointing") or a keyword
        }
        // Keys computed once per emoji, not per comparison (splitting names inside the sort cost ~20 ms).
        let keyed = found.enumerated().map { (tier: tier($0.element), rank: emojiRank[$0.element.title] ?? Int.max, offset: $0.offset, hit: $0.element) }
        return keyed.sorted { ($0.tier, $0.rank, $0.offset) < ($1.tier, $1.rank, $1.offset) }.map(\.hit)
    }
    private var emojiRank: [String: Int] = [:]

    private func refreshSoon() { DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { [weak self] in if self?.panel.isVisible == true { self?.refresh() } } }

    /// Asks for one line of text in the search field itself (no modal window). `initial` is prefilled
    /// and selected (typing replaces it); with `options` the rows are the choices, `initial` preselected.
    func ask(_ title: String, initial: String = "", options: [String] = [], details: [String: String] = [:], icons: [String: NSImage] = [:],
             glyphs: [String] = [], submit: @escaping (String) -> Void) {
        pendingPrompt = (title, submit)
        promptOptions = options
        promptDetails = details
        promptIcons = icons
        promptGlyphs = glyphs
        enter(.prompt)
        modeChip.stringValue = title
        layoutContent()
        if !options.isEmpty {
            results.selected = options.firstIndex(of: initial) ?? 0
        } else if !initial.isEmpty {
            field.stringValue = initial
            refresh()
            field.currentEditor()?.selectAll(nil)
        }
    }

    // MARK: Snippets

    /// Pastes (or copies) a snippet: first asks for its {argument}s in the field, one at a time, reads
    /// {selection} only if it's used, and leaves the caret at {cursor}. `suffix` and `restoreClipboard`
    /// come from a typed keyword (its kept delimiter; the clipboard goes back as it was). `deliver`: tests.
    func insertSnippet(_ s: Snippet, copyOnly: Bool = false, suffix: String = "", restoreClipboard: Bool = false, deliver: ((Placeholders.Result) -> Void)? = nil) {
        let args = s.arguments
        if !args.isEmpty, !panel.isVisible, deliver == nil { show(mode: .root) }
        collectArguments(args[...], values: [:]) { [weak self] values in
            guard let self else { return }
            let finish = { (selection: String) in
                let r = s.expanded(.live(selection: selection, arguments: values))
                if let deliver { deliver(r); return }
                if copyOnly { self.copy(r.text); return }
                self.hide()
                let back = r.cursor == nil ? 0 : r.afterCursor + suffix.count
                if !SnippetPaste.paste(r.text + suffix, caretBack: back, restoreClipboard: restoreClipboard) {
                    HUD.show("Copied. Allow BetterPalette in Accessibility to paste directly")
                }
            }
            if s.usesSelection, deliver == nil { Selection.text { finish($0 ?? "") } } else { finish("") }
        }
    }

    func collectArguments(_ args: ArraySlice<Placeholders.Argument>, values: [String: String], done: @escaping ([String: String]) -> Void) {
        guard let a = args.first else { done(values); return }
        ask(a.name.capitalizedFirst, initial: a.defaultValue, options: a.options) { [weak self] value in
            var values = values
            values[a.key] = value
            self?.collectArguments(args.dropFirst(), values: values, done: done)
        }
    }

    /// Create Snippet: the text is what's typed in Search Snippets, or else the clipboard; then a name and a keyword.
    private func createSnippet() {
        let typed = mode == .snippets ? query.trimmingCharacters(in: .whitespaces) : ""
        let text = typed.isEmpty ? NSPasteboard.general.string(forType: .string) ?? "" : typed
        guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { showStatus("Type the snippet's text in Search Snippets, or copy it first", .failure); return }
        let firstLine = text.split(separator: "\n").first.map { String($0.prefix(40)) } ?? "New Snippet"
        ask("Snippet name", initial: firstLine) { [weak self] name in
            self?.ask("Keyword (optional, e.g. ;sig)") { keyword in
                SnippetStore.shared.add(name: name.isEmpty ? firstLine : name, text: text, keyword: keyword)
                self?.enter(.snippets)
                self?.showStatus("Saved “\(name.isEmpty ? firstLine : name)”", .success)
            }
        }
    }

    /// Keys for the "Keyboard Shortcuts" sheet (keep in sync with handleKey and README).
    static let shortcutSheet: [(String, String)] = [
        ("↵", "Run the main action"), ("⌘↵", "Second action"), ("⇧↵", "Third action"), ("⌘K", "All actions (type to filter)"),
        ("⌘M", "Context menu (Open With, Show in Finder, Share…)"), ("⌘1–9", "Run a visible row (hold ⌘ to see numbers)"),
        ("↑ ↓ / ⌃P ⌃N / ⌃K ⌃J", "Move the selection"), ("⌥↑ ⌥↓", "Previous / next section"), ("↑ on empty search", "Recall past searches"),
        ("⇥", "Open a mode (cb, e, f…) or complete a bang"), ("⇧⇥", "Put the selected title in the search"),
        ("⌘⇧F", "Add to / remove from Favorites"), ("⌥⌘↑ ⌥⌘↓", "Move a favorite up / down (empty search)"), ("⌘⇧D", "Disable the command (hide the app from search)"),
        ("⌘Y", "Quick Look the file or clipboard item"), ("⌘⇧C on an answer", "Copy the question and answer"),
        ("⌘P", "Pin a clipboard item or snippet"), ("⌃X", "Delete a clipboard item or snippet"), ("⌘E", "Edit a clipboard item or snippet"),
        ("⌘S", "Save a clipboard item as a snippet"), ("⌘N", "New AI chat; in Snippets, create one"),
        ("⌘H", "AI chat: your earlier chats"), ("⌘M", "AI chat: pick the model"), ("⌘R", "AI chat: ask again; in AI Chats, rename"),
        ("⌘⇧C", "AI chat: copy a code block"), ("⌘L", "Translator: every language; ⇥ the next one"), ("⌘,", "Settings"), ("⌫ on empty search", "Back to root search"),
        ("Esc", "Clear, then go back, then close"), ("⌘Esc", "Back to root search from any mode"), ("Hotkey twice", "Clipboard History"), ("Drag a row", "Drag the app or file out"),
        ("Drop files", "Act on the dropped files"),
    ]

    /// "Search Selection": the selected text becomes the search (convert, calculate, bang, web);
    /// selected Finder files become results with their actions and context menu.
    func searchSelection() {
        let front = NSWorkspace.shared.frontmostApplication
        Selection.capture(from: front) { [weak self] text, files in
            guard let self else { return }
            if !files.isEmpty { self.show(mode: .root); self.showDroppedFiles(files); return }
            guard let text, !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { HUD.show("Nothing selected"); return }
            self.show(mode: .root, query: String(text.trimmingCharacters(in: .whitespacesAndNewlines).prefix(500)))
        }
    }

    /// Files dropped on the palette (or selected in Finder): shown as file results.
    func showDroppedFiles(_ urls: [URL]) {
        enter(.files)
        modeChip.stringValue = urls.count == 1 ? "Dropped File" : "\(urls.count) Files"
        layoutContent()
        let home = NSHomeDirectory()
        hits = urls.map { Hit(kind: .file, title: $0.lastPathComponent, subtitle: $0.deletingLastPathComponent().path.replacingOccurrences(of: home, with: "~"), action: $0.path) }
        results.rows = hits.map { Row(title: $0.title, subtitle: $0.subtitle, icon: Icons.file($0.action)) }
        results.selected = 0
        selectionChanged()
    }

    // MARK: Calculator history (answers you used: copied, pasted)

    struct Calculation: Codable { let expression: String; let result: String; let date: Date }
    private lazy var calcHistory: [Calculation] = (try? JSONDecoder().decode([Calculation].self, from: Data(contentsOf: calcHistoryFile))) ?? []
    private let calcHistoryFile = Settings.directory.appendingPathComponent("calc-history.json")

    private func rememberCalculation(expression: String, result: String) {
        guard !expression.isEmpty, !result.isEmpty else { return }
        calcHistory.removeAll { $0.expression == expression }
        calcHistory.insert(Calculation(expression: expression, result: result, date: Date()), at: 0)
        if calcHistory.count > 100 { calcHistory.removeLast(calcHistory.count - 100) }
        let snapshot = calcHistory, file = calcHistoryFile
        DispatchQueue.global(qos: .utility).async { try? JSONEncoder().encode(snapshot).write(to: file, options: .atomic) }
    }

    // MARK: Query history (↑ on an empty search, like a shell)

    private lazy var queryHistory: [String] = (try? JSONDecoder().decode([String].self, from: Data(contentsOf: queryHistoryFile))) ?? []
    private let queryHistoryFile = Settings.directory.appendingPathComponent("query-history.json")
    private var historyCursor: Int?
    /// One writer, in order: a clear written after a search can't be overtaken by it.
    private let historyWrites = DispatchQueue(label: "BetterPalette query history", qos: .utility)

    private func rememberQuery(_ text: String) {
        let q = text.trimmingCharacters(in: .whitespaces)
        guard q.count >= 2 else { return }
        queryHistory.removeAll { $0 == q }
        queryHistory.insert(q, at: 0)
        if queryHistory.count > 50 { queryHistory.removeLast(queryHistory.count - 50) }
        let snapshot = queryHistory, file = queryHistoryFile
        historyWrites.async { try? JSONEncoder().encode(snapshot).write(to: file, options: .atomic) }
    }

    /// Reset Search History (Ergonomics.swift): nothing left for ↑ to recall.
    func clearQueryHistory() {
        queryHistory = []
        historyCursor = nil
        let file = queryHistoryFile
        historyWrites.async { try? JSONEncoder().encode([String]()).write(to: file, options: .atomic) }
    }

    var queryHistoryForTest: [String] { queryHistory }
    func rememberQueryForTest(_ q: String) { rememberQuery(q) }

    /// A command that was disabled leaves the empty search's Recent too.
    func forgetRecent(_ action: String) {
        guard recents.contains(where: { $0.action == action }) else { return }
        recents.removeAll { $0.action == action }
        try? JSONEncoder().encode(recents).write(to: recentsFile, options: .atomic)
    }

    /// ↑ on the first row of an empty (or recalled) root search steps back through past queries.
    private func recallOlderQuery() -> Bool {
        guard mode == .root, results.selected == 0, query.isEmpty || historyCursor != nil else { return false }
        let next = (historyCursor ?? -1) + 1
        guard queryHistory.indices.contains(next) else { return historyCursor != nil }
        field.stringValue = queryHistory[next]
        field.currentEditor()?.moveToEndOfDocument(nil)
        refresh()
        historyCursor = next
        return true
    }

    private func open(_ hit: Hit) {
        ranSinceEnter = true
        if hit.kind != .glance { remember(hit) }
        if hit.action.hasPrefix("bang:") {
            field.stringValue = "!" + hit.action.dropFirst(5) + " "
            field.currentEditor()?.moveToEndOfDocument(nil)
            refresh()
            return
        }
        if hit.action == "hint:quicklink" {
            field.stringValue = query.trimmingCharacters(in: .whitespaces) + " "
            field.currentEditor()?.moveToEndOfDocument(nil)
            refresh()
            return
        }
        if let target = Mode.forCommand(hit.action) {
            if target == .ai { leaveAgent() }
            enter(target)
            return
        }
        if hit.action == "prompt:submit" || hit.action.hasPrefix("prompt:option:") {
            let text = hit.action.hasPrefix("prompt:option:") ? String(hit.action.dropFirst(14)) : query.trimmingCharacters(in: .whitespaces)
            let prompt = pendingPrompt
            pendingPrompt = nil
            enter(.root)
            prompt?.submit(text)
            return
        }
        if hit.action.hasPrefix("shortcut:") { return }
        if hit.action.hasPrefix("emoji-ai:") {
            fetchAIEmoji(String(hit.action.dropFirst(9)))
            return
        }

        if hit.action.hasPrefix("displaypreset:"), let preset = Settings.shared.data.displayPresets[String(hit.action.dropFirst(14))] {
            hide()
            let n = DisplayModes.apply(preset: preset)
            HUD.show(n > 0 ? "Display Preset Loaded" : "Those displays aren't connected")
            return
        }
        if hit.action.hasPrefix("display:"), let i = Int(hit.action.dropFirst(8)), displayOptions.indices.contains(i) {
            let o = displayOptions[i]
            hide()
            HUD.show(DisplayModes.apply(o) ? "\(o.displayName): \(o.label)" : "Couldn't switch \(o.displayName)")
            displayOptions = []
            return
        }
        if hit.action == "uninstall:go" {
            let items = uninstallItems, name = uninstallName
            hide()
            Uninstaller.uninstall(items) { [weak self] moved, error in
                HUD.show(error == nil ? "Uninstalled \(name): \(moved) item\(moved == 1 ? "" : "s") in the Trash" : "Couldn't move everything to the Trash")
                self?.uninstallItems = []
                self?.reloadIndexes()
            }
            return
        }
        if hit.action.hasPrefix("uninstall:"), let i = Int(hit.action.dropFirst(10)), uninstallItems.indices.contains(i) {
            uninstallItems[i].checked.toggle()
            refresh()
            return
        }
        if hit.action.hasPrefix("menupin:") {
            // Find the pinned item in the front app's menus now (they change), then press it.
            let path = String(hit.action.dropFirst(8))
            let app = NSWorkspace.shared.frontmostApplication
            hide()
            DispatchQueue.global(qos: .userInitiated).async {
                let item = MenuItems.load(for: app)?.first { $0.path == path }
                DispatchQueue.main.async {
                    guard let item else { HUD.show("“\(path)” isn't in \(app?.localizedName ?? "the app")'s menus right now"); return }
                    if !MenuItems.press(item) { HUD.show("Couldn't run that menu item") }
                }
            }
            return
        }
        if hit.action.hasPrefix("quicklink:") {
            let parts = hit.action.dropFirst(10).split(separator: "\u{1f}", maxSplits: 1, omittingEmptySubsequences: false).map(String.init)
            guard let link = Settings.shared.data.quicklinks.first(where: { $0.id.uuidString == parts[0] }) else { return }
            if openQuicklinkWithArguments(link, typed: parts.count > 1 ? parts[1] : nil) { return }
            if link.takesArgument, parts.count < 2, !link.keyword.isEmpty {
                if !panel.isVisible { show(mode: .root) } // from the link's own hotkey
                field.stringValue = link.keyword + " " // ask for the argument right in the field
                field.currentEditor()?.moveToEndOfDocument(nil)
                refresh()
                return
            }
            root.recordLaunch(hit.action.components(separatedBy: "\u{1f}")[0])
            hide()
            link.open(argument: parts.count > 1 ? parts[1] : "")
            return
        }
        if hit.action.hasPrefix("script:"), let script = (pendingScript?.action == hit.action ? pendingScript : nil) ?? scripts.first(where: { $0.action == hit.action }) {
            if mode != .scriptArgument, !script.arguments.isEmpty {
                remember(hit)
                pendingScript = script
                enter(.scriptArgument)
                field.placeholderString = script.arguments.first?.placeholder
                modeChip.stringValue = script.title
                layoutContent()
                return
            }
            if mode != .scriptArgument { remember(hit) }
            let args = mode == .scriptArgument && !query.isEmpty ? [query] : []
            if mode == .scriptArgument, args.isEmpty, script.arguments.first?.optional == false { NSSound.beep(); return }
            runScript(script, arguments: args)
            return
        }
        if hit.action.hasPrefix("aicmd:"), let command = Settings.shared.data.aiCommands.first(where: { "aicmd:" + $0.id.uuidString == hit.action }) {
            remember(hit)
            runAICommand(command)
            return
        }
        if hit.action.hasPrefix("agent:"), let agent = Settings.shared.data.agents.first(where: { $0.action == hit.action }) {
            remember(hit)
            chat.reset()
            chat.agent = agent
            enter(.ai)
            modeChip.stringValue = agent.name
            layoutContent()
            renderChat()
            return
        }
        if hit.action == "calendar:create", let draft = calendarDraft {
            confirmEvent(draft)
            return
        }
        if hit.action.hasPrefix("cmd:availability:"), let span = Availability.Span(rawValue: String(hit.action.dropFirst(17))) {
            copyAvailability(span)
            return
        }
        if hit.action == "cmd:create-event" {
            enter(.calendar)
            field.placeholderString = "Describe it: lunch with Sam tomorrow 1pm, dentist friday…"
            return
        }
        if hit.action.hasPrefix("cmd:ai:") {
            leaveAgent()
            enter(.ai)
            sendAI(String(hit.action.dropFirst(7)))
            return
        }
        if hit.action.hasPrefix("cmd:files:") {
            enter(.files)
            field.stringValue = String(hit.action.dropFirst(10))
            field.currentEditor()?.moveToEndOfDocument(nil)
            refresh()
            return
        }
        if openAIExtra(hit.action) { return } // AI Chats, Translate, Translate Selection, Create AI Command
        if hit.action.hasPrefix("cmd:") {
            switch hit.action {
            case "cmd:clipboard": enter(.clipboard)
            case "cmd:emoji": enter(.emoji)
            case "cmd:logos": enter(.logos)
            case "cmd:files": enter(.files)
            case "cmd:settings": hide(); onOpenSettings()
            case "cmd:store": hide(); onOpenStore()
            case "cmd:snippet-create": createSnippet()
            case Self.quicklinkFromTab: createQuicklinkFromTab()
            case "cmd:reload": reloadIndexes(); HUD.show("Reloaded: \(loaded["apps"] ?? 0) apps")
            case "cmd:reset-history": resetSearchHistory()
            case "cmd:quit": onQuit()
            case "cmd:confetti": hide(); Celebration.confetti()
            case "cmd:paste-screenshot": pasteLatestScreenshot()
            case "cmd:selection": searchSelection()
            case "cmd:contacts-access": hide(); NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Contacts")!)
            case "cmd:caffeinate":
                hide()
                HUD.show(Caffeinate.toggle() ? "☕ Caffeinated: the Mac stays awake" : "Caffeinate off")
                onStatusChange()
            case "cmd:ai-area", "cmd:ai-window", "cmd:ai-screen":
                guard Settings.shared.data.aiProvider != .none else { hide(); onOpenSettings(); return }
                hide()
                let capture = hit.action == "cmd:ai-area" ? ImageText.captureArea : hit.action == "cmd:ai-window" ? ImageText.captureWindow : ImageText.captureScreen
                // Let the palette leave the screen before the shot.
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) {
                    capture { [weak self] image in
                        guard let self, let image, let png = ImageText.png(image) else { return }
                        self.show(mode: .ai)
                        self.enterChat()
                        self.chat.attachments = [png]
                        self.field.placeholderString = "Ask about this screenshot…"
                        self.renderChat()
                    }
                }
            case "cmd:pick-color":
                hide()
                ColorFormats.pick { [weak self] hex in
                    guard let hex else { return }
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(hex, forType: .string)
                    HUD.show("Copied \(hex)")
                    self?.show(mode: .root, query: hex) // every other format, one ↵ away
                }
            case "cmd:ocr-screen", "cmd:qr-screen":
                let qr = hit.action == "cmd:qr-screen"
                hide()
                ImageText.captureArea { [weak self] image in if let image { self?.readImage(image, qr: qr) } }
            case "cmd:ocr-clipboard", "cmd:qr-clipboard":
                hide()
                if let image = ImageText.clipboardImage { readImage(image, qr: hit.action == "cmd:qr-clipboard") } else { HUD.show("No image on the clipboard") }
            case "cmd:calendar-access": hide(); NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Calendars")!)
            case "cmd:accessibility": hide(); NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!); AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary)
            default: break
            }
            return
        }
        if hit.action.hasPrefix("sys:") {
            root.recordChoice(query: query, action: hit.action)
            remember(hit)
            hide()
            if let message = SystemCommands.run(String(hit.action.dropFirst(4))) { HUD.show(message) }
            return
        }
        if hit.action.hasPrefix("window:") {
            hide()
            if let error = WindowCommands.run(String(hit.action.dropFirst(7))) { HUD.show(error) }
            return
        }
        if hit.action.hasPrefix("ext:") {
            root.recordChoice(query: query, action: hit.action)
            try? root.frecency.write(to: frecencyFile, atomically: true, encoding: .utf8)
            openExtension(hit.action)
            return
        }
        root.recordLaunch(hit.action)
        try? root.frecency.write(to: frecencyFile, atomically: true, encoding: .utf8)
        hide()
        if hit.kind == .file {
            NSWorkspace.shared.open(URL(fileURLWithPath: hit.action))
        } else if hit.kind == .app {
            NSWorkspace.shared.openApplication(at: URL(fileURLWithPath: hit.action), configuration: .init())
        } else if let url = URL(string: hit.action) {
            NSWorkspace.shared.open(url)
        }
    }

    // MARK: Calendar actions (ROADMAP 5.11)

    static func colorDot(_ color: NSColor) -> NSImage {
        NSImage(size: NSSize(width: 24, height: 24), flipped: false) { r in color.setFill(); NSBezierPath(ovalIn: r.insetBy(dx: 7, dy: 7)).fill(); return true }
    }

    /// Create Event's confirm step, in the field: one row per calendar that takes new events (the default first),
    /// and Cancel. Calendar access is asked for here the first time, and nowhere else for writing.
    private func confirmEvent(_ draft: EventDraft) {
        let agenda = CalendarAgenda.shared
        agenda.writableCalendars { [weak self] calendars in
            guard let self else { return }
            if calendars.isEmpty && !agenda.authorized && !Settings.isTestRun {
                agenda.requestAccess { [weak self] granted in
                    if granted { self?.confirmEvent(draft) } else { HUD.show("BetterPalette needs Calendar access to add events (Privacy & Security → Calendars)") }
                }
                return
            }
            guard !calendars.isEmpty else { HUD.show("None of your calendars takes new events"); return }
            let titles = Dictionary(grouping: calendars, by: \.title)
            func label(_ c: CalendarInfo) -> String { "Add to \(c.title)" + ((titles[c.title]?.count ?? 0) > 1 ? " (\(c.account))" : "") }
            var details: [String: String] = [:], icons: [String: NSImage] = [:]
            for c in calendars {
                details[label(c)] = "\(draft.title) · \(draft.when())" + (c.id == calendars.first?.id ? " · default" : "")
                icons[label(c)] = Self.colorDot(c.color)
            }
            details["Cancel"] = "Don't add it"
            icons["Cancel"] = Icons.symbol("xmark.circle")
            self.ask("Create Event", options: calendars.map(label) + ["Cancel"], details: details, icons: icons) { [weak self] choice in
                guard let c = calendars.first(where: { label($0) == choice }) else { return } // Cancel
                agenda.create(draft, in: c.id) { error in
                    if let error { HUD.show(error); return }
                    self?.hide()
                    HUD.show("Added “\(draft.title)” to \(c.title) · \(draft.when())")
                }
            }
        }
    }

    /// Copy Availability: the free slots in your working day (Settings → Calendar) as text on the clipboard.
    private func copyAvailability(_ span: Availability.Span) {
        let agenda = CalendarAgenda.shared
        guard agenda.authorized else {
            guard !Settings.isTestRun else { return }
            agenda.requestAccess { [weak self] granted in
                if granted { self?.copyAvailability(span) } else { HUD.show("BetterPalette needs Calendar access to see when you're free") }
            }
            return
        }
        let s = Settings.shared.data
        let now = Date(), calendar = Calendar.current
        let days = Availability.days(span, now: now, calendar: calendar)
        guard let first = days.first, let last = days.last, let end = calendar.date(byAdding: .day, value: 1, to: last) else { return }
        agenda.busy(from: first, to: end) { [weak self] busy in
            let slots = days.map { day in
                (day: day, slots: Availability.freeSlots(busy: busy, day: day, from: s.availabilityStart, to: s.availabilityEnd, minimum: s.availabilityMinimum, now: now, calendar: calendar))
            }
            let n = slots.reduce(0) { $0 + $1.slots.count }
            let when = span == .week ? "this week" : span.title.lowercased()
            self?.copy(Availability.text(slots), label: n == 0 ? "No free time \(when): copied that" : "Copied \(n) free slot\(n == 1 ? "" : "s") for \(when)")
        }
    }

    /// Snapshots: ↵ on the first row (Create Event's confirm step).
    func openFirstHitForSnapshot() { if let hit = hits.first { open(hit) } }

    /// Self-test: My Schedule's rows for a typed event and for "free", and Create Event through its confirm step
    /// (fixture calendars; the event is recorded, not saved).
    func calendarSelfTest() -> [String: String] {
        var out: [String: String] = [:]
        prepareSnapshot(mode: .calendar, query: "lunch with sam tomorrow 1pm", actions: false)
        out["create_row"] = hits.first.map { "\($0.action) \($0.title)" } ?? "-"
        if let hit = hits.first { open(hit) }
        out["confirm"] = "\(mode == .prompt ? "prompt" : "\(mode)") " + hits.map(\.title).joined(separator: ",") + " | " + (hits.first?.subtitle ?? "")
        if let add = hits.first { open(add) }
        out["created"] = CalendarAgenda.shared.createdInTest.last ?? "-"
        prepareSnapshot(mode: .calendar, query: "free tomorrow", actions: false)
        out["availability_rows"] = hits.map(\.action).joined(separator: ",")
        prepareSnapshot(mode: .calendar, query: "", actions: false)
        out["empty_rows"] = hits.map(\.action).joined(separator: ",")
        return out
    }

    /// The chat came from an AI command: ⇧↵ replaces the selection rather than pasting (PaletteAI.swift).
    var aiReplacesSelection = false
    /// Ask AI's other views (PaletteAI.swift): which one is up, where Esc goes back to, and what was typed there.
    var aiView = AIView.chat
    var aiViewBack: AIView?
    var aiDraft = ""
    /// The Translator: its target, the text the translation on screen is of, text from the clipboard or the
    /// selection rather than the field, and the pause before translating what's typed.
    var translateTarget = "en"
    var translateSource = ""
    var translatePasted: String?
    var translateTimer: DispatchWorkItem?
    /// The chat list's preview of the selected chat (read from its file once).
    var chatPreview: (id: UUID, updated: Date, text: NSAttributedString)?

    /// `inline` scripts show their last output line as the row's subtitle; run again when stale.
    private func refreshInline(_ script: ScriptCommand) {
        if let last = inlineOutput[script.action], Date().timeIntervalSince(last.at) < script.refreshSeconds { return }
        guard script.arguments.allSatisfy(\.optional), inlineRunning.insert(script.action).inserted else { return }
        ScriptCommands.run(script, arguments: []) { [weak self] ok, output in
            guard let self else { return }
            self.inlineRunning.remove(script.action)
            let line = output.split(separator: "\n").last.map(String.init) ?? ""
            self.inlineOutput[script.action] = (ok ? line : "⚠️ " + line, Date())
            if self.panel.isVisible, self.mode == .root { self.redrawRowsKeepingSelection() }
        }
    }

    /// silent/compact → a HUD with the last output line; inline → the row's subtitle; fullOutput → the output in the palette.
    private func runScript(_ script: ScriptCommand, arguments: [String]) {
        if script.mode == "fullOutput" {
            scriptOutputText = "Running \(script.title)…"
            enter(.scriptOutput)
            modeChip.stringValue = script.title
            layoutContent()
        } else {
            hide()
        }
        ScriptCommands.run(script, arguments: arguments) { [weak self] ok, output in
            guard let self else { return }
            let last = String(output.split(separator: "\n").last ?? "").prefix(100)
            if script.mode == "fullOutput" {
                self.scriptOutputText = output + (ok ? "" : "\n\n⚠️ exited with an error")
                if self.mode == .scriptOutput { self.refresh() }
            } else if script.mode == "inline" {
                self.inlineOutput[script.action] = (ok ? String(last) : "⚠️ " + String(last), Date())
                HUD.show(ok ? String(last) : "\(script.title) failed")
            } else if !ok {
                HUD.show("\(script.title) failed\(last.isEmpty ? "" : ": " + last)")
            } else if !last.isEmpty || script.mode != "silent" {
                HUD.show(last.isEmpty ? "\(script.title) done" : String(last))
            }
        }
    }

    private func snippet(for hit: Hit) -> Snippet? {
        let id = hit.action.dropFirst(8)
        return SnippetStore.shared.snippets.first { $0.id.uuidString == id }
    }

    private func rememberEmoji(_ e: String) {
        recentEmoji.removeAll { $0 == e }
        recentEmoji.insert(e, at: 0)
        recentEmoji = Array(recentEmoji.prefix(16))
        UserDefaults.standard.set(recentEmoji, forKey: "recentEmoji")
    }

    private func remember(_ hit: Hit) {
        guard [.app, .setting, .command, .window, .quicklink, .system].contains(hit.kind) else { return }
        // Internal rows (prompts, toggles, one-off answers) aren't things to come back to.
        guard !["emoji-ai:", "prompt:", "uninstall:", "display:", "shortcut:", "hint:", "cmd:ai:", "cmd:files:", "person:", "cmd:snippet-create", "cmd:aicmd-create", "chat:", "model:", "lang:"].contains(where: { hit.action.hasPrefix($0) }) else { return }
        recents.removeAll { $0.action == hit.action }
        recents.insert(RecentItem(kind: hit.kind.rawValue, title: hit.title, subtitle: hit.subtitle, action: hit.action), at: 0)
        recents = Array(recents.prefix(12))
        try? JSONEncoder().encode(recents).write(to: recentsFile, options: .atomic)
    }

    func copy(_ text: String, label: String = "Copied to clipboard") {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
        hide()
        HUD.show(label)
    }

    func paste(_ text: String) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
        hide()
        pasteOrExplain()
    }

    /// The stack as one paste: each item's text on its own line (images contribute their OCR text).
    private func pasteStackNow() {
        let byID = Dictionary(ClipboardHistory.shared.items(limit: 1000).map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        let parts: [String] = pasteStack.compactMap { id in
            guard let c = byID[id] else { return nil }
            switch c.kind {
            case .image: return c.ocr.isEmpty ? nil : c.ocr
            default: return c.truncated ? (ClipboardHistory.shared.fullText(c.id) ?? c.text) : c.text
            }
        }
        guard !parts.isEmpty else { showStatus("Nothing to paste in the stack", .failure); return }
        ClipboardHistory.shared.ignoreUntil = Date().addingTimeInterval(1)
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(parts.joined(separator: "\n"), forType: .string)
        pasteStack = []
        hide()
        pasteOrExplain()
    }

    private func pasteClip(_ c: ClipItem, plain: Bool) {
        // Plain text of an image is the text in it (OCR), not its "Image 1831×770" label.
        if plain, c.kind == .image {
            guard !c.ocr.isEmpty else {
                HUD.show(Settings.shared.data.clipboardOcr == .off ? "Reading text in images is off: use Copy OCR Text in ⌘K, or turn it on in Settings → Clipboard" : "No text found in this image")
                return
            }
            ClipboardHistory.shared.ignoreUntil = Date().addingTimeInterval(1)
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(c.ocr, forType: .string)
            hide()
            pasteOrExplain()
            return
        }
        ClipboardHistory.shared.copy(c, plainText: plain)
        hide()
        pasteOrExplain()
    }

    private func pasteOrExplain() {
        // The panel never activates, so the previous app is still frontmost: send ⌘V straight away.
        if !ClipboardHistory.pasteIntoFrontApp() { HUD.show("Copied. Allow BetterPalette in Accessibility to paste directly") }
    }

    // MARK: Rich clipboard actions (ROADMAP 5.8; Windows: ClipboardHistory.Rich.cs ArrangeClipActions)

    /// The first actions of a clipboard item (Paste ↵, Copy ⌘↵, plain ⇧↵) as the settings want them: ↵ copies
    /// when clipboardPrimaryAction is "copy"; an item copied with formatting also gets Paste as Rich Text (⌘⇧V).
    /// Paste and Copy keep the formatting either way; only ⇧↵ drops it.
    private func arrangeClipActions(_ list: inout [PaletteAction], _ c: ClipItem) {
        guard list.count >= 3 else { return }
        if c.rich != 0, c.kind != .image, c.kind != .file {
            list.insert(PaletteAction(title: "Paste as Rich Text", shortcut: "⌘⇧V") { [unowned self] in self.pasteClip(c, plain: false) }, at: 3)
        }
        if Settings.shared.data.clipboardPrimaryAction == .copy {
            let (paste, copy) = (list[0], list[1])
            list[0] = PaletteAction(title: copy.title, shortcut: "↵", run: copy.run)
            list[1] = PaletteAction(title: paste.title, shortcut: "⌘↵", run: paste.run)
        }
    }

    // MARK: Quicklinks 2.0 (ROADMAP 5.9; Windows: PaletteWindow.Quicklinks.cs)
    //   Several arguments: a link with more than one {argument}, or one with options or a default, asks for
    //     each in the field (the snippets' prompt: options as rows, the default prefilled). Text typed after
    //     the keyword fills the first.
    //   A custom icon: an emoji or an image file (Quicklink.icon); otherwise the site's favicon or the file's icon.
    //   Create Quicklink from Browser Tab: the front tab of the browser the palette was opened over
    //     (BrowserTab.swift), then a name and a keyword.
    //   Save as Quicklink (⌘S) on a typed URL, and on a link in clipboard history.

    static let quicklinkFromTab = "cmd:quicklink-tab"
    /// Self-test: gets the link and its filled-in target instead of anything being opened.
    var testLinkOpener: ((Quicklink, URL?) -> Void)?
    /// Self-test: the browser tab "read" (no browser is asked, so no Automation prompt).
    var testBrowserTab: (() -> BrowserTab.Page?)?

    /// Opens a quicklink that needs asking (several arguments, options, a default; or one plain argument
    /// and no keyword to type it after); false for the plain ones, which open as before.
    private func openQuicklinkWithArguments(_ link: Quicklink, typed: String?) -> Bool {
        let args = link.arguments
        guard let first = args.first else { return false }
        if args.count == 1, typed != nil || (first.options.isEmpty && first.defaultValue.isEmpty && !link.keyword.isEmpty) { return false }
        root.recordLaunch("quicklink:" + link.id.uuidString)
        var values: [String: String] = [:]
        var ask = args[...]
        if let typed {
            values[first.key] = typed
            ask = ask.dropFirst()
        }
        if !panel.isVisible, testLinkOpener == nil { show(mode: .root) } // from the link's own hotkey
        collectArguments(ask, values: values) { [weak self] filled in
            guard let self else { return }
            if let test = self.testLinkOpener { test(link, link.target(arguments: filled)); return }
            self.hide()
            link.open(arguments: filled)
        }
        return true
    }

    /// Reads the front tab of the browser the palette was opened over (off the main thread), then asks for a
    /// name and a keyword. The palette never activates, so the browser is still the frontmost app.
    private func createQuicklinkFromTab() {
        if let fake = testBrowserTab {
            if let tab = fake() { saveQuicklinkFlow(url: tab.url, suggestedName: tab.title) } else { showStatus("No web page in that tab", .failure) }
            return
        }
        guard let app = NSWorkspace.shared.frontmostApplication, BrowserTab.isBrowser(app.bundleIdentifier) else {
            HUD.show("Open this over \(BrowserTab.names): the app in front isn't a browser")
            return
        }
        let name = app.localizedName ?? "the browser"
        if panel.isVisible { showStatus("Reading \(name)'s tab…", .progress) }
        BrowserTab.read(app) { [weak self] result in
            switch result {
            case .success(let tab): self?.saveQuicklinkFlow(url: tab.url, suggestedName: tab.title)
            case .failure(let error):
                if self?.panel.isVisible == true { self?.showStatus(error.localizedDescription, .failure) } else { HUD.show(error.localizedDescription) }
            }
        }
    }

    /// Asks for a name (prefilled) and a keyword, then adds the quicklink. A link that's already one isn't added twice.
    func saveQuicklinkFlow(url: String, suggestedName: String) {
        if let had = Settings.shared.data.quicklinks.first(where: { Importers.sameSearch($0.url, url) }) {
            if panel.isVisible { showStatus("Already a quicklink: \(had.name)", .success) } else { HUD.show("Already a quicklink: \(had.name)") }
            return
        }
        var fallback = suggestedName.trimmingCharacters(in: .whitespacesAndNewlines)
        if fallback.isEmpty { fallback = BrowserTab.hostName(url) }
        fallback = String(fallback.prefix(80))
        if !panel.isVisible, testBrowserTab == nil, testLinkOpener == nil { show(mode: .root) }
        ask("Quicklink name", initial: fallback) { [weak self] name in
            self?.ask("Keyword (optional, e.g. gh)") { keyword in
                let link = Self.newQuicklink(name: name.isEmpty ? fallback : name, url: url, keyword: keyword, existing: Settings.shared.data.quicklinks)
                Settings.shared.data.quicklinks.append(link)
                self?.reloadIndexes()
                self?.hide()
                HUD.show("Saved quicklink “\(link.name)”" + (link.keyword.isEmpty ? "" : " · \(link.keyword)"))
            }
        }
    }

    /// A quicklink from the prompts' answers: the keyword lower-case without spaces, dropped when another link has it.
    static func newQuicklink(name: String, url: String, keyword: String, existing: [Quicklink]) -> Quicklink {
        var key = keyword.trimmingCharacters(in: .whitespaces).lowercased().replacingOccurrences(of: " ", with: "")
        if !key.isEmpty, existing.contains(where: { $0.keyword.caseInsensitiveCompare(key) == .orderedSame }) { key = "" }
        return Quicklink(name: name.trimmingCharacters(in: .whitespaces), url: url.trimmingCharacters(in: .whitespaces), keyword: key)
    }

    /// A quicklink's own icon, when it has one: an emoji (drawn as a glyph) or an image file decoded off the main thread.
    private func quicklinkIcon(_ link: Quicklink) -> (icon: NSImage?, glyph: String?)? {
        if let emoji = link.iconEmoji { return (nil, emoji) }
        if let file = link.iconFile { return Icons.imageFile(file) { [weak self] in self?.redrawRowsKeepingSelection() }.map { ($0, nil) } }
        return nil
    }

    private func copyLogoPNG(_ slug: String) {
        guard let image = Icons.logo(slug: slug, hex: logoMeta[slug]?.hex ?? "000000", points: 512),
              let tiff = image.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setData(png, forType: .png)
        hide()
        HUD.show("PNG copied")
    }

    // MARK: Action panel

    private var actionsOpen: Bool { !actionPanel.isHidden }
    var footerHintsForTests: [FooterView.Hint] { footer.hints }
    var actionsOpenForTests: Bool { actionsOpen }
    func clickFooterForTests(_ hint: FooterView.Hint) { footer.onClick?(hint) }

    /// Self-test: ⇥ in root search. "ai" ⇥ goes into Ask AI (and only there is the hint shown); ⇥ on other
    /// text opens the selected result, here the first fallback (Search Files), never Ask AI.
    func tabTest() -> String {
        let provider = Settings.shared.data.aiProvider
        if provider == .none { Settings.shared.data.aiProvider = .ollama } // the hint and Ask AI need one
        defer { Settings.shared.data.aiProvider = provider; prepareSnapshot(mode: .root, query: "", actions: false) }
        func tab() { if let e = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: panel.windowNumber, context: nil,
                                                 characters: "\t", charactersIgnoringModifiers: "\t", isARepeat: false, keyCode: UInt16(kVK_Tab)) { _ = handleKey(e) } }
        prepareSnapshot(mode: .root, query: "ai", actions: false)
        let hintAI = !askHint.isHidden
        tab()
        let afterAI = mode
        prepareSnapshot(mode: .root, query: "qqzzxx bp", actions: false)
        let hintOther = !askHint.isHidden
        let selected = selectedHit?.action ?? "-"
        tab()
        return "ai: hint=\(hintAI) mode=\(afterAI) | other: hint=\(hintOther) selected=\(selected.hasPrefix("files:") || selected.hasPrefix("cmd:files") ? "files" : selected) mode=\(mode)"
    }

    /// Self-test: "Reopen with what you last typed" keeps the search after Esc, not after something ran.
    func keepQueryTest() -> String {
        let saved = Settings.shared.data
        Settings.shared.data.keepQuery = true
        Settings.shared.data.keepQueryFor = 0
        let alpha = panel.alphaValue
        panel.alphaValue = 0.02 // really shown and hidden, as when you use it, but not seen
        defer { hide(); panel.alphaValue = alpha; Settings.shared.data = saved; prepareSnapshot(mode: .root, query: "", actions: false) }
        show()
        typeForTest("bp kept text")
        hide(); show() // closed without running anything (Esc, a click elsewhere)
        let afterEsc = query
        ranSinceEnter = true // as runAction, open or an action from ⌘K do
        hide(); show()
        let afterRun = query
        return "esc=\(afterEsc) ran=\(afterRun.isEmpty ? "empty" : afterRun)"
    }

    /// Self-test: the action panel with the mouse, through the panel's own event path. A click on a row runs
    /// that row (the run is caught, nothing happens), hovering selects, and a click outside closes the panel
    /// without touching what's under it.
    func actionPanelMouseTest() -> String {
        prepareSnapshot(mode: .root, query: "safari", actions: false)
        openActions()
        guard actionsOpen, actionPanel.actions.count > 3 else { return "no actions" }
        let real = actionPanel.onActivate
        var ran: [Int] = []
        actionPanel.onActivate = { ran.append($0) }
        defer { actionPanel.onActivate = real; closeActions() }
        func mouse(_ type: NSEvent.EventType, _ p: NSPoint) -> NSEvent? {
            NSEvent.mouseEvent(with: type, location: p, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: panel.windowNumber,
                               context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseUp ? 0 : 1)
        }
        guard let row2 = actionPanel.windowPoint(ofRow: 2), let row3 = actionPanel.windowPoint(ofRow: 3) else { return "rows not drawn" }
        if let move = mouse(.mouseMoved, row3) { actionPanel.mouseMoved(with: move) }
        let hovered = actionPanel.selected
        // AppKit only delivers clicks to a window on screen: shown nearly transparent, as --perf-live does.
        let alpha = panel.alphaValue, wasVisible = panel.isVisible
        panel.alphaValue = 0.02
        panel.orderFrontRegardless()
        defer { if !wasVisible { panel.orderOut(nil) }; panel.alphaValue = alpha }
        if let down = mouse(.leftMouseDown, row2), let up = mouse(.leftMouseUp, row2) { panel.sendEvent(down); panel.sendEvent(up) }
        let selectedRow = results.selected
        let outside = results.convert(NSPoint(x: 20, y: 10), to: nil)
        if let down = mouse(.leftMouseDown, outside), let up = mouse(.leftMouseUp, outside) { panel.sendEvent(down); panel.sendEvent(up) }
        return "hover=\(hovered) clicked=\(ran.map(String.init).joined(separator: ",")) outside_closed=\(!actionsOpen) list_untouched=\(results.selected == selectedRow)"
    }

    /// Self-test (ROADMAP 6.33): the rest of the palette with the mouse, through the views' own handlers. The row
    /// and the tile under the pointer (a move to the same point ignored, only the two rows' rects redrawn, a key
    /// clears it); the mode chip (back as Esc, never closing); the footer's pill and Ask AI ⇥ (they press ⇥); an
    /// Information value and a code block's Copy link (copied, "Copied" shown; the copy is caught).
    func mouseHoverTest() -> String {
        func mouse(_ type: NSEvent.EventType, _ p: NSPoint) -> NSEvent? {
            NSEvent.mouseEvent(with: type, location: p, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: panel.windowNumber,
                               context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseDown ? 1 : 0)
        }
        func key(_ code: Int, _ chars: String) {
            if let e = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: panel.windowNumber, context: nil,
                                        characters: chars, charactersIgnoringModifiers: chars, isARepeat: false, keyCode: UInt16(code)) { _ = handleKey(e) }
        }
        var out: [String] = []
        let saved = Settings.shared.data
        defer { Settings.shared.data = saved; clipFilter = nil; prepareSnapshot(mode: .root, query: "", actions: false) }

        // The row under the pointer.
        prepareSnapshot(mode: .root, query: "safari", actions: false)
        if let r1 = results.rect(of: 1), let r2 = results.rect(of: 2) {
            let before = results.hoverRedraws
            let p1 = NSPoint(x: r1.midX, y: r1.midY)
            if let move = mouse(.mouseMoved, results.convert(p1, to: nil)) { results.mouseMoved(with: move) }
            let first = results.hovered
            results.hover(at: p1) // the pointer still (AppKit's move after a window appears): ignored
            let still = results.hoverRedraws - before
            results.hover(at: NSPoint(x: r2.midX, y: r2.midY))
            let second = results.hovered
            let redraws = results.hoverRedraws - before
            key(kVK_DownArrow, "\u{F701}")
            out.append("row=\(first.map(String.init) ?? "-") still=\(still) moved=\(second.map(String.init) ?? "-") redraws=\(redraws) key_cleared=\(results.hovered == nil)")
        } else { out.append("rows not laid out") }

        // The tile under the pointer (Brand Icons).
        prepareSnapshot(mode: .logos, query: "", actions: false)
        if !grid.isHidden, let t = grid.rect(of: 1) {
            grid.hover(at: NSPoint(x: t.midX, y: t.midY))
            let tile = grid.hovered
            key(kVK_RightArrow, "\u{F703}")
            out.append("tile=\(tile.map(String.init) ?? "-") key_cleared=\(grid.hovered == nil)")
        } else { out.append("grid not laid out") }

        // The mode chip: back as Esc; with "Esc closes it at once" on, back to root search rather than closing.
        func clickChip() {
            let c = NSPoint(x: modeChip.bounds.midX, y: modeChip.bounds.midY)
            if let down = mouse(.leftMouseDown, modeChip.convert(c, to: nil)) { modeChip.mouseDown(with: down) }
        }
        Settings.shared.data.escapeCloses = false
        prepareSnapshot(mode: .clipboard, query: "", actions: false)
        clickChip()
        let back = mode
        Settings.shared.data.escapeCloses = true
        prepareSnapshot(mode: .clipboard, query: "", actions: false)
        clickChip()
        out.append("chip=\(back) esc_closes=\(mode)")
        Settings.shared.data.escapeCloses = saved.escapeCloses

        // The footer's left pill presses ⇥ where ⇥ cycles its filter (the clipboard's type), and is a plain label in root.
        prepareSnapshot(mode: .clipboard, query: "", actions: false)
        clipFilter = nil
        refresh()
        let pill = footer.clickLeftForTests()
        let filter = clipFilter?.rawValue ?? "all"
        clipFilter = nil
        prepareSnapshot(mode: .root, query: "", actions: false)
        out.append("pill=\(pill ? filter : "-") root_pill=\(footer.clickLeftForTests())")

        // "Ask AI ⇥" clicked: into Ask AI, as ⇥.
        if Settings.shared.data.aiProvider == .none { Settings.shared.data.aiProvider = .ollama } // the hint needs one
        prepareSnapshot(mode: .root, query: "ai", actions: false)
        if !askHint.isHidden, let hint = askHint.hints.first { askHint.onClick?(hint) }
        out.append("ask_ai=\(mode)")

        // An Information value clicked: copied, the palette stays, the value reads "Copied".
        prepareSnapshotExtras("clipboard-rich")
        var copied: [String] = []
        let realCopy = detail.copyValue
        detail.copyValue = { copied.append($0) }
        defer { detail.copyValue = realCopy }
        if let first = detail.metaLinesForTests.first, let p = detail.valuePointForTests(0), let down = mouse(.leftMouseDown, detail.convert(p, to: nil)) {
            detail.mouseDown(with: down)
            out.append("value_copied=\(copied.first == first.1) shows_copied=\(detail.copiedRow == 0)")
        } else { out.append("no information rows") }

        // A code block's Copy link in an answer: the block copied, the link reads "Copied".
        let tv = NSTextView()
        tv.textStorage?.setAttributedString(Self.transcript([ChatMessage(role: "assistant", content: "Run:\n```bash\ndate\n```\ndone")]))
        var link: (value: Any, index: Int)?
        if let storage = tv.textStorage {
            storage.enumerateAttribute(.link, in: NSRange(location: 0, length: storage.length)) { value, range, stop in
                if let value { link = (value, range.location); stop.pointee = true }
            }
        }
        copied = []
        if let link { _ = detail.textView(tv, clickedOnLink: link.value, at: link.index) }
        out.append("code_copy=\(copied.first?.trimmingCharacters(in: .whitespacesAndNewlines) ?? "-") shows_copied=\(tv.string.contains("Copied"))")
        return out.joined(separator: " | ")
    }
    /// `--snapshot`: the footer alone, these hints, one hovered.
    func snapshotFooter(_ hints: [FooterView.Hint], hovered: Int, to path: String) {
        let f = FooterView(frame: NSRect(x: 0, y: 0, width: 760, height: footer.frame.height > 0 ? footer.frame.height : 44))
        f.appearance = NSAppearance(named: .darkAqua)
        f.scale = footer.scale
        f.onClick = { _ in }
        f.hints = hints
        f.hoverForSnapshot(hovered)
        guard let rep = f.bitmapImageRepForCachingDisplay(in: f.bounds) else { return }
        NSAppearance(named: .darkAqua)?.performAsCurrentDrawingAppearance {
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
            NSColor(white: 0.12, alpha: 1).setFill(); f.bounds.fill()
            NSGraphicsContext.restoreGraphicsState()
            f.cacheDisplay(in: f.bounds, to: rep)
        }
        try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
    }

    func openActions() {
        let list = actions()
        guard !list.isEmpty else { return }
        actionPanel.all = list
        actionPanel.title = mode == .clipboard ? "Clipboard" : selectedHit?.title ?? mode.title
        let h = min(actionPanel.preferredHeight, height - fieldHeight - footerHeight - 12) // long lists scroll
        let w: CGFloat = round(350 * scale) // about 46% of the window, as in Raycast 2
        actionPanel.frame = NSRect(x: width - w - 10, y: footerHeight + 4, width: w, height: h)
        // Raycast crossfades the panel in over a couple of frames; the list behind stays as it is.
        actionPanel.alphaValue = 0
        actionPanel.isHidden = false
        NSAnimationContext.runAnimationGroup { ctx in ctx.duration = 0.07; actionPanel.animator().alphaValue = 1 }
    }

    func closeActions() { actionPanel.isHidden = true }

    private func runActionFromPanel(_ i: Int) {
        ranSinceEnter = true
        let list = actionPanel.actions
        closeActions()
        if list.indices.contains(i) { list[i].run() }
    }

    // MARK: Keys

    /// A footer hint clicked: its keys pressed, through the panel like a real key, so a click does
    /// exactly what the shortcut does in every mode.
    private func press(_ keys: [String]) {
        var flags: NSEvent.ModifierFlags = []
        var key: (code: UInt16, chars: String)?
        for k in keys {
            switch k {
            case "⌘": flags.insert(.command)
            case "⇧": flags.insert(.shift)
            case "⌥": flags.insert(.option)
            case "⌃": flags.insert(.control)
            case "↵": key = (UInt16(kVK_Return), "\r")
            case "⇥": key = (UInt16(kVK_Tab), "\t")
            case "⎋": key = (UInt16(kVK_Escape), "\u{1b}")
            default:
                let letters: [String: Int] = ["A": kVK_ANSI_A, "C": kVK_ANSI_C, "D": kVK_ANSI_D, "E": kVK_ANSI_E, "K": kVK_ANSI_K, "M": kVK_ANSI_M,
                                              "N": kVK_ANSI_N, "O": kVK_ANSI_O, "P": kVK_ANSI_P, "R": kVK_ANSI_R, "Y": kVK_ANSI_Y]
                if let code = letters[k.uppercased()] { key = (UInt16(code), k.lowercased()) }
            }
        }
        guard let key, let e = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime,
                                                windowNumber: panel.windowNumber, context: nil, characters: key.chars,
                                                charactersIgnoringModifiers: key.chars, isARepeat: false, keyCode: key.code) else { return }
        panel.sendEvent(e)
    }

    func handleKey(_ event: NSEvent) -> Bool {
        let flags = event.modifierFlags.intersection([.command, .shift, .control, .option])
        let key = Int(event.keyCode)
        let chars = event.charactersIgnoringModifiers?.lowercased() ?? ""
        // The keys take the list back from the pointer: no hover highlight until it really moves again.
        results.clearHover()
        grid.clearHover()

        // ⌘Esc: back to root search from any mode, the action panel and Quick Look included (Ergonomics.swift).
        if key == kVK_Escape, flags == .command { closeActions(); quickLook.close(); return handleErgonomicKey(key, flags) }
        // Quick Look (⌘Y): ⌘Y or Esc close it; moving the selection keeps it (it follows); any other key closes
        // it and then does what it does.
        if quickLook.isOpen {
            if (key == kVK_ANSI_Y && flags == .command) || (key == kVK_Escape && flags.isEmpty) { quickLook.close(); return true }
            let moves = (flags.isEmpty && [kVK_UpArrow, kVK_DownArrow, kVK_LeftArrow, kVK_RightArrow].contains(key))
                || (flags == .control && [kVK_ANSI_N, kVK_ANSI_P, kVK_ANSI_J, kVK_ANSI_K].contains(key))
            if !moves { quickLook.close() }
        } else if key == kVK_ANSI_Y, flags == .command, mode != .extensionCommand, selectedClip != nil || selectedHit?.kind == .file {
            toggleQuickLook()
            return true
        }

        if actionsOpen {
            let down = key == kVK_DownArrow || (flags == .control && (key == kVK_ANSI_N || key == kVK_ANSI_J))
            let up = key == kVK_UpArrow || (flags == .control && (key == kVK_ANSI_P || key == kVK_ANSI_K))
            if down { actionPanel.selected = max(0, min(actionPanel.selected + 1, actionPanel.actions.count - 1)); return true }
            if up { actionPanel.selected = max(actionPanel.selected - 1, 0); return true }
            switch key {
            case kVK_Return where flags.isEmpty, kVK_ANSI_KeypadEnter where flags.isEmpty: runActionFromPanel(actionPanel.selected); return true
            case kVK_Escape: if actionPanel.filter.isEmpty { closeActions() } else { actionPanel.filter = "" }; return true
            case kVK_ANSI_K where flags == .command: closeActions(); return true
            case kVK_Delete where flags.isEmpty: actionPanel.filter = String(actionPanel.filter.dropLast()); return true
            default: break
            }
            // An action's own shortcut runs it straight from the panel (⌘↵, ⇧↵, ⌘S…).
            if let i = actionPanel.all.firstIndex(where: { $0.matches(event) }) {
                let action = actionPanel.all[i]
                closeActions()
                action.run()
                return true
            }
            // Typing filters the actions, as in Raycast.
            if flags.subtracting(.shift).isEmpty, let typed = event.characters, !typed.isEmpty, typed.unicodeScalars.allSatisfy({ !CharacterSet.controlCharacters.contains($0) }) {
                actionPanel.filter += typed
            }
            return true
        }

        // An MCP tool call waiting for your OK.
        if mode == .ai, aiView == .chat, chat.pendingApproval != nil {
            if key == kVK_Return || key == kVK_ANSI_KeypadEnter { chat.answerApproval(true, always: flags == .command); renderChat(); return true }
            if key == kVK_Escape { chat.answerApproval(false); renderChat(); return true }
        }

        // Ask AI's views: ⌘M picks the model, ⇥ changes the translator's language, Esc leaves a list (PaletteAI.swift).
        if let handled = handleAIKey(key, flags) { return handled }

        // The emoji grid: arrows move in two dimensions.
        if mode == .emoji, flags.isEmpty, !actionsOpen, let next = emojiGrid.neighbor(of: results.selected, keyCode: key) {
            emojiGrid.selected = next
            return true
        }

        // Tile grids (extensions, Brand Icons, Screenshots): arrows move in two dimensions, Page Up / Down three lines.
        if mode == .extensionCommand || mode == .logos || mode == .screenshots, flags.isEmpty, !grid.isHidden, let next = grid.neighbor(of: results.selected, keyCode: key) {
            results.selected = next
            return true
        }

        if handleErgonomicKey(key, flags) { return true } // ⌃J ⌃K, ⌥⌘↑ ⌥⌘↓ (Ergonomics.swift)

        switch key {
        case kVK_Escape:
            // Esc clears everything at once (text and mode: cb, svg…), then closes; or closes at once (Settings).
            if Settings.shared.data.escapeCloses { hide(); return true }
            if mode == .extensionCommand, !query.isEmpty { field.stringValue = ""; refresh() }
            else if mode == .extensionCommand, extensionView?.canPop == true { extensionView?.popView() }
            else if mode != .root || !query.isEmpty { enter(.root) }
            else { hide() }
            return true
        case kVK_UpArrow where flags == .option: jumpSection(-1); return true
        case kVK_DownArrow where flags == .option: jumpSection(1); return true // before plain ↓, which took ⌥↓ too
        case kVK_DownArrow: move(1); return true
        case kVK_UpArrow where flags.isEmpty: if !recallOlderQuery() { move(-1) }; return true
        case kVK_Tab where flags == .shift && (mode == .root || mode == .files):
            // ⇧⇥ puts the selected result's title in the search, to refine from there.
            if let hit = selectedHit, !hit.title.isEmpty, hit.kind != .glance {
                field.stringValue = hit.title
                field.currentEditor()?.moveToEndOfDocument(nil)
                controlTextDidChange(Notification(name: NSControl.textDidChangeNotification))
            }
            return true
        case kVK_UpArrow: move(-1); return true
        case kVK_ANSI_N where flags == .control: move(1); return true
        case kVK_ANSI_P where flags == .control: move(-1); return true
        case kVK_Return where mode == .ai && aiView == .chat && flags.isEmpty, kVK_ANSI_KeypadEnter where mode == .ai && aiView == .chat && flags.isEmpty:
            sendAI(query)
            return true
        case kVK_Return where mode == .extensionCommand && flags == .shift, kVK_ANSI_KeypadEnter where mode == .extensionCommand && flags == .shift:
            return true // extensions only bind ↵ and ⌘↵ by position
        case kVK_Return, kVK_ANSI_KeypadEnter:
            // ⌥↵, ⌘⇧↵…: the action that owns that shortcut; plain, ⌘ and ⇧ stay positional.
            if ![[], .command, .shift].contains(flags), let a = actions().first(where: { $0.matches(event) }) { a.run(); return true }
            runAction(flags == .command ? 1 : flags == .shift ? 2 : 0)
            return true
        case kVK_Tab where mode == .root && flags.isEmpty:
            let word = query.trimmingCharacters(in: .whitespaces).lowercased()
            if let target = mode(forKeyword: word) { enter(target); return true }
            if let action = extensionAction(forKeyword: word) { openExtension(action); return true }
            if let hit = selectedHit {
                if let target = Mode.forCommand(hit.action) { enter(target); return true }
                if hit.action.hasPrefix("bang:") || hit.action == "hint:quicklink" { open(hit); return true }
            }
            // Otherwise ⇥ does what ↵ does on the selected result: the quick way into "Search Notion" and the
            // like. Ask AI is "ai" ⇥ (a mode keyword, above), so a stray ⇥ never sends what you typed to AI.
            if selectedHit != nil { runAction(0) }
            return true
        case kVK_Tab where mode == .snippets:
            // ⇥ cycles the tag filter (All → each tag), like the clipboard's type filter.
            let tags = Array(Set(SnippetStore.shared.snippets.flatMap(\.tags))).sorted()
            let order: [String?] = [nil] + tags
            let i = order.firstIndex(where: { $0 == snippetTag }) ?? 0
            snippetTag = order[(i + (flags == .shift ? order.count - 1 : 1)) % order.count]
            refresh()
            return true
        case kVK_Tab where mode == .files:
            if FileSearch.isPath(query) {
                // Into the selected folder (or complete the file name).
                if let hit = selectedHit, hit.kind == .file {
                    field.stringValue = hit.action.replacingOccurrences(of: NSHomeDirectory(), with: "~") + (URL(fileURLWithPath: hit.action).hasDirectoryPath ? "/" : "")
                    field.currentEditor()?.moveToEndOfDocument(nil)
                    refresh()
                }
            } else {
                fileSearch.byContent.toggle()
                layoutContent()
                refresh()
            }
            return true
        case kVK_Tab where mode == .clipboard:
            cycleClipFilter(flags == .shift ? -1 : 1)
            return true
        case kVK_Tab where mode == .extensionCommand:
            extensionView?.cycleDropdown(flags == .shift ? -1 : 1)
            return true
        case kVK_Delete where query.isEmpty && mode == .extensionCommand && flags.isEmpty && extensionView?.canPop == true:
            extensionView?.popView()
            return true
        case kVK_Delete where query.isEmpty && mode != .root && flags.isEmpty:
            enter(.root)
            return true
        default: break
        }

        // An extension action's own shortcut (⌘T, ⌃X, …); the field's editing keys and ⌘K stay ours.
        if mode == .extensionCommand, !(flags == .command && ["k", "a", "c", "x", "v", "z", "w", ","].contains(chars)),
           let action = extensionView?.action(matching: event, at: results.selected) {
            action.run()
            return true
        }
        // ⌘⇧P pins the item (unless the extension claimed it above).
        if mode == .extensionCommand, flags == [.command, .shift], chars == "p",
           let pin = extensionView?.actions(at: results.selected).first(where: { $0.title == "Pin to Top" || $0.title == "Unpin" }) {
            pin.run()
            return true
        }
        if flags == .command {
            let editor = (panel.firstResponder as? NSText) ?? field.currentEditor() // also a password field laid over it
            switch chars {
            case "k": numbersWork?.cancel(); results.showNumbers = false; openActions(); return true
            case "m": showContextMenu(); return true
            case "a": editor?.selectAll(nil); return true
            case "c": editor?.copy(nil); return true
            case "x": editor?.cut(nil); return true
            case "v": editor?.paste(nil); return true
            case "z": panel.undoManager?.undo(); return true
            case ",": hide(); onOpenSettings(); return true
            case "w": hide(); return true
            case "p" where mode == .clipboard: runNamed("Pin", "Unpin"); return true
            case "s" where mode == .clipboard: runNamed("Save as Snippet"); return true
            case "n" where mode == .ai && aiView == .chat: newChat(); return true
            default:
                // ⌘1…⌘9 count from the first visible row, matching the hints shown while ⌘ is held.
                if let n = Int(chars), (1...9).contains(n) {
                    let i = (grid.isHidden ? results.top : 0) + n - 1
                    guard results.rows.indices.contains(i) else { return true }
                    results.showNumbers = false
                    results.selected = i
                    runAction(0)
                    return true
                }
            }
        }
        if flags == [.command, .shift], chars == "z" { panel.undoManager?.redo(); return true }
        // Any action's own shortcut runs it straight from the list (⌘D, ⌘O, ⌘Q, ⌘I…), as in Raycast.
        if !flags.isEmpty, mode != .extensionCommand, let action = actions().first(where: { $0.matches(event) }) {
            action.run()
            return true
        }
        if flags == [.command, .shift], chars == "f" { runNamed("Add to Favorites", "Remove from Favorites"); return true }
        if mode == .clipboard, flags == .control, key == kVK_ANSI_X { runNamed("Delete"); return true }
        if mode == .clipboard, flags == [.control, .shift], key == kVK_ANSI_X { runNamed("Delete All Unpinned"); return true }
        return false
    }

    private func runNamed(_ titles: String...) {
        actions().first { titles.contains($0.title) }?.run()
    }

    /// ⌥↑ / ⌥↓: to the first row of the previous / next section (or the list's ends without sections).
    private func jumpSection(_ direction: Int) {
        let rows = results.rows
        guard !rows.isEmpty else { return }
        let starts = rows.indices.filter { rows[$0].section != nil }
        let current = results.selected
        if direction > 0 {
            results.selected = starts.first { $0 > current } ?? rows.count - 1
        } else {
            let mine = starts.last { $0 <= current } ?? 0
            results.selected = mine < current ? mine : (starts.last { $0 < current } ?? 0)
        }
    }

    func move(_ delta: Int) {
        guard !results.rows.isEmpty else { return }
        results.selected = min(max(0, results.selected + delta), results.rows.count - 1)
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        // Keys are handled in handleKey before the field editor sees them; keep the fallbacks safe.
        switch selector {
        case #selector(NSResponder.insertNewline(_:)): runAction(0); return true
        case #selector(NSResponder.cancelOperation(_:)): hide(); return true
        default: return false
        }
    }
}

extension String {
    var capitalizedFirst: String { prefix(1).uppercased() + dropFirst() }
}
