// The text selected in the app you were in (the palette never activates, so that app is still frontmost).
// 1. Accessibility: the focused element's AXSelectedText (instant, no side effects).
// 2. Fallback for apps that don't expose it (Electron, some editors): send ⌘C, read the pasteboard,
//    then put the previous clipboard back. The fallback copy is marked transient so clipboard history
//    never records it.

import AppKit
import ApplicationServices

enum Selection {
    /// The self-test's selection: nothing is read from the app in front (and no ⌘C is sent).
    static var testStub: (() -> String?)?

    static func text(from app: NSRunningApplication? = NSWorkspace.shared.frontmostApplication, completion: @escaping (String?) -> Void) {
        if let testStub { completion(testStub()); return }
        if let t = viaAccessibility(app), !t.isEmpty { completion(t); return }
        viaCopy { text, _ in completion(text) }
    }

    /// Selected text, or the selected files when the app is Finder (or copies file URLs on ⌘C).
    static func capture(from app: NSRunningApplication? = NSWorkspace.shared.frontmostApplication, completion: @escaping (String?, [URL]) -> Void) {
        if app?.bundleIdentifier != "com.apple.finder", let t = viaAccessibility(app), !t.isEmpty { completion(t, []); return }
        viaCopy { text, files in completion(files.isEmpty ? text : nil, files) }
    }

    static func viaAccessibility(_ app: NSRunningApplication?) -> String? {
        guard AXIsProcessTrusted(), let app else { return nil }
        let axApp = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(axApp, 0.25)
        var focused: CFTypeRef?
        guard AXUIElementCopyAttributeValue(axApp, kAXFocusedUIElementAttribute as CFString, &focused) == .success, let focused else { return nil }
        var selected: CFTypeRef?
        guard AXUIElementCopyAttributeValue(focused as! AXUIElement, kAXSelectedTextAttribute as CFString, &selected) == .success else { return nil }
        return selected as? String
    }

    private static func viaCopy(_ completion: @escaping (String?, [URL]) -> Void) {
        guard CGPreflightPostEventAccess() else { completion(nil, []); return }
        let pb = NSPasteboard.general
        let saved = pb.pasteboardItems?.map { item -> [(NSPasteboard.PasteboardType, Data)] in
            item.types.compactMap { t in item.data(forType: t).map { (t, $0) } }
        } ?? []
        let before = pb.changeCount
        ClipboardHistory.shared.ignoreUntil = Date().addingTimeInterval(1)
        // Our panel is non-activating but holds key focus while open, so ⌘C would copy from the
        // palette. Step it aside so the keystroke reaches the app you were in, then bring it back.
        let ours = NSApp.windows.filter { $0.isVisible && $0.isKeyWindow }
        ours.forEach { $0.orderOut(nil) }
        let source = CGEventSource(stateID: .combinedSessionState)
        for down in [true, false] {
            let e = CGEvent(keyboardEventSource: source, virtualKey: 8, keyDown: down) // kVK_ANSI_C
            e?.flags = .maskCommand
            e?.post(tap: .cghidEventTap)
        }
        // Give the app a moment to put the selection on the pasteboard.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.18) {
            let changed = pb.changeCount != before
            let copied = changed ? pb.string(forType: .string) : nil
            let files = changed ? (pb.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL] ?? []) : []
            pb.clearContents()
            for item in saved {
                let restored = NSPasteboardItem()
                for (type, data) in item { restored.setData(data, forType: type) }
                pb.writeObjects([restored])
            }
            // Keep the round-trip out of clipboard history.
            pb.setString("", forType: NSPasteboard.PasteboardType("org.nspasteboard.TransientType"))
            ours.forEach { $0.makeKeyAndOrderFront(nil) }
            completion(copied, files)
        }
    }
}
