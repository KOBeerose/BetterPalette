// Export and import (ROADMAP 5.15), in Windows' format (windows/BetterPalette.Windows/Exchange.cs): a file
// exported on one imports on the other.
//
// Export writes one JSON file: {"betterPalette": "snippets" | "quicklinks" | "settings", "version": 1, …} with
// the snippets (snippets.json's own shape), the quicklinks (settings.json's), or every setting (settings.json
// as it is, so the Windows build's keys go along). No secret is ever in it: the clipboard key, the AI key and
// MCP servers' environments live in secrets.json and the clipboard in its own sealed store, none of which is
// read here; and anything in the settings that is named like a secret (env, token, apiKey, password…) is
// dropped anyway, as are credentials inside the AI endpoint's URL.
//
// Import ("Import a File…", ImportSources.swift) merges and never replaces: a quicklink to the same link or a
// snippet with the same text is skipped, a keyword, alias or hotkey that's taken stays with its owner. A
// settings file also brings its preferences (toggles and choices); lists and tables only gain what's
// missing. A managed policy still wins (Settings.swift). settings.json is copied to
// settings.json.before-import first. Keys only the other build knows go into settings.json as they are.
//
// A Raycast export (JSON) also brings command aliases and hotkeys, in both shapes seen in the reference importers:
//   builtin_package_rootSearch.rootSearch [{key, path, hotkey: "Command-Shift-9", alias | searchTerms}]
//     (.examples/supercmd/src/main/raycast-config-import.ts:63-69, 425-461)
//   settings.commands [{id, alias, macosHotkey | windowsHotkey: {kind: {type: "SingleStep", shortcut: {modifiers, key: {code}}}}}]
//     (.examples/asyar/asyar-launcher/src-tauri/src/raycast_import/mod.rs:469-503, 815-850)
// Key codes are macOS virtual key codes in both: no translation here, they are Carbon's. A hotkey that would
// take a plain key's ⌘ or ⌘⇧ shortcut away from every app (⌘C, ⌘⇧T), or a bare ⌃ one (the text fields'
// ⌃A ⌃E ⌃K), is skipped. Only commands that exist here get one: apps by path or name, quicklinks, and the
// few built-ins both have.

import AppKit
import Carbon.HIToolbox

enum Exchange {
    enum Kind: String, CaseIterable { case snippets, quicklinks, settings }

    static let marker = "betterPalette"
    static let exportHint = "Snippets, quicklinks, or every setting as a JSON file that BetterPalette on Windows reads too. Never in it: the AI key, MCP servers' environments, extension preferences, the clipboard. Bring one back with Import a File…: what you already have is kept."

    /// The commands and apps here, for matching Raycast's aliases and hotkeys (set at launch).
    static var catalog: () -> [Hit] = { [] }

