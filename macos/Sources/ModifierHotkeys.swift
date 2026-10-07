// Hotkeys Carbon's RegisterEventHotKey can't express (ROADMAP 5.10), for any hotkey setting (the palette's,
// Clipboard History's and every command's) plus `doubleTap` for the palette:
// - a double-tap of a modifier: "Cmd Cmd" (either side), "RightOption RightOption" (that side only);
// - a lone tap of one side's modifier: "RightCmd" (a lone tap of either ⌘ would fire on every ⌘ you let go of);
// - a chord with a side: "RightOption+Space", "LeftCtrl+Shift+K" (the other side's chord stays the app's).
// A tap is the modifier alone going down and up within 0.3 s with no other key, click or modifier in between;
// two taps within 0.4 s are a double-tap (the timings DoubleTap.swift always used).
//
// The grammar is Windows' (windows/BetterPalette.Windows/Native/KeyHook.cs) with the Mac's modifier names.
// Stored text is canonical: modifiers in ⌃⌥⇧⌘ order as `Ctrl`, `Option`, `Shift`, `Cmd`, each optionally
// prefixed `Left`/`Right`, then the key by its US-layout name (`Space`, `K`, `F12`, `Return`, `Left`, `-`, or
// `#<key code>`). Parsing is lenient: `control`, `opt`/`alt`, `command`, the glyphs ⌃⌥⇧⌘, `R`/`L` prefixes
// ("rcmd") and any case. Labels use glyphs: "⌘ ⌘", "Right⌥ Right⌥", "Right⌘", "Right⌥+Space".
// They live in `modifierHotkeys` (Settings.swift); plain hotkeys stay Carbon's `{keyCode, modifiers}`.
//
// One CGEventTap serves them all (ModifierHotkeyMonitor), on its own thread with its own run loop so a busy main
// thread never delays anyone's typing, installed only while at least one is set. Carbon hotkeys can't tell left
// from right, so a sided chord needs the tap too. The callback reads the key code, the flags' device-dependent
// side bits (NX_DEVICERCMDKEYMASK and friends) and the time: a few bit operations, no allocation, no text kept.
// It swallows only a sided chord's own key (down and up) when that chord fires; everything else passes.
// Permissions: an active tap needs Accessibility (already asked for pasting); with only Input Monitoring the tap
// listens (sided chords then also reach the app in front); with neither nothing is installed and Settings says
// so. The monitor never asks for either, and never runs in test runs (the matcher is tested with synthetic events).

import AppKit
import Carbon.HIToolbox
import os

/// Two bits per modifier, in the order ⌃⌥⇧⌘ (Windows: Ctrl, Alt, Shift, Win), left bit then right bit. For a
/// chord: both bits = either side, one bit = that side only, none = not held. For a tap: the modifier's bits.
enum ModifierSides {
    static let leftControl: UInt8 = 1, rightControl: UInt8 = 2, leftOption: UInt8 = 4, rightOption: UInt8 = 8
    static let leftShift: UInt8 = 16, rightShift: UInt8 = 32, leftCommand: UInt8 = 64, rightCommand: UInt8 = 128
    static let control = leftControl | rightControl, option = leftOption | rightOption
    static let shift = leftShift | rightShift, command = leftCommand | rightCommand
    static let right = rightControl | rightOption | rightShift | rightCommand
    static let glyphs = ["⌃", "⌥", "⇧", "⌘"]
    static let words = ["Ctrl", "Option", "Shift", "Cmd"]

    /// The side bit of a modifier's key code (flagsChanged events carry it), or 0 (not a modifier, or fn / Caps Lock).
    static func of(keyCode: Int) -> UInt8 {
        switch keyCode {
        case kVK_Control: leftControl
        case kVK_RightControl: rightControl
        case kVK_Option: leftOption
        case kVK_RightOption: rightOption
        case kVK_Shift: leftShift
        case kVK_RightShift: rightShift
        case kVK_Command: leftCommand
        case kVK_RightCommand: rightCommand
        default: 0
        }
    }

