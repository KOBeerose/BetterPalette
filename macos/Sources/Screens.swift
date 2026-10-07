// Two screen helpers:
// - Display resolution: every mode of each display (HiDPI and refresh rate shown), switch with ↵.
// - Screenshot search: the pictures in your screenshot folder (and the extra folders from Settings),
//   searchable by name, date and the text in them (Vision OCR in the background, newest first, kept
//   in memory only: screenshots can hold anything, so their text is never written to disk), with
//   name: text: date: filters; shown as a grid of thumbnails (Palette.swift, TileGrid.swift). Paste
//   Latest Screenshot reads the newest one. Ported from the Windows build's Screenshots.cs (ROADMAP 5.24).

import AppKit
import ImageIO

enum DisplayModes {
    struct Option {
        let display: CGDirectDisplayID
        let displayName: String
        let mode: CGDisplayMode
        var label: String { "\(mode.width) × \(mode.height)" }
        var detail: String {
            let hidpi = mode.pixelWidth > mode.width ? "HiDPI" : "native pixels"
            let hz = mode.refreshRate > 0 ? " · \(Int(mode.refreshRate.rounded())) Hz" : ""
            return "\(displayName) · \(hidpi)\(hz)"
        }
        var isCurrent: Bool { CGDisplayCopyDisplayMode(display).map { $0.ioDisplayModeID == mode.ioDisplayModeID } ?? false }
    }

    static func options() -> [Option] {
        var count: UInt32 = 0
        CGGetActiveDisplayList(0, nil, &count)
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        CGGetActiveDisplayList(count, &ids, &count)
        var out: [Option] = []
        for id in ids {
            let name = NSScreen.screens.first { ($0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value == id }?.localizedName ?? "Display"
            let modes = (CGDisplayCopyAllDisplayModes(id, [kCGDisplayShowDuplicateLowResolutionModes: true] as CFDictionary) as? [CGDisplayMode]) ?? []
            var seen = Set<String>()
            let usable = modes.filter { $0.isUsableForDesktopGUI() }
                .sorted { ($0.width, $0.pixelWidth, $0.refreshRate) > ($1.width, $1.pixelWidth, $1.refreshRate) }
            // One entry per resolution (HiDPI or not): the highest refresh rate, or the current mode if it's that size.
            let current = CGDisplayCopyDisplayMode(id)
            let ordered = usable.sorted { a, b in
                let ac = a.ioDisplayModeID == current?.ioDisplayModeID, bc = b.ioDisplayModeID == current?.ioDisplayModeID
                return ac != bc ? ac : a.refreshRate > b.refreshRate
            }
            var picked: [CGDisplayMode] = []
            for m in ordered where seen.insert("\(m.width)x\(m.height)-\(m.pixelWidth > m.width)").inserted { picked.append(m) }
            picked.sort { ($0.width, $0.pixelWidth) > ($1.width, $1.pixelWidth) }
            for m in picked {
                out.append(Option(display: id, displayName: name, mode: m))
            }
        }
        return out
    }

    /// Stable id for a display across reboots (CGDirectDisplayID can change).
    static func uuid(_ id: CGDirectDisplayID) -> String {
        guard let u = CGDisplayCreateUUIDFromDisplayID(id)?.takeRetainedValue() else { return "\(id)" }
        return CFUUIDCreateString(nil, u) as String
    }

    /// The current mode of every display, as a preset (display uuid → ioDisplayModeID).
    static func currentPreset() -> [String: Int32] {
        var out: [String: Int32] = [:]
        for o in options() where o.isCurrent { out[uuid(o.display)] = o.mode.ioDisplayModeID }
        return out
    }

    /// Applies a saved preset to the displays that are connected; returns how many changed.
    static func apply(preset: [String: Int32]) -> Int {
        var count: UInt32 = 0
        CGGetActiveDisplayList(0, nil, &count)
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        CGGetActiveDisplayList(count, &ids, &count)
        var config: CGDisplayConfigRef?
        guard CGBeginDisplayConfiguration(&config) == .success else { return 0 }
        var changed = 0
        for id in ids {
            guard let want = preset[uuid(id)],
                  let mode = (CGDisplayCopyAllDisplayModes(id, [kCGDisplayShowDuplicateLowResolutionModes: true] as CFDictionary) as? [CGDisplayMode])?.first(where: { $0.ioDisplayModeID == want })
            else { continue }
            CGConfigureDisplayWithDisplayMode(config, id, mode, nil)
            changed += 1
        }
        guard changed > 0, CGCompleteDisplayConfiguration(config, .permanently) == .success else { CGCancelDisplayConfiguration(config); return 0 }
        return changed
    }

    static func apply(_ o: Option) -> Bool {
        var config: CGDisplayConfigRef?
        guard CGBeginDisplayConfiguration(&config) == .success else { return false }
        CGConfigureDisplayWithDisplayMode(config, o.display, o.mode, nil)
        return CGCompleteDisplayConfiguration(config, .permanently) == .success
    }
}

final class Screenshots {
    static let shared = Screenshots()

