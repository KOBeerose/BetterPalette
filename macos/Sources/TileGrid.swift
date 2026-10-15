// Tile grids, drawn in one pass like ResultsView (no view per tile): extension Grid views
// (Extensions/ExtensionGrid.swift) and the built-in Brand Icons and Search Screenshots grids. Each
// tile is a rounded box holding the item's image (or colour), with its title and subtitle underneath,
// in sections, laid out with Raycast's columns / aspectRatio / fit / inset. Only visible tiles are
// drawn, so only their images are ever asked for.
//
// The palette keeps its (hidden) ResultsView as the source of the selection: the grid mirrors
// `results.selected`, turns arrow keys into a new index (`neighbor`) and reports clicks.
//
// TileImageCache makes the built-in grids' pictures (screenshot thumbnails) off the main thread,
// newest request first, into an LRU capped in bytes that the palette empties when it hides.

import AppKit
import ImageIO

/// One tile's text and layout. Tiles whose `section` differs from the one before start a new line,
/// under a header when the section has a name.
struct GridTile {
    var title: String
    var subtitle = ""
    var section: String? = nil
    var style = ExtGridStyle()
    /// Rounds the picture's own corners (a screenshot inside its tile's margin).
    var pictureRadius: CGFloat = 0
}

/// What a TileGridView draws.
protocol TileGridSource: AnyObject {
    /// Bumped whenever the tiles change: the grid lays them out again and scrolls back to the top.
    var tileGeneration: Int { get }
    var tileCount: Int { get }
    func tile(at index: Int) -> GridTile
    /// The picture for tile `index`, to fit a `side`-point box, from memory; nil while it's made
    /// (the source redraws the grid when it lands).
    func tileImage(at index: Int, side: CGFloat) -> NSImage?
    /// A colour to fill the tile with instead of a picture.
    func tileColor(at index: Int) -> NSColor?
    /// The picture is a shape to paint in the label colour (dark brand logos vanish on a dark panel).
    func tileIsTemplate(at index: Int) -> Bool
    /// Shown centred when there are no tiles; nil shows nothing (while loading).
    var tileEmptyText: (title: String, subtitle: String)? { get }
}

extension TileGridSource {
    func tileColor(at index: Int) -> NSColor? { nil }
    func tileIsTemplate(at index: Int) -> Bool { false }
}

/// A built-in grid's tiles (Brand Icons, Screenshots): text only, set once per search; the pictures
/// come from `image` when a tile is drawn.
final class TileList: TileGridSource {
    private(set) var tileGeneration = 0
    private(set) var tiles: [GridTile] = []
    private(set) var tileEmptyText: (title: String, subtitle: String)?
    var image: (Int, CGFloat) -> NSImage? = { _, _ in nil }
    var template: (Int) -> Bool = { _ in false }

    func set(_ tiles: [GridTile], empty: (title: String, subtitle: String)?) {
        self.tiles = tiles
        tileEmptyText = empty
        tileGeneration += 1
    }

    var tileCount: Int { tiles.count }
    func tile(at index: Int) -> GridTile { tiles[index] }
    func tileImage(at index: Int, side: CGFloat) -> NSImage? { image(index, side) }
    func tileIsTemplate(at index: Int) -> Bool { template(index) }
}

final class TileGridView: NSView, NSDraggingSource {
    var onSelect: (Int) -> Void = { _ in }
    var onActivate: () -> Void = {}
    var onContextMenu: (Int) -> Void = { _ in }
    /// The file a tile stands for, so it can be dragged out (a screenshot into a mail or a chat).
    var dragURL: (Int) -> URL? = { _ in nil }

    private weak var source: TileGridSource?
    private var laidOutGeneration = -1
    private var laidOutWidth: CGFloat = 0
    private(set) var selected = 0
    private var offset: CGFloat = 0
    private var dragStart: (point: NSPoint, index: Int)?

