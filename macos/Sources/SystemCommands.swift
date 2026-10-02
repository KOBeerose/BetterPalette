// System commands (Raycast's "System" set). Destructive ones go through loginwindow, which shows
// its own confirmation. Finder/System Events ones ask for Automation permission the first time.
// Media keys are posted as the keyboard's own NX system-defined events (the Accessibility permission
// BetterPalette already has for pasting); volume and the microphone go through CoreAudio, no prompt.
// Not here on purpose: Empty Trash (nothing is ever deleted outright; Open Trash instead) and
// Do Not Disturb / Focus (no public API toggles it; the Focus framework only reads the state).

import AppKit
import AudioToolbox
import CoreAudio

enum SystemCommands {
    struct Command { let id: String; let title: String; let keywords: String; let symbol: String }

    static let all: [Command] = [
        Command(id: "lock", title: "Lock Screen", keywords: "lock away", symbol: "lock"),
        Command(id: "sleep", title: "Sleep", keywords: "suspend", symbol: "moon.zzz"),
        Command(id: "displaysleep", title: "Sleep Displays", keywords: "screen off monitor", symbol: "display"),
        Command(id: "screensaver", title: "Start Screen Saver", keywords: "screensaver", symbol: "sparkles.tv"),
        Command(id: "darkmode", title: "Toggle Dark Mode", keywords: "appearance light theme", symbol: "circle.lefthalf.filled"),
        Command(id: "hiddenfiles", title: "Toggle Hidden Files in Finder", keywords: "dotfiles show hide", symbol: "eye"),
        Command(id: "opentrash", title: "Open Trash", keywords: "bin deleted finder", symbol: "trash"),
        Command(id: "eject", title: "Eject All Disks", keywords: "unmount usb drive", symbol: "eject"),
        Command(id: "quitall", title: "Quit All Applications", keywords: "close all apps exit", symbol: "xmark.circle"),
        Command(id: "quitothers", title: "Quit All Except Frontmost", keywords: "close other apps exit", symbol: "xmark.circle.fill"),
        Command(id: "hideothers", title: "Hide All Apps Except Frontmost", keywords: "hide others focus declutter", symbol: "eye.slash"),
        Command(id: "unhideall", title: "Unhide All Apps", keywords: "show all apps unhide", symbol: "eye"),
        Command(id: "showdesktop", title: "Show Desktop", keywords: "desktop clear windows away", symbol: "menubar.dock.rectangle"),
        Command(id: "playpause", title: "Play / Pause", keywords: "media music pause resume track song", symbol: "playpause"),
        Command(id: "nexttrack", title: "Next Track", keywords: "media music skip forward song", symbol: "forward.end"),
        Command(id: "previoustrack", title: "Previous Track", keywords: "media music back song", symbol: "backward.end"),
        Command(id: "volumeup", title: "Volume Up", keywords: "sound louder audio", symbol: "speaker.wave.3"),
        Command(id: "volumedown", title: "Volume Down", keywords: "sound quieter audio", symbol: "speaker.wave.1"),
        Command(id: "mute", title: "Toggle Mute", keywords: "sound volume silence audio unmute", symbol: "speaker.slash"),
        Command(id: "volume:0", title: "Set Volume to 0%", keywords: "sound audio silent", symbol: "speaker"),
        Command(id: "volume:25", title: "Set Volume to 25%", keywords: "sound audio quiet", symbol: "speaker.wave.1"),
        Command(id: "volume:50", title: "Set Volume to 50%", keywords: "sound audio half", symbol: "speaker.wave.2"),
        Command(id: "volume:75", title: "Set Volume to 75%", keywords: "sound audio", symbol: "speaker.wave.2"),
        Command(id: "volume:100", title: "Set Volume to 100%", keywords: "sound audio max loud", symbol: "speaker.wave.3"),
        Command(id: "micmute", title: "Toggle Microphone Mute", keywords: "mic input audio mute unmute call meeting", symbol: "mic.slash"),
        Command(id: "logout", title: "Log Out", keywords: "sign out", symbol: "rectangle.portrait.and.arrow.right"),
        Command(id: "restart", title: "Restart", keywords: "reboot", symbol: "arrow.clockwise.circle"),
        Command(id: "shutdown", title: "Shut Down", keywords: "power off", symbol: "power"),
    ]