    // IOLLEvent.h's device-dependent bits, in CGEventFlags / NSEvent.ModifierFlags raw values.
    private static let device: [(UInt64, UInt8)] = [
        (0x0001, leftControl), (0x2000, rightControl), (0x0020, leftOption), (0x0040, rightOption),
        (0x0002, leftShift), (0x0004, rightShift), (0x0008, leftCommand), (0x0010, rightCommand),
    ]
    // The device-independent ones (NX_CONTROLMASK…), for events that carry no side (some synthetic input).
    private static let either: [(UInt64, UInt8)] = [(0x40000, control), (0x80000, option), (0x20000, shift), (0x100000, command)]

    /// The modifiers held in these raw flags, as side bits. A modifier the flags say is down with no side bit
    /// (synthetic events) counts as left, as Windows counts its unsided codes.
    static func held(rawFlags raw: UInt64) -> UInt8 {
        var bits: UInt8 = 0
        for (mask, bit) in device where raw & mask != 0 { bits |= bit }
        for (mask, both) in either where raw & mask != 0 && bits & both == 0 { bits |= both & (leftControl | leftOption | leftShift | leftCommand) }
        return bits
    }

    /// "Right⌥", "⌘", "Left⇧" for one modifier's bits (`words`: "RightOption", "Cmd").
    static func name(_ bits: UInt8, words useWords: Bool = false) -> String {
        for c in 0..<4 {
            let b = (bits >> (2 * c)) & 3
            if b != 0 { return (b == 1 ? "Left" : b == 2 ? "Right" : "") + (useWords ? words[c] : glyphs[c]) }
        }
        return ""
    }

    static func category(_ bits: UInt8) -> Int { bits <= 3 ? 0 : bits <= 15 ? 1 : bits <= 63 ? 2 : 3 }
    static func mask(_ bits: UInt8) -> UInt8 { 3 << (2 * category(bits)) }
    static func isEither(_ bits: UInt8) -> Bool { bits == mask(bits) }

    /// One modifier word ("RightOption", "rcmd", "⌘", "left⌥"): the bits it stands for, or 0.
    static func parse(_ word: String) -> UInt8 {
        var w = word.lowercased()
        var side: UInt8 = 3
        if w.hasPrefix("left") { side = 1; w.removeFirst(4) } else if w.hasPrefix("right") { side = 2; w.removeFirst(5) }
        else if w.count > 1, let first = w.first, first == "l" || first == "r", category(String(w.dropFirst())) != nil {
            side = first == "l" ? 1 : 2
            w.removeFirst()
        }
        guard let c = category(w) else { return 0 }
        return side << (2 * c)
    }

    private static func category(_ name: String) -> Int? {
        switch name {
        case "ctrl", "control", "⌃": 0
        case "opt", "option", "alt", "⌥": 1
        case "shift", "⇧": 2
        case "cmd", "command", "⌘": 3
        default: nil
        }
    }
}

