// Settings window (SwiftUI): sidebar navigation, one page per area, list + editor pages for
// collections (commands, extensions, snippets, quicklinks). Every change is saved immediately
// (Settings.data didSet) and applied live by AppDelegate.

import AppKit
import SwiftUI

enum SettingsPage: String, CaseIterable, Identifiable {
    case general, commands, extensions, clipboard, snippets, quicklinks, keywords, ai, importing, privacy, about
    var id: String { rawValue }
    var title: String {
        switch self {
        case .general: "General"
        case .commands: "Commands"
        case .extensions: "Extensions"
        case .clipboard: "Clipboard"
        case .snippets: "Snippets"
        case .quicklinks: "Quicklinks"
        case .keywords: "Keywords"
        case .ai: "AI"
        case .importing: "Import"
        case .privacy: "Privacy"
        case .about: "About"
        }
    }
    var symbol: String {
        switch self {
        case .general: "gearshape"
        case .commands: "command"
        case .extensions: "puzzlepiece.extension"
        case .clipboard: "list.clipboard"
        case .snippets: "text.quote"
        case .quicklinks: "link"
        case .keywords: "character.cursor.ibeam"
        case .ai: "sparkles"
        case .importing: "square.and.arrow.down"
        case .privacy: "hand.raised"
        case .about: "info.circle"
        }
    }
}

struct SettingsView: View {
    @ObservedObject var settings = Settings.shared
    @State var page: SettingsPage = .general
    let summary: () -> [String: Int]
    let catalog: () -> [Hit]
    let permissions: () -> (accessibility: Bool, postEvents: Bool)

    var body: some View {
        NavigationSplitView {
            List(SettingsPage.allCases, selection: Binding(get: { page }, set: { if let p = $0 { page = p } })) { p in
                Label(p.title, systemImage: p.symbol).tag(p)
            }
            .navigationSplitViewColumnWidth(170)
        } detail: {
            content(page)
                .navigationTitle(page.title)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        }
        .frame(minWidth: 820, minHeight: 560)
    }

    @ViewBuilder func content(_ p: SettingsPage) -> some View {
        switch p {
        case .general: GeneralPage()
        case .commands: CommandsPage(catalog: catalog())
        case .extensions: ExtensionsPage()
        case .clipboard: ClipboardPage()
        case .snippets: SnippetsPage()
        case .quicklinks: QuicklinksPage()
        case .keywords: KeywordsPage()
        case .ai: AIPage()
        case .importing: ScrollView { VStack(alignment: .leading, spacing: 12) { Hint("Import from apps found on this Mac. Read-only: nothing changes in them. Duplicates are skipped."); ImportList() }.padding(20) }
        case .privacy: PrivacyPage(permissions: permissions())
        case .about: AboutPage(summary: summary(), permissions: permissions())
        }
    }
}

// MARK: - Shared bits

private struct Hint: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View { Text(verbatim: text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
}

/// A two-pane page: a list on the left, an editor for the selection on the right, + / − below the list.
private struct MasterDetail<Item: Identifiable, Row: View, Editor: View>: View {
    let items: [Item]
    @Binding var selection: Item.ID?
    @ViewBuilder let row: (Item) -> Row
    @ViewBuilder let editor: (Item.ID) -> Editor
    var onAdd: (() -> Void)?
    var onRemove: ((Item.ID) -> Void)?
    var empty = "Nothing here yet."

