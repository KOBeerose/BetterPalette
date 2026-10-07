// Import from whatever is installed: Raycast (export file), Wox (web searches), Alfred (custom
// searches, snippets), Maccy (clipboard history) and macOS Text Replacements. Each source detects
// itself and describes what it would bring before anything is imported. Read-only on the source.

import AppKit
import SQLite3
import SwiftUI

/// What an import did: a short status for the card and a line of detail under it.
struct ImportOutcome {
    let status: String
    let detail: String
    let ok: Bool

    /// e.g. counts: [("quicklink", 2, 0), ("snippet", 0, 0)] → "2 added" / "Up to date"
    static func counts(_ parts: [(noun: String, added: Int, existing: Int)]) -> ImportOutcome {
        func n(_ c: Int, _ noun: String) -> String { "\(c) \(noun)\(c == 1 ? "" : "s")" }
        let added = parts.reduce(0) { $0 + $1.added }
        let existing = parts.filter { $0.existing > 0 }.map { n($0.existing, $0.noun) }
        let addedText = parts.filter { $0.added > 0 }.map { n($0.added, $0.noun) }
        if added == 0 {
            return ImportOutcome(status: "Up to date", detail: existing.isEmpty ? "Nothing to import" : existing.joined(separator: ", ") + " already in BetterPalette", ok: true)
        }
        let rest = existing.isEmpty ? "" : " · " + existing.joined(separator: ", ") + " already here"
        return ImportOutcome(status: "\(added) added", detail: "Imported " + addedText.joined(separator: ", ") + rest, ok: true)
    }

    static func failed(_ why: String) -> ImportOutcome { ImportOutcome(status: "Couldn't import", detail: why, ok: false) }
}

struct ImportSource: Identifiable {
    let id: String
    let name: String
    let icon: () -> NSImage?
    let detect: () -> String?          // nil: not on this Mac; else "2 web searches · …"
    let run: () -> ImportOutcome
    var needsFile = false               // Raycast: pick the export file
}

enum Importers {
    /// "https://www.google.com/search?q=" and "google.com/search?q=" are the same search.
    static func sameSearch(_ a: String, _ b: String) -> Bool { normalize(a) == normalize(b) }
    private static func normalize(_ url: String) -> String {
        var u = url.trimmingCharacters(in: .whitespaces).lowercased()
        for p in ["https://", "http://", "www."] where u.hasPrefix(p) { u.removeFirst(p.count) }
        if u.hasPrefix("www.") { u.removeFirst(4) }
        while u.hasSuffix("/") { u.removeLast() } // "github.com/" is "github.com" (as on Windows)
        return u
    }
    static func hasQuicklink(_ url: String) -> Bool { Settings.shared.data.quicklinks.contains { sameSearch($0.url, url) } }

    static var all: [ImportSource] { [raycast, wox, alfred, maccy, textReplacements] }

