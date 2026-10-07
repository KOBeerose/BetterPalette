// Settings window (SwiftUI): sidebar navigation, one page per area, list + editor pages for
// collections (commands, extensions, snippets, quicklinks). Every change is saved immediately
// (Settings.data didSet) and applied live by AppDelegate.

import AppKit
import SwiftUI

enum SettingsPage: String, CaseIterable, Identifiable {
    case general, commands, keywords, importing, privacy, about
    case ai, clipboard, snippets, quicklinks, calendar, extensions
    var id: String { rawValue }

    /// Sidebar groups, Raycast style: app-wide pages, then one entry per feature.
    static let appPages: [SettingsPage] = [.general, .commands, .keywords, .importing, .privacy, .about]
    static let featurePages: [SettingsPage] = [.ai, .clipboard, .snippets, .quicklinks, .calendar, .extensions]

    var title: String {
        switch self {
        case .general: "General"
        case .commands: "Commands & Hotkeys"
        case .extensions: "Raycast Extensions"
        case .clipboard: "Clipboard History"
        case .snippets: "Snippets"
        case .quicklinks: "Quicklinks"
        case .calendar: "Calendar"
        case .keywords: "Keywords"
        case .ai: "AI"
        case .importing: "Import & Export"
        case .privacy: "Privacy & Permissions"
        case .about: "About"
        }
    }
    var symbol: String {
        switch self {
        case .general: "gearshape.fill"
        case .commands: "command"
        case .extensions: "puzzlepiece.extension.fill"
        case .clipboard: "list.clipboard.fill"
        case .snippets: "text.quote"
        case .quicklinks: "link"
        case .calendar: "calendar"
        case .keywords: "character.cursor.ibeam"
        case .ai: "sparkles"
        case .importing: "square.and.arrow.down.fill"
        case .privacy: "hand.raised.fill"
        case .about: "info.circle.fill"
        }
    }
    /// Icon tile gradient (top, bottom), like Raycast's colourful extension icons.
    var colors: (Color, Color) {
        switch self {
        case .general: (Color(white: 0.55), Color(white: 0.35))
        case .commands: (Color(red: 0.35, green: 0.45, blue: 0.95), Color(red: 0.22, green: 0.28, blue: 0.75))
        case .keywords: (Color(red: 0.2, green: 0.75, blue: 0.75), Color(red: 0.1, green: 0.5, blue: 0.55))
        case .importing: (Color(red: 0.3, green: 0.8, blue: 0.45), Color(red: 0.15, green: 0.55, blue: 0.3))
        case .privacy: (Color(red: 0.3, green: 0.6, blue: 1.0), Color(red: 0.15, green: 0.4, blue: 0.85))
        case .about: (Color(white: 0.5), Color(white: 0.3))
        case .ai: (Color(red: 1.0, green: 0.4, blue: 0.45), Color(red: 0.85, green: 0.15, blue: 0.35))
        case .clipboard: (Color(red: 1.0, green: 0.65, blue: 0.25), Color(red: 0.9, green: 0.4, blue: 0.1))
        case .snippets: (Color(red: 1.0, green: 0.8, blue: 0.25), Color(red: 0.9, green: 0.6, blue: 0.05))
        case .quicklinks: (Color(red: 0.25, green: 0.65, blue: 1.0), Color(red: 0.1, green: 0.45, blue: 0.9))
        case .calendar: (Color(red: 1.0, green: 0.36, blue: 0.33), Color(red: 0.86, green: 0.16, blue: 0.2))
        case .extensions: (Color(red: 0.7, green: 0.45, blue: 1.0), Color(red: 0.5, green: 0.25, blue: 0.85))
        }
    }
    var summary: String {
        switch self {
        case .general: "Hotkeys, startup, where the palette opens and what root search includes."
        case .commands: "Give any command an alias or a global hotkey. Script commands live here too."
        case .keywords: "Words that jump straight into a mode when followed by a space, like “cb ” for the clipboard."
        case .importing: "Bring quicklinks, snippets, aliases and clipboard history over from other apps, or move yours to another computer. Read-only on the source."
        case .privacy: "Favicons, the extension sandbox and the macOS permissions BetterPalette uses."
        case .about: "Version, what's indexed, and where your data lives."
        case .ai: "Ask AI, AI commands on selected text and MCP tools. Bring your own provider, or stay on-device."
        case .clipboard: "Encrypted history of what you copy, with OCR for images. Password managers are skipped."
        case .snippets: "Reusable text with placeholders, searchable from the palette or expanded as you type."
        case .quicklinks: "Keyword searches and links for the sites you use most."
        case .calendar: "My Schedule's calendars, new events typed in plain words, and the hours Copy Availability shares."
        case .extensions: "Raycast extensions built from source, each in its own sandbox."
        }
    }
    /// Extra words for "Search settings…".
    var keywords: String {
        switch self {
        case .general: "hotkey shortcut launch login menu bar position screen blur close stats cpu memory bangs system window commands vm remote pause emoji skin tone pinned keywords screenshots folders"
        case .commands: "alias hotkey shortcut script scripts raycast folder"
        case .keywords: "keyword mode jump prefix"
        case .importing: "import export backup json raycast aliases hotkeys wox alfred maccy text replacements migrate windows"
        case .privacy: "favicon private domains sandbox accessibility input monitoring calendar permissions"
        case .about: "version index data folder logs"
        case .ai: "ai provider ollama openai anthropic apple intelligence model models providers check connection key chat history chats mcp tools servers remote http sse url headers oauth sign in claude commands"
        case .clipboard: "clipboard history ignore apps retention forever unlimited ocr images primary action paste copy rich text html rtf formatting"
        case .snippets: "snippet expansion text placeholder"
        case .quicklinks: "quicklink link url search site icon emoji arguments browser tab"
        case .calendar: "calendar schedule events meeting join zoom teams meet availability free slots working hours create event invitation"
        case .extensions: "extension raycast preferences install sandbox"
        }
    }
}

/// Which page is showing, with back/forward history (shared so `show(page:)` can navigate an open window).
/// An installed extension's own page is `.extensions` plus its name, Raycast v2 style: every extension
/// is a sidebar entry of its own.
final class SettingsNavigation: ObservableObject {
    struct Location: Equatable { var page: SettingsPage; var ext: String? }
    @Published private(set) var page: SettingsPage
    @Published private(set) var ext: String?
    @Published private(set) var back: [Location] = []
    @Published private(set) var forward: [Location] = []
    /// Set to open the Store sheet on the Extensions page with this search ("" for the front page).
    @Published var store: String?
    init(_ page: SettingsPage) { self.page = page }

    private var here: Location { Location(page: page, ext: ext) }
    private func move(_ l: Location) { page = l.page; ext = l.ext }

    func go(_ p: SettingsPage) { go(Location(page: p, ext: nil)) }
    func open(ext name: String) { go(Location(page: .extensions, ext: name)) }
    func go(_ l: Location) {
        guard l != here else { return }
        back.append(here)
        forward = []
        move(l)
    }
    func goBack() { guard let l = back.popLast() else { return }; forward.append(here); move(l) }
    func goForward() { guard let l = forward.popLast() else { return }; back.append(here); move(l) }
    /// After an uninstall: the extension's page and its history entries are gone.
    func forget(ext name: String) {
        back.removeAll { $0.ext == name }
        forward.removeAll { $0.ext == name }
        if ext == name { ext = nil }
    }
}

/// The macOS sidebar material behind SwiftUI content.
private struct VisualEffect: NSViewRepresentable {
    var material: NSVisualEffectView.Material = .sidebar
    func makeNSView(context: Context) -> NSVisualEffectView {
        let v = NSVisualEffectView()
        v.material = material
        v.blendingMode = .behindWindow
        v.state = .followsWindowActiveState
        return v
    }
    func updateNSView(_ v: NSVisualEffectView, context: Context) {}
}

/// A Raycast-style rounded icon tile: gradient square, white SF Symbol.
struct IconTile: View {
    let symbol: String
    let colors: (Color, Color)
    var size: CGFloat = 20
    var body: some View {
        RoundedRectangle(cornerRadius: size * 0.26, style: .continuous)
            .fill(LinearGradient(colors: [colors.0, colors.1], startPoint: .top, endPoint: .bottom))
            .overlay(RoundedRectangle(cornerRadius: size * 0.26, style: .continuous).strokeBorder(.white.opacity(0.18), lineWidth: 0.5))
            .overlay(Image(systemName: symbol).font(.system(size: size * 0.55, weight: .semibold)).foregroundStyle(.white))
            .frame(width: size, height: size)
            // No drop shadow: a blurred shadow per tile was most of drawing the sidebar.
    }
}

struct SettingsView: View {
    // Not observing Settings here: each page observes what it shows, so a toggle on one page (or a
    // keystroke in a field) doesn't re-evaluate the whole window.
    @ObservedObject var nav: SettingsNavigation
    @State private var search = ""
    let summary: () -> [String: Int]
    let catalog: () -> [Hit]
    let permissions: () -> (accessibility: Bool, postEvents: Bool)

    init(page: SettingsPage = .general, nav: SettingsNavigation? = nil, summary: @escaping () -> [String: Int], catalog: @escaping () -> [Hit],
         permissions: @escaping () -> (accessibility: Bool, postEvents: Bool)) {
        self.nav = nav ?? SettingsNavigation(page)
        self.summary = summary
        self.catalog = catalog
        self.permissions = permissions
    }

    private var matches: [SettingsPage] {
        let words = search.lowercased().split(separator: " ")
        return SettingsPage.allCases.filter { p in words.allSatisfy { (p.title + " " + p.keywords).lowercased().contains($0) } }
    }

    var body: some View {
        HStack(spacing: 0) {
            sidebar
                .frame(width: 228)
                .background(VisualEffect())
            Rectangle().fill(Color.black.opacity(0.35)).frame(width: 1)
            VStack(spacing: 0) {
                toolbar
                content(nav.page)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            }
            .background(Color(nsColor: .windowBackgroundColor))
        }
        .frame(minWidth: 860, minHeight: 600)
        .ignoresSafeArea()
        .sheet(isPresented: Binding(get: { nav.store != nil }, set: { if !$0 { nav.store = nil } })) {
            StoreView(query: nav.store ?? "") { nav.store = nil }
        }
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 0) {
            Color.clear.frame(height: 40) // traffic lights
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Search settings…", text: $search)
                    .textFieldStyle(.plain)
                    .onSubmit { if let first = matches.first { nav.go(first) } }
                if !search.isEmpty { Button { search = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(.tertiary) }.buttonStyle(.plain) }
            }
            .padding(.horizontal, 10).padding(.vertical, 7)
            .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.primary.opacity(0.07)))
            .padding(.horizontal, 12)
            .padding(.bottom, 12)
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    if search.isEmpty {
                        ForEach(SettingsPage.appPages) { row($0) }
                        Color.clear.frame(height: 14)
                        Text("Features").font(.system(size: 11, weight: .semibold)).foregroundStyle(.secondary).padding(.horizontal, 10).padding(.bottom, 4)
                        ForEach(SettingsPage.featurePages) { row($0) }
                        ExtensionSidebarSection(nav: nav, filter: "")
                    } else {
                        ForEach(matches) { row($0) }
                        ExtensionSidebarSection(nav: nav, filter: search, emptyNote: matches.isEmpty ? "No settings match “\(search)”" : nil)
                    }
                }
                .padding(.horizontal, 10)
            }
            Spacer(minLength: 0)
        }
    }

    private func row(_ p: SettingsPage) -> some View {
        Button { nav.go(p) } label: {
            HStack(spacing: 9) {
                IconTile(symbol: p.symbol, colors: p.colors, size: 22)
                Text(p.title).font(.system(size: 13, weight: isCurrent(p) ? .medium : .regular)).foregroundStyle(.primary).lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8).padding(.vertical, 5)
            .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(isCurrent(p) ? Color.primary.opacity(0.1) : .clear))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private func isCurrent(_ p: SettingsPage) -> Bool { nav.page == p && nav.ext == nil }

    private var toolbar: some View {
        HStack(spacing: 0) {
            HStack(spacing: 0) {
                Button(action: nav.goBack) { Image(systemName: "chevron.left").frame(width: 30, height: 26) }.disabled(nav.back.isEmpty)
                Button(action: nav.goForward) { Image(systemName: "chevron.right").frame(width: 30, height: 26) }.disabled(nav.forward.isEmpty)
            }
            .buttonStyle(.plain)
            .font(.system(size: 13, weight: .semibold))
            .foregroundStyle(.secondary)
            .background(Capsule().fill(Color.primary.opacity(0.07)))
            Spacer()
            if nav.page == .extensions, let name = nav.ext { ExtensionToolbarActions(name: name, nav: nav) }
        }
        .padding(.horizontal, 14)
        .frame(height: 44)
    }

    private func header(_ p: SettingsPage) -> some View {
        VStack(spacing: 6) {
            IconTile(symbol: p.symbol, colors: p.colors, size: 44)
            Text(p.title).font(.system(size: 20, weight: .bold))
            Text(p.summary).font(.system(size: 12.5)).foregroundStyle(.secondary).multilineTextAlignment(.center).frame(maxWidth: 460)
        }
        .frame(maxWidth: .infinity)
        .padding(.bottom, 4)
    }

    @ViewBuilder func content(_ p: SettingsPage) -> some View {
        if p == .extensions, let name = nav.ext {
            ExtensionPage(name: name, nav: nav).id("ext:" + name)
        } else {
            VStack(spacing: 0) {
                header(p)
                page(p)
            }
            .id(p) // fresh state per page, no animation bleed between pages
        }
    }

    @ViewBuilder func page(_ p: SettingsPage) -> some View {
        switch p {
        case .general: GeneralPage()
        case .commands: CommandsPage(catalog: catalog())
        case .extensions: ExtensionsPage(nav: nav)
        case .clipboard: ClipboardPage()
        case .snippets: SnippetsPage()
        case .quicklinks: QuicklinksPage()
        case .calendar: CalendarPage()
        case .keywords: KeywordsPage()
        case .ai: AIPage()
        case .importing: ScrollView { VStack(alignment: .leading, spacing: 12) { ImportList(); ExportCard() }.padding(20) }
        case .privacy: PrivacyPage(permissions: permissions())
        case .about: AboutPage(summary: summary(), permissions: permissions())
        }
    }
}

