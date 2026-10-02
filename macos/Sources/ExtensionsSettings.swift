// Settings → Extensions, Raycast style: a search field and the Store button on top, an outline of
// extensions and their commands (Name, Type, Alias, Hotkey, Enabled), and the selection's details
// (icon, author, description, commands, preferences, capabilities) on the right.
//
// Built for speed in real use (SettingsPerf.swift times each interaction; test.sh fails a median over
// 50 ms). The SwiftUI Table this replaces took 77-319 ms (median) to select, expand or filter:
// - The outline is an AppKit NSOutlineView with self-drawn cells: selection, arrow keys, expanding and
//   scrolling never go through SwiftUI, and a row that scrolls in makes no controls.
// - The row tree is built once per page open (and after an install or uninstall), not in a body; the
//   search field is AppKit too, so a keystroke filters without a SwiftUI pass.
// - Nothing here observes Settings: an alias, hotkey or Enabled change redraws just the visible
//   rows' cells, not the page.
// - The detail pane and the toolbar are SwiftUI in their own hosting views (Island), so a new
//   selection lays out 300 points, not the window. The pane observes only its own model, loaded
//   once per selection (manifest, stored preferences, the lock file kept in memory), and draws its
//   buttons, menus and preference fields; icons are decoded off the main thread.

import AppKit
import Carbon.HIToolbox
import Combine
import SwiftUI

// MARK: - Model

/// A row: an extension or one of its commands. A class, so the outline can hold it as an item.
final class ExtSettingsRow: NSObject {
    let id: String // "ext:<name>" for an extension, its action "ext:<name>/<command>" for a command
    let ext: InstalledExtension
    let command: ExtensionCommand?
    let title: String
    let type: String
    let haystack: String
    var children: [ExtSettingsRow] = []

    init(_ ext: InstalledExtension, _ command: ExtensionCommand?) {
        self.ext = ext
        self.command = command
        id = command.map { ExtensionRegistry.action(ext, $0) } ?? "ext:" + ext.name
        title = command?.title ?? ext.title
        type = command.map { $0.isMenuBar ? "Menu Bar" : $0.isView ? "Command" : "No-View" } ?? "Extension"
        haystack = (command.map { [$0.title, $0.subtitle] + $0.keywords } ?? [ext.title, ext.name, ext.author]).joined(separator: " ").lowercased()
    }

    var action: String? { command.map { ExtensionRegistry.action(ext, $0) } }
    /// The commands this row switches on and off.
    var actions: [String] { action.map { [$0] } ?? children.compactMap(\.action) }
}

/// The outline's data. Not observable: the outline is AppKit and reloads itself through `onReload`.
final class ExtensionsModel {
    private(set) var roots: [ExtSettingsRow] = []
    private(set) var visible: [ExtSettingsRow] = []
    private var visibleChildren: [String: [ExtSettingsRow]] = [:]
    private(set) var filter = ""
    private(set) var lock: [String: [String: Any]] = [:]
    let detail = ExtensionDetailModel()
    var onReload: (() -> Void)?
    private var observer: NSObjectProtocol?

    init() {
        observer = NotificationCenter.default.addObserver(forName: ExtensionStore.changed, object: nil, queue: .main) { [weak self] _ in self?.build() }
    }
    deinit { observer.map(NotificationCenter.default.removeObserver) }

    func build() {
        roots = ExtensionRegistry.installed.map { ext in
            let node = ExtSettingsRow(ext, nil)
            node.children = ext.commands.map { ExtSettingsRow(ext, $0) }
            return node
        }
        lock = ExtensionRegistry.lock()
        detail.lock = lock
        applyFilter()
    }

    func setFilter(_ text: String) {
        let f = text.trimmingCharacters(in: .whitespaces).lowercased()
        guard f != filter else { return }
        filter = f
        applyFilter()
    }

    private func applyFilter() {
        visibleChildren = [:]
        if filter.isEmpty {
            visible = roots
        } else {
            let words = filter.split(separator: " ")
            visible = roots.filter { n in
                let own = words.allSatisfy { n.haystack.contains($0) }
                let kids = own ? n.children : n.children.filter { c in words.allSatisfy { c.haystack.contains($0) } }
                visibleChildren[n.id] = kids
                return own || !kids.isEmpty
            }
        }
        onReload?()
    }

    func children(of node: ExtSettingsRow) -> [ExtSettingsRow] { visibleChildren[node.id] ?? node.children }
}

/// What the detail pane shows; the only thing it observes.
final class ExtensionDetailModel: ObservableObject {
    struct Loaded {
        let node: ExtSettingsRow
        let prefs: [(group: String, prefs: [ExtPreference])]
        let stored: [String: Any]
        let lock: [String: Any]?
    }
    enum UpdateState: Equatable { case checking, upToDate, available(StoreExtension), notInStore, failed(String) }

    @Published private(set) var loaded: Loaded?
    @Published private(set) var icon: NSImage?
    /// The commands' icons, from the cache (the palette decodes them at launch); missing ones load off the main thread.
    @Published private(set) var commandIcons: [String: NSImage] = [:]
    @Published private(set) var updates: [String: UpdateState] = [:]
    /// Preference edits not saved yet, per extension.
    @Published var values: [String: [String: String]] = [:]
    var lock: [String: [String: Any]] = [:]

