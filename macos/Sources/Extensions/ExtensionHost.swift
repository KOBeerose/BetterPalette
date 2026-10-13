// Runs one Raycast extension command: spawns the pinned Node with Vicinae's unmodified
// extension-manager.js (vendor/vicinae-runtime), speaks its stdio protocol, and implements the
// host side of the extension API (storage, clipboard, open, toasts, navigation, getApplications,
// getFrontmostApplication via WindowManagement/getActiveWindow, launchCommand, openExtensionPreferences).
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
// (HOME, PATH=/usr/bin:/bin, LANG, TMPDIR, plus the system proxy and corporate CAs from CorporateNetwork.swift),
// inside a sandbox-exec profile (ExtensionSandbox.swift).
//
// BetterPalette additions (bp-overlay.js, preloaded with `node -r`; the vendored runtime stays
// unmodified): AI.ask → BP/aiAsk (streamed as BP/aiChunk events, ExtensionAI.swift),
// getSelectedFinderItems → BP/getSelectedFinderItems, toast actions → BP/toastActions (+ event
// BP/toastAction), MenuBarExtra as host elements (ExtensionMenuBar.swift) and our own OAuth
// redirect (ExtensionOAuth.swift). UI/getSelectedText uses Selection.swift on the app that was
// frontmost when the command opened. WindowManagement (ExtensionWindows.swift), BrowserExtension
// (ExtensionBrowser.swift) and native `swift:` modules (ExtensionNative.swift) are answered here too,
// only for extensions whose install-time scan found them; trash() asks before touching anything
// outside the extension's own folders, and runInTerminal always shows the command and asks.

import AppKit

/// One node of a UI/render snapshot: {"$t": type, …props, "children": […]}.
/// The last settled render of a command's root view, shown instantly on the next launch while the
/// extension starts ("stale while revalidate"); its actions stay disabled until the live render lands.
/// Never for extensions that sign in or hold secrets (OAuth, password preferences): those results stay
/// in memory only. Files live in Caches (not backed up) and are written at most once a second.
enum RenderCache {
    private static let dir = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appendingPathComponent("BetterPalette/ext-render")
    private static var pending: [String: DispatchWorkItem] = [:]
    private static let lock = NSLock()

    static func allowed(_ ext: InstalledExtension) -> Bool {
        let caps = ExtensionSandbox.capabilities(of: ext.name)
        if caps.contains("oauth") { return false }
        let prefs = ExtensionRegistry.declaredPreferences(ext, nil) + ext.commands.flatMap { ExtensionRegistry.declaredPreferences(ext, $0) }
        return !prefs.contains { $0.type == "password" }
    }

    private static func file(_ ext: InstalledExtension, _ command: ExtensionCommand) -> URL {
        dir.appendingPathComponent("\(ext.name)__\(command.name).json")
    }

    /// Parsed caches, so reopening a command in the same session costs nothing (a handful, small:
    /// action panels are stripped).
    private static var memory: [String: ExtNode] = [:]

    static func save(_ root: [String: Any], ext: InstalledExtension, command: ExtensionCommand) {
        guard command.isView, !Settings.isTestRun || ProcessInfo.processInfo.environment["BP_RENDER_CACHE_TEST"] != nil else { return }
        let key = ext.name + "/" + command.name
        let work = DispatchWorkItem {
            guard allowed(ext) else { return }
            let slim = stripped(root)
            guard let data = try? JSONSerialization.data(withJSONObject: slim) else { return }
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            try? data.write(to: file(ext, command), options: .atomic)
            let node = ExtNode(slim)
            lock.lock()
            memory[key] = node
            if memory.count > 6 { memory.removeValue(forKey: memory.keys.first { $0 != key }!) }
            lock.unlock()
        }
        lock.lock()
        pending[key]?.cancel()
        pending[key] = work
        lock.unlock()
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + 1, execute: work)
    }

    /// Cached rows can't run actions (their handlers belong to a process that's gone), and action
    /// panels are ~95% of a render: svgl's 1,000 logos go from 5.5 MB to about 300 KB without them.
    private static func stripped(_ node: [String: Any]) -> [String: Any] {
        guard let children = node["children"] as? [[String: Any]] else { return node }
        var copy = node
        copy["children"] = children.filter { $0["$t"] as? String != "action-panel" }.map(stripped)
        return copy
    }

    static func load(ext: InstalledExtension, command: ExtensionCommand) -> ExtNode? {
        guard command.isView, allowed(ext) else { return nil }
        let key = ext.name + "/" + command.name
        lock.lock()
        let hit = memory[key]
        lock.unlock()
        if let hit { return hit }
        guard let data = try? Data(contentsOf: file(ext, command)),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        let node = ExtNode(stripped(root)) // files written before stripping existed
        lock.lock()
        memory[key] = node
        lock.unlock()
        return node
    }
}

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

    /// The view model for this tree, built once (on the host's reader thread for live renders).
    private(set) var screen: ExtScreen?
    func prepare() { if screen == nil { screen = ExtScreen(self) } }

    subscript(_ key: String) -> Any? { props[key] }
    func string(_ key: String) -> String? { props[key] as? String }
    func bool(_ key: String) -> Bool? { props[key] as? Bool }
    func child(_ type: String) -> ExtNode? { children.first { $0.type == type } }
}

/// A toast's primaryAction / secondaryAction (sent by bp-overlay.js; Vicinae's runtime drops them).
struct ExtToastAction {
    let toastID: String
    let id: String
    let title: String
    let shortcut: ExtShortcut?
}

