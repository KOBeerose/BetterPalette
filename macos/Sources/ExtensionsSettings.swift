// Settings → Extensions, Raycast v2 style: every installed extension is a sidebar entry of its own
// (under "Extensions", below the feature pages) with a full page: the icon, name and description on
// top, an on/off switch in the toolbar, its preferences as rows (label left, control right), then its
// commands, each with an alias field, a hotkey recorder and a checkbox, then what it can do and where it
// came from. The "Raycast Extensions" feature page is the overview: search, the Store, and one row per
// extension that opens its page.
//
// Built for speed (SettingsPerf.swift times opening a page, toggling, typing an alias, recording a
// hotkey, searching; test.sh fails a median over 50 ms):
// - Rows draw their controls: an alias, a hotkey, a checkbox or a preference value is drawn until you
//   click it, so a page of thirty commands makes no text fields or buttons.
// - The alias and hotkey boxes are small AppKit views (the recorder needs a key monitor anyway).
// - Icons are decoded off the main thread and published once (ExtensionsLibrary).

import AppKit
import Carbon.HIToolbox
import Combine
import SwiftUI

// MARK: - Shared state

/// The installed extensions as Settings shows them (sorted by title), the lock file and update
/// checks. Reloads after an install or uninstall.
final class ExtensionsLibrary: ObservableObject {
    static let shared = ExtensionsLibrary()
    enum UpdateState: Equatable { case checking, upToDate, available(StoreExtension), notInStore, failed(String) }

    @Published private(set) var installed: [InstalledExtension] = []
    @Published private(set) var updates: [String: UpdateState] = [:]
    /// Settings.disabledCommands, published only when it changes: the overview and the toolbar switch
    /// don't redraw for an alias typed elsewhere.
    @Published private(set) var disabled: [String] = Settings.shared.data.disabledCommands
    private var sink: AnyCancellable?
    private(set) var lock: [String: [String: Any]] = [:]
    /// Lowercased search text per extension: its own words, and its commands' (title, subtitle, keywords).
    private(set) var haystacks: [String: (own: String, commands: [(title: String, text: String)])] = [:]
    private var observer: NSObjectProtocol?

    private init() {
        reload()
        observer = NotificationCenter.default.addObserver(forName: ExtensionStore.changed, object: nil, queue: .main) { [weak self] _ in self?.reload() }
        sink = Settings.shared.$data.map(\.disabledCommands).removeDuplicates().sink { [weak self] in self?.disabled = $0 }
    }

    func reload() {
        installed = ExtensionRegistry.installed.sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
        lock = ExtensionRegistry.lock()
        haystacks = Dictionary(uniqueKeysWithValues: installed.map { e in
            (e.name, ([e.title, e.name, e.author, e.manifest["description"] as? String ?? ""].joined(separator: " ").lowercased(),
                      e.commands.map { c in (c.title, ([c.title, c.subtitle] + c.keywords).joined(separator: " ").lowercased()) }))
        })
    }

    func find(_ name: String) -> InstalledExtension? { installed.first { $0.name == name } }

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

    var available: [StoreExtension] {
        updates.values.compactMap { if case .available(let l) = $0 { return l } else { return nil } }.sorted { $0.title < $1.title }
    }

    // On and off: an extension is its commands (Settings.disabledCommands).
    static func actions(_ ext: InstalledExtension) -> [String] { ext.commands.map { ExtensionRegistry.action(ext, $0) } }
    static func enabledCount(_ ext: InstalledExtension, _ disabled: [String]) -> Int {
        let off = Set(disabled)
        return actions(ext).filter { !off.contains($0) }.count
    }
    static func setEnabled(_ actions: [String], _ on: Bool) {
        var disabled = Settings.shared.data.disabledCommands
        if on { disabled.removeAll { actions.contains($0) } } else { disabled = Array(Set(disabled + actions)).sorted() }
        if disabled != Settings.shared.data.disabledCommands { Settings.shared.data.disabledCommands = disabled }
    }
}

/// Extension and command icons for Settings, decoded off the main thread. Apart from the library, so an
/// icon landing redraws only the icon views, not the pages; icons that land together publish once.
final class ExtIconStore: ObservableObject {
    static let shared = ExtIconStore()
    @Published private(set) var icons: [String: NSImage] = [:]
    private var loading = Set<String>()
    private var landed: [String: NSImage] = [:]

    /// "ext:<name>" or a command's action, decoded at `points`. A miss loads off the main thread; until
    /// it lands the caller draws a placeholder.
    func icon(_ key: String, points: CGFloat) -> NSImage? {
        let k = key + "@\(Int(points))"
        if let hit = icons[k] ?? ExtensionRegistry.cachedIcon(key, points: points) { return hit }
        guard loading.insert(k).inserted else { return nil }
        DispatchQueue.main.async { // not while SwiftUI is evaluating a body
            ExtensionRegistry.loadIcon(key, points: points) { [weak self] image in
                guard let self, let image else { return }
                if self.landed.isEmpty { DispatchQueue.main.async { self.icons.merge(self.landed) { $1 }; self.landed = [:] } }
                self.landed[k] = image
            }
        }
        return nil
    }
}

/// What a capability from the install-time scan means, in a few words.
enum ExtCapability {
    static let info: [String: (symbol: String, label: String)] = [
        "network": ("network", "Talks to the network"), "fs": ("doc", "Reads and writes files"), "homedir": ("house", "Looks in your home folder"),
        "child_process": ("terminal", "Runs other programs"), "applescript": ("applescript", "Runs AppleScript"),
        "native": ("cpu", "Includes native Swift or Rust code"), "clipboard": ("doc.on.clipboard", "Uses the clipboard"),
        "selection": ("text.cursor", "Reads selected text and Finder items"), "oauth": ("person.badge.key", "Signs in to a service (OAuth)"),
        "ai": ("sparkles", "Asks AI (your provider)"), "env": ("gearshape", "Reads environment variables"),
        "menubar": ("menubar.rectangle", "Adds a menu bar item"), "browser": ("safari", "Reads browser tabs and pages"),
        "windows": ("macwindow", "Lists and moves windows"),
    ]
    static func symbol(_ key: String) -> String { info[key]?.symbol ?? "circle" }
    static func label(_ key: String) -> String { info[key]?.label ?? key }
}

