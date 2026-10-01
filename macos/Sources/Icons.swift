// Icons, cached at display size (app icons carry reps up to 1024 px).

import AppKit

enum Icons {
    private static var cache: [String: NSImage] = [:]
    static let size: CGFloat = 24

    static func forHit(_ hit: Hit) -> NSImage? {
        switch hit.kind {
        case .app: return file(hit.action)
        case .setting: return file("/System/Applications/System Settings.app")
        case .bang, .quicklink: return symbol("arrow.up.forward.square")
        case .url: return symbol("globe")
        case .calc: return symbol("equal.square")
        case .convert: return symbol("arrow.left.arrow.right.square")
        case .web: return symbol("magnifyingglass")
        case .command:
            if hit.action.hasPrefix("ext:") { return ExtensionRegistry.icon(for: hit.action) }
            if hit.action.hasPrefix("cmd:files") { return symbol("doc.text.magnifyingglass") }
            if hit.action.hasPrefix("cmd:ai") { return symbol("sparkles") }
            if hit.action.hasPrefix("aicmd:") { return symbol(Settings.shared.data.aiCommands.first { "aicmd:" + $0.id.uuidString == hit.action }?.symbol ?? "sparkles") }
            switch hit.action {
            case "cmd:clipboard": return symbol("list.clipboard")
            case "cmd:emoji": return symbol("face.smiling")
            case "cmd:snippets": return symbol("text.quote")
            case "cmd:menu": return symbol("filemenu.and.selection")
            case "cmd:calendar": return symbol("calendar")
            case "cmd:confetti": return symbol("party.popper")
            case "cmd:running": return symbol("square.stack.3d.up")
            case "cmd:logos": return symbol("seal")
            case "cmd:files": return symbol("doc.text.magnifyingglass")
            case "cmd:settings": return symbol("gearshape")
            case "cmd:quit": return symbol("power")
            default: return symbol("arrow.clockwise")
            }
        case .window:
            let map = ["left": "rectangle.lefthalf.filled", "right": "rectangle.righthalf.filled", "top": "rectangle.tophalf.filled",
                       "bottom": "rectangle.bottomhalf.filled", "maximize": "rectangle.fill", "almost": "rectangle.inset.filled", "center": "rectangle.center.inset.filled"]
            return symbol(map[String(hit.action.dropFirst(7))] ?? "macwindow")
        case .glance: return symbol("clock")
        case .file: return file(hit.action)
        case .snippet: return symbol("text.quote")
        case .system: return symbol(SystemCommands.all.first { "sys:" + $0.id == hit.action }?.symbol ?? "gearshape.2")
        case .emoji, .clipboard, .logo: return nil
        }
    }

