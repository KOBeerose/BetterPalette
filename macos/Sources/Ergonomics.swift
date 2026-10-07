// Root-search ergonomics (ROADMAP 5.22; Windows' PaletteWindow.Ergonomics.cs):
// - Disable Command (⇧⌘D): the command leaves root search and the empty search. Kept in disabledCommands
//   (any action id; Raycast extension commands already live there, and the core hides them). Settings →
//   Commands & Hotkeys → Disabled Commands brings one back. On an app, ⇧⌘D is Hide from Search.
// - Copy Deeplink: betterpalette://run?action=… for any indexed result (DeepLinks.swift runs it).
// - Favourites order: ⌥⌘↑ / ⌥⌘↓ on a favourite on the empty search.
// - ⌘Esc: back to root search from any mode, whatever Esc is set to do.
// - ⌃J / ⌃K: next / previous row (as ⌃N / ⌃P).
// - Reset Search History (cmd:reset-history): forgets the past searches ↑ recalls.
// - Copy Question and Answer (⇧⌘C) on answers: "2*(3+4) = 14" (Palette.baseActions).

import AppKit
import Carbon.HIToolbox

extension Palette {
    /// Commands, system and window commands, settings panes, quicklinks, snippets and extension commands can be
    /// switched off. Not apps (Hide from Search), not BetterPalette Settings (where they're switched back on),
    /// and not one-off rows ("keyword text", Search Files for “q”).
    static func canDisable(_ hit: Hit) -> Bool {
        [.command, .system, .window, .setting, .quicklink, .snippet].contains(hit.kind) && hit.action != "cmd:settings"
            && !hit.action.contains("\u{1f}") && !hit.action.hasPrefix("cmd:files:") && !hit.action.hasPrefix("cmd:ai:")
    }

    /// A result the root index knows (so a deeplink can run it), or an installed extension command.
    func isIndexed(_ hit: Hit) -> Bool {
        hit.action.hasPrefix("ext:") ? ExtensionRegistry.find(hit.action) != nil : rootIndex.catalog.contains { $0.action == hit.action }
    }

    func disableCommand(_ hit: Hit) {
        var s = Settings.shared.data
        if !s.disabledCommands.contains(hit.action) { s.disabledCommands.append(hit.action) }
        s.favorites.removeAll { $0.action == hit.action }
        s.queryPins = s.queryPins.filter { $0.value != hit.action }
        Settings.shared.data = s
        rootIndex.setHidden(Set(s.disabledCommands))
        forgetRecent(hit.action)
        let keep = results.selected
        refreshRoot(keeping: nil)
        results.setRows(results.rows, keepingSelection: min(keep, max(0, results.rows.count - 1)))
        selectionChanged()
        showStatus("\(hit.title) is disabled · Settings → Commands & Hotkeys brings it back", .success)
    }

    /// betterpalette://run?action=… (only unreserved characters left as they are, so any id survives).
    static func deepLink(for action: String) -> String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        return "betterpalette://run?action=" + (action.addingPercentEncoding(withAllowedCharacters: allowed) ?? action)
    }

    /// actions()' hook, after the others: favourites order, Copy Deeplink, Disable Command.
    func ergonomicActions(_ list: inout [PaletteAction]) {
        guard mode == .root, let hit = selectedHit else { return }
        let favorites = Settings.shared.data.favorites
        if query.isEmpty, let at = favorites.firstIndex(where: { $0.action == hit.action }) {
            if at > 0 { list.append(PaletteAction(title: "Move Up in Favorites", shortcut: "⌥⌘↑") { [unowned self] in self.moveFavorite(hit.action, -1) }) }
            if at < favorites.count - 1 { list.append(PaletteAction(title: "Move Down in Favorites", shortcut: "⌥⌘↓") { [unowned self] in self.moveFavorite(hit.action, 1) }) }
        }
        guard !hit.action.contains("\u{1f}"), isIndexed(hit) else { return }
        list.append(PaletteAction(title: "Copy Deeplink", shortcut: "") { [unowned self] in self.copy(Self.deepLink(for: hit.action), label: "Copied the deeplink") })
        // Another ⇧⌘D on this row (none today) would keep it; Disable is then in ⌘K only.
        let taken = list.contains { $0.shortcut == "⌘⇧D" }
        if Self.canDisable(hit) { list.append(PaletteAction(title: "Disable Command", shortcut: taken ? "" : "⌘⇧D") { [unowned self] in self.disableCommand(hit) }) }
    }

    /// handleKey's hook, before the mode's own keys: ⌘Esc, ⌃J ⌃K, ⌥⌘↑ ⌥⌘↓. True when the key was used.
    func handleErgonomicKey(_ key: Int, _ flags: NSEvent.ModifierFlags) -> Bool {
        if key == kVK_Escape, flags == .command {
            if mode == .ai, chat.pendingApproval != nil { chat.answerApproval(false) } // a tool call waiting: denied, as Esc does
            if mode != .root || !query.isEmpty { enter(.root) }
            return true
        }
        // The chat and a script's output have no list; ⌃K stays the field's "delete to the end".
        if flags == .control, key == kVK_ANSI_J || key == kVK_ANSI_K, mode != .ai, mode != .scriptOutput {
            move(key == kVK_ANSI_J ? 1 : -1)
            return true
        }
        if flags == [.command, .option], key == kVK_UpArrow || key == kVK_DownArrow, mode == .root, query.isEmpty,
           let hit = selectedHit, Settings.shared.data.favorites.contains(where: { $0.action == hit.action }) {
            moveFavorite(hit.action, key == kVK_DownArrow ? 1 : -1)
            return true
        }
        return false
    }

    func moveFavorite(_ action: String, _ delta: Int) {
        var favorites = Settings.shared.data.favorites
        guard let from = favorites.firstIndex(where: { $0.action == action }), favorites.indices.contains(from + delta) else { return }
        favorites.swapAt(from, from + delta)
        Settings.shared.data.favorites = favorites
        refreshRoot(keeping: action)
        selectionChanged()
    }

    /// Reset Search History: the past searches ↑ recalls are forgotten (the file is emptied, not left behind).
    func resetSearchHistory() {
        clearQueryHistory()
        hide()
        HUD.show("Search history cleared")
    }
}
