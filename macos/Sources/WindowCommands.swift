// Optional window tiling (off by default; BetterModifiers + macOS App Shortcuts handle it today).
// Moves the frontmost app's focused window through the Accessibility API.
// - Running Left/Right/Top/Bottom Half again on a window already there cycles ½ → ⅓ → ⅔ (Rectangle's habit).
// - Restore puts back the frame from before the first command (until you move the window yourself).
// - Settings → General → Window gap leaves that many points between windows and around the edge.

import AppKit
import ApplicationServices

enum WindowCommands {
    /// Frames to go back to (Restore), and the frame each window was last given, by CGWindowID.
    private static var previous: [CGWindowID: CGRect] = [:]
    private static var lastSet: [CGWindowID: CGRect] = [:]

    static func run(_ id: String) -> String? {
        guard AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary) else {
            return "Allow BetterPalette in Privacy & Security → Accessibility"
        }
        guard let app = NSWorkspace.shared.frontmostApplication else { return "No frontmost app" }
        let axApp = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(axApp, 1)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(axApp, kAXFocusedWindowAttribute as CFString, &value) == .success, let value else {
            return "No focused window in \(app.localizedName ?? "the app")"
        }
        let window = value as! AXUIElement
        let wid = ExtensionWindows.RealWorld.windowID(window)

        if id == "fullscreen" {
            let on = ExtensionWindows.RealWorld.attribute(window, "AXFullScreen") as? Bool ?? false
            let ok = AXUIElementSetAttributeValue(window, "AXFullScreen" as CFString, on ? kCFBooleanFalse : kCFBooleanTrue) == .success
            return ok ? nil : "This window can't go full screen"
        }
        guard let frame = currentFrame(window), let screen = screen(containing: frame) else { return "Couldn't read the window frame" }
        if id == "restore" {
            guard let wid, let old = previous[wid] else { return "Nothing to restore for this window" }
            set(window, old)
            previous[wid] = nil
            lastSet[wid] = nil
            return nil
        }

