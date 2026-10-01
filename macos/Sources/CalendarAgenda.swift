// My Schedule: today's and tomorrow's events from the Calendar app's accounts (EventKit), with
// one-key Join for Zoom / Meet / Teams / Webex / Chime links found in the event. Asks for Calendar
// access only the first time the mode is opened; the empty-search "Next" row only appears once granted.

import AppKit
import EventKit

struct AgendaEvent {
    let id: String
    let title: String
    let start: Date
    let end: Date
    let allDay: Bool
    let calendar: String
    let color: NSColor
    let location: String
    let meetingURL: URL?
}

final class CalendarAgenda {
    static let shared = CalendarAgenda()
    private let store = EKEventStore()

    var authorized: Bool {
        let status = EKEventStore.authorizationStatus(for: .event)
        if #available(macOS 14.0, *) { return status == .fullAccess }
        return status.rawValue == 3 // .authorized before macOS 14
    }

    func requestAccess(_ done: @escaping (Bool) -> Void) {
        if #available(macOS 14.0, *) {
            store.requestFullAccessToEvents { granted, _ in DispatchQueue.main.async { done(granted) } }
        } else {
            store.requestAccess(to: .event) { granted, _ in DispatchQueue.main.async { done(granted) } }
        }
    }

    /// Events from now (minus 15 min, so a meeting you're late for is still there) to the end of tomorrow.
    func upcoming() -> [AgendaEvent] {
        guard authorized else { return [] }
        let cal = Calendar.current
        let start = Date().addingTimeInterval(-15 * 60)
        let end = cal.startOfDay(for: cal.date(byAdding: .day, value: 2, to: Date())!)
        let predicate = store.predicateForEvents(withStart: start, end: end, calendars: nil)
        return store.events(matching: predicate)
            .filter { $0.status != .canceled && !($0.isAllDay && $0.endDate < Date()) }
            .sorted { ($0.isAllDay ? 0 : 1, $0.startDate) < ($1.isAllDay ? 0 : 1, $1.startDate) }
            .map { e in
                AgendaEvent(id: e.eventIdentifier ?? UUID().uuidString, title: e.title ?? "Untitled", start: e.startDate, end: e.endDate,
                            allDay: e.isAllDay, calendar: e.calendar.title, color: e.calendar.color ?? .gray,
                            location: e.location ?? "", meetingURL: Self.meetingLink(e))
            }
    }

    /// The next timed event starting within `minutes` (or happening now), for the empty-search glance.
    func next(within minutes: Double = 120) -> AgendaEvent? {
        upcoming().first { !$0.allDay && $0.end > Date() && $0.start.timeIntervalSinceNow < minutes * 60 }
    }

    private static let meetingPattern = try! NSRegularExpression(pattern:
        #"https?://(?:[\w-]+\.)?(?:zoom\.us/(?:j|my|w)/[^\s<>"]+|meet\.google\.com/[a-z\-]+|teams\.microsoft\.com/l/meetup-join/[^\s<>"]+|[\w-]+\.webex\.com/[^\s<>"]+|chime\.aws/\d+|meet\.jit\.si/[^\s<>"]+)"#,
        options: .caseInsensitive)

    static func meetingLink(_ e: EKEvent) -> URL? {
        let haystacks = [e.url?.absoluteString, e.location, e.notes].compactMap { $0 }
        for text in haystacks {
            let range = NSRange(text.startIndex..., in: text)
            if let m = meetingPattern.firstMatch(in: text, range: range), let r = Range(m.range, in: text) {
                return URL(string: String(text[r]).trimmingCharacters(in: CharacterSet(charactersIn: ">).,")))
            }
        }
        return nil
    }

    static func timeLabel(_ e: AgendaEvent) -> String {
        if e.allDay { return "All day" }
        let f = Date.FormatStyle.dateTime.hour().minute()
        let now = Date()
        if e.start <= now && e.end > now { return "Now · until \(e.end.formatted(f))" }
        let mins = Int(e.start.timeIntervalSinceNow / 60)
        if mins >= 0 && mins < 60 { return "In \(max(1, mins)) min · \(e.start.formatted(f))" }
        return "\(e.start.formatted(f)) – \(e.end.formatted(f))"
    }

    static func openInCalendar(_ e: AgendaEvent) {
        // Calendar has no public per-event URL; open the app on that day.
        NSWorkspace.shared.open(URL(string: "ical://")!)
    }
}
