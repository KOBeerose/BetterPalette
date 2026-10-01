// First-run welcome tour: hotkey, features, permissions, AI, Raycast import, cheat sheet.
// Shown once (Settings.onboardingDone); reopen from the menu bar or Settings → About.

import AppKit
import SwiftUI

final class Onboarding {
    static let shared = Onboarding()
    private var window: NSWindow?
    /// Called after the tour closes (the app opens Settings → General).
    var onFinish: () -> Void = {}

    func showIfNeeded() {
        // Not for headless runs or BP_HOME instances (scripts/test.sh measures one): nothing should pop up.
        guard !Settings.shared.data.onboardingDone, !Settings.isTestRun, ProcessInfo.processInfo.environment["BP_HOME"] == nil else { return }
        show()
    }

    func show() {
        if window == nil {
            let view = OnboardingView(close: { [weak self] in self?.finish() })
            let w = NSWindow(contentViewController: NSHostingController(rootView: view))
            w.title = "Welcome to BetterPalette"
            w.styleMask = [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
            w.titlebarAppearsTransparent = true
            w.titleVisibility = .hidden
            w.isMovableByWindowBackground = true
            w.isReleasedWhenClosed = false
            // Relative to the screen, within sensible bounds; the user can resize it further.
            let screen = NSScreen.main?.visibleFrame.size ?? NSSize(width: 1440, height: 900)
            w.setContentSize(NSSize(width: min(1100, max(780, screen.width * 0.55)), height: min(820, max(600, screen.height * 0.68))))
            w.contentMinSize = NSSize(width: 760, height: 580)
            w.center()
            window = w
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    private func finish() {
        Settings.shared.data.onboardingDone = true
        window?.close()
        Celebration.confetti()
        onFinish()
    }
}

struct OnboardingView: View {
    @ObservedObject var settings = Settings.shared
    @State var step = 0
    @State private var celebrated = false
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
            .frame(maxWidth: 860, maxHeight: .infinity)
            .frame(maxWidth: .infinity)
            .padding(.horizontal, 56)
            .padding(.top, 44)
            .padding(.bottom, 24)
            Divider()
            HStack {
                HStack(spacing: 6) {
                    ForEach(0..<steps, id: \.self) { i in Capsule().fill(i == step ? Color.primary : Color.secondary.opacity(0.3)).frame(width: i == step ? 18 : 7, height: 7) }
                }
                Spacer()
                if step > 0 && step < steps - 1 { Button("Back") { step -= 1 } }
                if step < steps - 1 {
                    Button(step == 0 ? "Get Started" : "Continue") { step += 1 }.keyboardShortcut(.defaultAction)
                } else {
                    Button("Start Using BetterPalette") { close() }.keyboardShortcut(.defaultAction)
                }
            }
            .controlSize(.large)
            .padding(.horizontal, 28)
            .padding(.vertical, 18)
        }
        .frame(minWidth: 760, idealWidth: 900, maxWidth: .infinity, minHeight: 580, idealHeight: 680, maxHeight: .infinity)
        .animation(.easeInOut(duration: 0.2), value: step)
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
            Toggle("Launch BetterPalette at login", isOn: Binding(get: { settings.launchAtLogin }, set: { settings.launchAtLogin = $0 })).toggleStyle(.switch)
            Text(verbatim: "⌘Space is the Raycast-style choice: turn off Spotlight's shortcut first in System Settings → Keyboard → Keyboard Shortcuts → Spotlight. Press the hotkey twice to jump straight to Clipboard History.")
                .foregroundStyle(.secondary).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
        }
    }

