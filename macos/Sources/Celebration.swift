// Confetti: a click-through, full-screen overlay with a CAEmitterLayer burst (end of onboarding,
// and the "Confetti" command). Removes itself after a few seconds.

import AppKit
import QuartzCore

enum Celebration {
    private static var windows: [NSWindow] = []

    /// Two cannons, bottom-left and bottom-right, firing up and inwards for a moment. Pieces fall
    /// back within the lower part of each side of the screen; the whole thing is over in ~2 s.
    static func confetti(duration: TimeInterval = 2.2) {
        guard let screen = NSScreen.main else { return }
        let w = NSWindow(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
        w.isOpaque = false
        w.backgroundColor = .clear
        w.ignoresMouseEvents = true
        w.level = .screenSaver
        w.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        let view = NSView(frame: NSRect(origin: .zero, size: screen.frame.size))
        view.wantsLayer = true
        w.contentView = view
        let size = screen.frame.size
        for (x, angle) in [(CGFloat(0), CGFloat.pi * 0.30), (size.width, CGFloat.pi * 0.70)] {
            let emitter = CAEmitterLayer()
            emitter.emitterShape = .point
            emitter.emitterPosition = CGPoint(x: x, y: size.height * 0.08)
            emitter.birthRate = 1
            emitter.emitterCells = cells(angle: angle, reach: size.height)
            view.layer?.addSublayer(emitter)
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.18) { emitter.birthRate = 0 }
        }
        w.orderFrontRegardless()
        windows.append(w)
        DispatchQueue.main.asyncAfter(deadline: .now() + duration) {
            w.orderOut(nil)
            windows.removeAll { $0 === w }
        }
    }

    private static func cells(angle: CGFloat, reach: CGFloat) -> [CAEmitterCell] {
        let colors: [NSColor] = [.white, NSColor(white: 0.75, alpha: 1), .systemPink, .systemYellow, .systemTeal, .systemPurple]
        return colors.flatMap { color in
            [piece(CGSize(width: 11, height: 6)), piece(CGSize(width: 7, height: 7), round: true)].map { image -> CAEmitterCell in
                let c = CAEmitterCell()
                c.contents = image
                c.color = color.cgColor
                c.birthRate = 90
                c.lifetime = 2.0
                c.velocity = reach * 1.05
                c.velocityRange = reach * 0.35
                c.emissionLongitude = angle
                c.emissionRange = .pi / 9
                c.yAcceleration = -reach * 1.25
                c.spin = 4
                c.spinRange = 8
                c.scaleRange = 0.5
                c.alphaSpeed = -0.35
                return c
            }
        }
    }

    private static func piece(_ size: CGSize, round: Bool = false) -> CGImage? {
        let image = NSImage(size: size, flipped: false) { r in
            NSColor.white.setFill()
            (round ? NSBezierPath(ovalIn: r) : NSBezierPath(rect: r)).fill()
            return true
        }
        return image.cgImage(forProposedRect: nil, context: nil, hints: nil)
    }
}
