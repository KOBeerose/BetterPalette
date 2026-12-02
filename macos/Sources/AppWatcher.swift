// Apps installed, updated or removed while BetterPalette runs show up in search on their own.
//
// The app list was read only when the whole index was rebuilt (launch, a settings change, "Reload"), so an
// app installed later wasn't found until BetterPalette was restarted (reported by users, 2026-12-01). Windows
// has watched the Start Menu folders all along (App.xaml.cs, `WatchStartMenu`); this is the Mac's twin.
//
// One FSEvents stream over `Providers.appRoots`, at folder level: copying an app is thousands of file events
// inside its bundle, and only the folder that holds it matters. A burst is waited out (an install from a
// disk image takes seconds), then the folders are listed off the main thread and the index is rebuilt only
// if the list of apps changed: an app updating itself in place changes nothing search shows.
//
// FSEvents can miss a change (a Cryptexes update of Safari, a volume mounted late), so opening the palette
// also lists the folders again when the last look is older than `staleAfter`: cheap, and off the main thread.

import Foundation

final class AppWatcher {
    static let shared = AppWatcher()

    private var stream: FSEventStreamRef?
    private var pending: DispatchWorkItem?
    /// The apps the current index was built from.
    private var known: [String] = []
    private var lastLook = Date.distantPast
    private var looking = false
    /// Quiet time before a burst of changes is looked at.
    var settle: Double = 2.0
    var staleAfter: TimeInterval = 300
    /// Runs on the main queue when the apps changed.
    var onChange: () -> Void = {}

    /// What `Providers.apps(into:)` just indexed.
    func indexed(_ paths: [String]) {
        known = paths
        lastLook = Date()
    }

    func start() {
        guard stream == nil else { return }
        let roots = Providers.appRoots.filter { var dir: ObjCBool = false; return FileManager.default.fileExists(atPath: $0, isDirectory: &dir) && dir.boolValue }
        guard !roots.isEmpty else { return }
        var context = FSEventStreamContext(version: 0, info: Unmanaged.passUnretained(self).toOpaque(), retain: nil, release: nil, copyDescription: nil)
        let flags = FSEventStreamCreateFlags(kFSEventStreamCreateFlagUseCFTypes | kFSEventStreamCreateFlagWatchRoot)
        guard let s = FSEventStreamCreate(nil, { _, info, _, _, _, _ in
            guard let info else { return }
            Unmanaged<AppWatcher>.fromOpaque(info).takeUnretainedValue().schedule()
        }, &context, roots as CFArray, FSEventStreamEventId(kFSEventStreamEventIdSinceNow), 1.0, flags) else { return }
        FSEventStreamSetDispatchQueue(s, .main)
        FSEventStreamStart(s)
        stream = s
    }

    /// From `Palette.show`: look again if the last look is old.
    func checkIfStale() {
        if Date().timeIntervalSince(lastLook) > staleAfter { look() }
    }

    private func schedule() {
        pending?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.look() }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + settle, execute: work)
    }

    /// List the folders off the main thread; rebuild if the apps are not the ones indexed.
    private func look() {
        guard !looking else { return }
        looking = true
        DispatchQueue.global(qos: .utility).async { [weak self] in
            let now = Providers.appPaths()
            DispatchQueue.main.async {
                guard let self else { return }
                self.looking = false
                self.lastLook = Date()
                if now != self.known { self.onChange() } // reloadIndexes calls `indexed` with the new list
            }
        }
    }

    deinit {
        if let stream { FSEventStreamStop(stream); FSEventStreamInvalidate(stream); FSEventStreamRelease(stream) }
    }
}
