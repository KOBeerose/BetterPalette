// Site icons for URL, bang, quicklink and web-search rows.
// Privacy: fetched only from the site's own origin (never a third-party favicon service), and never
// for hosts matching the private-domain list. Same rules as the Wox fork's private-domains.txt:
//   "acme"      matches any host with a "acme" label (acme.example.net, x.acme.example.org, …)
//   "corp.com"  matches that domain and its subdomains
//   "!acme.example.com" exception: acme.example.com and www.acme.example.com may be fetched

import AppKit

enum Favicons {
    private static var memory: [String: NSImage] = [:]
    private static var inFlight: Set<String> = []
    private static let dir: URL = {
        let d = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appendingPathComponent("BetterPalette/favicons")
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }()
    private static let session: URLSession = {
        let c = URLSessionConfiguration.ephemeral // no cookies sent, none kept
        c.timeoutIntervalForRequest = 4
        c.httpAdditionalHeaders = ["User-Agent": "BetterPalette"]
        return URLSession(configuration: c)
    }()

    static func isPrivate(_ host: String, rules: [String] = Settings.shared.data.privateDomains) -> Bool {
        let h = host.lowercased()
        let labels = h.split(separator: ".").map(String.init)
        var blocked = false
        for raw in rules {
            let rule = raw.trimmingCharacters(in: .whitespaces).lowercased()
            if rule.isEmpty || rule.hasPrefix("!") { continue }
            if rule.contains(".") ? (h == rule || h.hasSuffix("." + rule)) : labels.contains(rule) { blocked = true }
        }
        guard blocked else { return false }
        for raw in rules where raw.hasPrefix("!") {
            let exception = raw.dropFirst().trimmingCharacters(in: .whitespaces).lowercased()
            if h == exception || h == "www." + exception { return false }
        }
        return true
    }

    /// Returns the icon if known; otherwise starts a fetch and calls `loaded` on the main queue when done.
    static func icon(for urlString: String, loaded: @escaping () -> Void) -> NSImage? {
        guard let url = URL(string: urlString), let host = url.host?.lowercased(), url.scheme?.hasPrefix("http") == true else { return nil }
        if let hit = memory[host] { return hit }
        if isPrivate(host) { return nil }
        let file = dir.appendingPathComponent(host + ".png")
        let miss = dir.appendingPathComponent(host + ".none")
        if let data = try? Data(contentsOf: file), let image = NSImage(data: data) {
            memory[host] = image
            return image
        }
        // Remember misses for a day so unreachable sites aren't retried on every keystroke.
        if let date = (try? miss.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate,
           Date().timeIntervalSince(date) < 86400 { return nil }
        guard !inFlight.contains(host) else { return nil }
        inFlight.insert(host)
        fetch(host: host, paths: ["/favicon.ico", "/apple-touch-icon.png"]) { image in
            inFlight.remove(host)
            if let image {
                let small = Icons.thumbnail(image, points: 32)
                memory[host] = small
                if let tiff = small.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                    try? png.write(to: file)
                }
                loaded()
            } else {
                FileManager.default.createFile(atPath: miss.path, contents: nil)
            }
        }
        return nil
    }

    private static func fetch(host: String, paths: [String], done: @escaping (NSImage?) -> Void) {
        guard let path = paths.first, let url = URL(string: "https://\(host)\(path)") else { DispatchQueue.main.async { done(nil) }; return }
        session.dataTask(with: url) { data, response, _ in
            // Only accept an answer from the same site (redirects to another host are ignored).
            let sameHost = response?.url?.host?.lowercased().hasSuffix(host.replacingOccurrences(of: "www.", with: "")) ?? false
            if let data, sameHost, (response as? HTTPURLResponse)?.statusCode == 200, let image = NSImage(data: data), image.isValid, image.size.width >= 8 {
                DispatchQueue.main.async { done(image) }
            } else {
                fetch(host: host, paths: Array(paths.dropFirst()), done: done)
            }
        }.resume()
    }
}
