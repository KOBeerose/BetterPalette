//! Unit and currency conversion: "10 km to mi", "72f", "$100", "1.5k usd in eur".
//!
//! Grammar (case-insensitive, any whitespace):
//!   query  := ["-"] [symbol] number [unit] [sep [unit]]
//!   number := digits with optional "," thousands groups and one "." ("1,234.5", ".5"),
//!             or Indian lakh groups ("2,13,740")
//!   sep    := "to" | "in" | "as" | "="
//! A unit is required unless a currency symbol ($ € £ ¥ ₹ ₺ C$ CA$ US$ A$ AU$ …) leads,
//! so a bare number never converts. Once there is a target, a country names its
//! currency ("208409 turkey to italy", "₹21,374 to us"). Money also takes a k/m multiplier ("$2m",
//! "1.5k usd"). With no target the unit's own suggestions are offered, and money
//! goes to the default currency (or USD/EUR when it already is the default).

mod currency;
pub mod units;

use units::Unit;

/// The only feed the shells download; shown next to the rate date.
const RATES_SOURCE: &str = "ECB";
const SEPARATORS: &[&str] = &["to", "in", "as", "="];
/// Targets for money already in the default currency.
const FALLBACK_CURRENCIES: &[&str] = &["USD", "EUR", "CAD"];

pub struct Converter {
    rates: currency::Rates,
    default_currency: String,
}

impl Default for Converter {
    fn default() -> Self {
        Converter { rates: currency::Rates::default(), default_currency: "CAD".into() }
    }
}

/// `title` is the converted value ("6.214 mi"); `subtitle` the whole equation.
#[derive(Debug, Clone, PartialEq)]
pub struct Conversion {
    pub title: String,
    pub subtitle: String,
}

#[derive(Debug, Clone)]
enum Measure {
    Unit(&'static Unit),
    Money(String),
}

impl Measure {
    fn compatible(&self, other: &Measure) -> bool {
        match (self, other) {
            (Measure::Unit(a), Measure::Unit(b)) => a.dim == b.dim,
            (Measure::Money(_), Measure::Money(_)) => true,
            _ => false,
        }
    }
}

#[derive(Debug, PartialEq)]
struct Parsed {
    amount: f64,
    /// ISO code of a leading currency symbol.
    prefix: Option<&'static str>,
    /// Source unit words, possibly empty.
    source: String,
    target: Option<String>,
    /// The unit touches the number ("4k" rather than "4 k").
    glued: bool,
}

impl Converter {
    /// `rates` are units of each currency per one `base` (ECB: base EUR, USD=1.08).
    pub fn set_rates(&mut self, base: &str, date: &str, rates: &[(String, f64)]) {
        self.rates.set(base, date, rates);
    }

    pub fn set_default_currency(&mut self, code: &str) {
        let code = code.trim().to_uppercase();
        self.default_currency = if code.is_empty() { "CAD".into() } else { code };
    }

    /// At most three conversions; empty when `query` isn't one.
    pub fn convert(&self, query: &str) -> Vec<Conversion> {
        let Some(parsed) = parse(query) else { return Vec::new() };
        let Some((amount, sources)) = self.sources(&parsed) else { return Vec::new() };
        let (source, targets) = match &parsed.target {
            Some(text) => {
                // Ambiguous words resolve against the other side: "10 pounds to kg" is mass,
                // "10 pounds to eur" is sterling.
                let targets = self.lookup(text, true);
                let pair = sources.iter().find_map(|s| targets.iter().find(|t| s.compatible(t)).map(|t| (s.clone(), vec![t.clone()])));
                match pair {
                    Some(pair) => pair,
                    None => return Vec::new(),
                }
            }
            None => {
                let source = sources[0].clone();
                let targets = self.default_targets(&source);
                (source, targets)
            }
        };
        targets.iter().filter_map(|t| self.conversion(amount, &source, t)).collect()
    }

    /// A unit word may mean several things ("pound"); units come first. `countries`
    /// lets a country's name stand for its currency.
    fn lookup(&self, text: &str, countries: bool) -> Vec<Measure> {
        let mut out = Vec::new();
        if let Some(unit) = units::find(text) {
            out.push(Measure::Unit(unit));
        }
        if let Some(code) = self.rates.find(text, countries) {
            out.push(Measure::Money(code));
        }
        out
    }

