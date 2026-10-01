// Text and QR codes in images (Vision, on-device): a screen area you drag out, the image on the
// clipboard, an image file, or a clipboard-history image. The screen area uses macOS's own
// `screencapture -i` (crosshair, Esc cancels), so BetterPalette never sees the rest of the screen;
// the first use asks for Screen Recording permission.

import AppKit
import Vision

enum ImageText {
    struct Result {
        let text: String
        let codes: [String] // QR, Aztec, Data Matrix, PDF417 and barcode payloads
    }

    /// OCR and code detection in one Vision pass. Call off the main thread for big images.
    static func analyze(_ image: CGImage) -> Result {
        let text = VNRecognizeTextRequest()
        text.recognitionLevel = .accurate
        text.usesLanguageCorrection = true
        let codes = VNDetectBarcodesRequest()
        try? VNImageRequestHandler(cgImage: image).perform([text, codes])
        let lines = (text.results ?? []).compactMap { $0.topCandidates(1).first?.string }
        var payloads: [String] = []
        for code in codes.results ?? [] {
            if let p = code.payloadStringValue, !payloads.contains(p) { payloads.append(p) }
        }
        return Result(text: lines.joined(separator: "\n"), codes: payloads)
    }

    static func cgImage(_ data: Data) -> CGImage? { NSBitmapImageRep(data: data)?.cgImage }

    static func cgImage(file url: URL) -> CGImage? {
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        return CGImageSourceCreateImageAtIndex(src, 0, nil)
    }

    static var clipboardImage: CGImage? {
        let pb = NSPasteboard.general
        if let data = pb.data(forType: .png) ?? pb.data(forType: .tiff) { return cgImage(data) }
        if let url = (pb.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL])?.first, isImage(url) { return cgImage(file: url) }
        return nil
    }

    static func isImage(_ url: URL) -> Bool {
        ["png", "jpg", "jpeg", "heic", "heif", "tiff", "tif", "gif", "bmp", "webp", "pdf"].contains(url.pathExtension.lowercased())
    }

    /// Lets you drag out a screen area; nil if you pressed Esc.
    static func captureArea(_ done: @escaping (CGImage?) -> Void) {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("bp-capture-\(UUID().uuidString).png")
        DispatchQueue.global(qos: .userInitiated).async {
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
            p.arguments = ["-i", "-x", "-o", file.path] // interactive, no sound, no window shadow
            try? p.run()
            p.waitUntilExit()
            let image = cgImage(file: file)
            try? FileManager.default.removeItem(at: file)
            DispatchQueue.main.async { done(image) }
        }
    }

    /// The frontmost app's front window, or the whole main display (no crosshair).
    static func captureWindow(_ done: @escaping (CGImage?) -> Void) {
        guard let pid = NSWorkspace.shared.frontmostApplication?.processIdentifier,
              let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]],
              let id = list.first(where: { ($0[kCGWindowOwnerPID as String] as? pid_t) == pid && ($0[kCGWindowLayer as String] as? Int) == 0 })?[kCGWindowNumber as String] as? Int
        else { captureScreen(done); return }
        capture(["-x", "-o", "-l", String(id)], done)
    }

    static func captureScreen(_ done: @escaping (CGImage?) -> Void) { capture(["-x", "-m"], done) }

    private static func capture(_ args: [String], _ done: @escaping (CGImage?) -> Void) {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("bp-capture-\(UUID().uuidString).png")
        DispatchQueue.global(qos: .userInitiated).async {
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
            p.arguments = args + [file.path]
            try? p.run()
            p.waitUntilExit()
            let image = cgImage(file: file)
            try? FileManager.default.removeItem(at: file)
            DispatchQueue.main.async { done(image) }
        }
    }

    /// PNG, scaled so the long side is at most `maxSide` (what vision models read well; fewer tokens).
    static func png(_ image: CGImage, maxSide: Int = 1568) -> Data? {
        let scale = min(1, Double(maxSide) / Double(max(image.width, image.height)))
        let w = Int(Double(image.width) * scale), h = Int(Double(image.height) * scale)
        guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        ctx.interpolationQuality = .high
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        guard let scaled = ctx.makeImage() else { return nil }
        return NSBitmapImageRep(cgImage: scaled).representation(using: .png, properties: [:])
    }

    /// Runs `analyze` in the background and hands back the result on the main queue.
    static func analyze(_ image: CGImage, done: @escaping (Result) -> Void) {
        DispatchQueue.global(qos: .userInitiated).async {
            let r = analyze(image)
            DispatchQueue.main.async { done(r) }
        }
    }
}
