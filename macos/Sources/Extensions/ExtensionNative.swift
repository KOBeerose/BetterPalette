// Raycast's native Swift modules (`import … from "swift:../swift/<Module>"`), which BetterPalette
// doesn't build: the installer leaves them external, bp-overlay.js turns each into a stub whose
// functions call BP/native {module, fn, args}, and the ones below are answered here, natively, in the
// host. Every other function rejects with a clear message, so only the commands that need it break.
//
// Implemented (module → functions, extensions in raycast/extensions@29c078c4):
//   color-picker      pickColor                 Color Picker (BP/pickColor, ExtensionHost.swift)
//   SafariTabs        getLocalTabs(appName)     Safari: the open tabs, over Apple Events (ExtensionBrowser)
//   fullscreen        fullScreen(text)          Fullscreen Text: large type on the screen under the mouse
//   movecursor        moveCursor(dir, place)    Move Cursor to Next Display
//   Location          getLocationFromAddress    Menubar Weather: CLGeocoder (Apple's geocoder)
//   QuitAllButFocused quitButFront              Single Focus: quits regular apps but the front one and Finder
//   contacts          fetchAllContacts          FaceTime: asks you once per extension before sharing contacts
// Test runs never touch the screen, the cursor, other apps or your contacts: fixtures answer instead.

import AppKit
import Contacts
import CoreLocation

enum ExtensionNative {
    /// Functions BetterPalette answers, per module (the last path component of the `swift:` import).
    static let implemented: [String: [String]] = [
        "color-picker": ["pickColor", "pick_color"], "SafariTabs": ["getLocalTabs"], "fullscreen": ["fullScreen"],
        "movecursor": ["moveCursor"], "Location": ["getLocationFromAddress"], "QuitAllButFocused": ["quitButFront"],
        "contacts": ["fetchAllContacts"],
    ]

    static func error(_ message: String) -> Error { NSError(domain: "bp.native", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }

    /// Main queue in, `done` on the main queue.
    static func call(_ module: String, _ fn: String, _ args: [Any], host: ExtensionHost, done: @escaping (Result<Any?, Error>) -> Void) {
        let test = Settings.isTestRun
        func string(_ i: Int) -> String { args.indices.contains(i) ? "\(args[i])" : "" }
        switch (module, fn) {
        case ("SafariTabs", "getLocalTabs"):
            let bundle = string(0) == "Safari Technology Preview" ? "com.apple.SafariTechnologyPreview" : "com.apple.Safari"
            if test { return done(.success([localTab(window: 1, index: 1, title: "BetterPalette Test Page", url: "https://example.com/bp-test")])) }
            guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bundle).first else { return done(.success([Any]())) } // never launch it
            let browser = ExtensionBrowser.Browser(bundleID: bundle, name: app.localizedName ?? "Safari", kind: .safari)
            DispatchQueue.global(qos: .userInitiated).async {
                let result = Result<Any?, Error> {
                    try ExtensionBrowser.tabs(browser).map { t -> [String: Any] in
                        let parts = t.key.split(separator: ":").compactMap { Int($0) }
                        return localTab(window: parts.first ?? 0, index: parts.last ?? 0, title: t.title, url: t.url)
                    }
                }
                DispatchQueue.main.async { done(result) }
            }
        case ("fullscreen", "fullScreen"):
            host.record("BP/native fullscreen.fullScreen", ["text": string(0)])
            if !test { LargeType.show(string(0)) }
            done(.success(nil))
        case ("movecursor", "moveCursor"):
            done(Result { try moveCursor(direction: string(0), placement: string(1), warp: !test) })
        case ("Location", "getLocationFromAddress"):
            if test { return done(.success(["latitude": 48.8566, "longitude": 2.3522, "locality": "Paris", "country": "France", "countryCode": "FR"])) }
            CLGeocoder().geocodeAddressString(string(0)) { placemarks, failure in
                guard let p = placemarks?.first, let location = p.location else {
                    return done(.failure(error(failure?.localizedDescription ?? "Couldn't find \(string(0))")))
                }
                var out: [String: Any] = ["latitude": location.coordinate.latitude, "longitude": location.coordinate.longitude]
                for (k, v) in [("thoroughfare", p.thoroughfare), ("subThoroughfare", p.subThoroughfare), ("locality", p.locality), ("subLocality", p.subLocality),
                               ("administrativeArea", p.administrativeArea), ("subAdministrativeArea", p.subAdministrativeArea),
                               ("postalCode", p.postalCode), ("country", p.country), ("countryCode", p.isoCountryCode)] {
                    if let v { out[k] = v }
                }
                done(.success(out))
            }
        case ("QuitAllButFocused", "quitButFront"):
            let front = host.sourceApp ?? NSWorkspace.shared.frontmostApplication
            let keep = Set(["com.apple.finder", Bundle.main.bundleIdentifier ?? "", front?.bundleIdentifier ?? ""])
            let apps = NSWorkspace.shared.runningApplications.filter {
                $0 != NSRunningApplication.current && $0.activationPolicy == .regular && !keep.contains($0.bundleIdentifier ?? "")
            }
            host.record("BP/native QuitAllButFocused.quitButFront", ["target": "\(apps.count) app(s)"])
            if !test { apps.forEach { $0.terminate() } }
            done(.success(nil))
        case ("contacts", "fetchAllContacts"):
            contacts(host, done)
        default:
            done(.failure(error("\(host.ext.title) needs Raycast's native module \(module) (\(fn)), which BetterPalette doesn't build")))
        }
    }