    /// Runs `id`; returns a message for the HUD when something went wrong or needs a permission.
    static func run(_ id: String) -> String? {
        switch id {
        case "lock": return lockScreen()
        case "sleep": return shell("/usr/bin/pmset", ["sleepnow"])
        case "displaysleep": return shell("/usr/bin/pmset", ["displaysleepnow"])
        case "screensaver": NSWorkspace.shared.open(URL(fileURLWithPath: "/System/Library/CoreServices/ScreenSaverEngine.app")); return nil
        case "darkmode": return appleScript("tell application \"System Events\" to tell appearance preferences to set dark mode to not dark mode")
        case "hiddenfiles":
            let shown = UserDefaults(suiteName: "com.apple.finder")?.bool(forKey: "AppleShowAllFiles") ?? false
            _ = shell("/usr/bin/defaults", ["write", "com.apple.finder", "AppleShowAllFiles", "-bool", shown ? "false" : "true"])
            _ = shell("/usr/bin/killall", ["Finder"])
            return shown ? "Hidden files hidden" : "Hidden files shown"
        case "opentrash":
            NSWorkspace.shared.open(FileManager.default.urls(for: .trashDirectory, in: .userDomainMask).first ?? URL(fileURLWithPath: NSHomeDirectory() + "/.Trash"))
            return nil
        case "eject": return appleScript("tell application \"Finder\" to eject (every disk whose ejectable is true)")
        // loginwindow shows the standard "Are you sure…?" confirmation for these.
        case "logout": return appleScript("tell application \"loginwindow\" to «event aevtlogo»")
        case "restart": return appleScript("tell application \"loginwindow\" to «event aevtrrst»")
        case "quitall", "quitothers":
            // Regular apps only (not Finder, not us, not Settings → General's exclusions); each still asks about unsaved documents.
            let excluded = Set(Settings.shared.data.quitExcludedApps)
            let apps = otherApps(exceptFront: id == "quitothers").filter { !excluded.contains($0.bundleIdentifier ?? "") }
            apps.forEach { $0.terminate() }
            return apps.isEmpty ? "No other apps to quit" : "Quitting \(apps.count) app\(apps.count == 1 ? "" : "s")"
        case "hideothers":
            let apps = otherApps(exceptFront: true, keepFinder: false).filter { !$0.isHidden }
            apps.forEach { $0.hide() }
            return apps.isEmpty ? "Nothing else to hide" : nil
        case "unhideall":
            otherApps(exceptFront: false, keepFinder: false).filter(\.isHidden).forEach { $0.unhide() }
            return nil
        case "showdesktop":
            // Mission Control's own Show Desktop (F11); run it again to bring the windows back.
            return shell("/System/Applications/Mission Control.app/Contents/MacOS/Mission Control", ["1"])
        case "playpause": return mediaKey(16) // NX_KEYTYPE_PLAY
        case "nexttrack": return mediaKey(17) // NX_KEYTYPE_NEXT
        case "previoustrack": return mediaKey(18) // NX_KEYTYPE_PREVIOUS
        case "volumeup", "volumedown":
            guard let v = Audio.volume(input: false) else { return "This output can't change its volume" }
            let next = Audio.step(v, up: id == "volumeup")
            if Audio.muted(input: false) == true { _ = Audio.setMuted(false, input: false) } // as the volume keys do
            return Audio.setVolume(next, input: false) ? "Volume \(Audio.percent(next))%" : "This output can't change its volume"
        case "mute":
            guard let muted = Audio.muted(input: false) else { return "This output can't be muted" }
            return Audio.setMuted(!muted, input: false) ? (muted ? "Sound on" : "Muted") : "This output can't be muted"
        case let v where v.hasPrefix("volume:"):
            guard let n = Int(v.dropFirst(7)) else { return "Unknown volume" }
            let level = Float(min(max(n, 0), 100)) / 100
            if level > 0, Audio.muted(input: false) == true { _ = Audio.setMuted(false, input: false) }
            return Audio.setVolume(level, input: false) ? "Volume \(Audio.percent(level))%" : "This output can't change its volume"
        case "micmute": return Audio.toggleMicrophone()
        case "shutdown": return appleScript("tell application \"loginwindow\" to «event aevtrsdn»")
        default: return "Unknown system command"
        }
    }

