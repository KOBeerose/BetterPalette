// Raycast's WindowManagement API, answered by the host with the Accessibility API
// (https://developers.raycast.com/api-reference/window-management). The extension's sandbox is
// unchanged: its Node process never touches other apps; it asks the host over BP/* RPCs
// (bp-overlay.js), and only extensions whose install-time scan found `WindowManagement` may ask.
//
//   BP/getActiveWindow            → Window (rejects when nothing is focused)
//   BP/getWindowsOnActiveDesktop  → [Window], front to back
//   BP/getDesktops                → [Desktop]
//   BP/setWindowBounds {id, bounds: {position?, size?} | "fullscreen", desktopId?}
//
// Model (macOS doesn't expose Spaces publicly):
// - One desktop per display: its current Space. `id` and `screenId` are the CGDirectDisplayID;
//   `size` is the display's visible area (menu bar and Dock excluded). The active desktop is the one
//   holding the focused window of the app you came from, else the one under the mouse.
// - Window positions are relative to the top-left of their desktop's visible area, so
//   `{x: 0, y: 0, width: size.width, height: size.height}` fills the desktop, and a position read
//   from a window round-trips through setWindowBounds. With `desktopId`, the position is relative
//   to that desktop instead, which moves the window to that display.
// - Only standard windows on the current Spaces, never BetterPalette's own. `id` is the CGWindowID.
// Small AX helpers are duplicated from WindowCommands.swift (size, position, size again).

import AppKit
import ApplicationServices

/// The CGWindowID of an AX window (private, but stable since 10.5; Rectangle and AltTab use it).
@_silgen_name("_AXUIElementGetWindow")
private func _AXUIElementGetWindow(_ element: AXUIElement, _ id: UnsafeMutablePointer<CGWindowID>) -> AXError

enum ExtensionWindows {
    struct Window {
        var id: String
        var pid: pid_t
        /// Accessibility coordinates: top-left origin on the primary display.
        var frame: CGRect
        var fullscreen = false
        var positionable = true
        var resizable = true
        var fullScreenSettable = false
        var active = false
        var app: [String: Any] = [:]
    }

    struct Desktop {
        let id: String
        /// The display's whole frame and its visible area (no menu bar or Dock), in AX coordinates.
        let frame: CGRect
        let area: CGRect
        var active = false
    }

    static func error(_ message: String) -> Error { NSError(domain: "bp.windows", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }

    /// AX calls can block on a busy app (each has a 0.5 s messaging timeout): never on the main queue.
    private static let queue = DispatchQueue(label: "bp.ext.windows", qos: .userInitiated)

    // MARK: Requests (main queue in, `done` on the main queue)

    static func handle(_ method: String, _ params: [String: Any], sourceApp: NSRunningApplication?,
                       record: ((String, [String: Any]) -> Void)?, done: @escaping (Result<Any?, Error>) -> Void) {
        let screens = desktops()
        let world: World = fake ?? RealWorld(focusedPID: (sourceApp ?? NSWorkspace.shared.frontmostApplication)?.processIdentifier)
        if world is RealWorld, !AXIsProcessTrusted() {
            if !Settings.isTestRun { // the system prompt, as Window commands do
                _ = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary)
            }
            return done(.failure(error("Allow BetterPalette in System Settings → Privacy & Security → Accessibility to manage windows")))
        }
        let mouse = NSEvent.mouseLocation
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        let mouseAX = CGPoint(x: mouse.x, y: primaryHeight - mouse.y)
        let run: (@escaping () -> Void) -> Void = world is RealWorld ? { queue.async(execute: $0) } : { $0() }
        run {
            let result: Result<Any?, Error>
            do { result = .success(try answer(method, params, world: world, screens: screens, mouse: mouseAX, record: record)) } catch let e { result = .failure(e) }
            DispatchQueue.main.async { done(result) }
        }
    }

