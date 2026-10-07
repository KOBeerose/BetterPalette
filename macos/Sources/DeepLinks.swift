// betterpalette:// deep links, so scripts, Shortcuts, AutoHotkey/BetterModifiers and browsers can
// drive the palette:
//   betterpalette://open                     show the palette
//   betterpalette://search?q=100%20usd       show it with a query
//   betterpalette://mode/clipboard           open a mode (clipboard, emoji, logos, files, snippets, ai, menu, running)
//   betterpalette://run?action=sys:lock      run any command by its action id (Settings → Commands lists them)
//   betterpalette://settings[/page]          open Settings (general, commands, extensions, …)
//   betterpalette://store[?q=svgl]           Settings → Extensions with the Store open
//   betterpalette://oauth/mcp?code=…&state=… a remote MCP server's sign-in coming back (MCPOAuth.swift)
// Other subsystems (extension OAuth redirects) register a handler in `handlers`.

import AppKit

enum DeepLinks {
    /// Extra handlers tried first (e.g. extension OAuth: betterpalette://oauth…). Return true if handled.
    static var handlers: [(URL) -> Bool] = []

    static func install(palette: Palette, settings: SettingsWindowController) {
        // Remote MCP sign-ins (betterpalette://oauth/mcp) come before the extensions' own OAuth redirects.
        handlers.insert({ MCPOAuth.handle($0) }, at: 0)
        target = Target(palette: palette, settings: settings)
        NSAppleEventManager.shared().setEventHandler(target!, andSelector: #selector(Target.handle(_:reply:)),
                                                     forEventClass: AEEventClass(kInternetEventClass), andEventID: AEEventID(kAEGetURL))
    }

    private static var target: Target?

    private final class Target: NSObject {
        let palette: Palette
        let settings: SettingsWindowController
        init(palette: Palette, settings: SettingsWindowController) { self.palette = palette; self.settings = settings }

        @objc func handle(_ event: NSAppleEventDescriptor, reply: NSAppleEventDescriptor) {
            guard let string = event.paramDescriptor(forKeyword: keyDirectObject)?.stringValue, let url = URL(string: string) else { return }
            DeepLinks.open(url, palette: palette, settings: settings)
        }
    }

    static func open(_ url: URL, palette: Palette, settings: SettingsWindowController) {
        guard url.scheme == "betterpalette" else { return }
        for handler in handlers where handler(url) { return }
        let parts = URLComponents(url: url, resolvingAgainstBaseURL: false)
        let query = { (name: String) in parts?.queryItems?.first { $0.name == name }?.value }
        let path = url.pathComponents.filter { $0 != "/" }
        switch url.host ?? "" {
        case "open": palette.show(mode: .root)
        case "search": palette.show(mode: .root, query: query("q") ?? "")
        case "mode":
            if let id = path.first, let mode = Mode.allCases.first(where: { $0.id == id }) { palette.show(mode: mode) }
        case "run":
            if let action = query("action") { palette.runFromHotkey(action) }
        case "settings":
            if path.first == "extensions", path.count > 1 { settings.showExtension(path[1]) }
            else { settings.show(page: path.first.flatMap { SettingsPage(rawValue: $0) } ?? .general) }
        case "store":
            settings.showStore(query: query("q") ?? "")
        default:
            HUD.show("Unknown link: \(url.absoluteString)")
        }
    }
}
