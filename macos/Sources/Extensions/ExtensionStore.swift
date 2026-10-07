// The extension Store (Settings → Extensions → Browse Store): Raycast's public store listing to find
// extensions, then the same build-from-source pipeline as scripts/install-extension.sh to install them.
//
// What comes from where:
//   listing   backend.raycast.com/api/v1/store_listings[/search?q=], /extensions/<author>/<name>
//             (the endpoints Vicinae's store uses: .examples/vicinae/src/server/src/services/raycast/raycast-store.cpp:18-97)
//   source    the extension's folder in github.com/raycast/extensions at the commit the listing names:
//             one tree call (api.github.com …/git/trees/<commit>:<path>?recursive=1), then each file from
//             raw.githubusercontent.com, checked against its git blob hash from that tree.
//   never     Raycast's prebuilt download_url bundles: code is always built here, from source.
//
// Before anything is built, extension-scan.py runs on the downloaded source and Settings shows what it
// found (network, files, programs…) for the user to agree to. Then install-extension.sh (bundled in
// Resources/installer) does the rest: pinned Node + esbuild, `npm ci --ignore-scripts` from the
// extension's lockfile in a scrubbed environment, the swift:/rust: import rewrite, the lock file the
// per-extension sandbox reads. Everything runs off the main thread.
//
// Network only when the user opens the Store, searches, installs or checks for updates; never in test
// runs unless BP_STORE_MOCK points at a loopback fixture server (scripts/fixtures/store_mock.py).

import AppKit
import CryptoKit
import SwiftUI

/// One extension in Raycast's store.
struct StoreExtension: Identifiable, Hashable {
    struct Command: Hashable { let name, title, description, mode: String }
    let name: String
    let title: String
    let description: String
    let author: String
    let authorHandle: String
    let downloads: Int
    let commit: String
    let path: String // "extensions/svgl" in raycast/extensions
    let storeURL: URL?
    let sourceURL: URL?
    let iconURL: URL?
    let updated: Date
    let commands: [Command]
    let killListed: Bool
    var id: String { name }

    init?(_ json: [String: Any]) {
        guard let name = json["name"] as? String, name.range(of: "^[A-Za-z0-9._-]+$", options: .regularExpression) != nil,
              let commit = json["commit_sha"] as? String, commit.range(of: "^[0-9a-f]{40}$", options: .regularExpression) != nil else { return nil }
        // macOS builds only (an empty list means every platform).
        if let platforms = json["platforms"] as? [String], !platforms.isEmpty, !platforms.contains(where: { $0.lowercased() == "macos" }) { return nil }
        let author = json["author"] as? [String: Any] ?? [:]
        let icons = json["icons"] as? [String: Any] ?? [:]
        let path = (json["relative_path"] as? String ?? "extensions/\(name)").trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        guard !path.split(separator: "/").contains(".."), !path.hasPrefix(".") else { return nil }
        self.name = name
        self.commit = commit
        self.path = path
        title = json["title"] as? String ?? name
        description = json["description"] as? String ?? ""
        self.author = author["name"] as? String ?? ""
        authorHandle = author["handle"] as? String ?? author["username"] as? String ?? ""
        downloads = json["download_count"] as? Int ?? 0
        storeURL = (json["store_url"] as? String).flatMap(URL.init(string:))
        sourceURL = (json["source_url"] as? String).flatMap(URL.init(string:))
        iconURL = ((icons["light"] as? String) ?? (icons["dark"] as? String)).flatMap(URL.init(string:))
        updated = Date(timeIntervalSince1970: json["updated_at"] as? Double ?? 0)
        commands = (json["commands"] as? [[String: Any]] ?? []).map {
            Command(name: $0["name"] as? String ?? "", title: $0["title"] as? String ?? "", description: $0["description"] as? String ?? "", mode: $0["mode"] as? String ?? "view")
        }
        killListed = !(json["kill_listed_at"] is NSNull || json["kill_listed_at"] == nil)
    }
}

/// What extension-scan.py found in the source, shown before installing.
struct StoreScan {
    struct Capability: Hashable { let key, description: String; let files: [String] }
    let capabilities: [Capability]
    let warnings: [String]
    let dependencies: [String]

