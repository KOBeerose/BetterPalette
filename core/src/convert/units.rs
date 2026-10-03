//! Unit table. Every unit maps linearly onto its dimension's base unit:
//! `base = value * factor + offset` (only temperatures use the offset).
//! US customary volumes; decimal (kB) and binary (KiB) data sizes.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Dim {
    Length,      // metre
    Mass,        // kilogram
    Volume,      // litre
    Temperature, // kelvin
    Area,        // square metre
    Speed,       // metre per second
    Data,        // byte
    Time,        // second
}

#[derive(Debug)]
pub struct Unit {
    /// Shown in results.
    pub symbol: &'static str,
    pub dim: Dim,
    pub factor: f64,
    pub offset: f64,
    /// Lowercase spellings accepted in queries. Plurals ending in -s/-es are derived
    /// for words of three letters or more, so only short or irregular ones are listed.
    pub aliases: &'static [&'static str],
    /// Symbols offered when the query names no target (at most three).
    pub targets: &'static [&'static str],
}

const fn unit(symbol: &'static str, dim: Dim, factor: f64, aliases: &'static [&'static str], targets: &'static [&'static str]) -> Unit {
    Unit { symbol, dim, factor, offset: 0.0, aliases, targets }
}

use Dim::*;

pub static UNITS: &[Unit] = &[
    // Length
    unit("mm", Length, 0.001, &["mm", "millimeter", "millimetre"], &["in", "cm"]),
    unit("cm", Length, 0.01, &["cm", "centimeter", "centimetre"], &["in", "ft"]),
    unit("m", Length, 1.0, &["m", "meter", "metre"], &["ft", "yd"]),
    unit("km", Length, 1000.0, &["km", "kms", "kilometer", "kilometre"], &["mi", "m"]),
    unit("in", Length, 0.0254, &["in", "inch"], &["cm", "mm"]),
    unit("ft", Length, 0.3048, &["ft", "foot", "feet"], &["m", "cm"]),
    unit("yd", Length, 0.9144, &["yd", "yds", "yard"], &["m", "ft"]),
    unit("mi", Length, 1609.344, &["mi", "mile"], &["km", "m"]),
    unit("nmi", Length, 1852.0, &["nmi", "nautical mile"], &["km", "mi"]),
    // Typography, at CSS's 96 px per inch (and 16 px per rem). "pt" alone stays the pint: type "points".
    unit("px", Length, 0.0254 / 96.0, &["px", "pixel"], &["pt", "rem"]),
    unit("pt", Length, 0.0254 / 72.0, &["point", "typographic point"], &["px", "mm"]),
    unit("pc", Length, 0.0254 / 6.0, &["pc", "pica"], &["pt", "px"]),
    unit("rem", Length, 0.0254 / 6.0, &["rem", "em"], &["px", "pt"]),
    // Mass
    unit("mg", Mass, 1e-6, &["mg", "milligram", "milligramme"], &["g"]),
    unit("g", Mass, 0.001, &["g", "gram", "gramme"], &["oz", "kg"]),
    unit("kg", Mass, 1.0, &["kg", "kgs", "kilo", "kilogram", "kilogramme"], &["lb", "oz"]),
    unit("t", Mass, 1000.0, &["t", "tonne", "metric ton"], &["lb", "kg"]),
    unit("oz", Mass, 0.028349523125, &["oz", "ounce"], &["g"]),
    // "pound" is also sterling; the converter picks by the other side of the query.
    unit("lb", Mass, 0.45359237, &["lb", "lbs", "pound"], &["kg", "g"]),
    unit("st", Mass, 6.35029318, &["st", "stone"], &["kg", "lb"]),
    // Volume
    unit("ml", Volume, 0.001, &["ml", "milliliter", "millilitre"], &["fl oz", "tsp"]),
    unit("cl", Volume, 0.01, &["cl", "centiliter", "centilitre"], &["ml", "fl oz"]),
    unit("dl", Volume, 0.1, &["dl", "deciliter", "decilitre"], &["ml", "cup"]),
    unit("l", Volume, 1.0, &["l", "liter", "litre", "ltr"], &["gal", "qt"]),
    unit("m³", Volume, 1000.0, &["m³", "m3", "cubic meter", "cubic metre"], &["l", "gal"]),
    unit("tsp", Volume, 0.00492892159375, &["tsp", "teaspoon"], &["ml"]),
    unit("tbsp", Volume, 0.01478676478125, &["tbsp", "tbs", "tablespoon"], &["ml", "tsp"]),
    unit("fl oz", Volume, 0.0295735295625, &["fl oz", "floz", "fl. oz", "fl.oz", "fluid ounce"], &["ml"]),
    unit("cup", Volume, 0.2365882365, &["cup"], &["ml", "fl oz"]),
    unit("pt", Volume, 0.473176473, &["pt", "pint"], &["ml", "l"]),
    unit("qt", Volume, 0.946352946, &["qt", "quart"], &["l"]),
    unit("gal", Volume, 3.785411784, &["gal", "gallon"], &["l"]),
    // Temperature ("º" is the ordinal sign, a common stand-in for "°" on macOS).
    Unit {
        symbol: "°C",
        dim: Temperature,
        factor: 1.0,
        offset: 273.15,
        aliases: &["°c", "ºc", "° c", "c", "celsius", "centigrade", "degc", "deg c", "degree c", "degrees c", "degree celsius", "degrees celsius"],
        targets: &["°F", "K"],
    },
    Unit {
        symbol: "°F",
        dim: Temperature,
        factor: 5.0 / 9.0,
        offset: 273.15 - 32.0 * 5.0 / 9.0,
        aliases: &["°f", "ºf", "° f", "f", "fahrenheit", "degf", "deg f", "degree f", "degrees f", "degree fahrenheit", "degrees fahrenheit"],
        targets: &["°C"],
    },
    unit("K", Temperature, 1.0, &["k", "kelvin", "°k", "ºk"], &["°C", "°F"]),
    // Area
    unit("m²", Area, 1.0, &["m²", "m2", "sq m", "sqm", "square meter", "square metre"], &["ft²"]),
    unit("km²", Area, 1e6, &["km²", "km2", "sq km", "sqkm", "square kilometer", "square kilometre"], &["mi²", "ha"]),
    unit("ft²", Area, 0.09290304, &["ft²", "ft2", "sq ft", "sqft", "square foot", "square feet"], &["m²"]),
    unit("mi²", Area, 2589988.110336, &["mi²", "mi2", "sq mi", "square mile"], &["km²"]),
    unit("ac", Area, 4046.8564224, &["ac", "acre"], &["ha", "m²"]),
    unit("ha", Area, 10000.0, &["ha", "hectare"], &["ac", "m²"]),
    // Speed
    unit("m/s", Speed, 1.0, &["m/s", "mps", "meter per second", "meters per second", "metre per second", "metres per second"], &["km/h", "mph"]),
    unit("km/h", Speed, 1.0 / 3.6, &["km/h", "kph", "kmh", "kmph", "kilometer per hour", "kilometers per hour", "kilometre per hour", "kilometres per hour"], &["mph", "m/s"]),
    unit("mph", Speed, 0.44704, &["mph", "mi/h", "mile per hour", "miles per hour"], &["km/h"]),
    unit("kn", Speed, 1852.0 / 3600.0, &["kn", "kt", "kts", "knot"], &["km/h", "mph"]),
    // Data. Case is folded, so "b" is a byte and "mb" a megabyte; bits are spelled out.
    unit("bit", Data, 0.125, &["bit"], &["B"]),
    unit("kbit", Data, 125.0, &["kbit", "kilobit"], &["KB"]),
    unit("Mbit", Data, 125e3, &["mbit", "megabit"], &["MB"]),
    unit("Gbit", Data, 125e6, &["gbit", "gigabit"], &["GB", "MB"]),
    unit("B", Data, 1.0, &["b", "byte"], &["bit"]),
    unit("KB", Data, 1e3, &["kb", "kilobyte"], &["KiB", "B"]),
    unit("MB", Data, 1e6, &["mb", "megabyte"], &["KB", "MiB"]),
    unit("GB", Data, 1e9, &["gb", "gigabyte"], &["MB", "GiB"]),
    unit("TB", Data, 1e12, &["tb", "terabyte"], &["GB", "TiB"]),
    unit("KiB", Data, 1024.0, &["kib", "kibibyte"], &["KB"]),
    unit("MiB", Data, 1048576.0, &["mib", "mebibyte"], &["MB"]),
    unit("GiB", Data, 1073741824.0, &["gib", "gibibyte"], &["GB"]),
    unit("TiB", Data, 1099511627776.0, &["tib", "tebibyte"], &["TB"]),
    // Time. No bare "d": "3d" is far more often a search than a duration.
    unit("ms", Time, 0.001, &["ms", "msec", "millisecond"], &["s"]),
    unit("s", Time, 1.0, &["s", "sec", "second"], &["ms", "min"]),
    unit("min", Time, 60.0, &["min", "minute"], &["s", "h"]),
    unit("h", Time, 3600.0, &["h", "hr", "hrs", "hour"], &["min", "d"]),
    unit("d", Time, 86400.0, &["day"], &["h", "wk"]),
    unit("wk", Time, 604800.0, &["wk", "wks", "week"], &["d", "h"]),
];

/// `text` is lowercase with single spaces.
pub fn find(text: &str) -> Option<&'static Unit> {
    super::with_plurals(text, |t| UNITS.iter().find(|u| u.aliases.contains(&t)))
}

pub fn by_symbol(symbol: &str) -> Option<&'static Unit> {
    UNITS.iter().find(|u| u.symbol == symbol)
}

