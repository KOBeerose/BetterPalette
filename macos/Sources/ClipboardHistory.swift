// Clipboard history: a pasteboard monitor plus a small SQLite store (the system libsqlite3).
// Skips concealed/transient content and password-manager apps (nspasteboard.org conventions).
//
// At rest, text and images are AES-GCM encrypted with a key kept in the login Keychain; the
// dedupe hash is an HMAC under the same key, so the database alone reveals only metadata
// (type, source app, time). Search runs over an in-memory decrypted cache (≤ maxItems rows).
//
// Rich clipboard (ROADMAP 5.8, Windows' ClipboardHistory.Rich.cs): the HTML and RTF a copied text
// came with are kept next to it (sealed_rich, sealed like the rest, at most 1 MB) so pasting it back
// keeps its formatting. Nothing rich is held in memory: an item only carries which formats it has
// (ClipItem.rich), and the data is decrypted when the item is pasted or copied back. Rich formats are
// read only after the same checks as the text (concealed, transient, password-manager types, ignored apps).

import AppKit
import CryptoKit
import Security
import SQLite3
import Vision

/// The formatted versions of a copied text: the pasteboard's public.html and public.rtf, as the app wrote them.
struct RichClip: Equatable {
    var html: Data?
    var rtf: Data?

    /// More rich data than this for one item isn't kept (the text still is).
    static let maxBytes = 1024 * 1024
    static let hasHTML = 1, hasRTF = 2

    var flags: Int { (html != nil ? Self.hasHTML : 0) | (rtf != nil ? Self.hasRTF : 0) }

    static func label(_ flags: Int) -> String { [flags & hasHTML != 0 ? "HTML" : nil, flags & hasRTF != 0 ? "RTF" : nil].compactMap { $0 }.joined(separator: ", ") }

    /// The formats worth keeping, or nil: none, blank, or too large. HTML is what most apps paste, so when
    /// both together are over the limit the RTF goes.
    static func make(html: Data?, rtf: Data?) -> RichClip? {
        func usable(_ d: Data?) -> Data? {
            guard let d, d.count <= maxBytes, d.contains(where: { !($0 == 32 || $0 == 0 || (9...13).contains($0)) }) else { return nil }
            return d
        }
        let h = usable(html)
        var r = usable(rtf)
        if (h?.count ?? 0) + (r?.count ?? 0) > maxBytes { r = nil }
        return h == nil && r == nil ? nil : RichClip(html: h, rtf: r)
    }

    /// The rich formats on `pb`, or nil. Concealed and password-manager copies yield nothing, checked
    /// here on the pasteboard itself too (the caller has already skipped them).
    static func read(_ pb: NSPasteboard) -> RichClip? {
        let types = Set((pb.types ?? []).map(\.rawValue))
        guard types.isDisjoint(with: ClipboardHistory.skippedTypes) else { return nil }
        return make(html: types.contains(NSPasteboard.PasteboardType.html.rawValue) ? pb.data(forType: .html) : nil,
                    rtf: types.contains(NSPasteboard.PasteboardType.rtf.rawValue) ? pb.data(forType: .rtf) : nil)
    }

    /// Puts the formats back next to the text already on `pb`.
    func add(to pb: NSPasteboard) {
        if let html { pb.setData(html, forType: .html) }
        if let rtf { pb.setData(rtf, forType: .rtf) }
    }

    func encode() -> Data? {
        var dict: [String: Data] = [:]
        dict["html"] = html
        dict["rtf"] = rtf
        return try? PropertyListSerialization.data(fromPropertyList: dict, format: .binary, options: 0)
    }

    static func decode(_ data: Data) -> RichClip? {
        guard let dict = (try? PropertyListSerialization.propertyList(from: data, format: nil)) as? [String: Data] else { return nil }
        let r = RichClip(html: dict["html"], rtf: dict["rtf"])
        return r.flags == 0 ? nil : r
    }
}

struct ClipItem {
    /// `email` is a filter only (text items that are one e-mail address): never stored.
    enum Kind: String { case text, link, image, file, color, email }
    let id: Int64
    let kind: Kind
    let text: String
    let image: Data?
    let appName: String
    let appBundle: String
    let created: Date
    let pinned: Bool
    let width: Int
    let height: Int
    /// The cache keeps at most `ClipboardHistory.previewLimit` characters; the full text is decrypted on copy.
    var truncated: Bool = false
    /// Text recognised in an image (Vision, on-device), so screenshots are searchable.
    var ocr: String = ""
    /// An image whose text hasn't been looked for yet (the background OCR pass is behind).
    var ocrPending: Bool = false
    /// A name you gave it (Rename…), shown instead of the content; encrypted like the rest.
    var title: String = ""
    /// Which rich formats were copied with the text (RichClip.hasHTML | hasRTF); the data stays sealed until pasted.
    var rich: Int = 0
    /// One e-mail address and nothing else (the Email filter), worked out once when the cache loads.
    var isEmail: Bool = false
}

