// My Schedule: today's and tomorrow's events from the Calendar app's accounts (EventKit), with one-key Join for
// meeting links from 20+ providers (CalendarActions.swift). Asks for Calendar access only the first time the
// mode is opened, or when you first create an event; the empty-search "Next" row only appears once granted.
// Calendars you switch off in Settings → Calendar (`hiddenCalendars`) are left out everywhere. Also here: the
// calendars list, events for Copy Availability, and saving a new event (ROADMAP 5.11). Test runs never touch
// the store: they get fixture calendars, and a create is recorded instead of saved.

import AppKit
import EventKit

struct AgendaEvent {
    /// Your answer to an invitation; `.none` when it isn't one (you organise it, or nobody's invited).
    enum Invitation { case none, pending, accepted, declined, tentative }

    let id: String
    let title: String
    let start: Date
    let end: Date
    let allDay: Bool
    let calendar: String
    let color: NSColor
    let location: String
    let meeting: MeetingLink?
    var invitation: Invitation = .none
    var meetingURL: URL? { meeting?.url }
}

/// A calendar for Settings and Create Event's choice.
struct CalendarInfo: Identifiable, Equatable {
    let id: String
    let title: String
    let account: String
    let color: NSColor
    let writable: Bool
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
    /// Test runs: what Create Event would have saved ("title|calendar id|start|end|all day").
    private(set) var createdInTest: [String] = []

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
        let hidden = Set(Settings.shared.data.hiddenCalendars)
        queue.async { [weak self] in
            guard let self else { return }
            let ok = Self.isAuthorized()
            let events = ok ? self.fetch(hidden: hidden) : []
            DispatchQueue.main.async {
                let changed = ok != self.authorized || events.map(\.id) != self.cached.map(\.id) || events.map(\.start) != self.cached.map(\.start)
                self.authorized = ok
                self.cached = events
                if changed { self.onUpdate() }
            }
        }
    }

    /// Full access (read and write: the agenda reads, Create Event writes). Only from something you did.
    func requestAccess(_ done: @escaping (Bool) -> Void) {
        guard !Settings.isTestRun else { done(false); return }
        let hidden = Set(Settings.shared.data.hiddenCalendars)
        queue.async { [weak self] in
            guard let self else { return }
            let finish: (Bool) -> Void = { granted in
                let events = granted ? self.fetch(hidden: hidden) : []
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
        let hidden = Set(Settings.shared.data.hiddenCalendars)
        let events = queue.sync { fetch(hidden: hidden) }
        cached = events
        return events
    }

    /// Queue only. The calendars you haven't switched off; nil when that's all of them.
    private func visibleCalendars(hidden: Set<String>) -> [EKCalendar]? {
        guard !hidden.isEmpty else { return nil }
        return store.calendars(for: .event).filter { !hidden.contains($0.calendarIdentifier) }
    }

    /// Queue only.
    private func fetch(hidden: Set<String>) -> [AgendaEvent] {
        let cal = Calendar.current
        let start = Date().addingTimeInterval(-15 * 60)
        let end = cal.startOfDay(for: cal.date(byAdding: .day, value: 2, to: Date())!)
        let calendars = visibleCalendars(hidden: hidden)
        if calendars?.isEmpty == true { return [] }
        let predicate = store.predicateForEvents(withStart: start, end: end, calendars: calendars)
        return store.events(matching: predicate)
            .filter { $0.status != .canceled && !($0.isAllDay && $0.endDate < Date()) }
            .sorted { ($0.isAllDay ? 0 : 1, $0.startDate) < ($1.isAllDay ? 0 : 1, $1.startDate) }
            .map { e in
                AgendaEvent(id: e.eventIdentifier ?? UUID().uuidString, title: e.title ?? "Untitled", start: e.startDate, end: e.endDate,
                            allDay: e.isAllDay, calendar: e.calendar.title, color: e.calendar.color ?? .gray,
                            location: e.location ?? "", meeting: Self.meetingLink(e), invitation: Self.invitation(e))
            }
    }

    static func meetingLink(_ e: EKEvent) -> MeetingLink? { MeetingLinks.find([e.url?.absoluteString, e.location, e.notes]) }

    /// Your own answer, when you're one of the attendees and not the organiser.
    private static func invitation(_ e: EKEvent) -> AgendaEvent.Invitation {
        guard let me = e.attendees?.first(where: \.isCurrentUser), e.organizer?.isCurrentUser != true else { return .none }
        switch me.participantStatus {
        case .pending, .unknown, .delegated: return .pending
        case .accepted: return .accepted
        case .declined: return .declined
        case .tentative: return .tentative
        default: return .none
        }
    }

    /// The next timed event starting within `minutes` (or happening now), for the empty-search glance.
    func next(within minutes: Double = 120) -> AgendaEvent? {
        cached.first { !$0.allDay && $0.end > Date() && $0.start.timeIntervalSinceNow < minutes * 60 && $0.invitation != .declined }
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

    /// Calendar shows the event itself (`ical://ekevent/<id>`, what Calendar's own links use); there you can
    /// answer an invitation too.
    static func openInCalendar(_ e: AgendaEvent) {
        let id = e.id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed.subtracting(CharacterSet(charactersIn: "/"))) ?? e.id
        NSWorkspace.shared.open(URL(string: "ical://ekevent/\(id)?method=show&options=more") ?? URL(string: "ical://")!)
    }

    // MARK: Calendars, availability, new events

    /// Every event calendar, by account then name (fixtures in test runs). `done` runs on the main queue.
    func calendars(_ done: @escaping ([CalendarInfo]) -> Void) {
        guard !Settings.isTestRun else { done(Self.fixtureCalendars); return }
        queue.async { [weak self] in
            guard let self else { return }
            let list = Self.isAuthorized() ? self.store.calendars(for: .event).map {
                CalendarInfo(id: $0.calendarIdentifier, title: $0.title, account: $0.source?.title ?? "", color: $0.color ?? .gray, writable: $0.allowsContentModifications)
            }.sorted { ($0.account.lowercased(), $0.title.lowercased()) < ($1.account.lowercased(), $1.title.lowercased()) } : []
            DispatchQueue.main.async { done(list) }
        }
    }

    /// Calendars to put a new event in, the one it goes to by default first (`newEventCalendar`, else Calendar's default).
    func writableCalendars(_ done: @escaping ([CalendarInfo]) -> Void) {
        let preferred = Settings.shared.data.newEventCalendar
        let defaultID: String? = Settings.isTestRun ? Self.fixtureCalendars.first?.id : nil
        guard !Settings.isTestRun else { done(Self.order(Self.fixtureCalendars.filter(\.writable), preferred: preferred, fallback: defaultID)); return }
        queue.async { [weak self] in
            guard let self else { return }
            let fallback = self.store.defaultCalendarForNewEvents?.calendarIdentifier
            DispatchQueue.main.async { self.calendars { done(Self.order($0.filter(\.writable), preferred: preferred, fallback: fallback)) } }
        }
    }

    private static func order(_ list: [CalendarInfo], preferred: String, fallback: String?) -> [CalendarInfo] {
        let first = list.first { $0.id == preferred } ?? list.first { $0.id == fallback }
        return (first.map { [$0] } ?? []) + list.filter { $0.id != first?.id }
    }

    /// The times you're busy between these dates in the calendars you haven't switched off: timed events and
    /// all-day ones marked busy, not those marked free, cancelled or declined. Main-queue callback.
    func busy(from start: Date, to end: Date, _ done: @escaping ([Availability.Busy]) -> Void) {
        guard !Settings.isTestRun, authorized else { done([]); return }
        let hidden = Set(Settings.shared.data.hiddenCalendars)
        queue.async { [weak self] in
            guard let self else { return }
            let calendars = self.visibleCalendars(hidden: hidden)
            let events = calendars?.isEmpty == true ? [] : self.store.events(matching: self.store.predicateForEvents(withStart: start, end: end, calendars: calendars))
            let list = events.filter { e in
                e.status != .canceled && e.availability != .free && Self.invitation(e) != .declined
                    && (!e.isAllDay || e.availability == .busy || e.availability == .unavailable)
            }.map { Availability.Busy(start: $0.startDate, end: $0.endDate) }
            DispatchQueue.main.async { done(list) }
        }
    }

    /// Saves a new event. Asks for access first if it hasn't been given (the only write; never in test runs,
    /// which record the event instead). Main-queue callback: the error to show, or nil.
    func create(_ draft: EventDraft, in calendarID: String, _ done: @escaping (String?) -> Void) {
        if Settings.isTestRun {
            let iso = ISO8601DateFormatter()
            createdInTest.append("\(draft.title)|\(calendarID)|\(iso.string(from: draft.start))|\(iso.string(from: draft.end))|\(draft.allDay)")
            done(nil)
            return
        }
        guard authorized else {
            requestAccess { granted in
                if granted { self.create(draft, in: calendarID, done) } else { done("BetterPalette needs Calendar access to add events (Privacy & Security → Calendars)") }
            }
            return
        }
        queue.async { [weak self] in
            guard let self else { return }
            let event = EKEvent(eventStore: self.store)
            event.title = draft.title
            event.startDate = draft.start
            event.endDate = draft.end
            event.isAllDay = draft.allDay
            event.calendar = self.store.calendar(withIdentifier: calendarID) ?? self.store.defaultCalendarForNewEvents
            var failure: String?
            do { try self.store.save(event, span: .thisEvent, commit: true) } catch { failure = "Couldn't add the event: \(error.localizedDescription)" }
            DispatchQueue.main.async { done(failure); if failure == nil { self.refresh() } }
        }
    }

    /// What test runs (and settings snapshots) show instead of your calendars.
    static let fixtureCalendars = [
        CalendarInfo(id: "fixture-work", title: "Work", account: "Exchange", color: .systemBlue, writable: true),
        CalendarInfo(id: "fixture-home", title: "Home", account: "iCloud", color: .systemGreen, writable: true),
        CalendarInfo(id: "fixture-holidays", title: "Holidays", account: "Other", color: .systemPurple, writable: false),
    ]
}
