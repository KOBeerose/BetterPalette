// Search Menu Items: every enabled menu command of the app you were in (the palette never activates,
// so it's still frontmost), with its shortcut; ↵ presses it through the Accessibility API.

import AppKit
import ApplicationServices

struct MenuCommand {
    let title: String
    let path: String // "File › Export › PDF…"
    let shortcut: String
    let element: AXUIElement
}

enum MenuItems {
    /// Walks the frontmost app's menu bar (skipping the Apple menu). Nil when Accessibility is missing.
    static func load(for app: NSRunningApplication?, limit: Int = 1500) -> [MenuCommand]? {
        guard AXIsProcessTrusted() else { return nil }
        guard let app else { return [] }
        let axApp = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(axApp, 0.5)
        guard let bar: AXUIElement = attribute(axApp, kAXMenuBarAttribute) else { return [] }
        var out: [MenuCommand] = []
        let top: [AXUIElement] = attribute(bar, kAXChildrenAttribute) ?? []
        for menu in top.dropFirst() { // index 0 is the Apple menu
            let name: String = attribute(menu, kAXTitleAttribute) ?? ""
            walk(menu, path: [name], into: &out, limit: limit, depth: 0)
            if out.count >= limit { break }
        }
        return out
    }

    private static func walk(_ element: AXUIElement, path: [String], into out: inout [MenuCommand], limit: Int, depth: Int) {
        guard depth < 6, out.count < limit else { return }
        let children: [AXUIElement] = attribute(element, kAXChildrenAttribute) ?? []
        for child in children {
            let role: String = attribute(child, kAXRoleAttribute) ?? ""
            if role == kAXMenuRole as String { walk(child, path: path, into: &out, limit: limit, depth: depth + 1); continue }
            guard role == kAXMenuItemRole as String else { continue }
            let title: String = attribute(child, kAXTitleAttribute) ?? ""
            guard !title.isEmpty else { continue } // separators
            let submenu: [AXUIElement] = attribute(child, kAXChildrenAttribute) ?? []
            if !submenu.isEmpty {
                walk(child, path: path + [title], into: &out, limit: limit, depth: depth + 1)
                continue
            }
            let enabled: Bool = attribute(child, kAXEnabledAttribute) ?? true
            guard enabled else { continue }
            out.append(MenuCommand(title: title, path: (path + [title]).joined(separator: " › "), shortcut: shortcut(of: child), element: child))
        }
    }

    static func press(_ item: MenuCommand) -> Bool {
        AXUIElementPerformAction(item.element, kAXPressAction as CFString) == .success
    }

    /// "⇧⌘N" from the item's AXMenuItemCmdChar / Modifiers (Carbon-style bits: shift 1, option 2, control 4, no-command 8).
    private static func shortcut(of item: AXUIElement) -> String {
        guard let char: String = attribute(item, kAXMenuItemCmdCharAttribute), !char.isEmpty else { return "" }
        let mods: Int = attribute(item, kAXMenuItemCmdModifiersAttribute) ?? 0
        var s = ""
        if mods & 4 != 0 { s += "⌃" }
        if mods & 2 != 0 { s += "⌥" }
        if mods & 1 != 0 { s += "⇧" }
        if mods & 8 == 0 { s += "⌘" }
        return s + char.uppercased()
    }

    private static func attribute<T>(_ element: AXUIElement, _ name: String) -> T? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, name as CFString, &value) == .success, let value else { return nil }
        if T.self == AXUIElement.self { return (value as! AXUIElement) as? T }
        if T.self == [AXUIElement].self { return (value as? [AXUIElement]) as? T }
        if T.self == Bool.self { return (value as? NSNumber)?.boolValue as? T }
        if T.self == Int.self { return (value as? NSNumber)?.intValue as? T }
        return value as? T
    }
}

/// Running apps: switch to, hide or quit them.
enum RunningApps {
    static func list() -> [NSRunningApplication] {
        NSWorkspace.shared.runningApplications
            .filter { $0.activationPolicy == .regular && $0.bundleIdentifier != Bundle.main.bundleIdentifier }
            .sorted { ($0.localizedName ?? "").localizedCaseInsensitiveCompare($1.localizedName ?? "") == .orderedAscending }
    }
}