    static func defaultFileName(_ kind: Kind, now: Date = Date()) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd"
        return "BetterPalette \(kind.rawValue) \(f.string(from: now)).json"
    }

    private static let writeOptions: JSONSerialization.WritingOptions = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
    private static var settingsFile: URL { Settings.directory.appendingPathComponent("settings.json") }
    private static var snippetsFile: URL { Settings.directory.appendingPathComponent("snippets.json") }

    static func json(_ value: some Encodable) -> Any? { (try? JSONEncoder().encode(value)).flatMap { try? JSONSerialization.jsonObject(with: $0) } }
    private static func object(_ url: URL) -> Any? { (try? Data(contentsOf: url)).flatMap { try? JSONSerialization.jsonObject(with: $0) } }

    // MARK: Export

    /// The export file for `kind`. `settings`: settings.json as an object (the user's own values, and the
    /// keys only Windows knows); `snippets`: snippets.json's array.
    static func export(_ kind: Kind, settings: [String: Any], snippets: [Any], now: Date = Date()) -> Data {
        let stamp = ISO8601DateFormatter()
        stamp.timeZone = .current
        var root: [String: Any] = [marker: kind.rawValue, "version": 1, "exported": stamp.string(from: now)]
        switch kind {
        case .snippets: root["snippets"] = snippets
        case .quicklinks: root["quicklinks"] = settings["quicklinks"] ?? []
        case .settings: root["settings"] = scrub(settings)
        }
        return (try? JSONSerialization.data(withJSONObject: root, options: writeOptions)) ?? Data()
    }

    /// The live files (what's on disk is what the app saved last, with the other build's keys); the encoded
    /// values when a file can't be read.
    static func export(_ kind: Kind) -> Data {
        let settings = object(settingsFile) as? [String: Any] ?? json(Settings.shared.data) as? [String: Any] ?? [:]
        let snippets = object(snippetsFile) as? [Any] ?? json(SnippetStore.shared.snippets) as? [Any] ?? []
        return export(kind, settings: settings, snippets: snippets)
    }

    /// Lower-cased: matched without case, at any depth.
    static let secretNames: Set<String> = [
        "env", "environment", "apikey", "api_key", "aikey", "aiapikey", "token", "accesstoken", "refreshtoken", "secret", "secrets", "password",
        "authorization", "credentials", "extensionpreferences",
    ]

    /// Removes anything named like a secret, at any depth, and credentials inside a URL setting.
    static func scrub(_ value: Any) -> Any {
        if let o = value as? [String: Any] {
            var out: [String: Any] = [:]
            for (key, v) in o where !secretNames.contains(key.lowercased()) {
                if key.lowercased().hasSuffix("baseurl"), let text = v as? String, text.contains("@"), var u = URLComponents(string: text), u.user != nil || u.password != nil {
                    u.user = nil
                    u.password = nil
                    out[key] = u.string ?? ""
                    continue
                }
                out[key] = scrub(v)
            }
            return out
        }
        if let a = value as? [Any] { return a.map(scrub) }
        return value
    }

    // MARK: Import

    /// What a file adds: `added` new, `existing` already here.
    struct Part {
        let one: String, many: String
        var added = 0, existing = 0
        func text(_ n: Int) -> String { "\(n) \(n == 1 ? one : many)" }
    }

    /// What a file would change. nil fields: unchanged.
    struct Result {
        let outcome: ImportOutcome
        var settings: SettingsData? = nil
        /// Keys this build doesn't know, for settings.json as they are (the Windows build reads them).
        var extra: [String: Any] = [:]
        var snippets: [Snippet]? = nil
    }

    /// "Import a File…": a BetterPalette export, or a Raycast export with its aliases and hotkeys; nil when the
    /// file is neither (the other importers get it). Applies to the live settings and snippets.
    static func importFile(_ url: URL) -> ImportOutcome? {
        guard url.pathExtension.lowercased() == "json", let size = (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize, size <= 8 * 1024 * 1024,
              let data = try? Data(contentsOf: url) else { return nil }
        let disk = object(settingsFile) as? [String: Any] ?? [:]
        guard let r = importData(data, settings: Settings.shared.data, file: disk, snippets: SnippetStore.shared.snippets, catalog: catalog()) else { return nil }
        if r.settings != nil || !r.extra.isEmpty {
            // The file as it was, beside it (written over the last one: never a deletion).
            if let before = try? Data(contentsOf: settingsFile) { try? before.write(to: settingsFile.appendingPathExtension("before-import"), options: .atomic) }
            if let next = r.settings { Settings.shared.data = next }
            if !r.extra.isEmpty { try? JSONPassthrough.addKeys(r.extra, to: settingsFile) }
        }
        if let snippets = r.snippets { SnippetStore.shared.snippets = snippets }
        return r.outcome
    }

    /// The merge itself, pure: `current` and `snippets` are what's here, `disk` settings.json as an object
    /// (for the keys only the other build knows). The self-test passes its own.
    static func importData(_ data: Data, settings current: SettingsData, file disk: [String: Any], snippets: [Snippet], catalog: [Hit]) -> Result? {
        guard let root = (try? JSONSerialization.jsonObject(with: data, options: [.json5Allowed])) as? [String: Any] else { return nil }
        var next = current
        var mySnippets = snippets
        var parts: [Part] = [], notes: [String] = []
        var settingsChanged = false, snippetsChanged = false
        var extra: [String: Any] = [:]

        if let kind = root[marker] as? String {
            if let list = root["snippets"] as? [Any] {
                let part = mergeSnippets(decodeEach(list), into: &mySnippets)
                snippetsChanged = part.added > 0
                parts.append(part)
            }
            if let list = root["quicklinks"] as? [Any] {
                let part = mergeQuicklinks(decodeEach(list), into: &next.quicklinks)
                settingsChanged = settingsChanged || part.added > 0
                parts.append(part)
            }
            if kind == "settings", let incoming = root["settings"] as? [String: Any] {
                let m = mergeSettings(next, file: disk, incoming: incoming)
                next = m.merged
                extra = m.extra
                settingsChanged = settingsChanged || m.changed > 0 || m.links.added > 0
                parts.append(m.links)
                parts.append(Part(one: "setting", many: "settings", added: m.changed))
            }
            if parts.isEmpty { return Result(outcome: .failed("That BetterPalette file has nothing to import")) }
        } else if looksLikeRaycast(root) {
            let items = parseRaycast(flattened(root))
            let linksBefore = next.quicklinks.count, snippetsBefore = mySnippets.count
            mergeRaycastItems(items, quicklinks: &next.quicklinks, snippets: &mySnippets)
            let addedLinks = next.quicklinks.count - linksBefore, addedSnippets = mySnippets.count - snippetsBefore
            settingsChanged = addedLinks > 0
            snippetsChanged = addedSnippets > 0
            if !items.quicklinks.isEmpty { parts.append(Part(one: "quicklink", many: "quicklinks", added: addedLinks, existing: items.quicklinks.count - addedLinks)) }
            if !items.snippets.isEmpty { parts.append(Part(one: "snippet", many: "snippets", added: addedSnippets, existing: items.snippets.count - addedSnippets)) }
            let custom = RaycastCustomizations.parse(root)
            let applied = RaycastCustomizations.apply(custom, to: &next, catalog: catalog)
            settingsChanged = settingsChanged || applied.aliases.added + applied.hotkeys.added > 0
            if custom.contains(where: { $0.alias != nil }) { parts.append(applied.aliases) }
            if custom.contains(where: \.hotkeyGiven) { parts.append(applied.hotkeys) }
            if applied.unmatched > 0 { notes.append("\(applied.unmatched) for commands that aren't here") }
            if applied.unusable > 0 { notes.append("\(applied.unusable) hotkey\(applied.unusable == 1 ? "" : "s") that can't be a Mac hotkey") }
            if parts.isEmpty { return nil }
        } else {
            return nil
        }
        return Result(outcome: summary(parts, notes), settings: settingsChanged ? next : nil, extra: extra, snippets: snippetsChanged ? mySnippets : nil)
    }

    static func summary(_ parts: [Part], _ notes: [String]) -> ImportOutcome {
        let added = parts.reduce(0) { $0 + $1.added }
        let addedText = parts.filter { $0.added > 0 }.map { $0.text($0.added) }
        let existing = parts.filter { $0.existing > 0 }.map { $0.text($0.existing) }
        let tail = (existing.isEmpty ? "" : " · " + existing.joined(separator: ", ") + " already here") + (notes.isEmpty ? "" : " · skipped " + notes.joined(separator: ", "))
        if added == 0 { return ImportOutcome(status: "Up to date", detail: ("Nothing new" + tail).trimmingCharacters(in: .whitespaces), ok: true) }
        return ImportOutcome(status: "\(added) added", detail: "Imported " + addedText.joined(separator: ", ") + tail, ok: true)
    }

    /// Each element on its own: one the other build shaped differently doesn't sink the rest.
    private static func decodeEach<T: Decodable>(_ list: [Any]) -> [T] {
        list.compactMap { e in (try? JSONSerialization.data(withJSONObject: e)).flatMap { try? JSONDecoder().decode(T.self, from: $0) } }
    }

    static func mergeSnippets(_ incoming: [Snippet], into store: inout [Snippet]) -> Part {
        var part = Part(one: "snippet", many: "snippets")
        for s in incoming where !s.text.isEmpty {
            let text = s.text.replacingOccurrences(of: "\r\n", with: "\n")
            if store.contains(where: { $0.text == text }) { part.existing += 1; continue }
            var copy = s
            copy.text = text
            if store.contains(where: { $0.id == s.id }) { copy.id = UUID() }
            if !s.keyword.isEmpty, store.contains(where: { $0.keyword == s.keyword }) { copy.keyword = "" }
            store.append(copy)
            part.added += 1
        }
        return part
    }

    static func mergeQuicklinks(_ incoming: [Quicklink], into links: inout [Quicklink]) -> Part {
        var part = Part(one: "quicklink", many: "quicklinks")
        for q in incoming where !q.name.trimmingCharacters(in: .whitespaces).isEmpty && !q.url.trimmingCharacters(in: .whitespaces).isEmpty {
            if links.contains(where: { Importers.sameSearch($0.url, q.url) }) { part.existing += 1; continue }
            var copy = q
            if links.contains(where: { $0.id == q.id }) { copy.id = UUID() }
            if !q.keyword.isEmpty, links.contains(where: { $0.keyword.caseInsensitiveCompare(q.keyword) == .orderedSame }) { copy.keyword = "" }
            links.append(copy)
            part.added += 1
        }
        return part
    }

    // MARK: Settings merge

    /// Tables that only gain missing keys (what's here wins); those marked true hold lists, which are united.
    static let tables: [String: Bool] = [
        "aliases": false, "commandHotkeys": false, "windowsCommandHotkeys": false, "queryPins": false, "autoQuit": false,
        "displayPresets": false, "windowsDisplayPresets": false, "keywords": true, "menuPins": true, "extensionPins": true,
    ]

    /// Where this window sits or what this Mac has seen: not something another computer's file should set.
    static let notImported: Set<String> = ["palettePosition", "onboardingDone"]

    /// Lists of records: the field that says two are the same.
    static let recordLists = ["favorites": "action", "customLayouts": "name", "aiCommands": "name", "agents": "name", "mcpServers": "name"]

    /// settings.json keys this build reads and writes (the rest are the other build's).
    static let knownKeys: Set<String> = Set((json(SettingsData()) as? [String: Any] ?? [:]).keys).union(JSONPassthrough.settings.optional)

    private static func canonical(_ value: Any?) -> String {
        guard let value, !(value is NSNull) else { return "null" }
        return (try? JSONSerialization.data(withJSONObject: [value], options: [.sortedKeys])).flatMap { String(data: $0, encoding: .utf8) } ?? "?"
    }

    /// `incoming` (a settings export) merged into `current`: the merged settings, the keys only the other build
    /// knows (merged with what `file` has for them), how many settings changed, and the quicklinks' own count.
    static func mergeSettings(_ current: SettingsData, file: [String: Any], incoming raw: [String: Any]) -> (merged: SettingsData, extra: [String: Any], changed: Int, links: Part) {
        let incoming = scrub(raw) as? [String: Any] ?? [:] // a hand-edited file can't bring secrets in either
        let base = json(current) as? [String: Any] ?? [:]
        var mine = base
        for (key, value) in file where !knownKeys.contains(key) && mine[key] == nil { mine[key] = value }
        var links = Part(one: "quicklink", many: "quicklinks")
        var quicklinks = current.quicklinks
        var inUse = Set([current.hotkey] + [current.clipboardHotkey].compactMap { $0 } + Array(current.commandHotkeys.values))
        var windowsInUse = Set(((file["windowsCommandHotkeys"] as? [String: Any]) ?? [:]).values.compactMap { ($0 as? String)?.lowercased() }
            + ["windowsHotkey", "windowsClipboardHotkey"].compactMap { (file[$0] as? String)?.lowercased() })
        var touched: [String] = []

        for key in incoming.keys.sorted() {
            guard let value = incoming[key], !(value is NSNull), !notImported.contains(key) else { continue }
            if key == "quicklinks" {
                if let list = value as? [Any] { links = mergeQuicklinks(decodeEach(list), into: &quicklinks) }
                continue
            }
            let before = canonical(mine[key])
            if let lists = tables[key], let table = value as? [String: Any] {
                var target = mine[key] as? [String: Any] ?? [:]
                for name in table.keys.sorted() {
                    guard let entry = table[name], !(entry is NSNull) else { continue }
                    if target[name] == nil {
                        if key == "commandHotkeys" {
                            guard let s: Shortcut = decodeEach([entry]).first, inUse.insert(s).inserted else { continue }
                        }
                        if key == "windowsCommandHotkeys" {
                            guard let h = entry as? String, windowsInUse.insert(h.lowercased()).inserted else { continue }
                        }
                        target[name] = entry
                    } else if lists, var have = target[name] as? [Any], let more = entry as? [Any] {
                        unite(&have, more, identity: nil)
                        target[name] = have
                    }
                }
                mine[key] = target
            } else if let list = value as? [Any] {
                var target = mine[key] as? [Any] ?? []
                unite(&target, list, identity: recordLists[key])
                mine[key] = target
            } else {
                mine[key] = value // a preference, or a group of them (snippetOptions): the file's
            }
            if canonical(mine[key]) != before { touched.append(key) }
        }

        // What this build knows is decoded (a key the other build shaped differently is left as it was here).
        func decode(_ d: [String: Any]) -> SettingsData? {
            (try? JSONSerialization.data(withJSONObject: d)).flatMap { try? JSONDecoder().decode(SettingsData.self, from: $0) }
        }
        var known = base
        for key in touched where knownKeys.contains(key) { known[key] = mine[key] }
        var merged = decode(known)
        var changed = touched.count
        if merged == nil {
            known = base
            for key in touched where knownKeys.contains(key) {
                var candidate = known
                candidate[key] = mine[key]
                if decode(candidate) != nil { known = candidate } else { changed -= 1 }
            }
            merged = decode(known)
        }
        var out = merged ?? current
        out.quicklinks = quicklinks
        let extra = touched.filter { !knownKeys.contains($0) }.reduce(into: [String: Any]()) { $0[$1] = mine[$1] }
        return (out, extra, changed, links)
    }

    /// Appends what `target` doesn't have: records by `identity` (or their id), anything else by value.
    private static func unite(_ target: inout [Any], _ more: [Any], identity: String?) {
        func id(_ n: Any) -> String {
            let o = n as? [String: Any]
            return ((identity.flatMap { o?[$0] as? String }) ?? (o?["id"] as? String) ?? canonical(n)).lowercased()
        }
        var seen = Set(target.map(id))
        for item in more where !(item is NSNull) && seen.insert(id(item)).inserted { target.append(item) }
    }

    // MARK: Raycast

    static func looksLikeRaycast(_ root: [String: Any]) -> Bool {
        root["quicklinks"] != nil || root["snippets"] != nil || root["commands"] != nil || (root["settings"] as? [String: Any])?["commands"] != nil
            || root.keys.contains { $0.hasPrefix("builtin_package_") }
    }

    /// {"quicklinks": […], "snippets": […]} from wherever the export keeps them.
    static func flattened(_ root: [String: Any]) -> [String: Any] {
        func list(_ key: String) -> [Any]? {
            (root[key] as? [String: Any])?[key] as? [Any] ?? root[key] as? [Any] ?? (root["builtin_package_" + key] as? [String: Any])?[key] as? [Any]
        }
        var out: [String: Any] = [:]
        if let links = list("quicklinks") { out["quicklinks"] = links }
        if let snippets = list("snippets") {
            // The newer export names a snippet's name "title".
            out["snippets"] = snippets.map { s -> Any in
                guard var o = s as? [String: Any], o["name"] == nil, let title = o["title"] else { return s }
                o["name"] = title
                return o
            }
        }
        return out
    }

    struct RaycastItems {
        var quicklinks: [Quicklink] = []
        var snippets: [(name: String, keyword: String, text: String)] = []
    }

    /// Quicklinks [{name, link}] and snippets [{name, text, keyword}]. {Query} becomes {argument}; the keyword
    /// is the name's last word (as the Mac always did).
    static func parseRaycast(_ root: [String: Any]) -> RaycastItems {
        var items = RaycastItems()
        for case let q as [String: Any] in root["quicklinks"] as? [Any] ?? [] {
            guard let name = q["name"] as? String, var url = q["link"] as? String ?? q["url"] as? String else { continue }
            url = url.replacingOccurrences(of: "{Query}", with: "{argument}").replacingOccurrences(of: "{query}", with: "{argument}")
            items.quicklinks.append(Quicklink(name: name, url: url, keyword: name.lowercased().split(separator: " ").last.map(String.init) ?? ""))
        }
        for case let s as [String: Any] in root["snippets"] as? [Any] ?? [] {
            if let name = s["name"] as? String, let text = s["text"] as? String { items.snippets.append((name, s["keyword"] as? String ?? "", text)) }
        }
        return items
    }

    /// Adds what's new: a link that's already one, or a snippet whose text is, is skipped; a taken keyword stays with its owner.
    static func mergeRaycastItems(_ items: RaycastItems, quicklinks: inout [Quicklink], snippets: inout [Snippet]) {
        for var q in items.quicklinks where !quicklinks.contains(where: { Importers.sameSearch($0.url, q.url) }) {
            if !q.keyword.isEmpty, quicklinks.contains(where: { $0.keyword.caseInsensitiveCompare(q.keyword) == .orderedSame }) { q.keyword = "" }
            quicklinks.append(q)
        }
        for (name, keyword, text) in items.snippets {
            let normalized = text.replacingOccurrences(of: "\r\n", with: "\n")
            guard !snippets.contains(where: { $0.text == normalized }) else { continue }
            let key = !keyword.isEmpty && snippets.contains { $0.keyword == keyword } ? "" : keyword
            snippets.append(Snippet(name: String(name.prefix(60)), keyword: key, text: normalized))
        }
    }

    /// For the Raycast card: "2 quicklinks · 1 snippet · 3 aliases · 2 hotkeys".
    static func describeRaycast(_ data: Data) -> String? {
        guard let root = (try? JSONSerialization.jsonObject(with: data, options: [.json5Allowed])) as? [String: Any], root[marker] == nil, looksLikeRaycast(root) else { return nil }
        let items = parseRaycast(flattened(root)), custom = RaycastCustomizations.parse(root)
        func n(_ c: Int, _ one: String, _ many: String) -> String { "\(c) \(c == 1 ? one : many)" }
        var parts = [n(items.quicklinks.count, "quicklink", "quicklinks"), n(items.snippets.count, "snippet", "snippets")]
        let aliases = custom.filter { $0.alias != nil }.count, hotkeys = custom.filter(\.hotkeyGiven).count
        if aliases > 0 { parts.append(n(aliases, "alias", "aliases")) }
        if hotkeys > 0 { parts.append(n(hotkeys, "hotkey", "hotkeys")) }
        return parts.joined(separator: " · ")
    }
}

