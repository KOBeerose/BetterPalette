// Auto Quit: apps you pick quit by themselves after N minutes of not being used (not in front).
// Checked once a minute; "last used" comes from activation notifications. Apps still ask about
// unsaved documents, as with ⌘Q.

import AppKit

final class AutoQuit {
    static let shared = AutoQuit()
    private var lastActive: [String: Date] = [:]
    private var timer: Timer?

    func start() {
        guard timer == nil else { return }
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didDeactivateApplicationNotification, object: nil, queue: .main) { [weak self] note in
            if let id = (note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)?.bundleIdentifier { self?.lastActive[id] = Date() }
        }
        let t = Timer(timeInterval: 60, repeats: true) { [weak self] _ in self?.check() }
        t.tolerance = 10
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }

    /// Apps whose idle time passed their limit (pure, for the self-test).
    static func due(rules: [String: Double], lastActive: [String: Date], running: [(id: String, active: Bool)], now: Date) -> [String] {
        running.compactMap { app in
            guard !app.active, let minutes = rules[app.id], minutes > 0 else { return nil }
            let since = lastActive[app.id] ?? .distantPast
            return now.timeIntervalSince(since) >= minutes * 60 ? app.id : nil
        }
    }

    private func check() {
        let rules = Settings.shared.data.autoQuit
        guard !rules.isEmpty else { return }
        let apps = NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular && $0.bundleIdentifier != nil }
        // An app we've never seen deactivate counts from the moment we started watching.
        for app in apps where lastActive[app.bundleIdentifier!] == nil { lastActive[app.bundleIdentifier!] = Date() }
        let due = Self.due(rules: rules, lastActive: lastActive, running: apps.map { ($0.bundleIdentifier!, $0.isActive) }, now: Date())
        for app in apps where due.contains(app.bundleIdentifier!) { app.terminate() }
    }
}
