// Date maths and discounts in the search, shown as answer cards:
//   "days until 25 dec", "days since 1 jan 2026", "days between 1 mar and 30 jun"
//   "today + 3 weeks", "friday + 10 days", "in 45 days", "3 weeks ago", "25 dec - 2 weeks"
//   "25% off 399", "399 - 25%", "399 + 13%"
// Dates are read by NSDataDetector ("25 dec", "next friday", "march 3 2027").

import Foundation

enum DateMath {
    private static let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.date.rawValue)
    private static let cal = Calendar.current

    /// A single date in the text ("today", "tomorrow", "25 dec", "next friday"); nil if there isn't one.
    static func date(_ text: String, past: Bool = false) -> Date? {
        let t = text.trimmingCharacters(in: .whitespaces).lowercased()
        switch t {
        case "today", "now": return cal.startOfDay(for: Date())
        case "tomorrow": return cal.date(byAdding: .day, value: 1, to: cal.startOfDay(for: Date()))
        case "yesterday": return cal.date(byAdding: .day, value: -1, to: cal.startOfDay(for: Date()))
        default: break
        }
        guard let detector, !t.isEmpty else { return nil }
        let range = NSRange(t.startIndex..., in: t)
        guard let m = detector.firstMatch(in: t, range: range), m.range.length >= range.length - 1, var d = m.date else { return nil }
        d = cal.startOfDay(for: d)
        // "25 dec" with no year: the next one ("days until"), or the last one ("days since").
        let hasYear = t.range(of: #"\b\d{4}\b"#, options: .regularExpression) != nil
        let today = cal.startOfDay(for: Date())
        if !hasYear {
            if !past, d < today, let next = cal.date(byAdding: .year, value: 1, to: d) { d = next }
            if past, d > today, let prev = cal.date(byAdding: .year, value: -1, to: d) { d = prev }
        }
        return d
    }

    private static func label(_ d: Date) -> String {
        d.formatted(.dateTime.weekday(.abbreviated).day().month(.abbreviated).year())
    }

    private static func amount(_ n: Int, _ unit: String) -> DateComponents? {
        var c = DateComponents()
        switch unit.lowercased() {
        case "d", "day", "days": c.day = n
        case "w", "wk", "week", "weeks": c.day = n * 7
        case "mo", "month", "months": c.month = n
        case "y", "yr", "year", "years": c.year = n
        default: return nil
        }
        return c
    }

    private static func card(_ left: String, _ leftLabel: String, _ right: String, _ rightLabel: String, subtitle: String) -> Hit {
        var h = Hit(kind: .glance, title: right, subtitle: subtitle, action: "copy:" + right)
        h.detail = WorldClock.card(left: left, leftLabel: leftLabel, right: right, rightLabel: rightLabel)
        return h
    }

    private static func match(_ pattern: String, _ text: String) -> [String]? {
        guard let re = try? NSRegularExpression(pattern: pattern, options: .caseInsensitive) else { return nil }
        let ns = text as NSString
        guard let m = re.firstMatch(in: text, range: NSRange(location: 0, length: ns.length)) else { return nil }
        return (0..<m.numberOfRanges).map { m.range(at: $0).location == NSNotFound ? "" : ns.substring(with: m.range(at: $0)) }
    }

    static func hit(for query: String) -> Hit? {
        let q = query.trimmingCharacters(in: .whitespaces).lowercased()
        guard q.count >= 4 else { return nil }
        let today = cal.startOfDay(for: Date())

        // Discounts and markups: "25% off 399", "399 - 25%", "399 + 13%".
        if let m = match(#"^(\d+(?:\.\d+)?)\s*%\s*off\s+(\d+(?:\.\d+)?)$"#, q), let p = Double(m[1]), let v = Double(m[2]) {
            let r = v * (1 - p / 100)
            return card(m[2], "Price", fmt(r), "\(m[1])% off · saves \(fmt(v - r))", subtitle: "\(m[1])% off \(m[2]) = \(fmt(r))")
        }
        if let m = match(#"^(\d+(?:\.\d+)?)\s*([+-])\s*(\d+(?:\.\d+)?)\s*%$"#, q), let v = Double(m[1]), let p = Double(m[3]) {
            let r = m[2] == "+" ? v * (1 + p / 100) : v * (1 - p / 100)
            return card(m[1], "Amount", fmt(r), "\(m[2])\(m[3])%", subtitle: "\(m[1]) \(m[2]) \(m[3])% = \(fmt(r))")
        }
        // "days until X", "days since X", "days between X and Y" (also weeks).
        if let m = match(#"^(days|weeks)\s+(until|till|to|since|from)\s+(.+)$"#, q), let d = date(m[3], past: m[2] == "since" || m[2] == "from") {
            let days = cal.dateComponents([.day], from: today, to: d).day ?? 0
            let n = m[1] == "weeks" ? String(format: "%.1f weeks", Double(abs(days)) / 7) : "\(abs(days)) day\(abs(days) == 1 ? "" : "s")"
            let when = days >= 0 ? "until" : "since"
            return card("Today", label(today), n, "\(when) \(label(d))", subtitle: "\(n) \(when) \(label(d))")
        }
        if let m = match(#"^days\s+between\s+(.+?)\s+and\s+(.+)$"#, q), let a = date(m[1]), let b = date(m[2]) {
            let days = abs(cal.dateComponents([.day], from: a, to: b).day ?? 0)
            return card(label(a), "From", "\(days) days", "to \(label(b))", subtitle: "\(days) days between \(label(a)) and \(label(b))")
        }
        // "in 45 days", "3 weeks ago", "3 weeks from now".
        if let m = match(#"^in\s+(\d+)\s+([a-z]+)$"#, q), let n = Int(m[1]), let c = amount(n, m[2]), let d = cal.date(byAdding: c, to: today) {
            return card("Today", label(today), label(d), "in \(m[1]) \(m[2])", subtitle: "In \(m[1]) \(m[2]): \(label(d))")
        }
        if let m = match(#"^(\d+)\s+([a-z]+)\s+(ago|from now|later)$"#, q), let n = Int(m[1]), let c = amount(m[3] == "ago" ? -n : n, m[2]),
           let d = cal.date(byAdding: c, to: today) {
            return card("Today", label(today), label(d), "\(m[1]) \(m[2]) \(m[3])", subtitle: "\(m[1]) \(m[2]) \(m[3]): \(label(d))")
        }
        // "<date> + 3 weeks", "friday - 2 days".
        if let m = match(#"^(.+?)\s*([+-])\s*(\d+)\s*([a-z]+)$"#, q), let base = date(m[1]), let n = Int(m[3]),
           let c = amount(m[2] == "+" ? n : -n, m[4]), let d = cal.date(byAdding: c, to: base) {
            return card(label(base), m[1].capitalized, label(d), "\(m[2]) \(m[3]) \(m[4])", subtitle: "\(label(base)) \(m[2]) \(m[3]) \(m[4]) = \(label(d))")
        }
        return nil
    }

    private static func fmt(_ v: Double) -> String {
        v.rounded() == v ? String(Int(v)) : String(format: "%.2f", v)
    }
}
