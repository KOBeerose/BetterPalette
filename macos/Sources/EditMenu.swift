// The app has no menu bar (it's an accessory app), so ⌘X ⌘C ⌘V ⌘A ⌘Z had nothing to go through in
// Settings, the Store or onboarding: pasting into a snippet's text didn't work. This is a standard Edit
// menu, installed as the main menu while any of those windows is in front. The palette handles its own
// keys (⌘C there can be an action, not Copy), so the menu is taken away while the palette is key.

import AppKit

enum EditMenu {
    private static let menu: NSMenu = {
        let main = NSMenu()
        let editItem = NSMenuItem(title: "Edit", action: nil, keyEquivalent: "")
        let edit = NSMenu(title: "Edit")
        func add(_ title: String, _ action: Selector, _ key: String, _ mods: NSEvent.ModifierFlags = .command) {
            let item = NSMenuItem(title: title, action: action, keyEquivalent: key)
            item.keyEquivalentModifierMask = mods
            edit.addItem(item)
        }
        add("Undo", Selector(("undo:")), "z")
        add("Redo", Selector(("redo:")), "z", [.command, .shift])
        edit.addItem(.separator())
        add("Cut", #selector(NSText.cut(_:)), "x")
        add("Copy", #selector(NSText.copy(_:)), "c")
        add("Paste", #selector(NSText.paste(_:)), "v")
        add("Paste and Match Style", #selector(NSTextView.pasteAsPlainText(_:)), "v", [.command, .option, .shift])
        add("Select All", #selector(NSText.selectAll(_:)), "a")
        editItem.submenu = edit
        main.addItem(editItem)
        return main
    }()

    private static var observer: NSObjectProtocol?

    /// `palette`: the window that keeps its own keys.
    static func install(palette: NSWindow) {
        observer = NotificationCenter.default.addObserver(forName: NSWindow.didBecomeKeyNotification, object: nil, queue: .main) { [weak palette] note in
            let key = note.object as? NSWindow
            NSApp.mainMenu = key === palette ? nil : menu
        }
    }

    /// Self-test: what ⌘V finds in a window other than the palette.
    static var pasteItemForTests: NSMenuItem? { menu.items.first?.submenu?.items.first { $0.keyEquivalent == "v" && $0.keyEquivalentModifierMask == .command } }
}
