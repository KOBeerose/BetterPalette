//! Exchange rates pushed in by the shell (the ECB daily reference feed) and the
//! names and symbols that map onto ISO codes. Nothing here touches the network.

use std::collections::HashMap;

/// Leading or trailing symbols. Kept simple: "$" is always USD, "¥" always JPY.
pub const SYMBOLS: &[(&str, &str)] = &[
    ("ca$", "CAD"),
    ("us$", "USD"),
    ("au$", "AUD"),
    ("c$", "CAD"),
    ("a$", "AUD"),
    ("$", "USD"),
    ("€", "EUR"),
    ("£", "GBP"),
    ("¥", "JPY"),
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

    /// Resolves a lowercase symbol, name or ISO code to a code present in the rates.
    pub fn find(&self, text: &str) -> Option<String> {
        let named = SYMBOLS
            .iter()
            .chain(NAMES)
            .find(|(alias, _)| *alias == text)
            .or_else(|| super::with_plurals(text, |t| NAMES.iter().find(|(alias, _)| *alias == t)))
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
        let find = |t: &str| r.find(t);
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
    }

    #[test]
    fn unloaded_and_bad_rates() {
        let mut r = Rates::default();
        assert_eq!(r.find("$"), None);
        r.set("EUR", "", &[("USD".into(), f64::NAN), ("CAD".into(), 0.0)]);
        assert!(!r.has("EUR") && !r.has("USD"));
        r.set("eur", "", &[("usd".into(), 1.1)]);
        assert!(r.has("EUR") && r.has("USD"));
    }
}
