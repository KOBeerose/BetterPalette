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
4. **Raycast-extension compatibility belongs in scope, but as its own later milestone (M3), not v1.** Install only from source at pinned commits, run each extension sandboxed in its own process, and never touch Raycast's backend.
   - The basic tier makes 71% of extensions work, but only 35 of the top 100.
   - Adding menu-bar items, selected text, your own OAuth and AI with your own key reaches 91 of the top 100 on macOS.
   - On Windows the ecosystem caps it at about 61% of extensions.
   - M1 designs the renderer and protocol in Raycast's shape so M3 is a shim. Details in §4.
5. **What nobody else has together**, and so what makes this worth building:
   - Offline DuckDuckGo+Kagi bangs (your ReBang database), including in the no-match fallback.
   - SVG brand logos.
   - Favicons that never leak private domains.
   - No telemetry and no updater, built from source.
   - One config file giving identical shortcuts on Mac and Windows.
   - Native feel on both OSes.
6. **Effort, in full-time person-weeks** (agents speed up UI code, not testing or fidelity work):

   | Milestone | Person-weeks |
   |---|---|
   | Mac daily driver (M1) | 8–12 |
   | Windows at parity (M2) | +6–10 |
   | Raycast compat, macOS basic tier (M3a) | +17–22 |
   | Raycast compat, most of the top 100 (M3b) | +15–23 |

   On evenings and weekends, M1 is a few months and the whole plan is well over a year.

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

## 4. Raycast-extension compatibility: yes, as its own milestone, from source only

Details, numbers and file references are in `research/raycast-compat.md`.

**How it works.**
- A Raycast extension is an esbuild-built CommonJS bundle that leaves `@raycast/api` and `react` out.
- Raycast injects its own runtime for those, and that runtime is proprietary. The npm package is only typings and the CLI.
- A compat host therefore needs three things:
  - its own `@raycast/api` (89 runtime exports);
  - a React reconciler that serializes a JSON view tree;
  - native renderers for about six view types: List, Grid, Detail, Form, ActionPanel and MenuBar.
- Vicinae, SuperCmd, Flare and OpenRay all work this way.

**How much would work (static analysis of all 3,341 extensions):**

| Tier | Adds | macOS: extensions / downloads / top 100 | Windows |
|---|---|---|---|
| MVP | List/Grid/Detail/Form/ActionPanel, preferences, storage, clipboard, toasts, navigation, apps, real Node | 71% / 35% / 35 | 46% / 23% / 24 |
| T2 | Menu-bar items, background intervals, OAuth (own redirect), selected text, Finder selection | 92% / 74% / 76 | 58% / 50% / 53 |
| T3 | AI with your own key, BrowserExtension, WindowManagement | 97% / 94% / 91 | 61% / 66% / 65 |

- **The popular extensions need T2 or T3.** An MVP covers the long tail, not what people actually install.
- **Windows is capped by the ecosystem.** Only 28% of extensions declare Windows, so the ceiling there is about 61% of extensions.
- **Covered is not the same as working.** Plan on 70–85% of statically covered extensions working without per-extension fixes.

**Legal.**
- The extensions are MIT and fine to build from source.
- Raycast's *services* are not: the store API, prebuilt zips, the `*.oauth.raycast.com` proxies and their redirect page. The ToS (§VI, 2026-06-19) forbids scraping and derivative use of them.
- So: install only from your fork of `raycast/extensions` at a pinned commit, use your own OAuth redirect, and no Raycast branding. The few extensions that default to Raycast's OAuth proxy (GitHub, Linear, Slack) need a small patch or a personal access token.

**Security.** This is what sets it apart, now that Vicinae already ships compat on Mac and Windows.
- Raycast and Vicinae run extensions unsandboxed with your full privileges.
- Our design:
  - **One process per extension**, started on demand.
  - Node `--permission` flags, as a seat belt.
  - **An OS sandbox**: an SBPL profile on Mac, AppContainer plus a Job object on Windows.
  - A scrubbed environment: no `GITHUB_TOKEN`, `AWS_*` or `SSH_AUTH_SOCK`.
  - Brokered, prompted access to clipboard, selection and AI.
  - **A capability sheet from static scanning**, re-prompted whenever an update adds a capability.