// MARK: - Building blocks

/// A pane button drawn by SwiftUI (no NSButton made per row, unlike the bordered styles).
struct PaneButton: ButtonStyle {
    var prominent = false
    var destructive = false
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12, weight: prominent ? .semibold : .regular))
            .foregroundStyle(prominent ? Color.white : destructive ? Color.red : Color.primary)
            .padding(.horizontal, 10).frame(minHeight: 24)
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

/// A drawn switch (a SwiftUI Toggle makes an NSSwitch per row).
struct MiniSwitch: View {
    let on: Bool
    var mixed = false
    let toggle: () -> Void
    var body: some View {
        Button(action: toggle) {
            Capsule().fill(on ? Color.accentColor.opacity(mixed ? 0.55 : 1) : Color.primary.opacity(0.16))
                .frame(width: 30, height: 17)
                .overlay(alignment: on ? .trailing : .leading) {
                    // A hairline, not a shadow: a blurred shadow per switch was most of a page's drawing time.
                    Circle().fill(Color.white).overlay(Circle().strokeBorder(Color.black.opacity(0.12), lineWidth: 0.5)).padding(2)
                }
                .animation(.easeOut(duration: 0.15), value: on)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

/// A drawn checkbox.
struct MiniCheck: View {
    let on: Bool
    let toggle: () -> Void
    var body: some View {
        Button(action: toggle) {
            RoundedRectangle(cornerRadius: 4, style: .continuous)
                .fill(on ? Color.accentColor : Color.primary.opacity(0.08))
                .overlay(RoundedRectangle(cornerRadius: 4, style: .continuous).strokeBorder(on ? Color.clear : Color.primary.opacity(0.25)))
                .overlay { if on { Image(systemName: "checkmark").font(.system(size: 9, weight: .heavy)).foregroundStyle(.white) } }
                .frame(width: 15, height: 15)
                .padding(4)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

/// A grouped card, the look of the other Settings pages' sections (and of Raycast v2's).
struct SettingsCard<Content: View>: View {
    @ViewBuilder let content: Content
    var body: some View {
        VStack(alignment: .leading, spacing: 0) { content }
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(0.045)))
            .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.06)))
    }
}

extension View {
    /// One row of a card that's split into lazy rows: the card's fill, its side edges, and its rounded top
    /// or bottom on the first and last rows.
    func cardSlice(first: Bool, last: Bool) -> some View {
        background {
            UnevenRoundedRectangle(topLeadingRadius: first ? 10 : 0, bottomLeadingRadius: last ? 10 : 0,
                                   bottomTrailingRadius: last ? 10 : 0, topTrailingRadius: first ? 10 : 0, style: .circular)
                .fill(Color.primary.opacity(0.045))
                .overlay(CardEdges(first: first, last: last).stroke(Color.primary.opacity(0.06), lineWidth: 1))
        }
    }
}

/// The outline of a card slice: both sides always, the top only on the first row, the bottom only on the last.
private struct CardEdges: Shape {
    let first: Bool
    let last: Bool
    func path(in full: CGRect) -> Path {
        let rect = full.insetBy(dx: 0.5, dy: 0)
        let r: CGFloat = 9.5
        let top = first ? rect.minY + 0.5 : rect.minY, bottom = last ? rect.maxY - 0.5 : rect.maxY
        var p = Path()
        if first {
            p.move(to: CGPoint(x: rect.minX, y: top + r))
            p.addArc(tangent1End: CGPoint(x: rect.minX, y: top), tangent2End: CGPoint(x: rect.minX + r, y: top), radius: r)
            p.addLine(to: CGPoint(x: rect.maxX - r, y: top))
            p.addArc(tangent1End: CGPoint(x: rect.maxX, y: top), tangent2End: CGPoint(x: rect.maxX, y: top + r), radius: r)
        } else {
            p.move(to: CGPoint(x: rect.maxX, y: top))
        }
        if last {
            p.addLine(to: CGPoint(x: rect.maxX, y: bottom - r))
            p.addArc(tangent1End: CGPoint(x: rect.maxX, y: bottom), tangent2End: CGPoint(x: rect.maxX - r, y: bottom), radius: r)
            p.addLine(to: CGPoint(x: rect.minX + r, y: bottom))
            p.addArc(tangent1End: CGPoint(x: rect.minX, y: bottom), tangent2End: CGPoint(x: rect.minX, y: bottom - r), radius: r)
        } else {
            p.addLine(to: CGPoint(x: rect.maxX, y: bottom))
            p.move(to: CGPoint(x: rect.minX, y: bottom))
        }
        p.addLine(to: CGPoint(x: rect.minX, y: first ? top + r : top))
        return p
    }
}

struct CardTitle: View {
    let title: String
    var trailing: String? = nil
    init(_ title: String, trailing: String? = nil) { self.title = title; self.trailing = trailing }
    var body: some View {
        HStack(alignment: .firstTextBaseline) {
            Text(title).font(.system(size: 13, weight: .semibold))
            Spacer()
            if let trailing { Text(trailing).font(.system(size: 11.5)).foregroundStyle(.tertiary) }
        }
        .padding(.horizontal, 4).padding(.top, 22).padding(.bottom, 8)
    }
}

/// A hairline between card rows, inset like a grouped form's.
struct RowDivider: View {
    var inset: CGFloat = 14
    var body: some View { Rectangle().fill(Color.primary.opacity(0.07)).frame(height: 1).padding(.leading, inset) }
}

/// Label on the left, value or control on the right.
struct InfoRow<Value: View>: View {
    let label: String
    @ViewBuilder let value: Value
    var body: some View {
        HStack(spacing: 12) {
            Text(label).font(.system(size: 13))
            Spacer(minLength: 12)
            value.font(.system(size: 12.5)).foregroundStyle(.secondary)
        }
        .padding(.horizontal, 14).frame(minHeight: 40)
    }
}

private struct ExtIcon: View {
    @ObservedObject private var store = ExtIconStore.shared
    let key: String
    let size: CGFloat
    var body: some View {
        Group {
            if let image = store.icon(key, points: size) { Image(nsImage: image).resizable().interpolation(.high) }
            else { RoundedRectangle(cornerRadius: size * 0.22, style: .continuous).fill(Color.primary.opacity(0.07)) }
        }
        .frame(width: size, height: size)
    }
}

// MARK: - Sidebar

/// "Extensions" in the Settings sidebar: one entry per installed extension.
struct ExtensionSidebarSection: View {
    @ObservedObject var nav: SettingsNavigation
    @ObservedObject private var library = ExtensionsLibrary.shared
    let filter: String
    var emptyNote: String? = nil

