// Optional input-latency log: event timestamp → next display frame, per keypress and click.
// Off unless "Log input latency" is on in Settings → About (or BP_LATENCY=1). Writes to
// ~/Library/Logs/BetterPalette/latency.log so real typing feel can be checked with numbers.

import AppKit
import QuartzCore

final class InputLatency: NSObject {
    static let shared = InputLatency()
    private var pending: [(kind: String, at: TimeInterval)] = []
    private var link: CADisplayLink?
    private lazy var log: FileHandle? = {
        let dir = FileManager.default.urls(for: .libraryDirectory, in: .userDomainMask)[0].appendingPathComponent("Logs/BetterPalette")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let path = dir.appendingPathComponent("latency.log").path
        if !FileManager.default.fileExists(atPath: path) { FileManager.default.createFile(atPath: path, contents: nil) }
        let h = FileHandle(forWritingAtPath: path)
        h?.seekToEndOfFile()
        return h
    }()

    private static let fromEnvironment = ProcessInfo.processInfo.environment["BP_LATENCY"] == "1" // builds a dictionary: once, not per key
    var enabled: Bool { Self.fromEnvironment || Settings.shared.data.logLatency }

    func record(_ event: NSEvent, in view: NSView) {
        guard enabled else { return }
        pending.append((event.type == .keyDown ? "key" : "click", event.timestamp))
        guard link == nil else { return }
        let l = view.displayLink(target: self, selector: #selector(tick(_:)))
        l.add(to: .main, forMode: .common)
        link = l
    }

    @objc private func tick(_ l: CADisplayLink) {
        l.invalidate()
        link = nil
        let now = ProcessInfo.processInfo.systemUptime
        let stamp = ISO8601DateFormatter().string(from: Date())
        for p in pending {
            log?.write(String(format: "%@ %@→frame %.1f ms\n", stamp, p.kind, (now - p.at) * 1000).data(using: .utf8)!)
        }
        pending.removeAll()
    }
}
