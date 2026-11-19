//! Calculator: + - * / ^ (and × ÷ x **), parentheses, unary minus, decimals, thousands commas,
//! functions (sqrt, sin, log, …), constants (pi, e, tau), degrees (30°) and percentages the way
//! people type them: "15% of 80" = 12, "200 + 10%" = 220, "200 - 10%" = 180, "10 % 3" = 1 (modulo).
//!
//! Only answers when the input is clearly arithmetic (a number or constant plus an operator or
//! function), so searches like "safari", "42", "2fa" or "e" never turn into results.

pub fn eval(input: &str) -> Option<f64> {
    eval_with(input, false)
}

/// `decimal_comma` (opt-in, for locales that write 1,5): a comma between digits is the decimal point, and a
/// no-break or narrow no-break space before three digits is a thousands separator ("1 000,5"). A point is still
/// a decimal point. Off, it's `eval`: commas only separate thousands.
pub fn eval_with(input: &str, decimal_comma: bool) -> Option<f64> {
    let tokens = tokenize(input, decimal_comma)?;
    let has_operand = tokens.iter().any(|t| matches!(t, Tok::Num(_)) || matches!(t, Tok::Ident(s) if constant(s).is_some()));
    let has_operator = tokens.iter().enumerate().any(|(i, t)| match t {
        Tok::Op(_) => i > 0 || !matches!(t, Tok::Op('-')),
        Tok::Percent | Tok::LParen | Tok::Degree => true,
        Tok::Ident(s) => function(s).is_some() || s == "of" || s == "mod",
        _ => false,
    });
    if !has_operand || !has_operator {
        return None;
    }
    let mut p = Parser { tokens: balance(tokens), pos: 0 };
    let value = p.expr()?.v;
    (p.pos == p.tokens.len() && value.is_finite()).then_some(value)
}

/// Forgives unbalanced parentheses the way people type them: a ")" with nothing open gets a "(" at the start
/// ("578-540)*2" is "(578-540)*2"), and a "(" left open is closed at the end ("2*(3+4" is "2*(3+4)").
fn balance(tokens: Vec<Tok>) -> Vec<Tok> {
    let (mut depth, mut missing_open) = (0usize, 0usize);
    for t in &tokens {
        match t {
            Tok::LParen => depth += 1,
            Tok::RParen if depth > 0 => depth -= 1,
            Tok::RParen => missing_open += 1,
            _ => {}
        }
    }
    let mut out = Vec::with_capacity(tokens.len() + missing_open + depth);
    out.extend(std::iter::repeat_n(Tok::LParen, missing_open));
    out.extend(tokens);
    out.extend(std::iter::repeat_n(Tok::RParen, depth));
    out
}

/// `format`, with a decimal comma when `decimal_comma` (no thousands separators either way).
pub fn format_with(value: f64, decimal_comma: bool) -> String {
    let text = format(value);
    if decimal_comma { text.replace('.', ",") } else { text }
}

pub fn format(value: f64) -> String {
    if value.fract() == 0.0 && value.abs() < 1e15 {
        format!("{}", value as i64)
    } else {
        let s = format!("{value:.10}");
        s.trim_end_matches('0').trim_end_matches('.').to_string()
    }
}

#[derive(Debug, Clone, PartialEq)]
enum Tok {
    Num(f64),
    Ident(String),
    Op(char), // + - * / ^
    Percent,
    Degree,
    LParen,
    RParen,
}