    func show(_ node: ExtSettingsRow?) {
        guard let node else { loaded = nil; icon = nil; return }
        if loaded?.node === node { return }
        let ext = node.ext
        var groups: [(String, [ExtPreference])] = []
        if let cmd = node.command {
            // Exactly what this command reads: the extension's shared preferences, then its own.
            let prefs = ExtensionRegistry.declaredPreferences(ext, cmd)
            if !prefs.isEmpty { groups.append(("Preferences", prefs)) }
        } else {
            let own = ExtensionRegistry.declaredPreferences(ext, nil)
            if !own.isEmpty { groups.append(("Preferences", own)) }
            for cmd in ext.commands {
                let mine = ExtensionRegistry.declaredPreferences(ext, cmd).filter { $0.command != nil }
                if !mine.isEmpty { groups.append(("\(cmd.title) Preferences", mine)) }
            }
        }
        loaded = Loaded(node: node, prefs: groups, stored: ExtensionRegistry.storedPreferences(ext), lock: lock[ext.name])
        let key = node.id
        var icons: [String: NSImage] = [:]
        for c in node.command == nil ? ext.commands : [] {
            let action = ExtensionRegistry.action(ext, c)
            if let hit = ExtensionRegistry.cachedIcon(action) { icons[action] = hit } else {
                ExtensionRegistry.loadIcon(action) { [weak self] image in if self?.loaded?.node.id == key { self?.commandIcons[action] = image } }
            }
        }
        commandIcons = icons
        icon = ExtensionRegistry.cachedIcon(key, points: 40)
        if icon == nil {
            ExtensionRegistry.loadIcon(key, points: 40) { [weak self] image in
                if self?.loaded?.node.id == key { self?.icon = image }
            }
        }
    }

    /// Reloads stored values after saving.
    func refresh() {
        guard let l = loaded else { return }
        loaded = Loaded(node: l.node, prefs: l.prefs, stored: ExtensionRegistry.storedPreferences(l.node.ext), lock: l.lock)
    }

    func checkUpdates(_ exts: [InstalledExtension]) {
        guard ExtensionStore.endpoints != nil else { for e in exts { updates[e.name] = .failed("The Store is off in test runs") }; return }
        for e in exts { updates[e.name] = .checking }
        let lock = self.lock
        ExtensionStore.listQueue.async {
            for e in exts {
                let state: UpdateState
                do {
                    switch try ExtensionStore.checkUpdate(e, lock: lock[e.name]) {
                    case .upToDate: state = .upToDate
                    case .available(let l): state = .available(l)
                    case .notInStore: state = .notInStore
                    }
                } catch { state = .failed(error.localizedDescription) }
                DispatchQueue.main.async { self.updates[e.name] = state }
            }
        }
    }
}

// MARK: - Page

struct ExtensionsPage: View {
    @ObservedObject var nav: SettingsNavigation
    @State private var model = ExtensionsModel()

    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 8) {
                HStack(spacing: 8) {
                    ExtensionsSearchField(model: model)
                    Island { ExtensionsToolbar(detail: model.detail, nav: nav) }.frame(width: 250, height: 28)
                }
                ExtensionsOutline(model: model)
                    .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).stroke(Color.primary.opacity(0.08)))
            }
            .padding(.leading, 16).padding(.bottom, 12).padding(.trailing, 10)
            .frame(maxWidth: .infinity)
            Divider()
            Island { ExtensionDetailPane(detail: model.detail, nav: nav) }
                .frame(width: 300)
        }
        .sheet(isPresented: Binding(get: { nav.store != nil }, set: { if !$0 { nav.store = nil } })) {
            StoreView(query: nav.store ?? "") { nav.store = nil }
        }
    }
}

/// The search field, in AppKit: a keystroke filters the outline without touching SwiftUI.
private struct ExtensionsSearchField: NSViewRepresentable {
    let model: ExtensionsModel
    func makeCoordinator() -> Coordinator { Coordinator(model) }
    func makeNSView(context: Context) -> NSSearchField {
        let field = NSSearchField()
        field.placeholderString = "Search extensions and commands…"
        field.delegate = context.coordinator
        field.focusRingType = .none
        return field
    }
    func updateNSView(_ field: NSSearchField, context: Context) {}
    func sizeThatFits(_ proposal: ProposedViewSize, nsView: NSSearchField, context: Context) -> CGSize? {
        CGSize(width: proposal.width ?? 300, height: 28)
    }

    final class Coordinator: NSObject, NSSearchFieldDelegate {
        let model: ExtensionsModel
        init(_ model: ExtensionsModel) { self.model = model }
        func controlTextDidChange(_ note: Notification) { (note.object as? NSTextField).map { model.setFilter($0.stringValue) } }
    }
}

/// Update check and the Store button, beside the search field.
private struct ExtensionsToolbar: View {
    @ObservedObject var detail: ExtensionDetailModel
    @ObservedObject var nav: SettingsNavigation

    private var available: [StoreExtension] {
        detail.updates.values.compactMap { if case .available(let l) = $0 { return l } else { return nil } }.sorted { $0.title < $1.title }
    }

    var body: some View {
        HStack(spacing: 8) {
            Spacer(minLength: 0)
            if !available.isEmpty {
                Button { PopUp.show(available.map { l in ("Update \(l.title)…", { nav.store = l.name }) }) } label: {
                    Label("\(available.count) Update\(available.count == 1 ? "" : "s")", systemImage: "arrow.down.circle.fill")
                }
                .buttonStyle(PaneButton())
            } else if detail.updates.values.contains(.checking) {
                ProgressView().controlSize(.small)
            }
            Button {
                PopUp.show([("Check All for Updates", { detail.checkUpdates(ExtensionRegistry.installed) }),
                            ("Show Extensions Folder", { NSWorkspace.shared.activateFileViewerSelecting([ExtensionRegistry.installDirectory]) })])
            } label: { Image(systemName: "ellipsis") }
            .buttonStyle(PaneButton())
            .help("More")
            Button { nav.store = "" } label: { Label("Browse Store", systemImage: "plus") }
                .buttonStyle(PaneButton(prominent: true))
                .help("Find a Raycast extension and install it from source")
        }
    }
}

