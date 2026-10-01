// Two screen helpers:
// - Display resolution: every mode of each display (HiDPI and refresh rate shown), switch with ↵.
// - Screenshot search: the files in your screenshot folder, searchable by name, date and the text
//   in them (Vision OCR in the background, newest first, kept in memory only: screenshots can hold
//   anything, so their text is never written to disk).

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
    struct Shot { let url: URL; let date: Date }
    private(set) var shots: [Shot] = []
    private(set) var text: [String: String] = [:] // path → OCR, this session only
    private var running = false
    var onProgress: () -> Void = {}

    static var folder: URL {
        let custom = UserDefaults(suiteName: "com.apple.screencapture")?.string(forKey: "location")
        return custom.map { URL(fileURLWithPath: ($0 as NSString).expandingTildeInPath) }
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Desktop")
    }

    var pending: Int { shots.filter { text[$0.url.path] == nil }.count }

    /// Rescans the folder (cheap), then OCRs the new ones in the background.
    func refresh() {
        let fm = FileManager.default
        let names = (try? fm.contentsOfDirectory(at: Self.folder, includingPropertiesForKeys: [.contentModificationDateKey])) ?? []
        shots = names.filter { url in
            let n = url.lastPathComponent
            return ["png", "jpg", "jpeg", "heic"].contains(url.pathExtension.lowercased())
                && (n.hasPrefix("Screenshot") || n.hasPrefix("Screen Shot") || n.hasPrefix("CleanShot") || n.hasPrefix("Capture"))
        }
        .map { Shot(url: $0, date: (try? $0.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate ?? .distantPast) }
        .sorted { $0.date > $1.date }
        .prefix(400).map { $0 }
        guard !running else { return }
        let todo = shots.filter { text[$0.url.path] == nil }.map(\.url)
        guard !todo.isEmpty else { return }
        running = true
        DispatchQueue.global(qos: .utility).async { [weak self] in
            for (i, url) in todo.enumerated() {
                let found = autoreleasepool { ImageText.cgImage(file: url).map { ImageText.analyze($0).text } ?? "" }
                DispatchQueue.main.async {
                    self?.text[url.path] = found
                    if i % 8 == 7 || i == todo.count - 1 { self?.onProgress() }
                }
            }
            DispatchQueue.main.async { self?.running = false }
        }
    }

    func search(_ query: String) -> [Shot] {
        let words = query.lowercased().split(separator: " ")
        guard !words.isEmpty else { return shots }
        return shots.filter { s in
            let hay = (s.url.lastPathComponent + " " + (text[s.url.path] ?? "") + " " + s.date.formatted(date: .complete, time: .omitted)).lowercased()
            return words.allSatisfy { hay.contains($0) }
        }
    }

    private static var thumbs: [String: NSImage] = [:]
    /// A small thumbnail (ImageIO, ~ms), cached; only drawn rows ask for one.
    static func thumbnail(_ url: URL) -> NSImage? {
        if let t = thumbs[url.path] { return t }
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil),
              let cg = CGImageSourceCreateThumbnailAtIndex(src, 0, [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceThumbnailMaxPixelSize: 96] as CFDictionary)
        else { return nil }
        let image = NSImage(cgImage: cg, size: NSSize(width: 22, height: 22 * CGFloat(cg.height) / CGFloat(max(1, cg.width))))
        if thumbs.count > 300 { thumbs.removeAll() }
        thumbs[url.path] = image
        return image
    }
}
