// OAuth sign-in for remote MCP servers (ROADMAP 5.7; ported from the Windows build's McpOAuth.cs), as the MCP
// authorization spec asks (2025-06-18, with 2025-11-25's discovery fallbacks):
//
// 1. A server that wants a sign-in answers 401 with `WWW-Authenticate: Bearer resource_metadata="…", scope="…"`.
//    Its protected resource metadata (RFC 9728) names its authorization server; without the header, the well-known
//    URIs under the server's origin are tried. The metadata's `resource` must cover the server's URL.
// 2. The authorization server's metadata (RFC 8414, or OpenID discovery; issuers with a path too). Its `issuer` must
//    be the one asked for, and it must list PKCE S256 in `code_challenge_methods_supported` (refused otherwise).
// 3. With no client ID set on the server's row, BetterPalette registers itself (RFC 7591) as a public native client
//    with the redirect betterpalette://oauth/mcp, or http://127.0.0.1:<port>/callback when the server refuses a
//    custom scheme. A registration is kept for the next sign-in and forgotten on sign-out.
// 4. Authorization code + PKCE S256 with `resource` (RFC 8707) naming the MCP server, in your default browser
//    (not ASWebAuthenticationSession: it can't take the 127.0.0.1 redirect, and the browser has your sign-ins).
//    The redirect comes back as a betterpalette:// link (DeepLinks.swift → handle) or to a one-shot listener on
//    127.0.0.1. Its `state` must be the waiting sign-in's exactly, and `iss` the issuer's (RFC 9207) when sent or
//    promised; anything else is refused and the sign-in keeps waiting.
// 5. Tokens: secrets.json (owner-only) as "mcp-oauth-<ID>", never settings.json, logs or backups. The access token
//    goes only to the URL that was signed in to (MCPHTTP.swift adds it, replacing any Authorization header), is
//    renewed a minute before it expires and once more on a 401; a refused refresh token means "needs sign-in".
//
// No redirects are followed (metadata, registration, tokens, the MCP endpoint), and every OAuth endpoint must be
// https (http only on 127.0.0.1 / localhost). The browser step is MCPOAuth.openBrowser, which never opens anything
// in a test run: the self-test replaces it with a request to the mock's authorize endpoint.

import AppKit
import CryptoKit
import Security

/// What is kept per server in secrets.json: the client, the endpoints and the tokens.
struct MCPOAuthState: Codable, Equatable {
    /// The address signed in to: the token is sent to it alone (a changed URL means signing in again).
    var mcpUrl = ""
    var resource = ""
    var issuer = ""
    var tokenEndpoint = ""
    var revocationEndpoint: String?
    var clientId = ""
    var clientSecret: String?
    /// "none", "client_secret_post" or "client_secret_basic".
    var authMethod = "none"
    var redirectUri = ""
    /// Registered by dynamic client registration (reused by the next sign-in; dropped on sign-out).
    var registered = false
    var accessToken: String?
    var refreshToken: String?
    /// Unix seconds; 0 when the server didn't say.
    var expiresAt: Int64 = 0
    var scope: String?
}

/// A client you registered with the server yourself (Settings: the server's row).
struct MCPOAuthClient: Codable, Equatable {
    var clientId = ""
    var clientSecret: String?
    /// Redirect to http://127.0.0.1:<port>/callback instead of betterpalette://oauth/mcp.
    var loopback = false
}

enum MCPOAuth {
    static let deepLinkRedirect = "betterpalette://oauth/mcp"
    static var timeout: TimeInterval = 600

    /// Opens the authorization URL in the browser; false if it couldn't. Never opens anything in a test run.
    static var openBrowser: (URL) -> Bool = defaultOpenBrowser

    static func defaultOpenBrowser(_ url: URL) -> Bool {
        if Settings.isTestRun { return false }
        return NSWorkspace.shared.open(url)
    }

    private static let http = NoRedirects.session(timeout: 30)

    private struct Challenge { let resourceMetadata: URL?; let scope: String?; let error: String? }
    private struct Pending { let server: UUID; let code: OneShot<String>; let issuer: String; let issRequired: Bool; let loopback: Bool }

    private static let lock = NSLock()
    private static var challenges: [UUID: Challenge] = [:]
    private static var pending: [String: Pending] = [:] // state → sign-in
    private static var refreshing: [UUID: Task<String?, Never>] = [:]

    static func stateKey(_ id: UUID) -> String { "mcp-oauth-" + id.uuidString }
    static func clientKey(_ id: UUID) -> String { "mcp-oauth-client-" + id.uuidString }

    // MARK: Stored state

    static func load(_ id: UUID) -> MCPOAuthState? {
        SecretStore.get(stateKey(id)).flatMap { try? JSONDecoder().decode(MCPOAuthState.self, from: Data($0.utf8)) }
    }

