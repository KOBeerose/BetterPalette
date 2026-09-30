# A native, private, cross-platform launcher: landscape, decision, scope

_2026-09-30. Sources: `research/` (the three studies and the stats TSV) and `spike/` (measured on this Mac). "You" means Taha._

## TL;DR

1. **Build a new launcher.** A Rust core does everything shareable: ranking, indexing, providers, the extension host and the UI state machine. It sits under a thin native shell per OS: Swift/AppKit on macOS and C#/WinUI 3 on Windows. Licence it Apache-2.0 or MIT. Don't fork Wox or Vicinae. Study their designs and borrow code only from the permissively licensed projects (PowerToys, Flow Launcher, Quicksilver).
2. **Your Wox fork stays your daily driver** until the new launcher beats it on the Mac (milestone M1). It already covers about 15.5 of your 17 needs.
3. **The spike proves the architecture on macOS.** A 1.5 MB app, measured against the study's targets:

   | Metric | Result | Target |
   |---|---|---|
   | Memory while hidden | 38.8 MB | ≤ 40 |
   | Show to first frame, p95 | 19.8 ms | ≤ 30 |
   | Keystroke to results drawn, p95 | 15.8 ms | ≤ 16 |
   | Ranking 13k items, p95 | 0.9 ms | — |

   For comparison, Wox uses 134 MB across 4 processes on the same Mac.
4. **Raycast-extension compatibility belongs in scope, but as its own later milestone (M3)**, run in a separate Node process and limited to a subset of the Raycast API. Details in §4.
5. **What nobody else has together**, and so what makes this worth building:
   - Offline DuckDuckGo+Kagi bangs (your ReBang database), including in the no-match fallback.
   - SVG brand logos.
   - Favicons that never leak private domains.
   - No telemetry and no updater, built from source.
   - One config file giving identical shortcuts on Mac and Windows.
   - Native feel on both OSes.
6. **Effort:** roughly 5–6 months of evenings for one developer working with AI agents to reach Mac + Windows parity with Raycast's core, and about 2 months to a Mac daily driver. The phase table is in §6.

---

## 1. Landscape: who's out there and how healthy they are

All numbers were collected 2026-09-30 from the GitHub API (`research/github-stats-2026-09-30.tsv`). "Top author" is that person's share of the last 90 days of commits: the bus factor, and also the cost of auditing each upstream sync.

| Project | Stack | Mac / Win / Linux | ★ | Commits 90d | Authors 90d | Top author | Releases 12 mo | Licence | Verdict |
|---|---|---|---|---|---|---|---|---|---|
| **Wox** | Go + own Go UI toolkit (Flutter dropped 2026-08) | ✅✅✅ | 27.5k | 935 | 11 | **96%** | 24 | GPL-3.0 | Most features; one maintainer; about 73 commits a week to audit |
| **PowerToys Command Palette** | C#/WinUI 3, out-of-process extensions | ❌✅❌ | 139k (all of PowerToys) | 150 (CmdPal) | 17 | 60% | 21 | MIT | Best Windows reference; Microsoft-backed |
| **Flow Launcher** | C#/WPF | ❌✅❌ | 15.7k | 102 | 10 | 38% | 7 | MIT | Healthiest community; 360 plugins; Windows only |
| **Vicinae** | C++/Qt Quick + Node sidecar | ✅✅✅ (Mac and Windows new in 2026) | 10.1k | 406 | 44 | 79% | **94** | GPL-3.0 | Fastest growing; runs Raycast extensions; pre-1.0 |
| Albert | C++/Qt | ✅❌✅ | 8.0k | 91 | 1 | 99% | 15 | **Custom: no Apple or Microsoft binaries** | Licence rules it out |
| Ulauncher | Python/GTK | Linux | 4.5k | 275 | 2 | ≈100% | 13 | GPL-3.0 | v6 in beta for years |
| ueli | Electron | ✅✅✅ | 4.6k | 39 | 1 | 92% | 6 | MIT | Solo, slowing |
| Sol | React Native macOS | ✅❌❌ | 3.2k | 66 | 7 | 82% | 79 | MIT | Sentry and Sparkle on by default |
| SuperCmd | Electron, full Raycast API shim | ✅❌❌ | 3.2k | **1** | 1 | — | 27 (all before July) | MIT | Stalled |
| Asyar | Rust + Tauri | ✅✅✅ | 0.8k | 329 | 19 | 77% | 54 | GPL-3.0 | Privacy-first ideas; about 400 MB idle |
| look | Rust + SwiftUI (Tauri elsewhere) | ✅✅✅ | 1.1k | 161 | 7 | 82% | 64 | GPL-3.0 | Closest to our architecture on the Mac |
| rustcast / Loungy | Rust (iced / GPUI) | ✅ | 1.1k / 1.7k | — | — | — | — | MIT | Retired / archived |
| Cerebro, Script Kit, Kunkun, Flare, Sunbeam | Electron / Tauri / TUI | — | — | ≈0 | — | — | 0 | — | Stale or dead |
| Quicksilver | Obj-C | ✅❌❌ | 2.9k | 0 | 0 | — | 7 | Apache-2.0 | Maintenance mode; the best ranking ideas |
| Tuff | Electron | ✅✅✅ | 0.3k | 3,096 | 3 | 98% | 100 | MPL-2.0 | Too much churn to audit |
| *raycast/extensions* | TS/React | — | 7.8k | 2,071 | **673** | — | — | MIT | The ecosystem worth plugging into (3,341 extensions) |

