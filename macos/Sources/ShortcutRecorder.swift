// Click-to-record hotkey field for Settings. Every global hotkey (Carbon's and the monitor's) is suspended while
// recording, so the current combination can be captured too. Besides chords it records double-taps ("⌘ ⌘"),
// lone right-hand taps ("Right⌘") and chords with a right-hand modifier ("Right⌥+Space"): HotkeyRecording's
// rules (ModifierHotkeys.swift), shared with the extension pages' HotkeyBoxView. Keys another BetterPalette
// command already has are refused, naming it (HotkeyClashes.swift), and recording goes on.

import AppKit
import Carbon.HIToolbox
import SwiftUI

enum KeyNames {
    private static let special: [Int: String] = [
        kVK_Space: "Space", kVK_Return: "↩", kVK_Tab: "⇥", kVK_Delete: "⌫", kVK_ForwardDelete: "⌦", kVK_Escape: "⎋",
        kVK_LeftArrow: "←", kVK_RightArrow: "→", kVK_UpArrow: "↑", kVK_DownArrow: "↓", kVK_Home: "↖", kVK_End: "↘",
        kVK_PageUp: "⇞", kVK_PageDown: "⇟", kVK_F1: "F1", kVK_F2: "F2", kVK_F3: "F3", kVK_F4: "F4", kVK_F5: "F5", kVK_F6: "F6",
        kVK_F7: "F7", kVK_F8: "F8", kVK_F9: "F9", kVK_F10: "F10", kVK_F11: "F11", kVK_F12: "F12", kVK_F13: "F13", kVK_F14: "F14",
        kVK_F15: "F15", kVK_F16: "F16", kVK_F17: "F17", kVK_F18: "F18", kVK_F19: "F19",
    ]

    /// The character the key produces on the current keyboard layout (so AZERTY shows A, not Q).
    static func name(_ keyCode: UInt32) -> String {
        if let s = special[Int(keyCode)] { return s }
        guard let source = TISCopyCurrentKeyboardLayoutInputSource()?.takeRetainedValue(),
              let ptr = TISGetInputSourceProperty(source, kTISPropertyUnicodeKeyLayoutData) else { return "#\(keyCode)" }
        let data = Unmanaged<CFData>.fromOpaque(ptr).takeUnretainedValue() as Data
        return data.withUnsafeBytes { raw -> String in
            guard let layout = raw.baseAddress?.assumingMemoryBound(to: UCKeyboardLayout.self) else { return "#\(keyCode)" }
            var dead: UInt32 = 0
            var chars = [UniChar](repeating: 0, count: 4)
            var length = 0
            let status = UCKeyTranslate(layout, UInt16(keyCode), UInt16(kUCKeyActionDisplay), 0, UInt32(LMGetKbdType()),
                                        OptionBits(kUCKeyTranslateNoDeadKeysBit), &dead, chars.count, &length, &chars)
            guard status == noErr, length > 0 else { return "#\(keyCode)" }
            return String(utf16CodeUnits: chars, count: length).uppercased()
        }
    }

    static func carbonModifiers(_ flags: NSEvent.ModifierFlags) -> UInt32 {
        var m: UInt32 = 0
        if flags.contains(.command) { m |= UInt32(cmdKey) }
        if flags.contains(.option) { m |= UInt32(optionKey) }
        if flags.contains(.control) { m |= UInt32(controlKey) }
        if flags.contains(.shift) { m |= UInt32(shiftKey) }
        return m
    }
}

/// The key handling every hotkey box shares: a local monitor while recording, HotkeyRecording's rules, a timer
/// that turns a lone right-hand tap into "Right⌘" once no second tap comes, and the global hotkeys suspended.
final class HotkeyRecorderEngine {
    /// Off: sided keys record as plain chords and taps record nothing (the welcome tour's box).
    var allowsModifierHotkeys = true
    /// Recorded keys; return false to refuse them (another command has them) and keep recording.
    var onRecord: (HotkeyValue) -> Bool = { _ in true }
    /// ⌫ or ⌦ alone; nil: they're keys like any other (and need a modifier).
    var onDelete: (() -> Void)?
    /// Recording ended without keys (⎋, a click elsewhere, `stop()`).
    var onStop: () -> Void = {}
    /// "Right⌘" while waiting to see if a second tap makes it a double-tap; nil when that's over.
    var onPending: (String?) -> Void = { _ in }
    /// Clicks while recording (the box stops on a click outside itself).
    var onMouseDown: ((NSEvent) -> Void)?
    private(set) var isRecording = false
    private var monitor: Any?
    private var state = HotkeyRecording()
    private var timer: Timer?

