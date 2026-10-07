// The front tab of the browser in front, for "Create Quicklink from Browser Tab" (ROADMAP 5.9; Windows:
// BrowserTab.cs, which reads the address bar with UI Automation).
//   Safari and the Chromium family (Chrome, Arc, Edge, Brave, Vivaldi, Chromium): one Apple Event,
//     `{URL, title} of active tab of front window` (Safari: `current tab`), the same scripting terms as
//     ExtensionBrowser.swift. The first time, macOS asks once (Automation) whether BetterPalette may
//     control that browser; until it's allowed the HUD says where to turn it on.
//   Firefox and its forks (no AppleScript): the Accessibility API, read only. The address bar's value is
//     read, never set; the window is never focused, clicked or typed into. The walk is breadth-first
//     from the window, never goes into the page (an AXWebArea), and stops after a few hundred elements
//     or when its time is up.
// Only when the command runs, off the main thread; nothing is cached or logged. Headless test runs never
// ask a browser (no Automation prompt): the palette's self-test hands in a made-up tab.
// Browsers may hide "https://" in the bar, so a bare host gets it back (http for localhost and private addresses).

import AppKit
import ApplicationServices

enum BrowserTab {
    struct Page: Equatable {
        let url: String
        let title: String
    }

    /// Firefox and its forks: read through the Accessibility API.
    static let gecko: Set<String> = [
        "org.mozilla.firefox", "org.mozilla.firefoxdeveloperedition", "org.mozilla.nightly", "org.mozilla.firefoxbeta",
        "app.zen-browser.zen", "io.gitlab.librewolf-community", "net.waterfox.waterfox", "org.torproject.torbrowser",
    ]

    static func isBrowser(_ bundleID: String?) -> Bool {
        guard let id = bundleID else { return false }
        return ExtensionBrowser.supported[id] != nil || gecko.contains(id)
    }

    static let names = "Safari, Chrome, Arc, Edge, Brave or Firefox"

    /// The one Apple Event that reads the front tab: {URL, title}, or {"", ""} without a window.
    static func script(bundleID: String, kind: ExtensionBrowser.Kind) -> String {
        let tab = kind == .safari ? "current tab" : "active tab"
        let title = kind == .safari ? "name" : "title"
        return """
            tell application id "\(bundleID)"
              if (count of windows) = 0 then return {"", ""}
              set t to \(tab) of front window
              return {URL of t, \(title) of t}
            end tell
            """
    }

    private static let queue = DispatchQueue(label: "bp.browser-tab", qos: .userInitiated)

    /// Reads the front tab of `app`; `done` on the main queue with the page or why there's none.
    static func read(_ app: NSRunningApplication, done: @escaping (Result<Page, Error>) -> Void) {
        guard let id = app.bundleIdentifier, isBrowser(id) else { return done(.failure(ExtensionBrowser.error("The app in front isn't a browser"))) }
        guard !Settings.isTestRun else { return done(.failure(ExtensionBrowser.error("Test runs never ask a browser"))) }
        let name = app.localizedName ?? id
        let pid = app.processIdentifier
        queue.async {
            let result: Result<Page, Error>
            if let kind = ExtensionBrowser.supported[id] {
                result = viaAppleScript(ExtensionBrowser.Browser(bundleID: id, name: name, kind: kind))
            } else {
                result = viaAccessibility(pid: pid, name: name, deadline: Date().addingTimeInterval(1.5))
            }
            DispatchQueue.main.async { done(result) }
        }
    }

    private static func viaAppleScript(_ browser: ExtensionBrowser.Browser) -> Result<Page, Error> {
        var info: NSDictionary?
        guard let script = NSAppleScript(source: script(bundleID: browser.bundleID, kind: browser.kind)) else { return .failure(ExtensionBrowser.error("Couldn't ask \(browser.name)")) }
        let out = script.executeAndReturnError(&info)
        if let info {
            return .failure(ExtensionBrowser.error(ExtensionBrowser.explain(info[NSAppleScript.errorMessage] as? String ?? "", number: info[NSAppleScript.errorNumber] as? Int ?? 0, browser: browser)))
        }
        let raw = out.numberOfItems >= 2 ? (out.atIndex(1)?.stringValue ?? "") : ""
        let title = out.numberOfItems >= 2 ? (out.atIndex(2)?.stringValue ?? "") : ""
        guard let url = normalizeURL(raw) else { return .failure(ExtensionBrowser.error(raw.isEmpty ? "\(browser.name) has no open tab" : "No web page in that tab")) }
        let clean = cleanTitle(title)
        return .success(Page(url: url, title: clean.isEmpty ? hostName(url) : clean))
    }

    // MARK: Accessibility (Firefox)

    /// What the walk knows about an element.
    struct Node: Equatable {
        var role = "", domID = "", identifier = "", label = ""
    }

    static func isAddressBar(_ n: Node) -> Bool {
        guard n.role == "AXTextField" || n.role == "AXComboBox" else { return false }
        let label = n.label.lowercased()
        return n.domID == "urlbar-input" || n.identifier == "urlbar-input" || label.hasPrefix("search or enter address") || label.hasPrefix("address and search bar")
    }