**Closeness to Raycast, scored on your 17 needs** (from `research/features.md` §3):

| Candidate | Score /17 |
|---|---|
| Wox, upstream defaults | 13 |
| **Your Wox fork** (telemetry, updates, favicons and URL ranking fixed; still no bangs) | ≈15.5 |
| Raycast | 12.5 |
| Flow Launcher | 10.5 |
| SuperCmd | 10.5 |
| PowerToys Command Palette | 10 |
| Vicinae | 10 |
| Asyar | 9.5 |
| look | 9 |
| Alfred | 9 |
| macOS 26 Spotlight | 8 |

Nobody ships all of these together: bangs, SVG logos, private favicons, no telemetry, no updater, and Mac/Windows parity.

**What the data says:**
- **The mature open-source launchers are single-OS.** Flow Launcher and Command Palette are Windows-only; Alfred and Raycast are closed.
- **The cross-platform ones are either new or run by one person.** Vicinae's Mac and Windows builds only arrived in 2026. Wox is essentially one maintainer.
- **Raycast's advantage is its ecosystem, not its code.** Its extensions repo had 673 contributors in 90 days, more than every open-source launcher here combined.

## 2. Why not keep forking Wox (or fork Vicinae)?

**What Wox gets right:**
- It is the broadest feature set on all three OSes.
- Your fork already fixes telemetry, updates, favicons, URL ranking and settings search, and adds the date/time glance and ⌘K.
- It works today.

**What costs you:**
- **Audit cost.** You audit before every sync, and about 73 commits a week from one author makes that a part-time job. The fork drifts within weeks.
- **A toolkit you'd own.** Its brand-new UI toolkit is about 147k lines, stable only since 2026-08, and draws its own widgets. Every native behaviour, such as text-field bindings, input methods, VoiceOver and the ⌘K modal, is hand-built. The settings-search and palette fixes we just made are examples of that tax.
- **Memory.** 134 MB across four processes, versus 39 MB for the spike. Python and Node are resident even when no plugin needs them.
- **GPL-3.0.** It can't be relicensed, and its code can't be mixed with a permissive core.

**Vicinae** is the project to learn from, not fork:
- Its Raycast-extension runtime is the model to copy.
- But it is GPL-3.0 on Qt Quick, so it doesn't look native on the Mac.
- Its Mac and Windows builds are months old, and it has no window halves and no AI.
- Its telemetry is on by default.
- If all you wanted were "Raycast extensions on Linux or Windows today", contributing to Vicinae would be the rational move. Your goals (native feel on both OSes, privacy defaults, a permissive licence, a small footprint) justify a new project.

## 3. Architecture (option B)

Full scoring of all six options is in `research/architecture.md` §2; per-OS API choices are in §4.

