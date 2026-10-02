// Corporate network for extensions: Node has its own CA store and ignores macOS's proxy settings, so
// behind a company proxy or a TLS-inspecting gateway every extension request fails. We hand Node what
// the system knows:
//   - the system HTTP(S) proxy (System Settings → Network → Proxies, or a PAC file) as HTTPS_PROXY,
//     HTTP_PROXY and NO_PROXY, with NODE_USE_ENV_PROXY=1 so Node's fetch (undici) and http/https
//     agents use them (Node ≥ 22.21; the pinned v22.23.1 has it, checked with a fake proxy);
//   - root certificates trusted in the admin and user trust settings (what IT and MDM profiles add;
//     never Apple's built-in anchors, which Node already has) as a PEM file, via NODE_EXTRA_CA_CERTS.
//
// Cheap at launch: the PEM is rebuilt off the main thread, written only when it changes, and the
// result is cached; an extension launch takes the cached values and refreshes them in the background
// when they're over five minutes old. Proxy credentials and SOCKS proxies aren't passed (Node has
// no SOCKS support); "Exclude simple hostnames" has no NO_PROXY equivalent.
//
// Tests inject a fake system: BP_TEST_PROXY_JSON (a dictionary with CFNetwork's keys) and
// BP_TEST_CA_PEM (certificates standing in for the keychain's), honoured only in headless test runs,
// which never read the real keychain.

import Foundation
import Security

enum CorporateNetwork {
    /// The PEM handed to Node. Public data, but it lives with the app's other files.
    static var caFile: URL { Settings.directory.appendingPathComponent("extra-ca-certs.pem") }

    private static let lock = NSLock()
    private static var cached: [String: String]?
    private static var cachedAt = Date.distantPast
    private static var refreshing = false
    private static let queue = DispatchQueue(label: "bp.corporate-network", qos: .utility)

    /// Variables for an extension's Node process. Never blocks on the keychain or a PAC file: the first
    /// call (before the launch-time refresh finished) uses the static proxy settings and last run's PEM.
    static func environment() -> [String: String] {
        lock.lock()
        let hit = cached, age = Date().timeIntervalSince(cachedAt)
        lock.unlock()
        if age > 300 { refresh() }
        if let hit { return hit }
        var env = proxyEnvironment(systemProxySettings(), resolvePAC: false)
        if FileManager.default.fileExists(atPath: caFile.path) { env["NODE_EXTRA_CA_CERTS"] = caFile.path }
        return env
    }

    /// Recomputes everything off the main thread (at app launch, and when the cache is stale).
    static func refresh(done: (() -> Void)? = nil) {
        lock.lock()
        if refreshing { lock.unlock(); if let done { queue.async(execute: done) }; return } // serial: runs after the one in flight
        refreshing = true
        lock.unlock()
        queue.async {
            let env = compute()
            lock.lock()
            if env != cached, !env.isEmpty { ExtensionHost.log("corporate network: \(describe(env))") }
            cached = env
            cachedAt = Date()
            refreshing = false
            lock.unlock()
            done?()
        }
    }

    /// Synchronous (tests, and the background refresh).
    static func compute() -> [String: String] {
        var env = proxyEnvironment(systemProxySettings(), resolvePAC: true)
        if writePEM(trustedCertificates()) { env["NODE_EXTRA_CA_CERTS"] = caFile.path }
        return env
    }

    static func describe(_ env: [String: String]) -> String {
        ["HTTPS_PROXY", "HTTP_PROXY", "NO_PROXY", "NODE_EXTRA_CA_CERTS"].compactMap { k in env[k].map { "\(k)=\($0)" } }.joined(separator: " ")
    }

    // MARK: Proxy

