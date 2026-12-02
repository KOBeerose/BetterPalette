// User settings: one JSON file in Application Support, loaded at launch and saved on change.

import AppKit
import Carbon.HIToolbox
import Combine
import ServiceManagement

struct Shortcut: Codable, Equatable, Hashable {
    var keyCode: UInt32
    var modifiers: UInt32 // Carbon modifier mask

    static let controlOptionSpace = Shortcut(keyCode: UInt32(kVK_Space), modifiers: UInt32(controlKey | optionKey))
    static let commandSpace = Shortcut(keyCode: UInt32(kVK_Space), modifiers: UInt32(cmdKey))
    static let optionSpace = Shortcut(keyCode: UInt32(kVK_Space), modifiers: UInt32(optionKey))
    static let controlSpace = Shortcut(keyCode: UInt32(kVK_Space), modifiers: UInt32(controlKey))
    static let commandShiftSpace = Shortcut(keyCode: UInt32(kVK_Space), modifiers: UInt32(cmdKey | shiftKey))
    static let controlOptionV = Shortcut(keyCode: UInt32(kVK_ANSI_V), modifiers: UInt32(controlKey | optionKey))
    static let controlOptionCommandV = Shortcut(keyCode: UInt32(kVK_ANSI_V), modifiers: UInt32(controlKey | optionKey | cmdKey))

    var label: String {
        var s = ""
        if modifiers & UInt32(controlKey) != 0 { s += "⌃" }
        if modifiers & UInt32(optionKey) != 0 { s += "⌥" }
        if modifiers & UInt32(shiftKey) != 0 { s += "⇧" }
        if modifiers & UInt32(cmdKey) != 0 { s += "⌘" }
        return s + KeyNames.name(keyCode)
    }
}

struct WindowLayout: Codable, Hashable, Identifiable {
    var id = UUID()
    var name: String
    var x = 0.0, y = 0.0, width = 0.5, height = 1.0 // 0…1 of the visible frame, y from the top
}

struct Quicklink: Codable, Hashable, Identifiable {
    var id = UUID()
    var name: String
    /// A web URL, an app deep link (notion://…, slack://…) or a file/folder path (~/Projects).
    /// "{argument}" is replaced by the typed text; any other placeholder works too ({date format=…},
    /// {clipboard}, {selection}…, see Placeholders.swift). Values are percent-encoded unless `| raw`.
    var url: String
    var keyword: String
    /// App to open it with (path); nil = the default app.
    var openWith: String? = nil
    var tags: [String] = []
    /// "" = automatic (the site's own favicon, the file's or the "Open with" app's icon); else an emoji
    /// ("🚀") or the path of an image file. Windows' Quicklink.icon: same key, same values.
    var icon = ""

    init(id: UUID = UUID(), name: String, url: String, keyword: String, openWith: String? = nil, tags: [String] = [], icon: String = "") {
        self.id = id; self.name = name; self.url = url; self.keyword = keyword; self.openWith = openWith; self.tags = tags; self.icon = icon
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decodeIfPresent(UUID.self, forKey: .id) ?? UUID()
        name = try c.decode(String.self, forKey: .name)
        url = try c.decode(String.self, forKey: .url)
        keyword = try c.decodeIfPresent(String.self, forKey: .keyword) ?? ""
        openWith = try c.decodeIfPresent(String.self, forKey: .openWith)
        tags = try c.decodeIfPresent([String].self, forKey: .tags) ?? []
        icon = (try? c.decodeIfPresent(String.self, forKey: .icon)) ?? ""
    }

    var takesArgument: Bool { url.contains("{argument") }
    var isFile: Bool { url.hasPrefix("/") || url.hasPrefix("~") || url.hasPrefix("file://") }
    /// The {argument}s the link asks for, in order: several, each with its default and options.
    var arguments: [Placeholders.Argument] { takesArgument ? Placeholders.arguments(in: url) : [] }

    static let iconImageExtensions: Set<String> = ["png", "ico", "jpg", "jpeg", "bmp", "gif", "icns", "tiff", "heic"]

