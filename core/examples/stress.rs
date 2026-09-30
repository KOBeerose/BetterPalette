//! Worst-case ranking cost: every bang name indexed as a root-search item (~13k),
//! queried keystroke by keystroke. `cargo run --release --example stress -- <bangs.json>`
use bp_core::{Core, KIND_APP};
use std::time::Instant;

fn main() {
    let path = std::env::args().nth(1).expect("bangs json path");
    let text = std::fs::read_to_string(path).unwrap();
    // Cheap extraction of the name field from each [triggers, "name", cat, rank, "url"] row.
    let mut core = Core::default();
    let mut count = 0;
    for row in text.split("],[").skip(1) {
        let parts: Vec<&str> = row.split("\",").collect();
        if let Some(name) = parts.iter().find(|p| p.starts_with('"') && !p.contains('[')).map(|p| p.trim_matches('"')) {
            core.add_item(KIND_APP, name, "", name, "");
            count += 1;
        }
    }
    let words = ["safari", "system settings", "visual studio code", "terminal", "github", "wikipedia", "amazon", "xyzzy"];
    let mut times = Vec::new();
    for _ in 0..5 {
        for w in words {
            for end in 1..=w.len() {
                let t = Instant::now();
                std::hint::black_box(core.query(&w[..end], 40));
                let ms = t.elapsed().as_secs_f64() * 1000.0;
                if ms > 10.0 { eprintln!("slow: {:?} {ms:.1} ms", &w[..end]); }
                times.push(ms);
            }
        }
    }
    times.sort_by(|a, b| a.partial_cmp(b).unwrap());
    let p = |q: f64| times[((times.len() as f64 * q) as usize).min(times.len() - 1)];
    println!("{count} items, {} queries: p50 {:.2} ms, p95 {:.2} ms, max {:.2} ms", times.len(), p(0.5), p(0.95), p(1.0));
}
