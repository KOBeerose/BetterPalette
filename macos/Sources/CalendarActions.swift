// Calendar actions (ROADMAP 5.11), the parts that don't touch the Calendar store, so the self-test can feed them
// fixtures: meeting links for "Join" from 20+ providers, events typed in plain words ("lunch with sam tomorrow
// 1pm"), and free slots as text for Copy Availability. The store side (fetch, create, calendars) is in
// CalendarAgenda.swift; the My Schedule mode and its actions are in Palette.swift.
//
// Accepting or declining invitations isn't here, because macOS doesn't allow it: EventKit's EKParticipant is
// read-only (no API sets your participation status), and AppleScript's Calendar dictionary has no reply verb
// either. Invitations waiting for an answer are marked "Invited", and Respond in Calendar opens the event there.

import Foundation

/// A link to join a call, and whose it is ("Zoom", "Google Meet").
struct MeetingLink: Equatable {
    let url: URL
    let provider: String
}

enum MeetingLinks {
    /// Host and path patterns (after "https://"), most specific first. Tested by the self-test's fixtures.
    static let providers: [(name: String, pattern: String)] = [
        ("Zoom", #"(?:[\w-]+\.)?zoom(?:gov)?\.(?:us|com)/(?:j|my|w|s|wc/join)/[^\s<>"']+"#),
        ("Google Meet", #"meet\.google\.com/(?:lookup/)?[a-z0-9]+(?:-[a-z0-9]+)+[^\s<>"']*"#),
        ("Microsoft Teams", #"(?:teams\.microsoft\.com/(?:l/meetup-join|meet)/|teams\.live\.com/meet/)[^\s<>"']+"#),
        ("Webex", #"[\w-]+\.webex\.com/(?:meet/|join/|[\w-]+/j\.php|wbxmjs/|[\w-]+/meet/)[^\s<>"']*"#),
        ("Amazon Chime", #"(?:app\.)?chime\.aws/(?:meetings/)?[^\s<>"']*\d{6,}[^\s<>"']*"#),
        ("Slack Huddle", #"app\.slack\.com/huddle/[A-Z0-9]+/[A-Z0-9]+[^\s<>"']*"#),
        ("Around", #"(?:meet\.)?around\.co/(?:r/)?[^\s<>"']+"#),
        ("Whereby", #"(?:[\w-]+\.)?whereby\.com/[\w-]+[^\s<>"']*"#),
        ("Jitsi Meet", #"meet\.jit\.si/[^\s<>"']+"#),
        ("GoTo Meeting", #"(?:meet\.goto\.com|(?:global|app)\.gotomeeting\.com/join)/[^\s<>"']+"#),
        ("BlueJeans", #"(?:[\w-]+\.)?bluejeans\.com/\d+[^\s<>"']*"#),
        ("RingCentral", #"(?:meetings|v)\.ringcentral\.com/(?:j|join)/[^\s<>"']+"#),
        ("FaceTime", #"facetime\.apple\.com/join[^\s<>"']+"#),
        ("Skype", #"join\.skype\.com/[^\s<>"']+"#),
        ("Zoho Meeting", #"meeting\.zoho\.(?:com|eu|in|com\.au)/[^\s<>"']+"#),
        ("Dialpad", #"meetings\.dialpad\.com/[^\s<>"']+"#),
        ("Livestorm", #"app\.livestorm\.co/[^\s<>"']+"#),
        ("Gather", #"app\.gather\.town/[^\s<>"']+"#),
        ("Pop", #"pop\.com/j/[^\s<>"']+"#),
        ("Tuple", #"tuple\.app/c/[^\s<>"']+"#),
        ("Cal Video", #"app\.cal\.com/video/[^\s<>"']+"#),
        ("Lifesize", #"call\.lifesizecloud\.com/[^\s<>"']+"#),
        ("Discord", #"discord\.(?:gg|com/channels)/[^\s<>"']+"#),
    ]
    private static let compiled: [(String, NSRegularExpression)] = providers.compactMap { p in
        (try? NSRegularExpression(pattern: #"https?://"# + p.pattern, options: .caseInsensitive)).map { (p.name, $0) }
    }
    /// The apps' own links (zoommtg://…, msteams:/…), when that's all an event has.
    private static let schemes: [(String, NSRegularExpression)] = [("Zoom", #"zoommtg://[^\s<>"']+"#), ("Microsoft Teams", #"msteams:/[^\s<>"']+"#)]
        .compactMap { name, p in (try? NSRegularExpression(pattern: p, options: .caseInsensitive)).map { (name, $0) } }
    /// Outlook's Safe Links and Google's redirects wrap the real link: https://…safelinks.protection.outlook.com/?url=…
    private static let wrapped = try! NSRegularExpression(pattern: #"https?://(?:[\w-]+\.safelinks\.protection\.outlook\.com/|(?:www\.)?google\.com/url)\?[^\s<>"']+"#, options: .caseInsensitive)

    /// The first meeting link in these texts (the event's URL, location and notes, in that order), or nil.
    static func find(_ texts: [String?]) -> MeetingLink? {
        for raw in texts.compactMap({ $0 }) where !raw.isEmpty {
            let text = unwrap(raw)
            let range = NSRange(text.startIndex..., in: text)
            var best: (Int, String, String)?
            for (name, re) in compiled + schemes {
                guard let m = re.firstMatch(in: text, range: range), let r = Range(m.range, in: text) else { continue }
                if best == nil || m.range.location < best!.0 { best = (m.range.location, name, String(text[r])) }
            }
            if let (_, name, link) = best, let url = URL(string: link.trimmingCharacters(in: CharacterSet(charactersIn: ">).,;]'\""))) {
                return MeetingLink(url: url, provider: name)
            }
        }
        return nil
    }

    /// The text with wrapped links replaced by the links they wrap.
    private static func unwrap(_ text: String) -> String {
        let ns = text as NSString
        var out = text
        for m in wrapped.matches(in: text, range: NSRange(location: 0, length: ns.length)).reversed() {
            let link = ns.substring(with: m.range)
            guard let items = URLComponents(string: link)?.queryItems,
                  let inner = items.first(where: { $0.name == "url" || $0.name == "q" })?.value, inner.lowercased().hasPrefix("http"),
                  let r = Range(m.range, in: out) else { continue }
            out.replaceSubrange(r, with: inner)
        }
        return out
    }
}

/// An event typed in plain words, before it's saved.
struct EventDraft: Equatable {
    var title: String
    var start: Date
    var end: Date
    var allDay: Bool

    /// "Thu, Oct 8 · 1:00 – 2:00 PM", "Fri, Oct 9 · All day".
    func when(locale: Locale = .current, timeZone: TimeZone = .current, calendar: Calendar = .current) -> String {
        var cal = calendar
        cal.timeZone = timeZone
        let day = Date.FormatStyle(locale: locale, calendar: cal, timeZone: timeZone).weekday(.abbreviated).month(.abbreviated).day()
        if allDay {
            let days = cal.dateComponents([.day], from: start, to: end).day ?? 1
            return start.formatted(day) + (days > 1 ? " – " + end.addingTimeInterval(-1).formatted(day) : "") + " · All day"
        }
        let time = Date.IntervalFormatStyle(date: cal.isDate(start, inSameDayAs: end) ? .omitted : .abbreviated, time: .shortened, locale: locale, calendar: cal, timeZone: timeZone)
        return start.formatted(day) + " · " + (start..<end).formatted(time)
    }
}

enum EventParser {
    private static let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.date.rawValue)
    private static let lead = try! NSRegularExpression(pattern: #"^(?:create|new|add|make)\s+(?:an?\s+)?(?:event|meeting)\s*:?\s+|^(?:event|schedule)\s*:?\s+"#, options: .caseInsensitive)
    private static let duration = try! NSRegularExpression(pattern: #"\bfor\s+(\d+(?:[.,]\d+)?)\s*(h|hr|hrs|hour|hours|m|min|mins|minute|minutes)\b"#, options: .caseInsensitive)
    private static let hasTime = try! NSRegularExpression(pattern: #"\d\s*(?:am|pm|a\.m\.|p\.m\.)|\b\d{1,2}[:.h]\d{2}\b|\b\d{1,2}h\b|\b(?:noon|midnight|morning|afternoon|evening|tonight)\b"#, options: .caseInsensitive)
    private static let hasDay = try! NSRegularExpression(pattern: #"\b(?:today|tonight|yesterday|tomorrow|mon|tue|wed|thu|fri|sat|sun|jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec|next|this)|\d{1,2}/\d{1,2}|\d{4}-\d{2}|\b\d{1,2}(?:st|nd|rd|th)\b"#, options: .caseInsensitive)
    /// Words left over around the date ("lunch at", "on", "– "), dropped from the title's ends.
    private static let connectors: Set<String> = ["at", "on", "from", "for", "by", "@", "-", "–", "—", ",", "in", "the"]

    /// "lunch with sam tomorrow 1pm", "dentist friday", "standup tomorrow 9:30 for 15 min", "offsite 12 nov",
    /// "review tomorrow 2-4pm". Nil when there's no date, or nothing but a date. `minutes`: a timed event's
    /// length unless the text says. A time with no day that has passed today means tomorrow.
    static func parse(_ text: String, now: Date = Date(), calendar: Calendar = .current, minutes: Double = 60) -> EventDraft? {
        var t = text.trimmingCharacters(in: .whitespaces)
        t = lead.stringByReplacingMatches(in: t, range: NSRange(t.startIndex..., in: t), withTemplate: "")
        // "free tomorrow", "availability this week": asking when you're free, not an event called "Free".
        if let first = t.split(separator: " ").first?.lowercased(), ["free", "availability", "available", "busy", "copy"].contains(first) { return nil }
        var length = minutes * 60
        if let m = duration.firstMatch(in: t, range: NSRange(t.startIndex..., in: t)), let r = Range(m.range, in: t),
           let nr = Range(m.range(at: 1), in: t), let n = Double(t[nr].replacingOccurrences(of: ",", with: ".")), let ur = Range(m.range(at: 2), in: t) {
            length = n * (t[ur].lowercased().hasPrefix("h") ? 3600 : 60)
            t.removeSubrange(r)
        }
        guard length > 0, let detector, let m = detector.firstMatch(in: t, range: NSRange(t.startIndex..., in: t)),
              var start = m.date, let r = Range(m.range, in: t) else { return nil }
        let phrase = String(t[r])
        let phraseRange = NSRange(phrase.startIndex..., in: phrase)
        let timed = hasTime.firstMatch(in: phrase, range: phraseRange) != nil
        var rest = t
        rest.replaceSubrange(r, with: " ")
        var words = rest.split(whereSeparator: \.isWhitespace).map(String.init)
        while let w = words.last, connectors.contains(w.lowercased()) { words.removeLast() }
        while let w = words.first, connectors.contains(w.lowercased()) { words.removeFirst() }
        var title = words.joined(separator: " ").trimmingCharacters(in: CharacterSet(charactersIn: ",;:-–— "))
        guard title.rangeOfCharacter(from: .letters) != nil else { return nil }
        title = title.prefix(1).uppercased() + title.dropFirst()
        if !timed {
            let day = calendar.startOfDay(for: start)
            return EventDraft(title: title, start: day, end: calendar.date(byAdding: .day, value: 1, to: day) ?? day.addingTimeInterval(86400), allDay: true)
        }
        if start < now, hasDay.firstMatch(in: phrase, range: phraseRange) == nil, let next = calendar.date(byAdding: .day, value: 1, to: start) { start = next }
        let end = m.duration > 0 ? start.addingTimeInterval(m.duration) : start.addingTimeInterval(length)
        return EventDraft(title: title, start: start, end: end, allDay: false)
    }
}

/// Copy Availability: the free slots in a working day around the events that keep you busy.
enum Availability {
    enum Span: String, CaseIterable {
        case today, tomorrow, week
        var title: String {
            switch self {
            case .today: "Today"
            case .tomorrow: "Tomorrow"
            case .week: "This Week"
            }
        }
        var action: String { "cmd:availability:" + rawValue }
    }

    struct Busy: Equatable {
        let start: Date
        let end: Date
    }

    /// The days a span covers: today, tomorrow, or the workdays (Monday to Friday) from today to Friday; on a
    /// weekend, the next Monday to Friday.
    static func days(_ span: Span, now: Date, calendar: Calendar) -> [Date] {
        let today = calendar.startOfDay(for: now)
        func add(_ n: Int, _ d: Date) -> Date { calendar.date(byAdding: .day, value: n, to: d) ?? d }
        switch span {
        case .today: return [today]
        case .tomorrow: return [add(1, today)]
        case .week:
            var day = today
            while calendar.isDateInWeekend(day) { day = add(1, day) }
            var out: [Date] = []
            while !calendar.isDateInWeekend(day) { out.append(day); day = add(1, day) }
            return out
        }
    }

    /// Free slots of at least `minimum` minutes between `from` and `to` (hours: 9, 17.5) on `day`, from now on.
    static func freeSlots(busy: [Busy], day: Date, from: Double, to: Double, minimum: Double, now: Date, calendar: Calendar) -> [Busy] {
        let dayStart = calendar.startOfDay(for: day)
        var start = dayStart.addingTimeInterval(from * 3600)
        let end = dayStart.addingTimeInterval(to * 3600)
        if now > start {
            // From the next quarter hour.
            let q = 15.0 * 60
            start = max(start, Date(timeIntervalSinceReferenceDate: (now.timeIntervalSinceReferenceDate / q).rounded(.up) * q))
        }
        guard end > start else { return [] }
        var slots: [Busy] = []
        var cursor = start
        for b in busy.filter({ $0.end > start && $0.start < end }).sorted(by: { $0.start < $1.start }) {
            if b.start > cursor { slots.append(Busy(start: cursor, end: min(b.start, end))) }
            cursor = max(cursor, b.end)
            if cursor >= end { break }
        }
        if cursor < end { slots.append(Busy(start: cursor, end: end)) }
        return slots.filter { $0.end.timeIntervalSince($0.start) >= minimum * 60 }
    }

    /// One line per day ("Thu, Oct 8: 9:00 AM – 12:00 PM, 1:00 – 5:00 PM"), then the time zone.
    static func text(_ days: [(day: Date, slots: [Busy])], locale: Locale = .current, timeZone: TimeZone = .current, calendar: Calendar = .current) -> String {
        var cal = calendar
        cal.timeZone = timeZone
        let dayStyle = Date.FormatStyle(locale: locale, calendar: cal, timeZone: timeZone).weekday(.abbreviated).month(.abbreviated).day()
        let time = Date.IntervalFormatStyle(date: .omitted, time: .shortened, locale: locale, calendar: cal, timeZone: timeZone)
        var lines = days.map { d in
            d.day.formatted(dayStyle) + ": " + (d.slots.isEmpty ? "no free time" : d.slots.map { ($0.start..<$0.end).formatted(time) }.joined(separator: ", "))
        }
        let zone = timeZone.abbreviation(for: days.first?.day ?? Date()) ?? timeZone.identifier
        lines.append("(times in \(zone))")
        return lines.joined(separator: "\n")
    }
}
