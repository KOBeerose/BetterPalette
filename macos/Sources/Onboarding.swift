// First-run welcome tour: hotkey, features, permissions, AI, Raycast import, cheat sheet.
// Shown once (Settings.onboardingDone); reopen from the menu bar or Settings → About.

import AppKit
import SwiftUI
import Carbon.HIToolbox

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
            let view = OnboardingView(close: { [weak self] in self?.finish() }, stepModel: step)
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

    /// The hotkey pressed while the tour is open: on the last step that's the "try it" moment, so
    /// close the tour and let the palette open (no Settings window on top of it).
    func hotkeyPressed() -> Bool {
        guard let w = window, w.isVisible, step.value == 6 else { return false }
        Settings.shared.data.onboardingDone = true
        w.close()
        return true
    }

    /// The step on screen (the view writes it), so the hotkey knows it's the last one.
    let step = OnboardingStep()

    private func finish() {
        Settings.shared.data.onboardingDone = true
        window?.close()
        onFinish()
    }
}

final class OnboardingStep: ObservableObject { @Published var value = 0 }

struct OnboardingView: View {
    @ObservedObject var settings = Settings.shared
    @State var step = 0
    let close: () -> Void
    var stepModel: OnboardingStep? = nil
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
            .frame(maxWidth: 900, maxHeight: .infinity)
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
        .onChange(of: step) { _, v in stepModel?.value = v }
    }

    private func title(_ t: String, _ subtitle: String) -> some View {
        VStack(spacing: 8) {
            Text(t).font(.system(size: 30, weight: .bold))
            Text(subtitle).font(.system(size: 15)).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }
        .padding(.bottom, 22)
    }

    private var welcome: some View {
        VStack(spacing: 0) {
            Spacer(minLength: 10)
            Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 120, height: 120).shadow(color: .black.opacity(0.4), radius: 16, y: 6)
                .padding(.bottom, 22)
            Text("BetterPalette").font(.system(size: 36, weight: .bold))
            Text("A fast, private launcher for apps, files, clipboard, snippets, bangs, math, AI and Raycast extensions.")
                .font(.system(size: 16)).foregroundStyle(.secondary).multilineTextAlignment(.center).frame(maxWidth: 560).padding(.top, 8)
            Spacer(minLength: 24)
            HStack(alignment: .top, spacing: 14) {
                HighlightCard(symbol: "bolt.fill", title: "Native and instant", detail: "AppKit window, Rust search core: results as you type.")
                HighlightCard(symbol: "lock.shield.fill", title: "Private by default", detail: "No telemetry, no updater. Clipboard encrypted on disk.")
                HighlightCard(symbol: "puzzlepiece.extension.fill", title: "Raycast extensions", detail: "Built from source and run in a sandbox.")
            }
            Spacer(minLength: 10)
        }
    }

    private var hotkey: some View {
        VStack(spacing: 0) {
            Spacer(minLength: 0)
            title("Pick your hotkey", "The one shortcut you'll press all day.")
            ShortcutKeys(shortcut: settings.data.hotkey, size: 64)
                .padding(.bottom, 28)
            HStack(spacing: 10) {
                ForEach([Shortcut.commandSpace, .controlOptionSpace, .optionSpace], id: \.self) { s in
                    let on = settings.data.hotkey == s
                    Button { settings.data.setHotkey(HotkeyClashes.mainID, .plain(s)) } label: {
                        HStack(spacing: 4) { ForEach(ShortcutKeys.parts(s).map { $0.word.isEmpty ? ($0.symbol.isEmpty ? "Space" : $0.symbol) : $0.symbol }, id: \.self) { KeyCap(text: $0) } }
                            .padding(.horizontal, 10).padding(.vertical, 7)
                            .background(RoundedRectangle(cornerRadius: 10).fill(Color.white.opacity(on ? 0.1 : 0.04)))
                            .overlay(RoundedRectangle(cornerRadius: 10).stroke(on ? Color.white.opacity(0.6) : Color.white.opacity(0.08)))
                    }
                    .buttonStyle(.plain)
                }
                ShortcutRecorder(id: HotkeyClashes.mainID, value: Binding(get: { nil }, set: { if case .plain(let s)? = $0 { settings.data.setHotkey(HotkeyClashes.mainID, .plain(s)) } }),
                                 allowsNone: true, plain: true, allowsModifierHotkeys: false)
                    .padding(.horizontal, 10).padding(.vertical, 7)
                    .background(RoundedRectangle(cornerRadius: 10).fill(Color.white.opacity(0.04)))
                    .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color.white.opacity(0.08)))
            }
            .padding(.bottom, 22)
            Toggle("Launch BetterPalette at login", isOn: Binding(get: { settings.launchAtLogin }, set: { settings.launchAtLogin = $0 })).toggleStyle(.switch)
                .padding(.bottom, 18)
            VStack(spacing: 4) {
                Text(verbatim: "⌘Space is the Raycast-style choice: first turn off Spotlight's shortcut in System Settings → Keyboard.")
                Text(verbatim: "Tip: press your hotkey twice to jump straight to Clipboard History, from any app.")
            }
            .font(.system(size: 13)).foregroundStyle(.secondary).multilineTextAlignment(.center)
            Spacer(minLength: 0)
        }
    }

    private var features: some View {
        VStack(spacing: 0) {
            Spacer(minLength: 0)
            title("Choose your features", "Click to turn them on or off. You can change them later in Settings.")
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 230, maximum: 320), spacing: 14)], spacing: 14) {
                FeatureTile(symbol: "list.clipboard.fill", title: "Clipboard History", detail: "Everything you copy, searchable. Encrypted, skips passwords.", isOn: $settings.data.clipboardHistory)
                FeatureTile(symbol: "exclamationmark.circle.fill", title: "!bangs", detail: "13,000 site searches, offline. Try !yt lofi or !gh wox.", isOn: $settings.data.bangs)
                FeatureTile(symbol: "power", title: "System Commands", detail: "Lock, Sleep, Volume, Media Keys, Restart.", isOn: $settings.data.systemCommands)
                FeatureTile(symbol: "rectangle.split.2x1.fill", title: "Window Commands", detail: "Halves, thirds, quarters, next display.", badge: "Accessibility", isOn: $settings.data.windowCommands)
                FeatureTile(symbol: "text.quote", title: "Snippet Expansion", detail: "Type ;sig anywhere, get your signature.", badge: "Input Monitoring", isOn: $settings.data.snippetExpansion)
                FeatureTile(symbol: "gearshape.2.fill", title: "System Settings", detail: "Jump straight to any Settings pane.", isOn: $settings.data.systemSettings)
            }
            Spacer(minLength: 0)
        }
    }

    private var permissions: some View {
        VStack(spacing: 14) {
            Spacer(minLength: 0)
            title("Permissions", "Only for the features you picked. Grant opens the right pane with a tile to drag in.")
            VStack(spacing: 12) {
                PermissionRow(permission: .accessibility, why: "Paste clipboard items and snippets into the app you were in, search menu items, move windows.")
                if settings.data.snippetExpansion {
                    PermissionRow(permission: .inputMonitoring, why: "Watch typed keywords to expand snippets. Never in password fields.")
                }
            }
            .frame(maxWidth: 560)
            Text("Everything else works without them; pasting falls back to copying.").font(.callout).foregroundStyle(.secondary)
            Spacer(minLength: 0)
        }
    }

    private var ai: some View {
        VStack(spacing: 0) {
            Spacer(minLength: 0)
            DarkIcon(symbol: "sparkles", size: 72, tint: Color(red: 1, green: 0.42, blue: 0.48)).padding(.bottom, 20)
            title("Quick answers with AI", "Optional. Type ai and a space, or press ⇥ after any search.")
            Toggle("Use AI", isOn: Binding(get: { settings.data.aiProvider != .none },
                                           set: { settings.data.aiProvider = $0 ? (AIProvider.appleAvailable ? .apple : .ollama) : .none }))
                .toggleStyle(.switch).controlSize(.large).padding(.bottom, 18).disabled(settings.policy.locksAIProvider)
            if settings.data.aiProvider != .none {
                VStack(alignment: .leading, spacing: 12) {
                    Picker("Provider", selection: $settings.data.aiProvider) {
                        ForEach(AIProvider.allCases.filter { $0 != .none && ($0 != .apple || AIProvider.appleAvailable) && settings.policy.allowsProvider($0) }) { Text($0.label).tag($0) }
                    }
                    Text(providerNote).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                .padding(16)
                .frame(maxWidth: 460)
                .background(RoundedRectangle(cornerRadius: 12).fill(Color.primary.opacity(0.05)))
                .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color.primary.opacity(0.1)))
            }
            Spacer(minLength: 0)
        }
    }

    private var providerNote: String {
        switch settings.data.aiProvider {
        case .apple: "On this Mac: free, private, nothing leaves the machine."
        case .ollama: "Runs models locally with Ollama (ollama.com). Nothing leaves the Mac."
        case .openai: "Add your API key in Settings → AI. Questions go to that provider."
        case .anthropic: "Add your API key in Settings → AI. Questions go to Anthropic."
        case .none: ""
        }
    }

    private var importStep: some View {
        VStack(spacing: 0) {
            Spacer(minLength: 0)
            title("Bring your stuff", "Found on this Mac. Nothing is changed in the other apps.")
            ImportList().frame(maxWidth: 620)
            Spacer(minLength: 0)
        }
    }

    private var done: some View {
        VStack(spacing: 0) {
            Spacer(minLength: 0)
            Text("You're all set").font(.system(size: 30, weight: .bold))
            (Text("Press ") + Text(settings.data.hotkey.label).bold() + Text(" to open BetterPalette, from anywhere."))
                .font(.system(size: 15)).foregroundStyle(.secondary).padding(.top, 8)
            KeyboardPrompt(shortcut: settings.data.hotkey).padding(.vertical, 30)
            HStack(spacing: 10) {
                TipChip(keys: ["cb"], text: "clipboard")
                TipChip(keys: ["!yt lofi"], text: "13k bangs")
                TipChip(keys: ["100 usd"], text: "convert")
                TipChip(keys: ["⌘K"], text: "every action")
                TipChip(keys: ["⇥"], text: "ask AI")
            }
            Spacer(minLength: 0)
        }
    }
}

