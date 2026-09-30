// Launcher spike: native AppKit shell over the Rust core.
// Measures what the architecture study could only estimate: hidden memory,
// hotkey-to-first-frame, and keystroke-to-results latency.

import AppKit
import Carbon.HIToolbox
import QuartzCore

let processStart = CACurrentMediaTime()

enum Kind: Int { case app = 0, setting, bang, url, calc, web }

struct Hit {
    let kind: Kind
    let title: String
    let subtitle: String
    let action: String
}

// MARK: - Core bridge

final class CoreBridge {
    let core = lc_new()!

    func addItem(_ kind: Kind, _ title: String, _ subtitle: String, _ action: String, _ keywords: String = "") {
        lc_add_item(core, UInt8(kind.rawValue), title, subtitle, action, keywords)
    }

    func addBang(triggers: [String], name: String, url: String, rank: UInt32) {
        lc_add_bang(core, triggers.joined(separator: " "), name, url, rank)
    }

    func finishLoading() { lc_finish_loading(core) }
    func recordLaunch(_ action: String) { lc_record_launch(core, action) }

    func query(_ text: String, limit: UInt32 = 40) -> [Hit] {
        guard let raw = lc_query(core, text, limit) else { return [] }
        defer { lc_free_string(raw) }
        let packed = String(cString: raw)
        if packed.isEmpty { return [] }
        return packed.split(separator: "\u{1e}", omittingEmptySubsequences: false).compactMap { record in
            let f = record.split(separator: "\u{1f}", omittingEmptySubsequences: false)
            guard f.count == 4, let k = Int(f[0]), let kind = Kind(rawValue: k) else { return nil }
            return Hit(kind: kind, title: String(f[1]), subtitle: String(f[2]), action: String(f[3]))
        }
    }
}

// MARK: - Providers (platform side)

enum Providers {
    static func apps(into core: CoreBridge) -> Int {
        let fm = FileManager.default
        let roots = ["/Applications", "/Applications/Utilities", "/System/Applications", "/System/Applications/Utilities",
                     "/System/Library/CoreServices/Applications", NSHomeDirectory() + "/Applications"]
        var seen = Set<String>()
        var count = 0
        func add(_ path: String) {
            guard seen.insert(path).inserted else { return }
            let url = URL(fileURLWithPath: path)
            var name = (try? url.resourceValues(forKeys: [.localizedNameKey]).localizedName) ?? url.lastPathComponent
            if name.hasSuffix(".app") { name.removeLast(4) }
            let fileName = url.deletingPathExtension().lastPathComponent
            core.addItem(.app, name, path, path, fileName == name ? "" : fileName)
            count += 1
        }
        for root in roots {
            guard let entries = try? fm.contentsOfDirectory(atPath: root) else { continue }
            for entry in entries {
                let path = root + "/" + entry
                if entry.hasSuffix(".app") {
                    add(path)
                } else if let nested = try? fm.contentsOfDirectory(atPath: path) {
                    // One level of folders (e.g. /Applications/Microsoft Office/…).
                    for inner in nested where inner.hasSuffix(".app") { add(path + "/" + inner) }
                }
            }
        }
        return count
    }

    /// System Settings panes are ExtensionKit extensions on the Settings UI extension point.
    static func settingsPanes(into core: CoreBridge) -> Int {
        let dir = "/System/Library/ExtensionKit/Extensions"
        guard let entries = try? FileManager.default.contentsOfDirectory(atPath: dir) else { return 0 }
        var count = 0
        var names = Set<String>()
        for entry in entries where entry.hasSuffix(".appex") {
            guard let bundle = Bundle(path: dir + "/" + entry), let info = bundle.infoDictionary,
                  let attributes = info["EXAppExtensionAttributes"] as? [String: Any],
                  attributes["EXExtensionPointIdentifier"] as? String == "com.apple.Settings.extension.ui",
                  let id = bundle.bundleIdentifier else { continue }
            let localized = bundle.localizedInfoDictionary
            let name = (localized?["CFBundleDisplayName"] ?? info["CFBundleDisplayName"] ?? localized?["CFBundleName"] ?? info["CFBundleName"]) as? String ?? entry
            guard names.insert(name).inserted else { continue }
            core.addItem(.setting, name, "System Settings", "x-apple.systempreferences:\(id)", "settings")
            count += 1
        }
        return count
    }