fn tokenize(input: &str, decimal_comma: bool) -> Option<Vec<Tok>> {
    let chars: Vec<char> = input.trim().chars().collect();
    let mut out = Vec::new();
    let mut i = 0;
    while i < chars.len() {
        let c = chars[i];
        match c {
            ' ' | '\t' => i += 1,
            // 0xFF, 0b1010, 0o17 (radix.rs converts between bases; here they are just numbers).
            '0' if matches!(chars.get(i + 1), Some('x' | 'X' | 'b' | 'B' | 'o' | 'O')) && chars.get(i + 2).is_some_and(|c| c.is_ascii_hexdigit()) => {
                let radix = match chars[i + 1].to_ascii_lowercase() {
                    'x' => 16,
                    'b' => 2,
                    _ => 8,
                };
                let start = i + 2;
                i = start;
                while i < chars.len() && (chars[i].is_ascii_alphanumeric() || chars[i] == '_') {
                    i += 1;
                }
                let digits: String = chars[start..i].iter().filter(|&&c| c != '_').collect();
                out.push(Tok::Num(i64::from_str_radix(&digits, radix).ok()? as f64));
            }
            '0'..='9' | '.' if !decimal_comma => {
                let start = i;
                while i < chars.len() && (chars[i].is_ascii_digit() || chars[i] == '.' || (chars[i] == ',' && i + 3 < chars.len() + 1 && is_thousands(&chars, i))) {
                    i += 1;
                }
                let text: String = chars[start..i].iter().filter(|&&c| c != ',').collect();
                out.push(Tok::Num(text.parse().ok()?));
            }
            '0'..='9' | '.' | ',' if decimal_comma => {
                // Decimal comma: "1,5" is 1.5; "1 000,5" (no-break spaces) is 1000.5; "1.5" still works.
                let mut text = String::new();
                while i < chars.len() {
                    let d = chars[i];
                    if d.is_ascii_digit() || d == '.' {
                        text.push(d);
                    } else if d == ',' && chars.get(i + 1).is_some_and(|n| n.is_ascii_digit()) {
                        text.push('.');
                    } else if matches!(d, '\u{a0}' | '\u{202f}') && is_thousands(&chars, i) {
                        // a thousands separator: skipped
                    } else {
                        break;
                    }
                    i += 1;
                }
                if text.is_empty() || text == "." {
                    return None;
                }
                out.push(Tok::Num(text.parse().ok()?));
            }
            '+' | '-' | '/' | '^' => {
                out.push(Tok::Op(c));
                i += 1;
            }
            '*' => {
                if chars.get(i + 1) == Some(&'*') {
                    out.push(Tok::Op('^'));
                    i += 2;
                } else {
                    out.push(Tok::Op('*'));
                    i += 1;
                }
            }
            '×' | '·' => {
                out.push(Tok::Op('*'));
                i += 1;
            }
            '÷' => {
                out.push(Tok::Op('/'));
                i += 1;
            }
            '%' => {
                out.push(Tok::Percent);
                i += 1;
            }
            '°' => {
                out.push(Tok::Degree);
                i += 1;
            }
            '(' => {
                out.push(Tok::LParen);
                i += 1;
            }
            ')' => {
                out.push(Tok::RParen);
                i += 1;
            }
            'π' => {
                out.push(Tok::Ident("pi".into()));
                i += 1;
            }
            c if c.is_alphabetic() => {
                let start = i;
                while i < chars.len() && chars[i].is_alphanumeric() {
                    i += 1;
                }
                let word: String = chars[start..i].iter().collect::<String>().to_lowercase();
                // "3x4" / "3 x 4": x between two operands means multiply.
                if word == "x" && matches!(out.last(), Some(Tok::Num(_) | Tok::RParen)) {
                    out.push(Tok::Op('*'));
                } else if word.starts_with('x') && word[1..].chars().all(|c| c.is_ascii_digit()) && !word[1..].is_empty() && matches!(out.last(), Some(Tok::Num(_) | Tok::RParen)) {
                    out.push(Tok::Op('*'));
                    out.push(Tok::Num(word[1..].parse().ok()?));
                } else if constant(&word).is_some() || function(&word).is_some() || word == "of" || word == "mod" || word == "deg" {
                    out.push(if word == "deg" { Tok::Degree } else { Tok::Ident(word) });
                } else {
                    return None; // any other word: not arithmetic
                }
            }
            _ => return None,
        }
    }
    Some(out)
}

/// A comma at `i` is a thousands separator when exactly three digits follow and a digit precedes.
fn is_thousands(chars: &[char], i: usize) -> bool {
    i > 0 && chars[i - 1].is_ascii_digit()
        && chars.get(i + 1..i + 4).is_some_and(|d| d.iter().all(|c| c.is_ascii_digit()))
        && !chars.get(i + 4).is_some_and(|c| c.is_ascii_digit())
}

fn constant(name: &str) -> Option<f64> {
    match name {
        "pi" => Some(std::f64::consts::PI),
        "tau" => Some(std::f64::consts::TAU),
        "e" => Some(std::f64::consts::E),
        _ => None,
    }
}

fn function(name: &str) -> Option<fn(f64) -> f64> {
    Some(match name {
        "sqrt" => f64::sqrt,
        "cbrt" => f64::cbrt,
        "sin" => f64::sin,
        "cos" => f64::cos,
        "tan" => f64::tan,
        "asin" => f64::asin,
        "acos" => f64::acos,
        "atan" => f64::atan,
        "sinh" => f64::sinh,
        "cosh" => f64::cosh,
        "tanh" => f64::tanh,
        "asinh" => f64::asinh,
        "acosh" => f64::acosh,
        "atanh" => f64::atanh,
        "ln" => f64::ln,
        "log" => f64::log10,
        "log2" => f64::log2,
        "exp" => f64::exp,
        "abs" => f64::abs,
        "round" => f64::round,
        "floor" => f64::floor,
        "ceil" => f64::ceil,
        _ => return None,
    })
}

