// Double-tap a modifier (⌘⌘, ⌥⌥, ⇧⇧, ⌃⌃) to open the palette, like Raycast's double-tap hotkeys: the
// `doubleTap` setting (Settings → General), off by default. Since 2026-10-07 it's one of the monitor's hotkeys
// (ModifierHotkeys.swift), which also serves per-command double-taps, lone right-hand taps and left/right
// chords; a tap is the modifier alone down and up within 0.3 s, two taps within 0.4 s fire.

import AppKit

enum DoubleTap {
    enum Key: String, CaseIterable, Identifiable {
        case none = "", command, option, shift, control
        var id: String { rawValue }
        var label: String {
            switch self {
            case .none: "Off"
            case .command: "⌘ ⌘"
            case .option: "⌥ ⌥"
            case .shift: "⇧ ⇧"
            case .control: "⌃ ⌃"
            }
        }
    }
}
