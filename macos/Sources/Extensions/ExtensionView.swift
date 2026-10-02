// Turns a running extension's render tree into palette rows, grid tiles, detail text and actions.
//
// Node types come from Vicinae's @vicinae/api components (.examples/vicinae/src/typescript/api/src/api/components):
//   list / grid                 root; props isLoading, searchBarPlaceholder, navigationTitle, filtering,
//                               onSearchTextChange, searchText {value, eventCount}, onSelectionChange;
//                               grid also columns, aspectRatio (a number), fit, inset (grid.tsx:184-233)
//   list-section / grid-section title, subtitle; grid sections may override columns/aspectRatio/fit/inset
//   list-item / grid-item       title, subtitle, keywords, icon (list) / content (grid: image or {color}), accessories;
//                               children: action-panel, list-item-detail {markdown} > metadata
//   action-panel(-section|-submenu) / action   title, onAction (handler id), onSubmit (forms), shortcut, icon
//   dropdown / dropdown-section / dropdown-item   searchBarAccessory; onChange, value, defaultValue, storeValue
//   empty-view, detail {markdown} > metadata (metadata-label, metadata-link, tag-list > tag-item, metadata-separator)
//   form > text-field, password-field, text-area-field, checkbox-field, dropdown-field, date-picker-field, … (form.tsx)
// Grids draw in ExtGridView (ExtensionGrid.swift); forms and the preferences form are rows here
// (ExtensionForms.swift); detail text comes from ExtensionMarkdown.swift.

import AppKit

// MARK: - Model

struct ExtShortcut {
    let key: String
    let modifiers: [String]

    /// Raycast's named shortcuts (Keyboard.Shortcut.Common, keyboard.ts:100-116) with Raycast's macOS defaults.
    private static let common: [String: (String, [String])] = [
        "copy": ("c", ["cmd", "shift"]), "save": ("s", ["cmd"]), "duplicate": ("d", ["cmd"]), "edit": ("e", ["cmd"]),
        "move-down": ("arrowDown", ["cmd", "opt"]), "move-up": ("arrowUp", ["cmd", "opt"]), "new": ("n", ["cmd"]),
        "open": ("o", ["cmd"]), "open-with": ("o", ["cmd", "shift"]), "pin": ("p", ["cmd", "shift"]),
        "refresh": ("r", ["cmd"]), "remove": ("x", ["ctrl"]), "remove-all": ("x", ["ctrl", "shift"]),
    ]

    init(key: String, modifiers: [String]) {
        self.key = key
        self.modifiers = modifiers
    }

    init?(_ raw: Any?) {
        if let name = raw as? String, let c = Self.common[name] { key = c.0; modifiers = c.1; return }
        guard var dict = raw as? [String: Any] else { return nil }
        if let mac = dict["macOS"] as? [String: Any] { dict = mac } // cross-platform form {macOS, Windows}
        guard let k = dict["key"] as? String else { return nil }
        key = k
        modifiers = dict["modifiers"] as? [String] ?? []
    }

    private static let keyNames: [String: String] = [
        "return": "↵", "enter": "⌅", "tab": "⇥", "space": "Space", "backspace": "⌫", "delete": "⌦", "escape": "⎋",
        "arrowUp": "↑", "arrowDown": "↓", "arrowLeft": "←", "arrowRight": "→", "pageUp": "⇞", "pageDown": "⇟",
        "home": "↖", "end": "↘", "deleteForward": "⌦",
    ]

    var label: String {
        let order: [(String, String)] = [("ctrl", "⌃"), ("opt", "⌥"), ("option", "⌥"), ("alt", "⌥"), ("shift", "⇧"), ("cmd", "⌘")]
        let mods = order.filter { modifiers.contains($0.0) }.map(\.1).joined()
        return mods + (Self.keyNames[key] ?? key.uppercased())
    }

    func matches(_ event: NSEvent) -> Bool {
        let flags = event.modifierFlags.intersection([.command, .shift, .control, .option])
        var want: NSEvent.ModifierFlags = []
        for m in modifiers {
            switch m {
            case "cmd": want.insert(.command)
            case "shift": want.insert(.shift)
            case "ctrl": want.insert(.control)
            case "opt", "option", "alt": want.insert(.option)
            default: break
            }
        }
        // A shortcut without modifiers would swallow typing (or ↵); Raycast requires one too.
        guard !want.isEmpty, flags == want else { return false }
        let codes: [String: Int] = ["return": 36, "enter": 76, "tab": 48, "space": 49, "backspace": 51, "delete": 51, "escape": 53, "deleteForward": 117,
                                    "arrowLeft": 123, "arrowRight": 124, "arrowDown": 125, "arrowUp": 126, ",": 43]
        if let code = codes[key] { return Int(event.keyCode) == code }
        return event.charactersIgnoringModifiers?.lowercased() == key.lowercased()
    }
}

struct ExtAction {
    let title: String
    let handler: String?
    let shortcut: ExtShortcut?
    let icon: Any?
    var onSubmit: String? = nil // Action.SubmitForm: called with the form's values
    var submenu: [ExtAction]? = nil // ActionPanel.Submenu: ↵ opens its actions as a list
    var onOpen: String? = nil
}

/// How a grid section lays out its tiles (Raycast's Grid columns / aspectRatio / fit / inset).
struct ExtGridStyle {
    var columns = 5
    var aspect: CGFloat = 1 // width / height
    var fill = false // fit: "fill" crops to the tile, "contain" (default) fits inside it
    var inset: CGFloat = 0 // fraction of the tile left empty around the content

    func overridden(by node: ExtNode) -> ExtGridStyle {
        var s = self
        if let c = (node["columns"] as? NSNumber)?.intValue, c > 0 { s.columns = min(c, 8) }
        if let a = (node["aspectRatio"] as? NSNumber)?.doubleValue, a > 0 { s.aspect = CGFloat(a) }
        if let f = node.string("fit") { s.fill = f == "fill" }
        if let i = node.string("inset") { s.inset = ["zero": 0, "small": 0.08, "medium": 0.16, "large": 0.24][i] ?? s.inset }
        return s
    }
}

struct ExtItem {
    let id: String
    let title: String
    let subtitle: String
    let keywords: [String]
    let icon: Any?
    let accessory: String
    let actions: [ExtAction]
    let detail: String?
    let section: String?
    var detailMetadata: [ExtMetaEntry] = []
    var hasDetail = false
    var grid: ExtGridStyle? = nil
    /// Lowercased search fields, made once when the view arrives (off the main thread), not per keystroke.
    var search: SearchKey? = nil

    struct SearchKey {
        let title: String, titleWords: [String], keywords: [String], subtitle: String
        init(_ item: ExtItem) {
            title = item.title.lowercased()
            titleWords = title.split { !$0.isLetter && !$0.isNumber }.map(String.init)
            keywords = item.keywords.map { $0.lowercased() }
            subtitle = item.subtitle.lowercased()
        }
    }
}

struct ExtDropdown {
    let onChange: String?
    let items: [(title: String, value: String)]
    let value: String?
    let defaultValue: String?
    let storeValue: Bool
    let tooltip: String?
}

/// One view of the extension's navigation stack, flattened for the palette.
struct ExtScreen {
    var kind = "loading" // list | grid | detail | form | loading | …
    var isLoading = false
    var placeholder: String?
    var navigationTitle: String?
    var onSearchTextChange: String?
    var filtering: Bool?
    var searchText: (value: String, count: Int)?
    var onSelectionChange: String?
    var dropdown: ExtDropdown?
    var items: [ExtItem] = []
    var rootActions: [ExtAction] = []
    var emptyActions: [ExtAction] = []
    var emptyView: (title: String, description: String, icon: Any?)?
    var markdown: String?
    var metadata: [ExtMetaEntry] = []
    var fields: [ExtFormField] = []
    var isShowingDetail = false
    var loadMore: String?
    var hasMore = false
    var grid = ExtGridStyle()