/// A value, and whether it is a bare percentage (so "200 + 10%" can mean +10% of 200).
#[derive(Clone, Copy)]
struct Val {
    v: f64,
    pct: bool,
}

impl Val {
    fn plain(v: f64) -> Self {
        Val { v, pct: false }
    }
}

struct Parser {
    tokens: Vec<Tok>,
    pos: usize,
}

impl Parser {
    fn peek(&self) -> Option<&Tok> {
        self.tokens.get(self.pos)
    }

    fn eat(&mut self, t: &Tok) -> bool {
        if self.peek() == Some(t) {
            self.pos += 1;
            true
        } else {
            false
        }
    }

    fn expr(&mut self) -> Option<Val> {
        let mut value = self.term()?;
        while let Some(Tok::Op(c @ ('+' | '-'))) = self.peek() {
            let op = *c;
            self.pos += 1;
            let rhs = self.term()?;
            let delta = if rhs.pct { value.v * rhs.v } else { rhs.v };
            value = Val::plain(if op == '+' { value.v + delta } else { value.v - delta });
        }
        Some(value)
    }

    fn term(&mut self) -> Option<Val> {
        let mut value = self.unary()?;
        loop {
            match self.peek() {
                Some(Tok::Op('*')) => {
                    self.pos += 1;
                    value = Val::plain(value.v * self.unary()?.v);
                }
                Some(Tok::Op('/')) => {
                    self.pos += 1;
                    value = Val::plain(value.v / self.unary()?.v);
                }
                Some(Tok::Ident(w)) if w == "mod" => {
                    self.pos += 1;
                    value = Val::plain(value.v % self.unary()?.v);
                }
                // "10 % 3": a % followed by an operand is modulo.
                Some(Tok::Percent) if self.starts_operand(self.pos + 1) => {
                    self.pos += 1;
                    value = Val::plain(value.v % self.unary()?.v);
                }
                _ => break,
            }
        }
        Some(value)
    }

    fn starts_operand(&self, at: usize) -> bool {
        match self.tokens.get(at) {
            Some(Tok::Num(_) | Tok::LParen) => true,
            Some(Tok::Ident(w)) => constant(w).is_some() || function(w).is_some(),
            _ => false,
        }
    }

    fn unary(&mut self) -> Option<Val> {
        if self.eat(&Tok::Op('-')) {
            let v = self.unary()?;
            return Some(Val { v: -v.v, pct: v.pct });
        }
        if self.eat(&Tok::Op('+')) {
            return self.unary();
        }
        self.power()
    }

    fn power(&mut self) -> Option<Val> {
        let base = self.postfix()?;
        if self.eat(&Tok::Op('^')) {
            let exponent = self.unary()?; // right-associative
            return Some(Val::plain(base.v.powf(exponent.v)));
        }
        Some(base)
    }

    fn postfix(&mut self) -> Option<Val> {
        let mut value = self.atom()?;
        if self.eat(&Tok::Degree) {
            value = Val::plain(value.v.to_radians());
        }
        if self.peek() == Some(&Tok::Percent) && !self.starts_operand(self.pos + 1) {
            self.pos += 1;
            value = Val { v: value.v / 100.0, pct: true };
            if matches!(self.peek(), Some(Tok::Ident(w)) if w == "of") {
                self.pos += 1;
                value = Val::plain(value.v * self.unary()?.v);
            }
        }
        Some(value)
    }