/// A pane button drawn by SwiftUI (no NSButton made per selection, unlike the bordered styles).
struct PaneButton: ButtonStyle {
    var prominent = false
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12, weight: prominent ? .semibold : .regular))
            .foregroundStyle(prominent ? Color.white : Color.primary)
            .padding(.horizontal, 9).padding(.vertical, 4)
            .background(RoundedRectangle(cornerRadius: 6, style: .continuous)
                .fill(prominent ? Color.accentColor.opacity(configuration.isPressed ? 0.8 : 1) : Color.primary.opacity(configuration.isPressed ? 0.16 : 0.08)))
            .contentShape(Rectangle())
    }
}

/// An NSMenu at the mouse, for drawn buttons (a SwiftUI Menu makes an NSPopUpButton each render).
enum PopUp {
    private final class Target: NSObject {
        let run: () -> Void
        init(_ run: @escaping () -> Void) { self.run = run }
        @objc func fire() { run() }
    }
    static func show(_ items: [(String, () -> Void)], checked: String? = nil) {
        let menu = NSMenu()
        var targets: [Target] = []
        for (title, run) in items {
            if title == "-" { menu.addItem(.separator()); continue }
            let t = Target(run)
            targets.append(t)
            let item = NSMenuItem(title: title, action: #selector(Target.fire), keyEquivalent: "")
            item.target = t
            item.state = title == checked ? .on : .off
            menu.addItem(item)
        }
        menu.popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
        withExtendedLifetime(targets) {}
    }
}

/// SwiftUI content in its own hosting view: when it changes (a new selection, an update check)
/// SwiftUI lays out just this, not the whole Settings window, and its size never travels up. The
/// content is made once and updates through the objects it observes; the window's appearance applies.
private struct Island<Content: View>: NSViewRepresentable {
    @ViewBuilder let content: () -> Content
    func makeNSView(context: Context) -> NSHostingView<Content> {
        let host = NSHostingView(rootView: content())
        host.sizingOptions = []
        return host
    }
    func updateNSView(_ host: NSHostingView<Content>, context: Context) {}
    func sizeThatFits(_ proposal: ProposedViewSize, nsView: NSHostingView<Content>, context: Context) -> CGSize? {
        proposal.replacingUnspecifiedDimensions(by: CGSize(width: 300, height: 30))
    }
}

// MARK: - Outline

private struct ExtensionsOutline: NSViewRepresentable {
    let model: ExtensionsModel
    func makeCoordinator() -> ExtensionsOutlineController { ExtensionsOutlineController(model) }
    func makeNSView(context: Context) -> NSScrollView { context.coordinator.scroll }
    func updateNSView(_ view: NSScrollView, context: Context) {}
    /// Whatever it's offered: never ask the scroll view to measure its rows.
    func sizeThatFits(_ proposal: ProposedViewSize, nsView: NSScrollView, context: Context) -> CGSize? {
        proposal.replacingUnspecifiedDimensions(by: CGSize(width: 400, height: 300))
    }
}

/// Lets a click go straight into an alias field, the hotkey recorder or a checkbox.
private final class ExtOutlineView: NSOutlineView {
    override func validateProposedFirstResponder(_ responder: NSResponder, for event: NSEvent?) -> Bool {
        responder is NSTextField || responder is NSButton ? true : super.validateProposedFirstResponder(responder, for: event)
    }
}

final class ExtensionsOutlineController: NSObject, NSOutlineViewDataSource, NSOutlineViewDelegate, NSMenuDelegate {
    private enum Column: String, CaseIterable { case name, type, alias, hotkey, enabled }
    let scroll = NSScrollView()
    private let outline = ExtOutlineView()
    private let model: ExtensionsModel
    private var expanded: Set<String> = []
    private var sink: AnyCancellable?
    private var shown: (aliases: [String: String], hotkeys: [String: Shortcut], disabled: [String])

    init(_ model: ExtensionsModel) {
        self.model = model
        let d = Settings.shared.data
        shown = (d.aliases, d.commandHotkeys, d.disabledCommands)
        super.init()
        let widths: [Column: (CGFloat, CGFloat, String)] = [.name: (150, 230, "Name"), .type: (60, 78, "Type"), .alias: (60, 80, "Alias"),
                                                            .hotkey: (90, 112, "Hotkey"), .enabled: (52, 56, "Enabled")]
        for c in Column.allCases {
            let col = NSTableColumn(identifier: NSUserInterfaceItemIdentifier(c.rawValue))
            let (min, width, title) = widths[c]!
            col.title = title
            col.minWidth = min
            col.width = width
            col.resizingMask = c == .name ? [.autoresizingMask, .userResizingMask] : .userResizingMask
            outline.addTableColumn(col)
            if c == .name { outline.outlineTableColumn = col }
        }
        outline.style = .inset
        outline.rowHeight = 26
        outline.intercellSpacing = NSSize(width: 8, height: 2)
        outline.indentationPerLevel = 14
        outline.autoresizesOutlineColumn = false
        outline.columnAutoresizingStyle = .firstColumnOnlyAutoresizingStyle
        outline.allowsColumnReordering = false
        outline.backgroundColor = .clear
        outline.dataSource = self
        outline.delegate = self
        let menu = NSMenu()
        menu.delegate = self
        outline.menu = menu
        scroll.documentView = outline
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.borderType = .noBorder
        scroll.drawsBackground = false
        model.onReload = { [weak self] in self?.reload() }
        // Alias, hotkey and Enabled changes (from these cells or anywhere else) redraw only the visible rows' cells.
        sink = Settings.shared.$data.dropFirst().receive(on: DispatchQueue.main).sink { [weak self] in self?.settingsChanged($0) }
        model.build()
        // After SwiftUI's update: selecting publishes the detail pane's model.
        DispatchQueue.main.async { [weak self] in
            guard let self, self.outline.selectedRow < 0, let first = model.visible.first else { return }
            self.outline.selectRowIndexes(IndexSet(integer: self.outline.row(forItem: first)), byExtendingSelection: false)
        }
    }