    /// ReBang's merged DuckDuckGo + Kagi bang database: {"b": [[triggers, name, category, rank, url], …]}.
    static func bangs(into core: CoreBridge, path: String) -> Int {
        guard let data = FileManager.default.contents(atPath: path),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let rows = json["b"] as? [[Any]] else { return 0 }
        var count = 0
        for row in rows where row.count >= 5 {
            let triggers: [String]
            if let list = row[0] as? [String] { triggers = list } else if let one = row[0] as? String { triggers = [one] } else { continue }
            guard let name = row[1] as? String, let url = row[4] as? String else { continue }
            let rank = (row[3] as? NSNumber)?.uint32Value ?? 0
            core.addBang(triggers: triggers, name: name, url: url, rank: rank)
            count += 1
        }
        return count
    }
}

func defaultBangsPath() -> String? {
    if let env = ProcessInfo.processInfo.environment["LC_BANGS"] { return env }
    let dir = NSHomeDirectory() + "/Coding/bang/public"
    let file = (try? FileManager.default.contentsOfDirectory(atPath: dir))?.first { $0.hasPrefix("bangs.") && $0.hasSuffix(".json") }
    return file.map { dir + "/" + $0 }
}

func physFootprintMB() -> Double {
    var info = task_vm_info_data_t()
    var count = mach_msg_type_number_t(MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<natural_t>.size)
    let result = withUnsafeMutablePointer(to: &info) {
        $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count) }
    }
    return result == KERN_SUCCESS ? Double(info.phys_footprint) / 1_048_576 : -1
}

// MARK: - Panel

/// Draws the visible result rows in one pass: no per-row views, no Auto Layout, one layer.
/// Rebuilding a view-based NSTableView on every keystroke cost 2-3 extra frames.
final class ResultsView: NSView {
    var hits: [Hit] = [] { didSet { top = 0; needsDisplay = true } }
    var selected = 0 { didSet { if selected != oldValue { keepVisible(); needsDisplay = true } } }
    var icon: (Hit) -> NSImage? = { _ in nil }
    var onActivate: () -> Void = {}
    private var top = 0
    let rowHeight: CGFloat = 44

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    private var visibleRows: Int { max(1, Int(bounds.height / rowHeight)) }

    private func keepVisible() {
        if selected < top { top = selected } else if selected >= top + visibleRows { top = selected - visibleRows + 1 }
    }

    private static let titleAttributes: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 14, weight: .medium), .foregroundColor: NSColor.labelColor]
    private static let subtitleAttributes: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.secondaryLabelColor]
    private static let selectedTitle: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 14, weight: .medium), .foregroundColor: NSColor.white]
    private static let selectedSubtitle: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.white.withAlphaComponent(0.8)]

    override func draw(_ dirtyRect: NSRect) {
        let end = min(hits.count, top + visibleRows + 1)
        guard top < end else { return }
        for index in top..<end {
            let y = CGFloat(index - top) * rowHeight
            let row = NSRect(x: 0, y: y, width: bounds.width, height: rowHeight)
            guard row.intersects(dirtyRect) else { continue }
            let isSelected = index == selected
            if isSelected {
                NSColor.controlAccentColor.withAlphaComponent(0.85).setFill()
                NSBezierPath(roundedRect: row.insetBy(dx: 2, dy: 1), xRadius: 7, yRadius: 7).fill()
            }
            let hit = hits[index]
            icon(hit)?.draw(in: NSRect(x: 12, y: y + 8, width: 28, height: 28), from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
            let textWidth = bounds.width - 62
            (hit.title as NSString).draw(with: NSRect(x: 50, y: y + 6, width: textWidth, height: 18), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                         attributes: isSelected ? Self.selectedTitle : Self.titleAttributes)
            (hit.subtitle as NSString).draw(with: NSRect(x: 50, y: y + 24, width: textWidth, height: 15), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                            attributes: isSelected ? Self.selectedSubtitle : Self.subtitleAttributes)
        }
    }

    override func mouseDown(with event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        let index = top + Int(point.y / rowHeight)
        guard hits.indices.contains(index) else { return }
        selected = index
        if event.clickCount >= 2 { onActivate() }
    }

    override func scrollWheel(with event: NSEvent) {
        let step = event.scrollingDeltaY > 0 ? -1 : (event.scrollingDeltaY < 0 ? 1 : 0)
        let newTop = min(max(0, top + step), max(0, hits.count - visibleRows))
        if newTop != top { top = newTop; needsDisplay = true }
    }
}

