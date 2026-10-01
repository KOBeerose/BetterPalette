// Uninstall an app: the .app plus the files it left in ~/Library, found by bundle id and name.
// Everything goes to the Trash (recoverable); nothing is ever deleted outright. Apps in /System
// and BetterPalette itself are refused; a running app is quit first.

import AppKit

enum Uninstaller {
    struct Item: Equatable {
        let url: URL
        var size: Int64
        var checked = true
    }

    static func canUninstall(_ appPath: String) -> Bool {
        !appPath.hasPrefix("/System/") && appPath != Bundle.main.bundlePath && FileManager.default.isDeletableFile(atPath: appPath)
    }

    /// The app first, then related files that exist.
    static func items(for appPath: String) -> [Item] {
        let app = URL(fileURLWithPath: appPath)
        let fm = FileManager.default
        let lib = fm.homeDirectoryForCurrentUser.appendingPathComponent("Library")
        let id = Bundle(url: app)?.bundleIdentifier ?? ""
        let name = app.deletingPathExtension().lastPathComponent
        var paths: [String] = []
        if !id.isEmpty {
            paths += ["Application Support/\(id)", "Caches/\(id)", "Preferences/\(id).plist", "Containers/\(id)", "Saved Application State/\(id).savedState",
                      "Logs/\(id)", "HTTPStorages/\(id)", "HTTPStorages/\(id).binarycookies", "WebKit/\(id)", "Cookies/\(id).binarycookies",
                      "Application Scripts/\(id)", "Caches/com.crashlytics.data/\(id)"]
            for dir in ["Group Containers", "LaunchAgents", "Preferences/ByHost"] {
                for entry in (try? fm.contentsOfDirectory(atPath: lib.appendingPathComponent(dir).path)) ?? [] where entry.contains(id) {
                    paths.append("\(dir)/\(entry)")
                }
            }
        }
        if !name.isEmpty { paths += ["Application Support/\(name)", "Caches/\(name)", "Logs/\(name)"] }
        var seen = Set<String>()
        var out = [Item(url: app, size: 0)]
        for p in paths where seen.insert(p).inserted {
            let url = lib.appendingPathComponent(p)
            if fm.fileExists(atPath: url.path) { out.append(Item(url: url, size: 0)) }
        }
        return out
    }

    static func size(of url: URL) -> Int64 {
        let keys: [URLResourceKey] = [.totalFileAllocatedSizeKey, .isDirectoryKey]
        if (try? url.resourceValues(forKeys: [.isDirectoryKey]))?.isDirectory != true {
            return Int64((try? url.resourceValues(forKeys: Set(keys)))?.totalFileAllocatedSize ?? 0)
        }
        var total: Int64 = 0
        let walker = FileManager.default.enumerator(at: url, includingPropertiesForKeys: keys, options: [], errorHandler: nil)
        while let f = walker?.nextObject() as? URL {
            total += Int64((try? f.resourceValues(forKeys: [.totalFileAllocatedSizeKey]))?.totalFileAllocatedSize ?? 0)
        }
        return total
    }

    /// Quits the app if running, then moves the checked items to the Trash.
    static func uninstall(_ items: [Item], done: @escaping (Int, Error?) -> Void) {
        let urls = items.filter(\.checked).map(\.url)
        if let id = urls.first.flatMap({ Bundle(url: $0)?.bundleIdentifier }) {
            NSRunningApplication.runningApplications(withBundleIdentifier: id).forEach { $0.terminate() }
        }
        // Give a quitting app a moment to let go of its files.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) {
            NSWorkspace.shared.recycle(urls) { moved, error in done(moved.count, error) }
        }
    }
}