/// One command's alias and hotkey in a Raycast export. `hotkey` is nil when there was none or it can't be
/// one here (`hotkeyGiven` tells which).
struct RaycastCustomization {
    let key: String
    let path: String
    let alias: String?
    let hotkey: Shortcut?
    let hotkeyGiven: Bool
}

enum RaycastCustomizations {
    static let appPrefix = "c:r:applications::*::application::=::", quicklinkPrefix = "c:r:quicklinks::*::quicklink::=::"

    /// The built-in commands both apps have (.examples/supercmd/src/main/raycast-config-import.ts:208-217).
    static let builtIns = [
        "builtin_command_clipboardHistory": "cmd:clipboard", "builtin_command_searchEmoji": "cmd:emoji",
        "builtin_command_lockScreen": "sys:lock", "builtin_command_extensionStore": "cmd:store",
    ]

    static func parse(_ root: [String: Any]) -> [RaycastCustomization] {
        func str(_ o: [String: Any], _ key: String) -> String { (o[key] as? String)?.trimmingCharacters(in: .whitespaces) ?? "" }
        var out: [RaycastCustomization] = []
        // Quicklinks are addressed by their Raycast id: their names, to find them here once imported.
        var linkNames: [String: String] = [:]
        let links = ((root["quicklinks"] as? [String: Any])?["quicklinks"] ?? root["quicklinks"] ?? (root["builtin_package_quicklinks"] as? [String: Any])?["quicklinks"]) as? [Any] ?? []
        for case let q as [String: Any] in links {
            let id = str(q, "id").isEmpty ? str(q, "uuid") : str(q, "id")
            if !id.isEmpty, !str(q, "name").isEmpty { linkNames[id.lowercased()] = str(q, "name") }
        }
        // The older export: rootSearch records.
        for case let r as [String: Any] in (root["builtin_package_rootSearch"] as? [String: Any])?["rootSearch"] as? [Any] ?? [] {
            let raw = str(r, "hotkey")
            let alias = cleanAlias(str(r, "alias").isEmpty ? singleTerm(str(r, "searchTerms")) : str(r, "alias"))
            if raw.isEmpty && alias == nil { continue }
            out.append(RaycastCustomization(key: str(r, "key"), path: str(r, "path"), alias: alias, hotkey: raw.isEmpty ? nil : decodeClassic(raw), hotkeyGiven: !raw.isEmpty))
        }
        // The newer one: commands with an id. The Mac takes macosHotkey, else the Windows one with Ctrl → ⌘.
        let commands = (root["settings"] as? [String: Any])?["commands"] as? [Any] ?? root["commands"] as? [Any] ?? []
        for case let c as [String: Any] in commands {
            let alias = cleanAlias(str(c, "alias"))
            let mac = c["macosHotkey"] as? [String: Any]
            let hotkey = mac ?? c["windowsHotkey"] as? [String: Any]
            if hotkey == nil && alias == nil { continue }
            let id = str(c, "id")
            let path = id.hasPrefix(appPrefix) ? String(id.dropFirst(appPrefix.count))
                : id.hasPrefix(quicklinkPrefix) ? linkNames[String(id.dropFirst(quicklinkPrefix.count)).lowercased()] ?? "" : ""
            out.append(RaycastCustomization(key: id, path: path, alias: alias, hotkey: hotkey.flatMap { decodeStructured($0, windows: mac == nil) }, hotkeyGiven: hotkey != nil))
        }
        return out
    }