    static func systemProxySettings() -> [String: Any] {
        if Settings.isTestRun, let path = ProcessInfo.processInfo.environment["BP_TEST_PROXY_JSON"] {
            return (FileManager.default.contents(atPath: path).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] }) ?? [:]
        }
        return (CFNetworkCopySystemProxySettings()?.takeRetainedValue() as? [String: Any]) ?? [:]
    }

    /// CFNetwork's proxy dictionary → Node's variables. Static proxies win; otherwise a PAC file is asked
    /// which proxy it picks for a public HTTPS URL, and that one is used for everything not excluded.
    static func proxyEnvironment(_ s: [String: Any], resolvePAC: Bool) -> [String: String] {
        func on(_ key: CFString) -> Bool { (s[key as String] as? NSNumber)?.boolValue ?? false }
        func proxy(_ enable: CFString, _ host: CFString, _ port: CFString) -> String? {
            guard on(enable), let h = s[host as String] as? String, !h.isEmpty else { return nil }
            let p = (s[port as String] as? NSNumber)?.intValue ?? 0
            return "http://\(h.contains(":") && !h.hasPrefix("[") ? "[\(h)]" : h)\(p > 0 ? ":\(p)" : "")"
        }
        var https = proxy(kCFNetworkProxiesHTTPSEnable, kCFNetworkProxiesHTTPSProxy, kCFNetworkProxiesHTTPSPort)
        var http = proxy(kCFNetworkProxiesHTTPEnable, kCFNetworkProxiesHTTPProxy, kCFNetworkProxiesHTTPPort)
        if https == nil, http == nil, resolvePAC, on(kCFNetworkProxiesProxyAutoConfigEnable) {
            https = pacProxy(s)
            http = https
        }
        guard https != nil || http != nil else { return [:] }
        var env: [String: String] = ["NODE_USE_ENV_PROXY": "1", "NODE_OPTIONS": "--disable-warning=UNDICI-EHPA"]
        // Both spellings: undici reads either, curl and other tools an extension runs read the lowercase ones.
        for (k, v) in [("HTTPS_PROXY", https ?? http), ("HTTP_PROXY", http ?? https)] { if let v { env[k] = v; env[k.lowercased()] = v } }
        // Exceptions: "*.corp.example.com" and plain hosts work as they are; CIDR ranges ("169.254/16") don't exist in NO_PROXY.
        let exceptions = (s[kCFNetworkProxiesExceptionsList as String] as? [String] ?? []).filter { !$0.contains("/") && !$0.isEmpty }
        var seen = Set<String>()
        let noProxy = (["localhost", "127.0.0.1", "::1"] + exceptions).filter { seen.insert($0.lowercased()).inserted }.joined(separator: ",")
        env["NO_PROXY"] = noProxy
        env["no_proxy"] = noProxy
        return env
    }

    /// The proxy a PAC file (URL or inline script) chooses for a public HTTPS URL, or nil for DIRECT.
    private static func pacProxy(_ s: [String: Any]) -> String? {
        let probe = URL(string: "https://www.raycast.com/")! as CFURL
        var list: [[String: Any]] = []
        if let script = s[kCFNetworkProxiesProxyAutoConfigJavaScript as String] as? String {
            var error: Unmanaged<CFError>?
            list = (CFNetworkCopyProxiesForAutoConfigurationScript(script as CFString, probe, &error)?.takeRetainedValue() as? [[String: Any]]) ?? []
        } else if let raw = s[kCFNetworkProxiesProxyAutoConfigURLString as String] as? String, let pac = URL(string: raw) {
            list = runPAC(pac as CFURL, probe)
        }
        for entry in list {
            let type = entry[kCFProxyTypeKey as String] as? String
            guard type == (kCFProxyTypeHTTP as String) || type == (kCFProxyTypeHTTPS as String),
                  let host = entry[kCFProxyHostNameKey as String] as? String else { continue }
            let port = (entry[kCFProxyPortNumberKey as String] as? NSNumber)?.intValue ?? 0
            return "http://\(host)\(port > 0 ? ":\(port)" : "")"
        }
        return nil
    }

    /// CFNetworkExecuteProxyAutoConfigurationURL runs on a run loop: spin this (background) thread's for up to 5 s.
    private static func runPAC(_ pac: CFURL, _ target: CFURL) -> [[String: Any]] {
        final class Box { var result: [[String: Any]] = []; var done = false }
        let box = Box()
        var context = CFStreamClientContext(version: 0, info: Unmanaged.passUnretained(box).toOpaque(), retain: nil, release: nil, copyDescription: nil)
        let source = CFNetworkExecuteProxyAutoConfigurationURL(pac, target, { info, proxies, _ in
            let box = Unmanaged<Box>.fromOpaque(info).takeUnretainedValue()
            box.result = (proxies as? [[String: Any]]) ?? []
            box.done = true
            CFRunLoopStop(CFRunLoopGetCurrent())
        }, &context)
        let mode = CFRunLoopMode("bp.pac" as CFString)
        CFRunLoopAddSource(CFRunLoopGetCurrent(), source, mode)
        let deadline = Date().addingTimeInterval(5)
        while !box.done, Date() < deadline { CFRunLoopRunInMode(mode, 0.5, true) }
        CFRunLoopRemoveSource(CFRunLoopGetCurrent(), source, mode)
        return box.result
    }

    // MARK: Certificates

    /// DER certificates trusted as roots in the admin and user trust settings. Apple's built-in anchors
    /// live in the system domain, which isn't read. Certificates whose trust settings deny are skipped.
    static func trustedCertificates() -> [Data] {
        if Settings.isTestRun {
            guard let path = ProcessInfo.processInfo.environment["BP_TEST_CA_PEM"], let pem = try? String(contentsOfFile: path, encoding: .utf8) else { return [] }
            return derBlocks(pem).filter { SecCertificateCreateWithData(nil, $0 as CFData) != nil }
        }
        var out: [Data] = []
        var seen = Set<Data>()
        for domain in [SecTrustSettingsDomain.admin, .user] {
            var certs: CFArray?
            guard SecTrustSettingsCopyCertificates(domain, &certs) == errSecSuccess, let list = certs as? [SecCertificate] else { continue }
            for cert in list where trustedAsRoot(cert, domain) {
                let der = SecCertificateCopyData(cert) as Data
                if seen.insert(der).inserted { out.append(der) }
            }
        }
        return out
    }

    private static func trustedAsRoot(_ cert: SecCertificate, _ domain: SecTrustSettingsDomain) -> Bool {
        var settings: CFArray?
        guard SecTrustSettingsCopyTrustSettings(cert, domain, &settings) == errSecSuccess else { return false }
        let list = settings as? [[String: Any]] ?? []
        if list.isEmpty { return true } // an empty array means "always trust as root"
        // Only trust that covers TLS: no policy, SSL or X.509 Basic. A certificate trusted just for code
        // signing (a local signing identity) or mail stays out of Node's store.
        let tls = [kSecPolicyAppleSSL as String, kSecPolicyAppleX509Basic as String]
        return list.contains { entry in
            let result = (entry[kSecTrustSettingsResult as String] as? NSNumber)?.uint32Value ?? SecTrustSettingsResult.trustRoot.rawValue
            guard result == SecTrustSettingsResult.trustRoot.rawValue || result == SecTrustSettingsResult.trustAsRoot.rawValue else { return false }
            guard let raw = entry[kSecTrustSettingsPolicy as String] else { return true }
            let oid = (SecPolicyCopyProperties(raw as! SecPolicy) as? [String: Any])?[kSecPolicyOid as String] as? String
            return oid.map(tls.contains) ?? false
        }
    }

    static func derBlocks(_ pem: String) -> [Data] {
        pem.components(separatedBy: "-----BEGIN CERTIFICATE-----").dropFirst().compactMap { chunk in
            guard let body = chunk.components(separatedBy: "-----END CERTIFICATE-----").first else { return nil }
            return Data(base64Encoded: body.components(separatedBy: .whitespacesAndNewlines).joined())
        }
    }

    static func pem(_ certs: [Data]) -> String {
        certs.map { der in
            let b64 = der.base64EncodedString(options: [.lineLength64Characters, .endLineWithLineFeed])
            return "-----BEGIN CERTIFICATE-----\n\(b64)\n-----END CERTIFICATE-----\n"
        }.joined()
    }

    /// Writes the PEM only when it changed (0644: certificates are public). False when there's nothing to pass.
    @discardableResult
    static func writePEM(_ certs: [Data]) -> Bool {
        let fm = FileManager.default
        guard !certs.isEmpty else { try? fm.removeItem(at: caFile); return false }
        let data = Data(pem(certs).utf8)
        if fm.contents(atPath: caFile.path) != data {
            try? fm.createDirectory(at: caFile.deletingLastPathComponent(), withIntermediateDirectories: true)
            guard (try? data.write(to: caFile, options: .atomic)) != nil else { return false }
            try? fm.setAttributes([.posixPermissions: 0o644], ofItemAtPath: caFile.path)
        }
        return true
    }
}
