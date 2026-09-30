// Runs one Raycast extension command: spawns the pinned Node with Vicinae's unmodified
// extension-manager.js (vendor/vicinae-runtime), speaks its stdio protocol, and implements the
// host side of the extension API (storage, clipboard, open, toasts, navigation).
//
// Wire format (.examples/vicinae/src/typescript/extension-manager/src/index.ts:287-326):
//   4-byte big-endian length + UTF-8 JSON-RPC 2.0, both directions.
// Host → manager (figura/manager.fig): Manager/load {opts} → {session_id}, Manager/ready,
//   Manager/unload, Manager/messageExtension {session_id, payload}. The payload is itself a
//   JSON-RPC message for the extension: a reply {id, result} to one of its requests, or an event
//   {method, params} with no id (proto/api.ts:34-38 dispatches those to subscribers).
// Manager → host: Manager/extensionMessage {session_id, payload} (the extension's own requests,
//   figura/tsapi.fig) and Manager/extensionCrash {session_id, reason}.
//
// Events we send (tsapi.fig): EventCore/handlerActivated {id, args} runs a callback the
// reconciler serialized as a "handler-…" id (extension-manager/src/worker.tsx:70,
// reconciler.ts:104-107); UI/viewPoped pops the extension's navigation stack
// (navigation-provider.tsx:50).
//
// Isolation in this slice: one Node process per running command with a scrubbed environment
// (HOME, PATH=/usr/bin:/bin, LANG, TMPDIR only), inside a sandbox-exec profile (ExtensionSandbox.swift).

import AppKit

/// One node of a UI/render snapshot: {"$t": type, …props, "children": […]}.
final class ExtNode {
    let type: String
    let props: [String: Any]
    let children: [ExtNode]

    init(_ json: [String: Any]) {
        type = json["$t"] as? String ?? ""
        var p = json
        p.removeValue(forKey: "$t")
        p.removeValue(forKey: "children")
        props = p
        children = (json["children"] as? [[String: Any]] ?? []).map(ExtNode.init)
    }

    subscript(_ key: String) -> Any? { props[key] }
    func string(_ key: String) -> String? { props[key] as? String }
    func bool(_ key: String) -> Bool? { props[key] as? Bool }
    func child(_ type: String) -> ExtNode? { children.first { $0.type == type } }
}

final class ExtensionHost {
    let ext: InstalledExtension
    let command: ExtensionCommand

    // Callbacks, always on the main queue.
    var onRender: ([ExtNode?]) -> Void = { _ in }
    var onFailure: (String) -> Void = { _ in }
    var onStatus: (String) -> Void = { HUD.show($0) }
    var onCloseMainWindow: () -> Void = {}
    var onPopToRoot: () -> Void = {}
    var onPopView: () -> Void = {}
    var onSetSearchText: (String) -> Void = { _ in }
    var onToast: (_ text: String, _ style: String) -> Void = { text, _ in HUD.show(text) }
    /// Tests: capture Clipboard/copy and paste instead of touching the real pasteboard.
    var clipboardOverride: (([String: Any]) -> Void)?

    // Stats (main queue).
    private(set) var startedAt = Date()
    private(set) var firstRenderAt: Date?
    private(set) var lastRenderAt: Date?
    private(set) var renderCount = 0
    private(set) var requestCounts: [String: Int] = [:]
    private(set) var unimplemented: [String: Int] = [:]
    private(set) var isRunning = false

    private var process: Process?
    private var stdin: FileHandle?
    private var sessionID: String?
    private var stopping = false
    private let lock = NSLock()
    private var nextID = 1
    private var pending: [Int: (Any?) -> Void] = [:]
    private let writeQueue = DispatchQueue(label: "bp.ext.write")
    private var readBuffer = Data() // reader queue only
    private var views: [ExtNode?] = [] // reader queue only
    private var storage: [String: Any]? // reader queue only
    private var storageFile: URL { ExtensionRegistry.dataDirectory(for: ext.name).appendingPathComponent("storage.json") }