final class ClipboardHistory {
    static let shared = ClipboardHistory()

    private var db: OpaquePointer?
    private var timer: Timer?
    private var lastChangeCount = NSPasteboard.general.changeCount
    private var ownWriteChangeCount = -1
    private let maxImageBytes = 8 * 1024 * 1024
    private let maxItems = 1000
    private let key: SymmetricKey
    private var cache: [ClipItem] = [] // newest first, pinned on top; text previews only, no image data
    static let previewLimit = 20_000
    var onChange: () -> Void = {}

    static let skippedTypes: Set<String> = [
        "org.nspasteboard.ConcealedType", "org.nspasteboard.TransientType", "org.nspasteboard.AutoGeneratedType",
        "com.agilebits.onepassword", "de.petermaurer.TransientPasteboardType",
    ]

    private init() {
        key = SecretStore.clipboardKey()
        let path = Settings.directory.appendingPathComponent("clipboard.sqlite").path
        guard sqlite3_open(path, &db) == SQLITE_OK else { return }
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: path)
        exec("""
            PRAGMA journal_mode=WAL;
            PRAGMA secure_delete=ON;
            CREATE TABLE IF NOT EXISTS items(
              id INTEGER PRIMARY KEY, kind TEXT NOT NULL, text TEXT NOT NULL, image BLOB,
              app_name TEXT NOT NULL DEFAULT '', app_bundle TEXT NOT NULL DEFAULT '',
              created REAL NOT NULL, pinned INTEGER NOT NULL DEFAULT 0, hash TEXT NOT NULL UNIQUE,
              width INTEGER NOT NULL DEFAULT 0, height INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS items_created ON items(pinned DESC, created DESC);
            """)
        exec("ALTER TABLE items ADD COLUMN sealed BLOB") // fails harmlessly once the column exists
        exec("ALTER TABLE items ADD COLUMN sealed_image BLOB")
        exec("ALTER TABLE items ADD COLUMN sealed_preview BLOB") // first previewLimit chars of long texts
        exec("ALTER TABLE items ADD COLUMN sealed_title BLOB") // Rename… (nil = derived from the content)
        exec("ALTER TABLE items ADD COLUMN sealed_ocr BLOB") // text recognised in images
        exec("ALTER TABLE items ADD COLUMN sealed_rich BLOB") // the HTML and RTF a text was copied with (RichClip)
        exec("ALTER TABLE items ADD COLUMN rich INTEGER NOT NULL DEFAULT 0") // which of them (metadata, like kind)
        migratePlaintext()
        backfillPreviews()
        // Fold the WAL back into the main file so no pre-encryption pages linger in either.
        exec("PRAGMA wal_checkpoint(TRUNCATE)")
        loadCache()
    }

    // MARK: Encryption

    private func seal(_ data: Data) -> Data? { try? AES.GCM.seal(data, using: key).combined }
    private func open(_ data: Data) -> Data? { (try? AES.GCM.SealedBox(combined: data)).flatMap { try? AES.GCM.open($0, using: key) } }

    private func hash(kind: ClipItem.Kind, text: String, image: Data?) -> String {
        var mac = HMAC<SHA256>(key: key)
        mac.update(data: Data(kind.rawValue.utf8))
        mac.update(data: Data(text.utf8))
        if let image { mac.update(data: image) }
        return Data(mac.finalize()).map { String(format: "%02x", $0) }.joined()
    }

    /// Rows written before encryption existed: seal them and blank the plaintext.
    private func migratePlaintext() {
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT id, kind, text, image FROM items WHERE sealed IS NULL", -1, &stmt, nil) == SQLITE_OK else { return }
        var rows: [(Int64, ClipItem.Kind, String, Data?)] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            let blob: Data? = sqlite3_column_type(stmt, 3) == SQLITE_NULL ? nil : Data(bytes: sqlite3_column_blob(stmt, 3), count: Int(sqlite3_column_bytes(stmt, 3)))
            rows.append((sqlite3_column_int64(stmt, 0), ClipItem.Kind(rawValue: String(cString: sqlite3_column_text(stmt, 1))) ?? .text,
                         String(cString: sqlite3_column_text(stmt, 2)), blob))
        }
        sqlite3_finalize(stmt)
        guard !rows.isEmpty else { return }
        exec("BEGIN")
        for (id, kind, text, image) in rows {
            var up: OpaquePointer?
            guard sqlite3_prepare_v2(db, "UPDATE OR IGNORE items SET sealed = ?, sealed_image = ?, text = '', image = NULL, hash = ? WHERE id = ?", -1, &up, nil) == SQLITE_OK else { continue }
            bindBlob(up, 1, seal(Data(text.utf8)))
            bindBlob(up, 2, image.flatMap(seal))
            bind(up, 3, hash(kind: kind, text: text, image: image))
            sqlite3_bind_int64(up, 4, id)
            sqlite3_step(up)
            sqlite3_finalize(up)
        }
        exec("DELETE FROM items WHERE sealed IS NULL") // duplicates that collided on the new hash
        exec("COMMIT")
        exec("VACUUM") // rewrite the file without the old plaintext pages
    }

    /// Long items written before previews existed: seal a preview once, so launches never decrypt them in full.
    private func backfillPreviews() {
        var stmt: OpaquePointer?
        // A sealed box is 28 bytes of nonce + tag plus the plaintext; only long texts need a preview.
        let sql = "SELECT id, sealed FROM items WHERE sealed_preview IS NULL AND length(sealed) > \(Self.previewLimit + 28)"
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return }
        var previews: [(Int64, Data)] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            autoreleasepool {
                guard let sealed = columnBlob(stmt, 1), let plain = open(sealed), let text = String(data: plain, encoding: .utf8),
                      text.count > Self.previewLimit, let preview = seal(Data(text.prefix(Self.previewLimit).utf8)) else { return }
                previews.append((sqlite3_column_int64(stmt, 0), preview))
            }
        }
        sqlite3_finalize(stmt)
        for (id, preview) in previews {
            var up: OpaquePointer?
            guard sqlite3_prepare_v2(db, "UPDATE items SET sealed_preview = ? WHERE id = ?", -1, &up, nil) == SQLITE_OK else { continue }
            bindBlob(up, 1, preview)
            sqlite3_bind_int64(up, 2, id)
            sqlite3_step(up)
            sqlite3_finalize(up)
        }
    }

    private func loadCache() {
        var stmt: OpaquePointer?
        let sql = "SELECT id, kind, COALESCE(sealed_preview, sealed), sealed_preview IS NOT NULL, sealed_ocr, app_name, app_bundle, created, pinned, width, height, sealed_title, rich FROM items ORDER BY pinned DESC, created DESC LIMIT \(maxItems)"
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return }
        defer { sqlite3_finalize(stmt) }
        var out: [ClipItem] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            guard let sealed = columnBlob(stmt, 2), let plain = open(sealed), let text = String(data: plain, encoding: .utf8) else { continue }
            let kind = ClipItem.Kind(rawValue: String(cString: sqlite3_column_text(stmt, 1))) ?? .text
            out.append(ClipItem(
                id: sqlite3_column_int64(stmt, 0),
                kind: kind,
                text: text, image: nil,
                appName: String(cString: sqlite3_column_text(stmt, 5)),
                appBundle: String(cString: sqlite3_column_text(stmt, 6)),
                created: Date(timeIntervalSince1970: sqlite3_column_double(stmt, 7)),
                pinned: sqlite3_column_int(stmt, 8) != 0,
                width: Int(sqlite3_column_int64(stmt, 9)), height: Int(sqlite3_column_int64(stmt, 10)),
                truncated: sqlite3_column_int(stmt, 3) != 0,
                ocr: columnBlob(stmt, 4).flatMap(open).flatMap { String(data: $0, encoding: .utf8) } ?? "",
                ocrPending: sqlite3_column_type(stmt, 4) == SQLITE_NULL,
                title: columnBlob(stmt, 11).flatMap(open).flatMap { String(data: $0, encoding: .utf8) } ?? "",
                rich: Int(sqlite3_column_int(stmt, 12)),
                isEmail: kind == .text && Self.isEmail(text)))
        }
        cache = out
        Memory.releaseFreedPages() // decrypting big items leaves freed pages behind
    }

    // MARK: Monitoring

    // MARK: OCR

    private let ocrQueue = DispatchQueue(label: "betterpalette.ocr", qos: .utility)
    private var ocrRunning = false

    /// Recognises text in images that don't have it yet (newest first, a few at a time), off the main thread.
    func recognizeTextInPendingImages(limit: Int = 25) {
        guard !ocrRunning else { return }
        var pending: [(Int64, Data)] = []
        var stmt: OpaquePointer?
        if sqlite3_prepare_v2(db, "SELECT id, sealed_image FROM items WHERE kind = 'image' AND sealed_ocr IS NULL AND sealed_image IS NOT NULL ORDER BY created DESC LIMIT \(limit)", -1, &stmt, nil) == SQLITE_OK {
            while sqlite3_step(stmt) == SQLITE_ROW { if let blob = columnBlob(stmt, 1), let png = open(blob) { pending.append((sqlite3_column_int64(stmt, 0), png)) } }
        }
        sqlite3_finalize(stmt)
        guard !pending.isEmpty else { return }
        ocrRunning = true
        ocrQueue.async { [weak self] in
            var results: [(Int64, String)] = []
            for (id, png) in pending {
                autoreleasepool {
                    guard let cg = NSBitmapImageRep(data: png)?.cgImage else { results.append((id, "")); return }
                    let request = VNRecognizeTextRequest()
                    request.recognitionLevel = .accurate
                    request.usesLanguageCorrection = true
                    try? VNImageRequestHandler(cgImage: cg).perform([request])
                    let text = (request.results ?? []).compactMap { $0.topCandidates(1).first?.string }.joined(separator: "\n")
                    results.append((id, text))
                }
            }
            DispatchQueue.main.async {
                guard let self else { return }
                for (id, text) in results {
                    var up: OpaquePointer?
                    guard sqlite3_prepare_v2(self.db, "UPDATE items SET sealed_ocr = ? WHERE id = ?", -1, &up, nil) == SQLITE_OK else { continue }
                    // Empty results are stored too (sealed ""), so an image is only processed once.
                    self.bindBlob(up, 1, self.seal(Data(text.utf8)))
                    sqlite3_bind_int64(up, 2, id)
                    sqlite3_step(up)
                    sqlite3_finalize(up)
                }
                self.ocrRunning = false
                self.loadCache()
                self.onChange()
            }
        }
    }

    private var ocrIdle: DispatchWorkItem?
    /// Whether a background read of new images is waiting for copying to pause (the self-test).
    var ocrScheduled: Bool { ocrIdle != nil }

    /// clipboardOcr "idle": reads the text in new images once copying has paused for a moment (so a copy
    /// and its paste never wait behind it); "off": never in the background (Copy OCR Text still reads one).
    func recognizeWhenIdle(after delay: Double = 2) {
        ocrIdle?.cancel()
        guard Settings.shared.data.clipboardOcr != .off else { ocrIdle = nil; return }
        let work = DispatchWorkItem { [weak self] in self?.ocrIdle = nil; self?.recognizeTextInPendingImages() }
        ocrIdle = work
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: work)
    }

    func start() {
        guard timer == nil, Settings.shared.policy.clipboardHistoryEnabled != false else { return }
        recognizeWhenIdle(after: 5)
        lastChangeCount = NSPasteboard.general.changeCount
        // NSPasteboard has no change notification; polling changeCount is cheap.
        timer = Timer.scheduledTimer(withTimeInterval: 0.4, repeats: true) { [weak self] _ in self?.poll() }
        timer?.tolerance = 0.2
        prune()
    }

    func stop() {
        timer?.invalidate()
        timer = nil
    }

    /// Ignore pasteboard changes until this time (our own ⌘C round-trips for selected text).
    var ignoreUntil = Date.distantPast

    private var lastPrune = Date()

    /// Apps never recorded: the user's list plus the ones a managed profile adds (ClipboardIgnoredApps).
    static func isIgnored(_ bundle: String) -> Bool {
        Settings.shared.data.clipboardIgnoredApps.contains(bundle) || Settings.shared.policy.ignoresClipboard(from: bundle)
    }

    /// Days unpinned items are kept: the user's choice, capped by a managed profile (ClipboardMaxDays);
    /// nil with "keep forever" and no cap.
    static var retentionDays: Int? {
        Settings.shared.policy.clipboardRetention(Settings.shared.data.clipboardRetentionDays, forever: Settings.shared.data.clipboardKeepForever)
    }

    private func poll() {
        // The app runs for weeks: drop expired items hourly, not only at launch.
        if Date().timeIntervalSince(lastPrune) > 3600 { prune() }
        let pb = NSPasteboard.general
        guard pb.changeCount != lastChangeCount else { return }
        lastChangeCount = pb.changeCount
        guard Date() >= ignoreUntil else { return }
        guard pb.changeCount != ownWriteChangeCount else { return }
        let types = Set((pb.types ?? []).map(\.rawValue))
        guard types.isDisjoint(with: Self.skippedTypes) else { return }
        let app = NSWorkspace.shared.frontmostApplication
        let bundle = app?.bundleIdentifier ?? ""
        guard !Self.isIgnored(bundle) else { return }
        let appName = app?.localizedName ?? ""

        if let urls = pb.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL], !urls.isEmpty {
            insert(kind: .file, text: urls.map(\.path).joined(separator: "\n"), image: nil, appName: appName, appBundle: bundle)
        } else if let image = NSImage(pasteboard: pb), types.contains("public.png") || types.contains("public.tiff") {
            guard let tiff = image.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
                  let png = rep.representation(using: .png, properties: [:]), png.count <= maxImageBytes else { return }
            insert(kind: .image, text: "Image \(rep.pixelsWide)×\(rep.pixelsHigh)", image: png, appName: appName, appBundle: bundle,
                   width: rep.pixelsWide, height: rep.pixelsHigh)
            recognizeWhenIdle()
        } else if let string = pb.string(forType: .string), !string.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            // Read only past the concealed / transient / ignored-app checks above, like the text.
            insert(kind: Self.classify(string), text: string, image: nil, appName: appName, appBundle: bundle, rich: RichClip.read(pb))
        }
    }

    private static let emailPattern = try! NSRegularExpression(pattern: #"^(?:mailto:)?[^\s@<>,;:"]+@[^\s@<>,;:"]+\.[A-Za-z][A-Za-z0-9-]+$"#)

    /// One e-mail address and nothing else (the Email filter): Windows' rule, with its test cases.
    static func isEmail(_ text: String) -> Bool {
        guard text.utf16.count <= 400, text.contains("@") else { return false }
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let n = t.utf16.count
        guard (6...320).contains(n) else { return false }
        return emailPattern.firstMatch(in: t, range: NSRange(location: 0, length: n)) != nil
    }

    static func classify(_ s: String) -> ClipItem.Kind {
        let t = s.trimmingCharacters(in: .whitespacesAndNewlines)
        if t.range(of: #"^#(?:[0-9a-fA-F]{3}){1,2}$"#, options: .regularExpression) != nil { return .color }
        if !t.contains(where: \.isWhitespace), let url = URL(string: t), let scheme = url.scheme, ["http", "https"].contains(scheme), url.host != nil { return .link }
        return .text
    }

    // MARK: Store

    /// Records a copy (poll; the self-test calls it with a made-up one). `rich`: the formats it came with.
    func insert(kind: ClipItem.Kind, text: String, image: Data?, appName: String, appBundle: String, width: Int = 0, height: Int = 0, rich: RichClip? = nil) {
        let h = hash(kind: kind, text: text, image: image)
        // Copying something again moves it to the top instead of duplicating it. The same text copied
        // again with formatting takes the new formats; a plain copy of it keeps what's there.
        let sql = """
            INSERT INTO items(kind, text, image, sealed, sealed_image, app_name, app_bundle, created, hash, width, height, sealed_preview, sealed_rich, rich)
            VALUES(?, '', NULL, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            ON CONFLICT(hash) DO UPDATE SET created = excluded.created, app_name = excluded.app_name, app_bundle = excluded.app_bundle,
              sealed_rich = COALESCE(excluded.sealed_rich, sealed_rich), rich = CASE WHEN excluded.rich != 0 THEN excluded.rich ELSE rich END
            """
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return }
        defer { sqlite3_finalize(stmt) }
        bind(stmt, 1, kind.rawValue)
        bindBlob(stmt, 2, seal(Data(text.utf8)))
        bindBlob(stmt, 3, image.flatMap(seal))
        bind(stmt, 4, appName)
        bind(stmt, 5, appBundle)
        sqlite3_bind_double(stmt, 6, Date().timeIntervalSince1970)
        bind(stmt, 7, h)
        sqlite3_bind_int64(stmt, 8, Int64(width))
        sqlite3_bind_int64(stmt, 9, Int64(height))
        bindBlob(stmt, 10, text.count > Self.previewLimit ? seal(Data(text.prefix(Self.previewLimit).utf8)) : nil)
        let sealedRich = kind == .image || kind == .file ? nil : rich.flatMap { $0.encode() }.flatMap(seal)
        bindBlob(stmt, 11, sealedRich)
        sqlite3_bind_int(stmt, 12, Int32(sealedRich == nil ? 0 : rich?.flags ?? 0))
        sqlite3_step(stmt)
        loadCache()
        onChange()
    }

    /// An item's rich data, decrypted on demand (pasting, copying back); nil when it has none.
    func rich(_ item: ClipItem) -> RichClip? {
        guard item.rich != 0 else { return nil }
        return sealedColumn(item.id, "sealed_rich").flatMap(open).flatMap(RichClip.decode)
    }

    /// Imports one item from another clipboard manager, keeping its date, source app and pin.
    /// Returns false for duplicates (same content already stored).
    @discardableResult
    func importItem(_ item: SQLiteRead.MaccyItem) -> Bool {
        var kind: ClipItem.Kind, text: String, width = 0, height = 0
        if let t = item.text, !t.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            kind = Self.classify(t); text = t
        } else if let png = item.png, let rep = NSBitmapImageRep(data: png) {
            kind = .image; text = "Image \(rep.pixelsWide)×\(rep.pixelsHigh)"; width = rep.pixelsWide; height = rep.pixelsHigh
        } else { return false }
        let image = kind == .image ? item.png : nil
        let appName = NSWorkspace.shared.urlForApplication(withBundleIdentifier: item.app).map { FileManager.default.displayName(atPath: $0.path).replacingOccurrences(of: ".app", with: "") } ?? ""
        let sql = """
            INSERT OR IGNORE INTO items(kind, text, image, sealed, sealed_image, app_name, app_bundle, created, hash, width, height, sealed_preview, pinned)
            VALUES(?, '', NULL, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return false }
        defer { sqlite3_finalize(stmt) }
        bind(stmt, 1, kind.rawValue)
        bindBlob(stmt, 2, seal(Data(text.utf8)))
        bindBlob(stmt, 3, image.flatMap(seal))
        bind(stmt, 4, appName)
        bind(stmt, 5, item.app)
        sqlite3_bind_double(stmt, 6, item.date.timeIntervalSince1970)
        bind(stmt, 7, hash(kind: kind, text: text, image: image))
        sqlite3_bind_int64(stmt, 8, Int64(width))
        sqlite3_bind_int64(stmt, 9, Int64(height))
        bindBlob(stmt, 10, text.count > Self.previewLimit ? seal(Data(text.prefix(Self.previewLimit).utf8)) : nil)
        sqlite3_bind_int(stmt, 11, item.pinned ? 1 : 0)
        guard sqlite3_step(stmt) == SQLITE_DONE, sqlite3_changes(db) > 0 else { return false }
        importsPending = true
        DispatchQueue.main.async { [weak self] in
            guard let self, self.importsPending else { return }
            self.importsPending = false
            self.loadCache()
            self.onChange()
        }
        return true
    }

    private var importsPending = false

    /// Newest first, pinned on top. `query` matches text case-insensitively.
    func items(query: String = "", kind: ClipItem.Kind? = nil, limit: Int = 300) -> [ClipItem] {
        var out = cache.lazy.filter { kind == nil || (kind == .email ? $0.isEmail : $0.kind == kind) }
        if !query.isEmpty { out = out.filter { $0.text.localizedCaseInsensitiveContains(query) || $0.title.localizedCaseInsensitiveContains(query) || $0.ocr.localizedCaseInsensitiveContains(query) || $0.appName.localizedCaseInsensitiveContains(query) } }
        return Array(out.prefix(limit))
    }

    /// Decrypts one item's full text or image on demand (the cache holds only previews).
    func fullText(_ id: Int64) -> String? { sealedColumn(id, "sealed").flatMap(open).flatMap { String(data: $0, encoding: .utf8) } }
    func image(_ id: Int64) -> Data? { sealedColumn(id, "sealed_image").flatMap(open) }

    private func sealedColumn(_ id: Int64, _ column: String) -> Data? {
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT \(column) FROM items WHERE id = ?", -1, &stmt, nil) == SQLITE_OK else { return nil }
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_int64(stmt, 1, id)
        return sqlite3_step(stmt) == SQLITE_ROW ? columnBlob(stmt, 0) : nil
    }

    /// Names an item (empty clears the name). Stored sealed, like its content.
    func rename(_ id: Int64, _ title: String) {
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "UPDATE items SET sealed_title = ? WHERE id = ?", -1, &stmt, nil) == SQLITE_OK else { return }
        defer { sqlite3_finalize(stmt) }
        let t = title.trimmingCharacters(in: .whitespacesAndNewlines)
        bindBlob(stmt, 1, t.isEmpty ? nil : seal(Data(t.utf8)))
        sqlite3_bind_int64(stmt, 2, id)
        sqlite3_step(stmt)
        loadCache()
        onChange()
    }

    /// Reloads the in-memory list now (imports batch their reload; tests need it at once).
    func reloadNow() { loadCache() }

    /// Replaces a text item's content (Edit… in Clipboard History); an identical older item is replaced.
    func updateText(_ id: Int64, kind: ClipItem.Kind, _ text: String) {
        var stmt: OpaquePointer?
        // The formatting was the old text's: an edited item pastes as plain text.
        guard sqlite3_prepare_v2(db, "UPDATE OR REPLACE items SET sealed = ?, sealed_preview = ?, hash = ?, sealed_rich = NULL, rich = 0 WHERE id = ?", -1, &stmt, nil) == SQLITE_OK else { return }
        defer { sqlite3_finalize(stmt) }
        bindBlob(stmt, 1, seal(Data(text.utf8)))
        bindBlob(stmt, 2, text.count > Self.previewLimit ? seal(Data(text.prefix(Self.previewLimit).utf8)) : nil)
        bind(stmt, 3, hash(kind: kind, text: text, image: nil))
        sqlite3_bind_int64(stmt, 4, id)
        sqlite3_step(stmt)
        loadCache()
        onChange()
    }

    func setPinned(_ id: Int64, _ pinned: Bool) { exec("UPDATE items SET pinned = \(pinned ? 1 : 0) WHERE id = \(id)"); loadCache(); onChange() }
    func delete(_ id: Int64) { exec("DELETE FROM items WHERE id = \(id)"); loadCache(); onChange() }
    func clearUnpinned() { exec("DELETE FROM items WHERE pinned = 0"); loadCache(); onChange() }

    func prune() {
        lastPrune = Date()
        if let cutoff = Self.pruneCutoff() { exec("DELETE FROM items WHERE pinned = 0 AND created < \(cutoff)") }
        exec("DELETE FROM items WHERE pinned = 0 AND id NOT IN (SELECT id FROM items ORDER BY pinned DESC, created DESC LIMIT \(maxItems))")
        loadCache()
    }

    /// Unpinned items created before this (seconds since 1970) are deleted; nil: none for their age (keep forever).
    static func pruneCutoff(now: Date = Date(), days: Int? = retentionDays) -> Double? { days.map { now.timeIntervalSince1970 - Double(max(1, $0)) * 86400 } }

    /// Moves an item's date (the self-test ages one to check pruning).
    func setCreated(_ id: Int64, _ date: Date) { exec("UPDATE items SET created = \(date.timeIntervalSince1970) WHERE id = \(id)"); loadCache() }

    // MARK: Copy / paste

    /// Puts an item back on the pasteboard without recording it again: with the HTML and RTF it was
    /// copied with (read from the store now), unless `plainText`. `pasteboard`: the self-test's own.
    func copy(_ item: ClipItem, plainText: Bool = false, to pasteboard: NSPasteboard? = nil) {
        let pb = pasteboard ?? NSPasteboard.general
        pb.clearContents()
        switch item.kind {
        case .image where !plainText:
            if let data = image(item.id) { pb.setData(data, forType: .png) }
        case .file where !plainText:
            pb.writeObjects(item.text.split(separator: "\n").map { NSURL(fileURLWithPath: String($0)) })
        default:
            pb.setString(item.truncated ? (fullText(item.id) ?? item.text) : item.text, forType: .string)
            if !plainText, item.kind != .image, item.kind != .file { rich(item)?.add(to: pb) }
        }
        guard pasteboard == nil else { return }
        ownWriteChangeCount = pb.changeCount
        lastChangeCount = pb.changeCount
    }

    /// Sends ⌘V to the frontmost app. Posting events needs the Accessibility permission.
    static func pasteIntoFrontApp() -> Bool {
        guard CGPreflightPostEventAccess() else {
            CGRequestPostEventAccess()
            return false
        }
        let source = CGEventSource(stateID: .combinedSessionState)
        let v = CGKeyCode(9) // kVK_ANSI_V
        for down in [true, false] {
            let e = CGEvent(keyboardEventSource: source, virtualKey: v, keyDown: down)
            e?.flags = .maskCommand
            e?.post(tap: .cghidEventTap)
        }
        return true
    }

    // MARK: SQLite helpers

    private let SQLITE_TRANSIENT = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

    private func bind(_ stmt: OpaquePointer?, _ index: Int32, _ value: String) {
        sqlite3_bind_text(stmt, index, value, -1, SQLITE_TRANSIENT)
    }

    private func bindBlob(_ stmt: OpaquePointer?, _ index: Int32, _ data: Data?) {
        guard let data else { sqlite3_bind_null(stmt, index); return }
        _ = data.withUnsafeBytes { sqlite3_bind_blob(stmt, index, $0.baseAddress, Int32(data.count), SQLITE_TRANSIENT) }
    }

    private func columnBlob(_ stmt: OpaquePointer?, _ index: Int32) -> Data? {
        guard sqlite3_column_type(stmt, index) != SQLITE_NULL, let ptr = sqlite3_column_blob(stmt, index) else { return nil }
        return Data(bytes: ptr, count: Int(sqlite3_column_bytes(stmt, index)))
    }

    private func exec(_ sql: String) {
        sqlite3_exec(db, sql, nil, nil, nil)
    }
}

/// Secrets (clipboard key, AI API key) in one owner-only file, excluded from backups.
///
/// Not the Keychain: for apps signed without an Apple Team ID (our local "KobeTools Dev" identity),
/// macOS ties Keychain access to the exact binary, so every rebuild asked again and blocked the app
/// until someone clicked. The file is readable by processes running as this user (the Keychain would
/// have asked first); backups get the encrypted clipboard database but never the key.
enum SecretStore {
    private static var file: URL { Settings.directory.appendingPathComponent("secrets.json") }
    private static var cache: [String: String]?
    /// Remote MCP connections read their headers and OAuth tokens off the main thread.
    private static let lock = NSRecursiveLock()

    private static func load() -> [String: String] {
        lock.lock(); defer { lock.unlock() }
        if let cache { return cache }
        let values = (try? JSONDecoder().decode([String: String].self, from: Data(contentsOf: file))) ?? [:]
        cache = values
        return values
    }

    static func get(_ name: String) -> String? { load()[name] }

    static func set(_ name: String, _ value: String?) {
        lock.lock(); defer { lock.unlock() }
        var values = load()
        values[name] = (value?.isEmpty ?? true) ? nil : value
        cache = values
        try? FileManager.default.createDirectory(at: Settings.directory, withIntermediateDirectories: true)
        guard let data = try? JSONEncoder().encode(values) else { return }
        // Create owner-only before writing anything into it.
        if !FileManager.default.fileExists(atPath: file.path) {
            FileManager.default.createFile(atPath: file.path, contents: nil, attributes: [.posixPermissions: 0o600])
        }
        try? data.write(to: file, options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
        var url = file
        var values2 = URLResourceValues()
        values2.isExcludedFromBackup = true
        try? url.setResourceValues(values2)
    }

    static func clipboardKey() -> SymmetricKey {
        if let b64 = get("clipboard-key"), let data = Data(base64Encoded: b64), data.count == 32 { return SymmetricKey(data: data) }
        // One-time migration from the Keychain (earlier builds). Never in test runs.
        if !Settings.isTestRun, let legacy = Keychain.legacyData("clipboard-key"), legacy.count == 32 {
            set("clipboard-key", legacy.base64EncodedString())
            return SymmetricKey(data: legacy)
        }
        let key = SymmetricKey(size: .bits256)
        set("clipboard-key", key.withUnsafeBytes { Data($0) }.base64EncodedString())
        return key
    }
}

/// Read-only access to secrets written by earlier builds, for migration.
enum Keychain {
    private static let service = "dev.kobetools.betterpalette"

    static func legacyData(_ account: String) -> Data? {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                kSecAttrAccount as String: account, kSecReturnData as String: true]
        var item: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &item) == errSecSuccess else { return nil }
        return item as? Data
    }
}

/// "Edit…" for a clipboard item: a small window with the full text; Save writes it back (encrypted).
final class ClipEditor: NSObject, NSWindowDelegate {
    static let shared = ClipEditor()
    private var window: NSWindow?
    private var item: ClipItem?
    private let textView = NSTextView()

    func edit(_ c: ClipItem, onSave: @escaping () -> Void) {
        item = c
        self.onSave = onSave
        let w = window ?? makeWindow()
        textView.string = ClipboardHistory.shared.fullText(c.id) ?? c.text
        w.title = "Edit Clipboard Item"
        NSApp.activate(ignoringOtherApps: true)
        w.center()
        w.makeKeyAndOrderFront(nil)
        w.makeFirstResponder(textView)
    }

    private var onSave: () -> Void = {}

    private func makeWindow() -> NSWindow {
        let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 560, height: 360), styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
        w.isReleasedWhenClosed = false
        w.delegate = self
        let scroll = NSScrollView(frame: NSRect(x: 16, y: 56, width: 528, height: 288))
        scroll.autoresizingMask = [.width, .height]
        scroll.hasVerticalScroller = true
        scroll.borderType = .bezelBorder
        textView.frame = scroll.bounds
        textView.autoresizingMask = [.width]
        textView.font = .monospacedSystemFont(ofSize: 13, weight: .regular)
        textView.isRichText = false
        textView.allowsUndo = true
        scroll.documentView = textView
        let save = NSButton(title: "Save", target: self, action: #selector(saveTapped))
        save.keyEquivalent = "\r"
        save.keyEquivalentModifierMask = .command
        save.bezelStyle = .rounded
        save.frame = NSRect(x: 452, y: 14, width: 92, height: 30)
        save.autoresizingMask = [.minXMargin]
        let cancel = NSButton(title: "Cancel", target: self, action: #selector(cancelTapped))
        cancel.keyEquivalent = "\u{1b}"
        cancel.bezelStyle = .rounded
        cancel.frame = NSRect(x: 352, y: 14, width: 92, height: 30)
        cancel.autoresizingMask = [.minXMargin]
        let hint = NSTextField(labelWithString: "⌘↵ saves · Esc cancels")
        hint.textColor = .secondaryLabelColor
        hint.font = .systemFont(ofSize: 11)
        hint.frame = NSRect(x: 16, y: 20, width: 300, height: 16)
        for v in [scroll, save, cancel, hint] { w.contentView?.addSubview(v) }
        window = w
        return w
    }

    @objc private func saveTapped() {
        if let c = item {
            ClipboardHistory.shared.updateText(c.id, kind: c.kind, textView.string)
            HUD.show("Saved")
            onSave()
        }
        window?.orderOut(nil)
    }

    @objc private func cancelTapped() { window?.orderOut(nil) }
}
