// Confetti: a click-through, full-screen overlay with a CAEmitterLayer burst (end of onboarding,
// and the "Confetti" command). Removes itself after a few seconds.

import AppKit
import QuartzCore

enum Celebration {
    private static var windows: [NSWindow] = []

    static func confetti(duration: TimeInterval = 3.2) {
        for screen in NSScreen.screens {
            let w = NSWindow(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
            w.isOpaque = false
            w.backgroundColor = .clear
            w.ignoresMouseEvents = true
            w.level = .screenSaver
            w.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
            let view = NSView(frame: NSRect(origin: .zero, size: screen.frame.size))
            view.wantsLayer = true
            w.contentView = view
            let emitter = CAEmitterLayer()
            emitter.emitterShape = .line
            emitter.emitterPosition = CGPoint(x: screen.frame.width / 2, y: screen.frame.height + 20)
            emitter.emitterSize = CGSize(width: screen.frame.width, height: 1)
            emitter.birthRate = 1
            emitter.emitterCells = cells()
            view.layer?.addSublayer(emitter)
            w.orderFrontRegardless()
            windows.append(w)
            // A short burst, then let the pieces fall out of view.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { emitter.birthRate = 0 }
            DispatchQueue.main.asyncAfter(deadline: .now() + duration) {
                w.orderOut(nil)
                windows.removeAll { $0 === w }
            }
        }
    }

    private static func cells() -> [CAEmitterCell] {
        let colors: [NSColor] = [.systemPink, .systemPurple, .systemBlue, .systemTeal, .systemYellow, .systemOrange, .systemGreen]
        return colors.flatMap { color in
            [piece(CGSize(width: 10, height: 6)), piece(CGSize(width: 7, height: 7), round: true)].map { image -> CAEmitterCell in
                let c = CAEmitterCell()
                c.contents = image
                c.color = color.cgColor
                c.birthRate = 28
                c.lifetime = 5
                c.velocity = 380
                c.velocityRange = 180
                c.emissionLongitude = .pi * 1.5 // downwards (layer y grows upwards)
                c.emissionRange = .pi / 5
                c.yAcceleration = -420
                c.spin = 3
                c.spinRange = 6
                c.scale = 1
                c.scaleRange = 0.5
                c.alphaSpeed = -0.12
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