/// A suggested target: by symbol within the source's dimension ("pt" is a pint among volumes, a point among lengths).
pub fn target(symbol: &str, dim: Dim) -> Option<&'static Unit> {
    UNITS.iter().find(|u| u.symbol == symbol && u.dim == dim)
}

/// Converts between two units of the same dimension.
pub fn convert(value: f64, from: &Unit, to: &Unit) -> f64 {
    (value * from.factor + from.offset - to.offset) / to.factor
}

#[cfg(test)]
mod tests {
    use super::*;

    fn conv(value: f64, from: &str, to: &str) -> f64 {
        convert(value, find(from).unwrap(), find(to).unwrap())
    }

    fn close(a: f64, b: f64) -> bool {
        (a - b).abs() <= 1e-9 * b.abs().max(1.0)
    }

    #[test]
    fn table_is_consistent() {
        for u in UNITS {
            assert!(u.targets.len() <= 3, "{}", u.symbol);
            for t in u.targets {
                let target = super::target(t, u.dim).unwrap_or_else(|| panic!("{} -> {t}", u.symbol));
                assert_eq!(target.dim, u.dim, "{} -> {t}", u.symbol);
                assert_ne!(target.symbol, u.symbol);
            }
            for a in u.aliases {
                assert_eq!(*a, a.to_lowercase(), "alias {a} must be lowercase");
                // One alias, one unit: the table must never be ambiguous with itself.
                assert!(std::ptr::eq(find(a).unwrap(), u), "alias {a} is shadowed");
            }
        }
    }

