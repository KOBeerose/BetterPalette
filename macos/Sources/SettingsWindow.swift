// Settings window (SwiftUI). Every change is saved at once and applied live by AppDelegate.

import AppKit
import SwiftUI

struct SettingsView: View {
    @ObservedObject var settings = Settings.shared
    @ObservedObject var snippetStore = SnippetStore.shared
    @State private var selectedSnippet: UUID?
    @State private var apiKey = SecretStore.get("ai-api-key") ?? ""
    @State var tab = 0
    @State private var launchAtLogin = Settings.shared.launchAtLogin
    let summary: () -> [String: Int]
    let permissions: () -> (accessibility: Bool, postEvents: Bool)

    private let currencies = ["CAD", "USD", "EUR", "GBP", "MAD", "JPY", "CHF", "AUD", "CNY", "INR", "MXN", "BRL"]

    var body: some View {
        TabView(selection: $tab) {
            general.tabItem { Label("General", systemImage: "gearshape") }.tag(0)
            features.tabItem { Label("Features", systemImage: "square.grid.2x2") }.tag(1)
            clipboard.tabItem { Label("Clipboard", systemImage: "list.clipboard") }.tag(2)
            keywordsTab.tabItem { Label("Keywords", systemImage: "character.cursor.ibeam") }.tag(3)
            snippets.tabItem { Label("Snippets", systemImage: "text.quote") }.tag(4)
            quicklinks.tabItem { Label("Quicklinks", systemImage: "link") }.tag(5)
            ai.tabItem { Label("AI", systemImage: "sparkles") }.tag(6)
            about.tabItem { Label("About", systemImage: "info.circle") }.tag(7)
        }
        .padding(20)
        .frame(width: 620, height: 460)
    }

    /// One tab's page on its own (used by the settings snapshots).
    @ViewBuilder func page(_ i: Int) -> some View {
        switch i {
        case 0: general
        case 1: features
        case 2: clipboard
        case 3: keywordsTab
        case 4: snippets
        case 5: quicklinks
        case 6: ai
        default: about
        }
    }

    private var general: some View {
        Form {
            LabeledContent("Open BetterPalette") {
                ShortcutRecorder(shortcut: Binding(get: { settings.data.hotkey }, set: { if let s = $0 { settings.data.hotkey = s } }))
            }
            Text("Press the hotkey again on an empty search to open Clipboard History.").font(.caption).foregroundStyle(.secondary)
            Text("⌘Space needs Spotlight's shortcut turned off in System Settings → Keyboard → Keyboard Shortcuts → Spotlight.")
                .font(.caption).foregroundStyle(.secondary)
            Toggle("Launch at login", isOn: $launchAtLogin)
                .onChange(of: launchAtLogin) { _, v in settings.launchAtLogin = v }
            Toggle("Show menu bar icon", isOn: $settings.data.showMenuBarIcon)
            Picker("Default currency", selection: $settings.data.defaultCurrency) {
                ForEach(currencies, id: \.self) { Text($0).tag($0) }
            }
            Picker("Web search fallback", selection: $settings.data.searchEngine) {
                ForEach(SearchEngine.allCases) { Text($0.label).tag($0) }
            }
        }
        .formStyle(.grouped)
    }

    private var features: some View {
        Form {
            Toggle("!bangs (13k DuckDuckGo + Kagi bangs, offline)", isOn: $settings.data.bangs)
            Toggle("System Settings panes in search", isOn: $settings.data.systemSettings)
            Toggle("System commands (Lock Screen, Sleep, Empty Trash, Dark Mode…)", isOn: $settings.data.systemCommands)
            Toggle("Window commands (Left Half, Maximize…)", isOn: $settings.data.windowCommands)
            Text("Off by default: BetterModifiers and macOS App Shortcuts already tile windows. Needs Accessibility.")
                .font(.caption).foregroundStyle(.secondary)
            Toggle("Clipboard history", isOn: $settings.data.clipboardHistory)
            Toggle("Sandbox Raycast extensions", isOn: $settings.data.sandboxExtensions)
            Text("Each extension runs in its own macOS sandbox: network and its own files only, plus what its install-time scan declared (running programs, reading your home folder). Turn off only to debug.")
                .font(.caption).foregroundStyle(.secondary)
        }
        .formStyle(.grouped)
    }