    /// Symbol for a `sys:` action, including "sys:volume:N" from the inline volume answer.
    static func symbol(forAction action: String) -> String {
        if let c = all.first(where: { "sys:" + $0.id == action }) { return c.symbol }
        return action.hasPrefix("sys:volume:") ? "speaker.wave.2" : "gearshape.2"
    }

    /// "volume 40", "vol 40%", "set volume to 40" → a "Set Volume to 40%" result.
    static func volumeHit(for query: String) -> Hit? {
        guard let n = volumeLevel(query) else { return nil }
        return Hit(kind: .system, title: "Set Volume to \(n)%", subtitle: "System", action: "sys:volume:\(n)")
    }

    static func volumeLevel(_ query: String) -> Int? {
        let q = query.lowercased().trimmingCharacters(in: .whitespaces)
        guard let prefix = ["set volume to ", "set volume ", "volume to ", "volume ", "vol "].first(where: { q.hasPrefix($0) }) else { return nil }
        var rest = q.dropFirst(prefix.count).trimmingCharacters(in: .whitespaces)
        if rest.hasSuffix("%") { rest = String(rest.dropLast()).trimmingCharacters(in: .whitespaces) }
        guard let n = Int(rest), (0...100).contains(n) else { return nil }
        return n
    }

    /// The regular apps other than BetterPalette (and Finder unless asked), optionally without the front one.
    private static func otherApps(exceptFront: Bool, keepFinder: Bool = true) -> [NSRunningApplication] {
        let me = ProcessInfo.processInfo.processIdentifier
        let front = NSWorkspace.shared.frontmostApplication?.processIdentifier
        return NSWorkspace.shared.runningApplications.filter {
            $0.activationPolicy == .regular && $0.processIdentifier != me && !(keepFinder && $0.bundleIdentifier == "com.apple.finder")
                && !(exceptFront && $0.processIdentifier == front)
        }
    }

    /// A media key press and release, as the keyboard sends them (NX_SUBTYPE_AUX_CONTROL_BUTTONS = 8).
    private static func mediaKey(_ key: Int) -> String? {
        guard CGPreflightPostEventAccess() else { return "Allow BetterPalette in Privacy & Security → Accessibility" }
        for down in [true, false] {
            let state = down ? 0xA : 0xB
            NSEvent.otherEvent(with: .systemDefined, location: .zero, modifierFlags: NSEvent.ModifierFlags(rawValue: UInt(state << 8)),
                               timestamp: 0, windowNumber: 0, context: nil, subtype: 8, data1: (key << 16) | (state << 8), data2: -1)?
                .cgEvent?.post(tap: .cghidEventTap)
        }
        return nil
    }

    /// The default output and input devices through CoreAudio (no AppleScript, no prompt).
    enum Audio {
        /// macOS's volume keys move in sixteenths.
        static func step(_ volume: Float, up: Bool) -> Float {
            let steps = (volume * 16).rounded() + (up ? 1 : -1)
            return min(max(steps, 0), 16) / 16
        }

        static func percent(_ volume: Float) -> Int { Int((volume * 100).rounded()) }

        static func device(input: Bool) -> AudioDeviceID? {
            var id = AudioDeviceID(0), size = UInt32(MemoryLayout<AudioDeviceID>.size)
            var address = AudioObjectPropertyAddress(mSelector: input ? kAudioHardwarePropertyDefaultInputDevice : kAudioHardwarePropertyDefaultOutputDevice,
                                                     mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
            guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size, &id) == noErr, id != 0 else { return nil }
            return id
        }