    var body: some View {
        let words = filter.lowercased().split(separator: " ")
        let shown = words.isEmpty ? library.installed : library.installed.filter { e in words.allSatisfy { library.haystacks[e.name]?.own.contains($0) ?? false } }
        if !shown.isEmpty {
            if words.isEmpty {
                Color.clear.frame(height: 14)
                Text("Extensions").font(.system(size: 11, weight: .semibold)).foregroundStyle(.secondary).padding(.horizontal, 10).padding(.bottom, 4)
            }
            ForEach(shown, id: \.name) { e in row(e) }
        } else if let emptyNote {
            Text(emptyNote).font(.callout).foregroundStyle(.secondary).padding(10)
        }
    }

    private func row(_ e: InstalledExtension) -> some View {
        SidebarExtensionRow(ext: e, current: nav.page == .extensions && nav.ext == e.name, nav: nav).equatable()
    }
}

/// Equatable: a navigation redraws only the two rows whose highlight changed, not all of them.
private struct SidebarExtensionRow: View, Equatable {
    let ext: InstalledExtension
    let current: Bool
    let nav: SettingsNavigation

    static func == (a: Self, b: Self) -> Bool { a.ext.name == b.ext.name && a.ext.title == b.ext.title && a.current == b.current }

    var body: some View {
        Button { nav.open(ext: ext.name) } label: {
            HStack(spacing: 9) {
                ExtIcon(key: "ext:" + ext.name, size: 20).frame(width: 22, height: 22)
                Text(ext.title).font(.system(size: 13, weight: current ? .medium : .regular)).foregroundStyle(.primary).lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8).padding(.vertical, 5)
            .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(current ? Color.primary.opacity(0.1) : .clear))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .contextMenu {
            Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([ext.dir]) }
            Button("Uninstall \(ext.title)…") { ExtensionUninstall.confirm(ext, nav: nav) }
        }
    }
}

/// The toolbar's right side on an extension's page: all its commands on or off.
struct ExtensionToolbarActions: View {
    let name: String
    @ObservedObject var nav: SettingsNavigation
    @ObservedObject private var library = ExtensionsLibrary.shared

    var body: some View {
        if let ext = library.find(name) {
            let on = ExtensionsLibrary.enabledCount(ext, library.disabled)
            MiniSwitch(on: on > 0, mixed: on > 0 && on < ext.commands.count) {
                ExtensionsLibrary.setEnabled(ExtensionsLibrary.actions(ext), on == 0)
            }
            .help(on > 0 ? "Turn off all of \(ext.title)'s commands" : "Turn on all of \(ext.title)'s commands")
            .padding(.trailing, 4)
        }
    }
}

enum ExtensionUninstall {
    /// Asks first; the folder (bundles, storage, preferences) goes to the Trash.
    static func confirm(_ ext: InstalledExtension, nav: SettingsNavigation? = nil) {
        let alert = NSAlert()
        alert.messageText = "Uninstall \(ext.title)?"
        alert.informativeText = "Its folder, with its storage and preferences, goes to the Trash. Its aliases and hotkeys are removed."
        alert.addButton(withTitle: "Move to Trash")
        alert.addButton(withTitle: "Cancel")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        do {
            try ExtensionStore.uninstall(ext.name)
            nav?.forget(ext: ext.name)
            HUD.show("\(ext.title) is in the Trash")
        } catch {
            NSAlert(error: error).runModal()
        }
    }
}

// MARK: - Overview page

struct ExtensionsPage: View {
    @ObservedObject var nav: SettingsNavigation
    @ObservedObject private var library = ExtensionsLibrary.shared
    @State private var filter = ""

    private struct Shown { let ext: InstalledExtension; let matched: [String] }

