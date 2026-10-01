// "hello in french", "translate merci to english", "tr bonjour": a translation card in the search.
// Apple's on-device Translation (macOS 26, languages downloaded in System Settings → General →
// Language & Region → Translation Languages) first; otherwise your AI provider; otherwise a hint.
// Results are cached per (text, language); the card fills in when the translation arrives.

import Foundation
import NaturalLanguage
#if canImport(Translation)
import Translation
#endif

enum Translator {
    struct Request: Hashable { let text: String; let target: String } // target: language code ("fr")

    private static var cache: [Request: String] = [:]
    private static var pending: Set<Request> = []

    /// Language names in English and in your language → codes ("french", "français" → "fr").
    private static let languages: [String: String] = {
        var map: [String: String] = [:]
        let english = Locale(identifier: "en")
        for code in Locale.LanguageCode.isoLanguageCodes.map(\.identifier) where code.count == 2 {
            for locale in [english, Locale.current, Locale(identifier: code)] {
                if let name = locale.localizedString(forLanguageCode: code)?.lowercased() { map[name] = code }
            }
        }
        map["chinese"] = "zh"; map["mandarin"] = "zh"; map["brazilian"] = "pt"; map["darija"] = "ar"
        return map
    }()

    static func code(_ name: String) -> String? { languages[name.trimmingCharacters(in: .whitespaces).lowercased()] }

    /// "hello world in french" → ("hello world", "fr").
    static func parse(_ query: String) -> Request? {
        var q = query.trimmingCharacters(in: .whitespaces)
        var lower = q.lowercased()
        for prefix in ["translate ", "tr "] where lower.hasPrefix(prefix) { q = String(q.dropFirst(prefix.count)); lower = q.lowercased() }
        for sep in [" in ", " to ", " into "] {
            guard let r = lower.range(of: sep, options: .backwards) else { continue }
            let lang = String(lower[r.upperBound...])
            let text = String(q[q.startIndex..<q.index(q.startIndex, offsetBy: lower.distance(from: lower.startIndex, to: r.lowerBound))])
            if let code = code(lang), !text.trimmingCharacters(in: .whitespaces).isEmpty { return Request(text: text, target: code) }
        }
        return nil
    }

    static func languageName(_ code: String) -> String { Locale.current.localizedString(forLanguageCode: code)?.capitalized ?? code }

    /// The cached translation, or nil after starting one (`done` runs on the main queue when it lands).
    static func translation(_ r: Request, done: @escaping () -> Void) -> String? {
        if let hit = cache[r] { return hit }
        guard !pending.contains(r) else { return nil }
        pending.insert(r)
        Task { @MainActor in
            let text = await translate(r)
            cache[r] = text
            pending.remove(r)
            done()
        }
        return nil
    }

    @MainActor
    private static func translate(_ r: Request) async -> String {
        #if canImport(Translation)
        if #available(macOS 26.0, *) {
            let target = Locale.Language(identifier: r.target)
            let source = NLLanguageRecognizer.dominantLanguage(for: r.text)?.rawValue ?? Locale.current.language.languageCode?.identifier ?? "en"
            let session = TranslationSession(installedSource: Locale.Language(identifier: source), target: target)
            if let response = try? await session.translate(r.text), response.targetText != r.text { return response.targetText }
        }
        #endif
        let s = Settings.shared.data
        guard s.aiProvider != .none else { return "⚠️ Download the language in System Settings → Translation Languages, or pick an AI provider" }
        let prompt = "Translate into \(languageName(r.target)). Reply with the translation only, no quotes or notes.\n\n\(r.text)"
        return (try? await AIChat.quick(prompt)) ?? "⚠️ Translation failed"
    }
}