/// How a command is launched: Raycast's LaunchProps (arguments, launchContext, launchType).
struct ExtLaunchOptions {
    var arguments: [String: Any] = [:]
    var context: [String: Any] = [:]
    var type = "User"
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
    /// Required preferences have no value: show the preferences form (titles of the missing ones).
    var onNeedsPreferences: ([String]) -> Void = { _ in }
    /// Command/openExtensionPreferences and openCommandPreferences.
    var onOpenPreferences: () -> Void = {}
    /// launchCommand(): "ext:<extension>/<command>", its launch options.
    var onLaunchCommand: (_ action: String, _ options: ExtLaunchOptions) -> Void = { _, _ in }
    /// Tests: capture Clipboard/copy and paste instead of touching the real pasteboard.
    var clipboardOverride: (([String: Any]) -> Void)?
    /// Tests: record opens, HUDs, alerts and notifications instead of performing them
    /// (and never read the real pasteboard).
    var sideEffectOverride: ((_ method: String, _ params: [String: Any]) -> Void)?
    /// What the command is launched with (launchCommand from another command, or a user launch).
    var launchOptions = ExtLaunchOptions()
    /// launchCommand(type: Background) of another command: runs without the palette (ExtensionBackground).
    var onBackgroundLaunch: (_ action: String, _ options: ExtLaunchOptions) -> String? = { ExtensionBackground.run($0, $1) }
    /// Toast actions (primaryAction / secondaryAction) of the toasts the extension is showing.
    private(set) var toastActions: [ExtToastAction] = []
    var onToastActionsChanged: () -> Void = {}
    /// The app that was frontmost when the command opened (the palette never activates):
    /// getSelectedText and getSelectedFinderItems read from it.
    let sourceApp: NSRunningApplication? = {
        let app = NSWorkspace.shared.frontmostApplication
        return app?.processIdentifier == ProcessInfo.processInfo.processIdentifier ? nil : app
    }()

    // Stats (main queue).
    private(set) var startedAt = Date()
    private(set) var firstRenderAt: Date?
    private(set) var lastRenderAt: Date?
    private(set) var renderCount = 0
    private(set) var requestCounts: [String: Int] = [:]
    private(set) var unimplemented: [String: Int] = [:]
    private(set) var isRunning = false

    private var process: Process?
    /// The Node process's pid while it runs (tests check that a reload kept the same process).
    var pid: Int32? { process?.isRunning == true ? process?.processIdentifier : nil }
    private var stdin: FileHandle?
    private var sessionID: String?
    private var stopping = false
    private let lock = NSLock()
    private var nextID = 1
    private var pending: [Int: (Any?) -> Void] = [:]
    private let writeQueue = DispatchQueue(label: "bp.ext.write")
    private var readBuffer = Data() // reader queue only
    private var generation = 0 // bumped per launch: output from a previous process is dropped
    private var views: [ExtNode?] = [] // reader queue only
    private var storage: [String: Any]? // reader queue only
    private var storageFile: URL { ExtensionRegistry.dataDirectory(for: ext.name).appendingPathComponent("storage.json") }
    private var aiRequests: [String: ExtensionAI.Request] = [:] // main queue
    /// stop() was asked for while an OAuth sign-in is waiting for its browser redirect.
    private(set) var stopDeferred = false
    private var crashed = false // main queue

    static var overlayScript: URL? {
        Bundle.main.url(forResource: "bp-overlay", withExtension: "js", subdirectory: "vicinae-runtime")
    }

    init(extension ext: InstalledExtension, command: ExtensionCommand) {
        self.ext = ext
        self.command = command
        _ = Self.ignoreSIGPIPE
    }

    deinit { if !stopping { process?.terminate() } } // stop() already scheduled it otherwise

    /// A write to a dead child's stdin must fail with EPIPE, not kill the app.
    private static let ignoreSIGPIPE: Void = { _ = signal(SIGPIPE, SIG_IGN) }()

    /// Every Node process we started, so quitting the app (or a test finishing) never leaves one behind.
    private static var live: [Process] = []
    private static var quitObserver: NSObjectProtocol?

    private static func track(_ p: Process) {
        live.removeAll { !$0.isRunning }
        live.append(p)
        if quitObserver == nil {
            quitObserver = NotificationCenter.default.addObserver(forName: NSApplication.willTerminateNotification, object: nil, queue: nil) { _ in
                for p in live where p.isRunning { p.terminate() }
            }
        }
    }

    static var managerScript: URL? {
        Bundle.main.url(forResource: "extension-manager", withExtension: "js", subdirectory: "vicinae-runtime")
    }

    // MARK: Lifecycle

    /// Ensures the Node runtime (downloading it the first time), then loads the command.
    func start() {
        startedAt = Date()
        // Managed settings (ExtensionsEnabled, ExtensionAllowList): every launch path comes through here.
        if let why = Settings.shared.policy.extensionBlockReason(ext.name) {
            Self.log("[\(ext.name)/\(command.name)] not started: \(why)")
            onFailure(why)
            return
        }
        NodeRuntime.ensure(progress: { [weak self] in self?.onStatus($0) }) { [weak self] result in
            guard let self, !self.stopping else { return }
            switch result {
            case .failure(let error): self.onFailure(error.localizedDescription)
            case .success(let node):
                do { try self.launch(node: node) } catch { self.onFailure("Couldn't start the extension runtime: \(error.localizedDescription)") }
            }
        }
    }

