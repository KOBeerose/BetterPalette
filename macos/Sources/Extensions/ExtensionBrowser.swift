// Raycast's BrowserExtension API (https://developers.raycast.com/api-reference/browser-extension),
// answered by the host over Apple Events instead of a browser extension:
//
//   BP/browserTabs {}                                  → [{id, title, url, active}]
//   BP/browserContent {tabId?, format?, cssSelector?}  → string ("markdown" by default)
//
// - Browsers: Safari (and Technology Preview), Chrome, Arc, Edge, Brave, Vivaldi, Chromium. Only one
//   that's already running is asked (never launched): the app you came from if it's a browser, else
//   the one with the frontmost window.
// - getTabs reads titles, URLs and which tab is active in each window (front window first), in three
//   Apple Events per window. Chrome-family incognito windows are skipped.
// - getContent runs a small script in the tab (`execute javascript` / `do JavaScript`): the text,
//   the HTML, or a reader-style Markdown of the main content; `cssSelector` narrows it to one element.
//   That needs the browser's "Allow JavaScript from Apple Events", which is off by default; the error
//   says where to turn it on. macOS asks once (Automation) before BetterPalette may control a browser.
// - Privacy: only when an extension whose install-time scan found `BrowserExtension` calls it; nothing
//   is cached or logged beyond the method name. Tab ids are small numbers kept in memory for the
//   app's session, so getContent({tabId}) finds the tab again.

import AppKit

enum ExtensionBrowser {
    enum Kind { case safari, chromium }

    static let supported: [String: Kind] = [
        "com.apple.Safari": .safari, "com.apple.SafariTechnologyPreview": .safari,
        "com.google.Chrome": .chromium, "com.google.Chrome.beta": .chromium, "com.google.Chrome.dev": .chromium, "com.google.Chrome.canary": .chromium,
        "company.thebrowser.Browser": .chromium, // Arc: the same scripting terms
        "com.microsoft.edgemac": .chromium, "com.microsoft.edgemac.Beta": .chromium, "com.microsoft.edgemac.Dev": .chromium, "com.microsoft.edgemac.Canary": .chromium,
        "com.brave.Browser": .chromium, "com.brave.Browser.beta": .chromium, "com.vivaldi.Vivaldi": .chromium, "org.chromium.Chromium": .chromium,
    ]

    struct Browser {
        let bundleID: String
        let name: String
        let kind: Kind
    }

    struct Tab {
        let key: String // Chromium: the tab's own id; Safari: "<window id>:<tab index>"
        let title: String
        let url: String
        let active: Bool
    }

