// Hotkey clashes (ROADMAP 5.10; port of windows/BetterPalette.Windows/HotkeyClashes.cs): two of BetterPalette's
// own global hotkeys set to keys one press sets off, and hotkeys macOS refused because another app holds them
// (RegisterEventHotKey returns eventHotKeyExistsErr; Hotkeys.swift reports it).
//
// The hotkeys are the palette's (`hotkey`), Clipboard History's (`clipboardHotkey`, while clipboard history is
// on), one per command (`commandHotkeys`), the monitor's in `modifierHotkeys` (ModifierHotkeys.swift: double-taps,
// lone taps, chords with a side; an entry there replaces the plain one with the same id) and `doubleTap` for the
// palette. They're compared as keys: "Right⌥+Space" overlaps ⌥Space (right ⌥ and Space set off both), and
// "Right⌘" overlaps "⌘ ⌘" (a lone tap is half a double-tap).

import Foundation

enum HotkeyClashes {
    static let mainID = "hotkey:main", clipboardID = "hotkey:clipboard", doubleTapID = "hotkey:double-tap"

    /// One hotkey BetterPalette watches for: whose it is (an id above or a command's action), its name for
    /// messages, the keys as the monitor sees them, and Carbon's form when it has one.
    struct Entry {
        let id: String
        let title: String
        let keys: ModifierHotkey
        let plain: Shortcut?
        let label: String
    }

    struct Problem: Equatable {
        let keys: String
        let message: String
    }

    /// Every hotkey these settings set, in the order they're registered (the first of two equal ones is the one
    /// that works). `titleOf` names a command by its action (nil: the action itself is shown).
    static func all(_ s: SettingsData, titleOf: (String) -> String? = { _ in nil }) -> [Entry] {
        var out: [Entry] = []
        func add(_ id: String, _ title: String) {
            guard let value = s.hotkeyValue(id), let keys = value.keys else { return }
            if case .plain(let p) = value { out.append(Entry(id: id, title: title, keys: keys, plain: p, label: value.label)) }
            else { out.append(Entry(id: id, title: title, keys: keys, plain: nil, label: value.label)) }
        }
        add(mainID, "Open BetterPalette")
        if let tap = ModifierHotkey.fromDoubleTap(s.doubleTap) { out.append(Entry(id: doubleTapID, title: "Open BetterPalette", keys: tap, plain: nil, label: tap.label)) }
        if s.clipboardHistory { add(clipboardID, "Clipboard History") }
        for action in Set(s.commandHotkeys.keys).union(s.modifierHotkeys.keys.filter { !$0.hasPrefix("hotkey:") }).sorted() {
            add(action, titleOf(action) ?? action)
        }
        return out
    }

    /// The name of the command these keys would also set off (other than `except`), or nil when they're free.
    static func owner(_ s: SettingsData, _ value: HotkeyValue, except: String?, titleOf: (String) -> String? = { _ in nil }) -> String? {
        guard let wanted = value.keys else { return nil }
        return all(s, titleOf: titleOf).first { command($0.id) != command(except) && $0.keys.overlaps(wanted) }?.title
    }

    /// Whose hotkey it is: the main hotkey and `doubleTap` both open the palette.
    private static func command(_ id: String?) -> String? { id == doubleTapID ? mainID : id }

    // MARK: Refused by macOS

    /// Everything wrong with these settings' hotkeys: the same keys on two commands (only the first registered
    /// works), overlaps, then keys macOS refused because something else has them.
    static func problems(_ s: SettingsData, refused: Set<Shortcut> = Hotkeys.shared.refused, titleOf: (String) -> String? = { _ in nil }) -> [Problem] {
        let all = all(s, titleOf: titleOf)
        var out: [Problem] = []
        var seen = Set<Int>()
        for (i, e) in all.enumerated() where !seen.contains(i) {
            var same = all.indices.filter { !seen.contains($0) && all[$0].keys.overlaps(e.keys) }
            seen.formUnion(same)
            if Set(same.map { command(all[$0].id) ?? "" }).count < 2 { same = [i] } // one command, twice: harmless
            if same.count > 1 && same.allSatisfy({ all[$0].label == e.label }) {
                let first = all[same[0]].title
                let others = same.dropFirst().map { all[$0].title }.joined(separator: ", ")
                out.append(Problem(keys: e.label, message: "\(e.label) is set for \(first) and \(others). Only \(first) gets it: give the other\(same.count > 2 ? "s" : "") different keys."))
            } else if same.count > 1 {
                let list = same.map { "\(all[$0].label) (\(all[$0].title))" }.joined(separator: ", ")
                out.append(Problem(keys: e.label, message: "\(list) overlap: one press sets off more than one. Give all but one of them different keys."))
            } else if let plain = e.plain, refused.contains(plain) {
                out.append(Problem(keys: e.label, message: "\(e.label) (\(e.title)) is in use by another app or by macOS, so it does nothing here. Pick other keys, or free them in that app."))
            }
        }
        return out
    }
}

extension SettingsData {
    /// A hotkey setting by id (HotkeyClashes' ids or a command's action): the monitor's entry if there is one,
    /// else the plain one.
    func hotkeyValue(_ id: String) -> HotkeyValue? {
        if let text = modifierHotkeys[id], ModifierHotkey.parse(text) != nil { return .special(text) }
        switch id {
        case HotkeyClashes.mainID: return .plain(hotkey)
        case HotkeyClashes.clipboardID: return clipboardHotkey.map { .plain($0) }
        default: return commandHotkeys[id].map { .plain($0) }
        }
    }

    /// Sets a hotkey by id: a plain value goes to Carbon's map and clears the monitor's entry, and the reverse.
    /// The palette always has a hotkey: nil there only clears a monitor entry.
    mutating func setHotkey(_ id: String, _ value: HotkeyValue?) {
        switch value {
        case .special(let text)?:
            modifierHotkeys[id] = text
            if id == HotkeyClashes.clipboardID { clipboardHotkey = nil } else if id != HotkeyClashes.mainID { commandHotkeys[id] = nil }
        case .plain(let s)?:
            modifierHotkeys[id] = nil
            switch id {
            case HotkeyClashes.mainID: hotkey = s
            case HotkeyClashes.clipboardID: clipboardHotkey = s
            default: commandHotkeys[id] = s
            }
        case nil:
            modifierHotkeys[id] = nil
            if id == HotkeyClashes.clipboardID { clipboardHotkey = nil } else if id != HotkeyClashes.mainID { commandHotkeys[id] = nil }
        }
    }

    /// The palette's hotkey as menus show it ("⌃⌥Space", "Right⌘").
    var mainHotkeyLabel: String { hotkeyValue(HotkeyClashes.mainID)?.label ?? hotkey.label }
}
