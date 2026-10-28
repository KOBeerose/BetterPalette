// Palette views. Hot surfaces (results, actions) are drawn in one pass: no per-row view
// hierarchies or Auto Layout, which cost 2-3 frames per keystroke in the spike.

import AppKit
import QuickLookUI

final class LauncherPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
    /// ⌘Y's Quick Look (QuickLook.swift): the window is in its own responder chain, so QLPreviewPanel finds its controller here.
    var quickLook: QuickLookController?
    override func acceptsPreviewPanelControl(_ panel: QLPreviewPanel!) -> Bool { quickLook != nil }
    override func beginPreviewPanelControl(_ panel: QLPreviewPanel!) { quickLook?.begin(panel) }
    override func endPreviewPanelControl(_ panel: QLPreviewPanel!) { quickLook?.end(panel) }
    /// Sees every key before the field editor; returns true when it handled the key.
    var keyHandler: ((NSEvent) -> Bool)?
    var onInput: ((NSEvent) -> Void)?
    var onFlagsChanged: ((NSEvent.ModifierFlags) -> Void)?

    /// Sees every mouse-down first; returns true when it handled it (a click outside the action panel closes it).
    var mouseDownHandler: ((NSEvent) -> Bool)?

    override func sendEvent(_ event: NSEvent) {
        if event.type == .flagsChanged { onFlagsChanged?(event.modifierFlags) }
        if [.leftMouseDown, .rightMouseDown].contains(event.type), mouseDownHandler?(event) == true { return }
        if event.type == .keyDown, keyHandler?(event) == true {
            onInput?(event)
            return
        }
        super.sendEvent(event)
        if event.type == .keyDown || event.type == .leftMouseDown { onInput?(event) }
    }
}

struct Row {
    var title: String
    var subtitle: String
    var accessory: String = ""
    var icon: NSImage? = nil
    var glyph: String? = nil // drawn instead of an icon (emoji)
    var section: String? = nil // header drawn above this row
    var badges: [String] = [] // small pills before the accessory ("CPU 0.4%", "Mem 120 MB")
    var card: AnswerCard? = nil // drawn as a two-half answer card (calculator, conversions)
    /// Made only when the row is drawn (thousands of logos: just the visible ones load).
    var lazyIcon: (() -> NSImage?)? = nil
    /// Draw the title in this font family (font search).
    var fontFamily: String? = nil
}

/// Raycast's answer card: "100 USD" → "141.83 CAD", each half with a small label pill.
struct AnswerCard { let left: String; let leftLabel: String; let right: String; let rightLabel: String }

/// Draws a keycap or pill: rounded rect with a hairline, text centred. Returns its width.
@discardableResult
func drawCap(_ text: String, at origin: NSPoint, height: CGFloat = 18, font: NSFont = .systemFont(ofSize: 11, weight: .medium),
             textColor: NSColor = .labelColor.withAlphaComponent(0.85), padding: CGFloat = 5, minWidth: CGFloat = 18) -> CGFloat {
    let attrs: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: textColor]
    let size = (text as NSString).size(withAttributes: attrs)
    let w = max(minWidth, ceil(size.width) + padding * 2)
    let rect = NSRect(x: origin.x, y: origin.y, width: w, height: height)
    let path = NSBezierPath(roundedRect: rect.insetBy(dx: 0.5, dy: 0.5), xRadius: 4.5, yRadius: 4.5)
    NSColor.labelColor.withAlphaComponent(0.07).setFill()
    path.fill()
    NSColor.labelColor.withAlphaComponent(0.16).setStroke()
    path.lineWidth = 1
    path.stroke()
    (text as NSString).draw(at: NSPoint(x: rect.minX + (w - size.width) / 2, y: rect.minY + (height - size.height) / 2), withAttributes: attrs)
    return w
}

/// The palette's backing: a tint over the blur so it stays legible on white or busy backgrounds,
/// and a crisp two-tone hairline (dark outside, faint light inside) like Raycast and Wox.
final class PanelChrome: NSView {
    enum Layer { case tint, border }
    let layerKind: Layer
    let radius: CGFloat
    init(frame: NSRect, kind: Layer, radius: CGFloat) {
        layerKind = kind
        self.radius = radius
        super.init(frame: frame)
        autoresizingMask = [.width, .height]
    }
    required init?(coder: NSCoder) { fatalError() }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    override func viewDidChangeEffectiveAppearance() { needsDisplay = true }

    override func draw(_ dirtyRect: NSRect) {
        let dark = effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        switch layerKind {
        case .tint:
            (dark ? NSColor(calibratedWhite: 0.09, alpha: 0.86) : NSColor(calibratedWhite: 0.97, alpha: 0.8)).setFill()
            bounds.fill()
        case .border:
            let outer = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: radius - 0.5, yRadius: radius - 0.5)
            outer.lineWidth = 1
            (dark ? NSColor.black.withAlphaComponent(0.55) : NSColor.black.withAlphaComponent(0.16)).setStroke()
            outer.stroke()
            if dark {
                let inner = NSBezierPath(roundedRect: bounds.insetBy(dx: 1.5, dy: 1.5), xRadius: radius - 1.5, yRadius: radius - 1.5)
                inner.lineWidth = 1
                NSColor.white.withAlphaComponent(0.09).setStroke()
                inner.stroke()
            }
        }
    }

    /// A stretchable rounded mask for NSVisualEffectView (corner radius on its layer leaks the blur).
    static func mask(radius: CGFloat) -> NSImage {
        let edge = radius * 2 + 1
        let image = NSImage(size: NSSize(width: edge, height: edge), flipped: false) { rect in
            NSColor.black.setFill()
            NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius).fill()
            return true
        }
        image.capInsets = NSEdgeInsets(top: radius, left: radius, bottom: radius, right: radius)
        image.resizingMode = .stretch
        return image
    }
}

// MARK: - Results list

final class ResultsView: NSView, NSDraggingSource {
    var rows: [Row] = [] { didSet { top = 0; pixelOffset = 0; hovered = nil; titleWidths.removeAll(keepingCapacity: true); needsDisplay = true } }
    var selected = 0 { didSet { if selected != oldValue { keepVisible(); needsDisplay = true; onSelect(selected); announceSelection() } } }
    var onActivate: () -> Void = {}
    var onSelect: (Int) -> Void = { _ in }
    var onContextMenu: (Int) -> Void = { _ in }
    /// The file a row stands for, so it can be dragged out (to Finder, the Dock, a mail…).
    var dragURL: (Int) -> URL? = { _ in nil }
    /// Files dropped onto the list.
    var onDropFiles: ([URL]) -> Void = { _ in }
    private var dragStart: (point: NSPoint, index: Int)?

    override init(frame: NSRect) {
        super.init(frame: frame)
        clipsToBounds = true // rows scrolled half out stay inside the list
        registerForDraggedTypes([.fileURL])
    }
    required init?(coder: NSCoder) { fatalError() }