// MARK: - Shared bits

struct Hint: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View { Text(verbatim: text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
}

/// Under a control a configuration profile locks (Managed.swift): "Managed by your organization", plus what it means.
struct ManagedNote: View {
    let detail: String
    init(_ detail: String = "") { self.detail = detail }
    var body: some View {
        Label { Text(verbatim: ManagedPolicy.note + (detail.isEmpty ? "" : ": " + detail)) } icon: { Image(systemName: "building.2.fill") }
            .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
    }
}

/// A two-pane page: a list on the left, an editor for the selection on the right, + / − below the list.
private struct MasterDetail<Item: Identifiable, Row: View, Editor: View>: View {
    let items: [Item]
    @Binding var selection: Item.ID?
    @ViewBuilder let row: (Item) -> Row
    @ViewBuilder let editor: (Item.ID) -> Editor
    var onAdd: (() -> Void)?
    var onRemove: ((Item.ID) -> Void)?
    var onDuplicate: ((Item.ID) -> Void)? = nil
    var empty = "Nothing here yet."

    var body: some View {
        HStack(spacing: 0) {
            VStack(spacing: 0) {
                List(selection: $selection) {
                    ForEach(items) { item in
                        row(item).tag(item.id)
                            .contextMenu {
                                if let onDuplicate { Button("Duplicate") { onDuplicate(item.id) } }
                                if let onRemove { Button("Delete", role: .destructive) { onRemove(item.id) } }
                            }
                    }
                }
                .listStyle(.inset)
                if onAdd != nil || onRemove != nil {
                    Divider()
                    HStack(spacing: 0) {
                        if let onAdd { Button(action: onAdd) { Image(systemName: "plus").frame(width: 26, height: 22) }.buttonStyle(.borderless) }
                        if let onRemove {
                            Button { if let s = selection { onRemove(s) } } label: { Image(systemName: "minus").frame(width: 26, height: 22) }
                                .buttonStyle(.borderless).disabled(selection == nil)
                        }
                        Spacer()
                    }
                    .padding(4)
                }
            }
            .frame(width: 250)
            Divider()
            Group {
                if let s = selection { editor(s) } else { Text(empty).foregroundStyle(.secondary).multilineTextAlignment(.center).padding().frame(maxWidth: .infinity, maxHeight: .infinity) }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .onAppear { if selection == nil { selection = items.first?.id } }
    }
}

// MARK: - General

private struct GeneralPage: View {
    @ObservedObject var settings = Settings.shared
    @State private var launchAtLogin = Settings.shared.launchAtLogin
    private let currencies = ["CAD", "USD", "EUR", "GBP", "MAD", "JPY", "CHF", "AUD", "CNY", "INR", "MXN", "BRL"]

    private func percent(_ label: String, _ value: Binding<Double>) -> some View {
        HStack(spacing: 2) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            TextField("", value: Binding(get: { (value.wrappedValue * 100).rounded() }, set: { value.wrappedValue = min(1, max(0, $0 / 100)) }), format: .number)
                .labelsHidden().frame(width: 40).multilineTextAlignment(.trailing)
            Text("%").font(.caption).foregroundStyle(.secondary)
        }
    }

    var body: some View {
        Form {
            Section("Hotkeys") {
                LabeledContent("Open BetterPalette") { ShortcutRecorder(id: HotkeyClashes.mainID, value: settings.hotkeyBinding(HotkeyClashes.mainID)) }
                LabeledContent("Clipboard History") { ShortcutRecorder(id: HotkeyClashes.clipboardID, value: settings.hotkeyBinding(HotkeyClashes.clipboardID), allowsNone: true) }
                Picker("Double-tap to open", selection: $settings.data.doubleTap) {
                    ForEach(DoubleTap.Key.allCases) { Text($0.label).tag($0.rawValue) }
                }
                Hint("Tip: press the palette hotkey twice to jump to Clipboard History. ⌘Space needs Spotlight's shortcut off in System Settings → Keyboard → Keyboard Shortcuts → Spotlight. Every hotkey box also takes a double-tap (⌘ ⌘), a lone tap of a right-hand modifier (Right⌘) and keys with a right-hand modifier (Right⌥ Space).")
                MonitorPermissionNote(settings: settings)
            }
            HotkeyConflictsSection()
            Section("Palette") {
                Picker("Size", selection: $settings.data.paletteScale) {
                    Text("Compact").tag(1.0)
                    Text("Comfortable").tag(1.15)
                    Text("Large").tag(1.3)
                }
                .pickerStyle(.segmented)
                Toggle("Show the date and time on the empty search", isOn: $settings.data.showClock)
                Toggle("Close when clicking outside it", isOn: $settings.data.hideOnBlur)
                Toggle("Esc closes it at once (keeps what you typed)", isOn: $settings.data.escapeCloses)
                Toggle("Reopen with what you last typed", isOn: $settings.data.keepQuery)
                if settings.data.keepQuery {
                    Picker("Start fresh after", selection: $settings.data.keepQueryFor) {
                        Text("Never").tag(0.0)
                        Text("1 minute").tag(60.0)
                        Text("5 minutes").tag(300.0)
                        Text("15 minutes").tag(900.0)
                    }
                }
                Hint(settings.data.escapeCloses
                     ? "Esc closes the palette; your text and mode stay for next time."
                     : "Esc clears the search and leaves any mode (cb, svg…) in one press; Esc on an empty search closes. The last search comes back selected, so typing replaces it.")
                if !settings.data.hiddenApps.isEmpty {
                    LabeledContent("Hidden from search: \(settings.data.hiddenApps.count) app\(settings.data.hiddenApps.count == 1 ? "" : "s")") {
                        Menu("Unhide") {
                            ForEach(settings.data.hiddenApps, id: \.self) { path in
                                Button(FileManager.default.displayName(atPath: path)) { settings.data.hiddenApps.removeAll { $0 == path } }
                            }
                            Divider()
                            Button("Unhide All") { settings.data.hiddenApps = [] }
                        }.fixedSize()
                    }
                }
            }
            Section("Auto Quit apps you're not using") {
                ForEach(settings.data.autoQuit.keys.sorted(), id: \.self) { id in
                    HStack {
                        if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) {
                            Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable().frame(width: 18, height: 18)
                            Text(FileManager.default.displayName(atPath: url.path).replacingOccurrences(of: ".app", with: ""))
                        } else { Text(id) }
                        Spacer()
                        Picker("", selection: Binding(get: { settings.data.autoQuit[id] ?? 30 }, set: { settings.data.autoQuit[id] = $0 })) {
                            ForEach([5.0, 15, 30, 60, 120, 240], id: \.self) { Text($0 < 60 ? "\(Int($0)) min" : "\(Int($0 / 60)) h").tag($0) }
                        }.labelsHidden().fixedSize()
                        Button { settings.data.autoQuit[id] = nil } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                    }
                }
                Button("Add App…") {
                    let panel = NSOpenPanel()
                    panel.allowedContentTypes = [.application]
                    panel.directoryURL = URL(fileURLWithPath: "/Applications")
                    if panel.runModal() == .OK, let url = panel.url, let id = Bundle(url: url)?.bundleIdentifier { settings.data.autoQuit[id] = 30 }
                }
                Hint("They quit after that long without being the app in front. Unsaved documents still ask first. Also from ⌘K on an app.")
            }
            Section("Pause hotkeys and snippets while these apps are in front") {
                let installed = settings.data.inhibitApps.filter { NSWorkspace.shared.urlForApplication(withBundleIdentifier: $0) != nil }
                ForEach(installed, id: \.self) { id in
                    HStack {
                        if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) {
                            Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable().frame(width: 18, height: 18)
                            Text(FileManager.default.displayName(atPath: url.path).replacingOccurrences(of: ".app", with: ""))
                        }
                        Spacer()
                        Button { settings.data.inhibitApps.removeAll { $0 == id } } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                    }
                }
                HStack {
                    Button("Add App…") {
                        let panel = NSOpenPanel()
                        panel.allowedContentTypes = [.application]
                        panel.directoryURL = URL(fileURLWithPath: "/Applications")
                        if panel.runModal() == .OK, let url = panel.url, let id = Bundle(url: url)?.bundleIdentifier, !settings.data.inhibitApps.contains(id) {
                            settings.data.inhibitApps.append(id)
                        }
                    }
                    Spacer()
                    Text("Also covers \(settings.data.inhibitApps.count - installed.count) VM and remote-desktop apps if you install them").font(.caption).foregroundStyle(.secondary)
                }
                Hint("Keys then reach the VM or remote Mac/PC: ⌥Space, ⌘Space and your command hotkeys work there instead.")
            }
            EmojiAndScreenshotsSections(settings: settings)
            Section("Startup") {
                Toggle("Launch at login", isOn: $launchAtLogin).onChange(of: launchAtLogin) { _, v in settings.launchAtLogin = v }
                Toggle("Show menu bar icon", isOn: $settings.data.showMenuBarIcon)
                Toggle("Open on the screen of the active window (instead of the mouse's)", isOn: $settings.data.showOnActiveScreen)
                LabeledContent("Palette position") {
                    HStack {
                        Text(settings.data.palettePosition == nil ? "Centred (drag it to move)" : "Where you left it").foregroundStyle(.secondary)
                        if settings.data.palettePosition != nil { Button("Reset") { settings.data.palettePosition = nil } }
                    }
                }
            }
            Section("Search") {
                Picker("Default currency", selection: $settings.data.defaultCurrency) { ForEach(currencies, id: \.self) { Text($0).tag($0) } }
                Picker("Web search fallback", selection: $settings.data.searchEngine) { ForEach(SearchEngine.allCases) { Text($0.label).tag($0) } }
                Toggle("!bangs (13k DuckDuckGo + Kagi bangs, offline)", isOn: $settings.data.bangs)
                Toggle("System Settings panes", isOn: $settings.data.systemSettings)
                Toggle("CPU and memory on running apps", isOn: $settings.data.appStats)
                Toggle("System commands (Lock Screen, Volume, Play / Pause, Show Desktop…)", isOn: $settings.data.systemCommands)
                Toggle("Window commands (Left Half, Maximize…)", isOn: $settings.data.windowCommands)
                Hint("Window commands are off by default because BetterModifiers already tiles windows. They need Accessibility.")
            }
            FilesSection()
            FallbacksSection()
            if settings.data.systemCommands {
                Section("Quit All Applications leaves these running") {
                    ForEach(settings.data.quitExcludedApps, id: \.self) { id in
                        HStack {
                            if let icon = Icons.app(bundleID: id) { Image(nsImage: icon).resizable().frame(width: 18, height: 18) }
                            Text(NSWorkspace.shared.urlForApplication(withBundleIdentifier: id).map { FileManager.default.displayName(atPath: $0.path).replacingOccurrences(of: ".app", with: "") } ?? id)
                            Spacer()
                            Button { settings.data.quitExcludedApps.removeAll { $0 == id } } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                        }
                    }
                    Button("Add App…") {
                        let panel = NSOpenPanel()
                        panel.allowedContentTypes = [.application]
                        panel.directoryURL = URL(fileURLWithPath: "/Applications")
                        if panel.runModal() == .OK, let url = panel.url, let id = Bundle(url: url)?.bundleIdentifier, !settings.data.quitExcludedApps.contains(id) {
                            settings.data.quitExcludedApps.append(id)
                        }
                    }
                    Hint("Also for Quit All Except Frontmost. Finder and BetterPalette always stay.")
                }
            }
            if settings.data.windowCommands {
                Section("Window layouts") {
                    Stepper("Gap between windows: \(Int(settings.data.windowGap)) pt", value: $settings.data.windowGap, in: 0...40, step: 2)
                    Hint("Space left between tiled windows and around the screen's edge. Running a half again cycles ½ → ⅓ → ⅔; Restore puts the window back.")
                }
                Section {
                    ForEach($settings.data.customLayouts) { $l in
                        HStack(spacing: 8) {
                            TextField("", text: $l.name, prompt: Text("Name")).labelsHidden().frame(minWidth: 120)
                            percent("X", $l.x); percent("Y", $l.y); percent("W", $l.width); percent("H", $l.height)
                            Button { settings.data.customLayouts.removeAll { $0.id == l.id } } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                        }
                    }
                    Button("Add Layout") { settings.data.customLayouts.append(WindowLayout(name: "Left 60%", x: 0, y: 0, width: 0.6, height: 1)) }
                } header: {
                    Text("Custom window layouts")
                } footer: {
                    Hint("Percent of the screen (Y from the top). Each layout is a window command: search it, or give it an alias or hotkey in Commands & Hotkeys.")
                }
            }
        }
        .formStyle(.grouped)
    }
}

