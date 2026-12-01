//! Exchange rates pushed in by the shell (the ECB daily reference feed) and the
//! names and symbols that map onto ISO codes. Nothing here touches the network.

use std::collections::HashMap;

/// Leading or trailing symbols, lowercase, longest first so "hk$" wins over "$".
/// Kept simple: "$" is always USD, "¥" always JPY, "kr" (three krone) left out.
pub const SYMBOLS: &[(&str, &str)] = &[
    ("ca$", "CAD"),
    ("us$", "USD"),
    ("au$", "AUD"),
    ("hk$", "HKD"),
    ("nz$", "NZD"),
    ("sg$", "SGD"),
    ("rs.", "INR"),
    ("c$", "CAD"),
    ("a$", "AUD"),
    ("r$", "BRL"),
    ("s$", "SGD"),
    ("rs", "INR"),
    ("zł", "PLN"),
    ("kč", "CZK"),
    ("$", "USD"),
    ("€", "EUR"),
    ("£", "GBP"),
    ("¥", "JPY"),
    ("₹", "INR"),
    ("₺", "TRY"),
    ("₩", "KRW"),
    ("₱", "PHP"),
    ("₪", "ILS"),
    ("฿", "THB"),
];

/// Lowercase singular names; plurals are derived ("dollars", "canadian dollars").
const NAMES: &[(&str, &str)] = &[
    ("dollar", "USD"),
    ("us dollar", "USD"),
    ("american dollar", "USD"),
    ("canadian dollar", "CAD"),
    ("australian dollar", "AUD"),
    ("euro", "EUR"),
    ("pound", "GBP"),
    ("pound sterling", "GBP"),
    ("sterling", "GBP"),
    ("quid", "GBP"),
    ("yen", "JPY"),
    ("swiss franc", "CHF"),
    ("yuan", "CNY"),
    ("rmb", "CNY"),
    ("rupee", "INR"),
    ("lira", "TRY"),
    ("zloty", "PLN"),
    ("forint", "HUF"),
    ("baht", "THB"),
    ("ringgit", "MYR"),
    ("rupiah", "IDR"),
    ("shekel", "ILS"),
];

/// Countries by the currency they use ("208409 turkey to italy"), exact names only, no plurals.
/// Only read when the query names a target, so "3 italy" or "10 us" alone never converts.
const COUNTRIES: &[(&str, &str)] = &[
    ("us", "USD"),
    ("usa", "USD"),
    ("america", "USD"),
    ("united states", "USD"),
    ("united states of america", "USD"),
    ("uk", "GBP"),
    ("britain", "GBP"),
    ("great britain", "GBP"),
    ("united kingdom", "GBP"),
    ("england", "GBP"),
    ("scotland", "GBP"),
    ("wales", "GBP"),
    ("canada", "CAD"),
    ("australia", "AUD"),
    ("new zealand", "NZD"),
    ("japan", "JPY"),
    ("china", "CNY"),
    ("hong kong", "HKD"),
    ("india", "INR"),
    ("turkey", "TRY"),
    ("türkiye", "TRY"),
    ("turkiye", "TRY"),
    ("switzerland", "CHF"),
    ("denmark", "DKK"),
    ("norway", "NOK"),
    ("sweden", "SEK"),
    ("iceland", "ISK"),
    ("poland", "PLN"),
    ("czechia", "CZK"),
    ("czech republic", "CZK"),
    ("hungary", "HUF"),
    ("romania", "RON"),
    ("brazil", "BRL"),
    ("mexico", "MXN"),
    ("south korea", "KRW"),
    ("korea", "KRW"),
    ("singapore", "SGD"),
    ("malaysia", "MYR"),
    ("indonesia", "IDR"),
    ("philippines", "PHP"),
    ("thailand", "THB"),
    ("israel", "ILS"),
    ("south africa", "ZAR"),
    // The euro area (Bulgaria from 2026).
    ("europe", "EUR"),
    ("eurozone", "EUR"),
    ("austria", "EUR"),
    ("belgium", "EUR"),
    ("bulgaria", "EUR"),
    ("croatia", "EUR"),
    ("cyprus", "EUR"),
    ("estonia", "EUR"),
    ("finland", "EUR"),
    ("france", "EUR"),
    ("germany", "EUR"),
    ("greece", "EUR"),
    ("ireland", "EUR"),
    ("italy", "EUR"),
    ("latvia", "EUR"),
    ("lithuania", "EUR"),
    ("luxembourg", "EUR"),
    ("malta", "EUR"),
    ("netherlands", "EUR"),
    ("holland", "EUR"),
    ("portugal", "EUR"),
    ("slovakia", "EUR"),
    ("slovenia", "EUR"),
    ("spain", "EUR"),
];

