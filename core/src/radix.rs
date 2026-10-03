//! Number bases (ROADMAP 5.25): "255 in hex" = 0xFF, "0xff" = 255, "0b1010 in decimal", "1024 to binary",
//! "0o17 in hex". Integers only; the source can be any calculator expression ("2^16 - 1 in hex").
//! A bare literal ("0xff") converts to decimal and the other bases.

use crate::calc;

#[derive(Debug, Clone, Copy, PartialEq)]
enum Base {
    Bin,
    Oct,
    Dec,
    Hex,
}

/// (title, subtitle) pairs: "0xFF", "255 = 0xFF".
pub fn convert(query: &str) -> Vec<(String, String)> {
    let q = query.trim().to_lowercase();
    // "<source> in|to|as <base>"
    for sep in [" in ", " to ", " as "] {
        if let Some(at) = q.rfind(sep) {
            let (source, target) = (q[..at].trim(), q[at + sep.len()..].trim());
            if let Some(base) = base_word(target) {
                let Some(value) = integer(source) else { return Vec::new() };
                let title = format(value, base);
                return vec![(title.clone(), format!("{} = {title}", source_label(source, value)))];
            }
        }
    }
    // A bare literal in another base: show it in the others.
    if let Some((value, base)) = literal(&q) {
        return [Base::Dec, Base::Hex, Base::Bin]
            .into_iter()
            .filter(|b| *b != base)
            .take(2)
            .map(|b| {
                let title = format(value, b);
                (title.clone(), format!("{} = {title}", query.trim()))
            })
            .collect();
    }
    Vec::new()
}

fn base_word(word: &str) -> Option<Base> {
    match word {
        "hex" | "hexadecimal" | "base 16" | "base16" => Some(Base::Hex),
        "bin" | "binary" | "base 2" | "base2" => Some(Base::Bin),
        "oct" | "octal" | "base 8" | "base8" => Some(Base::Oct),
        "dec" | "decimal" | "base 10" | "base10" => Some(Base::Dec),
        _ => None,
    }
}

/// An integer from a literal ("0xff", "255") or a calculator expression ("2^16 - 1", "0xff + 1").
fn integer(text: &str) -> Option<i128> {
    if let Some((value, _)) = literal(text) {
        return Some(value);
    }
    let digits = text.strip_prefix('-').unwrap_or(text);
    if !digits.is_empty() && digits.len() <= 30 && digits.chars().all(|c| c.is_ascii_digit()) {
        return text.parse().ok();
    }
    let v = calc::eval(text)?;
    (v.fract() == 0.0 && v.abs() < 9.007_199_254_740_992e15).then_some(v as i128)
}

/// "0xff", "0b1010", "0o17" (and "-0xff"); not plain decimals.
fn literal(text: &str) -> Option<(i128, Base)> {
    let (negative, t) = match text.strip_prefix('-') {
        Some(rest) => (true, rest),
        None => (false, text),
    };
    let (base, digits, radix) = if let Some(d) = t.strip_prefix("0x") {
        (Base::Hex, d, 16)
    } else if let Some(d) = t.strip_prefix("0b") {
        (Base::Bin, d, 2)
    } else {
        (Base::Oct, t.strip_prefix("0o")?, 8)
    };
    let digits = digits.replace('_', "");
    if digits.is_empty() || digits.len() > 64 {
        return None;
    }
    let value = i128::from_str_radix(&digits, radix).ok()?;
    Some((if negative { -value } else { value }, base))
}

fn format(value: i128, base: Base) -> String {
    let sign = if value < 0 { "-" } else { "" };
    let v = value.unsigned_abs();
    match base {
        Base::Dec => format!("{value}"),
        Base::Hex => format!("{sign}0x{v:X}"),
        Base::Oct => format!("{sign}0o{v:o}"),
        // Binary in groups of four, as people read it ("0b1111_1111").
        Base::Bin => {
            let digits = format!("{v:b}");
            let pad = (4 - digits.len() % 4) % 4;
            let padded = format!("{}{digits}", "0".repeat(pad));
            let groups: Vec<&str> = padded.as_bytes().chunks(4).map(|c| std::str::from_utf8(c).unwrap_or("")).collect();
            format!("{sign}0b{}", groups.join("_"))
        }
    }
}

/// The left side as typed, or its value when it was an expression ("2^16 - 1" → "65535").
fn source_label(source: &str, value: i128) -> String {
    if literal(source).is_some() || source.parse::<i128>().is_ok() { source.to_string() } else { format!("{source} ({value})") }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn first(q: &str) -> Option<String> {
        convert(q).into_iter().next().map(|c| c.0)
    }

    #[test]
    fn to_and_from_bases() {
        assert_eq!(first("255 in hex").as_deref(), Some("0xFF"));
        assert_eq!(first("0xff in decimal").as_deref(), Some("255"));
        assert_eq!(first("10 to binary").as_deref(), Some("0b1010"));
        assert_eq!(first("255 to bin").as_deref(), Some("0b1111_1111"));
        assert_eq!(first("0o17 in hex").as_deref(), Some("0xF"));
        assert_eq!(first("2^16 - 1 in hex").as_deref(), Some("0xFFFF"));
        assert_eq!(first("-255 in hex").as_deref(), Some("-0xFF"));
        assert_eq!(convert("0xff").iter().map(|c| c.0.as_str()).collect::<Vec<_>>(), ["255", "0b1111_1111"]);
        assert_eq!(convert("0b1010")[0].1, "0b1010 = 10");
    }

    #[test]
    fn not_bases() {
        for q in ["255", "hex", "1.5 in hex", "abc in hex", "0x", "0xzz", "5 km in mi", "notepad"] {
            assert!(convert(q).is_empty(), "{q:?}");
        }
    }
}
