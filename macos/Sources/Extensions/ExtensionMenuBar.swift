// Menu-bar commands (Raycast's `mode: "menu-bar"`, MenuBarExtra) and background launches.
//
// bp-overlay.js turns MenuBarExtra and its Item / Section / Submenu / Separator into host elements,
// so a menu-bar command renders like a view command (Manager/load mode "View") and its tree arrives
// in UI/render:
//   menu-bar-extra            title, icon, tooltip, isLoading
//   menu-bar-extra-item       title, subtitle, icon, tooltip, shortcut, onAction (handler id);
//                             child menu-bar-extra-alternate > item: shown with ⌥ held
//   menu-bar-extra-section    title; its items, set off by separators
//   menu-bar-extra-submenu    title, icon; its items
//   menu-bar-extra-separator
// MenuBarRender turns that into an NSMenu; MenuBarCommand owns one NSStatusItem per active command.
//
// Lifecycle (like Raycast's): a command is activated from root search (↵, or ⌘K → Activate Menu Bar
// Command), which is remembered in extensions/<name>/state.json ("menubar.<command>" = "1") and
// restored at launch. It runs as a background launch and again every manifest `interval`; opening its
// menu runs it again (user-initiated) when it isn't running. With an interval under 5 minutes the Node
// process stays up and each refresh reloads the command inside it (ExtensionHost.reload); otherwise
// the process ends 20 s after the command stops loading. Clicking an item whose command has stopped
// runs the command again, finds the same item by position and title, and fires its onAction.

import AppKit

// MARK: - Render tree → NSMenu

enum MenuBarRender {
    /// One clickable item: where it is in the tree (child indexes from the root) and its handler.
    struct Target {
        let path: [Int]
        let title: String
        let handler: String?
    }

    /// The status item's title, icon and tooltip.
    static func button(_ root: ExtNode, assets: URL) -> (title: String, icon: NSImage?, tooltip: String?) {
        (root.string("title") ?? "", root["icon"].flatMap { icon($0, assets: assets, size: 18) }, root.string("tooltip"))
    }

    /// Fills `menu` from the tree. Items with an onAction call `action` on `target` with their path
    /// in representedObject; items without one are shown disabled, as Raycast does.
    static func fill(_ menu: NSMenu, from root: ExtNode, assets: URL, target: AnyObject?, action: Selector?) {
        menu.removeAllItems()
        menu.autoenablesItems = false
        add(root.children, path: [], to: menu, assets: assets, target: target, action: action)
    }

    private static func add(_ nodes: [ExtNode], path: [Int], to menu: NSMenu, assets: URL, target: AnyObject?, action: Selector?) {
        var afterSection = false
        func separate() {
            if let last = menu.items.last, !last.isSeparatorItem { menu.addItem(.separator()) }
        }
        for (i, node) in nodes.enumerated() {
            let here = path + [i]
            switch node.type {
            case "menu-bar-extra-section":
                separate()
                if let title = node.string("title"), !title.isEmpty { menu.addItem(.sectionHeader(title: title)) }
                add(node.children, path: here, to: menu, assets: assets, target: target, action: action)
                afterSection = true
                continue
            case "menu-bar-extra-separator":
                separate()
            case "menu-bar-extra-item":
                if afterSection { separate() }
                let item = self.item(node, path: here, assets: assets, target: target, action: action)
                menu.addItem(item)
                if let alt = node.child("menu-bar-extra-alternate")?.children.first, alt.type == "menu-bar-extra-item" {
                    let a = self.item(alt, path: here + [0, 0], assets: assets, target: target, action: action)
                    a.isAlternate = true
                    a.keyEquivalent = item.keyEquivalent
                    a.keyEquivalentModifierMask = item.keyEquivalentModifierMask.union(.option)
                    menu.addItem(a)
                }
            case "menu-bar-extra-submenu":
                if afterSection { separate() }
                let item = NSMenuItem(title: node.string("title") ?? "", action: nil, keyEquivalent: "")
                item.image = node["icon"].flatMap { icon($0, assets: assets, size: 16) }
                let sub = NSMenu(title: item.title)
                sub.autoenablesItems = false
                add(node.children, path: here, to: sub, assets: assets, target: target, action: action)
                item.submenu = sub
                menu.addItem(item)
            default:
                continue
            }
            afterSection = false
        }
        if menu.items.last?.isSeparatorItem == true { menu.removeItem(at: menu.items.count - 1) }
    }

