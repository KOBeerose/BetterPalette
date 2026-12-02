// Daily ECB reference rates (base EUR), cached on disk so conversions work offline.
// Fetched at launch and again when the cache is over 6 hours old; nothing is sent but the GET.
// (Not the only automatic request: see docs/manual/reference/privacy.md.)

import Foundation

final class CurrencyRates: NSObject, XMLParserDelegate {
    static let url = URL(string: "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml")!
    private let cache = Settings.directory.appendingPathComponent("ecb-rates.xml")
    private var onUpdate: (String, [String: Double]) -> Void = { _, _ in }
    private var timer: Timer?

    // Parser scratch state.
    private var parsedDate = ""
    private var parsedRates: [String: Double] = [:]

    func start(onUpdate: @escaping (_ date: String, _ rates: [String: Double]) -> Void) {
        self.onUpdate = onUpdate
        if let data = try? Data(contentsOf: cache), let (date, rates) = parse(data) { onUpdate(date, rates) }
        refreshIfStale()
        // ECB publishes around 16:00 CET on working days; checking every 6 hours is plenty.
        timer = Timer.scheduledTimer(withTimeInterval: 6 * 3600, repeats: true) { [weak self] _ in self?.refreshIfStale() }
    }

    private func refreshIfStale() {
        let modified = (try? cache.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
        guard Date().timeIntervalSince(modified) > 6 * 3600 else { return }
        var request = URLRequest(url: Self.url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
        request.setValue("BetterPalette", forHTTPHeaderField: "User-Agent")
        URLSession.shared.dataTask(with: request) { [weak self] data, response, _ in
            guard let self, let data, (response as? HTTPURLResponse)?.statusCode == 200, let (date, rates) = self.parse(data) else { return }
            try? data.write(to: self.cache, options: .atomic)
            DispatchQueue.main.async { self.onUpdate(date, rates) }
        }.resume()
    }

    private func parse(_ data: Data) -> (String, [String: Double])? {
        parsedDate = ""
        parsedRates = [:]
        let parser = XMLParser(data: data)
        parser.delegate = self
        guard parser.parse(), !parsedRates.isEmpty else { return nil }
        return (parsedDate, parsedRates)
    }

    func parser(_ parser: XMLParser, didStartElement name: String, namespaceURI: String?, qualifiedName: String?, attributes: [String: String]) {
        guard name == "Cube" else { return }
        if let time = attributes["time"] { parsedDate = time }
        if let code = attributes["currency"], let rate = attributes["rate"].flatMap(Double.init) { parsedRates[code] = rate }
    }
}