    init() {}

    init(_ root: ExtNode) {
        kind = root.type
        isLoading = root.bool("isLoading") ?? false
        placeholder = root.string("searchBarPlaceholder")
        navigationTitle = root.string("navigationTitle")
        onSearchTextChange = root.string("onSearchTextChange")
        filtering = root.bool("filtering")
        if let st = root["searchText"] as? [String: Any], let v = st["value"] as? String { searchText = (v, st["eventCount"] as? Int ?? 0) }
        onSelectionChange = root.string("onSelectionChange")
        isShowingDetail = root.bool("isShowingDetail") ?? false
        loadMore = root.string("paginationOnLoadMore")
        hasMore = root.bool("paginationHasMore") ?? false
        markdown = root.string("markdown")
        if kind == "grid" { grid = ExtGridStyle().overridden(by: root) }
        let isGrid = kind == "grid"
        for child in root.children {
            switch child.type {
            case "list-section", "grid-section":
                var header = child.string("title") ?? ""
                if let sub = child.string("subtitle"), !sub.isEmpty { header += header.isEmpty ? sub : "  ·  \(sub)" }
                let style = isGrid ? grid.overridden(by: child) : nil
                items += child.children.compactMap { Self.item($0, section: header, grid: style) }
            case "list-item", "grid-item":
                if let item = Self.item(child, section: nil, grid: isGrid ? grid : nil) { items.append(item) }
            case "dropdown":
                dropdown = Self.dropdown(child)
            case "action-panel":
                rootActions = Self.actions(child)
            case "empty-view":
                emptyView = (child.string("title") ?? "No results", child.string("description") ?? "", child["icon"])
                if let panel = child.child("action-panel") { emptyActions = Self.actions(panel) }
            case "metadata":
                metadata = ExtMetaEntry.parse(child)
            default:
                if kind == "form", let field = ExtFormField(child) { fields.append(field) }
            }
        }
    }

    private static func item(_ node: ExtNode, section: String?, grid: ExtGridStyle?) -> ExtItem? {
        guard node.type == "list-item" || node.type == "grid-item" else { return nil }
        let accessories = (node["accessories"] as? [[String: Any]] ?? []).compactMap { a -> String? in
            for key in ["text", "tag"] {
                if let s = a[key] as? String { return s }
                if let d = a[key] as? [String: Any], let v = d["value"] as? String { return v }
            }
            if let date = a["date"] as? String { return ExtScreen.relativeDate(date) }
            if let d = a["date"] as? [String: Any], let v = d["value"] as? String { return ExtScreen.relativeDate(v) }
            return nil
        }
        var accessory = accessories.joined(separator: "  ")
        if accessory.isEmpty, let tip = (node["accessory"] as? [String: Any])?["tooltip"] as? String { accessory = tip }
        let title = node.string("title") ?? node.string("tooltip") ?? ""
        let detail = node.child("list-item-detail")
        var item = ExtItem(id: node.string("id") ?? UUID().uuidString, title: title, subtitle: node.string("subtitle") ?? "",
                           keywords: node["keywords"] as? [String] ?? [], icon: node.type == "grid-item" ? node["content"] : node["icon"],
                           accessory: accessory, actions: node.child("action-panel").map(actions) ?? [],
                           detail: detail?.string("markdown"), section: section)
        item.detailMetadata = ExtMetaEntry.parse(detail?.child("metadata"))
        item.hasDetail = detail != nil
        item.grid = grid
        item.search = ExtItem.SearchKey(item)
        return item
    }

    /// Accessory dates arrive as ISO strings: show them the way Raycast does ("3h", "2d").
    static func relativeDate(_ iso: String) -> String? {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        guard let date = f.date(from: iso) ?? ISO8601DateFormatter().date(from: iso) else { return nil }
        let s = Date().timeIntervalSince(date)
        switch abs(s) {
        case ..<60: return "now"
        case ..<3600: return "\(Int(abs(s) / 60))m"
        case ..<86400: return "\(Int(abs(s) / 3600))h"
        case ..<(86400 * 30): return "\(Int(abs(s) / 86400))d"
        default: return date.formatted(.dateTime.month(.abbreviated).day().year())
        }
    }

    /// Flattens an action panel: sections become runs of actions; a submenu is one action whose
    /// children open as a list (and its onOpen fires then).
    static func actions(_ panel: ExtNode) -> [ExtAction] {
        var out: [(action: ExtAction, section: String?)] = []
        func walk(_ n: ExtNode, section: String?) {
            for c in n.children {
                switch c.type {
                case "action":
                    out.append((ExtAction(title: c.string("title") ?? "Action", handler: c.string("onAction"), shortcut: ExtShortcut(c["shortcut"]),
                                          icon: c["icon"], onSubmit: c.string("onSubmit")), section))
                case "action-panel-section": walk(c, section: c.string("title") ?? section)
                case "action-panel-submenu":
                    out.append((ExtAction(title: c.string("title") ?? "More", handler: nil, shortcut: ExtShortcut(c["shortcut"]), icon: c["icon"],
                                          submenu: actions(c), onOpen: c.string("onOpen")), section))
                default: break
                }
            }
        }
        walk(panel, section: nil)
        // The ⌘K panel has no section headers: tell same-named actions apart by their section.
        var counts: [String: Int] = [:]
        for o in out { counts[o.action.title, default: 0] += 1 }
        return out.map { o in
            guard counts[o.action.title, default: 0] > 1, let s = o.section, !s.isEmpty, s != o.action.title else { return o.action }
            var a = o.action
            a = ExtAction(title: "\(a.title) (\(s))", handler: a.handler, shortcut: a.shortcut, icon: a.icon, onSubmit: a.onSubmit, submenu: a.submenu, onOpen: a.onOpen)
            return a
        }
    }

    private static func dropdown(_ node: ExtNode) -> ExtDropdown {
        var items: [(String, String)] = []
        func walk(_ n: ExtNode) {
            for c in n.children {
                if c.type == "dropdown-item", let v = c.string("value") { items.append((c.string("title") ?? v, v)) }
                if c.type == "dropdown-section" { walk(c) }
            }
        }
        walk(node)
        return ExtDropdown(onChange: node.string("onChange"), items: items, value: node.string("value"), defaultValue: node.string("defaultValue"),
                           storeValue: node.bool("storeValue") ?? false, tooltip: node.string("tooltip") ?? node.string("placeholder"))
    }
}

// MARK: - Controller

/// Main-thread state for one running extension command. The palette asks it for rows and
/// actions and forwards typing, selection, dropdown changes and navigation to the extension.
final class ExtensionView {
    let host: ExtensionHost
    var title: String {
        if let p = prefsForm { return p.arguments ? host.command.title : "\(host.ext.title) Preferences" }
        return current?.navigationTitle ?? host.command.title
    }

    private(set) var stack: [ExtScreen] = []
    private var nodes: [ExtNode?] = []
    private var queries: [String] = [""]
    private(set) var visible: [ExtItem] = []
    private var searchEvents = 0
    private var pendingReset = false
    private(set) var failure: String?
    private var dropdownValues: [Int: String] = [:] // per stack depth
    private var lastSelectionID: String?
    private var loadMoreRequested = false
    private var rowIcons: [String: NSImage?] = [:] // by item id; parsing image specs costs ~20 µs a row
    /// Bumped whenever the visible items change (grid layout and detail caches key on it).
    private(set) var generation = 0
    private var detailCache: (key: String, text: NSAttributedString)?
    private var imagesVersion = 0