/// A dark, Raycast-landing-page style icon: graphite tile, hairline edge, white glyph (optional tint).
struct DarkIcon: View {
    let symbol: String
    var size: CGFloat = 42
    var tint: Color = .white
    var dim = false
    var body: some View {
        RoundedRectangle(cornerRadius: size * 0.27, style: .continuous)
            .fill(LinearGradient(colors: [Color(white: 0.2), Color(white: 0.08)], startPoint: .top, endPoint: .bottom))
            .overlay(RoundedRectangle(cornerRadius: size * 0.27, style: .continuous).strokeBorder(Color.white.opacity(0.14), lineWidth: 0.75))
            .overlay(Image(systemName: symbol).font(.system(size: size * 0.44, weight: .semibold)).foregroundStyle(dim ? Color.white.opacity(0.4) : tint))
            .frame(width: size, height: size)
            .shadow(color: .black.opacity(0.35), radius: size * 0.08, y: size * 0.04)
    }
}

private struct HighlightCard: View {
    let symbol: String
    let title: String
    let detail: String
    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            DarkIcon(symbol: symbol, size: 38)
            Text(title).font(.system(size: 14, weight: .semibold))
            Text(detail).font(.system(size: 13)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .padding(16)
        .frame(maxWidth: 240, minHeight: 140, alignment: .topLeading)
        .background(RoundedRectangle(cornerRadius: 14).fill(Color.white.opacity(0.04)))
        .overlay(RoundedRectangle(cornerRadius: 14).stroke(Color.white.opacity(0.08)))
    }
}

