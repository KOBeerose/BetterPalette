// Renders macos/AppIcon.icns: a rounded gradient tile with a white ⌘ glyph.
//   swift scripts/make-icon.swift macos/AppIcon.icns
import AppKit

let out = CommandLine.arguments[1]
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
    let path = NSBezierPath(roundedRect: tile, xRadius: s * 0.18, yRadius: s * 0.18)
    NSGradient(colors: [NSColor(srgbRed: 0.36, green: 0.30, blue: 0.95, alpha: 1), NSColor(srgbRed: 0.76, green: 0.28, blue: 0.86, alpha: 1)])!
        .draw(in: path, angle: -60)
    let config = NSImage.SymbolConfiguration(pointSize: s * 0.42, weight: .semibold)
    if let glyph = NSImage(systemSymbolName: "command", accessibilityDescription: nil)?.withSymbolConfiguration(config) {
        let g = glyph.size
        let rect = NSRect(x: tile.midX - g.width / 2, y: tile.midY - g.height / 2, width: g.width, height: g.height)
        let white = NSImage(size: g, flipped: false) { r in glyph.draw(in: r); NSColor.white.set(); r.fill(using: .sourceAtop); return true }
        white.draw(in: rect)
    }
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

for base in [16, 32, 128, 256, 512] {
    try! render(base).write(to: URL(fileURLWithPath: "\(iconset)/icon_\(base)x\(base).png"))
    try! render(base * 2).write(to: URL(fileURLWithPath: "\(iconset)/icon_\(base)x\(base)@2x.png"))
}
let p = Process()
p.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
p.arguments = ["-c", "icns", iconset, "-o", out]
try! p.run()
p.waitUntilExit()
print("wrote \(out)")
