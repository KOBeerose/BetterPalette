// First-run welcome tour: hotkey, features, permissions, AI, Raycast import, cheat sheet.
// Shown once (Settings.onboardingDone); reopen from the menu bar or Settings → About.

import AppKit
import SwiftUI

final class Onboarding {
    static let shared = Onboarding()
    private var window: NSWindow?

    func showIfNeeded() {
        guard !Settings.shared.data.onboardingDone, !Settings.isTestRun else { return }
        show()
    }

    func show() {
        if window == nil {
            let view = OnboardingView(close: { [weak self] in self?.finish() })
            let w = NSWindow(contentViewController: NSHostingController(rootView: view))
            w.title = "Welcome to BetterPalette"
            w.styleMask = [.titled, .closable, .fullSizeContentView]
            w.titlebarAppearsTransparent = true
            w.titleVisibility = .hidden
            w.isMovableByWindowBackground = true
            w.isReleasedWhenClosed = false
            w.setContentSize(NSSize(width: 660, height: 500))
            w.center()
            window = w
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    private func finish() {
        Settings.shared.data.onboardingDone = true
        window?.close()
    }
}

struct OnboardingView: View {
    @ObservedObject var settings = Settings.shared
    @State var step = 0
    @State private var accessibility = AXIsProcessTrusted()
    @State private var imported: String?
    let close: () -> Void
    private let steps = 7

    var body: some View {
        VStack(spacing: 0) {
            Group {
                switch step {
                case 0: welcome
                case 1: hotkey
                case 2: features
                case 3: permissions
                case 4: ai
                case 5: importStep
                default: done
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .padding(.horizontal, 48)
            .padding(.top, 36)
            Divider()
            HStack {
                HStack(spacing: 6) {
                    ForEach(0..<steps, id: \.self) { i in Circle().fill(i == step ? Color.accentColor : Color.secondary.opacity(0.3)).frame(width: 7, height: 7) }
                }
                Spacer()
                if step > 0 && step < steps - 1 { Button("Back") { step -= 1 } }
                if step < steps - 1 {
                    Button(step == 0 ? "Get Started" : "Continue") { step += 1 }.keyboardShortcut(.defaultAction)
                } else {
                    Button("Start Using BetterPalette") { close() }.keyboardShortcut(.defaultAction)
                }
            }
            .padding(16)
        }
        .frame(width: 660, height: 500)
    }

    private func title(_ t: String, _ subtitle: String) -> some View {
        VStack(spacing: 6) {
            Text(t).font(.system(size: 26, weight: .bold))
            Text(subtitle).font(.title3).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }
        .padding(.bottom, 18)
    }

    private var welcome: some View {
        VStack(spacing: 16) {
            Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 96, height: 96)
            title("BetterPalette", "A fast, private launcher for apps, files, clipboard, snippets, bangs, math, AI and Raycast extensions.")
            VStack(alignment: .leading, spacing: 10) {
                feature("bolt", "Native and instant", "AppKit window, Rust search core: results as you type.")
                feature("lock.shield", "Private by default", "No telemetry, no updater. Clipboard encrypted on disk.")
                feature("puzzlepiece.extension", "Raycast extensions", "Built from source and run in a sandbox.")
            }
        }
    }

    private func feature(_ symbol: String, _ name: String, _ detail: String) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: symbol).font(.title2).foregroundStyle(Color.accentColor).frame(width: 28)
            VStack(alignment: .leading, spacing: 2) {
                Text(name).font(.headline)
                Text(detail).foregroundStyle(.secondary)
            }
        }
    }

    private var hotkey: some View {
        VStack(spacing: 18) {
            title("Pick your hotkey", "The one shortcut you'll press all day.")
            ShortcutRecorder(shortcut: Binding(get: { settings.data.hotkey }, set: { if let s = $0 { settings.data.hotkey = s } }))
                .controlSize(.large)
            HStack(spacing: 10) {
                ForEach([Shortcut.commandSpace, .controlOptionSpace, .optionSpace], id: \.self) { s in
                    Button(s.label) { settings.data.hotkey = s }.buttonStyle(.bordered)
                }
            }
            Text(verbatim: "⌘Space is the Raycast-style choice: turn off Spotlight's shortcut first in System Settings → Keyboard → Keyboard Shortcuts → Spotlight. Press the hotkey twice to jump straight to Clipboard History.")
                .foregroundStyle(.secondary).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
        }
    }

