// Files in root search and recent files on the empty search (ROADMAP 5.5; Windows' PaletteWindow.RootFiles.cs).
//
// A keystroke never waits on Spotlight. Per keystroke, on the main thread, this only (1) filters the paths
// the last search returned (60 at most) by the words typed now, so rows don't flicker while typing on, and
// (2) re-arms a 150 ms timer. When it fires, the search goes to RootFileSearch's queue (FileSearch.swift);
// when the answer lands, the list is redrawn with the same result selected. Nothing runs for searches under
// three letters, sums, conversions, bangs, tags, links with a scheme or "keyword text" for a quicklink.
//
// Recent files: Spotlight's last-used dates, read on that queue the first time the empty search has been on
// screen for a moment (so it never lands on the first keystrokes after opening), again when older than 20 s,
// and when the palette hides; the list shown is the cached one, redrawn only when it changed.

import AppKit
import QuartzCore

/// Root search's file rows and recent files: what was found, and what's pending.
final class RootFilesState {
    let search = RootFileSearch()
    var work: DispatchWorkItem?
    var pending = ""
    var asked = ""
    var found: (query: String, paths: [String]) = ("", [])
    /// The self-test and --snapshot: searches are answered from `found` and nothing is searched.
    var frozen = false
    var recent: [String] = []
    var recentRead = Date.distantPast
    var recentLoading = false
    var recentWork: DispatchWorkItem?
    /// The self-test's recent files (nothing is read while set).
    var recentForTest: [String]?

    static let detail = "rootfile", recentSection = "Recent Files"
    static let rows = 5, recentRows = 5, minLength = 3
}