    /// The icon when it's an emoji (not a path, not a word), read as Windows reads it.
    var iconEmoji: String? {
        let s = icon.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !s.isEmpty, s.utf16.count <= 16, !s.contains("/"), !s.contains("\\"), !s.contains("."), let first = s.unicodeScalars.first else { return nil }
        let category = first.properties.generalCategory
        let symbol = first.value >= 0x1F000 || (first.value >= 0x2190 && (category == .otherSymbol || category == .mathSymbol))
        // Keycaps (1️⃣) and © ® start with an ASCII or Latin-1 character followed by the emoji variation selector.
        return symbol || s.unicodeScalars.contains("\u{FE0F}") ? s : nil
    }

    /// The icon when it's a local image file ("~" expands); never a URL (no network for an icon). A
    /// Windows path from a shared settings file isn't absolute here, so the automatic icon shows.
    var iconFile: String? {
        let s = icon.trimmingCharacters(in: .whitespacesAndNewlines).trimmingCharacters(in: CharacterSet(charactersIn: "\""))
        guard !s.isEmpty, iconEmoji == nil, !s.contains("://"), Self.iconImageExtensions.contains((s as NSString).pathExtension.lowercased()) else { return nil }
        let path = (s as NSString).expandingTildeInPath
        return path.hasPrefix("/") ? path : nil
    }

    /// The URL to open, with the argument and placeholders filled in (percent-encoded for web links).
    /// The default context reads nothing (icons, Copy URL); open() passes the live one.
    /// `arguments`: values asked for, by Argument.key; `argument` (typed after the keyword) fills the rest.
    func target(argument: String = "", arguments: [String: String] = [:], context: Placeholders.Context = Placeholders.Context()) -> URL? {
        var ctx = context
        ctx.fallbackArgument = argument
        ctx.arguments.merge(arguments) { _, asked in asked }
        if isFile {
            let path = url.hasPrefix("file://") ? (URL(string: url)?.path ?? url) : (url as NSString).expandingTildeInPath
            return URL(fileURLWithPath: Placeholders.expand(path, ctx).text)
        }
        ctx.encode = { $0.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? $0 }
        return URL(string: Placeholders.expand(url, ctx).text)
    }

    func open(argument: String = "", arguments: [String: String] = [:]) {
        let go = { (selection: String) in
            guard let target = target(argument: argument, arguments: arguments, context: .live(selection: selection)) else { return }
            if let app = openWith, FileManager.default.fileExists(atPath: app) {
                NSWorkspace.shared.open([target], withApplicationAt: URL(fileURLWithPath: app), configuration: NSWorkspace.OpenConfiguration())
            } else {
                NSWorkspace.shared.open(target)
            }
        }
        if Placeholders.uses("selection", in: url) { Selection.text { go($0 ?? "") } } else { go("") }
    }
}

enum SearchEngine: String, Codable, CaseIterable, Identifiable {
    case duckduckgo, google, rebang
    var id: String { rawValue }
    var label: String {
        switch self {
        case .duckduckgo: "DuckDuckGo"
        case .google: "Google"
        case .rebang: "ReBang (bang.kobeerose.workers.dev)"
        }
    }
    func url(for query: String) -> String {
        let q = query.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? query
        switch self {
        case .duckduckgo: return "https://duckduckgo.com/?q=\(q)"
        case .google: return "https://www.google.com/search?q=\(q)"
        case .rebang: return "https://bang.kobeerose.workers.dev/?q=\(q)"
        }
    }
}

/// clipboardPrimaryAction, in Windows' values.
enum ClipboardPrimaryAction: String, Codable, CaseIterable, Identifiable {
    case paste, copy
    var id: String { rawValue }
}

/// clipboardOcr, in Windows' values.
enum ClipboardOCR: String, Codable, CaseIterable, Identifiable {
    case idle, off
    var id: String { rawValue }
}

