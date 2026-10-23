//! Launcher spike core: ranking, !bangs, calculator, unit/currency conversion and URL
//! detection behind a C ABI.
//! Platform providers (apps, settings panes) live in the native shell and push items in.

use std::collections::{HashMap, HashSet};
use std::ffi::{c_char, CStr, CString};
use std::time::{SystemTime, UNIX_EPOCH};

pub mod calc;
pub mod convert;
pub mod matcher;
pub mod radix;
pub mod timestamp;

pub const KIND_APP: u8 = 0;
pub const KIND_SETTING: u8 = 1;
pub const KIND_BANG: u8 = 2;
pub const KIND_URL: u8 = 3;
pub const KIND_CALC: u8 = 4;
pub const KIND_WEB: u8 = 5;
pub const KIND_CONVERT: u8 = 6;
/// An option inside a System Settings pane ("Show inline predictive text"): below panes, apps and commands.
pub const KIND_SETTING_OPTION: u8 = 7;

struct Item {
    kind: u8,
    title: String,
    subtitle: String,
    action: String,
    title_m: matcher::Prepared,
    keywords_m: Option<matcher::Prepared>,
    /// A setting option's keywords are matched word by word instead: System Settings' search words run to hundreds of
    /// characters (every keyboard language), and almost any query is a subsequence of them.
    keyword_words: Vec<String>,
    /// The subtitle in lower case when the title is a symbol with no letters (an emoji): the item's name, ranked by
    /// `name_tier` instead of the title's tiers.
    name: Option<String>,
}

struct Bang {
    name: String,
    url: String,
    rank: u32,
}

#[derive(Default)]
pub struct Core {
    items: Vec<Item>,
    bangs: Vec<Bang>,
    // trigger -> bang index, plus a sorted list for prefix completion.
    triggers: HashMap<String, usize>,
    sorted_triggers: Vec<(String, usize)>,
    frecency: HashMap<String, (f64, f64)>,
    /// Learned abbreviations (Quicksilver-style): typed query → action → times chosen.
    learned: HashMap<String, HashMap<String, u32>>,
    /// User-set aliases (Settings → Commands): exact alias → action, always ranked first.
    aliases: HashMap<String, String>,
    /// Actions kept in the index but never returned (commands switched off in Settings → Extensions),
    /// so switching one on or off doesn't rebuild the index.
    hidden: HashSet<String>,
    converter: convert::Converter,
    /// Opt-in (`lc_set_decimal_comma`): calculator input and answers with a decimal comma ("1,5 + 2" = "3,5").
    /// Off by default, so the Mac, which never sets it, is unchanged.
    decimal_comma: bool,
}

#[derive(Debug, Clone)]
pub struct Hit {
    pub kind: u8,
    pub title: String,
    pub subtitle: String,
    pub action: String,
    pub score: i32,
}

const HALF_LIFE_SECS: f64 = 3.0 * 24.0 * 3600.0;

fn now() -> f64 {
    SystemTime::now().duration_since(UNIX_EPOCH).map(|d| d.as_secs_f64()).unwrap_or(0.0)
}

fn kind_weight(kind: u8) -> i32 {
    match kind {
        KIND_APP => 20,
        KIND_SETTING => 15,
        // A full tier down: an exact option title ("Microphone") stays below a command matching mid-title
        // ("Toggle Microphone Mute").
        KIND_SETTING_OPTION => -300,
        _ => 0,
    }
}

impl Core {
    pub fn add_item(&mut self, kind: u8, title: &str, subtitle: &str, action: &str, keywords: &str) {
        self.items.push(Item {
            kind,
            title: title.to_string(),
            subtitle: subtitle.to_string(),
            action: action.to_string(),
            title_m: matcher::Prepared::new(title),
            keywords_m: (!keywords.is_empty() && kind != KIND_SETTING_OPTION).then(|| matcher::Prepared::new(keywords)),
            keyword_words: if kind == KIND_SETTING_OPTION { words_of(&format!("{title} {keywords}")) } else { Vec::new() },
            name: (!title.chars().any(char::is_alphanumeric) && !subtitle.is_empty()).then(|| subtitle.to_lowercase()),
        });
    }

    pub fn add_bang(&mut self, triggers: &[&str], name: &str, url: &str, rank: u32) {
        let index = self.bangs.len();
        self.bangs.push(Bang { name: name.to_string(), url: url.to_string(), rank });
        for trigger in triggers {
            let t = trigger.to_lowercase();
            // Keep the most popular bang when two sources share a trigger.
            let keep = match self.triggers.get(&t) {
                Some(&old) => self.bangs[old].rank < rank,
                None => true,
            };
            if keep {
                self.triggers.insert(t, index);
            }
        }
        let keywords = triggers.iter().map(|t| format!("!{t}")).collect::<Vec<_>>().join(" ");
        let first = triggers.first().copied().unwrap_or("");
        self.add_item(KIND_BANG, name, &format!("!{first}"), &format!("bang:{first}"), &keywords);
    }