/// Key names for settings text, by US-layout key code: the same text on every layout (the label shows the
/// layout's own character, KeyNames.name).
enum KeyCodeNames {
    static let table: [(String, Int)] = [
        ("A", kVK_ANSI_A), ("B", kVK_ANSI_B), ("C", kVK_ANSI_C), ("D", kVK_ANSI_D), ("E", kVK_ANSI_E), ("F", kVK_ANSI_F), ("G", kVK_ANSI_G),
        ("H", kVK_ANSI_H), ("I", kVK_ANSI_I), ("J", kVK_ANSI_J), ("K", kVK_ANSI_K), ("L", kVK_ANSI_L), ("M", kVK_ANSI_M), ("N", kVK_ANSI_N),
        ("O", kVK_ANSI_O), ("P", kVK_ANSI_P), ("Q", kVK_ANSI_Q), ("R", kVK_ANSI_R), ("S", kVK_ANSI_S), ("T", kVK_ANSI_T), ("U", kVK_ANSI_U),
        ("V", kVK_ANSI_V), ("W", kVK_ANSI_W), ("X", kVK_ANSI_X), ("Y", kVK_ANSI_Y), ("Z", kVK_ANSI_Z),
        ("0", kVK_ANSI_0), ("1", kVK_ANSI_1), ("2", kVK_ANSI_2), ("3", kVK_ANSI_3), ("4", kVK_ANSI_4), ("5", kVK_ANSI_5), ("6", kVK_ANSI_6),
        ("7", kVK_ANSI_7), ("8", kVK_ANSI_8), ("9", kVK_ANSI_9),
        ("-", kVK_ANSI_Minus), ("=", kVK_ANSI_Equal), ("[", kVK_ANSI_LeftBracket), ("]", kVK_ANSI_RightBracket), (";", kVK_ANSI_Semicolon),
        ("'", kVK_ANSI_Quote), (",", kVK_ANSI_Comma), (".", kVK_ANSI_Period), ("/", kVK_ANSI_Slash), ("\\", kVK_ANSI_Backslash), ("`", kVK_ANSI_Grave),
        ("Space", kVK_Space), ("Return", kVK_Return), ("Tab", kVK_Tab), ("Delete", kVK_Delete), ("ForwardDelete", kVK_ForwardDelete),
        ("Escape", kVK_Escape), ("Left", kVK_LeftArrow), ("Right", kVK_RightArrow), ("Up", kVK_UpArrow), ("Down", kVK_DownArrow),
        ("Home", kVK_Home), ("End", kVK_End), ("PageUp", kVK_PageUp), ("PageDown", kVK_PageDown),
        ("F1", kVK_F1), ("F2", kVK_F2), ("F3", kVK_F3), ("F4", kVK_F4), ("F5", kVK_F5), ("F6", kVK_F6), ("F7", kVK_F7), ("F8", kVK_F8),
        ("F9", kVK_F9), ("F10", kVK_F10), ("F11", kVK_F11), ("F12", kVK_F12), ("F13", kVK_F13), ("F14", kVK_F14), ("F15", kVK_F15),
        ("F16", kVK_F16), ("F17", kVK_F17), ("F18", kVK_F18), ("F19", kVK_F19), ("F20", kVK_F20),
    ]
    private static let byName: [String: Int] = {
        var d = Dictionary(table.map { ($0.0.lowercased(), $0.1) }) { a, _ in a }
        for (alias, code) in [("enter", kVK_Return), ("esc", kVK_Escape), ("backspace", kVK_Delete), ("del", kVK_ForwardDelete),
                              ("leftarrow", kVK_LeftArrow), ("rightarrow", kVK_RightArrow), ("uparrow", kVK_UpArrow), ("downarrow", kVK_DownArrow),
                              ("↩", kVK_Return), ("⇥", kVK_Tab), ("⌫", kVK_Delete), ("⎋", kVK_Escape), ("←", kVK_LeftArrow), ("→", kVK_RightArrow),
                              ("↑", kVK_UpArrow), ("↓", kVK_DownArrow)] { d[alias] = code }
        return d
    }()
    private static let byCode: [Int: String] = Dictionary(table.map { ($0.1, $0.0) }) { a, _ in a }

    static func code(_ name: String) -> Int? {
        if name.hasPrefix("#"), let n = Int(name.dropFirst()), (0..<128).contains(n) { return n }
        return byName[name.lowercased()]
    }

    static func name(_ code: Int) -> String { byCode[code] ?? "#\(code)" }
}

/// A hotkey the monitor watches for. `keyCode` is the chord's key (0 for taps).
struct ModifierHotkey: Equatable, Hashable {
    enum Kind: Equatable, Hashable { case chord, tap, doubleTap }
    let kind: Kind
    let sides: UInt8
    let keyCode: Int

    /// Settings text in the canonical form ("RightOption+Space").
    var text: String {
        switch kind {
        case .doubleTap: let n = ModifierSides.name(sides, words: true); return "\(n) \(n)"
        case .tap: return ModifierSides.name(sides, words: true)
        case .chord: return (modifierParts(words: true) + [KeyCodeNames.name(keyCode)]).joined(separator: "+")
        }
    }