    /// The Node process's environment: scrubbed (HOME, PATH=/usr/bin:/bin, LANG, TMPDIR; no tokens, no user PATH),
    /// plus the system proxy and the corporate root CAs (CorporateNetwork.swift).
    static func childEnvironment(menuBar: Bool) -> [String: String] {
        let env = ProcessInfo.processInfo.environment
        var childEnv = ["HOME": NSHomeDirectory(), "PATH": "/usr/bin:/bin", "LANG": env["LANG"] ?? "en_US.UTF-8", "TMPDIR": NSTemporaryDirectory()]
        if menuBar { childEnv["BP_COMMAND_MODE"] = "menu-bar" } // environment.commandMode
        childEnv.merge(CorporateNetwork.environment()) { mine, _ in mine }
        return childEnv
    }

    private func launch(node: URL) throws {
        guard let script = Self.managerScript else { throw NSError(domain: "bp", code: 1, userInfo: [NSLocalizedDescriptionKey: "extension-manager.js missing from the app bundle"]) }
        let prefs = ExtensionRegistry.preferences(ext, command)
        if !prefs.missing.isEmpty {
            Self.log("[\(ext.name)/\(command.name)] missing required preferences: \(prefs.missing.joined(separator: ", "))")
            onNeedsPreferences(prefs.missing)
            return
        }
        let p = Process()
        // Lives next to extension-manager.js in the bundle, so the sandbox already allows reading it.
        let preload = Self.overlayScript.map { ["-r", $0.path] } ?? []
        if preload.isEmpty { Self.log("[\(ext.name)] bp-overlay.js missing from the app bundle: AI, menu bar, toast actions and OAuth are off") }
        if Settings.shared.data.sandboxExtensions && ExtensionSandbox.available {
            let support = runtimeRoot.appendingPathComponent("support")
            let data = ExtensionRegistry.dataDirectory(for: ext.name)
            try? FileManager.default.createDirectory(at: support, withIntermediateDirectories: true)
            let profile = ExtensionSandbox.profile(node: node, manager: script, extensionDir: ext.dir,
                                                   writable: [support, data, ext.dir.appendingPathComponent("assets")],
                                                   capabilities: ExtensionSandbox.capabilities(of: ext.name), readable: [CorporateNetwork.caFile])
            p.executableURL = ExtensionSandbox.sandboxExec
            p.arguments = ["-p", profile, node.path] + preload + [script.path]
        } else {
            p.executableURL = node
            p.arguments = preload + [script.path]
            Self.log("[\(ext.name)] running WITHOUT the OS sandbox")
        }
        p.currentDirectoryURL = ext.dir
        p.environment = Self.childEnvironment(menuBar: command.isMenuBar)
        let input = Pipe(), output = Pipe(), errors = Pipe()
        p.standardInput = input
        p.standardOutput = output
        p.standardError = errors
        generation += 1
        let gen = generation
        readBuffer = Data()
        views = []
        output.fileHandleForReading.readabilityHandler = { [weak self] h in
            let data = h.availableData
            if data.isEmpty { h.readabilityHandler = nil; return }
            guard let self, self.generation == gen else { return }
            self.received(data)
        }
        let label = "\(ext.name)/\(command.name)"
        errors.fileHandleForReading.readabilityHandler = { [weak self] h in
            let data = h.availableData
            if data.isEmpty { h.readabilityHandler = nil; return }
            let text = String(decoding: data, as: UTF8.self)
            Self.log(text.split(separator: "\n").map { "[\(label)] \($0)" }.joined(separator: "\n"))
            // No-view commands unload themselves (worker.tsx:31-35); the manager only says so on stderr.
            if text.contains("Unloaded extension"), self?.command.mode == "no-view", self?.generation == gen { DispatchQueue.main.async { self?.stop() } }
        }
        p.terminationHandler = { [weak self] proc in
            DispatchQueue.main.async {
                guard let self, self.generation == gen else { return }
                self.isRunning = false
                if !self.stopping { self.onFailure("The extension runtime exited (status \(proc.terminationStatus)). See ~/Library/Logs/BetterPalette/extensions.log") }
            }
        }
        try p.run()
        Self.track(p)
        process = p
        stdin = input.fileHandleForWriting
        isRunning = true
        Self.log("[\(label)] started node pid \(p.processIdentifier)")

        loadSession()
    }

    /// Where the runtime puts support/<name> (Cache, supportPath) and finds extensions/<name>. For
    /// installed extensions that's the real support folder; in test runs an isolated root whose
    /// `extensions` links to the real installs, so tests never leave state (e.g. a remembered
    /// dropdown value) in the user's extension caches.
    private var runtimeRoot: URL {
        let real = ext.dir.deletingLastPathComponent().deletingLastPathComponent()
        guard Settings.isTestRun, real.standardizedFileURL.path == ExtensionRegistry.supportRoot.standardizedFileURL.path else { return real }
        let root = Settings.directory.appendingPathComponent("runtime-root", isDirectory: true)
        let link = root.appendingPathComponent("extensions")
        try? FileManager.default.createDirectory(at: root.appendingPathComponent("support"), withIntermediateDirectories: true)
        if (try? FileManager.default.destinationOfSymbolicLink(atPath: link.path)) == nil {
            try? FileManager.default.createSymbolicLink(at: link, withDestinationURL: ExtensionRegistry.installDirectory)
        }
        return root
    }

    private var loadOptions: [String: Any] {
        [
            "mode": command.isView || command.isMenuBar ? "View" : "NoView", "env": "Production",
            // → assets at extensions/<name>/assets, support/<name>. That's supportRoot for installed
            // extensions (ext.dir = supportRoot/extensions/<name>); the self-test's lives in a temp dir.
            "vicinae_path": runtimeRoot.path,
            "entrypoint": ext.bundle(command).path, "is_raycast": true,
            "command_name": command.name, "extension_id": ext.name, "extension_name": ext.name,
            "owner_or_author_name": ext.author, "arguments": launchOptions.arguments, "preferences": ExtensionRegistry.preferences(ext, command).values,
            "launch_context": launchOptions.context, "launch_type": launchOptions.type,
            // environment.canAccess(): both are answered by the host (ExtensionWindows, ExtensionBrowser).
            "capabilities": ["browserExtension": true, "windowManagement": true, "wallpaper": false, "fileSearch": false],
        ]
    }