final class LauncherPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
    var onInput: ((NSEvent) -> Void)?

    override func sendEvent(_ event: NSEvent) {
        super.sendEvent(event)
        if event.type == .keyDown || event.type == .leftMouseDown { onInput?(event) }
    }
}

/// Input latency: from the event's own timestamp to the first display-link frame after it was handled.
final class InputLatency: NSObject {
    private var pending: [(kind: String, at: TimeInterval)] = []
    private var link: CADisplayLink?
    private(set) var samples: [String: [Double]] = [:]
    private let log: FileHandle? = {
        let path = NSHomeDirectory() + "/Library/Logs/LauncherSpike.log"
        if !FileManager.default.fileExists(atPath: path) { FileManager.default.createFile(atPath: path, contents: nil) }
        let handle = FileHandle(forWritingAtPath: path)
        handle?.seekToEndOfFile()
        return handle
    }()

    func record(_ event: NSEvent, in view: NSView) {
        pending.append((event.type == .keyDown ? "key" : "click", event.timestamp))
        guard link == nil else { return }
        let l = view.displayLink(target: self, selector: #selector(tick(_:)))
        l.add(to: .main, forMode: .common)
        link = l
    }

    @objc private func tick(_ l: CADisplayLink) {
        l.invalidate()
        link = nil
        let now = ProcessInfo.processInfo.systemUptime
        for p in pending {
            let ms = (now - p.at) * 1000
            samples[p.kind, default: []].append(ms)
            log?.write(String(format: "%@ %@→frame %.1f ms\n", ISO8601DateFormatter().string(from: Date()), p.kind, ms).data(using: .utf8)!)
        }
        pending.removeAll()
    }

    func reset() { samples = [:] }
}

final class Launcher: NSObject, NSTextFieldDelegate, NSWindowDelegate {
    let core = CoreBridge()
    var panel: LauncherPanel!
    let field = NSTextField()
    let results = ResultsView()
    var hits: [Hit] = []
    var iconCache: [String: NSImage] = [:]
    var loaded: [String: Int] = [:]

    // First-frame measurement.
    var showStartedAt: CFTimeInterval = 0
    var hotkeyEventAt: CFTimeInterval = 0
    var firstFrameHandler: ((CFTimeInterval) -> Void)?
    var displayLink: CADisplayLink?
    let latency = InputLatency()
    var activity: NSObjectProtocol?
    let preventAppNap = ProcessInfo.processInfo.environment["LC_ALLOW_APP_NAP"] != "1"

    func load() {
        loaded["apps"] = Providers.apps(into: core)
        loaded["settings"] = Providers.settingsPanes(into: core)
        if let path = defaultBangsPath() { loaded["bangs"] = Providers.bangs(into: core, path: path) }
        core.finishLoading()
    }

    func buildPanel() {
        let width: CGFloat = 680, height: CGFloat = 420
        panel = LauncherPanel(contentRect: NSRect(x: 0, y: 0, width: width, height: height),
                              styleMask: [.nonactivatingPanel, .borderless, .fullSizeContentView], backing: .buffered, defer: false)
        panel.level = .floating
        panel.isFloatingPanel = true
        panel.hidesOnDeactivate = false
        panel.becomesKeyOnlyIfNeeded = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient, .ignoresCycle]
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.isMovable = false
        panel.animationBehavior = .none
        panel.delegate = self
        panel.onInput = { [unowned self] event in self.latency.record(event, in: self.panel.contentView!) }

        let blur = NSVisualEffectView(frame: NSRect(x: 0, y: 0, width: width, height: height))
        blur.material = .popover
        if ProcessInfo.processInfo.environment["LC_VARIANT"] == "noblur" { blur.state = .inactive; blur.material = .windowBackground }
        blur.blendingMode = .behindWindow
        blur.state = .active
        blur.wantsLayer = true
        blur.layer?.cornerRadius = 14
        blur.layer?.masksToBounds = true
        panel.contentView = blur

