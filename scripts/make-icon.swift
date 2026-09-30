// Renders macos/AppIcon.icns: a near-monochrome graphite squircle with a white ⌘ glyph.
//   swift scripts/make-icon.swift macos/AppIcon.icns [preview.png]
import AppKit

let out = CommandLine.arguments[1]
let preview = CommandLine.arguments.count > 2 ? CommandLine.arguments[2] : nil
let iconset = NSTemporaryDirectory() + "BetterPalette.iconset"
try? FileManager.default.removeItem(atPath: iconset)
try! FileManager.default.createDirectory(atPath: iconset, withIntermediateDirectories: true)

func render(_ px: Int) -> Data {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8, samplesPerPixel: 4,
                               hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let s = CGFloat(px)
    let tile = NSRect(x: s * 0.1, y: s * 0.1, width: s * 0.8, height: s * 0.8) // macOS icon grid margin
    let radius = s * 0.18
    let path = NSBezierPath(roundedRect: tile, xRadius: radius, yRadius: radius)

    // Soft drop shadow, like system icons.
    NSGraphicsContext.saveGraphicsState()
    let shadow = NSShadow()
    shadow.shadowColor = NSColor.black.withAlphaComponent(0.35)
    shadow.shadowOffset = NSSize(width: 0, height: -s * 0.012)
    shadow.shadowBlurRadius = s * 0.025
    shadow.set()
    NSColor.black.setFill()
    path.fill()
    NSGraphicsContext.restoreGraphicsState()

    // Graphite body: slightly lighter at the top.
    NSGradient(colors: [NSColor(white: 0.20, alpha: 1), NSColor(white: 0.07, alpha: 1)])!.draw(in: path, angle: -90)
    // Glassy top highlight.
    NSGraphicsContext.saveGraphicsState()
    path.addClip()
    let sheen = NSBezierPath(ovalIn: NSRect(x: tile.minX - s * 0.2, y: tile.midY + s * 0.05, width: tile.width + s * 0.4, height: tile.height))
    NSGradient(colors: [NSColor(white: 1, alpha: 0.10), NSColor(white: 1, alpha: 0)])!.draw(in: sheen, angle: -90)
    NSGraphicsContext.restoreGraphicsState()
    // Hairline edge.
    NSColor(white: 1, alpha: 0.14).setStroke()
    let edge = NSBezierPath(roundedRect: tile.insetBy(dx: s * 0.002, dy: s * 0.002), xRadius: radius, yRadius: radius)
    edge.lineWidth = max(1, s * 0.004)
    edge.stroke()

    // Glyph: ⌘ in white with a faint silver gradient.
    let config = NSImage.SymbolConfiguration(pointSize: s * 0.36, weight: .medium)
    if let glyph = NSImage(systemSymbolName: "command", accessibilityDescription: nil)?.withSymbolConfiguration(config) {
        let g = glyph.size
        let rect = NSRect(x: tile.midX - g.width / 2, y: tile.midY - g.height / 2, width: g.width, height: g.height)
        let silver = NSImage(size: g, flipped: false) { r in
            glyph.draw(in: r)
            NSGradient(colors: [NSColor(white: 1, alpha: 1), NSColor(white: 0.78, alpha: 1)])!.draw(in: r, angle: -90)
            // keep only the glyph's shape
            glyph.draw(in: r, from: .zero, operation: .destinationIn, fraction: 1)
            return true
        }
        silver.draw(in: rect)
    }
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

for base in [16, 32, 128, 256, 512] {
    try! render(base).write(to: URL(fileURLWithPath: "\(iconset)/icon_\(base)x\(base).png"))
    try! render(base * 2).write(to: URL(fileURLWithPath: "\(iconset)/icon_\(base)x\(base)@2x.png"))
}
if let preview { try! render(512).write(to: URL(fileURLWithPath: preview)) }
let p = Process()
p.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
p.arguments = ["-c", "icns", iconset, "-o", out]
try! p.run()
p.waitUntilExit()
print("wrote \(out)")