/// General → Files (ROADMAP 5.5): files in root search, recent files, the folders to search, hidden files.
private struct FilesSection: View {
    @ObservedObject var settings = Settings.shared

    var body: some View {
        Section("Files") {
            Toggle("Files in root search", isOn: $settings.data.rootFileSearch)
            Toggle("Recent files on the empty search", isOn: $settings.data.recentFiles)
            Toggle("Hidden files, dot folders and ~/Library", isOn: $settings.data.fileSearchHidden)
            LabeledContent("Folders to search") {
                VStack(alignment: .trailing, spacing: 5) {
                    if settings.data.fileSearchScopes.isEmpty { Text("Your home folder").foregroundStyle(.secondary) }
                    ForEach(settings.data.fileSearchScopes, id: \.self) { path in
                        HStack(spacing: 6) {
                            Image(systemName: FileManager.default.fileExists(atPath: (path as NSString).expandingTildeInPath) ? "folder" : "questionmark.folder")
                                .foregroundStyle(.secondary).help(FileManager.default.fileExists(atPath: (path as NSString).expandingTildeInPath) ? "" : "This folder doesn't exist")
                            Text(verbatim: path).lineLimit(1).truncationMode(.middle)
                            Button { settings.data.fileSearchScopes.removeAll { $0 == path } } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                        }
                    }
                    Button("Add Folder…") {
                        let panel = NSOpenPanel()
                        panel.canChooseDirectories = true
                        panel.canChooseFiles = false
                        panel.allowsMultipleSelection = true
                        panel.directoryURL = URL(fileURLWithPath: NSHomeDirectory())
                        guard panel.runModal() == .OK else { return }
                        for url in panel.urls {
                            let path = (url.path as NSString).abbreviatingWithTildeInPath
                            if !settings.data.fileSearchScopes.contains(path) { settings.data.fileSearchScopes.append(path) }
                        }
                    }
                }
            }
            Hint("Up to five files show under “Files” in root search, after apps and commands. Spotlight is asked a moment after you stop typing, so typing never waits for it. Root search and Search Files look only in these folders; Recent Files lists the last five files you opened. Build output, node_modules and .git always stay out. ⌘Y previews the selected file.")
        }
    }
}

/// General → Fallback Commands (ROADMAP 5.17): which rows end root search, and in what order.
private struct FallbacksSection: View {
    @ObservedObject var settings = Settings.shared

    var body: some View {
        let items = FallbackCatalog.items(settings.data)
        let lastOn = items.lastIndex { $0.on } ?? -1
        Section("Fallback Commands") {
            ForEach(Array(items.enumerated()), id: \.element.id) { i, item in
                HStack(spacing: 8) {
                    Toggle(isOn: Binding(get: { item.on }, set: { on in
                        var next = items
                        next[i].on = on
                        settings.data.fallbackCommands = FallbackCatalog.setting(next)
                    })) {
                        VStack(alignment: .leading, spacing: 1) {
                            Text(verbatim: item.title)
                            Text(verbatim: item.detail).font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    .toggleStyle(.checkbox)
                    Spacer()
                    Button { move(items, i, -1) } label: { Image(systemName: "chevron.up") }.buttonStyle(.borderless).disabled(!item.on || i == 0).help("Move up")
                    Button { move(items, i, 1) } label: { Image(systemName: "chevron.down") }.buttonStyle(.borderless).disabled(!item.on || i >= lastOn).help("Move down")
                }
            }
            Hint("The rows at the bottom of root search, under “Use … with…”, in this order. Quicklinks that take an {argument} can be fallbacks too.")
        }
    }

    private func move(_ items: [FallbackCatalog.Item], _ i: Int, _ delta: Int) {
        var next = items
        guard next.indices.contains(i + delta) else { return }
        next.swapAt(i, i + delta)
        settings.data.fallbackCommands = FallbackCatalog.setting(next)
    }
}

/// Commands & Hotkeys → Disabled Commands (ROADMAP 5.22): what ⇧⌘D switched off, to switch back on. Extension
/// commands are switched on and off on Raycast Extensions' pages.
private struct DisabledCommandsList: View {
    @ObservedObject var settings = Settings.shared
    /// Titles and kinds of hidden commands (the catalog leaves them out); set by AppDelegate.
    static var lookup: (String) -> Hit? = { _ in nil }

    var body: some View {
        let disabled = settings.data.disabledCommands.filter { !$0.hasPrefix("ext:") }
        if !disabled.isEmpty {
            VStack(alignment: .leading, spacing: 6) {
                Text("Disabled Commands").font(.headline)
                ForEach(disabled, id: \.self) { action in
                    let hit = Self.lookup(action)
                    HStack(spacing: 7) {
                        if let hit, let icon = Icons.forHit(hit) { Image(nsImage: icon).resizable().frame(width: 16, height: 16) }
                        Text(verbatim: hit?.title ?? action).lineLimit(1)
                        Text(verbatim: action).font(.caption).foregroundStyle(.tertiary).lineLimit(1)
                        Spacer()
                        Button("Enable") { settings.data.disabledCommands.removeAll { $0 == action } }
                    }
                }
                Hint("Switched off with ⇧⌘D (⌘K → Disable Command) in root search: they stay out of search and the empty search until enabled again.")
            }
            .padding(12)
            .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.primary.opacity(0.04)))
        }
    }
}

/// General → Emoji and Screenshots: the default skin tone, the emoji you pinned, gave keywords or a tone
/// of their own (⌘K in the grid), and more folders for Search Screenshots.
private struct EmojiAndScreenshotsSections: View {
    @ObservedObject var settings: Settings

    private var customised: [String] {
        let d = settings.data
        var seen = Set<String>()
        return (d.emojiPins + d.emojiKeywords.keys.sorted() + d.emojiSkinTones.keys.sorted()).filter { seen.insert($0).inserted }
    }

    var body: some View {
        Section("Emoji") {
            Picker("Default skin tone", selection: $settings.data.emojiSkinTone) {
                Text("✋ None").tag("")
                ForEach(EmojiTones.all, id: \.id) { t in Text("\(EmojiTones.apply("✋", t.id)) \(t.label)").tag(t.id) }
            }
            ForEach(customised, id: \.self) { e in
                let d = settings.data
                let parts = (d.emojiPins.contains(e) ? ["Pinned"] : []) + (d.emojiKeywords[e].map { ["Keywords: " + $0] } ?? [])
                    + (d.emojiSkinTones[e].map { ["Skin tone: " + EmojiTones.label($0).lowercased()] } ?? [])
                HStack {
                    Text(EmojiTones.forEmoji(d, e)).font(.system(size: 18))
                    Text(parts.joined(separator: " · ")).foregroundStyle(.secondary).lineLimit(1)
                    Spacer()
                    Button {
                        settings.data.emojiPins.removeAll { $0 == e }
                        settings.data.emojiKeywords[e] = nil
                        settings.data.emojiSkinTones[e] = nil
                    } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless).help("Forget the pin, keywords and tone")
                }
            }
            Hint("Toned where an emoji takes one; couples and handshakes get it per person, families none. In the emoji grid, ⌘K pins an emoji, gives it your own keywords or its own skin tone; ⇧↵ pastes and keeps the palette open.")
        }
        Section("Screenshots") {
            LabeledContent("macOS saves them to") {
                Text(Screenshots.systemFolder.path.replacingOccurrences(of: NSHomeDirectory(), with: "~")).foregroundStyle(.secondary)
            }
            ForEach(settings.data.screenshotFolders, id: \.self) { path in
                HStack {
                    Image(systemName: "folder").foregroundStyle(.secondary)
                    Text(path).lineLimit(1).truncationMode(.middle)
                    Spacer()
                    Button { settings.data.screenshotFolders.removeAll { $0 == path } } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                }
            }
            Button("Add Folder…") {
                let panel = NSOpenPanel()
                panel.canChooseDirectories = true
                panel.canChooseFiles = false
                panel.directoryURL = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Pictures")
                if panel.runModal() == .OK, let url = panel.url {
                    let path = url.path.replacingOccurrences(of: NSHomeDirectory(), with: "~")
                    if !settings.data.screenshotFolders.contains(path) { settings.data.screenshotFolders.append(path) }
                }
            }
            Hint("Search Screenshots and Paste Latest Screenshot also look in these (CleanShot, Shottr, a shared folder…): every picture there counts, not only files named like screenshots.")
        }
    }
}

enum CommandLookup {
    /// AppDelegate's way into the root index for Settings → Commands & Hotkeys → Disabled Commands.
    static func install(_ lookup: @escaping (String) -> Hit?) { DisabledCommandsList.lookup = lookup }
}

// MARK: - Commands (aliases + hotkeys)

/// A row in the commands table: a group (extension, "System", "Applications"…) or one command.
private struct CommandNode: Identifiable {
    let id: String
    let title: String
    let type: String
    let hit: Hit?
    var children: [CommandNode]?
}

private struct CommandsPage: View {
    @ObservedObject var settings = Settings.shared
    let catalog: [Hit]
    @State private var filter = ""
    @State private var onlyConfigured = false
    @State private var expanded: Set<String> = []

    private var extensionHits: [Hit] {
        ExtensionRegistry.installed.flatMap { ext in
            ext.commands.map { Hit(kind: .command, title: $0.title, subtitle: ext.title, action: ExtensionRegistry.action(ext, $0)) }
        }
    }

    private static func group(of hit: Hit) -> String {
        switch hit.kind {
        case .app: return "Applications"
        case .system: return "System"
        case .window: return "Window Management"
        case .snippet: return "Snippets"
        case .quicklink: return "Quicklinks"
        default:
            if hit.action.hasPrefix("script:") { return "Script Commands" }
            if hit.action.hasPrefix("aicmd:") { return "AI Commands" }
            if hit.subtitle.isEmpty || hit.subtitle.hasPrefix("BetterPalette") { return "BetterPalette" }
            return hit.subtitle == "Script" || hit.subtitle.hasSuffix("· Script") ? "Script Commands" : hit.subtitle
        }
    }

    private var groups: [CommandNode] {
        var seen = Set<String>()
        let q = filter.lowercased()
        let hits = (catalog + extensionHits).filter { seen.insert($0.action).inserted }
            .filter { [.app, .command, .system, .window, .snippet, .quicklink].contains($0.kind) }
            .filter { q.isEmpty || $0.title.lowercased().contains(q) || $0.subtitle.lowercased().contains(q) || (settings.data.aliases[$0.action] ?? "").contains(q) }
            .filter { !onlyConfigured || settings.data.aliases[$0.action] != nil || settings.data.hotkeyValue($0.action) != nil }
        let byGroup = Dictionary(grouping: hits, by: Self.group)
        let order = ["BetterPalette", "AI Commands", "System", "Window Management", "Script Commands"]
        return byGroup.keys.sorted { a, b in
            let (ia, ib) = (order.firstIndex(of: a) ?? (a == "Applications" ? 99 : 50), order.firstIndex(of: b) ?? (b == "Applications" ? 99 : 50))
            return ia != ib ? ia < ib : a.lowercased() < b.lowercased()
        }.map { name in
            let children = byGroup[name]!.sorted { $0.title.lowercased() < $1.title.lowercased() }
                .map { CommandNode(id: $0.action, title: $0.title, type: $0.kind == .app ? "Application" : $0.kind.label, hit: $0, children: nil) }
            let type = name == "Applications" ? "Group" : ExtensionRegistry.installed.contains { $0.title == name } ? "Extension" : "Group"
            return CommandNode(id: "group:" + name, title: name, type: "\(type) · \(children.count)", hit: nil, children: children)
        }
    }