        field.isBordered = false
        field.drawsBackground = false
        field.focusRingType = .none
        field.font = .systemFont(ofSize: 22, weight: .regular)
        field.placeholderString = "Search apps, settings, !bangs, math, URLs…"
        field.delegate = self
        field.cell?.usesSingleLineMode = true
        field.cell?.isScrollable = true
        field.translatesAutoresizingMaskIntoConstraints = false

        let separator = NSBox()
        separator.boxType = .separator
        separator.translatesAutoresizingMaskIntoConstraints = false

        results.translatesAutoresizingMaskIntoConstraints = false
        results.icon = { [unowned self] hit in self.icon(for: hit) }
        results.onActivate = { [unowned self] in self.activateSelected() }

        for view in [field, separator, results] { blur.addSubview(view) }
        NSLayoutConstraint.activate([
            field.topAnchor.constraint(equalTo: blur.topAnchor, constant: 16),
            field.leadingAnchor.constraint(equalTo: blur.leadingAnchor, constant: 18),
            field.trailingAnchor.constraint(equalTo: blur.trailingAnchor, constant: -18),
            separator.topAnchor.constraint(equalTo: field.bottomAnchor, constant: 12),
            separator.leadingAnchor.constraint(equalTo: blur.leadingAnchor),
            separator.trailingAnchor.constraint(equalTo: blur.trailingAnchor),
            results.topAnchor.constraint(equalTo: separator.bottomAnchor, constant: 6),
            results.leadingAnchor.constraint(equalTo: blur.leadingAnchor, constant: 6),
            results.trailingAnchor.constraint(equalTo: blur.trailingAnchor, constant: -6),
            results.bottomAnchor.constraint(equalTo: blur.bottomAnchor, constant: -6),
        ])
        // Lay out once while hidden so the first show only has to composite.
        panel.contentView?.layoutSubtreeIfNeeded()
    }

    // MARK: Show / hide

    func toggle(eventTime: CFTimeInterval = 0) {
        if panel.isVisible { hide() } else { show(eventTime: eventTime) }
    }