    var body: some View {
        HStack(spacing: 0) {
            VStack(spacing: 0) {
                List(selection: $selection) {
                    ForEach(items) { item in row(item).tag(item.id) }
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

    var body: some View {
        Form {
            Section("Hotkeys") {
                LabeledContent("Open BetterPalette") {
                    ShortcutRecorder(shortcut: Binding(get: { settings.data.hotkey }, set: { if let s = $0 { settings.data.hotkey = s } }))
                }
                LabeledContent("Clipboard History") { ShortcutRecorder(shortcut: $settings.data.clipboardHotkey, allowsNone: true) }
                Hint("Tip: press the palette hotkey twice to jump to Clipboard History. ⌘Space needs Spotlight's shortcut off in System Settings → Keyboard → Keyboard Shortcuts → Spotlight.")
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
            Section("Startup") {
                Toggle("Launch at login", isOn: $launchAtLogin).onChange(of: launchAtLogin) { _, v in settings.launchAtLogin = v }
                Toggle("Show menu bar icon", isOn: $settings.data.showMenuBarIcon)
                Toggle("Close the palette when clicking outside it", isOn: $settings.data.hideOnBlur)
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
                Toggle("System commands (Lock Screen, Sleep, Empty Trash, Dark Mode…)", isOn: $settings.data.systemCommands)
                Toggle("Window commands (Left Half, Maximize…)", isOn: $settings.data.windowCommands)
                Hint("Window commands are off by default because BetterModifiers already tiles windows. They need Accessibility.")
            }
        }
        .formStyle(.grouped)
    }
}

// MARK: - Commands (aliases + hotkeys)

private struct CommandRowItem: Identifiable { let hit: Hit; var id: String { hit.action } }

private struct CommandsPage: View {
    @ObservedObject var settings = Settings.shared
    let catalog: [Hit]
    @State private var filter = ""
    @State private var onlyConfigured = false

    private var items: [CommandRowItem] {
        var seen = Set<String>()
        let q = filter.lowercased()
        return (catalog + extensionHits).filter { seen.insert($0.action).inserted }
            .filter { q.isEmpty || $0.title.lowercased().contains(q) || $0.subtitle.lowercased().contains(q) }
            .filter { !onlyConfigured || settings.data.aliases[$0.action] != nil || settings.data.commandHotkeys[$0.action] != nil }
            .sorted { ($0.kind.sortOrder, $0.title.lowercased()) < ($1.kind.sortOrder, $1.title.lowercased()) }
            .map(CommandRowItem.init)
    }

    private var extensionHits: [Hit] {
        ExtensionRegistry.installed.flatMap { ext in
            ext.commands.map { Hit(kind: .command, title: $0.title, subtitle: ext.title, action: ExtensionRegistry.action(ext, $0)) }
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                TextField("Filter commands", text: $filter).textFieldStyle(.roundedBorder).frame(maxWidth: 280)
                Toggle("Only with alias or hotkey", isOn: $onlyConfigured)
                Spacer()
            }
            HStack(spacing: 8) {
                Text("Script commands folder").foregroundStyle(.secondary)
                Text(ScriptCommands.directory.path.replacingOccurrences(of: NSHomeDirectory(), with: "~")).font(.callout.monospaced()).lineLimit(1).truncationMode(.middle)
                Button("Change…") {
                    let panel = NSOpenPanel(); panel.canChooseDirectories = true; panel.canChooseFiles = false
                    if panel.runModal() == .OK, let url = panel.url { settings.data.scriptsDirectory = url.path }
                }
                Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([ScriptCommands.directory]) }
            }
            Hint("Alias: type it exactly to put the command first (\"sf\" → Safari). Hotkey: runs the command from anywhere: apps open, system and window commands run, modes and extensions open the palette.")
            Table(items) {
                TableColumn("Command") { item in
                    HStack(spacing: 8) {
                        if let icon = Icons.forHit(item.hit) ?? ExtensionRegistry.icon(for: item.hit.action) { Image(nsImage: icon).resizable().frame(width: 18, height: 18) }
                        VStack(alignment: .leading, spacing: 1) {
                            Text(item.hit.title)
                            Text(item.hit.kind.label + ([.app, .system].contains(item.hit.kind) || item.hit.subtitle.isEmpty ? "" : " · " + item.hit.subtitle)).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                        }
                    }
                }
                TableColumn("Alias") { item in
                    TextField("", text: Binding(
                        get: { settings.data.aliases[item.hit.action] ?? "" },
                        set: { v in
                            let a = v.trimmingCharacters(in: .whitespaces).lowercased()
                            settings.data.aliases[item.hit.action] = a.isEmpty ? nil : a
                        }), prompt: Text("none"))
                    .textFieldStyle(.roundedBorder)
                }
                .width(90)
                TableColumn("Hotkey") { item in
                    ShortcutRecorder(shortcut: Binding(
                        get: { settings.data.commandHotkeys[item.hit.action] },
                        set: { settings.data.commandHotkeys[item.hit.action] = $0 }), allowsNone: true)
                }
                .width(170)
            }
        }
        .padding(16)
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

// MARK: - Extensions

private struct ExtensionItem: Identifiable { let ext: InstalledExtension; var id: String { ext.name } }

private struct ExtensionsPage: View {
    @State private var selection: String?
    @State private var values: [String: [String: String]] = [:]
    @ObservedObject var settings = Settings.shared

    var body: some View {
        MasterDetail(items: ExtensionRegistry.installed.map(ExtensionItem.init), selection: $selection, row: { item in
            HStack {
                if let icon = ExtensionRegistry.icon(for: "ext:\(item.ext.name)/\(item.ext.commands.first?.name ?? "")") { Image(nsImage: icon).resizable().frame(width: 20, height: 20) }
                VStack(alignment: .leading) {
                    Text(item.ext.title)
                    Text("\(item.ext.commands.count) command\(item.ext.commands.count == 1 ? "" : "s")").font(.caption).foregroundStyle(.secondary)
                }
            }
        }, editor: { name in
            if let ext = ExtensionRegistry.installed.first(where: { $0.name == name }) { editor(ext) }
        }, empty: "Install extensions with scripts/install-extension.sh <name>: they're built from the pinned Raycast source and run sandboxed.")
    }

    @ViewBuilder private func editor(_ ext: InstalledExtension) -> some View {
        let prefs = ExtensionRegistry.declaredPreferences(ext, nil) + ext.commands.flatMap { ExtensionRegistry.declaredPreferences(ext, $0) }
        let stored = ExtensionRegistry.storedPreferences(ext)
        Form {
            Section("Commands") {
                ForEach(ext.commands, id: \.name) { c in
                    LabeledContent(c.title, value: c.isView ? "View" : "Runs in background")
                }
            }
            Section("Capabilities (install-time scan)") {
                let caps = ExtensionSandbox.capabilities(of: ext.name).sorted()
                Text(caps.isEmpty ? "None detected" : caps.joined(separator: " · "))
                Hint(settings.data.sandboxExtensions
                     ? "Runs in a macOS sandbox: network and its own files, plus what the scan found (running programs, reading your home folder). Never BetterPalette's clipboard or secrets."
                     : "Sandbox is OFF (Privacy page). Extensions run with your full permissions.")
            }
            if !prefs.isEmpty {
                Section("Preferences") {
                    ForEach(Array(prefs.enumerated()), id: \.offset) { _, p in
                        prefField(ext, p, stored: stored)
                    }
                    Button("Save Preferences") { save(ext, prefs) }
                    Hint("Saved to the extension's preferences.json (owner-only). Password fields too; they're never sent anywhere but the extension.")
                }
            }
            Section {
                Button("Reveal in Finder") { NSWorkspace.shared.activateFileViewerSelecting([ext.dir]) }
            }
        }
        .formStyle(.grouped)
    }

    @ViewBuilder private func prefField(_ ext: InstalledExtension, _ p: ExtPreference, stored: [String: Any]) -> some View {
        let current = values[ext.name]?[p.name] ?? (stored[p.name].map { "\($0)" } ?? p.defaultValue.map { "\($0)" } ?? "")
        let binding = Binding<String>(get: { current }, set: { values[ext.name, default: [:]][p.name] = $0 })
        let title = p.title.isEmpty ? p.name : p.title
        switch p.type {
        case "checkbox":
            Toggle(p.label ?? title, isOn: Binding(get: { ["true", "1"].contains(current) }, set: { binding.wrappedValue = $0 ? "true" : "false" }))
        case "dropdown":
            Picker(title, selection: binding) { ForEach(p.options, id: \.value) { Text($0.title).tag($0.value) } }
        case "password":
            SecureField(title + (p.required ? " (required)" : ""), text: binding, prompt: Text(p.placeholder ?? ""))
        default:
            TextField(title + (p.required ? " (required)" : ""), text: binding, prompt: Text(p.placeholder ?? ""))
        }
    }

    private func save(_ ext: InstalledExtension, _ prefs: [ExtPreference]) {
        var all = ExtensionRegistry.storedPreferences(ext)
        for p in prefs {
            guard let v = values[ext.name]?[p.name] else { continue }
            all[p.name] = p.type == "checkbox" ? (v == "true") as Any : v as Any
        }
        _ = ExtensionRegistry.savePreferences(ext, all)
        HUD.show("Saved \(ext.title) preferences")
    }
}

// MARK: - Clipboard

private struct ClipboardPage: View {
    @ObservedObject var settings = Settings.shared

    var body: some View {
        Form {
            Section {
                Toggle("Record clipboard history", isOn: $settings.data.clipboardHistory)
                Stepper("Keep items for \(settings.data.clipboardRetentionDays) days", value: $settings.data.clipboardRetentionDays, in: 1...365)
                LabeledContent("Open with") { ShortcutRecorder(shortcut: $settings.data.clipboardHotkey, allowsNone: true) }
            }
            Section("Never record copies from") {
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
                Hint("Encrypted at rest (AES-GCM) in ~/Library/Application Support/BetterPalette/clipboard.sqlite, owner-only. The key never goes into backups.")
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
                        Section("Text") {
                            TextEditor(text: $store.snippets[i].text).font(.system(.body, design: .monospaced)).frame(minHeight: 180)
                        }
                        Section("Preview") { Text(store.snippets[i].expanded()).textSelection(.enabled).foregroundStyle(.secondary) }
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
            }, empty: "Select a snippet, or press + to add one.")
            Divider()
            HStack {
                Toggle("Expand keywords as I type", isOn: $settings.data.snippetExpansion)
                Spacer()
                Hint("{date} {time} {datetime} {clipboard} {uuid} · needs Input Monitoring · never in password fields")
            }
            .padding(10)
        }
    }
}

// MARK: - Quicklinks

private struct QuicklinksPage: View {
    @ObservedObject var settings = Settings.shared
    @State private var selection: UUID?

    var body: some View {
        MasterDetail(items: settings.data.quicklinks, selection: $selection, row: { q in
            HStack {
                Image(nsImage: Favicons.icon(for: q.url.replacingOccurrences(of: "{argument}", with: "")) {} ?? Icons.symbol("link") ?? NSImage())
                    .resizable().frame(width: 18, height: 18)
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
        }, empty: "Select a quicklink, or press + to add one.")
    }
}

private struct QuicklinkEditor: View {
    @Binding var link: Quicklink
    @State private var test = "hello world"

    var body: some View {
        Form {
            TextField("Name", text: $link.name)
            TextField("Keyword", text: $link.keyword, prompt: Text("google"))
            TextField("URL", text: $link.url, prompt: Text("https://www.google.com/search?q={argument}"))
            Hint("{argument} is replaced by what you type after the keyword: \"\(link.keyword.isEmpty ? "keyword" : link.keyword) cats\".")
            Section("Try it") {
                HStack {
                    TextField("Test text", text: $test)
                    Button("Open") {
                        let q = test.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? test
                        if let url = URL(string: link.url.replacingOccurrences(of: "{argument}", with: q)) { NSWorkspace.shared.open(url) }
                    }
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
        ("clipboard", "Clipboard History", "list.clipboard"), ("emoji", "Emoji", "face.smiling"), ("logos", "SVG Logos", "seal"),
        ("files", "Files", "doc.text.magnifyingglass"), ("snippets", "Snippets", "text.quote"), ("ai", "AI", "sparkles"),
        ("menu", "Menu Items", "filemenu.and.selection"), ("running", "Running Apps", "square.stack.3d.up"), ("calendar", "My Schedule", "calendar"),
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
                Hint("Type a keyword and a space (or ⇥) to jump into that mode: \"cb cats\" searches the clipboard. A keyword on its own previews the mode's first options.")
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
    @State private var apiKey = SecretStore.get("ai-api-key") ?? ""

    var body: some View {
        Form {
            Section {
                Picker("Provider", selection: $settings.data.aiProvider) { ForEach(AIProvider.allCases) { Text($0.label).tag($0) } }
                switch settings.data.aiProvider {
                case .apple:
                    LabeledContent("Status", value: AIProvider.appleAvailable ? "Ready on this Mac" : "Unavailable (needs Apple Intelligence on)")
                    Hint("Apple's on-device model: free, private, nothing leaves this Mac. Good for quick answers and rewriting; not for long research.")
                case .ollama, .openai, .anthropic:
                    TextField("Base URL", text: $settings.data.aiBaseURL, prompt: Text(settings.data.aiProvider.defaultBaseURL))
                    TextField("Model", text: $settings.data.aiModel, prompt: Text(settings.data.aiProvider.defaultModel))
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
            }
            Section("Using it") {
                Hint("Type ai (or ask) and a space, or pick \"Ask AI\" at the bottom of any search. ↵ sends · ⌘↵ copies the answer · ⇧↵ pastes it · ⌘N new chat.")
            }
            Section {
                ForEach($settings.data.aiCommands) { $c in
                    VStack(alignment: .leading, spacing: 6) {
                        HStack {
                            Image(systemName: c.symbol).frame(width: 18)
                            TextField("Name", text: $c.name).textFieldStyle(.plain).font(.headline)
                            Spacer()
                            Button(role: .destructive) { settings.data.aiCommands.removeAll { $0.id == c.id } } label: { Image(systemName: "minus.circle") }
                                .buttonStyle(.borderless)
                        }
                        TextField("Instruction", text: $c.prompt, axis: .vertical).lineLimit(2...4).font(.callout).foregroundStyle(.secondary)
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
                Hint("Select text in any app, open the palette and type the command's name. The answer streams in; ⇧↵ replaces your selection with it.")
            }
            Section {
                ForEach($settings.data.mcpServers) { $server in MCPServerRow(server: $server) { settings.data.mcpServers.removeAll { $0.id == server.id } } }
                HStack {
                    Button("Add Server") { settings.data.mcpServers.append(MCPServerConfig(name: "server", command: "npx", args: ["-y", "@modelcontextprotocol/server-everything"], enabled: false)) }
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
            } header: {
                Text("MCP servers (tools for Ask AI)")
            } footer: {
                Hint("Local (stdio) servers, started the first time Ask AI needs them. Works with Anthropic, OpenAI-compatible providers and Ollama; Apple's on-device model can't take tools found at runtime. Servers run as you, like in Claude Desktop. Environment values are kept in secrets.json, not in settings.")
            }
        }
        .formStyle(.grouped)
    }
}

private struct MCPServerRow: View {
    @Binding var server: MCPServerConfig
    let remove: () -> Void
    @State private var env = ""
    @State private var expanded = false

    var body: some View {
        DisclosureGroup(isExpanded: $expanded) {
            TextField("Name", text: $server.name)
            TextField("Command", text: $server.command, prompt: Text("npx, uvx, node, /path/to/server"))
            TextField("Arguments", text: Binding(get: { server.args.joined(separator: " ") },
                                                 set: { server.args = $0.split(separator: " ").map(String.init) }), prompt: Text("-y @scope/server --flag"))
            SecureField("Environment", text: $env, prompt: Text("KEY=value KEY2=value"))
                .onSubmit { save() }
            HStack {
                Button("Save Environment") { save() }
                Spacer()
                Button("Remove Server", role: .destructive, action: remove)
            }
        } label: {
            HStack {
                Toggle("", isOn: $server.enabled).labelsHidden().toggleStyle(.switch).controlSize(.mini)
                Text(server.name).font(.headline)
                Text(([server.command] + server.args).joined(separator: " ")).font(.caption.monospaced()).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                if let error = MCPHub.shared.lastErrors[server.name] { Image(systemName: "exclamationmark.triangle").foregroundStyle(.orange).help(error) }
            }
        }
        .onAppear { env = server.env.sorted { $0.key < $1.key }.map { "\($0.key)=\($0.value)" }.joined(separator: " ") }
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
                Toggle("Sandbox Raycast extensions", isOn: $settings.data.sandboxExtensions)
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
            Section("Indexed") {
                ForEach(summary.sorted { $0.key < $1.key }, id: \.key) { LabeledContent($0.key.capitalized, value: "\($0.value)") }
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

    func show(page: SettingsPage = .general) {
        if window == nil {
            let view = SettingsView(page: page, summary: summary, catalog: catalog, permissions: { (AXIsProcessTrusted(), CGPreflightPostEventAccess()) })
            let w = NSWindow(contentViewController: NSHostingController(rootView: view))
            w.title = "BetterPalette Settings"
            w.styleMask = [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
            w.toolbarStyle = .unified
            w.isReleasedWhenClosed = false
            w.setContentSize(NSSize(width: 860, height: 580))
            w.center()
            window = w
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }
}

/// `--snapshot-settings <dir>`: renders every Settings page offscreen to PNGs (no permissions needed).
/// AppKit-backed lists/tables come out in the cacheDisplay image; SwiftUI text/controls in the ImageRenderer one.
enum SettingsSnapshot {
    static func runIfRequested(summary: @escaping () -> [String: Int], catalog: @escaping () -> [Hit]) {
        guard let i = CommandLine.arguments.firstIndex(of: "--snapshot-settings"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let dir = CommandLine.arguments[i + 1]
        try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
        DispatchQueue.main.asyncAfter(deadline: .now() + 2) {
            for (n, page) in SettingsPage.allCases.enumerated() {
                let view = SettingsView(page: page, summary: summary, catalog: catalog, permissions: { (AXIsProcessTrusted(), CGPreflightPostEventAccess()) })
                let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 860, height: 580), styleMask: [.titled], backing: .buffered, defer: false)
                window.contentView = NSHostingView(rootView: view)
                window.appearance = NSAppearance(named: .darkAqua)
                window.contentView?.layoutSubtreeIfNeeded()
                if let content = window.contentView, let rep = content.bitmapImageRepForCachingDisplay(in: content.bounds) {
                    content.cacheDisplay(in: content.bounds, to: rep)
                    try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(dir)/settings-\(n)-\(page.rawValue).png"))
                }
                let renderer = ImageRenderer(content: view.content(page).padding(10).frame(width: 690, height: 560).environment(\.colorScheme, .dark).background(Color(white: 0.12)))
                if let image = renderer.nsImage, let tiff = image.tiffRepresentation {
                    try? NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(dir)/settings-\(n)-\(page.rawValue)-swiftui.png"))
                }
            }
            NSApp.terminate(nil)
        }
    }
}