    private static func cleanAlias(_ alias: String?) -> String? {
        let a = alias?.trimmingCharacters(in: .whitespaces) ?? ""
        return (1...20).contains(a.count) && !a.contains(where: \.isWhitespace) ? a.lowercased() : nil
    }

    /// searchTerms holds the alias in older exports, among other words: only a lone short word is taken as one.
    private static func singleTerm(_ terms: String) -> String? {
        (1...12).contains(terms.count) && terms.allSatisfy({ $0.isLetter || $0.isNumber }) ? terms.lowercased() : nil
    }

    // MARK: Hotkeys

    /// "Command-Shift-9": modifier names, then a macOS key code.
    static func decodeClassic(_ raw: String) -> Shortcut? {
        let parts = raw.split(separator: "-").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        guard parts.count >= 2, let last = parts.last, last.allSatisfy(\.isNumber), let code = Int(last) else { return nil }
        return compose(Array(parts.dropLast()), code: code, windows: false)
    }

    /// {kind: {type: "SingleStep", shortcut: {modifiers: [{modifier}], key: {type: "LayoutIndependent", code}}}}.
    static func decodeStructured(_ hotkey: [String: Any], windows: Bool) -> Shortcut? {
        guard let kind = hotkey["kind"] as? [String: Any], kind["type"] as? String == "SingleStep", let shortcut = kind["shortcut"] as? [String: Any],
              let key = shortcut["key"] as? [String: Any], let code = (key["code"] as? NSNumber)?.intValue else { return nil }
        let modifiers = (shortcut["modifiers"] as? [Any] ?? []).compactMap { ($0 as? [String: Any])?["modifier"] as? String }
        return compose(modifiers, code: code, windows: windows)
    }