    /// What Settings and menus show ("Right⌥+Space"). Main thread (the key's name comes from the layout).
    var label: String {
        switch kind {
        case .doubleTap, .tap: return keys.joined(separator: " ")
        case .chord: return keys.joined(separator: isPlainOnly ? "" : "+")
        }
    }

    /// One keycap each: ["Right⌥", "Space"], ["⌘", "⌘"].
    var keys: [String] {
        switch kind {
        case .doubleTap: let n = ModifierSides.name(sides); return [n, n]
        case .tap: return [ModifierSides.name(sides)]
        case .chord: return modifierParts(words: false) + [KeyNames.name(UInt32(keyCode))]
        }
    }

    /// A chord whose modifiers all take either side: what Carbon registers (from `fromPlain`).
    private var isPlainOnly: Bool { (0..<4).allSatisfy { let b = (sides >> (2 * $0)) & 3; return b == 0 || b == 3 } }

    private func modifierParts(words: Bool) -> [String] {
        (0..<4).compactMap { c in
            let bits = sides & (3 << (2 * c))
            return bits == 0 ? nil : ModifierSides.name(bits, words: words)
        }
    }

    /// From settings text: "Cmd Cmd", "RightOption RightOption", "RightCmd", "RightOption+Space", "LeftCtrl+Shift+K".
    /// Nil for plain hotkeys ("Ctrl+Option+V" belongs in commandHotkeys) and nonsense.
    static func parse(_ raw: String?) -> ModifierHotkey? {
        guard let t = raw?.trimmingCharacters(in: .whitespaces), !t.isEmpty else { return nil }
        let words = t.split(separator: " ").map(String.init)
        if words.count == 2 && !t.contains("+") {
            // A double-tap: the same modifier twice ("Cmd Cmd"; "LeftCmd RightCmd" is either side).
            let a = ModifierSides.parse(words[0]), b = ModifierSides.parse(words[1])
            guard a != 0, b != 0, ModifierSides.category(a) == ModifierSides.category(b) else { return nil }
            return ModifierHotkey(kind: .doubleTap, sides: a | b, keyCode: 0)
        }
        let parts = t.split(separator: "+").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        if parts.count == 1 {
            // A lone tap: one side's modifier only.
            let bits = ModifierSides.parse(parts[0])
            guard bits != 0, !ModifierSides.isEither(bits) else { return nil }
            return ModifierHotkey(kind: .tap, sides: bits, keyCode: 0)
        }
        var sides: UInt8 = 0
        var sided = false
        var key: Int?
        for p in parts {
            let bits = ModifierSides.parse(p)
            if bits == 0 {
                guard key == nil, let code = KeyCodeNames.code(p) else { return nil }
                key = code
                continue
            }
            guard sides & ModifierSides.mask(bits) == 0 else { return nil } // the same modifier twice
            sides |= bits
            sided = sided || !ModifierSides.isEither(bits)
        }
        guard sided, let key, sides != 0 else { return nil } // no side: a plain hotkey
        return ModifierHotkey(kind: .chord, sides: sides, keyCode: key)
    }

    /// A Carbon hotkey as a chord that takes either side of each modifier (for overlap tests).
    static func fromPlain(_ s: Shortcut) -> ModifierHotkey {
        var sides: UInt8 = 0
        if s.modifiers & UInt32(controlKey) != 0 { sides |= ModifierSides.control }
        if s.modifiers & UInt32(optionKey) != 0 { sides |= ModifierSides.option }
        if s.modifiers & UInt32(shiftKey) != 0 { sides |= ModifierSides.shift }
        if s.modifiers & UInt32(cmdKey) != 0 { sides |= ModifierSides.command }
        return ModifierHotkey(kind: .chord, sides: sides, keyCode: Int(s.keyCode))
    }

