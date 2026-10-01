// OAuth for extensions (Raycast's OAuth.PKCEClient: authorize, getTokens, setTokens, removeTokens),
// with our own redirect and never Raycast's services.
//
// - The extension builds the authorization URL itself (the runtime's PKCEClient makes the PKCE
//   verifier, the S256 challenge and the state). bp-overlay.js points its redirect URI at
//   `betterpalette://oauth?package_name=Extension` (register that with the provider), instead of
//   raycast.com/redirect or raycast://.
// - authorize opens the URL in the browser and waits (up to 10 minutes) for the redirect, which
//   DeepLinks.swift hands to `handle(_:)` (registered in DeepLinks.handlers from `install()`). The
//   `state` in the redirect picks the waiting request; the code goes back to the extension, which
//   exchanges it with the provider and calls setTokens.
// - Raycast's OAuth proxies (*.oauth.raycast.com, which @raycast/utils' built-in providers use) are
//   refused: the extension gets "needs a personal access token" and, if it declares a password
//   preference (the PAT path of @raycast/utils' OAuthService), the preferences form opens.
// - Tokens live in extensions/<name>/oauth.json, created 0600 before anything is written, one entry
//   per providerId. Never the Keychain; never backed up; the sandbox keeps other extensions out.
//
// While a sign-in is waiting, the palette has hidden (the browser took focus) and would stop the
// extension: ExtensionHost.stop() defers itself, and once the tokens are saved the host is stopped
// and the command opens in the palette again (ExtensionMenuBar.shared.openCommand, set by the palette).

import AppKit

enum ExtensionOAuth {
    static let redirectURI = "betterpalette://oauth?package_name=Extension"
    static let timeout: TimeInterval = 600

    private struct Waiting {
        let host: ExtensionHost
        let provider: String
        let started: Date
        let done: (Result<String, Error>) -> Void
    }

    private static var waiting: [String: Waiting] = [:] // state → request (main queue)
    /// Hosts that got their code while the palette had let them go: stopped after setTokens.
    private static var finishing: [ObjectIdentifier: ExtensionHost] = [:]
    private static var installed = false

    /// Registers the redirect handler with DeepLinks (once).
    static func install() {
        guard !installed else { return }
        installed = true
        DeepLinks.handlers.append { url in handle(url) }
    }

    static func isWaiting(_ host: ExtensionHost) -> Bool { waiting.values.contains { $0.host === host } }