    static let functionKeys: Set<Int> = [kVK_F1, kVK_F2, kVK_F3, kVK_F4, kVK_F5, kVK_F6, kVK_F7, kVK_F8, kVK_F9, kVK_F10, kVK_F11, kVK_F12,
                                         kVK_F13, kVK_F14, kVK_F15, kVK_F16, kVK_F17, kVK_F18, kVK_F19, kVK_F20]

    /// Carbon modifiers from Raycast's names. A Windows hotkey's Ctrl is ⌘ here and its Win key ⌃ (the Mac's convention).
    static func compose(_ modifiers: [String], code: Int, windows: Bool) -> Shortcut? {
        guard (0...126).contains(code), !KeyNames.name(UInt32(code)).hasPrefix("#") else { return nil }
        var cmd = false, ctrl = false, opt = false, shift = false
        for m in modifiers {
            switch m.lowercased() {
            case "command", "cmd", "meta": if windows { ctrl = true } else { cmd = true }
            case "control", "ctrl": if windows { cmd = true } else { ctrl = true }
            case "option", "alt", "opt": opt = true
            case "shift": shift = true
            case "hyper": cmd = true; ctrl = true; opt = true; shift = true
            default: return nil // fn, or something unknown
            }
        }
        // ⌘ / ⌘⇧ with a plain key belongs to the app in front (⌘C, ⌘⇧T), and a bare ⌃ one to text fields (⌃A, ⌃K).
        if !functionKeys.contains(code), !opt, !(ctrl && (cmd || shift)) { return nil }
        var mask = 0
        if cmd { mask |= cmdKey }
        if ctrl { mask |= controlKey }
        if opt { mask |= optionKey }
        if shift { mask |= shiftKey }
        return Shortcut(keyCode: UInt32(code), modifiers: UInt32(mask))
    }