        let area = axArea(screen)
        let target: CGRect
        switch id {
        case "nextdisplay", "prevdisplay":
            // Same relative spot on the next (or previous) screen.
            let screens = NSScreen.screens
            guard screens.count > 1, let i = screens.firstIndex(of: screen) else { return "Only one display" }
            let other = screens[(i + (id == "nextdisplay" ? 1 : screens.count - 1)) % screens.count]
            target = moved(frame, from: area, to: axArea(other))
        default:
            let custom = id.hasPrefix("custom:") ? Settings.shared.data.customLayouts.first { "custom:" + $0.id.uuidString == id } : nil
            if id.hasPrefix("custom:"), custom == nil { return "That layout was removed" }
            let fractions = custom.map { CGRect(x: $0.x, y: $0.y, width: $0.width, height: $0.height) }
            guard let t = Self.target(for: id, frame: frame, area: area, gap: CGFloat(Settings.shared.data.windowGap), custom: fractions) else {
                return "Unknown window command"
            }
            target = t
        }
        // Remember where it was before our first move, unless it's still where we last put it.
        if let wid, lastSet[wid].map({ !near($0, frame) }) ?? true { previous[wid] = frame }
        set(window, target)
        if let wid { lastSet[wid] = currentFrame(window) ?? target }
        return nil
    }

    // MARK: Geometry (pure; AX coordinates, top-left origin)

    /// Fractions of the visible area (x, y from the top-left) for the fixed layouts.
    static func fractions(_ id: String) -> CGRect? {
        let third = 1.0 / 3
        switch id {
        case "maximize": return CGRect(x: 0, y: 0, width: 1, height: 1)
        case "third1", "third2", "third3": return CGRect(x: third * Double(Int(String(id.last!))! - 1), y: 0, width: third, height: 1)
        case "twothirds1": return CGRect(x: 0, y: 0, width: 2 * third, height: 1)
        case "twothirds2": return CGRect(x: third, y: 0, width: 2 * third, height: 1)
        case "q1": return CGRect(x: 0, y: 0, width: 0.5, height: 0.5)
        case "q2": return CGRect(x: 0.5, y: 0, width: 0.5, height: 0.5)
        case "q3": return CGRect(x: 0, y: 0.5, width: 0.5, height: 0.5)
        case "q4": return CGRect(x: 0.5, y: 0.5, width: 0.5, height: 0.5)
        case "centerhalf": return CGRect(x: 0.25, y: 0, width: 0.5, height: 1)
        default: return nil
        }
    }

    /// The order a half command steps through when run again on a window already in place.
    static let cycle: [CGFloat] = [1.0 / 2, 1.0 / 3, 2.0 / 3]

    /// `f` (fractions) inside `area`, with `gap` points between neighbours and at the edges.
    static func place(_ f: CGRect, in area: CGRect, gap: CGFloat) -> CGRect {
        let inner = area.insetBy(dx: gap / 2, dy: gap / 2)
        let r = CGRect(x: inner.minX + inner.width * f.minX, y: inner.minY + inner.height * f.minY, width: inner.width * f.width, height: inner.height * f.height)
        return r.insetBy(dx: gap / 2, dy: gap / 2).integral
    }

    /// Where command `id` puts a window now at `frame` on a screen whose visible area is `area`.
    static func target(for id: String, frame: CGRect, area: CGRect, gap: CGFloat = 0, custom: CGRect? = nil) -> CGRect? {
        switch id {
        case "left", "right", "top", "bottom":
            func side(_ s: CGFloat) -> CGRect {
                switch id {
                case "left": return CGRect(x: 0, y: 0, width: s, height: 1)
                case "right": return CGRect(x: 1 - s, y: 0, width: s, height: 1)
                case "top": return CGRect(x: 0, y: 0, width: 1, height: s)
                default: return CGRect(x: 0, y: 1 - s, width: 1, height: s)
                }
            }
            let i = cycle.firstIndex { near(place(side($0), in: area, gap: gap), frame) }
            return place(side(i.map { cycle[($0 + 1) % cycle.count] } ?? cycle[0]), in: area, gap: gap)
        case "almost": return area.insetBy(dx: area.width * 0.05, dy: area.height * 0.05).integral
        case "center":
            return CGRect(x: area.midX - frame.width / 2, y: area.midY - frame.height / 2, width: frame.width, height: frame.height).integral
        case "reasonable":
            return CGRect(x: area.midX - area.width * 0.3, y: area.midY - area.height * 0.35, width: area.width * 0.6, height: area.height * 0.7).integral
        default:
            guard let f = custom ?? fractions(id) else { return nil }
            return place(f, in: area, gap: gap)
        }
    }

    /// The same relative position on another screen, shrunk to fit.
    static func moved(_ frame: CGRect, from area: CGRect, to next: CGRect) -> CGRect {
        let rx = (frame.minX - area.minX) / area.width, ry = (frame.minY - area.minY) / area.height
        let w = min(frame.width, next.width), h = min(frame.height, next.height)
        return CGRect(x: next.minX + rx * next.width, y: next.minY + ry * next.height, width: w, height: h)
    }

    /// Apps round sizes (terminals snap to their character grid), so "already there" is approximate.
    static func near(_ a: CGRect, _ b: CGRect) -> Bool {
        abs(a.minX - b.minX) <= 8 && abs(a.minY - b.minY) <= 8 && abs(a.width - b.width) <= 24 && abs(a.height - b.height) <= 24
    }

    // MARK: Accessibility

    /// The screen's visible frame (no menu bar or Dock) in AX coordinates.
    private static func axArea(_ screen: NSScreen) -> CGRect {
        // Accessibility uses a top-left origin on the primary screen; NSScreen uses bottom-left.
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        let v = screen.visibleFrame
        return CGRect(x: v.minX, y: primaryHeight - v.maxY, width: v.width, height: v.height)
    }

    private static func currentFrame(_ window: AXUIElement) -> CGRect? { ExtensionWindows.RealWorld.frame(window) }

    private static func screen(containing axFrame: CGRect) -> NSScreen? {
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        let center = CGPoint(x: axFrame.midX, y: primaryHeight - axFrame.midY)
        return NSScreen.screens.first { $0.frame.contains(center) } ?? NSScreen.main
    }

    private static func set(_ window: AXUIElement, _ frame: CGRect) {
        var origin = frame.origin, size = frame.size
        // Size, then position, then size again: some apps clamp size against the old position.
        if let s = AXValueCreate(.cgSize, &size) { AXUIElementSetAttributeValue(window, kAXSizeAttribute as CFString, s) }
        if let p = AXValueCreate(.cgPoint, &origin) { AXUIElementSetAttributeValue(window, kAXPositionAttribute as CFString, p) }
        if let s = AXValueCreate(.cgSize, &size) { AXUIElementSetAttributeValue(window, kAXSizeAttribute as CFString, s) }
    }
}