    func show(eventTime: CFTimeInterval = 0, onFirstFrame: ((CFTimeInterval) -> Void)? = nil) {
        showStartedAt = CACurrentMediaTime()
        hotkeyEventAt = eventTime
        firstFrameHandler = onFirstFrame
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main!
        let frame = screen.visibleFrame
        panel.setFrameOrigin(NSPoint(x: frame.midX - panel.frame.width / 2, y: frame.minY + frame.height * 0.62))
        // A hidden accessory app gets App Nap (throttled timers, lower priority), which makes the
        // first seconds of typing laggy. Opt out while the panel is on screen.
        if preventAppNap, activity == nil {
            activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .latencyCritical], reason: "launcher visible")
        }
        panel.makeKeyAndOrderFront(nil)
        panel.makeFirstResponder(field)
        field.currentEditor()?.selectAll(nil)
        let link = panel.contentView!.displayLink(target: self, selector: #selector(frameTick(_:)))
        link.add(to: .main, forMode: .common)
        displayLink = link
    }

    @objc func frameTick(_ link: CADisplayLink) {
        link.invalidate()
        displayLink = nil
        let now = CACurrentMediaTime()
        let showToFrame = (now - showStartedAt) * 1000
        if hotkeyEventAt > 0 {
            FileHandle.standardError.write(String(format: "hotkey→frame %.1f ms (show→frame %.1f ms)\n", (now - hotkeyEventAt) * 1000, showToFrame).data(using: .utf8)!)
        }
        firstFrameHandler?(showToFrame)
        firstFrameHandler = nil
    }

    func hide() {
        panel.orderOut(nil)
        if let a = activity { ProcessInfo.processInfo.endActivity(a); activity = nil }
    }

    func windowDidResignKey(_ notification: Notification) {
        if !benchmarking { hide() }
    }

    // MARK: Query

    let variant = ProcessInfo.processInfo.environment["LC_VARIANT"] ?? "baseline"
    var queryScheduled = false

    func controlTextDidChange(_ obj: Notification) {
        switch variant {
        case "noresults": return
        case "deferred":
            // Let the typed character reach the screen first; coalesce result updates to one per turn.
            guard !queryScheduled else { return }
            queryScheduled = true
            DispatchQueue.main.async { self.queryScheduled = false; self.runQuery() }
        default: runQuery()
        }
    }

    func runQuery() {
        hits = core.query(field.stringValue)
        results.hits = hits
        results.selected = 0
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        switch selector {
        case #selector(NSResponder.moveDown(_:)): move(1); return true
        case #selector(NSResponder.moveUp(_:)): move(-1); return true
        case #selector(NSResponder.insertNewline(_:)): activateSelected(); return true
        case #selector(NSResponder.cancelOperation(_:)): hide(); return true
        default: return false
        }
    }

    func move(_ delta: Int) {
        guard !hits.isEmpty else { return }
        results.selected = min(max(0, results.selected + delta), hits.count - 1)
    }

    @objc func activateSelected() {
        let row = results.selected
        guard hits.indices.contains(row) else { return }
        let hit = hits[row]
        if hit.action.hasPrefix("bang:") {
            field.stringValue = "!" + hit.action.dropFirst(5) + " "
            field.currentEditor()?.moveToEndOfDocument(nil)
            runQuery()
            return
        }
        core.recordLaunch(hit.action)
        if hit.action.hasPrefix("copy:") {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(String(hit.action.dropFirst(5)), forType: .string)
        } else if hit.kind == .app {
            NSWorkspace.shared.openApplication(at: URL(fileURLWithPath: hit.action), configuration: .init())
        } else if let url = URL(string: hit.action) {
            NSWorkspace.shared.open(url)
        }
        hide()
    }

    // MARK: Icons

    func icon(for hit: Hit) -> NSImage? {
        let key: String
        switch hit.kind {
        case .app: key = hit.action
        case .setting: key = "/System/Applications/System Settings.app"
        default: key = "symbol:\(hit.kind)"
        }
        if let cached = iconCache[key] { return cached }
        let image: NSImage?
        switch hit.kind {
        case .app, .setting: image = thumbnail(NSWorkspace.shared.icon(forFile: key), points: 28)
        case .bang: image = NSImage(systemSymbolName: "exclamationmark.circle", accessibilityDescription: nil)
        case .url: image = NSImage(systemSymbolName: "globe", accessibilityDescription: nil)
        case .calc: image = NSImage(systemSymbolName: "equal.circle", accessibilityDescription: nil)
        case .web: image = NSImage(systemSymbolName: "magnifyingglass", accessibilityDescription: nil)
        }
        iconCache[key] = image
        return image
    }

    // MARK: Benchmark

    var benchmarking = false

    func benchmark(output: String) {
        benchmarking = true
        let words = ["safari", "system settings", "bluetooth", "visual studio code", "terminal", "keyboard", "display",
                     "notes", "wifi", "screenshot", "!yt lofi", "!gh wox", "2*(3+4)^2", "github.com", "calendar", "slack"]
        var coreMs: [Double] = [], uiMs: [Double] = []
        show()
        for _ in 0..<5 {
            for word in words {
                for end in 1...word.count { autoreleasepool {
                    let text = String(word.prefix(end))
                    let t0 = CACurrentMediaTime()
                    hits = core.query(text)
                    let t1 = CACurrentMediaTime()
                    field.stringValue = text
                    results.hits = hits
                    results.selected = 0
                    panel.contentView?.layoutSubtreeIfNeeded()
                    panel.displayIfNeeded()
                    let t2 = CACurrentMediaTime()
                    coreMs.append((t1 - t0) * 1000)
                    uiMs.append((t2 - t0) * 1000)
                } }
            }
        }
        hide()
        let footprintAfterQueries = physFootprintMB()
        let samples: [(String, String)] = ["saf", "sett", "blue", "vsc", "term", "!yt lofi", "yt! lofi", "!g", "google.com", "2*(3+4)^2", "wifi", "disp"].map { q in
            (q, core.query(q, limit: 3).map { $0.title }.joined(separator: " | "))
        }

        var showMs: [Double] = []
        func cycle(_ remaining: Int) {
            guard remaining > 0 else { finish(); return }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.12) {
                self.show { ms in
                    showMs.append(ms)
                    self.hide()
                    cycle(remaining - 1)
                }
            }
        }
        var footprintAfterShows = 0.0
        func finish() {
            footprintAfterShows = physFootprintMB()
            DispatchQueue.main.asyncAfter(deadline: .now() + 2.0) {
                let report: [String: Any] = [
                    "items": self.loaded,
                    "startup_ms": round(self.readyAt * 10) / 10,
                    "query_core_ms": stats(coreMs), "query_core_plus_ui_ms": stats(uiMs),
                    "show_to_first_frame_ms": stats(showMs),
                    "phys_footprint_mb_hidden_after_bench": round(physFootprintMB() * 10) / 10,
                    "phys_footprint_mb_ready": round(self.footprintAtReady * 10) / 10,
                    "phys_footprint_mb_after_queries": round(footprintAfterQueries * 10) / 10,
                    "phys_footprint_mb_after_show_cycles": round(footprintAfterShows * 10) / 10,
                    "samples": Dictionary(uniqueKeysWithValues: samples),
                ]
                let data = try! JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys])
                FileManager.default.createFile(atPath: output, contents: data)
                self.benchmarking = false
                if ProcessInfo.processInfo.environment["LC_BENCH_EXIT"] == "1" { NSApp.terminate(nil) }
            }
        }
        cycle(30)
    }

    var readyAt: Double = 0
    var footprintAtReady: Double = 0
}