    private func reload() {
        let selected = (outline.item(atRow: outline.selectedRow) as? ExtSettingsRow)?.id
        outline.reloadData()
        // One batch, no animation: expanding item by item redid the row bookkeeping per item.
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = 0
            if !model.filter.isEmpty { outline.expandItem(nil, expandChildren: true) }
            else { for n in model.visible where expanded.contains(n.id) { outline.expandItem(n) } }
        }
        if let selected, let node = node(selected) {
            outline.selectRowIndexes(IndexSet(integer: outline.row(forItem: node)), byExtendingSelection: false)
        } else {
            model.detail.show(outline.item(atRow: outline.selectedRow) as? ExtSettingsRow)
        }
    }

    private func node(_ id: String) -> ExtSettingsRow? {
        for n in model.visible {
            if n.id == id { return n }
            if let c = model.children(of: n).first(where: { $0.id == id }), outline.isItemExpanded(n) { return c }
        }
        return nil
    }

    private func settingsChanged(_ d: SettingsData) {
        guard d.aliases != shown.aliases || d.commandHotkeys != shown.hotkeys || d.disabledCommands != shown.disabled else { return }
        shown = (d.aliases, d.commandHotkeys, d.disabledCommands)
        let rows = outline.rows(in: outline.visibleRect)
        guard rows.length > 0 else { return }
        let columns = IndexSet([Column.alias, .hotkey, .enabled].compactMap { c in Column.allCases.firstIndex(of: c) })
        outline.reloadData(forRowIndexes: IndexSet(integersIn: rows.location..<(rows.location + rows.length)), columnIndexes: columns)
    }

    // MARK: Data source

    func outlineView(_ outlineView: NSOutlineView, numberOfChildrenOfItem item: Any?) -> Int {
        (item as? ExtSettingsRow).map { model.children(of: $0).count } ?? model.visible.count
    }

    func outlineView(_ outlineView: NSOutlineView, child index: Int, ofItem item: Any?) -> Any {
        (item as? ExtSettingsRow).map { model.children(of: $0)[index] } ?? model.visible[index]
    }

    func outlineView(_ outlineView: NSOutlineView, isItemExpandable item: Any) -> Bool {
        (item as? ExtSettingsRow).map { !model.children(of: $0).isEmpty } ?? false
    }

    func outlineViewItemDidExpand(_ notification: Notification) {
        if model.filter.isEmpty, let n = notification.userInfo?["NSObject"] as? ExtSettingsRow { expanded.insert(n.id) }
    }

    func outlineViewItemDidCollapse(_ notification: Notification) {
        if model.filter.isEmpty, let n = notification.userInfo?["NSObject"] as? ExtSettingsRow { expanded.remove(n.id) }
    }

    func outlineViewSelectionDidChange(_ notification: Notification) {
        model.detail.show(outline.item(atRow: outline.selectedRow) as? ExtSettingsRow)
    }

    // MARK: Cells

    private func cell<T: NSView>(_ id: Column, _ make: () -> T) -> T {
        if let reused = outline.makeView(withIdentifier: NSUserInterfaceItemIdentifier(id.rawValue), owner: nil) as? T { return reused }
        let view = make()
        view.identifier = NSUserInterfaceItemIdentifier(id.rawValue)
        return view
    }

    func outlineView(_ outlineView: NSOutlineView, viewFor tableColumn: NSTableColumn?, item: Any) -> NSView? {
        guard let node = item as? ExtSettingsRow, let column = tableColumn.flatMap({ Column(rawValue: $0.identifier.rawValue) }) else { return nil }
        switch column {
        case .name:
            let c = cell(.name, NameCell.init)
            c.show(node) { [weak self] in
                guard let self else { return }
                let row = self.outline.row(forItem: node)
                if row >= 0 { self.outline.reloadData(forRowIndexes: IndexSet(integer: row), columnIndexes: IndexSet(integer: 0)) }
            }
            return c
        case .type:
            let c = cell(.type) { LabelCell() }
            c.text = node.type
            return c
        case .alias:
            guard let action = node.action else { return nil }
            let c = cell(.alias, AliasCell.init)
            c.show(action)
            return c
        case .hotkey:
            guard let action = node.action else { return nil }
            let c = cell(.hotkey, HotkeyCell.init)
            c.show(action)
            return c
        case .enabled:
            let c = cell(.enabled, CheckCell.init)
            c.show(node.actions, isGroup: node.command == nil)
            return c
        }
    }

