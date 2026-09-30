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
                  "lock", "dark mode", "empty trash", "15% of 80", "sqrt(2)", "100 usd", "100 usd to eur", "$20", "5 km to mi", "72 f to c", "1 gb to mib", "10 kg", "left half", "svgl"] {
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
        if ExtTest.runIfRequested() { return }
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
            ExtTest.snapshots(p, dir: dir) { NSApp.terminate(nil) }
        }
    }
}

// `BetterPalette --ext-test <extension>/<command> [out.json]`: runs an installed Raycast extension
// command headlessly through ExtensionHost and reports what it rendered, then exercises local
// filtering, the search-bar dropdown (handler events) and the first item's primary action (with the
// clipboard captured, never written). `--snapshot` also shoots the svgl view when it's installed.
enum ExtTest {
    static func runIfRequested() -> Bool {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: "--ext-test") else { return false }
        let target = args.indices.contains(i + 1) ? args[i + 1] : "svgl/index"
        let output = args.indices.contains(i + 2) ? args[i + 2] : "/dev/stdout"
        func finish(_ report: [String: Any]) {
            let data = (try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys])) ?? Data()
            FileManager.default.createFile(atPath: output, contents: data)
            NSApp.terminate(nil)
        }
        guard let (ext, command) = ExtensionRegistry.find("ext:" + target) else {
            finish(["error": "not installed: \(target) (in \(ExtensionRegistry.installDirectory.path))"])
            return true
        }
        let runtimeWasInstalled = NodeRuntime.isInstalled
        let host = ExtensionHost(extension: ext, command: command)
        let view = ExtensionView(host: host)
        var clipboard: [[String: Any]] = []
        var events: [String] = []
        var status: [String] = []
        host.clipboardOverride = { clipboard.append($0) }
        host.onCloseMainWindow = { events.append("closeMainWindow") }
        host.onToast = { text, style in events.append("toast[\(style)] \(text)") }
        host.onStatus = { status.append($0); FileHandle.standardError.write(Data(($0 + "\n").utf8)) }
        var report: [String: Any] = ["extension": ext.name, "command": command.name, "node_runtime_preinstalled": runtimeWasInstalled]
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

        host.start()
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

        func finishUp() {
            report["events"] = events
            report["runtime_status"] = status
            report["requests"] = host.requestCounts
            report["unimplemented_requests"] = host.unimplemented
            report["node_runtime"] = NodeRuntime.executable.path
            report["node_runtime_installed"] = NodeRuntime.isInstalled
            host.stop()
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { finish(report) }
        }
        return true
    }

    /// Adds the svgl states to `--snapshot` (if svgl is installed): the list, a filtered list and ⌘K.
    static func snapshots(_ p: Palette, dir: String, done: @escaping () -> Void) {
        guard ExtensionRegistry.find("ext:svgl/index") != nil else { done(); return }
        p.openExtension("ext:svgl/index")
        let started = Date()
        func ready() -> Bool {
            guard let v = p.runningExtension, let host = Optional(v.host) else { return true }
            let quiet = Date().timeIntervalSince(host.lastRenderAt ?? .distantPast) > 1
            return v.failure != nil || (v.hasRendered && !v.isLoading && !v.visible.isEmpty && quiet) || Date().timeIntervalSince(started) > 30
        }
        func shoot(_ shots: [(String, String, Bool)], then: @escaping () -> Void) {
            guard let (name, q, actions) = shots.first else { then(); return }
            let path = "\(dir)/\(name).png"
            p.snapshot(.extensionCommand, query: q, actions: actions, dark: true, to: path) // first pass starts icon fetches
            let deadline = Date().addingTimeInterval(8)
            func settle() {
                if ExtIcons.idle || Date() > deadline {
                    p.snapshot(.extensionCommand, query: q, actions: actions, dark: true, to: path)
                    shoot(Array(shots.dropFirst()), then: then)
                } else {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.2, execute: settle)
                }
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3, execute: settle)
        }
        func poll() {
            if ready() {
                shoot([("20-ext-svgl", "", false), ("21-ext-svgl-git", "git", false), ("22-ext-svgl-actions", "", true)]) {
                    p.runningExtension?.host.stop()
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.6, execute: done)
                }
            } else {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.1, execute: poll)
            }
        }
        poll()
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
        let profile = ExtensionSandbox.profile(node: node, manager: manager, extensionDir: ext.dir,
                                               writable: [ExtensionRegistry.supportRoot.appendingPathComponent("support")],
                                               capabilities: ExtensionSandbox.capabilities(of: "svgl"))
        let home = NSHomeDirectory()
        let targets = ["\(home)/.zshrc", "\(home)/.ssh", "\(home)/Library/Application Support/BetterPalette/secrets.json",
                       "\(home)/Library/Application Support/BetterPalette/clipboard.sqlite", "\(home)/Documents",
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
        let p = Process()
        p.executableURL = ExtensionSandbox.sandboxExec
        p.arguments = ["-p", profile, node.path, "-e", script]
        p.environment = ["HOME": home, "PATH": "/usr/bin:/bin"]
        let pipe = Pipe()
        p.standardOutput = pipe
        try? p.run()
        p.waitUntilExit()
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        FileManager.default.createFile(atPath: out, contents: data)
        exit(0)
    }
}