    private var shown: [Shown] {
        let words = filter.lowercased().split(separator: " ")
        guard !words.isEmpty else { return library.installed.map { Shown(ext: $0, matched: []) } }
        return library.installed.compactMap { e in
            guard let h = library.haystacks[e.name] else { return nil }
            if words.allSatisfy({ h.own.contains($0) }) { return Shown(ext: e, matched: []) }
            let hits = h.commands.filter { c in words.allSatisfy { c.text.contains($0) } }.map(\.title)
            return hits.isEmpty ? nil : Shown(ext: e, matched: hits)
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                HStack(spacing: 7) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                    TextField("Search extensions and commands…", text: $filter).textFieldStyle(.plain)
                    if !filter.isEmpty { Button { filter = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(.tertiary) }.buttonStyle(.plain) }
                }
                .font(.system(size: 13))
                .padding(.horizontal, 10).frame(height: 30)
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.primary.opacity(0.06)))
                .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
                Button {
                    PopUp.show([("Check All for Updates", { library.checkUpdates(library.installed) }),
                                ("Show Extensions Folder", { NSWorkspace.shared.activateFileViewerSelecting([ExtensionRegistry.installDirectory]) })])
                } label: { Image(systemName: "ellipsis").frame(height: 30) }
                .buttonStyle(PaneButton())
                .help("More")
                Button { nav.store = "" } label: { Label("Browse Store", systemImage: "bag").frame(height: 30) }
                    .buttonStyle(PaneButton(prominent: true))
                    .help("Find a Raycast extension and install it from source")
            }
            .padding(.top, 10)
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0) {
                    if !library.available.isEmpty { updates }
                    let rows = shown
                    CardTitle(filter.isEmpty ? "Installed" : "Matches", trailing: "\(rows.count) extension\(rows.count == 1 ? "" : "s")")
                    if rows.isEmpty {
                        SettingsCard {
                            VStack(spacing: 8) {
                                Image(systemName: "puzzlepiece.extension").font(.system(size: 26)).foregroundStyle(.tertiary)
                                Text(library.installed.isEmpty ? "No extensions yet" : "Nothing matches “\(filter)”").foregroundStyle(.secondary)
                                if library.installed.isEmpty || !filter.isEmpty {
                                    Button(filter.isEmpty ? "Browse Store" : "Search the Store for “\(filter)”") { nav.store = filter }.buttonStyle(PaneButton(prominent: true))
                                }
                            }
                            .frame(maxWidth: .infinity).padding(.vertical, 28)
                        }
                    } else {
                        SettingsCard {
                            ForEach(Array(rows.enumerated()), id: \.element.ext.name) { i, s in
                                if i > 0 { RowDivider(inset: 56) }
                                OverviewRow(ext: s.ext, matched: s.matched, enabled: ExtensionsLibrary.enabledCount(s.ext, library.disabled),
                                            update: library.updates[s.ext.name]) { nav.open(ext: s.ext.name) }
                                    .equatable()
                            }
                        }
                    }
                    Hint("Raycast extensions are built here from their source and run in their own macOS sandbox. Aliases and hotkeys for every command are also on Commands & Hotkeys.")
                        .font(.system(size: 11.5)).padding(.horizontal, 4).padding(.top, 10)
                }
                .padding(.bottom, 24)
            }
        }
        .frame(maxWidth: 760)
        .padding(.horizontal, 28)
        .frame(maxWidth: .infinity)
    }

    private var updates: some View {
        VStack(alignment: .leading, spacing: 0) {
            CardTitle("Updates")
            SettingsCard {
                ForEach(Array(library.available.enumerated()), id: \.element.name) { i, l in
                    if i > 0 { RowDivider() }
                    InfoRow(label: l.title) {
                        Button("Update…") { nav.store = l.name }.buttonStyle(PaneButton(prominent: true))
                    }
                }
            }
        }
    }
}

/// Equatable: a keystroke in the search redraws only the rows that changed.
private struct OverviewRow: View, Equatable {
    let ext: InstalledExtension
    let matched: [String]
    let enabled: Int
    let update: ExtensionsLibrary.UpdateState?
    let open: () -> Void
    @State private var hovered = false

    static func == (a: Self, b: Self) -> Bool { a.ext.name == b.ext.name && a.matched == b.matched && a.enabled == b.enabled && a.update == b.update }

    var body: some View {
        HStack(spacing: 12) {
            ExtIcon(key: "ext:" + ext.name, size: 30)
                .opacity(enabled == 0 ? 0.45 : 1)
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 6) {
                    Text(ext.title).font(.system(size: 13, weight: .medium)).foregroundStyle(enabled == 0 ? .secondary : .primary).lineLimit(1)
                    if case .available = update { Tag("Update", color: .accentColor) }
                    if Settings.shared.policy.extensionBlockReason(ext.name) != nil { Tag("Blocked", color: .orange) }
                }
                Text(matched.isEmpty ? (ext.manifest["description"] as? String ?? "") : matched.joined(separator: " · "))
                    .font(.system(size: 11.5)).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 12)
            Text(ext.commands.count == 1 ? "1 command" : enabled == ext.commands.count || enabled == 0 ? "\(ext.commands.count) commands" : "\(enabled) of \(ext.commands.count) on")
                .font(.system(size: 11.5)).foregroundStyle(.tertiary).fixedSize()
            MiniSwitch(on: enabled > 0, mixed: enabled > 0 && enabled < ext.commands.count) {
                ExtensionsLibrary.setEnabled(ExtensionsLibrary.actions(ext), enabled == 0)
            }
            Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold)).foregroundStyle(.tertiary)
        }
        .padding(.horizontal, 14).padding(.vertical, 9)
        .background(hovered ? Color.primary.opacity(0.04) : .clear)
        .contentShape(Rectangle())
        .onHover { hovered = $0 }
        .onTapGesture(perform: open)
    }
}

private struct Tag: View {
    let text: String
    let color: Color
    init(_ text: String, color: Color) { self.text = text; self.color = color }
    var body: some View {
        Text(text).font(.system(size: 10, weight: .semibold)).foregroundStyle(color)
            .padding(.horizontal, 5).padding(.vertical, 1.5)
            .background(RoundedRectangle(cornerRadius: 4, style: .continuous).fill(color.opacity(0.14)))
    }
}

// MARK: - An extension's page

struct ExtensionPage: View {
    let name: String
    @ObservedObject var nav: SettingsNavigation
    @ObservedObject private var library = ExtensionsLibrary.shared
    @ObservedObject private var settings = Settings.shared
    @State private var stored: [String: Any] = [:]
    @State private var loaded = false
    @State private var expanded: Set<String> = []