    // MARK: Row menu

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        guard let node = outline.item(atRow: outline.clickedRow) as? ExtSettingsRow else { return }
        let reveal = NSMenuItem(title: "Show in Finder", action: #selector(reveal(_:)), keyEquivalent: "")
        let remove = NSMenuItem(title: "Uninstall \(node.ext.title)…", action: #selector(uninstall(_:)), keyEquivalent: "")
        for item in [reveal, remove] { item.target = self; item.representedObject = node; menu.addItem(item) }
    }

    @objc private func reveal(_ sender: NSMenuItem) {
        if let node = sender.representedObject as? ExtSettingsRow { NSWorkspace.shared.activateFileViewerSelecting([node.ext.dir]) }
    }

    @objc private func uninstall(_ sender: NSMenuItem) {
        if let node = sender.representedObject as? ExtSettingsRow { ExtensionUninstall.confirm(node.ext) }
    }
}

// Every cell draws itself: no NSTextField, NSImageView or NSButton per row. Making those for each row
// that scrolled or expanded into view was most of what scrolling, expanding and filtering cost.

private func drawText(_ text: String, in rect: NSRect, font: NSFont, color: NSColor) {
    let style = NSMutableParagraphStyle()
    style.lineBreakMode = .byTruncatingTail
    let string = NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: color, .paragraphStyle: style])
    let h = ceil(font.ascender - font.descender + font.leading)
    string.draw(with: NSRect(x: rect.minX, y: rect.midY - h / 2, width: max(0, rect.width), height: h), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
}

private final class LabelCell: NSTableCellView {
    var text = "" { didSet { if text != oldValue { needsDisplay = true } } }
    override func draw(_ dirtyRect: NSRect) { drawText(text, in: bounds, font: .systemFont(ofSize: 12), color: .secondaryLabelColor) }
}

private final class NameCell: NSTableCellView {
    private var title = ""
    private var bold = false
    private var image: NSImage?

    /// The icon comes from the cache; if it isn't decoded yet, `loaded` redraws the row once it is.
    func show(_ node: ExtSettingsRow, loaded: @escaping () -> Void) {
        title = node.title
        bold = node.command == nil
        image = ExtensionRegistry.cachedIcon(node.id)
        if image == nil { ExtensionRegistry.loadIcon(node.id) { _ in loaded() } }
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        image?.draw(in: NSRect(x: 3, y: ((bounds.height - 16) / 2).rounded(), width: 16, height: 16))
        drawText(title, in: NSRect(x: 26, y: 0, width: bounds.width - 26, height: bounds.height),
                 font: .systemFont(ofSize: 13, weight: bold ? .medium : .regular), color: .labelColor)
    }
}

/// An alias, drawn; a click puts a real text field over it until editing ends (↩, ⇥, ⎋ or clicking
/// away), and it's saved then, not on every keystroke.
private final class AliasCell: NSTableCellView, NSTextFieldDelegate {
    private var action = ""
    private var editor: NSTextField?

    func show(_ action: String) {
        if editor != nil, action != self.action { endEditing() }
        self.action = action
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard editor == nil else { return }
        let alias = Settings.shared.data.aliases[action] ?? ""
        drawText(alias.isEmpty ? "Add Alias" : alias, in: bounds, font: .systemFont(ofSize: 12), color: alias.isEmpty ? .tertiaryLabelColor : .labelColor)
    }

    override func mouseDown(with event: NSEvent) { beginEditing() }

    func beginEditing() {
        guard editor == nil else { return }
        let field = NSTextField(frame: bounds.insetBy(dx: -2, dy: (bounds.height - 18) / 2))
        field.font = .systemFont(ofSize: 12)
        field.isBordered = false
        field.focusRingType = .none
        field.drawsBackground = false
        field.stringValue = Settings.shared.data.aliases[action] ?? ""
        field.placeholderString = "Add Alias"
        field.delegate = self
        field.autoresizingMask = [.width]
        addSubview(field)
        editor = field
        needsDisplay = true
        window?.makeFirstResponder(field)
    }

    private func endEditing() {
        editor?.removeFromSuperview()
        editor = nil
        needsDisplay = true
    }

    func controlTextDidEndEditing(_ obj: Notification) {
        guard let field = editor else { return }
        let alias = field.stringValue.trimmingCharacters(in: .whitespaces).lowercased()
        let value: String? = alias.isEmpty ? nil : alias
        endEditing()
        if Settings.shared.data.aliases[action] != value { Settings.shared.data.aliases[action] = value }
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        guard selector == #selector(NSResponder.cancelOperation(_:)) else { return false }
        endEditing() // ⎋: keep the old alias
        return true
    }
}

/// The hotkey column: ShortcutRecorder drawn in place, no NSButton per row (making one for each row
/// that scrolled or expanded into view was most of what those cost). Click, then press the shortcut;
/// ⎋ cancels, ⌫ removes it.
private final class HotkeyCell: NSTableCellView {
    private var action = ""
    private var monitor: Any?
    private var recording = false { didSet { needsDisplay = true } }

    override init(frame: NSRect) {
        super.init(frame: frame)
        toolTip = "Click, then press the shortcut. ⎋ cancels, ⌫ removes it."
    }
    required init?(coder: NSCoder) { nil }

    func show(_ action: String) {
        if recording, action != self.action { stop() }
        self.action = action
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        let shortcut = Settings.shared.data.commandHotkeys[action]
        let text = recording ? "Type a shortcut…" : shortcut?.label ?? "Record Hotkey"
        let color: NSColor = recording ? .controlAccentColor : shortcut == nil ? .tertiaryLabelColor : .labelColor
        let string = NSAttributedString(string: text, attributes: [.foregroundColor: color, .font: NSFont.systemFont(ofSize: 12)])
        let size = string.size()
        let chip = shortcut != nil && !recording
        var origin = NSPoint(x: chip ? 6 : 0, y: (bounds.height - size.height) / 2)
        if chip {
            NSColor.labelColor.withAlphaComponent(0.1).setFill()
            NSBezierPath(roundedRect: NSRect(x: 0, y: origin.y - 1, width: size.width + 12, height: size.height + 2), xRadius: 4, yRadius: 4).fill()
        }
        origin.x = min(origin.x, bounds.width - size.width)
        string.draw(at: origin)
    }