    static func error(_ message: String) -> Error { NSError(domain: "OAuth", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }

    // MARK: authorize

    /// Whether `url` goes through one of Raycast's hosted OAuth proxies or redirect pages.
    static func usesRaycastService(_ url: URL) -> Bool {
        guard let host = url.host?.lowercased() else { return false }
        return host == "raycast.com" || host.hasSuffix(".raycast.com")
    }

    /// Validates and rewrites an authorization URL: Raycast proxies are refused, a Raycast
    /// redirect_uri is replaced by ours. Returns the URL to open and its `state`.
    static func prepare(_ string: String) -> Result<(url: URL, state: String?), Error> {
        guard var parts = URLComponents(string: string), let url = parts.url, ["https", "http"].contains(url.scheme ?? "") else {
            return .failure(error("Not an authorization URL: \(string.prefix(80))"))
        }
        if usesRaycastService(url) {
            return .failure(error("This extension signs in through Raycast's OAuth service, which BetterPalette doesn't use. It needs a personal access token: set one in Configure Extension (⌘⇧,)."))
        }
        let items = parts.queryItems ?? []
        if let i = items.firstIndex(where: { $0.name == "redirect_uri" }), let value = items[i].value,
           let redirect = URL(string: value), usesRaycastService(redirect) || redirect.scheme == "raycast" || redirect.scheme == "com.raycast" {
            var encoded = parts.percentEncodedQueryItems ?? []
            var allowed = CharacterSet.alphanumerics
            allowed.insert(charactersIn: "-._~")
            encoded[i].value = redirectURI.addingPercentEncoding(withAllowedCharacters: allowed)
            parts.percentEncodedQueryItems = encoded
        }
        guard let final = parts.url else { return .failure(error("Bad authorization URL")) }
        return .success((final, items.first { $0.name == "state" }?.value))
    }

    static func authorize(host: ExtensionHost, payload: [String: Any], done: @escaping (Result<String, Error>) -> Void) {
        install()
        let client = payload["client"] as? [String: Any] ?? [:]
        let provider = client["name"] as? String ?? host.ext.title
        switch prepare(payload["url"] as? String ?? "") {
        case .failure(let e):
            ExtensionHost.log("[\(host.ext.name)] OAuth refused: \(e.localizedDescription)")
            done(.failure(e))
            // The PAT path: an optional password preference the extension reads instead of signing in.
            if ExtensionRegistry.declaredPreferences(host.ext, host.command).contains(where: { $0.type == "password" }) {
                host.onOpenPreferences()
            }
        case .success(let (url, state)):
            let key = state ?? "nostate-\(UUID().uuidString)"
            waiting[key] = Waiting(host: host, provider: provider, started: Date(), done: done)
            ExtensionHost.log("[\(host.ext.name)] OAuth: signing in to \(provider) at \(url.host ?? "?")")
            if let capture = host.sideEffectOverride {
                capture("OAuth/authorize", ["target": url.absoluteString])
            } else {
                HUD.show("Sign in to \(provider) in your browser")
                NSWorkspace.shared.open(url)
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + timeout) {
                guard let w = waiting[key], w.host === host else { return }
                finish(key, .failure(error("Signing in to \(provider) timed out")))
            }
        }
    }

    // MARK: Redirect

    /// betterpalette://oauth?code=…&state=… (or ?error=…). Returns true if it was an OAuth redirect.
    @discardableResult
    static func handle(_ url: URL) -> Bool {
        guard url.scheme == "betterpalette", url.host == "oauth" else { return false }
        let items = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems ?? []
        let value = { (name: String) in items.first { $0.name == name }?.value }
        // The state picks the request; a provider that drops it still works when only one is waiting.
        let key = value("state").flatMap { waiting[$0] != nil ? $0 : nil } ?? (waiting.count == 1 ? waiting.keys.first : nil)
        guard let key else {
            HUD.show("No sign-in is waiting for this redirect")
            return true
        }
        if let code = value("code"), !code.isEmpty {
            finish(key, .success(code))
        } else {
            let reason = [value("error"), value("error_description")].compactMap { $0 }.joined(separator: ": ")
            finish(key, .failure(error(reason.isEmpty ? "The provider sent no authorization code" : reason)))
        }
        return true
    }

    private static func finish(_ key: String, _ result: Result<String, Error>) {
        guard let w = waiting.removeValue(forKey: key) else { return }
        w.done(result)
        guard w.host.stopDeferred else { return }
        // The palette let go of this command while we waited: let it exchange the code and save
        // the tokens (or give it 30 s), then stop it and open the command again.
        if case .failure = result { return w.host.stop() }
        finishing[ObjectIdentifier(w.host)] = w.host
        DispatchQueue.main.asyncAfter(deadline: .now() + 30) { reopen(w.host) }
    }

    /// OAuth/setTokens arrived from `host`.
    static func tokensSaved(by host: ExtensionHost) {
        guard finishing[ObjectIdentifier(host)] != nil else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { reopen(host) } // let it finish its own follow-up
    }

    private static func reopen(_ host: ExtensionHost) {
        guard finishing.removeValue(forKey: ObjectIdentifier(host)) != nil else { return }
        host.stop()
        guard !Settings.isTestRun, host.command.isView else { return }
        ExtensionMenuBar.shared.openCommand(ExtensionRegistry.action(host.ext, host.command), host.launchOptions, false)
    }

    // MARK: Tokens (oauth.json)

    static func file(_ ext: InstalledExtension) -> URL { ExtensionRegistry.dataDirectory(for: ext.name).appendingPathComponent("oauth.json") }

    private static func all(_ ext: InstalledExtension) -> [String: [String: Any]] {
        (try? Data(contentsOf: file(ext))).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: [String: Any]] } ?? [:]
    }

    private static func key(_ provider: String?) -> String { (provider?.isEmpty == false ? provider! : "default") }

    /// The TokenSet for getTokens (tsapi.fig TokenSet: updatedAt in seconds), or nil.
    static func tokens(_ ext: InstalledExtension, provider: String?) -> [String: Any]? {
        all(ext)[key(provider)]
    }

    @discardableResult
    static func setTokens(_ ext: InstalledExtension, _ payload: [String: Any]) -> Bool {
        guard let access = payload["accessToken"] as? String else { return false }
        var set: [String: Any] = ["accessToken": access, "updatedAt": Int(Date().timeIntervalSince1970)]
        for k in ["refreshToken", "idToken", "scope"] { if let v = payload[k] as? String { set[k] = v } }
        if let e = payload["expiresIn"] as? NSNumber { set["expiresIn"] = e.intValue }
        var tokens = all(ext)
        tokens[key(payload["providerId"] as? String)] = set
        return write(ext, tokens)
    }

    static func removeTokens(_ ext: InstalledExtension, provider: String?) {
        var tokens = all(ext)
        tokens.removeValue(forKey: key(provider))
        write(ext, tokens)
    }

    /// Owner-only from the first byte: a 0600 temp file renamed over the old one.
    @discardableResult
    private static func write(_ ext: InstalledExtension, _ tokens: [String: [String: Any]]) -> Bool {
        guard let data = try? JSONSerialization.data(withJSONObject: tokens, options: [.prettyPrinted, .sortedKeys]) else { return false }
        let target = file(ext)
        let tmp = target.deletingLastPathComponent().appendingPathComponent(".oauth.json.\(getpid()).tmp")
        let fm = FileManager.default
        try? fm.removeItem(at: tmp)
        guard fm.createFile(atPath: tmp.path, contents: data, attributes: [.posixPermissions: 0o600]) else { return false }
        guard rename(tmp.path, target.path) == 0 else { try? fm.removeItem(at: tmp); return false }
        return true
    }
}