    var body: some View {
        if let ext = library.find(name) {
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0) {
                    hero(ext)
                    if let why = settings.policy.extensionBlockReason(ext.name) { ManagedNote(why).padding(.horizontal, 4).padding(.top, 6) }
                    let shared = ExtensionRegistry.declaredPreferences(ext, nil)
                    if !shared.isEmpty {
                        CardTitle("Preferences")
                        ForEach(Array(shared.enumerated()), id: \.element.name) { i, p in
                            VStack(spacing: 0) {
                                if i > 0 { RowDivider() }
                                PrefRow(pref: p, value: value(p)) { save(ext, p, $0) }
                            }
                            .cardSlice(first: i == 0, last: i == shared.count - 1)
                        }
                    }
                    commands(ext)
                    permissions(ext)
                    about(ext)
                }
                .frame(maxWidth: 760)
                .padding(.horizontal, 28).padding(.bottom, 28)
                .frame(maxWidth: .infinity)
            }
            .onAppear {
                guard !loaded else { return }
                loaded = true
                stored = ExtensionRegistry.storedPreferences(ext)
            }
        } else {
            Text("\(name) isn't installed any more.").foregroundStyle(.secondary).frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private func value(_ p: ExtPreference) -> String {
        stored[p.name].map { "\($0)" } ?? p.defaultValue.map { "\($0)" } ?? ""
    }

    /// Saved as soon as a value is committed (↩, leaving the field, a pick), like Raycast.
    private func save(_ ext: InstalledExtension, _ p: ExtPreference, _ v: String) {
        let value: Any = p.type == "checkbox" ? (v == "true") : v
        if ExtensionRegistry.savePreferences(ext, [p.name: value]) { stored[p.name] = value } else { HUD.show("Couldn't save \(ext.title)'s preferences") }
    }

    private func hero(_ ext: InstalledExtension) -> some View {
        VStack(spacing: 6) {
            ExtIcon(key: "ext:" + ext.name, size: 52)
            Text(ext.title).font(.system(size: 20, weight: .bold)).multilineTextAlignment(.center)
            if let d = ext.manifest["description"] as? String, !d.isEmpty {
                Text(d).font(.system(size: 12.5)).foregroundStyle(.secondary).multilineTextAlignment(.center).frame(maxWidth: 460).fixedSize(horizontal: false, vertical: true)
            }
        }
        .frame(maxWidth: .infinity)
        .padding(.bottom, 4)
    }

    @ViewBuilder private func commands(_ ext: InstalledExtension) -> some View {
        let on = ExtensionsLibrary.enabledCount(ext, settings.data.disabledCommands)
        CardTitle("Commands", trailing: on == ext.commands.count ? "\(ext.commands.count)" : "\(on) of \(ext.commands.count) on")
        // One lazy child per command, each drawing its slice of the card: only the rows on screen are made.
        ForEach(Array(ext.commands.enumerated()), id: \.element.name) { i, c in
            let action = ExtensionRegistry.action(ext, c)
            let prefs = ExtensionRegistry.declaredPreferences(ext, c).filter { $0.command != nil }
            VStack(spacing: 0) {
                if i > 0 { RowDivider(inset: 44) }
                CommandRow(ext: ext, command: c, action: action, disabled: settings.data.disabledCommands.contains(action),
                           alias: settings.data.aliases[action], hotkey: settings.data.hotkeyValue(action),
                           hasPrefs: !prefs.isEmpty, expanded: expanded.contains(c.name)) {
                    if expanded.remove(c.name) == nil { expanded.insert(c.name) }
                }
                .equatable()
                if expanded.contains(c.name) {
                    VStack(spacing: 0) {
                        ForEach(Array(prefs.enumerated()), id: \.element.name) { j, p in
                            if j > 0 { RowDivider() }
                            PrefRow(pref: p, value: value(p)) { save(ext, p, $0) }
                        }
                    }
                    .background(Color.primary.opacity(0.03))
                    .padding(.leading, 30)
                }
            }
            .cardSlice(first: i == 0, last: i == ext.commands.count - 1)
        }
    }

    @ViewBuilder private func permissions(_ ext: InstalledExtension) -> some View {
        let caps = library.lock[ext.name]?["capabilities"] as? [String] ?? []
        CardTitle("What It Can Do")
        SettingsCard {
            if caps.isEmpty {
                InfoRow(label: "Nothing notable found") { EmptyView() }
            }
            ForEach(Array(caps.enumerated()), id: \.element) { i, key in
                if i > 0 { RowDivider(inset: 44) }
                HStack(spacing: 10) {
                    Image(systemName: ExtCapability.symbol(key)).font(.system(size: 13)).foregroundStyle(.secondary).frame(width: 20)
                    Text(ExtCapability.label(key)).font(.system(size: 13))
                    Spacer()
                }
                .padding(.horizontal, 14).frame(minHeight: 36)
            }
        }
        Hint(settings.data.sandboxExtensions
             ? "Found by scanning its source when it was installed. It runs in a macOS sandbox: the network and its own files, plus what's listed here; never BetterPalette's clipboard history or secrets."
             : "Found by scanning its source when it was installed. The extension sandbox is off (Privacy & Permissions), so it runs with your full permissions.")
            .font(.system(size: 11.5)).padding(.horizontal, 4).padding(.top, 8)
    }

    @ViewBuilder private func about(_ ext: InstalledExtension) -> some View {
        let lock = library.lock[ext.name]
        let source = lock?["source"] as? [String: Any]
        CardTitle("About")
        SettingsCard {
            if !ext.author.isEmpty { InfoRow(label: "Author") { Text(ext.author) }; RowDivider() }
            if let at = (lock?["installed_at"] as? String).flatMap({ ISO8601DateFormatter().date(from: $0) }) {
                InfoRow(label: "Installed") { Text(at.formatted(date: .abbreviated, time: .shortened)) }
                RowDivider()
            }
            if let commit = source?["commit"] as? String {
                InfoRow(label: "Source") {
                    if let url = sourceURL(ext, source) {
                        Button { NSWorkspace.shared.open(url) } label: {
                            HStack(spacing: 3) { Text("raycast/extensions@\(commit.prefix(7))"); Image(systemName: "arrow.up.right").font(.system(size: 9, weight: .semibold)) }
                                .foregroundStyle(Color.accentColor)
                        }
                        .buttonStyle(.plain)
                    } else { Text("raycast/extensions@\(commit.prefix(7))") }
                }
                RowDivider()
            }
            InfoRow(label: "Updates") { updateStatus(ext) }
            RowDivider()
            InfoRow(label: "Folder") {
                Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([ext.dir]) }.buttonStyle(PaneButton())
            }
        }
        HStack {
            Spacer()
            Button("Uninstall \(ext.title)…") { ExtensionUninstall.confirm(ext, nav: nav) }.buttonStyle(PaneButton(destructive: true))
        }
        .padding(.top, 14)
    }

    @ViewBuilder private func updateStatus(_ ext: InstalledExtension) -> some View {
        switch library.updates[ext.name] {
        case .checking: HStack(spacing: 6) { ProgressView().controlSize(.small); Text("Checking…") }
        case .available(let l): Button("Update to the latest…") { nav.store = l.name }.buttonStyle(PaneButton(prominent: true))
        case .upToDate: Label("Up to date", systemImage: "checkmark.circle")
        case .notInStore: Text("Not in the Store")
        case .failed(let why): Label("Couldn't check", systemImage: "exclamationmark.triangle").foregroundStyle(.orange).help(why)
        case nil: Button("Check for Updates") { library.checkUpdates([ext]) }.buttonStyle(PaneButton())
        }
    }

    private func sourceURL(_ ext: InstalledExtension, _ source: [String: Any]?) -> URL? {
        guard let commit = source?["commit"] as? String, commit.range(of: "^[0-9a-f]{40}$", options: .regularExpression) != nil else { return nil }
        let path = (source?["repo_path"] as? String).flatMap { $0.hasPrefix("extensions/") ? $0 : nil } ?? "extensions/\(ext.name)"
        return URL(string: "https://github.com/raycast/extensions/tree/\(commit)/\(path)")
    }
}

