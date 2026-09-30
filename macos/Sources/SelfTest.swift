// `BetterPalette --selftest`: runs real queries through every index and prints the top hits,
// so behaviour can be checked without screen or input permissions.

import AppKit

extension Palette {
    func selfTestReport() -> [String: Any] {
        func top(_ index: CoreIndex, _ q: String, _ n: Int = 3) -> String {
            index.query(q, limit: 8).filter { $0.kind != .web }.prefix(n).map { "\($0.title) [\($0.subtitle)]" }.joined(separator: " | ")
        }
        var out: [String: Any] = ["indexed": indexSummary]
        var root: [String: String] = [:]
        for q in ["saf", "vsc", "blue", "wifi", "sett", "clip", "emoji", "logo", "!yt lofi", "lofi yt!", "google.com", "2*(3+4)^2",
                  "100 usd", "100 usd to eur", "$20", "5 km to mi", "72 f to c", "1 gb to mib", "10 kg", "left half"] {
            root[q] = top(rootIndex, q)
        }
        out["root"] = root
        out["emoji"] = ["heart": top(emojiIndexForTests, "heart"), "thumbs": top(emojiIndexForTests, "thumbs up")]
        out["logos"] = ["github": top(logoIndexForTests, "github"), "lyft": top(logoIndexForTests, "lyft")]
        out["world_clock"] = ["time in tokyo", "pst time", "time in casablanca", "time in nowhere"].reduce(into: [String: String]()) {
            $0[$1] = WorldClock.hit(for: $1).map { "\($0.title) [\($0.subtitle)]" } ?? "-"
        }
        out["files_scope_md"] = SelfTest.files.results.prefix(3).map(\.path)
        out["favicon_private"] = ["rides.lyft.net", "lyft.com", "www.lyft.com", "eng.lyft.com", "github.com", "lyftmedia.com"]
            .reduce(into: [String: Bool]()) { $0[$1] = Favicons.isPrivate($1, rules: ["lyft", "!lyft.com"]) }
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
        out["clipboard_items"] = ClipboardHistory.shared.items(limit: 5).map { "\($0.kind.rawValue): \($0.text.prefix(40))" }
        return out
    }
}

enum SelfTest {
    static let files = FileSearch()
    static let aiChat = AIChat()

    static func runIfRequested(_ delegate: AppDelegate) {
        guard let i = CommandLine.arguments.firstIndex(of: "--selftest") else { return }
        files.search("scope md") // results arrive on the main queue while we wait below
        _ = Favicons.icon(for: "https://github.com") {}
        if let mock = ProcessInfo.processInfo.environment["BP_AI_MOCK"] {
            aiChat.send("Say hello", override: (.openai, mock, "mock")) {}
        }
        let output = CommandLine.arguments.indices.contains(i + 1) ? CommandLine.arguments[i + 1] : "/dev/stdout"
        // Give the rates download a moment (cached rates load instantly).
        DispatchQueue.main.asyncAfter(deadline: .now() + 4) {
            let data = try! JSONSerialization.data(withJSONObject: delegate.palette.selfTestReport(), options: [.prettyPrinted, .sortedKeys])
            FileManager.default.createFile(atPath: output, contents: data)
            NSApp.terminate(nil)
        }
    }
}

// `BetterPalette --snapshot <dir>`: renders the palette offscreen in several states to PNGs.
// Behind-window blur doesn't render offscreen, so a neutral backdrop is composited underneath.
extension Palette {
    func snapshot(_ mode: Mode, query: String, actions: Bool = false, dark: Bool, to path: String) {
        panel.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        prepareSnapshot(mode: mode, query: query, actions: actions)
        guard let view = panel.contentView else { return }
        view.layoutSubtreeIfNeeded()
        guard let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
        view.cacheDisplay(in: view.bounds, to: rep)
        let size = view.bounds.size
        let out = NSImage(size: size, flipped: false) { r in
            (dark ? NSColor(white: 0.16, alpha: 1) : NSColor(white: 0.94, alpha: 1)).setFill()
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
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) {
            let p = delegate.palette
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
            NSApp.terminate(nil)
        }
    }
}