    private func isExpanded(_ id: String) -> Binding<Bool> {
        Binding(get: { !filter.isEmpty || onlyConfigured || expanded.contains(id) },
                set: { if $0 { expanded.insert(id) } else { expanded.remove(id) } })
    }

    var body: some View {
        let groups = self.groups
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                    TextField("Search commands, aliases…", text: $filter).textFieldStyle(.plain)
                }
                .padding(.horizontal, 9).padding(.vertical, 6)
                .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Color.primary.opacity(0.07)))
                .frame(maxWidth: 300)
                Toggle("Only with alias or hotkey", isOn: $onlyConfigured).toggleStyle(.checkbox)
                Spacer()
                ScriptFoldersMenu(settings: settings)
            }
            DisabledCommandsList()
            Table(of: CommandNode.self) {
                TableColumn("Name") { node in
                    HStack(spacing: 7) {
                        if let hit = node.hit ?? node.children?.first?.hit,
                           let icon = Icons.forHit(hit) ?? ExtensionRegistry.icon(for: hit.action) {
                            Image(nsImage: icon).resizable().frame(width: 16, height: 16)
                        }
                        Text(node.title).fontWeight(node.hit == nil ? .medium : .regular).lineLimit(1)
                    }
                }
                .width(min: 220, ideal: 300)
                TableColumn("Type") { node in Text(node.type).foregroundStyle(.secondary).lineLimit(1) }.width(min: 90, ideal: 110, max: 140)
                TableColumn("Alias") { node in
                    if let hit = node.hit {
                        TextField("", text: Binding(
                            get: { settings.data.aliases[hit.action] ?? "" },
                            set: { v in
                                let a = v.trimmingCharacters(in: .whitespaces).lowercased()
                                settings.data.aliases[hit.action] = a.isEmpty ? nil : a
                            }), prompt: Text("Add Alias").foregroundStyle(.tertiary))
                        .textFieldStyle(.plain)
                    }
                }
                .width(min: 80, ideal: 100, max: 140)
                TableColumn("Hotkey") { node in
                    if let hit = node.hit {
                        ShortcutRecorder(id: hit.action, value: settings.hotkeyBinding(hit.action), allowsNone: true, plain: true)
                    }
                }
                .width(min: 120, ideal: 150, max: 190)
            } rows: {
                ForEach(groups) { group in
                    DisclosureTableRow(group, isExpanded: isExpanded(group.id)) {
                        ForEach(group.children ?? []) { TableRow($0) }
                    }
                }
            }
            if !HotkeyClashes.problems(settings.data, titleOf: HotkeyClashes.titleOf).isEmpty {
                Label("Some hotkeys clash or are taken by another app: see Settings → General → Shortcut conflicts.", systemImage: "exclamationmark.triangle.fill")
                    .font(.callout).foregroundStyle(.orange)
            }
            Hint("An alias, typed exactly, puts the command first (\"sf\" → Safari). A hotkey runs it from anywhere: apps open, system and window commands run, modes and extensions open the palette. Hotkeys can also be a double-tap (⌘ ⌘), a lone right-hand tap (Right⌘) or keys with a right-hand modifier (Right⌥ Space); keys another command has are refused.")
        }
        .padding(.horizontal, 20)
        .padding(.bottom, 16)
    }
}

/// Commands & Hotkeys → Script Commands: the main folder and the more folders (`scriptsDirectories`). Scripts
/// in any of them show up in search as you add, edit or remove them (ScriptWatcher).
private struct ScriptFoldersMenu: View {
    @ObservedObject var settings: Settings

    private static func short(_ path: String) -> String { (path as NSString).abbreviatingWithTildeInPath }

    private func pick() -> String? {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        return panel.runModal() == .OK ? panel.url.map { Self.short($0.path) } : nil
    }

    var body: some View {
        let main = ScriptCommands.directory.path
        let extra = settings.data.scriptsDirectories
        Menu {
            Section("Main Folder: \(Self.short(main))") {
                Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([ScriptCommands.directory]) }
                Button("Change Folder…") { if let folder = pick() { settings.data.scriptsDirectory = (folder as NSString).expandingTildeInPath } }
            }
            Section(extra.isEmpty ? "More Folders" : "More Folders (\(extra.count))") {
                ForEach(extra, id: \.self) { folder in
                    Menu(folder) {
                        Button("Show in Finder") {
                            NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: (folder as NSString).expandingTildeInPath)])
                        }
                        Button("Remove from BetterPalette") { settings.data.scriptsDirectories.removeAll { $0 == folder } }
                    }
                }
                Button("Add Folder…") {
                    guard let folder = pick() else { return }
                    let all = ScriptCommands.directories.map(\.path)
                    if !all.contains(URL(fileURLWithPath: (folder as NSString).expandingTildeInPath).standardizedFileURL.path) { settings.data.scriptsDirectories.append(folder) }
                }
            }
        } label: { Label("Script Commands", systemImage: "terminal") }
        .menuStyle(.borderlessButton).fixedSize()
        .help(([main] + extra).map(Self.short).joined(separator: "\n") + "\nNew and changed scripts show up on their own.")
    }
}

extension Kind {
    var label: String {
        switch self {
        case .app: "Application"
        case .setting: "System Settings"
        case .command: "Command"
        case .system: "System"
        case .window: "Window"
        case .quicklink: "Quicklink"
        case .snippet: "Snippet"
        default: "Item"
        }
    }
    var sortOrder: Int {
        switch self {
        case .command: 0
        case .system: 1
        case .window: 2
        case .snippet: 3
        case .quicklink: 4
        case .app: 5
        default: 6
        }
    }
}

// MARK: - Calendar

/// Settings → Calendar (ROADMAP 5.11): which calendars My Schedule, Up Next and availability use, where Create
/// Event puts events, the working day Copy Availability shares, and which meeting links Join knows.
private struct CalendarPage: View {
    @ObservedObject var settings = Settings.shared
    @State private var calendars: [CalendarInfo] = []
    @State private var loaded = false
    @State private var authorized = Settings.isTestRun || CalendarAgenda.shared.authorized

    private static let hours: [Double] = stride(from: 5.0, through: 23.0, by: 0.5).map { $0 }

    private static func hourLabel(_ h: Double) -> String {
        let date = Calendar.current.startOfDay(for: Date()).addingTimeInterval(h * 3600)
        return date.formatted(date: .omitted, time: .shortened)
    }

    private func shown(_ c: CalendarInfo) -> Binding<Bool> {
        Binding(get: { !settings.data.hiddenCalendars.contains(c.id) }, set: { on in
            if on { settings.data.hiddenCalendars.removeAll { $0 == c.id } } else if !settings.data.hiddenCalendars.contains(c.id) { settings.data.hiddenCalendars.append(c.id) }
        })
    }

    private func load() {
        authorized = Settings.isTestRun || CalendarAgenda.shared.authorized
        CalendarAgenda.shared.calendars { list in calendars = list; loaded = true }
    }

    var body: some View {
        Form {
            if !authorized {
                Section {
                    HStack {
                        Label("BetterPalette can't see your calendars yet.", systemImage: "calendar.badge.exclamationmark")
                        Spacer()
                        Button("Allow Calendar Access…") { CalendarAgenda.shared.requestAccess { _ in load() } }
                    }
                    Hint("Events stay on this Mac. Access is asked for once; it lets My Schedule read your events and Create Event add them.")
                }
            }
            Section("Shown in My Schedule") {
                if loaded && calendars.isEmpty {
                    Text(authorized ? "No calendars in the Calendar app yet." : "Your calendars show here once access is allowed.").foregroundStyle(.secondary)
                }
                ForEach(Array(Dictionary(grouping: calendars, by: \.account).keys.sorted()), id: \.self) { account in
                    if !account.isEmpty { Text(account).font(.caption.weight(.semibold)).foregroundStyle(.secondary) }
                    ForEach(calendars.filter { $0.account == account }) { c in
                        Toggle(isOn: shown(c)) {
                            HStack(spacing: 7) {
                                Circle().fill(Color(nsColor: c.color)).frame(width: 9, height: 9)
                                Text(c.title)
                                if !c.writable { Text("Read-only").font(.caption).foregroundStyle(.tertiary) }
                            }
                        }
                    }
                }
                Hint("Switched-off calendars are left out of My Schedule, Up Next on the empty search, the menu bar and Copy Availability.")
            }
            Section("New events") {
                Picker("Add to", selection: $settings.data.newEventCalendar) {
                    Text("Calendar's default").tag("")
                    ForEach(calendars.filter(\.writable)) { c in Text(c.account.isEmpty ? c.title : "\(c.title) (\(c.account))").tag(c.id) }
                }
                Picker("Length", selection: $settings.data.newEventMinutes) {
                    ForEach([15.0, 30, 45, 60, 90, 120], id: \.self) { m in Text(m < 60 ? "\(Int(m)) minutes" : m == 60 ? "1 hour" : m == 90 ? "1½ hours" : "2 hours").tag(m) }
                }
                Hint("Type an event in My Schedule (cal ↩) or Create Event: “lunch with Sam tomorrow 1pm”, “standup friday 9:30 for 15 min”, “offsite 12 nov” (all day). ↵ shows the calendars to pick from; nothing is added until you pick one.")
            }
            Section("Copy Availability") {
                Picker("Day starts", selection: $settings.data.availabilityStart) {
                    ForEach(Self.hours.filter { $0 < settings.data.availabilityEnd }, id: \.self) { Text(Self.hourLabel($0)).tag($0) }
                }
                Picker("Day ends", selection: $settings.data.availabilityEnd) {
                    ForEach(Self.hours.filter { $0 > settings.data.availabilityStart }, id: \.self) { Text(Self.hourLabel($0)).tag($0) }
                }
                Picker("Shortest slot", selection: $settings.data.availabilityMinimum) {
                    ForEach([15.0, 30, 45, 60], id: \.self) { Text("\(Int($0)) minutes").tag($0) }
                }
                Hint("Copy Availability for Today, Tomorrow or This Week (Monday to Friday) puts your free slots on the clipboard as text, one line per day, with your time zone. Events marked free and invitations you declined don't count.")
            }
            Section("Meeting links") {
                Text(verbatim: MeetingLinks.providers.map(\.name).joined(separator: ", ") + ".")
                    .fixedSize(horizontal: false, vertical: true)
                Hint("↵ joins the meeting when the event's URL, location or notes has one of these links (Outlook's Safe Links are unwrapped). Invitations you haven't answered are marked Invited: macOS doesn't let apps accept or decline them, so ⌘K → Respond to Invitation in Calendar opens the event in Calendar to answer.")
            }
        }
        .formStyle(.grouped)
        .onAppear(perform: load)
    }
}

// MARK: - Extensions

// ExtensionsPage (the outline of installed extensions, their details) and the Store: ExtensionsSettings.swift.

// MARK: - Clipboard

private struct ClipboardPage: View {
    @ObservedObject var settings = Settings.shared
    private let policy = Settings.shared.policy

    var body: some View {
        Form {
            Section {
                Toggle("Record clipboard history", isOn: $settings.data.clipboardHistory).disabled(policy.locksClipboardHistory)
                if policy.locksClipboardHistory { ManagedNote(settings.data.clipboardHistory ? "always on" : "turned off") }
                Toggle("Keep items forever", isOn: $settings.data.clipboardKeepForever).disabled(policy.clipboardMaxDays != nil)
                if !settings.data.clipboardKeepForever {
                    Stepper("Keep items for \(settings.data.clipboardRetentionDays) days", value: $settings.data.clipboardRetentionDays, in: 1...(policy.clipboardMaxDays.map { min(365, $0) } ?? 365))
                }
                if let cap = policy.clipboardMaxDays { ManagedNote("unpinned items are kept \(cap) days at most") }
                else { Hint(settings.data.clipboardKeepForever ? "Nothing is deleted for its age; pinned items stay either way. At most 1,000 items." : "Older items are deleted (pinned ones stay). At most 1,000 items.") }
                LabeledContent("Open with") { ShortcutRecorder(id: HotkeyClashes.clipboardID, value: settings.hotkeyBinding(HotkeyClashes.clipboardID), allowsNone: true) }
            }
            Section {
                Picker("Primary action", selection: $settings.data.clipboardPrimaryAction) {
                    Text("Paste").tag(ClipboardPrimaryAction.paste)
                    Text("Copy").tag(ClipboardPrimaryAction.copy)
                }
                Hint("↵ on a clipboard item pastes it into the app in front, or copies it; ⌘↵ does the other. Formatting (HTML, rich text) is kept; ⇧↵ pastes plain text, ⌘⇧V pastes the formatting.")
                Picker("Text in images", selection: $settings.data.clipboardOcr) {
                    Text("Read when idle").tag(ClipboardOCR.idle)
                    Text("Off").tag(ClipboardOCR.off)
                }
                Hint("Reads the text in copied images on this Mac (Vision, on-device), so you can find a screenshot by what it says. Off: only when you ask (Copy OCR Text).")
            }
            Section("Never record copies from") {
                if !policy.clipboardIgnoredApps.isEmpty { ManagedNote("also never recorded: " + policy.clipboardIgnoredApps.map(appName).joined(separator: ", ")) }
                ForEach(settings.data.clipboardIgnoredApps, id: \.self) { id in
                    HStack {
                        if let icon = Icons.app(bundleID: id) { Image(nsImage: icon).resizable().frame(width: 18, height: 18) }
                        Text(appName(id))
                        Text(id).font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Button { settings.data.clipboardIgnoredApps.removeAll { $0 == id } } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                    }
                }
                Button("Add App…", action: addIgnoredApp)
                Hint("Concealed and transient copies (password managers, 1Password) are always skipped, whatever this list says.")
            }
            Section("Storage") {
                Hint("Encrypted at rest (AES-GCM) in ~/Library/Application Support/BetterPalette/clipboard.sqlite, owner-only, formatting (up to 1 MB an item) included. The key never goes into backups.")
                Button("Delete All Unpinned Items", role: .destructive) { ClipboardHistory.shared.clearUnpinned() }
            }
        }
        .formStyle(.grouped)
    }