    init(extension ext: InstalledExtension, command: ExtensionCommand) {
        self.ext = ext
        self.command = command
        _ = Self.ignoreSIGPIPE
    }

    deinit { if !stopping { process?.terminate() } } // stop() already scheduled it otherwise

    /// A write to a dead child's stdin must fail with EPIPE, not kill the app.
    private static let ignoreSIGPIPE: Void = { _ = signal(SIGPIPE, SIG_IGN) }()

    static var managerScript: URL? {
        Bundle.main.url(forResource: "extension-manager", withExtension: "js", subdirectory: "vicinae-runtime")
    }

    // MARK: Lifecycle

    /// Ensures the Node runtime (downloading it the first time), then loads the command.
    func start() {
        startedAt = Date()
        NodeRuntime.ensure(progress: { [weak self] in self?.onStatus($0) }) { [weak self] result in
            guard let self, !self.stopping else { return }
            switch result {
            case .failure(let error): self.onFailure(error.localizedDescription)
            case .success(let node):
                do { try self.launch(node: node) } catch { self.onFailure("Couldn't start the extension runtime: \(error.localizedDescription)") }
            }
        }
    }

    private func launch(node: URL) throws {
        guard let script = Self.managerScript else { throw NSError(domain: "bp", code: 1, userInfo: [NSLocalizedDescriptionKey: "extension-manager.js missing from the app bundle"]) }
        let prefs = ExtensionRegistry.preferences(ext, command)
        if !prefs.missing.isEmpty {
            onFailure("\(ext.title) needs: \(prefs.missing.joined(separator: ", ")). Set them in \(ext.dir.appendingPathComponent("preferences.json").path)")
            return
        }
        let p = Process()
        if Settings.shared.data.sandboxExtensions && ExtensionSandbox.available {
            let support = ExtensionRegistry.supportRoot.appendingPathComponent("support")
            let data = ExtensionRegistry.dataDirectory(for: ext.name)
            try? FileManager.default.createDirectory(at: support, withIntermediateDirectories: true)
            let profile = ExtensionSandbox.profile(node: node, manager: script, extensionDir: ext.dir,
                                                   writable: [support, data, ext.dir.appendingPathComponent("assets")],
                                                   capabilities: ExtensionSandbox.capabilities(of: ext.name))
            p.executableURL = ExtensionSandbox.sandboxExec
            p.arguments = ["-p", profile, node.path, script.path]
        } else {
            p.executableURL = node
            p.arguments = [script.path]
            Self.log("[\(ext.name)] running WITHOUT the OS sandbox")
        }
        p.currentDirectoryURL = ext.dir
        let env = ProcessInfo.processInfo.environment
        p.environment = ["HOME": NSHomeDirectory(), "PATH": "/usr/bin:/bin", "LANG": env["LANG"] ?? "en_US.UTF-8", "TMPDIR": NSTemporaryDirectory()]
        let input = Pipe(), output = Pipe(), errors = Pipe()
        p.standardInput = input
        p.standardOutput = output
        p.standardError = errors
        output.fileHandleForReading.readabilityHandler = { [weak self] h in
            let data = h.availableData
            if data.isEmpty { h.readabilityHandler = nil; return }
            self?.received(data)
        }
        let label = "\(ext.name)/\(command.name)"
        errors.fileHandleForReading.readabilityHandler = { [weak self] h in
            let data = h.availableData
            if data.isEmpty { h.readabilityHandler = nil; return }
            let text = String(decoding: data, as: UTF8.self)
            Self.log(text.split(separator: "\n").map { "[\(label)] \($0)" }.joined(separator: "\n"))
            // No-view commands unload themselves (worker.tsx:31-35); the manager only says so on stderr.
            if text.contains("Unloaded extension"), self?.command.isView == false { DispatchQueue.main.async { self?.stop() } }
        }
        p.terminationHandler = { [weak self] proc in
            DispatchQueue.main.async {
                guard let self else { return }
                self.isRunning = false
                if !self.stopping { self.onFailure("The extension runtime exited (status \(proc.terminationStatus)). See ~/Library/Logs/BetterPalette/extensions.log") }
            }
        }
        try p.run()
        process = p
        stdin = input.fileHandleForWriting
        isRunning = true
        Self.log("[\(label)] started node pid \(p.processIdentifier)")

        let opts: [String: Any] = [
            "mode": command.isView ? "View" : "NoView", "env": "Production",
            "vicinae_path": ExtensionRegistry.supportRoot.path, // → assets at extensions/<name>/assets, support/<name>
            "entrypoint": ext.bundle(command).path, "is_raycast": true,
            "command_name": command.name, "extension_id": ext.name, "extension_name": ext.name,
            "owner_or_author_name": ext.author, "arguments": [String: Any](), "preferences": prefs.values,
            "launch_context": [String: Any](), "launch_type": "User",
            "capabilities": ["browserExtension": false, "windowManagement": false, "wallpaper": false, "fileSearch": false],
        ]
        request("Manager/load", ["opts": opts]) { [weak self] result in
            guard let self, let sid = (result as? [String: Any])?["session_id"] as? String else {
                DispatchQueue.main.async { self?.onFailure("The extension manager refused to load \(label)") }
                return
            }
            self.lock.withLock { self.sessionID = sid }
            self.request("Manager/ready", ["session_id": sid]) { _ in }
            if !self.command.isView { // safety net if the command never finishes
                DispatchQueue.main.asyncAfter(deadline: .now() + 60) { [weak self] in self?.stop() }
            }
        }
    }

