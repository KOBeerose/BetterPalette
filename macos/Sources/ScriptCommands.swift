// Script Commands in Raycast's format: any executable script in the scripts folder (default
// ~/Library/Application Support/BetterPalette/scripts, or Settings → Commands), or in the more folders
// listed there (`scriptsDirectories`, as on Windows), with `@raycast.*` header comments becomes a command:
//   # @raycast.schemaVersion 1
//   # @raycast.title Deploy Staging
//   # @raycast.mode silent | compact | fullOutput | inline
//   # @raycast.packageName Dev           (optional)
//   # @raycast.icon 🚀                   (optional: emoji)
//   # @raycast.argument1 { "type": "text", "placeholder": "branch", "optional": true }
// They're your own scripts, so they run as you (not sandboxed), like in Raycast.
// Output: silent/compact → a HUD with the last line; fullOutput → the AI/detail pane; inline → subtitle.
// Every folder is watched (ScriptWatcher, FSEvents): a script added, saved, renamed, made executable or
// deleted shows up in search on its own, about half a second later (port of windows/…/ScriptWatcher.cs).

import AppKit

struct ScriptCommand {
    let path: String
    let title: String
    let mode: String
    let package: String
    let icon: String?
    let arguments: [(placeholder: String, optional: Bool)]
    /// `inline` scripts re-run when shown and older than this ("10s", "5m", "1h", "1d"; default 10 minutes).
    var refreshSeconds: TimeInterval = 600
    var action: String { "script:" + path }
}

enum ScriptCommands {
    static var directory: URL {
        let custom = Settings.shared.data.scriptsDirectory
        return custom.isEmpty ? Settings.directory.appendingPathComponent("scripts") : URL(fileURLWithPath: (custom as NSString).expandingTildeInPath)
    }

    /// Every script folder: the main one, then `scriptsDirectories` ("~" expands; relative paths are skipped), each once.
    static var directories: [URL] { directories(for: Settings.shared.data) }

    static func directories(for s: SettingsData) -> [URL] {
        let main = s.scriptsDirectory.isEmpty ? Settings.directory.appendingPathComponent("scripts") : URL(fileURLWithPath: (s.scriptsDirectory as NSString).expandingTildeInPath)
        var out = [main.standardizedFileURL]
        for raw in s.scriptsDirectories {
            let folder = (raw.trimmingCharacters(in: .whitespaces).trimmingCharacters(in: CharacterSet(charactersIn: "\"'")) as NSString).expandingTildeInPath
            guard folder.hasPrefix("/") else { continue }
            let url = URL(fileURLWithPath: folder, isDirectory: true).standardizedFileURL
            if !out.contains(where: { $0.path == url.path }) { out.append(url) }
        }
        return out
    }

    /// The scripts of every folder, in folder order; a file reached twice counts once. Only the main folder is
    /// created when missing (the others are yours to make).
    static func scan() -> [ScriptCommand] { scanAll(directories) }

    static func scanAll(_ folders: [URL]) -> [ScriptCommand] {
        var seen = Set<String>()
        var out: [ScriptCommand] = []
        for (i, folder) in folders.enumerated() {
            if i == 0 { try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true) }
            for c in scan(folder) where seen.insert(URL(fileURLWithPath: c.path).resolvingSymlinksInPath().path).inserted { out.append(c) }
        }
        return out
    }

    /// What search shows of a list of scripts: two scans with the same signature index the same rows.
    static func signature(_ list: [ScriptCommand]) -> [String] {
        list.map { "\($0.path)|\($0.title)|\($0.mode)|\($0.package)|\($0.icon ?? "")|\($0.arguments.map(\.placeholder))|\($0.refreshSeconds)" }
    }

    static func scan(_ dir: URL) -> [ScriptCommand] {
        guard let files = try? FileManager.default.contentsOfDirectory(atPath: dir.path) else { return [] }
        return files.sorted().compactMap { name in
            let path = dir.appendingPathComponent(name).path
            guard FileManager.default.isExecutableFile(atPath: path), let head = header(path) else { return nil }
            func value(_ key: String) -> String? {
                head.first { $0.hasPrefix("@raycast.\(key) ") }.map { String($0.dropFirst("@raycast.\(key) ".count)).trimmingCharacters(in: .whitespaces) }
            }
            guard let title = value("title") else { return nil }
            var args: [(String, Bool)] = []
            for i in 1...3 {
                guard let json = value("argument\(i)"), let data = json.data(using: .utf8),
                      let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { continue }
                args.append((obj["placeholder"] as? String ?? "argument \(i)", obj["optional"] as? Bool ?? false))
            }
            var command = ScriptCommand(path: path, title: title, mode: value("mode") ?? "silent", package: value("packageName") ?? "Script",
                                        icon: value("icon").flatMap { $0.unicodeScalars.first?.properties.isEmoji == true && !$0.contains("/") ? $0 : nil },
                                        arguments: args.map { (placeholder: $0.0, optional: $0.1) })
            if let r = value("refreshTime"), let n = Double(r.dropLast()) {
                let unit: [Character: Double] = ["s": 1, "m": 60, "h": 3600, "d": 86400]
                command.refreshSeconds = max(10, n * (unit[r.last ?? "m"] ?? 60))
            }
            return command
        }
    }

    /// The `@raycast.*` comment lines from the first 40 lines of a script.
    private static func header(_ path: String) -> [String]? {
        guard let handle = FileHandle(forReadingAtPath: path) else { return nil }
        defer { try? handle.close() }
        guard let data = try? handle.read(upToCount: 8192), let text = String(data: data, encoding: .utf8) else { return nil }
        let lines = text.split(separator: "\n", omittingEmptySubsequences: false).prefix(40).compactMap { line -> String? in
            guard let r = line.range(of: "@raycast.") else { return nil }
            return String(line[r.lowerBound...])
        }
        return lines.isEmpty ? nil : lines
    }

    /// Runs the script with its arguments (cwd = its folder); calls back with exit status and output.
    static func run(_ c: ScriptCommand, arguments: [String], done: @escaping (_ ok: Bool, _ output: String) -> Void) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: c.path)
        p.arguments = arguments
        p.currentDirectoryURL = URL(fileURLWithPath: c.path).deletingLastPathComponent()
        var env = ProcessInfo.processInfo.environment
        env["PATH"] = "/opt/homebrew/bin:/usr/local/bin:" + (env["PATH"] ?? "/usr/bin:/bin")
        p.environment = env
        let out = Pipe()
        p.standardOutput = out
        p.standardError = out
        p.terminationHandler = { proc in
            let text = String(decoding: out.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
            DispatchQueue.main.async { done(proc.terminationStatus == 0, text.trimmingCharacters(in: .whitespacesAndNewlines)) }
        }
        do { try p.run() } catch { done(false, error.localizedDescription) }
    }

    /// Writes an example script the first time the folder is created, so the feature is discoverable.
    static func installExampleIfEmpty() {
        let dir = directory
        guard (try? FileManager.default.contentsOfDirectory(atPath: dir.path))?.isEmpty ?? true else { return }
        let example = dir.appendingPathComponent("hello.sh")
        let body = """
            #!/bin/bash
            # Example script command. Edit or delete it; any executable script here with @raycast headers shows up.
            # @raycast.schemaVersion 1
            # @raycast.title Say Hello
            # @raycast.mode compact
            # @raycast.packageName Examples
            # @raycast.icon 👋
            # @raycast.argument1 { "type": "text", "placeholder": "name", "optional": true }
            echo "Hello, ${1:-world}!"
            """
        FileManager.default.createFile(atPath: example.path, contents: Data(body.utf8), attributes: [.posixPermissions: 0o755])
    }
}

