// Double-tap a modifier (⌘⌘, ⌥⌥, ⇧⇧, ⌃⌃) to open the palette, like Raycast's double-tap hotkeys.
// A tap is the modifier alone going down and up within 0.3 s with no other key or modifier in
// between; two taps within 0.4 s fire. Uses NSEvent monitors (Accessibility is already granted for
// pasting); off by default (Settings → General).

import AppKit

final class DoubleTap {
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
        var flag: NSEvent.ModifierFlags {
            switch self {
            case .none: []
            case .command: .command
            case .option: .option
            case .shift: .shift
            case .control: .control
            }
        }
    }

    /// The detector on its own, so it can be tested with synthetic timings.
    struct Detector {
        let key: NSEvent.ModifierFlags
        private var downAt: TimeInterval?
        private var lastTapAt: TimeInterval?
        init(key: NSEvent.ModifierFlags) { self.key = key }

        /// Feed every modifier change (and `other` for any key press); returns true on the second tap.
        mutating func feed(flags: NSEvent.ModifierFlags, at t: TimeInterval, other: Bool = false) -> Bool {
            let mods = flags.intersection([.command, .option, .shift, .control])
            if other || (!mods.isEmpty && mods != key) { downAt = nil; lastTapAt = nil; return false }
            if mods == key { downAt = t; return false }
            // Released.
            guard let down = downAt, t - down < 0.3 else { downAt = nil; return false }
            downAt = nil
            if let last = lastTapAt, t - last < 0.4 { lastTapAt = nil; return true }
            lastTapAt = t
            return false
        }
    }

    static let shared = DoubleTap()
    private var monitors: [Any] = []
    private var detector = Detector(key: [])
    var onFire: () -> Void = {}

    func configure(_ key: Key) {
        monitors.forEach(NSEvent.removeMonitor)
        monitors = []
        guard key != .none else { return }
        detector = Detector(key: key.flag)
        let handle: (NSEvent) -> Void = { [weak self] e in
            guard let self else { return }
            if self.detector.feed(flags: e.modifierFlags, at: e.timestamp, other: e.type == .keyDown) { self.onFire() }
        }
        if let g = NSEvent.addGlobalMonitorForEvents(matching: [.flagsChanged, .keyDown], handler: handle) { monitors.append(g) }
        if let l = NSEvent.addLocalMonitorForEvents(matching: [.flagsChanged, .keyDown], handler: { handle($0); return $0 }) { monitors.append(l) }
    }
}