    private static func save(_ id: UUID, _ state: MCPOAuthState?) {
        SecretStore.set(stateKey(id), state.flatMap { try? JSONEncoder().encode($0) }.map { String(decoding: $0, as: UTF8.self) })
    }

    static func configuredClient(_ id: UUID) -> MCPOAuthClient? {
        SecretStore.get(clientKey(id)).flatMap { try? JSONDecoder().decode(MCPOAuthClient.self, from: Data($0.utf8)) }
    }

    /// Sets your own client (an empty ID removes it: BetterPalette registers itself again).
    static func setConfiguredClient(_ id: UUID, clientId: String, secret: String?, loopback: Bool) {
        let cid = clientId.trimmingCharacters(in: .whitespaces)
        let value = cid.isEmpty ? nil : (try? JSONEncoder().encode(MCPOAuthClient(clientId: cid, clientSecret: (secret ?? "").isEmpty ? nil : secret, loopback: loopback)))
        SecretStore.set(clientKey(id), value.map { String(decoding: $0, as: UTF8.self) })
    }

    /// Signed in to this server's current URL (an access or a refresh token is kept).
    static func isSignedIn(_ config: MCPServerConfig) -> Bool {
        guard let s = load(config.id) else { return false }
        return s.mcpUrl == config.url.trimmingCharacters(in: .whitespaces) && (s.accessToken != nil || s.refreshToken != nil)
    }

    /// The server asked for a sign-in (401 with a Bearer challenge, or more scope) and none is in place.
    static func needsSignIn(_ config: MCPServerConfig) -> Bool {
        guard let c = lock.withLock({ challenges[config.id] }) else { return false }
        return !isSignedIn(config) || c.error == "insufficient_scope"
    }

    /// For the status line: " · signed in", or "".
    static func statusSuffix(_ config: MCPServerConfig) -> String { config.isRemote && isSignedIn(config) ? " · signed in" : "" }

    /// The OAuth line on the server's row.
    static func describe(_ config: MCPServerConfig) -> String {
        if isSignedIn(config), !needsSignIn(config), let s = load(config.id) {
            let host = URL(string: s.issuer)?.host ?? s.issuer
            let renews = s.refreshToken != nil ? "; renews by itself"
                : s.expiresAt > 0 ? "; expires \(Date(timeIntervalSince1970: TimeInterval(s.expiresAt)).formatted(date: .omitted, time: .shortened))" : ""
            return "Signed in (OAuth, \(host))\(renews)"
        }
        if needsSignIn(config) { return "Needs sign-in: the server asks for OAuth." }
        return "Not signed in. Sign in when the server asks for it (HTTP 401)."
    }

    /// The server was deleted: everything about it goes.
    static func forget(_ id: UUID) {
        cancelSignIn(id)
        save(id, nil)
        SecretStore.set(clientKey(id), nil)
        _ = lock.withLock { challenges.removeValue(forKey: id) }
    }

    /// For the self-test: the stored access token counts as expired.
    static func expireForTest(_ id: UUID) {
        guard var s = load(id) else { return }
        s.expiresAt = Int64(Date().timeIntervalSince1970) - 1
        save(id, s)
    }

    static func isWaiting(_ id: UUID) -> Bool { lock.withLock { pending.values.contains { $0.server == id } } }

    // MARK: What MCPHTTP asks

    /// The access token for a request to `config`'s URL, renewed first when it expires within a minute or when
    /// `refresh` (after a 401 with `used`). Nil when not signed in, or when the refresh was refused (tokens dropped).
    static func bearer(_ config: MCPServerConfig, refresh: Bool, used: String? = nil) async -> String? {
        guard var state = load(config.id), state.mcpUrl == config.url.trimmingCharacters(in: .whitespaces),
              state.accessToken != nil || state.refreshToken != nil else { return nil }
        if !refresh, !expiring(state), let access = state.accessToken { return access }
        guard state.refreshToken != nil else {
            if !refresh { return state.accessToken } // expired, nothing to renew it with: the server will say so
            state.accessToken = nil
            save(config.id, state)
            return nil
        }
        // One refresh at a time per server: the others wait for it and take its token.
        let baseline = used ?? state.accessToken
        let task = lock.withLock { () -> Task<String?, Never> in
            if let running = refreshing[config.id] { return running }
            let t = Task { await renew(config, used: baseline) }
            refreshing[config.id] = t
            return t
        }
        let token = await task.value
        lock.withLock { if refreshing[config.id] == task { refreshing[config.id] = nil } }
        return token
    }

