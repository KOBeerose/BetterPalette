// File search through Spotlight (NSMetadataQuery): name or content matches under the home folder.
// Also path browsing: "~/Projects/be" lists that folder's entries starting with "be".
// Results arrive asynchronously; the palette re-renders when they do.

import Foundation

final class FileSearch {
    private static let noise = ["/Library/", "/.", "/node_modules/", "/build/intermediates/", "/DerivedData/", "/target/release/", "/target/debug/"]
    private var query: NSMetadataQuery?
    private var observer: NSObjectProtocol?
    private(set) var results: [URL] = []
    var onResults: () -> Void = {}
    /// Search inside files (Spotlight's text index) instead of their names.
    var byContent = false

    static func isPath(_ text: String) -> Bool { text.hasPrefix("/") || text.hasPrefix("~/") || text == "~" }

    /// The folder's entries matching the last path component's prefix, folders first (synchronous: one directory read).
    static func browse(_ text: String) -> [URL] {
        let expanded = (text as NSString).expandingTildeInPath
        let endsWithSlash = text.hasSuffix("/") || text == "~"
        let dir = endsWithSlash ? expanded : (expanded as NSString).deletingLastPathComponent
        let partial = endsWithSlash ? "" : (expanded as NSString).lastPathComponent.lowercased()
        let url = URL(fileURLWithPath: dir.isEmpty ? "/" : dir, isDirectory: true)
        let entries = (try? FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: [.isDirectoryKey], options: [.skipsHiddenFiles])) ?? []
        return entries.filter { partial.isEmpty || $0.lastPathComponent.lowercased().hasPrefix(partial) }
            .sorted { a, b in
                let (da, db) = (a.hasDirectoryPath, b.hasDirectoryPath)
                return da != db ? da : a.lastPathComponent.localizedStandardCompare(b.lastPathComponent) == .orderedAscending
            }
            .prefix(200).map { $0 }
    }

    func search(_ text: String) {
        stop()
        results = []
        let trimmed = text.trimmingCharacters(in: .whitespaces)
        guard trimmed.count >= 2 else { onResults(); return }
        let q = NSMetadataQuery()
        // Every word must appear in the file name (case and diacritic insensitive). Built as a
        // Spotlight query string: NSMetadataQuery throws on NSCompoundPredicate with LIKE.
        let clauses = trimmed.split(separator: " ")
            .map { $0.replacingOccurrences(of: "\"", with: "").replacingOccurrences(of: "\\", with: "").replacingOccurrences(of: "*", with: "") }
            .filter { !$0.isEmpty }
            .map { byContent ? "kMDItemTextContent == \"\($0)*\"cdw" : "kMDItemFSName == \"*\($0)*\"cd" }
        guard !clauses.isEmpty, let predicate = NSPredicate(fromMetadataQueryString: clauses.joined(separator: " && ")) else { onResults(); return }
        q.predicate = predicate
        q.searchScopes = [NSMetadataQueryUserHomeScope]
        q.sortDescriptors = [NSSortDescriptor(key: NSMetadataItemFSContentChangeDateKey, ascending: false)]
        observer = NotificationCenter.default.addObserver(forName: .NSMetadataQueryDidFinishGathering, object: q, queue: .main) { [weak self] _ in
            guard let self else { return }
            q.disableUpdates()
            var urls: [URL] = []
            // Many matches live under ~/Library; scan further until enough useful ones are kept.
            for i in 0..<min(q.resultCount, 3000) where urls.count < 60 {
                if let item = q.result(at: i) as? NSMetadataItem, let path = item.value(forAttribute: NSMetadataItemPathKey) as? String {
                    // Skip noise: caches, library internals, hidden folders.
                    if Self.noise.contains(where: path.contains) { continue }
                    urls.append(URL(fileURLWithPath: path))
                }
            }
            self.results = urls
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