    /// The icon of an app by bundle ID (clipboard sources), cached; nil if it isn't installed.
    static func app(bundleID: String) -> NSImage? {
        guard !bundleID.isEmpty else { return nil }
        let key = "bundle:" + bundleID
        if let hit = cache[key] { return hit }
        guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return nil }
        let image = file(url.path)
        cache[key] = image
        return image
    }

    /// Renders app icons off the main thread after launch, so the first keystroke that shows an app
    /// never pays for its icon (measured: up to 60 ms for a letter matching many apps).
    static func prewarm(_ paths: [String]) {
        let pending = paths.filter { cache[$0] == nil }
        guard !pending.isEmpty else { return }
        DispatchQueue.global(qos: .utility).async {
            var rendered: [(String, NSImage)] = []
            for path in pending { autoreleasepool { rendered.append((path, thumbnail(NSWorkspace.shared.icon(forFile: path)))) } }
            DispatchQueue.main.async { for (p, i) in rendered where cache[p] == nil { cache[p] = i } }
        }
    }

    static func file(_ path: String) -> NSImage {
        if let hit = cache[path] { return hit }
        let image = thumbnail(NSWorkspace.shared.icon(forFile: path))
        cache[path] = image
        return image
    }

    static func symbol(_ name: String) -> NSImage? {
        let key = "sf:" + name
        if let hit = cache[key] { return hit }
        let config = NSImage.SymbolConfiguration(pointSize: 16, weight: .regular)
        let image = NSImage(systemSymbolName: name, accessibilityDescription: nil)?.withSymbolConfiguration(config)
        image?.isTemplate = true
        cache[key] = image.map(tinted)
        return cache[key]
    }

    /// simple-icons SVGs are single black paths: render them in the brand colour.
    private static var logoPending = Set<String>()
    private static let logoQueue = DispatchQueue(label: "dev.kobetools.betterpalette.logos", qos: .userInitiated)

    /// A list-sized logo as a ready bitmap, or nil while it renders in the background (`ready` redraws).
    /// SVG images re-render on every draw, so scrolling thousands of them must never touch the SVG.
    static func logoThumbnail(slug: String, hex: String, ready: @escaping () -> Void) -> NSImage? {
        let key = "logothumb:\(slug)"
        if let hit = cache[key] { return hit }
        guard logoPending.insert(key).inserted else { return nil }
        let scale = NSScreen.main?.backingScaleFactor ?? 2
        logoQueue.async {
            let image = autoreleasepool { () -> NSImage? in
                guard let svg = Providers.logoSVG(slug), let base = NSImage(data: Data(svg.utf8)) else { return nil }
                let color = NSColor(hex: hex) ?? .white
                let visible = color.brightnessComponentSafe < 0.2 ? NSColor.white : color
                let px = Int(size * scale)
                guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true,
                                                 isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
                      let ctx = NSGraphicsContext(bitmapImageRep: rep) else { return nil }
                rep.size = NSSize(width: size, height: size)
                NSGraphicsContext.saveGraphicsState()
                NSGraphicsContext.current = ctx
                let rect = NSRect(x: 0, y: 0, width: size, height: size)
                base.draw(in: rect)
                visible.set()
                rect.fill(using: .sourceAtop)
                NSGraphicsContext.restoreGraphicsState()
                let out = NSImage(size: rect.size)
                out.addRepresentation(rep)
                return out
            }
            DispatchQueue.main.async {
                logoPending.remove(key)
                if let image { cache[key] = image; ready() }
            }
        }
        return nil
    }

    static func logo(slug: String, hex: String, points: CGFloat = size) -> NSImage? {
        let key = "logo:\(slug):\(points)"
        if let hit = cache[key] { return hit }
        guard let svg = Providers.logoSVG(slug), let base = NSImage(data: Data(svg.utf8)) else { return nil }
        let color = NSColor(hex: hex) ?? .labelColor
        // Very dark brand colours vanish on a dark panel; fall back to the label colour.
        let visible = color.brightnessComponentSafe < 0.2 ? NSColor.labelColor : color
        let image = NSImage(size: NSSize(width: points, height: points), flipped: false) { rect in
            base.draw(in: rect)
            visible.set()
            rect.fill(using: .sourceAtop)
            return true
        }
        // Rasterise once: an SVG-backed image re-renders on every draw.
        let bitmap = thumbnail(image, points: points)
        cache[key] = bitmap
        return bitmap
    }

    static func thumbnail(_ image: NSImage, points: CGFloat = size) -> NSImage {
        let scale = NSScreen.main?.backingScaleFactor ?? 2
        let pixels = Int(points * scale)
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels, bitsPerSample: 8, samplesPerPixel: 4,
                                         hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return image }
        rep.size = NSSize(width: points, height: points)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        image.draw(in: NSRect(x: 0, y: 0, width: points, height: points))
        NSGraphicsContext.restoreGraphicsState()
        let small = NSImage(size: rep.size)
        small.addRepresentation(rep)
        return small
    }

    /// Template symbols drawn with draw(in:) ignore the current text colour; bake in secondaryLabelColor.
    private static func tinted(_ symbol: NSImage) -> NSImage {
        NSImage(size: NSSize(width: size, height: size), flipped: false) { rect in
            let s = symbol.size
            let target = NSRect(x: rect.midX - s.width / 2, y: rect.midY - s.height / 2, width: s.width, height: s.height)
            symbol.draw(in: target)
            NSColor.secondaryLabelColor.set()
            target.fill(using: .sourceAtop)
            return true
        }
    }
}

extension NSColor {
    convenience init?(hex: String) {
        var s = hex.trimmingCharacters(in: .whitespaces)
        if s.hasPrefix("#") { s.removeFirst() }
        if s.count == 3 { s = s.map { "\($0)\($0)" }.joined() }
        guard s.count == 6, let v = Int(s, radix: 16) else { return nil }
        self.init(srgbRed: CGFloat((v >> 16) & 0xFF) / 255, green: CGFloat((v >> 8) & 0xFF) / 255, blue: CGFloat(v & 0xFF) / 255, alpha: 1)
    }

    var brightnessComponentSafe: CGFloat { usingColorSpace(.sRGB)?.brightnessComponent ?? 1 }
}
