// Image conversion (⌘K on image files): PNG, JPEG, HEIC, TIFF, or half size, written next to the
// original ("photo.png" → "photo.jpg", "photo 2.jpg" if taken). Never overwrites, never deletes.
// Also Caffeinate: keep the Mac (and its display) awake until you turn it off.

import AppKit
import ImageIO
import IOKit.pwr_mgt
import UniformTypeIdentifiers

enum ImageConvert {
    enum Target: String, CaseIterable {
        case png, jpeg, heic, tiff
        var type: UTType { switch self { case .png: .png; case .jpeg: .jpeg; case .heic: .heic; case .tiff: .tiff } }
        var ext: String { self == .jpeg ? "jpg" : rawValue }
        var label: String { self == .jpeg ? "JPEG" : rawValue.uppercased() }
    }

    /// Converts (and optionally scales) each image; returns the files written.
    static func convert(_ urls: [URL], to target: Target?, scale: Double = 1) -> [URL] {
        urls.compactMap { url in
            guard let src = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
            let type = target?.type ?? UTType(filenameExtension: url.pathExtension) ?? .png
            let ext = target?.ext ?? url.pathExtension
            var out = url.deletingPathExtension().appendingPathExtension(ext)
            let base = url.deletingPathExtension().lastPathComponent + (scale < 1 ? " (\(Int(scale * 100))%)" : "")
            var n = 1
            out = url.deletingLastPathComponent().appendingPathComponent(base).appendingPathExtension(ext)
            while FileManager.default.fileExists(atPath: out.path) {
                n += 1
                out = url.deletingLastPathComponent().appendingPathComponent("\(base) \(n)").appendingPathExtension(ext)
            }
            guard let dest = CGImageDestinationCreateWithURL(out as CFURL, type.identifier as CFString, 1, nil) else { return nil }
            var image: CGImage?
            if scale < 1, let w = (CGImageSourceCopyPropertiesAtIndex(src, 0, nil) as? [CFString: Any])?[kCGImagePropertyPixelWidth] as? Int {
                let opts: [CFString: Any] = [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceThumbnailMaxPixelSize: Int(Double(w) * scale),
                                             kCGImageSourceCreateThumbnailWithTransform: true]
                image = CGImageSourceCreateThumbnailAtIndex(src, 0, opts as CFDictionary)
            } else {
                image = CGImageSourceCreateImageAtIndex(src, 0, nil)
            }
            guard let image else { return nil }
            CGImageDestinationAddImage(dest, image, [kCGImageDestinationLossyCompressionQuality: 0.9] as CFDictionary)
            return CGImageDestinationFinalize(dest) ? out : nil
        }
    }
}

enum Caffeinate {
    private static var assertion: IOPMAssertionID = 0
    static var isOn: Bool { assertion != 0 }

    @discardableResult
    static func toggle() -> Bool {
        if isOn {
            IOPMAssertionRelease(assertion)
            assertion = 0
        } else {
            IOPMAssertionCreateWithName(kIOPMAssertionTypePreventUserIdleDisplaySleep as CFString, IOPMAssertionLevel(kIOPMAssertionLevelOn),
                                        "BetterPalette Caffeinate" as CFString, &assertion)
        }
        return isOn
    }
}