    init?(_ json: [String: Any]) {
        guard let caps = json["capabilities"] as? [[String: Any]] else { return nil }
        capabilities = caps.map { Capability(key: $0["key"] as? String ?? "", description: $0["description"] as? String ?? "", files: $0["files"] as? [String] ?? []) }
        warnings = json["warnings"] as? [String] ?? []
        dependencies = json["dependencies"] as? [String] ?? []
    }
}

/// Source downloaded and scanned, waiting for the user's yes.
struct StoreDownload {
    let listing: StoreExtension
    let work: URL // temp folder; the source is at work/src/<name>
    let tree: String
    let files: Int
    let bytes: Int
    let scan: StoreScan
}

enum StoreError: LocalizedError {
    case offline, http(Int, String), bad(String), hash(String), install(String)
    var errorDescription: String? {
        switch self {
        case .offline: "The Store is off in test runs."
        case .http(let code, let url): code == 403 || code == 429 ? "GitHub's rate limit was hit (60 requests an hour without an account). Try again later." : "HTTP \(code) from \(url)"
        case .bad(let why): why
        case .hash(let file): "\(file) doesn't match the hash in the extension's source tree. Nothing was installed."
        case .install(let log): log
        }
    }
}

enum ExtensionStore {
    struct Endpoints { let api, github, raw: URL }

    /// Raycast's store and GitHub; a loopback fixture server under BP_STORE_MOCK; nothing in test runs.
    static let endpoints: Endpoints? = {
        if let mock = ProcessInfo.processInfo.environment["BP_STORE_MOCK"].flatMap(URL.init(string:)), ["127.0.0.1", "localhost"].contains(mock.host ?? "") {
            return Endpoints(api: mock.appendingPathComponent("api/v1"), github: mock.appendingPathComponent("github"), raw: mock.appendingPathComponent("raw"))
        }
        if Settings.isTestRun { return nil }
        return Endpoints(api: URL(string: "https://backend.raycast.com/api/v1")!, github: URL(string: "https://api.github.com/repos/raycast/extensions")!,
                         raw: URL(string: "https://raw.githubusercontent.com/raycast/extensions")!)
    }()

    /// Called on the main thread after an install, update or uninstall (AppDelegate rebuilds the index).
    static var onInstalledChange: (() -> Void)?
    /// Uninstall moves the folder here: the Trash (the store test swaps in a temp folder).
    static var trash: (URL) throws -> Void = { try FileManager.default.trashItem(at: $0, resultingItemURL: nil) }

    /// Posted on the main thread when the set of installed extensions changes.
    static let changed = Notification.Name("BetterPaletteExtensionsChanged")
    /// Downloads and installs, one at a time.
    static let queue = DispatchQueue(label: "betterpalette.store", qos: .userInitiated)
    /// Listings and update checks, never stuck behind an install.
    static let listQueue = DispatchQueue(label: "betterpalette.store.list", qos: .userInitiated, attributes: .concurrent)

    /// No cookies, no disk cache, nothing sent but the request.
    private static let session: URLSession = {
        let c = URLSessionConfiguration.ephemeral
        c.timeoutIntervalForRequest = 20
        c.httpAdditionalHeaders = ["User-Agent": "BetterPalette", "Accept": "application/json"]
        return URLSession(configuration: c)
    }()

    /// Blocking GET for the store queue (never call on the main thread).
    static func get(_ url: URL) throws -> Data {
        dispatchPrecondition(condition: .notOnQueue(.main))
        let done = DispatchSemaphore(value: 0)
        var result: Result<Data, Error> = .failure(StoreError.bad("No response from \(url.host ?? "")"))
        session.dataTask(with: url) { data, response, error in
            if let error { result = .failure(error) }
            else if let http = response as? HTTPURLResponse, !(200..<300).contains(http.statusCode) { result = .failure(StoreError.http(http.statusCode, url.host ?? "")) }
            else { result = .success(data ?? Data()) }
            done.signal()
        }.resume()
        done.wait()
        return try result.get()
    }