    private func appName(_ id: String) -> String {
        NSWorkspace.shared.urlForApplication(withBundleIdentifier: id).map { FileManager.default.displayName(atPath: $0.path).replacingOccurrences(of: ".app", with: "") } ?? id
    }

    private func addIgnoredApp() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.application]
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        if panel.runModal() == .OK, let url = panel.url, let id = Bundle(url: url)?.bundleIdentifier, !settings.data.clipboardIgnoredApps.contains(id) {
            settings.data.clipboardIgnoredApps.append(id)
        }
    }
}

// MARK: - Snippets

private struct SnippetsPage: View {
    @ObservedObject var store = SnippetStore.shared
    @ObservedObject var settings = Settings.shared
    @State private var selection: UUID?
    @State private var showOptions = false

    var body: some View {
        VStack(spacing: 0) {
            MasterDetail(items: store.snippets, selection: $selection, row: { s in
                VStack(alignment: .leading) {
                    Text(s.name)
                    Text(s.keyword.isEmpty ? String(s.text.prefix(40)) : s.keyword).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
            }, editor: { id in
                if let i = store.snippets.firstIndex(where: { $0.id == id }) {
                    Form {
                        TextField("Name", text: $store.snippets[i].name)
                        TextField("Keyword", text: $store.snippets[i].keyword, prompt: Text(";sig"))
                        TextField("Tags", text: Binding(get: { store.snippets[i].tags.joined(separator: ", ") },
                                                        set: { store.snippets[i].tags = $0.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }.filter { !$0.isEmpty } }),
                                  prompt: Text("email, work"))
                        Section {
                            TextEditor(text: $store.snippets[i].text).font(.system(.body, design: .monospaced)).frame(minHeight: 180)
                        } header: {
                            HStack {
                                Text("Text")
                                Spacer()
                                Menu("Insert Placeholder") {
                                    ForEach(Self.placeholders, id: \.1) { label, token in Button(label) { store.snippets[i].text += token } }
                                }.fixedSize()
                            }
                        }
                        Section("Preview") { Text(store.snippets[i].expanded(.preview).text).textSelection(.enabled).foregroundStyle(.secondary) }
                    }
                    .formStyle(.grouped)
                }
            }, onAdd: {
                let s = Snippet(name: "New Snippet", keyword: "", text: "")
                store.snippets.append(s)
                selection = s.id
            }, onRemove: { id in
                store.snippets.removeAll { $0.id == id }
                selection = nil
            }, onDuplicate: { id in
                guard let s = store.snippets.first(where: { $0.id == id }) else { return }
                let copy = Snippet(name: s.name + " copy", keyword: "", text: s.text, tags: s.tags)
                store.snippets.append(copy)
                selection = copy.id
            }, empty: "Select a snippet, or press + to add one.")
            Divider()
            HStack {
                Toggle("Expand keywords as I type", isOn: $settings.data.snippetExpansion)
                Button("Expansion Options…") { showOptions = true }
                    .popover(isPresented: $showOptions, arrowEdge: .top) { SnippetOptionsForm().frame(width: 420, height: 420) }
                Spacer()
                Hint("Needs Input Monitoring · never in password fields")
            }
            .padding(10)
        }
        .onReceive(store.$editRequest) { id in
            guard let id else { return }
            selection = id
            store.editRequest = nil
        }
    }

    static let placeholders: [(String, String)] = [
        ("Cursor position", "{cursor}"), ("Clipboard", "{clipboard}"), ("Previous clipboard item", "{clipboard offset=1}"),
        ("Selected text", "{selection}"), ("Date", "{date}"), ("Time", "{time}"), ("Date and time", "{datetime}"), ("Weekday", "{day}"),
        ("Custom date (in 3 days)", "{date format=\"yyyy-MM-dd\" offset=\"+3d\"}"), ("Argument", "{argument name=\"name\" default=\"\"}"),
        ("Argument with options", "{argument name=\"tone\" options=\"friendly, formal\"}"), ("Another snippet", "{snippet name=\"\"}"),
        ("UUID", "{uuid}"), ("Clipboard, trimmed and uppercased", "{clipboard | trim | uppercase}"),
    ]
}

/// Settings → Snippets → Expansion Options: when and where typed keywords expand.
private struct SnippetOptionsForm: View {
    @ObservedObject var settings = Settings.shared

    var body: some View {
        Form {
            Section {
                Picker("Expand", selection: $settings.data.snippetOptions.mode) {
                    ForEach(SnippetOptions.Mode.allCases) { Text($0.label).tag($0) }
                }
                Toggle("Expand inside words", isOn: $settings.data.snippetOptions.withinWords)
                Picker("Delay before pasting", selection: $settings.data.snippetOptions.delay) {
                    ForEach(SnippetOptions.delays, id: \.0) { Text($0.1).tag($0.0) }
                }
                Hint("Off inside words: “;sig” expands after a space or at the start, not in “abc;sig”. A longer delay helps apps that miss the paste.")
            }
            Section("Don't expand in") {
                ForEach(settings.data.snippetOptions.disabledApps, id: \.self) { id in
                    HStack {
                        if let icon = Icons.app(bundleID: id) { Image(nsImage: icon).resizable().frame(width: 18, height: 18) }
                        Text(NSWorkspace.shared.urlForApplication(withBundleIdentifier: id).map { FileManager.default.displayName(atPath: $0.path).replacingOccurrences(of: ".app", with: "") } ?? id)
                        Spacer()
                        Button { settings.data.snippetOptions.disabledApps.removeAll { $0 == id } } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                    }
                }
                Button("Add App…") {
                    let panel = NSOpenPanel()
                    panel.allowedContentTypes = [.application]
                    panel.directoryURL = URL(fileURLWithPath: "/Applications")
                    if panel.runModal() == .OK, let url = panel.url, let id = Bundle(url: url)?.bundleIdentifier, !settings.data.snippetOptions.disabledApps.contains(id) {
                        settings.data.snippetOptions.disabledApps.append(id)
                    }
                }
            }
        }
        .formStyle(.grouped)
    }
}

// MARK: - Quicklinks

private struct QuicklinksPage: View {
    @ObservedObject var settings = Settings.shared
    @State private var selection: UUID?

    var body: some View {
        MasterDetail(items: settings.data.quicklinks, selection: $selection, row: { q in
            HStack {
                QuicklinkIconView(link: q).frame(width: 18, height: 18)
                VStack(alignment: .leading) {
                    Text(q.name)
                    Text(q.keyword.isEmpty ? "no keyword" : q.keyword).font(.caption).foregroundStyle(.secondary)
                }
            }
        }, editor: { id in
            if let i = settings.data.quicklinks.firstIndex(where: { $0.id == id }) {
                QuicklinkEditor(link: $settings.data.quicklinks[i])
            }
        }, onAdd: {
            let q = Quicklink(name: "New Quicklink", url: "https://example.com/search?q={argument}", keyword: "")
            settings.data.quicklinks.append(q)
            selection = q.id
        }, onRemove: { id in
            settings.data.quicklinks.removeAll { $0.id == id }
            selection = nil
        }, onDuplicate: { id in
            guard let q = settings.data.quicklinks.first(where: { $0.id == id }) else { return }
            let copy = Quicklink(name: q.name + " copy", url: q.url, keyword: "", openWith: q.openWith, tags: q.tags, icon: q.icon)
            settings.data.quicklinks.append(copy)
            selection = copy.id
        }, empty: "Select a quicklink, or press + to add one.")
    }
}

/// A quicklink's icon in Settings: its own emoji or image file, else the site's favicon (never for private domains).
private struct QuicklinkIconView: View {
    let link: Quicklink

    var body: some View {
        if let emoji = link.iconEmoji {
            Text(verbatim: emoji).font(.system(size: 15)).frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if let file = link.iconFile, let image = NSImage(contentsOfFile: file) {
            Image(nsImage: image).resizable().scaledToFit()
        } else {
            Image(nsImage: Favicons.icon(for: link.url.replacingOccurrences(of: "{argument}", with: "")) {} ?? Icons.symbol("link") ?? NSImage()).resizable()
        }
    }
}

private struct QuicklinkEditor: View {
    @Binding var link: Quicklink
    @State private var test = "hello world"

    /// Apps that can open this link (the current choice stays listed even if it can't).
    private var openWithApps: [String] {
        var apps = link.target().map { NSWorkspace.shared.urlsForApplications(toOpen: $0).map(\.path) } ?? []
        apps = Array(Set(apps)).sorted { FileManager.default.displayName(atPath: $0) < FileManager.default.displayName(atPath: $1) }
        if let current = link.openWith, !apps.contains(current) { apps.insert(current, at: 0) }
        return Array(apps.prefix(40))
    }

    var body: some View {
        Form {
            TextField("Name", text: $link.name)
            TextField("Keyword", text: $link.keyword, prompt: Text("google"))
            HStack {
                TextField("Link", text: $link.url, prompt: Text("https://…?q={argument}, notion://…, ~/Projects"))
                Button("Choose File or Folder…") {
                    let panel = NSOpenPanel()
                    panel.canChooseDirectories = true
                    panel.canChooseFiles = true
                    if panel.runModal() == .OK, let url = panel.url {
                        link.url = url.path.replacingOccurrences(of: NSHomeDirectory(), with: "~")
                        if link.name == "New Quicklink" { link.name = url.lastPathComponent }
                    }
                }
            }
            Picker("Open with", selection: Binding(get: { link.openWith ?? "" }, set: { link.openWith = $0.isEmpty ? nil : $0 })) {
                Text("Default app").tag("")
                ForEach(openWithApps, id: \.self) { app in
                    Text(FileManager.default.displayName(atPath: app).replacingOccurrences(of: ".app", with: "")).tag(app)
                }
            }
            TextField("Tags", text: Binding(get: { link.tags.joined(separator: ", ") },
                                            set: { link.tags = $0.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }.filter { !$0.isEmpty } }),
                      prompt: Text("work, docs"))
            HStack {
                QuicklinkIconView(link: link).frame(width: 22, height: 22)
                TextField("Icon", text: $link.icon, prompt: Text("Automatic · an emoji (🚀) or an image file"))
                Button("Choose Image…") {
                    let panel = NSOpenPanel()
                    panel.allowedContentTypes = [.png, .jpeg, .gif, .bmp, .ico, .icns, .tiff, .heic]
                    panel.directoryURL = URL(fileURLWithPath: NSHomeDirectory() + "/Pictures")
                    if panel.runModal() == .OK, let url = panel.url { link.icon = url.path.replacingOccurrences(of: NSHomeDirectory(), with: "~") }
                }
            }
            if !link.icon.trimmingCharacters(in: .whitespaces).isEmpty, link.iconEmoji == nil, link.iconFile == nil {
                Hint("Not an emoji or an image file on this Mac (png, jpg, gif, ico, icns, heic): the automatic icon shows.")
            }
            Hint("Web links, app deep links (notion://, slack://, vscode://…) and files or folders all work. {argument} is replaced by what you type after the keyword: \"\(link.keyword.isEmpty ? "keyword" : link.keyword) cats\". Several are asked one by one, each with its default and options: {argument name=\"repo\" default=\"core\"} {argument name=\"state\" options=\"open, closed\"}. Tags are searchable as #tag.")
            if link.arguments.count > 1 || link.arguments.contains(where: { !$0.options.isEmpty || !$0.defaultValue.isEmpty }) {
                LabeledContent("Asks for") { Text(link.arguments.map { $0.name + ($0.defaultValue.isEmpty ? "" : " (\($0.defaultValue))") }.joined(separator: ", ")).foregroundStyle(.secondary) }
            }
            Section("Try it") {
                HStack {
                    TextField("Test text", text: $test)
                    Button("Open") { link.open(argument: test) }
                }
            }
        }
        .formStyle(.grouped)
    }
}