extension Palette {
    /// refreshRoot's hook, before the fallbacks are placed: the file rows we already have for this search,
    /// and the (debounced) request for fresh ones.
    func addRootFiles(_ found: inout [Hit], _ trimmed: String) {
        let state = rootFiles
        guard Settings.shared.data.rootFileSearch, Self.wantsRootFiles(trimmed, found) else { state.work?.cancel(); return }
        if !state.found.paths.isEmpty {
            let same = state.found.query.caseInsensitiveCompare(trimmed) == .orderedSame
            let words = same ? [] : FileSearch.words(trimmed)
            var at = found.firstIndex { $0.kind == .web } ?? found.endIndex
            var added = 0
            for path in state.found.paths {
                if !same, !RootFileSearch.nameHasWords(path, words) { continue } // an older search's rows stay only while they still match
                if found.contains(where: { $0.action == path }) { continue }
                found.insert(Self.fileHit(path, detail: RootFilesState.detail), at: at)
                at += 1
                added += 1
                if added == RootFilesState.rows { break }
            }
        }
        guard !state.frozen, trimmed.caseInsensitiveCompare(state.asked) != .orderedSame else { return }
        state.pending = trimmed
        state.work?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.searchRootFiles() }
        state.work = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15, execute: work)
    }

    /// Words worth asking Spotlight about: three letters or more, and not a bang, a tag, a path, a link with a
    /// scheme, a sum, a conversion, an answer card or a quicklink's "keyword text".
    static func wantsRootFiles(_ trimmed: String, _ found: [Hit]) -> Bool {
        guard trimmed.count >= RootFilesState.minLength, let c = trimmed.first, !"!#=~/".contains(c), !trimmed.contains("://") else { return false }
        if let first = found.first {
            if first.kind == .calc || first.kind == .convert || first.action.contains("\u{1f}") { return false }
            if let d = first.detail, d.hasPrefix("card\u{1f}") || d.hasPrefix("swatch:") { return false }
        }
        return true
    }

    static func fileHit(_ path: String, detail: String? = nil) -> Hit {
        let url = URL(fileURLWithPath: path)
        var h = Hit(kind: .file, title: url.lastPathComponent, subtitle: url.deletingLastPathComponent().path.replacingOccurrences(of: NSHomeDirectory(), with: "~"), action: path)
        h.detail = detail
        return h
    }

    /// The debounce fired: the search leaves for RootFileSearch's queue (never run here).
    private func searchRootFiles() {
        let state = rootFiles
        guard mode == .root, query.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(state.pending) == .orderedSame else { return }
        state.asked = state.pending
        let asked = state.asked
        let s = Settings.shared.data
        state.search.search(asked, scopes: s.fileSearchScopes.isEmpty ? [] : s.fileScopes, hidden: s.fileSearchHidden) { [weak self] paths in
            self?.rootFilesArrived(asked, paths)
        }
    }

    private func rootFilesArrived(_ asked: String, _ paths: [String]) {
        let state = rootFiles
        guard state.asked == asked, !state.frozen else { return }
        let had = !state.found.paths.isEmpty
        state.found = (asked, paths)
        guard mode == .root, had || !paths.isEmpty,
              query.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(asked) == .orderedSame else { return }
        refreshRootKeepingSelection()
    }

    /// Redraws root search for rows that arrived late, with the same result selected (not the same index:
    /// rows may have come in above it) and the scroll kept.
    func refreshRootKeepingSelection() {
        refreshRoot(keeping: selectedHit?.action)
        selectionChanged()
    }

    /// refreshRoot's last step: the "Files" header on the first file row.
    func labelRootFiles(_ rows: inout [Row]) {
        guard let i = hits.indices.first(where: { hits[$0].kind == .file && hits[$0].detail == RootFilesState.detail }), rows.indices.contains(i) else { return }
        rows[i].section = "Files"
    }

    // MARK: Recent files (the empty search)

    /// glanceHits' hook: the cached recent files, and a background re-read when they're stale. The re-read
    /// waits until the empty search has stayed on screen for a moment: started at once, it would land on the
    /// first keystrokes after opening. Hiding re-reads too, so the list shown on opening is rarely stale.
    func recentFileHits() -> [Hit] {
        let state = rootFiles
        guard Settings.shared.data.recentFiles else { return [] }
        if state.recentForTest == nil, !Settings.isTestRun, panel.isVisible, !state.recentLoading, Date().timeIntervalSince(state.recentRead) > 20 {
            state.recentWork?.cancel()
            let work = DispatchWorkItem { [weak self] in
                guard let self, self.panel.isVisible, self.mode == .root, self.query.isEmpty else { return }
                self.loadRecentFiles()
            }
            state.recentWork = work
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.7, execute: work)
        }
        return (state.recentForTest ?? state.recent).prefix(RootFilesState.recentRows).map { Self.fileHit($0, detail: RootFilesState.recentSection) }
    }

    /// From hide(): the files opened during this session are in the list the next opening shows at once.
    func recentFilesOnHide() {
        let state = rootFiles
        state.recentWork?.cancel()
        if Settings.shared.data.recentFiles, state.recentForTest == nil, !Settings.isTestRun, !state.recentLoading, Date().timeIntervalSince(state.recentRead) > 5 { loadRecentFiles() }
    }

    private func loadRecentFiles() {
        let state = rootFiles
        state.recentLoading = true
        state.search.recent(count: RootFilesState.recentRows, hidden: Settings.shared.data.fileSearchHidden) { [weak self] paths in
            guard let self else { return }
            state.recentLoading = false
            state.recentRead = Date()
            guard paths != state.recent else { return }
            state.recent = paths
            if self.panel.isVisible, self.mode == .root, self.query.isEmpty { self.refreshRootKeepingSelection() }
        }
    }

    // MARK: Self-test

    /// From now on root search's files answer `paths` for `query` and the empty search lists `recent`;
    /// nothing reaches Spotlight. `nil` recent: back to normal.
    func useRootFilesForTest(query: String, paths: [String], recent: [String]?) {
        rootFiles.frozen = recent != nil || !paths.isEmpty
        rootFiles.found = (query, paths)
        rootFiles.asked = query
        rootFiles.recentForTest = recent
    }

    /// A root search as the list draws it: "§Section" headers and "title [accessory]" rows, in order.
    func rootRowsForTest(_ text: String) -> [String] {
        prepareSnapshot(mode: .root, query: text, actions: false)
        return results.rows.flatMap { r in (r.section.map { ["§" + $0] } ?? []) + ["\(r.title) [\(r.accessory)]"] }
    }

    /// What the file rows cost a keystroke on the main thread: addRootFiles over `rounds` calls with a full
    /// cache (60 paths) and a search that still has to be filtered. Milliseconds: (median, p95, worst).
    func timeRootFilesForTest(rounds: Int) -> (median: Double, p95: Double, worst: Double) {
        let saved = (rootFiles.found, rootFiles.asked, rootFiles.frozen)
        rootFiles.found = ("quarterly rep", (0..<60).map { String(format: "/Users/me/Documents/Projects/quarterly report %02d final.docx", $0) })
        rootFiles.frozen = true
        let basis = rootIndex.query("quarterly repo")
        var times: [Double] = []
        for i in 0..<rounds {
            var found = basis
            let t0 = CACurrentMediaTime()
            addRootFiles(&found, i % 2 == 0 ? "quarterly repo" : "quarterly report 4") // narrowed: every path's name is checked
            times.append((CACurrentMediaTime() - t0) * 1000)
        }
        (rootFiles.found, rootFiles.asked, rootFiles.frozen) = saved
        times.sort()
        return (times[times.count / 2], times[Int(Double(times.count) * 0.95)], times.last ?? 0)
    }
}