    private static func renew(_ config: MCPServerConfig, used: String?) async -> String? {
        guard var current = load(config.id), current.mcpUrl == config.url.trimmingCharacters(in: .whitespaces) else { return nil }
        // Someone else renewed it meanwhile.
        if let access = current.accessToken, access != used, !expiring(current) { return access }
        guard let refreshToken = current.refreshToken else { return nil }
        do {
            let json = try await tokenRequest(current, ["grant_type": "refresh_token", "refresh_token": refreshToken, "resource": current.resource])
            apply(&current, json)
            save(config.id, current)
            return current.accessToken
        } catch let e as OAuthError where ["invalid_grant", "invalid_client", "unauthorized_client", "invalid_target"].contains(e.code ?? "") {
            current.accessToken = nil
            current.refreshToken = nil
            current.expiresAt = 0
            save(config.id, current)
            return nil
        } catch {
            return current.accessToken // unreachable for now: the request goes as it is, and the server says what it thinks
        }
    }

    private static func expiring(_ s: MCPOAuthState) -> Bool { s.expiresAt > 0 && Int64(Date().timeIntervalSince1970) >= s.expiresAt - 60 }

    /// A 401 or 403 from the server: its Bearer challenge is kept for Sign in. Returns the hint for the error line.
    static func challenged(_ config: MCPServerConfig, _ response: HTTPURLResponse) -> String {
        guard let p = bearerParams(response.value(forHTTPHeaderField: "WWW-Authenticate") ?? "") else {
            return isSignedIn(config) ? " (sign in again: Settings → AI → the server's row)" : " (check the server's headers, or Sign in on its row in Settings → AI)"
        }
        let error = p["error"]
        lock.withLock { challenges[config.id] = Challenge(resourceMetadata: p["resource_metadata"].flatMap(URL.init(string:)), scope: p["scope"], error: error) }
        if response.statusCode == 403 && error == "insufficient_scope" { return " (needs more access: Sign in again on its row in Settings → AI)" }
        return " (needs sign-in: Sign in on its row in Settings → AI)"
    }

    /// The auth-params of the Bearer challenge in a WWW-Authenticate value (names lower-cased), or nil.
    static func bearerParams(_ header: String) -> [String: String]? {
        let h = Array(header)
        var result: [String: String]?
        var inBearer = false
        var i = 0
        let n = h.count
        func isSpace(_ c: Character) -> Bool { c == " " || c == "\t" }
        while i < n {
            while i < n && (isSpace(h[i]) || h[i] == ",") { i += 1 }
            let start = i
            while i < n && !isSpace(h[i]) && h[i] != "," && h[i] != "=" { i += 1 }
            let name = String(h[start..<i])
            while i < n && isSpace(h[i]) { i += 1 }
            if !name.isEmpty, i < n, h[i] == "=", i + 1 >= n || h[i + 1] != "=" {
                i += 1
                while i < n && isSpace(h[i]) { i += 1 }
                var value = ""
                if i < n && h[i] == "\"" {
                    i += 1
                    while i < n && h[i] != "\"" {
                        if h[i] == "\\" && i + 1 < n { i += 1 }
                        value.append(h[i])
                        i += 1
                    }
                    i += 1
                } else {
                    while i < n && h[i] != "," { value.append(h[i]); i += 1 }
                }
                if inBearer { result?[name.lowercased()] = value.trimmingCharacters(in: .whitespaces) }
                continue
            }
            if name.isEmpty { i += 1; continue } // a stray "="
            // A token68 ("abc==") belongs to the scheme before it; any other bare token starts a new scheme.
            let token68 = i < n && h[i] == "="
            while i < n && h[i] == "=" { i += 1 }
            if token68 { continue }
            inBearer = name.caseInsensitiveCompare("Bearer") == .orderedSame
            if inBearer && result == nil { result = [:] }
        }
        return result
    }

    // MARK: Sign in

    private struct OAuthError: LocalizedError {
        let code: String?
        let message: String
        var errorDescription: String? { message }
    }

    private static func cancelSignIn(_ id: UUID) {
        let waiting = lock.withLock { () -> [Pending] in
            let mine = pending.filter { $0.value.server == id }
            for key in mine.keys { pending[key] = nil }
            return Array(mine.values)
        }
        for p in waiting { p.code.resolve(.failure(MCPError.failed("Sign-in cancelled"))) }
    }

    /// The whole sign-in: discovery, registration, the browser, the token. Throws MCPError with what went wrong.
    /// A second sign-in to the same server cancels the first.
    static func signIn(_ config: MCPServerConfig) async throws {
        if let why = Settings.shared.policy.mcpBlockReason(config) { throw MCPError.failed(why) }
        let text = config.url.trimmingCharacters(in: .whitespaces)
        guard let url = URL(string: text), ["http", "https"].contains(url.scheme?.lowercased() ?? ""), url.host != nil else {
            throw MCPError.failed("\(config.name): \(text) isn't an http or https address")
        }
        cancelSignIn(config.id)
        do {
            try await signInCore(config, url)
        } catch let e as URLError where e.code == .timedOut {
            throw MCPError.failed("\(config.name): the authorization server didn't answer in time")
        } catch let e as URLError {
            throw MCPError.failed("\(config.name): \(e.localizedDescription)")
        } catch let e as OAuthError {
            throw MCPError.failed(e.message)
        }
    }