    /// "Import a File…": works out what the file is and imports it. A BetterPalette export (from this Mac or
    /// Windows) or a Raycast export with its aliases and hotkeys (.json, Exchange.swift), macOS Text
    /// Replacements dragged out of System Settings (.plist), a Maccy database (.sqlite), or a CSV of
    /// name,url[,keyword] quicklinks.
    static func importFile(_ url: URL) -> ImportOutcome {
        let ext = url.pathExtension.lowercased()
        guard let data = try? Data(contentsOf: url) else { return ImportOutcome(status: "Couldn't read it", detail: url.lastPathComponent, ok: false) }
        if ext == "json", let outcome = Exchange.importFile(url) { return outcome }
        if ext == "plist", let items = (try? PropertyListSerialization.propertyList(from: data, format: nil)) as? [[String: Any]] {
            var added = 0, had = 0
            for item in items {
                guard let phrase = item["phrase"] as? String, let shortcut = item["shortcut"] as? String else { continue }
                if SnippetStore.shared.snippets.contains(where: { $0.text == phrase }) { had += 1; continue }
                SnippetStore.shared.snippets.append(Snippet(name: shortcut, keyword: shortcut, text: phrase))
                added += 1
            }
            if added + had > 0 { return .counts([("snippet", added, had)]) }
        }
        if ["sqlite", "db", "sqlite3"].contains(ext) {
            let items = SQLiteRead.maccyItems(url.path)
            if !items.isEmpty {
                var added = 0
                for item in items.reversed() { if ClipboardHistory.shared.importItem(item) { added += 1 } }
                return .counts([("clipboard item", added, items.count - added)])
            }
        }
        if ext == "csv", let text = String(data: data, encoding: .utf8) {
            var added = 0, had = 0
            for line in text.split(whereSeparator: \.isNewline) {
                let f = line.split(separator: ",", omittingEmptySubsequences: false).map { $0.trimmingCharacters(in: CharacterSet(charactersIn: " \"")) }
                guard f.count >= 2, f[1].contains("://") || f[1].hasPrefix("/") || f[1].hasPrefix("~") else { continue }
                if hasQuicklink(f[1]) { had += 1; continue }
                Settings.shared.data.quicklinks.append(Quicklink(name: f[0], url: f[1], keyword: f.count > 2 ? f[2] : ""))
                added += 1
            }
            if added + had > 0 { return .counts([("quicklink", added, had)]) }
        }
        return ImportOutcome(status: "Not a known format",
                             detail: "Supported: a BetterPalette or Raycast export (.json), macOS text replacements (.plist), a Maccy database (.sqlite), a CSV of name,url,keyword", ok: false)
    }

