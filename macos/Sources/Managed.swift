// Managed settings for a company rollout: IT installs a configuration profile (Jamf, Kandji, Intune…)
// for the preference domain dev.kobetools.betterpalette, and macOS puts it in /Library/Managed Preferences.
// UserDefaults.standard reflects those values; only keys macOS reports as forced (objectIsForced) count,
// so `defaults write` by the user changes nothing. Keys and a sample profile: docs/managed/ and
// docs/manual/reference/managed-settings.md.
//
// The policy is read once at launch. It's laid over the user's settings in memory (Settings.swift),
// never written to settings.json: remove the profile and the user's own choices come back. It's also
// checked where each feature runs (AI requests, clipboard capture and cleanup, extension launch and
// install, MCP servers), so a value changed some other way still can't get past it.
//
// Tests never install a profile: BP_MANAGED_JSON points at a JSON file with the same keys. It's honoured
// only in headless test runs (which then ignore any real profile) or with BP_HOME set (where a real
// profile still wins key by key).

import Foundation

struct ManagedPolicy: Equatable {
    var aiEnabled: Bool?
    /// Providers the user may pick ("none" is always allowed). nil = any.
    var aiAllowedProviders: [AIProvider]?
    var aiProvider: AIProvider?
    var aiBaseURL: String?
    var aiModel: String?
    var clipboardHistoryEnabled: Bool?
    /// Retention cap in days (unpinned items).
    var clipboardMaxDays: Int?
    /// Added to the user's ignore list; the user can't remove them.
    var clipboardIgnoredApps: [String] = []
    var extensionsEnabled: Bool?
    /// Extension names (the folder / package.json name) allowed to run and be installed. nil = any.
    var extensionAllowList: [String]?
    var extensionSandboxRequired: Bool?
    var mcpEnabled: Bool?
    /// Command lines MCP servers may run ("npx -y @modelcontextprotocol/server-github"), or remote servers' URLs
    /// ("https://mcp.example.com/*"); a trailing * matches any rest. nil = any.
    var allowedMCPServers: [String]?
    /// Where the values came from: "profile", "BP_MANAGED_JSON", or both.
    var source = ""

    static let domain = "dev.kobetools.betterpalette"
    static let keys = ["AIEnabled", "AIAllowedProviders", "AIProvider", "AIBaseURL", "AIModel", "ClipboardHistoryEnabled", "ClipboardMaxDays",
                       "ClipboardIgnoredApps", "ExtensionsEnabled", "ExtensionAllowList", "ExtensionSandboxRequired", "MCPEnabled", "AllowedMCPServers"]
    static let note = "Managed by your organization"

    var isActive: Bool { self != ManagedPolicy(source: source) }

