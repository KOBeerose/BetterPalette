// Show-latency bench for any launcher: run its "show" command, then poll the window list
// until a window owned by the target process is on screen. Needs no permissions (window
// bounds and owner PIDs don't require Screen Recording).
//
//   showbench <pid> <runs> -- <show command...>   (hide command via $HIDE_CMD, default: none)
import CoreGraphics
import Foundation

let args = CommandLine.arguments
guard args.count >= 5, let pid = Int32(args[1]), let runs = Int(args[2]), let sep = args.firstIndex(of: "--") else {
    print("usage: showbench <pid> <runs> -- <show command...>")
    exit(2)
}
let showCmd = Array(args[(sep + 1)...])
let hideCmd = ProcessInfo.processInfo.environment["HIDE_CMD"].map { $0.hasPrefix("notify:") ? [$0] : ["/bin/sh", "-c", $0] }
let minArea = 100_000.0 // ignore status items and tiny helper windows

func launcherWindowVisible() -> Bool {
    guard let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] else { return false }
    return list.contains { w in
        guard (w[kCGWindowOwnerPID as String] as? Int32) == pid,
              let b = w[kCGWindowBounds as String] as? [String: Double],
              let alpha = w[kCGWindowAlpha as String] as? Double, alpha > 0.5 else { return false }
        return (b["Width"] ?? 0) * (b["Height"] ?? 0) > minArea
    }
}

func run(_ cmd: [String]) {
    if cmd[0].hasPrefix("notify:") { // in-process distributed notification, no process spawn
        DistributedNotificationCenter.default().postNotificationName(.init(String(cmd[0].dropFirst(7))), object: nil, userInfo: nil, deliverImmediately: true)
        return
    }
    let p = Process()
    p.executableURL = URL(fileURLWithPath: cmd[0])
    p.arguments = Array(cmd.dropFirst())
    try? p.run()
}

var samples: [Double] = []
for _ in 0..<runs {
    if let hide = hideCmd { run(hide) }
    // Wait until hidden.
    let hideDeadline = Date().addingTimeInterval(2)
    while launcherWindowVisible() && Date() < hideDeadline { usleep(2000) }
    usleep(400_000)
    let start = DispatchTime.now().uptimeNanoseconds
    run(showCmd)
    let deadline = Date().addingTimeInterval(3)
    var shown = false
    while Date() < deadline {
        if launcherWindowVisible() { shown = true; break }
        usleep(500)
    }
    if shown { samples.append(Double(DispatchTime.now().uptimeNanoseconds - start) / 1e6) }
}
samples.sort()
func pct(_ p: Double) -> Double { samples.isEmpty ? .nan : samples[min(samples.count - 1, Int(Double(samples.count) * p))] }
print(String(format: "n=%d/%d p50=%.1f ms p95=%.1f ms min=%.1f max=%.1f", samples.count, runs, pct(0.5), pct(0.95), samples.first ?? .nan, samples.last ?? .nan))
