// Installed Raycast extensions (built from source by scripts/install-extension.sh) and their commands.
//
// Layout, under ~/Library/Application Support/BetterPalette (or $BP_HOME):
//   extensions/<name>/package.json   the extension's manifest, unchanged
//   extensions/<name>/<command>.js   one esbuild bundle per command
//   extensions/<name>/assets/        icons and other assets, if the extension has any
//   extensions/<name>/storage.json   LocalStorage (written by ExtensionHost)
//   extensions/<name>/preferences.json  preference values set in the palette's preferences form
//                                    (0600, passwords included; never the Keychain)
//   extensions/<name>/state.json     palette state: stored dropdown values, active menu-bar commands
//   extensions/<name>/oauth.json     OAuth tokens per provider (0600, never the Keychain; ExtensionOAuth)
//   extensions/extensions.lock.json  source commit + bundle sha256 per extension

import AppKit

struct ExtensionCommand {
    let name: String
    let title: String
    let subtitle: String
    let mode: String // "view" | "no-view" | "menu-bar"
    let keywords: [String]
    let icon: String?
    let manifest: [String: Any]

    var isView: Bool { mode == "view" }
    var isMenuBar: Bool { mode == "menu-bar" }

    /// The manifest's background `interval` ("10s", "5m", "1h", "1d"); Raycast's minimum is 10 s.
    var interval: TimeInterval? {
        guard let raw = manifest["interval"] as? String, let unit = raw.last, let n = Double(raw.dropLast()), n > 0 else { return nil }
        let k: Double = ["s": 1, "m": 60, "h": 3600, "d": 86400][unit] ?? 0
        return k > 0 ? max(10, n * k) : nil
    }
}

struct InstalledExtension {
    let name: String
    let title: String
    let author: String
    let icon: String?
    let dir: URL
    let commands: [ExtensionCommand]
    let manifest: [String: Any]

