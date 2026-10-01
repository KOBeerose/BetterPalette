// Palette views. Hot surfaces (results, actions) are drawn in one pass: no per-row view
// hierarchies or Auto Layout, which cost 2-3 frames per keystroke in the spike.

import AppKit

final class LauncherPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
    /// Sees every key before the field editor; returns true when it handled the key.
    var keyHandler: ((NSEvent) -> Bool)?
    var onInput: ((NSEvent) -> Void)?
    var onFlagsChanged: ((NSEvent.ModifierFlags) -> Void)?

    override func sendEvent(_ event: NSEvent) {
        if event.type == .flagsChanged { onFlagsChanged?(event.modifierFlags) }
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
    var rows: [Row] = [] { didSet { top = 0; needsDisplay = true } }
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

    /// Replaces the rows (same count and order) without resetting scroll or selection.
    func setRows(_ new: [Row], keepingSelection index: Int) {
        let savedTop = top
        rows = new
        top = min(savedTop, max(0, rows.count - 1))
        selected = min(index, max(0, rows.count - 1))
        needsDisplay = true
    }
    let rowHeight: CGFloat = 38
    let cardHeight: CGFloat = 104
    let sectionHeight: CGFloat = 24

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
        var y: CGFloat = 0, i = start
        while i < rows.count, y + height(of: i) <= bounds.height { y += height(of: i); i += 1 }
        return max(start, i - 1)
    }

    private func keepVisible() {
        if selected < top { top = selected; return }
        while selected > lastVisible(from: top) && top < rows.count - 1 { top += 1 }
    }

    private static let titleFont = NSFont.systemFont(ofSize: 14)
    private static let subtitleFont = NSFont.systemFont(ofSize: 14) // same size as the title, in grey (Raycast 2)
    private static let accessoryFont = NSFont.systemFont(ofSize: 13)
    private static let cardFont = NSFont.systemFont(ofSize: 24, weight: .medium)
    private static let cardLabelFont = NSFont.systemFont(ofSize: 11, weight: .medium)
    private static let sectionFont = NSFont.systemFont(ofSize: 11, weight: .semibold)
    private static let glyphFont = NSFont.systemFont(ofSize: 20)
    private static let capFont = NSFont.systemFont(ofSize: 11, weight: .medium)
    private static let badgeFont = NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .regular)

    /// The row's rect in view coordinates, if it's on screen (context menus pop up under it).
    func rect(of index: Int) -> NSRect? {
        guard index >= top else { return nil }
        var y: CGFloat = 0
        for i in top..<rows.count {
            let h = height(of: i)
            if i == index { return y + h > bounds.height ? nil : NSRect(x: 0, y: y + h - ownHeight(i), width: bounds.width, height: ownHeight(i)) }
            y += h
        }
        return nil
    }

    override func draw(_ dirtyRect: NSRect) {
        var y: CGFloat = 0
        var index = top
        let para = NSMutableParagraphStyle()
        para.lineBreakMode = .byTruncatingTail
        while index < rows.count, y < bounds.height {
            let row = rows[index]
            if y + height(of: index) > bounds.height + 1 { break } // no half-drawn rows under the footer
            if let section = row.section {
                (section as NSString).draw(at: NSPoint(x: 14, y: y + 6), withAttributes: [.font: Self.sectionFont, .foregroundColor: NSColor.secondaryLabelColor])
                y += sectionHeight
            }
            let rect = NSRect(x: 0, y: y, width: bounds.width, height: ownHeight(index))
            let isSelected = index == selected
            if isSelected {
                NSColor.labelColor.withAlphaComponent(0.1).setFill()
                NSBezierPath(roundedRect: rect.insetBy(dx: 4, dy: 1), xRadius: 8, yRadius: 8).fill()
            }
            if let card = row.card {
                drawCard(card, in: rect.insetBy(dx: 4, dy: 1), selected: isSelected)
                y += cardHeight
                index += 1
                continue
            }
            let iconRect = NSRect(x: 15, y: y + 8, width: 22, height: 22)
            if let glyph = row.glyph {
                (glyph as NSString).draw(in: iconRect.offsetBy(dx: 0, dy: -2), withAttributes: [.font: Self.glyphFont])
            } else {
                row.icon?.draw(in: iconRect, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
            }
            var accessoryWidth: CGFloat = 0
            let number = index - top + 1
            if showNumbers, number <= 9 {
                var x = bounds.width - 12
                for key in [String(number), "⌘"] {
                    let w = drawCap(key, at: NSPoint(x: x - 20, y: y + 10), font: Self.capFont, minWidth: 20)
                    x -= w + 3
                }
                accessoryWidth = bounds.width - 12 - x
            } else {
                if !row.accessory.isEmpty {
                    accessoryWidth = min(200, (row.accessory as NSString).size(withAttributes: [.font: Self.accessoryFont]).width + 8)
                    (row.accessory as NSString).draw(with: NSRect(x: bounds.width - accessoryWidth - 12, y: y + 10, width: accessoryWidth, height: 18),
                                                     options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                                     attributes: [.font: Self.accessoryFont, .foregroundColor: NSColor.secondaryLabelColor])
                }
                var x = bounds.width - 12 - accessoryWidth - (row.accessory.isEmpty ? 0 : 6)
                for badge in row.badges.reversed() {
                    let w = ceil((badge as NSString).size(withAttributes: [.font: Self.badgeFont]).width) + 14
                    x -= w
                    drawCap(badge, at: NSPoint(x: x, y: y + 10), font: Self.badgeFont, textColor: .secondaryLabelColor, padding: 7)
                    x -= 6
                }
                accessoryWidth = bounds.width - 12 - x
            }
            // Title and subtitle share one line, Raycast style.
            let textX: CGFloat = 48
            let available = bounds.width - textX - accessoryWidth - 20
            let titleAttrs: [NSAttributedString.Key: Any] = [.font: Self.titleFont, .foregroundColor: NSColor.labelColor, .paragraphStyle: para]
            let titleWidth = min(available, (row.title as NSString).size(withAttributes: titleAttrs).width + 2)
            (row.title as NSString).draw(with: NSRect(x: textX, y: y + 10, width: titleWidth, height: 18), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: titleAttrs)
            if !row.subtitle.isEmpty, available - titleWidth > 40 {
                (row.subtitle as NSString).draw(with: NSRect(x: textX + titleWidth + 9, y: y + 10, width: available - titleWidth - 9, height: 18),
                                                options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                                attributes: [.font: Self.subtitleFont, .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: para])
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
            let attrs: [NSAttributedString.Key: Any] = [.font: Self.cardFont, .foregroundColor: NSColor.labelColor, .paragraphStyle: para]
            (text as NSString).draw(with: NSRect(x: area.minX, y: area.minY + 22, width: area.width, height: 32), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: attrs)
            if !label.isEmpty {
                let w = ceil((label as NSString).size(withAttributes: [.font: Self.cardLabelFont]).width) + 16
                drawCap(label, at: NSPoint(x: area.midX - w / 2, y: area.minY + 64), height: 20, font: Self.cardLabelFont, textColor: .secondaryLabelColor, padding: 8)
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
        var y: CGFloat = 0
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

    override func scrollWheel(with event: NSEvent) {
        let step = event.scrollingDeltaY > 0 ? -1 : (event.scrollingDeltaY < 0 ? 1 : 0)
        let newTop = min(max(0, top + step), max(0, rows.count - 1))
        if newTop != top, step < 0 || lastVisible(from: top) < rows.count - 1 { top = newTop; needsDisplay = true }
    }
}

// MARK: - Detail pane (clipboard and logo previews)

final class DetailView: NSView {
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

    override func layout() {
        super.layout()
        let metaHeight: CGFloat = fullHeight ? 8 : 92
        meta.frame = NSRect(x: 14, y: 8, width: bounds.width - 28, height: metaHeight - 16)
        let content = NSRect(x: 8, y: metaHeight, width: bounds.width - 16, height: bounds.height - metaHeight - 8)
        imageView.frame = content.insetBy(dx: 12, dy: 12)
        scroll.frame = content
        textView.frame = NSRect(origin: .zero, size: NSSize(width: content.width, height: max(content.height, textView.frame.height)))
    }

    private var separatorVisible = true { didSet { needsDisplay = true } }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.separatorColor.setFill()
        if !fullHeight { NSRect(x: 0, y: 0, width: 1, height: bounds.height).fill() }
        if separatorVisible { NSRect(x: 8, y: 84, width: bounds.width - 16, height: 1).fill() }
    }

    /// Rich text filling the whole pane (AI chat); no image or metadata block.
    func showAttributed(_ text: NSAttributedString, scrollToEnd: Bool) {
        imageView.isHidden = true
        scroll.isHidden = false
        meta.attributedStringValue = NSAttributedString()
        separatorVisible = false
        fullHeight = true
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
        let m = NSMutableAttributedString()
        let lines = lines.filter { !$0.1.isEmpty }
        separatorVisible = !lines.isEmpty
        for (i, (k, v)) in lines.enumerated() {
            m.append(NSAttributedString(string: k + "  ", attributes: [.font: NSFont.systemFont(ofSize: 11, weight: .medium), .foregroundColor: NSColor.secondaryLabelColor]))
            m.append(NSAttributedString(string: v + (i < lines.count - 1 ? "\n" : ""), attributes: [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.labelColor]))
        }
        meta.attributedStringValue = m
        needsLayout = true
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
    var all: [PaletteAction] = [] { didSet { filter = ""; applyFilter() } }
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
    private let headerHeight: CGFloat = 30, searchHeight: CGFloat = 42
    private var fitting: Int { max(1, Int((bounds.height - headerHeight - searchHeight - 4) / rowHeight)) }
    private func keepVisible() {
        if selected < top { top = selected } else if selected >= top + fitting { top = selected - fitting + 1 }
    }
    var onActivate: (Int) -> Void = { _ in }
    let rowHeight: CGFloat = 34
    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override init(frame: NSRect) { super.init(frame: frame); wantsLayer = true }
    required init?(coder: NSCoder) { fatalError() }

    var preferredHeight: CGFloat { CGFloat(all.count) * rowHeight + headerHeight + searchHeight + 4 } // stays put while filtering

    private static let titleFont = NSFont.systemFont(ofSize: 13.5)
    private static let capFont = NSFont.systemFont(ofSize: 11, weight: .medium)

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
                    let w = max(20, ceil((key as NSString).size(withAttributes: [.font: Self.capFont]).width) + 10)
                    right -= w
                    drawCap(key, at: NSPoint(x: right, y: y + 8), height: 19, font: Self.capFont, minWidth: 20)
                    right -= 3
                }
            } else if !a.shortcut.isEmpty {
                let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.secondaryLabelColor]
                let w = (a.shortcut as NSString).size(withAttributes: attrs).width
                right -= w
                (a.shortcut as NSString).draw(at: NSPoint(x: right, y: y + 9), withAttributes: attrs)
            }
            (a.title as NSString).draw(with: NSRect(x: 16, y: y + 8, width: max(0, right - 24), height: 18), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
                                       attributes: [.font: Self.titleFont, .foregroundColor: NSColor.labelColor])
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

    override func mouseDown(with event: NSEvent) {
        let p = convert(event.locationInWindow, from: nil)
        let i = Int((p.y - headerHeight) / rowHeight) + top
        guard actions.indices.contains(i), p.y >= headerHeight, p.y < bounds.height - searchHeight else { return }
        selected = i
        onActivate(i)
    }
}

// MARK: - Footer

final class FooterView: NSView {
    struct Hint: Equatable { let label: String; let keys: [String] }
    var left = "" { didSet { if left != oldValue { needsDisplay = true } } }
    /// Right side, Raycast 2 style: one floating pill with "Open ↵ | Actions ⌘ K".
    var hints: [Hint] = [] { didSet { if hints != oldValue { needsDisplay = true } } }
    /// Left text in its own pill (the mode name or a status), or plain grey text (root hints).
    var leftPill = false { didSet { if leftPill != oldValue { needsDisplay = true } } }
    /// No pill behind the hints (the "Ask AI ⇥" hint in the search field).
    var plain = false
    override var isFlipped: Bool { true }

    private static let labelAttrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12, weight: .medium), .foregroundColor: NSColor.labelColor.withAlphaComponent(0.8)]
    private static let secondaryAttrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.secondaryLabelColor]
    private static let capFont = NSFont.systemFont(ofSize: 11, weight: .medium)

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
            w += ceil((hint.label as NSString).size(withAttributes: n == 0 ? Self.labelAttrs : Self.secondaryAttrs).width) + 6
            for key in hint.keys { w += max(18, ceil((key as NSString).size(withAttributes: [.font: Self.capFont]).width) + 10) + 3 }
        }
        return w
    }

    override func draw(_ dirtyRect: NSRect) {
        let pillHeight: CGFloat = 28
        let pillY = floor((bounds.height - pillHeight) / 2)
        var x = bounds.width - (plain ? 0 : 10)
        if !hints.isEmpty {
            let groupWidth = hintsWidth
            if !plain { pill(NSRect(x: x - groupWidth - 20, y: pillY, width: groupWidth + 20, height: pillHeight)); x -= 10 }
            let capY = floor((bounds.height - 18) / 2)
            for (n, hint) in hints.enumerated().reversed() {
                for key in hint.keys.reversed() {
                    let w = max(18, ceil((key as NSString).size(withAttributes: [.font: Self.capFont]).width) + 10)
                    x -= w
                    drawCap(key, at: NSPoint(x: x, y: capY), font: Self.capFont)
                    x -= 3
                }
                let attrs = n == 0 ? Self.labelAttrs : Self.secondaryAttrs
                let size = (hint.label as NSString).size(withAttributes: attrs)
                x -= ceil(size.width) + 3
                (hint.label as NSString).draw(at: NSPoint(x: x, y: floor((bounds.height - size.height) / 2)), withAttributes: attrs)
                if n > 0 {
                    x -= 10
                    NSColor.separatorColor.setFill()
                    NSRect(x: x, y: capY + 2, width: 1, height: 14).fill()
                    x -= 10
                }
            }
            x -= plain ? 0 : 20
        }
        guard !left.isEmpty else { return }
        let para = NSMutableParagraphStyle()
        para.lineBreakMode = .byTruncatingTail
        var attrs = Self.secondaryAttrs
        attrs[.paragraphStyle] = para
        let maxWidth = max(0, x - 30)
        let textWidth = min(maxWidth, ceil((left as NSString).size(withAttributes: attrs).width) + 2)
        if leftPill {
            pill(NSRect(x: 10, y: pillY, width: textWidth + 24, height: pillHeight))
            attrs[.foregroundColor] = NSColor.labelColor.withAlphaComponent(0.75)
            (left as NSString).draw(with: NSRect(x: 22, y: pillY + 6, width: textWidth, height: 16), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: attrs)
        } else {
            (left as NSString).draw(with: NSRect(x: 16, y: pillY + 6, width: maxWidth, height: 16), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine], attributes: attrs)
        }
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
