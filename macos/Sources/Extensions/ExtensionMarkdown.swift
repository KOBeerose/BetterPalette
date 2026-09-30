// Detail content for extensions: Raycast's markdown (Detail, List.Item.Detail) and the metadata
// panel (Detail.Metadata: labels, links, tag lists, separators), rendered into one attributed
// string that the palette's DetailView shows.
//
// Markdown: headings, paragraphs, lists, block quotes, fenced code, rules and tables (as
// monospaced text) are handled line by line; inline styles and links come from Foundation's
// inline-only markdown parser. Images (`![alt](src)`, `<img src>`) become attachments: asset
// files, absolute paths, data: URIs and http(s) URLs (fetched once, cached on disk, never for
// private domains). Raycast's `?raycast-width=&raycast-height=` size hints are honoured.

import AppKit

/// One row of a Detail.Metadata / List.Item.Detail.Metadata panel.
enum ExtMetaEntry {
    case label(title: String, text: String, color: NSColor?, icon: Any?)
    case link(title: String, text: String, target: String)
    case tags(title: String, items: [(text: String, color: NSColor?)])
    case separator

    /// The entries of a `metadata` node.
    static func parse(_ node: ExtNode?) -> [ExtMetaEntry] {
        guard let node else { return [] }
        return node.children.compactMap { c in
            switch c.type {
            case "metadata-label":
                var text = c.string("text") ?? "", color: NSColor?
                if let d = c["text"] as? [String: Any] { text = d["value"] as? String ?? ""; color = ExtIcons.color(d["color"]) }
                return .label(title: c.string("title") ?? "", text: text, color: color, icon: c["icon"])
            case "metadata-link":
                return .link(title: c.string("title") ?? "", text: c.string("text") ?? "", target: c.string("target") ?? "")
            case "tag-list":
                let items = c.children.filter { $0.type == "tag-item" }.map { ($0.string("text") ?? "", ExtIcons.color($0["color"])) }
                return .tags(title: c.string("title") ?? "", items: items)
            case "metadata-separator":
                return .separator
            default:
                return nil
            }
        }
    }
}

enum ExtMarkdown {
    /// Called on the main queue when a remote image used by a markdown body has arrived.
    static var onImageLoaded: () -> Void = {}

    private static let body = NSFont.systemFont(ofSize: 13)
    private static let mono = NSFont.monospacedSystemFont(ofSize: 12, weight: .regular)

    /// Markdown body followed by the metadata panel. `width` is the text width available for images.
    static func render(_ markdown: String?, metadata: [ExtMetaEntry], assets: URL, width: CGFloat, sideBySide: Bool = false) -> NSAttributedString {
        if sideBySide, !metadata.isEmpty { return columns(markdown, metadata: metadata, assets: assets, width: width) }
        let out = NSMutableAttributedString()
        ruleWidth = width
        if let markdown, !markdown.isEmpty { out.append(blocks(markdown, assets: assets, width: width)) }
        if !metadata.isEmpty {
            if out.length > 0 { out.append(rule()) }
            out.append(self.metadata(metadata, assets: assets, width: width))
        }
        return out
    }

    /// Markdown on the left (62%), metadata on the right with a separator: a two-cell NSTextTable.
    private static func columns(_ markdown: String?, metadata entries: [ExtMetaEntry], assets: URL, width: CGFloat) -> NSAttributedString {
        let table = NSTextTable()
        table.numberOfColumns = 2
        table.layoutAlgorithm = .fixedLayoutAlgorithm
        table.collapsesBorders = true
        func cell(_ column: Int, _ percent: CGFloat) -> NSTextTableBlock {
            let b = NSTextTableBlock(table: table, startingRow: 0, rowSpan: 1, startingColumn: column, columnSpan: 1)
            b.setContentWidth(percent, type: .percentageValueType)
            b.verticalAlignment = .topAlignment
            b.setWidth(column == 0 ? 0 : 14, type: .absoluteValueType, for: .padding, edge: .minX)
            b.setWidth(column == 0 ? 14 : 0, type: .absoluteValueType, for: .padding, edge: .maxX)
            if column == 1 {
                b.setWidth(1, type: .absoluteValueType, for: .border, edge: .minX)
                b.setBorderColor(.separatorColor, for: .minX)
            }
            return b
        }
        let leftWidth = floor(width * 0.62) - 14, rightWidth = floor(width * 0.38) - 14
        ruleWidth = leftWidth
        let left = NSMutableAttributedString(attributedString: blocks(markdown ?? "", assets: assets, width: leftWidth))
        ruleWidth = rightWidth
        let right = NSMutableAttributedString(attributedString: metadata(entries, assets: assets, width: rightWidth, stacked: true))
        let out = NSMutableAttributedString()
        for (text, block) in [(left, cell(0, 62)), (right, cell(1, 38))] {
            if text.length == 0 || !text.string.hasSuffix("\n") { text.append(NSAttributedString(string: "\n", attributes: [.font: body])) }
            text.enumerateAttribute(.paragraphStyle, in: NSRange(location: 0, length: text.length)) { value, range, _ in
                let p = (value as? NSParagraphStyle)?.mutableCopy() as? NSMutableParagraphStyle ?? NSMutableParagraphStyle()
                p.textBlocks = [block]
                text.addAttribute(.paragraphStyle, value: p, range: range)
            }
            out.append(text)
        }
        return out
    }

