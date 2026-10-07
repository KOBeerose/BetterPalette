// Configurable fallback commands (ROADMAP 5.17; Windows' PaletteWindow.Fallbacks.cs): the rows at the bottom
// of root search under "Use “q” with…". Which ones show and their order come from fallbackCommands
// (Settings → General → Fallback Commands): "files" (Search Files for “q”), "ai" (Ask AI “q”, while a
// provider is set), "web" (the search engine) and "quicklink:UUID" for any quicklink that takes an
// {argument}. Unset: files, ai, web, as before.

import Foundation

extension Palette {
    /// Hit.detail on a quicklink row that is there as a fallback (so it's grouped with them).
    static let fallbackDetail = "fallback"

    /// refreshRoot's hook: takes the core's web-search row out and puts the chosen fallbacks last, in order.
    func applyFallbacks(_ found: inout [Hit], _ trimmed: String, _ s: SettingsData) {
        let webAt = found.lastIndex { $0.kind == .web }
        let web = webAt.map { found.remove(at: $0) }
        let words = trimmed.count >= 2 // one letter only offers the web search, as before
        for id in s.fallbacks {
            switch id {
            case "web":
                if let web { found.append(web) }
            case "files":
                if words { found.append(Hit(kind: .command, title: "Search Files for “\(trimmed)”", subtitle: "Spotlight", action: "cmd:files:" + trimmed)) }
            case "ai":
                if words, s.aiProvider != .none { found.append(Hit(kind: .command, title: "Ask AI “\(trimmed)”", subtitle: s.aiProvider.label, action: "cmd:ai:" + trimmed)) }
            default:
                // Not when the search already is "keyword text" for that link (its row is first then).
                guard words, let link = FallbackCatalog.quicklink(id, in: s), link.takesArgument else { continue }
                let action = "quicklink:" + link.id.uuidString
                guard !found.contains(where: { $0.action.hasPrefix(action + "\u{1f}") }) else { continue }
                var h = Hit(kind: .quicklink, title: "\(link.name): \(trimmed)", subtitle: "Quicklink", action: action + "\u{1f}" + trimmed)
                h.detail = Self.fallbackDetail
                found.append(h)
            }
        }
    }

    /// Search Files, Ask AI, the web search and fallback quicklinks: shown last under "Use “q” with…".
    func isFallback(_ hit: Hit) -> Bool {
        hit.kind == .web || hit.detail == Self.fallbackDetail || hit.action.hasPrefix("cmd:files:") || hit.action.hasPrefix("cmd:ai:")
    }
}

/// The fallback choices for Settings: the chosen ones in order, then the rest.
enum FallbackCatalog {
    struct Item: Equatable, Identifiable {
        let id: String
        let title: String
        let detail: String
        var on: Bool
    }

    /// "quicklink:UUID" (any case: Windows may write it lower-case) → that quicklink.
    static func quicklink(_ id: String, in s: SettingsData) -> Quicklink? {
        guard id.hasPrefix("quicklink:"), let uuid = UUID(uuidString: String(id.dropFirst(10))) else { return nil }
        return s.quicklinks.first { $0.id == uuid }
    }

    static func items(_ s: SettingsData) -> [Item] {
        var known: [(id: String, title: String, detail: String)] = [
            ("files", "Search Files", "Search Files for what you typed (Spotlight)"),
            ("ai", "Ask AI", s.aiProvider != .none ? "Ask \(s.aiProvider.label)" : "Shown once an AI provider is set"),
            ("web", "Web Search", "Search \(s.searchEngine.label)"),
        ]
        for q in s.quicklinks where q.takesArgument && !q.name.isEmpty {
            let place = q.isFile ? q.url : (URL(string: q.url)?.host ?? q.url)
            known.append(("quicklink:" + q.id.uuidString, q.name, "Quicklink · \(place)"))
        }
        var out: [Item] = []
        for id in s.fallbacks {
            let key = quicklink(id, in: s).map { "quicklink:" + $0.id.uuidString } ?? id
            if let k = known.first(where: { $0.id == key }), !out.contains(where: { $0.id == key }) { out.append(Item(id: k.id, title: k.title, detail: k.detail, on: true)) }
        }
        for k in known where !out.contains(where: { $0.id == k.id }) { out.append(Item(id: k.id, title: k.title, detail: k.detail, on: false)) }
        return out
    }

    /// The setting for a list as edited: the ids that are on, in order; nil when that is the default.
    static func setting(_ items: [Item]) -> [String]? {
        let on = items.filter(\.on).map(\.id)
        return on == SettingsData.defaultFallbacks ? nil : on
    }
}