// MARK: - Keywords

private struct KeywordsPage: View {
    @ObservedObject var settings = Settings.shared
    private let modes: [(id: String, title: String, symbol: String)] = [
        ("clipboard", "Clipboard History", "list.clipboard"), ("emoji", "Emoji", "face.smiling"), ("logos", "Brand Icons (built in)", "seal"),
        ("ext:svgl/index", "SVG Logos (svgl extension)", "square.on.square"), ("fonts", "Fonts", "textformat"), ("screenshots", "Screenshots", "camera.viewfinder"),
        ("contacts", "Contacts", "person.crop.circle"),
        ("files", "Files", "doc.text.magnifyingglass"), ("snippets", "Snippets", "text.quote"), ("ai", "AI", "sparkles"),
        ("menu", "Menu Items", "filemenu.and.selection"), ("running", "Running Apps", "square.stack.3d.up"), ("calendar", "My Schedule", "calendar"),
        ("windows", "Switch Windows", "macwindow.on.rectangle"),
    ]

    var body: some View {
        Form {
            Section {
                ForEach(modes, id: \.id) { m in
                    LabeledContent {
                        TextField("", text: binding(m.id), prompt: Text("comma-separated")).frame(width: 220)
                    } label: {
                        Label(m.title, systemImage: m.symbol)
                    }
                }
            } footer: {
                Hint("Type a keyword and a space (or ⇥) to jump into that mode: \"cb cats\" searches the clipboard, \"svg github\" searches svgl. A keyword on its own previews the mode's first options.")
            }
        }
        .formStyle(.grouped)
    }

    private func binding(_ id: String) -> Binding<String> {
        Binding(get: { (settings.data.keywords[id] ?? []).joined(separator: ", ") },
                set: { settings.data.keywords[id] = $0.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }.filter { !$0.isEmpty && !$0.contains(" ") } })
    }
}

// MARK: - AI

private struct AIPage: View {
    @ObservedObject var settings = Settings.shared
    private let policy = Settings.shared.policy
    @State private var apiKey = SecretStore.get("ai-api-key") ?? ""

    var body: some View {
        Form {
            Section {
                Picker("Provider", selection: $settings.data.aiProvider) { ForEach(AIProvider.allCases.filter(policy.allowsProvider)) { Text($0.label).tag($0) } }
                    .disabled(policy.locksAIProvider)
                if policy.aiEnabled == false { ManagedNote("AI is turned off") }
                else if policy.locksAIProvider { ManagedNote("this provider is required") }
                else if let allowed = policy.aiAllowedProviders { ManagedNote("allowed providers: " + allowed.map(\.label).joined(separator: ", ")) }
                switch settings.data.aiProvider {
                case .apple:
                    LabeledContent("Status", value: AIProvider.appleAvailable ? "Ready on this Mac" : "Unavailable (needs Apple Intelligence on)")
                    Hint("Apple's on-device model: free, private, nothing leaves this Mac. Good for quick answers and rewriting; not for long research.")
                case .ollama, .openai, .anthropic:
                    TextField("Base URL", text: $settings.data.aiBaseURL, prompt: Text(settings.data.aiProvider.defaultBaseURL)).disabled(policy.locksAIBaseURL)
                    TextField("Model", text: $settings.data.aiModel, prompt: Text(settings.data.aiProvider.defaultModel)).disabled(policy.locksAIModel)
                    if policy.locksAIBaseURL || policy.locksAIModel { ManagedNote(policy.locksAIBaseURL && policy.locksAIModel ? "endpoint and model" : policy.locksAIBaseURL ? "endpoint" : "model") }
                    if settings.data.aiProvider.needsKey {
                        SecureField("API key", text: $apiKey).onSubmit { SecretStore.set("ai-api-key", apiKey) }
                        Button("Save Key") { SecretStore.set("ai-api-key", apiKey); HUD.show("Key saved") }
                        Hint("Questions go to this provider. Keep work secrets away from personal keys.")
                    } else {
                        Hint("Ollama runs models on this Mac (ollama.com). Nothing leaves the machine.")
                    }
                case .none:
                    Hint(AIProvider.appleAvailable ? "Apple Intelligence is available on this Mac: pick it for private, instant answers." : "Pick a provider to enable Ask AI.")
                }
                if settings.data.aiProvider != .none {
                    CheckRow(reference: { "" })
                }
            }
            Section {
                TextField("More models", text: Binding(get: { settings.data.aiModels.joined(separator: ", ") }, set: { settings.data.aiModels = AIModels.split($0) }),
                          prompt: Text("gpt-4o, o3-mini"))
                    .disabled(policy.locksAIModel || settings.data.aiProvider == .apple)
                if policy.locksAIModel { ManagedNote("the model is set") }
                ForEach($settings.data.aiProviders) { $p in
                    AIProviderRow(provider: $p) {
                        SecretStore.set(p.keyName, nil)
                        settings.data.aiProviders.removeAll { $0.id == p.id }
                    }
                }
                Button("Add Provider") {
                    var n = 2
                    while settings.data.aiProviders.contains(where: { $0.name.caseInsensitiveCompare("Provider \(n)") == .orderedSame }) { n += 1 }
                    settings.data.aiProviders.append(AIProviderConfig(name: "Provider \(n)", provider: .openai))
                }
                .disabled(policy.locksAIProvider || policy.locksAIBaseURL)
                if policy.locksAIProvider || policy.locksAIBaseURL { ManagedNote("only the provider above is used") }
            } header: {
                Text("Models and other providers")
            } footer: {
                Hint("More models are other models of the provider above, separated by commas. Other providers have their own address, models and key: a local Ollama next to a hosted one, or two accounts. ⌘M in a chat picks from all of them (Apple Intelligence too, when it's on this Mac); an AI command or an agent takes a model as model@Name.")
            }
            Section {
                Toggle("Keep chat history", isOn: $settings.data.aiChatHistory)
                HStack {
                    Button("Delete All Chats…", role: .destructive) { deleteAllChats() }
                    Button("Reveal Folder") {
                        try? FileManager.default.createDirectory(at: ChatStore.folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
                        NSWorkspace.shared.activateFileViewerSelecting([ChatStore.folder])
                    }
                    Spacer()
                }
            } header: {
                Text("Chat history")
            } footer: {
                Hint("Ask AI conversations are saved on this Mac, readable by you only, in ai-chats in the data folder (never in settings backups; screenshots aren't kept). ⌘H in a chat, or “AI Chats”, lists them. At most \(ChatStore.maxChats) are kept: the oldest unpinned go first.")
            }
            Section("Using it") {
                Hint("Type ai (or ask) and a space, or pick \"Ask AI\" at the bottom of any search. ↵ sends · ⌘↵ copies the answer · ⇧↵ pastes it · ⌘N new chat · ⌘R asks again · ⌘H earlier chats · ⌘M the model. “Translate” opens the translator.")
            }
            Section {
                ForEach($settings.data.aiCommands) { $c in
                    VStack(alignment: .leading, spacing: 6) {
                        HStack {
                            Image(systemName: c.symbol).frame(width: 18)
                            TextField("", text: $c.name, prompt: Text("Name")).labelsHidden().textFieldStyle(.plain).font(.headline)
                            Spacer()
                            Button(role: .destructive) { settings.data.aiCommands.removeAll { $0.id == c.id } } label: { Image(systemName: "minus.circle") }
                                .buttonStyle(.borderless)
                        }
                        TextField("", text: $c.prompt, prompt: Text("Instruction"), axis: .vertical).labelsHidden().textFieldStyle(.plain).lineLimit(2...4).font(.callout).foregroundStyle(.secondary)
                        HStack(spacing: 6) {
                            Image(systemName: "cpu").font(.caption).foregroundStyle(.tertiary)
                            TextField("", text: $c.model, prompt: Text("Model: default (\(AIModels.defaultModel(settings.data))); model@Name for another provider"))
                                .labelsHidden().textFieldStyle(.plain).font(.caption).foregroundStyle(.secondary).disabled(policy.locksAIModel)
                        }
                    }
                    .padding(.vertical, 2)
                }
                HStack {
                    Button("Add Command") { settings.data.aiCommands.append(AICommand(name: "New AI Command", prompt: "Rewrite the text below…")) }
                    Button("Restore Defaults") { settings.data.aiCommands = AICommand.defaults }
                }
            } header: {
                Text("AI Commands on selected text")
            } footer: {
                Hint("Select text in any app, open the palette and type the command's name. The answer streams in; ⇧↵ replaces your selection with it. {argument name=tone options=\"formal, casual\"} asks before the command runs; an instruction that reads {clipboard} and not {selection} needs no selection. “Create AI Command” adds one from the palette.")
            }
            Section {
                ForEach($settings.data.agents) { $agent in AgentRow(agent: $agent) { settings.data.agents.removeAll { $0.id == agent.id } } }
                Button("Add Agent") {
                    settings.data.agents.append(AIAgent(name: "New Agent", instructions: "You help me with …. Keep answers short and practical."))
                }
            } header: {
                Text("Agents")
            } footer: {
                Hint("Each agent is a command: type its name, or give it an alias or hotkey in Commands & Hotkeys. It keeps its own instructions and can use a different model.")
            }
            PersonalizationSection()
            SkillsSection()
            Section {
                ForEach($settings.data.mcpServers) { $server in
                    MCPServerRow(server: $server) {
                        // Everything about it goes: its environment, headers and sign-in.
                        server.env = [:]
                        server.headers = [:]
                        MCPOAuth.forget(server.id)
                        MCPHub.shared.stop(server.id)
                        settings.data.mcpServers.removeAll { $0.id == server.id }
                    }
                }
                HStack {
                    Button("Add Server") { settings.data.mcpServers.append(MCPServerConfig(name: "server", command: "npx", args: ["-y", "@modelcontextprotocol/server-everything"], enabled: false)) }
                    Button("Add Remote Server") { settings.data.mcpServers.append(MCPServerConfig(name: "remote", enabled: false, url: "https://")) }
                    Button("Import from Claude Desktop") {
                        let found = MCPHub.importFromClaudeDesktop().filter { f in !settings.data.mcpServers.contains { $0.name == f.0.name } }
                        for (config, env) in found { config.env = env; settings.data.mcpServers.append(config) }
                        HUD.show(found.isEmpty ? "Nothing new in Claude Desktop's config" : "Imported \(found.count) server\(found.count == 1 ? "" : "s")")
                    }
                    Spacer()
                }
                Toggle("Ask before each tool call", isOn: $settings.data.mcpConfirm)
                if !settings.data.mcpAlwaysAllow.isEmpty {
                    LabeledContent("Always allowed: \(settings.data.mcpAlwaysAllow.count) tool\(settings.data.mcpAlwaysAllow.count == 1 ? "" : "s")") {
                        Button("Reset") { settings.data.mcpAlwaysAllow = [] }
                    }
                }
                if policy.mcpEnabled == false { ManagedNote("MCP servers are turned off") }
                else if policy.allowedMCPServers != nil {
                    let blocked = settings.data.mcpServers.filter { policy.mcpBlockReason($0) != nil }.map(\.name)
                    ManagedNote("only approved servers run" + (blocked.isEmpty ? "" : "; not allowed: " + blocked.joined(separator: ", ")))
                }
            } header: {
                Text("MCP servers (tools for Ask AI)")
            } footer: {
                Hint("Local (stdio) servers, started the first time Ask AI needs them; they run as you, like in Claude Desktop. Remote servers are a URL (streamable HTTP, or the older HTTP+SSE) with your own headers, or an OAuth sign-in when the server asks for one. Works with Anthropic, OpenAI-compatible providers and Ollama; Apple's on-device model can't take tools found at runtime. Environment values, headers and sign-ins are kept in secrets.json, not in settings. Connect shows a server's status and its tools.")
            }
        }
        .formStyle(.grouped)
    }

    private func deleteAllChats() {
        let alert = NSAlert()
        alert.messageText = "Delete every saved chat, pinned ones too?"
        alert.informativeText = "\(ChatStore.shared.count) chat\(ChatStore.shared.count == 1 ? "" : "s") in ai-chats. They go to the Trash."
        alert.addButton(withTitle: "Delete")
        alert.addButton(withTitle: "Cancel")
        alert.buttons.first?.hasDestructiveAction = true
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let gone = ChatStore.shared.deleteAll(keepPinned: false)
        HUD.show(gone == 0 ? "There were no saved chats" : "Deleted \(gone) chat\(gone == 1 ? "" : "s")")
    }
}

/// "Check": one tiny request to the endpoint a chat with `reference` would use ("" is the provider above).
private struct CheckRow: View {
    let reference: () -> String
    @State private var result = ""
    @State private var checking = false