    // Forms (ExtensionForms.swift).
    var formValues: [Int: [String: Any]] = [:] // per stack depth; the preferences form uses -1
    var formCounts: [Int: [String: Int]] = [:] // onChange event counts of text fields
    var editing: FormEdit?
    var picker: FormPick?
    var actionMenu: ActionMenu?
    var overlayQuery = ""
    var prefsForm: PrefsForm?
    var selectedIndex = 0
    var preferredSelection: Int?
    var secureEditor: NSSecureTextField?
    var secureObserver: NSObjectProtocol?
    /// The palette's search field, so password fields can be edited in a secure field laid over it.
    weak var searchField: NSTextField?

    /// The palette redraws; `true` means the selection should go back to the top.
    var onChange: (_ resetSelection: Bool) -> Void = { _ in }

    deinit { removeSecureEditor() }

    init(host: ExtensionHost) {
        self.host = host
        host.onRender = { [weak self] in self?.rendered($0) }
        host.onFailure = { [weak self] message in
            guard let self else { return }
            self.failure = message
            ExtensionHost.log("[\(host.ext.name)/\(host.command.name)] \(message)")
            self.onChange(true)
        }
        host.onPopView = { [weak self] in self?.popView() }
        host.onSetSearchText = { [weak self] text in
            guard let self else { return }
            self.queries[self.queries.count - 1] = text
            self.applyFilter()
            self.onChange(true)
        }
        host.onNeedsPreferences = { [weak self] _ in self?.showPreferences(after: .launch, blocked: true) }
        host.onOpenPreferences = { [weak self] in self?.showPreferences(after: .relaunch) }
        host.onToastActionsChanged = { [weak self] in self?.onChange(false) }
        ExtMarkdown.onImageLoaded = { [weak self] in
            guard let self else { return }
            self.imagesVersion += 1
            self.onChange(false)
        }
    }

    var current: ExtScreen? { stack.last }
    var query: String { overlayActive ? overlayQuery : (queries.last ?? "") }
    var hasRendered: Bool { host.renderCount > 0 }
    var isLoading: Bool { failure == nil && prefsForm == nil && (!hasRendered || showingCached || current?.isLoading == true) }
    var canPop: Bool { stack.count > 1 || editing != nil || picker != nil || actionMenu != nil || prefsForm != nil }
    var placeholder: String {
        if let editing { return editing.field.placeholder ?? editing.field.title }
        if let picker { return "Choose \(picker.field.title)…" }
        if let menu = actionMenu { return "Search \(menu.path.last ?? "actions")…" }
        if activeForm != nil { return "↵ edits the selected field" }
        if current?.kind == "detail" { return "" } // Raycast's Detail has no search bar
        let title = host.command.title
        return current?.placeholder ?? (title.hasPrefix("Search") ? "\(title)…" : "Search \(title)…")
    }
    var isDetailView: Bool { !overlayActive && current?.kind == "detail" }
    var showsSideDetail: Bool { !overlayActive && current?.kind == "list" && current?.isShowingDetail == true }
    var isGrid: Bool { current?.kind == "grid" }
    /// Draw tiles instead of rows: a grid view with nothing laid over it (an empty grid draws its message).
    var showsGrid: Bool { isGrid && !overlayActive && failure == nil }

    private var localFiltering: Bool { current?.filtering ?? (current?.onSearchTextChange == nil) }

    /// The palette should select this row after a reset (set when a form edit ends).
    func takePreferredSelection() -> Int? {
        defer { preferredSelection = nil }
        return preferredSelection
    }

    // MARK: Rendering

    /// True while the cached render from last time is on screen (no live handlers yet).
    private(set) var showingCached = false

    func showCached(_ root: ExtNode) {
        rendered([root], cached: true)
        showingCached = true
    }

    private static let traceRenders = ProcessInfo.processInfo.environment["BP_RENDER_TRACE"] != nil
    private let createdAt = CACurrentMediaTime()

    private func rendered(_ views: [ExtNode?], cached: Bool = false) {
        if Self.traceRenders, let root = views.last ?? nil {
            root.prepare()
            let s = root.screen ?? ExtScreen()
            FileHandle.standardError.write(String(format: "[render] +%.0fms cached=%d views=%d kind=%@ loading=%d items=%d\n",
                                                  (CACurrentMediaTime() - createdAt) * 1000, cached ? 1 : 0, views.count, s.kind, s.isLoading ? 1 : 0, s.items.count).data(using: .utf8)!)
        }
        let wasCached = showingCached
        // Last session's rows stay up until the live view has something to show: most extensions
        // first render an empty "loading" view while they fetch, which would blank the list for seconds.
        if wasCached, !cached, views.count == 1, let root = views[0] {
            root.prepare()
            if root.screen?.isLoading == true, root.screen?.items.isEmpty == true { return }
        }
        showingCached = false
        let oldCount = stack.count
        let firstLive = !cached && (wasCached || oldCount == 0)
        let oldKind = stack.first?.kind
        var screens: [ExtScreen] = []
        for (i, node) in views.enumerated() {
            if i < nodes.count, let node, nodes[i] === node, i < stack.count { screens.append(stack[i]); continue } // unchanged view
            guard let node else { screens.append(ExtScreen()); continue }
            node.prepare()
            screens.append(node.screen ?? ExtScreen(node))
        }
        nodes = views
        stack = screens
        rowIcons.removeAll(keepingCapacity: true)
        // First render, push or pop. The live render replacing the cached one keeps the selection and scroll.
        let reset = pendingReset || stack.count != oldCount || (wasCached && stack.first?.kind != oldKind)
        pendingReset = false
        if stack.count != oldCount { endOverlays(keepPrefs: true) }
        // One search text per view: a pushed view starts empty, a popped one is forgotten.
        let n = max(stack.count, 1)
        queries = queries.count > n ? Array(queries.prefix(n)) : queries + Array(repeating: "", count: n - queries.count)
        let depth = stack.count - 1
        if let screen = current {
            // Text typed before the first render still reaches onSearchTextChange (as Vicinae does).
            if firstLive, !(queries.last ?? "").isEmpty, let h = screen.onSearchTextChange {
                searchEvents += 1
                host.activate(h, [queries.last ?? "", searchEvents])
            }
            // A controlled search bar: accept the extension's text unless the user has typed since.
            if let st = screen.searchText, st.count >= searchEvents, st.value != queries[depth] { queries[depth] = st.value }
            // First time a dropdown appears: resolve its value and tell the extension
            // (same order as Vicinae's host: value, remembered, defaultValue, first item).
            if !cached, let dd = screen.dropdown, dropdownValues[depth] == nil {
                let stored = dd.storeValue ? storedDropdown : nil
                let valid = { (v: String?) in v.flatMap { v in dd.items.contains { $0.value == v } ? v : nil } }
                if let v = dd.value ?? valid(stored) ?? dd.defaultValue ?? dd.items.first?.value {
                    dropdownValues[depth] = v
                    if let h = dd.onChange { host.activate(h, [v]) }
                }
            } else if let dd = screen.dropdown, let v = dd.value { dropdownValues[depth] = v }
            if screen.kind == "form" { syncFormValues(screen.fields, key: depth) }
        }
        loadMoreRequested = false
        applyFilter()
        if reset { lastSelectionID = nil }
        onChange(reset)
    }

    /// Back to a clean slate before a relaunch (new preferences).
    func resetForRelaunch() {
        stack = []
        nodes = []
        queries = [""]
        visible = []
        dropdownValues = [:]
        formValues = [:]
        formCounts = [:]
        failure = nil
        lastSelectionID = nil
        searchEvents = 0
        generation += 1
    }

    // MARK: Search

    /// Called on every palette refresh with the field's text.
    func setQuery(_ text: String) {
        if overlayActive { overlayQueryChanged(text); return }
        guard text != query else { return }
        if Self.traceRenders { FileHandle.standardError.write(String(format: "[query] +%.0fms %@ local=%d\n", (CACurrentMediaTime() - createdAt) * 1000, text, localFiltering ? 1 : 0).data(using: .utf8)!) }
        queries[queries.count - 1] = text
        if !showingCached, let h = current?.onSearchTextChange { // cached rows: the live render sends it
            searchEvents += 1
            host.activate(h, [text, searchEvents])
            if !localFiltering { pendingReset = true }
        }
        applyFilter()
    }