    /// Call once after loading bangs.
    pub fn finish_loading(&mut self) {
        self.sorted_triggers = self.triggers.iter().map(|(t, &i)| (t.clone(), i)).collect();
        self.sorted_triggers.sort();
    }

    pub fn record_launch(&mut self, action: &str) {
        let t = now();
        let entry = self.frecency.entry(action.to_string()).or_insert((0.0, t));
        entry.0 = decayed(entry.0, entry.1, t) + 1.0;
        entry.1 = t;
    }

    /// `rates` are units of each currency per one `base` (ECB: base EUR, USD=1.08).
    /// An empty list unloads them; units keep converting either way.
    pub fn set_rates(&mut self, base: &str, date: &str, rates: &[(String, f64)]) {
        self.converter.set_rates(base, date, rates);
    }

    /// Target for money queries with no explicit target ("$100"). Defaults to CAD.
    pub fn set_default_currency(&mut self, code: &str) {
        self.converter.set_default_currency(code);
    }

    /// Calculator rows read and write a decimal comma (locales such as fr-FR, de-DE). Off by default.
    pub fn set_decimal_comma(&mut self, on: bool) {
        self.decimal_comma = on;
    }

    pub fn set_alias(&mut self, alias: &str, action: &str) {
        let a = alias.trim().to_lowercase();
        if !a.is_empty() {
            self.aliases.insert(a, action.to_string());
        }
    }

    pub fn clear_aliases(&mut self) {
        self.aliases.clear();
    }

    pub fn set_hidden(&mut self, actions: &[&str]) {
        self.hidden = actions.iter().filter(|a| !a.is_empty()).map(|a| a.to_string()).collect();
    }

    /// Remembers that `query` led to `action`: after two picks the same query ranks it first.
    pub fn record_choice(&mut self, query: &str, action: &str) {
        let key = learn_key(query);
        if key.is_empty() || key.contains(['\t', '\n']) || action.contains(['\t', '\n']) {
            return;
        }
        *self.learned.entry(key).or_default().entry(action.to_string()).or_insert(0) += 1;
        self.record_launch(action);
    }

    /// Launch history as text, one `action\tcount\tlast` line per entry, for the shell to persist.
    /// Entries that have decayed to nothing are dropped.
    pub fn export_frecency(&self) -> String {
        let t = now();
        let mut out = String::new();
        for (action, &(count, last)) in &self.frecency {
            if decayed(count, last, t) < 0.01 || action.contains(['\t', '\n']) {
                continue;
            }
            out.push_str(&format!("{action}\t{count}\t{last}\n"));
        }
        for (query, choices) in &self.learned {
            for (action, count) in choices {
                out.push_str(&format!("q\t{query}\t{action}\t{count}\n"));
            }
        }
        out
    }

    /// Restores history written by `export_frecency`; malformed lines are skipped.
    pub fn import_frecency(&mut self, text: &str) {
        for line in text.lines() {
            if let Some(rest) = line.strip_prefix("q\t") {
                let f: Vec<&str> = rest.split('\t').collect();
                if let [query, action, count] = f[..] {
                    if let Ok(count) = count.parse::<u32>() {
                        self.learned.entry(query.to_string()).or_default().insert(action.to_string(), count);
                    }
                }
                continue;
            }
            let mut f = line.split('\t');
            let (Some(action), Some(count), Some(last)) = (f.next(), f.next(), f.next()) else { continue };
            let (Ok(count), Ok(last)) = (count.parse::<f64>(), last.parse::<f64>()) else { continue };
            if !action.is_empty() && count.is_finite() && last.is_finite() {
                self.frecency.insert(action.to_string(), (count, last));
            }
        }
    }

    fn frecency_bonus(&self, action: &str, t: f64) -> i32 {
        // Tie-breaker only: capped well below the gap between match tiers.
        self.frecency.get(action).map_or(0, |&(count, last)| (decayed(count, last, t) * 6.0).min(30.0) as i32)
    }

