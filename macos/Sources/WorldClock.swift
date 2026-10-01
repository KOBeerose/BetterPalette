// "time in tokyo", "tokyo time", "time in pst": the current time in another zone.
// "paris vs tokyo", "diff new york paris", "3pm paris in tokyo", "9:30 in london": a conversion
// between two zones (or from here), shown as an answer card.

import Foundation

enum WorldClock {
    private static let aliases: [String: String] = [
        "pst": "America/Los_Angeles", "pdt": "America/Los_Angeles", "pt": "America/Los_Angeles", "sf": "America/Los_Angeles",
        "san francisco": "America/Los_Angeles", "seattle": "America/Los_Angeles", "est": "America/New_York", "edt": "America/New_York",
        "et": "America/New_York", "nyc": "America/New_York", "new york": "America/New_York", "montreal": "America/Toronto",
        "cst": "America/Chicago", "mst": "America/Denver", "utc": "UTC", "gmt": "GMT", "cet": "Europe/Paris", "cest": "Europe/Paris",
        "bst": "Europe/London", "uk": "Europe/London", "jst": "Asia/Tokyo", "ist": "Asia/Kolkata", "india": "Asia/Kolkata",
        "morocco": "Africa/Casablanca", "rabat": "Africa/Casablanca", "sydney": "Australia/Sydney", "beijing": "Asia/Shanghai",
    ]

    private static let cities: [String: String] = {
        var map: [String: String] = [:]
        for id in TimeZone.knownTimeZoneIdentifiers {
            guard let city = id.split(separator: "/").last else { continue }
            map[city.replacingOccurrences(of: "_", with: " ").lowercased()] = id
        }
        return map
    }()

    static func hit(for query: String) -> Hit? {
        let q = query.lowercased().trimmingCharacters(in: .whitespaces)
        var place: String?
        for prefix in ["time in ", "what time in ", "time at ", "now in "] where q.hasPrefix(prefix) { place = String(q.dropFirst(prefix.count)) }
        if place == nil, q.hasSuffix(" time") { place = String(q.dropLast(5)) }
        guard let place = place?.trimmingCharacters(in: .whitespaces), !place.isEmpty,
              let id = aliases[place] ?? cities[place], let zone = TimeZone(identifier: id) else { return nil }
        let now = Date()
        var style = Date.FormatStyle.dateTime.hour().minute().weekday(.abbreviated).month(.abbreviated).day()
        style.timeZone = zone
        let offset = (zone.secondsFromGMT(for: now) - TimeZone.current.secondsFromGMT(for: now)) / 3600
        let diff = offset == 0 ? "same time as here" : "\(offset > 0 ? "+" : "")\(offset)h from here"
        let abbreviation = zone.abbreviation(for: now) ?? ""
        let name = id.split(separator: "/").last.map { $0.replacingOccurrences(of: "_", with: " ") } ?? id
        let text = now.formatted(style)
        var hit = Hit(kind: .glance, title: text, subtitle: "\(name) · \(abbreviation) · \(diff)", action: "copy:\(text) (\(name))")
        hit.detail = card(left: time(now, in: .current), leftLabel: "Here · \(TimeZone.current.abbreviation(for: now) ?? "")",
                          right: time(now, in: zone), rightLabel: "\(name) · \(abbreviation) · \(diff)")
        return hit
    }

    /// Answer-card data in `Hit.detail` (Palette draws it): left, left label, right label; the right value is the title.
    static func card(left: String, leftLabel: String, right: String, rightLabel: String) -> String {
        ["card", left, leftLabel, right, rightLabel].joined(separator: "\u{1f}")
    }

    private static func time(_ date: Date, in zone: TimeZone) -> String {
        var style = Date.FormatStyle.dateTime.hour().minute()
        style.timeZone = zone
        var cal = Calendar.current
        cal.timeZone = zone
        var here = Calendar.current
        here.timeZone = .current
        let otherDay = cal.component(.day, from: date) != here.component(.day, from: date)
        if otherDay { style = style.weekday(.abbreviated) }
        return date.formatted(style)
    }

    private static func zone(_ name: String) -> (zone: TimeZone, name: String)? {
        let n = name.trimmingCharacters(in: .whitespaces)
        if ["here", "local", "me"].contains(n) { return (.current, "Here") }
        guard let id = aliases[n] ?? cities[n], let z = TimeZone(identifier: id) else { return nil }
        return (z, n.count <= 3 ? n.uppercased() : n.capitalized) // "pst" → PST, "new york" → New York
    }

