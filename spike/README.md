# M0 spike (macOS): Rust core + AppKit shell

Checks the budgets from `research/architecture.md` §5 with real numbers, not estimates.

- `core/`: Rust static library with no third-party crates.
  - An fzf-v2-style scorer with tiered ranking: exact, then prefix, then initials ("vsc" finds Visual Studio Code), then word start, then fuzzy. Frecency only breaks ties.
  - `!bangs` on either side of the query, plus trigger completion.
  - A calculator, direct-URL detection, and a web-search fallback.
  - 10 unit tests, plus `examples/stress.rs`.
- `macos/main.swift`: about 500 lines of AppKit with a narrow C ABI (`lc_core.h`).
  - The window is a non-activating `NSPanel` with `NSVisualEffectView` blur, created hidden at startup.
  - The global hotkey is ⌃⌥Space, through Carbon `RegisterEventHotKey`, so no permission is needed.
  - Rows are a view-based `NSTableView`, with icons cached at display size.
  - Providers: apps, the 51 System Settings panes found by scanning ExtensionKit `.appex` bundles, and ReBang's 13,296 bangs.

```bash
bash spike/build.sh          # build + sign (KobeTools Dev if present)
bash spike/build.sh bench    # build, run the benchmark, print build/bench.json
open spike/build/LauncherSpike.app   # try it: ⌃⌥Space
```

## Results (M1 Max, macOS 26.7, 2026-09-30)

| Metric | Budget | Spike | Wox 2.4.5 (same Mac) |
|---|---|---|---|
| Hidden memory (phys_footprint) | ≤ 40 MB | **38.8 MB** after the benchmark; 28.9 MB at start | 74 MB core + 23 MB Python host + 25 MB Node host + 12 MB supervisor = **134 MB** |
| Show → first frame, 30 cycles | ≤ 30 ms | **p50 10.5 ms, p95 19.8 ms** | not measured |
| Keystroke → core results, 685 keystrokes | — | **p50 0.10 ms, p95 0.63 ms** | — |
| Keystroke → results drawn (core + reload + layout + display) | ≤ 16 ms p95 | **p50 6.0 ms, p95 15.8 ms**; max 149 ms on the first icon load | — |
| Ranking over 13,295 items (stress example) | ≤ 16 ms p95 | **p50 0.18 ms, p95 0.88 ms** | — |
| Startup until ready | — | 0.56–0.9 s, mostly parsing the 1.2 MB bang JSON (can be made lazy or binary) | about 0.5 s, then 5.5 s to index apps |
| App bundle | — | **1.5 MB** | 51 MB |

Sample rankings from the benchmark:

| Query | Top results |
|---|---|
| `saf` | Safari |
| `vsc` | Visual Studio Code |
| `blue` | Bluetooth (settings pane), then Bluetooth File Exchange |
| `wifi` | Wi-Fi pane |
| `!yt lofi`, `lofi yt!` | "Search YouTube for “lofi”" |
| `!g` | "Open Google", then completions |
| `google.com` | "Open google.com" |
| `2*(3+4)^2` | 98 |

**Typing latency** (added after the first hands-on try felt sluggish). This is measured from the event timestamp to the next display frame on a 120 Hz screen, over 25 keystrokes:

| Build | p50 | p95 |
|---|---|---|
| First version: view-based `NSTableView` with Auto Layout cells, rebuilt every keystroke | 20 ms | 39 ms (spikes to 53) |
| Text field only, results not updated (the floor) | 15.4 ms | 17 ms |
| **Now: one `ResultsView` that draws the visible rows** | **17.5 ms** | **18.6 ms** |

- The blur was not the cause. With it off, latency was the same or worse.
- App Nap was not the cause either. The spike now opts out of it while the panel is visible anyway.
- Every real keypress and click is logged to `~/Library/Logs/LauncherSpike.log` as `key→frame` or `click→frame`.
- The synthetic test (`LC_IDLE=2 open -n build/LauncherSpike.app --args --typing-test out.json`) feeds events inside the app. Posting events through WindowServer needs the separate "post events" permission (`CGPreflightPostEventAccess`), which is not granted yet.

**Not measured yet:**
- Real hotkey → frame. Run the app and press ⌃⌥Space; each press logs `hotkey→frame … ms` to stderr.
- The Windows/WinUI 3 half of M0. It needs the Windows PC.

**Spike shortcuts that the real design replaces:**
- Providers live in Swift; the design moves the headless ones into `lc-platform-macos`.
- Results cross the FFI as a delimited string; the design uses uniffi view models.
- Nothing is persisted; the design adds SQLite for frecency and history.
