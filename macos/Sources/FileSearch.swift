// File search through Spotlight (NSMetadataQuery): name or content matches in the folders from
// Settings → General → Files (fileSearchScopes; the home folder when none are set).
// Also path browsing: "~/Projects/be" lists that folder's entries starting with "be".
// Search Files' results arrive on the main queue; root search's files and recent files
// (RootFileSearch, below) are gathered on a background queue and only the answer reaches the main thread.

import Foundation

final class FileSearch {
    /// Never results: dependency folders, build output, repositories' insides, the Trash.
    private static let noise = ["/node_modules/", "/.git/", "/build/intermediates/", "/DerivedData/", "/target/release/", "/target/debug/", "/__pycache__/", "/.Trash/"]
    /// Results only with fileSearchHidden on: ~/Library (the Mac's AppData) and anything under a dot folder or named with a dot.
    private static let hiddenNoise = ["/Library/", "/."]
    private var query: NSMetadataQuery?
    private var observer: NSObjectProtocol?
    private(set) var results: [URL] = []
    var onResults: () -> Void = {}
    /// Search inside files (Spotlight's text index) instead of their names.
    var byContent = false

    static func isPath(_ text: String) -> Bool { text.hasPrefix("/") || text.hasPrefix("~/") || text == "~" }

    /// Not caches, library internals, dot folders (unless `hidden`), dependency folders or build output.
    static func useful(_ path: String, hidden: Bool) -> Bool {
        !noise.contains(where: path.contains) && (hidden || !hiddenNoise.contains(where: path.contains))
    }

    /// The words of a search, stripped of what Spotlight's query syntax would read as its own.
    static func words(_ text: String) -> [String] {
        text.split(separator: " ")
            .map { $0.replacingOccurrences(of: "\"", with: "").replacingOccurrences(of: "\\", with: "").replacingOccurrences(of: "*", with: "") }
            .filter { !$0.isEmpty }
            .prefix(6).map { $0 }
    }

    /// Every word in the file name (case and diacritic insensitive), or in the text. Built as a Spotlight
    /// query string: NSMetadataQuery throws on NSCompoundPredicate with LIKE.
    static func predicate(_ text: String, byContent: Bool) -> NSPredicate? {
        let clauses = words(text).map { byContent ? "kMDItemTextContent == \"\($0)*\"cdw" : "kMDItemFSName == \"*\($0)*\"cd" }
        guard !clauses.isEmpty else { return nil }
        return NSPredicate(fromMetadataQueryString: clauses.joined(separator: " && "))
    }

    /// The first `limit` useful paths of a gathered query. Many matches live under ~/Library: up to 3,000 are looked at.
    static func paths(of q: NSMetadataQuery, limit: Int, hidden: Bool) -> [String] {
        var out: [String] = []
        for i in 0..<min(q.resultCount, 3000) where out.count < limit {
            guard let item = q.result(at: i) as? NSMetadataItem, let path = item.value(forAttribute: NSMetadataItemPathKey) as? String else { continue }
            if useful(path, hidden: hidden) && !out.contains(path) { out.append(path) }
        }
        return out
    }

    /// The folder's entries matching the last path component's prefix, folders first (synchronous: one directory read).
    /// Hidden entries only with fileSearchHidden on, or when the typed part starts with a dot.
    static func browse(_ text: String) -> [URL] {
        let expanded = (text as NSString).expandingTildeInPath
        let endsWithSlash = text.hasSuffix("/") || text == "~"
        let dir = endsWithSlash ? expanded : (expanded as NSString).deletingLastPathComponent
        let partial = endsWithSlash ? "" : (expanded as NSString).lastPathComponent.lowercased()
        let url = URL(fileURLWithPath: dir.isEmpty ? "/" : dir, isDirectory: true)
        let hidden = Settings.shared.data.fileSearchHidden || partial.hasPrefix(".")
        let entries = (try? FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: [.isDirectoryKey], options: hidden ? [] : [.skipsHiddenFiles])) ?? []
        return entries.filter { partial.isEmpty || $0.lastPathComponent.lowercased().hasPrefix(partial) }
            .sorted { a, b in
                let (da, db) = (a.hasDirectoryPath, b.hasDirectoryPath)
                return da != db ? da : a.lastPathComponent.localizedStandardCompare(b.lastPathComponent) == .orderedAscending
            }
            .prefix(200).map { $0 }
    }

    /// Search Files: names or contents in the folders to search, newest first.
    func search(_ text: String) {
        stop()
        results = []
        let trimmed = text.trimmingCharacters(in: .whitespaces)
        guard trimmed.count >= 2, let predicate = Self.predicate(trimmed, byContent: byContent) else { onResults(); return }
        let s = Settings.shared.data
        let hidden = s.fileSearchHidden
        let q = NSMetadataQuery()
        q.predicate = predicate
        q.searchScopes = s.fileSearchScopes.isEmpty ? [NSMetadataQueryUserHomeScope] : s.fileScopes
        q.sortDescriptors = [NSSortDescriptor(key: NSMetadataItemFSContentChangeDateKey, ascending: false)]
        observer = NotificationCenter.default.addObserver(forName: .NSMetadataQueryDidFinishGathering, object: q, queue: .main) { [weak self] _ in
            guard let self else { return }
            q.disableUpdates()
            self.results = Self.paths(of: q, limit: 60, hidden: hidden).map { URL(fileURLWithPath: $0) }
            q.stop()
            self.onResults()
        }
        query = q
        q.start()
    }

    func stop() {
        query?.stop()
        if let observer { NotificationCenter.default.removeObserver(observer) }
        query = nil
        observer = nil
    }
}