    // MARK: Drag out / drop in
    func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
        context == .outsideApplication ? [.copy, .link, .generic] : []
    }

    override func mouseDragged(with event: NSEvent) {
        guard let start = dragStart else { return }
        let p = convert(event.locationInWindow, from: nil)
        guard hypot(p.x - start.point.x, p.y - start.point.y) > 5, let url = dragURL(start.index) else { return }
        dragStart = nil
        let item = NSDraggingItem(pasteboardWriter: url as NSURL)
        let icon = rows.indices.contains(start.index) ? rows[start.index].icon ?? NSWorkspace.shared.icon(forFile: url.path) : NSWorkspace.shared.icon(forFile: url.path)
        item.setDraggingFrame(NSRect(x: p.x - 16, y: p.y - 16, width: 32, height: 32), contents: icon)
        beginDraggingSession(with: [item], event: event, source: self)
    }

    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation {
        sender.draggingSource as? ResultsView === self ? [] : .copy
    }

    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        let urls = sender.draggingPasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL] ?? []
        guard !urls.isEmpty else { return false }
        onDropFiles(urls)
        return true
    }
    /// While ⌘ is held: ⌘1…⌘9 on the visible rows, so a row is one chord away.
    var showNumbers = false { didSet { if showNumbers != oldValue { needsDisplay = true } } }
    private(set) var top = 0
    /// How far the first drawn row (`top`) is scrolled up out of view: trackpads scroll by pixels.
    private var pixelOffset: CGFloat = 0
    /// Title widths by row (text measuring was a third of a frame's drawing time).
    private var titleWidths: [Int: CGFloat] = [:]

    /// Replaces the rows (same count and order) without resetting scroll or selection.
    func setRows(_ new: [Row], keepingSelection index: Int) {
        let savedTop = top, savedOffset = pixelOffset, savedHover = hovered
        rows = new
        top = min(savedTop, max(0, rows.count - 1))
        pixelOffset = top == savedTop ? savedOffset : 0
        selected = min(index, max(0, rows.count - 1))
        if top == savedTop, pixelOffset == savedOffset, let h = savedHover, rows.indices.contains(h) { hovered = h } // same rows, same place
        needsDisplay = true
    }
    /// Palette size (Settings → General): every metric below scales with it.
    var scale: CGFloat = 1 { didSet { applyScale(); titleWidths.removeAll(); needsDisplay = true } }
    private(set) var rowHeight: CGFloat = 38
    private(set) var cardHeight: CGFloat = 104
    private(set) var sectionHeight: CGFloat = 24
    private var iconSize: CGFloat = 22, textY: CGFloat = 10, capHeight: CGFloat = 18, textX: CGFloat = 48, lineHeight: CGFloat = 18

    private func applyScale() {
        let s = scale
        titleFont = .systemFont(ofSize: 14 * s)
        subtitleFont = .systemFont(ofSize: 14 * s)
        accessoryFont = .systemFont(ofSize: 13 * s)
        cardFont = .systemFont(ofSize: 24 * s, weight: .medium)
        cardLabelFont = .systemFont(ofSize: 11 * s, weight: .medium)
        sectionFont = .systemFont(ofSize: 11 * s, weight: .semibold)
        glyphFont = .systemFont(ofSize: 20 * s)
        capFont = .systemFont(ofSize: 11 * s, weight: .medium)
        badgeFont = .monospacedDigitSystemFont(ofSize: 11 * s, weight: .regular)
        rowHeight = round(38 * s)
        cardHeight = round(104 * s)
        sectionHeight = round(24 * s)
        iconSize = round(22 * s)
        lineHeight = ceil(titleFont.ascender - titleFont.descender + titleFont.leading)
        textY = floor((rowHeight - lineHeight) / 2)
        capHeight = round(18 * s)
        textX = 15 + iconSize + round(11 * s)
    }

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    // MARK: Accessibility: rows are drawn, not views, so expose them as lightweight elements.
    override func isAccessibilityElement() -> Bool { true }
    override func accessibilityRole() -> NSAccessibility.Role? { .list }
    override func accessibilityLabel() -> String? { "Results" }
    override func accessibilityChildren() -> [Any]? {
        rows.indices.map { i in
            let e = NSAccessibilityElement()
            e.setAccessibilityRole(.staticText)
            e.setAccessibilityParent(self)
            let row = rows[i]
            e.setAccessibilityLabel([row.glyph, row.title, row.subtitle, row.accessory].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: ", "))
            e.setAccessibilitySelected(i == selected)
            return e
        }
    }

    /// VoiceOver reads the newly selected result as you move through the list.
    fileprivate func announceSelection() {
        guard rows.indices.contains(selected), NSWorkspace.shared.isVoiceOverEnabled else { return }
        let row = rows[selected]
        NSAccessibility.post(element: self, notification: .announcementRequested,
                             userInfo: [.announcement: [row.title, row.subtitle].filter { !$0.isEmpty }.joined(separator: ", "), .priority: NSAccessibilityPriorityLevel.high.rawValue])
    }

    private func ownHeight(_ index: Int) -> CGFloat { rows[index].card != nil ? cardHeight : rowHeight }
    private func height(of index: Int) -> CGFloat { ownHeight(index) + (rows[index].section != nil ? sectionHeight : 0) }

    private func lastVisible(from start: Int) -> Int {
        var y: CGFloat = start == top ? -pixelOffset : 0, i = start
        while i < rows.count, y + height(of: i) <= bounds.height { y += height(of: i); i += 1 }
        return max(start, i - 1)
    }

    private func keepVisible() {
        if selected < top || (selected == top && pixelOffset > 0) { top = selected; pixelOffset = 0; return }
        guard selected > lastVisible(from: top) else { return }
        pixelOffset = 0
        while selected > lastVisible(from: top) && top < rows.count - 1 { top += 1 }
    }

    private var titleFont = NSFont.systemFont(ofSize: 14)
    private var familyFonts: [String: NSFont?] = [:]
    private var subtitleFont = NSFont.systemFont(ofSize: 14) // same size as the title, in grey (Raycast 2)
    private var accessoryFont = NSFont.systemFont(ofSize: 13)
    private var cardFont = NSFont.systemFont(ofSize: 24, weight: .medium)
    private var cardLabelFont = NSFont.systemFont(ofSize: 11, weight: .medium)
    private var sectionFont = NSFont.systemFont(ofSize: 11, weight: .semibold)
    private var glyphFont = NSFont.systemFont(ofSize: 20)
    private var capFont = NSFont.systemFont(ofSize: 11, weight: .medium)
    private var badgeFont = NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .regular)

    /// The row's rect in view coordinates, if it's on screen (context menus pop up under it).
    func rect(of index: Int) -> NSRect? {
        guard index >= top else { return nil }
        var y: CGFloat = -pixelOffset
        for i in top..<rows.count {
            let h = height(of: i)
            if i == index { return y + h > bounds.height ? nil : NSRect(x: 0, y: y + h - ownHeight(i), width: bounds.width, height: ownHeight(i)) }
            y += h
        }
        return nil
    }

    override func draw(_ dirtyRect: NSRect) {
        var y: CGFloat = -pixelOffset
        var index = top
        let para = NSMutableParagraphStyle()
        para.lineBreakMode = .byTruncatingTail
        while index < rows.count, y < bounds.height {
            let row = rows[index]
            if pixelOffset == 0, y + height(of: index) > bounds.height + 1 { break } // at rest, no half-drawn row at the bottom
            // A hover change redraws two rows' rects: the rows outside them aren't laid out again.
            if !needsToDraw(NSRect(x: 0, y: y, width: bounds.width, height: height(of: index))) {
                y += height(of: index)
                index += 1
                continue
            }
            if let section = row.section {
                (section as NSString).draw(at: NSPoint(x: 14, y: y + round(6 * scale)), withAttributes: [.font: sectionFont, .foregroundColor: NSColor.secondaryLabelColor])
                y += sectionHeight
            }
            let rect = NSRect(x: 0, y: y, width: bounds.width, height: ownHeight(index))
            let isSelected = index == selected
            if isSelected {
                NSColor.labelColor.withAlphaComponent(0.1).setFill()
                NSBezierPath(roundedRect: rect.insetBy(dx: 4, dy: 1), xRadius: 8, yRadius: 8).fill()
            } else if index == hovered { // under the pointer: a step lighter than the selection
                NSColor.labelColor.withAlphaComponent(0.05).setFill()
                NSBezierPath(roundedRect: rect.insetBy(dx: 4, dy: 1), xRadius: 8, yRadius: 8).fill()
            }
            if let card = row.card {
                drawCard(card, in: rect.insetBy(dx: 4, dy: 1), selected: isSelected)
                y += cardHeight
                index += 1
                continue
            }
            let iconRect = NSRect(x: 15, y: y + floor((rowHeight - iconSize) / 2), width: iconSize, height: iconSize)
            if let glyph = row.glyph {
                (glyph as NSString).draw(in: iconRect.offsetBy(dx: 0, dy: -2), withAttributes: [.font: glyphFont])
            } else {
                (row.icon ?? row.lazyIcon?())?.draw(in: iconRect, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
            }
            var accessoryWidth: CGFloat = 0
            let number = index - top + 1
            if showNumbers, number <= 9 {
                var x = bounds.width - 12
                for key in [String(number), "⌘"] {
                    let w = drawCap(key, at: NSPoint(x: x - 20 * scale, y: y + floor((rowHeight - capHeight) / 2)), height: capHeight, font: capFont, minWidth: 20 * scale)
                    x -= w + 3
                }
                accessoryWidth = bounds.width - 12 - x
            } else {
                if !row.accessory.isEmpty {
                    accessoryWidth = min(200, (row.accessory as NSString).size(withAttributes: [.font: accessoryFont]).width + 8)
                    (row.accessory as NSString).draw(with: NSRect(x: bounds.width - accessoryWidth - 12, y: y + textY + 1, width: accessoryWidth, height: lineHeight),
                                                     options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                                     attributes: [.font: accessoryFont, .foregroundColor: NSColor.secondaryLabelColor])
                }
                var x = bounds.width - 12 - accessoryWidth - (row.accessory.isEmpty ? 0 : 6)
                for badge in row.badges.reversed() {
                    let w = ceil((badge as NSString).size(withAttributes: [.font: badgeFont]).width) + 14
                    x -= w
                    drawCap(badge, at: NSPoint(x: x, y: y + floor((rowHeight - capHeight) / 2)), height: capHeight, font: badgeFont, textColor: .secondaryLabelColor, padding: 7)
                    x -= 6
                }
                accessoryWidth = bounds.width - 12 - x
            }
            // Title and subtitle share one line, Raycast style.
            let available = bounds.width - textX - accessoryWidth - 20
            let rowFont = row.fontFamily.flatMap { family in
                familyFonts[family] ?? { let f = NSFontManager.shared.font(withFamily: family, traits: [], weight: 5, size: titleFont.pointSize + 1); familyFonts[family] = f; return f }()
            } ?? titleFont
            let titleAttrs: [NSAttributedString.Key: Any] = [.font: rowFont, .foregroundColor: NSColor.labelColor, .paragraphStyle: para]
            let measured = titleWidths[index] ?? { let w = (row.title as NSString).size(withAttributes: titleAttrs).width + 2; titleWidths[index] = w; return w }()
            let titleWidth = min(available, measured)
            (row.title as NSString).draw(with: NSRect(x: textX, y: y + textY, width: titleWidth, height: lineHeight), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: titleAttrs)
            if !row.subtitle.isEmpty, available - titleWidth > 40 {
                (row.subtitle as NSString).draw(with: NSRect(x: textX + titleWidth + 9, y: y + textY, width: available - titleWidth - 9, height: lineHeight),
                                                options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                                attributes: [.font: subtitleFont, .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: para])
            }
            y += rowHeight
            index += 1
        }
    }

    /// Two halves: input on the left, answer on the right, an arrow between, label pills underneath.
    private func drawCard(_ card: AnswerCard, in rect: NSRect, selected: Bool) {
        let half = rect.width / 2
        let para = NSMutableParagraphStyle()
        para.alignment = .center
        para.lineBreakMode = .byTruncatingTail
        for (i, (text, label)) in [(card.left, card.leftLabel), (card.right, card.rightLabel)].enumerated() {
            let area = NSRect(x: rect.minX + CGFloat(i) * half + 16, y: rect.minY, width: half - 32, height: rect.height)
            let attrs: [NSAttributedString.Key: Any] = [.font: cardFont, .foregroundColor: NSColor.labelColor, .paragraphStyle: para]
            (text as NSString).draw(with: NSRect(x: area.minX, y: area.minY + 22 * scale, width: area.width, height: 32 * scale), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: attrs)
            if !label.isEmpty {
                let w = ceil((label as NSString).size(withAttributes: [.font: cardLabelFont]).width) + 16
                drawCap(label, at: NSPoint(x: area.midX - w / 2, y: area.minY + 64 * scale), height: 20 * scale, font: cardLabelFont, textColor: .secondaryLabelColor, padding: 8)
            }
        }
        NSColor.separatorColor.setFill()
        NSRect(x: rect.midX - 0.5, y: rect.minY + 14, width: 1, height: rect.height - 28).fill()
        let arrow = "→" as NSString
        let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 15, weight: .semibold), .foregroundColor: NSColor.secondaryLabelColor]
        let size = arrow.size(withAttributes: attrs)
        let disc = NSRect(x: rect.midX - 14, y: rect.midY - 14, width: 28, height: 28)
        (selected ? NSColor(calibratedWhite: 0.22, alpha: 1) : NSColor(calibratedWhite: 0.16, alpha: 1)).setFill()
        NSBezierPath(ovalIn: disc).fill()
        arrow.draw(at: NSPoint(x: disc.midX - size.width / 2, y: disc.midY - size.height / 2), withAttributes: attrs)
    }

    private func index(at point: NSPoint) -> Int? {
        var y: CGFloat = -pixelOffset
        for i in top..<rows.count {
            let h = height(of: i)
            if point.y < y + h { return point.y >= y + h - ownHeight(i) ? i : nil }
            y += h
        }
        return nil
    }

    override func mouseDown(with event: NSEvent) {
        let p = convert(event.locationInWindow, from: nil)
        guard let i = index(at: p) else { return }
        dragStart = (p, i)
        selected = i
        if event.clickCount >= 2 { onActivate() }
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let i = index(at: convert(event.locationInWindow, from: nil)) else { return }
        selected = i
        onContextMenu(i)
    }

    /// Pixel-precise like any Mac list: a trackpad moves the rows with your fingers (it used to jump a
    /// whole row per event, dozens of rows per swipe); a mouse wheel moves about a row per notch.
    override func scrollWheel(with event: NSEvent) {
        let delta = event.hasPreciseScrollingDeltas ? -event.scrollingDeltaY : -event.scrollingDeltaY * rowHeight
        guard delta != 0, !rows.isEmpty else { return }
        var total: CGFloat = 0, before: CGFloat = 0
        for i in rows.indices {
            if i == top { before = total }
            total += height(of: i)
        }
        let position = min(max(0, before + pixelOffset + delta), max(0, total - bounds.height))
        var y: CGFloat = 0, t = 0
        while t < rows.count - 1, y + height(of: t) <= position { y += height(of: t); t += 1 }
        guard t != top || position - y != pixelOffset else { return }
        top = t
        pixelOffset = position - y
        hovered = nil // the rows moved under the pointer; the next move lights the one there now
        needsDisplay = true
    }

    // MARK: Hover: the row under the pointer, lit a step lighter than the selection (Raycast)

    /// The row under the pointer, or nil. Cleared when the pointer leaves, the list scrolls or changes, and on
    /// any key (the palette's handleKey); back on the next real move. Never drawn on the selected row.
    private(set) var hovered: Int?
    /// Where the last move was: AppKit can send a move with the pointer still (a window shown under it), and a
    /// still pointer must never take the highlight back from the keys.
    private var lastPointer: NSPoint?
    /// Self-test: how many rects the hover asked to redraw (two rows' at most per move, never the list).
    private(set) var hoverRedraws = 0

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }

    override func mouseMoved(with event: NSEvent) { hover(at: convert(event.locationInWindow, from: nil)) }
    override func mouseExited(with event: NSEvent) { lastPointer = nil; setHover(nil) }

    /// The pointer at `p` (view coordinates): what a move does, and what the self-test drives.
    func hover(at p: NSPoint) {
        guard p != lastPointer else { return }
        lastPointer = p
        setHover(index(at: p))
    }

    /// A key was pressed: no highlight until the pointer moves again.
    func clearHover() { setHover(nil) }

    private func setHover(_ index: Int?) {
        let new = index.flatMap { rows.indices.contains($0) ? $0 : nil }
        guard new != hovered else { return }
        let old = hovered
        hovered = new
        for changed in [old, new] {
            guard let i = changed, let r = rowRect(i) else { continue }
            hoverRedraws += 1
            setNeedsDisplay(r)
        }
    }

    /// Row `index`'s rect (without its section header), even half scrolled out at the bottom.
    private func rowRect(_ index: Int) -> NSRect? {
        guard index >= top, index < rows.count else { return nil }
        var y: CGFloat = -pixelOffset
        for i in top..<index {
            y += height(of: i)
            if y > bounds.height { return nil }
        }
        return NSRect(x: 0, y: y + height(of: index) - ownHeight(index), width: bounds.width, height: ownHeight(index))
    }
}