    static func error(_ message: String) -> Error { NSError(domain: "bp.browser", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }

    private static let queue = DispatchQueue(label: "bp.ext.browser", qos: .userInitiated)

    // MARK: Requests (main queue in, `done` on the main queue)

    static func handle(_ method: String, _ params: [String: Any], sourceApp: NSRunningApplication?, done: @escaping (Result<Any?, Error>) -> Void) {
        if method == "BP/browserContent" {
            let format = params["format"] as? String ?? "markdown"
            guard ["markdown", "text", "html"].contains(format) else { return done(.failure(error("Unknown format \(format): use markdown, text or html"))) }
            if params["cssSelector"] is String && format == "markdown" { return done(.failure(error("A cssSelector works with the text and html formats, not markdown"))) }
        }
        if Settings.isTestRun && ProcessInfo.processInfo.environment["BP_TEST_REAL_BROWSER"] == nil { return done(fixture(method, params)) }
        guard let browser = pick(source: sourceApp) else {
            return done(.failure(error("No supported browser is running (Safari, Chrome, Arc, Edge, Brave, Vivaldi or Chromium)")))
        }
        queue.async {
            let result: Result<Any?, Error>
            do {
                switch method {
                case "BP/browserTabs":
                    result = .success(try tabs(browser).map { t in
                        ["id": number(browser, t.key), "title": t.title, "url": t.url, "active": t.active] as [String: Any]
                    })
                default:
                    let format = params["format"] as? String ?? "markdown"
                    let selector = params["cssSelector"] as? String
                    let tab = try (params["tabId"] as? NSNumber).map { try locate($0.intValue, default: browser) }
                    result = .success(try content(tab?.browser ?? browser, key: tab?.key, format: format, selector: selector))
                }
            } catch let e { result = .failure(e) }
            DispatchQueue.main.async { done(result) }
        }
    }

    /// The browser to ask: the app the command was opened from, else the running one whose window is frontmost.
    static func pick(source: NSRunningApplication?) -> Browser? {
        func browser(_ app: NSRunningApplication?) -> Browser? {
            guard let app, let id = app.bundleIdentifier, let kind = supported[id] else { return nil }
            return Browser(bundleID: id, name: app.localizedName ?? id, kind: kind)
        }
        if let b = browser(source) { return b }
        let running = NSWorkspace.shared.runningApplications.filter { $0.bundleIdentifier.map { supported[$0] != nil } ?? false }
        guard !running.isEmpty else { return nil }
        let order = (CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? [])
            .filter { ($0[kCGWindowLayer as String] as? Int) == 0 }.compactMap { $0[kCGWindowOwnerPID as String] as? pid_t }
        let front = order.lazy.compactMap { pid in running.first { $0.processIdentifier == pid } }.first
        return browser(front ?? running.first)
    }

    // MARK: Session tab ids (in memory only)

    private static var ids: [String: Int] = [:]
    private static var keys: [Int: (bundleID: String, key: String)] = [:]
    private static let lock = NSLock()

    static func number(_ browser: Browser, _ key: String) -> Int {
        lock.withLock {
            let k = browser.bundleID + "|" + key
            if let n = ids[k] { return n }
            let n = ids.count + 1
            ids[k] = n
            keys[n] = (browser.bundleID, key)
            return n
        }
    }

    private static func locate(_ id: Int, default browser: Browser) throws -> (browser: Browser, key: String) {
        guard let entry = lock.withLock({ keys[id] }), let kind = supported[entry.bundleID] else { throw error("No tab with id \(id)") }
        let name = NSRunningApplication.runningApplications(withBundleIdentifier: entry.bundleID).first?.localizedName ?? browser.name
        return (Browser(bundleID: entry.bundleID, name: name, kind: kind), entry.key)
    }

    // MARK: Apple Events

    static func tabs(_ browser: Browser) throws -> [Tab] {
        let source: String
        switch browser.kind {
        case .chromium:
            source = """
                tell application id "\(browser.bundleID)"
                  set out to {}
                  repeat with w in windows
                    set private to false
                    try
                      if (mode of w) is "incognito" then set private to true
                    end try
                    try
                      if (incognito of w) then set private to true
                    end try
                    if not private then
                      set end of out to {id of tabs of w, title of tabs of w, URL of tabs of w, (id of active tab of w)}
                    end if
                  end repeat
                  return out
                end tell
                """
        case .safari:
            source = """
                tell application id "\(browser.bundleID)"
                  set out to {}
                  repeat with w in windows
                    try
                      set end of out to {id of w, name of tabs of w, URL of tabs of w, index of current tab of w}
                    end try
                  end repeat
                  return out
                end tell
                """
        }
        let windows = try run(source, browser)
        var out: [Tab] = []
        for w in items(windows) {
            let parts = items(w)
            guard parts.count == 4 else { continue }
            let titles = items(parts[1]).map { $0.stringValue ?? "" }, urls = items(parts[2]).map { $0.stringValue ?? "" }
            switch browser.kind {
            case .chromium:
                let tabIDs = items(parts[0]).map { $0.stringValue ?? "" }, active = parts[3].stringValue
                for (i, id) in tabIDs.enumerated() {
                    out.append(Tab(key: id, title: titles.indices.contains(i) ? titles[i] : "", url: urls.indices.contains(i) ? urls[i] : "", active: id == active))
                }
            case .safari:
                let window = parts[0].stringValue ?? "0", current = Int(parts[3].int32Value)
                for i in 0..<max(titles.count, urls.count) {
                    out.append(Tab(key: "\(window):\(i + 1)", title: titles.indices.contains(i) ? titles[i] : "", url: urls.indices.contains(i) ? urls[i] : "", active: i + 1 == current))
                }
            }
        }
        return out
    }

    /// The page script's result, in `key`'s tab or the front window's active tab.
    static func content(_ browser: Browser, key: String?, format: String, selector: String?) throws -> String {
        guard ["markdown", "text", "html"].contains(format) else { throw error("Unknown format \(format): use markdown, text or html") }
        if selector != nil && format == "markdown" { throw error("A cssSelector works with the text and html formats, not markdown") }
        let js = applescriptString(pageScript(format: format, selector: selector))
        let source: String
        switch (browser.kind, key) {
        case (.chromium, nil):
            source = "tell application id \"\(browser.bundleID)\" to tell active tab of front window to execute javascript \(js)"
        case (.chromium, let key?):
            source = """
                tell application id "\(browser.bundleID)"
                  repeat with w in windows
                    set ids to id of tabs of w
                    repeat with k from 1 to count of ids
                      if ((item k of ids) as text) is \(applescriptString(key)) then
                        tell tab k of w to set r to execute javascript \(js)
                        return r
                      end if
                    end repeat
                  end repeat
                  error "The tab was closed"
                end tell
                """
        case (.safari, nil):
            source = "tell application id \"\(browser.bundleID)\" to do JavaScript \(js) in current tab of front window"
        case (.safari, let key?):
            let parts = key.split(separator: ":")
            guard parts.count == 2, let window = Int(parts[0]), let index = Int(parts[1]) else { throw error("The tab was closed") }
            source = "tell application id \"\(browser.bundleID)\" to do JavaScript \(js) in tab \(index) of window id \(window)"
        }
        guard let text = try run(source, browser).stringValue else {
            throw error(selector.map { "No element matches \($0)" } ?? "The page returned nothing")
        }
        return text.count > 4_000_000 ? String(text.prefix(4_000_000)) : text
    }

    private static func run(_ source: String, _ browser: Browser) throws -> NSAppleEventDescriptor {
        var info: NSDictionary?
        guard let script = NSAppleScript(source: source) else { throw error("Couldn't prepare the script for \(browser.name)") }
        let result = script.executeAndReturnError(&info)
        if let info {
            throw error(explain(info[NSAppleScript.errorMessage] as? String ?? "", number: info[NSAppleScript.errorNumber] as? Int ?? 0, browser: browser))
        }
        return result
    }

    /// Turns Apple Events errors into what to do about them.
    static func explain(_ message: String, number: Int, browser: Browser) -> String {
        let m = message.lowercased()
        if number == -1743 || m.contains("not authorized") || m.contains("not allowed to send") {
            return "Allow BetterPalette to control \(browser.name) in System Settings → Privacy & Security → Automation"
        }
        if m.contains("javascript") && (m.contains("apple events") || m.contains("turned off") || m.contains("allow javascript")) {
            switch browser.kind {
            case .safari:
                return "Reading the page needs Safari's Allow JavaScript from Apple Events: turn on Settings → Advanced → Show features for web developers, then Develop → Developer Settings… → Allow JavaScript from Apple Events"
            case .chromium:
                return "Reading the page needs \(browser.name)'s Allow JavaScript from Apple Events: View → Developer → Allow JavaScript from Apple Events"
            }
        }
        if number == -1728 || m.contains("can’t get") || m.contains("can't get") { return "\(browser.name) has no open window" }
        return "\(browser.name): \(message.isEmpty ? "error \(number)" : message)"
    }

    private static func items(_ d: NSAppleEventDescriptor) -> [NSAppleEventDescriptor] {
        d.numberOfItems > 0 ? (1...d.numberOfItems).compactMap { d.atIndex($0) } : []
    }

    static func applescriptString(_ s: String) -> String {
        "\"" + s.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
    }

    // MARK: The page script

    /// One expression, run in the page: text, HTML, or reader-style Markdown of the main content.
    static func pageScript(format: String, selector: String?) -> String {
        let sel = selector.flatMap { try? JSONSerialization.data(withJSONObject: [$0]) }.flatMap { String(data: $0, encoding: .utf8) }.map { String($0.dropFirst().dropLast()) } ?? "null"
        return "(" + markdownFunction.split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.joined(separator: " ") + ")(\(sel), '\(format)')"
    }

    private static let markdownFunction = #"""
        function (sel, fmt) {
          var picked = sel ? document.querySelector(sel) : null;
          if (sel && !picked) return null;
          if (fmt === 'html') return (picked || document.documentElement).outerHTML;
          if (fmt === 'text') return (picked || document.body).innerText;
          var root = document.querySelector('article') || document.querySelector('main') || document.querySelector('[role=main]') || document.body;
          var skip = {SCRIPT: 1, STYLE: 1, NOSCRIPT: 1, NAV: 1, FOOTER: 1, ASIDE: 1, FORM: 1, BUTTON: 1, svg: 1, SVG: 1, IFRAME: 1, TEMPLATE: 1};
          var blocks = 'P,DIV,SECTION,ARTICLE,MAIN,HEADER,H1,H2,H3,H4,H5,H6,UL,OL,LI,PRE,TABLE,BLOCKQUOTE,FIGURE,HR,DL';
          function hidden(c) { return skip[c.tagName] || c.hidden || c.getAttribute('aria-hidden') === 'true'; }
          function inline(n) {
            var s = '';
            n.childNodes.forEach(function (c) {
              if (c.nodeType === 3) { s += c.textContent.replace(/\s+/g, ' '); return; }
              if (c.nodeType !== 1 || hidden(c)) return;
              var t = c.tagName, inner = inline(c).trim();
              if (t === 'A' && c.href && inner) s += '[' + inner + '](' + c.href + ')';
              else if ((t === 'STRONG' || t === 'B') && inner) s += '**' + inner + '** ';
              else if ((t === 'EM' || t === 'I') && inner) s += '_' + inner + '_ ';
              else if (t === 'CODE') s += '`' + c.textContent + '`';
              else if (t === 'BR') s += '\n';
              else if (t === 'IMG') s += c.alt ? '![' + c.alt + '](' + c.src + ')' : '';
              else s += ' ' + inner + ' ';
            });
            return s.replace(/ +/g, ' ');
          }
          var out = [];
          function block(n, depth) {
            n.childNodes.forEach(function (c) {
              if (c.nodeType === 3) { var x = c.textContent.trim(); if (x) out.push(x); return; }
              if (c.nodeType !== 1 || hidden(c)) return;
              var t = c.tagName;
              if (/^H[1-6]$/.test(t)) { var h = inline(c).trim(); if (h) out.push('#'.repeat(+t[1]) + ' ' + h); }
              else if (t === 'PRE') out.push('```\n' + c.textContent.replace(/\n$/, '') + '\n```');
              else if (t === 'BLOCKQUOTE') out.push('> ' + inline(c).trim().replace(/\n/g, '\n> '));
              else if (t === 'UL' || t === 'OL') {
                var i = 0, items = [];
                Array.prototype.forEach.call(c.children, function (li) { if (li.tagName !== 'LI') return; i++; items.push('  '.repeat(depth) + (t === 'OL' ? i + '. ' : '- ') + inline(li).trim()); });
                if (items.length) out.push(items.join('\n'));
              }
              else if (t === 'HR') out.push('---');
              else if (t === 'IMG') { if (c.src) out.push('![' + (c.alt || '') + '](' + c.src + ')'); }
              else if (t === 'TABLE') {
                var rows = Array.prototype.map.call(c.querySelectorAll('tr'), function (tr) { return '| ' + Array.prototype.map.call(tr.children, function (td) { return inline(td).trim().replace(/\|/g, '\\|'); }).join(' | ') + ' |'; });
                if (rows.length) { rows.splice(1, 0, rows[0].replace(/[^|]+/g, ' --- ')); out.push(rows.join('\n')); }
              }
              else if (c.querySelector(blocks)) block(c, depth);
              else { var p = inline(c).trim(); if (p) out.push(p); }
            });
          }
          block(root, 0);
          if (!root.querySelector('h1') && document.title) out.unshift('# ' + document.title);
          return out.join('\n\n');
        }
        """#

    // MARK: Test fixture

    /// Test runs: two tabs and a canned page, so extensions run their real code without a browser.
    /// BP_TEST_REAL_BROWSER=1 asks the real one (macOS shows its Automation prompt the first time).
    private static func fixture(_ method: String, _ params: [String: Any]) -> Result<Any?, Error> {
        let browser = Browser(bundleID: "com.apple.Safari", name: "Safari", kind: .safari)
        let tabs = [Tab(key: "1:1", title: "BetterPalette Test Page", url: "https://example.com/bp-test", active: true),
                    Tab(key: "1:2", title: "Second Tab", url: "https://example.org/second", active: false)]
        if method == "BP/browserTabs" {
            return .success(tabs.map { ["id": number(browser, $0.key), "title": $0.title, "url": $0.url, "active": $0.active] as [String: Any] })
        }
        let format = params["format"] as? String ?? "markdown"
        let pages = ["markdown": "# BetterPalette Test Page\n\nHello from the **test page**.", "text": "BetterPalette Test Page\nHello from the test page.",
                     "html": "<html><head><title>BetterPalette Test Page</title></head><body><h1>BetterPalette Test Page</h1><p>Hello from the <b>test page</b>.</p></body></html>"]
        guard let page = pages[format] else { return .failure(error("Unknown format \(format): use markdown, text or html")) }
        if let id = params["tabId"] as? NSNumber, (try? locate(id.intValue, default: browser)) == nil { return .failure(error("No tab with id \(id)")) }
        return .success(page)
    }
}