struct SettingsData: Codable, Equatable {
    var hotkey = Shortcut.controlOptionSpace
    var clipboardHotkey: Shortcut? = Shortcut.controlOptionV
    var showMenuBarIcon = true
    var defaultCurrency = "CAD"
    var searchEngine = SearchEngine.duckduckgo
    var bangs = true
    var systemSettings = true
    /// CPU and memory pills on running apps' rows (sampled only while the palette is open).
    var appStats = true
    /// Close the palette when you click outside it (Spotlight/Raycast behaviour). Off: it stays until Esc.
    var hideOnBlur = true
    /// Palette size: 1.0 Compact (Raycast's metrics), 1.15 Comfortable, 1.3 Large.
    var paletteScale = 1.15
    /// Date and time in the search bar's corner on the empty search.
    var showClock = true
    /// Reopening shows what you last typed (selected, so typing replaces it); reset after this many seconds (0 = never).
    var keepQuery = true
    var keepQueryFor: Double = 0
    /// Esc closes the palette at once (keeping what you typed) instead of clearing it first.
    var escapeCloses = false
    /// Apps hidden from search (paths).
    var hiddenApps: [String] = []
    /// Double-tap this modifier to open the palette ("" = off).
    var doubleTap = ""
    /// Auto Quit: bundle id → minutes of not being used.
    var autoQuit: [String: Double] = [:]
    /// Commands switched off in Settings → Raycast Extensions (hidden from search).
    var disabledCommands: [String] = []
    /// Your own window layouts (fractions of the screen's visible area), shown as window commands.
    var customLayouts: [WindowLayout] = []
    /// Items pinned to the top of an extension command's list ("ext:name/cmd" → item ids or titles).
    var extensionPins: [String: [String]] = [:]
    /// Display presets: name → (display uuid → mode id).
    var displayPresets: [String: [String: Int32]] = [:]
    /// Menu items pinned per app (bundle id → menu paths): first in menu search, and on the empty search while that app is in front.
    var menuPins: [String: [String]] = [:]
    /// Open on the screen of the frontmost window instead of the screen under the mouse.
    var showOnActiveScreen = false
    /// Emoji (EmojiExtras.swift), in the shapes of the Windows build's windowsEmoji* keys: the default skin
    /// tone ("" none, "light" … "dark"), one emoji's own tone (the emoji without a tone → a tone, or "none"),
    /// emoji pinned to the top of the grid in order, and your own search words ("🚀" → "ship launch").
    var emojiSkinTone = ""
    var emojiSkinTones: [String: String] = [:]
    var emojiPins: [String] = []
    var emojiKeywords: [String: String] = [:]
    /// More folders for Search Screenshots and Paste Latest Screenshot, after macOS's screenshot location.
    var screenshotFolders: [String] = []
    /// MCP servers whose tools Ask AI can call (Anthropic, OpenAI-compatible, Ollama). Env values are in secrets.json.
    var mcpServers: [MCPServerConfig] = []
    /// Ask before each tool call, except tools you chose "always allow" for.
    var mcpConfirm = true
    var mcpAlwaysAllow: [String] = []
    /// Folders scanned for SKILL.md files, and skills you switched off.
    var skillFolders: [String] = Skills.defaultFolders
    var disabledSkills: [String] = []
    var agents: [AIAgent] = []
    /// "About you" for the AI, and whether it may remember facts you tell it.
    var aiProfile = ""
    var aiMemory = false
    /// While one of these apps is in front, hotkeys and snippet expansion step aside so the keys reach it (VMs, remote desktops).
    var inhibitApps: [String] = SettingsData.defaultInhibitApps
    static let defaultInhibitApps = [
        "com.parallels.desktop.console", "com.vmware.fusion", "com.utmapp.UTM", "org.virtualbox.app.VirtualBoxVM",
        "com.microsoft.rdc.macos", "com.citrix.receiver.icaviewer.mac", "com.vmware.horizon", "com.omnissa.horizon.client.mac",
        "com.amazon.workspaces", "com.apple.ScreenSharing", "com.edovia.screens.mac", "com.p5sys.jump.mac.viewer",
        "com.teamviewer.TeamViewer", "com.realvnc.vncviewer", "com.philandro.anydesk",
    ]
    var windowCommands = false
    /// Points between tiled windows and around the screen's edge (window commands).
    var windowGap: Double = 0
    var systemCommands = true
    /// Bundle IDs that Quit All Applications and Quit All Except Frontmost leave running.
    var quitExcludedApps: [String] = []
    var clipboardHistory = true
    var snippetExpansion = false
    var snippetOptions = SnippetOptions()
    var sandboxExtensions = true
    var logLatency = false
    /// Settings → Commands: action → alias (typing it ranks the command first) and action → global hotkey.
    var aliases: [String: String] = [:]
    /// A search pinned to a result: typing exactly this (lowercased) puts that action first.
    var queryPins: [String: String] = [:]
    var commandHotkeys: [String: Shortcut] = [:]
    /// Hotkeys Carbon can't register (ModifierHotkeys.swift): id → "Cmd Cmd", "RightCmd", "RightOption+Space".
    /// Ids are commands' actions, "hotkey:main" (the palette) and "hotkey:clipboard"; an entry here replaces the
    /// plain hotkey with the same id (`hotkey`, `clipboardHotkey`, `commandHotkeys`).
    var modifierHotkeys: [String: String] = [:]
    var onboardingDone = false
    /// Where the user dragged the palette: its top-centre as fractions of the screen's visible frame.
    var palettePosition: [Double]? = nil
    /// Pinned to the empty search, in order (actions, as in Settings → Commands).
    var favorites: [RecentItem] = []
    /// Folder with Raycast-format script commands; empty = Application Support/BetterPalette/scripts.
    var scriptsDirectory = ""
    /// More script-command folders, on top of `scriptsDirectory` (the same key as Windows).
    var scriptsDirectories: [String] = []
    /// My Schedule, Up Next and availability leave these calendars out (EKCalendar identifiers).
    var hiddenCalendars: [String] = []
    /// Where Create Event puts new events (an EKCalendar identifier; empty = Calendar's default) and how long they are.
    var newEventCalendar = ""
    var newEventMinutes: Double = 60
    /// Copy Availability: the working day (hours, 9 = 9:00, 17.5 = 17:30) and the shortest free slot worth listing.
    var availabilityStart: Double = 9
    var availabilityEnd: Double = 17
    var availabilityMinimum: Double = 30
    /// AI commands on selected text; the prompt gets the selection appended.
    var aiCommands: [AICommand] = AICommand.defaults
    var aiProvider = AIProvider.none
    var aiBaseURL = ""
    var aiModel = ""
    /// More models of the provider above, for the model picker (⌘M in a chat), beside its default.
    var aiModels: [String] = []
    /// Other providers whose models the picker, AI commands and agents can use ("model@Name"; AI+Models.swift).
    var aiProviders: [AIProviderConfig] = []
    /// Keep Ask AI conversations in ai-chats/ (ChatStore.swift), for the AI Chats list.
    var aiChatHistory = true
    /// The Translator's target languages, the current one first (codes: "fr"). Empty: your language, then a few common ones.
    var translatorLanguages: [String] = []
    var clipboardRetentionDays = 30
    /// Unpinned items are never deleted for their age (the 1,000-item cap and a managed ClipboardMaxDays still
    /// apply). Its own key, not clipboardRetentionDays = 0: older builds read 0 days as "delete everything now".
    var clipboardKeepForever = false
    /// What ↵ does on a clipboard item: paste it into the app in front, or copy it (⌘↵ does the other).
    var clipboardPrimaryAction = ClipboardPrimaryAction.paste
    /// Text in copied images: read in the background once copying pauses, or never (Copy OCR Text still reads one).
    var clipboardOcr = ClipboardOCR.idle
    var clipboardIgnoredApps = ["com.1password.1password", "com.agilebits.onepassword7", "com.apple.keychainaccess", "com.bitwarden.desktop"]
    var quicklinks = [
        Quicklink(name: "Search DuckDuckGo", url: "https://duckduckgo.com/?q={argument}", keyword: "ddg"),
        Quicklink(name: "Search Google", url: "https://google.com/search?q={argument}", keyword: "google"),
    ]
    /// Typing one of these and a space (or ⇥) jumps into that mode: "cb cats" searches the clipboard.
    var keywords: [String: [String]] = ["clipboard": ["cb", "clip"], "emoji": ["e", "emoji"], "logos": ["logo", "brand", "icons"], "ext:svgl/index": ["svg", "svgl"], "files": ["f", "find"], "snippets": ["sn", "snip"], "ai": ["ai", "ask"], "menu": ["m", "menu"], "running": ["ra", "running", "quit"], "calendar": ["cal", "schedule"], "windows": ["win"]]
    /// Domains whose favicons must never be fetched (same format as the Wox fork's private-domains.txt).
    var privateDomains = ["acme", "!acme.example.com"]
    /// Up to five files under "Files" in root search (Spotlight, a moment after typing stops; typing never waits for it).
    /// The same shapes as Windows' windowsRootFileSearch, windowsRecentFiles, windowsFileSearchScopes, windowsFileSearchHidden.
    var rootFileSearch = true
    /// "Recent Files" on the empty search: the files opened last (Spotlight's last-used dates).
    var recentFiles = true
    /// Folders file search looks in (root search and Search Files), "~" allowed; empty = the home folder.
    var fileSearchScopes: [String] = []
    /// Hidden files, dot folders and ~/Library in file search and path browsing (build output, node_modules and .git stay out).
    var fileSearchHidden = false
    /// The rows under "Use “q” with…", in order: "files", "ai", "web", "quicklink:UUID"; nil = files, ai, web.
    /// The shape of Windows' windowsFallbackCommands.
    var fallbackCommands: [String]? = nil
    static let defaultFallbacks = ["files", "ai", "web"]
    var fallbacks: [String] { fallbackCommands ?? Self.defaultFallbacks }