// MARK: - Filter bar (clipboard type filter, Wox/Raycast style segments)

final class FilterBar: NSView {
    var items: [String] = [] { didSet { needsDisplay = true } }
    var selected = 0 { didSet { if selected != oldValue { needsDisplay = true } } }
    var hint = "⇥"
    var scale: CGFloat = 1 { didSet { needsDisplay = true } }
    var onSelect: (Int) -> Void = { _ in }
    /// A click on the ⇥ cap: the palette presses ⇥ (the next filter), as the key does.
    var onHint: (() -> Void)?
    private var frames: [NSRect] = []
    private var hintRect: NSRect?
    /// The segment (or the cap, `hintIndex`) under the pointer, lit a step lighter than the selected one.
    private(set) var hovered: Int? { didSet { if hovered != oldValue { needsDisplay = true } } }
    static let hintIndex = -1
    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override var mouseDownCanMoveWindow: Bool { false } // its clicks are buttons, not a drag of the palette

    override func draw(_ dirtyRect: NSRect) {
        let font = NSFont.systemFont(ofSize: 11.5 * scale, weight: .medium)
        let h = bounds.height
        var x: CGFloat = 0
        let oldFrames = frames, oldHint = hintRect
        defer { if frames != oldFrames || hintRect != oldHint { window?.invalidateCursorRects(for: self) } }
        frames = []
        hintRect = nil
        let widths = items.map { ceil(($0 as NSString).size(withAttributes: [.font: font]).width) + 16 * scale }
        let total = widths.reduce(0, +) + 6
        let outline = NSBezierPath(roundedRect: NSRect(x: 0.5, y: 0.5, width: total - 1, height: h - 1), xRadius: 7, yRadius: 7)
        NSColor.labelColor.withAlphaComponent(0.05).setFill()
        outline.fill()
        NSColor.labelColor.withAlphaComponent(0.1).setStroke()
        outline.stroke()
        x = 3
        for (i, item) in items.enumerated() {
            let r = NSRect(x: x, y: 3, width: widths[i], height: h - 6)
            frames.append(r)
            if i == selected || i == hovered {
                NSColor.labelColor.withAlphaComponent(i == selected ? 0.14 : 0.07).setFill()
                NSBezierPath(roundedRect: r, xRadius: 5, yRadius: 5).fill()
            }
            let attrs: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: i == selected || i == hovered ? NSColor.labelColor : NSColor.secondaryLabelColor]
            let size = (item as NSString).size(withAttributes: attrs)
            (item as NSString).draw(at: NSPoint(x: r.midX - size.width / 2, y: r.midY - size.height / 2), withAttributes: attrs)
            x += widths[i]
        }
        if !hint.isEmpty, total + 30 < bounds.width {
            let lit = hovered == Self.hintIndex && onHint != nil
            let w = drawCap(hint, at: NSPoint(x: total + 8, y: floor((h - 18 * scale) / 2)), height: 18 * scale, font: .systemFont(ofSize: 10.5 * scale, weight: .medium),
                            textColor: lit ? .labelColor : .tertiaryLabelColor, minWidth: 18 * scale)
            hintRect = NSRect(x: total + 4, y: 0, width: w + 8, height: h)
        }
    }

    /// What's under `p`: a segment's index, `hintIndex` for the ⇥ cap (when it does something), or nil.
    private func target(at p: NSPoint) -> Int? {
        if let i = frames.firstIndex(where: { $0.contains(p) }) { return i }
        if onHint != nil, let r = hintRect, r.contains(p) { return Self.hintIndex }
        return nil
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }

    override func mouseMoved(with event: NSEvent) { hovered = target(at: convert(event.locationInWindow, from: nil)) }
    override func mouseExited(with event: NSEvent) { hovered = nil }

    override func resetCursorRects() {
        for r in frames { addCursorRect(r, cursor: .pointingHand) }
        if onHint != nil, let r = hintRect { addCursorRect(r, cursor: .pointingHand) }
    }

    override func mouseDown(with event: NSEvent) {
        guard let i = target(at: convert(event.locationInWindow, from: nil)) else { return }
        if i == Self.hintIndex { onHint?() } else { selected = i; onSelect(i) }
    }
}