        private static func address(_ selector: AudioObjectPropertySelector, input: Bool) -> AudioObjectPropertyAddress {
            AudioObjectPropertyAddress(mSelector: selector, mScope: input ? kAudioDevicePropertyScopeInput : kAudioDevicePropertyScopeOutput, mElement: kAudioObjectPropertyElementMain)
        }

        private static func get<T: BitwiseCopyable>(_ selector: AudioObjectPropertySelector, input: Bool, _ initial: T) -> T? {
            guard let id = device(input: input) else { return nil }
            var a = address(selector, input: input), value = initial, size = UInt32(MemoryLayout<T>.size)
            guard AudioObjectHasProperty(id, &a), AudioObjectGetPropertyData(id, &a, 0, nil, &size, &value) == noErr else { return nil }
            return value
        }

        private static func set<T: BitwiseCopyable>(_ selector: AudioObjectPropertySelector, input: Bool, _ value: T) -> Bool {
            guard let id = device(input: input) else { return false }
            var a = address(selector, input: input), v = value, settable = DarwinBoolean(false)
            guard AudioObjectHasProperty(id, &a), AudioObjectIsPropertySettable(id, &a, &settable) == noErr, settable.boolValue else { return false }
            return AudioObjectSetPropertyData(id, &a, 0, nil, UInt32(MemoryLayout<T>.size), &v) == noErr
        }

        /// 0…1: the device's main volume (all channels together, like the menu-bar slider).
        static func volume(input: Bool) -> Float? { get(kAudioHardwareServiceDeviceProperty_VirtualMainVolume, input: input, Float32(0)) }
        static func setVolume(_ v: Float, input: Bool) -> Bool { set(kAudioHardwareServiceDeviceProperty_VirtualMainVolume, input: input, Float32(min(max(v, 0), 1))) }
        static func muted(input: Bool) -> Bool? { get(kAudioDevicePropertyMute, input: input, UInt32(0)).map { $0 != 0 } }
        static func setMuted(_ on: Bool, input: Bool) -> Bool { set(kAudioDevicePropertyMute, input: input, UInt32(on ? 1 : 0)) }

        /// The input device's mute switch; a device without one has its input volume set to 0 and back.
        static func toggleMicrophone() -> String? {
            if let muted = muted(input: true), setMuted(!muted, input: true) { return muted ? "Microphone on" : "Microphone muted" }
            let key = "micVolumeBeforeMute"
            guard let v = volume(input: true) else { return "This microphone can't be muted" }
            if v > 0 {
                UserDefaults.standard.set(v, forKey: key)
                return setVolume(0, input: true) ? "Microphone muted" : "This microphone can't be muted"
            }
            let before = UserDefaults.standard.object(forKey: key) as? Float ?? 0.75
            return setVolume(before, input: true) ? "Microphone on" : "This microphone can't be unmuted"
        }
    }

    private static func lockScreen() -> String? {
        // The same private call the menu-bar "Lock Screen" uses; fall back to sleeping the displays.
        typealias Lock = @convention(c) () -> Void
        if let handle = dlopen("/System/Library/PrivateFrameworks/login.framework/Versions/Current/login", RTLD_LAZY),
           let sym = dlsym(handle, "SACLockScreenImmediate") {
            unsafeBitCast(sym, to: Lock.self)()
            return nil
        }
        return shell("/usr/bin/pmset", ["displaysleepnow"])
    }

    private static func shell(_ path: String, _ args: [String]) -> String? {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        do { try p.run() } catch { return "Couldn't run \((path as NSString).lastPathComponent)" }
        return nil
    }

    static func appleScript(_ source: String) -> String? {
        var error: NSDictionary?
        NSAppleScript(source: source)?.executeAndReturnError(&error)
        guard let error else { return nil }
        let code = error[NSAppleScript.errorNumber] as? Int ?? 0
        if code == -1743 { return "Allow BetterPalette under Privacy & Security → Automation" }
        if code == -128 { return nil } // user cancelled a confirmation
        return (error[NSAppleScript.errorMessage] as? String) ?? "AppleScript error \(code)"
    }
}
