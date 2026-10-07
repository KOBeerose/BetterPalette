// `BetterPalette --perf-live out.json`: drives the real, on-screen palette the way a person does —
// key events through the panel's sendEvent (typing, ⌫, held arrows at key-repeat speed), scroll-wheel
// events on the list — and records how long the main thread is busy in each run-loop turn. A turn
// covers the event, the layout and the frame AppKit draws before it waits again, so the longest turn
// is the worst frame; late work landing between keys (icon decodes, extension renders) counts too.
// That is what the headless `--selftest` timings could not see.
//
// The window is shown almost transparent so a test run doesn't flash on screen. With
// `BP_PERF_EXT=svgl/index` an installed extension is driven as well (needs Node and the network).
// Search Screenshots runs on 40 made-up screenshots in a temp folder (TestFixtures), never yours, and
// the emoji grid with a default skin tone and pins, the extras' slowest path.

import AppKit
import Carbon.HIToolbox
import QuickLookUI

final class StallMeter {
    private var observers: [CFRunLoopObserver] = []
    private var turnStart: CFTimeInterval?
    private var cpuStart: UInt64 = 0
    private(set) var turns: [Double] = [] // ms, busy turns only
    private(set) var cpu: [Double] = [] // the main thread's CPU time in those turns (without waits on the window server)

    func start() {
        turns = []
        cpu = []
        let begin = CFRunLoopObserverCreateWithHandler(nil, CFRunLoopActivity.afterWaiting.rawValue, true, Int.min) { [weak self] _, _ in
            self?.turnStart = CACurrentMediaTime()
            self?.cpuStart = clock_gettime_nsec_np(CLOCK_THREAD_CPUTIME_ID)
        }
        // After AppKit's own beforeWaiting work (layout, display, Core Animation commit).
        let end = CFRunLoopObserverCreateWithHandler(nil, CFRunLoopActivity.beforeWaiting.rawValue, true, Int.max) { [weak self] _, _ in
            guard let self, let s = self.turnStart else { return }
            let ms = (CACurrentMediaTime() - s) * 1000
            if ms > 0.25 {
                self.turns.append(ms)
                self.cpu.append(Double(clock_gettime_nsec_np(CLOCK_THREAD_CPUTIME_ID) - self.cpuStart) / 1e6)
            }
            self.turnStart = nil
        }
        for o in [begin, end].compactMap({ $0 }) {
            CFRunLoopAddObserver(CFRunLoopGetMain(), o, .commonModes)
            observers.append(o)
        }
    }

    func stop() -> [String: Double] {
        for o in observers { CFRunLoopRemoveObserver(CFRunLoopGetMain(), o, .commonModes) }
        observers = []
        let sorted = turns.sorted(), cpuSorted = cpu.sorted()
        guard !sorted.isEmpty else { return ["worst": 0, "p95": 0, "turns": 0, "over_16ms": 0, "cpu_worst": 0, "cpu_p95": 0] }
        return ["worst": sorted.last!, "p95": sorted[Int(Double(sorted.count - 1) * 0.95)], "turns": Double(sorted.count),
                "over_16ms": Double(sorted.filter { $0 > 16 }.count),
                "cpu_worst": cpuSorted.last!, "cpu_p95": cpuSorted[Int(Double(cpuSorted.count - 1) * 0.95)]]
    }
}

