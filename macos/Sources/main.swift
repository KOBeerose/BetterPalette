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
        EditMenu.install(palette: palette.panel) // ⌘C ⌘V ⌘A ⌘Z in Settings and the other windows
        palette.onOpenSettings = { [unowned self] in settingsWindow.show() }
        palette.onOpenStore = { [unowned self] in settingsWindow.showStore() }
        palette.onStatusChange = { [unowned self] in updateStatusItem() }
        palette.onOpenSettingsPage = { [unowned self] in settingsWindow.show(page: $0) }
        DeepLinks.install(palette: palette, settings: settingsWindow)
        DistributedNotificationCenter.default().addObserver(forName: showNotification, object: nil, queue: .main) { [unowned self] _ in palette.show(mode: .root) }
        palette.onQuit = { NSApp.terminate(nil) }
        settingsWindow.summary = { [unowned self] in palette.indexSummary }
        settingsWindow.catalog = { [unowned self] in palette.commandCatalog }
        Exchange.catalog = { [unowned self] in palette.commandCatalog } // Raycast aliases and hotkeys find this Mac's commands
        CommandLookup.install { [unowned self] action in palette.rootIndex.everything.first { $0.action == action } }
        Onboarding.shared.onFinish = { [unowned self] in settingsWindow.show(page: .general) }
        // Installed, updated or uninstalled from Settings → Extensions: index the new set of commands.
        ExtensionStore.onInstalledChange = { [unowned self] in palette.reloadIndexes() }
        palette.reloadIndexes()
        // Clash messages name commands as search shows them ("already the hotkey for Safari").
        let extensionTitle = HotkeyClashes.titleOf
        HotkeyClashes.titleOf = { [unowned self] action in palette.commandCatalog.first { $0.action == action }?.title ?? extensionTitle(action) }
        registerHotkeys()
        // Script commands appear, change and go as their files do (FSEvents; test runs watch their own folders).
        ScriptWatcher.shared.onChange = { [unowned self] in palette.reloadScriptsIfChanged() }
        ScriptWatcher.shared.watch(ScriptCommands.directories)
        // And apps installed or removed while running, without a restart (AppWatcher).
        AppWatcher.shared.onChange = { [unowned self] in palette.reloadIndexes() }
        if !Settings.isTestRun { AppWatcher.shared.start() }
        if !Settings.isTestRun { AutoQuit.shared.start() }
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [unowned self] note in
            self.updateInhibit(note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)
        }
        updateInhibit(NSWorkspace.shared.frontmostApplication)
        updateStatusItem()
        if Settings.shared.data.clipboardHistory { ClipboardHistory.shared.start() }
        // A typed keyword whose snippet has {argument}s: the palette asks for them, then pastes.
        SnippetExpander.shared.onNeedsArguments = { [unowned self] s, suffix in palette.insertSnippet(s, suffix: suffix, restoreClipboard: true) }
        if Settings.shared.data.snippetExpansion { startExpander() }
        // Snippets are searchable from root: rebuild the index when they change (debounced while typing in Settings).
        SnippetStore.shared.$snippets.dropFirst().debounce(for: .seconds(0.6), scheduler: DispatchQueue.main).sink { [unowned self] _ in palette.reloadIndexes() }.store(in: &observers)
        // Quicklinks too (an import, Save as Quicklink, Settings → Quicklinks), the same way.
        Settings.shared.$data.map(\.quicklinks).removeDuplicates().dropFirst().debounce(for: .seconds(0.6), scheduler: DispatchQueue.main)
            .sink { [unowned self] _ in palette.reloadIndexes() }.store(in: &observers)
        rates.start { [unowned self] date, rates in palette.setRates(date: date, rates: rates) }
        // System proxy and corporate CAs for extensions' Node, ready before the first one runs (off the main thread).
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { if !ExtensionRegistry.installed.isEmpty { CorporateNetwork.refresh() } }
        SelfTest.runIfRequested(self)
        PerfLive.runIfRequested(palette)
        SandboxProbe.runIfRequested()
        ManagedTest.runIfRequested()
        SettingsPassthroughTest.runIfRequested()
        SettingsSnapshot.runIfRequested(summary: { [unowned self] in palette.indexSummary }, catalog: { [unowned self] in palette.commandCatalog })
        SettingsPerf.runIfRequested(summary: { [unowned self] in palette.indexSummary }, catalog: { [unowned self] in palette.commandCatalog })
        StoreTest.runIfRequested()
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
        if new.hotkey != old.hotkey || new.clipboardHotkey != old.clipboardHotkey || new.commandHotkeys != old.commandHotkeys
            || new.modifierHotkeys != old.modifierHotkeys || new.doubleTap != old.doubleTap || new.clipboardHistory != old.clipboardHistory { registerHotkeys() }
        if new.paletteScale != old.paletteScale { palette.applyScale() }
        if new.hiddenApps != old.hiddenApps { palette.reloadIndexes() }
        if new.disabledCommands != old.disabledCommands { palette.rootIndex.setHidden(Set(new.disabledCommands)) }
        if new.inhibitApps != old.inhibitApps { updateInhibit(NSWorkspace.shared.frontmostApplication, force: true) }
        if new.aliases != old.aliases { palette.applyAliases() }
        if new.showMenuBarIcon != old.showMenuBarIcon { updateStatusItem() }
        if new.defaultCurrency != old.defaultCurrency { palette.setDefaultCurrency(new.defaultCurrency) }
        if new.clipboardHistory != old.clipboardHistory { new.clipboardHistory ? ClipboardHistory.shared.start() : ClipboardHistory.shared.stop() }
        if new.clipboardRetentionDays != old.clipboardRetentionDays || new.clipboardKeepForever != old.clipboardKeepForever { ClipboardHistory.shared.prune() }
        if new.clipboardOcr != old.clipboardOcr { ClipboardHistory.shared.recognizeWhenIdle() } // images copied while it was off
        if new.snippetExpansion != old.snippetExpansion { new.snippetExpansion ? startExpander() : SnippetExpander.shared.stop() }
        if new.aiCommands != old.aiCommands || new.agents != old.agents || new.customLayouts != old.customLayouts || new.favorites != old.favorites || new.scriptsDirectory != old.scriptsDirectory
            || new.scriptsDirectories != old.scriptsDirectories { palette.reloadIndexes() }
        if new.scriptsDirectory != old.scriptsDirectory || new.scriptsDirectories != old.scriptsDirectories { ScriptWatcher.shared.watch(ScriptCommands.directories) }
        if new.hiddenCalendars != old.hiddenCalendars, !Settings.isTestRun { CalendarAgenda.shared.refresh() }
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

    /// Carbon takes the plain hotkeys; double-taps, lone taps and left/right chords (`modifierHotkeys`, `doubleTap`)
    /// go to the monitor (ModifierHotkeys.swift). An entry there replaces the plain hotkey with the same id.
    private func registerHotkeys() {
        let s = Settings.shared.data
        ModifierHotkeyMonitor.shared.setInhibited(inhibitedBy != nil)
        if inhibitedBy != nil { Hotkeys.shared.unregisterAll(); updateStatusItem(); return }
        let monitored = s.modifierHotkeys.filter { ModifierHotkey.parse($0.value) != nil }
        let openPalette: () -> Void = { [unowned self] in _ = Onboarding.shared.hotkeyPressed(); palette.primaryHotkey() }
        if monitored[HotkeyClashes.mainID] != nil { Hotkeys.shared.unregister(id: 1) }
        else if !Hotkeys.shared.register(id: 1, s.hotkey, action: { _ in openPalette() }), ProcessInfo.processInfo.environment["BP_HOME"] == nil {
            HUD.show("\(s.hotkey.label) is taken by another app. Pick another in Settings")
        }
        Hotkeys.shared.register(id: 2, s.clipboardHistory && monitored[HotkeyClashes.clipboardID] == nil ? s.clipboardHotkey : nil) { [unowned self] _ in palette.toggle(mode: .clipboard) }
        // Per-command hotkeys (Settings → Commands), ids 1000+.
        for id in UInt32(1000)..<UInt32(1000 + 200) { Hotkeys.shared.unregister(id: id) }
        for (i, (action, shortcut)) in s.commandHotkeys.filter({ monitored[$0.key] == nil }).sorted(by: { $0.key < $1.key }).prefix(200).enumerated() {
            Hotkeys.shared.register(id: 1000 + UInt32(i), shortcut) { [unowned self] _ in palette.runFromHotkey(action) }
        }
        // The monitor's, in the same order (the first of two equal ones wins). Each checks the VM pause again:
        // a press can land between the app switch and the pause.
        var bindings: [(ModifierHotkey, () -> Void)] = []
        func bind(_ keys: ModifierHotkey?, _ fire: @escaping () -> Void) {
            if let keys { bindings.append((keys, { [weak self] in if self?.inhibitedBy == nil { fire() } })) }
        }
        bind(monitored[HotkeyClashes.mainID].flatMap(ModifierHotkey.parse), openPalette)
        bind(ModifierHotkey.fromDoubleTap(s.doubleTap)) { [unowned self] in palette.primaryHotkey() }
        if s.clipboardHistory { bind(monitored[HotkeyClashes.clipboardID].flatMap(ModifierHotkey.parse)) { [unowned self] in palette.toggle(mode: .clipboard) } }
        for (action, text) in monitored.filter({ !$0.key.hasPrefix("hotkey:") }).sorted(by: { $0.key < $1.key }) {
            bind(ModifierHotkey.parse(text)) { [unowned self] in palette.runFromHotkey(action) }
        }
        ModifierHotkeyMonitor.shared.configure(bindings)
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
        item.button?.appearsDisabled = false
        item.button?.title = ""
        if Caffeinate.isOn { item.length = NSStatusItem.variableLength; item.button?.title = "☕"; item.button?.imagePosition = .imageLeft } else { item.length = NSStatusItem.squareLength }
        item.button?.toolTip = "BetterPalette (\(Settings.shared.data.mainHotkeyLabel))"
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
        menu.addItem(withTitle: "Open BetterPalette    \(s.mainHotkeyLabel)", action: #selector(openPalette), keyEquivalent: "").target = self
        if s.clipboardHistory {
            menu.addItem(withTitle: "Clipboard History    \(s.hotkeyValue(HotkeyClashes.clipboardID)?.label ?? "")", action: #selector(openClipboard), keyEquivalent: "").target = self
        }
        // Quick access: the next meeting, recent copies, Caffeinate.
        if CalendarAgenda.shared.authorized, let next = CalendarAgenda.shared.next() {
            menu.addItem(.separator())
            let item = NSMenuItem(title: "\(next.meetingURL != nil ? "Join " : "")\(next.title) · \(CalendarAgenda.timeLabel(next))", action: #selector(joinNext(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = next.meetingURL
            item.isEnabled = next.meetingURL != nil
            menu.addItem(item)
        }
        if s.clipboardHistory {
            let clips = ClipboardHistory.shared.items(limit: 6).filter { $0.kind != .image }
            if !clips.isEmpty {
                let sub = NSMenu()
                for c in clips {
                    let line = c.text.trimmingCharacters(in: .whitespacesAndNewlines).split(separator: "\n").first.map(String.init) ?? ""
                    let item = NSMenuItem(title: String(line.prefix(50)), action: #selector(copyClip(_:)), keyEquivalent: "")
                    item.target = self
                    item.representedObject = NSNumber(value: c.id)
                    sub.addItem(item)
                }
                let parent = NSMenuItem(title: "Recent Copies", action: nil, keyEquivalent: "")
                parent.submenu = sub
                menu.addItem(parent)
            }
        }
        let caffeinate = NSMenuItem(title: "Caffeinate", action: #selector(toggleCaffeinate), keyEquivalent: "")
        caffeinate.target = self
        caffeinate.state = Caffeinate.isOn ? .on : .off
        menu.addItem(caffeinate)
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
    @objc private func joinNext(_ sender: NSMenuItem) { if let url = sender.representedObject as? URL { NSWorkspace.shared.open(url) } }
    @objc private func copyClip(_ sender: NSMenuItem) {
        guard let id = (sender.representedObject as? NSNumber)?.int64Value, let c = ClipboardHistory.shared.items(limit: 50).first(where: { $0.id == id }) else { return }
        ClipboardHistory.shared.copy(c)
        HUD.show("Copied to clipboard")
    }
    @objc private func toggleCaffeinate() { HUD.show(Caffeinate.toggle() ? "☕ Caffeinated: the Mac stays awake" : "Caffeinate off"); updateStatusItem() }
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