// MARK: - Mode chip (the mode's name before the search text)

/// A label that is a button back where Esc goes (Palette sets `onClick`): brighter under the pointer, a hand cursor.
final class ModeChip: NSTextField {
    var onClick: (() -> Void)?
    private var hovering = false { didSet { if hovering != oldValue { textColor = hovering ? .labelColor : .secondaryLabelColor } } }
    override var mouseDownCanMoveWindow: Bool { onClick == nil } // a click, not a drag of the palette
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private var tracking: NSTrackingArea?
    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) } // only ours: the text field keeps its own
        let area = NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self)
        addTrackingArea(area)
        tracking = area
    }

    override func mouseEntered(with event: NSEvent) { hovering = onClick != nil }
    override func mouseExited(with event: NSEvent) { hovering = false }
    override func resetCursorRects() { if onClick != nil { addCursorRect(bounds, cursor: .pointingHand) } }

    override func mouseDown(with event: NSEvent) {
        guard let onClick else { super.mouseDown(with: event); return }
        hovering = false
        onClick()
    }
}

// MARK: - Detail pane (clipboard and logo previews)

final class DetailView: NSView, NSTextViewDelegate {
    private let imageView = NSImageView()
    private let textView = NSTextView()
    private let scroll = NSScrollView()
    private let meta = NSTextField(labelWithString: "")

    override init(frame: NSRect) {
        super.init(frame: frame)
        imageView.imageScaling = .scaleProportionallyUpOrDown
        textView.isEditable = false
        textView.isSelectable = true
        textView.drawsBackground = false
        textView.font = .monospacedSystemFont(ofSize: 12, weight: .regular)
        textView.textContainerInset = NSSize(width: 4, height: 6)
        textView.delegate = self // an answer's code blocks have a Copy link (textView(_:clickedOnLink:at:))
        scroll.documentView = textView
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        textView.autoresizingMask = [.width]
        meta.font = .systemFont(ofSize: 11)
        meta.textColor = .secondaryLabelColor
        meta.maximumNumberOfLines = 6
        meta.lineBreakMode = .byTruncatingTail
        for v in [imageView, scroll, meta] { addSubview(v) }
    }

    required init?(coder: NSCoder) { fatalError() }

    /// "Information" rows under the preview (Raycast's clipboard detail): label left, value right.
    private var metaLines: [(String, String)] = []
    private let metaRow: CGFloat = 24, metaHeader: CGFloat = 28
    private var metaHeight: CGFloat { fullHeight || metaLines.isEmpty ? 0 : metaHeader + CGFloat(metaLines.count) * metaRow + 6 }
    /// The framed preview area (image or text) above the information rows.
    private var previewRect: NSRect {
        fullHeight ? bounds.insetBy(dx: 8, dy: 8) : NSRect(x: 12, y: metaHeight + 8, width: bounds.width - 24, height: max(40, bounds.height - metaHeight - 20))
    }

    override func layout() {
        super.layout()
        meta.isHidden = true
        let content = previewRect
        imageView.frame = content.insetBy(dx: 10, dy: 10)
        scroll.frame = fullHeight ? content : content.insetBy(dx: 4, dy: 4)
        textView.frame = NSRect(origin: .zero, size: NSSize(width: scroll.frame.width, height: max(scroll.frame.height, textView.frame.height)))
    }

