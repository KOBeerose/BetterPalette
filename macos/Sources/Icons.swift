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
            if hit.action == "cmd:ai-chats" { return symbol("bubble.left.and.bubble.right") }
            if hit.action == "cmd:aicmd-create" { return symbol("plus.bubble") }
            if hit.action.hasPrefix("cmd:translate") { return symbol("character.bubble") }
            if hit.action.hasPrefix("cmd:ai") { return symbol("sparkles") }
            if hit.action.hasPrefix("aicmd:") { return symbol(Settings.shared.data.aiCommands.first { "aicmd:" + $0.id.uuidString == hit.action }?.symbol ?? "sparkles") }
            switch hit.action {
            case "cmd:clipboard": return symbol("list.clipboard")
            case "cmd:quicklink-tab": return symbol("link.badge.plus")
            case "cmd:emoji": return symbol("face.smiling")
            case "cmd:snippets": return symbol("text.quote")
            case "cmd:menu": return symbol("filemenu.and.selection")
            case "cmd:calendar": return symbol("calendar")
            case "cmd:confetti": return symbol("party.popper")
            case "cmd:running": return symbol("square.stack.3d.up")
            case "cmd:windows": return symbol("macwindow.on.rectangle")
            case "cmd:logos": return symbol("seal")
            case "cmd:screenshots": return symbol("camera.viewfinder")
            case "cmd:paste-screenshot": return symbol("photo.on.rectangle")
            case "cmd:files": return symbol("doc.text.magnifyingglass")
            case "cmd:settings": return symbol("gearshape")
            case "cmd:store": return symbol("bag")
            case "cmd:quit": return symbol("power")
            case "cmd:reset-history": return symbol("clock.arrow.circlepath")
            default: return symbol("arrow.clockwise")
            }
        case .window:
            let map = ["left": "rectangle.lefthalf.filled", "right": "rectangle.righthalf.filled", "top": "rectangle.tophalf.filled",
                       "bottom": "rectangle.bottomhalf.filled", "maximize": "rectangle.fill", "almost": "rectangle.inset.filled", "center": "rectangle.center.inset.filled",
                       "restore": "arrow.uturn.backward.square", "fullscreen": "arrow.up.left.and.arrow.down.right", "prevdisplay": "rectangle.on.rectangle"]
            return symbol(map[String(hit.action.dropFirst(7))] ?? "macwindow")
        case .glance: return symbol("clock")
        case .file: return file(hit.action)
        case .snippet: return symbol("text.quote")
        case .system: return symbol(SystemCommands.symbol(forAction: hit.action))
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

    /// Bitmaps drawn every frame must already be decoded, in the display's colour space and in the
    /// pixel format Core Animation uses (BGRA): a PNG straight from ImageIO is otherwise inflated and
    /// colour-converted again on every draw (most of a scrolling frame in svgl's grid).
    static func displaySpace() -> CGColorSpace {
        NSScreen.main?.colorSpace?.cgColorSpace ?? CGColorSpace(name: CGColorSpace.sRGB)!
    }

    static func bitmapContext(width: Int, height: Int, space: CGColorSpace) -> CGContext? {
        CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                  bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
    }

    static func drawReady(_ image: CGImage, space: CGColorSpace) -> CGImage? {
        guard let ctx = bitmapContext(width: image.width, height: image.height, space: space) else { return nil }
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        return ctx.makeImage()
    }

    static func loadPNG(_ url: URL, space: CGColorSpace) -> CGImage? {
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil), let cg = CGImageSourceCreateImageAtIndex(src, 0, nil) else { return nil }
        return drawReady(cg, space: space)
    }

    static func savePNG(_ image: CGImage, to url: URL) {
        guard let dest = CGImageDestinationCreateWithURL(url as CFURL, "public.png" as CFString, 1, nil) else { return }
        CGImageDestinationAddImage(dest, image, nil)
        CGImageDestinationFinalize(dest)
    }

    /// simple-icons SVGs are single black paths: render them in the brand colour.
    /// Thumbnails render off the main thread, newest request first: scrolling fast through 3,400 logos
    /// leaves a backlog, and the rows on screen now matter more than the ones scrolled past (those are
    /// dropped and asked for again if they're drawn again). Each one is also kept as a small PNG in
    /// Caches, so later they load in ~0.1 ms, on the spot, instead of popping in. In memory they're an
    /// LRU capped at 24 MB: the Brand Icons grid draws them about 64 points wide, and 3,400 of those
    /// scrolled past would be 200 MB.
    private static var logoThumbs: [String: NSImage] = [:]
    private static var logoUse: [String: (bytes: Int, used: UInt64)] = [:]
    private static var logoBytes = 0, logoClock: UInt64 = 0
    static let logoBudget = 24 << 20
    /// Logos in memory and their bytes (self-test).
    static var logoCacheState: (count: Int, bytes: Int) { (logoThumbs.count, logoBytes) }
    private static var logoWanted: [(slug: String, hex: String, points: CGFloat, ready: () -> Void)] = []
    private static var logoRunning = 0
    private static let logoQueue = DispatchQueue(label: "dev.kobetools.betterpalette.logos", qos: .userInitiated, attributes: .concurrent)
    private static let logoDir: URL = {
        let d = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appendingPathComponent("BetterPalette/logo-thumbs")
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }()
    private static var syncUntil: CFTimeInterval = 0
    private static var syncArmed = false

    /// Up to 3 ms of on-the-spot PNG loads per main-queue turn.
    private static func syncBudgetLeft() -> Bool {
        let now = CACurrentMediaTime()
        if !syncArmed {
            syncArmed = true
            syncUntil = now + 0.003
            DispatchQueue.main.async { syncArmed = false }
        }
        return now < syncUntil
    }

    static var renderLogosInline = false

    /// Memory while hidden matters more than a few PNG reads on the next open.
    static func dropLogoThumbnails() { logoThumbs.removeAll(); logoUse.removeAll(); logoBytes = 0; logoWanted.removeAll() }

    private static func keepLogo(_ key: String, _ image: NSImage) {
        let scale = NSScreen.main?.backingScaleFactor ?? 2
        let bytes = Int(image.size.width * scale) * Int(image.size.height * scale) * 4
        logoClock += 1
        if let old = logoUse[key] { logoBytes -= old.bytes }
        logoThumbs[key] = image
        logoUse[key] = (bytes, logoClock)
        logoBytes += bytes
        guard logoBytes > logoBudget else { return }
        // Down to three quarters, least recently drawn first: an eviction every few hundred logos, not every one.
        for (k, v) in logoUse.sorted(by: { $0.value.used < $1.value.used }) where logoBytes > logoBudget * 3 / 4 && k != key {
            logoThumbs[k] = nil
            logoUse[k] = nil
            logoBytes -= v.bytes
        }
    }

    /// A logo as a ready bitmap, or nil while it renders in the background (`ready` redraws).
    /// SVG images re-render on every draw, so scrolling thousands of them must never touch the SVG.
    static func logoThumbnail(slug: String, hex: String, points: CGFloat = size, ready: @escaping () -> Void) -> NSImage? {
        let key = "\(slug)@\(Int(points))"
        if let hit = logoThumbs[key] { logoClock += 1; logoUse[key]?.used = logoClock; return hit }
        if syncBudgetLeft(), let img = logoPNG(slug, points) { keepLogo(key, img); return img }
        if renderLogosInline { // snapshots draw in one go, with no run loop turn for the background work to land
            let image = renderLogo(slug: slug, hex: hex, points: points, scale: NSScreen.main?.backingScaleFactor ?? 2, space: displaySpace(), saveTo: logoFile(slug, points))
            if let image { keepLogo(key, image) }
            return image
        }
        logoWanted.removeAll { $0.slug == slug && $0.points == points }
        logoWanted.append((slug, hex, points, ready))
        if logoWanted.count > 48 { logoWanted.removeFirst(logoWanted.count - 48) }
        pumpLogos()
        return nil
    }

    private static func logoFile(_ slug: String, _ points: CGFloat) -> URL {
        logoDir.appendingPathComponent("\(slug)@\(Int(points * (NSScreen.main?.backingScaleFactor ?? 2))).png")
    }

    private static func logoPNG(_ slug: String, _ points: CGFloat) -> NSImage? {
        guard let cg = loadPNG(logoFile(slug, points), space: displaySpace()) else { return nil }
        return NSImage(cgImage: cg, size: NSSize(width: points, height: points))
    }

    private static func pumpLogos() {
        while logoRunning < 2, let job = logoWanted.popLast() {
            let key = "\(job.slug)@\(Int(job.points))"
            if logoThumbs[key] != nil { continue }
            logoRunning += 1
            let scale = NSScreen.main?.backingScaleFactor ?? 2
            let file = logoFile(job.slug, job.points)
            let space = displaySpace()
            logoQueue.async {
                let image = autoreleasepool { renderLogo(slug: job.slug, hex: job.hex, points: job.points, scale: scale, space: space, saveTo: file) }
                DispatchQueue.main.async {
                    logoRunning -= 1
                    if let image { keepLogo(key, image); job.ready() }
                    pumpLogos()
                }
            }
        }
    }

    private static func renderLogo(slug: String, hex: String, points: CGFloat, scale: CGFloat, space: CGColorSpace, saveTo file: URL) -> NSImage? {
        guard let svg = Providers.logoSVG(slug), let base = NSImage(data: Data(svg.utf8)) else { return nil }
        let color = NSColor(hex: hex) ?? .white
        let visible = color.brightnessComponentSafe < 0.2 ? NSColor.white : color
        let px = Int(points * scale)
        guard let ctx = bitmapContext(width: px, height: px, space: space) else { return nil }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: false)
        let rect = NSRect(x: 0, y: 0, width: px, height: px)
        base.draw(in: rect)
        visible.set()
        rect.fill(using: .sourceAtop)
        NSGraphicsContext.restoreGraphicsState()
        guard let cg = ctx.makeImage() else { return nil }
        savePNG(cg, to: file)
        return NSImage(cgImage: cg, size: NSSize(width: points, height: points))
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

    private static var imageFiles: [String: NSImage] = [:]
    private static var imageFilesAsked: Set<String> = []

    /// An image file at row size (a quicklink's own icon): decoded off the main thread the first time, so
    /// nil until then (and for a file that can't be read, which isn't retried); `loaded` redraws the list.
    static func imageFile(_ path: String, loaded: @escaping () -> Void) -> NSImage? {
        if let image = imageFiles[path] { return image }
        guard imageFilesAsked.insert(path).inserted else { return nil }
        let pixels = Int(size * (NSScreen.main?.backingScaleFactor ?? 2))
        DispatchQueue.global(qos: .userInitiated).async {
            let options = [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceThumbnailMaxPixelSize: pixels,
                           kCGImageSourceCreateThumbnailWithTransform: true] as CFDictionary
            let cg = CGImageSourceCreateWithURL(URL(fileURLWithPath: path) as CFURL, nil).flatMap { CGImageSourceCreateThumbnailAtIndex($0, 0, options) }
            DispatchQueue.main.async {
                guard let cg else { return }
                // Fitted into the square, not stretched.
                let w = CGFloat(cg.width), h = CGFloat(cg.height), side = size
                let fit = NSSize(width: w >= h ? side : side * w / h, height: h >= w ? side : side * h / w)
                let image = NSImage(size: NSSize(width: side, height: side))
                image.addRepresentation(NSBitmapImageRep(cgImage: cg))
                imageFiles[path] = thumbnail(NSImage(size: NSSize(width: side, height: side), flipped: false) { r in
                    image.draw(in: NSRect(x: r.midX - fit.width / 2, y: r.midY - fit.height / 2, width: fit.width, height: fit.height))
                    return true
                }) // rasterised once, not redrawn from the handler on every frame
                loaded()
            }
        }
        return nil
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