    // MARK: Pins (⌘⇧P on an item): first in the command's list, under "Pinned"

    private var pinKey: String { ExtensionRegistry.action(host.ext, host.command) }
    private func pinID(_ item: ExtItem) -> String { item.id.isEmpty ? item.title : item.id }
    private func isPinned(_ item: ExtItem) -> Bool { Settings.shared.data.extensionPins[pinKey]?.contains(pinID(item)) == true }

    func togglePin(_ item: ExtItem) {
        var pins = Settings.shared.data.extensionPins[pinKey] ?? []
        if let i = pins.firstIndex(of: pinID(item)) { pins.remove(at: i) } else { pins.append(pinID(item)) }
        Settings.shared.data.extensionPins[pinKey] = pins.isEmpty ? nil : pins
        applyFilter()
        onChange(false)
    }

    /// Pinned items of the command's first view move to the top, in the order they were pinned.
    private func withPinsFirst(_ items: [ExtItem]) -> [ExtItem] {
        guard stack.count == 1, let pins = Settings.shared.data.extensionPins[pinKey], !pins.isEmpty else { return items }
        let pinned = items.filter(isPinned).sorted { (pins.firstIndex(of: pinID($0)) ?? 0) < (pins.firstIndex(of: pinID($1)) ?? 0) }
        guard !pinned.isEmpty else { return items }
        let moved = pinned.map { p in
            var copy = ExtItem(id: p.id, title: p.title, subtitle: p.subtitle, keywords: p.keywords, icon: p.icon, accessory: p.accessory,
                               actions: p.actions, detail: p.detail, section: "Pinned")
            copy.detailMetadata = p.detailMetadata
            copy.hasDetail = p.hasDetail
            copy.grid = p.grid
            copy.search = p.search
            return copy
        }
        return moved + items.filter { !isPinned($0) }
    }

    private func applyFilter() {
        generation += 1
        defer { visible = withPinsFirst(visible) }
        let items = current?.items ?? []
        let words = (queries.last ?? "").lowercased().split(separator: " ").map(String.init)
        guard localFiltering, !words.isEmpty else { visible = items; return }
        // Raycast-style: match title, subtitle and keywords; rank inside each section, keep section order.
        var scored: [(Int, Int, ExtItem)] = [] // (section order, -score, item)
        var sectionOrder: [String: Int] = [:]
        for item in items {
            guard let score = Self.score(item, words) else { continue }
            let s = sectionOrder[item.section ?? ""] ?? { sectionOrder[item.section ?? ""] = sectionOrder.count; return sectionOrder.count - 1 }()
            scored.append((s, -score, item))
        }
        visible = scored.enumerated().sorted { a, b in
            (a.element.0, a.element.1, a.offset) < (b.element.0, b.element.1, b.offset)
        }.map(\.element.2)
    }

    private static func score(_ item: ExtItem, _ words: [String]) -> Int? {
        let key = item.search ?? ExtItem.SearchKey(item)
        let (title, titleWords, keywords, subtitle) = (key.title, key.titleWords, key.keywords, key.subtitle)
        var total = 0
        for w in words {
            if title == w { total += 100 }
            else if title.hasPrefix(w) { total += 80 }
            else if titleWords.contains(where: { $0.hasPrefix(w) }) { total += 60 }
            else if title.contains(w) { total += 40 }
            else if keywords.contains(where: { $0.hasPrefix(w) }) { total += 30 }
            else if keywords.contains(where: { $0.contains(w) }) { total += 20 }
            else if subtitle.contains(w) { total += 10 }
            else { return nil }
        }
        return total
    }

    // MARK: Rows and actions

    func rows() -> [Row] {
        if let overlay = overlayRows() { return overlay }
        if let failure { return [Row(title: failure, subtitle: "", icon: Icons.symbol("exclamationmark.triangle"))] }
        guard let screen = current else { return [] }
        if screen.kind == "detail" { return [] }
        if visible.isEmpty {
            if screen.isLoading { return [] }
            let empty = screen.emptyView
            return [Row(title: empty?.title ?? (query.isEmpty ? "Nothing here" : "No results"), subtitle: empty?.description ?? "",
                        icon: ExtIcons.image(empty?.icon, assets: host.ext.assets) ?? Icons.symbol("magnifyingglass"))]
        }
        var rows: [Row] = []
        rows.reserveCapacity(visible.count)
        var lastSection: String?? = .none
        let grid = showsGrid // tiles draw their own (bigger) images
        for item in visible {
            var icon: NSImage?
            if grid {
                icon = nil
            } else if let cached = rowIcons[item.id] {
                icon = cached
            } else {
                icon = ExtIcons.image(item.icon, assets: host.ext.assets)
                rowIcons[item.id] = icon
            }
            var row = Row(title: item.title, subtitle: item.subtitle, accessory: item.accessory, icon: icon)
            if lastSection != .some(item.section) {
                if let s = item.section, !s.isEmpty { row.section = s }
                lastSection = .some(item.section)
            }
            rows.append(row)
        }
        return rows
    }

    func item(at index: Int) -> ExtItem? { !overlayActive && visible.indices.contains(index) ? visible[index] : nil }

    func extActions(at index: Int) -> [ExtAction] {
        if let item = item(at: index) { return item.actions }
        guard let screen = current, failure == nil else { return [] }
        return visible.isEmpty && !screen.emptyActions.isEmpty ? screen.emptyActions : screen.rootActions
    }

    /// ↵ runs the first action, ⌘↵ the second; the rest show their own shortcuts in ⌘K.
    /// Every command also gets "Configure Extension" (⌘⇧,) at the end.
    func actions(at index: Int) -> [PaletteAction] {
        if showingCached { return [] } // last session's rows: their handlers belong to a process that's gone
        if let overlay = overlayActions(at: index) { return overlay }
        let own = extActions(at: index)
        let itemID = item(at: index)?.id
        var list = own.enumerated().map { i, a in
            let label = i == 0 ? "↵" : i == 1 ? "⌘↵" : a.shortcut?.label ?? ""
            return PaletteAction(title: a.submenu == nil ? a.title : a.title + " ›", shortcut: label) { [weak self] in self?.run(a, itemID: itemID) }
        }
        // The current toast's actions (Toast.primaryAction / secondaryAction), after the item's own.
        list += host.toastActions.map { t in PaletteAction(title: t.title, shortcut: t.shortcut?.label ?? "") { [weak self] in self?.host.runToastAction(t) } }
        // Action.OpenExtensionPreferences already lands on our preferences form.
        if let item = item(at: index), current?.kind == "list" || current?.kind == "grid", stack.count == 1 {
            let pinned = isPinned(item)
            list.append(PaletteAction(title: pinned ? "Unpin" : "Pin to Top", shortcut: "⌘⇧P") { [weak self] in self?.togglePin(item) })
        }
        if !own.contains(where: { $0.title == "Configure Extension" }) { list.append(configureAction) }
        return list
    }

    private static let configureShortcut = ExtShortcut(key: ",", modifiers: ["cmd", "shift"])

    var configureAction: PaletteAction {
        PaletteAction(title: "Configure Extension", shortcut: Self.configureShortcut.label) { [weak self] in self?.showPreferences(after: .relaunch) }
    }

