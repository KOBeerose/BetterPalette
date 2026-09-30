// "time in tokyo", "tokyo time", "time in pst": the current time in another zone.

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
        return Hit(kind: .glance, title: text, subtitle: "\(name) · \(abbreviation) · \(diff)", action: "copy:\(text) (\(name))")
    }
}
