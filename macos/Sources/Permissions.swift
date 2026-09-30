// Permission helpers. macOS only lists an app under Input Monitoring / Accessibility after the app has
// asked once, so "Grant" first asks (which adds BetterPalette to the list and prompts), then opens the
// right pane with a floating tile you can drag into the list (the Wox approach). The tile closes on its
// own once the permission is on.

import AppKit
import SwiftUI

enum Permission: String {
    case accessibility, inputMonitoring

    var granted: Bool {
        switch self {
        case .accessibility: AXIsProcessTrusted()
        case .inputMonitoring: CGPreflightListenEventAccess()
        }
    }

    var paneURL: URL {
        switch self {
        case .accessibility: URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!
        case .inputMonitoring: URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")!
        }
    }

    var title: String { self == .accessibility ? "Accessibility" : "Input Monitoring" }

    /// Registers the app in the list (and shows the system prompt the first time), then opens the pane
    /// and the drag tile.
    func grant() {
        switch self {
        case .accessibility: _ = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary)
        case .inputMonitoring: _ = CGRequestListenEventAccess()
        }
        NSWorkspace.shared.open(paneURL)
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { PermissionDragTile.shared.show(for: self) }
    }
}

/// A small floating tile with BetterPalette's icon to drag into System Settings' permission list.
final class PermissionDragTile {
    static let shared = PermissionDragTile()
    private var panel: NSPanel?
    private var timer: Timer?

    func show(for permission: Permission) {
        guard !permission.granted else { return }
        let size = NSSize(width: 300, height: 128)
        let p = panel ?? {
            let p = NSPanel(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled, .closable, .nonactivatingPanel, .utilityWindow, .hudWindow],
                            backing: .buffered, defer: false)
            p.level = .floating
            p.isFloatingPanel = true
            p.hidesOnDeactivate = false
            p.isReleasedWhenClosed = false
            p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            panel = p
            return p
        }()
        p.title = "Drag into \(permission.title)"
        p.contentView = NSHostingView(rootView: DragTileView(permission: permission))
        if let screen = NSScreen.main {
            let f = screen.visibleFrame
            p.setFrameOrigin(NSPoint(x: f.maxX - size.width - 40, y: f.minY + 60))
        }
        p.orderFrontRegardless()
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] t in
            guard permission.granted else { return }
            t.invalidate()
            self?.panel?.orderOut(nil)
            HUD.show("\(permission.title) is on ✓")
        }
    }
}

private struct DragTileView: View {
    let permission: Permission

    var body: some View {
        HStack(spacing: 14) {
            Image(nsImage: NSApp.applicationIconImage)
                .resizable().frame(width: 64, height: 64)
                .onDrag { NSItemProvider(object: Bundle.main.bundleURL as NSURL) }
                .help("Drag me into the list")
            VStack(alignment: .leading, spacing: 4) {
                Text("Drag BetterPalette into the list").font(.headline)
                Text("…then switch it on. If it's already listed, just flip its switch.").font(.caption).foregroundStyle(.secondary)
            }
        }
        .padding(16)
    }
}

/// Status row with live updates: green when granted, a Grant button otherwise.
struct PermissionRow: View {
    let permission: Permission
    let why: String
    @State private var granted = false
    private let tick = Timer.publish(every: 1, on: .main, in: .common).autoconnect()

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: granted ? "checkmark.circle.fill" : "circle").font(.title2).foregroundStyle(granted ? .green : .secondary)
            VStack(alignment: .leading, spacing: 2) {
                Text(permission.title).font(.headline)
                Text(why).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer()
            if !granted { Button("Grant…") { permission.grant() } }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 10).fill(Color.secondary.opacity(0.08)))
        .onAppear { granted = permission.granted }
        .onReceive(tick) { _ in granted = permission.granted }
    }
}