    private var separatorVisible = true { didSet { needsDisplay = true } }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.separatorColor.setFill()
        if !fullHeight { NSRect(x: 0, y: 0, width: 1, height: bounds.height).fill() }
        guard !fullHeight else { return }
        if !imageView.isHidden || !scroll.isHidden {
            let frame = NSBezierPath(roundedRect: previewRect.insetBy(dx: 0.5, dy: 0.5), xRadius: 10, yRadius: 10)
            NSColor.labelColor.withAlphaComponent(0.035).setFill()
            frame.fill()
            NSColor.labelColor.withAlphaComponent(0.1).setStroke()
            frame.lineWidth = 1
            frame.stroke()
        }
        guard !metaLines.isEmpty else { return }
        let x = 14.0, w = bounds.width - 28
        var y = metaHeight - metaHeader
        ("Information" as NSString).draw(at: NSPoint(x: x, y: y + 7), withAttributes: [.font: NSFont.systemFont(ofSize: 11.5, weight: .semibold), .foregroundColor: NSColor.secondaryLabelColor])
        let para = NSMutableParagraphStyle()
        para.alignment = .right
        para.lineBreakMode = .byTruncatingTail
        for (n, line) in metaLines.enumerated() {
            let (label, value) = line
            y -= metaRow
            NSColor.separatorColor.setFill()
            NSRect(x: x, y: y + metaRow - 0.5, width: w, height: 0.5).fill()
            let labelAttrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.secondaryLabelColor]
            let lw = ceil((label as NSString).size(withAttributes: labelAttrs).width)
            (label as NSString).draw(at: NSPoint(x: x, y: y + 4), withAttributes: labelAttrs)
            var valueAttrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.labelColor, .paragraphStyle: para]
            if n == copiedRow { valueAttrs[.foregroundColor] = NSColor.secondaryLabelColor }
            else if n == hoveredValue { valueAttrs[.underlineStyle] = NSUnderlineStyle.single.rawValue }
            let shown = n == copiedRow ? "Copied" : value
            (shown as NSString).draw(with: NSRect(x: x + lw + 12, y: y + 4, width: w - lw - 12, height: 16), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                     attributes: valueAttrs)
        }
    }

    // MARK: Mouse: an Information value copies itself, "Copied" for a moment (the palette stays)

    /// What a click on a value does with it (the self-test swaps it for a recorder).
    var copyValue: (String) -> Void = { text in
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }
    /// The value under the pointer (underlined), and the one reading "Copied".
    private var hoveredValue: Int? { didSet { if hoveredValue != oldValue { needsDisplay = true } } }
    private(set) var copiedRow: Int?
    private var copiedGeneration = 0

    /// Where value `i` is drawn (right-aligned after its label), for clicks and the hand cursor.
    private func valueRect(_ i: Int) -> NSRect? {
        guard !fullHeight, metaLines.indices.contains(i) else { return nil }
        let x: CGFloat = 14, w = bounds.width - 28
        let y = metaHeight - metaHeader - CGFloat(i + 1) * metaRow
        let font = NSFont.systemFont(ofSize: 12)
        let lw = ceil((metaLines[i].0 as NSString).size(withAttributes: [.font: font]).width)
        let area = w - lw - 12
        let vw = min(area, ceil((metaLines[i].1 as NSString).size(withAttributes: [.font: font]).width))
        guard vw > 0 else { return nil }
        return NSRect(x: x + w - vw - 2, y: y, width: vw + 4, height: metaRow)
    }

    private func valueIndex(at event: NSEvent) -> Int? {
        let p = convert(event.locationInWindow, from: nil)
        return metaLines.indices.first { valueRect($0)?.contains(p) == true }
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }

    override func mouseMoved(with event: NSEvent) { hoveredValue = valueIndex(at: event) }
    override func mouseExited(with event: NSEvent) { hoveredValue = nil }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func resetCursorRects() {
        for i in metaLines.indices { if let r = valueRect(i) { addCursorRect(r, cursor: .pointingHand) } }
    }

    override func mouseDown(with event: NSEvent) {
        guard let i = valueIndex(at: event) else { super.mouseDown(with: event); return }
        clickValue(i)
    }

    /// Value `i` clicked (mouseDown, or the self-test): copied, and it reads "Copied" for 1.2 s.
    func clickValue(_ i: Int) {
        guard metaLines.indices.contains(i) else { return }
        copyValue(metaLines[i].1)
        copiedRow = i
        copiedGeneration += 1
        let generation = copiedGeneration
        needsDisplay = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) { [weak self] in
            guard let self, self.copiedGeneration == generation else { return }
            self.copiedRow = nil
            self.needsDisplay = true
        }
    }

    /// Self-test: the Information rows shown, and where value `i` is (view coordinates).
    var metaLinesForTests: [(String, String)] { metaLines }
    func valuePointForTests(_ i: Int) -> NSPoint? { valueRect(i).map { NSPoint(x: $0.midX, y: $0.midY) } }

    // MARK: Copy links in rich text (an AI answer's code blocks)

    /// A `.link` value that copies the rest of the string instead of opening it (PaletteAI.transcript).
    static let copyLinkPrefix = "bp-copy:"

    func textView(_ textView: NSTextView, clickedOnLink link: Any, at charIndex: Int) -> Bool {
        guard let s = link as? String, s.hasPrefix(Self.copyLinkPrefix) else { return false } // other links open as before
        copyValue(String(s.dropFirst(Self.copyLinkPrefix.count)))
        if let storage = textView.textStorage, charIndex < storage.length {
            var range = NSRange(location: 0, length: 0)
            _ = storage.attribute(.link, at: charIndex, effectiveRange: &range)
            storage.replaceCharacters(in: range, with: "Copied")
            storage.removeAttribute(.link, range: NSRange(location: range.location, length: 6))
        }
        return true
    }

    /// Rich text filling the whole pane (AI chat); no image or metadata block.
    /// What the pane shows as text (the self-test).
    var textForTests: String { textView.string }

    func showAttributed(_ text: NSAttributedString, scrollToEnd: Bool) {
        imageView.isHidden = true
        scroll.isHidden = false
        metaLines = []
        copiedRow = nil
        hoveredValue = nil
        window?.invalidateCursorRects(for: self)
        separatorVisible = false
        fullHeight = true
        needsDisplay = true
        textView.textStorage?.setAttributedString(text)
        needsLayout = true
        layoutSubtreeIfNeeded()
        if scrollToEnd { textView.scrollToEndOfDocument(nil) }
    }

    private var fullHeight = false

    func show(text: String?, image: NSImage?, meta lines: [(String, String)]) {
        fullHeight = false
        textView.font = .monospacedSystemFont(ofSize: 12, weight: .regular)
        imageView.isHidden = image == nil
        scroll.isHidden = text == nil
        imageView.image = image
        textView.string = String((text ?? "").prefix(20_000))
        textView.scrollToBeginningOfDocument(nil)
        metaLines = Array(lines.filter { !$0.1.isEmpty }.map { ($0.0, $0.1.replacingOccurrences(of: "\n", with: " ")) }.prefix(7))
        copiedRow = nil
        hoveredValue = nil
        window?.invalidateCursorRects(for: self) // the values' hand cursor
        separatorVisible = !metaLines.isEmpty
        needsLayout = true
        needsDisplay = true
    }
}

// MARK: - Action panel (⌘K)

struct PaletteAction {
    let title: String
    let shortcut: String
    let run: () -> Void

