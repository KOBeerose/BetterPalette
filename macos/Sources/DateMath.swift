// Date maths and discounts in the search, shown as answer cards:
//   "days until 25 dec", "days since 1 jan 2026", "days between 1 mar and 30 jun", "how many days left to 24 nov 2027?",
//   "months left to …", "years since …" (the answer in the unit asked for), "time left to …" / "how long until …"
//   ("1 year 2 months 19 days")
//   "today + 3 weeks", "friday + 10 days", "in 45 days", "3 weeks ago", "25 dec - 2 weeks"
//   "25% off 399", "399 - 25%", "399 + 13%"
//   Workdays (Monday to Friday; holidays aren't known): "workdays until 25 dec", "business days between
//   1 mar and 30 jun", "today + 10 workdays", "in 5 working days" (as Windows' Answers/DateMath.cs)
// Dates are read by NSDataDetector ("25 dec", "next friday", "march 3 2027").

import Foundation

enum DateMath {
    private static let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.date.rawValue)
    private static let cal = Calendar.current

    /// A single date in the text ("today", "tomorrow", "25 dec", "next friday"); nil if there isn't one.
    /// `today` stands in for the real day (the self-test).
    static func date(_ text: String, past: Bool = false, today now: Date? = nil) -> Date? {
        if let d = read(text, past: past, today: now) { return d }
        // Typed without spaces ("24nov2027", "dec25"): read again with them, as Windows' DateMath.Unglue.
        let t = text.trimmingCharacters(in: .whitespaces).lowercased()
        let spaced = unglue(t)
        return spaced != t ? read(spaced, past: past, today: now) : nil
    }

    /// "24nov2027" → "24 nov 2027", "dec25" → "dec 25", "24thnov2027" → "24th nov 2027": spaces where digits and letters
    /// touch, the ordinal kept on its number.
    static func unglue(_ t: String) -> String {
        var s = t.replacingOccurrences(of: #"(?<=\d)(?=[a-z])|(?<=[a-z])(?=\d)|(?<=,)(?=\S)"#, with: " ", options: .regularExpression)
        s = s.replacingOccurrences(of: #"(\d) (st|nd|rd|th)(?=[a-z]|\s|$)"#, with: "$1$2 ", options: .regularExpression)
        return s.split(separator: " ").joined(separator: " ")
    }

    private static func read(_ text: String, past: Bool, today now: Date?) -> Date? {
        let t = text.trimmingCharacters(in: .whitespaces).lowercased()
        let today = cal.startOfDay(for: now ?? Date())
        switch t {
        case "today", "now": return today
        case "tomorrow": return cal.date(byAdding: .day, value: 1, to: today)
        case "yesterday": return cal.date(byAdding: .day, value: -1, to: today)
        default: break
        }
        guard let detector, !t.isEmpty else { return nil }
        let range = NSRange(t.startIndex..., in: t)
        guard let m = detector.firstMatch(in: t, range: range), m.range.length >= range.length - 1, var d = m.date else { return nil }
        d = cal.startOfDay(for: d)
        // "25 dec" with no year: the next one ("days until"), or the last one ("days since").
        let hasYear = t.range(of: #"\b\d{4}\b"#, options: .regularExpression) != nil
        if !hasYear {
            if !past, d < today, let next = cal.date(byAdding: .year, value: 1, to: d) { d = next }
            if past, d > today, let prev = cal.date(byAdding: .year, value: -1, to: d) { d = prev }
        }
        return d
    }

    static func label(_ d: Date) -> String {
        d.formatted(.dateTime.weekday(.abbreviated).day().month(.abbreviated).year())
    }

    /// `date` moved by `n` units ("days", "weeks", "months", "years", "workdays"); nil for an unknown unit.
    private static func add(_ n: Int, _ unit: String, to date: Date) -> Date? {
        var c = DateComponents()
        switch unit.lowercased() {
        case "d", "day", "days": c.day = n
        case "workday", "workdays": return addWorkdays(n, to: date)
        case "w", "wk", "wks", "week", "weeks": c.day = n * 7
        case "mo", "month", "months": c.month = n
        case "y", "yr", "yrs", "year", "years": c.year = n
        default: return nil
        }
        return cal.date(byAdding: c, to: date)
    }

    private static func isWeekend(_ d: Date) -> Bool { [1, 7].contains(cal.component(.weekday, from: d)) }

    /// Monday-to-Friday days after the earlier date, up to and including the later one (Friday to Monday is 1).
    static func workdays(_ a: Date, _ b: Date) -> Int {
        let (from, to) = (cal.startOfDay(for: min(a, b)), cal.startOfDay(for: max(a, b)))
        let weeks = (cal.dateComponents([.day], from: from, to: to).day ?? 0) / 7
        var count = weeks * 5 // whole weeks are five workdays each; the days left over are counted one by one
        var d = cal.date(byAdding: .day, value: weeks * 7 + 1, to: from) ?? to
        while d <= to {
            if !isWeekend(d) { count += 1 }
            guard let next = cal.date(byAdding: .day, value: 1, to: d) else { break }
            d = next
        }
        return count
    }

    /// `n` workdays after (or before) `date`, skipping weekends.
    static func addWorkdays(_ n: Int, to date: Date) -> Date? {
        let step = n < 0 ? -1 : 1
        var d = date
        var left = abs(n)
        while left > 0 {
            guard let next = cal.date(byAdding: .day, value: step, to: d) else { return nil }
            d = next
            if !isWeekend(d) { left -= 1 }
        }
        return d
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

    private static func plural(_ n: Int, _ word: String) -> String { "\(n) \(word)\(n == 1 ? "" : "s")" }

    static func hit(for query: String, today now: Date? = nil) -> Hit? {
        var q = query.trimmingCharacters(in: .whitespaces).lowercased()
        guard q.count >= 4 else { return nil }
        // "business days", "working days", "work days" are all workdays (looked for only when the text could say it).
        if q.contains(" day") || q.hasPrefix("work") || q.hasPrefix("bus") {
            q = q.replacingOccurrences(of: #"\b(?:workdays?|work\s+days?|business\s+days?|working\s+days?)\b"#, with: "workdays", options: .regularExpression)
        }
        let today = cal.startOfDay(for: now ?? Date())

        // Discounts and markups: "25% off 399", "399 - 25%", "399 + 13%".
        if let m = match(#"^(\d+(?:\.\d+)?)\s*%\s*off\s+(\d+(?:\.\d+)?)$"#, q), let p = Double(m[1]), let v = Double(m[2]) {
            let r = v * (1 - p / 100)
            return card(m[2], "Price", fmt(r), "\(m[1])% off · saves \(fmt(v - r))", subtitle: "\(m[1])% off \(m[2]) = \(fmt(r))")
        }
        if let m = match(#"^(\d+(?:\.\d+)?)\s*([+-])\s*(\d+(?:\.\d+)?)\s*%$"#, q), let v = Double(m[1]), let p = Double(m[3]) {
            let r = m[2] == "+" ? v * (1 + p / 100) : v * (1 - p / 100)
            return card(m[1], "Amount", fmt(r), "\(m[2])\(m[3])%", subtitle: "\(m[1]) \(m[2]) \(m[3])% = \(fmt(r))")
        }
        // "days until X", "how many days left to X?", "months since X", "time left to X", "how long until X", "days between X
        // and Y": in the unit asked for (days, weeks, months, years, workdays; "time" as years months days).
        var asked: (unit: String, word: String, what: String)?
        if let m = match(#"^(?:how\s+many\s+|how\s+much\s+)?(days|weeks|months|years|workdays|time)\s+(?:(?:is\s+|are\s+)?(?:left|remaining|to\s+go)\s+)?(until|till|to|before|since|from)\s+(.+?)\s*\??$"#, q) {
            asked = (m[1], m[2], m[3])
        } else if let m = match(#"^how\s+long\s+(?:is\s+it\s+|is\s+left\s+)?(until|till|to|before|since)\s+(.+?)\s*\??$"#, q) {
            asked = ("time", m[1], m[2])
        }
        if let asked, let d = date(asked.what, past: asked.word == "since" || asked.word == "from", today: today) {
            let days = cal.dateComponents([.day], from: today, to: d).day ?? 0
            let n = describe(asked.unit, today, d)
            let when = days >= 0 ? "until" : "since"
            let total = totalDays(asked.unit, n, today, d)
            return card("Today", label(today), n, "\(when) \(label(d))\(total)", subtitle: "\(n) \(when) \(label(d))\(total)")
        }
        if let m = match(#"^(?:how\s+many\s+|how\s+much\s+)?(days|weeks|months|years|workdays|time)\s+between\s+(.+?)\s+and\s+(.+?)\s*\??$"#, q),
           let a = date(m[2], today: today), let b = date(m[3], today: today) {
            let n = describe(m[1], a, b)
            let total = totalDays(m[1], n, a, b)
            return card(label(a), "From", n, "to \(label(b))\(total)", subtitle: "\(n) between \(label(a)) and \(label(b))\(total)")
        }
        // "in 45 days", "3 weeks ago", "3 weeks from now", "in 5 workdays".
        if let m = match(#"^in\s+(\d+)\s+([a-z]+)$"#, q), let n = Int(m[1]), let d = add(n, m[2], to: today) {
            return card("Today", label(today), label(d), "in \(m[1]) \(m[2])", subtitle: "In \(m[1]) \(m[2]): \(label(d))")
        }
        if let m = match(#"^(\d+)\s+([a-z]+)\s+(ago|from now|later)$"#, q), let n = Int(m[1]), let d = add(m[3] == "ago" ? -n : n, m[2], to: today) {
            return card("Today", label(today), label(d), "\(m[1]) \(m[2]) \(m[3])", subtitle: "\(m[1]) \(m[2]) \(m[3]): \(label(d))")
        }
        // "<date> + 3 weeks", "friday - 2 days", "today + 10 workdays".
        if let m = match(#"^(.+?)\s*([+-])\s*(\d+)\s*([a-z]+)$"#, q), let base = date(m[1], today: today), let n = Int(m[3]),
           let d = add(m[2] == "+" ? n : -n, m[4], to: base) {
            return card(label(base), m[1].capitalized, label(d), "\(m[2]) \(m[3]) \(m[4])", subtitle: "\(label(base)) \(m[2]) \(m[3]) \(m[4]) = \(label(d))")
        }
        return nil
    }

    /// The gap between two dates in the unit asked for, as Windows' DateMath.Describe: "384 days", "2.9 weeks", "11.6 months",
    /// "1.1 years", "17 workdays"; "time" as people say it: "1 year 2 months 19 days". Months and years are calendar ones
    /// from the earlier date, the rest of the way as a fraction of the next one.
    static func describe(_ unit: String, _ x: Date, _ y: Date) -> String {
        let (a, b) = (cal.startOfDay(for: min(x, y)), cal.startOfDay(for: max(x, y)))
        let days = cal.dateComponents([.day], from: a, to: b).day ?? 0
        switch unit {
        case "weeks": return String(format: "%.1f weeks", Double(days) / 7)
        case "workdays": return plural(workdays(a, b), "workday")
        case "months": return counted(calendarSpan(a, b, step: 1), "month")
        case "years": return counted(calendarSpan(a, b, step: 12), "year")
        case "time":
            let c = cal.dateComponents([.year, .month, .day], from: a, to: b)
            let parts = [(c.year ?? 0, "year"), (c.month ?? 0, "month"), (c.day ?? 0, "day")].filter { $0.0 > 0 }.map { plural($0.0, $0.1) }
            return parts.isEmpty ? "0 days" : parts.joined(separator: " ")
        default: return plural(days, "day")
        }
    }

    /// " (384 days)" after an answer in months, years or mixed time, so the plain count stays on the card.
    private static func totalDays(_ unit: String, _ answer: String, _ a: Date, _ b: Date) -> String {
        let days = abs(cal.dateComponents([.day], from: cal.startOfDay(for: a), to: cal.startOfDay(for: b)).day ?? 0)
        guard ["time", "months", "years"].contains(unit), days > 0, answer != plural(days, "day") else { return "" }
        return " (\(days.formatted()) \(days == 1 ? "day" : "days"))"
    }

    private static func calendarSpan(_ a: Date, _ b: Date, step: Int) -> Double {
        let whole = (cal.dateComponents([.month], from: a, to: b).month ?? 0) / step
        guard let from = cal.date(byAdding: .month, value: whole * step, to: a),
              let to = cal.date(byAdding: .month, value: (whole + 1) * step, to: a), to > from else { return Double(whole) }
        return Double(whole) + b.timeIntervalSince(from) / to.timeIntervalSince(from)
    }

    private static func counted(_ v: Double, _ unit: String) -> String {
        let text = abs(v - v.rounded()) < 0.05 ? String(Int(v.rounded())) : String(format: "%.1f", v)
        return "\(text) \(unit)\(text == "1" ? "" : "s")"
    }

    private static func fmt(_ v: Double) -> String {
        v.rounded() == v ? String(Int(v)) : String(format: "%.2f", v)
    }
}