    func start() {
        guard !isRecording else { return }
        isRecording = true
        state.reset()
        Hotkeys.shared.suspendAll()
        ModifierHotkeyMonitor.shared.setRecording(true)
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .flagsChanged, .leftMouseDown]) { [weak self] event in
            guard let self else { return event }
            return self.handle(event)
        }
    }

    func stop() {
        guard isRecording else { return }
        end()
        onStop()
    }

    private func end() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        timer?.invalidate()
        timer = nil
        isRecording = false
        Hotkeys.shared.resumeAll()
        ModifierHotkeyMonitor.shared.setRecording(false)
        onPending(nil)
    }

    /// One event while recording (the local monitor's; the self-test feeds synthetic ones).
    func handle(_ event: NSEvent) -> NSEvent? {
        switch event.type {
        case .leftMouseDown:
            onMouseDown?(event)
            return event
        case .flagsChanged:
            guard allowsModifierHotkeys else { return event }
            let side = ModifierSides.of(keyCode: Int(event.keyCode))
            let held = ModifierSides.held(rawFlags: UInt64(event.modifierFlags.rawValue))
            timer?.invalidate()
            if let value = state.modifier(keyCode: Int(event.keyCode), down: side != 0 && held & side != 0, at: event.timestamp) {
                deliver(value)
            } else if state.pendingTap != 0 {
                onPending(ModifierSides.name(state.pendingTap))
                timer = Timer.scheduledTimer(withTimeInterval: 0.42, repeats: false) { [weak self] _ in
                    guard let self, let value = self.state.expire(at: ProcessInfo.processInfo.systemUptime) else { return }
                    self.deliver(value)
                }
            } else {
                onPending(nil)
            }
            return event // the app keeps its own view of the modifiers
        default:
            var held = ModifierSides.held(rawFlags: UInt64(event.modifierFlags.rawValue))
            if !allowsModifierHotkeys { held = Self.eitherSide(held) }
            timer?.invalidate()
            onPending(nil)
            switch Int(event.keyCode) {
            case kVK_Escape where held == 0: stop(); return nil
            case kVK_Delete where held == 0 && onDelete != nil, kVK_ForwardDelete where held == 0 && onDelete != nil:
                end()
                onDelete?()
                return nil
            default:
                guard let value = state.key(keyCode: Int(event.keyCode), heldNow: held) else { Self.beep(); return nil }
                deliver(value)
                return nil
            }
        }
    }

    private func deliver(_ value: HotkeyValue) {
        if onRecord(value) { end(); return }
        state.reset()
        Self.beep()
    }

    /// Keys that can't be a hotkey, or are refused (silent in test runs, which feed synthetic ones).
    private static func beep() { if !Settings.isTestRun { NSSound.beep() } }

    /// Right-only modifiers as left ones (a plain chord).
    private static func eitherSide(_ held: UInt8) -> UInt8 {
        var out: UInt8 = 0
        for c in 0..<4 where (held >> (2 * c)) & 3 != 0 { out |= 1 << (2 * c) }
        return out
    }
}

extension HotkeyClashes {
    /// A command's name for "already the hotkey for…" (main.swift sets it from the palette's catalog).
    static var titleOf: (String) -> String? = { action in
        guard action.hasPrefix("ext:") else { return nil }
        for ext in ExtensionRegistry.installed {
            if let c = ext.commands.first(where: { ExtensionRegistry.action(ext, $0) == action }) { return c.title }
        }
        return nil
    }

    /// Who else has these keys (nil: they're free for `id`), for the recorders.
    static func taken(_ value: HotkeyValue, by id: String) -> String? {
        owner(Settings.shared.data, value, except: id, titleOf: titleOf)
    }
}

struct ShortcutRecorder: View {
    static let functionKeys: Set<Int> = [kVK_F1, kVK_F2, kVK_F3, kVK_F4, kVK_F5, kVK_F6, kVK_F7, kVK_F8, kVK_F9, kVK_F10,
                                         kVK_F11, kVK_F12, kVK_F13, kVK_F14, kVK_F15, kVK_F16, kVK_F17, kVK_F18, kVK_F19, kVK_F20]
    /// Whose hotkey this is (HotkeyClashes' ids or a command's action): the recorder refuses other commands' keys.
    let id: String
    @Binding var value: HotkeyValue?
    var allowsNone = false
    /// Table style: plain text ("Record Hotkey" in grey) instead of a bordered button.
    var plain = false
    var allowsModifierHotkeys = true
    @State private var recording = false
    /// While recording: a pending lone tap ("Right⌘…") or why the last keys were refused.
    @State private var note: String?
    @State private var engine = HotkeyRecorderEngine()

    private var idle: String { value?.label ?? (plain ? "Record Hotkey" : "None") }
    private var live: String { note ?? "Type a shortcut…" }

