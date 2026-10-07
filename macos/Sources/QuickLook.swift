// Quick Look on ⌘Y (ROADMAP 5.22, Raycast's ⌘Y; Windows draws its own in PaletteWindow.QuickLook.cs): the real
// QLPreviewPanel for the selected file or clipboard item, with the palette as its controller and data source.
//
// The palette stays the key window, so its keys keep working: ↑ ↓ (and ⌃N ⌃P, ⌃J ⌃K) move the selection and
// the preview follows; ⌘Y or Esc close it; any other key closes it and then does what it does. If the panel is
// clicked (and becomes key), its keys come back here through previewPanel(_:handle:). The panel is made the first
// time ⌘Y is pressed, never at launch.
//
// Quick Look only previews files: copied text, images and colours are written to a private temporary folder
// (0700, files 0600) while the preview is open, and removed when it closes or the palette hides. Links are
// previewed as text, so a preview never loads a web page.

import AppKit
import QuickLookUI

final class QuickLookController: NSObject, QLPreviewPanelDataSource, QLPreviewPanelDelegate {
    /// What to show for the selection now (nil: nothing previewable).
    var item: () -> URL? = { nil }
    /// The selected row on screen, for the panel's zoom.
    var sourceFrame: () -> NSRect = { .zero }
    /// Keys pressed while the panel itself is key.
    var keyHandler: (NSEvent) -> Bool = { _ in false }
    /// The level of the palette, which floats: the preview goes one above it.
    var level: NSWindow.Level = .floating
    private(set) var controlling = false
    private(set) var current: URL?
    private var wanted = false
    private lazy var folder = FileManager.default.temporaryDirectory.appendingPathComponent("BetterPalette-QuickLook-\(getuid())", isDirectory: true)

    /// The panel if it was ever made (asking `shared()` makes it).
    static var existing: QLPreviewPanel? { QLPreviewPanel.sharedPreviewPanelExists() ? QLPreviewPanel.shared() : nil }
    var isOpen: Bool { wanted && Self.existing?.isVisible == true }

    func open() {
        guard let url = item(), let panel = QLPreviewPanel.shared() else { return }
        current = url
        wanted = true
        panel.updateController() // finds the palette's panel in the key window's responder chain (LauncherPanel)
        panel.level = NSWindow.Level(rawValue: level.rawValue + 1)
        // Like the palette, the preview mustn't activate BetterPalette: an ordinary panel took the app's key window
        // away (the palette then read as blurred and closed). It may still take the key window as it opens; the
        // palette takes it back (Palette.windowDidResignKey).
        panel.styleMask.insert(.nonactivatingPanel)
        panel.becomesKeyOnlyIfNeeded = true
        if !controlling { panel.dataSource = self; panel.delegate = self }
        panel.reloadData()
        panel.orderFront(nil)
    }

    func close() {
        guard wanted else { return }
        wanted = false
        current = nil
        if let panel = Self.existing, panel.isVisible { panel.orderOut(nil) }
        removeTemporaryFiles()
    }

    /// The selection moved: show the new item, or close on a row with nothing to preview.
    func selectionChanged() {
        guard isOpen else { return }
        guard let url = item() else { close(); return }
        guard url != current else { return }
        current = url
        Self.existing?.reloadData()
    }

    // MARK: Panel control (LauncherPanel forwards these from the responder chain)

    func begin(_ panel: QLPreviewPanel) {
        controlling = true
        panel.dataSource = self
        panel.delegate = self
    }

    func end(_ panel: QLPreviewPanel) {
        controlling = false
        wanted = false
        current = nil
        removeTemporaryFiles()
    }

    // MARK: QLPreviewPanelDataSource, QLPreviewPanelDelegate

    func numberOfPreviewItems(in panel: QLPreviewPanel!) -> Int { current == nil ? 0 : 1 }

    func previewPanel(_ panel: QLPreviewPanel!, previewItemAt index: Int) -> QLPreviewItem! { current.map { $0 as NSURL } }

    func previewPanel(_ panel: QLPreviewPanel!, handle event: NSEvent!) -> Bool {
        guard let event, event.type == .keyDown else { return false }
        return keyHandler(event)
    }

    func previewPanel(_ panel: QLPreviewPanel!, sourceFrameOnScreenFor item: QLPreviewItem!) -> NSRect { sourceFrame() }

    // MARK: Clipboard items as files

    /// A clipboard item as a file Quick Look can open: its first copied file, or its text, picture or colour
    /// written to the private folder (once per item while the preview is open).
    func file(for c: ClipItem) -> URL? {
        if c.kind == .file {
            return c.text.split(separator: "\n").first.map { URL(fileURLWithPath: String($0)) }
        }
        let dir = folder.appendingPathComponent(String(c.id), isDirectory: true)
        let name: String
        let data: () -> Data?
        switch c.kind {
        case .image:
            name = (c.title.isEmpty ? "Copied Image" : Self.safeName(c.title)) + ".png"
            data = { ClipboardHistory.shared.image(c.id) }
        case .color:
            name = Self.safeName(c.text.trimmingCharacters(in: .whitespacesAndNewlines)) + ".png"
            data = { Self.swatch(c.text) }
        default:
            name = (c.title.isEmpty ? (c.kind == .link ? "Copied Link" : "Copied Text") : Self.safeName(c.title)) + ".txt"
            data = { Data((c.truncated ? ClipboardHistory.shared.fullText(c.id) ?? c.text : c.text).utf8) }
        }
        let url = dir.appendingPathComponent(name)
        if FileManager.default.fileExists(atPath: url.path) { return url }
        guard let bytes = data() else { return nil }
        let fm = FileManager.default
        try? fm.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        try? fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
        try? fm.createDirectory(at: dir, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        guard fm.createFile(atPath: url.path, contents: bytes, attributes: [.posixPermissions: 0o600]) else { return nil }
        return url
    }

    /// Our own copies of clipboard items, gone as soon as nothing previews them (they are never the user's files).
    func removeTemporaryFiles() {
        if FileManager.default.fileExists(atPath: folder.path) { try? FileManager.default.removeItem(at: folder) }
    }

    private static func safeName(_ s: String) -> String {
        let cleaned = s.replacingOccurrences(of: "/", with: "-").replacingOccurrences(of: ":", with: "-").trimmingCharacters(in: .whitespacesAndNewlines)
        return String(cleaned.prefix(60)).isEmpty ? "Copied Item" : String(cleaned.prefix(60))
    }

    private static func swatch(_ hex: String) -> Data? {
        guard let color = NSColor(hex: hex.trimmingCharacters(in: .whitespacesAndNewlines)),
              let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 512, pixelsHigh: 512, bitsPerSample: 8, samplesPerPixel: 4,
                                         hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return nil }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        color.setFill()
        NSBezierPath(roundedRect: NSRect(x: 0, y: 0, width: 512, height: 512), xRadius: 48, yRadius: 48).fill()
        NSGraphicsContext.restoreGraphicsState()
        return rep.representation(using: .png, properties: [:])
    }
}