    /// Manager/load + Manager/ready for the command, in the running process.
    private func loadSession() {
        let label = "\(ext.name)/\(command.name)"
        request("Manager/load", ["opts": loadOptions]) { [weak self] result in
            guard let self, let sid = (result as? [String: Any])?["session_id"] as? String else {
                DispatchQueue.main.async { self?.onFailure("The extension manager refused to load \(label)") }
                return
            }
            self.lock.withLock { self.sessionID = sid }
            self.request("Manager/ready", ["session_id": sid]) { _ in }
            if self.command.mode == "no-view" { // safety net if the command never finishes
                DispatchQueue.main.asyncAfter(deadline: .now() + 60) { [weak self] in self?.stop() }
            }
        }
    }

    /// Runs the command again in the same Node process (menu-bar refreshes): unloads the current
    /// session and loads a fresh one, which is much cheaper than a new process. Starts one if needed.
    func reload(type: String) {
        launchOptions.type = type
        guard isRunning, !stopping, let sid = lock.withLock({ sessionID }) else { return relaunch() }
        lock.withLock { sessionID = nil } // late messages from the old session are dropped
        request("Manager/unload", ["session_id": sid]) { [weak self] _ in self?.loadSession() }
    }

    /// Ends the running process (if any) and starts the command again, e.g. with new preferences.
    func relaunch() {
        let old = process
        if isRunning { stop() }
        DispatchQueue.main.asyncAfter(deadline: .now() + (old == nil ? 0 : 0.6)) { [weak self] in
            guard let self else { return }
            if old?.isRunning == true { old?.terminate() }
            self.lock.withLock {
                self.sessionID = nil
                self.pending.removeAll()
            }
            self.process = nil
            self.stdin = nil
            self.stopping = false
            self.crashed = false
            self.renderCount = 0
            self.firstRenderAt = nil
            self.lastRenderAt = nil
            self.start()
        }
    }