/// App icons carry reps up to 1024 px; keep one small bitmap per icon instead.
func thumbnail(_ image: NSImage, points: CGFloat) -> NSImage {
    let scale = NSScreen.main?.backingScaleFactor ?? 2
    let pixels = Int(points * scale)
    guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels, bitsPerSample: 8, samplesPerPixel: 4,
                                     hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return image }
    rep.size = NSSize(width: points, height: points)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    image.draw(in: NSRect(x: 0, y: 0, width: points, height: points))
    NSGraphicsContext.restoreGraphicsState()
    let small = NSImage(size: rep.size)
    small.addRepresentation(rep)
    return small
}

func stats(_ values: [Double]) -> [String: Double] {
    let sorted = values.sorted()
    func pct(_ p: Double) -> Double { sorted.isEmpty ? 0 : round(sorted[min(sorted.count - 1, Int(Double(sorted.count) * p))] * 100) / 100 }
    return ["n": Double(sorted.count), "p50": pct(0.5), "p95": pct(0.95), "max": pct(1.0)]
}

// MARK: - Hotkey (Carbon RegisterEventHotKey: no Accessibility permission needed)

var hotkeyTarget: Launcher?

func registerHotkey(keyCode: UInt32, modifiers: UInt32) -> Bool {
    var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
    InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
        let time = GetEventTime(event)
        hotkeyTarget?.toggle(eventTime: time)
        return noErr
    }, 1, &spec, nil, nil)
    var ref: EventHotKeyRef?
    let id = EventHotKeyID(signature: OSType(0x4C43_5350), id: 1) // "LCSP"
    return RegisterEventHotKey(keyCode, modifiers, id, GetApplicationEventTarget(), 0, &ref) == noErr
}

// MARK: - Main

let app = NSApplication.shared
app.setActivationPolicy(.accessory)
let launcher = Launcher()
hotkeyTarget = launcher
launcher.load()
launcher.buildPanel()
launcher.readyAt = (CACurrentMediaTime() - processStart) * 1000
launcher.footprintAtReady = physFootprintMB()
// ⌃⌥Space: free on this Mac (⌘Space is Wox, ⌥Space dictation, ⌃⌘Space emoji).
let hotkeyOK = registerHotkey(keyCode: UInt32(kVK_Space), modifiers: UInt32(controlKey | optionKey))
FileHandle.standardError.write("ready in \(String(format: "%.1f", launcher.readyAt)) ms; items \(launcher.loaded); hotkey ⌃⌥Space \(hotkeyOK ? "ok" : "FAILED")\n".data(using: .utf8)!)