    private static func signInCore(_ config: MCPServerConfig, _ url: URL) async throws {
        var challenge = lock.withLock { challenges[config.id] }
        var asked = challenge != nil
        if challenge == nil {
            // Not connected yet: ask the server itself (an initialize with no token) for its challenge.
            challenge = try await probe(url)
            asked = challenge != nil
        }

        // 1. Protected resource metadata (RFC 9728).
        let (resource, servers, scopes) = try await protectedResource(url, challenge)
        if servers == nil && !asked { throw MCPError.failed("\(config.name) doesn't ask for a sign-in") }
        let legacy = servers == nil // a 2025-03-26 server: its origin is the authorization server
        let issuer = servers?.first ?? origin(url)

        // 2. Authorization server metadata (RFC 8414 / OpenID discovery).
        let meta = try await authorizationServer(issuer, legacy: legacy)
        let scope = (challenge?.scope).flatMap { $0.isEmpty ? nil : $0 } ?? (scopes.map { $0.isEmpty ? nil : $0.joined(separator: " ") } ?? nil)

        var state = MCPOAuthState(mcpUrl: config.url.trimmingCharacters(in: .whitespaces), resource: resource, issuer: meta.issuer,
                                  tokenEndpoint: meta.token.absoluteString, revocationEndpoint: meta.revocation?.absoluteString)
        let previous = load(config.id)
        var loopback: Loopback?
        var key: String?
        defer {
            if let key { _ = lock.withLock { pending.removeValue(forKey: key) } }
            loopback?.close()
        }
        // 3. The client: yours, the one registered last time with this issuer, or a new registration (RFC 7591).
        if let mine = configuredClient(config.id) {
            state.clientId = mine.clientId
            state.clientSecret = mine.clientSecret
            state.authMethod = mine.clientSecret == nil ? "none" : meta.secretMethod
            if mine.loopback { loopback = try Loopback(port: 0) }
            state.redirectUri = loopback?.redirectURI ?? deepLinkRedirect
        } else if let p = previous, p.registered, p.issuer == meta.issuer, !p.clientId.isEmpty {
            state.clientId = p.clientId
            state.clientSecret = p.clientSecret
            state.authMethod = p.authMethod
            state.registered = true
            if let r = URL(string: p.redirectUri), r.scheme == "http" { loopback = try Loopback(port: r.port ?? 0) }
            state.redirectUri = loopback?.redirectURI ?? p.redirectUri
        } else {
            guard let registration = meta.registration else {
                throw MCPError.failed("\(config.name): the authorization server doesn't register clients; set a client ID on the server's row")
            }
            if try await !register(registration, redirect: deepLinkRedirect, scope: scope, &state) {
                // Refused the custom scheme: a loopback redirect (RFC 8252 §7.3), on the port it is registered with.
                let listener = try Loopback(port: 0)
                loopback = listener
                if try await !register(registration, redirect: listener.redirectURI, scope: scope, &state) {
                    throw MCPError.failed("\(config.name): the authorization server refused both redirects (betterpalette:// and 127.0.0.1)")
                }
            }
            state.registered = true
        }

        // 4. Authorization code + PKCE S256, with the resource (RFC 8707).
        let verifier = base64URL(random(32))
        let codeChallenge = base64URL(Data(SHA256.hash(data: Data(verifier.utf8))))
        let stateKey = base64URL(random(24))
        key = stateKey
        let waiting = Pending(server: config.id, code: OneShot<String>(), issuer: meta.issuer, issRequired: meta.issRequired, loopback: loopback != nil)
        lock.withLock { pending[stateKey] = waiting }
        var query = [("response_type", "code"), ("client_id", state.clientId), ("redirect_uri", state.redirectUri), ("state", stateKey),
                     ("code_challenge", codeChallenge), ("code_challenge_method", "S256"), ("resource", resource)]
        if let scope { query.append(("scope", scope)) }
        guard let authorize = withQuery(meta.authorization, query), openBrowser(authorize) else { throw MCPError.failed("Couldn't open the browser to sign in") }
        let code = try await waiting.code.wait(timeout: timeout, MCPError.failed("Signing in to \(config.name) timed out"))

        let json = try await tokenRequest(state, ["grant_type": "authorization_code", "code": code, "redirect_uri": state.redirectUri,
                                                  "code_verifier": verifier, "resource": resource])
        apply(&state, json)
        save(config.id, state)
        _ = lock.withLock { challenges.removeValue(forKey: config.id) }
    }