    /// Values by key; unknown keys and wrong types are ignored (and logged).
    init(_ values: [String: Any] = [:], source: String = "") {
        self.source = source
        func bool(_ k: String) -> Bool? { (values[k] as? NSNumber)?.boolValue }
        func strings(_ k: String) -> [String]? {
            guard let raw = values[k] else { return nil }
            if let list = raw as? [String] { return list.map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty } }
            if let one = raw as? String { return one.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty } }
            return nil
        }
        func string(_ k: String) -> String? { (values[k] as? String).map { $0.trimmingCharacters(in: .whitespaces) }.flatMap { $0.isEmpty ? nil : $0 } }
        aiEnabled = bool("AIEnabled")
        aiAllowedProviders = strings("AIAllowedProviders")?.compactMap { AIProvider(rawValue: $0.lowercased()) }.filter { $0 != .none }
        aiProvider = string("AIProvider").flatMap { AIProvider(rawValue: $0.lowercased()) }
        aiBaseURL = string("AIBaseURL")
        aiModel = string("AIModel")
        clipboardHistoryEnabled = bool("ClipboardHistoryEnabled")
        clipboardMaxDays = ((values["ClipboardMaxDays"] as? NSNumber)?.intValue).flatMap { $0 >= 1 ? $0 : nil }
        clipboardIgnoredApps = strings("ClipboardIgnoredApps") ?? []
        extensionsEnabled = bool("ExtensionsEnabled")
        extensionAllowList = strings("ExtensionAllowList")
        extensionSandboxRequired = bool("ExtensionSandboxRequired")
        mcpEnabled = bool("MCPEnabled")
        allowedMCPServers = strings("AllowedMCPServers")
        for k in values.keys where !Self.keys.contains(k) && !k.hasPrefix("Payload") {
            NSLog("BetterPalette: managed setting \(k) isn't one BetterPalette knows; ignored")
        }
    }

    // MARK: Loading

    static let shared: ManagedPolicy = load()

    static func load(environment env: [String: String] = ProcessInfo.processInfo.environment, defaults: UserDefaults = .standard) -> ManagedPolicy {
        var values: [String: Any] = [:]
        var sources: [String] = []
        let overrideAllowed = Settings.isTestRun || env["BP_HOME"] != nil
        if overrideAllowed, let path = env["BP_MANAGED_JSON"], !path.isEmpty {
            if let data = FileManager.default.contents(atPath: path), let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                values = json
                sources.append("BP_MANAGED_JSON")
            } else {
                NSLog("BetterPalette: BP_MANAGED_JSON \(path) isn't a JSON object; ignored")
            }
        }
        // Headless test runs never see a real profile: their results must not depend on the Mac they run on.
        if !Settings.isTestRun {
            var forced: [String: Any] = [:]
            for k in keys where defaults.objectIsForced(forKey: k) { forced[k] = defaults.object(forKey: k) }
            if !forced.isEmpty { values.merge(forced) { _, profile in profile }; sources.append("profile") }
        }
        let policy = ManagedPolicy(values, source: sources.joined(separator: " + "))
        if policy.isActive { NSLog("BetterPalette: managed settings from \(policy.source): \(policy.summary)") }
        return policy
    }

    /// One line for logs and the About page.
    var summary: String {
        var parts: [String] = []
        if let v = aiEnabled { parts.append("AI \(v ? "on" : "off")") }
        if let v = aiAllowedProviders { parts.append("AI providers: \(v.map(\.rawValue).joined(separator: ", "))") }
        if let v = aiProvider { parts.append("AI provider: \(v.rawValue)") }
        if aiBaseURL != nil { parts.append("AI base URL") }
        if aiModel != nil { parts.append("AI model") }
        if let v = clipboardHistoryEnabled { parts.append("clipboard \(v ? "on" : "off")") }
        if let v = clipboardMaxDays { parts.append("clipboard ≤ \(v) days") }
        if !clipboardIgnoredApps.isEmpty { parts.append("\(clipboardIgnoredApps.count) ignored app\(clipboardIgnoredApps.count == 1 ? "" : "s")") }
        if let v = extensionsEnabled { parts.append("extensions \(v ? "on" : "off")") }
        if let v = extensionAllowList { parts.append("\(v.count) allowed extension\(v.count == 1 ? "" : "s")") }
        if extensionSandboxRequired == true { parts.append("sandbox required") }
        if let v = mcpEnabled { parts.append("MCP \(v ? "on" : "off")") }
        if let v = allowedMCPServers { parts.append("\(v.count) allowed MCP server\(v.count == 1 ? "" : "s")") }
        return parts.joined(separator: " · ")
    }

    // MARK: Settings overlay

    /// Lays the policy over the user's settings (idempotent). Settings keeps the user's own values for the file.
    func apply(to d: inout SettingsData) {
        if aiEnabled == false {
            d.aiProvider = .none
        } else if let p = aiProvider, allowsProvider(p) {
            d.aiProvider = p
        } else if !allowsProvider(d.aiProvider) {
            d.aiProvider = aiAllowedProviders?.first ?? .none
        }
        if let v = aiBaseURL { d.aiBaseURL = v }
        if let v = aiModel { d.aiModel = v }
        if let v = clipboardHistoryEnabled { d.clipboardHistory = v }
        if let cap = clipboardMaxDays {
            // The cap wins over "keep forever" too: forever becomes the cap itself (as on Windows).
            d.clipboardRetentionDays = d.clipboardKeepForever ? cap : min(d.clipboardRetentionDays, cap)
            d.clipboardKeepForever = false
        }
        if extensionSandboxRequired == true { d.sandboxExtensions = true }
    }

    /// The fields apply(to:) may change: Settings writes the user's own value back for these unless they changed it.
    static func preserveUserValues(_ out: inout SettingsData, user: inout SettingsData, managed: inout SettingsData) {
        func keep<T: Equatable>(_ kp: WritableKeyPath<SettingsData, T>) {
            if out[keyPath: kp] == managed[keyPath: kp] { out[keyPath: kp] = user[keyPath: kp] }
            else { user[keyPath: kp] = out[keyPath: kp]; managed[keyPath: kp] = out[keyPath: kp] } // the user's own change (not locked)
        }
        keep(\.aiProvider); keep(\.aiBaseURL); keep(\.aiModel); keep(\.clipboardHistory); keep(\.sandboxExtensions)
        // A number of days the user picked under the policy also ends their "keep forever" (the policy itself turns it off).
        let pickedDays = out.clipboardRetentionDays != managed.clipboardRetentionDays
        keep(\.clipboardRetentionDays)
        if pickedDays { user.clipboardKeepForever = out.clipboardKeepForever; managed.clipboardKeepForever = out.clipboardKeepForever }
        else { keep(\.clipboardKeepForever) }
    }

    // MARK: Locks (Settings window)

    var locksAIProvider: Bool { aiEnabled == false || aiProvider.map(allowsProvider) == true }
    var locksAIBaseURL: Bool { aiBaseURL != nil }
    var locksAIModel: Bool { aiModel != nil }
    var locksClipboardHistory: Bool { clipboardHistoryEnabled != nil }
    var locksSandbox: Bool { extensionSandboxRequired == true }

    // MARK: Checks where features run

    func allowsProvider(_ p: AIProvider) -> Bool {
        if p == .none { return true }
        if aiEnabled == false { return false }
        return aiAllowedProviders?.contains(p) ?? true
    }

    /// Why an AI request to `provider` must not be sent, or nil.
    func aiBlockReason(_ provider: AIProvider) -> String? {
        if aiEnabled == false { return "AI is turned off by your organization." }
        guard allowsProvider(provider) else {
            let allowed = (aiAllowedProviders ?? []).map(\.label).joined(separator: ", ")
            return "Your organization doesn't allow \(provider.label) for AI\(allowed.isEmpty ? "" : ". Allowed: \(allowed)")."
        }
        return nil
    }

    /// The endpoint and model a request must use, after the policy (forced base URL and model win).
    func aiEndpoint(base: String, model: String) -> (base: String, model: String) { (aiBaseURL ?? base, aiModel ?? model) }

    func ignoresClipboard(from bundle: String) -> Bool { clipboardIgnoredApps.contains(bundle) }
    /// Days unpinned items are kept, or nil for no age limit ("keep forever" with no cap): the cap always wins.
    func clipboardRetention(_ userDays: Int, forever: Bool = false) -> Int? {
        let mine: Int? = forever ? nil : max(1, userDays)
        guard let cap = clipboardMaxDays else { return mine }
        return max(1, mine.map { min($0, cap) } ?? cap)
    }

    /// Why extension `name` can't run or be installed, or nil.
    func extensionBlockReason(_ name: String) -> String? {
        if extensionsEnabled == false { return "Raycast extensions are turned off by your organization." }
        if let list = extensionAllowList, !list.contains(where: { $0.caseInsensitiveCompare(name) == .orderedSame }) {
            return "Your organization doesn't allow the “\(name)” extension. Ask IT to add it to the allow-list."
        }
        return nil
    }

    /// Why MCP server `config` must not start, or nil.
    func mcpBlockReason(_ config: MCPServerConfig) -> String? {
        if mcpEnabled == false { return "MCP servers are turned off by your organization." }
        guard let list = allowedMCPServers else { return nil }
        let line = config.commandLine // a remote server's URL, or the command and its arguments
        let ok = list.contains { pattern in
            pattern.hasSuffix("*") ? line.hasPrefix(String(pattern.dropLast())) : line == pattern
        }
        return ok ? nil : "Your organization doesn't allow the MCP server “\(config.name)” (\(line))."
    }
}
