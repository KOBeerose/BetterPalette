// The emoji grid, Raycast style: big tiles in rows of 8 with section headers, the selected tile
// outlined, arrows moving in two dimensions. Custom-drawn like the results list, and each emoji is
// rasterised once into a cached bitmap: colour emoji are expensive to draw as text every frame.

import AppKit

final class GlyphGrid: NSView {
    struct Cell { var glyph: String; var section: String? } // the glyph as drawn: an emoji in its skin tone

    var cells: [Cell] = [] { didSet { relayout(); offset = 0; needsDisplay = true } }
    var selected = 0 {
        didSet {
            guard selected != oldValue else { return }
            keepVisible()
            needsDisplay = true
            onSelect(selected)
        }
    }
    var scale: CGFloat = 1 { didSet { relayout(); needsDisplay = true } }
    var onSelect: (Int) -> Void = { _ in }
    var onActivate: () -> Void = {}

    let columns = 8
    private var offset: CGFloat = 0
    /// Layout: each line is a section header or a row of cell indices.
    private enum Line { case header(String), row([Int]) }
    private var lines: [(line: Line, y: CGFloat, height: CGFloat)] = []
    private var cellLine: [Int] = [] // cell index → line index
    private var contentHeight: CGFloat = 0

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private var gap: CGFloat { round(8 * scale) }
    private var tile: CGFloat { floor((bounds.width - gap * CGFloat(columns + 1)) / CGFloat(columns)) }
    private var headerHeight: CGFloat { round(26 * scale) }

    override func setFrameSize(_ newSize: NSSize) {
        let changed = newSize.width != frame.width
        super.setFrameSize(newSize)
        if changed { relayout() }
    }

    private func relayout() {
        lines = []
        cellLine = Array(repeating: 0, count: cells.count)
        var y: CGFloat = 4
        var current: [Int] = []
        func flush() {
            guard !current.isEmpty else { return }
            lines.append((.row(current), y, tile + gap))
            for i in current { cellLine[i] = lines.count - 1 }
            y += tile + gap
            current = []
        }
        for (i, c) in cells.enumerated() {
            if let s = c.section {
                flush()
                lines.append((.header(s), y, headerHeight))
                y += headerHeight
            }
            current.append(i)
            if current.count == columns { flush() }
        }
        flush()
        contentHeight = y
    }

    func rect(of index: Int) -> NSRect? {
        guard cells.indices.contains(index), lines.indices.contains(cellLine[index]), case .row(let ids) = lines[cellLine[index]].line,
              let col = ids.firstIndex(of: index) else { return nil }
        let y = lines[cellLine[index]].y - offset
        return NSRect(x: gap + CGFloat(col) * (tile + gap), y: y, width: tile, height: tile)
    }

    func neighbor(of index: Int, keyCode: Int) -> Int? {
        guard cells.indices.contains(index) else { return cells.isEmpty ? nil : 0 }
        switch keyCode {
        case 123: return index > 0 ? index - 1 : nil
        case 124: return index < cells.count - 1 ? index + 1 : nil
        case 125, 126:
            guard case .row(let ids) = lines[cellLine[index]].line, let col = ids.firstIndex(of: index) else { return nil }
            var l = cellLine[index]
            repeat { l += keyCode == 125 ? 1 : -1 } while lines.indices.contains(l) && { if case .header = lines[l].line { return true }; return false }()
            guard lines.indices.contains(l), case .row(let next) = lines[l].line else { return index }
            return next[min(col, next.count - 1)]
        default: return nil
        }
    }

    private func keepVisible() {
        guard cells.indices.contains(selected) else { return }
        let l = cellLine[selected]
        var top = lines[l].y
        if l > 0, case .header = lines[l - 1].line { top = lines[l - 1].y } // keep a section's header with its first row
        let bottom = lines[l].y + tile + gap
        if top - 4 < offset { offset = max(0, top - 4) }
        if bottom > offset + bounds.height { offset = bottom - bounds.height }
    }

    // MARK: Glyph bitmaps

    /// Rendered emoji, keyed by glyph and size. Made off the main thread (CoreText into a CGContext is
    /// thread-safe); a tile whose bitmap isn't ready yet draws empty for a frame or two.
    private static var bitmaps: [String: CGImage] = [:]
    private static var pending = Set<String>()
    private static let queue = DispatchQueue(label: "dev.kobetools.betterpalette.glyphs", qos: .userInitiated)

    static func clearCache() { bitmaps.removeAll(); pending.removeAll() }

    /// Per frame, missing tiles are rendered on the spot for up to 4 ms so a new search never flashes
    /// empty; the rest arrive from the background queue a frame or two later.
    private var syncDeadline: CFTimeInterval = 0

    private func bitmap(_ glyph: String, points: CGFloat, visible: Bool = false) -> CGImage? {
        let key = "\(glyph)@\(points)"
        if let b = Self.bitmaps[key] { return b }
        if visible, CACurrentMediaTime() < syncDeadline, !Self.pending.contains(key) {
            let scale = window?.backingScaleFactor ?? NSScreen.main?.backingScaleFactor ?? 2
            if let image = Self.render(glyph, points: points, scale: scale, space: Icons.displaySpace()) {
                if Self.bitmaps.count > 900 { Self.bitmaps.removeAll() }
                Self.bitmaps[key] = image
                return image
            }
        }
        guard Self.pending.insert(key).inserted else { return nil }
        let scale = window?.backingScaleFactor ?? NSScreen.main?.backingScaleFactor ?? 2
        let space = Icons.displaySpace()
        Self.queue.async { [weak self] in
            let image = Self.render(glyph, points: points, scale: scale, space: space)
            DispatchQueue.main.async {
                Self.pending.remove(key)
                guard let image else { return }
                if Self.bitmaps.count > 900 { Self.bitmaps.removeAll() } // bounded: ~40 MB at most
                Self.bitmaps[key] = image
                self?.scheduleRedraw()
            }
        }
        return nil
    }