    /// Splits "new york paris" into two places that both resolve.
    private static func twoZones(_ words: [String]) -> ((zone: TimeZone, name: String), (zone: TimeZone, name: String))? {
        guard words.count >= 2 else { return nil }
        for i in 1..<words.count {
            if let a = zone(words[..<i].joined(separator: " ")), let b = zone(words[i...].joined(separator: " ")) { return (a, b) }
        }
        return nil
    }

    private static let timePattern = try! NSRegularExpression(pattern: #"^(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\s+(.+)$"#)

    static func conversion(for query: String) -> Hit? {
        let q = query.lowercased().trimmingCharacters(in: .whitespaces)
        var date = Date()
        var rest = q
        var timed = false
        let ns = q as NSString
        if let m = timePattern.firstMatch(in: q, range: NSRange(location: 0, length: ns.length)),
           m.range(at: 2).location != NSNotFound || m.range(at: 3).location != NSNotFound { // "3pm", "15:30", not "5 km"
            var hour = Int(ns.substring(with: m.range(at: 1))) ?? 0
            let minute = m.range(at: 2).location != NSNotFound ? Int(ns.substring(with: m.range(at: 2))) ?? 0 : 0
            if m.range(at: 3).location != NSNotFound {
                let pm = ns.substring(with: m.range(at: 3)) == "pm"
                if hour == 12 { hour = pm ? 12 : 0 } else if pm { hour += 12 }
            }
            guard hour < 24, minute < 60 else { return nil }
            rest = ns.substring(with: m.range(at: 4))
            timed = true
            var from: (zone: TimeZone, name: String) = (.current, "Here")
            var to: (zone: TimeZone, name: String)?
            for sep in [" in ", " to "] {
                let parts = (" " + rest).components(separatedBy: sep)
                if parts.count == 2 {
                    let left = parts[0].trimmingCharacters(in: .whitespaces)
                    if !left.isEmpty { guard let z = zone(left) else { return nil }; from = z }
                    to = zone(parts[1])
                }
            }
            guard let to else { return nil }
            var cal = Calendar.current
            cal.timeZone = from.zone
            var c = cal.dateComponents([.year, .month, .day], from: Date())
            c.hour = hour
            c.minute = minute
            guard let d = cal.date(from: c) else { return nil }
            date = d
            return hit(date, from, to)
        }
        guard !timed else { return nil }
        for sep in [" vs ", " vs. ", " versus ", " and "] where rest.contains(sep) {
            let parts = rest.components(separatedBy: sep)
            if parts.count == 2, let a = zone(parts[0]), let b = zone(parts[1]) { return hit(date, a, b) }
        }
        for prefix in ["time difference ", "difference ", "diff "] where rest.hasPrefix(prefix) {
            let skip: Set<String> = ["and", "vs", "to"]
            let all: [String] = rest.dropFirst(prefix.count).split(separator: " ").map { String($0) }
            let words = all.filter { !skip.contains($0) }
            if let (a, b) = twoZones(words) { return hit(date, a, b) }
        }
        return nil
    }

    private static func hit(_ date: Date, _ from: (zone: TimeZone, name: String), _ to: (zone: TimeZone, name: String)) -> Hit {
        let hours = Double(to.zone.secondsFromGMT(for: date) - from.zone.secondsFromGMT(for: date)) / 3600
        let diff = hours == 0 ? "same time" : (hours > 0 ? "+" : "−") + (hours.truncatingRemainder(dividingBy: 1) == 0 ? "\(Int(abs(hours)))h" : String(format: "%.1fh", abs(hours)))
        let left = time(date, in: from.zone), right = time(date, in: to.zone)
        var h = Hit(kind: .glance, title: right, subtitle: "\(left) \(from.name) = \(right) \(to.name) (\(diff))", action: "copy:\(right) \(to.name)")
        h.detail = card(left: left, leftLabel: "\(from.name) · \(from.zone.abbreviation(for: date) ?? "")",
                        right: right, rightLabel: "\(to.name) · \(to.zone.abbreviation(for: date) ?? "") · \(diff)")
        return h
    }
}