/// Live reload for script commands: one FSEvents stream over every script folder. A change to a file directly in
/// one of them (not in subfolders, not hidden files such as .DS_Store or an editor's swap file) asks for one
/// reload, debounced: editors save in several steps and a git checkout touches many files. The stream is
/// replaced when the folders change. Main queue.
final class ScriptWatcher {
    static let shared = ScriptWatcher()

    private var stream: FSEventStreamRef?
    private(set) var watched: [String] = []
    private var resolved: Set<String> = [] // FSEvents reports real paths (/private/var/…, not /var/…)
    private var pending: DispatchWorkItem?
    var latency: Double = 0.3
    var debounce: Double = 0.3
    /// Runs once per burst of changes.
    var onChange: () -> Void = {}

    /// Watches these folders (the ones that exist) instead of the current ones; the same list again changes nothing.
    func watch(_ folders: [URL]) {
        let list = folders.map(\.path).filter { var dir: ObjCBool = false; return FileManager.default.fileExists(atPath: $0, isDirectory: &dir) && dir.boolValue }
        guard list != watched else { return }
        release()
        watched = list
        resolved = Set(list.map { URL(fileURLWithPath: $0).resolvingSymlinksInPath().path })
        guard !list.isEmpty else { return }
        var context = FSEventStreamContext(version: 0, info: Unmanaged.passUnretained(self).toOpaque(), retain: nil, release: nil, copyDescription: nil)
        let flags = FSEventStreamCreateFlags(kFSEventStreamCreateFlagFileEvents | kFSEventStreamCreateFlagUseCFTypes | kFSEventStreamCreateFlagWatchRoot)
        guard let s = FSEventStreamCreate(nil, { _, info, count, paths, eventFlags, _ in
            guard let info, let paths = unsafeBitCast(paths, to: NSArray.self) as? [String] else { return }
            let watcher = Unmanaged<ScriptWatcher>.fromOpaque(info).takeUnretainedValue()
            let rescan = (0..<count).contains { eventFlags[$0] & FSEventStreamEventFlags(kFSEventStreamEventFlagMustScanSubDirs | kFSEventStreamEventFlagRootChanged) != 0 }
            if rescan || paths.contains(where: watcher.isRelevant) { watcher.schedule() }
        }, &context, list as CFArray, FSEventStreamEventId(kFSEventStreamEventIdSinceNow), latency, flags) else { return }
        FSEventStreamSetDispatchQueue(s, .main)
        FSEventStreamStart(s)
        stream = s
    }

    /// A file directly in a watched folder (or the folder itself), not a hidden one.
    func isRelevant(_ path: String) -> Bool {
        let url = URL(fileURLWithPath: path)
        if resolved.contains(url.resolvingSymlinksInPath().path) { return true }
        guard resolved.contains(url.deletingLastPathComponent().resolvingSymlinksInPath().path) else { return false }
        let name = url.lastPathComponent
        return !name.hasPrefix(".") && !name.hasSuffix("~") && !name.hasSuffix(".swp")
    }

    private func schedule() {
        pending?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.onChange() }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + debounce, execute: work)
    }

    private func release() {
        if let stream { FSEventStreamStop(stream); FSEventStreamInvalidate(stream); FSEventStreamRelease(stream) }
        stream = nil
        watched = []
        resolved = []
    }

    deinit { release() }
}
