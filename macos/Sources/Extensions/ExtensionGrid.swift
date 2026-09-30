// The grid surface for extension Grid views: tiles with the item's image (or colour) and its
// title and subtitle underneath, in sections, laid out with Raycast's columns / aspectRatio / fit /
// inset. Drawn in one pass like ResultsView (no per-tile views); only visible tiles are drawn, so
// only their remote images are fetched.
//
// The palette keeps its (hidden) ResultsView as the source of the selection: the grid mirrors
// `results.selected`, turns arrow keys into a new index (`neighbor`) and reports clicks.

import AppKit

final class ExtGridView: NSView {
    var onSelect: (Int) -> Void = { _ in }
    var onActivate: () -> Void = {}

    private weak var source: ExtensionView?
    private var laidOutGeneration = -1
    private var laidOutWidth: CGFloat = 0
    private var selected = 0
    private var offset: CGFloat = 0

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

    private let pad: CGFloat = 12
    private let gap: CGFloat = 10
    private let headerHeight: CGFloat = 26
    private static let titleFont = NSFont.systemFont(ofSize: 12, weight: .medium)
    private static let subtitleFont = NSFont.systemFont(ofSize: 11)
    private static let sectionFont = NSFont.systemFont(ofSize: 11, weight: .semibold)

    override init(frame: NSRect) {
        super.init(frame: frame)
        clipsToBounds = true // tiles scroll under the footer otherwise
    }

    required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    /// Called whenever the palette's selection or the extension's items change.
    func sync(_ view: ExtensionView?, selected index: Int) {
        source = view
        guard let view else { return }
        if view.generation != laidOutGeneration || bounds.width != laidOutWidth { relayout(view) }
        selected = min(max(0, index), max(0, tiles.count - 1))
        keepVisible()
        needsDisplay = true
    }

    private func relayout(_ view: ExtensionView) {
        let items = view.visible
        let resetScroll = view.generation != laidOutGeneration
        laidOutGeneration = view.generation
        laidOutWidth = bounds.width
        tiles = []
        headers = []
        lines = []
        lineHeader = [:]
        var y: CGFloat = 6
        var lastSection: String?? = .none
        var line: [Int] = []
        var lineStyle = ExtGridStyle()
        var lineTileHeight: CGFloat = 0

        func closeLine() {
            guard !line.isEmpty else { return }
            let textHeight = line.map { i -> CGFloat in
                (items[i].title.isEmpty ? 0 : 18) + (items[i].subtitle.isEmpty ? 0 : 15)
            }.max() ?? 0
            for i in line { tiles[i].textHeight = textHeight }
            lines.append(line)
            y += lineTileHeight + textHeight + gap
            line = []
        }

        for (i, item) in items.enumerated() {
            let style = item.grid ?? ExtGridStyle()
            let newSection = lastSection != .some(item.section)
            if newSection || line.count >= lineStyle.columns {
                closeLine()
            }
            if newSection {
                lastSection = .some(item.section)
                if let s = item.section, !s.isEmpty {
                    headers.append((s, y))
                    lineHeader[lines.count] = y
                    y += headerHeight
                }
            }
            if line.isEmpty {
                lineStyle = style
                let cols = CGFloat(max(1, style.columns))
                let w = floor((bounds.width - pad * 2 - gap * (cols - 1)) / cols)
                lineTileHeight = floor(w / max(style.aspect, 0.1))
            }
            let cols = CGFloat(max(1, lineStyle.columns))
            let w = floor((bounds.width - pad * 2 - gap * (cols - 1)) / cols)
            let x = pad + CGFloat(line.count) * (w + gap)
            tiles.append(Tile(frame: NSRect(x: x, y: y, width: w, height: lineTileHeight), textHeight: 0, line: lines.count))
            line.append(i)
        }
        closeLine()
        contentHeight = y
        if resetScroll { offset = min(offset, max(0, contentHeight - bounds.height)) }
    }

    // MARK: Navigation

    /// The tile an arrow key moves to (nil when the key isn't an arrow or ← / → hit an edge).
    func neighbor(of index: Int, keyCode: Int) -> Int? {
        guard tiles.indices.contains(index) else { return tiles.isEmpty ? nil : 0 }
        switch keyCode {
        case 123: return index > 0 ? index - 1 : nil // ←
        case 124: return index < tiles.count - 1 ? index + 1 : nil // →
        case 125, 126: // ↓ ↑: the nearest tile in the next / previous row
            let line = tiles[index].line + (keyCode == 125 ? 1 : -1)
            guard lines.indices.contains(line) else { return index }
            let x = tiles[index].frame.midX
            return lines[line].min { abs(tiles[$0].frame.midX - x) < abs(tiles[$1].frame.midX - x) }
        default: return nil
        }
    }

    private func keepVisible() {
        guard tiles.indices.contains(selected) else { offset = 0; return }
        let t = tiles[selected]
        let top = lineHeader[t.line] ?? t.frame.minY - 6
        let bottom = t.frame.maxY + t.textHeight + 6
        if top < offset { offset = max(0, top - 2) }
        if bottom > offset + bounds.height { offset = bottom - bounds.height }
    }