    /// Sign out: the tokens and a registered client are forgotten (here first, then revoked at the server, best
    /// effort), and the connection is closed.
    @MainActor
    static func signOut(_ config: MCPServerConfig) async {
        cancelSignIn(config.id)
        let state = load(config.id)
        save(config.id, nil)
        _ = lock.withLock { challenges.removeValue(forKey: config.id) }
        MCPHub.shared.stop(config.id)
        guard let state, let text = state.revocationEndpoint, let url = URL(string: text), secure(url) else { return }
        for (value, hint) in [(state.refreshToken, "refresh_token"), (state.accessToken, "access_token")] {
            guard let value else { continue }
            var request = clientRequest(url, state, ["token": value, "token_type_hint": hint])
            request.timeoutInterval = 5
            _ = try? await http.data(for: request)
        }
    }

    // MARK: Discovery

    private static func probe(_ url: URL) async throws -> Challenge? {
        let hello: [String: Any] = ["jsonrpc": "2.0", "id": 0, "method": "initialize",
                                    "params": ["protocolVersion": "2025-06-18", "capabilities": [String: Any](), "clientInfo": ["name": "BetterPalette", "version": "0"]]]
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.httpBody = try JSONSerialization.data(withJSONObject: hello)
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("application/json, text/event-stream", forHTTPHeaderField: "Accept")
        let (bytes, response) = try await http.bytes(for: request)
        bytes.task.cancel()
        guard let r = response as? HTTPURLResponse, [401, 403].contains(r.statusCode) else { return nil }
        guard let p = bearerParams(r.value(forHTTPHeaderField: "WWW-Authenticate") ?? "") else { return Challenge(resourceMetadata: nil, scope: nil, error: nil) }
        return Challenge(resourceMetadata: p["resource_metadata"].flatMap(URL.init(string:)), scope: p["scope"], error: p["error"])
    }

    /// RFC 9728: (resource, authorization servers, scopes). Without metadata: the canonical URL and nil.
    private static func protectedResource(_ url: URL, _ challenge: Challenge?) async throws -> (String, [String]?, [String]?) {
        var candidates: [URL] = challenge?.resourceMetadata.map { [$0] } ?? []
        for u in resourceMetadataURLs(url) where !candidates.contains(u) { candidates.append(u) }
        for candidate in candidates where secure(candidate) {
            guard let doc = try await getJSON(candidate) else { continue }
            let servers = strings(doc["authorization_servers"])
            if servers.isEmpty { continue }
            let resource = doc["resource"] as? String ?? canonical(url)
            if !resourceCovers(resource, url) { throw MCPError.failed("The server's metadata names another resource (\(resource))") }
            return (resource, servers, strings(doc["scopes_supported"]))
        }
        return (canonical(url), nil, nil)
    }

    /// "https://host:8443", the default port left out.
    static func origin(_ url: URL) -> String {
        let scheme = (url.scheme ?? "https").lowercased()
        let host = (url.host ?? "").lowercased()
        let port = url.port.flatMap { (scheme == "https" && $0 == 443) || (scheme == "http" && $0 == 80) ? nil : $0 }
        return "\(scheme)://\(host.contains(":") ? "[\(host)]" : host)" + (port.map { ":\($0)" } ?? "")
    }

    private static func path(_ url: URL) -> String {
        var p = URLComponents(url: url, resolvingAgainstBaseURL: false)?.percentEncodedPath ?? url.path
        while p.hasSuffix("/") { p.removeLast() }
        return p
    }

    /// RFC 9728 §3.1: the path-inserted well-known URI, then the origin's.
    static func resourceMetadataURLs(_ url: URL) -> [URL] {
        let o = origin(url), p = path(url)
        return (p.isEmpty ? [] : [o + "/.well-known/oauth-protected-resource" + p]).compactMap(URL.init(string:)) + [URL(string: o + "/.well-known/oauth-protected-resource")!]
    }

    /// RFC 8414 §3.1 and OpenID discovery, for an issuer with or without a path.
    static func authorizationServerMetadataURLs(_ issuer: URL) -> [URL] {
        let o = origin(issuer), p = path(issuer)
        let list = p.isEmpty ? [o + "/.well-known/oauth-authorization-server", o + "/.well-known/openid-configuration"]
            : [o + "/.well-known/oauth-authorization-server" + p, o + "/.well-known/openid-configuration" + p, o + p + "/.well-known/openid-configuration"]
        return list.compactMap(URL.init(string:))
    }

    private struct ServerMetadata {
        let issuer: String
        let authorization: URL
        let token: URL
        let registration: URL?
        let revocation: URL?
        let issRequired: Bool
        let secretMethod: String
    }