    // MARK: Blocks

    private static func paragraph(indent: CGFloat = 0, spacing: CGFloat = 6, before: CGFloat = 0) -> NSMutableParagraphStyle {
        let p = NSMutableParagraphStyle()
        p.paragraphSpacing = spacing
        p.paragraphSpacingBefore = before
        p.headIndent = indent
        p.firstLineHeadIndent = indent
        p.lineSpacing = 1.5
        return p
    }

    private static func blocks(_ text: String, assets: URL, width: CGFloat) -> NSAttributedString {
        let out = NSMutableAttributedString()
        var inCode = false
        var code: [String] = []
        let lines = text.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
        var paragraphLines: [String] = []

        func flushParagraph() {
            guard !paragraphLines.isEmpty else { return }
            let joined = paragraphLines.joined(separator: "\n")
            paragraphLines = []
            out.append(inlineWithImages(joined, font: body, style: paragraph(), assets: assets, width: width))
            out.append(NSAttributedString(string: "\n"))
        }
        func flushCode() {
            let block = code.joined(separator: "\n")
            code = []
            let p = paragraph(indent: 8, spacing: 8)
            out.append(NSAttributedString(string: block + "\n", attributes: [
                .font: mono, .foregroundColor: NSColor.labelColor, .paragraphStyle: p,
                .backgroundColor: NSColor.labelColor.withAlphaComponent(0.06),
            ]))
        }

        for raw in lines {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.hasPrefix("```") || line.hasPrefix("~~~") {
                if inCode { flushCode(); inCode = false } else { flushParagraph(); inCode = true }
                continue
            }
            if inCode { code.append(raw); continue }
            if line.isEmpty { flushParagraph(); continue }

            if let heading = headingLevel(line) {
                flushParagraph()
                let sizes: [CGFloat] = [22, 18, 15, 14, 13, 13]
                let font = NSFont.systemFont(ofSize: sizes[heading.level - 1], weight: heading.level <= 2 ? .bold : .semibold)
                out.append(inline(heading.text, font: font, style: paragraph(spacing: 6, before: out.length == 0 ? 0 : 6)))
                out.append(NSAttributedString(string: "\n"))
            } else if line.allSatisfy({ $0 == "-" || $0 == "*" || $0 == "_" || $0 == " " }), line.filter({ $0 != " " }).count >= 3 {
                flushParagraph()
                out.append(rule())
            } else if line.hasPrefix(">") {
                flushParagraph()
                let quoted = String(line.drop { $0 == ">" || $0 == " " })
                let s = NSMutableAttributedString(attributedString: inline(quoted, font: body, style: paragraph(indent: 14)))
                s.addAttribute(.foregroundColor, value: NSColor.secondaryLabelColor, range: NSRange(location: 0, length: s.length))
                out.append(s)
                out.append(NSAttributedString(string: "\n"))
            } else if let item = listItem(raw) {
                flushParagraph()
                let indent = CGFloat(item.depth) * 16
                let p = paragraph(indent: indent + 16, spacing: 3)
                p.firstLineHeadIndent = indent
                p.tabStops = [NSTextTab(textAlignment: .left, location: indent + 16)]
                let s = NSMutableAttributedString(string: item.marker + "\t", attributes: [.font: body, .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: p])
                s.append(inlineWithImages(item.text, font: body, style: p, assets: assets, width: width))
                out.append(s)
                out.append(NSAttributedString(string: "\n"))
            } else if line.hasPrefix("|") {
                flushParagraph()
                if line.allSatisfy({ "|-: ".contains($0) }) { continue } // header separator row
                let cells = line.trimmingCharacters(in: CharacterSet(charactersIn: "|")).components(separatedBy: "|").map { $0.trimmingCharacters(in: .whitespaces) }
                out.append(inline(cells.joined(separator: "   ·   "), font: body, style: paragraph(spacing: 2)))
                out.append(NSAttributedString(string: "\n"))
            } else {
                paragraphLines.append(line)
            }
        }
        if inCode { flushCode() }
        flushParagraph()
        // No trailing blank line.
        while out.length > 0, out.string.hasSuffix("\n") { out.deleteCharacters(in: NSRange(location: out.length - 1, length: 1)) }
        return out
    }