    /// Unloads the command and ends its Node process.
    func stop() {
        guard !stopping else { return }
        stopping = true
        if let sid = lock.withLock({ sessionID }) { request("Manager/unload", ["session_id": sid]) { _ in } }
        let p = process
        // Give React effects a moment to clean up, then end the process (and all its memory).
        DispatchQueue.global().asyncAfter(deadline: .now() + 0.5) { if p?.isRunning == true { p?.terminate() } }
        isRunning = false
    }

    // MARK: Events to the extension

    /// Runs a serialized callback ("handler-…") with the given arguments.
    func activate(_ handler: String, _ args: [Any] = []) {
        event("EventCore/handlerActivated", ["id": handler, "args": args])
    }

    /// Tells the extension its top view was popped (Esc / ⌫ in a pushed view, or after UI/popView).
    func viewPopped() { event("UI/viewPoped", [:]) }

    private func event(_ method: String, _ params: [String: Any]) {
        messageExtension(["jsonrpc": "2.0", "method": method, "params": params])
    }

    private func reply(_ id: Any, _ result: Any?) {
        messageExtension(["jsonrpc": "2.0", "id": id, "result": result ?? NSNull()])
    }

    private func replyError(_ id: Any, _ message: String) {
        messageExtension(["jsonrpc": "2.0", "id": id, "error": ["code": -32601, "message": message]])
    }

    private func messageExtension(_ inner: [String: Any]) {
        guard let sid = lock.withLock({ sessionID }), let data = try? JSONSerialization.data(withJSONObject: inner),
              let payload = String(data: data, encoding: .utf8) else { return }
        request("Manager/messageExtension", ["session_id": sid, "payload": payload], nil)
    }

    // MARK: Framing

    private func request(_ method: String, _ params: [String: Any], _ done: ((Any?) -> Void)?) {
        let id: Int = lock.withLock {
            let id = nextID
            nextID += 1
            if let done { pending[id] = done }
            return id
        }
        send(["jsonrpc": "2.0", "id": id, "method": method, "params": params])
    }