    /// fileSearchScopes expanded (~), absolute ones only, without duplicates; the home folder when none is left.
    var fileScopes: [URL] {
        var seen = Set<String>()
        let list = fileSearchScopes.map { ($0.trimmingCharacters(in: .whitespaces) as NSString).expandingTildeInPath }
            .filter { $0.hasPrefix("/") }
            .map { URL(fileURLWithPath: $0, isDirectory: true).standardizedFileURL }
            .filter { seen.insert($0.path.lowercased()).inserted }
        return list.isEmpty ? [URL(fileURLWithPath: NSHomeDirectory(), isDirectory: true)] : list
    }

    init() {}

    // Tolerate missing keys so older files keep loading after new settings are added.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = SettingsData()
        hotkey = try c.decodeIfPresent(Shortcut.self, forKey: .hotkey) ?? d.hotkey
        clipboardHotkey = try c.decodeIfPresent(Shortcut.self, forKey: .clipboardHotkey) ?? d.clipboardHotkey
        showMenuBarIcon = try c.decodeIfPresent(Bool.self, forKey: .showMenuBarIcon) ?? d.showMenuBarIcon
        defaultCurrency = try c.decodeIfPresent(String.self, forKey: .defaultCurrency) ?? d.defaultCurrency
        searchEngine = try c.decodeIfPresent(SearchEngine.self, forKey: .searchEngine) ?? d.searchEngine
        bangs = try c.decodeIfPresent(Bool.self, forKey: .bangs) ?? d.bangs
        systemSettings = try c.decodeIfPresent(Bool.self, forKey: .systemSettings) ?? d.systemSettings
        appStats = try c.decodeIfPresent(Bool.self, forKey: .appStats) ?? d.appStats
        queryPins = try c.decodeIfPresent([String: String].self, forKey: .queryPins) ?? d.queryPins
        hideOnBlur = try c.decodeIfPresent(Bool.self, forKey: .hideOnBlur) ?? d.hideOnBlur
        paletteScale = try c.decodeIfPresent(Double.self, forKey: .paletteScale) ?? d.paletteScale
        showClock = try c.decodeIfPresent(Bool.self, forKey: .showClock) ?? d.showClock
        keepQuery = try c.decodeIfPresent(Bool.self, forKey: .keepQuery) ?? d.keepQuery
        keepQueryFor = try c.decodeIfPresent(Double.self, forKey: .keepQueryFor) ?? d.keepQueryFor
        escapeCloses = try c.decodeIfPresent(Bool.self, forKey: .escapeCloses) ?? d.escapeCloses
        hiddenApps = try c.decodeIfPresent([String].self, forKey: .hiddenApps) ?? d.hiddenApps
        doubleTap = try c.decodeIfPresent(String.self, forKey: .doubleTap) ?? d.doubleTap
        autoQuit = try c.decodeIfPresent([String: Double].self, forKey: .autoQuit) ?? d.autoQuit
        disabledCommands = try c.decodeIfPresent([String].self, forKey: .disabledCommands) ?? d.disabledCommands
        customLayouts = try c.decodeIfPresent([WindowLayout].self, forKey: .customLayouts) ?? d.customLayouts
        extensionPins = try c.decodeIfPresent([String: [String]].self, forKey: .extensionPins) ?? d.extensionPins
        displayPresets = try c.decodeIfPresent([String: [String: Int32]].self, forKey: .displayPresets) ?? d.displayPresets
        menuPins = try c.decodeIfPresent([String: [String]].self, forKey: .menuPins) ?? d.menuPins
        showOnActiveScreen = try c.decodeIfPresent(Bool.self, forKey: .showOnActiveScreen) ?? d.showOnActiveScreen
        emojiSkinTone = try c.decodeIfPresent(String.self, forKey: .emojiSkinTone) ?? d.emojiSkinTone
        emojiSkinTones = try c.decodeIfPresent([String: String].self, forKey: .emojiSkinTones) ?? d.emojiSkinTones
        emojiPins = try c.decodeIfPresent([String].self, forKey: .emojiPins) ?? d.emojiPins
        emojiKeywords = try c.decodeIfPresent([String: String].self, forKey: .emojiKeywords) ?? d.emojiKeywords
        screenshotFolders = try c.decodeIfPresent([String].self, forKey: .screenshotFolders) ?? d.screenshotFolders
        mcpServers = try c.decodeIfPresent([MCPServerConfig].self, forKey: .mcpServers) ?? d.mcpServers
        mcpConfirm = try c.decodeIfPresent(Bool.self, forKey: .mcpConfirm) ?? d.mcpConfirm
        mcpAlwaysAllow = try c.decodeIfPresent([String].self, forKey: .mcpAlwaysAllow) ?? d.mcpAlwaysAllow
        skillFolders = try c.decodeIfPresent([String].self, forKey: .skillFolders) ?? d.skillFolders
        disabledSkills = try c.decodeIfPresent([String].self, forKey: .disabledSkills) ?? d.disabledSkills
        agents = try c.decodeIfPresent([AIAgent].self, forKey: .agents) ?? d.agents
        aiProfile = try c.decodeIfPresent(String.self, forKey: .aiProfile) ?? d.aiProfile
        aiMemory = try c.decodeIfPresent(Bool.self, forKey: .aiMemory) ?? d.aiMemory
        inhibitApps = try c.decodeIfPresent([String].self, forKey: .inhibitApps) ?? d.inhibitApps
        windowCommands = try c.decodeIfPresent(Bool.self, forKey: .windowCommands) ?? d.windowCommands
        systemCommands = try c.decodeIfPresent(Bool.self, forKey: .systemCommands) ?? d.systemCommands
        windowGap = try c.decodeIfPresent(Double.self, forKey: .windowGap) ?? d.windowGap
        quitExcludedApps = try c.decodeIfPresent([String].self, forKey: .quitExcludedApps) ?? d.quitExcludedApps
        clipboardHistory = try c.decodeIfPresent(Bool.self, forKey: .clipboardHistory) ?? d.clipboardHistory
        snippetExpansion = try c.decodeIfPresent(Bool.self, forKey: .snippetExpansion) ?? d.snippetExpansion
        snippetOptions = try c.decodeIfPresent(SnippetOptions.self, forKey: .snippetOptions) ?? d.snippetOptions
        sandboxExtensions = try c.decodeIfPresent(Bool.self, forKey: .sandboxExtensions) ?? d.sandboxExtensions
        logLatency = try c.decodeIfPresent(Bool.self, forKey: .logLatency) ?? d.logLatency
        aliases = try c.decodeIfPresent([String: String].self, forKey: .aliases) ?? d.aliases
        commandHotkeys = try c.decodeIfPresent([String: Shortcut].self, forKey: .commandHotkeys) ?? d.commandHotkeys
        modifierHotkeys = try c.decodeIfPresent([String: String].self, forKey: .modifierHotkeys) ?? d.modifierHotkeys
        onboardingDone = try c.decodeIfPresent(Bool.self, forKey: .onboardingDone) ?? d.onboardingDone
        palettePosition = try c.decodeIfPresent([Double].self, forKey: .palettePosition) ?? d.palettePosition
        favorites = try c.decodeIfPresent([RecentItem].self, forKey: .favorites) ?? d.favorites
        scriptsDirectory = try c.decodeIfPresent(String.self, forKey: .scriptsDirectory) ?? d.scriptsDirectory
        scriptsDirectories = try c.decodeIfPresent([String].self, forKey: .scriptsDirectories) ?? d.scriptsDirectories
        hiddenCalendars = try c.decodeIfPresent([String].self, forKey: .hiddenCalendars) ?? d.hiddenCalendars
        newEventCalendar = try c.decodeIfPresent(String.self, forKey: .newEventCalendar) ?? d.newEventCalendar
        newEventMinutes = try c.decodeIfPresent(Double.self, forKey: .newEventMinutes) ?? d.newEventMinutes
        availabilityStart = try c.decodeIfPresent(Double.self, forKey: .availabilityStart) ?? d.availabilityStart
        availabilityEnd = try c.decodeIfPresent(Double.self, forKey: .availabilityEnd) ?? d.availabilityEnd
        availabilityMinimum = try c.decodeIfPresent(Double.self, forKey: .availabilityMinimum) ?? d.availabilityMinimum
        aiCommands = try c.decodeIfPresent([AICommand].self, forKey: .aiCommands) ?? d.aiCommands
        aiProvider = try c.decodeIfPresent(AIProvider.self, forKey: .aiProvider) ?? d.aiProvider
        aiBaseURL = try c.decodeIfPresent(String.self, forKey: .aiBaseURL) ?? d.aiBaseURL
        aiModel = try c.decodeIfPresent(String.self, forKey: .aiModel) ?? d.aiModel
        aiModels = try c.decodeIfPresent([String].self, forKey: .aiModels) ?? d.aiModels
        aiProviders = try c.decodeIfPresent([AIProviderConfig].self, forKey: .aiProviders) ?? d.aiProviders
        aiChatHistory = try c.decodeIfPresent(Bool.self, forKey: .aiChatHistory) ?? d.aiChatHistory
        translatorLanguages = try c.decodeIfPresent([String].self, forKey: .translatorLanguages) ?? d.translatorLanguages
        clipboardRetentionDays = try c.decodeIfPresent(Int.self, forKey: .clipboardRetentionDays) ?? d.clipboardRetentionDays
        clipboardIgnoredApps = try c.decodeIfPresent([String].self, forKey: .clipboardIgnoredApps) ?? d.clipboardIgnoredApps
        clipboardKeepForever = (try? c.decodeIfPresent(Bool.self, forKey: .clipboardKeepForever)) ?? d.clipboardKeepForever
        // Unknown values fall back to the default, as on Windows ("explode" → paste, "fast" → idle).
        clipboardPrimaryAction = ((try? c.decodeIfPresent(String.self, forKey: .clipboardPrimaryAction)) ?? nil).flatMap(ClipboardPrimaryAction.init(rawValue:)) ?? d.clipboardPrimaryAction
        clipboardOcr = ((try? c.decodeIfPresent(String.self, forKey: .clipboardOcr)) ?? nil).flatMap(ClipboardOCR.init(rawValue:)) ?? d.clipboardOcr
        quicklinks = try c.decodeIfPresent([Quicklink].self, forKey: .quicklinks) ?? d.quicklinks
        privateDomains = try c.decodeIfPresent([String].self, forKey: .privateDomains) ?? d.privateDomains
        rootFileSearch = try c.decodeIfPresent(Bool.self, forKey: .rootFileSearch) ?? d.rootFileSearch
        recentFiles = try c.decodeIfPresent(Bool.self, forKey: .recentFiles) ?? d.recentFiles
        fileSearchScopes = try c.decodeIfPresent([String].self, forKey: .fileSearchScopes) ?? d.fileSearchScopes
        fileSearchHidden = try c.decodeIfPresent(Bool.self, forKey: .fileSearchHidden) ?? d.fileSearchHidden
        fallbackCommands = try c.decodeIfPresent([String].self, forKey: .fallbackCommands) ?? d.fallbackCommands
        keywords = (try c.decodeIfPresent([String: [String]].self, forKey: .keywords)).map { d.keywords.merging($0) { _, user in user } } ?? d.keywords
        // 2026-10-01: "svg" moved from the built-in Brand Icons to the svgl extension (faster, more logos).
        if keywords["logos"] == ["logo", "svg"] { keywords["logos"] = d.keywords["logos"] }
    }
}