    fn atom(&mut self) -> Option<Val> {
        match self.peek()?.clone() {
            Tok::Num(n) => {
                self.pos += 1;
                Some(Val::plain(n))
            }
            Tok::LParen => {
                self.pos += 1;
                let v = self.expr()?;
                self.eat(&Tok::RParen).then_some(v)
            }
            Tok::Ident(w) => {
                self.pos += 1;
                if let Some(c) = constant(&w) {
                    return Some(Val::plain(c));
                }
                let f = function(&w)?;
                // "sqrt(2)" or "sqrt 2".
                let arg = self.postfix()?;
                Some(Val::plain(f(arg.v)))
            }
            _ => None,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn close(a: Option<f64>, b: f64) -> bool {
        a.is_some_and(|a| (a - b).abs() < 1e-9)
    }

    #[test]
    fn basics() {
        assert_eq!(eval("2+3*4"), Some(14.0));
        assert_eq!(eval("2^3^2"), Some(512.0));
        assert_eq!(eval("-(1.5+0.5)*3"), Some(-6.0));
        assert_eq!(eval("1,000*2"), Some(2000.0));
        assert_eq!(eval("2 ** 10"), Some(1024.0));
        assert_eq!(eval("3 × 4 ÷ 2"), Some(6.0));
        assert_eq!(eval("3x4"), Some(12.0));
        assert_eq!(eval("3 x 4"), Some(12.0));
        assert_eq!(format(0.1 + 0.2), "0.3");
    }

    #[test]
    fn unbalanced_parentheses_are_forgiven() {
        assert_eq!(eval("578-540)*2"), Some(76.0));
        assert_eq!(eval("(578-540)*2"), Some(76.0));
        assert_eq!(eval("2*(3+4"), Some(14.0));
        assert_eq!(eval("5)"), None); // still needs an operator
    }

    #[test]
    fn percentages_and_modulo() {
        assert_eq!(eval("15% of 80"), Some(12.0));
        assert!(close(eval("200 + 10%"), 220.0));
        assert!(close(eval("200 - 10%"), 180.0));
        assert!(close(eval("200 * 10%"), 20.0));
        assert_eq!(eval("15%"), Some(0.15));
        assert_eq!(eval("10 % 3"), Some(1.0));
        assert_eq!(eval("10 mod 4"), Some(2.0));
    }

    #[test]
    fn functions_and_constants() {
        assert!(close(eval("sqrt(16)"), 4.0));
        assert!(close(eval("sqrt 2 * sqrt 2"), 2.0));
        assert!(close(eval("sin(30°)"), 0.5));
        assert!(close(eval("cos(pi)"), -1.0));
        assert!(close(eval("2*π"), 2.0 * std::f64::consts::PI));
        assert!(close(eval("log(1000)"), 3.0));
        assert!(close(eval("ln(e)"), 1.0));
        assert!(close(eval("round(2.6) + floor(1.9)"), 4.0));
        assert!(close(eval("sinh(0) + cosh(0)"), 1.0));
        assert!(close(eval("tanh(1)"), 1f64.tanh()));
        assert!(close(eval("asinh(sinh(2))"), 2.0));
    }

    #[test]
    fn radix_literals() {
        assert_eq!(eval("0xff + 1"), Some(256.0));
        assert_eq!(eval("0b1010 * 2"), Some(20.0));
        assert_eq!(eval("0o17 - 0x0F"), Some(0.0));
        assert_eq!(eval("0xff"), None); // a bare literal is the radix converter's
        assert_eq!(eval("0xzz + 1"), None);
    }

    #[test]
    fn decimal_comma_is_opt_in() {
        // Off (the default, and the Mac): unchanged.
        assert_eq!(eval("1,5 + 2"), None);
        assert_eq!(eval("1,000*2"), Some(2000.0));
        assert_eq!(format(3.5), "3.5");
        // On: a comma between digits is the decimal point.
        assert_eq!(eval_with("1,5 + 2", true), Some(3.5));
        assert_eq!(eval_with("2 x 1,25", true), Some(2.5));
        assert_eq!(eval_with("1.5 + 1,5", true), Some(3.0));
        assert_eq!(eval_with("1\u{a0}000,5 * 2", true), Some(2001.0));
        assert_eq!(eval_with("10\u{202f}000 / 4", true), Some(2500.0));
        assert!(close(eval_with("15% of 80,5", true), 12.075));
        assert_eq!(eval_with("1,2,3 + 1", true), None);
        assert_eq!(eval_with("1, + 2", true), None);
        assert_eq!(eval_with("2+3*4", true), Some(14.0));
        assert_eq!(format_with(3.5, true), "3,5");
        assert_eq!(format_with(14.0, true), "14");
        assert_eq!(format_with(3.5, false), "3.5");
        for q in ["safari", "42", "4,5", "e", "1password"] {
            assert_eq!(eval_with(q, true), None, "{q:?} should not be a calculation");
        }
    }

    #[test]
    fn not_arithmetic() {
        for q in ["safari", "42", "e", "pi", "2fa", "vs code", "4k", "1password", "e-mail", "google.com", "x", "sin", "10m", "7zip", "", "-"] {
            assert_eq!(eval(q), None, "{q:?} should not be a calculation");
        }
    }
}