    pub fn query(&self, raw: &str, limit: usize) -> Vec<Hit> {
        let query = raw.trim();
        let mut hits = Vec::new();
        if query.is_empty() {
            return hits;
        }
        if let Some(hit) = self.bang_hit(query) {
            hits.push(hit);
        }
        if let Some(hit) = url_hit(query) {
            hits.push(hit);
        }
        if let Some(value) = calc::eval_with(query, self.decimal_comma) {
            let text = calc::format_with(value, self.decimal_comma);
            hits.push(Hit { kind: KIND_CALC, title: text.clone(), subtitle: format!("= {query}"), action: format!("copy:{text}"), score: i32::MAX - 2 });
        }
        for c in self.converter.convert(query) {
            hits.push(Hit { kind: KIND_CONVERT, action: format!("copy:{}", c.title), title: c.title, subtitle: c.subtitle, score: i32::MAX - 2 });
        }
        // Number bases and Unix timestamps: cheap prefix and digit checks first, so ordinary queries cost nothing.
        if query.bytes().any(|b| b.is_ascii_digit()) || query.contains("unix") || query.contains("epoch") || query.contains("timestamp") {
            for (title, subtitle) in radix::convert(query).into_iter().chain(timestamp::convert(query)) {
                hits.push(Hit { kind: KIND_CONVERT, action: format!("copy:{title}"), title, subtitle, score: i32::MAX - 2 });
            }
        }
        if query.starts_with('!') && !query.contains(' ') {
            hits.extend(self.bang_completions(&query[1..].to_lowercase(), 8));
        }

        let q = matcher::Query::new(query);
        let t = now();
        let mut ranked: Vec<(i32, usize)> = Vec::with_capacity(64);
        // "!" alone matches every bang equally: the popular ones above are the answer, so the 13k aren't scored.
        let bang_query = query.starts_with('!') && query.len() > 1;
        // Per query, not per item: the lower-cased query, the action it is an alias of, and what it has been taught.
        let lower = query.to_lowercase();
        let lower_len = lower.chars().count();
        let alias_target = self.aliases.get(&lower);
        let learned = self.learned.get(&learn_key(query));
        let learned_best = learned.and_then(|choices| choices.values().copied().max()).unwrap_or(0);
        for (index, item) in self.items.iter().enumerate() {
            if item.kind == KIND_BANG && !bang_query {
                continue;
            }
            let title_score = matcher::score(&q, &item.title_m);
            let keyword_score = match &item.keywords_m {
                Some(k) => matcher::score(&q, k).map(|s| s - 8),
                None => word_score(&lower, &item.keyword_words),
            };
            let alias = if alias_target.is_some_and(|a| *a == item.action) { 5000 } else { 0 };
            let Some(base) = title_score.max(keyword_score).or((alias > 0).then_some(0)) else { continue };
            if !self.hidden.is_empty() && self.hidden.contains(&item.action) {
                continue;
            }
            let taught = match learned.and_then(|choices| choices.get(&item.action)) {
                // Once taught (2+ picks, and the most-picked for this query), outrank every match tier.
                Some(&count) if count >= 2 && count == learned_best => 1000 + count.min(50) as i32,
                Some(&count) => (count * 20).min(60) as i32,
                None => 0,
            };
            // An emoji is ranked on its name: the name's tier replaces the fuzzy score, so "heart" finds ❤️ (red heart)
            // before 💘 (heart with arrow), whose keywords merely start with it.
            let named = item.name.as_deref().map_or(0, |name| name_tier(&lower, name));
            let ranked_base = if named > 0 { named } else { base + tier_bonus(&lower, lower_len, &item.title) };
            let score = ranked_base + kind_weight(item.kind) + self.frecency_bonus(&item.action, t) + taught + alias;
            ranked.push((score, index));
        }
        let keep = limit.min(ranked.len());
        if keep > 0 && keep < ranked.len() {
            ranked.select_nth_unstable_by(keep - 1, |a, b| b.0.cmp(&a.0));
            ranked.truncate(keep);
        }
        ranked.sort_unstable_by(|a, b| b.0.cmp(&a.0).then(a.1.cmp(&b.1)));
        hits.extend(ranked.into_iter().map(|(score, index)| {
            let item = &self.items[index];
            Hit { kind: item.kind, title: item.title.clone(), subtitle: item.subtitle.clone(), action: item.action.clone(), score }
        }));

        // Fallback: web search, always last.
        hits.push(Hit {
            kind: KIND_WEB,
            title: format!("Search the web for “{query}”"),
            subtitle: "DuckDuckGo".into(),
            action: format!("https://duckduckgo.com/?q={}", url_encode(query)),
            score: i32::MIN,
        });
        hits.truncate(limit);
        hits
    }

    /// `!yt cats`, `cats !yt` or `cats yt!` -> search that site.
    fn bang_hit(&self, query: &str) -> Option<Hit> {
        let tokens: Vec<&str> = query.split_whitespace().collect();
        let position = tokens.iter().position(|t| {
            let trigger = t.strip_prefix('!').or_else(|| t.strip_suffix('!'));
            trigger.is_some_and(|x| !x.is_empty() && self.triggers.contains_key(&x.to_lowercase()))
        })?;
        let token = tokens[position];
        let trigger = token.strip_prefix('!').or_else(|| token.strip_suffix('!'))?.to_lowercase();
        let bang = &self.bangs[self.triggers[&trigger]];
        let rest: Vec<&str> = tokens.iter().enumerate().filter(|(i, _)| *i != position).map(|(_, t)| *t).collect();
        let rest = rest.join(" ");
        if rest.is_empty() {
            let home = site_root(&bang.url);
            return Some(Hit { kind: KIND_BANG, title: format!("Open {}", bang.name), subtitle: home.clone(), action: home, score: i32::MAX });
        }
        Some(Hit {
            kind: KIND_BANG,
            title: format!("Search {} for “{rest}”", bang.name),
            subtitle: format!("!{trigger}"),
            action: bang.url.replace("{{{s}}}", &url_encode(&rest)).replace("%s", &url_encode(&rest)),
            score: i32::MAX,
        })
    }