    static func appIcon(_ bundleIDs: [String], paths: [String] = []) -> NSImage? {
        for id in bundleIDs { if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) { return NSWorkspace.shared.icon(forFile: url.path) } }
        for p in paths where FileManager.default.fileExists(atPath: p) { return NSWorkspace.shared.icon(forFile: p) }
        return nil
    }

    // MARK: Raycast

    static var raycastPath = RaycastImport.defaultPath
    static let raycast = ImportSource(
        id: "raycast", name: "Raycast", icon: { appIcon(["com.raycast.macos"]) ?? RaycastImport.cachedIcon() },
        detect: { FileManager.default.fileExists(atPath: raycastPath) ? RaycastImport.describe(path: raycastPath) : nil },
        run: { RaycastImport.run(path: raycastPath) }, needsFile: true)

    // MARK: Wox (web searches → quicklinks)

    static let woxDB = NSHomeDirectory() + "/.wox/wox-user/wox.db"
    static let wox = ImportSource(
        id: "wox", name: "Wox", icon: { appIcon(["com.github.wox.dev", "com.wox.launcher"], paths: [NSHomeDirectory() + "/Applications/Wox.app", "/Applications/Wox.app"]) },
        detect: {
            let searches = woxSearches()
            return searches.isEmpty ? nil : "\(searches.count) web search\(searches.count == 1 ? "" : "es") → quicklinks"
        },
        run: {
            var added = 0, existing = 0
            for q in woxSearches() {
                if hasQuicklink(q.url) { existing += 1; continue }
                Settings.shared.data.quicklinks.append(q)
                added += 1
            }
            return .counts([("quicklink", added, existing)])
        })

    static func woxSearches() -> [Quicklink] {
        guard let json = SQLiteRead.strings(woxDB, "SELECT value FROM plugin_settings WHERE key = 'webSearches'").first,
              let list = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [[String: Any]] else { return [] }
        return list.compactMap { w in
            guard (w["Enabled"] as? Bool) ?? true, let url = (w["Urls"] as? [String])?.first, let keyword = w["Keyword"] as? String else { return nil }
            let normalized = url.replacingOccurrences(of: "{wox:parameter?name=query}", with: "{argument}").replacingOccurrences(of: "{query}", with: "{argument}")
            var title = (w["Title"] as? String ?? keyword)
            if let r = title.range(of: " for {") { title = String(title[..<r.lowerBound]) }
            return Quicklink(name: title, url: normalized, keyword: keyword)
        }
    }

    // MARK: Alfred (custom web searches → quicklinks, snippets)

    static var alfredPrefs: String? {
        let base = NSHomeDirectory() + "/Library/Application Support/Alfred"
        // Synced preferences live wherever prefs.json points; default is inside Application Support.
        if let data = FileManager.default.contents(atPath: base + "/prefs.json"),
           let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
           let current = (json["current"] as? String) {
            return (current as NSString).expandingTildeInPath
        }
        let local = base + "/Alfred.alfredpreferences"
        return FileManager.default.fileExists(atPath: local) ? local : nil
    }

    static let alfred = ImportSource(
        id: "alfred", name: "Alfred", icon: { appIcon(["com.runningwithcrayons.Alfred"]) },
        detect: {
            guard alfredPrefs != nil else { return nil }
            let (links, snippets) = (alfredSearches().count, alfredSnippets().count)
            return links + snippets == 0 ? nil : "\(links) custom search\(links == 1 ? "" : "es") · \(snippets) snippet\(snippets == 1 ? "" : "s")"
        },
        run: {
            var links = 0, linksHad = 0, snips = 0, snipsHad = 0
            for q in alfredSearches() { if hasQuicklink(q.url) { linksHad += 1 } else { Settings.shared.data.quicklinks.append(q); links += 1 } }
            for s in alfredSnippets() {
                if SnippetStore.shared.snippets.contains(where: { $0.text == s.text }) { snipsHad += 1 } else { SnippetStore.shared.snippets.append(s); snips += 1 }
            }
            return .counts([("quicklink", links, linksHad), ("snippet", snips, snipsHad)])
        })

    static func alfredSearches() -> [Quicklink] {
        guard let prefs = alfredPrefs,
              let dict = NSDictionary(contentsOfFile: prefs + "/preferences/features/websearch/prefs.plist") as? [String: Any],
              let custom = dict["customSites"] as? [String: [String: Any]] else { return [] }
        return custom.values.compactMap { site in
            guard (site["enabled"] as? Bool) ?? true, let url = site["url"] as? String, let keyword = site["keyword"] as? String else { return nil }
            let name = (site["text"] as? String ?? keyword).replacingOccurrences(of: " '{query}'", with: "").replacingOccurrences(of: " {query}", with: "")
            return Quicklink(name: name, url: url.replacingOccurrences(of: "{query}", with: "{argument}"), keyword: keyword)
        }
    }

    static func alfredSnippets() -> [Snippet] {
        guard let prefs = alfredPrefs, let e = FileManager.default.enumerator(atPath: prefs + "/snippets") else { return [] }
        var out: [Snippet] = []
        for case let file as String in e where file.hasSuffix(".json") {
            guard let data = FileManager.default.contents(atPath: prefs + "/snippets/" + file),
                  let s = (try? JSONSerialization.jsonObject(with: data) as? [String: Any])?["alfredsnippet"] as? [String: Any],
                  let text = s["snippet"] as? String else { continue }
            out.append(Snippet(name: s["name"] as? String ?? String(text.prefix(30)), keyword: s["keyword"] as? String ?? "", text: text))
        }
        return out
    }

    // MARK: Maccy (clipboard history)

    static let maccyDB = ProcessInfo.processInfo.environment["BP_MACCY_DB"] ?? NSHomeDirectory() + "/Library/Containers/org.p0deje.Maccy/Data/Library/Application Support/Maccy/Storage.sqlite"
    static let maccy = ImportSource(
        id: "maccy", name: "Maccy", icon: { appIcon(["org.p0deje.Maccy"]) },
        detect: {
            guard FileManager.default.fileExists(atPath: maccyDB) else { return nil }
            return "Clipboard history (encrypted on import) · text and images"
        },
        run: {
            let items = SQLiteRead.maccyItems(maccyDB)
            guard !items.isEmpty else { return .failed("Nothing readable (or macOS blocked access to Maccy's data)") }
            var added = 0
            for item in items.reversed() { if ClipboardHistory.shared.importItem(item) { added += 1 } }
            return .counts([("clipboard item", added, items.count - added)])
        })

    // MARK: macOS Text Replacements (→ snippets)

    static let textReplacementsDB = NSHomeDirectory() + "/Library/KeyboardServices/TextReplacements.db"
    static let textReplacements = ImportSource(
        id: "textreplacements", name: "macOS Text Replacements", icon: { appIcon(["com.apple.systempreferences"]) },
        detect: {
            let n = textReplacementEntries().count
            return n == 0 ? nil : "\(n) replacement\(n == 1 ? "" : "s") → searchable snippets (macOS keeps expanding them)"
        },
        run: {
            var added = 0, existing = 0
            for (shortcut, phrase) in textReplacementEntries() {
                if SnippetStore.shared.snippets.contains(where: { $0.text == phrase }) { existing += 1; continue }
                // No trigger keyword: macOS already expands these; ours would expand them twice.
                SnippetStore.shared.snippets.append(Snippet(name: "\(shortcut) → \(phrase.prefix(40))", keyword: "", text: phrase))
                added += 1
            }
            return .counts([("snippet", added, existing)])
        })

    static func textReplacementEntries() -> [(String, String)] {
        SQLiteRead.pairs(textReplacementsDB, "SELECT ZSHORTCUT, ZPHRASE FROM ZTEXTREPLACEMENTENTRY WHERE ZWASDELETED = 0 AND ZPHRASE IS NOT NULL")
    }
}