    var body: some View {
        HStack(alignment: .firstTextBaseline) {
            Button(checking ? "Checking…" : "Check") {
                checking = true
                result = ""
                Task { @MainActor in
                    let (ok, message) = await AIChat.check(reference())
                    result = (ok ? "✓ " : "⚠️ ") + message
                    checking = false
                }
            }
            .disabled(checking)
            Text(verbatim: result.isEmpty ? "One tiny request: says whether the address, the model and the key work." : result)
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
    }
}

/// One of the other providers: its name (models are "model@Name"), kind, address, models and key.
private struct AIProviderRow: View {
    @Binding var provider: AIProviderConfig
    let remove: () -> Void
    @State private var key = ""
    @State private var hasKey = false
    @State private var expanded = false

    var body: some View {
        DisclosureGroup(isExpanded: $expanded) {
            TextField("Name", text: Binding(get: { provider.name }, set: { provider.name = $0.replacingOccurrences(of: "@", with: "") }))
            Picker("Kind", selection: Binding(get: { provider.kind == .none ? .openai : provider.kind }, set: { provider.provider = $0.rawValue })) {
                ForEach([AIProvider.ollama, .openai, .anthropic]) { Text($0.label).tag($0) }
            }
            TextField("Base URL", text: $provider.baseURL, prompt: Text(provider.kind.defaultBaseURL))
            TextField("Models", text: Binding(get: { provider.models.joined(separator: ", ") }, set: { provider.models = AIModels.split($0) }), prompt: Text(provider.kind.defaultModel))
            if provider.kind.needsKey {
                HStack {
                    SecureField("API key", text: $key, prompt: Text(hasKey ? "A key is saved" : "No key saved yet"))
                    Button("Save") { save() }.disabled(key.trimmingCharacters(in: .whitespaces).isEmpty)
                    if hasKey { Button("Remove") { SecretStore.set(provider.keyName, nil); key = ""; hasKey = false } }
                }
            }
            CheckRow(reference: { AIModels.reference(provider, provider.firstModel) })
            HStack { Spacer(); Button("Remove Provider", role: .destructive, action: remove) }
        } label: {
            HStack(spacing: 8) {
                Image(systemName: "server.rack").foregroundStyle(.secondary)
                VStack(alignment: .leading, spacing: 1) {
                    Text(provider.name.isEmpty ? "Unnamed" : provider.name).font(.headline)
                    Text(verbatim: "\(provider.kind.label) · " + (provider.models.isEmpty ? "no models yet" : provider.models.joined(separator: ", "))).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
            }
        }
        .onAppear { hasKey = SecretStore.get(provider.keyName) != nil }
    }

    private func save() {
        SecretStore.set(provider.keyName, key.trimmingCharacters(in: .whitespaces))
        key = ""
        hasKey = true
        HUD.show("Key saved to secrets.json")
    }
}

private struct AgentRow: View {
    @Binding var agent: AIAgent
    let remove: () -> Void
    @State private var expanded = false

    var body: some View {
        DisclosureGroup(isExpanded: $expanded) {
            TextField("Name", text: $agent.name)
            TextField("Model", text: $agent.model, prompt: Text("Default (\(AIModels.defaultModel(Settings.shared.data))); model@Name for another provider"))
            TextField("Instructions", text: $agent.instructions, axis: .vertical).lineLimit(3...8)
            Toggle("Can load skills", isOn: $agent.useSkills)
            Toggle("Can use MCP tools", isOn: $agent.useMCP)
            HStack { Spacer(); Button("Remove Agent", role: .destructive, action: remove) }
        } label: {
            HStack(spacing: 8) {
                IconTile(symbol: agent.symbol, colors: SettingsPage.ai.colors, size: 22)
                VStack(alignment: .leading, spacing: 1) {
                    Text(agent.name).font(.headline)
                    Text(agent.instructions).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
            }
        }
    }
}

private struct PersonalizationSection: View {
    @ObservedObject var settings = Settings.shared
    @ObservedObject var memory = AIMemory.shared

    var body: some View {
        Section {
            TextField("About you", text: $settings.data.aiProfile, prompt: Text("I'm a data engineer at Lyft in Toronto; answer briefly, metric units…"), axis: .vertical)
                .lineLimit(2...6)
            Toggle("Let AI remember things you tell it", isOn: $settings.data.aiMemory)
            if settings.data.aiMemory {
                ForEach(memory.facts.reversed()) { f in
                    HStack {
                        Text(f.text).font(.callout)
                        Spacer()
                        Button { memory.remove(f.id) } label: { Image(systemName: "minus.circle") }.buttonStyle(.borderless)
                    }
                }
                if memory.facts.isEmpty { Text("Nothing remembered yet. Say “remember that …” in Ask AI.").font(.callout).foregroundStyle(.secondary) }
                else { Button("Forget Everything", role: .destructive) { memory.clear() } }
            }
        } header: {
            Text("Personalization")
        } footer: {
            Hint("Both go to your AI provider with each chat. Memory needs Anthropic, an OpenAI-compatible provider or Ollama; it's stored only on this Mac and not in settings backups.")
        }
    }
}

/// Raycast's Skills page: folders scanned for SKILL.md, then every skill found, each can be switched off.
private struct SkillsSection: View {
    @ObservedObject var settings = Settings.shared
    @State private var skills: [Skill] = []
    @State private var expanded: Set<String> = []

    var body: some View {
        Section {
            ForEach(settings.data.skillFolders, id: \.self) { folder in
                HStack {
                    Image(systemName: "folder").foregroundStyle(.secondary)
                    Text(folder).font(.callout.monospaced())
                    if !FileManager.default.fileExists(atPath: (folder as NSString).expandingTildeInPath) { Text("not found").font(.caption).foregroundStyle(.tertiary) }
                    Spacer()
                    Menu {
                        Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: (folder as NSString).expandingTildeInPath)]) }
                        Button("Remove Folder", role: .destructive) { settings.data.skillFolders.removeAll { $0 == folder }; reload() }
                    } label: { Image(systemName: "ellipsis") }
                    .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                }
            }
            if skills.isEmpty {
                Text("No skills found yet. Put a folder with a SKILL.md (front matter: name, description) in one of these folders.").font(.callout).foregroundStyle(.secondary)
            }
            ForEach(skills) { skill in
                HStack(alignment: .top) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(skill.name).font(.headline)
                        Text(skill.description).font(.callout).foregroundStyle(.secondary)
                            .lineLimit(expanded.contains(skill.id) ? nil : 2)
                        if skill.description.count > 120 {
                            Button(expanded.contains(skill.id) ? "Show less" : "Show more") {
                                if expanded.contains(skill.id) { expanded.remove(skill.id) } else { expanded.insert(skill.id) }
                            }.buttonStyle(.link).font(.caption)
                        }
                    }
                    Spacer()
                    Toggle("", isOn: Binding(get: { !settings.data.disabledSkills.contains(skill.name) },
                                             set: { on in if on { settings.data.disabledSkills.removeAll { $0 == skill.name } } else { settings.data.disabledSkills.append(skill.name) } }))
                        .labelsHidden().toggleStyle(.switch).controlSize(.small)
                    Menu {
                        Button("Open SKILL.md") { NSWorkspace.shared.open(URL(fileURLWithPath: skill.path)) }
                        Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: skill.path)]) }
                    } label: { Image(systemName: "ellipsis") }
                    .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                }
            }
        } header: {
            HStack {
                Text("Skills")
                Spacer()
                Button {
                    let panel = NSOpenPanel(); panel.canChooseDirectories = true; panel.canChooseFiles = false
                    if panel.runModal() == .OK, let url = panel.url {
                        let path = url.path.replacingOccurrences(of: NSHomeDirectory(), with: "~")
                        if !settings.data.skillFolders.contains(path) { settings.data.skillFolders.append(path) }
                        reload()
                    }
                } label: { Image(systemName: "plus") }.buttonStyle(.borderless).help("Add a skill folder")
            }
        } footer: {
            Hint("Ask AI sees each skill's name and description and loads the full SKILL.md only when a task needs it (Anthropic, OpenAI-compatible, Ollama).")
        }
        .onAppear(perform: reload)
    }

    private func reload() { skills = Skills.scan(settings.data.skillFolders) }
}

private struct MCPServerRow: View {
    @Binding var server: MCPServerConfig
    let remove: () -> Void
    @ObservedObject private var hub = MCPHub.shared
    @State private var env = ""
    @State private var expanded = false
    @State private var connecting = false
    @State private var headerName = "Authorization"
    @State private var headerValue = ""
    @State private var headerNames: [String] = []
    @State private var oauthLine = ""
    @State private var signingIn = false
    @State private var clientID = ""
    @State private var clientSecret = ""
    @State private var loopback = false

    var body: some View {
        DisclosureGroup(isExpanded: $expanded) {
            TextField("Name", text: $server.name)
            if server.isRemote {
                TextField("URL", text: $server.url, prompt: Text("https://mcp.example.com/mcp")).font(.callout.monospaced())
                Hint("Streamable HTTP; the older HTTP+SSE is tried when the server refuses it. Redirects aren't followed.")
                HStack {
                    TextField("Header", text: $headerName).frame(width: 190)
                    SecureField("", text: $headerValue, prompt: Text("value (empty removes it)")).labelsHidden()
                    Button("Set") { setHeader() }
                }
                Hint(headerNames.isEmpty ? "No headers. They're kept in secrets.json and sent to this server alone (Authorization: Bearer …)." : "Headers set: " + headerNames.joined(separator: ", "))
                LabeledContent("OAuth") {
                    HStack {
                        Text(verbatim: oauthLine).font(.callout).foregroundStyle(.secondary).lineLimit(2)
                        Button(signingIn ? "Waiting for the browser…" : "Sign In") { signIn() }.disabled(signingIn)
                        Button("Sign Out") { Task { @MainActor in await MCPOAuth.signOut(server); oauthLine = MCPOAuth.describe(server) } }
                            .disabled(!MCPOAuth.isSignedIn(server))
                    }
                }
                HStack {
                    TextField("Client ID", text: $clientID, prompt: Text("only if the server doesn't register clients")).frame(minWidth: 220)
                    SecureField("", text: $clientSecret, prompt: Text("secret (optional)")).labelsHidden().frame(width: 150)
                    Toggle("127.0.0.1 redirect", isOn: $loopback).toggleStyle(.checkbox)
                    Button("Set") {
                        let keep = clientSecret.isEmpty ? MCPOAuth.configuredClient(server.id)?.clientSecret : clientSecret
                        MCPOAuth.setConfiguredClient(server.id, clientId: clientID, secret: keep, loopback: loopback)
                        clientSecret = ""
                        HUD.show(clientID.trimmingCharacters(in: .whitespaces).isEmpty ? "BetterPalette registers itself" : "Client ID set")
                    }
                }
                Hint("Register the redirect betterpalette://oauth/mcp, or http://127.0.0.1/callback (any port) with the box ticked.")
            } else {
                TextField("Command", text: $server.command, prompt: Text("npx, uvx, node, /path/to/server"))
                TextField("Arguments", text: Binding(get: { server.args.joined(separator: " ") },
                                                     set: { server.args = $0.split(separator: " ").map(String.init) }), prompt: Text("-y @scope/server --flag"))
                SecureField("Environment", text: $env, prompt: Text("KEY=value KEY2=value"))
                    .onSubmit { save() }
            }
            Text(verbatim: hub.statusText(server)).font(.callout).foregroundStyle(.secondary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                .id(hub.revision)
            HStack {
                if !server.isRemote { Button("Save Environment") { save() } }
                Button(connecting ? (server.isRemote ? "Connecting…" : "Starting…") : "Connect") { connect() }.disabled(connecting)
                Spacer()
                Button("Remove Server", role: .destructive, action: remove)
            }
        } label: {
            HStack {
                Toggle("", isOn: $server.enabled).labelsHidden().toggleStyle(.switch).controlSize(.mini)
                Text(server.name).font(.headline)
                if server.isRemote { Text("remote").font(.caption2.weight(.medium)).padding(.horizontal, 5).padding(.vertical, 1).background(.quaternary, in: Capsule()) }
                Text(server.commandLine).font(.caption.monospaced()).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                if let error = hub.lastErrors[server.name] { Image(systemName: "exclamationmark.triangle").foregroundStyle(.orange).help(error) }
            }
        }
        .onAppear {
            env = server.env.sorted { $0.key < $1.key }.map { "\($0.key)=\($0.value)" }.joined(separator: " ")
            guard server.isRemote else { return }
            headerNames = server.headers.keys.sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
            if !headerNames.isEmpty { headerName = "" }
            oauthLine = MCPOAuth.describe(server)
            let client = MCPOAuth.configuredClient(server.id)
            clientID = client?.clientId ?? ""
            loopback = client?.loopback ?? false
        }
    }

    private func connect() {
        connecting = true
        let config = server
        Task { @MainActor in
            _ = await MCPHub.shared.tools(only: config)
            connecting = false
            if config.isRemote { oauthLine = MCPOAuth.describe(config) }
        }
    }

    private func setHeader() {
        let key = headerName.trimmingCharacters(in: .whitespaces).trimmingCharacters(in: CharacterSet(charactersIn: ":")).trimmingCharacters(in: .whitespaces)
        guard !key.isEmpty else { return }
        var current = server.headers
        if headerValue.isEmpty { current[key] = nil } else { current[key] = headerValue }
        server.headers = current
        MCPHub.shared.stop(server.id) // the next connection uses the new headers
        headerValue = ""
        headerNames = current.keys.sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
    }

    private func signIn() {
        signingIn = true
        oauthLine = "Finish signing in in your browser…"
        let config = server
        Task { @MainActor in
            do {
                try await MCPOAuth.signIn(config)
                MCPHub.shared.stop(config.id) // the next connection carries the token
                _ = await MCPHub.shared.tools(only: config)
                oauthLine = MCPOAuth.describe(config)
            } catch {
                oauthLine = "⚠️ " + error.localizedDescription
            }
            signingIn = false
        }
    }

    private func save() {
        server.env = env.split(separator: " ").reduce(into: [String: String]()) { out, pair in
            let parts = pair.split(separator: "=", maxSplits: 1).map(String.init)
            if parts.count == 2, !parts[0].isEmpty { out[parts[0]] = parts[1] }
        }
        HUD.show("Environment saved to secrets.json")
    }
}

// MARK: - Privacy

private struct PrivacyPage: View {
    @ObservedObject var settings = Settings.shared
    let permissions: (accessibility: Bool, postEvents: Bool)

