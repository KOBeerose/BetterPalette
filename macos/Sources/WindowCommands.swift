// Optional window tiling (off by default; BetterModifiers + macOS App Shortcuts handle it today).
// Moves the frontmost app's focused window through the Accessibility API.

import AppKit
import ApplicationServices

enum WindowCommands {
    static func run(_ id: String) -> String? {
        guard AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary) else {
            return "Allow BetterPalette in Privacy & Security → Accessibility"
        }
        guard let app = NSWorkspace.shared.frontmostApplication else { return "No frontmost app" }
        let axApp = AXUIElementCreateApplication(app.processIdentifier)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(axApp, kAXFocusedWindowAttribute as CFString, &value) == .success, let value else {
            return "No focused window in \(app.localizedName ?? "the app")"
        }
        let window = value as! AXUIElement
        guard let frame = currentFrame(window), let screen = screen(containing: frame) else { return "Couldn't read the window frame" }

        // Accessibility uses a top-left origin on the primary screen; NSScreen uses bottom-left.
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        let v = screen.visibleFrame
        let area = CGRect(x: v.minX, y: primaryHeight - v.maxY, width: v.width, height: v.height)
        let target: CGRect
        switch id {
        case "left": target = CGRect(x: area.minX, y: area.minY, width: area.width / 2, height: area.height)
        case "right": target = CGRect(x: area.midX, y: area.minY, width: area.width / 2, height: area.height)
        case "top": target = CGRect(x: area.minX, y: area.minY, width: area.width, height: area.height / 2)
        case "bottom": target = CGRect(x: area.minX, y: area.midY, width: area.width, height: area.height / 2)
        case "maximize": target = area
        case "almost": target = area.insetBy(dx: area.width * 0.05, dy: area.height * 0.05)
        case "center":
            target = CGRect(x: area.midX - frame.width / 2, y: area.midY - frame.height / 2, width: frame.width, height: frame.height)
        default: return "Unknown window command"
        }
        set(window, target)
        return nil
    }

    private static func currentFrame(_ window: AXUIElement) -> CGRect? {
        var pos: CFTypeRef?, size: CFTypeRef?
        guard AXUIElementCopyAttributeValue(window, kAXPositionAttribute as CFString, &pos) == .success,
              AXUIElementCopyAttributeValue(window, kAXSizeAttribute as CFString, &size) == .success else { return nil }
        var p = CGPoint.zero, s = CGSize.zero
        AXValueGetValue(pos as! AXValue, .cgPoint, &p)
        AXValueGetValue(size as! AXValue, .cgSize, &s)
        return CGRect(origin: p, size: s)
    }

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