    private struct Tile {
        var frame: NSRect // the tile itself, in content coordinates
        var textHeight: CGFloat
        var line: Int
    }
    private var tiles: [Tile] = []
    private var headers: [(title: String, y: CGFloat)] = []
    private var lines: [[Int]] = [] // item indices per visual row
    private var lineHeader: [Int: CGFloat] = [:] // first line of a section → its header's y
    private var contentHeight: CGFloat = 0
    /// The last frame: tiles drawn and how many had their picture (self-test).
    private(set) var lastDraw = (drawn: 0, withImage: 0)

    private let pad: CGFloat = 12
    private let gap: CGFloat = 10
    private let headerHeight: CGFloat = 26
    private static let titleFont = NSFont.systemFont(ofSize: 12, weight: .medium)
    private static let subtitleFont = NSFont.systemFont(ofSize: 11)
    private static let sectionFont = NSFont.systemFont(ofSize: 11, weight: .semibold)
    /// Titles and subtitles as truncated Core Text lines, made once per text and width and coloured when
    /// drawn: the first frame with TextKit's truncating string drawing cost ~30 ms (Brand Icons' open).
    private var textLines: [String: CTLine] = [:]
    private var textWidth: CGFloat = 0

    override init(frame: NSRect) {
        super.init(frame: frame)
        clipsToBounds = true // tiles scroll under the footer otherwise
    }

    private static var warmed = false
    /// The labels' faces (medium 12, regular 11) load on first use, in the frame that first draws a grid. The
    /// palette calls this when it first shows, so they load in the background before a grid opens (not at
    /// launch: memory while hidden).
    static func warmFonts() {
        guard !warmed else { return }
        warmed = true
        DispatchQueue.global(qos: .utility).async {
            guard let ctx = CGContext(data: nil, width: 32, height: 16, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return }
            for font in [titleFont, subtitleFont] {
                CTLineDraw(CTLineCreateWithAttributedString(NSAttributedString(string: "Ag…", attributes: [.font: font])), ctx)
            }
        }
    }

    required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    /// Called whenever the palette's selection or the source's tiles change.
    func sync(_ source: TileGridSource?, selected index: Int) {
        let changedSource = source !== self.source
        self.source = source
        guard let source else { return }
        let before = offset
        if changedSource || source.tileGeneration != laidOutGeneration || bounds.width != laidOutWidth {
            relayout(source, resetScroll: changedSource)
            hovered = nil // new tiles: the one under the pointer is lit again on the next move
        }
        selected = min(max(0, index), max(0, tiles.count - 1))
        keepVisible()
        if offset != before { hovered = nil } // scrolled to the selection: the tiles moved under the pointer
        needsDisplay = true
    }

    var tileCount: Int { tiles.count }

    private func relayout(_ source: TileGridSource, resetScroll force: Bool) {
        let count = source.tileCount
        let clampScroll = source.tileGeneration != laidOutGeneration
        laidOutGeneration = source.tileGeneration
        laidOutWidth = bounds.width
        tiles = []
        tiles.reserveCapacity(count)
        headers = []
        lines = []
        lineHeader = [:]
        var y: CGFloat = 6
        var lastSection: String?? = .none
        var line: [Int] = []
        var lineText: CGFloat = 0
        var columns = 1
        var tileWidth: CGFloat = 0, tileHeight: CGFloat = 0

        func closeLine() {
            guard !line.isEmpty else { return }
            for i in line { tiles[i].textHeight = lineText }
            lines.append(line)
            y += tileHeight + lineText + gap
            line = []
            lineText = 0
        }

        for i in 0..<count {
            let tile = source.tile(at: i)
            let newSection = lastSection != .some(tile.section)
            if newSection || line.count >= columns { closeLine() }
            if newSection {
                lastSection = .some(tile.section)
                if let s = tile.section, !s.isEmpty {
                    headers.append((s, y))
                    lineHeader[lines.count] = y
                    y += headerHeight
                }
            }
            if line.isEmpty {
                columns = max(1, tile.style.columns)
                tileWidth = floor((bounds.width - pad * 2 - gap * CGFloat(columns - 1)) / CGFloat(columns))
                tileHeight = floor(tileWidth / max(tile.style.aspect, 0.1))
            }
            let x = pad + CGFloat(line.count) * (tileWidth + gap)
            tiles.append(Tile(frame: NSRect(x: x, y: y, width: tileWidth, height: tileHeight), textHeight: 0, line: lines.count))
            lineText = max(lineText, (tile.title.isEmpty ? 0 : 18) + (tile.subtitle.isEmpty ? 0 : 15))
            line.append(i)
        }
        closeLine()
        contentHeight = y
        // New tiles keep the scroll where it can stay (keepVisible then follows the selection); a new source starts at the top.
        if force { offset = 0 } else if clampScroll { offset = min(offset, max(0, contentHeight - bounds.height)) }
    }