    /// The palette's `doubleTap` setting ("command", "option", "shift", "control") as a double-tap of either side.
    static func fromDoubleTap(_ setting: String) -> ModifierHotkey? {
        let bits: UInt8
        switch setting {
        case "command": bits = ModifierSides.command
        case "option": bits = ModifierSides.option
        case "shift": bits = ModifierSides.shift
        case "control": bits = ModifierSides.control
        default: return nil
        }
        return ModifierHotkey(kind: .doubleTap, sides: bits, keyCode: 0)
    }

    /// Whether one press can set off both: the same key and modifiers with a side in common (a plain hotkey takes
    /// either side), or taps of the same modifier with a side in common (a lone tap is also half of a double-tap).
    func overlaps(_ other: ModifierHotkey) -> Bool {
        if kind == .chord || other.kind == .chord {
            guard kind == other.kind, keyCode == other.keyCode else { return false }
            for c in 0..<4 {
                let a = (sides >> (2 * c)) & 3, b = (other.sides >> (2 * c)) & 3
                if (a == 0) != (b == 0) || (a != 0 && a & b == 0) { return false }
            }
            return true
        }
        return sides & other.sides != 0
    }

    /// Whether the held modifiers (side bits) are what this chord asks for.
    func chordMatches(_ held: UInt8) -> Bool {
        for c in 0..<4 {
            let want = (sides >> (2 * c)) & 3, have = (held >> (2 * c)) & 3
            if want == 3 ? have == 0 : have != want { return false }
        }
        return true
    }
}

/// The monitor's state machine on its own, so the self-test can feed it synthetic key events.
struct ModifierMatcher {
    private(set) var held: UInt8 = 0
    private var tap: UInt8 = 0, lastTap: UInt8 = 0
    private var tapDownAt = 0.0, lastTapAt = 0.0
    private var swallowedDown = Set<Int>()

    /// One modifier going down or up (a flagsChanged event; `keyCode` says which), at `t` seconds. Returns the
    /// index in `keys` of the tap or double-tap it completes, or nil. While not `armed`, it only follows the keys.
    mutating func modifier(_ keys: [ModifierHotkey], keyCode: Int, down: Bool, at t: Double, armed: Bool = true) -> Int? {
        let side = ModifierSides.of(keyCode: keyCode)
        guard side != 0 else {
            if keyCode == kVK_CapsLock { tap = 0; lastTap = 0 } // like any other key; fn is ignored
            return nil
        }
        if down {
            guard held & side == 0 else { return nil } // a repeat
            held |= side
            if held == side { tap = side; tapDownAt = t } else { tap = 0; lastTap = 0 } // ⌘⇧: not a tap
            return nil
        }
        held &= ~side
        let tapped = tap == side && held == 0 && t - tapDownAt < 0.3
        tap = 0
        return tapped && armed ? completeTap(keys, side, t) : nil
    }

    /// Any other key down or up. Returns the index of the sided chord it sets off, or nil; `swallow` when the key
    /// must not reach the app (that chord's key, down then up, and its repeats). `heldNow`: the event's own flags
    /// (resynchronises the modifiers if an event was missed, as during secure input).
    mutating func key(_ keys: [ModifierHotkey], keyCode: Int, down: Bool, repeat isRepeat: Bool = false, heldNow: UInt8? = nil,
                      armed: Bool = true) -> (index: Int?, swallow: Bool) {
        if let heldNow { held = heldNow }
        if !down { return (nil, swallowedDown.remove(keyCode) != nil) }
        if isRepeat { return (nil, swallowedDown.contains(keyCode)) }
        tap = 0
        lastTap = 0 // another key in between: not a tap
        guard held != 0, armed else { return (nil, false) }
        for (i, k) in keys.enumerated() where k.kind == .chord && k.keyCode == keyCode && k.chordMatches(held) {
            swallowedDown.insert(keyCode)
            return (i, true)
        }
        return (nil, false)
    }

    /// A click: whatever was being tapped wasn't a tap (⌘-click, ⇧-click).
    mutating func click() { tap = 0; lastTap = 0 }