    fn bang_completions(&self, prefix: &str, limit: usize) -> Vec<Hit> {
        // "!" alone: every trigger has the empty prefix, so these are the most popular bangs.
        let start = self.sorted_triggers.partition_point(|(t, _)| t.as_str() < prefix);
        let mut matches: Vec<(&str, &Bang)> = self.sorted_triggers[start..]
            .iter()
            .take_while(|(t, _)| t.starts_with(prefix))
            .map(|(t, i)| (t.as_str(), &self.bangs[*i]))
            .collect();
        matches.sort_by(|a, b| b.1.rank.cmp(&a.1.rank).then(a.0.len().cmp(&b.0.len())));
        matches.dedup_by(|a, b| std::ptr::eq(a.1, b.1));
        matches
            .into_iter()
            .take(limit)
            .map(|(t, bang)| Hit { kind: KIND_BANG, title: bang.name.clone(), subtitle: format!("!{t}"), action: format!("bang:{t}"), score: i32::MAX - 3 })
            .collect()
    }
}

fn learn_key(query: &str) -> String {
    query.trim().to_lowercase().chars().take(24).collect()
}

fn decayed(count: f64, last: f64, t: f64) -> f64 {
    count * 0.5f64.powf(((t - last).max(0.0)) / HALF_LIFE_SECS)
}

/// Exact and prefix title matches always beat fuzzy ones, whatever the kind or history.
/// `q` is the query in lower case and `q_len` its length in characters (both the same for every item of a query).
fn tier_bonus(q: &str, q_len: usize, title: &str) -> i32 {
    let t = title.to_lowercase();
    // Shorter titles win among equal-tier matches ("Bluetooth" over "Bluetooth File Exchange").
    let coverage = (40 * q_len / t.chars().count().max(1)) as i32;
    let tier = if q == t {
        400
    } else if t.starts_with(q) {
        250
    } else if q_len >= 2 && initials(title).starts_with(q) {
        230 // "vsc" -> Visual Studio Code
    } else if t.split(|c: char| !c.is_alphanumeric()).any(|w| w.starts_with(q)) {
        150
    } else {
        0
    };
    tier + coverage
}

/// The tiers of an item named by its subtitle (an emoji): the exact name, then every query word a whole word of the
/// name ("heart" in "red heart"), then every query word starting a word; 0 leaves it to the fuzzy score. Within a
/// tier the name the query covers most wins: "red heart" over "heart with arrow", "cat" over "cat face".
fn name_tier(q: &str, name: &str) -> i32 {
    let split = |s: &str| s.split(|c: char| !c.is_alphanumeric()).filter(|w| !w.is_empty()).map(str::to_string).collect::<Vec<_>>();
    let (q_words, words) = (split(q), split(name));
    if q_words.is_empty() {
        return 0;
    }
    let tier = if q_words == words {
        500
    } else if q_words.iter().all(|w| words.contains(w)) {
        350
    } else if q_words.iter().all(|w| words.iter().any(|n| n.starts_with(w.as_str()))) {
        200
    } else {
        return 0;
    };
    let covered: usize = q_words.iter().map(|w| w.chars().count()).sum();
    let letters: usize = words.iter().map(|w| w.chars().count()).sum();
    tier + (100 * covered / letters.max(1)) as i32
}

fn initials(title: &str) -> String {
    let mut out = String::new();
    let mut prev: Option<char> = None;
    for c in title.chars() {
        let start = match prev {
            None => c.is_alphanumeric(),
            Some(p) => (!p.is_alphanumeric() && c.is_alphanumeric()) || (p.is_lowercase() && c.is_uppercase()),
        };
        if start {
            out.extend(c.to_lowercase());
        }
        prev = Some(c);
    }
    out
}

fn url_hit(query: &str) -> Option<Hit> {
    if query.contains(char::is_whitespace) {
        return None;
    }
    let lower = query.to_lowercase();
    let url = if lower.starts_with("http://") || lower.starts_with("https://") {
        query.to_string()
    } else {
        let host = lower.split(['/', '?', '#']).next().unwrap_or("");
        let host = host.split(':').next().unwrap_or("");
        let labels: Vec<&str> = host.split('.').collect();
        let tld = labels.last().copied().unwrap_or("");
        let valid = labels.len() >= 2
            && labels.iter().all(|l| !l.is_empty() && l.chars().all(|c| c.is_ascii_alphanumeric() || c == '-'))
            && tld.len() >= 2
            && tld.chars().all(|c| c.is_ascii_alphabetic());
        if !valid && host != "localhost" {
            return None;
        }
        format!("https://{query}")
    };
    Some(Hit { kind: KIND_URL, title: format!("Open {query}"), subtitle: url.clone(), action: url, score: i32::MAX - 1 })
}

fn site_root(url: &str) -> String {
    let scheme_end = url.find("://").map_or(0, |i| i + 3);
    let host_end = url[scheme_end..].find('/').map_or(url.len(), |i| scheme_end + i);
    url[..host_end].to_string()
}