/// Root search's files (ROADMAP 5.5) and the empty search's recent files, never on the main thread:
/// NSMetadataQuery runs on a serial operation queue of its own (it gathers and notifies there), the 60
/// paths kept are picked there too, and only they reach the main queue. A newer search stops the one
/// running. In test runs (--selftest, --perf-live, --snapshot) Spotlight is never asked: the folders set
/// in fileSearchScopes (the tests' fixture) are walked on the same queue, and there's nothing when none are set.
final class RootFileSearch {
    private let queue: OperationQueue = {
        let q = OperationQueue()
        q.maxConcurrentOperationCount = 1
        q.qualityOfService = .userInitiated
        q.name = "BetterPalette root files"
        return q
    }()
    private var generation = 0 // main thread
    // The queue's own (touched only in its operations).
    private var running: NSMetadataQuery?
    private var observer: NSObjectProtocol?
    private var recentQuery: NSMetadataQuery?
    private var recentObserver: NSObjectProtocol?
    /// Test runs walk the fixture folders instead of asking Spotlight.
    static var walksFolders = Settings.isTestRun

    /// Files whose names have every word; `done` gets up to 60 paths, newest first, on the main queue,
    /// unless a newer search started meanwhile. `scopes` empty: the home folder.
    func search(_ text: String, scopes: [URL], hidden: Bool, done: @escaping ([String]) -> Void) {
        generation += 1
        let g = generation
        let deliver = { (paths: [String]) in DispatchQueue.main.async { [weak self] in if self?.generation == g { done(paths) } } }
        if Self.walksFolders {
            queue.addOperation { deliver(Self.walk(scopes, words: FileSearch.words(text), hidden: hidden)) }
            return
        }
        guard let predicate = FileSearch.predicate(text, byContent: false) else { deliver([]); return }
        queue.addOperation { [weak self] in
            guard let self else { return }
            self.stopRunning()
            let q = NSMetadataQuery()
            q.operationQueue = self.queue
            q.predicate = predicate
            q.searchScopes = scopes.isEmpty ? [NSMetadataQueryUserHomeScope] : scopes
            q.sortDescriptors = [NSSortDescriptor(key: NSMetadataItemFSContentChangeDateKey, ascending: false)]
            self.observer = NotificationCenter.default.addObserver(forName: .NSMetadataQueryDidFinishGathering, object: q, queue: self.queue) { [weak self] _ in
                q.disableUpdates()
                let paths = FileSearch.paths(of: q, limit: 60, hidden: hidden)
                if self?.running === q { self?.stopRunning() }
                deliver(paths)
            }
            self.running = q
            if !q.start() { self.stopRunning(); deliver([]) }
        }
    }

    private func stopRunning() {
        running?.stop()
        if let observer { NotificationCenter.default.removeObserver(observer) }
        running = nil
        observer = nil
    }

    /// The files opened last (Spotlight's kMDItemLastUsedDate, the last 30 days), newest first: no folders,
    /// apps or what file search leaves out. `done` runs on the main queue.
    func recent(count: Int, hidden: Bool, done: @escaping ([String]) -> Void) {
        queue.addOperation { [weak self] in
            guard let self else { return }
            self.recentQuery?.stop()
            if let o = self.recentObserver { NotificationCenter.default.removeObserver(o) }
            let q = NSMetadataQuery()
            q.operationQueue = self.queue
            q.predicate = NSPredicate(fromMetadataQueryString: "kMDItemLastUsedDate >= $time.today(-30) && kMDItemContentType != \"public.folder\" && kMDItemContentType != \"com.apple.application-bundle\"")
            q.searchScopes = [NSMetadataQueryUserHomeScope]
            q.sortDescriptors = [NSSortDescriptor(key: "kMDItemLastUsedDate", ascending: false)]
            self.recentObserver = NotificationCenter.default.addObserver(forName: .NSMetadataQueryDidFinishGathering, object: q, queue: self.queue) { [weak self] _ in
                q.disableUpdates()
                let paths = FileSearch.paths(of: q, limit: 200, hidden: hidden).filter { !$0.hasSuffix(".app") && !$0.contains(".app/") }.prefix(count)
                q.stop()
                if let self, self.recentQuery === q {
                    if let o = self.recentObserver { NotificationCenter.default.removeObserver(o) }
                    self.recentQuery = nil
                    self.recentObserver = nil
                }
                DispatchQueue.main.async { done(Array(paths)) }
            }
            self.recentQuery = q
            if !q.start() { DispatchQueue.main.async { done([]) } }
        }
    }

    /// The tests' stand-in for Spotlight: the fixture folders' files whose names have every word, newest first.
    static func walk(_ scopes: [URL], words: [String], hidden: Bool) -> [String] {
        guard !words.isEmpty, !scopes.isEmpty else { return [] }
        var found: [(String, Date)] = []
        for scope in scopes {
            let e = FileManager.default.enumerator(at: scope, includingPropertiesForKeys: [.contentModificationDateKey], options: hidden ? [] : [.skipsHiddenFiles])
            while let url = e?.nextObject() as? URL, found.count < 2000 {
                let path = url.path
                guard FileSearch.useful(path, hidden: hidden), nameHasWords(path, words) else { continue }
                found.append((path, (try? url.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast))
            }
        }
        return found.sorted { $0.1 > $1.1 }.prefix(60).map(\.0)
    }

    /// Every word in the file's name, ignoring case and accents.
    static func nameHasWords(_ path: String, _ words: [String]) -> Bool {
        let name = (path as NSString).lastPathComponent
        return words.allSatisfy { name.range(of: $0, options: [.caseInsensitive, .diacriticInsensitive]) != nil }
    }
}