    private static func answer(_ method: String, _ params: [String: Any], world: World, screens: [Desktop], mouse: CGPoint,
                               record: ((String, [String: Any]) -> Void)?) throws -> Any? {
        let windows = world.windows()
        var desktops = world.desktops ?? screens
        let activeFrame = windows.first(where: \.active)?.frame
        let activeIndex = activeFrame.flatMap { f in desktopIndex(for: f, desktops) } ?? desktops.firstIndex { $0.frame.contains(mouse) } ?? 0
        for i in desktops.indices { desktops[i].active = i == activeIndex }
        switch method {
        case "BP/getActiveWindow":
            guard let w = windows.first(where: \.active) else { throw error("No active window") }
            return json(w, desktops)
        case "BP/getWindowsOnActiveDesktop":
            guard desktops.indices.contains(activeIndex) else { return [Any]() }
            return windows.filter { desktopIndex(for: $0.frame, desktops) == activeIndex }.map { json($0, desktops) }
        case "BP/getDesktops":
            return desktops.map(json)
        case "BP/setWindowBounds":
            let id = "\(params["id"] ?? "")"
            guard let w = windows.first(where: { $0.id == id }) else { throw error("No window with id \(id) on the current desktops") }
            record?(method, params)
            if params["bounds"] as? String == "fullscreen" {
                guard w.fullScreenSettable || w.fullscreen else { throw error("This window can't go full screen") }
                try world.setFullscreen(w, true)
                return nil
            }
            let bounds = params["bounds"] as? [String: Any] ?? [:]
            let position = bounds["position"] as? [String: Any], size = bounds["size"] as? [String: Any]
            if position != nil, !w.positionable { throw error("This window can't be moved") }
            if size != nil, !w.resizable { throw error("This window can't be resized") }
            let current = desktopIndex(for: w.frame, desktops).map { desktops[$0] }
            let reference = (params["desktopId"]).flatMap { d in desktops.first { $0.id == "\(d)" } } ?? current ?? desktops.first
            guard let reference else { throw error("No display") }
            try world.setFrame(w, target(w.frame, position: position, size: size, from: current ?? reference, to: reference))
            return nil
        default:
            return nil
        }
    }

    // MARK: Geometry (pure)

