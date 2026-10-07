// Self-test checks for the emoji extras (5.19) and screenshots (5.24) ported from the Windows build:
// the pure parts here (skin tones, keywords, the name: text: date: filters, folders, the latest
// screenshot), the palette's grids and actions in Palette.swift (selfTestEmojiExtras, selfTestGrids…).
// Screenshots are pictures these checks draw into their own temp folders; nothing of yours is read.

import AppKit
import ImageIO

enum TestFixtures {
    /// `count` made-up screenshots in a new temp folder, newest first, one a day at noon (the first today):
    /// a window with a title bar, lines of "text" and a blue band along the top, so a thumbnail drawn upside
    /// down shows. Names are shot-00.png, shot-01.png…
    static func screenshots(count: Int, width: Int = 1600, height: Int = 1000) -> URL {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("bp-shots-\(UUID().uuidString)")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let noon = Calendar.current.startOfDay(for: Date()).addingTimeInterval(12 * 3600)
        let hues: [CGFloat] = [0.58, 0.08, 0.33, 0.75, 0.95, 0.5, 0.15, 0.66, 0.42, 0.85]
        for i in 0..<count {
            let url = dir.appendingPathComponent(String(format: "shot-%02d.png", i))
            write(picture(width: width, height: height, hue: hues[i % hues.count], seed: i), to: url, type: "public.png")
            try? FileManager.default.setAttributes([.modificationDate: noon.addingTimeInterval(Double(-i) * 86400)], ofItemAtPath: url.path)
        }
        return dir
    }

    static func picture(width: Int, height: Int, hue: CGFloat, seed: Int) -> CGImage {
        let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        let w = CGFloat(width), h = CGFloat(height)
        ctx.setFillColor(NSColor(white: 0.97, alpha: 1).cgColor)
        ctx.fill(CGRect(x: 0, y: 0, width: w, height: h))
        // A window: coloured content, a grey title bar, and lines standing in for text.
        let window = CGRect(x: w * 0.08, y: h * 0.1, width: w * 0.84, height: h * 0.72)
        ctx.setFillColor(NSColor(hue: hue, saturation: 0.35, brightness: 0.95, alpha: 1).cgColor)
        ctx.fill(window)
        ctx.setFillColor(NSColor(white: 0.85, alpha: 1).cgColor)
        ctx.fill(CGRect(x: window.minX, y: window.maxY - h * 0.06, width: window.width, height: h * 0.06))
        ctx.setFillColor(NSColor(hue: hue, saturation: 0.7, brightness: 0.45, alpha: 1).cgColor)
        for line in 0..<6 {
            let lw = window.width * (0.35 + 0.08 * CGFloat((seed + line * 3) % 6))
            ctx.fill(CGRect(x: window.minX + w * 0.04, y: window.maxY - h * (0.14 + 0.08 * CGFloat(line)), width: lw, height: h * 0.03))
        }
        // The blue band along the top (CG's y grows upwards).
        ctx.setFillColor(CGColor(srgbRed: 0.1, green: 0.35, blue: 0.95, alpha: 1))
        ctx.fill(CGRect(x: 0, y: h * 0.92, width: w, height: h * 0.08))
        return ctx.makeImage()!
    }

    static func write(_ image: CGImage, to url: URL, type: String) {
        guard let dest = CGImageDestinationCreateWithURL(url as CFURL, type as CFString, 1, nil) else { return }
        CGImageDestinationAddImage(dest, image, nil)
        CGImageDestinationFinalize(dest)
    }