    private static func item(_ node: ExtNode, path: [Int], assets: URL, target: AnyObject?, action: Selector?) -> NSMenuItem {
        let title = node.string("title") ?? ""
        let handler = node.string("onAction")
        let item = NSMenuItem(title: title, action: handler == nil ? nil : action, keyEquivalent: "")
        item.target = handler == nil ? nil : target
        item.isEnabled = handler != nil
        item.representedObject = Target(path: path, title: title, handler: handler)
        if let sub = node.string("subtitle"), !sub.isEmpty {
            let text = NSMutableAttributedString(string: title, attributes: [.font: NSFont.menuFont(ofSize: 0)])
            text.append(NSAttributedString(string: "  " + sub, attributes: [.font: NSFont.menuFont(ofSize: 0), .foregroundColor: NSColor.secondaryLabelColor]))
            item.attributedTitle = text
        }
        item.image = node["icon"].flatMap { icon($0, assets: assets, size: 16) }
        item.toolTip = node.string("tooltip")
        if let s = ExtShortcut(node["shortcut"]) {
            item.keyEquivalent = s.key.count == 1 ? s.key.lowercased() : ""
            var mask: NSEvent.ModifierFlags = []
            for m in s.modifiers {
                switch m {
                case "cmd": mask.insert(.command)
                case "shift": mask.insert(.shift)
                case "ctrl": mask.insert(.control)
                case "opt", "option", "alt": mask.insert(.option)
                default: break
                }
            }
            item.keyEquivalentModifierMask = mask
        }
        return item
    }

    /// A menu icon. Raycast Icon names and tinted images become template images, so they follow the
    /// menu bar's appearance; other images keep their colours.
    static func icon(_ spec: Any, assets: URL, size: CGFloat) -> NSImage? {
        guard let image = ExtIcons.image(spec, assets: assets, size: size) else { return nil }
        var template = false
        if let s = spec as? String { template = !s.contains(".") && !s.hasPrefix("http") && s.unicodeScalars.allSatisfy(\.isASCII) }
        if let d = spec as? [String: Any] {
            let source = (d["source"] as? String) ?? ""
            let tint = (d["tintColor"] as? String ?? (d["tintColor"] as? [String: Any])?["raw"] as? String)?.lowercased()
            // A real colour (Color Picker's swatches) stays; no tint or the text colours follow the menu bar.
            let textTint = tint == nil || tint!.contains("primary-text") || tint!.contains("secondary-text")
            template = d["tintColor"] == nil ? (!source.isEmpty && !source.contains(".") && !source.hasPrefix("http")) : textTint
        }
        image.isTemplate = template
        return image
    }

    /// The item at `path` in a (newer) tree, if it's still the same item.
    static func find(_ target: Target, in root: ExtNode) -> String? {
        var node = root
        for i in target.path {
            guard node.children.indices.contains(i) else { node = root; break }
            node = node.children[i]
        }
        if node.type == "menu-bar-extra-item", node.string("title") == target.title { return node.string("onAction") }
        // Moved: the first item with the same title.
        func search(_ n: ExtNode) -> String? {
            if n.type == "menu-bar-extra-item", n.string("title") == target.title, let h = n.string("onAction") { return h }
            for c in n.children { if let h = search(c) { return h } }
            return nil
        }
        return search(root)
    }

    /// The menu as JSON, for --ext-test.
    static func dump(_ menu: NSMenu) -> [Any] {
        menu.items.map { item -> Any in
            if item.isSeparatorItem { return "---" }
            if item.isSectionHeader { return ["section": item.title] }
            var d: [String: Any] = ["title": item.attributedTitle?.string ?? item.title, "enabled": item.isEnabled]
            if item.image != nil { d["icon"] = item.image!.isTemplate ? "template" : "image" }
            if !item.keyEquivalent.isEmpty { d["key"] = item.keyEquivalent }
            if item.isAlternate { d["alternate"] = true }
            if let tip = item.toolTip { d["tooltip"] = tip }
            if let sub = item.submenu { d["submenu"] = dump(sub) }
            return d
        }
    }
}