    static func desktops() -> [Desktop] {
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        func ax(_ r: CGRect) -> CGRect { CGRect(x: r.minX, y: primaryHeight - r.maxY, width: r.width, height: r.height) }
        return NSScreen.screens.map { s in
            let id = (s.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.stringValue ?? "0"
            return Desktop(id: id, frame: ax(s.frame), area: ax(s.visibleFrame))
        }
    }

    /// The desktop holding the window's centre, else the one it overlaps most.
    static func desktopIndex(for frame: CGRect, _ desktops: [Desktop]) -> Int? {
        let center = CGPoint(x: frame.midX, y: frame.midY)
        if let i = desktops.firstIndex(where: { $0.frame.contains(center) }) { return i }
        let overlaps = desktops.enumerated().map { ($0.offset, $0.element.frame.intersection(frame)) }.filter { !$0.1.isNull }
        return overlaps.max { $0.1.width * $0.1.height < $1.1.width * $1.1.height }?.0
    }

    /// The new AX frame: given coordinates are relative to `to`'s visible area; missing ones keep the
    /// window's current offset within its desktop (`from`), so a desktopId alone moves it across displays.
    static func target(_ frame: CGRect, position: [String: Any]?, size: [String: Any]?, from: Desktop, to: Desktop) -> CGRect {
        func number(_ v: Any?) -> CGFloat? { (v as? NSNumber).map { CGFloat($0.doubleValue) } }
        let x = number(position?["x"]) ?? (frame.minX - from.area.minX)
        let y = number(position?["y"]) ?? (frame.minY - from.area.minY)
        let w = max(1, number(size?["width"]) ?? frame.width), h = max(1, number(size?["height"]) ?? frame.height)
        return CGRect(x: to.area.minX + x, y: to.area.minY + y, width: w, height: h)
    }

    static func json(_ w: Window, _ desktops: [Desktop]) -> [String: Any] {
        let d = desktopIndex(for: w.frame, desktops).map { desktops[$0] }
        let ox = d?.area.minX ?? 0, oy = d?.area.minY ?? 0
        func r(_ v: CGFloat) -> Double { Double((v * 100).rounded() / 100) }
        let bounds: Any = w.fullscreen ? "fullscreen" : ["position": ["x": r(w.frame.minX - ox), "y": r(w.frame.minY - oy)],
                                                          "size": ["width": r(w.frame.width), "height": r(w.frame.height)]]
        return ["id": w.id, "active": w.active, "bounds": bounds, "desktopId": d?.id ?? "", "positionable": w.positionable,
                "resizable": w.resizable, "fullScreenSettable": w.fullScreenSettable, "application": w.app]
    }

    static func json(_ d: Desktop) -> [String: Any] {
        ["id": d.id, "screenId": d.id, "size": ["width": Double(d.area.width), "height": Double(d.area.height)], "active": d.active, "type": 0]
    }

    /// Raycast's Application shape.
    static func application(_ app: NSRunningApplication?) -> [String: Any] {
        guard let app else { return [:] }
        let path = app.bundleURL?.path ?? ""
        let name = app.localizedName ?? (path as NSString).lastPathComponent
        return ["name": name, "localizedName": name, "path": path, "bundleId": app.bundleIdentifier ?? ""]
    }

    // MARK: Worlds: the real one (Accessibility) and the test fixture

    class World {
        var desktops: [Desktop]? { nil }
        func windows() -> [Window] { [] }
        func setFrame(_ w: Window, _ frame: CGRect) throws {}
        func setFullscreen(_ w: Window, _ on: Bool) throws {}
    }

    /// Test runs: two displays and four windows, so the extension's real code runs against known
    /// geometry and nothing on screen moves. BP_TEST_REAL_WINDOWS=1 uses the real windows instead.
    private(set) static var fake: FakeWorld? = Settings.isTestRun && ProcessInfo.processInfo.environment["BP_TEST_REAL_WINDOWS"] == nil ? FakeWorld() : nil

    final class FakeWorld: World {
        let screens = [Desktop(id: "1", frame: CGRect(x: 0, y: 0, width: 1440, height: 900), area: CGRect(x: 0, y: 25, width: 1440, height: 800)),
                       Desktop(id: "2", frame: CGRect(x: 1440, y: 0, width: 1920, height: 1080), area: CGRect(x: 1440, y: 0, width: 1920, height: 1080))]
        var all: [Window] = [
            Window(id: "101", pid: 1, frame: CGRect(x: 100, y: 125, width: 800, height: 600), fullScreenSettable: true, active: true,
                   app: ["name": "Safari", "localizedName": "Safari", "path": "/Applications/Safari.app", "bundleId": "com.apple.Safari"]),
            Window(id: "102", pid: 2, frame: CGRect(x: 300, y: 225, width: 700, height: 500),
                   app: ["name": "Notes", "localizedName": "Notes", "path": "/System/Applications/Notes.app", "bundleId": "com.apple.Notes"]),
            Window(id: "103", pid: 3, frame: CGRect(x: 50, y: 60, width: 230, height: 400), resizable: false,
                   app: ["name": "Calculator", "localizedName": "Calculator", "path": "/System/Applications/Calculator.app", "bundleId": "com.apple.calculator"]),
            Window(id: "104", pid: 4, frame: CGRect(x: 1600, y: 100, width: 600, height: 400),
                   app: ["name": "Terminal", "localizedName": "Terminal", "path": "/System/Applications/Utilities/Terminal.app", "bundleId": "com.apple.Terminal"]),
        ]
        override var desktops: [Desktop]? { screens }
        override func windows() -> [Window] { all }
        override func setFrame(_ w: Window, _ frame: CGRect) throws {
            guard let i = all.firstIndex(where: { $0.id == w.id }) else { throw error("No such window") }
            all[i].frame = frame
            all[i].fullscreen = false
        }
        override func setFullscreen(_ w: Window, _ on: Bool) throws {
            if let i = all.firstIndex(where: { $0.id == w.id }) { all[i].fullscreen = on }
        }
        /// "id x,y w×h" of each window, relative to its desktop, for test reports.
        var layout: [String] {
            all.map { w in
                let d = desktopIndex(for: w.frame, screens).map { screens[$0] }
                let x = Int(w.frame.minX - (d?.area.minX ?? 0)), y = Int(w.frame.minY - (d?.area.minY ?? 0))
                return "\(w.id)@\(d?.id ?? "?") \(x),\(y) \(Int(w.frame.width))×\(Int(w.frame.height))" + (w.fullscreen ? " fullscreen" : "")
            }
        }
    }

    final class RealWorld: World {
        let focusedPID: pid_t?
        init(focusedPID: pid_t?) { self.focusedPID = focusedPID }

        private var elements: [String: AXUIElement] = [:]

        /// Standard windows on the current Spaces, front to back (CGWindowList's order), with their AX element.
        override func windows() -> [Window] {
            let me = ProcessInfo.processInfo.processIdentifier
            let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
            var order: [CGWindowID] = []
            var pids: [pid_t] = []
            for w in info where (w[kCGWindowLayer as String] as? Int) == 0 {
                guard let id = w[kCGWindowNumber as String] as? CGWindowID, let pid = w[kCGWindowOwnerPID as String] as? pid_t, pid != me else { continue }
                order.append(id)
                if !pids.contains(pid) { pids.append(pid) }
            }
            var found: [CGWindowID: Window] = [:]
            for pid in pids {
                guard let app = NSRunningApplication(processIdentifier: pid), app.activationPolicy == .regular else { continue }
                let axApp = AXUIElementCreateApplication(pid)
                AXUIElementSetMessagingTimeout(axApp, 0.5)
                let focused = (Self.attribute(axApp, kAXFocusedWindowAttribute)).map { $0 as! AXUIElement }.flatMap(Self.windowID)
                let info = application(app)
                for element in Self.attribute(axApp, kAXWindowsAttribute) as? [AXUIElement] ?? [] {
                    guard let id = Self.windowID(element), order.contains(id), found[id] == nil,
                          Self.attribute(element, kAXSubroleAttribute) as? String == kAXStandardWindowSubrole,
                          let frame = Self.frame(element) else { continue }
                    var w = Window(id: String(id), pid: pid, frame: frame, app: info)
                    w.fullscreen = Self.attribute(element, "AXFullScreen") as? Bool ?? false
                    w.positionable = Self.settable(element, kAXPositionAttribute)
                    w.resizable = Self.settable(element, kAXSizeAttribute)
                    w.fullScreenSettable = Self.settable(element, "AXFullScreen")
                    w.active = pid == focusedPID && id == focused
                    found[id] = w
                    elements[w.id] = element
                }
            }
            return order.compactMap { found[$0] }
        }

        override func setFrame(_ w: Window, _ frame: CGRect) throws {
            guard let e = elements[w.id] else { throw error("The window is gone") }
            if w.fullscreen { // leave full screen first; the animation takes a moment
                AXUIElementSetAttributeValue(e, "AXFullScreen" as CFString, kCFBooleanFalse)
                Thread.sleep(forTimeInterval: 0.8)
            }
            var origin = frame.origin, size = frame.size
            // Size, then position, then size again: some apps clamp size against the old position.
            if let s = AXValueCreate(.cgSize, &size) { AXUIElementSetAttributeValue(e, kAXSizeAttribute as CFString, s) }
            guard let p = AXValueCreate(.cgPoint, &origin), AXUIElementSetAttributeValue(e, kAXPositionAttribute as CFString, p) == .success else {
                throw error("Couldn't move the window")
            }
            if let s = AXValueCreate(.cgSize, &size) { AXUIElementSetAttributeValue(e, kAXSizeAttribute as CFString, s) }
        }

        override func setFullscreen(_ w: Window, _ on: Bool) throws {
            guard let e = elements[w.id],
                  AXUIElementSetAttributeValue(e, "AXFullScreen" as CFString, on ? kCFBooleanTrue : kCFBooleanFalse) == .success else {
                throw error("Couldn't make the window full screen")
            }
        }

        static func attribute(_ e: AXUIElement, _ name: String) -> CFTypeRef? {
            var value: CFTypeRef?
            return AXUIElementCopyAttributeValue(e, name as CFString, &value) == .success ? value : nil
        }

        static func settable(_ e: AXUIElement, _ name: String) -> Bool {
            var ok: DarwinBoolean = false
            return AXUIElementIsAttributeSettable(e, name as CFString, &ok) == .success && ok.boolValue
        }

        static func windowID(_ e: AXUIElement) -> CGWindowID? {
            var id: CGWindowID = 0
            return _AXUIElementGetWindow(e, &id) == .success && id != 0 ? id : nil
        }

        static func frame(_ e: AXUIElement) -> CGRect? {
            guard let pos = attribute(e, kAXPositionAttribute), let size = attribute(e, kAXSizeAttribute) else { return nil }
            var p = CGPoint.zero, s = CGSize.zero
            AXValueGetValue(pos as! AXValue, .cgPoint, &p)
            AXValueGetValue(size as! AXValue, .cgSize, &s)
            return CGRect(origin: p, size: s)
        }
    }
}
