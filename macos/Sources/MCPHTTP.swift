// Remote MCP servers (ROADMAP 5.7; ported from the Windows build's McpHttp.cs): the transport under MCPClient
// when a server has a URL.
//
// Streamable HTTP (MCP 2025-03-26 and later): every JSON-RPC message is a POST to the server's one URL, with
// "Accept: application/json, text/event-stream". The reply is a JSON body, or a short SSE stream whose "message"
// events carry it (after any notifications). The server may hand out a session in "Mcp-Session-Id" on
// initialize; it goes back on every later request, with "MCP-Protocol-Version" once the version is agreed.
//
// Fallback, the older HTTP+SSE transport (2024-11-05): when the initialize POST is refused with 400, 404 or 405,
// a GET on the same URL opens an SSE stream; its first event, "endpoint", names where to POST, and replies come
// back on the stream.
//
// Your headers (Authorization, an API key: secrets.json, never settings.json) go on every request to that
// server and nowhere else: redirects aren't followed, and an "endpoint" on another origin is refused. OAuth
// (MCPOAuth.swift): once signed in, the access token goes as "Authorization: Bearer …" (instead of an
// Authorization header of yours), is renewed before it expires, and once more when the server answers 401;
// a 401's challenge is kept for Sign in. No cookies, no cache.

import Foundation

/// A URLSession that never follows a redirect (the 3xx comes back as the response), with no cookies or cache.
final class NoRedirects: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }

    static func session(timeout: TimeInterval) -> URLSession {
        let c = URLSessionConfiguration.ephemeral
        c.httpCookieStorage = nil
        c.httpShouldSetCookies = false
        c.urlCache = nil
        c.requestCachePolicy = .reloadIgnoringLocalCacheData
        c.timeoutIntervalForRequest = timeout
        c.timeoutIntervalForResource = 7 * 86_400 // an SSE stream stays open; each request has its own idle limit
        return URLSession(configuration: c, delegate: NoRedirects(), delegateQueue: nil)
    }
}

/// A value that arrives once, from any thread, with a time limit for whoever waits for it.
final class OneShot<T>: @unchecked Sendable {
    private let lock = NSLock()
    private var result: Result<T, Error>?
    private var waiter: CheckedContinuation<T, Error>?

    var isDone: Bool { lock.withLock { result != nil } }

    func resolve(_ r: Result<T, Error>) {
        lock.lock()
        guard result == nil else { lock.unlock(); return }
        result = r
        let w = waiter
        waiter = nil
        lock.unlock()
        w?.resume(with: r)
    }

    func wait(timeout: TimeInterval, _ timeoutError: @escaping @autoclosure () -> Error) async throws -> T {
        DispatchQueue.global().asyncAfter(deadline: .now() + timeout) { [weak self] in self?.resolve(.failure(timeoutError())) }
        return try await withCheckedThrowingContinuation { c in
            lock.lock()
            if let result { lock.unlock(); c.resume(with: result) } else { waiter = c; lock.unlock() }
        }
    }
}

/// Server-sent events: "event:" and "data:" lines up to a blank line.
struct SSEParser {
    private var kind = "message"
    private var data = ""
    private var any = false
    private var line: [UInt8] = []

    /// One byte of the stream; an event when a blank line ends one.
    mutating func feed(_ byte: UInt8) -> (kind: String, data: String)? {
        guard byte == 0x0a else { line.append(byte); return nil }
        if line.last == 0x0d { line.removeLast() }
        let text = String(decoding: line, as: UTF8.self)
        line.removeAll(keepingCapacity: true)
        return feed(line: text)
    }

    /// One line, without its line break.
    mutating func feed(line text: String) -> (kind: String, data: String)? {
        if text.isEmpty {
            defer { kind = "message"; data = ""; any = false }
            return any ? (kind, data) : nil
        }
        if text.hasPrefix(":") { return nil } // a comment (keep-alive)
        let colon = text.firstIndex(of: ":")
        let field = colon.map { String(text[..<$0]) } ?? text
        var value = colon.map { String(text[text.index(after: $0)...]) } ?? ""
        if value.hasPrefix(" ") { value.removeFirst() }
        if field == "event" { kind = value }
        else if field == "data" {
            if any { data += "\n" }
            data += value
            any = true
        }
        return nil
    }

    /// A stream that ends without the last blank line.
    mutating func finish() -> (kind: String, data: String)? {
        if !line.isEmpty, let e = feed(line: String(decoding: line, as: UTF8.self)) { line = []; return e }
        line = []
        return any ? (kind, data) : nil
    }

    /// Every event in `text` (the self-test), stopping when `onEvent` returns false.
    static func events(in text: String, _ onEvent: (String, String) -> Bool) {
        var p = SSEParser()
        for b in Array(text.utf8) { if let e = p.feed(b), !onEvent(e.kind, e.data) { return } }
        if let e = p.finish() { _ = onEvent(e.kind, e.data) }
    }
}