    private func send(_ message: [String: Any]) {
        guard let body = try? JSONSerialization.data(withJSONObject: message), let handle = stdin else { return }
        var length = UInt32(body.count).bigEndian
        var frame = Data(bytes: &length, count: 4)
        frame.append(body)
        writeQueue.async { try? handle.write(contentsOf: frame) }
    }

    /// Reader queue: split frames and dispatch each message.
    private func received(_ data: Data) {
        readBuffer.append(data)
        while readBuffer.count >= 4 {
            let start = readBuffer.startIndex
            let length = readBuffer[start..<start + 4].reduce(0) { $0 << 8 | Int($1) }
            guard readBuffer.count >= 4 + length else { return }
            let body = readBuffer.subdata(in: start + 4..<start + 4 + length)
            readBuffer.removeSubrange(start..<start + 4 + length)
            guard let message = try? JSONSerialization.jsonObject(with: body) as? [String: Any] else { continue }
            handleManager(message)
        }
    }

    private func handleManager(_ message: [String: Any]) {
        if let id = message["id"] as? Int, message["method"] == nil {
            let done = lock.withLock { pending.removeValue(forKey: id) }
            done?(message["result"])
            return
        }
        guard let method = message["method"] as? String, let params = message["params"] as? [String: Any] else { return }
        switch method {
        case "Manager/extensionMessage":
            guard let payload = params["payload"] as? String,
                  let inner = try? JSONSerialization.jsonObject(with: Data(payload.utf8)) as? [String: Any] else { return }
            handleExtension(inner)
        case "Manager/extensionCrash":
            let reason = params["reason"] as? String ?? "unknown"
            Self.log("[\(ext.name)/\(command.name)] crash: \(reason)")
            DispatchQueue.main.async { [weak self] in
                guard let self, !self.stopping else { return }
                self.onFailure("\(self.ext.title) crashed: \(reason.split(separator: "\n").first ?? "")")
            }
        default: break
        }
    }

    // MARK: Host services (figura/tsapi.fig)