    private var features: some View {
        VStack(spacing: 12) {
            title("Choose your features", "You can change all of these later in Settings.")
            Form {
                Toggle(isOn: $settings.data.clipboardHistory) { Label("Clipboard History (encrypted, skips passwords)", systemImage: "list.clipboard") }
                Toggle(isOn: $settings.data.bangs) { Label("!bangs: 13,000 site searches, offline (!yt, !gh, !w…)", systemImage: "exclamationmark.circle") }
                Toggle(isOn: $settings.data.systemCommands) { Label("System commands: Lock, Sleep, Dark Mode, Empty Trash…", systemImage: "power") }
                Toggle(isOn: $settings.data.windowCommands) { Label("Window commands: halves, maximize (needs Accessibility)", systemImage: "rectangle.split.2x1") }
                Toggle(isOn: $settings.data.snippetExpansion) { Label("Expand snippet keywords as you type (needs Input Monitoring)", systemImage: "text.quote") }
            }
            .formStyle(.grouped)
            .scrollDisabled(true)
        }
    }

    private var permissions: some View {
        VStack(spacing: 14) {
            title("Permissions", "Only what the features you picked need. Nothing is asked until then.")
            permissionRow("Accessibility", "Paste clipboard items and snippets into the app you were in, and move windows.", granted: accessibility) {
                NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
            }
            permissionRow("Input Monitoring", settings.data.snippetExpansion ? "Watch typed keywords to expand snippets." : "Not needed: snippet expansion is off.",
                          granted: CGPreflightListenEventAccess() || !settings.data.snippetExpansion) {
                NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")!)
            }
            Button("Check Again") { accessibility = AXIsProcessTrusted() }.buttonStyle(.borderless)
            Text("Without Accessibility everything still works; pasting falls back to copying.").font(.callout).foregroundStyle(.secondary)
        }
    }

    private func permissionRow(_ name: String, _ why: String, granted: Bool, open: @escaping () -> Void) -> some View {
        HStack(spacing: 12) {
            Image(systemName: granted ? "checkmark.circle.fill" : "circle").font(.title2).foregroundStyle(granted ? .green : .secondary)
            VStack(alignment: .leading, spacing: 2) {
                Text(name).font(.headline)
                Text(why).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer()
            if !granted { Button("Open Settings", action: open) }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 10).fill(Color.secondary.opacity(0.08)))
    }

    private var ai: some View {
        VStack(spacing: 16) {
            title("Quick answers with AI", "Optional. Type ai and a space, or pick Ask AI under any search.")
            if AIProvider.appleAvailable {
                Toggle(isOn: Binding(get: { settings.data.aiProvider == .apple }, set: { settings.data.aiProvider = $0 ? .apple : .none })) {
                    Label("Use Apple Intelligence on this Mac (free, private, nothing leaves the machine)", systemImage: "sparkles")
                }
                .toggleStyle(.switch)
            } else {
                Text("Apple Intelligence isn't available on this Mac. You can use Ollama (local), OpenAI-compatible or Anthropic in Settings → AI.")
                    .foregroundStyle(.secondary).multilineTextAlignment(.center)
            }
            Text("Other providers (Ollama, OpenAI-compatible, Anthropic) are in Settings → AI.").font(.callout).foregroundStyle(.secondary)
        }
    }