#[derive(Default)]
pub struct Rates {
    /// ISO code -> units of that currency per one unit of the base currency.
    per_base: HashMap<String, f64>,
    pub date: String,
}

impl Rates {
    /// Replaces all rates. An empty list unloads them, which switches currency hits off.
    pub fn set(&mut self, base: &str, date: &str, rates: &[(String, f64)]) {
        self.per_base.clear();
        self.date = date.to_string();
        for (code, rate) in rates {
            if rate.is_finite() && *rate > 0.0 {
                self.per_base.insert(code.trim().to_uppercase(), *rate);
            }
        }
        if !self.per_base.is_empty() {
            self.per_base.insert(base.trim().to_uppercase(), 1.0);
        }
    }

    pub fn has(&self, code: &str) -> bool {
        self.per_base.contains_key(code)
    }

    /// Cross rate through the base: EUR-based USD=1.08, CAD=1.47 gives 1 USD = 1.3611 CAD.
    pub fn convert(&self, amount: f64, from: &str, to: &str) -> Option<f64> {
        Some(amount / self.per_base.get(from)? * self.per_base.get(to)?)
    }

    /// Resolves a lowercase symbol, name or ISO code to a code present in the rates;
    /// with `countries`, a country's name too ("turkey" is TRY, "italy" EUR).
    pub fn find(&self, text: &str, countries: bool) -> Option<String> {
        let named = SYMBOLS
            .iter()
            .chain(NAMES)
            .find(|(alias, _)| *alias == text)
            .or_else(|| super::with_plurals(text, |t| NAMES.iter().find(|(alias, _)| *alias == t)))
            .or_else(|| countries.then(|| COUNTRIES.iter().find(|(alias, _)| *alias == text)).flatten())
            .map(|&(_, code)| code.to_string());
        let code = named.or_else(|| (text.len() == 3 && text.bytes().all(|b| b.is_ascii_alphabetic())).then(|| text.to_ascii_uppercase()))?;
        self.has(&code).then_some(code)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ecb() -> Rates {
        let mut r = Rates::default();
        let pairs = [("USD", 1.08), ("CAD", 1.47), ("GBP", 0.85), ("JPY", 160.0)];
        r.set("EUR", "2026-09-30", &pairs.map(|(c, v)| (c.to_string(), v)));
        r
    }

    fn close(a: f64, b: f64) -> bool {
        (a - b).abs() < 1e-9
    }

    #[test]
    fn cross_rates() {
        let r = ecb();
        assert!(close(r.convert(1.0, "EUR", "USD").unwrap(), 1.08));
        assert!(close(r.convert(1.08, "USD", "EUR").unwrap(), 1.0));
        assert!(close(r.convert(100.0, "USD", "CAD").unwrap(), 100.0 / 1.08 * 1.47));
        assert!(close(r.convert(160.0, "JPY", "GBP").unwrap(), 0.85));
        assert!(r.convert(1.0, "USD", "CHF").is_none());
    }

    #[test]
    fn lookup() {
        let r = ecb();
        let find = |t: &str| r.find(t, false);
        assert_eq!(find("$").as_deref(), Some("USD"));
        assert_eq!(find("c$").as_deref(), Some("CAD"));
        assert_eq!(find("euros").as_deref(), Some("EUR"));
        assert_eq!(find("canadian dollars").as_deref(), Some("CAD"));
        assert_eq!(find("pounds").as_deref(), Some("GBP"));
        assert_eq!(find("yen").as_deref(), Some("JPY"));
        assert_eq!(find("usd").as_deref(), Some("USD"));
        assert_eq!(find("eur").as_deref(), Some("EUR"));
        // Known name or valid code, but the feed has no CHF.
        assert_eq!(find("swiss francs"), None);
        assert_eq!(find("chf"), None);
        assert_eq!(find("usdx"), None);
        assert_eq!(find("₹"), None); // a symbol the feed has no rate for
        // Countries only when asked for.
        assert_eq!(r.find("canada", true).as_deref(), Some("CAD"));
        assert_eq!(r.find("us", true).as_deref(), Some("USD"));
        assert_eq!(find("canada"), None);
        assert_eq!(r.find("canadas", true), None);
    }

    #[test]
    fn unloaded_and_bad_rates() {
        let mut r = Rates::default();
        assert_eq!(r.find("$", true), None);
        r.set("EUR", "", &[("USD".into(), f64::NAN), ("CAD".into(), 0.0)]);
        assert!(!r.has("EUR") && !r.has("USD"));
        r.set("eur", "", &[("usd".into(), 1.1)]);
        assert!(r.has("EUR") && r.has("USD"));
    }
}