    #[test]
    fn aliases_and_plurals() {
        assert_eq!(find("miles").unwrap().symbol, "mi");
        assert_eq!(find("inches").unwrap().symbol, "in");
        assert_eq!(find("feet").unwrap().symbol, "ft");
        assert_eq!(find("lbs").unwrap().symbol, "lb");
        assert_eq!(find("fl oz").unwrap().symbol, "fl oz");
        assert_eq!(find("square feet").unwrap().symbol, "ft²");
        assert_eq!(find("bytes").unwrap().symbol, "B");
        assert_eq!(find("days").unwrap().symbol, "d");
        // Short symbols are never de-pluralised ("ms" stays milliseconds, "gs" is nothing).
        assert_eq!(find("ms").unwrap().symbol, "ms");
        assert!(find("gs").is_none());
        assert!(find("d").is_none());
        assert!(find("safari").is_none());
    }

    #[test]
    fn length() {
        assert!(close(conv(10.0, "km", "mi"), 6.213711922373339));
        assert!(close(conv(1.0, "mi", "m"), 1609.344));
        assert!(close(conv(12.0, "in", "ft"), 1.0));
        assert!(close(conv(1.0, "nmi", "m"), 1852.0));
        assert!(close(conv(3.0, "ft", "yd"), 1.0));
    }

    #[test]
    fn mass() {
        assert!(close(conv(1.0, "kg", "lb"), 2.2046226218487757));
        assert!(close(conv(16.0, "oz", "lb"), 1.0));
        assert!(close(conv(1.0, "st", "lb"), 14.0));
        assert!(close(conv(1.0, "t", "kg"), 1000.0));
        assert!(close(conv(1000.0, "mg", "g"), 1.0));
    }

    #[test]
    fn volume() {
        assert!(close(conv(1.0, "gal", "qt"), 4.0));
        assert!(close(conv(1.0, "qt", "pt"), 2.0));
        assert!(close(conv(1.0, "cup", "fl oz"), 8.0));
        assert!(close(conv(1.0, "tbsp", "tsp"), 3.0));
        assert!(close(conv(1.0, "l", "ml"), 1000.0));
        assert!(close(conv(1.0, "m3", "l"), 1000.0));
    }

    #[test]
    fn temperature() {
        assert!(close(conv(100.0, "c", "f"), 212.0));
        assert!(close(conv(-40.0, "°f", "°c"), -40.0));
        assert!(close(conv(0.0, "celsius", "kelvin"), 273.15));
        assert!(close(conv(72.0, "fahrenheit", "c"), 22.22222222222222));
        assert!(close(conv(0.0, "k", "f"), -459.67));
    }

    #[test]
    fn area() {
        assert!(close(conv(1.0, "ha", "m²"), 10000.0));
        assert!(close(conv(1.0, "km2", "ha"), 100.0));
        assert!(close(conv(1.0, "sq mi", "acre"), 640.0));
        assert!(close(conv(1.0, "m2", "sq ft"), 10.763910416709722));
    }

    #[test]
    fn speed() {
        assert!(close(conv(36.0, "km/h", "m/s"), 10.0));
        assert!(close(conv(60.0, "mph", "kph"), 96.56064));
        assert!(close(conv(1.0, "knot", "km/h"), 1.852));
    }

    #[test]
    fn data() {
        assert!(close(conv(1.0, "gb", "mb"), 1000.0));
        assert!(close(conv(1.0, "gib", "mib"), 1024.0));
        assert!(close(conv(1.0, "tb", "gib"), 931.3225746154785));
        assert!(close(conv(100.0, "mbit", "mb"), 12.5));
        assert!(close(conv(1.0, "byte", "bits"), 8.0));
    }

    #[test]
    fn time() {
        assert!(close(conv(1.0, "day", "h"), 24.0));
        assert!(close(conv(2.0, "weeks", "days"), 14.0));
        assert!(close(conv(90.0, "min", "h"), 1.5));
        assert!(close(conv(1500.0, "ms", "s"), 1.5));
    }
}