```
┌──────── launcher.app / launcher.exe (one resident process) ─────────┐
│ Native shell: Swift/AppKit  |  C#/WinUI 3 (NativeAOT)               │
│   NSPanel / cloaked HWND · hotkey · IME · a11y · blur/Mica          │
│   renders view models: SearchBar, List, Grid, Detail, Form,         │
│   ActionPanel (⌘K), HUD/Toast                                       │
│        ▲ intents (query/select/invoke)  │ view patches              │
│        │   uniffi, in-process           ▼                           │
│ Rust core: router · matcher · frecency · SQLite store · providers   │
│   platform traits (objc2 / windows-rs) · extension-host supervisor  │
└────────────┬──────────────────────────────────────────┬─────────────┘
             │ stdio, length-prefixed JSON-RPC          │ spawn per run
   ┌─────────▼──────────────┐                  ┌────────▼────────┐
   │ node-host (on demand)  │                  │ script commands │
   │ React reconciler →     │                  │ (Raycast format)│
   │ view tree; @raycast/api│                  └─────────────────┘
   │ compat shim (M3)       │
   └────────────────────────┘
```

**Rules:**
- **The core owns all state:** navigation, selection and ranking. Shells only render, so Mac and Windows behave identically, which gives you shortcut parity for free.
- **Hot paths are in-process Rust with no network:**
  - apps
  - System Settings panes (macOS) and `ms-settings:` (Windows)
  - calculator, units and currency
  - bangs
  - emoji
  - clipboard
  - SVG logos
- **Node runs only if you install an extension.**
- **Supply-chain budget:**
  - ≤ 250 crates, checked with `cargo deny` and `cargo vet`.
  - The Swift shell uses no third-party packages.
  - The node-host is vendored and pinned, and installs run with `--ignore-scripts`.
  - No updater at all: you build from source, as with your other tools.
- **Privacy defaults:**
  - No telemetry code.
  - Favicons fetched only from the site's own origin (CmdPal's pattern), with your private-domain list (`lyft`, `!lyft.com`) blocking fetches entirely.
  - Clipboard history skips concealed and password-manager content, and is encrypted at rest.
- **Config:** one TOML file, watched for changes, backed up by your `app-settings` repo. Shortcuts are written once as `primary+…`, meaning ⌘ on Mac and Ctrl on Windows.

**Licence:** Apache-2.0 (a patent grant, and compatible with borrowing MIT and Apache code). Wox, Vicinae, look and Asyar are GPL: read them, don't copy them.

## 4. Raycast-extension compatibility

_Filled in from `research/raycast-compat.md` once that study lands._

## 5. Feature scope

**Must have: your 17 needs**

| Need | How | Data or licence | Milestone |
|---|---|---|---|
| Fast app launch | Scan the app folders, watch them for changes, frecency (spike: done) | — | M1 |
| System Settings pane search | ExtensionKit `.appex` scan (spike: 51 panes) plus an alias table; Windows: PowerToys `WindowsSettings.json` | MIT | M1 / M2 |
| Window halves and maximize | Accessibility API on Mac, `SetWindowPos` on Windows; commands with per-command hotkeys | — | M1 |
| Emoji | emojibase keywords, inserted by paste | MIT | M1 |
| Calculator, currency (CAD), units | Spike calculator → `fend-core` or `numbat`; daily ECB rates cached offline | MIT / Apache | M1 |
| Clipboard history | Watch the pasteboard, skip concealed types, SQLite encrypted at rest; could retire the Maccy fork | — | M1 |
| Quicklinks | Keyword plus a `{query}` template, in config | — | M1 |
| !bangs | ReBang's merged database compiled in; `!x q` and `q x!`; trigger completion; also a no-match fallback (spike: done) | Kagi bangs are MIT; check DDG's terms before bundling their list | M1 |
| SVG brand logos | simple-icons offline (about 3.3k, CC0) plus svgl.app on demand; copy as SVG, PNG or text | CC0 / MIT | M1 |
| Date and time glance | Empty-query header strip ("Wed, Sep 30 · 04:02"), time zones via `jiff` | — | M1 |
| Typed URL opened directly, ranked first | Spike: done | — | M1 |
| Private favicons | Fetch from the site's own origin only, plus your deny-list | — | M1 |
| Settings search and ⌘K | ⌘K action panel on every result; settings rendered by the core, so they're searchable | — | M1 |
| AI | Chat and in-place commands; OpenAI-compatible, Anthropic, Ollama and Apple Foundation Models; MCP client | — | M4 |
| No telemetry | None in the code | — | M0 |
| No auto-update, built from source | Build scripts in the mactools/wintools style | — | M0 |
| Identical Mac/Windows shortcuts | The core owns keymaps; `primary` modifier | — | M1 / M2 |

**Beyond: borrowed from the best** (`research/features.md` §4)