    var body: some View {
        HStack(spacing: 6) {
            if plain {
                Button(action: toggle) {
                    Text(recording ? live : idle)
                        .foregroundStyle(recording ? (note?.hasPrefix("Used by") == true ? Color.orange : Color.accentColor) : value == nil ? Color.secondary : Color.primary)
                        .lineLimit(1)
                        .padding(.horizontal, value == nil || recording ? 0 : 6).padding(.vertical, 1)
                        .background(RoundedRectangle(cornerRadius: 4).fill(value == nil || recording ? Color.clear : Color.primary.opacity(0.1)))
                }
                .buttonStyle(.plain)
            } else {
                Button(action: toggle) {
                    Text(recording ? live : idle)
                        .lineLimit(1)
                        .frame(minWidth: 120)
                        .foregroundStyle(recording ? (note?.hasPrefix("Used by") == true ? Color.orange : Color.accentColor) : Color.primary)
                }
            }
            if allowsNone, value != nil, !recording {
                Button { value = nil } label: { Image(systemName: "xmark.circle.fill") }.buttonStyle(.borderless)
            }
        }
        .help(allowsModifierHotkeys ? "Click, then press the keys. Tap a modifier twice for a double-tap (⌘ ⌘); tap a right-hand one once for a lone tap (Right⌘); hold a right-hand one for a left/right hotkey (Right⌥ Space). ⎋ cancels." : "Click, then press the keys. ⎋ cancels.")
        .onDisappear { engine.stop() }
    }

    private func toggle() { recording ? engine.stop() : start() }

    private func start() {
        engine.allowsModifierHotkeys = allowsModifierHotkeys
        engine.onDelete = allowsNone ? { recording = false; note = nil; value = nil } : nil
        engine.onStop = { recording = false; note = nil }
        engine.onPending = { pending in
            if let pending { note = "\(pending)… tap again for \(pending) \(pending)" } else if note?.hasPrefix("Used by") != true { note = nil }
        }
        engine.onRecord = { v in
            if let owner = HotkeyClashes.taken(v, by: id) {
                note = "Used by \(owner)"
                return false
            }
            recording = false
            note = nil
            value = v
            return true
        }
        note = nil
        recording = true
        engine.start()
    }
}

/// Settings → General: "Shortcut conflicts", shown only when there are some (HotkeyClashes.problems): the same
/// keys on two commands, overlaps, and hotkeys macOS refused.
struct HotkeyConflictsSection: View {
    @ObservedObject var settings = Settings.shared
    @State private var refusedChanges = 0 // redraws when Hotkeys reports a refusal

    var body: some View {
        let problems = HotkeyClashes.problems(settings.data, titleOf: HotkeyClashes.titleOf)
        Group {
            if !problems.isEmpty {
                Section("Shortcut conflicts") {
                    ForEach(problems, id: \.message) { p in
                        Label { Text(verbatim: p.message).fixedSize(horizontal: false, vertical: true) } icon: {
                            Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                        }
                    }
                    Hint("Change them here or in Commands & Hotkeys.")
                }
            }
        }
        .id(refusedChanges)
        .onReceive(NotificationCenter.default.publisher(for: Hotkeys.refusedChanged)) { _ in refusedChanges += 1 }
    }
}

/// Under the hotkeys: what double-taps and left/right hotkeys need, when one is set and macOS hasn't allowed it.
/// Reads the permissions only (AXIsProcessTrusted, CGPreflightListenEventAccess): it never asks for them.
struct MonitorPermissionNote: View {
    @ObservedObject var settings: Settings

    var body: some View {
        let s = settings.data
        let set = s.modifierHotkeys.values.compactMap(ModifierHotkey.parse)
        let needed = !set.isEmpty || ModifierHotkey.fromDoubleTap(s.doubleTap) != nil
        if needed && !AXIsProcessTrusted() {
            let listens = CGPreflightListenEventAccess()
            if !listens || set.contains(where: { $0.kind == .chord }) {
                HStack(alignment: .firstTextBaseline) {
                    Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                    Text(verbatim: listens
                         ? "Left/right hotkeys also reach the app in front until BetterPalette has Accessibility."
                         : "Double-taps and left/right hotkeys need Accessibility (or Input Monitoring) to see the keys.")
                        .font(.callout).fixedSize(horizontal: false, vertical: true)
                    Spacer()
                    Button("Open Settings") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
                    }
                }
            }
        }
    }
}

extension Settings {
    /// A hotkey setting by id for a recorder (SettingsData.hotkeyValue / setHotkey).
    func hotkeyBinding(_ id: String) -> Binding<HotkeyValue?> {
        Binding(get: { self.data.hotkeyValue(id) }, set: { value in if self.data.hotkeyValue(id) != value { self.data.setHotkey(id, value) } })
    }
}