final class MCPHTTP: @unchecked Sendable { // the mutable state is guarded by `lock`
    private static let client = NoRedirects.session(timeout: 120)

    let name: String
    let url: URL
    private let headers: [String: String]
    private let oauth: MCPServerConfig?
    private let received: (Data) -> Void
    private let closed: (String) -> Void
    private let lock = NSLock()
    private var legacyEndpoint: URL?
    private var session: String?
    private var bearer: String? // the OAuth access token last sent (for the closing DELETE)
    private var open = true
    private var version: String?
    private var stream: URLSessionDataTask?

    init(name: String, url: URL, headers: [String: String], oauth: MCPServerConfig?, received: @escaping (Data) -> Void, closed: @escaping (String) -> Void) {
        self.name = name; self.url = url; self.headers = headers; self.oauth = oauth; self.received = received; self.closed = closed
    }

    var isOpen: Bool { lock.withLock { open } }
    /// The version agreed in initialize; sent as MCP-Protocol-Version afterwards.
    var protocolVersion: String? {
        get { lock.withLock { version } }
        set { lock.withLock { version = newValue } }
    }
    /// "streamable HTTP", or "HTTP+SSE" after the fallback.
    var kind: String { lock.withLock { legacyEndpoint } != nil ? "HTTP+SSE" : "streamable HTTP" }

    /// Sends one JSON-RPC message. Replies (now, or later on the SSE stream) arrive through `received`.
    func send(_ message: [String: Any]) async throws {
        let initialize = message["method"] as? String == "initialize"
        let body = try JSONSerialization.data(withJSONObject: message)
        if lock.withLock({ legacyEndpoint }) == nil {
            let (bytes, response) = try await authorized { self.post(self.url, body) }
            if initialize && [400, 404, 405].contains(response.statusCode) {
                bytes.task.cancel()
                try await openLegacy(postStatus: response.statusCode)
            } else {
                try await consume(bytes, response, id: message["id"] as? Int)
                return
            }
        }
        guard let endpoint = lock.withLock({ legacyEndpoint }) else { return }
        let (bytes, posted) = try await authorized { self.post(endpoint, body) }
        bytes.task.cancel()
        guard (200..<300).contains(posted.statusCode) else { throw MCPError.failed("\(name): HTTP \(posted.statusCode)\(hint(posted))") }
    }

    private func post(_ to: URL, _ body: Data) -> URLRequest {
        var r = URLRequest(url: to, timeoutInterval: 120)
        r.httpMethod = "POST"
        r.httpBody = body
        r.setValue("application/json", forHTTPHeaderField: "Content-Type")
        r.setValue("application/json, text/event-stream", forHTTPHeaderField: "Accept")
        return r
    }

    /// Sends with your headers and, when signed in, the OAuth token; a 401 renews the token once and tries again.
    private func authorized(_ make: () -> URLRequest) async throws -> (URLSession.AsyncBytes, HTTPURLResponse) {
        let used = oauth != nil ? await MCPOAuth.bearer(oauth!, refresh: false) : nil
        lock.withLock { bearer = used }
        let first = try await send(make(), token: used)
        guard first.1.statusCode == 401, let oauth, let used else { return first }
        let fresh = await MCPOAuth.bearer(oauth, refresh: true, used: used)
        lock.withLock { bearer = fresh }
        guard let fresh, fresh != used else { return first }
        first.0.task.cancel()
        return try await send(make(), token: fresh)
    }

    private func send(_ request: URLRequest, token: String?) async throws -> (URLSession.AsyncBytes, HTTPURLResponse) {
        var r = request
        addHeaders(&r, token)
        let (bytes, response) = try await Self.client.bytes(for: r)
        guard let http = response as? HTTPURLResponse else { throw MCPError.failed("\(name): not an HTTP answer") }
        return (bytes, http)
    }

    private func addHeaders(_ request: inout URLRequest, _ token: String?) {
        for (key, value) in headers where !(token != nil && key.caseInsensitiveCompare("Authorization") == .orderedSame) {
            request.setValue(value, forHTTPHeaderField: key) // signed in: the OAuth token instead of yours
        }
        if let token { request.setValue("Bearer " + token, forHTTPHeaderField: "Authorization") }
        let (session, version) = lock.withLock { (self.session, self.version) }
        if let session { request.setValue(session, forHTTPHeaderField: "Mcp-Session-Id") }
        if let version { request.setValue(version, forHTTPHeaderField: "MCP-Protocol-Version") }
    }

    /// What a 401 or 403 means: check the headers, or sign in (its OAuth challenge is kept for Sign in).
    private func hint(_ response: HTTPURLResponse) -> String {
        guard [401, 403].contains(response.statusCode) else { return "" }
        return oauth.map { MCPOAuth.challenged($0, response) } ?? " (check the server's headers)"
    }