    /// Unloads the command and ends its Node process.
    func stop() {
        guard !stopping else { return }
        // Signing in: the browser took focus and the palette hid, but the extension still has to
        // receive the code and exchange it. ExtensionOAuth stops it (and reopens the command) after.
        if ExtensionOAuth.isWaiting(self) { stopDeferred = true; return }
        for request in aiRequests.values { request.cancel() }
        aiRequests.removeAll()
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

    /// Runs a toast's primary or secondary action (the overlay's BP/toastAction event).
    func runToastAction(_ action: ExtToastAction) { event("BP/toastAction", ["id": action.id]) }

    private func event(_ method: String, _ params: [String: Any]) {
        messageExtension(["jsonrpc": "2.0", "method": method, "params": params])
    }

    /// A nil result goes out without a `result` member, so the extension's await gets `undefined`
    /// (Raycast's LocalStorage.getItem of a missing key, void APIs), not `null`.
    private func reply(_ id: Any, _ result: Any?) {
        var message: [String: Any] = ["jsonrpc": "2.0", "id": id]
        if let result, !(result is NSNull) { message["result"] = result }
        messageExtension(message)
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
            // Only the current session (a menu-bar reload unloads the previous one in the same process).
            if let sid = params["session_id"] as? String, sid != lock.withLock({ sessionID }) { return }
            guard let payload = params["payload"] as? String,
                  let inner = try? JSONSerialization.jsonObject(with: Data(payload.utf8)) as? [String: Any] else { return }
            handleExtension(inner)
        case "Manager/extensionCrash":
            let reason = params["reason"] as? String ?? "unknown"
            Self.log("[\(ext.name)/\(command.name)] crash: \(reason)")
            DispatchQueue.main.async { [weak self] in
                guard let self, !self.stopping else { return }
                // An uncaught error comes first with its message; the worker's exit follows. Keep the message.
                if self.crashed && reason.hasPrefix("Extension exited prematurely") { return }
                self.crashed = true
                let line = String(reason.split(separator: "\n").first ?? "")
                // Something that isn't an Error was thrown: its stack is "undefined", which says nothing.
                if line.isEmpty || line == "undefined" { self.onFailure("\(self.ext.title) stopped with an error (details in extensions.log)"); return }
                self.onFailure(line.hasPrefix("Error: ") ? "\(self.ext.title): \(line.dropFirst(7))" : "\(self.ext.title) crashed: \(line)")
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
                // Turning the tree into items (thousands of actions for a big grid) happens here, off the main thread.
                for (i, v) in list.enumerated() where v["dirty"] as? Bool == true { next[i]?.prepare() }
                // Remember a settled root view so the next launch can show it at once (RenderCache).
                if list.count == 1, list[0]["dirty"] as? Bool == true, let r = list[0]["root"] as? [String: Any], r["isLoading"] as? Bool != true {
                    RenderCache.save(r, ext: ext, command: command)
                }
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
            onMain(id) { host in
                if host.clipboardOverride != nil { return [String: Any]() } // tests never read the real clipboard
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
            let toast = params["id"] as? String ?? ""
            onMain(id) { host in
                // One toast at a time: a new one takes the place (and the actions) of the last.
                if let shown = host.toastActions.first?.toastID, shown != toast { host.setToastActions([], for: shown) }
                host.onToast(message.isEmpty ? title : "\(title): \(message)", style)
                return nil
            }
        case "UI/updateToast":
            reply(id, nil)
        case "UI/hideToast":
            let toast = params["id"] as? String ?? ""
            onMain(id) { host in host.setToastActions([], for: toast); return nil }
        case "BP/toastActions":
            let toast = params["toastId"] as? String ?? ""
            let actions = (params["actions"] as? [[String: Any]] ?? []).compactMap { a -> ExtToastAction? in
                guard let aid = a["id"] as? String else { return nil }
                return ExtToastAction(toastID: toast, id: aid, title: a["title"] as? String ?? "Action", shortcut: ExtShortcut(a["shortcut"]))
            }
            onMain(id) { host in host.setToastActions(actions, for: toast); return nil }
        case "UI/showHud":
            let text = params["text"] as? String ?? ""
            onMain(id) { host in
                host.onCloseMainWindow()
                if let capture = host.sideEffectOverride { capture(method, params) } else { HUD.show(text) }
                return nil
            }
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
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                self.selectedText { text in
                    if let text, !text.isEmpty { self.reply(id, text) } else { self.replyError(id, "Unable to get selected text from frontmost application") }
                }
            }
        case "BP/pickColor":
            // Color Picker's native module: macOS's own loupe (no Screen Recording permission).
            DispatchQueue.main.async { [weak self] in
                NSColorSampler().show { color in
                    guard let self else { return }
                    guard let c = color?.usingColorSpace(.sRGB) else { self.reply(id, NSNull()); return }
                    self.reply(id, ["red": Double(c.redComponent), "green": Double(c.greenComponent), "blue": Double(c.blueComponent),
                                    "alpha": Double(c.alphaComponent), "colorSpace": "srgb"])
                }
            }
        case "BP/getSelectedFinderItems":
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                self.selectedFinderItems { result in
                    switch result {
                    case .success(let paths): self.reply(id, paths)
                    case .failure(let error): self.replyError(id, error.localizedDescription)
                    }
                }
            }
        case "BP/aiAsk":
            let key = params["id"] as? String ?? UUID().uuidString
            let prompt = params["prompt"] as? String ?? ""
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                self.aiRequests[key] = ExtensionAI.ask(prompt, chunk: { [weak self] text in
                    self?.event("BP/aiChunk", ["id": key, "text": text])
                }, done: { [weak self] result in
                    guard let self else { return }
                    self.aiRequests[key] = nil
                    switch result {
                    case .success(let answer): self.reply(id, answer)
                    case .failure(let error): self.replyError(id, error.localizedDescription)
                    }
                })
            }
        case "BP/aiCancel":
            let key = params["id"] as? String ?? ""
            onMain(id) { host in host.aiRequests.removeValue(forKey: key)?.cancel(); return nil }
        case "UI/sendDesktopNotification":
            let data = params["data"] as? [String: Any] ?? [:]
            onMain(id) { host in
                if let capture = host.sideEffectOverride { capture(method, params) } else { HUD.show(data["title"] as? String ?? "") }
                return nil
            }
        case "UI/confirmAlert":
            let payload = params["payload"] as? [String: Any] ?? [:]
            onMain(id) { host in
                if let capture = host.sideEffectOverride { capture(method, params); return true }
                return Self.confirm(payload)
            }

        case "Application/open":
            let target = params["target"] as? String ?? ""
            let appId = params["appId"] as? String
            onMain(id) { host in
                if let capture = host.sideEffectOverride { capture(method, params) } else { Self.open(target, appId: appId) }
                return nil
            }
        case "Application/showInFileBrowser":
            let path = Self.filePath(params["target"] as? String ?? "")
            let select = params["select"] as? Bool ?? true
            onMain(id) { host in
                guard FileManager.default.fileExists(atPath: path) else { host.replyLater = "No such file: \(path)"; return nil }
                if let capture = host.sideEffectOverride { capture(method, params.merging(["target": path]) { _, b in b }); return nil }
                if select { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: path)]) } else { NSWorkspace.shared.open(URL(fileURLWithPath: path)) }
                return nil
            }
        case "Application/list":
            let target = params["target"] as? String
            onMain(id) { _ in Self.applications(openingTarget: target) }
        case "WindowManagement/getActiveWindow":
            // getFrontmostApplication() reads the active window's app. The palette never activates,
            // so the frontmost app is still the one the user came from.
            onMain(id) { _ in
                guard let app = NSWorkspace.shared.frontmostApplication else { return nil }
                return ["id": String(app.processIdentifier), "title": "", "workspaceId": "", "active": true, "fullscreen": false,
                        "bounds": ["x": 0, "y": 0, "width": 0, "height": 0], "app": Self.appInfo(app)]
            }
        case "Application/getDefault":
            let target = params["target"] as? String ?? ""
            onMain(id) { _ in
                let url = URL(string: target).flatMap { $0.scheme == nil ? nil : $0 } ?? URL(fileURLWithPath: (target as NSString).expandingTildeInPath)
                guard let app = NSWorkspace.shared.urlForApplication(toOpen: url) else { return nil }
                return ["id": Bundle(url: app)?.bundleIdentifier ?? app.path, "name": app.deletingPathExtension().lastPathComponent, "path": app.path]
            }

        case "Command/updateCommandMetadata":
            reply(id, nil)
        case "Command/launchCommand":
            let options = params["options"] as? [String: Any] ?? params
            let name = options["name"] as? String ?? ""
            let target = options["extensionName"] as? String ?? ext.name
            var launch = ExtLaunchOptions()
            launch.arguments = options["arguments"] as? [String: Any] ?? [:]
            launch.context = options["context"] as? [String: Any] ?? [:]
            launch.type = options["type"] as? String ?? "User"
            onMain(id) { host in
                let action = "ext:\(target)/\(name)"
                guard ExtensionRegistry.find(action) != nil else {
                    host.replyLater = "Command \(name) of \(target) isn't installed"
                    return nil
                }
                Self.log("[\(host.ext.name)/\(host.command.name)] launchCommand \(action) (\(launch.type))")
                if launch.type == "Background" {
                    host.replyLater = host.onBackgroundLaunch(action, launch)
                } else {
                    host.onLaunchCommand(action, launch)
                }
                return nil
            }
        case "Command/openExtensionPreferences", "Command/openCommandPreferences":
            onMain(id) { host in host.onOpenPreferences(); return nil }
        case "OAuth/authorize":
            let payload = params["payload"] as? [String: Any] ?? [:]
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                ExtensionOAuth.authorize(host: self, payload: payload) { [weak self] result in
                    switch result {
                    case .success(let code): self?.reply(id, ["code": code])
                    case .failure(let error): self?.replyError(id, error.localizedDescription)
                    }
                }
            }
        case "OAuth/getTokens":
            let provider = params["id"] as? String
            onMain(id) { host in ["set": ExtensionOAuth.tokens(host.ext, provider: provider) as Any? ?? NSNull()] }
        case "OAuth/setTokens":
            let payload = params["payload"] as? [String: Any] ?? [:]
            onMain(id) { host in
                if !ExtensionOAuth.setTokens(host.ext, payload) { host.replyLater = "Couldn't save the tokens" }
                ExtensionOAuth.tokensSaved(by: host)
                return nil
            }
        case "OAuth/removeTokens":
            let provider = params["id"] as? String
            onMain(id) { host in ExtensionOAuth.removeTokens(host.ext, provider: provider); return nil }
        case "BP/getActiveWindow", "BP/getWindowsOnActiveDesktop", "BP/getDesktops", "BP/setWindowBounds":
            answer(id, needing: "windows", api: "WindowManagement") { host, done in
                ExtensionWindows.handle(method, params, sourceApp: host.sourceApp, record: host.sideEffectOverride, done: done)
            }
        case "BP/browserTabs", "BP/browserContent":
            answer(id, needing: "browser", api: "BrowserExtension") { host, done in
                ExtensionBrowser.handle(method, params, sourceApp: host.sourceApp, done: done)
            }
        case "BP/native":
            let module = params["module"] as? String ?? "", fn = params["fn"] as? String ?? ""
            let args = params["args"] as? [Any] ?? []
            answer(id, needing: "native", api: "Native module \(module)") { host, done in ExtensionNative.call(module, fn, args, host: host, done: done) }
        case "BP/trash":
            let paths = (params["paths"] as? [String] ?? []).map(Self.filePath)
            answer(id) { host, done in host.trash(paths, done) }
        case "Application/runInTerminal":
            let opts = params["opts"] as? [String: Any] ?? params
            answer(id) { host, done in host.runInTerminal(opts, done) }
        case "FileSearch/search", "BrowserExtension/getTabs":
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

    /// Set by a main-queue handler to answer with an error instead of its result.
    private var replyLater: String?

    /// Runs an asynchronous host service on the main queue and replies with its result or error.
    /// With `capability`, only extensions whose install-time scan found it may call it (the built-in
    /// test extensions, named bp-*, too in test runs): a capability no scan saw is never granted.
    private func answer(_ id: Any, needing capability: String? = nil, api: String = "",
                        _ work: @escaping (ExtensionHost, @escaping (Result<Any?, Error>) -> Void) -> Void) {
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            if let capability, !(Settings.isTestRun && self.ext.name.hasPrefix("bp-")), !ExtensionSandbox.capabilities(of: self.ext.name).contains(capability) {
                Self.log("[\(self.ext.name)/\(self.command.name)] refused \(api): no \(capability) capability in extensions.lock.json")
                return self.replyError(id, "\(api) isn't allowed for \(self.ext.title): its install-time scan didn't find it. Reinstall it with scripts/install-extension.sh \(self.ext.name)")
            }
            work(self) { [weak self] result in
                switch result {
                case .success(let value): self?.reply(id, value)
                case .failure(let error): self?.replyError(id, error.localizedDescription)
                }
            }
        }
    }

    /// Tests: note a side effect that a capture hook wants to see (nothing else happens).
    func record(_ method: String, _ params: [String: Any]) { sideEffectOverride?(method, params) }

    /// A path from an extension: `~`, file:// URLs and plain paths.
    static func filePath(_ raw: String) -> String {
        if raw.hasPrefix("file://"), let url = URL(string: raw), url.isFileURL { return url.path }
        return (raw as NSString).expandingTildeInPath
    }

    // MARK: Trash and Terminal (main queue)

    /// trash(): moves to the Trash, never deletes (Vicinae's runtime would `rm -r`). Inside the
    /// extension's own folders (or with the sandbox off) it just happens; anywhere else you're asked
    /// first, since the extension couldn't write there itself.
    fileprivate func trash(_ paths: [String], _ done: @escaping (Result<Any?, Error>) -> Void) {
        let fm = FileManager.default
        guard !paths.isEmpty else { return done(.success(nil)) }
        if let missing = paths.first(where: { !fm.fileExists(atPath: $0) }) { return done(.failure(Self.error("No such file: \(missing)"))) }
        let own = [ExtensionRegistry.dataDirectory(for: ext.name), runtimeRoot.appendingPathComponent("support/\(ext.name)"),
                   URL(fileURLWithPath: NSTemporaryDirectory())].map { ExtensionSandbox.realPath($0) + "/" }
        let sandboxed = Settings.shared.data.sandboxExtensions && ExtensionSandbox.available
        let outside = paths.filter { p in !own.contains { ExtensionSandbox.realPath(URL(fileURLWithPath: p)).hasPrefix($0) } }
        if let capture = sideEffectOverride {
            capture("BP/trash", ["target": paths.joined(separator: ", ") + (sandboxed && !outside.isEmpty ? " (asks first)" : "")])
            return done(.success(nil))
        }
        if sandboxed && !outside.isEmpty {
            let alert = NSAlert()
            alert.messageText = "Move \(paths.count == 1 ? "this item" : "\(paths.count) items") to the Trash?"
            let shown = outside.prefix(8).map { ($0 as NSString).abbreviatingWithTildeInPath }.joined(separator: "\n")
            alert.informativeText = "“\(ext.title)” wants to move \(outside.count == 1 ? "it" : "them") to the Trash:\n\n\(shown)\(outside.count > 8 ? "\n…" : "")"
            alert.addButton(withTitle: "Move to Trash").hasDestructiveAction = true
            alert.addButton(withTitle: "Cancel")
            alert.window.level = .modalPanel
            NSApp.activate(ignoringOtherApps: true)
            guard alert.runModal() == .alertFirstButtonReturn else { return done(.failure(Self.error("Cancelled"))) }
        }
        do {
            for p in paths { try fm.trashItem(at: URL(fileURLWithPath: p), resultingItemURL: nil) }
            done(.success(nil))
        } catch {
            done(.failure(Self.error("Couldn't move to the Trash: \(error.localizedDescription)")))
        }
    }

    /// runInTerminal (Vicinae's API and Action.RunInTerminal): the command runs in a new Terminal
    /// window, outside the extension's sandbox, so you're always shown it and asked first. A private,
    /// self-deleting .command file opens in the app that runs .command files (Terminal by default),
    /// so no Apple Events permission is needed.
    fileprivate func runInTerminal(_ opts: [String: Any], _ done: @escaping (Result<Any?, Error>) -> Void) {
        let args = (opts["cmdline"] as? [Any] ?? []).map { "\($0)" }
        guard !args.isEmpty else { return done(.failure(Self.error("Nothing to run"))) }
        func quote(_ s: String) -> String { "'" + s.replacingOccurrences(of: "'", with: "'\\''") + "'" }
        let line = args.map(quote).joined(separator: " ")
        let directory = (opts["workingDirectory"] as? String).map(Self.filePath)
        if let capture = sideEffectOverride {
            capture("Application/runInTerminal", ["target": line + (directory.map { " in \($0)" } ?? "")])
            return done(.success(true))
        }
        let alert = NSAlert()
        alert.messageText = "Run this in Terminal?"
        alert.informativeText = "“\(ext.title)” wants to run:\n\n\(line.count > 600 ? String(line.prefix(600)) + "…" : line)\n\nIt runs outside the extension sandbox, with your full permissions."
        alert.addButton(withTitle: "Run in Terminal")
        alert.addButton(withTitle: "Cancel")
        alert.window.level = .modalPanel
        NSApp.activate(ignoringOtherApps: true)
        guard alert.runModal() == .alertFirstButtonReturn else { return done(.failure(Self.error("Cancelled"))) }
        let dir = URL(fileURLWithPath: NSTemporaryDirectory()).appendingPathComponent("bp-terminal", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let file = dir.appendingPathComponent(UUID().uuidString + ".command")
        var script = "#!/bin/zsh\nrm -f -- \"$0\"\n"
        if let title = opts["title"] as? String, !title.isEmpty { script += "printf '\\e]0;%s\\a' \(quote(title))\n" }
        if let directory { script += "cd -- \(quote(directory)) || exit 1\n" }
        script += line + "\n"
        script += opts["hold"] as? Bool == true ? "echo; read -k 1 -s '?[Process completed: press any key]'\n" : "exit\n"
        guard FileManager.default.createFile(atPath: file.path, contents: Data(script.utf8), attributes: [.posixPermissions: 0o700]) else {
            return done(.failure(Self.error("Couldn't prepare the Terminal command")))
        }
        let terminal = NSWorkspace.shared.urlForApplication(toOpen: file) ?? URL(fileURLWithPath: "/System/Applications/Utilities/Terminal.app")
        NSWorkspace.shared.open([file], withApplicationAt: terminal, configuration: NSWorkspace.OpenConfiguration()) { _, error in
            DispatchQueue.main.async { done(error.map { .failure(Self.error("Couldn't open Terminal: \($0.localizedDescription)")) } ?? .success(true)) }
        }
    }

    static func error(_ message: String) -> Error { NSError(domain: "bp", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }

    /// Runs `work` on the main queue and replies with its result.
    private func onMain(_ id: Any, _ work: @escaping (ExtensionHost) -> Any?) {
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            let result = work(self)
            if let error = self.replyLater {
                self.replyLater = nil
                self.replyError(id, error)
            } else {
                self.reply(id, result)
            }
        }
    }

    // MARK: Selection (main queue)

    /// getSelectedText(): the selection in the app the command was opened from (AX first, ⌘C fallback).
    /// Test runs never touch the real selection or clipboard: BP_TEST_SELECTION stubs it.
    func selectedText(_ done: @escaping (String?) -> Void) {
        if Settings.isTestRun { done(ProcessInfo.processInfo.environment["BP_TEST_SELECTION"]); return }
        Selection.text(from: sourceApp ?? NSWorkspace.shared.frontmostApplication, completion: done)
    }

    /// getSelectedFinderItems(): Finder's selection, when Finder is the app the command was opened
    /// from (as Raycast requires). Asks Finder over Apple Events, which macOS gates behind its
    /// Automation prompt the first time. Tests: BP_TEST_FINDER_SELECTION (paths, one per line).
    func selectedFinderItems(_ done: @escaping (Result<[String], Error>) -> Void) {
        func fail(_ message: String) -> Error { NSError(domain: "bp", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }
        if Settings.isTestRun {
            let stub = ProcessInfo.processInfo.environment["BP_TEST_FINDER_SELECTION"]
            done(stub.map { .success($0.split(separator: "\n").map(String.init)) } ?? .failure(fail("Finder isn't the frontmost application")))
            return
        }
        let app = sourceApp ?? NSWorkspace.shared.frontmostApplication
        guard app?.bundleIdentifier == "com.apple.finder" else { done(.failure(fail("Finder isn't the frontmost application"))); return }
        DispatchQueue.global(qos: .userInitiated).async {
            let source = """
                tell application "Finder" to set picked to selection as alias list
                set out to ""
                repeat with f in picked
                  set out to out & POSIX path of f & linefeed
                end repeat
                return out
                """
            var error: NSDictionary?
            let result = NSAppleScript(source: source)?.executeAndReturnError(&error).stringValue
            DispatchQueue.main.async {
                if let result { done(.success(result.split(separator: "\n").map(String.init))) }
                else { done(.failure(fail("Couldn't read Finder's selection: \(error?[NSAppleScript.errorMessage] as? String ?? "denied")"))) }
            }
        }
    }

    // MARK: Toast actions (main queue)

    fileprivate func setToastActions(_ actions: [ExtToastAction], for toast: String) {
        let before = toastActions.map(\.id)
        toastActions.removeAll { $0.toastID == toast }
        toastActions += actions
        if toastActions.map(\.id) != before { onToastActionsChanged() }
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

    /// The URL `open(target)` means: a URL with a scheme (spaces and other unsafe characters
    /// percent-encoded), else a file path (`~` expanded).
    static func openURL(_ target: String) -> URL {
        let t = target.trimmingCharacters(in: .whitespacesAndNewlines)
        if t.range(of: #"^[A-Za-z][A-Za-z0-9+.-]+:"#, options: .regularExpression) != nil {
            if let u = URL(string: t) { return u.isFileURL ? URL(fileURLWithPath: u.path) : u }
            if let u = t.addingPercentEncoding(withAllowedCharacters: .urlFragmentAllowed.union(CharacterSet(charactersIn: "#%"))).flatMap(URL.init(string:)) { return u }
        }
        return URL(fileURLWithPath: (t as NSString).expandingTildeInPath)
    }

    /// The app `open(target, application)` names: a bundle id, an .app path, or an app name.
    static func appURL(_ appId: String) -> URL? {
        let fm = FileManager.default
        let path = filePath(appId)
        if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: appId) { return url }
        if path.hasSuffix(".app"), fm.fileExists(atPath: path) { return URL(fileURLWithPath: path) }
        let name = appId.hasSuffix(".app") ? String(appId.dropLast(4)) : appId
        return ["/Applications", "/Applications/Utilities", "/System/Applications", "/System/Applications/Utilities",
                NSHomeDirectory() + "/Applications", "/System/Library/CoreServices"]
            .map { URL(fileURLWithPath: "\($0)/\(name).app") }.first { fm.fileExists(atPath: $0.path) }
    }

    static func open(_ target: String, appId: String?) {
        let url = openURL(target)
        guard let appId, !appId.isEmpty else { NSWorkspace.shared.open(url); return }
        let app = appURL(appId)
        if app == nil { log("open: no app \(appId); using the default one") }
        if let app {
            NSWorkspace.shared.open([url], withApplicationAt: app, configuration: NSWorkspace.OpenConfiguration())
        } else {
            NSWorkspace.shared.open(url)
        }
    }

    static func appInfo(_ app: NSRunningApplication) -> [String: Any] {
        let path = app.bundleURL?.path ?? ""
        return ["id": app.bundleIdentifier ?? path, "name": app.localizedName ?? (path as NSString).lastPathComponent, "path": path]
    }

    /// getApplications(): every app in the usual folders, or those that can open `target`.
    static func applications(openingTarget target: String?) -> [[String: Any]] {
        func info(_ url: URL) -> [String: Any] {
            let bundle = Bundle(url: url)
            let name = (bundle?.object(forInfoDictionaryKey: "CFBundleDisplayName") as? String)
                ?? (bundle?.object(forInfoDictionaryKey: "CFBundleName") as? String) ?? url.deletingPathExtension().lastPathComponent
            return ["id": bundle?.bundleIdentifier ?? url.path, "name": name, "path": url.path]
        }
        if let target, !target.isEmpty {
            let url = URL(string: target).flatMap { $0.scheme == nil || $0.scheme!.count < 2 ? nil : $0 }
                ?? URL(fileURLWithPath: (target as NSString).expandingTildeInPath)
            return NSWorkspace.shared.urlsForApplications(toOpen: url).map(info)
        }
        let fm = FileManager.default
        var seen = Set<String>()
        var out: [[String: Any]] = []
        let roots = ["/Applications", "/Applications/Utilities", "/System/Applications", "/System/Applications/Utilities",
                     NSHomeDirectory() + "/Applications"]
        for root in roots {
            for name in (try? fm.contentsOfDirectory(atPath: root)) ?? [] where name.hasSuffix(".app") {
                let url = URL(fileURLWithPath: root).appendingPathComponent(name)
                guard seen.insert(url.path).inserted else { continue }
                out.append(info(url))
            }
        }
        return out.sorted { ($0["name"] as? String ?? "").localizedCaseInsensitiveCompare($1["name"] as? String ?? "") == .orderedAscending }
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