    /// The amount (after any k/m multiplier) and what the source unit may be.
    fn sources(&self, p: &Parsed) -> Option<(f64, Vec<Measure>)> {
        if let Some(code) = p.prefix {
            // "$100", "$1.5k"; anything else after a symbol ("$100 cad") is refused.
            let factor = multiplier(&p.source)?;
            return self.rates.has(code).then(|| (p.amount * factor, vec![Measure::Money(code.to_string())]));
        }
        // A country only stands for money when a target is named: "10 us" alone stays a search.
        let countries = p.target.is_some();
        let mut found = self.lookup(&p.source, countries);
        // "4k" and "8k" are screen resolutions far more often than kelvin.
        if p.glued && p.source == "k" && p.target.is_none() {
            found.clear();
        }
        if !found.is_empty() {
            return Some((p.amount, found));
        }
        // "1.5k usd", "2m eur": multipliers only apply to money, so "10m" stays metres.
        let first = p.source.chars().next()?;
        let factor = multiplier(&first.to_string())?;
        let rest = p.source[first.len_utf8()..].trim_start();
        let money: Vec<Measure> = self.lookup(rest, countries).into_iter().filter(|m| matches!(m, Measure::Money(_))).collect();
        (!money.is_empty()).then_some((p.amount * factor, money))
    }

    fn default_targets(&self, source: &Measure) -> Vec<Measure> {
        match source {
            Measure::Unit(unit) => unit.targets.iter().filter_map(|s| units::target(s, unit.dim)).map(Measure::Unit).collect(),
            Measure::Money(code) => {
                let default = self.default_currency.as_str();
                if default != code && self.rates.has(default) {
                    return vec![Measure::Money(default.to_string())];
                }
                FALLBACK_CURRENCIES.iter().filter(|c| **c != code && self.rates.has(c)).take(2).map(|c| Measure::Money(c.to_string())).collect()
            }
        }
    }