    private static func authorizationServer(_ issuerText: String, legacy: Bool) async throws -> ServerMetadata {
        guard let issuer = URL(string: issuerText), issuer.host != nil, secure(issuer) else { throw MCPError.failed("The authorization server \(issuerText) isn't an https address") }
        func trimmed(_ s: String) -> String { s.hasSuffix("/") ? String(s.dropLast()) : s }
        for candidate in authorizationServerMetadataURLs(issuer) {
            guard let doc = try await getJSON(candidate) else { continue }
            let said = doc["issuer"] as? String
            guard let said, trimmed(said) == trimmed(issuerText) else { throw MCPError.failed("The authorization server's metadata names another issuer (\(said ?? "none"))") }
            // The 2025-11-25 spec: refuse when PKCE isn't listed.
            guard strings(doc["code_challenge_methods_supported"]).contains("S256") else {
                throw MCPError.failed("The authorization server doesn't say it supports PKCE (S256), so BetterPalette won't sign in to it")
            }
            guard let auth = try endpoint(doc, "authorization_endpoint") else { throw MCPError.failed("The authorization server's metadata has no authorization_endpoint") }
            guard let token = try endpoint(doc, "token_endpoint") else { throw MCPError.failed("The authorization server's metadata has no token_endpoint") }
            let methods = strings(doc["token_endpoint_auth_methods_supported"])
            return ServerMetadata(issuer: said, authorization: auth, token: token, registration: try endpoint(doc, "registration_endpoint"),
                                  revocation: try endpoint(doc, "revocation_endpoint"), issRequired: doc["authorization_response_iss_parameter_supported"] as? Bool == true,
                                  secretMethod: methods.contains("client_secret_basic") || !methods.contains("client_secret_post") ? "client_secret_basic" : "client_secret_post")
        }
        guard legacy else { throw MCPError.failed("No authorization server metadata at \(issuer.host ?? issuerText)") }
        // 2025-03-26: a server with no metadata uses its origin's default paths.
        let o = origin(issuer)
        return ServerMetadata(issuer: o, authorization: URL(string: o + "/authorize")!, token: URL(string: o + "/token")!,
                              registration: URL(string: o + "/register"), revocation: nil, issRequired: false, secretMethod: "client_secret_basic")
    }

    private static func endpoint(_ doc: [String: Any], _ name: String) throws -> URL? {
        guard let text = doc[name] as? String, let url = URL(string: text), url.host != nil else { return nil }
        if !secure(url) { throw MCPError.failed("The authorization server's \(name) isn't https (\(url.host ?? text))") }
        return url
    }

    private static func strings(_ value: Any?) -> [String] { (value as? [Any] ?? []).compactMap { $0 as? String } }

    private static func getJSON(_ url: URL) async throws -> [String: Any]? {
        var request = URLRequest(url: url)
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("2025-06-18", forHTTPHeaderField: "MCP-Protocol-Version")
        let (data, response) = try await http.data(for: request)
        // A redirect counts as missing: none are followed.
        guard let r = response as? HTTPURLResponse, (200..<300).contains(r.statusCode) else { return nil }
        return try? JSONSerialization.jsonObject(with: data) as? [String: Any]
    }

    /// https anywhere; http only on this Mac.
    static func secure(_ url: URL) -> Bool {
        switch url.scheme?.lowercased() {
        case "https": return true
        case "http": return ["127.0.0.1", "::1", "localhost"].contains(url.host?.lowercased() ?? "")
        default: return false
        }
    }

    /// RFC 8707's canonical server URI: lower-case scheme and host, no query, fragment or trailing slash.
    static func canonical(_ url: URL) -> String { origin(url) + path(url) }

    /// A metadata `resource` covers the server's URL: same origin, and the URL's path under the resource's.
    static func resourceCovers(_ resource: String, _ url: URL) -> Bool {
        guard let r = URL(string: resource), r.host != nil else { return false }
        guard origin(r) == origin(url) else { return false }
        return (path(url) + "/").hasPrefix(path(r) + "/")
    }

    // MARK: Registration and tokens

    /// RFC 7591. False when the server refused the redirect (the caller tries a loopback one).
    private static func register(_ endpoint: URL, redirect: String, scope: String?, _ state: inout MCPOAuthState) async throws -> Bool {
        var body: [String: Any] = ["client_name": "BetterPalette", "redirect_uris": [redirect], "grant_types": ["authorization_code", "refresh_token"],
                                   "response_types": ["code"], "token_endpoint_auth_method": "none", "application_type": "native"]
        if let scope { body["scope"] = scope }
        var request = URLRequest(url: endpoint)
        request.httpMethod = "POST"
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        let (data, response) = try await http.data(for: request)
        let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        let error = json?["error"] as? String
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard (200..<300).contains(status) else {
            if status == 400, ["invalid_redirect_uri", "invalid_client_metadata"].contains(error ?? ""), redirect == deepLinkRedirect { return false }
            throw MCPError.failed("Registering with the authorization server failed: HTTP \(status)\(error.map { " " + $0 } ?? "")")
        }
        guard let id = json?["client_id"] as? String, !id.isEmpty else { throw MCPError.failed("The authorization server registered no client_id") }
        state.clientId = id
        state.clientSecret = (json?["client_secret"] as? String).flatMap { $0.isEmpty ? nil : $0 }
        let method = json?["token_endpoint_auth_method"] as? String
        state.authMethod = state.clientSecret == nil ? "none" : method == "client_secret_post" ? "client_secret_post" : "client_secret_basic"
        state.redirectUri = redirect
        return true
    }