    var body: some View {
        Form {
            Section("Favicons") {
                TextField("Private domains", text: Binding(
                    get: { settings.data.privateDomains.joined(separator: ", ") },
                    set: { settings.data.privateDomains = $0.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty } }))
                Hint("Icons come only from the site itself, never for these. \"lyft\" matches any host with a lyft label; \"!lyft.com\" allows lyft.com and www.lyft.com.")
            }
            Section("Extensions") {
                Toggle("Sandbox Raycast extensions", isOn: $settings.data.sandboxExtensions).disabled(settings.policy.locksSandbox)
                if settings.policy.locksSandbox { ManagedNote("the sandbox is required") }
                Hint("Each extension runs in its own macOS sandbox. Turn off only to debug one.")
            }
            Section("Permissions") {
                PermissionRow(permission: .accessibility, why: "Paste into the app you were in, search menu items, move windows.")
                PermissionRow(permission: .inputMonitoring, why: "Only for snippet expansion as you type.")
            }
            Section("What's stored") {
                Hint("Settings, snippets, ranking history: ~/Library/Application Support/BetterPalette. Secrets (clipboard key, AI key): secrets.json there, owner-only, excluded from backups. No telemetry, no updater; the only automatic network call is the daily ECB currency rates.")
                Button("Reveal Data Folder") { NSWorkspace.shared.activateFileViewerSelecting([Settings.directory]) }
                Toggle("Log input latency (~/Library/Logs/BetterPalette/latency.log)", isOn: $settings.data.logLatency)
            }
        }
        .formStyle(.grouped)
    }
}

// MARK: - About

private struct AboutPage: View {
    let summary: [String: Int]
    let permissions: (accessibility: Bool, postEvents: Bool)

    var body: some View {
        Form {
            Section {
                HStack(spacing: 14) {
                    Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 56, height: 56)
                    VStack(alignment: .leading) {
                        Text("BetterPalette").font(.title2.bold())
                        Text("Version \(Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "?") (\(Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "?"))").foregroundStyle(.secondary)
                    }
                }
            }
            if Settings.shared.policy.isActive {
                Section("Managed settings") { ManagedNote(Settings.shared.policy.summary) }
            }
            Section("Indexed") {
                ForEach(summary.sorted { $0.key < $1.key }, id: \.key) { LabeledContent($0.key.capitalized, value: "\($0.value)") }
            }
            Section("Your data") {
                LabeledContent("Settings, snippets, history") {
                    HStack {
                        Text(Settings.directory.path.replacingOccurrences(of: NSHomeDirectory(), with: "~")).font(.callout.monospaced()).lineLimit(1).truncationMode(.middle)
                        Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([Settings.directory]) }
                    }
                }
                LabeledContent("Logs") {
                    Button("Show in Finder") {
                        let logs = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/BetterPalette")
                        try? FileManager.default.createDirectory(at: logs, withIntermediateDirectories: true)
                        NSWorkspace.shared.activateFileViewerSelecting([logs])
                    }
                }
                Hint("The clipboard is encrypted with a key in secrets.json (owner-only). No telemetry, no updater: you build it from source.")
            }
            Section {
                Button("Show Welcome Tour…") { Onboarding.shared.show() }
            }
        }
        .formStyle(.grouped)
    }
}

// MARK: - Window

final class SettingsWindowController {
    private var window: NSWindow?
    var summary: () -> [String: Int] = { [:] }
    var catalog: () -> [Hit] = { [] }

    private let nav = SettingsNavigation(.general)

    func show(page: SettingsPage = .general) {
        if window == nil {
            let view = SettingsView(nav: nav, summary: summary, catalog: catalog, permissions: { (AXIsProcessTrusted(), CGPreflightPostEventAccess()) })
            let w = NSWindow(contentViewController: NSHostingController(rootView: view))
            w.title = "BetterPalette Settings"
            w.styleMask = [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
            w.titlebarAppearsTransparent = true
            w.titleVisibility = .hidden
            w.isMovableByWindowBackground = true
            w.isReleasedWhenClosed = false
            w.setFrameAutosaveName("BetterPaletteSettings")
            if !w.setFrameUsingName("BetterPaletteSettings") {
                // Relative to the screen, like the onboarding window.
                let screen = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
                w.setContentSize(NSSize(width: min(1180, screen.width * 0.75), height: min(780, screen.height * 0.8)))
                w.center()
            }
            window = w
        }
        ExtensionsLibrary.shared.reload() // picks up extensions installed from the command line since
        nav.go(page)
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    /// An installed extension's own page (betterpalette://settings/extensions/<name>).
    func showExtension(_ name: String) {
        show(page: .extensions)
        if ExtensionRegistry.installed.contains(where: { $0.name == name }) { nav.open(ext: name) }
    }

    /// Settings → Extensions with the Store open (betterpalette://store?q=…).
    func showStore(query: String = "") {
        show(page: .extensions)
        nav.store = query
    }
}

/// `--snapshot-settings <dir>`: renders every Settings page offscreen to PNGs (no permissions needed).
/// AppKit-backed lists/tables come out in the cacheDisplay image; SwiftUI text/controls in the ImageRenderer one.
enum SettingsSnapshot {
    static func runIfRequested(summary: @escaping () -> [String: Int], catalog: @escaping () -> [Hit]) {
        guard let i = CommandLine.arguments.firstIndex(of: "--snapshot-settings"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let dir = CommandLine.arguments[i + 1]
        let light = ProcessInfo.processInfo.environment["BP_SNAPSHOT_LIGHT"] != nil
        try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
        func capture(_ view: some View, _ file: String, size: NSSize = NSSize(width: 1180, height: 760), wait: Double) {
            let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled, .fullSizeContentView], backing: .buffered, defer: false)
            window.titlebarAppearsTransparent = true
            window.contentView = NSHostingView(rootView: view)
            window.appearance = NSAppearance(named: light ? .aqua : .darkAqua)
            window.contentView?.layoutSubtreeIfNeeded()
            RunLoop.main.run(until: Date().addingTimeInterval(wait))
            window.contentView?.layoutSubtreeIfNeeded()
            if let content = window.contentView, let rep = content.bitmapImageRepForCachingDisplay(in: content.bounds) {
                content.cacheDisplay(in: content.bounds, to: rep)
                try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(dir)/\(file).png"))
            }
        }
        // A run-loop timer, so the pages' own main-queue work (first selection, icons) lands before each capture.
        // Made-up rows in the test run's own settings, so the AI page shows other providers, a remote MCP server and a command's own model.
        var s = Settings.shared.data
        s.aiProvider = .openai
        s.aiModels = ["gpt-4o", "o3-mini"]
        s.aiProviders = [AIProviderConfig(name: "Work", provider: .anthropic, models: ["claude-sonnet-5-5"]), AIProviderConfig(name: "Local", provider: .ollama, models: ["llama3.2"])]
        s.mcpServers = [MCPServerConfig(name: "docs", enabled: true, url: "https://mcp.example.com/mcp"),
                        MCPServerConfig(name: "files", command: "npx", args: ["-y", "@modelcontextprotocol/server-filesystem", "~/Notes"], enabled: false)]
        if s.aiCommands.count > 1 { s.aiCommands[1].model = "llama3.2@Local" }
        Settings.shared.data = s
        Timer.scheduledTimer(withTimeInterval: 2, repeats: false) { _ in MainActor.assumeIsolated {
            let permissions = { (AXIsProcessTrusted(), CGPreflightPostEventAccess()) }
            for (n, page) in SettingsPage.allCases.enumerated() {
                let view = SettingsView(page: page, summary: summary, catalog: catalog, permissions: permissions)
                capture(view, "settings-\(n)-\(page.rawValue)", wait: page == .extensions ? 0.5 : 0.05)
                let renderer = ImageRenderer(content: view.content(page).padding(10).frame(width: 950, height: 720).environment(\.colorScheme, light ? .light : .dark)
                    .background(Color(white: light ? 0.95 : 0.12)))
                if let image = renderer.nsImage, let tiff = image.tiffRepresentation {
                    try? NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(dir)/settings-\(n)-\(page.rawValue)-swiftui.png"))
                }
            }
            // General with hotkey conflicts (the isolated test profile; put back after): a sided chord over the
            // palette's ⌃⌥Space, a lone tap over a double-tap, and the same keys twice.
            let before = Settings.shared.data
            Settings.shared.data.doubleTap = "command"
            Settings.shared.data.modifierHotkeys = ["cmd:emoji": "RightCtrl+Option+Space", "cmd:logos": "RightCmd"]
            Settings.shared.data.commandHotkeys["cmd:files"] = Settings.shared.data.clipboardHotkey
            capture(SettingsView(page: .general, summary: summary, catalog: catalog, permissions: permissions), "settings-general-conflicts", wait: 0.1)
            Settings.shared.data = before
            // Files, Fallback Commands and Disabled Commands with sample values (the test run's own settings, put back after).
            let saved = Settings.shared.data
            Settings.shared.data.fileSearchScopes = ["~/Documents", "~/Projects"]
            Settings.shared.data.fallbackCommands = ["files", saved.quicklinks.first(where: \.takesArgument).map { "quicklink:" + $0.id.uuidString } ?? "web", "web"]
            Settings.shared.data.disabledCommands = ["cmd:fonts", "cmd:confetti"]
            // General at its full height (Files and Fallback Commands are below the fold), Commands & Hotkeys as it opens.
            capture(SettingsView(page: .general, summary: summary, catalog: catalog, permissions: permissions), "settings-general-files-fallbacks", size: NSSize(width: 1180, height: 3400), wait: 0.3)
            capture(SettingsView(page: .commands, summary: summary, catalog: catalog, permissions: permissions), "settings-commands-disabled", wait: 0.3)
            let renderer = ImageRenderer(content: DisabledCommandsList().padding(16).frame(width: 760, alignment: .top).environment(\.colorScheme, light ? .light : .dark).background(Color(white: light ? 0.95 : 0.12)))
            if let image = renderer.nsImage, let tiff = image.tiffRepresentation {
                try? NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(dir)/settings-disabled-commands-swiftui.png"))
            }
            Settings.shared.data = saved
            // Extension pages: BP_SNAPSHOT_EXT=a,b, or the one with the most preferences and the one with the most commands.
            let installed = ExtensionsLibrary.shared.installed
            let prefs = { (e: InstalledExtension) in ExtensionRegistry.declaredPreferences(e, nil).count }
            let names = ProcessInfo.processInfo.environment["BP_SNAPSHOT_EXT"].map { $0.split(separator: ",").map(String.init) }
                ?? [installed.max { prefs($0) < prefs($1) }?.name, installed.max { $0.commands.count < $1.commands.count }?.name].compactMap { $0 }
            for name in Array(NSOrderedSet(array: names)) as? [String] ?? [] {
                let nav = SettingsNavigation(.extensions)
                nav.open(ext: name)
                capture(SettingsView(nav: nav, summary: summary, catalog: catalog, permissions: permissions), "settings-ext-\(name)", wait: 0.6)
            }
            // The Store, against BP_STORE_MOCK (scripts/fixtures/store_mock.py); nothing to show without it.
            if ExtensionStore.endpoints != nil {
                capture(StoreView(query: "") {}, "settings-store", size: NSSize(width: 960, height: 640), wait: 2)
            }
            NSApp.terminate(nil)
        } }
    }
}