    private mutating func completeTap(_ keys: [ModifierHotkey], _ side: UInt8, _ t: Double) -> Int? {
        let twice = lastTap != 0 && t - lastTapAt < 0.4
        if twice, let i = keys.firstIndex(where: { $0.kind == .doubleTap && $0.sides & side != 0 && $0.sides & lastTap != 0 }) {
            lastTap = 0
            return i
        }
        lastTap = side
        lastTapAt = t
        return keys.firstIndex { $0.kind == .tap && $0.sides & side != 0 }
    }
}

/// What a hotkey box records (port of windows/…/HotkeyRecorder.cs), from the keys pressed in it:
/// - a chord: Carbon's {keyCode, modifiers}, or "RightOption+Space" when a modifier is held on the right only.
///   The left side is what hands do without thinking, so a left modifier records as either side ("LeftCmd+K" can
///   be typed into settings.json);
/// - a double-tap: a modifier tapped twice alone, "Cmd Cmd"; "RightOption RightOption" when both taps were right;
/// - a lone tap of a right-side modifier, "RightCmd", once 0.4 s pass without a second tap (`expire`). A lone left
///   tap records nothing: it would go off at every ⌘ you let go of.
struct HotkeyRecording {
    private var held: UInt8 = 0, tap: UInt8 = 0, lastTap: UInt8 = 0
    private var tapDownAt = 0.0, lastTapAt = 0.0
    /// A right-side modifier tapped once, waiting to see if a second tap makes it a double-tap.
    private(set) var pendingTap: UInt8 = 0

    mutating func reset() { held = 0; tap = 0; lastTap = 0; pendingTap = 0 }

    /// A modifier went down or up at `t`: a double-tap's value on the second tap, else nil.
    mutating func modifier(keyCode: Int, down: Bool, at t: Double) -> HotkeyValue? {
        let side = ModifierSides.of(keyCode: keyCode)
        guard side != 0 else { return nil }
        if down {
            guard held & side == 0 else { return nil }
            held |= side
            if held == side { tap = side; tapDownAt = t } else { tap = 0; lastTap = 0; pendingTap = 0 }
            return nil
        }
        held &= ~side
        let tapped = tap == side && held == 0 && t - tapDownAt < 0.3
        tap = 0
        guard tapped else { return nil }
        if lastTap != 0, ModifierSides.mask(lastTap) == ModifierSides.mask(side), t - lastTapAt < 0.4 {
            let bits = lastTap == side && side & ModifierSides.right != 0 ? side : ModifierSides.mask(side)
            reset()
            return .special(ModifierHotkey(kind: .doubleTap, sides: bits, keyCode: 0).text)
        }
        lastTap = side
        lastTapAt = t
        pendingTap = side & ModifierSides.right != 0 ? side : 0
        return nil
    }

    /// A key went down with `heldNow` modifiers: the chord's value, or nil (no modifier, or a key a hotkey can't use).
    mutating func key(keyCode: Int, heldNow: UInt8) -> HotkeyValue? {
        tap = 0; lastTap = 0; pendingTap = 0
        return Self.chord(keyCode: keyCode, heldNow: heldNow)
    }

    /// At `t`, after a right-side tap: its lone-tap value once no second tap can come, else nil.
    mutating func expire(at t: Double) -> HotkeyValue? {
        guard pendingTap != 0, tap == 0, lastTap == pendingTap, t - lastTapAt >= 0.4 else { return nil }
        let value = HotkeyValue.special(ModifierHotkey(kind: .tap, sides: pendingTap, keyCode: 0).text)
        reset()
        return value
    }