/// Read-only SQLite helpers for other apps' databases (opened with mode=ro, never written).
enum SQLiteRead {
    private static func open(_ path: String) -> OpaquePointer? {
        guard FileManager.default.fileExists(atPath: path) else { return nil }
        var db: OpaquePointer?
        guard sqlite3_open_v2(path, &db, SQLITE_OPEN_READONLY, nil) == SQLITE_OK else {
            NSLog("BetterPalette import: can't open %@: %@", path, String(cString: sqlite3_errmsg(db)))
            sqlite3_close(db)
            return nil
        }
        return db
    }

    static func strings(_ path: String, _ sql: String) -> [String] {
        guard let db = open(path) else { return [] }
        defer { sqlite3_close(db) }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return [] }
        defer { sqlite3_finalize(stmt) }
        var out: [String] = []
        while sqlite3_step(stmt) == SQLITE_ROW { if let t = sqlite3_column_text(stmt, 0) { out.append(String(cString: t)) } }
        return out
    }

    static func pairs(_ path: String, _ sql: String) -> [(String, String)] {
        guard let db = open(path) else { return [] }
        defer { sqlite3_close(db) }
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return [] }
        defer { sqlite3_finalize(stmt) }
        var out: [(String, String)] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            guard let a = sqlite3_column_text(stmt, 0), let b = sqlite3_column_text(stmt, 1) else { continue }
            out.append((String(cString: a), String(cString: b)))
        }
        return out
    }

    struct MaccyItem { let text: String?; let png: Data?; let app: String; let date: Date; let pinned: Bool }

    /// Maccy's Core Data store: one ZHISTORYITEM per copy, its representations in ZHISTORYITEMCONTENT.
    static func maccyItems(_ path: String) -> [MaccyItem] {
        guard let db = open(path) else { return [] }
        defer { sqlite3_close(db) }
        let sql = """
            SELECT i.Z_PK, i.ZLASTCOPIEDAT, IFNULL(i.ZAPPLICATION, ''), IFNULL(i.ZPIN, ''), c.ZTYPE, c.ZVALUE
            FROM ZHISTORYITEM i JOIN ZHISTORYITEMCONTENT c ON c.ZITEM = i.Z_PK
            WHERE c.ZTYPE IN ('public.utf8-plain-text', 'public.png', 'public.tiff') ORDER BY i.ZLASTCOPIEDAT DESC
            """
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else {
            NSLog("BetterPalette import: Maccy query failed: %@", String(cString: sqlite3_errmsg(db)))
            return []
        }
        defer { sqlite3_finalize(stmt) }
        var byItem: [Int64: (text: String?, png: Data?, app: String, date: Date, pinned: Bool)] = [:]
        var order: [Int64] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            let pk = sqlite3_column_int64(stmt, 0)
            // Core Data dates are seconds since 2001-01-01.
            let date = Date(timeIntervalSinceReferenceDate: sqlite3_column_double(stmt, 1))
            let app = String(cString: sqlite3_column_text(stmt, 2))
            let pinned = !(String(cString: sqlite3_column_text(stmt, 3))).isEmpty
            let type = String(cString: sqlite3_column_text(stmt, 4))
            guard let blob = sqlite3_column_blob(stmt, 5) else { continue }
            let data = Data(bytes: blob, count: Int(sqlite3_column_bytes(stmt, 5)))
            if byItem[pk] == nil { byItem[pk] = (nil, nil, app, date, pinned); order.append(pk) }
            if type == "public.utf8-plain-text" { byItem[pk]?.text = String(data: data, encoding: .utf8) }
            else if byItem[pk]?.png == nil, let rep = NSBitmapImageRep(data: data) { byItem[pk]?.png = rep.representation(using: .png, properties: [:]) }
        }
        return order.compactMap { pk in byItem[pk].map { MaccyItem(text: $0.text, png: $0.png, app: $0.app, date: $0.date, pinned: $0.pinned) } }
    }
}