enum PerfLive {
    static func runIfRequested(_ palette: Palette) {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: "--perf-live") else { return }
        let out = i + 1 < args.count ? args[i + 1] : "/dev/stdout"
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { Driver(palette: palette, out: out).run() }
    }

    /// Plays a script of steps, one per timer tick, so every event lands in its own run-loop turn.
    final class Driver {
        let palette: Palette
        let out: String
        var report: [String: Any] = [:]
        let meter = StallMeter()

        init(palette: Palette, out: String) { self.palette = palette; self.out = out }

        enum Step {
            case type(String)          // one key per character
            case delete(Int)
            case arrows(Int, down: Bool)
            case scroll(Int, delta: CGFloat)
            case wait(Double)
            case open(() -> Void)
        }

        var shotsDir: URL?
        var savedEmoji: SettingsData?

        /// Root search's files (ROADMAP 5.5) come from this temp folder: test runs walk it instead of asking Spotlight.
        let fixture = FileManager.default.temporaryDirectory.appendingPathComponent("bp-perf-files-\(UUID().uuidString)")

        func makeFixture() {
            let fm = FileManager.default
            for folder in ["Projects", "Projects/Reports", "Notes", "Archive"] { try? fm.createDirectory(at: fixture.appendingPathComponent(folder), withIntermediateDirectories: true) }
            for i in 0..<300 {
                let folder = ["Projects", "Projects/Reports", "Notes", "Archive"][i % 4]
                let name = ["quarterly report \(i).txt", "safari notes \(i).md", "meeting \(i).txt", "report draft \(i).md"][i % 4]
                fm.createFile(atPath: fixture.appendingPathComponent("\(folder)/\(name)").path, contents: Data("BetterPalette perf fixture \(i)\n".utf8),
                              attributes: [.modificationDate: Date().addingTimeInterval(-Double(i) * 600)])
            }
            Settings.shared.data.fileSearchScopes = [fixture.path]
        }

        func run() {
            palette.panel.alphaValue = 0.02
            makeFixture()
            let dir = TestFixtures.screenshots(count: 40, width: 1512, height: 982)
            shotsDir = dir
            Screenshots.shared.testFolders = [dir]
            savedEmoji = Settings.shared.data
            Settings.shared.data.emojiSkinTone = "medium"
            Settings.shared.data.emojiPins = ["\u{1F680}", "\u{1F44B}", "\u{1F44D}", "\u{1F64F}"]
            // Opening a mode is timed apart from using it (the hotkey-to-frame budget is 30 ms, a frame is 16).
            var scenarios: [(String, [Step])] = [
                ("root_open", [.open { self.palette.show() }, .wait(0.3)]),
                ("root_typing", [.type("safari"), .delete(6), .type("calc 12*7"), .delete(9)]),
                // Files landing in root search while you type and pause (the answer arrives between keys), then narrowed and dropped.
                ("root_files", [.type("report"), .wait(0.4), .type(" 1"), .wait(0.4), .type("2"), .wait(0.4), .delete(3), .wait(0.4), .type("safari"), .wait(0.4), .delete(12)]),
                ("logos_open", [.open { self.palette.show(mode: .logos) }, .wait(0.4)]),
                ("logos", [.type("google"), .wait(0.2), .delete(6), .wait(0.2), .arrows(40, down: true), .scroll(60, delta: -40), .scroll(30, delta: 40),
                           .type("micro"), .arrows(15, down: true), .delete(5)]),
                ("emoji_open", [.open { self.palette.show(mode: .emoji) }, .wait(0.4)]),
                ("emoji", [.scroll(60, delta: -40), .type("smile"), .arrows(20, down: true), .delete(5)]),
                // Thumbnails made on the tile workers while the arrows and the trackpad move through them; the
                // folder rescan and the text read in the background land in place meanwhile.
                ("screenshots_open", [.open { self.palette.show(mode: .screenshots) }, .wait(0.5)]),
                ("screenshots", [.arrows(12, down: true), .scroll(40, delta: -40), .scroll(20, delta: 40), .type("date:today"), .wait(0.2), .delete(10),
                                 .type("shot-1"), .arrows(4, down: true), .delete(6)]),
                ("clipboard_open", [.open { self.palette.show(mode: .clipboard) }, .wait(0.3)]),
                ("clipboard", [.arrows(25, down: true), .type("a"), .delete(1)]),
                // Switch Windows on its 40-window fixture (SwitchWindows.FakeWorld): nothing on screen moves.
                ("windows_open", [.open { self.palette.show(mode: .windows) }, .wait(0.3)]),
                ("windows", [.arrows(30, down: true), .scroll(30, delta: -40), .type("scan 1"), .arrows(8, down: true), .delete(6), .type("safari"), .delete(6)]),
            ]
            if let ext = ProcessInfo.processInfo.environment["BP_PERF_EXT"] {
                let action = "ext:" + ext
                scenarios.append(("ext_open", [.open { self.palette.hide(); self.palette.show(); self.palette.openExtension(action) }, .wait(0.6)]))
                scenarios.append(("ext_live_render", [.wait(8)]))
                scenarios.append(("ext_scroll", [.scroll(80, delta: -40), .scroll(40, delta: 40), .arrows(30, down: true)]))
                scenarios.append(("ext_typing", [.type("git"), .wait(1.5), .delete(3), .wait(1.5)]))
            }
            if let only = ProcessInfo.processInfo.environment["BP_PERF_ONLY"] { scenarios = scenarios.filter { only.split(separator: ",").contains(Substring($0.0)) } }
            next(scenarios)
        }

        private func next(_ remaining: [(String, [Step])]) {
            guard let (name, steps) = remaining.first else { quickLookCheck { self.finish() }; return }
            meter.start()
            play(steps) { [self] in
                var result: [String: Any] = meter.stop()
                result["state"] = palette.perfState
                report[name] = result
                next(Array(remaining.dropFirst()))
            }
        }

        private func play(_ steps: [Step], done: @escaping () -> Void) {
            guard let step = steps.first else { DispatchQueue.main.asyncAfter(deadline: .now() + 0.3, execute: done); return }
            let rest = Array(steps.dropFirst())
            func after(_ delay: Double, _ then: [Step]) { DispatchQueue.main.asyncAfter(deadline: .now() + delay) { self.play(then, done: done) } }
            switch step {
            case .open(let f): f(); after(0.05, rest)
            case .wait(let s): after(s, rest)
            case .type(let text):
                guard let c = text.first else { after(0, rest); return }
                key(String(c), code: 0)
                after(0.07, text.count > 1 ? [.type(String(text.dropFirst()))] + rest : rest)
            case .delete(let n):
                guard n > 0 else { after(0, rest); return }
                key("\u{7f}", code: 51)
                after(0.06, [.delete(n - 1)] + rest)
            case .arrows(let n, let down):
                guard n > 0 else { after(0, rest); return }
                key(down ? "\u{F701}" : "\u{F700}", code: down ? 125 : 126, repeating: true)
                after(0.033, [.arrows(n - 1, down: down)] + rest) // macOS key repeat at its fastest
            case .scroll(let n, let delta):
                guard n > 0 else { after(0, rest); return }
                scroll(delta)
                after(0.016, [.scroll(n - 1, delta: delta)] + rest) // a trackpad sends one per frame
            }
        }

        /// ⌘Y on the on-screen palette opens the real Quick Look panel (almost transparent here) with the palette as its
        /// controller; ↓ makes it follow; ⌘Y closes it. Not timed: the first ⌘Y loads Quick Look itself. Reported as
        /// "quicklook" (two of the fixture's files, nothing of yours).
        private func quickLookCheck(_ done: @escaping () -> Void) {
            let p = palette
            let fm = FileManager.default
            let a = fixture.appendingPathComponent("Notes/look one.txt"), b = fixture.appendingPathComponent("Notes/look two.txt")
            fm.createFile(atPath: a.path, contents: Data("one\n".utf8))
            fm.createFile(atPath: b.path, contents: Data("two\n".utf8))
            p.hide()
            p.show()
            p.enter(.root) // reopening keeps the last mode (an extension after BP_PERF_EXT's scenarios)
            p.useRootFilesForTest(query: "zzlook", paths: [a.path, b.path], recent: [])
            p.typeForTest("zzlook")
            var parts: [String] = []
            func ql() -> QLPreviewPanelState { (QuickLookController.existing?.isVisible == true, p.quickLook.current?.lastPathComponent ?? "-") }
            guard p.keyForTest(kVK_ANSI_Y, .command, chars: "y", on: a.path) else { report["quicklook"] = "⌘Y not handled"; done(); return }
            QuickLookController.existing?.alphaValue = 0.02
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.0) { [self] in
                parts.append("open=\(ql().visible) controller=\(p.quickLook.controlling) item=\(ql().item)")
                key("\u{F701}", code: 125)
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { [self] in
                    parts.append("follows=\(ql().item)")
                    key("y", code: UInt16(kVK_ANSI_Y), flags: .command)
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { [self] in
                        parts.append("closed=\(!ql().visible)")
                        report["quicklook"] = parts.joined(separator: " ")
                        p.useRootFilesForTest(query: "", paths: [], recent: nil)
                        Settings.shared.data.fileSearchScopes = []
                        try? fm.removeItem(at: fixture) // the test's own temp folder
                        done()
                    }
                }
            }
        }

        private typealias QLPreviewPanelState = (visible: Bool, item: String)

        private func key(_ chars: String, code: UInt16, repeating: Bool = false, flags: NSEvent.ModifierFlags = []) {
            let panel = palette.panel
            guard let e = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: code >= 123 ? flags.union([.numericPad, .function]) : flags,
                                           timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: panel.windowNumber, context: nil,
                                           characters: chars, charactersIgnoringModifiers: chars, isARepeat: repeating, keyCode: code) else { return }
            panel.sendEvent(e)
        }

        /// A precise (trackpad) scroll over the middle of the list area.
        private func scroll(_ delta: CGFloat) {
            guard let content = palette.panel.contentView,
                  let cg = CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 1, wheel1: Int32(delta), wheel2: 0, wheel3: 0) else { return }
            cg.setIntegerValueField(.scrollWheelEventIsContinuous, value: 1)
            guard let e = NSEvent(cgEvent: cg) else { return }
            let point = NSPoint(x: content.bounds.width * 0.3, y: content.bounds.height * 0.45)
            content.hitTest(point)?.scrollWheel(with: e)
        }

        private func finish() {
            palette.hide()
            if let dir = shotsDir { try? FileManager.default.removeItem(at: dir) }
            if let s = savedEmoji { Settings.shared.data.emojiSkinTone = s.emojiSkinTone; Settings.shared.data.emojiPins = s.emojiPins }
            if let data = try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys]) {
                FileManager.default.createFile(atPath: out, contents: data)
            }
            exit(0)
        }
    }
}