    // MARK: Navigation

    /// The tile a key moves to: ← → one tile, ↓ ↑ the nearest tile in the next / previous line, Page
    /// Down / Up three lines. Nil when it isn't one of those keys, or ← / → hit an end.
    func neighbor(of index: Int, keyCode: Int) -> Int? {
        guard tiles.indices.contains(index) else { return tiles.isEmpty ? nil : 0 }
        switch keyCode {
        case 123: return index > 0 ? index - 1 : nil // ←
        case 124: return index < tiles.count - 1 ? index + 1 : nil // →
        case 125, 126, 121, 116: // ↓ ↑ ⇟ ⇞
            let down = keyCode == 125 || keyCode == 121
            let steps = keyCode == 121 || keyCode == 116 ? 3 : 1
            let target = min(max(0, tiles[index].line + (down ? steps : -steps)), lines.count - 1)
            guard target != tiles[index].line else { return index }
            let x = tiles[index].frame.midX
            return lines[target].min { abs(tiles[$0].frame.midX - x) < abs(tiles[$1].frame.midX - x) }
        default: return nil
        }
    }

    /// Tile `index`'s frame in view coordinates (the context menu opens there).
    func rect(of index: Int) -> NSRect? {
        tiles.indices.contains(index) ? tiles[index].frame.offsetBy(dx: 0, dy: -offset) : nil
    }

    private func keepVisible() {
        guard tiles.indices.contains(selected) else { offset = 0; return }
        let t = tiles[selected]
        let top = lineHeader[t.line] ?? t.frame.minY - 6
        let bottom = t.frame.maxY + t.textHeight + 6
        if top < offset { offset = max(0, top - 2) }
        if bottom > offset + bounds.height { offset = bottom - bounds.height }
    }

    /// The first tile whose text could still be on screen at `y` (lines never go up).
    private func firstTile(below y: CGFloat) -> Int {
        var lo = 0, hi = lines.count
        while lo < hi {
            let mid = (lo + hi) / 2
            let t = tiles[lines[mid][0]]
            if t.frame.maxY + t.textHeight < y { lo = mid + 1 } else { hi = mid }
        }
        return lo < lines.count ? lines[lo][0] : tiles.count
    }

    // MARK: Mouse

    override func scrollWheel(with event: NSEvent) {
        let delta = event.hasPreciseScrollingDeltas ? event.scrollingDeltaY : event.scrollingDeltaY * 12
        let next = min(max(0, offset - delta), max(0, contentHeight - bounds.height))
        guard next != offset else { return }
        offset = next
        hovered = nil // the next move lights the tile there now
        needsDisplay = true
    }

    // MARK: Hover: a faint ring on the tile under the pointer (a fill would tint its picture)