    private func handleExtension(_ msg: [String: Any]) {
        guard let method = msg["method"] as? String else { return } // replies to us: we never send requests
        let params = msg["params"] as? [String: Any] ?? [:]
        guard let id = msg["id"] else { return } // the extension sends no notifications today
        DispatchQueue.main.async { [weak self] in self?.requestCounts[method, default: 0] += 1 }

        switch method {
        case "UI/render":
            let at = Date()
            if let json = params["json"] as? String, let data = json.data(using: .utf8),
               let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any], let list = root["views"] as? [[String: Any]] {
                // Only dirty views carry a root; others keep their last tree (reconciler.ts:354-360).
                var next: [ExtNode?] = []
                for (i, v) in list.enumerated() {
                    if v["dirty"] as? Bool == true, let r = v["root"] as? [String: Any] { next.append(ExtNode(r)) } else { next.append(i < views.count ? views[i] : nil) }
                }
                views = next
                DispatchQueue.main.async { [weak self] in
                    guard let self, !self.stopping else { return }
                    self.renderCount += 1
                    if self.firstRenderAt == nil { self.firstRenderAt = at }
                    self.lastRenderAt = at
                    self.onRender(next)
                }
            }
            reply(id, nil)

        case "Storage/get", "Storage/set", "Storage/remove", "Storage/clear", "Storage/list":
            reply(id, storageCall(method, params))

        case "Clipboard/copy", "Clipboard/paste":
            let content = params["content"] as? [String: Any] ?? [:]
            let concealed = (params["options"] as? [String: Any])?["concealed"] as? Bool ?? false
            onMain(id) { host in
                if let capture = host.clipboardOverride { capture(content.merging(["method": method]) { a, _ in a }); return nil }
                Self.writePasteboard(content, concealed: concealed)
                if method == "Clipboard/paste" {
                    host.onCloseMainWindow()
                    if !ClipboardHistory.pasteIntoFrontApp() { HUD.show("Copied. Allow BetterPalette in Accessibility to paste directly") }
                }
                return nil
            }
        case "Clipboard/clear":
            onMain(id) { host in if host.clipboardOverride == nil { NSPasteboard.general.clearContents() }; return nil }
        case "Clipboard/readContent":
            onMain(id) { _ in
                let pb = NSPasteboard.general
                var out: [String: Any] = [:]
                if let t = pb.string(forType: .string) { out["text"] = t }
                if let h = pb.string(forType: .html) { out["html"] = h }
                let urls = (pb.readObjects(forClasses: [NSURL.self]) as? [URL] ?? []).map(\.absoluteString)
                if !urls.isEmpty { out["urls"] = urls }
                return out
            }

        case "UI/showToast":
            let title = params["title"] as? String ?? "", message = params["message"] as? String ?? ""
            let style = params["style"] as? String ?? "Success"
            onMain(id) { host in host.onToast(message.isEmpty ? title : "\(title): \(message)", style); return nil }
        case "UI/updateToast", "UI/hideToast":
            reply(id, nil)
        case "UI/showHud":
            let text = params["text"] as? String ?? ""
            onMain(id) { host in host.onCloseMainWindow(); HUD.show(text); return nil }
        case "UI/closeMainWindow":
            onMain(id) { host in host.onCloseMainWindow(); return nil }
        case "UI/popToRoot":
            onMain(id) { host in host.onPopToRoot(); return nil }
        case "UI/pushView":
            reply(id, nil) // the next render carries the extra view
        case "UI/popView":
            onMain(id) { host in host.onPopView(); return nil }
        case "UI/setSearchText":
            let text = params["text"] as? String ?? ""
            onMain(id) { host in host.onSetSearchText(text); return nil }
        case "UI/getSelectedText":
            noteUnimplemented(method)
            replyError(id, "getSelectedText is not supported yet")
        case "UI/sendDesktopNotification":
            let data = params["data"] as? [String: Any] ?? [:]
            onMain(id) { _ in HUD.show(data["title"] as? String ?? ""); return nil }
        case "UI/confirmAlert":
            let payload = params["payload"] as? [String: Any] ?? [:]
            onMain(id) { _ in Self.confirm(payload) }

        case "Application/open":
            let target = params["target"] as? String ?? ""
            let appId = params["appId"] as? String
            onMain(id) { _ in Self.open(target, appId: appId); return nil }
        case "Application/showInFileBrowser":
            let target = (params["target"] as? String ?? "") as NSString
            onMain(id) { _ in NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: target.expandingTildeInPath)]); return nil }
        case "Application/getDefault":
            let target = params["target"] as? String ?? ""
            onMain(id) { _ in
                let url = URL(string: target).flatMap { $0.scheme == nil ? nil : $0 } ?? URL(fileURLWithPath: (target as NSString).expandingTildeInPath)
                guard let app = NSWorkspace.shared.urlForApplication(toOpen: url) else { return nil }
                return ["id": Bundle(url: app)?.bundleIdentifier ?? app.path, "name": app.deletingPathExtension().lastPathComponent, "path": app.path]
            }

        case "Command/updateCommandMetadata":
            reply(id, nil)
        case "OAuth/getTokens":
            noteUnimplemented(method)
            reply(id, [String: Any]()) // "no tokens stored"
        case "FileSearch/search", "BrowserExtension/getTabs", "Application/list":
            noteUnimplemented(method)
            reply(id, [Any]())
        default:
            // Unimplemented: answer null so the extension's await resolves instead of hanging.
            noteUnimplemented(method)
            reply(id, nil)
        }
    }

    private func noteUnimplemented(_ method: String) {
        Self.log("[\(ext.name)/\(command.name)] unimplemented request \(method)")
        DispatchQueue.main.async { [weak self] in self?.unimplemented[method, default: 0] += 1 }
    }

    /// Runs `work` on the main queue and replies with its result.
    private func onMain(_ id: Any, _ work: @escaping (ExtensionHost) -> Any?) {
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            let result = work(self)
            self.reply(id, result)
        }
    }

    // MARK: Storage (reader queue)

    private func storageCall(_ method: String, _ params: [String: Any]) -> Any? {
        if storage == nil {
            storage = (try? Data(contentsOf: storageFile)).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] } ?? [:]
        }
        let key = params["key"] as? String ?? ""
        switch method {
        case "Storage/get": return storage?[key]
        case "Storage/list": return storage
        case "Storage/set": storage?[key] = params["value"] ?? NSNull()
        case "Storage/remove": storage?.removeValue(forKey: key)
        case "Storage/clear": storage = [:]
        default: break
        }
        if let storage, let data = try? JSONSerialization.data(withJSONObject: storage, options: [.sortedKeys]) {
            try? data.write(to: storageFile, options: [.atomic])
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: storageFile.path)
        }
        return nil
    }

    // MARK: Helpers

    static func writePasteboard(_ content: [String: Any], concealed: Bool) {
        let pb = NSPasteboard.general
        pb.clearContents()
        if let urls = content["urls"] as? [String], !urls.isEmpty {
            pb.writeObjects(urls.compactMap { URL(string: $0) as NSURL? })
        }
        if let html = content["html"] as? String { pb.setString(html, forType: .html) }
        if let text = content["text"] as? String { pb.setString(text, forType: .string) }
        // nspasteboard.org convention: our own clipboard history (and others) skip it.
        if concealed { pb.setData(Data(), forType: NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType")) }
    }

    static func open(_ target: String, appId: String?) {
        let url: URL
        if let u = URL(string: target), let scheme = u.scheme, scheme.count > 1 { url = u } else { url = URL(fileURLWithPath: (target as NSString).expandingTildeInPath) }
        guard let appId, !appId.isEmpty else { NSWorkspace.shared.open(url); return }
        let fm = FileManager.default
        let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: appId)
            ?? (fm.fileExists(atPath: appId) ? URL(fileURLWithPath: appId) : nil)
            ?? ["/Applications", "/System/Applications", "/Applications/Utilities"].map { URL(fileURLWithPath: "\($0)/\(appId).app") }.first { fm.fileExists(atPath: $0.path) }
        if let app {
            NSWorkspace.shared.open([url], withApplicationAt: app, configuration: NSWorkspace.OpenConfiguration())
        } else {
            NSWorkspace.shared.open(url)
        }
    }

    static func confirm(_ payload: [String: Any]) -> Bool {
        let alert = NSAlert()
        alert.messageText = payload["title"] as? String ?? "Are you sure?"
        alert.informativeText = payload["description"] as? String ?? ""
        let primary = payload["primaryAction"] as? [String: Any]
        let dismiss = payload["dismissAction"] as? [String: Any]
        let ok = alert.addButton(withTitle: primary?["title"] as? String ?? "OK")
        if primary?["style"] as? String == "Destructive" { ok.hasDestructiveAction = true }
        alert.addButton(withTitle: dismiss?["title"] as? String ?? "Cancel")
        alert.window.level = .modalPanel // above the floating palette
        NSApp.activate(ignoringOtherApps: true)
        return alert.runModal() == .alertFirstButtonReturn
    }

    private static let logQueue = DispatchQueue(label: "bp.ext.log")
    static let logFile: URL = {
        let dir = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/BetterPalette")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir.appendingPathComponent("extensions.log")
    }()

    static func log(_ text: String) {
        let line = "\(ISO8601DateFormatter().string(from: Date())) \(text)\n"
        logQueue.async {
            guard let data = line.data(using: .utf8) else { return }
            if let h = try? FileHandle(forWritingTo: logFile) {
                h.seekToEndOfFile()
                h.write(data)
                try? h.close()
            } else {
                try? data.write(to: logFile)
            }
        }
    }
}