    private static func json(_ url: URL) throws -> Any {
        guard let object = try? JSONSerialization.jsonObject(with: try get(url)) else { throw StoreError.bad("Unexpected reply from \(url.host ?? "")") }
        return object
    }

    private static func url(_ base: URL, _ path: String, _ query: [String: String] = [:]) -> URL {
        var c = URLComponents(url: base.appendingPathComponent(path), resolvingAgainstBaseURL: false)!
        if !query.isEmpty { c.queryItems = query.sorted { $0.key < $1.key }.map { URLQueryItem(name: $0.key, value: $0.value) } }
        return c.url!
    }

    // MARK: Listing

    /// The store's first pages (Raycast orders them by popularity), or a search.
    static func list(_ query: String, page: Int = 1) throws -> [StoreExtension] {
        guard let e = endpoints else { throw StoreError.offline }
        let q = query.trimmingCharacters(in: .whitespaces)
        let u = q.isEmpty ? url(e.api, "store_listings", ["page": "\(page)", "per_page": "50"]) : url(e.api, "store_listings/search", ["q": q])
        let data = (try json(u) as? [String: Any])?["data"] as? [[String: Any]] ?? []
        return data.compactMap(StoreExtension.init)
    }

    /// One extension by its author's handle and name (package.json's author and name).
    static func listing(author: String, name: String) throws -> StoreExtension? {
        guard let e = endpoints else { throw StoreError.offline }
        guard [author, name].allSatisfy({ $0.range(of: "^[A-Za-z0-9._-]+$", options: .regularExpression) != nil }) else { return nil }
        do {
            if let found = (try json(url(e.api, "extensions/\(author)/\(name)")) as? [String: Any]).flatMap(StoreExtension.init) { return found }
        } catch StoreError.http(404, _) {}
        return try list(name).first { $0.name == name }
    }

    // MARK: Source

    /// git's object id for a file: sha1("blob <size>\0" + bytes).
    static func blobID(_ data: Data) -> String {
        var h = Insecure.SHA1()
        h.update(data: Data("blob \(data.count)\0".utf8))
        h.update(data: data)
        return h.finalize().map { String(format: "%02x", $0) }.joined()
    }

    /// Store screenshots and repo plumbing aren't needed to build (install-extension.sh skips them too).
    private static let skipped = ["metadata/", "media/", "node_modules/", ".github/"]