    /// An action whose own shortcut (e.g. ⌘T) matches the key event.
    func action(matching event: NSEvent, at index: Int) -> PaletteAction? {
        if Self.configureShortcut.matches(event) { return configureAction }
        if overlayActive { return nil }
        if let t = host.toastActions.first(where: { $0.shortcut?.matches(event) == true }) {
            return PaletteAction(title: t.title, shortcut: t.shortcut?.label ?? "") { [weak self] in self?.host.runToastAction(t) }
        }
        guard let a = extActions(at: index).first(where: { $0.shortcut?.matches(event) == true }) else { return nil }
        let itemID = item(at: index)?.id
        return PaletteAction(title: a.title, shortcut: a.shortcut?.label ?? "") { [weak self] in self?.run(a, itemID: itemID) }
    }

    func run(_ action: ExtAction, itemID: String? = nil) {
        if action.submenu != nil { openActionMenu(action, itemID: itemID); return }
        if let submit = action.onSubmit {
            if let h = action.handler { host.activate(h) }
            host.activate(submit, [formSubmission(key: stack.count - 1)])
            return
        }
        guard let h = action.handler else { HUD.show("\(action.title) isn't supported yet"); return }
        host.activate(h)
    }

    /// The list's onSelectionChange and pagination; called when the palette's selection moves.
    func selectionChanged(to index: Int) {
        if activeForm != nil, editing == nil, picker == nil, actionMenu == nil { selectedIndex = index }
        guard !overlayActive, let screen = current else { return }
        if let item = item(at: index), item.id != lastSelectionID {
            lastSelectionID = item.id
            if let h = screen.onSelectionChange { host.activate(h, [item.id]) }
        }
        if screen.hasMore, let h = screen.loadMore, !loadMoreRequested, index >= visible.count - 5 {
            loadMoreRequested = true
            host.activate(h)
        }
    }

    func detailMarkdown(at index: Int) -> String? { item(at: index)?.detail }

    /// The Detail view's (or the selected item's) markdown and metadata, for the palette's DetailView.
    func detailAttributed(at index: Int, width: CGFloat) -> NSAttributedString {
        let key = "\(generation):\(index):\(imagesVersion):\(Int(width))"
        if let cache = detailCache, cache.key == key { return cache.text }
        let text: NSAttributedString
        if isDetailView, let screen = current {
            // Full-width Detail: metadata in a column on the right, as in Raycast.
            text = ExtMarkdown.render(screen.markdown, metadata: screen.metadata, assets: host.ext.assets, width: width, sideBySide: width > 500)
        } else if let item = item(at: index) {
            text = ExtMarkdown.render(item.detail, metadata: item.detailMetadata, assets: host.ext.assets, width: width)
        } else {
            text = NSAttributedString()
        }
        detailCache = (key, text)
        return text
    }

    /// A grid tile's image at `side` points.
    func gridImage(_ item: ExtItem, side: CGFloat) -> NSImage? {
        ExtIcons.image(item.icon, assets: host.ext.assets, size: side)
    }

    // MARK: Dropdown

    var dropdownValue: String? { dropdownValues[stack.count - 1] }

    var dropdownLabel: String? {
        guard !overlayActive, let dd = current?.dropdown, let v = dropdownValue else { return nil }
        return dd.items.first { $0.value == v }?.title ?? v
    }

    /// ⇥ / ⇧⇥ move through the search-bar dropdown (or the options of a form dropdown).
    @discardableResult
    func cycleDropdown(_ delta: Int) -> Bool {
        if activeForm != nil { return cycleFormField(delta) }
        guard !overlayActive, let dd = current?.dropdown, !dd.items.isEmpty else { return false }
        let i = dd.items.firstIndex { $0.value == dropdownValue } ?? 0
        return selectDropdown(dd.items[(i + delta + dd.items.count) % dd.items.count].value)
    }

    /// Sets the dropdown and fires its onChange handler.
    @discardableResult
    func selectDropdown(_ next: String) -> Bool {
        guard let dd = current?.dropdown, dd.items.contains(where: { $0.value == next }) else { return false }
        dropdownValues[stack.count - 1] = next
        if dd.storeValue { storedDropdown = next }
        if let h = dd.onChange { host.activate(h, [next]) }
        pendingReset = true
        onChange(false)
        return true
    }

    func storedState(_ key: String) -> String? { ExtensionRegistry.state(host.ext.name)[key] }

    func storeState(_ key: String, _ value: String?) { ExtensionRegistry.setState(host.ext.name, key, value) }

    private var storedDropdown: String? {
        get { storedState("dropdown.\(host.command.name)") }
        set { storeState("dropdown.\(host.command.name)", newValue) }
    }

    // MARK: Navigation

    /// Esc / ⌫ in a pushed view, or the extension's own pop(): drop the top view and tell the extension.
    /// With a form edit, option picker or the preferences form open, this closes that instead.
    func popView() {
        if closeOverlay() { return }
        guard stack.count > 1 else { return }
        host.viewPopped()
        stack.removeLast()
        nodes.removeLast()
        dropdownValues[stack.count] = nil
        formValues[stack.count] = nil
        rowIcons.removeAll()
        queries = Array(queries.prefix(stack.count))
        applyFilter()
        onChange(true)
    }

    var footer: String {
        if let hint = overlayFooter { return hint }
        var parts = [title]
        if let d = dropdownLabel { parts.append("\(d)  (⇥ to change)") }
        if isLoading { parts.append("Loading…") }
        if isGrid, !visible.isEmpty { parts.append("\(visible.count) items") }
        return parts.joined(separator: "  ·  ")
    }
}

// MARK: - Icons

/// Extension images: http(s) URLs (fetched lazily when a row is drawn, cached on disk), files in
/// the extension's assets folder (with Raycast's name@dark.ext variants), absolute paths, data:
/// URIs, file icons, and Raycast's built-in Icon names mapped to SF Symbols.
enum ExtIcons {
    static var onLoaded: () -> Void = {}
    static let size: CGFloat = 24

    private static var cache: [String: NSImage] = [:]
    private static var remote: [String: NSImage] = [:] // url → rasterized
    private static var failed: Set<String> = []
    private static var inFlight: Set<String> = []
    private static var redrawScheduled = false
    private static let dir: URL = {
        let d = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appendingPathComponent("BetterPalette/ext-icons")
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }()
    private static let session: URLSession = {
        let c = URLSessionConfiguration.ephemeral // no cookies
        c.timeoutIntervalForRequest = 10
        c.httpMaximumConnectionsPerHost = 6
        c.httpAdditionalHeaders = ["User-Agent": "BetterPalette"]
        return URLSession(configuration: c)
    }()

    static func image(_ spec: Any?, assets: URL, size: CGFloat = size) -> NSImage? {
        guard var spec else { return nil }
        if let d = spec as? [String: Any], d["source"] == nil, d["fileIcon"] == nil, let v = d["value"] { spec = v } // {value, tooltip}
        if let s = spec as? String { return resolve(light: s, dark: s, tint: nil, assets: assets, size: size) }
        guard let d = spec as? [String: Any] else { return nil }
        if let path = d["fileIcon"] as? String { return Icons.file((path as NSString).expandingTildeInPath) }
        let tint = color(d["tintColor"])
        if let (l, dk) = sources(d["source"]), let img = resolve(light: l, dark: dk, tint: tint, assets: assets, size: size) { return img }
        if let (l, dk) = sources(d["fallback"]) { return resolve(light: l, dark: dk, tint: tint, assets: assets, size: size) }
        return nil
    }

    private static func sources(_ any: Any?) -> (String, String)? {
        guard let src = any as? [String: Any] else { return (any as? String).map { ($0, $0) } }
        if let raw = src["raw"] as? String { return (raw, raw) }
        // {themed: {light, dark}} from Vicinae's serializer; a raw Raycast ImageLike (MenuBarExtra props) has {light, dark}.
        if let t = src["themed"] as? [String: Any] ?? (src["light"] != nil || src["dark"] != nil ? src : nil) {
            let light = t["light"] as? String ?? t["dark"] as? String
            let dark = t["dark"] as? String ?? light
            if let light, let dark { return (light, dark) }
        }
        return nil
    }