- 58% of extensions need only network access plus their own storage.
- An extension granted `child_process` (28% of them) is effectively fully trusted, and the UI should say so.

**Supply chain.** This fits your fork-and-audit workflow:
- Sparse-checkout `extensions/<name>` at a pinned SHA.
- Install with `npm ci --ignore-scripts` from its lockfile. In the top 100 that's safe: the install scripts are esbuild, and there are no native addons.
- Build with our own pinned esbuild and record the bundle hash.
- Updates show the source diff, the lockfile diff and the capability diff. You approve each one; there's no auto-update.

**Scope decision.**
- **M1 designs for it without building it.** The native renderer draws a declarative tree whose node types match Raycast's. Our own extension SDK uses the same JSON-over-stdio protocol, so compat later is a shim, not a second UI stack.
- **M3a (macOS MVP):** node-host, reconciler, the MVP tier, the installer and the sandbox. Borrow from OpenRay's MIT shim after an audit. Vicinae's code is GPL: protocol reference only.
- **M3b (top-100 push):** menu-bar items, selection, own-OAuth, AI with your own key, plus a patch overlay and a list of working extensions.
- **Windows** follows for extensions that declare Windows support.
- **Cost:** about 17–22 person-weeks for the MVP and 32–45 cumulative for "most of the top 100 on macOS". That matches prior art: SuperCmd wrote about 20k lines in 5 months; Vicinae took 14 months and still stubs menu-bar items and AI.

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

Units are full-time person-weeks for one developer, with AI agents writing most of the code and you reviewing and testing. Treat them as ±50%.

| Milestone | Contents | Exit criteria | Person-weeks |
|---|---|---|---|
| **M0 spike** | Rust core, AppKit shell, benchmark | **macOS done** (`spike/README.md`). Windows: a cloaked WinUI 3 window showing 5k items within ≤ 70 MB hidden and ≤ 30 ms to first frame | 1 (Windows) |
| **M1 Mac daily driver** | Real crate layout (`lc-core`, `lc-match`, `lc-store`, `lc-ffi` via uniffi); the §5 "must have" features except AI; settings UI; TOML config; a declarative renderer shaped like Raycast's; build script plus mactools integration | You uninstall Wox on the Mac | 8–12 |
| **M2 Windows** | WinUI 3 shell at M1 parity, sharing the same core | Wox and PowerToys Run retired on the PC, with the same shortcuts on both machines | 6–10 |
| **M3a extensions: basic tier** | Node host (one sandboxed process per extension), reconciler, basic `@raycast/api` tier, source-pinned installer, capability sheet, script commands | About 70% of extensions covered statically; 20–35 of the top 100 working on macOS | 17–22 |
| **M3b top-100 push** | Menu-bar items, intervals, selected text, own OAuth, AI with your own key, patch overlay, compat list; Windows for extensions that declare it | Most of the top 100 working on macOS | 15–23 |
| **M4 power features** | AI chat and MCP, file search, snippets, calendar, universal actions | — | Ongoing |

**How to cut it if time is short:**
- Stop after M2. That is already a better Wox for your own use.
- M3 is worth it only if you want specific Raycast extensions. Your Raycast usage data showed little or no use of the 4 extensions you had installed.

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

5. **Raycast compatibility:** worth M3's cost (§4, §6)? Your Raycast usage data suggests it isn't urgent.

## 9. Suggested next steps

1. Try the spike: `bash ~/Coding/launcher-scope/spike/build.sh && open ~/Coding/launcher-scope/spike/build/LauncherSpike.app`, then press ⌃⌥Space. Each press logs the real hotkey-to-frame time.
2. Answer the decisions in §8. I then turn the spike into the M1 crate layout.
3. On the Windows PC, run the Windows half of the M0 spike before committing to WinUI 3.