    /// Downloads the extension's folder at the listed commit into a temp folder, checks every file
    /// against its blob id, then scans it. `progress` is called on the store queue.
    static func download(_ ext: StoreExtension, progress: @escaping (String) -> Void) throws -> StoreDownload {
        guard let e = endpoints else { throw StoreError.offline }
        // A managed profile can turn extensions off or allow only some (Managed.swift): refuse before downloading.
        if let why = ManagedPolicy.shared.extensionBlockReason(ext.name) { throw StoreError.bad(why) }
        progress("Reading the source tree…")
        let treeURL = url(e.github, "git/trees/\(ext.commit):\(ext.path)", ["recursive": "1"])
        guard let tree = try json(treeURL) as? [String: Any], let treeID = tree["sha"] as? String, let entries = tree["tree"] as? [[String: Any]] else {
            throw StoreError.bad("No source for \(ext.title) at \(ext.commit.prefix(7))")
        }
        if tree["truncated"] as? Bool == true { throw StoreError.bad("\(ext.title)'s source tree is too large to list") }
        var files: [(path: String, blob: String)] = []
        var total = 0
        for entry in entries where entry["type"] as? String == "blob" {
            guard let path = entry["path"] as? String, let blob = entry["sha"] as? String else { continue }
            // Regular files only (no symlinks), plain relative paths only.
            guard entry["mode"] as? String != "120000" else { continue }
            let parts = path.split(separator: "/", omittingEmptySubsequences: false)
            guard !path.hasPrefix("/"), !path.contains("\\"), !parts.contains(where: { $0.isEmpty || $0 == "." || $0 == ".." }) else { throw StoreError.bad("Unsafe path in the source tree: \(path)") }
            if skipped.contains(where: path.hasPrefix) { continue }
            total += entry["size"] as? Int ?? 0
            files.append((path, blob))
        }
        guard files.contains(where: { $0.path == "package.json" }) else { throw StoreError.bad("\(ext.title) has no package.json at \(ext.path)") }
        guard files.count <= 4000, total <= 100_000_000 else { throw StoreError.bad("\(ext.title)'s source is too large (\(files.count) files, \(total / 1_000_000) MB)") }

        let work = FileManager.default.temporaryDirectory.appendingPathComponent("bp-store-\(ext.name)-\(UUID().uuidString.prefix(8))")
        let root = work.appendingPathComponent("src").appendingPathComponent(ext.name)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        // A few files at a time: raw.githubusercontent.com is a CDN, but be polite.
        let lock = NSLock()
        var failure: Error?
        var done = 0
        let group = DispatchGroup()
        let slots = DispatchSemaphore(value: 6)
        for f in files {
            slots.wait()
            if lock.withLock({ failure != nil }) { slots.signal(); break }
            group.enter()
            DispatchQueue.global(qos: .userInitiated).async {
                defer { slots.signal(); group.leave() }
                do {
                    let encoded = f.path.split(separator: "/").map { $0.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? String($0) }.joined(separator: "/")
                    let data = try get(URL(string: e.raw.absoluteString + "/\(ext.commit)/\(ext.path)/\(encoded)")!)
                    guard blobID(data) == f.blob else { throw StoreError.hash(f.path) }
                    let dest = root.appendingPathComponent(f.path)
                    try FileManager.default.createDirectory(at: dest.deletingLastPathComponent(), withIntermediateDirectories: true)
                    try data.write(to: dest)
                    let n = lock.withLock { done += 1; return done }
                    if n % 10 == 0 || n == files.count { progress("Downloading source… \(n)/\(files.count) files") }
                } catch { lock.withLock { if failure == nil { failure = error } } }
            }
        }
        group.wait()
        if let failure { try? FileManager.default.removeItem(at: work); throw failure }
        progress("Scanning what it can do…")
        let scan = try self.scan(root)
        return StoreDownload(listing: ext, work: work, tree: treeID, files: files.count, bytes: total, scan: scan)
    }

    /// Resources/installer: install-extension.sh, extension-scan.py and the pinned esbuild lockfile.
    static var installer: URL { Bundle.main.resourceURL!.appendingPathComponent("installer/scripts") }