    /// A form POST that authenticates the client the way it was registered.
    private static func clientRequest(_ url: URL, _ state: MCPOAuthState, _ form: [String: String]) -> URLRequest {
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        var fields = form
        if let secret = state.clientSecret, state.authMethod == "client_secret_basic" {
            let pair = formEscape(state.clientId) + ":" + formEscape(secret)
            request.setValue("Basic " + Data(pair.utf8).base64EncodedString(), forHTTPHeaderField: "Authorization")
        } else {
            fields["client_id"] = state.clientId
            if let secret = state.clientSecret { fields["client_secret"] = secret }
        }
        request.httpBody = Data(fields.sorted { $0.key < $1.key }.map { formEscape($0.key) + "=" + formEscape($0.value) }.joined(separator: "&").utf8)
        request.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        return request
    }

    private static func tokenRequest(_ state: MCPOAuthState, _ form: [String: String]) async throws -> [String: Any] {
        guard let url = URL(string: state.tokenEndpoint), secure(url) else { throw MCPError.failed("The token endpoint isn't https") }
        let data: Data, response: URLResponse
        do { (data, response) = try await http.data(for: clientRequest(url, state, form)) }
        catch { throw MCPError.failed("The token endpoint: " + error.localizedDescription) }
        let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        if (200..<300).contains(status), let access = json?["access_token"] as? String, !access.isEmpty {
            if let type = json?["token_type"] as? String, type.caseInsensitiveCompare("Bearer") != .orderedSame {
                throw MCPError.failed("The token endpoint gave a \(type) token, not a Bearer one")
            }
            return json!
        }
        // Only the error code and its description: never the body, which may echo what was sent.
        let error = json?["error"] as? String
        let description = (json?["error_description"] as? String).map { String($0.prefix(160)) }
        throw OAuthError(code: error, message: "The token endpoint answered HTTP \(status)\(error.map { ": " + $0 } ?? "")\(description.map { " (\($0))" } ?? "")")
    }

    private static func apply(_ state: inout MCPOAuthState, _ json: [String: Any]) {
        state.accessToken = json["access_token"] as? String
        if let refresh = json["refresh_token"] as? String, !refresh.isEmpty { state.refreshToken = refresh } // else the old one stays
        let seconds = (json["expires_in"] as? NSNumber)?.int64Value ?? (json["expires_in"] as? String).flatMap { Int64($0) } ?? 0
        state.expiresAt = seconds > 0 ? Int64(Date().timeIntervalSince1970) + seconds : 0
        if let scope = json["scope"] as? String { state.scope = scope }
    }

    // MARK: The redirect

    /// betterpalette://oauth/mcp?code=…&state=… (or ?error=…). True when it was one of ours (accepted or refused);
    /// other betterpalette://oauth links are left to the extensions' sign-in (ExtensionOAuth.swift).
    static func handle(_ url: URL) -> Bool {
        guard url.scheme?.lowercased() == "betterpalette", url.host?.lowercased() == "oauth" else { return false }
        let query = queryItems(url)
        var ours = url.path.lowercased().trimmingCharacters(in: CharacterSet(charactersIn: "/")) == "mcp"
        if !ours, let st = query["state"] { ours = lock.withLock { pending[st] != nil } }
        guard ours else { return false }
        let (ok, message) = deliver(query, loopback: false)
        if !ok, !Settings.isTestRun { DispatchQueue.main.async { HUD.show(message) } }
        return true
    }