    private var clipboard: some View {
        Form {
            LabeledContent("Clipboard History hotkey") {
                ShortcutRecorder(shortcut: $settings.data.clipboardHotkey, allowsNone: true)
            }
            Stepper("Keep items for \(settings.data.clipboardRetentionDays) days", value: $settings.data.clipboardRetentionDays, in: 1...365)
            Section("Never record copies from") {
                ForEach(settings.data.clipboardIgnoredApps, id: \.self) { Text($0).font(.system(.body, design: .monospaced)) }
                Button("Add App…") { addIgnoredApp() }
            }
            Text("Concealed and transient pasteboard content (password managers) is always skipped. Stored in ~/Library/Application Support/BetterPalette/clipboard.sqlite (owner-only).")
                .font(.caption).foregroundStyle(.secondary)
            Button("Delete All Unpinned Items", role: .destructive) { ClipboardHistory.shared.clearUnpinned() }
        }
        .formStyle(.grouped)
    }

    private static let modeNames: [(id: String, title: String)] = [
        ("clipboard", "Clipboard History"), ("emoji", "Emoji"), ("logos", "SVG Logos"), ("files", "Files"), ("snippets", "Snippets"), ("ai", "AI"),
    ]

    private func keywordBinding(_ id: String) -> Binding<String> {
        Binding(get: { (settings.data.keywords[id] ?? []).joined(separator: ", ") },
                set: { text in
                    settings.data.keywords[id] = text.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces).lowercased() }.filter { !$0.isEmpty && !$0.contains(" ") }
                })
    }

    private var keywordsTab: some View {
        Form {
            Section {
                ForEach(Self.modeNames, id: \.id) { m in
                    TextField(m.title, text: keywordBinding(m.id), prompt: Text("comma-separated"))
                }
            } header: {
                Text("Type a keyword, then Space or ⇥, to jump into that mode (\"cb cats\" searches the clipboard). Typing a keyword alone previews it.")
            }
            Section("Favicons") {
                TextField("Private domains", text: Binding(
                    get: { settings.data.privateDomains.joined(separator: ", ") },
                    set: { settings.data.privateDomains = $0.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty } }))
                Text(verbatim: "Icons are fetched only from the site itself, never for these. \"lyft\" matches any host with a lyft label; \"!lyft.com\" allows lyft.com and www.lyft.com.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }

    private var snippets: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 0) {
                List(selection: $selectedSnippet) {
                    ForEach(snippetStore.snippets) { s in
                        VStack(alignment: .leading) {
                            Text(s.name)
                            if !s.keyword.isEmpty { Text(s.keyword).font(.caption).foregroundStyle(.secondary) }
                        }.tag(s.id)
                    }
                }
                .frame(width: 200)
                Divider()
                if let i = snippetStore.snippets.firstIndex(where: { $0.id == selectedSnippet }) {
                    Form {
                        TextField("Name", text: $snippetStore.snippets[i].name)
                        TextField("Keyword (e.g. ;sig)", text: $snippetStore.snippets[i].keyword)
                        TextEditor(text: $snippetStore.snippets[i].text).font(.system(.body, design: .monospaced)).frame(minHeight: 140)
                        Button("Delete Snippet", role: .destructive) {
                            snippetStore.snippets.remove(at: i)
                            selectedSnippet = nil
                        }
                    }
                    .formStyle(.grouped)
                } else {
                    Text("Select a snippet, or add one.").foregroundStyle(.secondary).frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
            .frame(maxHeight: .infinity)
            .background(RoundedRectangle(cornerRadius: 8).stroke(Color.secondary.opacity(0.2)))
            HStack {
                Button("Add Snippet") {
                    let s = Snippet(name: "New snippet", keyword: "", text: "")
                    snippetStore.snippets.append(s)
                    selectedSnippet = s.id
                }
                Spacer()
                Toggle("Expand keywords as I type", isOn: $settings.data.snippetExpansion)
            }
            Text("Placeholders: {date} {time} {datetime} {clipboard} {uuid}. Expansion needs Input Monitoring and never runs in password fields. Start keywords with ; so they don't fire by accident.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }

    private var ai: some View {
        Form {
            Picker("Provider", selection: $settings.data.aiProvider) {
                ForEach(AIProvider.allCases) { Text($0.label).tag($0) }
            }
            if settings.data.aiProvider != .none {
                TextField("Base URL", text: $settings.data.aiBaseURL, prompt: Text(settings.data.aiProvider.defaultBaseURL))
                TextField("Model", text: $settings.data.aiModel, prompt: Text(settings.data.aiProvider.defaultModel))
                if settings.data.aiProvider.needsKey {
                    SecureField("API key (stored owner-only, not in settings.json)", text: $apiKey)
                        .onSubmit { SecretStore.set("ai-api-key", apiKey) }
                    Button("Save Key") { SecretStore.set("ai-api-key", apiKey) }
                }
            }
            Text(settings.data.aiProvider == .ollama ? "Runs on this Mac through Ollama: nothing leaves the machine."
                 : settings.data.aiProvider == .none ? "Type ai (or ask) and a space in the palette once a provider is set."
                 : "Your questions are sent to this provider. Don't paste work secrets into a personal key.")
                .font(.caption).foregroundStyle(.secondary)
        }
        .formStyle(.grouped)
    }

    private var quicklinks: some View {
        Form {
            ForEach($settings.data.quicklinks) { $q in
                HStack {
                    TextField("Keyword", text: $q.keyword).frame(width: 80)
                    TextField("Name", text: $q.name).frame(width: 140)
                    TextField("URL with {argument}", text: $q.url)
                    Button(role: .destructive) { settings.data.quicklinks.removeAll { $0.id == q.id } } label: { Image(systemName: "minus.circle") }
                        .buttonStyle(.borderless)
                }
            }
            Button("Add Quicklink") {
                settings.data.quicklinks.append(Quicklink(name: "New", url: "https://example.com/?q={argument}", keyword: "new"))
            }
            Text("Type the keyword, a space and your text: \"google cats\". Changes apply after Reload BetterPalette.")
                .font(.caption).foregroundStyle(.secondary)
        }
        .formStyle(.grouped)
    }

    private var about: some View {
        let s = summary()
        let p = permissions()
        return Form {
            LabeledContent("Indexed", value: s.sorted { $0.key < $1.key }.map { "\($0.value) \($0.key)" }.joined(separator: " · "))
            LabeledContent("Accessibility", value: p.accessibility ? "Allowed" : "Not allowed (window commands)")
            LabeledContent("Paste into apps", value: p.postEvents ? "Allowed" : "Not allowed (paste falls back to copy)")
            LabeledContent("Settings file", value: "~/Library/Application Support/BetterPalette/settings.json")
            LabeledContent("Network", value: "ECB currency rates (daily), and only what you open")
            LabeledContent("Telemetry / updates", value: "None")
            Button("Open Accessibility Settings") {
                NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
            }
        }
        .formStyle(.grouped)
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

final class SettingsWindowController {
    private var window: NSWindow?
    var summary: () -> [String: Int] = { [:] }

    func show() {
        if window == nil {
            let view = SettingsView(summary: summary, permissions: { (AXIsProcessTrusted(), CGPreflightPostEventAccess()) })
            let w = NSWindow(contentViewController: NSHostingController(rootView: view))
            w.title = "BetterPalette Settings"
            w.styleMask = [.titled, .closable, .miniaturizable]
            w.isReleasedWhenClosed = false
            w.center()
            window = w
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }
}

/// `--snapshot-settings <dir>`: renders every Settings tab offscreen to PNGs (no permissions needed).
enum SettingsSnapshot {
    static func runIfRequested(summary: @escaping () -> [String: Int]) {
        guard let i = CommandLine.arguments.firstIndex(of: "--snapshot-settings"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let dir = CommandLine.arguments[i + 1]
        try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) {
            for tab in 0..<8 {
                let view = SettingsView(tab: tab, summary: summary, permissions: { (AXIsProcessTrusted(), CGPreflightPostEventAccess()) })
                let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 660, height: 520), styleMask: [.titled], backing: .buffered, defer: false)
                window.contentView = NSHostingView(rootView: view)
                window.appearance = NSAppearance(named: .darkAqua)
                window.contentView?.layoutSubtreeIfNeeded()
                guard let content = window.contentView, let rep = content.bitmapImageRepForCachingDisplay(in: content.bounds) else { continue }
                content.cacheDisplay(in: content.bounds, to: rep)
                try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(dir)/settings-\(tab).png"))
                // SwiftUI-drawn parts (text, buttons, editors) don't show up in cacheDisplay; ImageRenderer
                // draws those (AppKit-backed lists appear as placeholders there). Together they cover the tab.
                let renderer = ImageRenderer(content: view.page(tab).padding(20).frame(width: 620, height: 460).environment(\.colorScheme, .dark).background(Color(white: 0.12)))
                renderer.scale = 1
                if let image = renderer.nsImage, let tiff = image.tiffRepresentation {
                    try? NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(dir)/settings-\(tab)-swiftui.png"))
                }
            }
            NSApp.terminate(nil)
        }
    }
}