// MARK: - UI

/// Cards for every import source found on this Mac (onboarding and Settings → Import).
struct ImportList: View {
    @State private var results: [String: ImportOutcome] = [:]
    @State private var refresh = 0

    var body: some View {
        // Only what's actually on this Mac; anything else goes through "Import a File…".
        let found = Importers.all.compactMap { s -> (ImportSource, String?)? in
            let d = s.detect()
            return d != nil ? (s, d) : nil
        }
        VStack(spacing: 10) {
            ForEach(found, id: \.0.id) { source, detail in
                ImportSourceCard(source: source, detail: detail, result: results[source.id],
                                 onImport: { results[source.id] = source.run() }, onChooseFile: nil)
            }
            if found.isEmpty {
                Text("No Raycast export, Wox, Alfred, Maccy or text replacements found on this Mac.").font(.caption).foregroundStyle(.secondary)
            }
            fileCard
        }
        .id(refresh)
    }

    private var fileCard: some View {
        HStack(spacing: 14) {
            Image(systemName: "doc.badge.plus").font(.system(size: 20, weight: .medium)).foregroundStyle(.white)
                .frame(width: 42, height: 42)
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(LinearGradient(colors: [Color(white: 0.26), Color(white: 0.12)], startPoint: .top, endPoint: .bottom)))
                .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).stroke(Color.white.opacity(0.12), lineWidth: 0.5))
            VStack(alignment: .leading, spacing: 3) {
                Text("Import a File…").font(.headline)
                Text(results["file"]?.detail ?? "A BetterPalette export (from this Mac or Windows), a Raycast export with its aliases and hotkeys, macOS text replacements (.plist), a Maccy database or a CSV of links. We'll work out which.")
                    .font(.caption).foregroundStyle(.secondary).lineLimit(3).fixedSize(horizontal: false, vertical: true)
            }
            Spacer()
            if let r = results["file"] {
                Label(r.status, systemImage: r.ok ? "checkmark.circle.fill" : "exclamationmark.triangle.fill")
                    .foregroundStyle(r.ok ? .green : .orange).font(.callout.weight(.medium)).lineLimit(1).fixedSize()
            }
            Button("Choose File…") { chooseFile() }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.06)))
        .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(Color.secondary.opacity(0.25), style: StrokeStyle(lineWidth: 1, dash: [5, 4])))
    }

    private func chooseFile() {
        let panel = NSOpenPanel()
        panel.directoryURL = URL(fileURLWithPath: NSHomeDirectory() + "/Desktop")
        if panel.runModal() == .OK, let url = panel.url {
            if url.pathExtension.lowercased() == "json", let data = try? Data(contentsOf: url), Exchange.describeRaycast(data) != nil { Importers.raycastPath = url.path }
            results["file"] = Importers.importFile(url)
        }
    }

    private func chooseRaycastFile() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.json]
        panel.directoryURL = URL(fileURLWithPath: NSHomeDirectory() + "/Desktop")
        if panel.runModal() == .OK, let url = panel.url {
            Importers.raycastPath = url.path
            results["raycast"] = nil
            refresh += 1
        }
    }
}