    private static func localTab(window: Int, index: Int, title: String, url: String) -> [String: Any] {
        ["uuid": "\(window)-\(index)", "title": title, "url": url, "window_id": window, "index": index, "is_local": true]
    }

    // MARK: movecursor (same behaviour as the extension's own Swift)

    static func moveCursor(direction: String, placement: String, warp: Bool) throws -> String {
        guard let offset = ["next": 1, "previous": -1][direction] else { throw error("Unknown cursor direction.") }
        guard ["relative", "center"].contains(placement) else { throw error("Unknown cursor placement mode.") }
        var count: UInt32 = 0
        guard CGGetActiveDisplayList(0, nil, &count) == .success, count > 0 else { throw error("No active displays were detected.") }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        CGGetActiveDisplayList(count, &ids, &count)
        let bounds: [CGRect] = ids.prefix(Int(count)).map { CGDisplayBounds($0) }.filter { $0.width > 0 && $0.height > 0 }
        let displays = bounds.sorted { (a: CGRect, b: CGRect) -> Bool in a.minX == b.minX ? a.minY < b.minY : a.minX < b.minX }
        guard displays.count > 1 else { return "Only one display detected." }
        guard let mouse = CGEvent(source: nil)?.location else { throw error("Could not read the current mouse position.") }
        let source = displays.firstIndex { $0.contains(mouse) } ?? 0
        let from = displays[source], to = displays[(source + offset + displays.count) % displays.count]
        var point = CGPoint(x: to.midX, y: to.midY)
        if placement == "relative" {
            let x: CGFloat = to.minX + (mouse.x - from.minX) / from.width * to.width
            let y: CGFloat = to.minY + (mouse.y - from.minY) / from.height * to.height
            point = CGPoint(x: min(max(x, to.minX), to.maxX - 1), y: min(max(y, to.minY), to.maxY - 1))
        }
        if warp {
            let result = CGWarpMouseCursorPosition(point)
            guard result == .success else { throw error("macOS rejected cursor movement (CGError \(result.rawValue)).") }
        }
        return "Cursor moved to \(direction) display" + (placement == "center" ? " center." : ".")
    }

    // MARK: contacts

