// Colours typed into the search ("#ff8800", "#f80", "rgb(255 136 0)", "hsl(32, 100%, 50%)") show a
// swatch and every format to copy: HEX, RGB, HSL, SwiftUI, AppKit, CSS. "Pick Color" samples one
// from the screen with macOS's own loupe (no Screen Recording permission needed).

import AppKit

enum ColorFormats {
    struct RGB { let r: Double, g: Double, b: Double, a: Double }

    static func parse(_ text: String) -> RGB? {
        let q = text.trimmingCharacters(in: .whitespaces).lowercased()
        if q.hasPrefix("#") {
            let hex = String(q.dropFirst())
            guard [3, 4, 6, 8].contains(hex.count), hex.allSatisfy(\.isHexDigit) else { return nil }
            let full = hex.count <= 4 ? hex.map { "\($0)\($0)" }.joined() : hex
            guard let v = UInt64(full, radix: 16) else { return nil }
            let hasAlpha = full.count == 8
            let shift: UInt64 = hasAlpha ? 8 : 0
            return RGB(r: Double((v >> (16 + shift)) & 0xff) / 255, g: Double((v >> (8 + shift)) & 0xff) / 255,
                       b: Double((v >> shift) & 0xff) / 255, a: hasAlpha ? Double(v & 0xff) / 255 : 1)
        }
        for fn in ["rgba", "rgb", "hsla", "hsl"] where q.hasPrefix(fn + "(") && q.hasSuffix(")") {
            let inner = q.dropFirst(fn.count + 1).dropLast()
            let parts = inner.split(whereSeparator: { ", /".contains($0) }).map { $0.replacingOccurrences(of: "%", with: "") }.compactMap(Double.init)
            guard parts.count >= 3 else { return nil }
            let a = parts.count > 3 ? (parts[3] > 1 ? parts[3] / 100 : parts[3]) : 1
            if fn.hasPrefix("rgb") {
                guard parts[0...2].allSatisfy({ (0...255).contains($0) }) else { return nil }
                return RGB(r: parts[0] / 255, g: parts[1] / 255, b: parts[2] / 255, a: a)
            }
            return hsl(h: parts[0], s: parts[1] / 100, l: parts[2] / 100, a: a)
        }
        return nil
    }

    private static func hsl(h: Double, s: Double, l: Double, a: Double) -> RGB {
        let c = (1 - abs(2 * l - 1)) * s
        let hp = (h.truncatingRemainder(dividingBy: 360) + 360).truncatingRemainder(dividingBy: 360) / 60
        let x = c * (1 - abs(hp.truncatingRemainder(dividingBy: 2) - 1))
        let (r1, g1, b1): (Double, Double, Double) = switch hp {
        case ..<1: (c, x, 0)
        case ..<2: (x, c, 0)
        case ..<3: (0, c, x)
        case ..<4: (0, x, c)
        case ..<5: (x, 0, c)
        default: (c, 0, x)
        }
        let m = l - c / 2
        return RGB(r: r1 + m, g: g1 + m, b: b1 + m, a: a)
    }

    static func hex(_ c: RGB) -> String {
        let v = [c.r, c.g, c.b].map { String(format: "%02X", Int(($0 * 255).rounded())) }.joined()
        return "#" + v + (c.a < 1 ? String(format: "%02X", Int((c.a * 255).rounded())) : "")
    }

    static func formats(_ c: RGB) -> [(label: String, value: String)] {
        let (r, g, b) = (Int((c.r * 255).rounded()), Int((c.g * 255).rounded()), Int((c.b * 255).rounded()))
        let maxV = max(c.r, c.g, c.b), minV = min(c.r, c.g, c.b), l = (maxV + minV) / 2
        var h = 0.0, s = 0.0
        if maxV != minV {
            let d = maxV - minV
            s = l > 0.5 ? d / (2 - maxV - minV) : d / (maxV + minV)
            h = maxV == c.r ? (c.g - c.b) / d + (c.g < c.b ? 6 : 0) : maxV == c.g ? (c.b - c.r) / d + 2 : (c.r - c.g) / d + 4
            h *= 60
        }
        let alpha = c.a < 1 ? String(format: " / %.2f", c.a) : ""
        let f3 = { (v: Double) in String(format: "%.3f", v) }
        return [
            ("HEX", hex(c)),
            ("RGB", "rgb(\(r), \(g), \(b)\(c.a < 1 ? String(format: ", %.2f", c.a) : ""))"),
            ("HSL", "hsl(\(Int(h.rounded())), \(Int((s * 100).rounded()))%, \(Int((l * 100).rounded()))%\(alpha))"),
            ("SwiftUI", "Color(red: \(f3(c.r)), green: \(f3(c.g)), blue: \(f3(c.b))\(c.a < 1 ? ", opacity: \(f3(c.a))" : ""))"),
            ("AppKit", "NSColor(srgbRed: \(f3(c.r)), green: \(f3(c.g)), blue: \(f3(c.b)), alpha: \(f3(c.a)))"),
            ("CSS variable", "--color: \(hex(c));"),
        ]
    }

    /// One row per format; ↵ copies it. The swatch is drawn from `detail`.
    static func hits(for query: String) -> [Hit] {
        guard let c = parse(query) else { return [] }
        return formats(c).map { f in
            var h = Hit(kind: .glance, title: f.value, subtitle: f.label, action: "copy:" + f.value)
            h.detail = "swatch:" + hex(c)
            return h
        }
    }

    static func swatch(_ hex: String) -> NSImage? {
        guard let c = parse(hex) else { return nil }
        let color = NSColor(srgbRed: c.r, green: c.g, blue: c.b, alpha: c.a)
        return NSImage(size: NSSize(width: 22, height: 22), flipped: false) { r in
            let path = NSBezierPath(roundedRect: r.insetBy(dx: 1.5, dy: 1.5), xRadius: 5, yRadius: 5)
            color.setFill()
            path.fill()
            NSColor.white.withAlphaComponent(0.25).setStroke()
            path.lineWidth = 1
            path.stroke()
            return true
        }
    }

    /// macOS's colour loupe; hands back "#RRGGBB" (nil if you pressed Esc).
    static func pick(_ done: @escaping (String?) -> Void) {
        NSColorSampler().show { color in
            guard let c = color?.usingColorSpace(.sRGB) else { done(nil); return }
            done(hex(RGB(r: Double(c.redComponent), g: Double(c.greenComponent), b: Double(c.blueComponent), a: 1)))
        }
    }
}