// MARK: - One active menu-bar command

final class MenuBarCommand: NSObject, NSMenuDelegate {
    let action: String
    let ext: InstalledExtension
    let command: ExtensionCommand
    let menu = NSMenu()
    private(set) var statusItem: NSStatusItem?
    private(set) var host: ExtensionHost?
    private(set) var root: ExtNode?
    private(set) var failure: String?
    private(set) var runs = 0
    private var timer: Timer?
    private var idleStop: DispatchWorkItem?
    private var pendingClick: MenuBarRender.Target?
    private var menuOpen = false

    /// Tests: set up each new host (capture side effects) before it starts.
    var prepareHost: (ExtensionHost) -> Void = { _ in }
    /// Called after every render and rebuild of the menu.
    var onUpdate: () -> Void = {}
    /// Clicking an item fires this before the handler (tests record it).
    var onClick: (MenuBarRender.Target) -> Void = { _ in }

    /// Keep Node running between refreshes when they come often (Raycast's minimum is 10 s).
    var keepsProcess: Bool { (command.interval ?? .infinity) < 300 }
    var isRunning: Bool { host?.isRunning == true }
    var isLoading: Bool { root == nil || root?.bool("isLoading") == true }

    init(ext: InstalledExtension, command: ExtensionCommand, statusItem show: Bool) {
        self.ext = ext
        self.command = command
        action = ExtensionRegistry.action(ext, command)
        super.init()
        menu.delegate = self
        menu.autoenablesItems = false
        if show {
            let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
            item.menu = menu
            item.button?.image = placeholderIcon
            item.button?.imagePosition = .imageLeading
            item.button?.toolTip = command.title
            statusItem = item
        }
        rebuild()
    }

    /// The extension's icon at menu-bar size, until the command renders its own.
    private var placeholderIcon: NSImage? {
        guard let icon = ExtensionRegistry.icon(for: action) else { return nil }
        let small = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { icon.draw(in: $0); return true }
        return small
    }

    /// Starts the command (or reloads it in its running process) with this launch type.
    func run(_ type: String) {
        idleStop?.cancel()
        runs += 1
        if let host { // a reload in the running process, or a fresh start of a stopped one
            failure = nil
            host.reload(type: type)
            return
        }
        let h = ExtensionHost(extension: ext, command: command)
        h.launchOptions.type = type
        h.onRender = { [weak self, weak h] views in
            guard let self, let h, self.host === h else { return }
            self.rendered(views.last ?? nil)
        }
        h.onFailure = { [weak self, weak h] message in
            guard let self, let h, self.host === h else { return }
            self.failure = message
            ExtensionHost.log("[\(self.action)] menu bar: \(message)")
            self.rebuild()
        }
        h.onNeedsPreferences = { [weak self] missing in
            guard let self else { return }
            self.failure = "Needs preferences: \(missing.joined(separator: ", "))"
            self.rebuild()
        }
        h.onToast = { text, _ in HUD.show(text) }
        h.onCloseMainWindow = {}
        h.onPopToRoot = {}
        h.onOpenPreferences = { [weak self] in self.map { ExtensionMenuBar.shared.openCommand($0.action, ExtLaunchOptions(), true) } }
        h.onLaunchCommand = { action, options in ExtensionMenuBar.shared.openCommand(action, options, false) }
        prepareHost(h)
        host = h
        failure = nil
        h.start()
        if timer == nil, let interval = command.interval {
            timer = Timer.scheduledTimer(withTimeInterval: interval, repeats: true) { [weak self] _ in
                guard let self, !self.menuOpen else { return }
                self.run("Background")
            }
        }
    }

    private func rendered(_ node: ExtNode?) {
        root = node
        failure = nil
        rebuild()
        if let target = pendingClick, !isLoading || root.map({ MenuBarRender.find(target, in: $0) != nil }) == true {
            pendingClick = nil
            fire(target)
        }
        scheduleIdleStop()
    }