    private static func run(_ tool: String, _ args: [String], line: ((String) -> Void)? = nil) throws -> (status: Int32, output: String) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: tool)
        p.arguments = args
        var env = ["HOME": NSHomeDirectory(), "PATH": "/usr/bin:/bin:/usr/sbin:/sbin", "LANG": "en_US.UTF-8", "TMPDIR": NSTemporaryDirectory(),
                   "USER": NSUserName(), "BP_HOME": ExtensionRegistry.supportRoot.path]
        // The pinned toolchain's home (tests) and a test managed policy, passed through as is.
        for key in ["BP_TOOLCHAIN", "BP_MANAGED_JSON"] { if let v = ProcessInfo.processInfo.environment[key] { env[key] = v } }
        p.environment = env
        let pipe = Pipe()
        p.standardOutput = pipe
        p.standardError = pipe
        p.standardInput = FileHandle.nullDevice
        try p.run()
        var output = Data()
        var pending = Data()
        while true {
            let chunk = pipe.fileHandleForReading.availableData
            if chunk.isEmpty { break }
            output.append(chunk)
            pending.append(chunk)
            while let nl = pending.firstIndex(of: 10) {
                line?(String(decoding: pending[pending.startIndex..<nl], as: UTF8.self))
                pending = Data(pending[(nl + 1)...])
            }
        }
        p.waitUntilExit()
        return (p.terminationStatus, String(decoding: output, as: UTF8.self))
    }

    /// extension-scan.py --json on the downloaded source.
    static func scan(_ dir: URL) throws -> StoreScan {
        let (status, out) = try run("/usr/bin/python3", [installer.appendingPathComponent("extension-scan.py").path, dir.path, "--json"])
        guard status == 0, let start = out.firstIndex(of: "{"), let json = try? JSONSerialization.jsonObject(with: Data(out[start...].utf8)) as? [String: Any],
              let scan = StoreScan(json) else { throw StoreError.bad("The capability scan failed:\n" + out.suffix(600)) }
        return scan
    }

    /// Builds and installs downloaded source with install-extension.sh. `progress` gets a short status
    /// per step, on the store queue. The temp folder is removed afterwards.
    static func install(_ d: StoreDownload, progress: @escaping (String) -> Void) throws {
        defer { try? FileManager.default.removeItem(at: d.work) }
        if let why = ManagedPolicy.shared.extensionBlockReason(d.listing.name) { throw StoreError.bad(why) }
        let steps = ["==> toolchain": "Checking the pinned Node and esbuild…", "  downloading node": "Downloading Node (sha256-pinned)…",
                     "  installing esbuild": "Installing esbuild (pinned)…", "==> npm ci": "Installing dependencies (npm ci --ignore-scripts)…",
                     "==> build": "Building with esbuild…", "==> install": "Installing…", "==> capabilities": "Recording capabilities…"]
        var args = [installer.appendingPathComponent("install-extension.sh").path, d.listing.name, "--from", d.work.appendingPathComponent("src").path,
                    "--commit", d.listing.commit, "--tree", d.tree]
        if let store = d.listing.storeURL { args += ["--store", store.absoluteString] }
        let (status, out) = try run("/bin/bash", args) { line in
            if let step = steps.first(where: { line.hasPrefix($0.key) }) { progress(step.value) }
        }
        // install-extension.sh exits 3 when the managed policy blocks the name; its message says why.
        if status == 3 { throw StoreError.bad(out.split(separator: "\n").last.map(String.init) ?? "Blocked by your organization.") }
        guard status == 0 else {
            let tail = out.split(separator: "\n").suffix(12).joined(separator: "\n")
            throw StoreError.install("Install failed (exit \(status)):\n\(tail)")
        }
        DispatchQueue.main.sync {
            ExtensionRegistry.forgetIcons(d.listing.name)
            ExtensionRegistry.reload()
            onInstalledChange?()
            NotificationCenter.default.post(name: changed, object: nil)
        }
    }

    // MARK: Installed extensions

    /// Moves the extension's folder (bundles, assets, its storage and preferences) to the Trash, drops
    /// it from the lock file and forgets its aliases, hotkeys and switched-off commands. Main thread.
    static func uninstall(_ name: String) throws {
        guard name.range(of: "^[A-Za-z0-9._-]+$", options: .regularExpression) != nil else { return }
        let dir = ExtensionRegistry.installDirectory.appendingPathComponent(name)
        guard FileManager.default.fileExists(atPath: dir.appendingPathComponent("package.json").path) else { throw StoreError.bad("\(name) isn't installed") }
        try trash(dir)
        let data = ExtensionRegistry.dataDirectoryPath(for: name)
        if data.standardizedFileURL != dir.standardizedFileURL, FileManager.default.fileExists(atPath: data.path) { try? trash(data) }
        let lockFile = ExtensionRegistry.installDirectory.appendingPathComponent("extensions.lock.json")
        if let raw = try? Data(contentsOf: lockFile), var json = try? JSONSerialization.jsonObject(with: raw) as? [String: Any] {
            var exts = json["extensions"] as? [String: Any] ?? [:]
            exts[name] = nil
            json["extensions"] = exts
            if let out = try? JSONSerialization.data(withJSONObject: json, options: [.prettyPrinted, .sortedKeys]) { try? out.write(to: lockFile, options: .atomic) }
        }
        let prefix = "ext:\(name)/"
        var s = Settings.shared.data
        s.aliases = s.aliases.filter { !$0.key.hasPrefix(prefix) }
        s.commandHotkeys = s.commandHotkeys.filter { !$0.key.hasPrefix(prefix) }
        s.modifierHotkeys = s.modifierHotkeys.filter { !$0.key.hasPrefix(prefix) }
        s.disabledCommands.removeAll { $0.hasPrefix(prefix) }
        Settings.shared.data = s
        ExtensionRegistry.forgetIcons(name)
        ExtensionRegistry.reload()
        onInstalledChange?()
        NotificationCenter.default.post(name: changed, object: nil)
    }

    enum Update: Equatable {
        case upToDate, available(StoreExtension), notInStore
    }

    /// Is the store's version newer than what's installed? Same commit or same source tree: no.
    /// Installs without a recorded tree fall back to "published after it was installed".
    static func checkUpdate(_ ext: InstalledExtension, lock: [String: Any]?) throws -> Update {
        guard let listing = try listing(author: ext.author, name: ext.name) else { return .notInStore }
        let source = lock?["source"] as? [String: Any] ?? [:]
        if source["commit"] as? String == listing.commit { return .upToDate }
        if let tree = source["tree"] as? String, let e = endpoints,
           let remote = (try? json(url(e.github, "git/trees/\(listing.commit):\(listing.path)")) as? [String: Any])?["sha"] as? String {
            return remote == tree ? .upToDate : .available(listing)
        }
        let installed = (lock?["installed_at"] as? String).flatMap { ISO8601DateFormatter().date(from: $0) } ?? .distantPast
        return listing.updated > installed ? .available(listing) : .upToDate
    }

    // MARK: Icons

    private static var iconCache: [URL: NSImage] = [:]
    private static var iconWaiters: [URL: [(NSImage?) -> Void]] = [:]

    /// A store icon (files.raycast.com), decoded off the main thread; calls back on the main thread.
    static func icon(_ url: URL?, points: CGFloat = 32, _ done: @escaping (NSImage?) -> Void) {
        guard let url, endpoints != nil else { done(nil); return }
        if let hit = iconCache[url] { done(hit); return }
        if iconWaiters[url] != nil { iconWaiters[url]?.append(done); return }
        iconWaiters[url] = [done]
        DispatchQueue.global(qos: .userInitiated).async {
            let image = (try? get(url)).flatMap { NSImage(data: $0) }.map { Icons.thumbnail($0, points: points) }
            DispatchQueue.main.async {
                if let image { iconCache[url] = image }
                for w in iconWaiters.removeValue(forKey: url) ?? [] { w(image) }
            }
        }
    }

    static func cachedIcon(_ url: URL?) -> NSImage? { url.flatMap { iconCache[$0] } }
}