    private static func headingLevel(_ line: String) -> (level: Int, text: String)? {
        let hashes = line.prefix { $0 == "#" }.count
        guard (1...6).contains(hashes), line.dropFirst(hashes).first == " " else { return nil }
        return (hashes, String(line.dropFirst(hashes + 1)).trimmingCharacters(in: CharacterSet(charactersIn: " #")))
    }

    private static func listItem(_ raw: String) -> (depth: Int, marker: String, text: String)? {
        let spaces = raw.prefix { $0 == " " || $0 == "\t" }.reduce(0) { $0 + ($1 == "\t" ? 4 : 1) }
        let line = raw.trimmingCharacters(in: .whitespaces)
        for bullet in ["- [ ] ", "- [x] ", "* [ ] ", "* [x] "] where line.hasPrefix(bullet) {
            return (spaces / 2, bullet.contains("x") ? "☑" : "☐", String(line.dropFirst(bullet.count)))
        }
        for bullet in ["- ", "* ", "+ "] where line.hasPrefix(bullet) {
            return (spaces / 2, "•", String(line.dropFirst(2)))
        }
        let digits = line.prefix { $0.isNumber }
        if !digits.isEmpty, digits.count < 4, line.dropFirst(digits.count).hasPrefix(". ") {
            return (spaces / 2, digits + ".", String(line.dropFirst(digits.count + 2)))
        }
        return nil
    }

    /// A horizontal rule: a run of box-drawing dashes as wide as the text.
    private static func rule(width: CGFloat = ruleWidth) -> NSAttributedString {
        let font = NSFont.systemFont(ofSize: 8)
        let dash = ("─" as NSString).size(withAttributes: [.font: font]).width
        let count = max(8, Int((width - 16) / max(dash, 1)))
        return NSAttributedString(string: String(repeating: "─", count: count) + "\n", attributes: [
            .font: font, .foregroundColor: NSColor.separatorColor, .paragraphStyle: paragraph(spacing: 6, before: 4),
        ])
    }

    private static var ruleWidth: CGFloat = 400

    // MARK: Inline

    static func inline(_ text: String, font: NSFont, style: NSParagraphStyle) -> NSAttributedString {
        let cleaned = stripHTML(text)
        let md = (try? AttributedString(markdown: cleaned, options: .init(allowsExtendedAttributes: true, interpretedSyntax: .inlineOnlyPreservingWhitespace, failurePolicy: .returnPartiallyParsedIfPossible)))
            .map { NSMutableAttributedString($0) } ?? NSMutableAttributedString(string: cleaned)
        let range = NSRange(location: 0, length: md.length)
        md.addAttribute(.paragraphStyle, value: style, range: range)
        md.enumerateAttributes(in: range) { attrs, r, _ in
            var f = font
            if let intent = attrs[.inlinePresentationIntent] as? UInt {
                let i = InlinePresentationIntent(rawValue: intent)
                if i.contains(.code) { f = NSFont.monospacedSystemFont(ofSize: font.pointSize - 1, weight: .regular) }
                var traits: NSFontDescriptor.SymbolicTraits = []
                if i.contains(.stronglyEmphasized) { traits.insert(.bold) }
                if i.contains(.emphasized) { traits.insert(.italic) }
                if !traits.isEmpty { f = NSFont(descriptor: f.fontDescriptor.withSymbolicTraits(f.fontDescriptor.symbolicTraits.union(traits)), size: f.pointSize) ?? f }
                if i.contains(.code) { md.addAttribute(.backgroundColor, value: NSColor.labelColor.withAlphaComponent(0.08), range: r) }
                if i.contains(.strikethrough) { md.addAttribute(.strikethroughStyle, value: NSUnderlineStyle.single.rawValue, range: r) }
            }
            md.addAttribute(.font, value: f, range: r)
            if attrs[.link] == nil { md.addAttribute(.foregroundColor, value: NSColor.labelColor, range: r) }
        }
        return md
    }