fn url_encode(text: &str) -> String {
    let mut out = String::with_capacity(text.len() * 3);
    for byte in text.bytes() {
        match byte {
            b'A'..=b'Z' | b'a'..=b'z' | b'0'..=b'9' | b'-' | b'_' | b'.' | b'~' => out.push(byte as char),
            b' ' => out.push('+'),
            _ => out.push_str(&format!("%{byte:02X}")),
        }
    }
    out
}

// ---- C ABI -----------------------------------------------------------------

unsafe fn str_arg<'a>(ptr: *const c_char) -> &'a str {
    if ptr.is_null() {
        ""
    } else {
        CStr::from_ptr(ptr).to_str().unwrap_or("")
    }
}

#[no_mangle]
pub extern "C" fn lc_new() -> *mut Core {
    Box::into_raw(Box::default())
}

/// Lower-cased words, split on anything that isn't a letter or digit.
fn words_of(text: &str) -> Vec<String> {
    let mut words: Vec<String> = text.to_lowercase().split(|c: char| !c.is_alphanumeric()).filter(|w| !w.is_empty()).map(str::to_string).collect();
    words.sort_unstable();
    words.dedup();
    words
}

/// Every typed word starts one of `words`: about what a fuzzy match of the same letters at word starts scores.
fn word_score(query: &str, words: &[String]) -> Option<i32> {
    if words.is_empty() {
        return None;
    }
    let mut letters = 0;
    for token in query.split(|c: char| !c.is_alphanumeric()).filter(|t| !t.is_empty()) {
        let start = words.partition_point(|w| w.as_str() < token);
        if !words.get(start).is_some_and(|w| w.starts_with(token)) {
            return None;
        }
        letters += token.chars().count() as i32;
    }
    (letters > 0).then_some(letters * 16 - 8)
}

/// # Safety
/// `core` comes from `lc_new`; strings are NUL-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn lc_add_item(core: *mut Core, kind: u8, title: *const c_char, subtitle: *const c_char, action: *const c_char, keywords: *const c_char) {
    (*core).add_item(kind, str_arg(title), str_arg(subtitle), str_arg(action), str_arg(keywords));
}

/// `triggers` is a space-separated list.
/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_add_bang(core: *mut Core, triggers: *const c_char, name: *const c_char, url: *const c_char, rank: u32) {
    let triggers: Vec<&str> = str_arg(triggers).split(' ').filter(|t| !t.is_empty()).collect();
    (*core).add_bang(&triggers, str_arg(name), str_arg(url), rank);
}

/// # Safety
/// `core` comes from `lc_new`.
#[no_mangle]
pub unsafe extern "C" fn lc_finish_loading(core: *mut Core) {
    (*core).finish_loading();
}

/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_record_launch(core: *mut Core, action: *const c_char) {
    (*core).record_launch(str_arg(action));
}

/// Sets an alias: typing exactly `alias` ranks `action` first.
/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_set_alias(core: *mut Core, alias: *const c_char, action: *const c_char) {
    (*core).set_alias(str_arg(alias), str_arg(action));
}

/// # Safety
/// `core` comes from `lc_new`.
#[no_mangle]
pub unsafe extern "C" fn lc_clear_aliases(core: *mut Core) {
    (*core).clear_aliases();
}

/// Hides these actions (newline-separated) from every query; an empty string shows everything again.
/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_set_hidden(core: *mut Core, actions: *const c_char) {
    let list: Vec<&str> = str_arg(actions).split('\n').collect();
    (*core).set_hidden(&list);
}

/// Records that the typed `query` led to `action` (learned abbreviations + frecency).
/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_record_choice(core: *mut Core, query: *const c_char, action: *const c_char) {
    (*core).record_choice(str_arg(query), str_arg(action));
}

/// Launch history for persistence. Free with `lc_free_string`.
/// # Safety
/// `core` comes from `lc_new`.
#[no_mangle]
pub unsafe extern "C" fn lc_export_frecency(core: *const Core) -> *mut c_char {
    CString::new((*core).export_frecency().replace('\0', "")).map_or(std::ptr::null_mut(), CString::into_raw)
}

/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_import_frecency(core: *mut Core, text: *const c_char) {
    (*core).import_frecency(str_arg(text));
}

/// Returns records separated by `\x1e`, fields (kind, title, subtitle, action) by `\x1f`.
/// Free with `lc_free_string`.
/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_query(core: *const Core, query: *const c_char, limit: u32) -> *mut c_char {
    let hits = (*core).query(str_arg(query), limit as usize);
    let mut out = String::new();
    for (i, hit) in hits.iter().enumerate() {
        if i > 0 {
            out.push('\x1e');
        }
        out.push_str(&format!("{}\x1f{}\x1f{}\x1f{}", hit.kind, hit.title, hit.subtitle, hit.action));
    }
    CString::new(out.replace('\0', "")).map_or(std::ptr::null_mut(), CString::into_raw)
}