    struct Shot {
        let url: URL
        let date: Date
        /// Made once at scan time: the name and the date written out in full ("saturday, october 3, 2026"),
        /// lower-cased for search, and the tile's line under the name ("Today at 8:15 AM").
        let nameKey: String
        let dateKey: String
        let label: String

        init(url: URL, date: Date, locale: Locale = .current, now: Date = Date()) {
            self.url = url
            self.date = date
            nameKey = url.lastPathComponent.lowercased(with: locale)
            dateKey = Screenshots.fullDate(date, locale).lowercased(with: locale)
            let cal = Calendar.current
            let time = date.formatted(date: .omitted, time: .shortened)
            label = cal.isDate(date, inSameDayAs: now) ? "Today at \(time)"
                : cal.isDate(date, inSameDayAs: now.addingTimeInterval(-86400)) ? "Yesterday at \(time)"
                : date.formatted(date: .abbreviated, time: .shortened)
        }

        var name: String { url.lastPathComponent }
    }

    private(set) var shots: [Shot] = []
    private(set) var scanned = false
    private var text: [String: String] = [:] // path → OCR, this session only
    private var lowered: [String: String] = [:] // the same, lower-cased once for search
    private var running = false
    private var scanning = false
    private var frozen = false
    /// After the scan, and every few pictures read.
    var onProgress: () -> Void = {}
    /// Test runs read these folders only (fixtures they made), never your screenshots.
    var testFolders: [URL] = []

    private static let pictures: Set<String> = ["png", "jpg", "jpeg", "heic", "heif", "gif", "tiff", "tif", "bmp", "webp"]

    /// Where macOS saves screenshots (Screenshot.app → Options → Save to), the Desktop by default.
    static var systemFolder: URL {
        let custom = UserDefaults(suiteName: "com.apple.screencapture")?.string(forKey: "location")
        return custom.map { URL(fileURLWithPath: ($0 as NSString).expandingTildeInPath) }
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Desktop")
    }

    /// The system folder, then the extra ones from Settings (CleanShot's, Shottr's, a shared folder…), with
    /// ~ expanded; relative paths and duplicates (case-insensitive, as APFS is) dropped.
    static func folders(_ s: SettingsData, system: URL = systemFolder) -> [URL] {
        var out = [system.standardizedFileURL]
        for raw in s.screenshotFolders {
            let path = (raw.trimmingCharacters(in: .whitespacesAndNewlines) as NSString).expandingTildeInPath
            guard path.hasPrefix("/") else { continue }
            let url = URL(fileURLWithPath: path, isDirectory: true).standardizedFileURL
            if !out.contains(where: { $0.path.lowercased() == url.path.lowercased() }) { out.append(url) }
        }
        return out
    }

    /// The folders this run reads: the fixtures in a test run, else the system folder and Settings' extras.
    var currentFolders: [URL] { Settings.isTestRun ? testFolders : Self.folders(Settings.shared.data) }

    var pending: Int { shots.filter { text[$0.url.path] == nil }.count }
    func textOf(_ path: String) -> String? { text[path] }

    /// Rescans the folders off the main thread (the last list stays meanwhile), then reads the new ones' text.
    func refresh() {
        guard !frozen, !scanning else { return }
        scanning = true
        let folders = currentFolders, systemFiltered = !Settings.isTestRun
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let found = Self.scan(folders, filterFirst: systemFiltered)
            DispatchQueue.main.async {
                guard let self else { return }
                self.scanning = false
                self.shots = found
                self.scanned = true
                self.onProgress()
                self.readText()
            }
        }
    }