    // MARK: Applying

    struct Applied {
        var aliases = Exchange.Part(one: "alias", many: "aliases")
        var hotkeys = Exchange.Part(one: "hotkey", many: "hotkeys")
        var unmatched = 0, unusable = 0
    }

    /// The action here for a Raycast command: a built-in both have, an app by its path or name, a quicklink by name.
    static func resolve(_ c: RaycastCustomization, _ settings: SettingsData, _ catalog: [Hit]) -> String? {
        if let builtIn = builtIns[c.key] { return builtIn }
        if c.key.hasPrefix(quicklinkPrefix) {
            guard !c.path.isEmpty else { return nil } // the quicklink's name in the file (parse)
            return settings.quicklinks.first { $0.name.caseInsensitiveCompare(c.path) == .orderedSame }.map { "quicklink:" + $0.id.uuidString }
        }
        guard !c.path.isEmpty else { return nil }
        let apps = catalog.filter { $0.kind == .app }
        if let app = apps.first(where: { $0.action.caseInsensitiveCompare(c.path) == .orderedSame }) { return app.action }
        var name = String(c.path.trimmingCharacters(in: CharacterSet(charactersIn: "/\\")).split(whereSeparator: { $0 == "/" || $0 == "\\" }).last ?? "")
        for ext in [".app", ".exe", ".lnk"] where name.lowercased().hasSuffix(ext) { name = String(name.dropLast(ext.count)) }
        return name.isEmpty ? nil : apps.first { $0.title.caseInsensitiveCompare(name) == .orderedSame }?.action
    }

    /// Adds the aliases and hotkeys to `settings`: what a command already has stays, and so does an alias or
    /// hotkey that something else uses.
    static func apply(_ items: [RaycastCustomization], to settings: inout SettingsData, catalog: [Hit]) -> Applied {
        var r = Applied()
        var used = Set([settings.hotkey] + [settings.clipboardHotkey].compactMap { $0 } + Array(settings.commandHotkeys.values))
        for c in items {
            guard let action = resolve(c, settings, catalog) else { r.unmatched += 1; continue }
            if let alias = c.alias {
                if settings.aliases[action] != nil || settings.aliases.values.contains(where: { $0.caseInsensitiveCompare(alias) == .orderedSame }) { r.aliases.existing += 1 }
                else { settings.aliases[action] = alias; r.aliases.added += 1 }
            }
            guard c.hotkeyGiven else { continue }
            guard let hotkey = c.hotkey else { r.unusable += 1; continue }
            if settings.commandHotkeys[action] != nil || !used.insert(hotkey).inserted { r.hotkeys.existing += 1 }
            else { settings.commandHotkeys[action] = hotkey; r.hotkeys.added += 1 }
        }
        return r
    }
}