    private static func resolve(light: String, dark: String, tint: NSColor?, assets: URL, size: CGFloat) -> NSImage? {
        if light.hasPrefix("http://") || light.hasPrefix("https://") { return lazyRemote(light: light, dark: dark, size: size) }
        if light.hasPrefix("data:") { // themed data: URIs (unicode-symbols draws light and dark SVGs)
            guard let l = dataURI(light, size: size) else { return nil }
            guard dark != light, let d = dataURI(dark, size: size) else { return l }
            return themed(l, d, size: size)
        }
        let isFile = light.hasPrefix("/") || light.hasPrefix("~")
        let ext = (light as NSString).pathExtension.lowercased()
        if isFile || ["png", "svg", "jpg", "jpeg", "gif", "webp", "icns", "tiff", "pdf", "heic"].contains(ext) {
            let lightURL = isFile ? URL(fileURLWithPath: (light as NSString).expandingTildeInPath) : assets.appendingPathComponent(light)
            var darkURL = dark == light ? lightURL : (dark.hasPrefix("/") ? URL(fileURLWithPath: dark) : assets.appendingPathComponent(dark))
            if dark == light, !isFile { // Raycast convention: icon@dark.png next to icon.png
                let alt = assets.appendingPathComponent((light as NSString).deletingPathExtension + "@dark." + ext)
                if FileManager.default.fileExists(atPath: alt.path) { darkURL = alt }
            }
            let l = localImage(lightURL, size: size), d = darkURL == lightURL ? l : localImage(darkURL, size: size)
            guard let l else { return d }
            guard let d, d !== l else { return l }
            return themed(l, d, size: size)
        }
        // Emoji and other text used as an image (Grid content "😀", accessory icons).
        if light.unicodeScalars.contains(where: { !$0.isASCII }) { return glyph(light, size: size) }
        return symbol(light, tint: tint, size: size)
    }

