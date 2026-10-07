// Global hotkeys through Carbon RegisterEventHotKey: no Accessibility or Input Monitoring needed. Hotkeys macOS
// refuses because another app has them (eventHotKeyExistsErr) are remembered for Settings' conflict list
// (HotkeyClashes.swift). Double-taps, lone taps and left/right chords are ModifierHotkeys.swift's.

import Carbon.HIToolbox
import Foundation

final class Hotkeys {
    static let shared = Hotkeys()

    private var refs: [UInt32: EventHotKeyRef] = [:]
    private var actions: [UInt32: (TimeInterval) -> Void] = [:]
    private var handlerInstalled = false
    private var shortcuts: [UInt32: Shortcut] = [:]
    private var suspended: [UInt32: (Shortcut, (TimeInterval) -> Void)] = [:]
    /// Shortcuts the last registration of found taken. Main thread.
    private(set) var refused: Set<Shortcut> = []
    static let refusedChanged = Notification.Name("dev.kobetools.betterpalette.hotkeys-refused")

    /// Registers (or replaces) hotkey `id`. Returns false if the combination is taken by another app.
    @discardableResult
    func register(id: UInt32, _ shortcut: Shortcut?, action: @escaping (TimeInterval) -> Void) -> Bool {
        installHandler()
        unregister(id: id)
        guard let shortcut else { return true }
        var ref: EventHotKeyRef?
        let hotKeyID = EventHotKeyID(signature: OSType(0x4250_414C), id: id) // "BPAL"
        let status = RegisterEventHotKey(shortcut.keyCode, shortcut.modifiers, hotKeyID, GetApplicationEventTarget(), 0, &ref)
        report(shortcut, taken: status == OSStatus(eventHotKeyExistsErr))
        guard status == noErr, let ref else { return false }
        refs[id] = ref
        actions[id] = action
        shortcuts[id] = shortcut
        return true
    }

    private func report(_ shortcut: Shortcut, taken: Bool) {
        let changed = taken ? refused.insert(shortcut).inserted : refused.remove(shortcut) != nil
        if changed { NotificationCenter.default.post(name: Self.refusedChanged, object: nil) }
    }

    func unregister(id: UInt32) {
        if let ref = refs.removeValue(forKey: id) { UnregisterEventHotKey(ref) }
        actions[id] = nil
        shortcuts[id] = nil
    }

    var registeredCount: Int { refs.count }

    func unregisterAll() { for id in Array(refs.keys) { unregister(id: id) } }

    /// Releases every hotkey (so a recorder can capture them) until `resumeAll`.
    func suspendAll() {
        for (id, shortcut) in shortcuts { if let action = actions[id] { suspended[id] = (shortcut, action) } }
        for id in Array(refs.keys) { unregister(id: id) }
    }

    func resumeAll() {
        let pending = suspended
        suspended = [:]
        for (id, (shortcut, action)) in pending where refs[id] == nil { register(id: id, shortcut, action: action) }
    }

    private func installHandler() {
        guard !handlerInstalled else { return }
        handlerInstalled = true
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
            var hotKeyID = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
                              MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID)
            let time = GetEventTime(event)
            Hotkeys.shared.actions[hotKeyID.id]?(time) // already on the main thread; no extra hop
            return noErr
        }, 1, &spec, nil, nil)
    }
}
