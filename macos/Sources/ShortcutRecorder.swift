// Click-to-record hotkey field for Settings. Global hotkeys are suspended while recording so the
// current combination can be captured too.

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

struct ShortcutRecorder: View {
    static let functionKeys: Set<Int> = [kVK_F1, kVK_F2, kVK_F3, kVK_F4, kVK_F5, kVK_F6, kVK_F7, kVK_F8, kVK_F9, kVK_F10,
                                         kVK_F11, kVK_F12, kVK_F13, kVK_F14, kVK_F15, kVK_F16, kVK_F17, kVK_F18, kVK_F19, kVK_F20]
    @Binding var shortcut: Shortcut?
    var allowsNone = false
    /// Table style: plain text ("Record Hotkey" in grey) instead of a bordered button.
    var plain = false
    @State private var recording = false
    @State private var monitor: Any?

    var body: some View {
        HStack(spacing: 6) {
            if plain {
                Button(action: toggle) {
                    Text(recording ? "Type a shortcut…" : (shortcut?.label ?? "Record Hotkey"))
                        .foregroundStyle(recording ? Color.accentColor : shortcut == nil ? Color.secondary : Color.primary)
                        .padding(.horizontal, shortcut == nil || recording ? 0 : 6).padding(.vertical, 1)
                        .background(RoundedRectangle(cornerRadius: 4).fill(shortcut == nil || recording ? Color.clear : Color.primary.opacity(0.1)))
                }
                .buttonStyle(.plain)
            } else {
                Button(action: toggle) {
                    Text(recording ? "Type a shortcut…" : (shortcut?.label ?? "None"))
                        .frame(minWidth: 120)
                        .foregroundStyle(recording ? Color.accentColor : Color.primary)
                }
            }
            if allowsNone, shortcut != nil, !recording {
                Button { shortcut = nil } label: { Image(systemName: "xmark.circle.fill") }.buttonStyle(.borderless)
            }
        }
        .onDisappear(perform: stop)
    }

    private func toggle() { recording ? stop() : start() }

    private func start() {
        recording = true
        Hotkeys.shared.suspendAll()
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            if event.keyCode == UInt16(kVK_Escape) { stop(); return nil }
            let mods = KeyNames.carbonModifiers(event.modifierFlags.intersection([.command, .option, .control, .shift]))
            // F-key codes aren't contiguous (F1 is 122, F20 is 90): a range literal here trapped.
            let isFunctionKey = ShortcutRecorder.functionKeys.contains(Int(event.keyCode))
            // A global hotkey needs a modifier, except the F-keys.
            guard mods != 0 || isFunctionKey else { NSSound.beep(); return nil }
            shortcut = Shortcut(keyCode: UInt32(event.keyCode), modifiers: mods)
            stop()
            return nil
        }
    }

    private func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        if recording { Hotkeys.shared.resumeAll() }
        recording = false
    }
}
