// BetterPalette: menu-bar app entry point. Wires settings, hotkeys, providers and the palette.

import AppKit
import Combine

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    let palette = Palette()
    let settingsWindow = SettingsWindowController()
    let rates = CurrencyRates()
    private var statusItem: NSStatusItem?
    private var observers: Set<AnyCancellable> = []
    private var applied = Settings.shared.data

    func applicationWillTerminate(_ notification: Notification) { MCPHub.shared.stopAll() }

    func applicationDidFinishLaunching(_ notification: Notification) {
        palette.onOpenSettings = { [unowned self] in settingsWindow.show() }
        palette.onOpenSettingsPage = { [unowned self] in settingsWindow.show(page: $0) }
        DeepLinks.install(palette: palette, settings: settingsWindow)
        DistributedNotificationCenter.default().addObserver(forName: showNotification, object: nil, queue: .main) { [unowned self] _ in palette.show(mode: .root) }
        palette.onQuit = { NSApp.terminate(nil) }
        settingsWindow.summary = { [unowned self] in palette.indexSummary }
        settingsWindow.catalog = { [unowned self] in palette.commandCatalog }
        Onboarding.shared.onFinish = { [unowned self] in settingsWindow.show(page: .general) }
        palette.reloadIndexes()
        registerHotkeys()
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [unowned self] note in
            self.updateInhibit(note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)
        }
        updateInhibit(NSWorkspace.shared.frontmostApplication)
        updateStatusItem()
        if Settings.shared.data.clipboardHistory { ClipboardHistory.shared.start() }
        if Settings.shared.data.snippetExpansion { startExpander() }
        // Snippets are searchable from root: rebuild the index when they change (debounced while typing in Settings).
        SnippetStore.shared.$snippets.dropFirst().debounce(for: .seconds(0.6), scheduler: DispatchQueue.main).sink { [unowned self] _ in palette.reloadIndexes() }.store(in: &observers)
        rates.start { [unowned self] date, rates in palette.setRates(date: date, rates: rates) }
        SelfTest.runIfRequested(self)
        SandboxProbe.runIfRequested()
        SettingsSnapshot.runIfRequested(summary: { [unowned self] in palette.indexSummary }, catalog: { [unowned self] in palette.commandCatalog })
        OnboardingSnapshot.runIfRequested()
        // The import step shows Raycast's official icon; fetch it once, early.
        if !Settings.shared.data.onboardingDone { _ = RaycastImport.cachedIcon() }
        Onboarding.shared.showIfNeeded()
        Snapshot.runIfRequested(self)

        Settings.shared.$data.dropFirst().receive(on: DispatchQueue.main).sink { [unowned self] new in apply(new) }.store(in: &observers)
        // Rescan apps when something is installed or removed.
        NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.didMountNotification).sink { [unowned self] _ in palette.reloadIndexes() }.store(in: &observers)
    }

    private func apply(_ new: SettingsData) {
        let old = applied
        applied = new
        if new.hotkey != old.hotkey || new.clipboardHotkey != old.clipboardHotkey || new.commandHotkeys != old.commandHotkeys { registerHotkeys() }
        if new.paletteScale != old.paletteScale { palette.applyScale() }
        if new.hiddenApps != old.hiddenApps { palette.reloadIndexes() }
        if new.inhibitApps != old.inhibitApps { updateInhibit(NSWorkspace.shared.frontmostApplication, force: true) }
        if new.aliases != old.aliases { palette.applyAliases() }
        if new.showMenuBarIcon != old.showMenuBarIcon { updateStatusItem() }
        if new.defaultCurrency != old.defaultCurrency { palette.setDefaultCurrency(new.defaultCurrency) }
        if new.clipboardHistory != old.clipboardHistory { new.clipboardHistory ? ClipboardHistory.shared.start() : ClipboardHistory.shared.stop() }
        if new.snippetExpansion != old.snippetExpansion { new.snippetExpansion ? startExpander() : SnippetExpander.shared.stop() }
        if new.aiCommands != old.aiCommands || new.agents != old.agents || new.favorites != old.favorites || new.scriptsDirectory != old.scriptsDirectory { palette.reloadIndexes() }
        if new.bangs != old.bangs || new.systemSettings != old.systemSettings || new.windowCommands != old.windowCommands || new.systemCommands != old.systemCommands { palette.reloadIndexes() }
    }

    private func startExpander() {
        if !SnippetExpander.shared.start() {
            // Listen-only taps need Input Monitoring; this prompts once and opens the right pane.
            CGRequestListenEventAccess()
            HUD.show("Allow BetterPalette in Input Monitoring, then toggle expansion again")
        }
    }

    /// A VM or remote desktop in front: release every hotkey so ⌥Space & co. reach it, and pause snippets.
    private var inhibitedBy: String?

    private func updateInhibit(_ app: NSRunningApplication?, force: Bool = false) {
        let id = app?.bundleIdentifier
        let now = id.flatMap { Settings.shared.data.inhibitApps.contains($0) ? $0 : nil }
        guard force || now != inhibitedBy else { return }
        inhibitedBy = now
        SnippetExpander.inhibited = now != nil
        registerHotkeys()
    }

    /// Self-test: pretend Finder is a VM and check hotkeys are released, then restored.
    func inhibitSelfTest() -> String {
        guard let finder = NSWorkspace.shared.runningApplications.first(where: { $0.bundleIdentifier == "com.apple.finder" }) else { return "-" }
        let before = Hotkeys.shared.registeredCount
        Settings.shared.data.inhibitApps.append("com.apple.finder")
        updateInhibit(finder, force: true)
        let during = Hotkeys.shared.registeredCount
        let snippets = SnippetExpander.inhibited
        Settings.shared.data.inhibitApps.removeAll { $0 == "com.apple.finder" }
        updateInhibit(finder, force: true)
        return "\(before) → \(during) (snippets paused: \(snippets)) → \(Hotkeys.shared.registeredCount)"
    }

    private func registerHotkeys() {
        let s = Settings.shared.data
        if inhibitedBy != nil { Hotkeys.shared.unregisterAll(); updateStatusItem(); return }
        if !Hotkeys.shared.register(id: 1, s.hotkey, action: { [unowned self] _ in palette.primaryHotkey() }), ProcessInfo.processInfo.environment["BP_HOME"] == nil {
            HUD.show("\(s.hotkey.label) is taken by another app. Pick another in Settings")
        }
        Hotkeys.shared.register(id: 2, s.clipboardHistory ? s.clipboardHotkey : nil) { [unowned self] _ in palette.toggle(mode: .clipboard) }
        // Per-command hotkeys (Settings → Commands), ids 1000+.
        for id in UInt32(1000)..<UInt32(1000 + 200) { Hotkeys.shared.unregister(id: id) }
        for (i, (action, shortcut)) in s.commandHotkeys.sorted(by: { $0.key < $1.key }).prefix(200).enumerated() {
            Hotkeys.shared.register(id: 1000 + UInt32(i), shortcut) { [unowned self] _ in palette.runFromHotkey(action) }
        }
        updateStatusItem()
    }

    // MARK: Menu bar

    private func updateStatusItem() {
        guard Settings.shared.data.showMenuBarIcon else {
            if let item = statusItem { NSStatusBar.system.removeStatusItem(item) }
            statusItem = nil
            return
        }
        let item = statusItem ?? NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = Self.menuBarIcon()
        item.button?.toolTip = "BetterPalette (\(Settings.shared.data.hotkey.label))"
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        statusItem = item
    }

    /// An 18 pt template tile with the ⌘ knocked out: the same mark as the app icon, sized like
    /// the other menu-bar icons (SF "command.square" at default size read as tiny).
    static func menuBarIcon() -> NSImage {
        let size = NSSize(width: 18, height: 18)
        let image = NSImage(size: size, flipped: false) { rect in
            let tile = rect.insetBy(dx: 0.5, dy: 0.5)
            NSColor.black.setFill()
            NSBezierPath(roundedRect: tile, xRadius: 4.5, yRadius: 4.5).fill()
            if let glyph = NSImage(systemSymbolName: "command", accessibilityDescription: nil)?
                .withSymbolConfiguration(NSImage.SymbolConfiguration(pointSize: 11, weight: .bold)) {
                let g = glyph.size
                glyph.draw(in: NSRect(x: rect.midX - g.width / 2, y: rect.midY - g.height / 2, width: g.width, height: g.height),
                           from: .zero, operation: .destinationOut, fraction: 1)
            }
            return true
        }
        image.isTemplate = true
        image.accessibilityDescription = "BetterPalette"
        return image
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        let s = Settings.shared.data
        menu.addItem(withTitle: "Open BetterPalette    \(s.hotkey.label)", action: #selector(openPalette), keyEquivalent: "").target = self
        if s.clipboardHistory {
            menu.addItem(withTitle: "Clipboard History    \(s.clipboardHotkey?.label ?? "")", action: #selector(openClipboard), keyEquivalent: "").target = self
        }
        menu.addItem(.separator())
        let summary = palette.indexSummary
        let info = NSMenuItem(title: "\(summary["apps"] ?? 0) apps · \(summary["settings"] ?? 0) panes · \(summary["bangs"] ?? 0) bangs", action: nil, keyEquivalent: "")
        info.isEnabled = false
        menu.addItem(info)
        menu.addItem(withTitle: "Reload", action: #selector(reload), keyEquivalent: "r").target = self
        menu.addItem(withTitle: "Settings…", action: #selector(openSettings), keyEquivalent: ",").target = self
        menu.addItem(withTitle: "Welcome Tour…", action: #selector(openWelcome), keyEquivalent: "").target = self
        menu.addItem(.separator())
        menu.addItem(withTitle: "Quit BetterPalette", action: #selector(quit), keyEquivalent: "q").target = self
    }

    @objc private func openPalette() { palette.show(mode: .root) }
    @objc private func openClipboard() { palette.show(mode: .clipboard) }
    @objc private func openSettings() { settingsWindow.show() }
    @objc private func openWelcome() { Onboarding.shared.show() }
    @objc private func reload() { palette.reloadIndexes() }
    @objc private func quit() { NSApp.terminate(nil) }
}

// One instance only: a second launch (Finder, `open`, login item) hands off to the running one.
let showNotification = Notification.Name("dev.kobetools.betterpalette.show")
if !Settings.isTestRun, ProcessInfo.processInfo.environment["BP_HOME"] == nil,
   NSRunningApplication.runningApplications(withBundleIdentifier: Bundle.main.bundleIdentifier ?? "").contains(where: { $0.processIdentifier != getpid() }) {
    DistributedNotificationCenter.default().postNotificationName(showNotification, object: nil, userInfo: nil, deliverImmediately: true)
    exit(0)
}

let app = NSApplication.shared
app.setActivationPolicy(.accessory)
let delegate = AppDelegate()
app.delegate = delegate
app.run()