/// `rates` is `CODE=value` pairs separated by `;` ("USD=1.0812;CAD=1.4731"), each the
/// amount of that currency per one `base` (ECB: base EUR). Replaces earlier rates;
/// malformed pairs are skipped, and an empty string unloads them.
/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_set_rates(core: *mut Core, base: *const c_char, date: *const c_char, rates: *const c_char) {
    let rates: Vec<(String, f64)> = str_arg(rates)
        .split(';')
        .filter_map(|pair| {
            let (code, value) = pair.split_once('=')?;
            Some((code.trim().to_string(), value.trim().parse().ok()?))
        })
        .collect();
    (*core).set_rates(str_arg(base), str_arg(date), &rates);
}

/// ISO code, e.g. "CAD".
/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_set_default_currency(core: *mut Core, code: *const c_char) {
    (*core).set_default_currency(str_arg(code));
}

/// Opt-in: non-zero makes calculator rows read and write a decimal comma ("1,5 + 2" → "3,5"). Off by default.
/// # Safety
/// As for `lc_add_item`.
#[no_mangle]
pub unsafe extern "C" fn lc_set_decimal_comma(core: *mut Core, on: u8) {
    (*core).set_decimal_comma(on != 0);
}

/// # Safety
/// `ptr` comes from `lc_query`.
#[no_mangle]
pub unsafe extern "C" fn lc_free_string(ptr: *mut c_char) {
    if !ptr.is_null() {
        drop(CString::from_raw(ptr));
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn core() -> Core {
        let mut c = Core::default();
        c.add_item(KIND_APP, "Safari", "/Applications/Safari.app", "/Applications/Safari.app", "");
        c.add_item(KIND_APP, "System Settings", "/System/Applications/System Settings.app", "sys", "");
        c.add_item(KIND_SETTING, "Bluetooth", "System Settings", "x-apple.systempreferences:bt", "");
        c.add_item(KIND_APP, "Visual Studio Code", "", "vsc", "code");
        c.add_bang(&["yt", "youtube"], "YouTube", "https://www.youtube.com/results?search_query=%s", 900);
        c.add_bang(&["g"], "Google", "https://www.google.com/search?q=%s", 1000);
        c.add_bang(&["gh"], "GitHub", "https://github.com/search?q=%s", 500);
        c.finish_loading();
        c
    }

    #[test]
    fn prefix_beats_fuzzy_and_bangs() {
        let hits = core().query("saf", 5);
        assert_eq!(hits[0].title, "Safari");
    }

    #[test]
    fn setting_keywords_match_whole_words() {
        let mut c = Core::default();
        c.add_item(KIND_SETTING_OPTION, "Allow assistive applications to control the computer", "System Settings › Privacy & Security", "x:acc", "accessibility, assistive, privacy Privacy & Security");
        c.add_item(KIND_SETTING_OPTION, "Keyboard layouts", "System Settings › Keyboard", "x:kb", "type, typing, Ainu, Akan, Albanian, Amharic, Zulu, Walloon, Kabyle, Bengali Keyboard");
        assert_eq!(c.query("accessibility privacy", 5)[0].action, "x:acc");
        assert_eq!(c.query("acc priv", 5)[0].action, "x:acc");
        // Letters scattered through a long word list are not a match.
        assert!(c.query("zzwalk be", 5).iter().all(|h| h.kind != KIND_SETTING_OPTION));
        assert!(c.query("zwkb", 5).iter().all(|h| h.kind != KIND_SETTING_OPTION));
        // A pane or a command of the same name comes first.
        c.add_item(KIND_SETTING, "Keyboard", "System Settings", "x:pane", "settings preferences");
        c.add_item(KIND_SETTING_OPTION, "Mute the sound", "System Settings › Sound", "x:mute", "Sound");
        c.add_item(100, "Toggle Mute", "System", "sys:mute", "");
        c.add_item(KIND_SETTING_OPTION, "Microphone", "System Settings › Accessibility", "x:mic", "Accessibility");
        c.add_item(100, "Toggle Microphone Mute", "System", "sys:micmute", "mic input audio mute");
        assert_eq!(c.query("keyboard", 5)[0].action, "x:pane");
        assert_eq!(c.query("mute", 5)[0].action, "sys:mute");
        assert_eq!(c.query("microphone", 5)[0].action, "sys:micmute");
        assert_eq!(c.query("inline predictive", 5).len(), 1); // only the web fallback when nothing else matches
    }

    #[test]
    fn word_start_and_keywords() {
        let c = core();
        assert_eq!(c.query("sett", 5)[0].title, "System Settings");
        assert_eq!(c.query("vsc", 5)[0].title, "Visual Studio Code");
        assert_eq!(c.query("code", 5)[0].title, "Visual Studio Code");
    }

    #[test]
    fn bangs_both_sides() {
        let c = core();
        assert_eq!(c.query("!yt lofi beats", 5)[0].action, "https://www.youtube.com/results?search_query=lofi+beats");
        assert_eq!(c.query("lofi yt!", 5)[0].title, "Search YouTube for “lofi”");
        assert_eq!(c.query("!gh", 5)[0].title, "Open GitHub");
        assert!(c.query("!g", 5).iter().any(|h| h.title == "GitHub"));
    }

    #[test]
    fn bangs_only_with_bang_prefix() {
        let c = core();
        assert!(c.query("you", 5).iter().all(|h| h.kind != KIND_BANG));
        assert!(c.query("!you", 5).iter().any(|h| h.title == "YouTube"));
    }

    #[test]
    fn bang_alone_lists_the_popular_ones_once() {
        let c = core();
        let bangs: Vec<String> = c.query("!", 10).into_iter().filter(|h| h.kind == KIND_BANG).map(|h| h.title).collect();
        assert_eq!(bangs, ["Google", "YouTube", "GitHub"]);
    }

    #[test]
    fn alias_and_taught_queries_still_lead() {
        let mut c = core();
        c.add_item(KIND_APP, "Safari Technology Preview", "", "stp", "");
        c.set_alias("s", "vsc");
        assert_eq!(c.query("S", 5)[0].title, "Visual Studio Code");
        c.record_choice("saf", "stp");
        c.record_choice("saf", "stp");
        assert_eq!(c.query("saf", 5)[0].title, "Safari Technology Preview");
    }

    #[test]
    fn shorter_title_wins_tie() {
        let mut c = core();
        c.add_item(KIND_APP, "Bluetooth File Exchange", "", "bfe", "");
        assert_eq!(c.query("blue", 5)[0].title, "Bluetooth");
    }

    #[test]
    fn emoji_ranked_by_name() {
        let mut c = Core::default();
        // emoji-test.txt order: the hearts with more words come first in the file.
        for (emoji, name, keywords) in [
            ("💘", "heart with arrow", "emotion heart smileys"),
            ("💖", "sparkling heart", "emotion heart smileys"),
            ("❤️‍🔥", "heart on fire", "emotion heart smileys"),
            ("❤️", "red heart", "emotion heart smileys"),
            ("🩵", "light blue heart", "emotion heart smileys"),
            ("😍", "smiling face with heart-eyes", "affection emotion face smileys"),
            ("♥️", "heart suit", "activities game"),
            ("🐱", "cat face", "animal animals nature"),
            ("🐈", "cat", "animal animals nature"),
            ("😺", "grinning cat", "cat face smileys"),
        ] {
            c.add_item(101, emoji, name, &format!("emoji:{emoji}"), &format!("{name} {keywords}"));
        }
        let first = |q: &str| c.query(q, 20).into_iter().next().map(|h| h.subtitle).unwrap_or_default();
        assert_eq!(first("heart"), "red heart");
        assert_eq!(first("Heart"), "red heart");
        assert_eq!(first("cat"), "cat");
        assert_eq!(first("heart eyes"), "smiling face with heart-eyes");
        assert_eq!(first("hear"), "red heart"); // a word start: still the shortest name
        assert_eq!(first("heart arrow"), "heart with arrow");
        assert_eq!(first("sparkl"), "sparkling heart");
        assert_eq!(first("blue heart"), "light blue heart");
        // Matched only by its group words: still found, below the named ones.
        let smileys = c.query("smileys", 20);
        assert!(smileys.iter().any(|h| h.subtitle == "grinning cat"));
        // Apps are untouched: a title with letters keeps its own tiers.
        assert_eq!(core().query("blue", 5)[0].title, "Bluetooth");
    }

    #[test]
    fn url_first() {
        let hits = core().query("google.com", 5);
        assert_eq!(hits[0].action, "https://google.com");
        assert!(url_hit("hello world").is_none());
        assert!(url_hit("v1.2").is_none());
    }

    #[test]
    fn calculator() {
        assert_eq!(core().query("2*(3+4)^2", 5)[0].title, "98");
    }

    #[test]
    fn conversion_hits() {
        let mut c = core();
        c.set_rates("EUR", "2026-09-30", &[("USD".into(), 1.08), ("CAD".into(), 1.47)]);
        let hits = c.query("100 usd to cad", 5);
        assert_eq!(hits[0].kind, KIND_CONVERT);
        assert_eq!(hits[0].title, "136.11 CAD");
        assert_eq!(hits[0].subtitle, "100 USD = 136.11 CAD · ECB 2026-09-30");
        assert_eq!(hits[0].action, "copy:136.11 CAD");
        assert_eq!(c.query("10 km", 5).iter().filter(|h| h.kind == KIND_CONVERT).count(), 2);
        for q in ["safari", "2*(3+4)", "10", "google.com", "!yt cats", "vs code", "m"] {
            assert!(c.query(q, 5).iter().all(|h| h.kind != KIND_CONVERT), "{q}");
        }
        assert_eq!(c.query("saf", 5)[0].title, "Safari");
    }

    #[test]
    fn calculator_extras() {
        let c = core();
        let first = |q: &str| c.query(q, 5).into_iter().find(|h| h.kind == KIND_CONVERT || h.kind == KIND_CALC).map(|h| h.title);
        assert_eq!(first("255 in hex").as_deref(), Some("0xFF"));
        assert_eq!(first("0xff").as_deref(), Some("255"));
        assert_eq!(first("0xff + 1").as_deref(), Some("256"));
        assert_eq!(first("1700000000").as_deref(), Some("2023-11-14 22:13:20 UTC"));
        assert_eq!(first("12 points in px").as_deref(), Some("16 px"));
        assert_eq!(first("1 rem in px").as_deref(), Some("16 px"));
        assert!(first("1 pt in ml").is_some_and(|t| t.ends_with("ml")), "pt alone stays the pint");
        assert!(first("cosh(0) + 1").is_some_and(|t| t == "2"));
    }

    #[test]
    fn rates_over_c_abi() {
        let core = lc_new();
        let cstr = |s: &str| CString::new(s).unwrap();
        let (base, date, rates) = (cstr("EUR"), cstr("2026-09-30"), cstr("USD=1.08;CAD=1.47;bad;GBP=x;"));
        unsafe {
            lc_set_rates(core, base.as_ptr(), date.as_ptr(), rates.as_ptr());
            lc_set_default_currency(core, cstr("usd").as_ptr());
            let out = lc_query(core, cstr("100 cad").as_ptr(), 5);
            let text = CStr::from_ptr(out).to_str().unwrap().to_string();
            lc_free_string(out);
            assert!(text.starts_with("6\x1f73.47 USD\x1f100 CAD = 73.47 USD · ECB 2026-09-30\x1fcopy:73.47 USD\x1e"), "{text}");
            assert!((*core).query("100 gbp", 5).iter().all(|h| h.kind != KIND_CONVERT));
            drop(Box::from_raw(core));
        }
    }

    #[test]
    fn aliases_win_even_without_a_fuzzy_match() {
        let mut c = core();
        c.set_alias("br", "/Applications/Safari.app");
        assert_eq!(c.query("br", 5)[0].title, "Safari");
        assert_eq!(c.query("BR ", 5)[0].title, "Safari");
        c.clear_aliases();
        assert!(c.query("br", 5).iter().all(|h| h.title != "Safari"));
    }

    #[test]
    fn hidden_actions_never_match() {
        let mut c = core();
        c.add_item(KIND_APP, "Hidden Thing", "", "ext:a/b", "");
        assert!(c.query("hidden thing", 5).iter().any(|h| h.action == "ext:a/b"));
        c.set_hidden(&["ext:a/b"]);
        assert!(c.query("hidden thing", 5).iter().all(|h| h.action != "ext:a/b"));
        c.set_hidden(&[]);
        assert!(c.query("hidden thing", 5).iter().any(|h| h.action == "ext:a/b"));
    }

    #[test]
    fn learned_abbreviations() {
        let mut c = core();
        c.add_item(KIND_APP, "Firefox", "", "ff-app", "");
        c.add_item(KIND_APP, "FaceTime", "", "facetime", "");
        // Typing "f" alone: the tier rules decide.
        c.record_choice("f", "facetime");
        c.record_choice("f", "facetime");
        assert_eq!(c.query("f", 5)[0].action, "facetime");
        // "SF Symbols" wins "sf" on a prefix match; teaching "sf" → Safari overrides that after two picks.
        c.add_item(KIND_APP, "SF Symbols", "", "sfsymbols", "");
        assert_eq!(c.query("sf", 5)[0].title, "SF Symbols");
        c.record_choice("sf", "/Applications/Safari.app");
        assert_eq!(c.query("sf", 5)[0].title, "SF Symbols", "one pick is not enough");
        c.record_choice("sf", "/Applications/Safari.app");
        assert_eq!(c.query("sf", 5)[0].title, "Safari");
        // …and survives export/import.
        let mut d = core();
        d.import_frecency(&c.export_frecency());
        assert_eq!(d.query("sf", 5)[0].title, "Safari");
    }

    #[test]
    fn frecency_round_trips() {
        let mut a = core();
        a.record_launch("vsc");
        a.record_launch("vsc");
        let text = a.export_frecency();
        let mut b = core();
        b.import_frecency(&text);
        b.import_frecency("garbage\nx\tnot-a-number\t1\n");
        assert_eq!(b.export_frecency().lines().count(), 1);
        assert!(b.frecency_bonus("vsc", now()) > 0);
    }

    #[test]
    fn frecency_breaks_ties_only() {
        let mut c = core();
        for _ in 0..50 {
            c.record_launch("vsc");
        }
        // History must not lift a fuzzy match over an exact prefix.
        assert_eq!(c.query("saf", 5)[0].title, "Safari");
    }

    #[test]
    fn decimal_comma_is_opt_in() {
        let mut c = core();
        assert!(c.query("1,5 + 2", 5).iter().all(|h| h.kind != KIND_CALC));
        assert_eq!(c.query("1.5 + 2", 5)[0].title, "3.5");
        unsafe { lc_set_decimal_comma(&mut c, 1) };
        let hit = &c.query("1,5 + 2", 5)[0];
        assert_eq!((hit.kind, hit.title.as_str(), hit.action.as_str()), (KIND_CALC, "3,5", "copy:3,5"));
        unsafe { lc_set_decimal_comma(&mut c, 0) };
        assert_eq!(c.query("1.5 + 2", 5)[0].title, "3.5");
    }
}