/// One keyboard key, drawn like a real key: a symbol top-right and a word bottom-left for modifiers.
struct KeyboardKey: View {
    let symbol: String
    var word: String = ""
    var width: CGFloat = 1
    var size: CGFloat = 48
    var lit = false
    @State private var pulse = false
    var body: some View {
        let shape = RoundedRectangle(cornerRadius: size * 0.16, style: .continuous)
        ZStack {
            shape.fill(LinearGradient(colors: [Color(white: lit ? 0.17 : 0.12), Color(white: lit ? 0.11 : 0.07)], startPoint: .top, endPoint: .bottom))
            shape.strokeBorder(lit ? Color.white.opacity(0.85) : Color.white.opacity(0.1), lineWidth: lit ? 1.2 : 0.75)
            if word.isEmpty {
                Text(symbol).font(.system(size: size * 0.38, weight: .medium)).foregroundStyle(Color.white.opacity(lit ? 0.95 : 0.45))
            } else {
                VStack(alignment: .trailing) {
                    Text(symbol).font(.system(size: size * 0.24, weight: .medium)).frame(maxWidth: .infinity, alignment: .trailing)
                    Spacer()
                    Text(word).font(.system(size: size * 0.2, weight: .medium)).frame(maxWidth: .infinity, alignment: .leading)
                }
                .foregroundStyle(lit ? Color.white.opacity(0.95) : Color.white.opacity(0.4))
                .padding(size * 0.13)
            }
        }
        .frame(width: size * width, height: size)
        .shadow(color: lit ? Color.white.opacity(pulse ? 0.45 : 0.15) : .clear, radius: lit ? (pulse ? 18 : 8) : 0) // a white glow, like a backlit key
        .onAppear { if lit { withAnimation(.easeInOut(duration: 1.1).repeatForever(autoreverses: true)) { pulse = true } } }
    }
}