    private var importStep: some View {
        VStack(spacing: 16) {
            title("Coming from Raycast?", "Bring your quicklinks and snippets from a Raycast export (.json).")
            if let imported { Label(imported, systemImage: "checkmark.circle.fill").foregroundStyle(.green) }
            HStack {
                if FileManager.default.fileExists(atPath: RaycastImport.defaultPath) {
                    Button("Import ~/Desktop/raycast_export.json") { imported = RaycastImport.run(path: RaycastImport.defaultPath) }
                        .buttonStyle(.borderedProminent)
                }
                Button("Choose File…") {
                    let panel = NSOpenPanel()
                    panel.allowedContentTypes = [.json]
                    if panel.runModal() == .OK, let url = panel.url { imported = RaycastImport.run(path: url.path) }
                }
            }
            Text("Clipboard history isn't imported: Raycast keeps it encrypted in its own database.").font(.callout).foregroundStyle(.secondary)
        }
    }

    private var done: some View {
        VStack(spacing: 14) {
            title("You're set", "A few things worth knowing:")
            Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 9) {
                tip(settings.data.hotkey.label, "open BetterPalette · press again for Clipboard History")
                tip("cb · e · logo · sn · f · ai", "+ space: jump into clipboard, emoji, logos, snippets, files, AI")
                tip("!yt cats", "13k bang searches · cats yt! works too")
                tip("100 usd · 5 km to mi", "currency and unit conversion")
                tip("⌘K", "every action for the selected result")
                tip("⌘1–9 · ⇥", "pick a result · complete a bang or enter a mode")
                tip("Settings → Commands", "give anything an alias or its own hotkey")
            }
        }
    }

    private func tip(_ keys: String, _ what: String) -> some View {
        GridRow {
            Text(keys).font(.system(.body, design: .rounded).weight(.semibold)).padding(.horizontal, 8).padding(.vertical, 3)
                .background(RoundedRectangle(cornerRadius: 6).fill(Color.secondary.opacity(0.15)))
            Text(what).foregroundStyle(.secondary)
        }
    }
}

/// Imports quicklinks and snippets from Raycast's settings export (the JSON produced from a .rayconfig).
enum RaycastImport {
    static let defaultPath = NSHomeDirectory() + "/Desktop/raycast_export.json"

    static func run(path: String) -> String {
        guard let data = FileManager.default.contents(atPath: path),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return "Couldn't read that file" }
        var links = 0, snippets = 0
        for q in json["quicklinks"] as? [[String: Any]] ?? [] {
            guard let name = q["name"] as? String, var url = q["link"] as? String ?? q["url"] as? String else { continue }
            url = url.replacingOccurrences(of: "{Query}", with: "{argument}").replacingOccurrences(of: "{query}", with: "{argument}")
            guard !Settings.shared.data.quicklinks.contains(where: { $0.url == url }) else { continue }
            let keyword = name.lowercased().split(separator: " ").last.map(String.init) ?? ""
            Settings.shared.data.quicklinks.append(Quicklink(name: name, url: url, keyword: keyword))
            links += 1
        }
        for s in json["snippets"] as? [[String: Any]] ?? [] {
            guard let name = s["name"] as? String, let text = s["text"] as? String else { continue }
            guard !SnippetStore.shared.snippets.contains(where: { $0.text == text }) else { continue }
            SnippetStore.shared.snippets.append(Snippet(name: name, keyword: s["keyword"] as? String ?? "", text: text))
            snippets += 1
        }
        return "Imported \(links) quicklink\(links == 1 ? "" : "s") and \(snippets) snippet\(snippets == 1 ? "" : "s")"
    }
}

/// `--snapshot-onboarding <dir>`: renders each onboarding step offscreen (SwiftUI ImageRenderer).
enum OnboardingSnapshot {
    static func runIfRequested() {
        guard let i = CommandLine.arguments.firstIndex(of: "--snapshot-onboarding"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let dir = CommandLine.arguments[i + 1]
        try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) {
            for step in 0..<7 {
                let r = ImageRenderer(content: OnboardingView(step: step, close: {}).environment(\.colorScheme, .dark).background(Color(white: 0.12)))
                if let image = r.nsImage, let tiff = image.tiffRepresentation {
                    try? NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(dir)/onboarding-\(step).png"))
                }
            }
            NSApp.terminate(nil)
        }
    }
}
