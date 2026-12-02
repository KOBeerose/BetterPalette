// Switch Windows (ROADMAP 5.2): every window of every running app, through the Accessibility API.
// Raycast's "Switch Windows" (manual: Navigation). Search by window title or app name; ↵ raises the
// window (unminimising it, unhiding its app); ⌘K closes, minimises, fills the screen, quits or hides.
//
// - Enumeration runs on a serial queue, one concurrent AX conversation per app with a 0.3 s messaging
//   timeout, so a busy app costs at most that and never blocks the palette. Measured on a 12-app
//   session: ~100 ms the first time (AX connects to each app), ~5 ms after that.
// - The last list is kept and shown at once on the next open while a fresh one loads.
// - What AX can see: windows on the current Spaces, minimised ones, and those of hidden apps. Windows
//   on other Spaces are listed when the app reports them (many don't; CGWindowList's off-screen
//   entries are mostly invisible helper windows and carry no titles without Screen Recording).
// - Test runs use FakeWorld (BP_TEST_REAL_WINDOWS=1 for the real one): nothing on screen changes.
// AX helpers (attribute, settable, windowID) are ExtensionWindows.RealWorld's.

import AppKit
import ApplicationServices

enum SwitchWindows {
    struct Window: Equatable {
        let id: String
        let pid: pid_t
        let app: String
        let appPath: String
        var title: String
        var minimized = false
        /// Its app is hidden (⌘H).
        var hidden = false
        /// On screen now: not minimised, not hidden, not on another Space.
        var onScreen = true
        var fullscreen = false
        /// Front-to-back position among on-screen windows (CGWindowList order).
        var order = Int.max

        var displayTitle: String { title.isEmpty ? app : title }
        var status: String { minimized ? "Minimised" : hidden ? "Hidden" : !onScreen ? "Other Space" : fullscreen ? "Full Screen" : "" }
        /// 0 current Space, 1 minimised or hidden, 2 other Spaces.
        var group: Int { onScreen ? 0 : (minimized || hidden) ? 1 : 2 }
        static let groupNames = ["Current Space", "Minimised and Hidden", "Other Spaces"]
    }

    enum Action { case focus, close, minimize, unminimize, fullscreen, quit, hide }

    // MARK: Pure: order and search

    /// Current Space first, front to back; then minimised and hidden ones; then other Spaces (each by app, then title).
    static func sorted(_ list: [Window]) -> [Window] {
        list.sorted { a, b in
            if a.group != b.group { return a.group < b.group }
            if a.order != b.order { return a.order < b.order }
            let byApp = a.app.localizedCaseInsensitiveCompare(b.app)
            return byApp != .orderedSame ? byApp == .orderedAscending : a.title.localizedCaseInsensitiveCompare(b.title) == .orderedAscending
        }
    }

    /// Every word must be in the title or the app name. Groups stay in order (current Space first); inside
    /// one, matches at a word start rank above ones inside a word, then the front-to-back order.
    static func search(_ list: [Window], _ query: String) -> [Window] {
        let words = query.lowercased().split(whereSeparator: \.isWhitespace).map(String.init)
        guard !words.isEmpty else { return list }
        func score(_ w: Window) -> Int? {
            let text = (w.title + " " + w.app).lowercased()
            var total = 0
            for word in words {
                guard let r = text.range(of: word) else { return nil }
                let atStart = r.lowerBound == text.startIndex || !text[text.index(before: r.lowerBound)].isLetter
                total += atStart ? 0 : 1
            }
            if w.app.lowercased().hasPrefix(words[0]) || w.title.lowercased().hasPrefix(words[0]) { total -= 1 }
            return total
        }
        let scored: [(index: Int, score: Int, window: Window)] = list.enumerated().compactMap { i, w in score(w).map { (i, $0, w) } }
        return scored.sorted { a, b in
            if a.window.group != b.window.group { return a.window.group < b.window.group }
            return a.score != b.score ? a.score < b.score : a.index < b.index
        }.map(\.window)
    }

    // MARK: State (main thread)

    /// The last enumeration, sorted.
    private(set) static var cached: [Window] = []
    private(set) static var loading = false
    private(set) static var loadedOnce = false
    /// Apps that didn't answer within the AX timeout on the last pass.
    private(set) static var unresponsive: [String] = []
    /// No Accessibility permission, as of the last reload (never prompts; the palette offers the settings pane).
    private(set) static var denied = false

    static func window(for action: String) -> Window? {
        guard action.hasPrefix("winid:") else { return nil }
        let id = action.dropFirst(6)
        return cached.first { $0.id == id }
    }

    /// AX calls can block on a busy app: never on the main queue (test runs answer synchronously).
    private static let queue = DispatchQueue(label: "bp.switch-windows", qos: .userInitiated)
    private static func run(_ work: @escaping () -> Void) { if world is RealWorld { queue.async(execute: work) } else { work() } }