    /// Carbon's form for `keyCode` with these modifiers held, or "RightOption+Space" when one is held on the right
    /// only. A global hotkey needs a modifier, except the F-keys.
    static func chord(keyCode: Int, heldNow: UInt8) -> HotkeyValue? {
        var sides: UInt8 = 0
        var sided = false
        for c in 0..<4 {
            let b = (heldNow >> (2 * c)) & 3
            guard b != 0 else { continue }
            sides |= (b == 2 ? 2 : 3) << (2 * c) // right only keeps its side; left or both is either
            sided = sided || b == 2
        }
        guard sides != 0 || ShortcutRecorder.functionKeys.contains(keyCode) else { return nil }
        if sided { return .special(ModifierHotkey(kind: .chord, sides: sides, keyCode: keyCode).text) }
        var m: UInt32 = 0
        if sides & ModifierSides.control != 0 { m |= UInt32(controlKey) }
        if sides & ModifierSides.option != 0 { m |= UInt32(optionKey) }
        if sides & ModifierSides.shift != 0 { m |= UInt32(shiftKey) }
        if sides & ModifierSides.command != 0 { m |= UInt32(cmdKey) }
        return .plain(Shortcut(keyCode: UInt32(keyCode), modifiers: m))
    }
}

/// A hotkey setting's value: Carbon's chord, or a monitor hotkey's text.
enum HotkeyValue: Equatable, Hashable {
    case plain(Shortcut)
    case special(String)

    /// The monitor's view of it (plain chords take either side), or nil for text that doesn't parse.
    var keys: ModifierHotkey? {
        switch self {
        case .plain(let s): .fromPlain(s)
        case .special(let t): .parse(t)
        }
    }
    var label: String {
        switch self {
        case .plain(let s): s.label
        case .special(let t): ModifierHotkey.parse(t)?.label ?? t
        }
    }
    /// One keycap each.
    var keycaps: [String] {
        switch self {
        case .plain(let s): s.keys
        case .special(let t): ModifierHotkey.parse(t)?.keys ?? [t]
        }
    }
}

/// The CGEventTap behind the monitor hotkeys: on while any is set (and permitted), on its own thread.
final class ModifierHotkeyMonitor {
    static let shared = ModifierHotkeyMonitor()

    enum State: Equatable {
        case off
        /// Watching; `swallows` false when only Input Monitoring is granted (sided chords reach the app too).
        case running(swallows: Bool)
        /// Hotkeys are set but neither Accessibility nor Input Monitoring is granted.
        case needsPermission
    }

    /// What the tap thread reads: the hotkeys and, at the same index, what each does (run on the main queue).
    private struct Table {
        var keys: [ModifierHotkey] = []
        var fire: [() -> Void] = []
        var paused = false
    }

    private let table = OSAllocatedUnfairLock(initialState: Table())
    private var matcher = ModifierMatcher() // tap thread only
    private var thread: Thread?
    private var runLoop: CFRunLoop?
    private var tap: CFMachPort?
    private let pid = Int64(getpid())
    private(set) var state: State = .off
    private var swallows = false // set before the tap thread starts
    private var inhibited = false, recording = false

    var count: Int { table.withLock { $0.keys.count } }

    /// Watches for these (replacing the last set); installs the tap for the first, removes it with none. Main thread.
    func configure(_ bindings: [(ModifierHotkey, () -> Void)]) {
        table.withLock { $0.keys = bindings.map(\.0); $0.fire = bindings.map(\.1) }
        guard !bindings.isEmpty, !Settings.isTestRun else { stop(); return }
        watchPermission()
        if thread != nil { return }
        let trusted = AXIsProcessTrusted() // never prompts
        guard trusted || CGPreflightListenEventAccess() else { state = .needsPermission; return }
        start(active: trusted)
    }

    private var permissionObserver: NSObjectProtocol?