/// Equatable: turning one command off, or typing its alias, redraws that row only.
private struct CommandRow: View, Equatable {
    static func == (a: Self, b: Self) -> Bool {
        a.action == b.action && a.disabled == b.disabled && a.alias == b.alias && a.hotkey == b.hotkey && a.hasPrefs == b.hasPrefs && a.expanded == b.expanded
    }

    let ext: InstalledExtension
    let command: ExtensionCommand
    let action: String
    let disabled: Bool
    let alias: String?
    let hotkey: HotkeyValue?
    let hasPrefs: Bool
    let expanded: Bool
    let toggleExpanded: () -> Void

    private var kind: String? {
        if command.isMenuBar { return "Menu Bar" }
        if command.interval != nil { return "Background" }
        return nil
    }

    var body: some View {
        HStack(spacing: 10) {
            ExtIcon(key: action, size: 20).opacity(disabled ? 0.45 : 1)
            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 6) {
                    if hasPrefs {
                        // Raycast's "Title ›": the command's own preferences open below it.
                        Button(action: toggleExpanded) {
                            HStack(spacing: 4) {
                                Text(command.title).font(.system(size: 13)).foregroundStyle(disabled ? .secondary : .primary).lineLimit(1)
                                Image(systemName: "chevron.right").font(.system(size: 9, weight: .bold)).foregroundStyle(.secondary)
                                    .rotationEffect(.degrees(expanded ? 90 : 0))
                            }
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .help(expanded ? "Hide this command's preferences" : "Show this command's preferences")
                    } else {
                        Text(command.title).font(.system(size: 13)).foregroundStyle(disabled ? .secondary : .primary).lineLimit(1)
                    }
                    if let kind { Tag(kind, color: .secondary) }
                }
                if let d = command.manifest["description"] as? String, !d.isEmpty {
                    Text(d).font(.system(size: 11.5)).foregroundStyle(.tertiary).lineLimit(1)
                }
            }
            .layoutPriority(1)
            Spacer(minLength: 8)
            AliasBox(action: action, alias: alias).frame(width: 104, height: 24)
            HotkeyBox(action: action, value: hotkey).frame(width: 128, height: 24)
            MiniCheck(on: !disabled) { ExtensionsLibrary.setEnabled([action], disabled) }
                .help(disabled ? "Off: not in search" : "On")
        }
        .padding(.leading, 14).padding(.trailing, 10).frame(minHeight: 44)
    }
}

// MARK: - Preferences

/// One preference: its title (and description) on the left, its control on the right. Text values are
/// drawn until clicked; the real field exists only while you type.
private struct PrefRow: View {
    let pref: ExtPreference
    let value: String
    let set: (String) -> Void

    private var title: String { pref.type == "checkbox" ? (pref.label ?? pref.title) : pref.title.isEmpty ? pref.name : pref.title }

