// CPU and memory of running apps, shown as pills on app rows (like Wox's tails). Only sampled while the
// palette is on screen: about once a second, entirely on a utility queue, two syscalls per process. Memory is
// the physical footprint (Activity Monitor's "Memory") of the app plus its direct child processes
// (Chrome/Electron helpers); CPU is the share of one core over the last interval, so it can pass 100%.

import AppKit
import Darwin

final class AppStats {
    static let shared = AppStats()
    struct Stat: Equatable { var cpu: Double?; var memory: UInt64 }

    /// Keyed by standardized bundle path. Main thread only.
    private(set) var byPath: [String: Stat] = [:]
    var onUpdate: () -> Void = {}

    private var timer: Timer?
    private let queue = DispatchQueue(label: "dev.kobetools.betterpalette.appstats", qos: .utility)
    private var previous: [pid_t: (cpu: UInt64, at: UInt64)] = [:] // queue only

    func start() {
        guard timer == nil else { return }
        sample()
        // A quick second sample so CPU shows up almost at once, then a calm 1 s cadence.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in if self?.timer != nil { self?.sample() } }
        let t = Timer(timeInterval: 1.0, repeats: true) { [weak self] _ in self?.sample() }
        t.tolerance = 0.25
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }

    func stop() {
        timer?.invalidate()
        timer = nil
        queue.async { self.previous = [:] } // a stale baseline would average CPU over the hidden time
    }

    func stat(forPath path: String) -> Stat? { byPath[(path as NSString).standardizingPath] }

    private func sample() {
        // Everything off the main thread, including the app list: with ~100 apps it costs tens of ms,
        // which showed up as dropped frames while scrolling (perf-live).
        queue.async { [weak self] in
            guard let self else { return }
            let apps = NSWorkspace.shared.runningApplications.compactMap { app -> (pid_t, String)? in
                guard app.activationPolicy != .prohibited, let url = app.bundleURL else { return nil }
                return (app.processIdentifier, url.standardizedFileURL.path)
            }
            let now = mach_absolute_time()
            var next: [pid_t: (cpu: UInt64, at: UInt64)] = [:]
            var out: [String: Stat] = [:]
            for (pid, path) in apps {
                var cpu: UInt64 = 0, memory: UInt64 = 0
                for p in [pid] + Self.children(of: pid) {
                    guard let u = Self.usage(p) else { continue }
                    cpu += u.ri_user_time + u.ri_system_time
                    memory += u.ri_phys_footprint
                }
                guard memory > 0 else { continue }
                next[pid] = (cpu, now)
                var share: Double?
                if let before = self.previous[pid], now > before.at, cpu >= before.cpu {
                    share = Double(cpu - before.cpu) / Double(now - before.at) * 100 // both in mach ticks
                }
                out[path] = Stat(cpu: share, memory: memory)
            }
            self.previous = next
            DispatchQueue.main.async {
                guard self.timer != nil, out != self.byPath else { return }
                self.byPath = out
                self.onUpdate()
            }
        }
    }

    private static func usage(_ pid: pid_t) -> rusage_info_v2? {
        var info = rusage_info_v2()
        let ok = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: rusage_info_t?.self, capacity: 1) { proc_pid_rusage(pid, RUSAGE_INFO_V2, $0) }
        }
        return ok == 0 ? info : nil
    }

    private static func children(of pid: pid_t) -> [pid_t] {
        var buffer = [pid_t](repeating: 0, count: 256)
        let bytes = proc_listpids(UInt32(PROC_PPID_ONLY), UInt32(pid), &buffer, Int32(buffer.count * MemoryLayout<pid_t>.size))
        guard bytes > 0 else { return [] }
        return buffer.prefix(Int(bytes) / MemoryLayout<pid_t>.size).filter { $0 > 0 }
    }

    /// "CPU 1.2%", "Mem 312 MB" for a row's pills.
    static func badges(_ s: Stat) -> [String] {
        let mb = Double(s.memory) / 1_048_576
        let mem = mb >= 1024 ? String(format: "Mem %.1f GB", mb / 1024) : String(format: mb >= 100 ? "Mem %.0f MB" : "Mem %.1f MB", mb)
        guard let cpu = s.cpu else { return [mem] }
        return [String(format: cpu >= 100 ? "CPU %.0f%%" : "CPU %.1f%%", cpu), mem]
    }
}