/// `--store-test <out.json>` (scripts/test.sh, with BP_STORE_MOCK at scripts/fixtures/store_mock.py and
/// an isolated BP_HOME): the listing loads and searches, tampered source is refused, the fixture
/// extension downloads, scans, installs through install-extension.sh (when the pinned toolchain is
/// there: BP_TOOLCHAIN), shows as up to date, then as updatable once the mock publishes v2, and
/// uninstalls into a test Trash. Never touches the network or the real extensions folder.
enum StoreTest {
    /// BP_STORE_SNAPSHOT=<file.png>: the Store sheet against the mock, dark, for the manual.
    @MainActor private static func snapshot(to path: String) {
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 900, height: 620), styleMask: [.titled, .fullSizeContentView], backing: .buffered, defer: false)
        window.appearance = NSAppearance(named: .darkAqua)
        window.contentView = NSHostingView(rootView: StoreView(query: "") {}.background(Color(nsColor: .windowBackgroundColor)))
        RunLoop.main.run(until: Date().addingTimeInterval(1.5))
        guard let content = window.contentView, let rep = content.bitmapImageRepForCachingDisplay(in: content.bounds) else { return }
        content.cacheDisplay(in: content.bounds, to: rep)
        try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
    }

    static func runIfRequested() {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: "--store-test"), args.indices.contains(i + 1) else { return }
        let out = args[i + 1]
        let trashed = Settings.directory.appendingPathComponent("test-trash")
        ExtensionStore.trash = { url in
            try FileManager.default.createDirectory(at: trashed, withIntermediateDirectories: true)
            try FileManager.default.moveItem(at: url, to: trashed.appendingPathComponent(url.lastPathComponent + "-" + UUID().uuidString.prefix(6)))
        }
        func describe(_ u: ExtensionStore.Update) -> String {
            switch u {
            case .upToDate: "up to date"
            case .available(let l): "update \(l.commit.prefix(7))"
            case .notInStore: "not in store"
            }
        }
        ExtensionStore.queue.async {
            var r: [String: Any] = ["endpoints": ExtensionStore.endpoints != nil]
            do {
                let front = try ExtensionStore.list("")
                r["listed"] = front.map(\.name)
                r["search"] = try ExtensionStore.list("hello").map(\.name)
                if let shot = ProcessInfo.processInfo.environment["BP_STORE_SNAPSHOT"] {
                    // A run-loop block, not GCD: the sheet's own main-queue work (results, icons) lands while it waits.
                    let done = DispatchSemaphore(value: 0)
                    RunLoop.main.perform { MainActor.assumeIsolated { snapshot(to: shot) }; done.signal() }
                    done.wait()
                }
                if let bad = front.first(where: { $0.name == "bp-store-tampered" }) {
                    do { _ = try ExtensionStore.download(bad) { _ in }; r["tampered"] = "accepted" } catch { r["tampered"] = error.localizedDescription }
                }
                guard let fixture = front.first(where: { $0.name == "bp-store-fixture" }) else { throw StoreError.bad("fixture not listed") }
                let d = try ExtensionStore.download(fixture) { _ in }
                let root = d.work.appendingPathComponent("src/\(fixture.name)")
                r["download"] = ["files": d.files, "caps": d.scan.capabilities.map(\.key), "deps": d.scan.dependencies,
                                 "symlink_written": FileManager.default.fileExists(atPath: root.appendingPathComponent("link").path),
                                 "metadata_written": FileManager.default.fileExists(atPath: root.appendingPathComponent("metadata").path)]
                let tools = ProcessInfo.processInfo.environment["BP_TOOLCHAIN"] ?? ExtensionRegistry.supportRoot.path
                if FileManager.default.isExecutableFile(atPath: tools + "/runtime/node-v22.23.1/node") {
                    var progress: [String] = []
                    try ExtensionStore.install(d) { progress.append($0) }
                    r["install_progress"] = progress
                    r["source_cleaned"] = !FileManager.default.fileExists(atPath: d.work.path)
                    let installed = DispatchQueue.main.sync { ExtensionRegistry.installed.first { $0.name == fixture.name } }
                    r["installed_commands"] = installed?.commands.map(\.name) ?? []
                    let entry = ExtensionRegistry.lock()[fixture.name]
                    let source = entry?["source"] as? [String: Any] ?? [:]
                    r["lock"] = ["caps": entry?["capabilities"] ?? [], "commit": source["commit"] ?? "", "store": source["store"] ?? ""]
                    if let installed {
                        r["update_same"] = describe(try ExtensionStore.checkUpdate(installed, lock: entry))
                        _ = try ExtensionStore.get(URL(string: ProcessInfo.processInfo.environment["BP_STORE_MOCK"]! + "/control/v2")!)
                        r["update_new"] = describe(try ExtensionStore.checkUpdate(installed, lock: entry))
                        DispatchQueue.main.sync { Settings.shared.data.aliases["ext:\(fixture.name)/index"] = "bpst" }
                        try DispatchQueue.main.sync { try ExtensionStore.uninstall(fixture.name) }
                        r["uninstalled"] = DispatchQueue.main.sync { !ExtensionRegistry.installed.contains { $0.name == fixture.name } && ExtensionRegistry.lock()[fixture.name] == nil }
                        r["alias_removed"] = DispatchQueue.main.sync { Settings.shared.data.aliases["ext:\(fixture.name)/index"] == nil }
                        r["in_test_trash"] = ((try? FileManager.default.contentsOfDirectory(atPath: trashed.path)) ?? []).contains { $0.hasPrefix(fixture.name) }
                    }
                } else {
                    try? FileManager.default.removeItem(at: d.work)
                    r["install"] = "skipped: no pinned toolchain"
                }
            } catch { r["error"] = error.localizedDescription }
            if let data = try? JSONSerialization.data(withJSONObject: r, options: [.prettyPrinted, .sortedKeys]) { FileManager.default.createFile(atPath: out, contents: data) }
            DispatchQueue.main.async { NSApp.terminate(nil) }
        }
    }
}