    override func scrollWheel(with event: NSEvent) {
        let delta = event.hasPreciseScrollingDeltas ? event.scrollingDeltaY : event.scrollingDeltaY * 12
        offset = min(max(0, offset - delta), max(0, contentHeight - bounds.height))
        needsDisplay = true
    }

    override func mouseDown(with event: NSEvent) {
        let p = convert(event.locationInWindow, from: nil)
        let q = NSPoint(x: p.x, y: p.y + offset)
        guard let i = tiles.firstIndex(where: { NSRect(x: $0.frame.minX, y: $0.frame.minY, width: $0.frame.width, height: $0.frame.height + $0.textHeight).contains(q) }) else { return }
        onSelect(i)
        if event.clickCount >= 2 { onActivate() }
    }

    // MARK: Drawing

    override func draw(_ dirtyRect: NSRect) {
        guard let view = source else { return }
        let items = view.visible
        if items.isEmpty { // the grid's empty view (or nothing while it loads)
            guard let row = view.rows().first else { return }
            let title = NSAttributedString(string: row.title, attributes: [.font: NSFont.systemFont(ofSize: 15, weight: .medium), .foregroundColor: NSColor.secondaryLabelColor])
            let centered = NSMutableParagraphStyle()
            centered.alignment = .center
            let sub = NSAttributedString(string: row.subtitle, attributes: [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.tertiaryLabelColor, .paragraphStyle: centered])
            let y = bounds.midY - 24
            title.draw(at: NSPoint(x: bounds.midX - title.size().width / 2, y: y))
            sub.draw(with: NSRect(x: 40, y: y + 26, width: bounds.width - 80, height: 40), options: [.usesLineFragmentOrigin])
            return
        }
        guard items.count == tiles.count else { return }
        let visibleRange = offset - 40...(offset + bounds.height + 40)
        for h in headers where visibleRange.contains(h.y) {
            (h.title as NSString).draw(at: NSPoint(x: pad + 2, y: h.y - offset + 7), withAttributes: [.font: Self.sectionFont, .foregroundColor: NSColor.secondaryLabelColor])
        }
        let para = NSMutableParagraphStyle()
        para.lineBreakMode = .byTruncatingTail
        for (i, tile) in tiles.enumerated() {
            let bottom = tile.frame.maxY + tile.textHeight
            if bottom < offset { continue }
            if tile.frame.minY > offset + bounds.height { break }
            let item = items[i]
            let style = item.grid ?? ExtGridStyle()
            let frame = tile.frame.offsetBy(dx: 0, dy: -offset)
            let isSelected = i == selected
            let shape = NSBezierPath(roundedRect: frame, xRadius: 10, yRadius: 10)
            NSColor.labelColor.withAlphaComponent(isSelected ? 0.12 : 0.05).setFill()
            shape.fill()

            let insetBy = floor(min(frame.width, frame.height) * style.inset)
            let content = frame.insetBy(dx: max(insetBy, 2), dy: max(insetBy, 2))
            if let d = item.icon as? [String: Any], d["color"] != nil, let color = ExtIcons.color(d["color"]) {
                color.setFill()
                NSBezierPath(roundedRect: content, xRadius: 7, yRadius: 7).fill()
            } else {
                let side = floor(style.fill ? max(content.width, content.height) : min(content.width, content.height))
                if side > 4, let img = view.gridImage(item, side: side) {
                    NSGraphicsContext.saveGraphicsState()
                    NSBezierPath(roundedRect: frame.insetBy(dx: 1, dy: 1), xRadius: 9, yRadius: 9).addClip()
                    let target = NSRect(x: content.midX - side / 2, y: content.midY - side / 2, width: side, height: side)
                    img.draw(in: target, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
                    NSGraphicsContext.restoreGraphicsState()
                }
            }
            if isSelected {
                NSColor.labelColor.withAlphaComponent(0.65).setStroke()
                let ring = NSBezierPath(roundedRect: frame.insetBy(dx: 1, dy: 1), xRadius: 9, yRadius: 9)
                ring.lineWidth = 2
                ring.stroke()
            }
            var ty = frame.maxY + 4
            if !item.title.isEmpty {
                (item.title as NSString).draw(with: NSRect(x: frame.minX + 2, y: ty, width: frame.width - 4, height: 16), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                              attributes: [.font: Self.titleFont, .foregroundColor: isSelected ? NSColor.labelColor : NSColor.labelColor.withAlphaComponent(0.85), .paragraphStyle: para])
                ty += 17
            }
            if !item.subtitle.isEmpty {
                (item.subtitle as NSString).draw(with: NSRect(x: frame.minX + 2, y: ty, width: frame.width - 4, height: 14), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                                 attributes: [.font: Self.subtitleFont, .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: para])
            }
        }
    }
}