    /// The tile under the pointer, or nil; cleared as ResultsView's is (leaving, scrolling, new tiles, any key).
    private(set) var hovered: Int?
    private var lastPointer: NSPoint?
    /// Self-test: how many tile rects the hover asked to redraw.
    private(set) var hoverRedraws = 0

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }

    override func mouseMoved(with event: NSEvent) { hover(at: convert(event.locationInWindow, from: nil)) }
    override func mouseExited(with event: NSEvent) { lastPointer = nil; setHover(nil) }

    /// The pointer at `p` (view coordinates); a move to the same point is ignored, so a still pointer never fights the keys.
    func hover(at p: NSPoint) {
        guard p != lastPointer else { return }
        lastPointer = p
        setHover(index(at: p))
    }

    func clearHover() { setHover(nil) }

    private func setHover(_ index: Int?) {
        let new = index.flatMap { tiles.indices.contains($0) ? $0 : nil }
        guard new != hovered else { return }
        let old = hovered
        hovered = new
        for changed in [old, new] {
            guard let i = changed, let r = rect(of: i) else { continue }
            hoverRedraws += 1
            setNeedsDisplay(r.insetBy(dx: -2, dy: -2))
        }
    }

    private func index(at p: NSPoint) -> Int? {
        let q = NSPoint(x: p.x, y: p.y + offset)
        var i = firstTile(below: q.y)
        while i < tiles.count, tiles[i].frame.minY <= q.y {
            let t = tiles[i]
            if NSRect(x: t.frame.minX, y: t.frame.minY, width: t.frame.width, height: t.frame.height + t.textHeight).contains(q) { return i }
            i += 1
        }
        return nil
    }

    override func mouseDown(with event: NSEvent) {
        let p = convert(event.locationInWindow, from: nil)
        guard let i = index(at: p) else { return }
        dragStart = (p, i)
        onSelect(i)
        if event.clickCount >= 2 { onActivate() }
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let i = index(at: convert(event.locationInWindow, from: nil)) else { return }
        onSelect(i)
        onContextMenu(i)
    }

    func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
        context == .outsideApplication ? [.copy, .link, .generic] : []
    }

    override func mouseDragged(with event: NSEvent) {
        guard let start = dragStart else { return }
        let p = convert(event.locationInWindow, from: nil)
        guard hypot(p.x - start.point.x, p.y - start.point.y) > 5, let url = dragURL(start.index) else { return }
        dragStart = nil
        let item = NSDraggingItem(pasteboardWriter: url as NSURL)
        let side = min(96, rect(of: start.index)?.width ?? 64)
        let picture = source?.tileImage(at: start.index, side: side) ?? NSWorkspace.shared.icon(forFile: url.path)
        let h = side * picture.size.height / max(1, picture.size.width)
        item.setDraggingFrame(NSRect(x: p.x - side / 2, y: p.y - h / 2, width: side, height: h), contents: picture)
        beginDraggingSession(with: [item], event: event, source: self)
    }

    // MARK: Drawing

    override func draw(_ dirtyRect: NSRect) {
        guard let source else { return }
        if source.tileCount == 0 { // the grid's empty view (or nothing while it loads)
            lastDraw = (0, 0)
            guard let empty = source.tileEmptyText else { return }
            let title = NSAttributedString(string: empty.title, attributes: [.font: NSFont.systemFont(ofSize: 15, weight: .medium), .foregroundColor: NSColor.secondaryLabelColor])
            let centered = NSMutableParagraphStyle()
            centered.alignment = .center
            let sub = NSAttributedString(string: empty.subtitle, attributes: [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.tertiaryLabelColor, .paragraphStyle: centered])
            let y = bounds.midY - 24
            title.draw(at: NSPoint(x: bounds.midX - title.size().width / 2, y: y))
            sub.draw(with: NSRect(x: 40, y: y + 26, width: bounds.width - 80, height: 40), options: [.usesLineFragmentOrigin])
            return
        }
        guard source.tileCount == tiles.count else { return }
        let visibleRange = offset - 40...(offset + bounds.height + 40)
        for h in headers where visibleRange.contains(h.y) {
            (h.title as NSString).draw(at: NSPoint(x: pad + 2, y: h.y - offset + 7), withAttributes: [.font: Self.sectionFont, .foregroundColor: NSColor.secondaryLabelColor])
        }
        var drawn = 0, withImage = 0
        var i = firstTile(below: offset)
        while i < tiles.count, tiles[i].frame.minY <= offset + bounds.height {
            defer { i += 1 }
            let t = tiles[i]
            let tile = source.tile(at: i)
            let frame = t.frame.offsetBy(dx: 0, dy: -offset)
            let isSelected = i == selected
            NSColor.labelColor.withAlphaComponent(isSelected ? 0.12 : 0.05).setFill()
            NSBezierPath(roundedRect: frame, xRadius: 10, yRadius: 10).fill()
            drawn += 1

            let insetBy = floor(min(frame.width, frame.height) * tile.style.inset)
            let content = frame.insetBy(dx: max(insetBy, 2), dy: max(insetBy, 2))
            if let color = source.tileColor(at: i) {
                color.setFill()
                NSBezierPath(roundedRect: content, xRadius: 7, yRadius: 7).fill()
                withImage += 1
            } else if content.width > 4, content.height > 4, let img = source.tileImage(at: i, side: floor(max(content.width, content.height))), img.size.width > 0, img.size.height > 0 {
                // contain: the whole picture inside the content box; fill: the box covered, the overflow clipped to the tile.
                let k = tile.style.fill ? max(content.width / img.size.width, content.height / img.size.height) : min(content.width / img.size.width, content.height / img.size.height)
                let w = img.size.width * k, h = img.size.height * k
                let target = NSRect(x: content.midX - w / 2, y: content.midY - h / 2, width: w, height: h).integral
                NSGraphicsContext.saveGraphicsState()
                NSBezierPath(roundedRect: frame.insetBy(dx: 1, dy: 1), xRadius: 9, yRadius: 9).addClip()
                if tile.pictureRadius > 0 { NSBezierPath(roundedRect: target, xRadius: tile.pictureRadius, yRadius: tile.pictureRadius).addClip() }
                if source.tileIsTemplate(at: i), let ctx = NSGraphicsContext.current?.cgContext {
                    // The shape, painted over in the label colour (in a layer of its own, so only the shape is).
                    ctx.beginTransparencyLayer(in: target, auxiliaryInfo: nil)
                    img.draw(in: target, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
                    NSColor.labelColor.setFill()
                    target.fill(using: .sourceAtop)
                    ctx.endTransparencyLayer()
                } else {
                    img.draw(in: target, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
                }
                NSGraphicsContext.restoreGraphicsState()
                withImage += 1
            }
            if isSelected {
                NSColor.labelColor.withAlphaComponent(0.65).setStroke()
                let ring = NSBezierPath(roundedRect: frame.insetBy(dx: 1, dy: 1), xRadius: 9, yRadius: 9)
                ring.lineWidth = 2
                ring.stroke()
            } else if i == hovered {
                NSColor.labelColor.withAlphaComponent(0.28).setStroke()
                let ring = NSBezierPath(roundedRect: frame.insetBy(dx: 1, dy: 1), xRadius: 9, yRadius: 9)
                ring.lineWidth = 1
                ring.stroke()
            }
            var ty = frame.maxY + 4
            if !tile.title.isEmpty {
                drawLine(tile.title, font: Self.titleFont, color: isSelected ? .labelColor : NSColor.labelColor.withAlphaComponent(0.85), x: frame.minX + 2, top: ty, width: frame.width - 4)
                ty += 17
            }
            if !tile.subtitle.isEmpty {
                drawLine(tile.subtitle, font: Self.subtitleFont, color: .secondaryLabelColor, x: frame.minX + 2, top: ty, width: frame.width - 4)
            }
        }
        lastDraw = (drawn, withImage)
    }

    private func drawLine(_ text: String, font: NSFont, color: NSColor, x: CGFloat, top: CGFloat, width: CGFloat) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }
        if width != textWidth { textLines.removeAll(); textWidth = width }
        let key = font.pointSize.description + "|" + text
        let line = textLines[key] ?? {
            // The colour comes from the context, so one line serves selected and not, light and dark.
            let attrs: [NSAttributedString.Key: Any] = [.font: font, NSAttributedString.Key(kCTForegroundColorFromContextAttributeName as String): true]
            let full = CTLineCreateWithAttributedString(NSAttributedString(string: text, attributes: attrs))
            let made = CTLineCreateTruncatedLine(full, Double(width), .end, CTLineCreateWithAttributedString(NSAttributedString(string: "…", attributes: attrs))) ?? full
            if textLines.count > 600 { textLines.removeAll() }
            textLines[key] = made
            return made
        }()
        ctx.saveGState()
        ctx.setFillColor(color.cgColor)
        ctx.textMatrix = CGAffineTransform(scaleX: 1, y: -1) // the view is flipped
        ctx.textPosition = CGPoint(x: x, y: top + ceil(font.ascender))
        CTLineDraw(line, ctx)
        ctx.restoreGState()
    }
}