    /// Whether a key event is this action's shortcut ("⌘↵", "⇧↵", "⌘S", "⌃X", "⌘⇧F").
    func matches(_ event: NSEvent) -> Bool {
        guard !shortcut.isEmpty else { return false }
        var key = shortcut
        var mods: NSEvent.ModifierFlags = []
        for (symbol, flag) in [("⌘", NSEvent.ModifierFlags.command), ("⇧", .shift), ("⌥", .option), ("⌃", .control)] where key.contains(symbol) {
            mods.insert(flag)
            key = key.replacingOccurrences(of: symbol, with: "")
        }
        guard event.modifierFlags.intersection([.command, .shift, .option, .control]) == mods else { return false }
        switch key {
        case "↵": return [36, 76].contains(Int(event.keyCode))
        case "⌫": return event.keyCode == 51
        default: return key.count == 1 && event.charactersIgnoringModifiers?.lowercased() == key.lowercased()
        }
    }
}

final class ActionPanelView: NSView {
    /// Every action for the selection; `actions` is what the typed filter leaves (what's drawn and run).
    var all: [PaletteAction] = [] { didSet { filter = ""; applyFilter(); openedAt = CACurrentMediaTime(); pressedInside = false; rightMoved = false } }
    private var openedAt: CFTimeInterval = 0
    private var pressedInside = false
    private var rightMoved = false
    var filter = "" { didSet { if filter != oldValue { applyFilter() } } }
    /// The selected item's name, shown above the actions (Raycast 2).
    var title = "" { didSet { needsDisplay = true } }
    private(set) var actions: [PaletteAction] = [] { didSet { selected = 0; top = 0; needsDisplay = true } }
    private func applyFilter() {
        let words = filter.lowercased().split(separator: " ")
        actions = words.isEmpty ? all : all.filter { a in words.allSatisfy { a.title.lowercased().contains($0) } }
    }
    var selected = 0 { didSet { keepVisible(); needsDisplay = true } }
    /// First drawn row: extensions can have more actions than fit, so the list scrolls with the selection.
    private var top = 0
    var scale: CGFloat = 1 { didSet { needsDisplay = true } }
    private var headerHeight: CGFloat { round(30 * scale) }
    private var searchHeight: CGFloat { round(42 * scale) }
    private var fitting: Int { max(1, Int((bounds.height - headerHeight - searchHeight - 4) / rowHeight)) }
    private func keepVisible() {
        if selected < top { top = selected } else if selected >= top + fitting { top = selected - fitting + 1 }
    }
    var onActivate: (Int) -> Void = { _ in }
    var rowHeight: CGFloat { round(34 * scale) }
    /// The middle of a drawn row, in window coordinates (self-test clicks).
    func windowPoint(ofRow i: Int) -> NSPoint? {
        guard i >= top, i < top + fitting else { return nil }
        return convert(NSPoint(x: bounds.midX, y: headerHeight + (CGFloat(i - top) + 0.5) * rowHeight), to: nil)
    }
    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override init(frame: NSRect) { super.init(frame: frame); wantsLayer = true }
    required init?(coder: NSCoder) { fatalError() }

    var preferredHeight: CGFloat { CGFloat(all.count) * rowHeight + headerHeight + searchHeight + 4 } // stays put while filtering

    private var titleFont: NSFont { .systemFont(ofSize: 13.5 * scale) }
    private var capFont: NSFont { .systemFont(ofSize: 11 * scale, weight: .medium) }

    /// "⌘⇧F" → ["⌘", "⇧", "F"]; free text like "↵  (⌘S)" stays text (nil).
    static func keycaps(_ shortcut: String) -> [String]? {
        guard !shortcut.isEmpty, !shortcut.contains(" "), !shortcut.contains("(") else { return nil }
        var caps: [String] = []
        var rest = ""
        for ch in shortcut {
            if "⌘⇧⌥⌃".contains(ch) { caps.append(String(ch)) } else { rest.append(ch) }
        }
        if !rest.isEmpty { caps.append(rest.count == 1 ? rest.uppercased() : rest) }
        return caps
    }

    override func draw(_ dirtyRect: NSRect) {
        let bg = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 12, yRadius: 12)
        NSColor(calibratedWhite: 0.13, alpha: 0.98).setFill()
        bg.fill()
        NSColor.labelColor.withAlphaComponent(0.14).setStroke()
        bg.lineWidth = 1
        bg.stroke()
        (title as NSString).draw(with: NSRect(x: 14, y: 9, width: bounds.width - 28, height: 16), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                 attributes: [.font: NSFont.systemFont(ofSize: 11.5, weight: .semibold), .foregroundColor: NSColor.secondaryLabelColor])
        for (i, a) in actions.enumerated() where i >= top && i < top + fitting {
            let y = headerHeight + CGFloat(i - top) * rowHeight
            let rect = NSRect(x: 5, y: y, width: bounds.width - 10, height: rowHeight)
            if i == selected {
                NSColor.labelColor.withAlphaComponent(0.1).setFill()
                NSBezierPath(roundedRect: rect, xRadius: 8, yRadius: 8).fill()
            }
            var right = bounds.width - 14
            if let caps = Self.keycaps(a.shortcut) {
                for key in caps.reversed() {
                    let w = max(20, ceil((key as NSString).size(withAttributes: [.font: capFont]).width) + 10)
                    right -= w
                    drawCap(key, at: NSPoint(x: right, y: y + floor((rowHeight - 19 * scale) / 2)), height: 19 * scale, font: capFont, minWidth: 20 * scale)
                    right -= 3
                }
            } else if !a.shortcut.isEmpty {
                let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.secondaryLabelColor]
                let w = (a.shortcut as NSString).size(withAttributes: attrs).width
                right -= w
                (a.shortcut as NSString).draw(at: NSPoint(x: right, y: y + 9), withAttributes: attrs)
            }
            (a.title as NSString).draw(with: NSRect(x: 16, y: y + floor((rowHeight - 18 * scale) / 2), width: max(0, right - 24), height: 18 * scale), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                       attributes: [.font: titleFont, .foregroundColor: NSColor.labelColor])
        }
        // "Search for actions…" at the bottom, as in Raycast 2.
        let searchTop = bounds.height - searchHeight
        NSColor.separatorColor.setFill()
        NSRect(x: 0, y: searchTop, width: bounds.width, height: 1).fill()
        let text = NSMutableAttributedString()
        if filter.isEmpty {
            text.append(NSAttributedString(string: "Search for actions…", attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: NSColor.tertiaryLabelColor]))
        } else {
            text.append(NSAttributedString(string: filter, attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: NSColor.labelColor]))
            if actions.isEmpty { text.append(NSAttributedString(string: "   no matching actions", attributes: [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.tertiaryLabelColor])) }
        }
        text.draw(at: NSPoint(x: 16, y: searchTop + 12))
    }

    // MARK: Mouse: a menu as well as a keyboard list

    /// The row under the pointer, if it's on one.
    private func row(at event: NSEvent) -> Int? {
        let p = convert(event.locationInWindow, from: nil)
        guard p.y >= headerHeight, p.y < bounds.height - searchHeight, p.x >= 0, p.x <= bounds.width else { return nil }
        let i = Int((p.y - headerHeight) / rowHeight) + top
        return actions.indices.contains(i) && i < top + fitting ? i : nil
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .activeAlways, .inVisibleRect], owner: self))
    }

    /// Hovering selects, as in a menu; the keys carry on from there.
    override func mouseMoved(with event: NSEvent) {
        if let i = row(at: event), i != selected { selected = i }
    }

    /// Press, move to an action and release, or click: the action runs on release, on the row it ends on.
    override func mouseDown(with event: NSEvent) {
        pressedInside = true
        if let i = row(at: event) { selected = i }
    }
    override func mouseDragged(with event: NSEvent) { mouseMoved(with: event) }
    override func mouseUp(with event: NSEvent) {
        defer { pressedInside = false }
        guard pressedInside, let i = row(at: event) else { return }
        selected = i
        onActivate(i)
    }
    /// A right-click opened the panel: releasing the button on an action runs it, like a context menu,
    /// but only once the pointer has moved onto it or the button was held (not the release of the click
    /// that opened the panel, wherever the panel happens to be under the pointer).
    override func rightMouseUp(with event: NSEvent) {
        guard rightMoved || CACurrentMediaTime() - openedAt > 0.4, let i = row(at: event) else { rightMoved = false; return }
        rightMoved = false
        selected = i
        onActivate(i)
    }
    override func rightMouseDragged(with event: NSEvent) {
        if let i = row(at: event), i != selected { rightMoved = true }
        mouseMoved(with: event)
    }

    /// Long lists (extensions') scroll under the pointer too.
    override func scrollWheel(with event: NSEvent) {
        let steps = event.hasPreciseScrollingDeltas ? event.scrollingDeltaY / rowHeight : event.scrollingDeltaY
        scrollAccumulator -= steps
        let whole = Int(scrollAccumulator.rounded(.towardZero))
        guard whole != 0 else { return }
        scrollAccumulator -= CGFloat(whole)
        let maxTop = max(0, actions.count - fitting)
        let next = min(max(0, top + whole), maxTop)
        guard next != top else { return }
        top = next
        if selected < top { selected = top } else if selected >= top + fitting { selected = top + fitting - 1 }
        needsDisplay = true
    }
    private var scrollAccumulator: CGFloat = 0
}