    /// Accessibility granted (or taken away) in System Settings: macOS posts "com.apple.accessibility.api".
    /// Then the tap starts, or is remade as an active one, without waiting for a settings change.
    private func watchPermission() {
        guard permissionObserver == nil else { return }
        permissionObserver = DistributedNotificationCenter.default().addObserver(forName: Notification.Name("com.apple.accessibility.api"), object: nil, queue: .main) { [weak self] _ in
            // The new trust is readable a moment after the notification.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
                guard let self, self.count > 0 else { return }
                let trusted = AXIsProcessTrusted()
                switch self.state {
                case .running(let swallows) where swallows != trusted: self.stop()
                case .needsPermission: self.state = .off
                default: return
                }
                let bindings = self.table.withLock { zip($0.keys, $0.fire).map { ($0, $1) } }
                self.configure(bindings)
            }
        }
    }

    /// A VM or remote desktop in front (main.swift), or a hotkey being recorded: nothing fires or is swallowed.
    func setInhibited(_ on: Bool) { inhibited = on; updatePaused() }
    func setRecording(_ on: Bool) { recording = on; updatePaused() }
    private func updatePaused() { let p = inhibited || recording; table.withLock { $0.paused = p } }

    private func start(active: Bool) {
        let ready = DispatchSemaphore(value: 0)
        let t = Thread { [weak self] in
            guard let self else { ready.signal(); return }
            let mask: CGEventMask = [CGEventType.keyDown, .keyUp, .flagsChanged, .leftMouseDown, .rightMouseDown, .otherMouseDown]
                .reduce(0) { $0 | (1 << $1.rawValue) }
            let port = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: active ? .defaultTap : .listenOnly,
                                         eventsOfInterest: mask, callback: { _, type, event, info in
                guard let info else { return Unmanaged.passUnretained(event) }
                return Unmanaged<ModifierHotkeyMonitor>.fromOpaque(info).takeUnretainedValue().handle(type, event)
            }, userInfo: Unmanaged.passUnretained(self).toOpaque())
            self.tap = port
            self.runLoop = CFRunLoopGetCurrent()
            ready.signal()
            guard let port else { return }
            let source = CFMachPortCreateRunLoopSource(nil, port, 0)
            CFRunLoopAddSource(CFRunLoopGetCurrent(), source, .commonModes)
            CGEvent.tapEnable(tap: port, enable: true)
            CFRunLoopRun() // until stop()
            CGEvent.tapEnable(tap: port, enable: false)
            CFMachPortInvalidate(port)
        }
        t.name = "BetterPalette modifier hotkeys"
        t.qualityOfService = .userInteractive
        swallows = active
        thread = t
        t.start()
        ready.wait()
        state = tap == nil ? .needsPermission : .running(swallows: active)
        if tap == nil { thread = nil }
    }

    private func stop() {
        if let runLoop { CFRunLoopStop(runLoop) }
        runLoop = nil
        thread = nil
        tap = nil
        state = .off
    }

    /// The tap's callback, on the tap thread: never does the work here, never blocks.
    private func handle(_ type: CGEventType, _ event: CGEvent) -> Unmanaged<CGEvent>? {
        switch type {
        case .tapDisabledByTimeout, .tapDisabledByUserInput:
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
            return Unmanaged.passUnretained(event)
        case .leftMouseDown, .rightMouseDown, .otherMouseDown:
            matcher.click()
            return Unmanaged.passUnretained(event)
        default: break
        }
        // Our own synthetic keys (pastes) aren't the user's.
        if event.getIntegerValueField(.eventSourceUnixProcessID) == pid { return Unmanaged.passUnretained(event) }
        let snapshot = table.withLock { $0 }
        let keyCode = Int(event.getIntegerValueField(.keyboardEventKeycode))
        let held = ModifierSides.held(rawFlags: event.flags.rawValue)
        let now = CACurrentMediaTime()
        var fired: Int?
        var swallow = false
        if type == .flagsChanged {
            let side = ModifierSides.of(keyCode: keyCode)
            fired = matcher.modifier(snapshot.keys, keyCode: keyCode, down: side != 0 && held & side != 0, at: now, armed: !snapshot.paused)
        } else if type == .keyDown || type == .keyUp {
            let r = matcher.key(snapshot.keys, keyCode: keyCode, down: type == .keyDown, repeat: event.getIntegerValueField(.keyboardEventAutorepeat) != 0,
                                heldNow: held, armed: !snapshot.paused)
            (fired, swallow) = r
        }
        if let fired, snapshot.fire.indices.contains(fired) { DispatchQueue.main.async(execute: snapshot.fire[fired]) }
        return swallow && swallows ? nil : Unmanaged.passUnretained(event)
    }
}