    override func mouseDown(with event: NSEvent) { recording ? stop() : start() }

    private func start() {
        recording = true
        Hotkeys.shared.suspendAll()
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .leftMouseDown]) { [weak self] event in
            guard let self else { return event }
            if event.type == .leftMouseDown {
                if event.window != self.window || !self.bounds.contains(self.convert(event.locationInWindow, from: nil)) { self.stop() }
                return event
            }
            let mods = KeyNames.carbonModifiers(event.modifierFlags.intersection([.command, .option, .control, .shift]))
            switch Int(event.keyCode) {
            case kVK_Escape where mods == 0: self.stop()
            case kVK_Delete where mods == 0, kVK_ForwardDelete where mods == 0: self.set(nil)
            default:
                // A global hotkey needs a modifier, except the F-keys.
                guard mods != 0 || ShortcutRecorder.functionKeys.contains(Int(event.keyCode)) else { NSSound.beep(); return nil }
                self.set(Shortcut(keyCode: UInt32(event.keyCode), modifiers: mods))
            }
            return nil
        }
    }

    private func set(_ shortcut: Shortcut?) {
        stop()
        if Settings.shared.data.commandHotkeys[action] != shortcut { Settings.shared.data.commandHotkeys[action] = shortcut }
        needsDisplay = true
    }

    private func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        if recording { Hotkeys.shared.resumeAll(); recording = false }
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if window == nil { stop() }
    }
}

/// The Enabled column: a checkbox drawn from a cached bitmap of the native one (an NSButton per row
/// cost ~2 ms to make, and drawing NSButtonCell for every row that scrolled in ~1 ms more).
private final class CheckCell: NSTableCellView {
    private static let checkbox: NSButtonCell = {
        let c = NSButtonCell()
        c.setButtonType(.switch)
        c.title = ""
        c.allowsMixedState = true
        return c
    }()
    private static var images: [String: NSImage] = [:]

    private static func image(_ state: NSControl.StateValue, _ appearance: NSAppearance) -> NSImage {
        let key = "\(state.rawValue) \(appearance.name.rawValue)"
        if let hit = images[key] { return hit }
        let c = checkbox
        c.state = state
        let size = c.cellSize
        let image = NSImage(size: size)
        let scale = NSScreen.main?.backingScaleFactor ?? 2
        if let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(size.width * scale), pixelsHigh: Int(size.height * scale), bitsPerSample: 8,
                                      samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) {
            rep.size = size
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
            appearance.performAsCurrentDrawingAppearance { c.draw(withFrame: NSRect(origin: .zero, size: size), in: NSView()) }
            NSGraphicsContext.restoreGraphicsState()
            image.addRepresentation(rep)
        }
        images[key] = image
        return image
    }

    private var actions: [String] = []
    private var state: NSControl.StateValue = .on

    func show(_ actions: [String], isGroup: Bool) {
        self.actions = actions
        let disabled = Set(Settings.shared.data.disabledCommands)
        let off = actions.filter(disabled.contains).count
        state = off == 0 ? .on : off == actions.count ? .off : .mixed
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        let image = Self.image(state, effectiveAppearance)
        let size = image.size
        image.draw(in: NSRect(x: ((bounds.width - size.width) / 2).rounded(), y: ((bounds.height - size.height) / 2).rounded(), width: size.width, height: size.height))
    }

    override func viewDidChangeEffectiveAppearance() { needsDisplay = true }

    override func mouseDown(with event: NSEvent) {
        var disabled = Settings.shared.data.disabledCommands
        let anyOff = actions.contains(where: disabled.contains)
        if anyOff { disabled.removeAll { actions.contains($0) } } else { disabled = Array(Set(disabled + actions)).sorted() }
        state = anyOff ? .on : .off
        needsDisplay = true
        Settings.shared.data.disabledCommands = disabled
    }
}

// MARK: - Detail pane

enum ExtensionUninstall {
    /// Asks first; the folder (bundles, storage, preferences) goes to the Trash.
    static func confirm(_ ext: InstalledExtension) {
        let alert = NSAlert()
        alert.messageText = "Uninstall \(ext.title)?"
        alert.informativeText = "Its folder, with its storage and preferences, goes to the Trash. Its aliases and hotkeys are removed."
        alert.addButton(withTitle: "Move to Trash")
        alert.addButton(withTitle: "Cancel")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        do {
            try ExtensionStore.uninstall(ext.name)
            HUD.show("\(ext.title) is in the Trash")
        } catch {
            let fail = NSAlert(error: error)
            fail.runModal()
        }
    }
}

/// A plain scrolling stack, not a grouped Form: thirty preference controls in a Form inside a split
/// view cost seconds per layout pass (measured with --perf-settings). Everything in it is drawn by
/// SwiftUI: buttons, menus and preference fields only become AppKit controls while you edit one,
/// so a new selection costs a few milliseconds whatever the extension declares.
private struct ExtensionDetailPane: View {
    @ObservedObject var detail: ExtensionDetailModel
    @ObservedObject var nav: SettingsNavigation