    private var features: some View {
        VStack(spacing: 16) {
            title("Choose your features", "Click to turn them on or off. You can change them later in Settings.")
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 230, maximum: 320), spacing: 14)], spacing: 14) {
                FeatureTile(symbol: "list.clipboard", title: "Clipboard History", detail: "Everything you copy, searchable. Encrypted, skips passwords.", isOn: $settings.data.clipboardHistory)
                FeatureTile(symbol: "exclamationmark.circle", title: "!bangs", detail: "13,000 site searches, offline. Try !yt lofi or !gh wox.", isOn: $settings.data.bangs)
                FeatureTile(symbol: "power", title: "System Commands", detail: "Lock, Sleep, Dark Mode, Empty Trash, Restart.", isOn: $settings.data.systemCommands)
                FeatureTile(symbol: "rectangle.split.2x1", title: "Window Commands", detail: "Halves and maximize.", badge: "Accessibility", isOn: $settings.data.windowCommands)
                FeatureTile(symbol: "text.quote", title: "Snippet Expansion", detail: "Type ;sig anywhere, get your signature.", badge: "Input Monitoring", isOn: $settings.data.snippetExpansion)
                FeatureTile(symbol: "gearshape.2", title: "System Settings", detail: "Jump straight to any Settings pane.", isOn: $settings.data.systemSettings)
            }
        }
    }

    private var permissions: some View {
        VStack(spacing: 14) {
            title("Permissions", "Only for the features you picked. Grant opens the right pane with a tile to drag in.")
            PermissionRow(permission: .accessibility, why: "Paste clipboard items and snippets into the app you were in, search menu items, move windows.")
            if settings.data.snippetExpansion {
                PermissionRow(permission: .inputMonitoring, why: "Watch typed keywords to expand snippets. Never in password fields.")
            }
            Text("Everything else works without them; pasting falls back to copying.").font(.callout).foregroundStyle(.secondary)
        }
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
        VStack(spacing: 18) {
            title("Bring your stuff", "Found on this Mac. Nothing is changed in the other apps.")
            ImportList().frame(maxWidth: 620)
        }
    }

    private var done: some View {
        VStack(spacing: 16) {
            VStack(spacing: 6) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 56, height: 56)
                    .scaleEffect(celebrated ? 1 : 0.6).animation(.spring(response: 0.45, dampingFraction: 0.55), value: celebrated)
                Text("You're all set").font(.system(size: 26, weight: .bold))
                Text("Here's what to try first.").foregroundStyle(.secondary)
            }
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12)], spacing: 12) {
                TipCard(symbol: "command", title: "Open anywhere", keys: [settings.data.hotkey.label], detail: "Press it again for Clipboard History")
                TipCard(symbol: "arrow.right.to.line", title: "Jump into a mode", keys: ["cb", "e", "sn", "m", "ai"], detail: "Type a keyword, then Space")
                TipCard(symbol: "exclamationmark.circle", title: "Search any site", keys: ["!yt lofi"], detail: "13,000 bangs, offline · lofi yt! works too")
                TipCard(symbol: "arrow.left.arrow.right", title: "Convert", keys: ["100 usd", "5 km to mi"], detail: "Currency, units, math, time zones")
                TipCard(symbol: "filemenu.and.selection", title: "Every action", keys: ["⌘K"], detail: "For whatever result is selected")
                TipCard(symbol: "keyboard", title: "Make it yours", keys: ["Settings", "Commands"], detail: "Aliases and hotkeys for anything")
            }
        }
        .onAppear {
            celebrated = true
            Celebration.confetti()
        }
    }
}

/// Keyboard-key style chip.
struct KeyCap: View {
    let text: String
    var body: some View {
        Text(text)
            .font(.system(size: 12, weight: .semibold, design: .rounded))
            .padding(.horizontal, 7).padding(.vertical, 3)
            .background(
                RoundedRectangle(cornerRadius: 5)
                    .fill(Color(nsColor: .controlBackgroundColor))
                    .shadow(color: .black.opacity(0.35), radius: 0, x: 0, y: 1.5))
            .overlay(RoundedRectangle(cornerRadius: 5).stroke(Color.secondary.opacity(0.35), lineWidth: 0.5))
    }
}

/// A selectable feature tile: big icon, name, one line, optional permission badge.
private struct FeatureTile: View {
    let symbol: String
    let title: String
    let detail: String
    var badge: String? = nil
    @Binding var isOn: Bool

    var body: some View {
        Button { isOn.toggle() } label: {
            VStack(alignment: .leading, spacing: 10) {
                HStack(alignment: .top) {
                    Image(systemName: symbol).font(.system(size: 20, weight: .medium))
                        .frame(width: 42, height: 42)
                        .foregroundStyle(isOn ? Color.black : Color.secondary)
                        .background(RoundedRectangle(cornerRadius: 11).fill(isOn ? Color.white : Color.secondary.opacity(0.15)))
                    Spacer()
                    Image(systemName: isOn ? "checkmark.circle.fill" : "circle").font(.title3).foregroundStyle(isOn ? Color.primary : Color.secondary.opacity(0.5))
                }
                Text(title).font(.headline)
                Text(detail).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true).lineLimit(2)
                if let badge {
                    Label("Needs \(badge)", systemImage: "lock").font(.caption2).foregroundStyle(.secondary)
                        .padding(.horizontal, 6).padding(.vertical, 2).background(Capsule().fill(Color.secondary.opacity(0.12)))
                }
            }
            .padding(14)
            .frame(maxWidth: .infinity, minHeight: 150, alignment: .topLeading)
            .background(RoundedRectangle(cornerRadius: 14).fill(Color.secondary.opacity(isOn ? 0.14 : 0.06)))
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(isOn ? Color.primary.opacity(0.55) : Color.secondary.opacity(0.15), lineWidth: isOn ? 1.2 : 0.5))
            .contentShape(RoundedRectangle(cornerRadius: 14))
        }
        .buttonStyle(.plain)
    }
}

