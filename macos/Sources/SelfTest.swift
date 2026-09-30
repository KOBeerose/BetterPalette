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
        out["clipboard_items"] = ClipboardHistory.shared.items(limit: 5).map { "\($0.kind.rawValue): \($0.text.prefix(40))" }
        return out
    }
}

enum SelfTest {
    static let files = FileSearch()

    static func runIfRequested(_ delegate: AppDelegate) {
        guard let i = CommandLine.arguments.firstIndex(of: "--selftest") else { return }
        files.search("scope md") // results arrive on the main queue while we wait below
        let output = CommandLine.arguments.indices.contains(i + 1) ? CommandLine.arguments[i + 1] : "/dev/stdout"
        // Give the rates download a moment (cached rates load instantly).
        DispatchQueue.main.asyncAfter(deadline: .now() + 4) {
            let data = try! JSONSerialization.data(withJSONObject: delegate.palette.selfTestReport(), options: [.prettyPrinted, .sortedKeys])
            FileManager.default.createFile(atPath: output, contents: data)
            NSApp.terminate(nil)
        }
    }
}