/// Settings → Import & Export: snippets, quicklinks or every setting as JSON (Exchange.swift), in the format
/// the Windows build reads; Import a File… above brings one back.
struct ExportCard: View {
    @State private var result: ImportOutcome?

    var body: some View {
        HStack(spacing: 14) {
            Image(systemName: "square.and.arrow.up").font(.system(size: 19, weight: .medium)).foregroundStyle(.white)
                .frame(width: 42, height: 42)
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(LinearGradient(colors: [Color(red: 0.35, green: 0.55, blue: 1), Color(red: 0.2, green: 0.35, blue: 0.85)], startPoint: .top, endPoint: .bottom)))
                .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).stroke(Color.white.opacity(0.12), lineWidth: 0.5))
            VStack(alignment: .leading, spacing: 3) {
                Text("Export").font(.headline)
                Text(result?.detail ?? Exchange.exportHint).font(.caption).foregroundStyle(.secondary).lineLimit(3).fixedSize(horizontal: false, vertical: true)
            }
            Spacer()
            if let r = result {
                Image(systemName: r.ok ? "checkmark.circle.fill" : "exclamationmark.triangle.fill").foregroundStyle(r.ok ? .green : .orange)
            }
            HStack(spacing: 6) {
                Button("Snippets…") { save(.snippets) }
                Button("Quicklinks…") { save(.quicklinks) }
                Button("Settings…") { save(.settings) }
            }
            .fixedSize()
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.09)))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color.secondary.opacity(0.14)))
    }

    private func save(_ kind: Exchange.Kind) {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.json]
        panel.nameFieldStringValue = Exchange.defaultFileName(kind)
        panel.directoryURL = URL(fileURLWithPath: NSHomeDirectory() + "/Desktop")
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            try Exchange.export(kind).write(to: url, options: .atomic)
            result = ImportOutcome(status: "Saved", detail: "Saved \(url.lastPathComponent): no secrets in it. Import it here or on Windows (Settings → Import → Import a File…).", ok: true)
        } catch {
            result = .failed("Couldn't save: \(error.localizedDescription)")
        }
    }
}

private struct ImportSourceCard: View {
    let source: ImportSource
    let detail: String?
    let result: ImportOutcome?
    let onImport: () -> Void
    let onChooseFile: (() -> Void)?

    var body: some View {
        HStack(spacing: 14) {
            Group {
                if let icon = source.icon() { Image(nsImage: icon).resizable() }
                else { Image(systemName: "square.and.arrow.down.on.square").resizable().scaledToFit().padding(9).foregroundStyle(.secondary) }
            }
            .frame(width: 42, height: 42)
            VStack(alignment: .leading, spacing: 3) {
                Text(source.name).font(.headline)
                Text(result?.detail ?? detail ?? "Export from Raycast → Settings → Advanced, then choose the file").font(.caption).foregroundStyle(.secondary).lineLimit(2)
                if source.needsFile, detail != nil {
                    Text((Importers.raycastPath as NSString).abbreviatingWithTildeInPath).font(.caption2).foregroundStyle(.tertiary).lineLimit(1).truncationMode(.middle)
                }
            }
            Spacer()
            if let result {
                Label(result.status, systemImage: result.ok ? "checkmark.circle.fill" : "exclamationmark.triangle.fill")
                    .foregroundStyle(result.ok ? .green : .orange).font(.callout.weight(.medium)).lineLimit(1).fixedSize()
            } else {
                if let onChooseFile { Button(detail == nil ? "Choose File…" : "Other File…", action: onChooseFile).buttonStyle(.borderless) }
                if detail != nil { Button("Import", action: onImport).buttonStyle(.borderedProminent) }
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.09)))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(result == nil ? Color.secondary.opacity(0.14) : (result!.ok ? Color.green : Color.orange).opacity(0.5)))
    }
}