    /// A redirect's parameters to the sign-in waiting for its state: (accepted, what to tell the user).
    private static func deliver(_ query: [String: String], loopback: Bool) -> (Bool, String) {
        let found = lock.withLock { () -> Result<Pending, MCPError> in
            guard let state = query["state"], let p = pending[state], p.loopback == loopback else {
                return .failure(.failed("No MCP sign-in is waiting for this redirect"))
            }
            let issOK = query["iss"].map { $0 == p.issuer } ?? !p.issRequired
            guard issOK else { return .failure(.failed("This redirect didn't come from the server's authorization server")) }
            pending[state] = nil
            return .success(p)
        }
        let p: Pending
        switch found {
        case .success(let waiting): p = waiting
        case .failure(let e): return (false, e.localizedDescription)
        }
        if let code = query["code"], !code.isEmpty {
            p.code.resolve(.success(code))
            return (true, "Signed in. You can close this tab and go back to BetterPalette.")
        }
        let reason = [query["error"], query["error_description"]].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: ": ")
        p.code.resolve(.failure(MCPError.failed(reason.isEmpty ? "The server sent no authorization code" : "The server refused the sign-in: " + reason)))
        return (true, "The sign-in was refused. You can close this tab.")
    }

    private static func queryItems(_ url: URL) -> [String: String] {
        var out: [String: String] = [:]
        for item in URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems ?? [] { out[item.name] = item.value ?? "" }
        return out
    }

    private static let unreserved = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
    private static func formEscape(_ s: String) -> String { s.addingPercentEncoding(withAllowedCharacters: unreserved) ?? s }

    private static func withQuery(_ url: URL, _ pairs: [(String, String)]) -> URL? {
        let extra = pairs.map { formEscape($0.0) + "=" + formEscape($0.1) }.joined(separator: "&")
        guard var c = URLComponents(url: url, resolvingAgainstBaseURL: false) else { return nil }
        c.percentEncodedQuery = (c.percentEncodedQuery.map { $0.isEmpty ? "" : $0 + "&" } ?? "") + extra
        return c.url
    }

    private static func random(_ count: Int) -> Data {
        var bytes = [UInt8](repeating: 0, count: count)
        _ = SecRandomCopyBytes(kSecRandomDefault, count, &bytes)
        return Data(bytes)
    }

    private static func base64URL(_ data: Data) -> String {
        data.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
    }

    /// The loopback redirect (RFC 8252 §7.3): a listener on 127.0.0.1 only, taking GET /callback?… while the sign-in
    /// waits, answering a short page, and closed with it.
    private final class Loopback: @unchecked Sendable {
        let redirectURI: String
        private let source: DispatchSourceRead

        init(port: Int) throws {
            let fd = socket(AF_INET, SOCK_STREAM, 0)
            guard fd >= 0 else { throw MCPError.failed("Couldn't listen on 127.0.0.1 for the sign-in") }
            var yes: Int32 = 1
            setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))
            func bind(_ port: UInt16) -> Bool {
                var addr = sockaddr_in()
                addr.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
                addr.sin_family = sa_family_t(AF_INET)
                addr.sin_port = port.bigEndian
                addr.sin_addr.s_addr = inet_addr("127.0.0.1")
                return withUnsafePointer(to: &addr) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { Darwin.bind(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) == 0 } }
            }
            // The port it was registered with, when it is free (servers should accept any port on 127.0.0.1).
            guard (port > 0 && port < 65536 && bind(UInt16(port))) || bind(0), listen(fd, 8) == 0 else {
                Darwin.close(fd)
                throw MCPError.failed("Couldn't listen on 127.0.0.1 for the sign-in")
            }
            var addr = sockaddr_in()
            var len = socklen_t(MemoryLayout<sockaddr_in>.size)
            _ = withUnsafeMutablePointer(to: &addr) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { getsockname(fd, $0, &len) } }
            redirectURI = "http://127.0.0.1:\(UInt16(bigEndian: addr.sin_port))/callback"
            source = DispatchSource.makeReadSource(fileDescriptor: fd, queue: .global(qos: .userInitiated))
            source.setEventHandler {
                let client = accept(fd, nil, nil)
                if client >= 0 { DispatchQueue.global(qos: .userInitiated).async { Loopback.answer(client) } }
            }
            source.setCancelHandler { Darwin.close(fd) }
            source.resume()
        }

        func close() { source.cancel() }

        private static func answer(_ client: Int32) {
            defer { Darwin.close(client) }
            var yes: Int32 = 1
            setsockopt(client, SOL_SOCKET, SO_NOSIGPIPE, &yes, socklen_t(MemoryLayout<Int32>.size))
            var timeout = timeval(tv_sec: 10, tv_usec: 0)
            setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, &timeout, socklen_t(MemoryLayout<timeval>.size))
            var head = Data()
            var buffer = [UInt8](repeating: 0, count: 2048)
            while head.count < 8192, !head.contains(0x0a) {
                let n = read(client, &buffer, buffer.count)
                if n <= 0 { break }
                head.append(contentsOf: buffer[0..<n])
            }
            let first = String(decoding: head, as: UTF8.self).components(separatedBy: "\n")[0].trimmingCharacters(in: .whitespacesAndNewlines)
            let parts = first.split(separator: " ")
            var (status, text) = (404, "Not found")
            if parts.count >= 2, parts[0] == "GET", parts[1].hasPrefix("/"), let u = URL(string: "http://127.0.0.1" + parts[1]), u.path == "/callback" {
                let (ok, message) = deliver(queryItems(u), loopback: true)
                (status, text) = (ok ? 200 : 400, message)
            }
            let escaped = text.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;")
            let body = Data("<!doctype html><meta charset=utf-8><title>BetterPalette</title><p style=\"font:16px system-ui,sans-serif;margin:48px\">\(escaped)</p>".utf8)
            let reason = status == 200 ? "OK" : status == 400 ? "Bad Request" : "Not Found"
            let header = "HTTP/1.1 \(status) \(reason)\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: \(body.count)\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n"
            let out = Data(header.utf8) + body
            _ = out.withUnsafeBytes { write(client, $0.baseAddress, out.count) }
        }
    }
}