    /// Breadth-first from `root` to the address bar: pages (AXWebArea) are never entered, at most `budget`
    /// elements are looked at, `expired` stops it.
    static func findAddressBar<T>(_ root: T, children: (T) -> [T], describe: (T) -> Node, budget: Int = 500, maxDepth: Int = 14, expired: () -> Bool = { false }) -> T? {
        var level = [root], left = budget
        for _ in 0..<maxDepth where !level.isEmpty {
            var next: [T] = []
            for parent in level {
                for child in children(parent) {
                    left -= 1
                    if left < 0 || expired() { return nil }
                    let node = describe(child)
                    if isAddressBar(node) { return child }
                    if node.role != "AXWebArea" { next.append(child) }
                }
            }
            level = next
        }
        return nil
    }

    private static func viaAccessibility(pid: pid_t, name: String, deadline: Date) -> Result<Page, Error> {
        guard AXIsProcessTrusted() else { return .failure(ExtensionBrowser.error("Reading \(name)'s address bar needs BetterPalette in Privacy & Security → Accessibility")) }
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 1)
        func value(_ e: AXUIElement, _ attribute: String) -> AnyObject? {
            var v: AnyObject?
            return AXUIElementCopyAttributeValue(e, attribute as CFString, &v) == .success ? v : nil
        }
        guard let raw = value(app, kAXFocusedWindowAttribute) ?? value(app, kAXMainWindowAttribute), CFGetTypeID(raw) == AXUIElementGetTypeID() else {
            return .failure(ExtensionBrowser.error("\(name) has no open window"))
        }
        let window = raw as! AXUIElement
        let bar = findAddressBar(window, children: { (value($0, kAXChildrenAttribute) as? [AXUIElement]) ?? [] }, describe: { e in
            Node(role: value(e, kAXRoleAttribute) as? String ?? "", domID: value(e, "AXDOMIdentifier") as? String ?? "",
                 identifier: value(e, kAXIdentifierAttribute) as? String ?? "", label: (value(e, kAXDescriptionAttribute) as? String) ?? (value(e, kAXTitleAttribute) as? String) ?? "")
        }, expired: { Date() > deadline })
        guard let bar else { return .failure(ExtensionBrowser.error(Date() > deadline ? "\(name) didn't answer in time" : "Couldn't find \(name)'s address bar")) }
        guard let url = normalizeURL(value(bar, kAXValueAttribute) as? String) else { return .failure(ExtensionBrowser.error("No web page in that tab")) }
        let title = cleanTitle(value(window, kAXTitleAttribute) as? String)
        return .success(Page(url: url, title: title.isEmpty ? hostName(url) : title))
    }

    // MARK: Addresses and titles (pure; Windows' rules and test cases)

    /// What's in the address bar as a link, or nil when it isn't one (a search being typed, a new tab, an internal page).
    static func normalizeURL(_ addressBar: String?) -> String? {
        let t = (addressBar ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.isEmpty, t.count <= 4000, !t.contains(where: \.isWhitespace) else { return nil }
        if t.contains("://") {
            guard let u = URLComponents(string: t), let scheme = u.scheme?.lowercased(), ["http", "https"].contains(scheme), !(u.host ?? "").isEmpty else { return nil }
            return t
        }
        // about:blank, chrome://…, mailto:… (a colon not followed by a port number).
        if let colon = t.firstIndex(of: ":"), !(t[t.index(after: colon)...].first?.isNumber ?? false) { return nil }
        let host = String(t.split(whereSeparator: { "/?#".contains($0) }).first ?? "")
        let name = String(host.split(separator: ":").first ?? "")
        let local = name.lowercased() == "localhost" || name.hasPrefix("127.") || name.hasPrefix("192.168.") || name.hasPrefix("10.") || name.lowercased().hasSuffix(".local")
        if !local && (!name.contains(".") || name.hasPrefix(".") || name.hasSuffix(".")) { return nil }
        let url = (local ? "http://" : "https://") + t
        return URLComponents(string: url)?.host == nil ? nil : url
    }

    private static let browserSuffix = try! NSRegularExpression(pattern: #"\s+[-—–]\s+(?:(?:Personal|Work|InPrivate|Profile \d+)\s+[-—–]\s+)?(?:Microsoft Edge|Google Chrome|Chromium|Brave|Vivaldi|Arc|Safari|Mozilla Firefox(?: Private Browsing)?|Firefox|LibreWolf|Waterfox|Zen Browser|Zen)\s*$"#)
    private static let morePages = try! NSRegularExpression(pattern: #"\s+and \d+ more pages?$"#)

    /// The page's title from the window's: without " — Mozilla Firefox", " - Google Chrome", " - Personal - Microsoft Edge".
    static func cleanTitle(_ windowTitle: String?) -> String {
        var t = (windowTitle ?? "").replacingOccurrences(of: "\u{200B}", with: "").trimmingCharacters(in: .whitespaces)
        for re in [browserSuffix, morePages] {
            t = re.stringByReplacingMatches(in: t, range: NSRange(t.startIndex..., in: t), withTemplate: "")
        }
        return t.trimmingCharacters(in: .whitespaces)
    }

    /// A name for a link when the page has no title: its host without "www.".
    static func hostName(_ url: String) -> String {
        guard let host = URLComponents(string: url)?.host, !host.isEmpty else { return url }
        return host.lowercased().hasPrefix("www.") ? String(host.dropFirst(4)) : host
    }
}