    /// Common inline HTML in Raycast markdown: line breaks, <b>/<i>/<code>, and tags we can't draw.
    private static func stripHTML(_ text: String) -> String {
        guard text.contains("<") else { return text }
        var s = text.replacingOccurrences(of: "<br\\s*/?>", with: "\n", options: [.regularExpression, .caseInsensitive])
        for (tag, md) in [("b", "**"), ("strong", "**"), ("i", "*"), ("em", "*"), ("code", "`")] {
            s = s.replacingOccurrences(of: "</?\(tag)>", with: md, options: [.regularExpression, .caseInsensitive])
        }
        return s.replacingOccurrences(of: "</?(p|div|span|center|sup|sub|details|summary|a)( [^>]*)?>", with: "", options: [.regularExpression, .caseInsensitive])
    }

    private static let imagePattern = try! NSRegularExpression(pattern: #"!\[([^\]]*)\]\(\s*<?([^)\s>]+)>?(?:\s+"[^"]*")?\s*\)|<img\s[^>]*src=["']([^"']+)["'][^>]*>"#, options: [.caseInsensitive])

    /// Inline text with images split out into attachments on their own line.
    private static func inlineWithImages(_ text: String, font: NSFont, style: NSParagraphStyle, assets: URL, width: CGFloat) -> NSAttributedString {
        let ns = text as NSString
        let matches = imagePattern.matches(in: text, range: NSRange(location: 0, length: ns.length))
        guard !matches.isEmpty else { return inline(text, font: font, style: style) }
        let out = NSMutableAttributedString()
        var last = 0
        for m in matches {
            let before = ns.substring(with: NSRange(location: last, length: m.range.location - last))
            if !before.trimmingCharacters(in: .whitespaces).isEmpty { out.append(inline(before, font: font, style: style)) }
            let alt = m.range(at: 1).location != NSNotFound ? ns.substring(with: m.range(at: 1)) : ""
            let src = m.range(at: 2).location != NSNotFound ? ns.substring(with: m.range(at: 2)) : ns.substring(with: m.range(at: 3))
            // <img width="…" height="…"> sizes, like Raycast's raycast-width / raycast-height.
            let tag = ns.substring(with: m.range)
            func attribute(_ name: String) -> CGFloat? {
                guard tag.hasPrefix("<"), let r = tag.range(of: "\(name)=[\"']?([0-9.]+)", options: .regularExpression) else { return nil }
                return Double(tag[r].drop { !$0.isNumber }).map { CGFloat($0) }
            }
            out.append(image(src, alt: alt, assets: assets, width: width, style: style, sizeHint: (attribute("width"), attribute("height"))))
            last = m.range.location + m.range.length
        }
        let rest = ns.substring(from: last)
        if !rest.trimmingCharacters(in: .whitespaces).isEmpty { out.append(inline(rest, font: font, style: style)) }
        return out
    }

    private static func image(_ src: String, alt: String, assets: URL, width: CGFloat, style: NSParagraphStyle,
                              sizeHint: (CGFloat?, CGFloat?) = (nil, nil)) -> NSAttributedString {
        var hintW = sizeHint.0, hintH = sizeHint.1
        var source = src
        if let comps = URLComponents(string: src), let items = comps.queryItems, items.contains(where: { $0.name.hasPrefix("raycast-") }) {
            hintW = items.first { $0.name == "raycast-width" }?.value.flatMap(Double.init).map { CGFloat($0) }
            hintH = items.first { $0.name == "raycast-height" }?.value.flatMap(Double.init).map { CGFloat($0) }
            var c = comps
            c.queryItems = items.filter { !$0.name.hasPrefix("raycast-") }
            if c.queryItems?.isEmpty == true { c.queryItems = nil }
            source = c.string ?? src
        }
        guard let img = ExtIcons.fullImage(source, assets: assets, loaded: onImageLoaded) else {
            let label = alt.isEmpty ? "Image" : alt
            return NSAttributedString(string: "▢ \(label)\n", attributes: [.font: body, .foregroundColor: NSColor.tertiaryLabelColor, .paragraphStyle: style])
        }
        var size = img.size
        if size.width <= 0 || size.height <= 0 { size = NSSize(width: 64, height: 64) }
        if let hintW, let hintH { size = NSSize(width: hintW, height: hintH) } else if let hintW { size = NSSize(width: hintW, height: size.height * hintW / size.width) } else if let hintH { size = NSSize(width: size.width * hintH / size.height, height: hintH) }
        let maxW = max(40, width - 16), maxH: CGFloat = 360
        let k = min(1, maxW / size.width, maxH / size.height)
        size = NSSize(width: floor(size.width * k), height: floor(size.height * k))
        let attachment = NSTextAttachment()
        let cell = NSTextAttachmentCell(imageCell: img)
        cell.image?.size = size
        attachment.attachmentCell = cell
        attachment.bounds = NSRect(origin: .zero, size: size)
        let s = NSMutableAttributedString(attachment: attachment)
        s.append(NSAttributedString(string: "\n"))
        s.addAttribute(.paragraphStyle, value: style, range: NSRange(location: 0, length: s.length))
        return s
    }

    // MARK: Metadata

    /// `stacked`: each title on its own line above its value (the narrow right-hand column).
    private static func metadata(_ entries: [ExtMetaEntry], assets: URL, width: CGFloat, stacked: Bool = false) -> NSAttributedString {
        let out = NSMutableAttributedString()
        let titleFont = NSFont.systemFont(ofSize: 11, weight: .medium)
        let p = paragraph(spacing: stacked ? 8 : 5)
        if !stacked {
            p.tabStops = [NSTextTab(textAlignment: .left, location: min(150, width * 0.38))]
            p.headIndent = min(150, width * 0.38)
        }
        let titleStyle = paragraph(spacing: 1)
        func title(_ t: String) -> NSAttributedString {
            if stacked { return NSAttributedString(string: t + "\n", attributes: [.font: titleFont, .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: titleStyle]) }
            return NSAttributedString(string: t + "\t", attributes: [.font: titleFont, .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: p])
        }
        for entry in entries {
            switch entry {
            case let .label(t, text, color, icon):
                out.append(title(t))
                if let icon, let img = ExtIcons.image(icon, assets: assets, size: 14) {
                    let a = NSTextAttachment()
                    a.attachmentCell = NSTextAttachmentCell(imageCell: img)
                    a.bounds = NSRect(x: 0, y: -3, width: 14, height: 14)
                    out.append(NSAttributedString(attachment: a))
                    out.append(NSAttributedString(string: " "))
                }
                out.append(NSAttributedString(string: text + "\n", attributes: [.font: body, .foregroundColor: color ?? NSColor.labelColor, .paragraphStyle: p]))
            case let .link(t, text, target):
                out.append(title(t))
                var attrs: [NSAttributedString.Key: Any] = [.font: body, .paragraphStyle: p]
                if let url = URL(string: target) { attrs[.link] = url }
                out.append(NSAttributedString(string: (text.isEmpty ? target : text) + "\n", attributes: attrs))
            case let .tags(t, items):
                out.append(title(t))
                for (i, item) in items.enumerated() {
                    let color = item.color ?? NSColor.secondaryLabelColor
                    out.append(NSAttributedString(string: "\u{2009}\(item.text)\u{2009}", attributes: [
                        .font: NSFont.systemFont(ofSize: 12, weight: .medium), .foregroundColor: item.color ?? NSColor.labelColor,
                        .backgroundColor: color.withAlphaComponent(0.16), .paragraphStyle: p,
                    ]))
                    if i < items.count - 1 { out.append(NSAttributedString(string: "  ", attributes: [.font: body, .paragraphStyle: p])) }
                }
                out.append(NSAttributedString(string: "\n", attributes: [.font: body, .paragraphStyle: p]))
            case .separator:
                out.append(rule())
            }
        }
        while out.length > 0, out.string.hasSuffix("\n") { out.deleteCharacters(in: NSRange(location: out.length - 1, length: 1)) }
        return out
    }
}