// MARK: - Pictures for the built-in grids

/// Pictures made off the main thread on two workers, the newest request first: scrolling fast leaves
/// a backlog, and the tiles on screen now matter more than the ones scrolled past (those are dropped
/// and asked for again if they're drawn again). Kept in an LRU capped at `budget` bytes (24 MB); `clear()`
/// (on hide, and when the grid's mode is left) empties it and drops what's still being made.
final class TileImageCache {
    let budget: Int
    /// Snapshots draw in one go, with no run-loop turn for background work to land: make pictures on the spot.
    static var inline = false

    private var images: [String: (image: NSImage, bytes: Int, used: UInt64)] = [:]
    private(set) var bytes = 0
    private(set) var made = 0 // pictures finished, for the self-test
    private var clock: UInt64 = 0
    private var epoch = 0
    private var wanted: [(key: String, make: () -> CGImage?)] = []
    private var running = 0
    private let queue = DispatchQueue(label: "dev.kobetools.betterpalette.tiles", qos: .userInitiated, attributes: .concurrent)
    /// A picture landed: redraw (once per burst is the caller's business).
    var onReady: () -> Void = {}

    var count: Int { images.count }
    var idle: Bool { running == 0 && wanted.isEmpty }

    init(budget: Int = 24 << 20) { self.budget = budget }

