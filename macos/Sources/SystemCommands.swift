// System commands (Raycast's "System" set). Destructive ones go through loginwindow, which shows
// its own confirmation. Finder/System Events ones ask for Automation permission the first time.

import AppKit

enum SystemCommands {
    struct Command { let id: String; let title: String; let keywords: String; let symbol: String }

    static let all: [Command] = [
        Command(id: "lock", title: "Lock Screen", keywords: "lock away", symbol: "lock"),
        Command(id: "sleep", title: "Sleep", keywords: "suspend", symbol: "moon.zzz"),
        Command(id: "displaysleep", title: "Sleep Displays", keywords: "screen off monitor", symbol: "display"),
        Command(id: "screensaver", title: "Start Screen Saver", keywords: "screensaver", symbol: "sparkles.tv"),
        Command(id: "darkmode", title: "Toggle Dark Mode", keywords: "appearance light theme", symbol: "circle.lefthalf.filled"),
        Command(id: "hiddenfiles", title: "Toggle Hidden Files in Finder", keywords: "dotfiles show hide", symbol: "eye"),
        Command(id: "emptytrash", title: "Empty Trash", keywords: "bin delete", symbol: "trash"),
        Command(id: "eject", title: "Eject All Disks", keywords: "unmount usb drive", symbol: "eject"),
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
        case "emptytrash": return appleScript("tell application \"Finder\" to empty trash")
        case "eject": return appleScript("tell application \"Finder\" to eject (every disk whose ejectable is true)")
        // loginwindow shows the standard "Are you sure…?" confirmation for these.
        case "logout": return appleScript("tell application \"loginwindow\" to «event aevtlogo»")
        case "restart": return appleScript("tell application \"loginwindow\" to «event aevtrrst»")
        case "shutdown": return appleScript("tell application \"loginwindow\" to «event aevtrsdn»")
        default: return "Unknown system command"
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

    private static func appleScript(_ source: String) -> String? {
        var error: NSDictionary?
        NSAppleScript(source: source)?.executeAndReturnError(&error)
        guard let error else { return nil }
        let code = error[NSAppleScript.errorNumber] as? Int ?? 0
        if code == -1743 { return "Allow BetterPalette under Privacy & Security → Automation" }
        if code == -128 { return nil } // user cancelled a confirmation
        return (error[NSAppleScript.errorMessage] as? String) ?? "AppleScript error \(code)"
    }
}
