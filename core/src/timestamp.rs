//! Unix timestamps (ROADMAP 5.25), in UTC (the core has no time zones; the answer says so):
//!   "1700000000"              → 2023-11-14 22:13:20 UTC (seconds, 9-10 digits; 13 digits = milliseconds)
//!   "1700000000 to date"       → the same
//!   "now in unix", "unix time" → the current timestamp
//!   "2023-11-14 to unix", "2023-11-14 22:13:20 in unix" → 1700000000
//! Bare numbers only count between 2001-09-09 (1e9 s) and 2100, so "42" or a phone number never turn into dates.

use std::time::{SystemTime, UNIX_EPOCH};

const MIN: i64 = 1_000_000_000; // 2001-09-09
const MAX: i64 = 4_102_444_800; // 2100-01-01

/// (title, subtitle) pairs.
pub fn convert(query: &str) -> Vec<(String, String)> {
    convert_at(query, now())
}

fn now() -> i64 {
    SystemTime::now().duration_since(UNIX_EPOCH).map_or(0, |d| d.as_secs() as i64)
}

pub(crate) fn convert_at(query: &str, now: i64) -> Vec<(String, String)> {
    let q = query.trim().to_lowercase();
    if matches!(q.as_str(), "now in unix" | "now to unix" | "unix time" | "unix now" | "timestamp" | "unix timestamp" | "epoch" | "now in epoch") {
        return vec![(now.to_string(), format!("Now = {now} (Unix time, seconds)"))];
    }
    for sep in [" to ", " in ", " as "] {
        if let Some(at) = q.rfind(sep) {
            let (source, target) = (q[..at].trim(), q[at + sep.len()..].trim());
            match target {
                "unix" | "unix time" | "timestamp" | "epoch" => {
                    if let Some(t) = parse_date(source) {
                        return vec![(t.to_string(), format!("{} UTC = {t} (Unix time)", format_utc(t)))];
                    }
                }
                "date" | "utc" | "iso" | "time" => {
                    if let Some(t) = seconds(source, true) {
                        return vec![(format_utc(t) + " UTC", format!("{source} (Unix time) = {} UTC", format_utc(t)))];
                    }
                }
                _ => {}
            }
        }
    }
    // A bare timestamp.
    if let Some(t) = seconds(&q, false) {
        return vec![(format_utc(t) + " UTC", format!("{q} (Unix time) = {} UTC", format_utc(t)))];
    }
    Vec::new()
}

/// Seconds since the epoch from 9-10 digits (seconds) or 13 digits (milliseconds); `any` accepts every value.
fn seconds(text: &str, any: bool) -> Option<i64> {
    if text.is_empty() || !text.chars().all(|c| c.is_ascii_digit()) {
        return None;
    }
    let n: i64 = text.parse().ok()?;
    let t = if text.len() == 13 { n / 1000 } else { n };
    if any { return (0..MAX * 10).contains(&t).then_some(t) }
    (matches!(text.len(), 9 | 10 | 13) && (MIN..MAX).contains(&t)).then_some(t)
}

/// "YYYY-MM-DD" with an optional "HH:MM[:SS]" (or "T"), in UTC.
fn parse_date(text: &str) -> Option<i64> {
    let (date, time) = match text.split_once([' ', 't']) {
        Some((d, t)) => (d, t.trim_end_matches('z')),
        None => (text, ""),
    };
    let mut d = date.split('-');
    let (y, m, day): (i64, i64, i64) = (d.next()?.parse().ok()?, d.next()?.parse().ok()?, d.next()?.parse().ok()?);
    if d.next().is_some() || !(1..=12).contains(&m) || !(1..=31).contains(&day) || !(1970..=9999).contains(&y) {
        return None;
    }
    let mut secs = 0;
    if !time.is_empty() {
        let parts: Vec<i64> = time.split(':').map(|p| p.parse().ok()).collect::<Option<_>>()?;
        if parts.len() < 2 || parts.len() > 3 || parts[0] > 23 || parts[1] > 59 || parts.get(2).is_some_and(|s| *s > 59) {
            return None;
        }
        secs = parts[0] * 3600 + parts[1] * 60 + parts.get(2).copied().unwrap_or(0);
    }
    Some(days_from_civil(y, m, day) * 86400 + secs)
}

/// "2023-11-14 22:13:20".
fn format_utc(t: i64) -> String {
    let (days, rem) = (t.div_euclid(86400), t.rem_euclid(86400));
    let (y, m, d) = civil_from_days(days);
    format!("{y:04}-{m:02}-{d:02} {:02}:{:02}:{:02}", rem / 3600, rem % 3600 / 60, rem % 60)
}

// Howard Hinnant's civil-date algorithms (public domain): days since 1970-01-01 <-> (year, month, day).
fn days_from_civil(y: i64, m: i64, d: i64) -> i64 {
    let y = if m <= 2 { y - 1 } else { y };
    let era = y.div_euclid(400);
    let yoe = y - era * 400;
    let doy = (153 * (if m > 2 { m - 3 } else { m + 9 }) + 2) / 5 + d - 1;
    let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    era * 146_097 + doe - 719_468
}

fn civil_from_days(z: i64) -> (i64, i64, i64) {
    let z = z + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = doy - (153 * mp + 2) / 5 + 1;
    let m = if mp < 10 { mp + 3 } else { mp - 9 };
    (yoe + era * 400 + i64::from(m <= 2), m, d)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn first(q: &str) -> Option<String> {
        convert_at(q, 1_700_000_000).into_iter().next().map(|c| c.0)
    }

    #[test]
    fn timestamps() {
        assert_eq!(first("1700000000").as_deref(), Some("2023-11-14 22:13:20 UTC"));
        assert_eq!(first("1700000000000").as_deref(), Some("2023-11-14 22:13:20 UTC"));
        assert_eq!(first("0 to date").as_deref(), Some("1970-01-01 00:00:00 UTC"));
        assert_eq!(first("2023-11-14 22:13:20 to unix").as_deref(), Some("1700000000"));
        assert_eq!(first("2000-02-29 in unix").as_deref(), Some("951782400"));
        assert_eq!(first("now in unix").as_deref(), Some("1700000000"));
        assert_eq!(format_utc(days_from_civil(2024, 2, 29) * 86400), "2024-02-29 00:00:00");
    }

    #[test]
    fn not_timestamps() {
        for q in ["42", "123456", "5551234567", "99999999999", "2023-13-01 to unix", "notepad", "2023-11-14", "now"] {
            assert!(convert_at(q, 1_700_000_000).is_empty(), "{q:?}");
        }
    }
}