// MARK: - Footer

final class FooterView: NSView {
    /// `preview`: text shown above the hint while the pointer rests on it (an image's OCR text).
    struct Hint: Equatable {
        let label: String
        let keys: [String]
        var preview: String? = nil
    }
    /// A click on a hint: the palette presses its keys, so it does exactly what the shortcut does.
    var onClick: ((Hint) -> Void)?
    /// A click on the left pill, when `leftClickable` (where ⇥ cycles a filter the pill names: the palette presses ⇥).
    var onLeftClick: (() -> Void)?
    var leftClickable = false { didSet { if leftClickable != oldValue { needsDisplay = true } } }
    /// `hovered` for the left pill.
    static let leftIndex = -1
    private var hintRects: [(rect: NSRect, index: Int)] = []
    private var leftRect: NSRect?
    private var hovered: Int? {
        didSet {
            guard hovered != oldValue else { return }
            needsDisplay = true
            schedulePreview()
        }
    }
    var left = "" { didSet { if left != oldValue { needsDisplay = true } } }
    /// Right side, Raycast 2 style: one floating pill with "Open ↵ | Actions ⌘ K".
    var hints: [Hint] = [] { didSet { if hints != oldValue { needsDisplay = true } } }
    /// Left text in its own pill (the mode name or a status), or plain grey text (root hints).
    var leftPill = false { didSet { if leftPill != oldValue { needsDisplay = true } } }
    /// A status in the left pill, Raycast style: a spinner while working, then ✓ or ! (wins over `left`).
    enum StatusKind { case progress, success, failure }
    var status: (text: String, kind: StatusKind)? {
        didSet {
            needsDisplay = true
            spinTimer?.invalidate()
            spinTimer = nil
            if status?.kind == .progress {
                spinTimer = Timer.scheduledTimer(withTimeInterval: 1.0 / 20, repeats: true) { [weak self] _ in
                    self?.spin += 0.35
                    self?.needsDisplay = true
                }
            }
        }
    }
    private var spinTimer: Timer?
    private var spin: CGFloat = 0
    /// No pill behind the hints (the "Ask AI ⇥" hint in the search field).
    var plain = false
    override var isFlipped: Bool { true }

    var scale: CGFloat = 1 { didSet { needsDisplay = true } }
    private var labelAttrs: [NSAttributedString.Key: Any] { [.font: NSFont.systemFont(ofSize: 12 * scale, weight: .medium), .foregroundColor: NSColor.labelColor.withAlphaComponent(0.8)] }
    private var secondaryAttrs: [NSAttributedString.Key: Any] { [.font: NSFont.systemFont(ofSize: 12 * scale), .foregroundColor: NSColor.secondaryLabelColor] }
    private var capFont: NSFont { .systemFont(ofSize: 11 * scale, weight: .medium) }
    private var capHeight: CGFloat { round(18 * scale) }

    private func drawStatus(_ s: (text: String, kind: StatusKind), maxX: CGFloat, pillY: CGFloat, pillHeight: CGFloat) {
        var attrs = labelAttrs
        let para = NSMutableParagraphStyle()
        para.lineBreakMode = .byTruncatingTail
        attrs[.paragraphStyle] = para
        let icon = round(12 * scale)
        let textWidth = min(max(0, maxX - 60), ceil((s.text as NSString).size(withAttributes: attrs).width) + 2)
        pill(NSRect(x: 10, y: pillY, width: textWidth + icon + 32, height: pillHeight))
        let c = NSPoint(x: 22 + icon / 2, y: pillY + pillHeight / 2)
        switch s.kind {
        case .progress:
            let arc = NSBezierPath()
            arc.appendArc(withCenter: c, radius: icon / 2 - 1, startAngle: spin * 57, endAngle: spin * 57 + 270)
            arc.lineWidth = 1.6
            arc.lineCapStyle = .round
            NSColor.labelColor.withAlphaComponent(0.8).setStroke()
            arc.stroke()
        case .success, .failure:
            let symbol = NSImage(systemSymbolName: s.kind == .success ? "checkmark.circle.fill" : "exclamationmark.circle.fill", accessibilityDescription: nil)?
                .withSymbolConfiguration(.init(pointSize: icon, weight: .semibold).applying(.init(paletteColors: [s.kind == .success ? .systemGreen : .systemRed])))
            symbol?.draw(in: NSRect(x: c.x - icon / 2, y: c.y - icon / 2, width: icon, height: icon), from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        }
        (s.text as NSString).draw(with: NSRect(x: 22 + icon + 8, y: pillY + floor((pillHeight - 16 * scale) / 2), width: textWidth, height: 16 * scale),
                                  options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: attrs)
    }

    private func pill(_ rect: NSRect) {
        let path = NSBezierPath(roundedRect: rect.insetBy(dx: 0.5, dy: 0.5), xRadius: rect.height / 2.6, yRadius: rect.height / 2.6)
        NSColor.labelColor.withAlphaComponent(0.06).setFill()
        path.fill()
        NSColor.labelColor.withAlphaComponent(0.1).setStroke()
        path.lineWidth = 1
        path.stroke()
    }

    /// Width of the hints group (label, gap, caps…, separators).
    private var hintsWidth: CGFloat {
        var w: CGFloat = 0
        for (n, hint) in hints.enumerated() {
            if n > 0 { w += 21 }
            w += ceil((hint.label as NSString).size(withAttributes: n == 0 ? labelAttrs : secondaryAttrs).width) + 6
            for key in hint.keys { w += max(capHeight, ceil((key as NSString).size(withAttributes: [.font: capFont]).width) + 10) + 3 }
        }
        return w
    }

    override func draw(_ dirtyRect: NSRect) {
        let pillHeight: CGFloat = round(28 * scale)
        let pillY = floor((bounds.height - pillHeight) / 2)
        var x = bounds.width - (plain ? 0 : 10)
        // The hand cursor follows the buttons' rects: rebuilt only when they moved (the spinner redraws 20 times a second).
        let oldRects = hintRects.map(\.rect), oldLeft = leftRect
        defer { if hintRects.map(\.rect) != oldRects || leftRect != oldLeft { window?.invalidateCursorRects(for: self) } }
        hintRects = []
        leftRect = nil
        if !hints.isEmpty {
            let groupWidth = hintsWidth
            if !plain { pill(NSRect(x: x - groupWidth - 20, y: pillY, width: groupWidth + 20, height: pillHeight)); x -= 10 }
            let capY = floor((bounds.height - capHeight) / 2)
            for (n, hint) in hints.enumerated().reversed() {
                let hintEnd = x
                // Where this hint will sit, measured first so the hover highlight goes under it.
                var width = ceil((hint.label as NSString).size(withAttributes: n == 0 ? labelAttrs : secondaryAttrs).width) + 3
                for key in hint.keys { width += max(capHeight, ceil((key as NSString).size(withAttributes: [.font: capFont]).width) + 10) + 3 }
                let hit = NSRect(x: hintEnd - width - 5, y: pillY + 3, width: width + 7, height: pillHeight - 6)
                hintRects.append((hit, n))
                if hovered == n, onClick != nil { // the plain "Ask AI ⇥" too: it's a button as well
                    NSColor.labelColor.withAlphaComponent(0.08).setFill()
                    NSBezierPath(roundedRect: hit, xRadius: hit.height / 3, yRadius: hit.height / 3).fill()
                }
                for key in hint.keys.reversed() {
                    let w = max(capHeight, ceil((key as NSString).size(withAttributes: [.font: capFont]).width) + 10)
                    x -= w
                    drawCap(key, at: NSPoint(x: x, y: capY), height: capHeight, font: capFont, minWidth: capHeight)
                    x -= 3
                }
                let attrs = n == 0 ? labelAttrs : secondaryAttrs
                let size = (hint.label as NSString).size(withAttributes: attrs)
                x -= ceil(size.width) + 3
                (hint.label as NSString).draw(at: NSPoint(x: x, y: floor((bounds.height - size.height) / 2)), withAttributes: attrs)
                if n > 0 {
                    x -= 10
                    NSColor.separatorColor.setFill()
                    NSRect(x: x, y: capY + 2, width: 1, height: capHeight - 4).fill()
                    x -= 10
                }
            }
            x -= plain ? 0 : 20
        }
        if let status {
            drawStatus(status, maxX: x - 20, pillY: pillY, pillHeight: pillHeight)
            return
        }
        guard !left.isEmpty else { return }
        let para = NSMutableParagraphStyle()
        para.lineBreakMode = .byTruncatingTail
        var attrs = secondaryAttrs
        attrs[.paragraphStyle] = para
        let maxWidth = max(0, x - 30)
        let textWidth = min(maxWidth, ceil((left as NSString).size(withAttributes: attrs).width) + 2)
        if leftPill {
            let pillRect = NSRect(x: 10, y: pillY, width: textWidth + 24, height: pillHeight)
            pill(pillRect)
            if leftClickable, onLeftClick != nil {
                leftRect = pillRect
                if hovered == Self.leftIndex { // lit like a hint under the pointer
                    NSColor.labelColor.withAlphaComponent(0.06).setFill()
                    NSBezierPath(roundedRect: pillRect.insetBy(dx: 0.5, dy: 0.5), xRadius: pillRect.height / 2.6, yRadius: pillRect.height / 2.6).fill()
                }
            }
            attrs[.foregroundColor] = NSColor.labelColor.withAlphaComponent(0.75)
            (left as NSString).draw(with: NSRect(x: 22, y: pillY + floor((pillHeight - 16 * scale) / 2), width: textWidth, height: 16 * scale), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: attrs)
        } else {
            (left as NSString).draw(with: NSRect(x: 16, y: pillY + floor((pillHeight - 16 * scale) / 2), width: maxWidth, height: 16 * scale), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: attrs)
        }
    }

    // MARK: Mouse: hints are buttons, Raycast style

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }

