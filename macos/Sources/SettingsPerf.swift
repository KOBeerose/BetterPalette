// `--perf-settings <out.json>`: how long each Settings page takes to lay out and draw, and to redraw
// after a settings change (what a toggle or a keystroke in a field costs). The Extensions page also
// gets its real interactions timed: arrow keys and clicks in the table, expand/collapse, scrolling,
// typing in the search field, toggling Enabled, setting an alias or a hotkey.
//
// An interaction is timed from the event to the main run loop going quiet: the SwiftUI update, the
// table's diff, layout, drawing into the (invisible, alpha 0) window, the AppDelegate's settings sinks
// and disk writes. Anything a debounce pushes later is caught by a 1 s drain afterwards and counted
// as that interaction's longest main-thread block. test.sh fails an interaction over 50 ms: a few
// frames, the point where a click or a key feels laggy.

import AppKit
import Carbon.HIToolbox
import SwiftUI

enum SettingsPerf {
    static func runIfRequested(summary: @escaping () -> [String: Int], catalog: @escaping () -> [Hit]) {
        guard let i = CommandLine.arguments.firstIndex(of: "--perf-settings"), CommandLine.arguments.indices.contains(i + 1) else { return }
        let out = CommandLine.arguments[i + 1]
        // A run-loop timer, not a main-queue block: work the page queues on the main queue (settings sinks, icon
        // loads) then runs inside the measurements, as it does for the user. GCD never drains the main queue
        // while one of its blocks is running.
        Timer.scheduledTimer(withTimeInterval: 2, repeats: false) { _ in
            var report: [String: Any] = [:]
            for page in SettingsPage.allCases { autoreleasepool {
                let view = SettingsView(page: page, summary: summary, catalog: catalog, permissions: { (true, true) })
                let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1180, height: 760), styleMask: [.titled, .fullSizeContentView], backing: .buffered, defer: false)
                window.isReleasedWhenClosed = false
                // Hosted the way SettingsWindowController hosts it (a controller, not a bare NSHostingView).
                let controller = NSHostingController(rootView: view)
                let host = controller.view
                window.contentViewController = controller
                window.setContentSize(NSSize(width: 1180, height: 760))
                func frame() -> Double {
                    let t0 = CACurrentMediaTime()
                    host.layoutSubtreeIfNeeded()
                    if let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) { host.cacheDisplay(in: host.bounds, to: rep) }
                    return (CACurrentMediaTime() - t0) * 1000
                }
                let first = frame()
                // A settings change (as a toggle would): every observing view re-evaluates.
                var change = 0.0
                for n in 0..<5 {
                    Settings.shared.data.aliases["perf:test"] = n % 2 == 0 ? "zz\(n)" : nil
                    RunLoop.main.run(until: Date().addingTimeInterval(0.01))
                    let t0 = CACurrentMediaTime()
                    _ = frame()
                    change = max(change, (CACurrentMediaTime() - t0) * 1000)
                }
                Settings.shared.data.aliases["perf:test"] = nil
                report[page.rawValue] = ["first": first, "after_change": change]
                if page == .extensions { report["extensions_interactions"] = extensionsInteractions(window, host) }
                window.close()
                window.contentViewController = nil // the page stops observing anything before the next one is measured
            } }
            if let data = try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys]) { FileManager.default.createFile(atPath: out, contents: data) }
            NSApp.terminate(nil)
        }
    }

    private static let log = ProcessInfo.processInfo.environment["BP_PERF_LOG"] != nil

    /// Runs `action`, then the run loop until nothing is left to do. Returns the main-thread time spent
    /// (idle waits excluded) and the longest single block.
    static func settle(_ window: NSWindow, quietFor: Int = 3, atLeast: Double = 0, _ action: () -> Void) -> (busy: Double, block: Double) {
        let wait = 0.001
        let t0 = CACurrentMediaTime()
        action()
        var busy = CACurrentMediaTime() - t0, block = busy, quiet = 0
        while quiet < quietFor || CACurrentMediaTime() - t0 < atLeast, CACurrentMediaTime() - t0 < 5 {
            let s = CACurrentMediaTime()
            let r = CFRunLoopRunInMode(.defaultMode, wait, true)
            window.layoutIfNeeded()
            window.displayIfNeeded()
            let d = CACurrentMediaTime() - s
            let work = r == .handledSource ? d : max(0, d - wait)
            busy += work
            block = max(block, work)
            quiet = work < 0.0005 ? quiet + 1 : 0
        }
        return (busy * 1000, block * 1000)
    }

    static func subviews<T: NSView>(of view: NSView, _ type: T.Type) -> [T] {
        view.subviews.flatMap { v in ((v as? T).map { [$0] } ?? []) + subviews(of: v, type) }
    }

    private static func key(_ code: Int, _ chars: String, _ flags: NSEvent.ModifierFlags = [], window: NSWindow? = nil) -> NSEvent {
        NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window?.windowNumber ?? 0,
                         context: nil, characters: chars, charactersIgnoringModifiers: chars, isARepeat: false, keyCode: UInt16(code))!
    }

    private static func click(_ view: NSView) -> NSEvent {
        let p = view.convert(NSPoint(x: view.bounds.midX, y: view.bounds.midY), to: nil)
        return NSEvent.mouseEvent(with: .leftMouseDown, location: p, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                  windowNumber: view.window?.windowNumber ?? 0, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
    }

    /// Median and worst busy time (ms) per interaction on the Extensions page, over a few repetitions each.
    /// BP_PERF_LOG=1 prints every repetition; BP_PERF_EACH=n selects every row n times and prints each
    /// extension's cost (which one is slow, and why: its preference and command counts).
    static func extensionsInteractions(_ window: NSWindow, _ host: NSView) -> [String: [String: Double]] {
        // On screen but invisible, so drawing happens the way it does for the user.
        window.alphaValue = 0
        window.ignoresMouseEvents = true
        window.setFrameOrigin(NSPoint(x: -20000, y: -20000))
        window.orderFrontRegardless()
        _ = settle(window, atLeast: 0.5) {}
        var result: [String: [String: Double]] = [:]
        func missing(_ what: String) { result[what] = ["median": 1e6, "worst": 1e6] }
        func record(_ name: String, _ times: Int, _ action: (Int) -> Void) {
            var all: [Double] = []
            for n in 0..<times {
                let r = settle(window) { action(n) }
                if log { FileHandle.standardError.write(Data("\(name) #\(n): busy \(Int(r.busy)) ms, longest block \(Int(r.block)) ms\n".utf8)) }
                all.append(r.busy)
            }
            // Debounced work lands here: it still blocks the main thread, so it counts.
            let tail = settle(window, atLeast: 1.0) {}.block
            all.sort()
            result[name] = ["median": all[all.count / 2], "worst": max(all.last ?? 0, tail)]
        }
        // The real installed extensions, read-only (test runs never write to them). Fewer than two: nothing to measure.
        guard ExtensionRegistry.installed.count > 1 else { result["skipped_no_extensions"] = ["median": 0, "worst": 0]; return result }
        guard let outline = subviews(of: host, NSOutlineView.self).first else { missing("missing_table"); return result }
        func column(_ id: String) -> Int { outline.column(withIdentifier: NSUserInterfaceItemIdentifier(id)) }
        /// A command row on screen (the first extension expanded), for the per-command cells.
        func commandRow() -> Int {
            if let first = outline.item(atRow: 0), !outline.isItemExpanded(first) { outline.expandItem(first) }
            return outline.numberOfRows > 1 ? 1 : 0
        }
        window.makeFirstResponder(outline)

        record("select_next_row_key", 6) { n in outline.keyDown(with: key(n < 3 ? kVK_DownArrow : kVK_UpArrow, n < 3 ? "\u{F701}" : "\u{F700}")) }
        if let times = ProcessInfo.processInfo.environment["BP_PERF_EACH"].flatMap(Int.init) {
            for _ in 0..<times {
                for row in 0..<outline.numberOfRows {
                    let t = settle(window) { outline.selectRowIndexes(IndexSet(integer: row), byExtendingSelection: false) }
                    guard let e = (outline.item(atRow: row) as? ExtSettingsRow)?.ext else { continue }
                    let prefs = ExtensionRegistry.declaredPreferences(e, nil).count + e.commands.map { ExtensionRegistry.declaredPreferences(e, $0).count }.reduce(0, +)
                    FileHandle.standardError.write(Data("select \(e.name): \(Int(t.busy)) ms (\(prefs) preferences, \(e.commands.count) commands)\n".utf8))
                }
            }
        }
        record("select_row_click", 6) { n in outline.selectRowIndexes(IndexSet(integer: (n * 7) % max(1, outline.numberOfRows)), byExtendingSelection: false) }
        _ = settle(window) { outline.selectRowIndexes(IndexSet(integer: 0), byExtendingSelection: false) }
        record("expand_collapse", 6) { n in outline.keyDown(with: key(n % 2 == 0 ? kVK_RightArrow : kVK_LeftArrow, n % 2 == 0 ? "\u{F703}" : "\u{F702}")) }
        // Everything expanded, then page through it (rows realised as they scroll in).
        _ = settle(window) { outline.expandItem(nil, expandChildren: true) }
        if let scroll = outline.enclosingScrollView {
            record("scroll_page", 8) { n in
                let h = scroll.contentView.bounds.height
                scroll.contentView.scroll(to: NSPoint(x: 0, y: min(max(0, outline.frame.height - h), CGFloat(n % 4 + 1) * h * 0.9)))
                scroll.reflectScrolledClipView(scroll.contentView)
            }
            _ = settle(window) { scroll.contentView.scroll(to: .zero); scroll.reflectScrolledClipView(scroll.contentView) }
        }
        // The real cells: a click on Enabled, an alias typed and committed, a hotkey recorded and removed.
        let row = commandRow()
        _ = settle(window) {}
        record("toggle_enabled", 4) { _ in outline.view(atColumn: column("enabled"), row: row, makeIfNecessary: true)?.mouseDown(with: click(outline)) }
        record("edit_alias", 4) { n in
            // A click on the alias cell puts a text field there.
            let cell = outline.view(atColumn: column("alias"), row: row, makeIfNecessary: true)
            cell?.mouseDown(with: click(outline))
            guard let field = cell.flatMap({ subviews(of: $0, NSTextField.self).first }), let editor = field.currentEditor() as? NSTextView else {
                missing("missing_alias_field"); return
            }
            editor.selectAll(nil)
            editor.insertText(n % 2 == 0 ? "zq\(n)" : "", replacementRange: editor.selectedRange())
            window.makeFirstResponder(outline) // ends editing: the alias is saved
        }
        record("record_hotkey", 4) { n in
            guard let cell = outline.view(atColumn: column("hotkey"), row: row, makeIfNecessary: true) else { missing("missing_hotkey_cell"); return }
            cell.mouseDown(with: click(cell))
            NSApp.sendEvent(n % 2 == 0 ? key(kVK_ANSI_K, "k", [.option, .shift], window: window) : key(kVK_Delete, "\u{7f}", window: window))
        }
        // Typing in the search field, through the field editor like real keys.
        let fields = subviews(of: host, NSTextField.self).filter { $0.isEditable && ($0.placeholderString ?? "").localizedCaseInsensitiveContains("search extensions") }
        if let field = fields.first, window.makeFirstResponder(field), let editor = field.currentEditor() as? NSTextView {
            record("type_search_char", 6) { n in
                if n < 3 { editor.insertText(["c", "o", "l"][n], replacementRange: editor.selectedRange()) } else { editor.deleteBackward(nil) }
            }
        } else { missing("missing_search_field") }
        window.orderOut(nil)
        return result
    }
}
