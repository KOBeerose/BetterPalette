// File search through Spotlight (NSMetadataQuery): name matches under the home folder.
// Results arrive asynchronously; the palette re-renders when they do.

import Foundation

final class FileSearch {
    private static let noise = ["/Library/", "/.", "/node_modules/", "/build/intermediates/", "/DerivedData/", "/target/release/", "/target/debug/"]
    private var query: NSMetadataQuery?
    private var observer: NSObjectProtocol?
    private(set) var results: [URL] = []
    var onResults: () -> Void = {}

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
            .map { "kMDItemFSName == \"*\($0)*\"cd" }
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