| Feature | Borrowed from | Milestone |
|---|---|---|
| An alias and hotkey for any command (`wl` → window left) | Raycast | M1 |
| Fallback commands: web, bang, file search | Raycast, Vicinae | M1 |
| Import your `raycast_export.json` (quicklinks, hotkeys, snippets) | SuperCmd, Asyar | M1 |
| Inline answer cards: math and currency update live as you type | — | M1 |
| Deep links (`<name>://…`) callable from Shortcuts, AutoHotkey or the browser | — | M1 |
| An inhibit list that releases hotkeys in VMs and remote desktop | Flow, Vicinae | M1 |
| Snippets with text expansion | — | M4 |
| File search: Spotlight/`mdquery` on Mac, Windows Search or Everything on Windows | — | M4 |
| Calendar "join next meeting" | Sol | M4 |
| Selected text → actions (translate, bang, AI rewrite) | Alfred Universal Actions | M4 |
| Learned abbreviations: typing "ff" repeatedly teaches it Firefox | Quicksilver | M4 |

**Out of scope:** cloud sync (git plus `app-settings` covers it), an extension store UI beyond a local list, Linux (the core allows it later), and Raycast AI and cloud APIs.

## 6. Phases and effort

The estimates assume one developer on evenings and weekends, with AI agents writing most of the code and you reviewing and testing. Treat them as ±50%.

| Milestone | Contents | Exit criteria | Estimate |
|---|---|---|---|
| **M0 spike** | Rust core, AppKit shell, benchmark | **macOS done** (`spike/README.md`). Windows: a cloaked WinUI 3 window showing 5k items within ≤ 70 MB hidden and ≤ 30 ms to first frame | 1 week (Windows) |
| **M1 Mac daily driver** | Real crate layout (`lc-core`, `lc-match`, `lc-store`, `lc-ffi` via uniffi); the §5 "must have" features except AI; settings UI; TOML config; build script plus mactools integration | You uninstall Wox on the Mac | 6–8 weeks |
| **M2 Windows** | WinUI 3 shell at M1 parity, sharing the same core | Wox and PowerToys Run retired on the PC, with the same shortcuts on both machines | 5–7 weeks |
| **M3 extensions** | node-host, React reconciler, `@raycast/api` subset (§4), script commands, per-extension permissions, install from source at a pinned commit | The chosen top extensions run on both OSes | 5–8 weeks |
| **M4 power features** | AI and MCP, file search, snippets, calendar, universal actions | — | Ongoing |

## 7. Risks

| Risk | Mitigation |
|---|---|
| **Scope creep versus a working Wox** | M1 is judged only by "can I uninstall Wox on the Mac?". |
| **Two UIs drift apart** | The core owns the state machine; add golden view-model tests in Rust. |
| **WinUI 3 memory and cold start** | Measure in M0. The fallback is Win32 with DirectWrite for the results list only. |
| **Raycast API churn and terms** | Build extensions from the MIT source repo at pinned commits. Never use Raycast's backend or AI APIs. |
| **macOS permission friction** | The hotkey uses Carbon and needs no permission. Accessibility (window tiling, paste) and Input Monitoring (snippets) are requested only when the feature is first used. |
| **Lyft-managed Mac (Santa)** | Self-signed "KobeTools Dev" builds run today, as Wox does. Keep work data out of the launcher's history, or honour the private-domain list there too. |

## 8. Decisions for you

**Before M1 starts:**
1. **Name and repo.** My suggestion: a new `KobeTools/<name>` repo, cross-platform, which mactools and wintools add as a submodule and install. Nothing has been published yet.
2. **Licence:** Apache-2.0 (my recommendation) or MIT.
3. **Clipboard:** should the launcher replace your Maccy fork in M1, or keep Maccy?
4. **Window tiling:** keep your BetterModifiers Tab layer driving macOS App Shortcuts (it works today), or move the commands into the launcher so Mac and Windows share one implementation?

**Later:**

5. **Raycast compatibility:** confirm it stays at M3 (§4).

## 9. Suggested next steps

1. Try the spike: `bash ~/Coding/launcher-scope/spike/build.sh && open ~/Coding/launcher-scope/spike/build/LauncherSpike.app`, then press ⌃⌥Space. Each press logs the real hotkey-to-frame time.
2. Answer the decisions in §8. I then turn the spike into the M1 crate layout.
3. On the Windows PC, run the Windows half of the M0 spike before committing to WinUI 3.