    /// `--snapshot`: the hover highlight without a pointer.
    func hoverForSnapshot(_ index: Int?) { hovered = index; previewTimer?.invalidate() }

    private func hint(at event: NSEvent) -> Int? {
        let p = convert(event.locationInWindow, from: nil)
        return hintRects.first { $0.rect.contains(p) }?.index
    }

    /// The left pill under the pointer, when it's a button.
    private func onLeft(_ event: NSEvent) -> Bool {
        guard let leftRect, onLeftClick != nil else { return false }
        return leftRect.contains(convert(event.locationInWindow, from: nil))
    }

    override func mouseMoved(with event: NSEvent) { hovered = onLeft(event) ? Self.leftIndex : onClick == nil ? nil : hint(at: event) }
    override func mouseExited(with event: NSEvent) { hovered = nil }

    override func resetCursorRects() {
        if onClick != nil { for h in hintRects { addCursorRect(h.rect, cursor: .pointingHand) } }
        if let leftRect, onLeftClick != nil { addCursorRect(leftRect, cursor: .pointingHand) }
    }

    override func mouseDown(with event: NSEvent) {
        if onLeft(event), let onLeftClick { closePreview(); onLeftClick(); return }
        guard let n = hint(at: event), hints.indices.contains(n), let onClick else { super.mouseDown(with: event); return }
        closePreview()
        onClick(hints[n])
    }

    /// Self-test: a click on the left pill as mouseDown takes it (false when the pill isn't a button).
    func clickLeftForTests() -> Bool {
        guard leftPill, leftClickable, status == nil, !left.isEmpty, let onLeftClick else { return false }
        onLeftClick()
        return true
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if window == nil { hovered = nil; closePreview() }
    }

    // MARK: Hover preview

    private var previewTimer: Timer?
    private var popover: NSPopover?

    private func schedulePreview() {
        previewTimer?.invalidate()
        closePreview()
        guard let n = hovered, hints.indices.contains(n), let text = hints[n].preview, !text.isEmpty else { return }
        previewTimer = Timer.scheduledTimer(withTimeInterval: 0.35, repeats: false) { [weak self] _ in self?.showPreview(text, for: n) }
    }

    private func showPreview(_ text: String, for n: Int) {
        guard hovered == n, window?.isVisible == true, let rect = hintRects.first(where: { $0.index == n })?.rect else { return }
        let label = NSTextField(wrappingLabelWithString: text)
        label.font = .systemFont(ofSize: 12)
        label.textColor = .labelColor
        label.maximumNumberOfLines = 12
        label.lineBreakMode = .byTruncatingTail
        label.preferredMaxLayoutWidth = 320
        let size = label.sizeThatFits(NSSize(width: 320, height: 400))
        let controller = NSViewController()
        let content = NSView(frame: NSRect(x: 0, y: 0, width: min(320, size.width) + 24, height: min(400, size.height) + 20))
        label.frame = content.bounds.insetBy(dx: 12, dy: 10)
        content.addSubview(label)
        controller.view = content
        let p = NSPopover()
        p.contentViewController = controller
        p.behavior = .semitransient
        p.animates = true
        p.show(relativeTo: rect, of: self, preferredEdge: .minY) // flipped: above the footer
        popover = p
    }

    private func closePreview() {
        previewTimer?.invalidate()
        previewTimer = nil
        popover?.performClose(nil)
        popover = nil
    }
}

// MARK: - HUD ("Copied to clipboard")

enum HUD {
    private static var window: NSPanel?
    private static var hideWork: DispatchWorkItem?

    static func show(_ text: String) {
        let label = NSTextField(labelWithString: text)
        label.font = .systemFont(ofSize: 13, weight: .medium)
        label.sizeToFit()
        let size = NSSize(width: label.frame.width + 32, height: 34)
        let panel = window ?? {
            let p = NSPanel(contentRect: NSRect(origin: .zero, size: size), styleMask: [.nonactivatingPanel, .borderless], backing: .buffered, defer: false)
            p.level = .statusBar
            p.isOpaque = false
            p.backgroundColor = .clear
            p.ignoresMouseEvents = true
            p.collectionBehavior = [.canJoinAllSpaces, .transient]
            window = p
            return p
        }()
        let blur = NSVisualEffectView(frame: NSRect(origin: .zero, size: size))
        blur.material = .hudWindow
        blur.state = .active
        blur.wantsLayer = true
        blur.layer?.cornerRadius = 17
        label.frame.origin = NSPoint(x: 16, y: (size.height - label.frame.height) / 2)
        blur.addSubview(label)
        panel.contentView = blur
        panel.setContentSize(size)
        if let screen = NSScreen.main {
            panel.setFrameOrigin(NSPoint(x: screen.visibleFrame.midX - size.width / 2, y: screen.visibleFrame.minY + 80))
        }
        panel.alphaValue = 1
        panel.orderFrontRegardless()
        hideWork?.cancel()
        let work = DispatchWorkItem { panel.orderOut(nil) }
        hideWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.3, execute: work)
    }
}