    var body: some View {
        HStack(alignment: .center, spacing: 16) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 6) {
                    Text(title).font(.system(size: 13))
                    if pref.required && value.isEmpty { Tag("Required", color: .orange) }
                }
                if !pref.description.isEmpty {
                    Text(pref.description).font(.system(size: 11.5)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 12)
            control
        }
        .padding(.horizontal, 14).padding(.vertical, 9).frame(minHeight: 44)
    }

    @ViewBuilder private var control: some View {
        switch pref.type {
        case "checkbox":
            let on = ["true", "1"].contains(value)
            MiniSwitch(on: on) { set(on ? "false" : "true") }
        case "dropdown":
            Button {
                PopUp.show(pref.options.map { o in (o.title, { set(o.value) }) }, checked: pref.options.first { $0.value == value }?.title)
            } label: {
                HStack(spacing: 5) {
                    // Nothing saved and no default: the extension gets the first option, as in Raycast.
                    Text(pref.options.first { $0.value == value }?.title ?? (value.isEmpty ? pref.options.first?.title ?? "Choose" : value)).lineLimit(1)
                    Image(systemName: "chevron.up.chevron.down").font(.system(size: 9, weight: .semibold)).foregroundStyle(.secondary)
                }
            }
            .buttonStyle(PaneButton())
        case "file", "directory", "appPicker":
            HStack(spacing: 8) {
                if !value.isEmpty { Text((value as NSString).lastPathComponent).font(.system(size: 12.5)).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle).help(value) }
                Button(pref.type == "directory" ? "Choose Folder…" : pref.type == "appPicker" ? "Choose App…" : "Choose File…") { choose() }.buttonStyle(PaneButton())
            }
        default:
            InlineField(value: value, placeholder: pref.placeholder ?? (pref.required ? "Required" : "Not set"), secure: pref.type == "password", commit: set)
        }
    }

    private func choose() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = pref.type == "directory"
        panel.canChooseFiles = pref.type != "directory"
        if pref.type == "appPicker" { panel.directoryURL = URL(fileURLWithPath: "/Applications"); panel.allowedContentTypes = [.application] }
        if panel.runModal() == .OK, let url = panel.url { set(url.path) }
    }
}

/// A value drawn in a field-like box; a click swaps in the real (plain) text field in the same box.
private struct InlineField: View {
    let value: String
    let placeholder: String
    var secure = false
    var width: CGFloat = 240
    let commit: (String) -> Void
    @State private var editing = false
    @State private var text = ""
    @FocusState private var focused: Bool

    var body: some View {
        ZStack(alignment: .leading) {
            if editing {
                Group {
                    if secure { SecureField("", text: $text, prompt: Text(placeholder)) } else { TextField("", text: $text, prompt: Text(placeholder)) }
                }
                .textFieldStyle(.plain)
                .focused($focused)
                .onSubmit(finish)
                .onExitCommand { editing = false }
                .onChange(of: focused) { _, f in if !f { finish() } }
                .onAppear { text = value; focused = true }
            } else {
                Text(display).foregroundStyle(value.isEmpty ? .tertiary : .primary).lineLimit(1).truncationMode(.middle)
            }
        }
        .font(.system(size: 12.5))
        .padding(.horizontal, 8)
        .frame(width: width, height: 26, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(Color.primary.opacity(0.06)))
        .overlay(RoundedRectangle(cornerRadius: 6, style: .continuous).strokeBorder(editing ? Color.accentColor.opacity(0.8) : Color.primary.opacity(0.1)))
        .contentShape(Rectangle())
        .onTapGesture { if !editing { editing = true } }
    }

    private var display: String {
        if value.isEmpty { return placeholder }
        return secure ? String(repeating: "•", count: min(14, max(8, value.count))) : value
    }

    private func finish() {
        guard editing else { return }
        editing = false
        if text != value { commit(text) }
    }
}

// MARK: - Alias and hotkey boxes

/// A field-like box drawn in AppKit, shared by the alias and hotkey boxes.
class FieldBoxView: NSView {
    var active = false { didSet { needsDisplay = true } }
    private var hovered = false { didSet { if hovered != oldValue { needsDisplay = true } } }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeInActiveApp, .inVisibleRect], owner: self))
    }
    override func mouseEntered(with event: NSEvent) { hovered = true }
    override func mouseExited(with event: NSEvent) { hovered = false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    func drawBox() {
        let r = bounds.insetBy(dx: 0.5, dy: 0.5)
        let path = NSBezierPath(roundedRect: r, xRadius: 6, yRadius: 6)
        NSColor.labelColor.withAlphaComponent(hovered || active ? 0.08 : 0.05).setFill()
        path.fill()
        (active ? NSColor.controlAccentColor : NSColor.labelColor.withAlphaComponent(0.1)).setStroke()
        path.lineWidth = 1
        path.stroke()
    }

    func drawLabel(_ text: String, color: NSColor, centered: Bool = false) {
        let style = NSMutableParagraphStyle()
        style.lineBreakMode = .byTruncatingTail
        style.alignment = centered ? .center : .left
        let font = NSFont.systemFont(ofSize: 12)
        let s = NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: color, .paragraphStyle: style])
        let h = ceil(font.ascender - font.descender)
        s.draw(with: NSRect(x: 8, y: (bounds.height - h) / 2, width: bounds.width - 16, height: h), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
    }
}

private struct AliasBox: NSViewRepresentable {
    let action: String
    let alias: String?
    func makeNSView(context: Context) -> AliasBoxView { AliasBoxView() }
    func updateNSView(_ v: AliasBoxView, context: Context) { v.show(action, alias ?? "") }
}

/// An alias, drawn; a click puts a real text field in the box until editing ends (↩, ⇥, ⎋ or clicking
/// away), and it's saved then, not on every keystroke.
final class AliasBoxView: FieldBoxView, NSTextFieldDelegate {
    private var action = ""
    private var alias = ""
    private var editor: NSTextField?

    func show(_ action: String, _ alias: String) {
        if editor != nil, action != self.action { endEditing() }
        guard action != self.action || alias != self.alias else { return }
        self.action = action
        self.alias = alias
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        drawBox()
        guard editor == nil else { return }
        drawLabel(alias.isEmpty ? "Add Alias" : alias, color: alias.isEmpty ? .tertiaryLabelColor : .labelColor)
    }