    var body: some View {
        if let l = detail.loaded {
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 14) {
                    header(l)
                    if let cmd = l.node.command { commandCard(cmd) } else { commandsCard(l.node.ext) }
                    // One lazy child per group; the rows are drawn, so a group of thirty is still cheap.
                    ForEach(Array(l.prefs.enumerated()), id: \.offset) { _, group in
                        card(group.group) {
                            ForEach(Array(group.prefs.enumerated()), id: \.offset) { i, p in
                                if i > 0 { Divider() }
                                PrefRow(pref: p, value: value(l, p)) { detail.values[l.node.ext.name, default: [:]][p.name] = $0 }
                                    .id(l.node.id + "/" + p.name)
                            }
                        }
                    }
                    if !l.prefs.isEmpty {
                        HStack(alignment: .top) {
                            Hint("Saved to the extension's preferences.json (owner-only); never sent anywhere but the extension.")
                            Spacer()
                            Button("Save") { save(l) }.buttonStyle(PaneButton(prominent: true))
                                .disabled(detail.values[l.node.ext.name]?.isEmpty ?? true)
                                .opacity(detail.values[l.node.ext.name]?.isEmpty ?? true ? 0.5 : 1)
                        }
                        .padding(.top, 6)
                    }
                    capabilitiesCard(l)
                    sourceLine(l)
                }
                .padding(16)
            }
        } else {
            VStack(spacing: 10) {
                Image(systemName: "puzzlepiece.extension").font(.system(size: 30)).foregroundStyle(.tertiary)
                Text(ExtensionRegistry.installed.isEmpty ? "No extensions yet" : "Select an extension").foregroundStyle(.secondary)
                if ExtensionRegistry.installed.isEmpty {
                    Button("Browse Store") { nav.store = "" }.buttonStyle(PaneButton(prominent: true))
                    Hint("Raycast extensions are built here from their source and run in their own sandbox.")
                        .multilineTextAlignment(.center)
                }
            }
            .padding().frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private func value(_ l: ExtensionDetailModel.Loaded, _ p: ExtPreference) -> String {
        detail.values[l.node.ext.name]?[p.name] ?? (l.stored[p.name].map { "\($0)" } ?? p.defaultValue.map { "\($0)" } ?? "")
    }

    private func header(_ l: ExtensionDetailModel.Loaded) -> some View {
        let ext = l.node.ext
        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                Group {
                    if let icon = detail.icon { Image(nsImage: icon).resizable() } else { RoundedRectangle(cornerRadius: 8).fill(Color.primary.opacity(0.06)) }
                }
                .frame(width: 40, height: 40)
                VStack(alignment: .leading, spacing: 2) {
                    Text(l.node.title).font(.system(size: 15, weight: .semibold)).lineLimit(2)
                    Text(l.node.command == nil ? (ext.author.isEmpty ? "Extension" : "by \(ext.author)") : "Command in \(ext.title)")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            if l.node.command == nil, let d = ext.manifest["description"] as? String, !d.isEmpty {
                Text(d).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            if let why = Settings.shared.policy.extensionBlockReason(ext.name) { ManagedNote(why) } // blocked: not in search, won't start
            if l.node.command == nil { actions(ext) }
        }
    }

    @ViewBuilder private func actions(_ ext: InstalledExtension) -> some View {
        HStack(spacing: 8) {
            switch detail.updates[ext.name] {
            case .checking: ProgressView().controlSize(.small); Text("Checking…").font(.caption).foregroundStyle(.secondary)
            case .available(let l): Button("Update…") { nav.store = l.name }.buttonStyle(PaneButton(prominent: true))
            case .upToDate: Label("Up to date", systemImage: "checkmark.circle").font(.caption).foregroundStyle(.secondary)
            case .notInStore: Text("Not in the Store").font(.caption).foregroundStyle(.secondary)
            case .failed(let why):
                Label("Couldn't check", systemImage: "exclamationmark.triangle").font(.caption).foregroundStyle(.orange).help(why)
            case nil: Button("Check for Updates") { detail.checkUpdates([ext]) }.buttonStyle(PaneButton())
            }
            Spacer(minLength: 0)
            Button {
                var items: [(String, () -> Void)] = [("Show in Finder", { NSWorkspace.shared.activateFileViewerSelecting([ext.dir]) })]
                if let url = sourceURL(ext) { items.append(("View Source on GitHub", { NSWorkspace.shared.open(url) })) }
                items += [("Open in Store", { nav.store = ext.name }), ("-", {}), ("Uninstall \(ext.title)…", { ExtensionUninstall.confirm(ext) })]
                PopUp.show(items)
            } label: { Image(systemName: "ellipsis") }
            .buttonStyle(PaneButton())
        }
    }

    private func sourceURL(_ ext: InstalledExtension) -> URL? {
        guard let source = detail.lock[ext.name]?["source"] as? [String: Any], let commit = source["commit"] as? String,
              commit.range(of: "^[0-9a-f]{40}$", options: .regularExpression) != nil else { return nil }
        let path = (source["repo_path"] as? String).flatMap { $0.hasPrefix("extensions/") ? $0 : nil } ?? "extensions/\(ext.name)"
        return URL(string: "https://github.com/raycast/extensions/tree/\(commit)/\(path)")
    }

    private func commandsCard(_ ext: InstalledExtension) -> some View {
        card("Commands") {
            ForEach(ext.commands, id: \.name) { c in
                HStack(spacing: 7) {
                    Group {
                        if let icon = detail.commandIcons[ExtensionRegistry.action(ext, c)] { Image(nsImage: icon).resizable() } else { Color.clear }
                    }
                    .frame(width: 16, height: 16)
                    Text(c.title).font(.callout).lineLimit(1)
                    Spacer(minLength: 4)
                    Text(c.isMenuBar ? "Menu Bar" : c.isView ? "Command" : "No-View").font(.caption).foregroundStyle(.secondary)
                }
            }
        }
    }

    private func commandCard(_ c: ExtensionCommand) -> some View {
        card("Command") {
            if let d = c.manifest["description"] as? String, !d.isEmpty { Text(d).font(.callout).fixedSize(horizontal: false, vertical: true) }
            row("Type", c.isMenuBar ? "Menu Bar" : c.isView ? "View" : "No-View")
            if let interval = c.manifest["interval"] as? String { row("Runs every", interval) }
            if !c.keywords.isEmpty { row("Keywords", c.keywords.joined(separator: ", ")) }
        }
    }

    private func row(_ label: String, _ value: String) -> some View {
        HStack(alignment: .firstTextBaseline) {
            Text(label).font(.callout).foregroundStyle(.secondary)
            Spacer()
            Text(value).font(.callout).multilineTextAlignment(.trailing)
        }
    }

    private func capabilitiesCard(_ l: ExtensionDetailModel.Loaded) -> some View {
        let caps = (l.lock?["capabilities"] as? [String] ?? []).sorted()
        return card("Capabilities (install-time scan)") {
            Text(caps.isEmpty ? "None detected" : caps.joined(separator: " · ")).font(.callout).fixedSize(horizontal: false, vertical: true)
            Hint(Settings.shared.data.sandboxExtensions ? "Runs in a macOS sandbox: network and its own files, plus what the scan found. Never BetterPalette's clipboard or secrets."
                                                       : "Sandbox is OFF (Privacy page). Extensions run with your full permissions.")
        }
    }

    @ViewBuilder private func sourceLine(_ l: ExtensionDetailModel.Loaded) -> some View {
        if let source = l.lock?["source"] as? [String: Any], let commit = source["commit"] as? String {
            let date = (l.lock?["installed_at"] as? String).map { String($0.prefix(10)) } ?? "?"
            Text("Built from raycast/extensions@\(commit.prefix(7))\(source["store"] != nil ? " (Store)" : "") on \(date)")
                .font(.caption).foregroundStyle(.tertiary)
        }
    }

    private func card<C: View>(_ title: String, @ViewBuilder _ content: () -> C) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.system(size: 12, weight: .semibold)).foregroundStyle(.secondary)
            VStack(alignment: .leading, spacing: 6) { content() }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(12)
                .background(RoundedRectangle(cornerRadius: 10).fill(Color.primary.opacity(0.04)))
                .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color.primary.opacity(0.08)))
        }
    }

    private func save(_ l: ExtensionDetailModel.Loaded) {
        let ext = l.node.ext
        var all = ExtensionRegistry.storedPreferences(ext)
        for p in l.prefs.flatMap(\.prefs) {
            guard let v = detail.values[ext.name]?[p.name] else { continue }
            all[p.name] = p.type == "checkbox" ? (v == "true") as Any : v as Any
        }
        _ = ExtensionRegistry.savePreferences(ext, all)
        detail.values[ext.name] = nil
        detail.refresh()
        HUD.show("Saved \(ext.title) preferences")
    }
}