    /// The pictures in `folders`, newest first, 400 at most. The first folder is macOS's, often the Desktop:
    /// there only files named like screenshots count (`filterFirst`); extra folders are taken whole.
    static func scan(_ folders: [URL], filterFirst: Bool = true) -> [Shot] {
        let fm = FileManager.default
        var all: [Shot] = []
        let now = Date()
        for (i, folder) in folders.enumerated() {
            let names = (try? fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.contentModificationDateKey], options: [.skipsHiddenFiles])) ?? []
            all += names.filter { url in
                guard pictures.contains(url.pathExtension.lowercased()) else { return false }
                guard i == 0 && filterFirst else { return true }
                let n = url.lastPathComponent
                return n.hasPrefix("Screenshot") || n.hasPrefix("Screen Shot") || n.hasPrefix("CleanShot") || n.hasPrefix("Capture")
            }
            .map { Shot(url: $0, date: (try? $0.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate ?? .distantPast, now: now) }
        }
        return Array(all.sorted { $0.date > $1.date }.prefix(400))
    }

    /// OCR of the pictures not read yet, newest first, on a background queue; onProgress every 8.
    private func readText() {
        guard !running else { return }
        let todo = shots.filter { text[$0.url.path] == nil }.map(\.url)
        guard !todo.isEmpty else { return }
        running = true
        DispatchQueue.global(qos: .utility).async { [weak self] in
            for (i, url) in todo.enumerated() {
                let found = autoreleasepool { ImageText.cgImage(file: url).map { ImageText.analyze($0).text } ?? "" }
                DispatchQueue.main.async {
                    guard let self, !self.frozen else { return }
                    self.text[url.path] = found
                    self.lowered[url.path] = found.lowercased()
                    if i % 8 == 7 || i == todo.count - 1 { self.onProgress() }
                }
            }
            DispatchQueue.main.async { self?.running = false }
        }
    }

    /// The self-test's pictures and texts from now on (nothing is scanned or read).
    func useForTest(_ list: [Shot], texts: [String: String]) {
        frozen = true
        shots = list
        scanned = true
        text = texts
        lowered = texts.mapValues { $0.lowercased() }
    }

    func search(_ query: String, now: Date = Date()) -> [Shot] {
        let terms = Self.terms(query)
        guard !terms.isEmpty else { return shots }
        return shots.filter { Self.matches($0, text: lowered[$0.url.path] ?? "", terms: terms, now: now) }
    }

    // MARK: Filters

    /// The query as (field, lower-cased value) terms: `name:`, `text:` and `date:` in front of a word look
    /// only there; quotes keep words together (text:"total due"). A filter with nothing after it yet
    /// ("name:") is left out, so the grid doesn't empty while it's typed.
    static func terms(_ query: String, locale: Locale = .current) -> [(field: String?, value: String)] {
        let chars = Array(query)
        var out: [(field: String?, value: String)] = []
        var i = 0
        while i < chars.count {
            if chars[i].isWhitespace { i += 1; continue }
            var field: String?
            for f in ["name", "text", "date"] where field == nil && i + f.count < chars.count {
                if String(chars[i..<(i + f.count + 1)]).lowercased() == f + ":" { field = f; i += f.count + 1 }
            }
            var value: String
            if i < chars.count, chars[i] == "\"" || chars[i] == "“" {
                let close = chars[(i + 1)...].firstIndex { $0 == "\"" || $0 == "”" }
                value = String(chars[(i + 1)..<(close ?? chars.count)])
                i = (close ?? chars.count - 1) + 1
            } else {
                let start = i
                while i < chars.count, !chars[i].isWhitespace { i += 1 }
                value = String(chars[start..<i])
            }
            value = value.trimmingCharacters(in: .whitespaces).lowercased(with: locale)
            if !value.isEmpty { out.append((field, value)) }
        }
        return out
    }

    /// Every term must hold: in the name, the text, or the date written out (no field), or in its field.
    /// `recognized` is the OCR text, lower-cased.
    static func matches(_ s: Shot, text recognized: String, terms: [(field: String?, value: String)], now: Date = Date()) -> Bool {
        terms.allSatisfy { term in
            switch term.field {
            case "name": return s.nameKey.contains(term.value)
            case "text": return recognized.contains(term.value)
            case "date": return dateMatches(s, term.value, now: now)
            default: return s.nameKey.contains(term.value) || recognized.contains(term.value) || s.dateKey.contains(term.value)
            }
        }
    }

    /// date: today, yesterday, a year / year-month / year-month-day (2026, 2026-10, 2026-10-03), or part of
    /// the date written out ("october", "friday", "october 3" in quotes).
    private static func dateMatches(_ s: Shot, _ value: String, now: Date) -> Bool {
        let cal = Calendar.current
        if value == "today" { return cal.isDate(s.date, inSameDayAs: now) }
        if value == "yesterday" { return cal.date(byAdding: .day, value: -1, to: now).map { cal.isDate(s.date, inSameDayAs: $0) } ?? false }
        let parts = value.split(separator: "-", omittingEmptySubsequences: false)
        if parts.count <= 3, parts[0].count == 4, parts.allSatisfy({ (1...4).contains($0.count) && $0.allSatisfy(\.isASCII) && $0.allSatisfy(\.isNumber) }) {
            let n = parts.compactMap { Int($0) }
            let d = cal.dateComponents([.year, .month, .day], from: s.date)
            return n[0] == d.year && (n.count < 2 || n[1] == d.month) && (n.count < 3 || n[2] == d.day)
        }
        return s.dateKey.contains(value)
    }

    private static var fullDates: [String: DateFormatter] = [:]
    private static let fullDatesLock = NSLock()

    /// "Saturday, October 3, 2026" in `locale` (scans run off the main thread: the formatters are shared under a lock).
    static func fullDate(_ date: Date, _ locale: Locale) -> String {
        fullDatesLock.lock()
        defer { fullDatesLock.unlock() }
        let f = fullDates[locale.identifier] ?? {
            let f = DateFormatter()
            f.locale = locale
            f.dateStyle = .full
            f.timeStyle = .none
            fullDates[locale.identifier] = f
            return f
        }()
        return f.string(from: date)
    }

    // MARK: Pictures

    /// A picture file as PNG bytes for the clipboard (PNGs as they are, anything else re-encoded). Off the main thread.
    static func png(_ url: URL) -> Data? {
        if url.pathExtension.lowercased() == "png" { return try? Data(contentsOf: url) }
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil),
              let cg = CGImageSourceCreateImageAtIndex(src, 0, [kCGImageSourceShouldCache: false] as CFDictionary) else { return nil }
        let out = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(out, "public.png" as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(dest, cg, nil)
        return CGImageDestinationFinalize(dest) ? out as Data : nil
    }
}
