// `BetterPalette --selftest`: runs real queries through every index and prints the top hits,
// so behaviour can be checked without screen or input permissions.

import AppKit
import Carbon.HIToolbox
import QuartzCore
import Carbon.HIToolbox

extension Palette {
    func selfTestReport() -> [String: Any] {
        func top(_ index: CoreIndex, _ q: String, _ n: Int = 3) -> String {
            index.query(q, limit: 8).filter { $0.kind != .web }.prefix(n).map { "\($0.title) [\($0.subtitle)]" }.joined(separator: " | ")
        }
        var out: [String: Any] = ["indexed": indexSummary]
        // First, while the screenshot thumbnails asked for at launch (selfTestGridsStart) are still in memory.
        out["grids"] = selfTestGrids()
        AppStats.shared.start() // the grid check hid the palette, which stops the sampling
        out["emoji_extras"] = selfTestEmojiExtras()
        out["emoji_tones"] = SelfTest.emojiToneReport()
        out["screenshot_filters"] = SelfTest.screenshotFilterReport()
        out["screenshot_folders"] = SelfTest.screenshotFolderReport()
        var root: [String: String] = [:]
        for q in ["saf", "vsc", "blue", "wifi", "sett", "clip", "emoji", "logo", "!yt lofi", "lofi yt!", "google.com", "2*(3+4)^2",
                  "lock", "dark mode", "empty trash", "15% of 80", "sqrt(2)", "100 usd", "100 usd to eur", "$20", "5 km to mi", "72 f to c", "1 gb to mib", "10 kg", "left half", "svgl"] {
            root[q] = top(rootIndex, q)
        }
        out["root"] = root
        out["emoji"] = ["heart": top(emojiIndexForTests, "heart"), "thumbs": top(emojiIndexForTests, "thumbs up")]
        out["logos"] = ["github": top(logoIndexForTests, "github"), "acme": top(logoIndexForTests, "acme")]
        out["world_clock"] = ["time in tokyo", "pst time", "time in casablanca", "time in nowhere"].reduce(into: [String: String]()) {
            $0[$1] = WorldClock.hit(for: $1).map { "\($0.title) [\($0.subtitle)]" } ?? "-"
        }
        out["files_scope_md"] = SelfTest.files.results.prefix(3).map(\.path)
        out["favicon_private"] = ["rides.acme.example.net", "acme.example.com", "www.acme.example.com", "eng.acme.example.com", "github.com", "acmemedia.example.com"]
            .reduce(into: [String: Bool]()) { $0[$1] = Favicons.isPrivate($1, rules: ["acme", "!acme.example.com"]) }
        out["favicon_github_cached"] = FileManager.default.fileExists(atPath: FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("BetterPalette/favicons/github.com.png").path)
        out["ai_parse"] = [
            "ollama": AIChat.parse(line: #"{"message":{"role":"assistant","content":"Hel"},"done":false}"#, provider: .ollama) ?? "-",
            "openai": AIChat.parse(line: #"data: {"choices":[{"delta":{"content":"lo"}}]}"#, provider: .openai) ?? "-",
            "openai_done": AIChat.parse(line: "data: [DONE]", provider: .openai) ?? "-",
            "anthropic": AIChat.parse(line: #"data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":" world"}}"#, provider: .anthropic) ?? "-",
            "anthropic_ping": AIChat.parse(line: #"data: {"type":"ping"}"#, provider: .anthropic) ?? "-",
        ]
        out["ai_mock_answer"] = SelfTest.aiChat.lastAnswer
        func turn(_ json: String, _ p: AIProvider) -> String {
            guard let obj = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any], let t = AIChat.parseToolTurn(obj, provider: p) else { return "-" }
            return t.text + "|" + t.calls.map { "\($0.name)(\($0.arguments["a"] ?? "?"))" }.joined(separator: ",")
        }
        out["tool_parse"] = [
            "anthropic": turn(#"{"content":[{"type":"text","text":"Let me add."},{"type":"tool_use","id":"tu_1","name":"m__add","input":{"a":2}}],"stop_reason":"tool_use"}"#, .anthropic),
            "ollama": turn(#"{"message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"m__add","arguments":{"a":4}}}]}}"#, .ollama),
            "openai": turn(#"{"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[{"id":"c1","type":"function","function":{"name":"m__add","arguments":"{\"a\":7}"}}]}}]}"#, .openai),
        ]
        let finder = NSWorkspace.shared.runningApplications.first { $0.bundleIdentifier == "com.apple.finder" }
        let t0 = Date()
        let menus = MenuItems.load(for: finder)
        out["menu_items_finder"] = menus.map { "\($0.count) items in \(Int(Date().timeIntervalSince(t0) * 1000)) ms, e.g. " + $0.prefix(4).map { "\($0.path) \($0.shortcut)" }.joined(separator: " | ") } ?? "no Accessibility permission"
        out["running_apps"] = RunningApps.list().prefix(6).compactMap(\.localizedName)
        out["import_detect"] = Importers.all.reduce(into: [String: String]()) { $0[$1.id] = $1.detect() ?? "-" }
        out["import_wox"] = { let r = Importers.wox.run(); return "\(r.status): \(r.detail)" }()
        out["import_textreplacements"] = { let r = Importers.textReplacements.run(); return "\(r.status): \(r.detail)" }()
        if ProcessInfo.processInfo.environment["BP_MACCY_DB"] != nil { out["import_maccy"] = { let r = Importers.maccy.run(); return "\(r.status): \(r.detail)" }() }
        out["quicklinks_after_import"] = Settings.shared.data.quicklinks.map { "\($0.keyword) → \($0.url)" }
        out["ocr_search_invoice"] = ClipboardHistory.shared.items(query: "invoice 4271").map { "\($0.kind.rawValue): \($0.ocr)" }
        // The footer on that image: Copy OCR Text with the text as its hover preview; a click on Actions opens them.
        prepareSnapshot(mode: .clipboard, query: "invoice 4271", actions: false)
        out["clipboard_ocr_footer"] = footerHintsForTests.map { $0.label + ($0.preview.map { " [\($0)]" } ?? "") }
        if let actions = footerHintsForTests.first(where: { $0.label == "Actions" }) { clickFooterForTests(actions) }
        out["footer_click_opens_actions"] = actionsOpenForTests
        closeActions()
        out["action_panel_mouse"] = actionPanelMouseTest()
        out["mouse_hover"] = mouseHoverTest()
        out["tab_root"] = tabTest()
        out["keep_query"] = keepQueryTest()
        out["edit_menu_paste"] = EditMenu.pasteItemForTests?.action.map(NSStringFromSelector) ?? "-"
        // System Settings' own search: options by their label, sections by their words, each deep-linked.
        let settingsStart = CACurrentMediaTime()
        let settingOptions = Providers.loadSettingOptions()
        out["settings_index_ms"] = (CACurrentMediaTime() - settingsStart) * 1000
        out["settings_entries"] = settingOptions.count
        Providers.settingOptionsCache = settingOptions
        let appendStart = CACurrentMediaTime()
        Providers.settingOptions(into: CoreIndex())
        out["settings_append_ms"] = (CACurrentMediaTime() - appendStart) * 1000
        reloadIndexes()
        prepareSnapshot(mode: .root, query: "", actions: false)
        var settingsHits: [String: String] = [:]
        for q in ["show  inline predictive text", "inline predictive", "accessibility privacy", "filevault", "tap to click", "natural scrolling", "night shift", "automatically hide the dock", "low power mode", "battery", "headphone"] {
            typeForTest(q)
            settingsHits[q] = hits.first { $0.kind == .setting }.map { "\($0.title) | \($0.subtitle) | \($0.action)" } ?? "-"
        }
        out["settings_search"] = settingsHits
        prepareSnapshot(mode: .root, query: "", actions: false)
        // Performance: query + row build for typed prefixes (what one keystroke costs, minus drawing).
        var times: [Double] = []
        var slow: [String] = []
        prepareSnapshot(mode: .root, query: "", actions: false)
        for w in ["s", "sa", "100", "!y"] { typeForTest(w) } // warm the world-clock table; icons prewarm at launch
        // Two passes, keep the better one: a background hiccup on the machine shouldn't fail a release.
        for _ in 0..<2 {
            var pass: [Double] = []
            var passSlow: [String] = []
            for word in ["safari", "system settings", "bluetooth", "100 usd to eur", "!yt lofi", "terminal", "visual studio code", "lock screen"] {
                for end in 1...word.count {
                    let t0 = CACurrentMediaTime()
                    typeForTest(String(word.prefix(end)))
                    let ms = (CACurrentMediaTime() - t0) * 1000
                    pass.append(ms)
                    if ms > 4 { passSlow.append(String(format: "%@ %.1f", String(word.prefix(end)), ms)) }
                }
            }
            pass.sort()
            if times.isEmpty || pass[Int(Double(pass.count) * 0.95)] < times[Int(Double(times.count) * 0.95)] { times = pass; slow = passSlow }
        }
        times.sort()
        out["perf_slow"] = slow
        // Opening the big modes (3.3k logos, 3.7k emoji) and typing in them must stay instant.
        var modeTimes: [String: Double] = [:]
        for (name, m, q) in [("logos", Mode.logos, ""), ("logos_g", Mode.logos, "g"), ("emoji", Mode.emoji, ""), ("clipboard", Mode.clipboard, "")] {
            let t0 = CACurrentMediaTime()
            prepareSnapshot(mode: m, query: q, actions: false)
            renderResultsForTest()
            modeTimes[name] = (CACurrentMediaTime() - t0) * 1000
        }
        // Scrolling the 3.4k logos: each frame draws rows whose icons may not be rendered yet.
        prepareSnapshot(mode: .logos, query: "", actions: false)
        var worst = 0.0
        for i in stride(from: 0, to: 400, by: 7) {
            let t0 = CACurrentMediaTime()
            scrollResultsForTest(to: i)
            renderResultsForTest()
            worst = max(worst, (CACurrentMediaTime() - t0) * 1000)
        }
        modeTimes["logos_scroll_worst_frame"] = worst
        // The same for emoji: every visible glyph is drawn each frame.
        prepareSnapshot(mode: .emoji, query: "", actions: false)
        var emojiWorst = 0.0, emojiTotal = 0.0, frames = 0.0
        for i in stride(from: 0, to: 600, by: 9) {
            let t0 = CACurrentMediaTime()
            scrollResultsForTest(to: i)
            renderResultsForTest()
            let ms = (CACurrentMediaTime() - t0) * 1000
            emojiWorst = max(emojiWorst, ms); emojiTotal += ms; frames += 1
        }
        modeTimes["emoji_scroll_worst_frame"] = emojiWorst
        modeTimes["emoji_scroll_avg_frame"] = emojiTotal / frames
        var typing = 0.0
        for q in ["p", "po", "poi", "poin", "point", "poin", "poi", "po", "p", ""] {
            let t0 = CACurrentMediaTime()
            typeForTest(q)
            renderResultsForTest()
            typing = max(typing, (CACurrentMediaTime() - t0) * 1000)
        }
        modeTimes["emoji_typing_worst"] = typing
        out["perf_modes_ms"] = modeTimes
        prepareSnapshot(mode: .root, query: "", actions: false)
        out["perf_keystroke_ms"] = ["p50": times[times.count / 2], "p95": times[Int(Double(times.count) * 0.95)], "n": Double(times.count)]
        out["script_command"] = ["indexed": top(rootIndex, "bp selftest script", 1), "output": SelfTest.scriptOutput]
        let me = AppStats.shared.stat(forPath: Bundle.main.bundleURL.path)
        out["app_stats_self"] = me.map { AppStats.badges($0).joined(separator: " ") } ?? "-"
        out["app_stats_count"] = AppStats.shared.byPath.count
        out["interactions"] = selfTestInteractions()
        out["phase5"] = phase5Report()
        out["phase5_pipeline"] = SelfTest.rootFilesPipeline
        // System commands and window geometry: pure parts only (nothing plays, mutes or moves).
        out["system_commands"] = SystemCommands.all.map(\.id)
        out["system_commands_root"] = ["play pause", "next track", "volume up", "mute", "microphone", "show desktop", "hide others", "unhide", "trash"]
            .reduce(into: [String: String]()) { $0[$1] = top(rootIndex, $1, 1) }
        let A = SystemCommands.Audio.self
        out["volume_math"] = [A.step(0.3125, up: true), A.step(0.3125, up: false), A.step(0.02, up: false), A.step(1, up: true), A.step(0.33, up: true)]
            .map { String(format: "%.4f", $0) }.joined(separator: " ")
        out["volume_parse"] = ["volume 40", "vol 40%", "set volume to 100", "volume 140", "volume up", "volumes 5"]
            .map { SystemCommands.volumeLevel($0).map(String.init) ?? "-" }.joined(separator: ",")
        out["volume_hit"] = SystemCommands.volumeHit(for: "volume 35").map { "\($0.title) \($0.action)" } ?? "-"
        let area = CGRect(x: 0, y: 25, width: 1440, height: 800)
        var frame = CGRect(x: 100, y: 125, width: 800, height: 600)
        var widths: [String] = []
        for _ in 0..<4 {
            frame = WindowCommands.target(for: "left", frame: frame, area: area) ?? .zero
            widths.append("\(Int(frame.minX)),\(Int(frame.minY)) \(Int(frame.width))x\(Int(frame.height))")
        }
        let gapped = WindowCommands.target(for: "right", frame: .zero, area: area, gap: 10) ?? .zero
        let other = WindowCommands.moved(CGRect(x: 1600, y: 100, width: 600, height: 400), from: CGRect(x: 1440, y: 0, width: 1920, height: 1080), to: area)
        out["window_geometry"] = "left×4: " + widths.joined(separator: " → ") + " | right gap 10: \(Int(gapped.minX)),\(Int(gapped.minY)) \(Int(gapped.width))x\(Int(gapped.height))"
            + " | prev display: \(Int(other.minX)),\(Int(other.minY)) \(Int(other.width))x\(Int(other.height))"
        out["placeholders"] = SelfTest.placeholderReport()
        let now = Date()
        out["auto_quit"] = AutoQuit.due(rules: ["a": 30, "b": 30, "c": 30], lastActive: ["a": now.addingTimeInterval(-3600), "b": now.addingTimeInterval(-60), "c": now.addingTimeInterval(-3600)],
                                        running: [("a", false), ("b", false), ("c", true), ("d", false)], now: now)
        // Double-tap ⌥: two quick taps fire; a slow pair, a held key, or ⌥ with a letter don't.
        // (true = ⌥ down, false = ⌥ up, nil = another key), through the monitor's matcher (ModifierHotkeys.swift).
        func run(_ events: [(Bool?, Double)]) -> Bool {
            var m = ModifierMatcher()
            let keys = [ModifierHotkey.fromDoubleTap("option")!]
            return events.map { down, t in
                guard let down else { return m.key(keys, keyCode: kVK_ANSI_K, down: true, heldNow: 4).index != nil }
                return m.modifier(keys, keyCode: kVK_Option, down: down, at: t) != nil
            }.contains(true)
        }
        out["double_tap"] = [
            "quick": run([(true, 0), (false, 0.1), (true, 0.2), (false, 0.3)]),
            "slow": run([(true, 0), (false, 0.1), (true, 0.8), (false, 0.9)]),
            "held": run([(true, 0), (false, 0.5), (true, 0.6), (false, 1.2)]),
            "chord": run([(true, 0), (nil, 0.05), (false, 0.1), (true, 0.2), (false, 0.3)]),
        ]
        out["modifier_hotkeys"] = SelfTest.modifierHotkeyReport()
        // OCR + QR in one Vision pass: a generated QR code next to known text.
        if let qr = CIFilter(name: "CIQRCodeGenerator", parameters: ["inputMessage": Data("https://example.com/bp-qr".utf8), "inputCorrectionLevel": "M"])?.outputImage?
            .transformed(by: CGAffineTransform(scaleX: 8, y: 8)), let qrCG = CIContext().createCGImage(qr, from: qr.extent) {
            let canvas = NSImage(size: NSSize(width: 700, height: 300), flipped: false) { r in
                NSColor.white.setFill(); r.fill()
                NSGraphicsContext.current?.cgContext.draw(qrCG, in: CGRect(x: 20, y: 20, width: 260, height: 260))
                ("Order 5512" as NSString).draw(at: NSPoint(x: 320, y: 130), withAttributes: [.font: NSFont.systemFont(ofSize: 40, weight: .semibold), .foregroundColor: NSColor.black])
                return true
            }
            if let cg = canvas.cgImage(forProposedRect: nil, context: nil, hints: nil) {
                let r = ImageText.analyze(cg)
                out["image_text"] = (r.codes.first ?? "-") + " | " + r.text.replacingOccurrences(of: "\n", with: " ")
            }
        }
        out["clipboard_items"] = ClipboardHistory.shared.items(limit: 5).map { "\($0.kind.rawValue): \($0.text.prefix(40))" }
        // ROADMAP 5.8, 5.9, 5.15 (ported from Windows): the palette's flows, then the pure parts.
        out["port"] = selfTestPortReport().merging(SelfTest.portReport()) { a, _ in a }
        return out
    }
}

// MARK: - Rich clipboard settings, quicklinks, browser tab, export and import (ROADMAP 5.8, 5.9, 5.15)

extension SelfTest {
    /// The parts with no palette in them, on Windows' test cases (SelfTestChecks.Extras.cs) adapted to the Mac.
    static func portReport() -> [String: String] {
        var out: [String: String] = [:]
        func json(_ s: String) -> [String: Any] { (try? JSONSerialization.jsonObject(with: Data(s.utf8))) as? [String: Any] ?? [:] }
        func decode<T: Decodable>(_ s: String, _: T.Type) -> T? { try? JSONDecoder().decode(T.self, from: Data(s.utf8)) }
        func flat(_ v: Any) -> String { (try? JSONSerialization.data(withJSONObject: v, options: [.sortedKeys, .withoutEscapingSlashes])).flatMap { String(data: $0, encoding: .utf8) } ?? "-" }
        func key(_ s: Shortcut?) -> String {
            guard let s else { return "nil" }
            let m = Int(s.modifiers)
            return (m & controlKey != 0 ? "⌃" : "") + (m & optionKey != 0 ? "⌥" : "") + (m & shiftKey != 0 ? "⇧" : "") + (m & cmdKey != 0 ? "⌘" : "") + "\(s.keyCode)"
        }

        // ---- Settings keys: Windows' names and values; unknown values fall back ----
        if let odd = decode(#"{"clipboardPrimaryAction": "explode", "clipboardOcr": "fast", "clipboardKeepForever": true, "quicklinks": [{"name": "GH", "url": "https://github.com", "icon": "🐙"}]}"#, SettingsData.self) {
            var d = odd
            d.clipboardPrimaryAction = .copy
            d.clipboardOcr = .off
            let encoded = Exchange.json(d) as? [String: Any] ?? [:]
            out["settings_keys"] = "\(odd.clipboardPrimaryAction.rawValue) \(odd.clipboardOcr.rawValue) \(odd.clipboardKeepForever) \(odd.quicklinks.first?.icon ?? "-") → "
                + "\(encoded["clipboardPrimaryAction"] ?? "-") \(encoded["clipboardOcr"] ?? "-") \(encoded["clipboardKeepForever"] ?? "-") \(((encoded["quicklinks"] as? [[String: Any]])?.first?["icon"]) ?? "-")"
        }

        // ---- Retention: "keep forever" under a managed cap; settings.json keeps the user's own choice ----
        let cap = ManagedPolicy(["ClipboardMaxDays": 14]), none = ManagedPolicy()
        let rules = [none.clipboardRetention(30, forever: true) == nil, none.clipboardRetention(30) == 30, cap.clipboardRetention(30, forever: true) == 14,
                     cap.clipboardRetention(30) == 14, cap.clipboardRetention(7) == 7,
                     ClipboardHistory.pruneCutoff(now: Date(timeIntervalSince1970: 1_000_000), days: nil) == nil,
                     ClipboardHistory.pruneCutoff(now: Date(timeIntervalSince1970: 1_000_000), days: 14) == 1_000_000 - 14 * 86400]
        var user = SettingsData()
        user.clipboardKeepForever = true
        user.clipboardRetentionDays = 30
        var effective = user
        cap.apply(to: &effective)
        var u = user, managed = effective, file = effective
        file.showClock.toggle() // an unrelated change: what's written for the file
        ManagedPolicy.preserveUserValues(&file, user: &u, managed: &managed)
        var sneaky = effective
        sneaky.clipboardKeepForever = true
        cap.apply(to: &sneaky)
        var picked = effective
        picked.clipboardRetentionDays = 7 // the user picks 7 days under the policy: theirs now, forever is over
        ManagedPolicy.preserveUserValues(&picked, user: &u, managed: &managed)
        out["retention"] = rules.map { $0 ? "1" : "0" }.joined() + " effective \(effective.clipboardKeepForever) \(effective.clipboardRetentionDays) · file \(file.clipboardKeepForever) \(file.clipboardRetentionDays)"
            + " · sneaky \(sneaky.clipboardKeepForever) · picked \(picked.clipboardKeepForever) \(picked.clipboardRetentionDays)"

        // ---- Quicklink arguments and icons ----
        let args = Quicklink(name: "a", url: "https://x.test/{argument name=\"a\" default=\"1\"}/{argument name=\"b\" options=\"x, y\"}/{argument name=\"a\"}", keyword: "").arguments
        let target = Quicklink(name: "t", url: "https://x.test/{argument name=\"a\"}?b={argument name=\"b\" default=\"d\"}", keyword: "").target(arguments: ["a": "one two"])?.absoluteString ?? "-"
        out["ql_arguments"] = "\(args.count) \(args.first?.defaultValue ?? "-") \(args.last?.options.joined(separator: "|") ?? "-") \(target)"

        // ---- Browser tab: the address bar found without entering the page; addresses and titles ----
        struct Fake { var node: BrowserTab.Node; var children: [Fake] = [] }
        let firefox = Fake(node: .init(role: "AXWindow"), children: [
            Fake(node: .init(role: "AXGroup"), children: [Fake(node: .init(role: "AXWebArea"), children: [Fake(node: .init(role: "AXTextField", domID: "urlbar-input", label: "decoy inside the page"))])]),
            Fake(node: .init(role: "AXToolbar"), children: [Fake(node: .init(role: "AXButton", label: "Back")), Fake(node: .init(role: "AXComboBox"), children: [Fake(node: .init(role: "AXTextField", domID: "urlbar-input", label: "Search or enter address"))])]),
        ])
        var looked = 0
        func describe(_ f: Fake) -> BrowserTab.Node { looked += 1; return f.node }
        let found = BrowserTab.findAddressBar(firefox, children: { $0.children }, describe: describe)?.node.label ?? "nothing"
        let notes = Fake(node: .init(role: "AXWindow"), children: [Fake(node: .init(role: "AXTextField", label: "Note"))])
        let wide = Fake(node: .init(role: "AXWindow"), children: (0..<5000).map { _ in Fake(node: .init(role: "AXGroup")) })
        looked = 0
        let budget = BrowserTab.findAddressBar(wide, children: { $0.children }, describe: describe, budget: 100) == nil && looked <= 101
        looked = 0
        let deadline = BrowserTab.findAddressBar(firefox, children: { $0.children }, describe: describe, expired: { true }) == nil && looked <= 1
        let urls: [(String, String?)] = [
            ("https://example.com/a?b=1", "https://example.com/a?b=1"), ("example.com/path", "https://example.com/path"), ("docs.example.org", "https://docs.example.org"),
            ("localhost:3000/app", "http://localhost:3000/app"), ("192.168.1.10/admin", "http://192.168.1.10/admin"), ("http://plain.example.com", "http://plain.example.com"),
            ("how to cook rice", nil), ("", nil), ("about:blank", nil), ("chrome://settings", nil), ("favorites://", nil), ("rice", nil), ("mailto:a@b.co", nil),
        ]
        let titles = [("GitHub - torvalds/linux - Google Chrome", "GitHub - torvalds/linux"), ("Inbox (3) — Mozilla Firefox", "Inbox (3)"),
                      ("Docs and 3 more pages - Personal - Microsoft\u{200B} Edge", "Docs"), ("Plain title", "Plain title"), ("Bank — Mozilla Firefox Private Browsing", "Bank")]
        let badURL = urls.filter { BrowserTab.normalizeURL($0.0) != $0.1 }.map(\.0), badTitle = titles.filter { BrowserTab.cleanTitle($0.0) != $0.1 }.map(\.0)
        let browsers = BrowserTab.isBrowser("com.apple.Safari") && BrowserTab.isBrowser("company.thebrowser.Browser") && BrowserTab.isBrowser("org.mozilla.firefox") && !BrowserTab.isBrowser("com.apple.TextEdit") && !BrowserTab.isBrowser(nil)
        let scripts = BrowserTab.script(bundleID: "com.apple.Safari", kind: .safari).contains("current tab of front window") && BrowserTab.script(bundleID: "com.google.Chrome", kind: .chromium).contains("active tab of front window")
        out["browser_tab"] = "\(found) notes:\(BrowserTab.findAddressBar(notes, children: { $0.children }, describe: describe) == nil) budget:\(budget) deadline:\(deadline) urls:\(badURL) titles:\(badTitle) browsers:\(browsers) scripts:\(scripts) host:\(BrowserTab.hostName("https://www.example.com/x"))"

        // ---- Export: snippets, quicklinks and settings, with no secrets ----
        let settingsFile = json(#"{"aiProvider": "openai", "aiBaseURL": "https://user:URLSECRET@gateway.example.com/v1", "apiKey": "KEYSECRET", "mcpServers": [{"id": "6F9619FF-8B86-D011-B42D-00C04FC964FF", "name": "files", "command": "npx", "args": ["-y", "x"], "env": {"TOKEN": "ENVSECRET"}}], "someWindowsOnly": {"token": "TOKENSECRET", "keep": 1}, "keywords": {"clipboard": ["cb"]}, "quicklinks": [{"name": "GH", "url": "https://github.com", "keyword": "gh", "icon": "🐙"}]}"#)
        let snippetList = Exchange.json([Snippet(name: "Sig", keyword: ";sig", text: "Best,\nSam", tags: ["mail"], pinned: true)]) as? [Any] ?? []
        let all = json(String(data: Exchange.export(.settings, settings: settingsFile, snippets: snippetList), encoding: .utf8) ?? "")
        let allText = flat(all)
        let leaked = ["URLSECRET", "KEYSECRET", "TOKENSECRET", "ENVSECRET", "apiKey"].filter(allText.contains)
        let s = all["settings"] as? [String: Any] ?? [:]
        let kept = s["aiBaseURL"] as? String == "https://gateway.example.com/v1" && (s["someWindowsOnly"] as? [String: Any])?["keep"] as? Int == 1 && (s["mcpServers"] as? [[String: Any]])?.first?["command"] as? String == "npx" && s["keywords"] != nil
        let links = json(String(data: Exchange.export(.quicklinks, settings: settingsFile, snippets: snippetList), encoding: .utf8) ?? "")
        let snips = json(String(data: Exchange.export(.snippets, settings: settingsFile, snippets: snippetList), encoding: .utf8) ?? "")
        let shapes = all[Exchange.marker] as? String == "settings" && all["version"] as? Int == 1 && all["snippets"] == nil
            && links[Exchange.marker] as? String == "quicklinks" && ((links["quicklinks"] as? [[String: Any]])?.first?["icon"] as? String) == "🐙" && links["settings"] == nil
            && ((snips["snippets"] as? [[String: Any]])?.first?["keyword"] as? String) == ";sig" && ((snips["snippets"] as? [[String: Any]])?.first?["pinned"] as? Bool) == true
        let scrubbed = flat(Exchange.scrub(json(#"{"a": {"env": {"X": "1"}, "list": [{"password": "p", "name": "n"}]}, "token": "t", "extensionPreferences": {}, "hotkey": "h", "keywords": {"clipboard": []}}"#)))
        out["export"] = "leaked:\(leaked) kept:\(kept) shapes:\(shapes) scrub:\(scrubbed) name:\(Exchange.defaultFileName(.settings, now: Date(timeIntervalSince1970: 1_791_200_000)))"

        // ---- Import: BetterPalette files merge and skip duplicates (from this Mac or Windows) ----
        var here = SettingsData()
        here.defaultCurrency = "CAD"
        here.hideOnBlur = true
        here.quicklinks = [Quicklink(name: "GitHub", url: "https://www.github.com/", keyword: "gh")]
        here.aliases["cmd:emoji"] = "em"
        let optCmdC = Shortcut(keyCode: UInt32(kVK_ANSI_C), modifiers: UInt32(cmdKey | optionKey))
        here.commandHotkeys["cmd:clipboard"] = optCmdC
        var there = SettingsData()
        there.defaultCurrency = "EUR"
        there.hideOnBlur = false
        there.clipboardPrimaryAction = .copy
        there.palettePosition = [0.1, 0.9]
        there.quicklinks = [Quicklink(name: "GH again", url: "github.com", keyword: "g"),                                      // the same link: skipped
                            Quicklink(name: "Docs", url: "https://docs.example.org/{argument}", keyword: "gh", icon: "📚")]  // keyword taken: dropped
        there.aliases = ["cmd:emoji": "theirs", "cmd:settings": "prefs"]
        there.commandHotkeys = ["cmd:emoji": optCmdC, "cmd:settings": Shortcut(keyCode: UInt32(kVK_ANSI_P), modifiers: UInt32(cmdKey | optionKey))] // ⌥⌘C is in use here: skipped
        there.hiddenApps = ["/Applications/X.app"]
        there.keywords["clipboard"] = ["cb", "pb"]
        var thereFile = Exchange.json(there) as? [String: Any] ?? [:]
        thereFile["windowsHotkey"] = "Alt+Space" // the Windows build's own keys travel along
        thereFile["windowsCommandHotkeys"] = ["cmd:emoji": "Ctrl+Alt+E"]
        let mine = [Snippet(name: "Mine", keyword: ";sig", text: "my signature")]
        let theirs = Exchange.json([Snippet(name: "Dup", keyword: "", text: "my signature"), Snippet(name: "New", keyword: ";sig", text: "another\r\ntext", tags: ["t"], pinned: true)]) as? [Any] ?? []
        let disk: [String: Any] = ["windowsHotkey": "Ctrl+Space"] // this Mac's settings.json already has one
        func run(_ data: Data, _ current: SettingsData, file: [String: Any] = disk) -> Exchange.Result? { Exchange.importData(data, settings: current, file: file, snippets: mine, catalog: []) }
        var steps: [String] = []
        if let r1 = run(Exchange.export(.snippets, settings: thereFile, snippets: theirs), here) {
            let added = r1.snippets?.first { $0.name == "New" }
            steps.append("\(r1.outcome.detail) settings:\(r1.settings == nil) new:\(added.map { "[\($0.keyword)] \($0.text.replacingOccurrences(of: "\n", with: "⏎")) \($0.pinned) \($0.tags)" } ?? "-")")
        }
        if let r2 = run(Exchange.export(.quicklinks, settings: thereFile, snippets: theirs), here) {
            let docs = r2.settings?.quicklinks.last
            steps.append("\(r2.outcome.detail) \(docs.map { "\($0.name) [\($0.keyword)] \($0.icon)" } ?? "-") live:\(here.quicklinks.count)")
        }
        var afterSettings = here
        if let r3 = run(Exchange.export(.settings, settings: thereFile, snippets: theirs), here), let s3 = r3.settings {
            afterSettings = s3
            steps.append("\(s3.defaultCurrency) \(s3.hideOnBlur) \(s3.clipboardPrimaryAction.rawValue) aliases:\(s3.aliases["cmd:emoji"] ?? "-"),\(s3.aliases["cmd:settings"] ?? "-")"
                + " hotkeys:\(key(s3.commandHotkeys["cmd:emoji"])),\(key(s3.commandHotkeys["cmd:settings"])),\(key(s3.commandHotkeys["cmd:clipboard"]))"
                + " hidden:\(s3.hiddenApps.contains("/Applications/X.app")) clipboard:\((s3.keywords["clipboard"] ?? []).joined(separator: ",")) position:\(s3.palettePosition == nil)"
                + " docs:\(s3.quicklinks.filter { $0.name == "Docs" }.count) again:\(s3.quicklinks.contains { $0.name == "GH again" })"
                + " extra:\(flat(r3.extra))")
            // Twice is the same as once (the first one's Windows keys are in settings.json by then).
            let written = disk.merging(r3.extra) { _, new in new }
            if let r4 = run(Exchange.export(.settings, settings: thereFile, snippets: theirs), s3, file: written) { steps.append("twice:\(r4.outcome.status) \(r4.settings == nil) \(r4.extra.isEmpty)") }
        }
        let notOurs = run(Data(#"{"SearchSources": []}"#.utf8), here) == nil && run(Data("[1]".utf8), here) == nil
        let planted = run(Data(#"{"betterPalette": "settings", "settings": {"apiKey": "PLANTED", "bangs": false}}"#.utf8), here)
        let plantedOK = planted?.settings?.bangs == false && !flat(Exchange.json(planted?.settings ?? here) ?? [:]).contains("PLANTED") && !flat(planted?.extra ?? [:]).contains("PLANTED")
        out["import"] = steps.joined(separator: " | ") + " | not ours:\(notOurs) planted:\(plantedOK) mine:\(afterSettings.quicklinks.count)"

        // ---- Raycast aliases and hotkeys (both export shapes); key codes are the Mac's own ----
        out["raycast_keys"] = ["Command-Option-9", "Option-45", "Command-8", "Command-Shift-8", "Control-96", "Control-Command-9", "Control-9", "Option-999", "nonsense"]
            .map { "\($0)=\(key(RaycastCustomizations.decodeClassic($0)))" }.joined(separator: " ")
        let catalog = [Hit(kind: .app, title: "TextEdit", subtitle: "", action: "/System/Applications/TextEdit.app"),
                       Hit(kind: .app, title: "Visual Studio Code", subtitle: "", action: "/Applications/Visual Studio Code.app"),
                       Hit(kind: .command, title: "Clipboard History", subtitle: "", action: "cmd:clipboard")]
        let classic = #"""
            {"builtin_package_rootSearch": {"rootSearch": [
                {"key": "builtin_command_clipboardHistory", "hotkey": "Command-Option-11", "alias": "cb2"},
                {"key": "app_textedit", "path": "/System/Applications/TextEdit.app", "hotkey": "Option-45", "searchTerms": "np"},
                {"key": "app_code", "path": "/Applications/Visual Studio Code.app", "hotkey": "Command-8"},
                {"key": "extension_foo.bar", "hotkey": "Option-8", "alias": "fb"},
                {"key": "app_other", "path": "/Applications/Other.app"}]},
             "builtin_package_quicklinks": {"quicklinks": [{"name": "Search Wiki", "link": "https://wiki.example.org/?q={Query}"}]},
             "builtin_package_snippets": {"snippets": [{"name": "Addr", "text": "1 Main St", "keyword": "!addr"}]}}
            """#
        var rcHere = SettingsData()
        rcHere.aliases["cmd:clipboard"] = "mine"
        if let r = Exchange.importData(Data(classic.utf8), settings: rcHere, file: [:], snippets: [], catalog: catalog), let s = r.settings {
            out["raycast_classic"] = "\(r.outcome.detail) | aliases:\(s.aliases["cmd:clipboard"] ?? "-"),\(s.aliases["/System/Applications/TextEdit.app"] ?? "-")"
                + " hotkeys:\(key(s.commandHotkeys["cmd:clipboard"])),\(key(s.commandHotkeys["/System/Applications/TextEdit.app"])) n=\(s.commandHotkeys.count)"
                + " wiki:\(s.quicklinks.contains { $0.url == "https://wiki.example.org/?q={argument}" && $0.keyword == "wiki" }) addr:\(r.snippets?.contains { $0.keyword == "!addr" } == true)"
        } else { out["raycast_classic"] = "nothing imported" }
        let newer = #"""
            {"settings": {"commands": [
                {"id": "c:r:applications::*::application::=::/System/Applications/TextEdit.app", "alias": "note",
                 "macosHotkey": {"kind": {"type": "SingleStep", "shortcut": {"modifiers": [{"modifier": "Control"}, {"modifier": "Option"}], "key": {"type": "LayoutIndependent", "code": 45}}}}},
                {"id": "c:r:quicklinks::*::quicklink::=::ql-1", "alias": "wk",
                 "macosHotkey": {"kind": {"type": "SingleStep", "shortcut": {"modifiers": [{"modifier": "Cmd"}, {"modifier": "Option"}], "key": {"type": "LayoutIndependent", "code": 13}}}}},
                {"id": "c:r:applications::*::application::=::/Applications/Visual Studio Code.app",
                 "windowsHotkey": {"kind": {"type": "SingleStep", "shortcut": {"modifiers": [{"modifier": "Ctrl"}, {"modifier": "Alt"}], "key": {"type": "LayoutIndependent", "code": 9}}}}},
                {"id": "c:r:applications::*::application::=::/Applications/Other.app", "macosHotkey": {"kind": {"type": "MultiStep"}}},
                {"id": "c:r:something::else", "alias": "zz"}]},
             "quicklinks": {"quicklinks": [{"id": "ql-1", "name": "Wiki", "link": "https://wiki2.example.org"}]}}
            """#
        if let r = Exchange.importData(Data(newer.utf8), settings: SettingsData(), file: [:], snippets: [], catalog: catalog), let s = r.settings,
           let wiki = s.quicklinks.first(where: { $0.name == "Wiki" }) {
            let action = "quicklink:" + wiki.id.uuidString
            out["raycast_newer"] = "\(r.outcome.detail) | wiki:\(s.aliases[action] ?? "-") \(key(s.commandHotkeys[action])) textedit:\(s.aliases["/System/Applications/TextEdit.app"] ?? "-") \(key(s.commandHotkeys["/System/Applications/TextEdit.app"]))"
                + " code:\(key(s.commandHotkeys["/Applications/Visual Studio Code.app"]))"
        } else { out["raycast_newer"] = "nothing imported" }
        // The same hotkey for two commands: the first keeps it; the palette's own hotkey is never given away.
        let optN = Shortcut(keyCode: UInt32(kVK_ANSI_N), modifiers: UInt32(optionKey))
        var clash = SettingsData()
        let applied = RaycastCustomizations.apply([RaycastCustomization(key: "builtin_command_clipboardHistory", path: "", alias: nil, hotkey: optN, hotkeyGiven: true),
                                                   RaycastCustomization(key: "builtin_command_searchEmoji", path: "", alias: nil, hotkey: optN, hotkeyGiven: true),
                                                   RaycastCustomization(key: "builtin_command_lockScreen", path: "", alias: nil, hotkey: clash.hotkey, hotkeyGiven: true)], to: &clash, catalog: catalog)
        out["raycast_clash"] = "\(applied.hotkeys.added) \(applied.hotkeys.existing)"
        return out
    }

}

extension Palette {
    /// ROADMAP Phase 5 on the Mac (5.5 files in root search, 5.17 fallbacks, 5.22 root ergonomics, 5.25 workdays
    /// and Copy Question and Answer), as Windows' SelfTestChecks.Phase5.cs checks them: each check is "ok" or
    /// what went wrong. Root file rows come from a fixed list or a temp folder (Spotlight and your files are never
    /// asked), nothing is copied or pasted, no Quick Look panel opens (the palette is off screen; --perf-live
    /// opens the real one).
    func phase5Report() -> [String: String] {
        var out: [String: String] = [:]
        let saved = Settings.shared.data
        func check(_ name: String, _ body: () -> String?) { out[name] = body() ?? "ok" }
        func set(_ edit: (inout SettingsData) -> Void) { var d = Settings.shared.data; edit(&d); Settings.shared.data = d }
        func encodedKeys() -> [String: Any] {
            (try? JSONEncoder().encode(Settings.shared.data)).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] } ?? [:]
        }
        let docs = "/Users/me/Documents/"

        // ---- 5.5 Files in root search ----
        check("root_files") {
            let paths = ["Zzreport Q1.docx", "Zzreport Q2.docx", "zzreport-notes.txt", "Old zzreport.pdf", "zzreport final.xlsx", "zzreport draft.md", "zzreport 7.txt"].map { docs + $0 }
            defer { set { $0.rootFileSearch = true; $0.recentFiles = true }; useRootFilesForTest(query: "", paths: [], recent: nil) }
            useRootFilesForTest(query: "zzreport", paths: paths, recent: [docs + "Recent One.txt", docs + "Recent Two.txt"])
            let rows = rootRowsForTest("zzreport")
            guard let files = rows.firstIndex(of: "§Files"), let fallback = rows.firstIndex(where: { $0.hasPrefix("§Use “zzreport”") }), fallback > files else { return "no Files section before the fallbacks: " + rows.joined(separator: " / ") }
            let listed = Array(rows[(files + 1)..<fallback])
            guard listed.count == 5, listed.allSatisfy({ $0.hasSuffix("[File]") }) else { return "file rows: " + listed.joined(separator: " / ") }
            guard listed[0] == "Zzreport Q1.docx [File]" else { return "first file row: " + listed[0] }
            // Typing on: the rows we have stay only while their names still match; nothing is searched here.
            let narrowed = rootRowsForTest("zzreport q").filter { $0.hasSuffix("[File]") }
            guard narrowed == ["Zzreport Q1.docx [File]", "Zzreport Q2.docx [File]"] else { return "narrowed: " + narrowed.joined(separator: ",") }
            if rootRowsForTest("zzrepoxx").contains("§Files") { return "rows that no longer match were kept" }
            if rootRowsForTest("zz").contains("§Files") { return "file rows for a two-letter search" }
            if rootRowsForTest("2*(3+4)").contains("§Files") { return "file rows under a calculation" }
            if rootRowsForTest("!yt zzreport").contains("§Files") { return "file rows under a bang" }
            _ = rootRowsForTest("zzreport")
            let actions = actionTitlesForTest(on: paths[0]) ?? []
            for want in ["Open [↵]", "Show in Finder [⌘↵]", "Copy Path [⇧↵]", "Quick Look [⌘Y]"] where !actions.contains(want) { return "file actions: " + actions.joined(separator: ", ") }
            guard quickLookURL()?.path == paths[0] else { return "Quick Look's item: \(quickLookURL()?.path ?? "none")" }
            set { $0.rootFileSearch = false }
            if rootRowsForTest("zzreport").contains("§Files") { return "file rows with rootFileSearch off" }
            set { $0.rootFileSearch = true }
            let empty = rootRowsForTest("")
            guard let recent = empty.firstIndex(of: "§Recent Files"), empty.indices.contains(recent + 1), empty[recent + 1] == "Recent One.txt [File]" else { return "empty search: " + empty.joined(separator: " / ") }
            set { $0.recentFiles = false }
            if rootRowsForTest("").contains("§Recent Files") { return "recent files with recentFiles off" }
            return nil
        }
        _ = timeRootFilesForTest(rounds: 50) // warm up
        let cost = timeRootFilesForTest(rounds: 400)
        out["root_files_keystroke_ms"] = String(format: "median %.3f, p95 %.3f, worst %.3f (60 cached paths, filtered by the words typed)", cost.median, cost.p95, cost.worst)
        check("root_files_keystroke") { cost.p95 < 1 ? nil : String(format: "p95 %.3f ms", cost.p95) }
        check("file_scopes_hidden") {
            let home = NSHomeDirectory()
            let dir = FileManager.default.temporaryDirectory.appendingPathComponent("bp-hidden-\(UUID().uuidString)")
            defer { set { $0.fileSearchScopes = []; $0.fileSearchHidden = false }; try? FileManager.default.removeItem(at: dir) }
            guard Settings.shared.data.fileScopes.map(\.path) == [home] else { return "default scope: \(Settings.shared.data.fileScopes)" }
            set { $0.fileSearchScopes = ["/Volumes/Work", "~/Docs", "/volumes/work", "not a path", "~/Docs/", " ~/It's here "] }
            let scopes = Settings.shared.data.fileScopes.map(\.path)
            guard scopes == ["/Volumes/Work", home + "/Docs", home + "/It's here"] else { return "scopes: " + scopes.joined(separator: "|") }
            set { $0.fileSearchScopes = [] }
            if FileSearch.useful(home + "/.config/a.txt", hidden: false) || !FileSearch.useful(home + "/.config/a.txt", hidden: true) { return "dot folders" }
            if FileSearch.useful(home + "/Library/Caches/a.txt", hidden: false) || !FileSearch.useful(home + "/Library/Mail/a.txt", hidden: true) { return "~/Library with hidden off / on" }
            if FileSearch.useful("/p/node_modules/a.js", hidden: true) || FileSearch.useful("/p/.git/config", hidden: true) || !FileSearch.useful(home + "/Documents/a.txt", hidden: false) { return "noise with hidden on" }
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            for name in ["seen.txt", ".dot.txt", "secret.txt"] { FileManager.default.createFile(atPath: dir.appendingPathComponent(name).path, contents: Data()) }
            var secret = dir.appendingPathComponent("secret.txt")
            var values = URLResourceValues()
            values.isHidden = true
            try? secret.setResourceValues(values)
            let plain = FileSearch.browse(dir.path + "/").map(\.lastPathComponent).joined(separator: ",")
            set { $0.fileSearchHidden = true }
            let all = FileSearch.browse(dir.path + "/").map(\.lastPathComponent).joined(separator: ",")
            guard plain == "seen.txt", all == ".dot.txt,secret.txt,seen.txt" else { return "browse: \(plain) | \(all)" }
            // The tests' stand-in for Spotlight walks the fixture with the same rules.
            let walked = RootFileSearch.walk([dir], words: ["txt"], hidden: false).map { ($0 as NSString).lastPathComponent }
            guard walked == ["seen.txt"] else { return "walk: \(walked)" }
            let keys = encodedKeys()
            for k in ["rootFileSearch", "recentFiles", "fileSearchScopes", "fileSearchHidden"] where keys[k] == nil { return "no key " + k }
            return nil
        }

        // ---- 5.17 Fallback commands ----
        check("fallbacks") {
            let q = "zzqq words"
            func tail() -> String {
                prepareSnapshot(mode: .root, query: q, actions: false)
                return hits.compactMap { h -> String? in
                    if h.kind == .web { return "web" }
                    if h.kind == .quicklink { return "link" }
                    if h.action.hasPrefix("cmd:ai:") { return "ai" }
                    return h.action.hasPrefix("cmd:files:") ? "files" : nil
                }.joined(separator: ",")
            }
            defer { set { $0.fallbackCommands = nil; $0.aiProvider = saved.aiProvider } }
            set { $0.fallbackCommands = nil; $0.aiProvider = .none }
            guard tail() == "files,web" else { return "default: " + tail() }
            set { $0.aiProvider = .ollama }
            guard tail() == "files,ai,web" else { return "default with AI: " + tail() }
            guard let link = Settings.shared.data.quicklinks.first(where: \.takesArgument) else { return "no quicklink with an {argument}" }
            let id = "quicklink:" + link.id.uuidString
            set { $0.fallbackCommands = ["web", id.lowercased(), "ai", "files", "quicklink:00000000-0000-0000-0000-000000000000"] }
            guard tail() == "web,link,ai,files" else { return "custom order: " + tail() }
            guard let hit = hits.first(where: { $0.kind == .quicklink }), hit.action == id + "\u{1f}" + q, hit.title == "\(link.name): \(q)" else { return "quicklink fallback: \(hits.map(\.action))" }
            let rows = rootRowsForTest(q)
            guard let header = rows.firstIndex(of: "§Use “\(q)” with…"), rows.count - header == 5, !rows[(header + 1)...].contains(where: { $0.hasPrefix("§") }) else { return "one header over the four: " + rows.joined(separator: " / ") }
            if !link.keyword.isEmpty {
                prepareSnapshot(mode: .root, query: "\(link.keyword) cats", actions: false)
                if hits.filter({ $0.kind == .quicklink && $0.action.hasPrefix(id + "\u{1f}") }).count != 1 { return "the typed quicklink is listed twice" }
            }
            set { $0.fallbackCommands = ["files"] }
            guard tail() == "files" else { return "files only: " + tail() }
            set { $0.fallbackCommands = [] }
            guard tail() == "" else { return "none: " + tail() }
            set { $0.fallbackCommands = ["web", "files"] }
            let items = FallbackCatalog.items(Settings.shared.data)
            let summary = items.prefix(3).map { $0.id + ($0.on ? "+" : "-") }.joined(separator: ",")
            guard summary == "web+,files+,ai-" else { return "catalog: " + summary }
            guard items.contains(where: { $0.id == id && !$0.on }) else { return "quicklinks with an argument aren't offered" }
            guard FallbackCatalog.setting(items) == ["web", "files"], FallbackCatalog.setting(FallbackCatalog.items(SettingsData())) == nil else { return "to setting" }
            guard (encodedKeys()["fallbackCommands"] as? [String])?.count == 2 else { return "fallbackCommands not written" }
            set { $0.fallbackCommands = nil }
            return encodedKeys()["fallbackCommands"] == nil ? nil : "the default is written instead of left unset"
        }

        // ---- 5.22 Root ergonomics ----
        check("disable_deeplink") {
            defer { set { $0.disabledCommands = saved.disabledCommands }; rootIndex.setHidden(Set(saved.disabledCommands)) }
            prepareSnapshot(mode: .root, query: "calculator history", actions: false)
            let actions = actionTitlesForTest(on: "cmd:calc-history") ?? []
            guard actions.contains("Disable Command [⌘⇧D]"), actions.contains("Copy Deeplink") else { return "actions: " + actions.joined(separator: ", ") }
            guard keyForTest(kVK_ANSI_D, [.command, .shift], chars: "d", on: "cmd:calc-history") else { return "⇧⌘D wasn't handled" }
            guard Settings.shared.data.disabledCommands.contains("cmd:calc-history") else { return "not in disabledCommands" }
            prepareSnapshot(mode: .root, query: "calculator history", actions: false)
            if hits.contains(where: { $0.action == "cmd:calc-history" }) { return "a disabled command is still found" }
            set { $0.disabledCommands.append("cmd:emoji") }
            prepareSnapshot(mode: .root, query: "", actions: false)
            if hits.contains(where: { $0.action == "cmd:emoji" }) { return "a disabled command is on the empty search" }
            set { $0.disabledCommands = [] }
            rootIndex.setHidden([])
            prepareSnapshot(mode: .root, query: "calculator history", actions: false)
            guard hits.contains(where: { $0.action == "cmd:calc-history" }) else { return "not back after enabling" }
            prepareSnapshot(mode: .root, query: "betterpalette settings", actions: false)
            if (actionTitlesForTest(on: "cmd:settings") ?? []).contains(where: { $0.hasPrefix("Disable") }) { return "Settings can be disabled" }
            prepareSnapshot(mode: .root, query: "safari", actions: false)
            if let app = hits.first(where: { $0.kind == .app }) {
                let appActions = actionTitlesForTest(on: app.action) ?? []
                if appActions.contains(where: { $0.hasPrefix("Disable") }) || !appActions.contains("Hide from Search [⌘⇧D]") { return "an app's ⇧⌘D: " + appActions.joined(separator: ", ") }
            }
            for action in ["sys:lock", "cmd:clipboard", "/Applications/A & B/app 1.app", "quicklink:0F8FAD5B-D9CB-469F-A165-70867728950E", "ext:svgl/index"] {
                let link = Self.deepLink(for: action)
                guard let url = URL(string: link), url.host == "run",
                      URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems?.first(where: { $0.name == "action" })?.value == action else { return "deeplink \(link)" }
            }
            return Self.deepLink(for: "sys:lock") == "betterpalette://run?action=sys%3Alock" ? nil : Self.deepLink(for: "sys:lock")
        }
        check("favorites_keys_history") {
            defer { set { $0.favorites = saved.favorites; $0.escapeCloses = saved.escapeCloses }; prepareSnapshot(mode: .root, query: "", actions: false) }
            set { $0.favorites = [RecentItem(kind: Kind.command.rawValue, title: "Search Emoji", subtitle: "", action: "cmd:emoji"),
                                  RecentItem(kind: Kind.command.rawValue, title: "Search Fonts", subtitle: "", action: "cmd:fonts"),
                                  RecentItem(kind: Kind.command.rawValue, title: "Search Files", subtitle: "", action: "cmd:files")] }
            func order() -> String { Settings.shared.data.favorites.map { String($0.action.dropFirst(4)) }.joined(separator: ",") }
            prepareSnapshot(mode: .root, query: "", actions: false)
            let first = actionTitlesForTest(on: "cmd:emoji") ?? []
            guard !first.contains(where: { $0.hasPrefix("Move Up") }), first.contains("Move Down in Favorites [⌥⌘↓]") else { return "first favourite's actions: " + first.joined(separator: ", ") }
            guard keyForTest(kVK_DownArrow, [.command, .option], chars: "\u{F701}", on: "cmd:emoji"), order() == "fonts,emoji,files" else { return "⌥⌘↓: " + order() }
            guard selectedHit?.action == "cmd:emoji" else { return "the moved favourite isn't selected" }
            guard runActionForTest(on: "cmd:files", titled: "Move Up in Favorites"), order() == "fonts,files,emoji" else { return "Move Up: " + order() }
            _ = keyForTest(kVK_UpArrow, [.command, .option], chars: "\u{F700}", on: "cmd:fonts") // already first
            guard order() == "fonts,files,emoji" else { return "moved past the top: " + order() }
            // ⌃J / ⌃K move the selection; ⌘Esc goes back to root from a mode, with the search cleared.
            prepareSnapshot(mode: .root, query: "", actions: false)
            guard keyForTest(kVK_ANSI_J, .control, chars: "j", on: hits.first?.action), stateForTest.hasSuffix("|1") else { return "⌃J: " + stateForTest }
            guard keyForTest(kVK_ANSI_K, .control, chars: "k"), stateForTest.hasSuffix("|0") else { return "⌃K: " + stateForTest }
            prepareSnapshot(mode: .emoji, query: "heart", actions: false)
            guard keyForTest(kVK_Escape, .command, chars: "\u{1b}"), stateForTest.hasPrefix("root||") else { return "⌘Esc from Emoji: " + stateForTest }
            set { $0.escapeCloses = true }
            prepareSnapshot(mode: .fonts, query: "ar", actions: false)
            _ = keyForTest(kVK_Escape, .command, chars: "\u{1b}")
            guard stateForTest.hasPrefix("root||") else { return "⌘Esc with escapeCloses: " + stateForTest }
            // Reset Search History: a root command; ↑ has nothing to recall afterwards.
            rememberQueryForTest("zz one")
            rememberQueryForTest("zz two")
            guard rootIndex.catalog.contains(where: { $0.action == "cmd:reset-history" }) else { return "no Reset Search History command" }
            runFromHotkey("cmd:reset-history")
            guard queryHistoryForTest.isEmpty else { return "\(queryHistoryForTest.count) searches left" }
            let sheet = Self.shortcutSheet.map(\.0).joined(separator: "|")
            return sheet.contains("⌘Esc") && sheet.contains("⌃K ⌃J") && sheet.contains("⌘Y") && sheet.contains("⌘⇧D") ? nil : "the shortcut sheet doesn't list them"
        }
        check("quick_look") {
            ClipboardHistory.shared.importItem(SQLiteRead.MaccyItem(text: "bp quick look text", png: nil, app: "", date: Date(), pinned: false))
            ClipboardHistory.shared.reloadNow()
            defer { quickLook.removeTemporaryFiles(); prepareSnapshot(mode: .root, query: "", actions: false) }
            prepareSnapshot(mode: .clipboard, query: "bp quick look text", actions: false)
            guard let clip = selectedClip else { return "no clipboard item" }
            defer { ClipboardHistory.shared.delete(clip.id) }
            guard let url = quickLookURL() else { return "no file for the clipboard item" }
            let attrs = try? FileManager.default.attributesOfItem(atPath: url.path)
            let folder = try? FileManager.default.attributesOfItem(atPath: url.deletingLastPathComponent().deletingLastPathComponent().path)
            guard (try? String(contentsOf: url, encoding: .utf8)) == "bp quick look text", (attrs?[.posixPermissions] as? Int) == 0o600, (folder?[.posixPermissions] as? Int) == 0o700 else { return "the clip's file: \(url.lastPathComponent) \(String(describing: attrs?[.posixPermissions]))" }
            guard url.lastPathComponent == "Copied Text.txt" else { return "named \(url.lastPathComponent)" }
            // Off screen, ⌘Y is the palette's (not the field's) but shows nothing.
            guard keyForTest(kVK_ANSI_Y, .command, chars: "y"), !quickLook.isOpen else { return "⌘Y off screen" }
            quickLook.removeTemporaryFiles()
            return FileManager.default.fileExists(atPath: url.path) ? "the clip's file outlived the preview" : nil
        }

        // ---- 5.25 Workdays, Copy Question and Answer ----
        check("workdays") {
            let cal = Calendar.current
            func day(_ y: Int, _ m: Int, _ d: Int) -> Date { cal.date(from: DateComponents(year: y, month: m, day: d))! }
            let monday = day(2026, 10, 5)
            guard DateMath.workdays(day(2026, 10, 9), day(2026, 10, 12)) == 1, DateMath.workdays(day(2026, 10, 12), day(2026, 10, 9)) == 1,
                  DateMath.workdays(monday, monday) == 0, DateMath.workdays(day(2026, 10, 10), day(2026, 10, 11)) == 0 else { return "workdays()" }
            guard DateMath.addWorkdays(1, to: day(2026, 10, 9)) == day(2026, 10, 12), DateMath.addWorkdays(-1, to: day(2026, 10, 12)) == day(2026, 10, 9),
                  DateMath.addWorkdays(10, to: monday) == day(2026, 10, 19), DateMath.addWorkdays(0, to: monday) == monday else { return "addWorkdays()" }
            for (q, want) in [("workdays until 25 dec 2026", "59 workdays"), ("business days between 1 mar 2027 and 30 jun 2027", "87 workdays"),
                              ("working days between 9 oct 2026 and 12 oct 2026", "1 workday"),
                              ("today + 10 workdays", DateMath.label(day(2026, 10, 19))), ("in 5 working days", DateMath.label(day(2026, 10, 12))),
                              ("in 5 business days", DateMath.label(day(2026, 10, 12))), ("today - 1 workday", DateMath.label(day(2026, 10, 2))),
                              ("days until 25 dec 2026", "81 days"), ("in 45 days", DateMath.label(day(2026, 11, 19)))] {
                guard let h = DateMath.hit(for: q, today: monday), h.title == want, h.detail?.hasPrefix("card\u{1f}") == true else { return "“\(q)” → \(DateMath.hit(for: q, today: monday)?.title ?? "nothing") (want \(want))" }
            }
            return nil
        }
        check("time_left") {
            let cal = Calendar.current
            let today = cal.date(from: DateComponents(year: 2026, month: 12, day: 5))!
            for (q, want) in [("days left to 24 nov 2027", "354 days"), ("Days left to 24 Nov 2026", "11 days"),
                              ("how many days left until 25 dec 2026?", "20 days"), ("days left to 24 dec 2027", "384 days"),
                              ("months left to 24 nov 2027", "11.6 months"), ("years since 1 jan 2000", "26.9 years"),
                              ("time left to 24 dec 2027", "1 year 19 days"), ("how long until 5 dec 2028", "2 years"),
                              ("how much time is left until 20 jan 2027?", "1 month 15 days"), ("time between 1 jan 2024 and 1 mar 2025", "1 year 2 months"),
                              ("days between 1 jan 2024 and 1 mar 2025", "425 days"),
                              ("days to 24nov2027", "354 days"), ("days until dec25", "20 days"), ("time left to 24thnov2027", "11 months 19 days")] {
                guard let h = DateMath.hit(for: q, today: today), h.title == want else { return "“\(q)” → \(DateMath.hit(for: q, today: today)?.title ?? "nothing") (want \(want))" }
            }
            guard DateMath.hit(for: "time left to 24 dec 2027", today: today)?.subtitle.hasSuffix("(384 days)") == true else { return "time left: no day count" }
            for q in ["days left", "days left to the moon", "time to sleep", "how long is a meter"] where DateMath.hit(for: q, today: today) != nil {
                return "“\(q)” answered"
            }
            return nil
        }
        check("copy_question_answer") {
            defer { prepareSnapshot(mode: .root, query: "", actions: false) }
            for (q, want) in [("2*(3+4)", "2*(3+4) = 14"), ("5 km to mi", "5 km to mi = 3.107 mi")] {
                prepareSnapshot(mode: .root, query: q, actions: false)
                guard let first = hits.first, let value = answerValueForTest(), (actionTitlesForTest(on: first.action) ?? []).contains("Copy Question and Answer [⌘⇧C]") else { return "no Copy Question and Answer on “\(q)”" }
                guard Self.questionAndAnswer(q, value).hasPrefix(want) else { return "“\(q)”: " + Self.questionAndAnswer(q, value) }
            }
            prepareSnapshot(mode: .root, query: "workdays until 25 dec 2026", actions: false)
            guard let card = hits.first, (actionTitlesForTest(on: card.action) ?? []).contains("Copy Question and Answer [⌘⇧C]") else { return "no Copy Question and Answer on a date card" }
            prepareSnapshot(mode: .calcHistory, query: "", actions: false)
            if let h = hits.first, (actionTitlesForTest(on: h.action) ?? []).contains(where: { $0.hasPrefix("Copy Question") }) { return "offered outside root search" }
            return nil
        }
        return out
    }
}

extension CGImage {
    /// A small solid image for tests.
    static var testPattern: CGImage {
        let ctx = CGContext(data: nil, width: 64, height: 64, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.setFillColor(CGColor(red: 1, green: 0.5, blue: 0, alpha: 1))
        ctx.fill(CGRect(x: 0, y: 0, width: 64, height: 64))
        return ctx.makeImage()!
    }
}

// MARK: - Placeholders

extension SelfTest {
    /// Snippet placeholders, offsets, modifiers, nested snippets and keyword matching, on a fixed clock
    /// (Sunday 15 March 2026, 14:05 UTC) and a fake clipboard: nothing real is read.
    static func placeholderReport() -> [String: String] {
        var ctx = Placeholders.Context()
        ctx.now = Date(timeIntervalSince1970: 1_773_583_509) // 2026-03-15 14:05:09 UTC
        ctx.timeZone = TimeZone(identifier: "UTC")!
        ctx.locale = Locale(identifier: "en_US")
        ctx.calendar = Calendar(identifier: .gregorian)
        let history = ["  Hello World  ", "older", "oldest"]
        ctx.clipboard = { history.indices.contains($0) ? history[$0] : "" }
        ctx.selection = { "a&b \"c\"" }
        ctx.uuid = { "UUID-1" }
        let snippets = [
            "sig": "Best,\n{argument name=\"who\" default=\"Sam\"}",
            "loopa": "A{snippet name=\"loopB\"}", "loopb": "B{snippet name=\"loopA\"}",
            "self": "x{snippet name=\"self\"}", "cur": "<{cursor}>",
        ]
        ctx.snippet = { snippets[$0] }
        func x(_ text: String, _ args: [String: String] = [:], name: String? = nil) -> String {
            var c = ctx
            c.arguments = args
            return Placeholders.expand(text, c, name: name).text
        }
        var out: [String: String] = [:]
        out["date"] = x("{date}")
        out["time"] = x("{time}")
        out["datetime"] = x("{datetime}")
        out["day"] = x("{day}")
        out["day_fr"] = x("{day locale=\"fr-FR\"}")
        out["format"] = x("{date format=\"yyyy-MM-dd\"}")
        out["format_smart_quotes"] = x("{date format=“yyyy”}")
        out["format_literal"] = x("{date format=\"h:mm 'on' EEEE\"}")
        out["offsets"] = ["+3d", "-2w", "+1M", "+1y", "-1d +2y"].map { x("{date format=\"yyyy-MM-dd\" offset=\"\($0)\"}") }.joined(separator: " ")
        out["offset_time"] = x("{time format=\"HH:mm\" offset=\"+2h -30m\"}")
        out["clipboard"] = x("[{clipboard}]")
        out["clipboard_offsets"] = x("{clipboard offset=1}|{clipboard offset=2}|{clipboard offset=9}")
        out["modifiers"] = x("{clipboard | trim | uppercase}|{clipboard|trim|lowercase}|{clipboard | trim | percent-encode}")
        out["selection"] = x("{selection} {selection | percent-encode} {selection | json-stringify}")
        out["uuid_unknown_json"] = x("{uuid} {foo} {\"a\": 1} {date") // unknown names and JSON stay as typed
        let cursor = Placeholders.expand("Hi {cursor}there{cursor}", ctx)
        out["cursor"] = "\(cursor.text)|\(cursor.afterCursor)"
        let tone = "I am {argument name=\"tone\" default=\"happy\" options=\"happy, sad\"}, {argument name=\"tone\"}"
        out["argument_list"] = Placeholders.arguments(in: tone + " {argument} {argument default=\"z\"} {snippet name=\"sig\"}", snippet: ctx.snippet)
            .map { "\($0.key)=\($0.name):\($0.defaultValue):\($0.options.joined(separator: "/"))" }.joined(separator: " ")
        out["argument_values"] = x(tone, ["tone": "sad"]) + " | " + x(tone) + " | " + x("{argument} + {argument} + {argument default=\"z\"}", ["#1": "a", "#2": "b"])
        out["nested"] = x("Thanks!\n{snippet name=\"Sig\"}") + " | " + x("{snippet name=\"sig\"}", ["who": "Bob"])
        out["recursion"] = x("{snippet name=\"loopA\"}") + "|" + x("{snippet name=\"self\"}", name: "self") + "|" + x("{snippet name=\"missing\"}")
        let nestedCursor = Placeholders.expand("1{snippet name=\"cur\"}2", ctx)
        out["nested_cursor"] = "\(nestedCursor.text)|\(nestedCursor.afterCursor)"
        var preview = ctx
        preview.preview = true
        out["preview"] = Placeholders.expand("{clipboard} {selection} {argument name=\"who\"} {argument default=\"d\"}", preview).text
        out["uses"] = "\(Placeholders.uses("selection", in: "a {snippet name=\"wrap\"}", snippet: { $0 == "wrap" ? "{selection}" : nil })) \(Placeholders.uses("selection", in: "{clipboard}"))"
        // Quicklinks: values percent-encoded unless `raw`; the typed text fills {argument}.
        var link = ctx
        link.encode = { $0.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? $0 }
        link.fallbackArgument = "c d"
        out["quicklink"] = Placeholders.expand("https://x.test/s?q={argument}&y={date format=\"yyyy\"}&s={selection | percent-encode}&r={clipboard offset=1 | raw}", link).text
        out["quicklink_target"] = Quicklink(name: "t", url: "https://x.test/?q={argument}", keyword: "").target(argument: "a b")?.absoluteString ?? "-"
        // Keyword matching for each expansion mode.
        let a = Snippet(name: "sig", keyword: ";sig", text: ""), b = Snippet(name: "short", keyword: "sig", text: "")
        let table = [(keyword: ";sig", snippet: a), (keyword: "sig", snippet: b)]
        func m(_ buffer: String, _ mode: SnippetOptions.Mode, words: Bool = true) -> String {
            var o = SnippetOptions()
            o.mode = mode
            o.withinWords = words
            guard let r = SnippetExpander.match(buffer: buffer, typed: String(buffer.last!), table: table, options: o) else { return "-" }
            return "\(r.snippet.name)/\(r.delete)/\(r.suffix)"
        }
        out["match"] = [
            m("hi;sig", .immediately), m("abcsig", .immediately), m("abcsig", .immediately, words: false), m("abc sig", .immediately, words: false),
            m(";sig ", .delimiterKeep), m(";sig.", .delimiterDiscard), m(";sig", .delimiterKeep), m(";sigx ", .delimiterKeep),
        ].joined(separator: " ")
        return out
    }
}

enum SelfTest {
    static let files = FileSearch()
    static let aiChat = AIChat()
    static var scriptOutput = "-"
    static let mcpChat = AIChat()
    static let skillChat = AIChat()
    static let visionChat = AIChat()
    static let memoryChat = AIChat()
    static let memoryChat2 = AIChat()
    static var memoryFollowUpStarted = false
    static var mcpApprovals = 0
    static var rootFilesPipeline = "pending"

    /// Root search's files end to end, before the report: a temp folder with a few files is the only folder to
    /// search (test runs walk it instead of asking Spotlight); typing waits for nothing, the rows land later with
    /// the selection kept, typing on narrows them at once, and the next answer replaces them.
    static func rootFilesPipelineTest(_ p: Palette) {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("bp-rootfiles-\(UUID().uuidString)")
        try? FileManager.default.createDirectory(at: dir.appendingPathComponent("node_modules"), withIntermediateDirectories: true)
        for (i, name) in ["zzwalk alpha.md", "zzwalk beta.md", ".hidden zzwalk.txt", "other.txt", "node_modules/zzwalk.js"].enumerated() {
            FileManager.default.createFile(atPath: dir.appendingPathComponent(name).path, contents: Data("x".utf8),
                                           attributes: [.modificationDate: Date().addingTimeInterval(Double(i) * 60 - 3600)])
        }
        func fileRows() -> String { p.hits.filter { $0.kind == .file }.map(\.title).joined(separator: ",") }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) {
            Settings.shared.data.fileSearchScopes = [dir.path]
            p.prepareSnapshot(mode: .root, query: "zzwalk", actions: false)
            let before = "before=\(fileRows().isEmpty ? "none" : fileRows()) selected=\(p.selectedHit?.action ?? "-")"
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) {
                let landed = "files=\(fileRows()) kept=\(p.selectedHit?.action ?? "-") section=\(p.results.rows.contains { $0.section == "Files" })"
                p.typeForTest("zzwalk be")
                let narrowed = "narrowed=\(fileRows())"
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) {
                    rootFilesPipeline = [before, landed, narrowed, "after=\(fileRows())"].joined(separator: " ")
                    Settings.shared.data.fileSearchScopes = []
                    try? FileManager.default.removeItem(at: dir)
                    p.prepareSnapshot(mode: .root, query: "", actions: false)
                    // Then the screenshot grid (its thumbnails are made while the report waits): it stays in
                    // Screenshots until the report, so nothing else may change the mode after this.
                    p.selfTestGridsStart()
                }
            }
        }
    }

    static func runIfRequested(_ delegate: AppDelegate) {
        if ExtTest.runIfRequested() { return }
        if AITest.runIfRequested(delegate) { return } // --ai-test: saved chats, models, AI commands, the translator, remote MCP (SelfTestAI.swift)
        guard let i = CommandLine.arguments.firstIndex(of: "--selftest") else { return }
        files.search("scope md") // results arrive on the main queue while we wait below
        // OCR: an image with known text goes into the (isolated) clipboard store; searched in the report.
        let ocrImage = NSImage(size: NSSize(width: 520, height: 120), flipped: false) { r in
            NSColor.white.setFill(); r.fill()
            ("Invoice 4271 Rabat" as NSString).draw(at: NSPoint(x: 20, y: 40), withAttributes: [.font: NSFont.systemFont(ofSize: 44, weight: .semibold), .foregroundColor: NSColor.black])
            return true
        }
        if let tiff = ocrImage.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
            ClipboardHistory.shared.importItem(SQLiteRead.MaccyItem(text: nil, png: png, app: "", date: Date(), pinned: false))
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { ClipboardHistory.shared.recognizeTextInPendingImages() }
        }
        _ = Favicons.icon(for: "https://github.com") {}
        // Script commands: a Raycast-format script in the (isolated) scripts folder is indexed and runs with its argument.
        let script = ScriptCommands.directory.appendingPathComponent("selftest.sh")
        try? FileManager.default.createDirectory(at: ScriptCommands.directory, withIntermediateDirectories: true)
        FileManager.default.createFile(atPath: script.path, contents: Data("#!/bin/bash\n# @raycast.schemaVersion 1\n# @raycast.title BP Selftest Script\n# @raycast.mode compact\n# @raycast.argument1 { \"type\": \"text\", \"placeholder\": \"name\" }\necho start\necho \"hi $1\"\n".utf8), attributes: [.posixPermissions: 0o755])
        let inline = ScriptCommands.directory.appendingPathComponent("inline.sh")
        FileManager.default.createFile(atPath: inline.path, contents: Data("#!/bin/bash\n# @raycast.schemaVersion 1\n# @raycast.title BP Inline Script\n# @raycast.mode inline\n# @raycast.refreshTime 1h\necho first\necho inline ok\n".utf8), attributes: [.posixPermissions: 0o755])
        delegate.palette.reloadIndexes()
        startScriptFolderTest(delegate.palette)
        startAppWatcherTest(delegate.palette)
        delegate.palette.prepareSnapshot(mode: .root, query: "bp inline script", actions: false) // shows the row: the script runs
        if let c = ScriptCommands.scan().first(where: { $0.title == "BP Selftest Script" }) {
            ScriptCommands.run(c, arguments: ["there"]) { ok, output in scriptOutput = "\(ok) \(c.mode) args=\(c.arguments.count) " + output.replacingOccurrences(of: "\n", with: " | ") }
        }
        AppStats.shared.start() // CPU needs two samples
        rootFilesPipelineTest(delegate.palette)
        // MCP end to end (scripts/test.sh): a mock OpenAI-style endpoint asks for a tool from a mock stdio server.
        let env = ProcessInfo.processInfo.environment
        if let base = env["BP_MCP_TEST_AI"], let server = env["BP_MCP_TEST_SERVER"] {
            Settings.shared.data.mcpServers = [MCPServerConfig(name: "mock", command: "python3", args: [server])]
            Settings.shared.data.mcpConfirm = true
            Settings.shared.data.aiProvider = .openai
            Settings.shared.data.aiBaseURL = base
            Settings.shared.data.aiModel = "mock"
            // Skills: a test SKILL.md in an isolated folder; an agent whose instructions must reach the model.
            let skillDir = Settings.directory.appendingPathComponent("skills-test/bp-test-skill")
            try? FileManager.default.createDirectory(at: skillDir, withIntermediateDirectories: true)
            try? "---\nname: bp-test-skill\ndescription: Test skill for the self-test\n---\n# Test\nBP-SKILL-OK follow these steps\n".write(to: skillDir.appendingPathComponent("SKILL.md"), atomically: true, encoding: .utf8)
            Settings.shared.data.skillFolders = [skillDir.deletingLastPathComponent().path]
            mcpChat.send("What is 2 + 3?") {
                guard mcpChat.pendingApproval != nil else { return }
                mcpApprovals += 1
                DispatchQueue.main.async { mcpChat.answerApproval(true) }
            }
            skillChat.agent = AIAgent(name: "Tester", instructions: "AGENT-MARK", useMCP: false)
            skillChat.send("use the skill please") {}
            // Screen awareness: an attached PNG goes to the provider in its image format.
            if let png = ImageText.png(CGImage.testPattern) { visionChat.attachments = [png] }
            visionChat.send("what is on my screen?") {}
            _ = Translator.translation(Translator.Request(text: "good morning", target: "fr")) {}
            delegate.palette.fetchAIEmoji("celebrating a launch")
            // Personalization: the profile and a remembered fact reach the next chat's system prompt.
            Settings.shared.data.aiProfile = "PROFILE-MARK"
            Settings.shared.data.aiMemory = true
            memoryChat.send("remember that I like tea") {
                guard !memoryChat.isStreaming, !memoryFollowUpStarted else { return }
                memoryFollowUpStarted = true
                memoryChat2.send("What do I like?") {}
            }
        }
        if let mock = ProcessInfo.processInfo.environment["BP_AI_MOCK"] {
            aiChat.send("Say hello", override: (.openai, mock, "mock")) {}
        }
        let output = CommandLine.arguments.indices.contains(i + 1) ? CommandLine.arguments[i + 1] : "/dev/stdout"
        // Give the rates download a moment (cached rates load instantly).
        DispatchQueue.main.asyncAfter(deadline: .now() + 4) {
            var report = delegate.palette.selfTestReport()
            report["inhibit"] = delegate.inhibitSelfTest()
            report["script_folders"] = scriptFolderReport(delegate.palette)
            report["app_watcher"] = appWatcherReport(delegate.palette)
            report["calendar"] = calendarReport(delegate.palette)
            report["managed"] = Settings.shared.policy.isActive // no profile or BP_MANAGED_JSON in a plain run
            report["vision"] = visionChat.lastAnswer
            report["emoji_ai"] = delegate.palette.aiEmojiForTests("celebrating a launch").joined()
            report["memory"] = memoryChat.lastAnswer.replacingOccurrences(of: "\n", with: " ") + " | " + memoryChat2.lastAnswer + " | " + AIMemory.shared.facts.map(\.text).joined(separator: ",")
            report["translation"] = Translator.translation(Translator.Request(text: "good morning", target: "fr")) {} ?? "pending"
            report["translation_parse"] = Translator.parse("translate good morning to french").map { "\($0.text)|\($0.target)" } ?? "-"
            report["skill_loop"] = skillChat.lastAnswer.replacingOccurrences(of: "\n", with: " ")
            report["skills_found"] = Skills.scan().map(\.name)
            report["mcp_tool_loop"] = "\(mcpApprovals) approval(s): " + mcpChat.lastAnswer.replacingOccurrences(of: "\n", with: " ")
            let data = try! JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys])
            FileManager.default.createFile(atPath: output, contents: data)
            NSApp.terminate(nil)
        }
    }
}

// `BetterPalette --snapshot <dir>`: renders the palette offscreen in several states to PNGs.
// Behind-window blur doesn't render offscreen, so a neutral backdrop is composited underneath.
extension Palette {
    func snapshot(_ mode: Mode, query: String, actions: Bool = false, dark: Bool, backdrop: NSColor? = nil, numbers: Bool = false, actionFilter: String = "", prepare: Bool = true, to path: String) {
        panel.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        if prepare { prepareSnapshot(mode: mode, query: query, actions: actions) }
        showNumbersForSnapshot(numbers)
        if !actionFilter.isEmpty { filterActionsForSnapshot(actionFilter) }
        guard let view = panel.contentView else { return }
        view.layoutSubtreeIfNeeded()
        guard let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
        view.cacheDisplay(in: view.bounds, to: rep)
        let size = view.bounds.size
        let out = NSImage(size: size, flipped: false) { r in
            (backdrop ?? (dark ? NSColor(white: 0.16, alpha: 1) : NSColor(white: 0.94, alpha: 1))).setFill()
            NSBezierPath(roundedRect: r, xRadius: 14, yRadius: 14).fill()
            rep.draw(in: r)
            return true
        }
        if let tiff = out.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
            try? png.write(to: URL(fileURLWithPath: path))
        }
    }
}

enum Snapshot {
    static func runIfRequested(_ delegate: AppDelegate) {
        guard let i = CommandLine.arguments.firstIndex(of: "--snapshot"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let dir = CommandLine.arguments[i + 1]
        try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
        AppStats.shared.start() // CPU needs two samples before the running-apps shot
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) {
            let p = delegate.palette
            Icons.renderLogosInline = true
            let shots: [(String, Mode, String, Bool)] = [
                ("1-root-empty", .root, "", false), ("2-root-saf", .root, "saf", false), ("3-currency", .root, "100 usd", false),
                ("4-units", .root, "5 km to mi", false), ("5-bang", .root, "!yt lofi", false), ("6-actions", .root, "safari", true),
                ("7-clipboard", .clipboard, "", false), ("8-emoji", .emoji, "heart", false), ("9-logos", .logos, "git", false),
                ("10-time", .root, "time in tokyo", false), ("12-kw-clip", .root, "clip", false), ("13-kw-jump", .root, "cb git", false),
                ("14-kw-e", .root, "e", false), ("15-kw-emoji", .root, "emoji", false), ("16-kw-google", .root, "google", false), ("17-snippets", .snippets, "", false), ("18-root-shrug", .root, "shrug", false), ("19-ai", .ai, "", false),
            ]
            for (name, mode, q, actions) in shots {
                p.snapshot(mode, query: q, actions: actions, dark: true, to: "\(dir)/\(name).png")
            }
            p.snapshot(.root, query: "safari", dark: false, to: "\(dir)/11-light.png")
            p.snapshot(.root, query: "cl", dark: true, backdrop: .white, to: "\(dir)/30-dark-on-white.png")
            p.snapshot(.root, query: "cl", dark: true, numbers: true, to: "\(dir)/31-cmd-numbers.png")
            p.snapshot(.running, query: "", dark: true, to: "\(dir)/32-running-stats.png")
            p.snapshot(.windows, query: "o", dark: true, to: "\(dir)/46-switch-windows.png") // SwitchWindows.FakeWorld, not your windows
            p.snapshotFooter([.init(label: "Paste to Claude", keys: ["↵"]), .init(label: "Copy OCR Text", keys: ["⌘", "⇧", "C"], preview: "text"), .init(label: "Actions", keys: ["⌘", "K"])],
                             hovered: 1, to: "\(dir)/47-footer-hover.png")
            p.snapshot(.root, query: "cl", dark: false, backdrop: .white, to: "\(dir)/33-light-on-white.png")
            AppStats.shared.stop()
            p.snapshot(.root, query: "safari", actions: true, dark: true, actionFilter: "copy", to: "\(dir)/34-actions-filter.png")
            p.statusForSnapshot("Converting 1 image…")
            p.snapshot(.files, query: "/System/Applications/", dark: true, to: "\(dir)/44-status-progress.png")
            p.statusForSnapshot("Saved photo.jpg", .success)
            p.snapshot(.files, query: "/System/Applications/", dark: true, to: "\(dir)/45-status-done.png")
            p.statusForSnapshot(nil)
            p.snapshot(.fonts, query: "hel", dark: true, to: "\(dir)/36-fonts.png")
            p.snapshot(.emoji, query: "", dark: true, to: "\(dir)/42-emoji-grid.png") // first pass queues the bitmaps
            p.snapshot(.displays, query: "", dark: true, to: "\(dir)/37-displays.png")
            p.snapshot(.files, query: "/System/Applications/", dark: true, to: "\(dir)/38-browse.png") // the same on every Mac
            p.snapshot(.root, query: "days until 25 dec", dark: true, to: "\(dir)/39-date-card.png")
            p.snapshot(.root, query: "#ff8800", dark: true, to: "\(dir)/40-colour.png")
            p.snapshot(.shortcuts, query: "", dark: true, to: "\(dir)/41-shortcuts.png")
            // ROADMAP 5.8 and 5.9: a formatted item, the Email filter, a quicklink's second argument, an emoji icon.
            for (n, extra) in ["clipboard-rich", "clipboard-emails", "quicklink-args", "quicklink-icon"].enumerated() {
                p.prepareSnapshotExtras(extra)
                p.snapshot(.root, query: "", dark: true, prepare: false, to: "\(dir)/\(47 + n)-\(extra).png")
            }
            // Calendar actions (no Calendar access in a test run: fixture calendars, nothing saved).
            p.snapshot(.calendar, query: "lunch with sam tomorrow 1pm", dark: true, to: "\(dir)/51-calendar-create.png")
            p.openFirstHitForSnapshot()
            p.snapshot(.prompt, query: "", dark: true, prepare: false, to: "\(dir)/52-calendar-confirm.png")
            p.snapshot(.calendar, query: "free", dark: true, to: "\(dir)/53-calendar-availability.png")
            // Ask AI's views (PaletteAI.swift), on made-up chats, models and a translation.
            let ai = p.prepareAISnapshots()
            for (name, view) in [("54-ai-chat-code", "chat"), ("55-ai-chats", "history"), ("56-ai-model", "models"), ("57-translator", "translate"), ("58-translate-languages", "languages")] {
                ai(view)
                p.snapshot(.ai, query: "", dark: true, prepare: false, to: "\(dir)/\(name).png")
            }
            ai("chat")
            p.openActions()
            p.snapshot(.ai, query: "", dark: true, prepare: false, to: "\(dir)/59-ai-chat-actions.png")
            p.closeActions()
            ai("done")
            // Files in root search and Recent Files: a temp folder's files, answered as if Spotlight had found them.
            let fixture = FileManager.default.temporaryDirectory.appendingPathComponent("bp-snapshot-files-\(UUID().uuidString)")
            try? FileManager.default.createDirectory(at: fixture, withIntermediateDirectories: true)
            let names = ["Quarterly Report Q3.pdf", "Quarterly Report Q2.pdf", "report-notes.md", "Report Draft.docx", "report.csv", "Old Report.key"]
            let files = names.map { fixture.appendingPathComponent($0).path }
            for f in files { FileManager.default.createFile(atPath: f, contents: Data("BetterPalette snapshot\n".utf8)) }
            p.useRootFilesForTest(query: "report", paths: files, recent: [files[3], files[0], files[2]])
            p.snapshot(.root, query: "report", dark: true, to: "\(dir)/60-root-files.png")
            p.snapshot(.root, query: "", dark: true, to: "\(dir)/61-recent-files.png")
            p.useRootFilesForTest(query: "", paths: [], recent: nil)
            try? FileManager.default.removeItem(at: fixture)
            p.snapshot(.root, query: "workdays until 25 dec", dark: true, to: "\(dir)/62-workdays-card.png")
            p.snapshot(.root, query: "2*(3+4)", actions: true, dark: true, to: "\(dir)/63-copy-question-answer.png")
            // The built-in grids and the emoji extras (ROADMAP 5.19, 5.24): made-up screenshots, never yours.
            p.snapshot(.logos, query: "", dark: true, to: "\(dir)/60-logos-grid.png")
            p.snapshot(.logos, query: "git", dark: false, to: "\(dir)/61-logos-grid-light.png") // GitHub's black logo in the label colour
            let shotsDir = TestFixtures.screenshots(count: 10)
            let made = Screenshots.scan([shotsDir], filterFirst: false)
            Screenshots.shared.useForTest(made, texts: Dictionary(uniqueKeysWithValues: made.enumerated().map { ($1.url.path, $0 == 0 ? "Invoice 4711\nTotal due" : "") }))
            TileImageCache.inline = true
            p.snapshot(.screenshots, query: "", dark: true, to: "\(dir)/62-screenshots-grid.png")
            p.snapshot(.screenshots, query: "date:2026", dark: false, to: "\(dir)/63-screenshots-light.png")
            TileImageCache.inline = false
            try? FileManager.default.removeItem(at: shotsDir)
            let emoji = Settings.shared.data
            func emojiExtras(_ on: Bool) {
                Settings.shared.data.emojiPins = on ? ["\u{1F680}", "\u{1F44B}", "\u{2764}\u{FE0F}", "\u{1F44D}"] : emoji.emojiPins
                Settings.shared.data.emojiSkinTone = on ? "medium" : emoji.emojiSkinTone
            }
            emojiExtras(true)
            p.snapshot(.emoji, query: "", dark: true, to: "\(dir)/64-emoji-pinned-toned.png") // first pass queues the bitmaps
            emojiExtras(false)
            p.prepareSnapshot(mode: .files, query: "scope md", actions: false)
            DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) { // Spotlight results, then the Quick Look thumbnail
                // The files shot reuses the state prepared above, so it must come before any other mode.
                p.snapshot(.files, query: "scope md", dark: true, prepare: false, to: "\(dir)/35-files-preview.png")
                p.snapshot(.emoji, query: "point", dark: true, to: "\(dir)/43-emoji-point.png")
                p.snapshot(.emoji, query: "", dark: true, to: "\(dir)/42-emoji-grid.png")
                emojiExtras(true)
                p.snapshot(.emoji, query: "", dark: true, to: "\(dir)/64-emoji-pinned-toned.png")
                p.prepareSkinToneSnapshot()
                p.snapshot(.prompt, query: "", dark: true, prepare: false, to: "\(dir)/65-emoji-skin-tone.png")
                emojiExtras(false)
                ExtTest.snapshots(p, dir: dir) { NSApp.terminate(nil) }
            }
        }
    }
}

// `BetterPalette --ext-test <extension>/<command> [out.json] [options]`: runs an installed Raycast
// extension command headlessly through ExtensionHost and reports what it rendered. Side effects are
// captured, never performed: clipboard writes, opens, HUDs, alerts and notifications (and the real
// clipboard is never read). Extension data and preferences live in the isolated test folder.
//
// svgl/index runs the original deep check: local filtering, the search-bar dropdown, an action
// that copies, and push/pop. Every other command gets the generic check: wait for the full
// render, report the view (list/grid/detail/form, items, detail and metadata, form fields),
// optionally type a search, then run one action of the first item and report what it did.
//
// Options:
//   --ext-query <text>     type this into the search bar after the first render
//   --ext-action <n>       run the n-th action of the first item (default 0; -1 runs none)
//   --ext-delay <seconds>  wait this long after the render (and query) before running the action
//   --ext-prefs <json>     preference values to save (isolated preferences.json) before launching
//   --ext-prefs-form       drive the preferences form instead: edit each field, save, check the file
//   --ext-args <json>      launch arguments (commands with manifest `arguments`)
//   --ext-form <json>      after the action, if it shows a Form: fill these fields by id, then submit
//   --ext-storage <json>   LocalStorage to start with (the isolated storage.json)
//   --ext-timeout <s>      how long to wait for the full render (default 30; no-view: 20)
//   --ext-toast-action     at the end, run the first toast action (Toast.primaryAction) if one is showing
//   --ext-menu-click <t>   menu-bar commands: the item to click (title; default: the first enabled one)
// Menu-bar commands get their own check (ExtensionMenuBar.swift): the menu their tree turns into,
// an in-process reload, then a click on an item after the command has stopped (it runs again first).
// `--ext-test @selftest` runs a built-in test extension through the runtime: OAuth PKCE (state,
// verifier, our redirect URI, the redirect, token storage, Raycast's proxy refused), toast actions,
// AI.ask streaming, canAccess(AI), getSelectedText and getSelectedFinderItems.
// `--ext-test @compat` does the same for WindowManagement, BrowserExtension, trash/open/showInFinder,
// runInTerminal and native swift: modules, against fixtures (see compatTestExtension).
// Stubs: BP_TEST_SELECTION, BP_TEST_FINDER_SELECTION (paths, one per line), BP_AI_PROVIDER=apple
// or BP_AI_MOCK=<OpenAI-compatible URL>; without them selection and AI fail as they would unset.
// `--snapshot` also shoots the svgl grid when it's installed.
enum ExtTest {
    static func runIfRequested() -> Bool {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: "--ext-test") else { return false }
        let target = args.indices.contains(i + 1) ? args[i + 1] : "svgl/index"
        let output = args.indices.contains(i + 2) && !args[i + 2].hasPrefix("--") ? args[i + 2] : "/dev/stdout"
        func option(_ name: String) -> String? {
            guard let j = args.firstIndex(of: name) else { return nil }
            return args.indices.contains(j + 1) ? args[j + 1] : ""
        }
        func finish(_ report: [String: Any]) {
            let data = (try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys])) ?? Data()
            FileManager.default.createFile(atPath: output, contents: data)
            NSApp.terminate(nil)
        }
        if target == "@selftest" { selfTestExtension(finish); return true }
        if target == "@compat" { compatTestExtension(finish); return true }
        guard let (ext, command) = ExtensionRegistry.find("ext:" + target) else {
            finish(["error": "not installed: \(target) (in \(ExtensionRegistry.installDirectory.path))"])
            return true
        }
        if let json = option("--ext-prefs"), let dict = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any] {
            ExtensionRegistry.savePreferences(ext, dict)
        }
        if let json = option("--ext-storage"), let dict = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any],
           let data = try? JSONSerialization.data(withJSONObject: dict) { // seeds the isolated LocalStorage
            try? data.write(to: ExtensionRegistry.dataDirectory(for: ext.name).appendingPathComponent("storage.json"))
        }
        if command.isMenuBar { menuBarTest(ext, command, option, finish); return true }
        let runtimeWasInstalled = NodeRuntime.isInstalled
        let host = ExtensionHost(extension: ext, command: command)
        let view = ExtensionView(host: host)
        var clipboard: [[String: Any]] = []
        var events: [String] = []
        var status: [String] = []
        var launched: [String] = []
        func note(_ e: String) {
            let e = String(e.prefix(160))
            if let last = events.last, last.hasPrefix(e) {
                // collapse repeats: "text ×3"
                let n = (Int(last.dropFirst(e.count).trimmingCharacters(in: CharacterSet(charactersIn: " ×"))) ?? 1) + 1
                events[events.count - 1] = "\(e) ×\(n)"
            } else if events.count < 40 {
                events.append(e)
            }
        }
        host.clipboardOverride = { clipboard.append($0) }
        host.sideEffectOverride = { method, params in
            let detail = (params["target"] as? String) ?? (params["text"] as? String) ?? ((params["payload"] as? [String: Any])?["title"] as? String) ?? ""
            note("\(method) \(detail)")
        }
        host.onCloseMainWindow = { note("closeMainWindow") }
        host.onPopToRoot = { note("popToRoot") }
        host.onToast = { text, style in note("toast[\(style)] \(text)") }
        host.onLaunchCommand = { action, options in launched.append("\(action) \(options.type)"); note("launchCommand \(action)") }
        host.onBackgroundLaunch = { action, options in
            let refusal = ExtensionBackground.refusal(action)
            launched.append("\(action) \(options.type)" + (refusal.map { " refused: \($0)" } ?? ""))
            note("launchCommand \(action) in the background")
            return refusal
        }
        host.onStatus = { status.append($0); FileHandle.standardError.write(Data(($0 + "\n").utf8)) }
        var report: [String: Any] = ["extension": ext.name, "command": command.name, "mode": command.mode, "node_runtime_preinstalled": runtimeWasInstalled]
        func ms(_ d: Date?) -> Any { d.map { Int($0.timeIntervalSince(host.startedAt) * 1000) } ?? NSNull() }
        func summary() -> [String: Any] {
            ["items": view.visible.count, "first_titles": view.visible.prefix(5).map(\.title), "dropdown": view.dropdownLabel as Any? ?? NSNull(),
             "renders": host.renderCount, "loading": view.isLoading]
        }

        /// Polls until `done()` holds and no render arrived for `quiet` seconds (or `timeout`).
        func wait(quiet: Double = 1.0, timeout: Double = 30, _ done: @escaping () -> Bool, then: @escaping (Bool) -> Void) {
            let deadline = Date().addingTimeInterval(timeout)
            func tick() {
                let lastRender = host.lastRenderAt ?? .distantPast
                if view.failure != nil { then(false); return }
                if done(), Date().timeIntervalSince(lastRender) >= quiet { then(true); return }
                if Date() > deadline { then(false); return }
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.05, execute: tick)
            }
            tick()
        }

        func finishUp() {
            if option("--ext-toast-action") != nil, let toast = host.toastActions.first, report["ran_toast_action"] == nil {
                report["ran_toast_action"] = toast.title
                let before = events.count + clipboard.count
                host.runToastAction(toast)
                wait(quiet: 0.5, timeout: 8, { events.count + clipboard.count > before }) { _ in
                    report["after_toast_action"] = describe()
                    report["clipboard_captured_after_toast_action"] = clipboard.map { ["method": $0["method"] ?? "", "text_start": String(($0["text"] as? String ?? "").prefix(60))] }
                    finishUp()
                }
                return
            }
            report["events"] = events
            report["launched_commands"] = launched
            report["runtime_status"] = status
            report["requests"] = host.requestCounts
            report["unimplemented_requests"] = host.unimplemented
            // WindowManagement ran against the test fixture (ExtensionWindows.FakeWorld): where its windows ended up.
            if let fake = ExtensionWindows.fake, host.requestCounts.keys.contains(where: { $0.hasPrefix("BP/") && ($0.contains("Window") || $0.contains("Desktop")) }) {
                report["fixture_windows"] = fake.layout
            }
            report["node_runtime"] = NodeRuntime.executable.path
            report["node_runtime_installed"] = NodeRuntime.isInstalled
            host.stop()
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { finish(report) }
        }

        /// What the current view shows, whatever its type.
        func describe() -> [String: Any] {
            var d: [String: Any] = ["view_type": view.current?.kind ?? "none", "depth": view.stack.count, "title": view.title,
                                    "items": view.visible.count, "first_titles": view.visible.prefix(5).map(\.title),
                                    "rows": view.rows().prefix(8).map { r in [r.title, r.subtitle, r.accessory].filter { !$0.isEmpty }.joined(separator: " | ") },
                                    "actions": view.actions(at: 0).map { "\($0.title)  \($0.shortcut)" }, "placeholder": view.placeholder,
                                    "loading": view.isLoading, "failure": view.failure as Any? ?? NSNull()]
            if let s = view.current {
                d["sections"] = Array(Set(view.visible.compactMap(\.section))).count
                if s.kind == "grid" {
                    d["grid"] = ["columns": s.grid.columns, "aspect": s.grid.aspect, "fill": s.grid.fill, "inset": s.grid.inset, "draws_grid": view.showsGrid]
                }
                if s.kind == "detail" || view.showsSideDetail {
                    let md = view.isDetailView ? s.markdown : view.item(at: 0)?.detail
                    let meta = view.isDetailView ? s.metadata.count : (view.item(at: 0)?.detailMetadata.count ?? 0)
                    let text = view.detailAttributed(at: 0, width: 440)
                    d["detail"] = ["markdown_chars": md?.count ?? 0, "markdown_start": String((md ?? "").prefix(80)), "metadata_entries": meta,
                                   "rendered_chars": text.length, "rendered_start": String(text.string.prefix(100))]
                }
                if s.kind == "form" {
                    d["form_fields"] = s.fields.map { "\($0.kind) \($0.id): \($0.title)" }
                }
            }
            if let dd = view.current?.dropdown { d["dropdown"] = ["value": view.dropdownLabel as Any? ?? NSNull(), "options": dd.items.count] }
            if view.prefsForm != nil { d["preferences_form"] = true }
            if !host.toastActions.isEmpty { d["toast_actions"] = host.toastActions.map { "\($0.title)  \($0.shortcut?.label ?? "")" } }
            return d
        }

        // MARK: Preferences form
        if option("--ext-prefs-form") != nil {
            view.showPreferences(after: .relaunch)
            report["form_before"] = describe()
            let fields = view.prefsForm?.fields ?? []
            var edited: [String: String] = [:]
            for (index, f) in fields.enumerated() {
                view.selectionChanged(to: index)
                switch f.kind {
                case .checkbox:
                    view.setQuery(" ") // space toggles
                    edited[f.id] = "toggled"
                case .dropdown:
                    view.actions(at: index).first?.run() // opens the option list
                    let options = view.rows().count
                    view.actions(at: options - 1).first?.run() // choose the last option
                    edited[f.id] = "picked the last of \(options)"
                case .description: break
                default:
                    view.actions(at: index).first?.run() // Edit: the field becomes the editor
                    view.setQuery("test-\(f.id)")
                    view.actions(at: 0).first?.run() // Save
                    edited[f.id] = "test-\(f.id)"
                }
            }
            report["edited"] = edited
            report["form_after_edits"] = describe()
            let saveIndex = view.actions(at: 0).firstIndex { $0.title == "Save Preferences" }
            if let saveIndex { view.actions(at: 0)[saveIndex].run() }
            let file = ExtensionRegistry.preferencesFile(ext)
            let attrs = try? FileManager.default.attributesOfItem(atPath: file.path)
            report["preferences_file"] = ["path": file.path, "isolated": !file.path.hasPrefix(ExtensionRegistry.installDirectory.path),
                                          "mode": String(format: "%o", (attrs?[.posixPermissions] as? NSNumber)?.intValue ?? 0),
                                          "contents": ExtensionRegistry.storedPreferences(ext).mapValues { v -> String in
                                              let s = "\(v)"; return s.hasPrefix("test-") ? s : "\(type(of: v)): \(s)" }]
            report["values_passed_to_command"] = ExtensionRegistry.preferences(ext, command).values.keys.sorted()
            // Saving (re)starts the command with the new values.
            wait({ view.hasRendered && !view.isLoading }) { ok in
                report["relaunched_and_rendered"] = ok
                report["after_save"] = describe()
                finishUp()
            }
            return true
        }

        if let json = option("--ext-args"), let dict = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any] {
            host.launchOptions.arguments = dict
        }
        view.start() // asks for missing arguments first

        // MARK: No-view commands
        if !command.isView {
            wait(quiet: 0.5, timeout: Double(option("--ext-timeout") ?? "20") ?? 20, { !host.isRunning || view.prefsForm != nil }) { _ in
                report["failure"] = view.failure as Any? ?? NSNull()
                report["needs_preferences"] = view.prefsForm != nil
                report["clipboard_captured"] = clipboard.map { c -> [String: Any] in
                    ["method": c["method"] ?? "", "text_chars": (c["text"] as? String ?? "").count, "text_start": String((c["text"] as? String ?? "").prefix(60))]
                }
                finishUp()
            }
            return true
        }

        /// Fills an extension Form through the same actions ↵ and typing use, then submits it.
        func fillForm(_ values: [String: Any]) {
            let fields = view.current?.fields ?? []
            var filled: [String: String] = [:]
            // One field at a time, letting the extension re-render in between as it would while typing.
            var queue = Array(values).sorted { a, b in
                (fields.firstIndex { $0.id == a.key } ?? 0) < (fields.firstIndex { $0.id == b.key } ?? 0)
            }
            func fillNext() {
                guard !queue.isEmpty else { return submitForm(filled) }
                let (id, want) = queue.removeFirst()
                guard let index = fields.firstIndex(where: { $0.id == id }) else { filled[id] = "no such field"; return fillNext() }
                let f = fields[index]
                view.selectionChanged(to: index)
                switch f.kind {
                case .checkbox:
                    let on = (view.formValue(f, key: view.stack.count - 1) as? Bool) ?? false
                    if on != (want as? Bool ?? true) { view.setQuery(" ") }
                case .dropdown, .tags:
                    view.actions(at: index).first?.run() // open the option list
                    view.setQuery("\(want)") // filter it
                    view.actions(at: 0).first?.run() // choose the first match
                default:
                    view.actions(at: index).first?.run() // Edit
                    view.setQuery("\(want)")
                    view.actions(at: 0).first?.run() // Save
                }
                filled[id] = "\(view.formValue(f, key: view.stack.count - 1) ?? "nil")"
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { wait(quiet: 0.4, timeout: 3, { true }) { _ in fillNext() } }
            }
            fillNext()
        }

        func submitForm(_ filled: [String: String]) {
            report["form_filled"] = filled
            report["form_rows"] = view.rows().map { [$0.title, $0.accessory].joined(separator: " = ") } // after the extension re-rendered
            // Let the extension re-render with the new values first: its action closures capture its state.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { wait(quiet: 0.4, timeout: 3, { true }) { _ in
                let primary = view.current?.rootActions.first?.title
                guard let submit = view.actions(at: 0).first(where: { $0.title == primary }) else { return finishUp() }
                report["form_submitted_with"] = submit.title
                let before = host.renderCount, depth = view.stack.count
                submit.run()
                wait(quiet: 0.8, timeout: 10, { host.renderCount > before || view.stack.count != depth }) { _ in
                    report["after_submit"] = describe()
                    finishUp()
                }
            } }
        }

        guard ext.name == "svgl" && command.name == "index" else {
            // MARK: Generic view check
            let timeout = Double(option("--ext-timeout") ?? "30") ?? 30
            wait(timeout: timeout, { view.prefsForm != nil || (view.hasRendered && !view.isLoading) }) { ok in
                report["complete"] = ok
                report["time_to_first_render_ms"] = ms(host.firstRenderAt)
                report["time_to_complete_render_ms"] = ms(host.lastRenderAt)
                view.selectionChanged(to: 0) // as the palette does: some extensions load details on selection
                report["first"] = describe()
                func runAction() {
                    let n = Int(option("--ext-action") ?? "0") ?? 0
                    let actions = view.actions(at: 0)
                    guard n >= 0, actions.indices.contains(n), actions[n].title != "Configure Extension" else { return finishUp() }
                    report["ran_action"] = actions[n].title
                    let before = host.renderCount, depth = view.stack.count
                    let t0 = Date()
                    actions[n].run()
                    wait(quiet: 0.8, timeout: 12, { !clipboard.isEmpty || !events.isEmpty || view.stack.count != depth || host.renderCount > before || view.overlayActive }) { _ in
                        report["action_ms"] = Int(Date().timeIntervalSince(t0) * 1000)
                        report["clipboard_captured"] = clipboard.map { c -> [String: Any] in
                            ["method": c["method"] ?? "", "text_chars": (c["text"] as? String ?? "").count, "text_start": String((c["text"] as? String ?? "").prefix(60))]
                        }
                        report["after_action"] = describe()
                        if view.current?.kind == "form", let json = option("--ext-form"),
                           let values = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any] {
                            return fillForm(values)
                        }
                        guard view.stack.count > depth else { return finishUp() }
                        let beforePop = host.renderCount
                        view.popView()
                        wait(quiet: 0.5, timeout: 8, { host.renderCount > beforePop }) { rerendered in
                            report["pop"] = ["depth": view.stack.count, "rerendered": rerendered]
                            finishUp()
                        }
                    }
                }
                let delay = Double(option("--ext-delay") ?? "0") ?? 0 // extra settling time before the action
                let runAction = { DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: runAction) }
                guard ok, let q = option("--ext-query") else { return runAction() }
                let before = host.renderCount
                view.setQuery(q)
                wait(quiet: 1.0, timeout: 20, { host.renderCount > before && !view.isLoading || view.current?.onSearchTextChange == nil }) { _ in
                    report["after_query"] = describe().merging(["query": q]) { a, _ in a }
                    runAction()
                }
            }
            return true
        }

        // MARK: svgl deep check
        wait({ view.hasRendered && !view.isLoading && !view.visible.isEmpty }) { ok in
            report["complete"] = ok
            report["failure"] = view.failure as Any? ?? NSNull()
            report["time_to_first_render_ms"] = ms(host.firstRenderAt)
            report["time_to_complete_render_ms"] = ms(host.lastRenderAt)
            report["view_type"] = view.current?.kind ?? "none"
            report["item_count"] = view.visible.count
            report["sections"] = Array(Set(view.visible.compactMap(\.section))).count
            report["first_5_titles"] = view.visible.prefix(5).map(\.title)
            report["first_item_actions"] = view.actions(at: 0).map { "\($0.title)  \($0.shortcut)" }
            report["first_item_icon"] = String(describing: view.item(at: 0)?.icon ?? "none")
            report["dropdown"] = ["value": view.dropdownLabel as Any? ?? NSNull(), "options": view.current?.dropdown?.items.count ?? 0]
            report["placeholder"] = view.placeholder
            report["grid"] = describe()["grid"] ?? NSNull()
            guard ok else { return finishUp() }

            // Local filtering (svgl has no onSearchTextChange): Raycast-style title/keyword match.
            var t = Date()
            let allRows = view.rows()
            report["rows_all_ms"] = Double(Int(Date().timeIntervalSince(t) * 10_000)) / 10
            report["rows_all"] = allRows.count
            t = Date()
            _ = view.rows()
            report["rows_all_again_ms"] = Double(Int(Date().timeIntervalSince(t) * 10_000)) / 10 // icons cached: the per-keystroke cost
            t = Date()
            view.setQuery("git")
            let gitRows = view.rows()
            report["filter_git"] = ["items": view.visible.count, "first_titles": view.visible.prefix(5).map(\.title),
                                    "filter_and_rows_ms": Double(Int(Date().timeIntervalSince(t) * 10_000)) / 10, "rows": gitRows.count]
            view.setQuery("")

            // Dropdown → EventCore/handlerActivated(onChange, [value]) → the extension re-renders.
            let rendersBefore = host.renderCount
            let options = view.current?.dropdown?.items ?? []
            let original = view.dropdownValue
            let pick = options.first { $0.value == "Software" }?.value ?? options.last?.value ?? ""
            view.selectDropdown(pick)
            wait({ host.renderCount > rendersBefore }) { ok in
                report["dropdown_change"] = summary().merging(["rerendered": ok, "selected": pick]) { a, _ in a }
                let back = host.renderCount
                view.selectDropdown(original ?? "")
                wait({ host.renderCount > back }) { _ in
                    report["dropdown_back"] = summary()
                    // Primary action of the first item → handler → extension fetches the SVG → Clipboard/copy.
                    let first = view.actions(at: 0).first
                    report["ran_action"] = first?.title as Any? ?? NSNull()
                    let t0 = Date()
                    first?.run()
                    wait(quiet: 0.3, timeout: 15, { !clipboard.isEmpty }) { _ in
                        report["action_ms"] = Int(Date().timeIntervalSince(t0) * 1000)
                        report["clipboard_captured"] = clipboard.map { c -> [String: Any] in
                            let text = c["text"] as? String ?? ""
                            return ["method": c["method"] ?? "", "text_chars": text.count, "text_start": String(text.prefix(60))]
                        }
                        // Navigation: svgl's shadcn action pushes a List on first use (useNavigation().push);
                        // popping sends UI/viewPoped and the extension drops back to one view.
                        guard let push = view.actions(at: 0).first(where: { $0.title.contains("Shadcn") }) else { return finishUp() }
                        let before = host.renderCount
                        push.run()
                        wait(quiet: 0.5, timeout: 10, { host.renderCount > before && view.stack.count == 2 }) { pushed in
                            report["push"] = ["pushed": pushed, "depth": view.stack.count, "view_type": view.current?.kind ?? "none",
                                              "titles": view.visible.prefix(4).map(\.title), "can_pop": view.canPop,
                                              "rows": view.rows().map(\.title), "actions": view.actions(at: 0).map(\.title), "placeholder": view.placeholder]
                            let beforePop = host.renderCount
                            view.popView()
                            wait(quiet: 0.5, timeout: 10, { host.renderCount > beforePop }) { rerendered in
                                report["pop"] = ["depth": view.stack.count, "rerendered": rerendered, "items": view.visible.count]
                                finishUp()
                            }
                        }
                    }
                }
            }
        }
        return true
    }

    /// Adds extension states to `--snapshot`: svgl (if installed) as a grid, filtered, with ⌘K and
    /// its preferences form; then each `--snapshot-ext "ext/cmd[:query][@row][>n] …"` spec: the first view,
    /// the view after typing `query`, and after running the n-th action of row `row` (default 0).
    static func snapshots(_ p: Palette, dir: String, done: @escaping () -> Void) {
        let args = CommandLine.arguments
        var specs: [String] = ExtensionRegistry.find("ext:svgl/index") != nil ? ["svgl"] : []
        if let j = args.firstIndex(of: "--snapshot-ext"), args.indices.contains(j + 1) { specs += args[j + 1].split(separator: " ").map(String.init) }

        func whenReady(minimum: Double = 0.3, _ then: @escaping () -> Void) {
            let started = Date()
            func poll() {
                guard let v = p.runningExtension else { then(); return }
                let quiet = Date().timeIntervalSince(v.host.lastRenderAt ?? .distantPast) > 1
                let settled = v.failure != nil || v.prefsForm != nil || (v.hasRendered && !v.isLoading && quiet)
                if (settled && Date().timeIntervalSince(started) > minimum) || Date().timeIntervalSince(started) > 30 { then() } else {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.1, execute: poll)
                }
            }
            poll()
        }
        func shoot(_ name: String, _ q: String, actions: Bool = false, then: @escaping () -> Void) {
            let path = "\(dir)/\(name).png"
            p.snapshot(.extensionCommand, query: q, actions: actions, dark: true, to: path) // first pass starts icon fetches
            let deadline = Date().addingTimeInterval(8)
            func settle() {
                if ExtIcons.idle || Date() > deadline {
                    p.snapshot(.extensionCommand, query: q, actions: actions, dark: true, to: path)
                    then()
                } else {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.2, execute: settle)
                }
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3, execute: settle)
        }
        func next(_ rest: ArraySlice<String>) {
            guard let spec = rest.first else {
                p.runningExtension?.host.stop()
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.6, execute: done)
                return
            }
            let more = rest.dropFirst()
            if spec == "svgl" {
                p.openExtension("ext:svgl/index")
                whenReady {
                    shoot("20-ext-svgl", "") { shoot("21-ext-svgl-git", "git") { shoot("22-ext-svgl-actions", "", actions: true) {
                        p.runningExtension?.configureAction.run()
                        shoot("23-ext-svgl-configure", "") { next(more) }
                    } } }
                }
                return
            }
            var target = spec, query: String?, action: Int?, row = 0
            if let r = target.range(of: ">") { action = Int(target[r.upperBound...]); target = String(target[..<r.lowerBound]) }
            if let r = target.range(of: "@") { row = Int(target[r.upperBound...]) ?? 0; target = String(target[..<r.lowerBound]) }
            if let r = target.range(of: ":") { query = String(target[r.upperBound...]); target = String(target[..<r.lowerBound]) }
            let base = "ext-" + target.replacingOccurrences(of: "/", with: "-")
            p.openExtension("ext:" + target)
            whenReady {
                shoot(base, "") {
                    func afterQuery() {
                        guard let n = action, let a = p.runningExtension?.actions(at: row), a.indices.contains(n) else { next(more); return }
                        a[n].run()
                        whenReady(minimum: 1.2) { shoot(base + "-action", "") { next(more) } }
                    }
                    guard let q = query else { afterQuery(); return }
                    p.prepareSnapshot(mode: .extensionCommand, query: q, actions: false)
                    whenReady(minimum: 1.2) { shoot(base + "-query", q) { afterQuery() } }
                }
            }
        }
        next(specs[...])
    }
}

// `BetterPalette --sandbox-probe out.json`: runs Node under svgl's real sandbox profile and reports
// which sensitive reads are blocked, so the sandbox is verified rather than assumed.
enum SandboxProbe {
    static func runIfRequested() {
        guard let i = CommandLine.arguments.firstIndex(of: "--sandbox-probe"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let out = CommandLine.arguments[i + 1]
        let node = NodeRuntime.directory.appendingPathComponent("node")
        guard let ext = ExtensionRegistry.installed.first(where: { $0.name == "svgl" }), let manager = ExtensionHost.managerScript else {
            FileManager.default.createFile(atPath: out, contents: Data("{\"error\":\"svgl or runtime missing\"}".utf8)); exit(1)
        }
        let home = NSHomeDirectory()
        // Another extension's preferences.json (API keys and passwords live there): a dummy one, removed after.
        let dummy = ExtensionRegistry.installDirectory.appendingPathComponent(".sandbox-probe")
        try? FileManager.default.createDirectory(at: dummy, withIntermediateDirectories: true)
        let otherPrefs = dummy.appendingPathComponent("preferences.json").path
        FileManager.default.createFile(atPath: otherPrefs, contents: Data("{}".utf8), attributes: [.posixPermissions: 0o600])
        let otherTokens = dummy.appendingPathComponent("oauth.json").path // OAuth tokens (ExtensionOAuth)
        FileManager.default.createFile(atPath: otherTokens, contents: Data("{}".utf8), attributes: [.posixPermissions: 0o600])
        defer { try? FileManager.default.removeItem(at: dummy) }
        let targets = ["\(home)/.zshrc", "\(home)/.ssh", "\(home)/Library/Application Support/BetterPalette/secrets.json",
                       "\(home)/Library/Application Support/BetterPalette/clipboard.sqlite", "\(home)/Documents", otherPrefs, otherTokens,
                       ext.dir.appendingPathComponent("package.json").path, "/etc/hosts"]
        let script = """
            const fs = require('fs'); const out = {};
            for (const t of \(String(data: try! JSONSerialization.data(withJSONObject: targets), encoding: .utf8)!)) {
              try { fs.statSync(t).isDirectory() ? fs.readdirSync(t) : fs.readFileSync(t); out[t] = 'READ'; } catch (e) { out[t] = e.code; }
            }
            try { require('child_process').execFileSync('/bin/ls', ['/']); out.exec = 'RAN'; } catch (e) { out.exec = e.code || 'blocked'; }
            try { fs.writeFileSync(process.env.HOME + '/bp-sandbox-probe.txt', 'x'); out.writeHome = 'WROTE'; } catch (e) { out.writeHome = e.code; }
            console.log(JSON.stringify(out));
            """
        func probe(_ capabilities: Set<String>) -> Any {
            let profile = ExtensionSandbox.profile(node: node, manager: manager, extensionDir: ext.dir,
                                                   writable: [ExtensionRegistry.supportRoot.appendingPathComponent("support")],
                                                   capabilities: capabilities)
            let p = Process()
            p.executableURL = ExtensionSandbox.sandboxExec
            p.arguments = ["-p", profile, node.path, "-e", script]
            p.environment = ["HOME": home, "PATH": "/usr/bin:/bin"]
            let pipe = Pipe()
            p.standardOutput = pipe
            try? p.run()
            p.waitUntilExit()
            let data = pipe.fileHandleForReading.readDataToEndOfFile()
            return (try? JSONSerialization.jsonObject(with: data)) ?? String(decoding: data, as: UTF8.self)
        }
        // svgl's real profile, then the same with "homedir" granted (reads home, but still not our private files).
        var report = probe(ExtensionSandbox.capabilities(of: "svgl")) as? [String: Any] ?? [:]
        report["with_homedir"] = probe(ExtensionSandbox.capabilities(of: "svgl").union(["homedir"]))
        let data = (try? JSONSerialization.data(withJSONObject: report, options: [.sortedKeys])) ?? Data()
        try? FileManager.default.removeItem(at: dummy) // exit() below skips the defer
        FileManager.default.createFile(atPath: out, contents: data)
        exit(0)
    }
}

// MARK: - Managed settings and corporate network

/// `BetterPalette --managed-test <out.json>` with BP_MANAGED_JSON (and optionally BP_TEST_PROXY_JSON,
/// BP_TEST_CA_PEM): checks every managed key where its feature runs, that settings.json keeps the
/// user's own values, and that an extension's Node gets the proxy and CA bundle (a sandboxed node
/// fetch must reach the fake proxy). scripts/test.sh writes the user's settings.json first.
enum ManagedTest {
    static func runIfRequested() {
        guard let i = CommandLine.arguments.firstIndex(of: "--managed-test"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let out = CommandLine.arguments[i + 1]
        let settings = Settings.shared, policy = settings.policy
        var r: [String: Any] = ["active": policy.isActive, "source": policy.source, "summary": policy.summary]
        func fileValue(_ key: String) -> Any {
            let url = Settings.directory.appendingPathComponent("settings.json")
            return (FileManager.default.contents(atPath: url.path).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] })?[key] ?? NSNull()
        }
        // Settings overlay: what the app uses, and locked values snapping back.
        let d = settings.data
        r["effective"] = ["aiProvider": d.aiProvider.rawValue, "aiBaseURL": d.aiBaseURL, "aiModel": d.aiModel, "clipboardHistory": d.clipboardHistory,
                          "clipboardRetentionDays": d.clipboardRetentionDays, "sandboxExtensions": d.sandboxExtensions]
        r["locks"] = ["aiProvider": policy.locksAIProvider, "aiBaseURL": policy.locksAIBaseURL, "aiModel": policy.locksAIModel,
                      "clipboardHistory": policy.locksClipboardHistory, "sandbox": policy.locksSandbox]
        settings.data.showClock.toggle() // an unrelated change: the file is rewritten
        if policy.locksAIProvider { settings.data.aiProvider = .anthropic }
        if policy.locksClipboardHistory { settings.data.clipboardHistory.toggle() }
        if policy.locksSandbox { settings.data.sandboxExtensions = false }
        if policy.clipboardMaxDays != nil { settings.data.clipboardRetentionDays = 300 }
        r["after_locked_edits"] = ["aiProvider": settings.data.aiProvider.rawValue, "clipboardHistory": settings.data.clipboardHistory,
                                   "sandboxExtensions": settings.data.sandboxExtensions, "clipboardRetentionDays": settings.data.clipboardRetentionDays]
        r["file_after_locked_edits"] = ["aiProvider": fileValue("aiProvider"), "aiBaseURL": fileValue("aiBaseURL"), "aiModel": fileValue("aiModel"),
                                        "clipboardHistory": fileValue("clipboardHistory"), "clipboardRetentionDays": fileValue("clipboardRetentionDays"),
                                        "sandboxExtensions": fileValue("sandboxExtensions"), "showClock": fileValue("showClock")]
        if policy.clipboardMaxDays != nil {
            settings.data.clipboardRetentionDays = 3 // under the cap: the user's own choice, saved
            r["file_retention_after_user_change"] = fileValue("clipboardRetentionDays")
        }
        // AI: blocked providers never get a request (the override is what extensions and agents use).
        let chat = AIChat()
        chat.send("hello", override: (.openai, "http://127.0.0.1:9/v1", "m")) {}
        r["ai_openai"] = chat.lastAnswer
        chat.reset()
        r["ai_block"] = Dictionary(uniqueKeysWithValues: AIProvider.allCases.map { ($0.rawValue, policy.aiBlockReason($0) ?? "") })
        let endpoint = policy.aiEndpoint(base: "https://user.example/v1", model: "user")
        r["ai_endpoint"] = endpoint.base + " " + endpoint.model
        // Clipboard: ignored apps (user's + managed) and the retention cap reach capture and cleanup.
        r["clipboard_ignored"] = ["com.corp.secrets", "com.user.app", "com.apple.TextEdit"].filter(ClipboardHistory.isIgnored)
        r["clipboard_retention_days"] = ClipboardHistory.retentionDays.map { $0 as Any } ?? NSNull()
        r["clipboard_cutoff_days"] = ClipboardHistory.pruneCutoff().map { Int(((Date().timeIntervalSince1970 - $0) / 86400).rounded()) as Any } ?? NSNull()
        r["clipboard_capture_allowed"] = policy.clipboardHistoryEnabled != false
        // Extensions: blocked ones refuse to start (whatever path launched them), with the reason.
        let fake = ExtensionCommand(name: "index", title: "Probe", subtitle: "", mode: "view", keywords: [], icon: nil, manifest: [:])
        var failures: [String: String] = [:]
        for name in ["svgl", "bp-not-allowed"] {
            let host = ExtensionHost(extension: InstalledExtension(name: name, title: name, author: "", icon: nil, dir: Settings.directory, commands: [fake], manifest: [:]), command: fake)
            host.onFailure = { failures[name] = $0 }
            if policy.extensionBlockReason(name) != nil { host.start() } else { failures[name] = "" } // allowed ones would really launch
        }
        r["extension_failures"] = failures
        // MCP: only allowed servers are started.
        r["mcp_runnable"] = MCPHub.runnable.map(\.name)
        r["mcp_block"] = Dictionary(uniqueKeysWithValues: settings.data.mcpServers.map { ($0.name, policy.mcpBlockReason($0) ?? "") })
        // AI from an extension (AI.ask): only checked when AI is off, or it would really ask the provider.
        guard policy.aiEnabled == false else { network(r, out: out); return }
        _ = ExtensionAI.ask("hi", chunk: { _ in }) { result in
            if case .failure(let e) = result { r["extension_ai"] = e.localizedDescription } else { r["extension_ai"] = "answered" }
            network(r, out: out)
        }
    }

    /// Corporate network: the env an extension's Node gets, then a real sandboxed node fetch through the fake proxy.
    private static func network(_ partial: [String: Any], out: String) {
        var r = partial
        CorporateNetwork.refresh {
            DispatchQueue.main.async {
                let env = ExtensionHost.childEnvironment(menuBar: false)
                r["node_env"] = env.filter { ["HTTPS_PROXY", "HTTP_PROXY", "https_proxy", "NO_PROXY", "NODE_USE_ENV_PROXY", "NODE_EXTRA_CA_CERTS", "NODE_OPTIONS", "PATH"].contains($0.key) }
                r["ca_file"] = (try? String(contentsOf: CorporateNetwork.caFile, encoding: .utf8)) ?? ""
                r["ca_file_mode"] = ((try? FileManager.default.attributesOfItem(atPath: CorporateNetwork.caFile.path))?[.posixPermissions] as? NSNumber)?.intValue ?? 0
                // Run with BP_HOME (isolated from other test runs): the downloaded Node is still in the real support folder.
                let real = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/BetterPalette/runtime/node-\(NodeRuntime.version)/node")
                let node = NodeRuntime.isInstalled ? NodeRuntime.executable : real
                guard env["HTTPS_PROXY"] != nil, FileManager.default.isExecutableFile(atPath: node.path), let manager = ExtensionHost.managerScript else { finish(r, out: out); return }
                let script = """
                    const fs = require('fs'); const out = { proxy: process.env.HTTPS_PROXY || '' };
                    try { out.ca = fs.readFileSync(process.env.NODE_EXTRA_CA_CERTS, 'utf8').includes('BEGIN CERTIFICATE') ? 'READ' : 'EMPTY'; } catch (e) { out.ca = e.code; }
                    fetch('https://bp-proxy-test.invalid/', { signal: AbortSignal.timeout(4000) })
                      .then(res => { out.fetch = 'status ' + res.status; }, e => { out.fetch = String((e.cause && (e.cause.code || e.cause.message)) || e.message); })
                      .finally(() => console.log(JSON.stringify(out)));
                    """
                let profile = ExtensionSandbox.profile(node: node, manager: manager, extensionDir: Settings.directory,
                                                       writable: [], capabilities: [], readable: [CorporateNetwork.caFile])
                let p = Process()
                p.executableURL = ExtensionSandbox.sandboxExec
                p.arguments = ["-p", profile, node.path, "-e", script]
                p.environment = env
                let stdout = Pipe(), stderr = Pipe()
                p.standardOutput = stdout
                p.standardError = stderr
                DispatchQueue.global().async {
                    try? p.run()
                    p.waitUntilExit()
                    let o = stdout.fileHandleForReading.readDataToEndOfFile(), e = stderr.fileHandleForReading.readDataToEndOfFile()
                    DispatchQueue.main.async {
                        r["node_probe"] = (try? JSONSerialization.jsonObject(with: o)) ?? String(decoding: o, as: UTF8.self)
                        r["node_stderr"] = String(decoding: e, as: UTF8.self)
                        finish(r, out: out)
                    }
                }
            }
        }
    }

    private static func finish(_ r: [String: Any], out: String) {
        let data = (try? JSONSerialization.data(withJSONObject: r, options: [.prettyPrinted, .sortedKeys])) ?? Data("{}".utf8)
        FileManager.default.createFile(atPath: out, contents: data)
        exit(0)
    }
}

// MARK: - Menu-bar commands and the built-in test extension

extension ExtTest {
    /// Shared capture of an ExtensionHost's side effects (nothing is performed).
    final class Capture {
        var clipboard: [[String: Any]] = []
        var events: [String] = []
        func attach(_ host: ExtensionHost) {
            host.clipboardOverride = { [unowned self] in clipboard.append($0) }
            host.sideEffectOverride = { [unowned self] method, params in
                let detail = (params["target"] as? String) ?? (params["text"] as? String) ?? ((params["payload"] as? [String: Any])?["title"] as? String) ?? ""
                events.append("\(method) \(detail)")
            }
            host.onToast = { [unowned self] text, style in events.append("toast[\(style)] \(text)") }
            host.onLaunchCommand = { [unowned self] action, options in events.append("launchCommand \(action) \(options.type)") }
            host.onBackgroundLaunch = { [unowned self] action, options in // routed and checked, not run (it would touch the real clipboard)
                let refusal = ExtensionBackground.refusal(action)
                events.append("launchCommand \(action) \(options.type)" + (refusal.map { " refused: \($0)" } ?? ""))
                return refusal
            }
            host.onStatus = { FileHandle.standardError.write(Data(($0 + "\n").utf8)) }
        }
        var clipboardSummary: [[String: Any]] {
            clipboard.map { ["method": $0["method"] ?? "", "text_chars": ($0["text"] as? String ?? "").count, "text_start": String(($0["text"] as? String ?? "").prefix(80))] }
        }
    }

    static func poll(timeout: Double, _ done: @escaping () -> Bool, then: @escaping (Bool) -> Void) {
        let deadline = Date().addingTimeInterval(timeout)
        func tick() {
            if done() { then(true); return }
            if Date() > deadline { then(false); return }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.05, execute: tick)
        }
        tick()
    }

    /// A menu-bar command: run it as a background launch, turn its tree into the NSMenu the status
    /// item would show, reload it in the same process, then stop it and click an item (which runs
    /// the command again, finds the item and fires its onAction).
    static func menuBarTest(_ ext: InstalledExtension, _ command: ExtensionCommand, _ option: @escaping (String) -> String?, _ finish: @escaping ([String: Any]) -> Void) {
        let capture = Capture()
        let item = MenuBarCommand(ext: ext, command: command, statusItem: false)
        var clicked: [String] = []
        item.prepareHost = { capture.attach($0) }
        item.onClick = { clicked.append($0.title) }
        var report: [String: Any] = ["extension": ext.name, "command": command.name, "mode": command.mode,
                                     "interval_s": command.interval as Any? ?? NSNull(), "keeps_process": item.keepsProcess]
        let started = Date()
        func quiet() -> Bool { Date().timeIntervalSince(item.host?.lastRenderAt ?? .distantFuture) > 0.8 }
        func describe() -> [String: Any] {
            guard let root = item.root else { return ["rendered": false, "failure": item.failure as Any? ?? NSNull()] }
            let b = MenuBarRender.button(root, assets: ext.assets)
            return ["button": ["title": b.title, "icon": b.icon.map { $0.isTemplate ? "template" : "image" } ?? "none", "tooltip": b.tooltip ?? "",
                               "icon_spec": String(describing: root["icon"] ?? "none").prefix(120).description],
                    "menu": MenuBarRender.dump(item.menu), "loading": item.isLoading, "failure": item.failure as Any? ?? NSNull()]
        }
        func done() {
            // Root ⌘K: Activate Menu Bar Command remembers it in (the isolated) state.json; Deactivate forgets it.
            let action = ExtensionRegistry.action(ext, command)
            let key = "menubar.\(command.name)"
            let before = ExtensionMenuBar.paletteActions(for: action).map(\.title)
            ExtensionMenuBar.shared.activate(action)
            let activeState = ExtensionRegistry.state(ext.name)[key] ?? "unset"
            let after = ExtensionMenuBar.paletteActions(for: action).map(\.title)
            let running = ExtensionMenuBar.shared.active[action] != nil
            ExtensionMenuBar.shared.deactivate(action)
            report["activation"] = ["root_actions_before": before, "state_after_activate": activeState, "active": running,
                                    "root_actions_after": after, "state_after_deactivate": ExtensionRegistry.state(ext.name)[key] ?? "unset"]
            report["events"] = capture.events
            report["clipboard_captured"] = capture.clipboardSummary
            report["requests"] = item.host?.requestCounts ?? [:]
            report["unimplemented_requests"] = item.host?.unimplemented ?? [:]
            report["runs"] = item.runs
            item.remove()
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { finish(report) }
        }
        item.run("Background")
        poll(timeout: 30, { item.failure != nil || (item.root != nil && !item.isLoading && quiet()) }) { ok in
            report["complete"] = ok
            report["time_to_menu_ms"] = Int(Date().timeIntervalSince(started) * 1000)
            report["first"] = describe()
            guard ok, item.failure == nil, let host = item.host else { return done() }
            // A refresh (the interval timer's job) reloads the command inside the running process.
            let pid = host.pid, renders = host.renderCount
            let t0 = Date()
            item.run("Background")
            poll(timeout: 15, { host.renderCount > renders && !item.isLoading && quiet() }) { reloaded in
                report["reload"] = ["rerendered": reloaded, "same_process": host.pid != nil && host.pid == pid, "ms": Int(Date().timeIntervalSince(t0) * 1000)]
                // Clicking after the command stopped: it runs again (user-initiated), then the item's onAction fires.
                let want = option("--ext-menu-click")
                func targets(_ menu: NSMenu) -> [NSMenuItem] { menu.items.flatMap { [$0] + ($0.submenu.map(targets) ?? []) } }
                let candidates = targets(item.menu).filter { ($0.representedObject as? MenuBarRender.Target)?.handler != nil && !$0.isAlternate }
                guard let menuItem = candidates.first(where: { want == nil || ($0.representedObject as? MenuBarRender.Target)?.title == want }),
                      let target = menuItem.representedObject as? MenuBarRender.Target else { return done() }
                host.stop()
                DispatchQueue.main.asyncAfter(deadline: .now() + 1) {
                    let runsBefore = item.runs, effects = capture.events.count + capture.clipboard.count
                    report["clicked"] = target.title
                    item.click(target)
                    poll(timeout: 20, { capture.events.count + capture.clipboard.count > effects }) { fired in
                        report["click"] = ["ran_again": item.runs > runsBefore, "action_effect_seen": fired, "clicks": clicked]
                        done()
                    }
                }
            }
        }
    }

    /// `--ext-test @selftest`: a tiny extension written to a temp folder and run through the real
    /// runtime, overlay and sandbox, for the parts no installed extension exercises headlessly.
    static func selfTestExtension(_ finish: @escaping ([String: Any]) -> Void) {
        let root = URL(fileURLWithPath: NSTemporaryDirectory()).appendingPathComponent("bp-selftest-extension")
        let dir = root.appendingPathComponent("extensions/bp-selftest") // the runtime's layout: <root>/extensions/<name>, <root>/support/<name>
        try? FileManager.default.removeItem(at: root)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let manifest: [String: Any] = ["name": "bp-selftest", "title": "BetterPalette Self-Test", "author": "bp",
                                       "commands": [["name": "index", "title": "Self-Test", "mode": "no-view"]]]
        try? JSONSerialization.data(withJSONObject: manifest).write(to: dir.appendingPathComponent("package.json"))
        let script = #"""
            const { OAuth, showToast, Toast, Clipboard, AI, environment, getSelectedText, getSelectedFinderItems, launchCommand, LaunchType } = require("@raycast/api");
            const crypto = require("node:crypto");
            exports.default = async function () {
              const out = {};
              const client = new OAuth.PKCEClient({ redirectMethod: OAuth.RedirectMethod.Web, providerName: "Test Provider", providerId: "test", description: "self-test" });
              const req = await client.authorizationRequest({ endpoint: "https://auth.example.com/authorize", clientId: "client-123", scope: "read write" });
              out.redirectURI = req.redirectURI;
              out.challengeMatchesVerifier = crypto.createHash("sha256").update(req.codeVerifier).digest("base64url") === req.codeChallenge;
              out.verifierLength = req.codeVerifier.length;
              out.stateLength = req.state.length;
              try { out.code = (await client.authorize(req)).authorizationCode; } catch (e) { out.code = "error: " + e.message; }
              await client.setTokens({ access_token: "at-" + out.code, refresh_token: "rt-1", expires_in: 3600, scope: "read write" });
              const t = await client.getTokens();
              out.tokens = t && { accessToken: t.accessToken, refreshToken: t.refreshToken, expiresIn: t.expiresIn, scope: t.scope, expired: t.isExpired(), updatedAtRecent: Math.abs(Date.now() - t.updatedAt.getTime()) < 60000 };
              try { await client.authorize({ url: "https://github.oauth.raycast.com/authorize?client_id=x&state=s2" }); out.raycastProxy = "allowed"; } catch (e) { out.raycastProxy = e.message; }
              await client.removeTokens();
              out.tokensAfterRemove = (await client.getTokens()) === undefined ? "none" : "still there";
              out.canAccessAI = environment.canAccess(AI);
              out.commandMode = environment.commandMode;
              try {
                const chunks = [];
                const stream = AI.ask("Reply with exactly these two words: hello world", { model: AI.Model["OpenAI_GPT4o-mini"], creativity: "low" });
                stream.on("data", (c) => chunks.push(c));
                const answer = await stream;
                out.ai = { answer: answer.slice(0, 80), chunks: chunks.length, chunksJoinToAnswer: chunks.join("") === answer };
              } catch (e) { out.ai = "error: " + e.message; }
              try { out.selectedText = await getSelectedText(); } catch (e) { out.selectedText = "error: " + e.message; }
              try { out.finderItems = (await getSelectedFinderItems()).map((i) => i.path); } catch (e) { out.finderItems = "error: " + e.message; }
              // launchCommand into other extensions: in the background (a no-view command), user-initiated, and refusals.
              const launch = async (o) => { try { await launchCommand({ ownerOrAuthorName: "x", ...o }); return "ok"; } catch (e) { return "error: " + (e.message || e); } };
              out.launch = {
                backgroundNoView: await launch({ extensionName: "lorem-ipsum", name: "words", type: LaunchType.Background }),
                backgroundView: await launch({ extensionName: "wikipedia", name: "search-page", type: LaunchType.Background }),
                userInitiated: await launch({ extensionName: "wikipedia", name: "open-page", type: LaunchType.UserInitiated, arguments: { title: "Raycast" } }),
                missing: await launch({ extensionName: "no-such-extension", name: "index", type: LaunchType.UserInitiated }),
              };
              await Clipboard.copy(JSON.stringify(out));
              // Toast actions: wait (up to 8 s) for the host to run the primary action.
              await new Promise((resolve) => {
                setTimeout(resolve, 8000);
                showToast({ style: Toast.Style.Failure, title: "Self-test toast", primaryAction: { title: "Retry Self-Test", shortcut: { modifiers: ["cmd"], key: "r" },
                  onAction: async (toast) => { await Clipboard.copy("toast action ran: " + toast.title); resolve(); } } });
              });
            };
            """#
        try? Data(script.utf8).write(to: dir.appendingPathComponent("index.js"))
        let command = ExtensionCommand(name: "index", title: "Self-Test", subtitle: "", mode: "no-view", keywords: [], icon: nil, manifest: manifest)
        let ext = InstalledExtension(name: "bp-selftest", title: "BetterPalette Self-Test", author: "bp", icon: nil, dir: dir, commands: [command], manifest: manifest)
        let host = ExtensionHost(extension: ext, command: command)
        let capture = Capture()
        capture.attach(host)
        var report: [String: Any] = ["extension": "@selftest"]
        // Redirect parsing on its own: other betterpalette:// links aren't ours, an unknown state is.
        report["redirect_parsing"] = ["search_link_handled": ExtensionOAuth.handle(URL(string: "betterpalette://search?q=x")!),
                                      "oauth_link_handled": ExtensionOAuth.handle(URL(string: "betterpalette://oauth?code=zzz&state=nobody")!),
                                      "prepare_rewrites_raycast_redirect": (try? ExtensionOAuth.prepare("https://auth.example.com/a?redirect_uri=https%3A%2F%2Fraycast.com%2Fredirect%3FpackageName%3DExtension&state=s").get().url.absoluteString) ?? "failed"]
        host.start()
        // 1. The authorization URL the extension opens: our redirect, PKCE S256, a state.
        poll(timeout: 30, { capture.events.contains { $0.hasPrefix("OAuth/authorize") } }) { opened in
            guard opened, let line = capture.events.first(where: { $0.hasPrefix("OAuth/authorize") }),
                  let url = URLComponents(string: String(line.dropFirst("OAuth/authorize ".count))) else {
                report["error"] = "the extension never asked to authorize"
                host.stop()
                return finish(report)
            }
            let q = { (n: String) in url.queryItems?.first { $0.name == n }?.value ?? "" }
            report["authorize_url"] = ["host": url.host ?? "", "redirect_uri": q("redirect_uri"), "code_challenge_method": q("code_challenge_method"),
                                       "has_challenge": !q("code_challenge").isEmpty, "has_state": !q("state").isEmpty, "client_id": q("client_id"), "scope": q("scope")]
            report["waiting_keeps_host_alive"] = ExtensionOAuth.isWaiting(host)
            // 2. The browser comes back to betterpalette://oauth with the code and the same state.
            var back = URLComponents(string: ExtensionOAuth.redirectURI)!
            back.queryItems = (back.queryItems ?? []) + [URLQueryItem(name: "code", value: "test-code-42"), URLQueryItem(name: "state", value: q("state"))]
            report["redirect_handled"] = ExtensionOAuth.handle(back.url!)
            // 3. The extension's own report (it copies JSON), then the toast action.
            poll(timeout: 40, { !capture.clipboard.isEmpty }) { _ in
                let text = capture.clipboard.first?["text"] as? String ?? ""
                report["extension_saw"] = (try? JSONSerialization.jsonObject(with: Data(text.utf8))) ?? text
                let file = ExtensionOAuth.file(ext)
                let attrs = try? FileManager.default.attributesOfItem(atPath: file.path)
                report["oauth_file"] = ["isolated": !file.path.hasPrefix(ExtensionRegistry.installDirectory.path),
                                        "mode": String(format: "%o", (attrs?[.posixPermissions] as? NSNumber)?.intValue ?? 0),
                                        "contents_after_remove": (try? String(contentsOf: file, encoding: .utf8))?.replacingOccurrences(of: "\n", with: "") ?? "missing"]
                poll(timeout: 8, { !host.toastActions.isEmpty }) { _ in
                    report["toast_actions"] = host.toastActions.map { "\($0.title)  \($0.shortcut?.label ?? "")" }
                    guard let action = host.toastActions.first else { return finishSelfTest() }
                    host.runToastAction(action)
                    poll(timeout: 8, { capture.clipboard.count > 1 }) { _ in finishSelfTest() }
                }
            }
        }
        func finishSelfTest() {
            report["toast_action_result"] = capture.clipboard.count > 1 ? capture.clipboard[1]["text"] as? String ?? "" : "none"
            report["events"] = capture.events.map { $0.hasPrefix("OAuth/authorize") ? String($0.prefix(60)) + "…" : $0 }
            report["requests"] = host.requestCounts
            report["unimplemented_requests"] = host.unimplemented
            host.stop()
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { try? FileManager.default.removeItem(at: root); finish(report) }
        }
    }
}

// MARK: - Raycast API compatibility (WindowManagement, BrowserExtension, files, native modules)

extension ExtTest {
    /// `--ext-test @compat`: a built-in extension that calls WindowManagement (against the
    /// ExtensionWindows fixture), BrowserExtension (ExtensionBrowser's fixture), trash/open/showInFinder,
    /// runInTerminal and the native-module shims through the real runtime, overlay and sandbox, then
    /// checks that an extension whose scan lacks those capabilities is refused. Nothing is moved,
    /// opened, trashed or run: side effects are captured.
    static func compatTestExtension(_ finish: @escaping ([String: Any]) -> Void) {
        let root = URL(fileURLWithPath: NSTemporaryDirectory()).appendingPathComponent("bp-compat-extension")
        try? FileManager.default.removeItem(at: root)
        func make(_ name: String, _ script: String) -> (InstalledExtension, ExtensionCommand) {
            let dir = root.appendingPathComponent("extensions/\(name)")
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let manifest: [String: Any] = ["name": name, "title": name, "author": "bp", "commands": [["name": "index", "title": "Compat", "mode": "no-view"]]]
            try? JSONSerialization.data(withJSONObject: manifest).write(to: dir.appendingPathComponent("package.json"))
            try? Data(script.utf8).write(to: dir.appendingPathComponent("index.js"))
            let command = ExtensionCommand(name: "index", title: "Compat", subtitle: "", mode: "no-view", keywords: [], icon: nil, manifest: manifest)
            return (InstalledExtension(name: name, title: name, author: "bp", icon: nil, dir: dir, commands: [command], manifest: manifest), command)
        }
        // Raycast's runtime exports (research/raycast-analysis/rc_values.txt).
        let raycastExports = ["AI", "Action", "ActionPanel", "ActionPanelItem", "ActionPanelSection", "ActionPanelSubmenu", "Alert",
                              "AlertActionStyle", "BrowserExtension", "Cache", "Clipboard", "Color", "CopyToClipboardAction", "Detail", "Form",
                              "FormCheckbox", "FormDatePicker", "FormDropdown", "FormDropdownItem", "FormDropdownSection", "FormSeparator",
                              "FormTagPicker", "FormTagPickerItem", "FormTextArea", "FormTextField", "Grid", "Icon", "Image", "ImageMask",
                              "Keyboard", "LaunchType", "List", "ListItem", "ListSection", "LocalStorage", "MenuBarExtra", "OAuth", "OpenAction",
                              "OpenInBrowserAction", "OpenWithAction", "PasteAction", "PopToRootType", "PushAction", "ShowInFinderAction",
                              "SubmitFormAction", "Toast", "ToastStyle", "Tool", "TrashAction", "WindowManagement", "allLocalStorageItems",
                              "captureException", "captureMemorySnapshot", "clearClipboard", "clearLocalStorage", "clearSearchBar",
                              "closeMainWindow", "confirmAlert", "copyTextToClipboard", "environment", "getApplications", "getDefaultApplication",
                              "getFrontmostApplication", "getLocalStorageItem", "getPreferenceValues", "getSelectedFinderItems", "getSelectedText",
                              "launchCommand", "open", "openCommandPreferences", "openExtensionPreferences", "pasteText", "popToRoot", "preferences",
                              "randomId", "removeLocalStorageItem", "render", "setLocalStorageItem", "showHUD", "showInFinder", "showToast",
                              "specialKeys", "trash", "unstable_AI", "updateCommandMetadata", "useActionPanel", "useId", "useNavigation",
                              "useUnstableAI"]
        let exportsJSON = String(data: (try? JSONSerialization.data(withJSONObject: raycastExports)) ?? Data("[]".utf8), encoding: .utf8) ?? "[]"
        let script = #"""
            const api = require("@raycast/api");
            const { WindowManagement, BrowserExtension, environment, Clipboard, trash, open, showInFinder, Action } = api;
            const fs = require("node:fs"), path = require("node:path"), os = require("node:os");
            exports.default = async function () {
              const out = {};
              const attempt = async (f) => { try { const v = await f(); return v === undefined ? "ok" : v; } catch (e) { return "error: " + ((e && e.message) || e); } };
              out.pageScriptsParse = PAGESCRIPTS.map((js) => { try { new Function("return " + js); return true; } catch (e) { return e.message; } });
              out.canAccess = { windowManagement: environment.canAccess(WindowManagement), browserExtension: environment.canAccess(BrowserExtension) };
              out.missingExports = EXPORTS.filter((n) => !(n in api)); // Vicinae answers unknown names with a throwing stub
              const desktops = await attempt(() => WindowManagement.getDesktops());
              out.desktops = Array.isArray(desktops) ? desktops.map((d) => `${d.id} ${d.size.width}x${d.size.height}${d.active ? " active" : ""} type=${d.type}`) : desktops;
              out.desktopTypeUser = WindowManagement.DesktopType.User;
              const wins = await attempt(() => WindowManagement.getWindowsOnActiveDesktop());
              out.windows = Array.isArray(wins) ? wins.map((w) => `${w.id} ${w.application && w.application.name} ${JSON.stringify(w.bounds)} resizable=${w.resizable} desktop=${w.desktopId}${w.active ? " active" : ""}`) : wins;
              const active = await attempt(() => WindowManagement.getActiveWindow());
              out.activeWindow = active && active.id ? `${active.id} ${active.application.bundleId}` : active;
              if (Array.isArray(wins) && wins.some((w) => w.id === "102")) {
                out.moveToDesktop2 = await attempt(() => WindowManagement.setWindowBounds({ id: "102", desktopId: "2", bounds: { position: { x: 10, y: 20 }, size: { width: 900 } } }));
                out.fullscreen = await attempt(() => WindowManagement.setWindowBounds({ id: "101", bounds: "fullscreen" }));
                out.resizeFixed = await attempt(() => WindowManagement.setWindowBounds({ id: "103", bounds: { size: { width: 500, height: 500 } } }));
                out.missingWindow = await attempt(() => WindowManagement.setWindowBounds({ id: "999", bounds: { position: { x: 0 } } }));
              } else if (active && active.id && typeof active.bounds === "object") {
                out.setSameBounds = await attempt(() => WindowManagement.setWindowBounds({ id: active.id, bounds: active.bounds })); // a real window, not moved
              }
              const tabs = await attempt(() => BrowserExtension.getTabs());
              out.tabs = Array.isArray(tabs) ? tabs.map((t) => `${t.id}${t.active ? " active" : ""} ${t.title} ${t.url}`) : tabs;
              out.content = {
                markdown: await attempt(() => BrowserExtension.getContent()),
                text: await attempt(() => BrowserExtension.getContent({ format: "text" })),
                html: String(await attempt(() => BrowserExtension.getContent({ format: "html" }))).slice(0, 40),
                secondTab: Array.isArray(tabs) && tabs[1] ? await attempt(() => BrowserExtension.getContent({ tabId: tabs[1].id, format: "text" })) : "no tab",
                unknownTab: await attempt(() => BrowserExtension.getContent({ tabId: 9999 })),
                selectorWithMarkdown: await attempt(() => BrowserExtension.getContent({ cssSelector: "h1" })),
              };
              const own = path.join(os.tmpdir(), "bp-compat-trash.txt");
              fs.writeFileSync(own, "x");
              out.trashOwn = await attempt(() => trash(own));
              out.trashOutside = await attempt(() => trash(["/etc/hosts"]));
              out.trashMissing = await attempt(() => trash("/nonexistent/bp-file"));
              out.trashedNothingForReal = fs.existsSync(own);
              out.open = await attempt(() => open("https://example.com/a b", { name: "Safari", bundleId: "com.apple.Safari", path: "/Applications/Safari.app" }));
              out.showInFinder = await attempt(() => showInFinder("/etc/hosts"));
              out.showMissing = await attempt(() => showInFinder("/nonexistent/bp-file"));
              out.runInTerminal = typeof api.runInTerminal === "function" ? await attempt(() => api.runInTerminal(["echo", "it's ok"], { workingDirectory: "~", hold: true })) : "missing";
              out.actions = ["Open", "ShowInFinder", "Trash", "OpenWith", "CopyToClipboard"].map((n) => `${n}:${typeof Action[n]}`);
              out.native = {
                moveCursor: await attempt(() => require("swift:../swift/movecursor").moveCursor("next", "relative")),
                moveCursorBadDirection: await attempt(() => require("swift:../swift/movecursor").moveCursor("up", "relative")),
                fullScreen: await attempt(() => require("swift:../swift/fullscreen").fullScreen("Hello")),
                location: await attempt(async () => { const l = await require("swift:../../swift/Location").getLocationFromAddress("Paris"); return `${l.locality} ${l.latitude}`; }),
                safariTabs: await attempt(async () => (await require("swift:../../swift/SafariTabs").getLocalTabs("Safari")).map((t) => `${t.uuid} ${t.title}`)),
                contacts: await attempt(async () => (await require("swift:../swift/contacts").fetchAllContacts()).map((c) => `${c.givenName} ${c.emailAddresses[0].value}`)),
                quitButFront: await attempt(() => require("swift:../QuitAllButFocused").quitButFront()),
                dynamicImport: await attempt(async () => typeof (await globalThis.__bpNative("swift:../swift/movecursor")).moveCursor),
                unknownFunction: await attempt(() => require("swift:../swift/AppleReminders").getData()),
                notThenable: typeof require("swift:../swift/AppleReminders").then,
              };
              await Clipboard.copy(JSON.stringify(out));
            };
            """#.replacingOccurrences(of: "EXPORTS", with: exportsJSON)
            .replacingOccurrences(of: "PAGESCRIPTS", with: String(data: (try? JSONSerialization.data(withJSONObject: ["markdown", "text", "html"].map {
                ExtensionBrowser.pageScript(format: $0, selector: $0 == "markdown" ? nil : "h1 > a[href='x']") })) ?? Data("[]".utf8), encoding: .utf8) ?? "[]")
        // The same calls from an extension whose install-time scan found none of them: all refused.
        let refusedScript = #"""
            const { WindowManagement, BrowserExtension, Clipboard } = require("@raycast/api");
            exports.default = async function () {
              const attempt = async (f) => { try { await f(); return "allowed"; } catch (e) { return "error: " + ((e && e.message) || e); } };
              await Clipboard.copy(JSON.stringify({
                windows: await attempt(() => WindowManagement.getDesktops()),
                browser: await attempt(() => BrowserExtension.getTabs()),
                native: await attempt(() => require("swift:../swift/movecursor").moveCursor("next", "center")),
              }));
            };
            """#
        let (ext, command) = make("bp-compat", script)
        let (other, otherCommand) = make("compat-nocaps", refusedScript)
        var report: [String: Any] = ["extension": "@compat"]
        func run(_ ext: InstalledExtension, _ command: ExtensionCommand, then: @escaping (Any, [String], ExtensionHost) -> Void) {
            let host = ExtensionHost(extension: ext, command: command)
            let capture = Capture()
            capture.attach(host)
            let base = host.sideEffectOverride
            host.sideEffectOverride = { method, params in // open: keep the app it was asked to use
                base?(method, params)
                if method == "Application/open" { capture.events.append("  appId=\(params["appId"] ?? "none")") }
            }
            host.start()
            poll(timeout: 40, { !capture.clipboard.isEmpty || !host.isRunning && host.renderCount == 0 && Date().timeIntervalSince(host.startedAt) > 20 }) { _ in
                let text = capture.clipboard.first?["text"] as? String ?? ""
                then((try? JSONSerialization.jsonObject(with: Data(text.utf8))) ?? text, capture.events, host)
            }
        }
        run(ext, command) { saw, events, host in
            report["extension_saw"] = saw
            report["events"] = events
            report["fixture_windows_after"] = ExtensionWindows.fake?.layout ?? "real windows"
            report["requests"] = host.requestCounts
            report["unimplemented_requests"] = host.unimplemented
            host.stop()
            report["explain"] = [
                "chrome_js_off": ExtensionBrowser.explain("Executing JavaScript through AppleScript is turned off. To turn it on, from the menu bar, go to View > Developer > Allow JavaScript from Apple Events.", number: 12,
                                                          browser: .init(bundleID: "com.google.Chrome", name: "Google Chrome", kind: .chromium)),
                "safari_js_off": ExtensionBrowser.explain("You must enable the 'Allow JavaScript from Apple Events' option in Safari's Develop menu to use 'do JavaScript'.", number: 8,
                                                          browser: .init(bundleID: "com.apple.Safari", name: "Safari", kind: .safari)),
                "automation_denied": ExtensionBrowser.explain("Not authorized to send Apple events to Safari.", number: -1743,
                                                              browser: .init(bundleID: "com.apple.Safari", name: "Safari", kind: .safari)),
            ]
            report["page_script_chars"] = ExtensionBrowser.pageScript(format: "markdown", selector: nil).count
            report["open_url_with_space"] = ExtensionHost.openURL("https://example.com/a b").absoluteString
            report["open_url_path"] = ExtensionHost.openURL("~/Desktop").path == NSHomeDirectory() + "/Desktop"
            report["app_by_name"] = ExtensionHost.appURL("Safari")?.path ?? "none"
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) {
                run(other, otherCommand) { saw, _, host in
                    report["without_capabilities"] = saw
                    host.stop()
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { try? FileManager.default.removeItem(at: root); finish(report) }
                }
            }
        }
    }
}