    /// The picture for `key` from memory, or nil while `make` runs in the background (`onReady` follows).
    /// `make` must be safe off the main thread.
    func image(_ key: String, make: @escaping () -> CGImage?) -> NSImage? {
        if let hit = images[key] {
            clock += 1
            images[key]?.used = clock
            return hit.image
        }
        if Self.inline {
            if let cg = make() { store(key, cg) }
            return images[key]?.image
        }
        wanted.removeAll { $0.key == key }
        wanted.append((key, make))
        if wanted.count > 48 { wanted.removeFirst(wanted.count - 48) }
        pump()
        return nil
    }

    /// A picture already made whose key starts with `keyPrefix` (self-test).
    func cached(keyPrefix: String) -> NSImage? { images.first { $0.key.hasPrefix(keyPrefix) }?.value.image }

    func clear() {
        images.removeAll()
        wanted.removeAll()
        bytes = 0
        epoch += 1
    }

    private func pump() {
        while running < 2, let job = wanted.popLast() {
            if images[job.key] != nil { continue }
            running += 1
            let started = epoch
            queue.async { [weak self] in
                let cg = autoreleasepool { job.make() }
                DispatchQueue.main.async {
                    guard let self else { return }
                    self.running -= 1
                    if let cg, started == self.epoch { self.store(job.key, cg); self.onReady() }
                    self.pump()
                }
            }
        }
    }

    private func store(_ key: String, _ cg: CGImage) {
        let scale = NSScreen.main?.backingScaleFactor ?? 2
        let size = cg.bytesPerRow * cg.height
        clock += 1
        made += 1
        images[key] = (NSImage(cgImage: cg, size: NSSize(width: CGFloat(cg.width) / scale, height: CGFloat(cg.height) / scale)), size, clock)
        bytes += size
        guard bytes > budget else { return }
        // Down to three quarters, least recently drawn first: an eviction every few dozen pictures, not every one.
        for (k, v) in images.sorted(by: { $0.value.used < $1.value.used }) where bytes > budget * 3 / 4 && k != key {
            images[k] = nil
            bytes -= v.bytes
        }
    }

    /// A picture file as a thumbnail whose longer side is `pixels`, upright (EXIF orientation applied),
    /// decoded and in the display's pixel format so drawing it every frame costs nothing. Off the main thread.
    static func thumbnail(_ url: URL, pixels: Int, space: CGColorSpace) -> CGImage? {
        guard let src = CGImageSourceCreateWithURL(url as CFURL, [kCGImageSourceShouldCache: false] as CFDictionary),
              let cg = CGImageSourceCreateThumbnailAtIndex(src, 0, [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true,
                                                                    kCGImageSourceThumbnailMaxPixelSize: pixels, kCGImageSourceShouldCacheImmediately: true] as CFDictionary)
        else { return nil }
        return Icons.drawReady(cg, space: space)
    }
}
