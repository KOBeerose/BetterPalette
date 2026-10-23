// Swift side of the Rust core's C ABI (core/include/bp_core.h).

import Foundation

enum Kind: Int {
    case app = 0, setting, bang, url, calc, web, convert
    // Swift-side kinds (never produced by the core).
    case command = 100, emoji, logo, clipboard, glance, quicklink, window, file, snippet, system
}

struct Hit {
    let kind: Kind
    let title: String
    let subtitle: String
    let action: String
    var detail: String? = nil
}

/// One ranked index. Each palette mode (root, emoji, logos) owns its own instance.
final class CoreIndex {
    private let core = lc_new()!
    /// Every command-like item added (not bangs, emoji or logos), for Settings → Commands.
    private(set) var catalog: [Hit] = []
    /// The catalog with the hidden (disabled) commands too: Settings names the ones it lists to enable again.
    private(set) var everything: [Hit] = []
    private var hidden: Set<String> = []
    private static let catalogKinds: Set<Kind> = [.app, .setting, .command, .system, .window, .quicklink, .snippet]

    func add(_ kind: Kind, _ title: String, _ subtitle: String, _ action: String, keywords: String = "") {
        lc_add_item(core, UInt8(truncatingIfNeeded: kind.rawValue), title, subtitle, action, keywords)
        guard Self.catalogKinds.contains(kind) else { return }
        let hit = Hit(kind: kind, title: title, subtitle: subtitle, action: action)
        everything.append(hit)
        if !hidden.contains(action) { catalog.append(hit) }
    }

    /// An option inside a System Settings pane: found like a setting, but not listed in Settings → Commands.
    func addSettingOption(_ title: String, _ subtitle: String, _ action: String, keywords: String) {
        lc_add_item(core, 7, title, subtitle, action, keywords)
    }

    /// Commands switched off (Settings → Extensions): kept in the index but never returned or listed,
    /// so switching one on or off is instant instead of a ~100 ms index rebuild.
    func setHidden(_ actions: Set<String>) {
        guard actions != hidden else { return }
        hidden = actions
        lc_set_hidden(core, actions.sorted().joined(separator: "\n"))
        catalog = everything.filter { !actions.contains($0.action) }
    }

    func setAliases(_ aliases: [String: String]) {
        lc_clear_aliases(core)
        for (action, alias) in aliases where !alias.isEmpty { lc_set_alias(core, alias, action) }
    }

    func addBang(triggers: [String], name: String, url: String, rank: UInt32) {
        lc_add_bang(core, triggers.joined(separator: " "), name, url, rank)
    }

    func finishLoading() { lc_finish_loading(core) }
    func recordLaunch(_ action: String) { lc_record_launch(core, action) }
    /// Launch + learned abbreviation: after two picks, `query` ranks `action` first.
    func recordChoice(query: String, action: String) { lc_record_choice(core, query, action) }

    var frecency: String {
        get {
            guard let raw = lc_export_frecency(core) else { return "" }
            defer { lc_free_string(raw) }
            return String(cString: raw)
        }
        set { lc_import_frecency(core, newValue) }
    }

    func setRates(base: String, date: String, rates: [String: Double]) {
        let packed = rates.map { "\($0.key)=\($0.value)" }.joined(separator: ";")
        lc_set_rates(core, base, date, packed)
    }

    func setDefaultCurrency(_ code: String) { lc_set_default_currency(core, code) }

    func query(_ text: String, limit: UInt32 = 60) -> [Hit] {
        guard let raw = lc_query(core, text, limit) else { return [] }
        defer { lc_free_string(raw) }
        let packed = String(cString: raw)
        if packed.isEmpty { return [] }
        return packed.split(separator: "\u{1e}", omittingEmptySubsequences: false).compactMap { record in
            let f = record.split(separator: "\u{1f}", omittingEmptySubsequences: false)
            guard f.count == 4, let k = Int(f[0]) else { return nil }
            // Swift-side kinds are stored as their low byte in the core; map them back.
            let kind = k == 7 ? .setting : Kind(rawValue: k) ?? Kind.allSwiftKinds.first { UInt8(truncatingIfNeeded: $0.rawValue) == UInt8(k) } ?? .app
            return Hit(kind: kind, title: String(f[1]), subtitle: String(f[2]), action: String(f[3]))
        }
    }
}

extension Kind {
    static let allSwiftKinds: [Kind] = [.command, .emoji, .logo, .clipboard, .glance, .quicklink, .window, .file, .snippet, .system]
}