    /// Enumerates again; `done` runs on the main queue when the list changed (or loaded the first time).
    static func reload(after delay: Double = 0, _ done: @escaping () -> Void) {
        denied = world is RealWorld && !AXIsProcessTrusted()
        guard !denied else { done(); return }
        loading = true
        let start = { run {
            let list = sorted(world.windows())
            let slow = world.unresponsive
            let finish = {
                loading = false
                let changed = list != cached || !loadedOnce
                cached = list
                unresponsive = slow
                loadedOnce = true
                if changed { done() }
            }
            if world is RealWorld { DispatchQueue.main.async(execute: finish) } else { finish() }
        } }
        if delay > 0, world is RealWorld { DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: start) } else { start() }
    }

    /// Runs `action` on `w` off the main thread; `done(message)` on the main queue (nil when it worked).
    static func perform(_ action: Action, _ w: Window, done: @escaping (String?) -> Void) {
        run {
            var message: String?
            do { try world.perform(action, w) } catch { message = error.localizedDescription }
            if world is RealWorld { DispatchQueue.main.async { done(message) } } else { done(message) }
        }
    }

    // MARK: Rows

    static func rows(_ list: [Window]) -> [Row] {
        var last: Int?
        let sectioned = Set(list.map(\.group)).count > 1
        return list.map { w in
            var r = Row(title: w.displayTitle, subtitle: w.title.isEmpty ? "" : w.app, accessory: w.status, lazyIcon: { Icons.file(w.appPath) })
            if sectioned, w.group != last { r.section = Window.groupNames[w.group]; last = w.group }
            return r
        }
    }

    // MARK: Worlds

    class World {
        func windows() -> [Window] { [] }
        func perform(_ action: Action, _ w: Window) throws {}
        var unresponsive: [String] { [] }
    }

    static let world: World = Settings.isTestRun && ProcessInfo.processInfo.environment["BP_TEST_REAL_WINDOWS"] == nil ? FakeWorld() : RealWorld()
    static var fake: FakeWorld? { world as? FakeWorld }

    /// Test runs: forty windows in five apps, one minimised, one hidden, one on another Space.
    final class FakeWorld: World {
        var all: [Window] = {
            var list = [
                Window(id: "201", pid: 11, app: "Safari", appPath: "/Applications/Safari.app", title: "BetterPalette — Pull Request #42", order: 0),
                Window(id: "202", pid: 12, app: "Terminal", appPath: "/System/Applications/Utilities/Terminal.app", title: "~/Projects/BetterPalette — zsh", order: 1),
                Window(id: "203", pid: 11, app: "Safari", appPath: "/Applications/Safari.app", title: "Raycast Manual — Window Management", order: 2),
                Window(id: "204", pid: 13, app: "Notes", appPath: "/System/Applications/Notes.app", title: "Groceries", minimized: true, onScreen: false),
                Window(id: "205", pid: 14, app: "Calendar", appPath: "/System/Applications/Calendar.app", title: "Calendar — October", onScreen: false, fullscreen: true),
                Window(id: "206", pid: 15, app: "Finder", appPath: "/System/Library/CoreServices/Finder.app", title: "Downloads", hidden: true, onScreen: false),
            ]
            for i in 1...34 {
                list.append(Window(id: "\(300 + i)", pid: 16, app: "Preview", appPath: "/System/Applications/Preview.app", title: "scan-\(i).pdf", order: 2 + i))
            }
            return list
        }()
        /// What the palette asked for, in order ("focus 204 unminimised").
        var log: [String] = []

        override func windows() -> [Window] { all }

        override func perform(_ action: Action, _ w: Window) throws {
            guard let i = all.firstIndex(where: { $0.id == w.id }) else { throw ExtensionWindows.error("The window is gone") }
            switch action {
            case .focus:
                log.append("focus \(w.id)" + (all[i].minimized ? " unminimised" : "") + (all[i].hidden ? " unhidden" : ""))
                all[i].minimized = false
                for j in all.indices where all[j].pid == w.pid { all[j].hidden = false }
                all[i].onScreen = true
                all[i].order = -1
            case .close: log.append("close \(w.id)"); all.remove(at: i)
            case .minimize: log.append("minimise \(w.id)"); all[i].minimized = true; all[i].onScreen = false
            case .unminimize: log.append("unminimise \(w.id)"); all[i].minimized = false; all[i].onScreen = true
            case .fullscreen: log.append("fullscreen \(w.id)"); all[i].fullscreen.toggle()
            case .quit: log.append("quit \(w.app)"); all.removeAll { $0.pid == w.pid }
            case .hide: log.append("hide \(w.app)"); for j in all.indices where all[j].pid == w.pid { all[j].hidden = true; all[j].onScreen = false }
            }
        }
    }

    final class RealWorld: World {
        private typealias AX = ExtensionWindows.RealWorld
        /// The AX element behind each listed window (touched on the serial queue only).
        private var elements: [String: AXUIElement] = [:]
        private var slow: [String] = []
        override var unresponsive: [String] { slow }

        override func windows() -> [Window] {
            let me = ProcessInfo.processInfo.processIdentifier
            let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
            var order: [CGWindowID: Int] = [:]
            for w in info where (w[kCGWindowLayer as String] as? Int) == 0 {
                if let id = w[kCGWindowNumber as String] as? CGWindowID { order[id] = order.count }
            }
            let apps = NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular && $0.processIdentifier != me }
            var found = [[(Window, AXUIElement)]](repeating: [], count: apps.count)
            var timedOut = [Bool](repeating: false, count: apps.count)
            found.withUnsafeMutableBufferPointer { out in
                timedOut.withUnsafeMutableBufferPointer { late in
                    DispatchQueue.concurrentPerform(iterations: apps.count) { i in (out[i], late[i]) = Self.windows(of: apps[i], order: order) }
                }
            }
            elements = [:]
            for (w, e) in found.joined() { elements[w.id] = e }
            slow = zip(apps, timedOut).filter(\.1).compactMap { $0.0.localizedName }
            return found.joined().map(\.0)
        }

        private static func windows(of app: NSRunningApplication, order: [CGWindowID: Int]) -> ([(Window, AXUIElement)], Bool) {
            let axApp = AXUIElementCreateApplication(app.processIdentifier)
            AXUIElementSetMessagingTimeout(axApp, 0.3)
            var value: CFTypeRef?
            let status = AXUIElementCopyAttributeValue(axApp, kAXWindowsAttribute as CFString, &value)
            guard status == .success, let list = value as? [AXUIElement] else { return ([], status == .cannotComplete) }
            let name = app.localizedName ?? app.bundleURL?.deletingPathExtension().lastPathComponent ?? "App"
            let path = app.bundleURL?.path ?? ""
            let keys = [kAXSubroleAttribute, kAXTitleAttribute, kAXMinimizedAttribute, "AXFullScreen"] as CFArray
            var out: [(Window, AXUIElement)] = []
            for e in list {
                AXUIElementSetMessagingTimeout(e, 0.3)
                guard let id = AX.windowID(e) else { continue }
                // One round trip for the four attributes (missing ones come back as AXValue errors).
                var values: CFArray?
                guard AXUIElementCopyMultipleAttributeValues(e, keys, AXCopyMultipleAttributeOptions(rawValue: 0), &values) == .success,
                      let v = values as? [Any], v.count == 4 else { continue }
                let subrole = v[0] as? String
                guard subrole == kAXStandardWindowSubrole || subrole == kAXDialogSubrole else { continue }
                var w = Window(id: String(id), pid: app.processIdentifier, app: name, appPath: path, title: v[1] as? String ?? "")
                w.minimized = v[2] as? Bool ?? false
                w.fullscreen = v[3] as? Bool ?? false
                w.hidden = app.isHidden
                w.order = order[id] ?? Int.max
                w.onScreen = order[id] != nil
                out.append((w, e))
            }
            return (out, false)
        }

        override func perform(_ action: Action, _ w: Window) throws {
            guard let e = elements[w.id] else { throw ExtensionWindows.error("That window is gone") }
            let app = NSRunningApplication(processIdentifier: w.pid)
            func set(_ name: String, _ on: Bool) -> AXError { AXUIElementSetAttributeValue(e, name as CFString, on ? kCFBooleanTrue : kCFBooleanFalse) }
            func press(_ button: String) -> Bool {
                guard let b = AX.attribute(e, button) else { return false }
                return AXUIElementPerformAction(b as! AXUIElement, kAXPressAction as CFString) == .success
            }
            switch action {
            case .focus, .fullscreen:
                if app?.isHidden == true { DispatchQueue.main.sync { _ = app?.unhide() } }
                if AX.attribute(e, kAXMinimizedAttribute) as? Bool == true { _ = set(kAXMinimizedAttribute, false) }
                _ = set(kAXMainAttribute, true)
                AXUIElementPerformAction(e, kAXRaiseAction as CFString)
                // Frontmost through AX works for a background app on macOS 14+ (activate() alone may be refused).
                let axApp = AXUIElementCreateApplication(w.pid)
                AXUIElementSetMessagingTimeout(axApp, 0.3)
                AXUIElementSetAttributeValue(axApp, kAXFrontmostAttribute as CFString, kCFBooleanTrue)
                DispatchQueue.main.sync { _ = app?.activate() }
                AXUIElementPerformAction(e, kAXRaiseAction as CFString) // activating can bring another window forward
                guard action == .fullscreen else { return }
                let on = AX.attribute(e, "AXFullScreen") as? Bool ?? false
                if AX.settable(e, "AXFullScreen") { guard set("AXFullScreen", !on) == .success else { throw ExtensionWindows.error("Couldn't change full screen") } }
                else if !press(kAXFullScreenButtonAttribute) { throw ExtensionWindows.error("This window can't go full screen") }
            case .close:
                if !press(kAXCloseButtonAttribute) { throw ExtensionWindows.error("This window can't be closed") }
            case .minimize:
                guard set(kAXMinimizedAttribute, true) == .success else { throw ExtensionWindows.error("This window can't be minimised") }
            case .unminimize:
                guard set(kAXMinimizedAttribute, false) == .success else { throw ExtensionWindows.error("Couldn't unminimise the window") }
            case .quit: DispatchQueue.main.sync { _ = app?.terminate() }
            case .hide: DispatchQueue.main.sync { _ = app?.hide() }
            }
        }
    }
}