    /// A streamable-HTTP reply: nothing (202), one JSON body, or an SSE stream read until the reply to `id` is in.
    private func consume(_ bytes: URLSession.AsyncBytes, _ response: HTTPURLResponse, id: Int?) async throws {
        let status = response.statusCode
        guard (200..<300).contains(status) else {
            if status == 404 { lock.withLock { if session != nil { open = false } } } // the session ended: the next question connects again
            let text = String(decoding: try await Self.read(bytes, limit: 2048), as: UTF8.self)
                .replacingOccurrences(of: "\r", with: " ").replacingOccurrences(of: "\n", with: " ").trimmingCharacters(in: .whitespaces)
            throw MCPError.failed("\(name): HTTP \(status)\(hint(response))\(text.isEmpty ? "" : ": " + String(text.prefix(200)))")
        }
        if let sid = response.value(forHTTPHeaderField: "Mcp-Session-Id"), !sid.isEmpty { lock.withLock { session = sid } }
        if status == 202 || status == 204 { bytes.task.cancel(); return }
        if response.mimeType == "text/event-stream" {
            // The server may keep the stream open: the reply is all this request waits for.
            var parser = SSEParser()
            for try await byte in bytes {
                guard let e = parser.feed(byte) else { continue }
                received(Data(e.data.utf8))
                if Self.isReply(e.data, to: id) { bytes.task.cancel(); return }
            }
            if let e = parser.finish() { received(Data(e.data.utf8)) }
            return
        }
        let data = try await Self.read(bytes, limit: 16 << 20)
        if !String(decoding: data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { received(data) }
    }

    private static func read(_ bytes: URLSession.AsyncBytes, limit: Int) async throws -> Data {
        var data = Data()
        for try await byte in bytes {
            data.append(byte)
            if data.count >= limit { bytes.task.cancel(); break }
        }
        return data
    }

    private static func isReply(_ text: String, to id: Int?) -> Bool {
        guard let id, let o = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] else { return false }
        return o["method"] == nil && (o["id"] as? Int) == id
    }

    /// The 2024-11-05 transport: GET the stream, wait for its "endpoint" event, keep reading replies from it.
    private func openLegacy(postStatus: Int) async throws {
        var get = URLRequest(url: url, timeoutInterval: 86_400)
        get.httpMethod = "GET"
        get.setValue("text/event-stream", forHTTPHeaderField: "Accept")
        let request = get
        let (bytes, response) = try await authorized { request }
        guard (200..<300).contains(response.statusCode), response.mimeType == "text/event-stream" else {
            bytes.task.cancel()
            throw MCPError.failed("\(name): no MCP endpoint at \(url.absoluteString) (POST: HTTP \(postStatus), GET: HTTP \(response.statusCode)\(hint(response)))")
        }
        lock.withLock { stream = bytes.task }
        let endpoint = OneShot<URL>()
        Task.detached { [weak self] in await self?.readLegacy(bytes, endpoint) }
        let to = try await endpoint.wait(timeout: 15, MCPError.failed("\(self.name): the event stream named no endpoint"))
        lock.withLock { legacyEndpoint = to }
    }

    /// The HTTP+SSE stream: its "endpoint" event, then every reply, until it closes.
    private func readLegacy(_ bytes: URLSession.AsyncBytes, _ endpoint: OneShot<URL>) async {
        var parser = SSEParser()
        do {
            for try await byte in bytes {
                if let e = parser.feed(byte) { legacyEvent(e.kind, e.data, endpoint) }
            }
            if let e = parser.finish() { legacyEvent(e.kind, e.data, endpoint) }
        } catch {}
        lock.withLock { open = false }
        endpoint.resolve(.failure(MCPError.failed("\(name): the event stream closed")))
        closed("\(name) disconnected")
    }

    private func legacyEvent(_ kind: String, _ data: String, _ endpoint: OneShot<URL>) {
        guard kind == "endpoint" else { received(Data(data.utf8)); return }
        // Same origin only: your headers never go to a host the stream merely names.
        if let to = URL(string: data.trimmingCharacters(in: .whitespaces), relativeTo: url)?.absoluteURL,
           to.scheme == url.scheme, to.host == url.host, to.port == url.port {
            endpoint.resolve(.success(to))
        } else {
            endpoint.resolve(.failure(MCPError.failed("\(name): the server named an endpoint on another origin")))
        }
    }

    /// Ends the connection. Streamable HTTP: tells the server the session is over (best effort; nothing waits).
    func close() {
        let (wasOpen, session, legacy, token, stream) = lock.withLock { () -> (Bool, String?, URL?, String?, URLSessionDataTask?) in
            defer { open = false; self.stream = nil }
            return (open, self.session, legacyEndpoint, bearer, self.stream)
        }
        stream?.cancel()
        guard wasOpen, session != nil, legacy == nil else { return }
        var r = URLRequest(url: url, timeoutInterval: 5)
        r.httpMethod = "DELETE"
        addHeaders(&r, token)
        Self.client.dataTask(with: r).resume()
    }
}