private struct TipCard: View {
    let symbol: String
    let title: String
    let keys: [String]
    let detail: String

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: symbol).font(.system(size: 18, weight: .semibold)).foregroundStyle(.white)
                .frame(width: 34, height: 34)
                .background(RoundedRectangle(cornerRadius: 9).fill(LinearGradient(colors: [Color(white: 0.30), Color(white: 0.10)], startPoint: .top, endPoint: .bottom)))
                .overlay(RoundedRectangle(cornerRadius: 9).stroke(Color.white.opacity(0.15), lineWidth: 0.5))
            VStack(alignment: .leading, spacing: 5) {
                Text(title).font(.headline)
                HStack(spacing: 4) { ForEach(keys, id: \.self) { KeyCap(text: $0) } }
                Text(detail).font(.caption).foregroundStyle(.secondary).lineLimit(2)
            }
            Spacer(minLength: 0)
        }
        .padding(12)
        .frame(maxWidth: .infinity, minHeight: 92, alignment: .topLeading)
        .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.09)))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color.secondary.opacity(0.12)))
    }
}

enum RaycastImport {
    static let defaultPath = NSHomeDirectory() + "/Desktop/raycast_export.json"

    /// Raycast's own icon if it's installed, else nil (fetchIcon tries the site's icon).
    static func icon() -> NSImage? {
        guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.raycast.macos") else { return nil }
        return NSWorkspace.shared.icon(forFile: url.path)
    }

    static func fetchIcon(_ done: @escaping (NSImage) -> Void) {
        guard let url = URL(string: "https://www.raycast.com/favicon-production.png") else { return }
        URLSession.shared.dataTask(with: url) { data, response, _ in
            guard (response as? HTTPURLResponse)?.statusCode == 200, let data, let image = NSImage(data: data) else { return }
            try? FileManager.default.createDirectory(at: iconCache.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? data.write(to: iconCache)
            DispatchQueue.main.async { done(image) }
        }.resume()
    }

    /// "2 quicklinks · 0 snippets · exported Mar 30" for the card.
    static func describe(path: String) -> String {
        guard let data = FileManager.default.contents(atPath: path),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return "Not a Raycast export" }
        let q = (json["quicklinks"] as? [Any])?.count ?? 0, sn = (json["snippets"] as? [Any])?.count ?? 0
        let date = (try? FileManager.default.attributesOfItem(atPath: path)[.modificationDate] as? Date).flatMap { $0 }
        return "\(q) quicklink\(q == 1 ? "" : "s") · \(sn) snippet\(sn == 1 ? "" : "s")" + (date.map { " · exported " + $0.formatted(date: .abbreviated, time: .omitted) } ?? "")
    }

    static func run(path: String) -> ImportOutcome {
        guard let data = FileManager.default.contents(atPath: path),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return .failed("Couldn't read that file") }
        var links = 0, linksHad = 0, snippets = 0, snippetsHad = 0
        for q in json["quicklinks"] as? [[String: Any]] ?? [] {
            guard let name = q["name"] as? String, var url = q["link"] as? String ?? q["url"] as? String else { continue }
            url = url.replacingOccurrences(of: "{Query}", with: "{argument}").replacingOccurrences(of: "{query}", with: "{argument}")
            if Importers.hasQuicklink(url) { linksHad += 1; continue }
            let keyword = name.lowercased().split(separator: " ").last.map(String.init) ?? ""
            Settings.shared.data.quicklinks.append(Quicklink(name: name, url: url, keyword: keyword))
            links += 1
        }
        for s in json["snippets"] as? [[String: Any]] ?? [] {
            guard let name = s["name"] as? String, let text = s["text"] as? String else { continue }
            if SnippetStore.shared.snippets.contains(where: { $0.text == text }) { snippetsHad += 1; continue }
            SnippetStore.shared.snippets.append(Snippet(name: name, keyword: s["keyword"] as? String ?? "", text: text))
            snippets += 1
        }
        return .counts([("quicklink", links, linksHad), ("snippet", snippets, snippetsHad)])
    }

    /// Raycast's official icon from raycast.com, fetched once and cached (used when Raycast isn't installed).
    private static let iconCache = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appendingPathComponent("BetterPalette/raycast-icon.png")
    static func cachedIcon() -> NSImage? {
        if let image = NSImage(contentsOf: iconCache) { return image }
        fetchIcon { _ in }
        return nil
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