/// The hotkey as keys: "⌘ command" + a wide "space".
struct ShortcutKeys: View {
    let shortcut: Shortcut
    var size: CGFloat = 48
    var lit = true
    var body: some View {
        HStack(spacing: size * 0.14) {
            ForEach(Array(Self.parts(shortcut).enumerated()), id: \.offset) { _, p in
                KeyboardKey(symbol: p.symbol, word: p.word, width: p.width, size: size, lit: lit)
            }
        }
    }

    static func parts(_ s: Shortcut) -> [(symbol: String, word: String, width: CGFloat)] {
        var out: [(String, String, CGFloat)] = []
        if s.modifiers & UInt32(controlKey) != 0 { out.append(("⌃", "control", 1.5)) }
        if s.modifiers & UInt32(optionKey) != 0 { out.append(("⌥", "option", 1.5)) }
        if s.modifiers & UInt32(shiftKey) != 0 { out.append(("⇧", "shift", 1.5)) }
        if s.modifiers & UInt32(cmdKey) != 0 { out.append(("⌘", "command", 1.7)) }
        let key = KeyNames.name(s.keyCode)
        out.append(key == "Space" ? ("", "", 4.2) : (key, "", key.count > 1 ? 1.6 : 1))
        return out.map { (symbol: $0.0, word: $0.1, width: $0.2) }
    }
}

/// The done screen: a dark keyboard's bottom row with the user's hotkey keys glowing.
private struct KeyboardPrompt: View {
    let shortcut: Shortcut
    var body: some View {
        let mods = shortcut.modifiers
        let isSpace = KeyNames.name(shortcut.keyCode) == "Space"
        let size: CGFloat = 54
        VStack(spacing: size * 0.14) {
            HStack(spacing: size * 0.14) {
                ForEach(["Z", "X", "C", "V", "B", "N", "M", ",", "."], id: \.self) { k in
                    KeyboardKey(symbol: k, size: size, lit: !isSpace && KeyNames.name(shortcut.keyCode) == k)
                }
            }
            HStack(spacing: size * 0.14) {
                KeyboardKey(symbol: "fn", size: size)
                KeyboardKey(symbol: "⌃", word: "control", width: 1.15, size: size, lit: mods & UInt32(controlKey) != 0)
                KeyboardKey(symbol: "⌥", word: "option", width: 1.15, size: size, lit: mods & UInt32(optionKey) != 0)
                KeyboardKey(symbol: "⌘", word: "command", width: 1.4, size: size, lit: mods & UInt32(cmdKey) != 0)
                KeyboardKey(symbol: isSpace ? "" : KeyNames.name(shortcut.keyCode), width: 4.6, size: size, lit: isSpace)
                KeyboardKey(symbol: "⌘", word: "command", width: 1.4, size: size)
                KeyboardKey(symbol: "⌥", word: "option", width: 1.15, size: size)
            }
        }
        .mask(LinearGradient(colors: [.clear, .black, .black, .black], startPoint: .top, endPoint: .bottom))
    }
}

private struct TipChip: View {
    let keys: [String]
    let text: String
    var body: some View {
        HStack(spacing: 6) {
            ForEach(keys, id: \.self) { KeyCap(text: $0) }
            Text(text).font(.system(size: 12)).foregroundStyle(.secondary)
        }
        .padding(.horizontal, 10).padding(.vertical, 7)
        .background(Capsule().fill(Color.white.opacity(0.05)))
        .overlay(Capsule().stroke(Color.white.opacity(0.08)))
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
                    DarkIcon(symbol: symbol, size: 42, dim: !isOn)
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
            .background(RoundedRectangle(cornerRadius: 14).fill(LinearGradient(colors: [Color.white.opacity(isOn ? 0.07 : 0.03), Color.white.opacity(0.015)], startPoint: .top, endPoint: .bottom)))
            .overlay(RoundedRectangle(cornerRadius: 14).stroke(isOn ? Color.white.opacity(0.35) : Color.white.opacity(0.08), lineWidth: isOn ? 1 : 0.5))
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