    fn conversion(&self, amount: f64, from: &Measure, to: &Measure) -> Option<Conversion> {
        let (title, source, note) = match (from, to) {
            (Measure::Unit(a), Measure::Unit(b)) => {
                let value = units::convert(amount, a, b);
                if !value.is_finite() {
                    return None;
                }
                let text = if b.dim == units::Dim::Temperature { format_temperature(value) } else { format_amount(value) };
                (format!("{text} {}", b.symbol), a.symbol.to_string(), String::new())
            }
            (Measure::Money(a), Measure::Money(b)) => {
                let value = self.rates.convert(amount, a, b).filter(|v| v.is_finite())?;
                let note = if self.rates.date.is_empty() { String::new() } else { format!(" · {RATES_SOURCE} {}", self.rates.date) };
                (format!("{} {b}", format_money(value)), a.clone(), note)
            }
            _ => return None,
        };
        Some(Conversion { subtitle: format!("{} {source} = {title}{note}", format_source(amount)), title })
    }
}

fn multiplier(word: &str) -> Option<f64> {
    match word {
        "" => Some(1.0),
        "k" => Some(1e3),
        "m" => Some(1e6),
        _ => None,
    }
}

fn parse(query: &str) -> Option<Parsed> {
    let lower = query.trim().to_lowercase().replace('=', " = ");
    let mut rest = lower.as_str();
    let negative = rest.starts_with('-');
    if negative {
        rest = &rest[1..];
    }
    let prefix = currency::SYMBOLS.iter().find(|(symbol, _)| rest.starts_with(symbol));
    if let Some((symbol, _)) = prefix {
        rest = rest[symbol.len()..].trim_start();
    }
    let end = rest.find(|c: char| !(c.is_ascii_digit() || c == ',' || c == '.')).unwrap_or(rest.len());
    let amount = parse_number(&rest[..end])?;
    let rest = &rest[end..];
    let glued = rest.starts_with(|c: char| !c.is_whitespace());
    let words: Vec<&str> = rest.split_whitespace().collect();
    // The separator must follow a unit, so "10 in" is inches but "10 ft in m" converts.
    // After a symbol there is no unit word: "$100 in eur".
    let separator = (0..words.len()).find(|&i| (i > 0 || prefix.is_some()) && SEPARATORS.contains(&words[i]));
    let (source, target) = match separator {
        // A trailing separator ("10 km to") shows the suggestions while typing.
        Some(i) => (words[..i].join(" "), Some(words[i + 1..].join(" ")).filter(|t| !t.is_empty())),
        None => (words.join(" "), None),
    };
    Some(Parsed { amount: if negative { -amount } else { amount }, prefix: prefix.map(|&(_, code)| code), source, target, glued })
}

/// "1,234.5" -> 1234.5. Commas must be proper thousands groups, or Indian ones
/// ("2,13,740": pairs, then a final three), so a European "1,5" is refused rather than read as 15.
fn parse_number(text: &str) -> Option<f64> {
    let (int, frac) = text.split_once('.').unwrap_or((text, ""));
    if frac.contains(['.', ',']) || !text.contains(|c: char| c.is_ascii_digit()) {
        return None;
    }
    let groups: Vec<&str> = int.split(',').collect();
    let (first, last) = (groups[0].len(), groups[groups.len() - 1].len());
    let western = (1..=3).contains(&first) && groups[1..].iter().all(|g| g.len() == 3);
    let indian = groups.len() > 2 && (1..=2).contains(&first) && last == 3 && groups[1..groups.len() - 1].iter().all(|g| g.len() == 2);
    let grouped = groups.len() == 1 || western || indian;
    if !grouped {
        return None;
    }
    text.replace(',', "").parse().ok()
}

/// Tries `text`, then without a plural "-es" or "-s" ("inches", "miles"). Words
/// under three letters are left alone so "ms" never becomes "m".
fn with_plurals<T>(text: &str, find: impl Fn(&str) -> Option<T>) -> Option<T> {
    find(text).or_else(|| ["es", "s"].iter().filter_map(|suffix| text.strip_suffix(suffix)).filter(|t| t.len() >= 3).find_map(&find))
}

/// Money: always two decimals ("1,234.50").
fn format_money(value: f64) -> String {
    format_fixed(value, 2, false)
}

/// Temperatures: one decimal, dropped when zero ("22.2", "32").
fn format_temperature(value: f64) -> String {
    format_fixed(value, 1, true)
}

/// Four significant digits, but never rounding away integer digits:
/// 6.21371 -> "6.214", 1609.344 -> "1,609", 0.000123456 -> "0.0001235".
fn format_amount(value: f64) -> String {
    format_fixed(value, significant_decimals(value, 4), true)
}

/// The number the user typed: at least four decimals so it isn't visibly rounded.
fn format_source(value: f64) -> String {
    format_fixed(value, significant_decimals(value, 4).max(4), true)
}

fn significant_decimals(value: f64, digits: i32) -> usize {
    if value == 0.0 || !value.is_finite() {
        return 0;
    }
    (digits - 1 - value.abs().log10().floor() as i32).clamp(0, 12) as usize
}

/// Rounds, optionally trims trailing zeros, and groups thousands with commas.
fn format_fixed(value: f64, decimals: usize, trim: bool) -> String {
    // The nudge rounds binary near-ties the way the decimal reads: 273.15 -> 273.2, not 273.1.
    let text = format!("{:.*}", decimals, value.abs() * (1.0 + 4.0 * f64::EPSILON));
    let (int, frac) = text.split_once('.').unwrap_or((&text, ""));
    let frac = if trim { frac.trim_end_matches('0') } else { frac };
    let mut out = String::with_capacity(text.len() + text.len() / 3 + 1);
    // No "-0" when a small negative rounds away.
    if value < 0.0 && text.bytes().any(|b| b.is_ascii_digit() && b != b'0') {
        out.push('-');
    }
    for (i, c) in int.chars().enumerate() {
        if i > 0 && (int.len() - i) % 3 == 0 {
            out.push(',');
        }
        out.push(c);
    }
    if !frac.is_empty() {
        out.push('.');
        out.push_str(frac);
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    fn converter() -> Converter {
        let mut c = Converter::default();
        let pairs = [("USD", 1.08), ("CAD", 1.47), ("GBP", 0.85), ("JPY", 160.0), ("AUD", 1.62), ("INR", 90.0), ("TRY", 36.0)];
        c.set_rates("EUR", "2026-09-30", &pairs.map(|(code, v)| (code.to_string(), v)));
        c
    }

    fn titles(c: &Converter, query: &str) -> Vec<String> {
        c.convert(query).into_iter().map(|x| x.title).collect()
    }

    fn one(c: &Converter, query: &str) -> String {
        let hits = titles(c, query);
        assert_eq!(hits.len(), 1, "{query}: {hits:?}");
        hits[0].clone()
    }

    #[test]
    fn parsing() {
        let p = parse("10 km to mi").unwrap();
        assert_eq!((p.amount, p.prefix, p.source.as_str(), p.target.as_deref(), p.glued), (10.0, None, "km", Some("mi"), false));
        let p = parse("1,234.5KM   IN   Miles").unwrap();
        assert_eq!((p.amount, p.source.as_str(), p.target.as_deref(), p.glued), (1234.5, "km", Some("miles"), true));
        let p = parse("10km=mi").unwrap();
        assert_eq!((p.source.as_str(), p.target.as_deref()), ("km", Some("mi")));
        let p = parse("C$20 as usd").unwrap();
        assert_eq!((p.amount, p.prefix, p.source.as_str(), p.target.as_deref()), (20.0, Some("CAD"), "", Some("usd")));
        let p = parse("-40 °F").unwrap();
        assert_eq!((p.amount, p.source.as_str()), (-40.0, "°f"));
        assert_eq!(parse(".5 kg").unwrap().amount, 0.5);
        // "in" right after the number is the unit, not the separator.
        let p = parse("10 in in cm").unwrap();
        assert_eq!((p.source.as_str(), p.target.as_deref()), ("in", Some("cm")));
        assert_eq!(parse("10 km to").unwrap().target, None);
    }

    #[test]
    fn numbers() {
        assert_eq!(parse_number("1,000,000"), Some(1e6));
        assert_eq!(parse_number("12.75"), Some(12.75));
        assert_eq!(parse_number("1."), Some(1.0));
        assert_eq!(parse_number("1,5"), None);
        assert_eq!(parse_number("2,13,740"), Some(213740.0));
        assert_eq!(parse_number("1,00,00,000.5"), Some(10000000.5));
        assert_eq!(parse_number("1,23,45"), None);
        assert_eq!(parse_number("123,45,678"), None);
        assert_eq!(parse_number("1,0000"), None);
        assert_eq!(parse_number(",100"), None);
        assert_eq!(parse_number("1.2.3"), None);
        assert_eq!(parse_number("1.000,5"), None);
        assert_eq!(parse_number("."), None);
        assert_eq!(parse_number(""), None);
    }

    #[test]
    fn explicit_units() {
        let c = converter();
        assert_eq!(one(&c, "10 km to mi"), "6.214 mi");
        assert_eq!(c.convert("10 km to mi")[0].subtitle, "10 km = 6.214 mi");
        assert_eq!(one(&c, "10km in miles"), "6.214 mi");
        assert_eq!(one(&c, "5 FT AS CM"), "152.4 cm");
        assert_eq!(one(&c, "10 in in cm"), "25.4 cm");
        assert_eq!(one(&c, "3 fl oz to ml"), "88.72 ml");
        assert_eq!(one(&c, "100 kph = mph"), "62.14 mph");
        assert_eq!(one(&c, "1 tb to gib"), "931.3 GiB");
        assert_eq!(one(&c, "2 weeks to hours"), "336 h");
        assert_eq!(one(&c, "1 acre to m2"), "4,047 m²");
        assert_eq!(one(&c, "1 mi to m"), "1,609 m");
        assert_eq!(one(&c, "1 mg to kg"), "0.000001 kg");
        assert_eq!(one(&c, "10 pounds to kg"), "4.536 kg");
    }

    #[test]
    fn temperatures() {
        let c = converter();
        assert_eq!(one(&c, "72f to c"), "22.2 °C");
        assert_eq!(c.convert("72f to c")[0].subtitle, "72 °F = 22.2 °C");
        assert_eq!(one(&c, "-40 c to f"), "-40 °F");
        assert_eq!(one(&c, "0 °C in K"), "273.2 K");
        assert_eq!(titles(&c, "10 in"), ["25.4 cm", "254 mm"]);
        assert_eq!(one(&c, "100 celsius to fahrenheit"), "212 °F");
        assert_eq!(one(&c, "300k to c"), "26.9 °C");
        assert_eq!(titles(&c, "20c"), ["68 °F", "293.2 K"]);
        assert_eq!(titles(&c, "300 k"), ["26.9 °C", "80.3 °F"]);
    }

    #[test]
    fn suggested_targets() {
        let c = converter();
        assert_eq!(titles(&c, "10 km"), ["6.214 mi", "10,000 m"]);
        assert_eq!(titles(&c, "1 kg"), ["2.205 lb", "35.27 oz"]);
        assert_eq!(titles(&c, "1gb"), ["1,000 MB", "0.9313 GiB"]);
        assert_eq!(titles(&c, "10 pounds"), ["4.536 kg", "4,536 g"]);
        assert_eq!(titles(&c, "10 km to"), ["6.214 mi", "10,000 m"]);
        for q in ["1 mm", "1 m", "1 l", "1 ha", "1 s", "1 day", "1 mph", "1 bit", "1 m2"] {
            let n = c.convert(q).len();
            assert!((1..=3).contains(&n), "{q}: {n}");
        }
    }

    #[test]
    fn money() {
        let c = converter();
        assert_eq!(one(&c, "100 usd to cad"), "136.11 CAD");
        assert_eq!(c.convert("100 usd to cad")[0].subtitle, "100 USD = 136.11 CAD · ECB 2026-09-30");
        assert_eq!(one(&c, "100 usd in eur"), "92.59 EUR");
        assert_eq!(one(&c, "1 eur to usd"), "1.08 USD");
        assert_eq!(one(&c, "1000 jpy to gbp"), "5.31 GBP");
        assert_eq!(one(&c, "$100 to eur"), "92.59 EUR");
        assert_eq!(one(&c, "€50 in dollars"), "54.00 USD");
        assert_eq!(one(&c, "£20 to cad"), "34.59 CAD");
        assert_eq!(one(&c, "¥1000 to usd"), "6.75 USD");
        assert_eq!(one(&c, "100 canadian dollars to euros"), "68.03 EUR");
        assert_eq!(one(&c, "10 pounds to eur"), "11.76 EUR");
        assert_eq!(one(&c, "100 usd to €"), "92.59 EUR");
        assert_eq!(one(&c, "100€ to usd"), "108.00 USD");
        assert_eq!(one(&c, "1.5k usd to eur"), "1,388.89 EUR");
        assert_eq!(c.convert("1.5k usd to eur")[0].subtitle, "1,500 USD = 1,388.89 EUR · ECB 2026-09-30");
        assert_eq!(one(&c, "$2m to eur"), "1,851,851.85 EUR");
        assert_eq!(one(&c, "1 m usd to eur"), "925,925.93 EUR");
        // Unknown code, or a code missing from the feed.
        assert!(c.convert("100 usd to chf").is_empty());
        assert!(c.convert("100 xyz to usd").is_empty());
        // Units and money never mix.
        assert!(c.convert("100 usd to km").is_empty());
        assert!(c.convert("$100 cad").is_empty());
    }

    #[test]
    fn symbols() {
        let c = converter();
        assert_eq!(one(&c, "C$20 to usd"), "14.69 USD");
        assert_eq!(one(&c, "CA$20 to usd"), "14.69 USD");
        assert_eq!(one(&c, "US$20 to cad"), "27.22 CAD");
        assert_eq!(one(&c, "A$20 to usd"), "13.33 USD");
        assert_eq!(one(&c, "$ 1,000 to cad"), "1,361.11 CAD");
        assert_eq!(one(&c, "₹21,374 to cad"), "349.11 CAD");
        assert_eq!(one(&c, "21,374₹ to usd"), "256.49 USD");
        assert_eq!(one(&c, "Rs. 1,00,000 to usd"), "1,200.00 USD");
        assert_eq!(one(&c, "₺1000 to eur"), "27.78 EUR");
        assert_eq!(titles(&c, "₹1000"), ["16.33 CAD"]);
    }

    #[test]
    fn countries() {
        let c = converter();
        assert_eq!(one(&c, "21,374₹ to us"), "256.49 USD");
        assert_eq!(one(&c, "208409 Turkey to Italy"), "5,789.14 EUR");
        assert_eq!(c.convert("208409 turkey to italy")[0].subtitle, "208,409 TRY = 5,789.14 EUR · ECB 2026-09-30");
        assert_eq!(one(&c, "100 usd in india"), "8,333.33 INR");
        assert_eq!(one(&c, "50 united kingdom to japan"), "9,411.76 JPY");
        assert_eq!(one(&c, "1.5k canada to us"), "1,102.04 USD");
        // Without a target a country stays a search, and a country's currency must be in the feed.
        for q in ["208409 turkey", "3 italy", "10 us", "2 india", "100 usd to mexico", "100 turkey to km"] {
            assert!(c.convert(q).is_empty(), "{q:?} converted: {:?}", c.convert(q));
        }
    }

    #[test]
    fn default_currency() {
        let mut c = converter();
        assert_eq!(titles(&c, "100 usd"), ["136.11 CAD"]);
        assert_eq!(titles(&c, "$100"), ["136.11 CAD"]);
        assert_eq!(titles(&c, "$1.5k"), ["2,041.67 CAD"]);
        assert_eq!(titles(&c, "100 dollars"), ["136.11 CAD"]);
        // Already the default: show USD and EUR instead.
        assert_eq!(titles(&c, "100 cad"), ["73.47 USD", "68.03 EUR"]);
        assert_eq!(titles(&c, "C$100"), ["73.47 USD", "68.03 EUR"]);
        c.set_default_currency("eur");
        assert_eq!(titles(&c, "100 usd"), ["92.59 EUR"]);
        assert_eq!(titles(&c, "100 eur"), ["108.00 USD", "147.00 CAD"]);
        // A default missing from the feed falls back too.
        c.set_default_currency("CHF");
        assert_eq!(titles(&c, "100 usd"), ["92.59 EUR", "136.11 CAD"]);
        c.set_default_currency("");
        assert_eq!(titles(&c, "100 usd"), ["136.11 CAD"]);
    }

    #[test]
    fn no_rates_no_money() {
        let mut c = Converter::default();
        assert!(c.convert("100 usd to cad").is_empty());
        assert!(c.convert("$100").is_empty());
        assert_eq!(one(&c, "10 km to mi"), "6.214 mi");
        // Without a feed, "pounds" can only be mass.
        assert!(c.convert("10 pounds to eur").is_empty());
        c = converter();
        c.set_rates("EUR", "2026-09-30", &[]);
        assert!(c.convert("100 usd to cad").is_empty());
        let no_date = {
            let mut c = Converter::default();
            c.set_rates("EUR", "", &[("USD".into(), 1.08)]);
            c.convert("1 eur to usd")
        };
        assert_eq!(no_date[0].subtitle, "1 EUR = 1.08 USD");
    }

    #[test]
    fn does_not_hijack_searches() {
        let c = converter();
        let plain = [
            "safari", "2*(3+4)", "10", "google.com", "!yt cats", "vs code", "m", "4k", "8k", "3d", "1password", "7zip", "2fa", "4k video", "v1.2", "10 xyz", "10 km to xyz", "10 km to kg", "5 to 10 km", "1,5 km", "10 km mi", "$", "$ usd", "in 10", "10 in cm", "-", "",
        ];
        for q in plain {
            assert!(c.convert(q).is_empty(), "{q:?} converted: {:?}", c.convert(q));
        }
    }

    #[test]
    fn formatting() {
        assert_eq!(format_money(1234.5), "1,234.50");
        assert_eq!(format_money(1234567.891), "1,234,567.89");
        assert_eq!(format_money(0.004), "0.00");
        assert_eq!(format_money(-12.345), "-12.35");
        assert_eq!(format_amount(6.213711922), "6.214");
        assert_eq!(format_amount(1609.344), "1,609");
        assert_eq!(format_amount(10000.000000001), "10,000");
        assert_eq!(format_amount(0.000123456), "0.0001235");
        assert_eq!(format_amount(2.5), "2.5");
        assert_eq!(format_amount(9.99996), "10");
        assert_eq!(format_amount(0.0), "0");
        assert_eq!(format_amount(-0.00000000000001), "0");
        assert_eq!(format_temperature(22.2222), "22.2");
        assert_eq!(format_temperature(32.0), "32");
        assert_eq!(format_temperature(-0.04), "0");
        assert_eq!(format_source(1234.56789), "1,234.5679");
        assert_eq!(format_source(1500.0), "1,500");
    }
}