    var assets: URL { dir.appendingPathComponent("assets", isDirectory: true) } // no disk check: grids ask per tile, per frame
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
        let dir = dataDirectoryPath(for: name)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    /// As dataDirectory(for:), without creating it.
    static func dataDirectoryPath(for name: String) -> URL {
        let isolated = Settings.directory.standardizedFileURL.path != supportRoot.standardizedFileURL.path
        return (isolated ? Settings.directory.appendingPathComponent("extensions") : installDirectory).appendingPathComponent(name)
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
                guard ["view", "no-view", "menu-bar"].contains(mode), fm.fileExists(atPath: dir.appendingPathComponent(cmd + ".js").path) else { return nil }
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

    // MARK: State (state.json: small string values the palette keeps per extension)

    static func stateFile(_ name: String) -> URL { dataDirectory(for: name).appendingPathComponent("state.json") }

    static func state(_ name: String) -> [String: String] {
        (try? Data(contentsOf: stateFile(name))).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: String] } ?? [:]
    }

    static func setState(_ name: String, _ key: String, _ value: String?) {
        var state = state(name)
        state[key] = value
        try? JSONSerialization.data(withJSONObject: state, options: [.sortedKeys]).write(to: stateFile(name), options: .atomic)
    }

    private static var iconCache: [String: NSImage] = [:]

    /// The command's icon (or the extension's) from its assets folder.
    /// Loads every command icon off the main thread (they're large PNGs; thumbnailing ~30 of them on the
    /// first keystroke that shows them cost up to 50 ms).
    static func prewarmIcons() {
        // Each command's icon, and each extension's own ("ext:<name>", Settings → Extensions).
        let jobs: [(String, URL?)] = installed.flatMap { ext in
            [("ext:" + ext.name, ext.icon.map { ext.assets.appendingPathComponent($0) })]
                + ext.commands.map { cmd in (action(ext, cmd), (cmd.icon ?? ext.icon).map { ext.assets.appendingPathComponent($0) }) }
        }.filter { iconCache[$0.0] == nil }
        guard !jobs.isEmpty else { return }
        DispatchQueue.global(qos: .utility).async {
            var done: [(String, NSImage)] = []
            for (action, file) in jobs {
                autoreleasepool { if let file, let image = NSImage(contentsOf: file) { done.append((action, Icons.thumbnail(image))) } }
            }
            DispatchQueue.main.async { for (a, i) in done where iconCache[a] == nil { iconCache[a] = i } }
        }
    }

    /// The icon file behind an icon key: "ext:<name>" is the extension's own icon, "ext:<name>/<command>" a command's.
    private static func iconFile(_ key: String) -> URL? {
        let parts = key.dropFirst(4).split(separator: "/", maxSplits: 1).map(String.init)
        guard let ext = installed.first(where: { $0.name == parts.first }) else { return nil }
        let cmd = parts.count > 1 ? ext.commands.first { $0.name == parts[1] } : nil
        return (cmd?.icon ?? ext.icon).map { ext.assets.appendingPathComponent($0) }
    }

    /// Only what's already decoded: never touches the disk (for table cells).
    static func cachedIcon(_ key: String) -> NSImage? { iconCache[key] }

    private static var iconWaiters: [String: [(NSImage?) -> Void]] = [:]

    /// Decodes and thumbnails the icon off the main thread, then calls back on the main thread.
    /// Larger sizes (the detail pane's 40 pt) are cached under their own key.
    static func loadIcon(_ key: String, points: CGFloat = Icons.size, _ done: @escaping (NSImage?) -> Void) {
        let cacheKey = points == Icons.size ? key : key + "@\(Int(points))"
        if let hit = iconCache[cacheKey] { done(hit); return }
        if iconWaiters[cacheKey] != nil { iconWaiters[cacheKey]?.append(done); return }
        iconWaiters[cacheKey] = [done]
        let file = iconFile(key)
        DispatchQueue.global(qos: .userInitiated).async {
            let image = autoreleasepool { file.flatMap { NSImage(contentsOf: $0) }.map { Icons.thumbnail($0, points: points) } }
            DispatchQueue.main.async {
                let result = image ?? Icons.symbol("puzzlepiece.extension")
                iconCache[cacheKey] = result
                for waiter in iconWaiters.removeValue(forKey: cacheKey) ?? [] { waiter(result) }
            }
        }
    }

    static func cachedIcon(_ key: String, points: CGFloat) -> NSImage? { iconCache[points == Icons.size ? key : key + "@\(Int(points))"] }

    /// Forgets an extension's decoded icons (after an update or uninstall).
    static func forgetIcons(_ name: String) {
        for key in iconCache.keys where key == "ext:" + name || key.hasPrefix("ext:\(name)/") || key.hasPrefix("ext:\(name)@") { iconCache[key] = nil }
    }

    /// extensions.lock.json: source commit, bundle hashes and capability scan per extension.
    static func lock() -> [String: [String: Any]] {
        let file = installDirectory.appendingPathComponent("extensions.lock.json")
        guard let data = try? Data(contentsOf: file), let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return [:] }
        return json["extensions"] as? [String: [String: Any]] ?? [:]
    }

    static func icon(for action: String) -> NSImage? {
        if let hit = iconCache[action] { return hit }
        guard let (ext, cmd) = find(action) else { return Icons.symbol("puzzlepiece.extension") }
        let file = (cmd.icon ?? ext.icon).map { ext.assets.appendingPathComponent($0) }
        let image = file.flatMap { NSImage(contentsOf: $0) }.map { Icons.thumbnail($0) } ?? Icons.symbol("puzzlepiece.extension")
        iconCache[action] = image
        return image
    }

    // MARK: Preferences

    /// Where preference values are stored: extensions/<name>/preferences.json, owner-only (0600).
    /// Passwords are stored there too, never in the Keychain. Test runs use the isolated data folder.
    static func preferencesFile(_ ext: InstalledExtension) -> URL {
        dataDirectory(for: ext.name).appendingPathComponent("preferences.json")
    }

    /// The preferences a command can read: the extension's own, then the command's (manifest order).
    static func declaredPreferences(_ ext: InstalledExtension, _ command: ExtensionCommand?) -> [ExtPreference] {
        let own = (ext.manifest["preferences"] as? [[String: Any]] ?? []).compactMap { ExtPreference($0, command: nil) }
        let cmd = (command?.manifest["preferences"] as? [[String: Any]] ?? []).compactMap { ExtPreference($0, command: command?.name) }
        return own + cmd
    }

    static func storedPreferences(_ ext: InstalledExtension) -> [String: Any] {
        guard let data = try? Data(contentsOf: preferencesFile(ext)),
              let dict = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return [:] }
        return dict
    }

    /// Merges `values` into preferences.json. The file is created 0600 before any secret is written.
    @discardableResult
    static func savePreferences(_ ext: InstalledExtension, _ values: [String: Any]) -> Bool {
        var all = storedPreferences(ext)
        all.merge(values) { _, new in new }
        guard let data = try? JSONSerialization.data(withJSONObject: all, options: [.prettyPrinted, .sortedKeys]) else { return false }
        let file = preferencesFile(ext)
        let tmp = file.deletingLastPathComponent().appendingPathComponent(".preferences.json.\(getpid()).tmp")
        let fm = FileManager.default
        try? fm.removeItem(at: tmp)
        guard fm.createFile(atPath: tmp.path, contents: data, attributes: [.posixPermissions: 0o600]) else { return false }
        guard rename(tmp.path, file.path) == 0 else { try? fm.removeItem(at: tmp); return false }
        return true
    }

    /// A command's manifest `arguments` (Raycast shows them as inputs next to the command's name).
    static func declaredArguments(_ command: ExtensionCommand) -> [ExtPreference] {
        (command.manifest["arguments"] as? [[String: Any]] ?? []).compactMap { a in
            var json = a
            json["title"] = a["placeholder"] ?? a["name"]
            json["placeholder"] = nil
            if json["type"] as? String == "text" { json["type"] = "textfield" }
            return ExtPreference(json, command: command.name)
        }
    }

    /// Required arguments with no value in `given`.
    static func missingArguments(_ command: ExtensionCommand, _ given: [String: Any]) -> [String] {
        declaredArguments(command).filter { $0.required && !ExtPreference.hasValue(given[$0.name]) }.map(\.title)
    }

    /// Values for getPreferenceValues(): manifest defaults (extension + command level), overridden by
    /// preferences.json. Returns the titles of required preferences that have no value.
    static func preferences(_ ext: InstalledExtension, _ command: ExtensionCommand) -> (values: [String: Any], missing: [String]) {
        var values: [String: Any] = [:]
        let declared = declaredPreferences(ext, command)
        for p in declared { if let v = p.initialValue { values[p.name] = v } }
        values.merge(storedPreferences(ext)) { _, new in new }
        let missing = declared.filter { $0.required && !$0.hasValue(values[$0.name]) }.map(\.title)
        return (values, missing)
    }
}

