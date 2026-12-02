// Self-test cases for ROADMAP 5.10 (modifier hotkeys, clashes), 5.21 (script folders, live reload) and 5.11
// (calendar actions). Pure parts only, fed synthetic input: no global hotkey or event tap is installed, no
// permission is asked for, and the calendar cases use fixture events, never the Calendar store.

import AppKit
import Carbon.HIToolbox

extension SelfTest {
    static var scriptFolders: [String: String] = [:]

    /// Script folders and live reload, end to end: a second folder from `scriptsDirectories` is indexed; a
    /// script written there later appears in search on its own (FSEvents), and goes when it stops being
    /// executable. Everything is in the isolated test folder. The report is read 4 s later.
    static func startScriptFolderTest(_ palette: Palette) {
        let extra = Settings.directory.appendingPathComponent("scripts-extra")
        try? FileManager.default.createDirectory(at: extra, withIntermediateDirectories: true)
        func write(_ name: String, _ title: String) {
            let body = "#!/bin/bash\n# @raycast.schemaVersion 1\n# @raycast.title \(title)\n# @raycast.mode silent\necho ok\n"
            FileManager.default.createFile(atPath: extra.appendingPathComponent(name).path, contents: Data(body.utf8), attributes: [.posixPermissions: 0o755])
        }
        write("extra.sh", "BP Extra Folder Script")
        Settings.shared.data.scriptsDirectories = [extra.path, "relative/is-skipped"]
        ScriptWatcher.shared.watch(ScriptCommands.directories) // the settings sink does this too, a turn later
        palette.reloadIndexes()
        func top(_ q: String) -> String { palette.rootIndex.query(q, limit: 3).first.map { "\($0.title) [\($0.subtitle)]" } ?? "-" }
        scriptFolders["extra_indexed"] = top("bp extra folder script")
        scriptFolders["watched"] = ScriptWatcher.shared.watched.map { $0.replacingOccurrences(of: Settings.directory.path, with: "$TEST") }.joined(separator: ",")
        var fixture = SettingsData()
        fixture.scriptsDirectories = ["~/bp-a", "relative", "  ", "~/bp-a/", "/tmp/bp-b", "\"/tmp/bp-c\""]
        scriptFolders["directories"] = ScriptCommands.directories(for: fixture).map {
            $0.path.replacingOccurrences(of: Settings.directory.path, with: "$TEST").replacingOccurrences(of: NSHomeDirectory(), with: "~")
        }.joined(separator: ",")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { write("live.sh", "BP Live Reload Script") }
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.2) {
            scriptFolders["live_added"] = top("bp live reload script")
            try? FileManager.default.setAttributes([.posixPermissions: 0o644], ofItemAtPath: extra.appendingPathComponent("live.sh").path)
        }
    }

    static var appWatcher: [String: String] = [:]

    /// Apps installed while running (AppWatcher): an app in a test-only app folder is indexed; one copied there
    /// later appears in search on its own, with no relaunch or reload. The folder is inside the isolated test
    /// profile (`Providers.testAppRoot`). The report is read 4 s later.
    static func startAppWatcherTest(_ palette: Palette) {
        let root = Settings.directory.appendingPathComponent("test-apps")
        try? FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        func install(_ name: String) {
            let contents = root.appendingPathComponent("\(name).app/Contents")
            try? FileManager.default.createDirectory(at: contents, withIntermediateDirectories: true)
            let plist: [String: Any] = ["CFBundleIdentifier": "dev.betterpalette.selftest.\(name.lowercased())", "CFBundleName": name]
            (plist as NSDictionary).write(to: contents.appendingPathComponent("Info.plist"), atomically: true)
        }
        install("BPWatchedOne")
        Providers.testAppRoot = root.path
        AppWatcher.shared.settle = 0.5
        palette.reloadIndexes()
        AppWatcher.shared.onChange = { palette.reloadIndexes() }
        AppWatcher.shared.start()
        func top(_ q: String) -> String { palette.rootIndex.query(q, limit: 3).first?.title ?? "-" }
        appWatcher["indexed"] = top("bpwatchedone")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { install("BPWatchedTwo") }
        DispatchQueue.main.asyncAfter(deadline: .now() + 3.6) { appWatcher["live_added"] = top("bpwatchedtwo") }
    }

    /// The report half of `startAppWatcherTest`.
    static func appWatcherReport(_ palette: Palette) -> [String: String] { appWatcher }

    /// The report half of `startScriptFolderTest`.
    static func scriptFolderReport(_ palette: Palette) -> [String: String] {
        var out = scriptFolders
        out["live_removed"] = palette.rootIndex.query("bp live reload script", limit: 3).contains { $0.title == "BP Live Reload Script" } ? "still there" : "gone"
        out["relevant"] = ["\(Settings.directory.path)/scripts-extra/x.sh", "\(Settings.directory.path)/scripts-extra/.DS_Store",
                           "\(Settings.directory.path)/scripts-extra/sub/y.sh", "/elsewhere/z.sh"]
            .map { ScriptWatcher.shared.isRelevant($0) ? "y" : "n" }.joined()
        return out
    }

    /// Calendar actions on fixtures: meeting links, typed events, free slots, and Create Event through the palette.
    static func calendarReport(_ palette: Palette) -> [String: String] {
        var out: [String: String] = [:]
        let links: [[String?]] = [
            [nil, "Zoom", "Join Zoom Meeting https://us02web.zoom.us/j/81234567890?pwd=abc."],
            [nil, "https://meet.google.com/abc-defg-hij", nil],
            [nil, nil, "Microsoft Teams meeting\nJoin on your computer\n<https://teams.microsoft.com/l/meetup-join/19%3ameeting_ABC%40thread.v2/0?context=%7b%7d>"],
            ["https://acme.webex.com/acme/j.php?MTID=m123", nil, nil],
            [nil, "https://chime.aws/1234567890", nil],
            [nil, nil, "Huddle: https://app.slack.com/huddle/T01ABCDEF/C02GHIJKL"],
            [nil, "https://around.co/r/team-sync", nil],
            [nil, "Room 4 / https://whereby.com/acme-standup", nil],
            [nil, nil, "https://nam12.safelinks.protection.outlook.com/?url=https%3A%2F%2Fteams.microsoft.com%2Fl%2Fmeetup-join%2F19%253ameeting_X%2540thread.v2%2F0&data=05"],
            [nil, "https://example.com/agenda", "Agenda at https://docs.example.com"],
            [nil, nil, "Backup: https://whereby.com/x, main https://zoom.us/j/123"],
            [nil, "https://meet.goto.com/123456789", nil], [nil, nil, "https://meet.jit.si/BPTest"], [nil, nil, "zoommtg://zoom.us/join?confno=123"],
            [nil, "https://acme.zoomgov.com/j/1601234567", nil], [nil, nil, "FaceTime: https://facetime.apple.com/join#v=1&p=abc"],
        ]
        out["meeting_links"] = links.map { MeetingLinks.find($0)?.provider ?? "-" }.joined(separator: ",")
        out["meeting_urls"] = [links[0], links[2], links[8]].map { MeetingLinks.find($0)?.url.absoluteString ?? "-" }.joined(separator: " ")

        // Typed events, read relative to today: "title|days from today|start|minutes" or "title|weekday|all day".
        let cal = Calendar.current
        let today = cal.startOfDay(for: Date())
        func describe(_ text: String) -> String {
            guard let d = EventParser.parse(text) else { return "-" }
            let days = cal.dateComponents([.day], from: today, to: cal.startOfDay(for: d.start)).day ?? 0
            if d.allDay { return "\(d.title)|\(d.start.formatted(Date.FormatStyle(locale: Locale(identifier: "en_US")).weekday(.abbreviated)))|all day" }
            let hm = d.start.formatted(Date.FormatStyle(locale: Locale(identifier: "en_GB")).hour(.twoDigits(amPM: .omitted)).minute(.twoDigits))
            return "\(d.title)|+\(days)|\(hm)|\(Int(d.end.timeIntervalSince(d.start) / 60))"
        }
        out["parse"] = ["lunch with sam tomorrow 1pm", "standup tomorrow 9:30am for 15 min", "create event design review tomorrow at 4pm for 1.5 hours",
                        "dentist friday", "call mom tomorrow at noon", "tomorrow 3pm", "sam", "1:1 sync"].map(describe).joined(separator: " ; ")
        out["parse_range"] = describe("review tomorrow from 2pm to 4pm")

        // Free slots on a fixed Monday (16 March 2026, UTC, en_US): busy 9:30–10, 10:15–11 (the 15 minutes between
        // are too short), 12–13 and 12:30–13:30 (they merge), 16:45–17:30; the day 9–17; slots of 30 min or more.
        var utc = Calendar(identifier: .gregorian)
        utc.timeZone = TimeZone(identifier: "UTC")!
        let day = utc.date(from: DateComponents(year: 2026, month: 3, day: 16))!
        func at(_ h: Double) -> Date { day.addingTimeInterval(h * 3600) }
        let busy = [(9.5, 10.0), (12.0, 13.0), (12.5, 13.5), (16.75, 17.5), (10.25, 11.0)].map { Availability.Busy(start: at($0.0), end: at($0.1)) }
        func slots(now: Date) -> [Availability.Busy] { Availability.freeSlots(busy: busy, day: day, from: 9, to: 17, minimum: 30, now: now, calendar: utc) }
        func clean(_ s: String) -> String { s.replacingOccurrences(of: "\u{202f}", with: " ").replacingOccurrences(of: "\u{2009}", with: " ") }
        let en = Locale(identifier: "en_US"), zone = TimeZone(identifier: "UTC")!
        out["availability_text"] = clean(Availability.text([(day, slots(now: day.addingTimeInterval(-86400))), (day.addingTimeInterval(86400), [])], locale: en, timeZone: zone, calendar: utc))
        out["availability_now"] = clean(Availability.text([(day, slots(now: at(10.12)))], locale: en, timeZone: zone, calendar: utc))
        out["availability_days"] = [(day.addingTimeInterval(2 * 86400), Availability.Span.week), (day.addingTimeInterval(5 * 86400), .week), (day, .tomorrow)]
            .map { now, span in Availability.days(span, now: now, calendar: utc).map { $0.formatted(Date.FormatStyle(locale: en, timeZone: zone).weekday(.abbreviated)) }.joined(separator: " ") }
            .joined(separator: " | ")
        out["draft_when"] = clean(EventDraft(title: "x", start: at(13), end: at(14), allDay: false).when(locale: en, timeZone: zone, calendar: utc))
            + " / " + clean(EventDraft(title: "x", start: day, end: day.addingTimeInterval(2 * 86400), allDay: true).when(locale: en, timeZone: zone, calendar: utc))
        // My Schedule in the palette: the Create row, its confirm step and the (recorded) event; availability rows.
        for (k, v) in palette.calendarSelfTest() { out[k] = clean(v) }
        return out
    }

    static func modifierHotkeyReport() -> [String: String] {
        var out: [String: String] = [:]
        // The settings grammar: canonical text for what parses, "-" for what doesn't (plain chords belong to Carbon).
        let inputs = ["Cmd Cmd", "rightoption rightoption", "RightCmd", "Cmd", "RightOption+Space", "lctrl+shift+k", "⌘ ⌘", "Right⌥+Space",
                      "Ctrl+Option+V", "Option Shift", "RightCmd+RightCmd+K", "LeftCmd RightCmd", "ropt+#49", "RightOption+Nope"]
        out["parse"] = inputs.map { ModifierHotkey.parse($0)?.text ?? "-" }.joined(separator: " | ")
        out["labels"] = ["Cmd Cmd", "RightOption RightOption", "RightCmd", "RightOption+Space", "LeftCtrl+Shift+Space"]
            .map { ModifierHotkey.parse($0)?.label ?? "-" }.joined(separator: " | ")
        out["plain_label"] = ModifierHotkey.fromPlain(.controlOptionSpace).label + " " + (HotkeyValue.plain(.controlOptionSpace).label == Shortcut.controlOptionSpace.label ? "same" : "differs")

        // The monitor's matcher, fed key events: ⌘⌘ (either side), a lone Right⌥ tap, Right⌥+Space.
        let keys = [ModifierHotkey.parse("Cmd Cmd")!, ModifierHotkey.parse("RightOption")!, ModifierHotkey.parse("RightOption+Space")!]
        var m = ModifierMatcher()
        var log: [String] = []
        func mod(_ code: Int, _ down: Bool, _ t: Double, armed: Bool = true) {
            if let i = m.modifier(keys, keyCode: code, down: down, at: t, armed: armed) { log.append("fire\(i)@\(t)") }
        }
        func key(_ code: Int, _ down: Bool, held: UInt8, repeat r: Bool = false, armed: Bool = true) {
            let (i, swallow) = m.key(keys, keyCode: code, down: down, repeat: r, heldNow: held, armed: armed)
            log.append("\(down ? "down" : "up")\(r ? "(repeat)" : "")\(i.map { "→fire\($0)" } ?? "")\(swallow ? " swallowed" : "")")
        }
        mod(kVK_Command, true, 0); mod(kVK_Command, false, 0.1); mod(kVK_RightCommand, true, 0.2); mod(kVK_RightCommand, false, 0.3) // ⌘ then right ⌘: either side
        mod(kVK_RightOption, true, 1.0); mod(kVK_RightOption, false, 1.1) // lone right ⌥
        mod(kVK_Option, true, 1.5); mod(kVK_Option, false, 1.6) // left ⌥: not Right⌥
        mod(kVK_RightOption, true, 2.0); key(kVK_Space, true, held: ModifierSides.rightOption); key(kVK_Space, true, held: ModifierSides.rightOption, repeat: true)
        key(kVK_Space, false, held: ModifierSides.rightOption); mod(kVK_RightOption, false, 2.2) // the chord, then no tap
        mod(kVK_Option, true, 3.0); key(kVK_Space, true, held: ModifierSides.leftOption); key(kVK_Space, false, held: ModifierSides.leftOption); mod(kVK_Option, false, 3.2) // ⌥Space stays the app's
        mod(kVK_Command, true, 4.0); mod(kVK_Command, false, 4.1); mod(kVK_Command, true, 4.7); mod(kVK_Command, false, 4.8) // too slow
        mod(kVK_Command, true, 5.0); mod(kVK_Command, false, 5.5) // held
        mod(kVK_Command, true, 6.0); mod(kVK_Command, false, 6.1); m.click(); mod(kVK_Command, true, 6.2); mod(kVK_Command, false, 6.3) // ⌘-click between
        mod(kVK_Command, true, 7.0, armed: false); mod(kVK_Command, false, 7.1, armed: false); mod(kVK_Command, true, 7.2, armed: false); mod(kVK_Command, false, 7.3, armed: false)
        mod(kVK_RightOption, true, 8.0); key(kVK_Space, true, held: ModifierSides.rightOption, armed: false); key(kVK_Space, false, held: ModifierSides.rightOption, armed: false); mod(kVK_RightOption, false, 8.2) // paused
        out["matcher"] = log.joined(separator: ", ")

        // The recorder's rules (HotkeyRecording), the same timings.
        func record(_ steps: [(Int, Bool?, Double)], heldForKey: UInt8 = 0, expireAt: Double? = nil) -> String {
            var r = HotkeyRecording()
            var got: HotkeyValue?
            for (code, down, t) in steps {
                if let down { got = r.modifier(keyCode: code, down: down, at: t) ?? got } else { got = r.key(keyCode: code, heldNow: heldForKey) ?? got }
            }
            if got == nil, let t = expireAt { got = r.expire(at: t) }
            switch got {
            case .plain(let s)?: return "plain:\(s.label)"
            case .special(let t)?: return t
            case nil: return "-"
            }
        }
        out["recorder"] = [
            record([(kVK_RightCommand, true, 0), (kVK_RightCommand, false, 0.1)], expireAt: 0.6),
            record([(kVK_RightCommand, true, 0), (kVK_RightCommand, false, 0.1)], expireAt: 0.3),
            record([(kVK_Command, true, 0), (kVK_Command, false, 0.1)], expireAt: 0.6),
            record([(kVK_Command, true, 0), (kVK_Command, false, 0.1), (kVK_Command, true, 0.2), (kVK_Command, false, 0.3)]),
            record([(kVK_RightOption, true, 0), (kVK_RightOption, false, 0.1), (kVK_RightOption, true, 0.2), (kVK_RightOption, false, 0.3)]),
            record([(kVK_Command, true, 0), (kVK_Command, false, 0.1), (kVK_RightCommand, true, 0.2), (kVK_RightCommand, false, 0.3)]),
            record([(kVK_Space, nil, 0)], heldForKey: ModifierSides.rightOption),
            record([(kVK_Space, nil, 0)], heldForKey: ModifierSides.leftOption | ModifierSides.rightOption),
            record([(kVK_ANSI_K, nil, 0)], heldForKey: ModifierSides.leftControl | ModifierSides.rightShift),
            record([(kVK_ANSI_K, nil, 0)]),
            record([(kVK_F5, nil, 0)]),
        ].joined(separator: " | ")

        // The recorder engine on synthetic NSEvents (what every hotkey box runs): right ⌥ then Space records
        // Right⌥ Space; keys another command has are refused and recording goes on.
        let engine = HotkeyRecorderEngine()
        var recorded: [String] = []
        var refuse = true
        engine.onRecord = { v in
            if refuse, case .plain = v { refuse = false; recorded.append("refused \(v.label)"); return false }
            recorded.append(v.label)
            return true
        }
        func event(_ type: NSEvent.EventType, _ code: Int, _ flags: UInt, _ t: Double) -> NSEvent? {
            NSEvent.keyEvent(with: type, location: .zero, modifierFlags: NSEvent.ModifierFlags(rawValue: flags), timestamp: t, windowNumber: 0, context: nil,
                             characters: type == .flagsChanged ? "" : " ", charactersIgnoringModifiers: type == .flagsChanged ? "" : " ", isARepeat: false, keyCode: UInt16(code))
        }
        for e in [event(.flagsChanged, kVK_Option, 0x80020, 10), event(.keyDown, kVK_Space, 0x80020, 10.05), // left ⌥ Space: plain, refused
                  event(.flagsChanged, kVK_Option, 0x100, 10.1),
                  event(.flagsChanged, kVK_RightOption, 0x80040, 11), event(.keyDown, kVK_Space, 0x80040, 11.05)].compactMap({ $0 }) {
            _ = engine.handle(e)
        }
        out["engine"] = recorded.joined(separator: ", ")

        // Clashes on a fixture settings file: overlaps across the forms, a duplicate, a key macOS refused.
        var s = SettingsData()
        s.hotkey = .optionSpace
        s.doubleTap = "command"
        s.clipboardHotkey = .controlOptionV
        s.clipboardHistory = true
        s.modifierHotkeys = ["cmd:emoji": "RightOption+Space", "cmd:logos": "RightCmd", "cmd:ai": "nonsense"]
        let f19 = Shortcut(keyCode: UInt32(kVK_F19), modifiers: 0)
        s.commandHotkeys = ["cmd:files": .controlOptionV, "cmd:snippets": f19, "cmd:emoji": .commandShiftSpace]
        let names = ["cmd:emoji": "Search Emoji", "cmd:logos": "Brand Icons", "cmd:files": "Search Files", "cmd:snippets": "Search Snippets"]
        let title: (String) -> String? = { names[$0] }
        out["clash_entries"] = HotkeyClashes.all(s, titleOf: title).map { "\($0.title)=\($0.label)" }.joined(separator: ", ")
        out["clash_problems"] = HotkeyClashes.problems(s, refused: [f19], titleOf: title).map(\.message).joined(separator: " // ")
        out["clash_owner"] = [
            HotkeyClashes.owner(s, .special("RightCmd"), except: "cmd:other", titleOf: title),
            HotkeyClashes.owner(s, .special("LeftOption+Space"), except: "cmd:other", titleOf: title),
            HotkeyClashes.owner(s, .plain(.controlOptionV), except: HotkeyClashes.clipboardID, titleOf: title),
            HotkeyClashes.owner(s, .special("Cmd Cmd"), except: HotkeyClashes.mainID, titleOf: title),
            HotkeyClashes.owner(s, .special("RightCtrl+Space"), except: "cmd:other", titleOf: title),
        ].map { $0 ?? "-" }.joined(separator: " | ")
        // One id, one hotkey: a monitor entry replaces the plain one and the reverse.
        var t = s
        t.setHotkey("cmd:files", .special("RightCmd+K"))
        let a = "\(t.commandHotkeys["cmd:files"] == nil) \(t.hotkeyValue("cmd:files")?.label ?? "-")"
        t.setHotkey("cmd:files", .plain(.controlOptionCommandV))
        let b = "\(t.modifierHotkeys["cmd:files"] == nil) \(t.hotkeyValue("cmd:files")?.label ?? "-")"
        t.setHotkey(HotkeyClashes.mainID, .special("RightCmd"))
        t.setHotkey(HotkeyClashes.mainID, nil)
        out["set_hotkey"] = "\(a) | \(b) | main kept \(t.hotkey == .optionSpace && t.modifierHotkeys[HotkeyClashes.mainID] == nil)"
        // settings.json round trip, and the monitor never installs a tap in a test run.
        if let data = try? JSONEncoder().encode(s), let back = try? JSONDecoder().decode(SettingsData.self, from: data) {
            out["settings_roundtrip"] = back.modifierHotkeys == s.modifierHotkeys ? "ok" : "lost"
        }
        let monitor = ModifierHotkeyMonitor.shared
        let before = monitor.count
        monitor.configure([(keys[0], {})])
        out["monitor_in_test_run"] = "\(monitor.state == .off) count=\(monitor.count)"
        monitor.configure([])
        out["monitor_in_test_run"]! += " → \(monitor.count) (was \(before))"
        return out
    }
}