    /// The colour at (x, y), as fractions of the image from its top-left corner.
    static func pixel(_ image: CGImage, x: Double, y: Double) -> (r: Int, g: Int, b: Int) {
        let ctx = CGContext(data: nil, width: image.width, height: image.height, bitsPerComponent: 8, bytesPerRow: image.width * 4,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        guard let data = ctx.data else { return (0, 0, 0) }
        let p = data.assumingMemoryBound(to: UInt8.self)
        // A bitmap context's first row in memory is the top of the image.
        let i = (min(image.height - 1, Int(Double(image.height) * y)) * image.width + min(image.width - 1, Int(Double(image.width) * x))) * 4
        return (Int(p[i]), Int(p[i + 1]), Int(p[i + 2]))
    }
}

extension SelfTest {
    /// Skin tones on single emoji and sequences, which emoji take one, the default and per-emoji tones,
    /// your own keywords. "ok · …" or what went wrong.
    static func emojiToneReport() -> String {
        func u(_ e: String) -> String { EmojiTones.codePoints(e) }
        let cases: [(String, String, String)] = [
            ("\u{1F44B}", "medium", "U+1F44B U+1F3FD"),                                                // waving hand
            ("\u{261D}\u{FE0F}", "dark", "U+261D U+1F3FF"),                                             // index pointing up: the modifier replaces VS16
            ("\u{1F3C3}\u{200D}\u{2640}\u{FE0F}", "light", "U+1F3C3 U+1F3FB U+200D U+2640 U+FE0F"),     // woman running
            ("\u{1F575}\u{FE0F}\u{200D}\u{2642}\u{FE0F}", "medium-light", "U+1F575 U+1F3FC U+200D U+2642 U+FE0F"), // man detective
            ("\u{1F9D1}\u{200D}\u{1F91D}\u{200D}\u{1F9D1}", "medium-dark", "U+1F9D1 U+1F3FE U+200D U+1F91D U+200D U+1F9D1 U+1F3FE"), // people holding hands
            ("\u{1F469}\u{200D}\u{2764}\u{FE0F}\u{200D}\u{1F468}", "medium", "U+1F469 U+1F3FD U+200D U+2764 U+FE0F U+200D U+1F468 U+1F3FD"), // couple with heart
            ("\u{1F468}\u{200D}\u{1F469}\u{200D}\u{1F467}", "medium", "U+1F468 U+200D U+1F469 U+200D U+1F467"), // family: no toned form
            ("\u{1F91D}", "medium", "U+1F91D U+1F3FD"),                                                 // handshake on its own
            ("\u{1F680}", "medium", "U+1F680"), ("\u{2764}\u{FE0F}", "dark", "U+2764 U+FE0F"), ("\u{1F46F}", "dark", "U+1F46F"),
            ("\u{1F44B}", "", "U+1F44B"), ("\u{1F44B}", "none", "U+1F44B"), ("\u{1F44B}", "purple", "U+1F44B"),
            ("\u{1F44B}\u{1F3FB}", "dark", "U+1F44B U+1F3FB"),                                          // already toned
        ]
        for (emoji, tone, want) in cases where u(EmojiTones.apply(emoji, tone)) != want {
            return "\(u(emoji)) in \(tone): \(u(EmojiTones.apply(emoji, tone)))"
        }
        guard EmojiTones.takes("\u{1F44D}"), !EmojiTones.takes("\u{1F680}") else { return "which emoji take a tone" }
        var s = SettingsData()
        s.emojiSkinTone = "medium"
        s.emojiSkinTones = ["\u{1F44D}": "none", "\u{1F44B}": "dark"]
        guard u(EmojiTones.forEmoji(s, "\u{1F44F}")) == "U+1F44F U+1F3FD", u(EmojiTones.forEmoji(s, "\u{1F44D}")) == "U+1F44D",
              u(EmojiTones.forEmoji(s, "\u{1F44B}")) == "U+1F44B U+1F3FF" else { return "default and per-emoji tones" }
        let words = ["\u{1F680}": "ship launch, deploy", "\u{1F6A2}": "ship"]
        guard EmojiTones.byKeyword(words, "ship").joined() == "\u{1F680}\u{1F6A2}", EmojiTones.byKeyword(words, "dep sh").joined() == "\u{1F680}",
              EmojiTones.byKeyword(words, "hip").isEmpty else { return "keywords" }
        guard EmojiTones.normalizedKeywords("Ship, launch  SHIP") == "ship launch" else { return "keywords as stored: " + EmojiTones.normalizedKeywords("Ship, launch  SHIP") }
        let toned = Providers.emojiOrder().filter { EmojiTones.takes($0.emoji) }.count
        return (200...600).contains(toned) ? "ok · \(toned) emoji take a skin tone" : "\(toned) emoji take a tone"
    }

