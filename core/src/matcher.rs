//! fzf-v2-style fuzzy scorer: a subsequence prefilter, then a small DP that
//! rewards word starts and consecutive runs and penalises gaps.

const SCORE_MATCH: i32 = 16;
const BONUS_BOUNDARY: i32 = 8;
const BONUS_FIRST_CHAR: i32 = 8;
const BONUS_CONSECUTIVE: i32 = 5;
const PENALTY_GAP_START: i32 = 3;
const PENALTY_GAP_EXTEND: i32 = 1;
const NEG: i32 = i32::MIN / 4;

thread_local! {
    /// The DP's two rows, reused: a query scores thousands of items, and allocating twice for each showed up.
    static ROWS: std::cell::RefCell<(Vec<i32>, Vec<i32>)> = const { std::cell::RefCell::new((Vec::new(), Vec::new())) };
}

pub struct Prepared {
    lower: Vec<char>,
    bonus: Vec<i32>,
}

impl Prepared {
    pub fn new(text: &str) -> Self {
        let chars: Vec<char> = text.chars().collect();
        let mut lower = Vec::with_capacity(chars.len());
        let mut bonus = Vec::with_capacity(chars.len());
        for (i, &c) in chars.iter().enumerate() {
            lower.push(c.to_lowercase().next().unwrap_or(c));
            let b = if i == 0 {
                BONUS_BOUNDARY + BONUS_FIRST_CHAR
            } else {
                let prev = chars[i - 1];
                let boundary = (!prev.is_alphanumeric() && c.is_alphanumeric()) || (prev.is_lowercase() && c.is_uppercase()) || (prev.is_alphabetic() && c.is_numeric());
                if boundary {
                    BONUS_BOUNDARY
                } else {
                    0
                }
            };
            bonus.push(b);
        }
        Prepared { lower, bonus }
    }
}

pub struct Query {
    chars: Vec<char>,
}

impl Query {
    pub fn new(text: &str) -> Self {
        Query { chars: text.chars().filter(|c| !c.is_whitespace()).flat_map(char::to_lowercase).collect() }
    }
}

pub fn score(query: &Query, text: &Prepared) -> Option<i32> {
    let q = &query.chars;
    let t = &text.lower;
    let (m, n) = (q.len(), t.len());
    if m == 0 || m > n {
        return None;
    }
    // Prefilter: q must be a subsequence of t. Rejects most items in O(n).
    let mut qi = 0;
    for &c in t {
        if c == q[qi] {
            qi += 1;
            if qi == m {
                break;
            }
        }
    }
    if qi < m {
        return None;
    }
    // The first query letter has to start a word ("saf" must not match "aSk About Front"),
    // unless the query appears as one contiguous run ("fari" in Safari).
    let contiguous = t.windows(m).any(|w| w == q.as_slice());

    ROWS.with_borrow_mut(|(prev, cur)| {
        prev.clear();
        prev.resize(n, NEG);
        cur.clear();
        cur.resize(n, NEG);
        fill(q, text, contiguous, prev, cur)
    })
}

/// The DP itself; `prev` and `cur` hold `text.lower.len()` cells each.
fn fill(q: &[char], text: &Prepared, contiguous: bool, prev: &mut Vec<i32>, cur: &mut Vec<i32>) -> Option<i32> {
    let t = &text.lower;
    let n = t.len();
    for (i, &qc) in q.iter().enumerate() {
        let mut gapped = NEG; // best prev[k] - gap penalty, for k <= j - 2
        for j in 0..n {
            if i > 0 && j >= 2 {
                gapped = (gapped - PENALTY_GAP_EXTEND).max(prev[j - 2] - PENALTY_GAP_START);
            }
            cur[j] = if t[j] != qc {
                NEG
            } else if i == 0 {
                if !contiguous && text.bonus[j] == 0 {
                    NEG
                } else {
                    SCORE_MATCH + text.bonus[j]
                }
            } else if j == 0 {
                NEG
            } else {
                let consecutive = prev[j - 1] + BONUS_CONSECUTIVE;
                let from = consecutive.max(gapped);
                if from <= NEG / 2 {
                    NEG
                } else {
                    from + SCORE_MATCH + text.bonus[j]
                }
            };
        }
        std::mem::swap(prev, cur);
    }
    let best = prev.iter().copied().max().unwrap_or(NEG);
    (best > NEG / 2).then_some(best)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn s(q: &str, t: &str) -> Option<i32> {
        score(&Query::new(q), &Prepared::new(t))
    }

    #[test]
    fn ordering() {
        assert!(s("vsc", "Visual Studio Code") > s("vsc", "Invisible Scroll Control"));
        assert!(s("term", "Terminal") > s("term", "Microsoft Teams Remote"));
        assert!(s("xyz", "Safari").is_none());
        assert!(s("ss", "System Settings") > s("ss", "Messages"));
    }

    #[test]
    fn first_letter_starts_a_word() {
        assert!(s("saf", "Ask AI About Front Window").is_none());
        assert!(s("saf", "Safari").is_some());
        assert!(s("fari", "Safari").is_some()); // contiguous inside a word is fine
        assert!(s("sfr", "Safari").is_some());
        assert!(s("code", "Visual Studio Code").is_some());
        assert!(s("shop", "Photoshop").is_some());
    }
}
