// Script Commands in Raycast's format: any executable script in the scripts folder (default
// ~/Library/Application Support/BetterPalette/scripts, or Settings → Commands) with `@raycast.*`
// header comments becomes a command:
//   # @raycast.schemaVersion 1
//   # @raycast.title Deploy Staging
//   # @raycast.mode silent | compact | fullOutput | inline
//   # @raycast.packageName Dev           (optional)
//   # @raycast.icon 🚀                   (optional: emoji)
//   # @raycast.argument1 { "type": "text", "placeholder": "branch", "optional": true }
// They're your own scripts, so they run as you (not sandboxed), like in Raycast.
// Output: silent/compact → a HUD with the last line; fullOutput → the AI/detail pane; inline → subtitle.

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

    static func scan() -> [ScriptCommand] {
        let dir = directory
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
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