    private static func render(_ glyph: String, points: CGFloat, scale: CGFloat, space: CGColorSpace) -> CGImage? {
        let px = Int(ceil(points * 1.3 * scale))
        guard let ctx = Icons.bitmapContext(width: px, height: px, space: space) else { return nil }
        let font = CTFontCreateUIFontForLanguage(.system, points * scale, nil) ?? CTFontCreateWithName("Helvetica" as CFString, points * scale, nil)
        let attrs: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: CGColor(gray: 1, alpha: 1)]
        // ©, ®, ™, ↔… default to text style: ask for the emoji presentation (U+FE0F).
        let text = glyph.unicodeScalars.count == 1 && glyph.unicodeScalars.first?.properties.isEmojiPresentation == false ? glyph + "\u{FE0F}" : glyph
        let line = CTLineCreateWithAttributedString(NSAttributedString(string: text, attributes: attrs))
        let bounds = CTLineGetBoundsWithOptions(line, .useGlyphPathBounds)
        ctx.textPosition = CGPoint(x: (CGFloat(px) - bounds.width) / 2 - bounds.minX, y: (CGFloat(px) - bounds.height) / 2 - bounds.minY)
        CTLineDraw(line, ctx)
        return ctx.makeImage()
    }

    private var redrawQueued = false
    private func scheduleRedraw() {
        guard !redrawQueued else { return }
        redrawQueued = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.016) { [weak self] in self?.redrawQueued = false; self?.needsDisplay = true }
    }

    // MARK: Drawing

    override func draw(_ dirtyRect: NSRect) {
        let t = tile
        let glyphPoints = round(t * 0.42)
        let headerAttrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: round(11.5 * scale), weight: .semibold), .foregroundColor: NSColor.secondaryLabelColor]
        syncDeadline = CACurrentMediaTime() + 0.004
        // Ask for the next screenful too, so scrolling finds bitmaps ready.
        let ahead = offset + bounds.height * 2
        for entry in lines where entry.y >= offset + bounds.height && entry.y < ahead {
            if case .row(let ids) = entry.line { for i in ids { _ = bitmap(cells[i].glyph, points: glyphPoints) } }
        }
        for entry in lines where entry.y + entry.height > offset && entry.y < offset + bounds.height {
            let y = entry.y - offset
            switch entry.line {
            case .header(let title):
                (title as NSString).draw(at: NSPoint(x: gap + 2, y: y + round(6 * scale)), withAttributes: headerAttrs)
            case .row(let ids):
                for (col, i) in ids.enumerated() {
                    let r = NSRect(x: gap + CGFloat(col) * (t + gap), y: y, width: t, height: t)
                    let path = NSBezierPath(roundedRect: r, xRadius: round(10 * scale), yRadius: round(10 * scale))
                    NSColor.labelColor.withAlphaComponent(i == selected ? 0.09 : 0.045).setFill()
                    path.fill()
                    if i == selected {
                        let ring = NSBezierPath(roundedRect: r.insetBy(dx: 0.75, dy: 0.75), xRadius: round(10 * scale), yRadius: round(10 * scale))
                        ring.lineWidth = 1.5
                        NSColor.labelColor.withAlphaComponent(0.85).setStroke()
                        ring.stroke()
                    }
                    if let b = bitmap(cells[i].glyph, points: glyphPoints, visible: true), let ctx = NSGraphicsContext.current?.cgContext {
                        let side = glyphPoints * 1.3
                        let dest = CGRect(x: r.midX - side / 2, y: r.midY - side / 2, width: side, height: side)
                        // The view is flipped: flip the image back so emoji aren't upside down.
                        ctx.saveGState()
                        ctx.translateBy(x: 0, y: dest.maxY + dest.minY)
                        ctx.scaleBy(x: 1, y: -1)
                        ctx.draw(b, in: dest)
                        ctx.restoreGState()
                    }
                }
            }
        }
    }

    // MARK: Mouse

    private func index(at p: NSPoint) -> Int? {
        let y = p.y + offset
        guard let entry = lines.first(where: { y >= $0.y && y < $0.y + $0.height }), case .row(let ids) = entry.line else { return nil }
        let col = Int((p.x - gap) / (tile + gap))
        return ids.indices.contains(col) ? ids[col] : nil
    }

    override func mouseDown(with event: NSEvent) {
        guard let i = index(at: convert(event.locationInWindow, from: nil)) else { return }
        selected = i
        if event.clickCount >= 2 { onActivate() }
    }

    override func scrollWheel(with event: NSEvent) {
        let maxOffset = max(0, contentHeight - bounds.height)
        offset = min(max(0, offset - event.scrollingDeltaY * (event.hasPreciseScrollingDeltas ? 1 : 12)), maxOffset)
        needsDisplay = true
    }
}