/// One manifest preference (Raycast's `preferences` array, extension or command level).
struct ExtPreference {
    let name: String
    let title: String
    let description: String
    let type: String // textfield | password | checkbox | dropdown | appPicker | file | directory
    let required: Bool
    let defaultValue: Any?
    let placeholder: String?
    let label: String? // a checkbox's text
    let options: [(title: String, value: String)]
    let command: String? // nil: shared by the whole extension

    init?(_ json: [String: Any], command: String?) {
        guard let name = json["name"] as? String else { return nil }
        self.name = name
        title = json["title"] as? String ?? json["label"] as? String ?? name
        description = json["description"] as? String ?? ""
        type = json["type"] as? String ?? "textfield"
        required = json["required"] as? Bool ?? false
        defaultValue = json["default"] ?? json["defaultValue"]
        placeholder = json["placeholder"] as? String
        label = json["label"] as? String
        options = (json["data"] as? [[String: Any]] ?? []).compactMap { d in
            guard let v = d["value"] as? String ?? (d["value"] as? NSNumber)?.stringValue else { return nil }
            return (d["title"] as? String ?? v, v)
        }
        self.command = command
    }

    /// The value before the user sets one: the manifest default, false for checkboxes, the first
    /// option for dropdowns, "" for optional text (required text stays missing).
    var initialValue: Any? {
        if let d = defaultValue { return d }
        switch type {
        case "checkbox": return false
        case "dropdown": return options.first?.value ?? (required ? nil : "")
        default: return required ? nil : ""
        }
    }

    func hasValue(_ v: Any?) -> Bool {
        guard let v, !(v is NSNull) else { return false }
        if let s = v as? String { return !s.isEmpty }
        return true
    }
}