/// One preference, drawn: its title and value, in a field-like box. A click swaps in the real text
/// field (focused) for that row only; dropdowns open an NSMenu; checkboxes are drawn.
private struct PrefRow: View {
    let pref: ExtPreference
    let value: String
    let set: (String) -> Void
    @State private var editing = false
    @State private var text = ""
    @FocusState private var focused: Bool

    private var title: String { (pref.title.isEmpty ? pref.name : pref.title) + (pref.required ? " *" : "") }

    var body: some View { content.padding(.vertical, 2) }

    @ViewBuilder private var content: some View {
        switch pref.type {
        case "checkbox":
            let on = ["true", "1"].contains(value)
            Button { set(on ? "false" : "true") } label: {
                HStack(spacing: 8) {
                    Image(systemName: on ? "checkmark.square.fill" : "square").foregroundStyle(on ? Color.accentColor : Color.secondary)
                    Text(pref.label ?? title).font(.callout).foregroundStyle(.primary)
                    Spacer(minLength: 0)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
        case "dropdown":
            HStack {
                Text(title).font(.callout)
                Spacer()
                Button {
                    PopUp.show(pref.options.map { o in (o.title, { set(o.value) }) }, checked: pref.options.first { $0.value == value }?.title)
                } label: {
                    HStack(spacing: 4) {
                        Text(pref.options.first { $0.value == value }?.title ?? value).font(.callout).lineLimit(1)
                        Image(systemName: "chevron.up.chevron.down").font(.system(size: 9, weight: .semibold)).foregroundStyle(.secondary)
                    }
                }
                .buttonStyle(PaneButton())
            }
        default:
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.callout)
                if editing {
                    Group {
                        if pref.type == "password" { SecureField("", text: $text, prompt: Text(pref.placeholder ?? "")) }
                        else { TextField("", text: $text, prompt: Text(pref.placeholder ?? "")) }
                    }
                    .textFieldStyle(.roundedBorder)
                    .focused($focused)
                    .onSubmit { finish() }
                    .onChange(of: focused) { _, f in if !f { finish() } }
                    .onAppear { text = value; focused = true }
                } else {
                    Text(display).font(.callout).foregroundStyle(value.isEmpty ? .tertiary : .primary).lineLimit(1).truncationMode(.middle)
                        .padding(.horizontal, 6).padding(.vertical, 3)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(RoundedRectangle(cornerRadius: 5).fill(Color(nsColor: .textBackgroundColor).opacity(0.6)))
                        .overlay(RoundedRectangle(cornerRadius: 5).strokeBorder(Color.primary.opacity(0.15)))
                        .contentShape(Rectangle())
                        .onTapGesture { editing = true }
                }
            }
        }
    }

    private var display: String {
        if value.isEmpty { return pref.placeholder ?? (pref.required ? "Required" : "Not set") }
        return pref.type == "password" ? String(repeating: "•", count: min(12, max(6, value.count))) : value
    }

    private func finish() {
        guard editing else { return }
        editing = false
        if text != value { set(text) }
    }
}