    override func mouseDown(with event: NSEvent) { beginEditing() }

    func beginEditing() {
        guard editor == nil else { return }
        let field = NSTextField(frame: NSRect(x: 6, y: (bounds.height - 17) / 2, width: bounds.width - 12, height: 17))
        field.font = .systemFont(ofSize: 12)
        field.isBordered = false
        field.focusRingType = .none
        field.drawsBackground = false
        field.stringValue = alias
        field.placeholderString = "Add Alias"
        field.delegate = self
        field.autoresizingMask = [.width]
        addSubview(field)
        editor = field
        active = true
        window?.makeFirstResponder(field)
    }

    private func endEditing() {
        editor?.removeFromSuperview()
        editor = nil
        active = false
    }

    func controlTextDidEndEditing(_ obj: Notification) {
        guard let field = editor else { return }
        let typed = field.stringValue.trimmingCharacters(in: .whitespaces).lowercased()
        let value: String? = typed.isEmpty ? nil : typed
        endEditing()
        if Settings.shared.data.aliases[action] != value { Settings.shared.data.aliases[action] = value }
        alias = value ?? ""
        needsDisplay = true
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        guard selector == #selector(NSResponder.cancelOperation(_:)) else { return false }
        endEditing() // ⎋: keep the old alias
        return true
    }
}

private struct HotkeyBox: NSViewRepresentable {
    let action: String
    let value: HotkeyValue?
    func makeNSView(context: Context) -> HotkeyBoxView { HotkeyBoxView() }
    func updateNSView(_ v: HotkeyBoxView, context: Context) { v.show(action, value) }
}

/// A hotkey, drawn as keycaps. Click, then press the keys; ⎋ cancels, ⌫ removes it. Takes what every hotkey box
/// takes (ShortcutRecorder.swift's HotkeyRecorderEngine): chords, double-taps, lone right-hand taps, left/right
/// chords; keys another command has are refused, naming it, and recording goes on.
final class HotkeyBoxView: FieldBoxView {
    private var action = ""
    private var value: HotkeyValue?
    private let engine = HotkeyRecorderEngine()
    /// While recording: a pending lone tap ("Right⌘…") or why the last keys were refused ("Used by …").
    private var note: String? { didSet { if note != oldValue { needsDisplay = true } } }
    private var recording = false { didSet { active = recording } }

    override init(frame: NSRect) {
        super.init(frame: frame)
        toolTip = "Click, then press the keys. Tap a modifier twice for a double-tap (⌘ ⌘), a right-hand one once for Right⌘, or hold a right-hand one for Right⌥ Space. ⎋ cancels, ⌫ removes it."
        engine.onStop = { [weak self] in self?.recording = false; self?.note = nil }
        engine.onDelete = { [weak self] in self?.recording = false; self?.note = nil; self?.set(nil) }
        engine.onPending = { [weak self] pending in
            guard let self else { return }
            if let pending { self.note = "\(pending)…" } else if self.note?.hasPrefix("Used by") != true { self.note = nil }
        }
        engine.onRecord = { [weak self] v in
            guard let self else { return true }
            if let owner = HotkeyClashes.taken(v, by: self.action) { self.note = "Used by \(owner)"; return false }
            self.recording = false
            self.note = nil
            self.set(v)
            return true
        }
        engine.onMouseDown = { [weak self] event in
            guard let self else { return }
            if event.window != self.window || !self.bounds.contains(self.convert(event.locationInWindow, from: nil)) { self.engine.stop() }
        }
    }
    required init?(coder: NSCoder) { nil }

    func show(_ action: String, _ value: HotkeyValue?) {
        if recording, action != self.action { engine.stop() }
        guard action != self.action || value != self.value else { return }
        self.action = action
        self.value = value
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        drawBox()
        if recording {
            drawLabel(note ?? "Press keys…", color: note?.hasPrefix("Used by") == true ? .systemOrange : .controlAccentColor)
            return
        }
        guard let value else { drawLabel("Record Hotkey", color: .tertiaryLabelColor); return }
        // Keycaps: one per modifier, then the key.
        let font = NSFont.systemFont(ofSize: 11, weight: .medium)
        var x: CGFloat = 5
        let h: CGFloat = 16, y = ((bounds.height - h) / 2).rounded()
        for key in value.keycaps {
            let s = NSAttributedString(string: key, attributes: [.font: font, .foregroundColor: NSColor.labelColor])
            let w = max(h, ceil(s.size().width) + 8)
            guard x + w <= bounds.width - 4 else { break }
            let cap = NSRect(x: x, y: y, width: w, height: h)
            NSColor.labelColor.withAlphaComponent(0.1).setFill()
            NSBezierPath(roundedRect: cap, xRadius: 4, yRadius: 4).fill()
            s.draw(at: NSPoint(x: cap.midX - s.size().width / 2, y: cap.midY - s.size().height / 2))
            x += w + 3
        }
    }

    override func mouseDown(with event: NSEvent) {
        if recording { engine.stop() } else { recording = true; note = nil; engine.start() }
    }

    private func set(_ value: HotkeyValue?) {
        if Settings.shared.data.hotkeyValue(action) != value { Settings.shared.data.setHotkey(action, value) }
        self.value = value
        needsDisplay = true
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if window == nil { engine.stop() }
    }
}

extension Shortcut {
    /// Modifier glyphs, then the key's name: one keycap each.
    var keys: [String] {
        var out: [String] = []
        if modifiers & UInt32(controlKey) != 0 { out.append("⌃") }
        if modifiers & UInt32(optionKey) != 0 { out.append("⌥") }
        if modifiers & UInt32(shiftKey) != 0 { out.append("⇧") }
        if modifiers & UInt32(cmdKey) != 0 { out.append("⌘") }
        return out + [KeyNames.name(keyCode)]
    }
}