    /// The Windows build's table for name: text: date:, on a fixed clock and en_US. "ok" or the first miss.
    static func screenshotFilterReport() -> String {
        let en = Locale(identifier: "en_US")
        let cal = Calendar.current
        let now = cal.date(from: DateComponents(year: 2026, month: 10, day: 5, hour: 9))!
        func shot(_ name: String, _ date: Date) -> Screenshots.Shot { Screenshots.Shot(url: URL(fileURLWithPath: "/tmp/bp-shots/" + name), date: date, locale: en, now: now) }
        let today = shot("Screenshot 2026-10-05 at 08.15.00.png", now.addingTimeInterval(-45 * 60))
        let yesterday = shot("invoice total.png", cal.date(byAdding: .day, value: -1, to: now)!)
        let older = shot("receipt.png", cal.date(from: DateComponents(year: 2026, month: 8, day: 20, hour: 12))!)
        let cases: [(Screenshots.Shot, String, String, Bool)] = [
            (yesterday, "Lunch menu", "name:invoice", true), (yesterday, "Lunch menu", "text:invoice", false), (yesterday, "Lunch menu", "invoice", true),
            (older, "Invoice 4711 Total due", "name:invoice", false), (older, "Invoice 4711 Total due", "text:invoice", true), (older, "Invoice 4711 Total due", "TEXT:\"total due\"", true),
            (older, "Invoice 4711 Total due", "text:\"due total\"", false), (older, "Invoice 4711 Total due", "text:invoice name:receipt", true), (older, "Invoice 4711 Total due", "text:invoice name:zzz", false),
            (older, "Invoice 4711 Total due", "text:“total due”", true),
            (today, "", "date:today", true), (yesterday, "", "date:today", false), (yesterday, "", "date:yesterday", true), (today, "", "date:yesterday", false),
            (today, "", "date:2026-10", true), (today, "", "date:2026-10-05", true), (today, "", "date:2026-10-04", false), (older, "", "date:2026", true), (older, "", "date:2026-10", false),
            (older, "", "date:august", true), (older, "", "date:thursday", true), (older, "", "date:\"august 20\"", true), (older, "", "date:october", false),
            (older, "", "name:", true), (older, "", "text: receipt", true), (today, "", "date:today screenshot", true), (today, "", "date:today receipt", false),
            (older, "", "thursday", true), (older, "", "2026", true),
        ]
        for (s, text, query, want) in cases where Screenshots.matches(s, text: text.lowercased(), terms: Screenshots.terms(query, locale: en), now: now) != want {
            return "“\(query)” on \(s.name) [\(text)] should be \(want)"
        }
        guard today.label.hasPrefix("Today at "), yesterday.label.hasPrefix("Yesterday at "), older.label == older.date.formatted(date: .abbreviated, time: .shortened) else { return "labels: \(today.label) | \(yesterday.label) | \(older.label)" }
        return "ok"
    }

    /// Extra folders (expanded, deduplicated), the scan across folders (newest first, macOS's folder only
    /// by name), the latest one, and the latest as PNG bytes whatever it was. "ok" or what went wrong.
    static func screenshotFolderReport() -> String {
        let fm = FileManager.default
        let a = fm.temporaryDirectory.appendingPathComponent("bp-shots-a-\(UUID().uuidString)"), b = fm.temporaryDirectory.appendingPathComponent("bp-shots-b-\(UUID().uuidString)")
        defer { for d in [a, b] { try? fm.removeItem(at: d) } }
        for d in [a, b] { try? fm.createDirectory(at: d, withIntermediateDirectories: true) }
        let now = Date()
        func picture(_ dir: URL, _ name: String, _ type: String, hoursAgo: Double) {
            let url = dir.appendingPathComponent(name)
            TestFixtures.write(CGImage.testPattern, to: url, type: type)
            try? fm.setAttributes([.modificationDate: now.addingTimeInterval(-hoursAgo * 3600)], ofItemAtPath: url.path)
        }
        picture(a, "old.png", "public.png", hoursAgo: 3)
        picture(a, "mid.png", "public.png", hoursAgo: 2)
        try? "not a picture".write(to: a.appendingPathComponent("notes.txt"), atomically: true, encoding: .utf8)
        var s = SettingsData()
        s.screenshotFolders = [b.path + "/", "  ", b.path.uppercased(), "relative/folder"]
        let folders = Screenshots.folders(s, system: a)
        guard folders.map(\.path) == [a.path, b.path] else { return "folders: " + folders.map(\.path).joined(separator: "|") }
        guard Screenshots.scan([b], filterFirst: false).isEmpty else { return "a latest screenshot in an empty folder" }
        let both = [a, b, a.appendingPathComponent("missing")]
        guard Screenshots.scan(both, filterFirst: false).first?.name == "mid.png" else { return "latest: " + (Screenshots.scan(both, filterFirst: false).first?.name ?? "none") }
        picture(b, "new.jpg", "public.jpeg", hoursAgo: 1)
        let merged = Screenshots.scan(both, filterFirst: false).map(\.name).joined(separator: ",")
        guard merged == "new.jpg,mid.png,old.png" else { return "merged: " + merged }
        // macOS's folder (often the Desktop) counts only files named like screenshots; extra folders count every picture.
        picture(a, "Screenshot 2026-10-05 at 09.00.00.png", "public.png", hoursAgo: 0.5)
        let filtered = Screenshots.scan(both, filterFirst: true).map(\.name).joined(separator: ",")
        guard filtered == "Screenshot 2026-10-05 at 09.00.00.png,new.jpg" else { return "macOS's folder by name: " + filtered }
        // On the clipboard it's a PNG whatever the file was.
        guard let png = Screenshots.png(b.appendingPathComponent("new.jpg")), png.starts(with: [0x89, 0x50, 0x4E, 0x47]) else { return "the latest as PNG" }
        let keys = (try? JSONSerialization.jsonObject(with: JSONEncoder().encode(s))) as? [String: Any]
        return keys?["screenshotFolders"] == nil ? "no key screenshotFolders" : "ok"
    }
}
