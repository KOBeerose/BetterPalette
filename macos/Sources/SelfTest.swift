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
        guard let (ext, command) = ExtensionRegistry.find("ext:" + target) else {
            finish(["error": "not installed: \(target) (in \(ExtensionRegistry.installDirectory.path))"])
            return true
        }
        if let json = option("--ext-prefs"), let dict = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any] {
            ExtensionRegistry.savePreferences(ext, dict)
        }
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
            report["events"] = events
            report["launched_commands"] = launched
            report["runtime_status"] = status
            report["requests"] = host.requestCounts
            report["unimplemented_requests"] = host.unimplemented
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
            wait(quiet: 0.5, timeout: 20, { !host.isRunning || view.prefsForm != nil }) { _ in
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
            wait({ view.prefsForm != nil || (view.hasRendered && !view.isLoading) }) { ok in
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
        defer { try? FileManager.default.removeItem(at: dummy) }
        let targets = ["\(home)/.zshrc", "\(home)/.ssh", "\(home)/Library/Application Support/BetterPalette/secrets.json",
                       "\(home)/Library/Application Support/BetterPalette/clipboard.sqlite", "\(home)/Documents", otherPrefs,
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
