// Emoji extras (ROADMAP 5.19), the pure part: skin tones, code points and your own keywords. The
// palette side (the Pinned section, the ⌘K actions, Paste and Keep Open) is in Palette.swift.
// Ported from the Windows build's EmojiExtras.cs, same rules and the same settings shapes.
//
// emoji.tsv lists emoji without skin tones (as the macOS picker does). A tone is applied when an
// emoji is drawn, pasted or copied: the Fitzpatrick modifier (U+1F3FB…U+1F3FF) goes right after each
// code point that takes one (Unicode's Emoji_Modifier_Base), replacing a variation selector there.
// Sequences of several people follow the RGI set: couples and handshakes take the tone on each person,
// families take none. Recents, pins, keywords and per-emoji tones are all keyed by the emoji without one.

import Foundation

enum EmojiTones {
    /// The settings values, lightest first, with their modifier and label.
    static let all: [(id: String, modifier: UInt32, label: String)] = [
        ("light", 0x1F3FB, "Light"), ("medium-light", 0x1F3FC, "Medium-Light"), ("medium", 0x1F3FD, "Medium"),
        ("medium-dark", 0x1F3FE, "Medium-Dark"), ("dark", 0x1F3FF, "Dark"),
    ]

    /// Emoji_Modifier_Base (emoji-data.txt, Unicode 16), as inclusive ranges.
    private static let bases: [ClosedRange<UInt32>] = [
        0x261D...0x261D, 0x26F9...0x26F9, 0x270A...0x270D, 0x1F385...0x1F385, 0x1F3C2...0x1F3C4, 0x1F3C7...0x1F3C7,
        0x1F3CA...0x1F3CC, 0x1F442...0x1F443, 0x1F446...0x1F450, 0x1F466...0x1F478, 0x1F47C...0x1F47C, 0x1F481...0x1F483,
        0x1F485...0x1F487, 0x1F48F...0x1F48F, 0x1F491...0x1F491, 0x1F4AA...0x1F4AA, 0x1F574...0x1F575, 0x1F57A...0x1F57A,
        0x1F590...0x1F590, 0x1F595...0x1F596, 0x1F645...0x1F647, 0x1F64B...0x1F64F, 0x1F6A3...0x1F6A3, 0x1F6B4...0x1F6B6,
        0x1F6C0...0x1F6C0, 0x1F6CC...0x1F6CC, 0x1F90C...0x1F90C, 0x1F90F...0x1F90F, 0x1F918...0x1F91F, 0x1F926...0x1F926,
        0x1F930...0x1F939, 0x1F93C...0x1F93E, 0x1F977...0x1F977, 0x1F9B5...0x1F9B6, 0x1F9B8...0x1F9B9, 0x1F9BB...0x1F9BB,
        0x1F9CD...0x1F9CF, 0x1F9D1...0x1F9DD, 0x1FAC3...0x1FAC5, 0x1FAF0...0x1FAF8,
    ]

    private static let zwj: UInt32 = 0x200D, vs16: UInt32 = 0xFE0F, handshake: UInt32 = 0x1F91D, heart: UInt32 = 0x2764

    static func isBase(_ cp: UInt32) -> Bool {
        // In the ranges but with no toned form in the RGI set: family, people with bunny ears, wrestlers.
        guard cp >= 0x261D, cp != 0x1F46A, cp != 0x1F46F, cp != 0x1F93C else { return false }
        return bases.contains { $0.contains(cp) }
    }

    static func modifier(_ tone: String?) -> UInt32? { all.first { $0.id == tone }?.modifier }

    static func label(_ tone: String?) -> String { all.first { $0.id == tone }?.label ?? "None" }

    /// Whether a tone changes this emoji (so "Skin Tone…" is worth offering).
    static func takes(_ emoji: String) -> Bool { apply(emoji, "medium") != emoji }

    /// The emoji in that tone ("light" … "dark"); unchanged for "", "none", an unknown tone, or an emoji that takes none.
    static func apply(_ emoji: String, _ tone: String?) -> String {
        guard let modifier = modifier(tone), let first = emoji.unicodeScalars.first?.value else { return emoji }
        // The cheap way out for the nine in ten that can't take one: the first code point decides.
        guard isBase(first) || emoji.unicodeScalars.contains(where: { $0.value == zwj }) else { return emoji }
        let points = emoji.unicodeScalars.map(\.value)
        let joined = points.contains(zwj)
        if points.contains(where: { (0x1F3FB...0x1F3FF).contains($0) }) { return emoji } // already toned
        // Inside a sequence the handshake is the link between two people, not a hand to tone.
        let people = points.filter { isBase($0) && !(joined && $0 == handshake) }.count
        if people == 0 { return emoji }
        if people > 1 && !(points.contains(handshake) || points.contains(heart)) { return emoji } // a family

        var out = String.UnicodeScalarView()
        var i = 0
        while i < points.count {
            let p = points[i]
            out.append(Unicode.Scalar(p)!)
            i += 1
            guard isBase(p), !(joined && p == handshake) else { continue }
            out.append(Unicode.Scalar(modifier)!)
            if i < points.count, points[i] == vs16 { i += 1 } // the modifier replaces the variation selector
        }
        return String(out)
    }

    /// "U+1F44B U+1F3FD": the code points, for Copy Code Point.
    static func codePoints(_ emoji: String) -> String {
        emoji.unicodeScalars.map { "U+" + String(format: "%04X", $0.value) }.joined(separator: " ")
    }

    /// The emoji's own tone if it has one ("none" switches the default off for it), else the default.
    static func forEmoji(_ s: SettingsData, _ emoji: String) -> String {
        if s.emojiSkinTone.isEmpty && s.emojiSkinTones.isEmpty { return emoji }
        return apply(emoji, s.emojiSkinTones[emoji] ?? s.emojiSkinTone)
    }

    /// Emoji whose custom keywords hold every word of the query (as word prefixes), in code point order.
    static func byKeyword(_ keywords: [String: String], _ query: String) -> [String] {
        let words = query.lowercased().split(separator: " ")
        guard !keywords.isEmpty, !words.isEmpty else { return [] }
        return keywords.keys.sorted().filter { emoji in
            let own = keywords[emoji]!.lowercased().split { $0 == " " || $0 == "," }
            return words.allSatisfy { w in own.contains { $0.hasPrefix(w) } }
        }
    }

    /// Typed keywords as stored: lower-case words, commas and repeats dropped ("Ship, launch ship" → "ship launch").
    static func normalizedKeywords(_ text: String) -> String {
        var seen = Set<Substring>()
        return text.lowercased().split { $0 == " " || $0 == "," }.filter { seen.insert($0).inserted }.joined(separator: " ")
    }
}