    private static func glyph(_ text: String, size: CGFloat, scale: CGFloat = 0.78) -> NSImage {
        let key = "glyph:\(text):\(Int(size)):\(scale)"
        if let hit = cache[key] { return hit }
        let font = NSFont.systemFont(ofSize: size * scale)
        let img = NSImage(size: NSSize(width: size, height: size), flipped: false) { rect in
            let attrs: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: NSColor.labelColor]
            let s = (text as NSString).size(withAttributes: attrs)
            let k = min(1, rect.width / max(s.width, 1))
            if k < 1 {
                let small: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: font.pointSize * k), .foregroundColor: NSColor.labelColor]
                let s2 = (text as NSString).size(withAttributes: small)
                (text as NSString).draw(at: NSPoint(x: rect.midX - s2.width / 2, y: rect.midY - s2.height / 2), withAttributes: small)
            } else {
                (text as NSString).draw(at: NSPoint(x: rect.midX - s.width / 2, y: rect.midY - s.height / 2), withAttributes: attrs)
            }
            return true
        }
        cache[key] = img
        return img
    }

    // MARK: Full-size images (markdown)

    private static var full: [String: NSImage] = [:]
    private static var fullInFlight: Set<String> = []

    /// An image at its own size for a markdown body: asset file, absolute path, data: URI or
    /// http(s) URL. Remote ones return nil until fetched, then `loaded` runs once on the main queue.
    static func fullImage(_ src: String, assets: URL, loaded: @escaping () -> Void) -> NSImage? {
        if let hit = full[src] { return hit }
        if full.count > 32 { full.removeAll() } // detail views only need a handful at a time
        var image: NSImage?
        if src.hasPrefix("http://") || src.hasPrefix("https://") {
            guard let url = URL(string: src), let host = url.host, !failed.contains(src) else { return nil }
            let file = dir.appendingPathComponent(cacheName(src))
            if let data = try? Data(contentsOf: file) { image = NSImage(data: decodable(data)) }
            if image == nil {
                guard !Favicons.isPrivate(host), !fullInFlight.contains(src) else { return nil }
                fullInFlight.insert(src)
                session.dataTask(with: url) { data, response, _ in
                    let ok = (response as? HTTPURLResponse)?.statusCode == 200
                    DispatchQueue.main.async {
                        fullInFlight.remove(src)
                        guard ok, let data, let img = NSImage(data: decodable(data)), img.isValid else { failed.insert(src); return }
                        try? data.write(to: file, options: .atomic)
                        full[src] = img
                        loaded()
                    }
                }.resume()
                return nil
            }
        } else if src.hasPrefix("data:") {
            if let comma = src.firstIndex(of: ","), src[..<comma].hasSuffix(";base64"),
               let data = Data(base64Encoded: String(src[src.index(after: comma)...])) { image = NSImage(data: decodable(data)) }
            else if let comma = src.firstIndex(of: ","), let text = String(src[src.index(after: comma)...]).removingPercentEncoding { image = NSImage(data: decodable(Data(text.utf8))) }
        } else {
            let path = src.hasPrefix("file://") ? (URL(string: src)?.path ?? src) : src
            let url = path.hasPrefix("/") || path.hasPrefix("~") ? URL(fileURLWithPath: (path as NSString).expandingTildeInPath) : assets.appendingPathComponent(path)
            if let data = try? Data(contentsOf: url) { image = NSImage(data: decodable(data)) }
        }
        if let image { full[src] = image }
        return image
    }

    private static func localImage(_ url: URL, size: CGFloat) -> NSImage? {
        let key = "file:\(url.path):\(Int(size))"
        if let hit = cache[key] { return hit }
        guard let img = NSImage(contentsOf: url) else { return nil }
        let r = rasterize(img, size: size)
        cache[key] = r
        return r
    }

    private static func dataURI(_ uri: String, size: CGFloat) -> NSImage? {
        let key = "data:\(uri.hashValue):\(Int(size))"
        if let hit = cache[key] { return hit }
        guard let comma = uri.firstIndex(of: ",") else { return nil }
        let body = String(uri[uri.index(after: comma)...])
        let data = uri[..<comma].hasSuffix(";base64") ? Data(base64Encoded: body) : (body.removingPercentEncoding ?? body).data(using: .utf8)
        guard let data else { return nil }
        guard let img = NSImage(data: decodable(data)) else { return nil }
        let r = rasterize(img, size: size)
        cache[key] = r
        return r
    }

    private static func themed(_ light: NSImage, _ dark: NSImage, size: CGFloat) -> NSImage {
        let img = NSImage(size: NSSize(width: size, height: size), flipped: false) { rect in
            (isDark ? dark : light).draw(in: rect)
            return true
        }
        img.cacheMode = .never
        return img
    }

    private static var isDark: Bool { NSAppearance.currentDrawing().bestMatch(from: [.darkAqua, .aqua]) == .darkAqua }

    /// An image that draws the fetched icon once it has arrived; the fetch starts the first time
    /// the row is actually drawn, so a 1,000-item list only fetches what's on screen.
    private static func lazyRemote(light: String, dark: String, size: CGFloat) -> NSImage {
        let key = "lazy:\(light)|\(dark):\(Int(size))"
        if let hit = cache[key] { return hit }
        let img = NSImage(size: NSSize(width: size, height: size), flipped: false) { rect in
            let url = isDark ? dark : light
            if let loaded = loadedRemote(url, size: size) { loaded.draw(in: rect) }
            return true
        }
        img.cacheMode = .never
        cache[key] = img
        return img
    }

    /// AppKit's SVG decoder rejects CSS-style #rgba / #rrggbbaa colours (svgl's GitHub logo uses #ffff
    /// and renders blank). Rewrite them to #rrggbb before decoding; other data passes through.
    static func decodable(_ data: Data) -> Data {
        guard data.count < 2_000_000, var text = String(data: data, encoding: .utf8), text.contains("<svg") else { return data }
        text = text.replacingOccurrences(of: "=\"transparent\"", with: "=\"none\"") // a CSS keyword AppKit fills black
        let pattern = try! NSRegularExpression(pattern: "#([0-9a-fA-F]{8}|[0-9a-fA-F]{4})\\b")
        let ns = text as NSString
        var out = ""
        var last = 0
        for m in pattern.matches(in: text, range: NSRange(location: 0, length: ns.length)) {
            out += ns.substring(with: NSRange(location: last, length: m.range.location - last))
            let hex = ns.substring(with: m.range(at: 1))
            out += "#" + (hex.count == 4 ? hex.prefix(3).map { "\($0)\($0)" }.joined() : String(hex.prefix(6)))
            last = m.range.location + m.range.length
        }
        out += ns.substring(from: last)
        return Data(out.utf8)
    }

    /// Remote icons are decoded and rasterised off the main thread (an SVG can take tens of ms; svgl's
    /// grid draws dozens at once), and the bitmap is kept on disk next to the download, so the next
    /// time only a small PNG is read. A few of those PNGs may load on the spot each main-queue turn
    /// (about 0.1 ms each), so a reopened grid draws complete instead of filling in.
    private static let rasterQueue: OperationQueue = {
        let q = OperationQueue()
        q.maxConcurrentOperationCount = 3
        q.qualityOfService = .userInitiated
        return q
    }()
    private static var remoteUse: [String: Int] = [:]
    private static var useTick = 0
    private static var syncUntil: CFTimeInterval = 0
    private static var syncArmed = false

    private static func syncBudgetLeft() -> Bool {
        let now = CACurrentMediaTime()
        if !syncArmed {
            syncArmed = true
            syncUntil = now + 0.003
            DispatchQueue.main.async { syncArmed = false }
        }
        return now < syncUntil
    }

    /// Keeps the most recently drawn icons (all of them while a list is open; fewer while hidden).
    static func trim(keep: Int) {
        guard remote.count > keep else { return }
        let drop = remoteUse.sorted { $0.value < $1.value }.prefix(remote.count - keep).map(\.key)
        for k in drop { remote[k] = nil; remoteUse[k] = nil }
    }

    private static func loadedRemote(_ urlString: String, size: CGFloat) -> NSImage? {
        let key = "\(urlString):\(Int(size))"
        useTick += 1
        if let hit = remote[key] { remoteUse[key] = useTick; return hit }
        guard !failed.contains(urlString), let url = URL(string: urlString), let host = url.host else { return nil }
        let scale = NSScreen.main?.backingScaleFactor ?? 2
        let source = dir.appendingPathComponent(cacheName(urlString))
        let raster = dir.appendingPathComponent("\(cacheName(urlString))@\(Int(size * scale)).png")
        func keep(_ img: NSImage) {
            remote[key] = img
            remoteUse[key] = useTick
            if remote.count > 400 { trim(keep: 300) }
        }
        let space = Icons.displaySpace()
        if syncBudgetLeft(), let img = png(raster, size: size, space: space) { keep(img); return img }
        guard !inFlight.contains(key) else { return nil }
        let mayFetch = !Favicons.isPrivate(host)
        inFlight.insert(key)
        func done(_ img: NSImage?, failedSource: Bool) {
            DispatchQueue.main.async {
                inFlight.remove(key)
                if let img { keep(img); scheduleRedraw() } else if failedSource { failed.insert(urlString) }
            }
        }
        func decode(_ data: Data) -> NSImage? {
            guard let img = NSImage(data: decodable(data)), img.isValid,
                  let cg = rasterize(img, size: size, scale: scale).cgImage(forProposedRect: nil, context: nil, hints: nil),
                  let ready = Icons.drawReady(cg, space: space) else { return nil }
            Icons.savePNG(ready, to: raster)
            return NSImage(cgImage: ready, size: NSSize(width: size, height: size))
        }
        rasterQueue.addOperation {
            if let img = png(raster, size: size, space: space) { done(img, failedSource: false); return }
            if let data = try? Data(contentsOf: source) { done(autoreleasepool { decode(data) }, failedSource: false); return }
            guard mayFetch else { done(nil, failedSource: false); return }
            session.dataTask(with: url) { data, response, _ in
                guard (response as? HTTPURLResponse)?.statusCode == 200, let data else { done(nil, failedSource: true); return }
                rasterQueue.addOperation {
                    let img = autoreleasepool { decode(data) }
                    if img != nil { try? data.write(to: source, options: .atomic) }
                    done(img, failedSource: img == nil)
                }
            }.resume()
        }
        return nil
    }

    private static func png(_ url: URL, size: CGFloat, space: CGColorSpace) -> NSImage? {
        Icons.loadPNG(url, space: space).map { NSImage(cgImage: $0, size: NSSize(width: size, height: size)) }
    }

    /// True once every URL a list of rows would draw has been fetched or has failed (snapshots).
    static var idle: Bool { inFlight.isEmpty && fullInFlight.isEmpty }

    private static func scheduleRedraw() {
        guard !redrawScheduled else { return }
        redrawScheduled = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) {
            redrawScheduled = false
            onLoaded()
        }
    }

    private static func cacheName(_ url: String) -> String {
        var h: UInt64 = 1469598103934665603 // FNV-1a, stable across launches (hashValue isn't)
        for b in url.utf8 { h = (h ^ UInt64(b)) &* 1099511628211 }
        return String(h, radix: 16)
    }

    /// Aspect-fit into a square bitmap at screen scale (logos aren't square; Icons.thumbnail stretches).
    static func rasterize(_ image: NSImage, size: CGFloat, scale: CGFloat = NSScreen.main?.backingScaleFactor ?? 2) -> NSImage {
        let pixels = Int(size * scale)
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels, bitsPerSample: 8, samplesPerPixel: 4,
                                         hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return image }
        rep.size = NSSize(width: size, height: size)
        var s = image.size
        if s.width <= 0 || s.height <= 0 { s = NSSize(width: size, height: size) }
        let k = min(size / s.width, size / s.height)
        let target = NSRect(x: (size - s.width * k) / 2, y: (size - s.height * k) / 2, width: s.width * k, height: s.height * k)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        NSGraphicsContext.current?.imageInterpolation = .high
        image.draw(in: target)
        NSGraphicsContext.restoreGraphicsState()
        let out = NSImage(size: rep.size)
        out.addRepresentation(rep)
        return out
    }

    // MARK: Raycast Icon names → SF Symbols

    private static let symbols: [String: String] = [
        "copy-clipboard": "doc.on.clipboard", "clipboard": "list.clipboard", "link": "link", "globe-01": "globe", "globe": "globe",
        "star": "star", "star-circle": "star.circle", "star-disabled": "star.slash", "stars": "sparkles", "heart": "heart", "heart-disabled": "heart.slash",
        "trash": "trash", "pencil": "pencil", "plus": "plus", "plus-circle": "plus.circle", "plus-circle-filled": "plus.circle.fill", "plus-square": "plus.square",
        "minus": "minus", "minus-circle": "minus.circle", "check": "checkmark", "checkmark": "checkmark", "check-circle": "checkmark.circle",
        "check-list": "checklist", "check-rosette": "checkmark.seal", "xmark": "xmark", "x-mark-circle": "xmark.circle", "x-mark-circle-filled": "xmark.circle.fill",
        "magnifying-glass": "magnifyingglass", "cog": "gearshape", "gear": "gearshape", "folder": "folder", "new-folder": "folder.badge.plus",
        "blank-document": "doc", "new-document": "doc.badge.plus", "save-document": "square.and.arrow.down", "finder": "folder", "terminal": "terminal",
        "code": "chevron.left.forwardslash.chevron.right", "code-block": "curlybraces", "eye": "eye", "eye-disabled": "eye.slash", "eye-dropper": "eyedropper",
        "lock": "lock", "lock-unlocked": "lock.open", "lock-disabled": "lock.slash", "key": "key", "person": "person", "person-circle": "person.circle",
        "person-lines": "person.text.rectangle", "add-person": "person.badge.plus", "calendar": "calendar", "clock": "clock", "stopwatch": "stopwatch",
        "alarm": "alarm", "alarm-ringing": "alarm.waves.left.and.right", "bell": "bell", "bell-disabled": "bell.slash", "bookmark": "bookmark",
        "tag": "tag", "info-01": "info.circle", "info-circle": "info.circle", "question-mark-circle": "questionmark.circle",
        "exclamationmark": "exclamationmark", "exclamationmark-2": "exclamationmark.2", "exclamationmark-3": "exclamationmark.3", "warning": "exclamationmark.triangle",
        "circle": "circle", "circle-filled": "circle.fill", "circle-ellipsis": "ellipsis.circle", "circle-progress": "circle.dashed", "circle-disabled": "circle.slash",
        "circle-progress-25": "circle.lefthalf.filled", "circle-progress-50": "circle.lefthalf.filled", "circle-progress-75": "circle.righthalf.filled", "circle-progress-100": "circle.fill",
        "arrow-right": "arrow.right", "arrow-left": "arrow.left", "arrow-up": "arrow.up", "arrow-down": "arrow.down", "arrow-ne": "arrow.up.right",
        "arrow-clockwise": "arrow.clockwise", "arrow-counter-clockwise": "arrow.counterclockwise", "rotate-clockwise": "arrow.clockwise",
        "rotate-anti-clockwise": "arrow.counterclockwise", "arrow-right-circle": "arrow.right.circle", "arrow-left-circle": "arrow.left.circle",
        "arrow-up-circle": "arrow.up.circle", "arrow-down-circle": "arrow.down.circle", "arrows-expand": "arrow.up.left.and.arrow.down.right",
        "arrows-contract": "arrow.down.right.and.arrow.up.left", "chevron-right": "chevron.right", "chevron-left": "chevron.left", "chevron-up": "chevron.up",
        "chevron-down": "chevron.down", "chevron-up-down": "chevron.up.chevron.down", "download": "arrow.down.circle", "upload": "arrow.up.circle",
        "house": "house", "image": "photo", "camera": "camera", "music": "music.note", "play": "play", "play-filled": "play.fill", "pause": "pause",
        "pause-filled": "pause.fill", "stop": "stop", "stop-filled": "stop.fill", "envelope": "envelope", "message": "message", "phone": "phone",
        "phone-ringing": "phone.arrow.up.right", "map": "map", "pin": "pin", "pin-disabled": "pin.slash", "sidebar": "sidebar.left", "list": "list.bullet",
        "app-window": "macwindow", "app-window-list": "list.bullet.rectangle", "app-window-grid-2x2": "square.grid.2x2", "app-window-grid-3x3": "square.grid.3x3",
        "app-window-sidebar-left": "sidebar.left", "app-window-sidebar-right": "sidebar.right", "bolt": "bolt", "bolt-disabled": "bolt.slash",
        "cloud": "cloud", "cloud-rain": "cloud.rain", "cloud-snow": "cloud.snow", "cloud-sun": "cloud.sun", "cloud-lightning": "cloud.bolt", "sun": "sun.max",
        "moon": "moon", "wifi": "wifi", "wifi-disabled": "wifi.slash", "bluetooth": "dot.radiowaves.left.and.right", "battery": "battery.100",
        "battery-charging": "battery.100.bolt", "monitor": "display", "desktop": "desktopcomputer", "keyboard": "keyboard", "mouse": "computermouse",
        "hashtag": "number", "at-symbol": "at", "text": "textformat", "text-cursor": "character.cursor.ibeam", "text-input": "character.textbox", "paragraph": "paragraph",
        "brush": "paintbrush", "filter": "line.3.horizontal.decrease.circle", "repeat": "repeat", "shuffle": "shuffle", "switch": "switch.2", "power": "power",
        "logout": "rectangle.portrait.and.arrow.right", "rocket": "paperplane", "wand": "wand.and.stars", "box": "shippingbox", "cart": "cart",
        "credit-card": "creditcard", "coin": "dollarsign.circle", "coins": "dollarsign.circle", "bank-note": "banknote", "bug": "ant", "git": "arrow.triangle.branch",
        "dot": "circle.fill", "ellipsis": "ellipsis", "redo": "arrow.uturn.forward", "undo": "arrow.uturn.backward", "video": "video", "video-disabled": "video.slash",
        "microphone": "mic", "microphone-disabled": "mic.slash", "speaker": "speaker", "speaker-on": "speaker.wave.2", "speaker-off": "speaker.slash",
        "speaker-high": "speaker.wave.3", "speaker-low": "speaker.wave.1", "calculator": "plus.forwardslash.minus", "compass": "safari", "flag": "flag",
        "trophy": "trophy", "gift": "gift", "shield-01": "shield", "fingerprint": "touchid", "hammer": "hammer", "wrench-screwdriver": "wrench.and.screwdriver",
        "building": "building.2", "car": "car", "airplane": "airplane", "train": "tram", "bike": "bicycle", "store": "storefront", "leaf": "leaf", "tree": "tree",
        "droplets": "drop", "snowflake": "snowflake", "temperature": "thermometer", "umbrella": "umbrella", "layers": "square.3.layers.3d", "binoculars": "binoculars",
        "livestream-01": "dot.radiowaves.left.and.right", "emoji": "face.smiling", "emoji-sad": "face.dashed", "heartbeat": "waveform.path.ecg", "atom": "atom",
        "apple": "apple.logo", "github": "chevron.left.forwardslash.chevron.right", "sparkles": "sparkles", "raycast-logo-neg": "command", "raycast-logo-pos": "command",
        "blank": "square.dashed", "tray": "tray", "window": "macwindow", "print": "printer", "reply": "arrowshape.turn.up.left", "share": "square.and.arrow.up",
    ]

    private static func symbol(_ name: String, tint: NSColor?, size: CGFloat) -> NSImage? {
        let base = name.replacingOccurrences(of: "-16", with: "")
        let key = "sf:\(base):\(tint?.description ?? "-"):\(Int(size))"
        if let hit = cache[key] { return hit }
        let sf = symbols[base] ?? "square.dashed"
        let config = NSImage.SymbolConfiguration(pointSize: size * 0.66, weight: .regular)
        guard let sym = NSImage(systemSymbolName: sf, accessibilityDescription: base)?.withSymbolConfiguration(config) else { return nil }
        let color = tint ?? .secondaryLabelColor
        let img = NSImage(size: NSSize(width: size, height: size), flipped: false) { rect in
            let s = sym.size
            let target = NSRect(x: rect.midX - s.width / 2, y: rect.midY - s.height / 2, width: s.width, height: s.height)
            sym.draw(in: target)
            color.set()
            target.fill(using: .sourceAtop)
            return true
        }
        cache[key] = img
        return img
    }

    static func color(_ any: Any?) -> NSColor? {
        if let s = any as? String { return color(["raw": s]) }
        guard let d = any as? [String: Any] else { return nil }
        var raw = d["raw"] as? String
        if raw == nil, let dyn = d["dynamic"] as? [String: Any] { raw = (isDark ? dyn["dark"] : dyn["light"]) as? String }
        guard let raw else { return nil }
        let named: [String: NSColor] = ["blue": .systemBlue, "green": .systemGreen, "magenta": .systemPink, "orange": .systemOrange, "purple": .systemPurple,
                                        "red": .systemRed, "yellow": .systemYellow, "primary-text": .labelColor, "secondary-text": .secondaryLabelColor]
        let name = raw.lowercased().replacingOccurrences(of: "raycast-", with: "")
        return named[name] ?? NSColor(hex: raw)
    }
}
