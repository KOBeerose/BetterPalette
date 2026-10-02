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
    /// EventKit lives on its own queue: the store takes ~15 ms to create, the permission check is a
    /// synchronous XPC call (~50 ms) and a fetch is more. They used to run on every palette open.
    private let queue = DispatchQueue(label: "dev.kobetools.betterpalette.calendar", qos: .userInitiated)
    private lazy var store = EKEventStore() // queue only

    /// Main thread. Cached; refreshed in the background (launch, each open, calendar changes).
    private(set) var authorized = false
    private(set) var cached: [AgendaEvent] = []
    /// Called on the main queue when the cached events or the permission changed.
    var onUpdate: () -> Void = {}
    private var observing = false

    private static func isAuthorized() -> Bool {
        let status = EKEventStore.authorizationStatus(for: .event)
        if #available(macOS 14.0, *) { return status == .fullAccess }
        return status.rawValue == 3 // .authorized before macOS 14
    }

    /// Re-reads the permission and the next two days of events off the main thread.
    func refresh() {
        if !observing {
            observing = true
            NotificationCenter.default.addObserver(forName: .EKEventStoreChanged, object: nil, queue: .main) { [weak self] _ in self?.refresh() }
        }
        queue.async { [weak self] in
            guard let self else { return }
            let ok = Self.isAuthorized()
            let events = ok ? self.fetch() : []
            DispatchQueue.main.async {
                let changed = ok != self.authorized || events.map(\.id) != self.cached.map(\.id) || events.map(\.start) != self.cached.map(\.start)
                self.authorized = ok
                self.cached = events
                if changed { self.onUpdate() }
            }
        }
    }

    func requestAccess(_ done: @escaping (Bool) -> Void) {
        queue.async { [weak self] in
            guard let self else { return }
            let finish: (Bool) -> Void = { granted in
                let events = granted ? self.fetch() : []
                DispatchQueue.main.async { self.authorized = granted; self.cached = events; done(granted) }
            }
            if #available(macOS 14.0, *) {
                self.store.requestFullAccessToEvents { granted, _ in self.queue.async { finish(granted) } }
            } else {
                self.store.requestAccess(to: .event) { granted, _ in self.queue.async { finish(granted) } }
            }
        }
    }

    /// Events from now (minus 15 min, so a meeting you're late for is still there) to the end of tomorrow.
    /// Blocks until a fresh fetch is done (the My Schedule mode); the root glance uses `cached`.
    func upcoming() -> [AgendaEvent] {
        guard authorized else { return [] }
        let events = queue.sync { fetch() }
        cached = events
        return events
    }

    /// Queue only.
    private func fetch() -> [AgendaEvent] {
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
        cached.first { !$0.allDay && $0.end > Date() && $0.start.timeIntervalSinceNow < minutes * 60 }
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