    private func scheduleIdleStop() {
        idleStop?.cancel()
        guard !keepsProcess, !isLoading, !menuOpen, pendingClick == nil else { return }
        let work = DispatchWorkItem { [weak self] in self?.host?.stop() }
        idleStop = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 20, execute: work)
    }

    /// Rebuilds the menu and the status item from the last tree.
    func rebuild() {
        if let root {
            MenuBarRender.fill(menu, from: root, assets: ext.assets, target: self, action: #selector(clicked(_:)))
            let b = MenuBarRender.button(root, assets: ext.assets)
            if let button = statusItem?.button {
                button.title = b.title
                button.image = b.icon ?? (b.title.isEmpty ? placeholderIcon : nil)
                button.toolTip = b.tooltip ?? command.title
            }
        } else {
            menu.removeAllItems()
            let loading = NSMenuItem(title: failure == nil ? "Loading \(command.title)…" : command.title, action: nil, keyEquivalent: "")
            loading.isEnabled = false
            menu.addItem(loading)
        }
        if let failure {
            menu.addItem(.separator())
            let item = NSMenuItem(title: "⚠︎ \(failure.prefix(80))", action: nil, keyEquivalent: "")
            item.isEnabled = false
            menu.addItem(item)
        }
        if statusItem != nil {
            menu.addItem(.separator())
            let configure = NSMenuItem(title: "Configure \(ext.title)…", action: #selector(configure), keyEquivalent: "")
            configure.target = self
            menu.addItem(configure)
            let off = NSMenuItem(title: "Deactivate \(command.title)", action: #selector(deactivate), keyEquivalent: "")
            off.target = self
            menu.addItem(off)
        }
        onUpdate()
    }

    @objc private func clicked(_ sender: NSMenuItem) {
        guard let target = sender.representedObject as? MenuBarRender.Target else { return }
        click(target)
    }

    /// Runs an item's onAction; if the command has stopped, runs it again first.
    func click(_ target: MenuBarRender.Target) {
        onClick(target)
        if isRunning, let root, MenuBarRender.find(target, in: root) != nil { fire(target); return }
        pendingClick = target
        run("User")
    }

    private func fire(_ target: MenuBarRender.Target) {
        guard let root, let handler = MenuBarRender.find(target, in: root) else { return }
        host?.activate(handler, [["type": "left-click"]])
        scheduleIdleStop()
    }

    @objc private func configure() { ExtensionMenuBar.shared.openCommand(action, ExtLaunchOptions(), true) }
    @objc private func deactivate() { ExtensionMenuBar.shared.deactivate(action) }

    func menuWillOpen(_ menu: NSMenu) {
        menuOpen = true
        idleStop?.cancel()
        if !isRunning { run("User") }
    }

    func menuDidClose(_ menu: NSMenu) {
        menuOpen = false
        scheduleIdleStop()
    }

    func remove() {
        timer?.invalidate()
        timer = nil
        idleStop?.cancel()
        host?.stop()
        host = nil
        if let statusItem { NSStatusBar.system.removeStatusItem(statusItem) }
        statusItem = nil
    }
}

// MARK: - Active menu-bar commands

final class ExtensionMenuBar {
    static let shared = ExtensionMenuBar()
    private(set) var active: [String: MenuBarCommand] = [:]

    /// Opens a command in the palette (set by the palette in `sync`): launchCommand from a menu-bar
    /// command, Configure (`true`: show its preferences form), and the return from an OAuth sign-in.
    var openCommand: (_ action: String, _ options: ExtLaunchOptions, _ configure: Bool) -> Void = { _, _, _ in }

    private static func stateKey(_ command: ExtensionCommand) -> String { "menubar.\(command.name)" }

    static func isActivated(_ ext: InstalledExtension, _ command: ExtensionCommand) -> Bool {
        ExtensionRegistry.state(ext.name)[stateKey(command)] == "1"
    }

    /// Called on every index rebuild: brings the remembered menu-bar commands up (once each) and
    /// drops those whose extension is gone. Never in test runs.
    func sync(openCommand: @escaping (_ action: String, _ options: ExtLaunchOptions, _ configure: Bool) -> Void) {
        self.openCommand = openCommand
        ExtensionOAuth.install()
        guard !Settings.isTestRun else { return }
        var wanted = Set<String>()
        for ext in ExtensionRegistry.installed where Settings.shared.policy.extensionBlockReason(ext.name) == nil { // managed allow-list
            for c in ext.commands where c.isMenuBar && Self.isActivated(ext, c) { wanted.insert(ExtensionRegistry.action(ext, c)) }
        }
        for (action, item) in active where !wanted.contains(action) { item.remove(); active[action] = nil }
        for action in wanted where active[action] == nil { start(action) }
    }

    @discardableResult
    private func start(_ action: String) -> MenuBarCommand? {
        guard let (ext, command) = ExtensionRegistry.find(action), command.isMenuBar else { return nil }
        let item = MenuBarCommand(ext: ext, command: command, statusItem: !Settings.isTestRun) // tests: no real status items
        active[action] = item
        item.run("Background")
        return item
    }

    func activate(_ action: String) {
        guard let (ext, command) = ExtensionRegistry.find(action), command.isMenuBar else { return }
        ExtensionRegistry.setState(ext.name, Self.stateKey(command), "1")
        if active[action] == nil { start(action) }
    }

    func deactivate(_ action: String) {
        guard let (ext, command) = ExtensionRegistry.find(action) else { return }
        ExtensionRegistry.setState(ext.name, Self.stateKey(command), nil)
        active.removeValue(forKey: action)?.remove()
    }

    /// ↵ on a menu-bar command in root search: activate it, or refresh it if it's already there.
    func launchFromRoot(_ action: String) {
        if let item = active[action] {
            item.run("User")
            HUD.show("Refreshed \(item.command.title)")
        } else {
            activate(action)
            HUD.show("\(ExtensionRegistry.find(action)?.1.title ?? "Command") is in the menu bar")
        }
    }

    /// Root ⌘K actions for a command: Activate / Deactivate Menu Bar Command.
    static func paletteActions(for action: String) -> [PaletteAction] {
        guard let (ext, command) = ExtensionRegistry.find(action), command.isMenuBar else { return [] }
        if isActivated(ext, command) {
            return [PaletteAction(title: "Deactivate Menu Bar Command", shortcut: "") { ExtensionMenuBar.shared.deactivate(action) }]
        }
        return [PaletteAction(title: "Activate Menu Bar Command", shortcut: "") {
            ExtensionMenuBar.shared.activate(action)
            HUD.show("\(command.title) is in the menu bar")
        }]
    }
}

// MARK: - Background launches

/// launchCommand(type: Background): no-view commands run headless; menu-bar commands refresh if
/// they're active. View commands can't run in the background (Raycast refuses them too).
enum ExtensionBackground {
    private static var running: [ExtensionHost] = []

    /// Why `action` can't run in the background, or nil if it can.
    static func refusal(_ action: String) -> String? {
        guard let (ext, command) = ExtensionRegistry.find(action) else { return "\(action) isn't installed" }
        if command.isMenuBar { return nil }
        guard !command.isView else { return "\(command.title) is a view command and can't run in the background" }
        guard ExtensionRegistry.preferences(ext, command).missing.isEmpty else { return "\(command.title) needs its preferences set first" }
        return nil
    }

    /// Returns an error message for the caller, or nil if the command was started.
    static func run(_ action: String, _ options: ExtLaunchOptions) -> String? {
        if let refusal = refusal(action) { return refusal }
        guard let (ext, command) = ExtensionRegistry.find(action) else { return nil }
        if command.isMenuBar {
            ExtensionMenuBar.shared.active[action]?.run("Background") // not in the menu bar: nothing to refresh
            return nil
        }
        let host = ExtensionHost(extension: ext, command: command)
        host.launchOptions = options
        host.onFailure = { ExtensionHost.log("[\(action)] background: \($0)") }
        host.onToast = { text, _ in HUD.show(text) }
        host.start()
        running.removeAll { !$0.isRunning }
        running.append(host)
        return nil
    }
}