    /// All contacts, after you allow this extension once (remembered in its state.json, which the
    /// extension itself can't read or write).
    private static func contacts(_ host: ExtensionHost, _ done: @escaping (Result<Any?, Error>) -> Void) {
        let key = "consent.contacts"
        if Settings.isTestRun {
            host.record("BP/native contacts.fetchAllContacts", [:])
            return done(.success([["id": "test-1", "givenName": "Ada", "familyName": "Lovelace", "nickName": "",
                                   "phoneNumbers": [["value": "+44 20 0000 0000", "isMobile": true]], "emailAddresses": [["value": "ada@example.com"]]]]))
        }
        if ExtensionRegistry.state(host.ext.name)[key] != "allow" {
            let alert = NSAlert()
            alert.messageText = "Share your contacts with “\(host.ext.title)”?"
            alert.informativeText = "The extension asks for every contact's name, phone numbers and email addresses. It can send them anywhere it can reach."
            alert.addButton(withTitle: "Allow")
            alert.addButton(withTitle: "Don't Allow")
            alert.window.level = .modalPanel
            NSApp.activate(ignoringOtherApps: true)
            guard alert.runModal() == .alertFirstButtonReturn else { return done(.failure(error("Access to contacts was denied"))) }
            ExtensionRegistry.setState(host.ext.name, key, "allow")
        }
        let store = CNContactStore()
        store.requestAccess(for: .contacts) { granted, _ in
            guard granted else {
                return DispatchQueue.main.async { done(.failure(error("Allow BetterPalette in System Settings → Privacy & Security → Contacts"))) }
            }
            let keys = [CNContactGivenNameKey, CNContactFamilyNameKey, CNContactNicknameKey, CNContactPhoneNumbersKey,
                        CNContactEmailAddressesKey, CNContactIdentifierKey] as [CNKeyDescriptor]
            var out: [[String: Any]] = []
            let ok = (try? store.enumerateContacts(with: CNContactFetchRequest(keysToFetch: keys)) { c, _ in
                out.append(["id": c.identifier, "givenName": c.givenName, "familyName": c.familyName, "nickName": c.nickname,
                            "phoneNumbers": c.phoneNumbers.map { ["value": $0.value.stringValue, "isMobile": $0.label == CNLabelPhoneNumberMobile] },
                            "emailAddresses": c.emailAddresses.map { ["value": $0.value as String] }])
            }) != nil
            out.sort { ($0["givenName"] as? String ?? "") < ($1["givenName"] as? String ?? "") }
            DispatchQueue.main.async { done(ok ? .success(out) : .failure(error("Couldn't read your contacts"))) }
        }
    }
}

/// Large type over the screen under the mouse; a click or Esc closes it.
final class LargeType: NSObject {
    private static var current: LargeType?
    private let window: NSWindow
    private var monitors: [Any] = []

    static func show(_ text: String) {
        current?.close()
        current = LargeType(text)
    }

    private init(_ text: String) {
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main ?? NSScreen.screens[0]
        window = NSWindow(contentRect: screen.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        super.init()
        window.level = .screenSaver
        window.isOpaque = false
        window.backgroundColor = NSColor(calibratedWhite: 0, alpha: 0.75)
        window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        window.isReleasedWhenClosed = false
        let inset = screen.frame.size.width * 0.05
        let available = NSSize(width: screen.frame.width - 2 * inset, height: screen.frame.height - 2 * inset)
        // The largest bold size whose wrapped text fits.
        var size: CGFloat = 220
        while size > 24 {
            let bounds = (text as NSString).boundingRect(with: NSSize(width: available.width, height: .greatestFiniteMagnitude), options: [.usesLineFragmentOrigin],
                                                         attributes: [.font: NSFont.systemFont(ofSize: size, weight: .bold)])
            if bounds.height <= available.height && bounds.width <= available.width { break }
            size *= 0.9
        }
        let label = NSTextField(wrappingLabelWithString: text)
        label.font = .systemFont(ofSize: size, weight: .bold)
        label.textColor = .white
        label.alignment = .center
        label.preferredMaxLayoutWidth = available.width
        let height = label.fittingSize.height
        label.frame = NSRect(x: inset, y: (screen.frame.height - height) / 2, width: available.width, height: height)
        window.contentView?.addSubview(label)
        window.orderFrontRegardless()
        let close: (NSEvent) -> Void = { [weak self] e in
            if e.type != .keyDown || e.keyCode == 53 { DispatchQueue.main.async { self?.close() } }
        }
        if let m = NSEvent.addGlobalMonitorForEvents(matching: [.keyDown, .leftMouseDown], handler: close) { monitors.append(m) }
        if let m = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .leftMouseDown], handler: { close($0); return $0 }) { monitors.append(m) }
    }

    private func close() {
        monitors.forEach(NSEvent.removeMonitor)
        monitors = []
        window.orderOut(nil)
        if Self.current === self { Self.current = nil }
    }
}
