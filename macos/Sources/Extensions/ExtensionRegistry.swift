// Installed Raycast extensions (built from source by scripts/install-extension.sh) and their commands.
//
// Layout, under ~/Library/Application Support/BetterPalette (or $BP_HOME):
//   extensions/<name>/package.json   the extension's manifest, unchanged
//   extensions/<name>/<command>.js   one esbuild bundle per command
//   extensions/<name>/assets/        icons and other assets, if the extension has any
//   extensions/<name>/storage.json   LocalStorage (written by ExtensionHost)
//   extensions/<name>/preferences.json  optional overrides for preference values
//   extensions/extensions.lock.json  source commit + bundle sha256 per extension

import AppKit

struct ExtensionCommand {
    let name: String
    let title: String
    let subtitle: String
    let mode: String // "view" | "no-view" (menu-bar commands are skipped)
    let keywords: [String]
    let icon: String?
    let manifest: [String: Any]

    var isView: Bool { mode == "view" }
}

struct InstalledExtension {
    let name: String
    let title: String
    let author: String
    let icon: String?
    let dir: URL
    let commands: [ExtensionCommand]
    let manifest: [String: Any]

    var assets: URL { dir.appendingPathComponent("assets") }
    func bundle(_ command: ExtensionCommand) -> URL { dir.appendingPathComponent(command.name + ".js") }
}

enum ExtensionRegistry {
    /// The real BetterPalette support folder, even in test runs (Settings.directory is isolated then),
    /// so --ext-test and --snapshot find installed extensions and the downloaded Node runtime.
    static let supportRoot: URL = {
        if let custom = ProcessInfo.processInfo.environment["BP_HOME"], !custom.isEmpty { return URL(fileURLWithPath: custom) }
        return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/BetterPalette")
    }()
    static var installDirectory: URL { supportRoot.appendingPathComponent("extensions") }

    /// Where an extension's own data (storage.json, state.json) lives. Test runs get Settings.directory's
    /// isolated copy, so they never touch real extension data.
    static func dataDirectory(for name: String) -> URL {
        let isolated = Settings.directory.standardizedFileURL.path != supportRoot.standardizedFileURL.path
        let base = isolated ? Settings.directory.appendingPathComponent("extensions") : installDirectory
        let dir = base.appendingPathComponent(name)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    private(set) static var installed: [InstalledExtension] = []

    /// Rescans the install folder. Cheap (a few package.json reads); called on every index rebuild.
    @discardableResult
    static func reload() -> [InstalledExtension] {
        let fm = FileManager.default
        let names = (try? fm.contentsOfDirectory(atPath: installDirectory.path)) ?? []
        installed = names.sorted().compactMap { name in
            let dir = installDirectory.appendingPathComponent(name)
            guard let data = try? Data(contentsOf: dir.appendingPathComponent("package.json")),
                  let pkg = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
            let title = pkg["title"] as? String ?? name
            let commands = (pkg["commands"] as? [[String: Any]] ?? []).compactMap { c -> ExtensionCommand? in
                guard let cmd = c["name"] as? String else { return nil }
                let mode = c["mode"] as? String ?? "view"
                guard mode == "view" || mode == "no-view", fm.fileExists(atPath: dir.appendingPathComponent(cmd + ".js").path) else { return nil }
                return ExtensionCommand(name: cmd, title: c["title"] as? String ?? cmd, subtitle: c["subtitle"] as? String ?? title, mode: mode,
                                        keywords: c["keywords"] as? [String] ?? [], icon: c["icon"] as? String, manifest: c)
            }
            guard !commands.isEmpty else { return nil }
            return InstalledExtension(name: name, title: title, author: pkg["author"] as? String ?? "", icon: pkg["icon"] as? String,
                                      dir: dir, commands: commands, manifest: pkg)
        }
        return installed
    }

    static func action(_ ext: InstalledExtension, _ command: ExtensionCommand) -> String { "ext:\(ext.name)/\(command.name)" }

    /// "ext:svgl/index" → the extension and command, if still installed.
    static func find(_ action: String) -> (InstalledExtension, ExtensionCommand)? {
        guard action.hasPrefix("ext:") else { return nil }
        let parts = action.dropFirst(4).split(separator: "/", maxSplits: 1).map(String.init)
        guard parts.count == 2 else { return nil }
        if installed.isEmpty { reload() }
        guard let ext = installed.first(where: { $0.name == parts[0] }), let cmd = ext.commands.first(where: { $0.name == parts[1] }) else { return nil }
        return (ext, cmd)
    }

    private static var iconCache: [String: NSImage] = [:]

    /// The command's icon (or the extension's) from its assets folder.
    static func icon(for action: String) -> NSImage? {
        if let hit = iconCache[action] { return hit }
        guard let (ext, cmd) = find(action) else { return Icons.symbol("puzzlepiece.extension") }
        let file = (cmd.icon ?? ext.icon).map { ext.assets.appendingPathComponent($0) }
        let image = file.flatMap { NSImage(contentsOf: $0) }.map { Icons.thumbnail($0) } ?? Icons.symbol("puzzlepiece.extension")
        iconCache[action] = image
        return image
    }

    // MARK: Preferences

    /// Values for getPreferenceValues(): manifest defaults (extension + command level), overridden by
    /// extensions/<name>/preferences.json. Returns the titles of required preferences that have no value.
    static func preferences(_ ext: InstalledExtension, _ command: ExtensionCommand) -> (values: [String: Any], missing: [String]) {
        var values: [String: Any] = [:]
        var required: [(String, String)] = []
        let declared = (ext.manifest["preferences"] as? [[String: Any]] ?? []) + (command.manifest["preferences"] as? [[String: Any]] ?? [])
        for p in declared {
            guard let key = p["name"] as? String else { continue }
            let type = p["type"] as? String ?? "textfield"
            if let v = p["default"] ?? p["defaultValue"] {
                values[key] = v
            } else if type == "checkbox" {
                values[key] = false
            } else if type == "dropdown", let first = (p["data"] as? [[String: Any]])?.first?["value"] {
                values[key] = first
            } else if p["required"] as? Bool == true {
                required.append((key, p["title"] as? String ?? key))
            } else {
                values[key] = ""
            }
        }
        let overrides = ext.dir.appendingPathComponent("preferences.json")
        if let data = try? Data(contentsOf: overrides), let dict = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
            values.merge(dict) { _, new in new }
        }
        let missing = required.filter { values[$0.0] == nil || (values[$0.0] as? String)?.isEmpty == true }.map(\.1)
        return (values, missing)
    }
}