final class Settings: ObservableObject {
    static let shared = Settings()
    /// Headless test runs (and BP_HOME) get their own data folder: they never read the real clipboard
    /// store, settings or secrets, so nothing they do can prompt or change the user's data.
    static let isTestRun: Bool = ["--selftest", "--snapshot", "--snapshot-settings", "--ext-test", "--sandbox-probe", "--snapshot-onboarding", "--perf-settings", "--perf-live", "--managed-test", "--store-test", "--settings-passthrough", "--ai-test"].contains { CommandLine.arguments.contains($0) }
    static let directory: URL = {
        if let home = ProcessInfo.processInfo.environment["BP_HOME"] { return URL(fileURLWithPath: home, isDirectory: true) }
        if isTestRun { return FileManager.default.temporaryDirectory.appendingPathComponent("BetterPalette-test", isDirectory: true) }
        return FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("BetterPalette")
    }()
    private let file = Settings.directory.appendingPathComponent("settings.json")

    /// What the app uses: the user's settings with the managed policy (Managed.swift) laid over them.
    @Published var data: SettingsData {
        didSet {
            // A locked value set from anywhere (onboarding, a deep link) snaps back to the policy.
            if policy.isActive { var enforced = data; policy.apply(to: &enforced); if enforced != data { data = enforced } }
            if data != oldValue { save() }
        }
    }
    let policy = ManagedPolicy.shared
    /// The user's own values for the fields the policy overrides, and what the policy made of them:
    /// settings.json keeps the user's values, so removing the profile brings them back.
    private var userValues: SettingsData
    private var managedValues: SettingsData

    private init() {
        try? FileManager.default.createDirectory(at: Settings.directory, withIntermediateDirectories: true)
        let decoded = (try? Data(contentsOf: file)).flatMap { try? JSONDecoder().decode(SettingsData.self, from: $0) }
        if decoded == nil { JSONPassthrough.setAside(file) }
        var effective = decoded ?? SettingsData()
        policy.apply(to: &effective)
        userValues = decoded ?? SettingsData()
        managedValues = effective
        data = effective
        if decoded == nil { save() }
    }

    private func save() {
        var out = data
        ManagedPolicy.preserveUserValues(&out, user: &userValues, managed: &managedValues)
        // Keys and fields only another build (Windows, a newer Mac) knows are kept (SettingsPassthrough.swift).
        try? JSONPassthrough.write(out, to: file, shape: JSONPassthrough.settings)
    }

    var launchAtLogin: Bool {
        get { SMAppService.mainApp.status == .enabled }
        set {
            do {
                if newValue { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            } catch {
                NSLog("BetterPalette: launch at login change failed: \(error)")
            }
            objectWillChange.send()
        }
    }
}