extension Launcher {
    /// Clicks a result row through the real event path, only if the point is inside our panel.
    func postClick(row: Int) {
        guard hits.count > row, panel.isKeyWindow else { return }
        let local = NSPoint(x: results.bounds.midX, y: CGFloat(row) * results.rowHeight + results.rowHeight / 2)
        let inWindow = results.convert(local, to: nil)
        let onScreen = panel.convertPoint(toScreen: inWindow)
        guard panel.frame.contains(onScreen), let screenHeight = NSScreen.screens.first?.frame.height else { return }
        let cgPoint = CGPoint(x: onScreen.x, y: screenHeight - onScreen.y) // CG uses a top-left origin
        for type in [CGEventType.leftMouseDown, .leftMouseUp] {
            CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: cgPoint, mouseButton: .left)?.post(tap: .cghidEventTap)
        }
    }

    func typingTest(output: String, idle: Double) {
        benchmarking = true
        FileHandle.standardError.write("AXIsProcessTrusted=\(AXIsProcessTrusted()) CGPreflightPostEventAccess=\(CGPreflightPostEventAccess())\n".data(using: .utf8)!)
        DispatchQueue.main.asyncAfter(deadline: .now() + idle) {
            self.latency.reset()
            self.show()
            let text = Array("system settings bluetooth")
            var i = 0
            Timer.scheduledTimer(withTimeInterval: 0.09, repeats: true) { timer in
                guard i < text.count else {
                    timer.invalidate()
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
                        let key = self.latency.samples["key"] ?? []
                        let clicks = self.latency.samples["click"] ?? []
                        let report: [String: Any] = ["click_to_frame_ms": stats(clicks), "variant": self.variant, "idle_before_s": idle, "app_nap_prevented": self.preventAppNap, "key_to_frame_ms": stats(key), "samples_ms": key.map { round($0 * 10) / 10 }]
                        let data = try! JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys])
                        FileManager.default.createFile(atPath: output, contents: data)
                        NSApp.terminate(nil)
                    }
                    return
                }
                let c = String(text[i]); i += 1
                if ProcessInfo.processInfo.environment["LC_CGEVENT"] == "2" {
                    // Real input path (WindowServer -> app), posted system-wide. Only while our panel
                    // has keyboard focus, so nothing can land in another app.
                    guard self.panel.isKeyWindow else {
                        let front = NSWorkspace.shared.frontmostApplication?.localizedName ?? "?"
                        FileHandle.standardError.write("panel not key (isKey=\(self.panel.isKeyWindow) appKey=\(NSApp.keyWindow === self.panel) active=\(NSApp.isActive) frontmost=\(front)); aborting\n".data(using: .utf8)!)
                        timer.invalidate(); NSApp.terminate(nil); return
                    }
                    var u = Array(c.utf16)
                    for down in [true, false] {
                        guard let e = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: down) else { continue }
                        e.keyboardSetUnicodeString(stringLength: u.count, unicodeString: &u)
                        e.post(tap: .cghidEventTap)
                    }
                    if i % 6 == 0 { self.postClick(row: i % 3) }
                    return
                }
                if ProcessInfo.processInfo.environment["LC_CGEVENT"] == "1", let e = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: true) {
                    var u = Array(c.utf16)
                    e.keyboardSetUnicodeString(stringLength: u.count, unicodeString: &u)
                    e.postToPid(getpid())
                    return
                }
                let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                             windowNumber: self.panel.windowNumber, context: nil, characters: c, charactersIgnoringModifiers: c, isARepeat: false, keyCode: 0)!
                NSApp.postEvent(event, atStart: false)
            }
        }
    }
}

// External show/hide for benchmarks: lcnotify dev.kobetools.launcherspike.show|hide
DistributedNotificationCenter.default().addObserver(forName: .init("dev.kobetools.launcherspike.show"), object: nil, queue: .main) { _ in
    if !launcher.panel.isVisible { launcher.show() }
}
DistributedNotificationCenter.default().addObserver(forName: .init("dev.kobetools.launcherspike.hide"), object: nil, queue: .main) { _ in
    launcher.hide()
}

let args = CommandLine.arguments
if let index = args.firstIndex(of: "--typing-test"), index + 1 < args.count {
    let idle = Double(ProcessInfo.processInfo.environment["LC_IDLE"] ?? "40") ?? 40
    launcher.typingTest(output: args[index + 1], idle: idle)
}
if let index = args.firstIndex(of: "--bench"), index + 1 < args.count {
    let output = args[index + 1]
    DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { launcher.benchmark(output: output) }
}
app.run()
