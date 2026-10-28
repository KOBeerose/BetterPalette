# BetterPalette: a native, private, cross-platform launcher (landscape, decision, scope)

_2026-09-30. Sources: `research/` (the three studies and the stats TSV) and `spike/` (measured on this Mac). "You" means Taha._

## TL;DR

1. **Build a new launcher.** A Rust core does everything shareable: ranking, indexing, providers, the extension host and the UI state machine. It sits under a thin native shell per OS: Swift/AppKit on macOS and C#/WinUI 3 on Windows. The repo is private, for your own use at work, with no licence. Don't fork a whole app. Lift the hard parts instead, above all Vicinae's Raycast extension runtime; see §10.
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
   - No telemetry and no updater: built from source, or installed from the site's checked download (2026-10-28), updated by running the install command again.
   - One config file giving identical shortcuts on Mac and Windows.
   - Native feel on both OSes.
6. **Effort, in full-time person-weeks** (agents speed up UI code, not testing or fidelity work):

   | Milestone | Person-weeks |
   |---|---|
   | Mac daily driver (M1) | 8–12 |
   | Windows at parity (M2) | +6–10 |
   | Raycast compat, macOS basic tier (M3a) | +9–12 (lifting Vicinae's runtime) |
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
  - No updater at all: you build from source, as with your other tools, or (since 2026-10-28) re-run the site's install command, which checks the download's sha256. Nothing in the app checks for or fetches updates.
- **Privacy defaults:**
  - No telemetry code.
  - Favicons fetched only from the site's own origin (CmdPal's pattern), with your private-domain list (`lyft`, `!lyft.com`) blocking fetches entirely.
  - Clipboard history skips concealed and password-manager content, and is encrypted at rest.
- **Config:** one TOML file, watched for changes, backed up by your `app-settings` repo. Shortcuts are written once as `primary+…`, meaning ⌘ on Mac and Ctrl on Windows.

**Licence:** none. The repo is private and for your own use (decision 2). Distribution is what triggers the GPL, so while BetterPalette stays private and personal, code from GPL projects (Vicinae, Wox, look, Asyar) can be reused, not just read. Keep a `THIRD_PARTY.md` noting where each piece came from, in case this ever gets shared.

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
| **M3a extensions: basic tier** | Vendored Vicinae runtime (manager, reconciler, `raycast-api-compat`) at a pinned commit; our Rust host for `tsapi.fig`; native renderers; one sandboxed process per extension; source-pinned installer; capability sheet; script commands | About 70% of extensions covered statically; 20–35 of the top 100 working on macOS | 9–12 (was 17–22 before the bake-off) |
| **M3b top-100 push** | Menu-bar items, intervals, selected text, own OAuth, AI with your own key, patch overlay, compat list; Windows for extensions that declare it | Most of the top 100 working on macOS | 15–23 |
| **M4 power features** | AI chat and MCP, file search, snippets, calendar, universal actions | — | Ongoing |

**How to cut it if time is short:**
- Stop after M2. That is already a better Wox for your own use.
- M3 is worth it only if you want specific Raycast extensions. Your Raycast usage data showed little or no use of the 4 extensions you had installed.

### M1 progress (2026-09-30)

**Done, in `core/` + `macos/` and installed to `~/Applications/BetterPalette.app`:**
- **Shell:**
  - Menu-bar icon and menu, Settings window, launch at login.
  - Hotkeys: ⌃⌥Space, and ⌃⌥V for clipboard.
  - ⌘A/C/X/V/Z in the field, and the ⌘K action panel.
  - ↵ / ⌘↵ / ⇧↵ actions, ⌘1–9 to pick a result.
- **Root search:**
  - Apps, deduped by bundle ID.
  - 51 System Settings panes.
  - 13,296 bangs.
  - Calculator, and currency (ECB, default CAD) and unit conversion (36 core tests).
  - Direct URLs, quicklinks, world time, and a Spotlight file-search fallback.
  - An empty-query glance: date, time, recents and commands.
- **Modes:**
  - Clipboard history: SQLite, owner-only file, skips concealed and password-manager content, pinning, type filters, preview pane, paste into the previous app.
  - Emoji: 1,919 of them, with macOS's own names.
  - SVG logos: 3,464 from simple-icons, as SVG, PNG or hex.
  - Files.
- **Other:** optional window commands (off), an app icon, and `--selftest` / `--snapshot` for headless checks.

**Still open in M1:**
- **Frecency isn't saved yet.** Recents are saved, but ranking history resets on relaunch.
- **Clipboard encryption at rest.** For now the file is owner-only.
- **A hotkey recorder.** Today only presets are offered.
- **Config format:** it is JSON, where the plan said TOML.
- **Core structure:** it's still one crate with a C ABI, not the planned crate split and uniffi.
- **Favicons:** there aren't any yet, so no fetches happen at all.
- **Snippets and AI** are M4.

### M3a progress (2026-09-30): the first slice of Raycast extensions

**Working end to end with svgl, built from `raycast/extensions@29c078c4`:**
- **Runtime:** Vicinae's `extension-manager.js`, vendored unmodified (`vendor/vicinae-runtime/`, v0.29.0 `c3415a3`).
  - It is driven from Swift (`macos/Sources/Extensions/ExtensionHost.swift`) over the stdio protocol from the bake-off.
  - There is no Rust in the loop yet: the host lives in the shell for this slice.
- **Pinned Node v22.23.1:**
  - Downloaded off the main thread the first time an extension runs, with progress in the HUD.
  - sha256-checked against the pin in Vicinae's CMakeLists, and only `bin/node` is kept.
- **Installer:** `scripts/install-extension.sh <name>`.
  - Takes a temp copy of the pinned source, runs `npm ci --ignore-scripts` and our pinned esbuild 0.25.9.
  - Sparse checkouts miss `assets/`, so it reads them from the pinned commit.
  - It writes `extensions.lock.json` with the commit, bundle sha256s and lockfile sha256.
  - It prints a static capability scan: child_process, fs, homedir, network, AppleScript, swift:/rust:, clipboard, selection, OAuth, AI and env.
- **Host services:**
  - Storage, persisted per extension.
  - Clipboard copy, paste and read. Concealed copies are marked so our history skips them.
  - Open URL, file or app; show in Finder; default app.
  - Toasts, HUD, closeMainWindow and popToRoot.
  - push/popView, and `setSearchText`.
  - confirmAlert, as an NSAlert.
  - Unimplemented requests get `null` and are logged, so nothing hangs.
- **Events back to the extension:**
  - `EventCore/handlerActivated {id, args}` covers actions, `onSearchTextChange [text, eventCount]`, dropdown `onChange [value]`, `onSelectionChange [id]` and pagination.
  - `UI/viewPoped` covers going back.
- **Rendering** (`ExtensionView.swift`):
  - List and grid items become palette rows, with sections.
  - Icons can be remote (fetched lazily only for rows actually drawn, cached on disk, never for private domains), asset files (with `@dark` variants), `data:` URIs, file icons, or built-in `Icon` names mapped to SF Symbols.
  - The action panel feeds ⌘K, ↵ and ⌘↵, and each action's own shortcut works.
  - The dropdown is on ⇥ / ⇧⇥, and its value is stored when `storeValue` is set.
  - Empty views and their actions, the `detail` markdown view, and list-item detail in the side pane.
  - Filtering is Raycast-style and local unless the extension handles search itself.
  - Loading shows in the footer.
- **Test:** `BetterPalette --ext-test svgl/index` measured the following on this Mac:
  - 1,007 items in 41 sections.
  - First render in 0.42 s and the complete render in 1.5–2.5 s. The spread is network fetch time; the pinned Node download added about 2.4 s the one time it ran.
  - Local filter plus rows in 1.5 ms. The first row build after a render takes about 24 ms; a cached one takes 0.2 ms.
  - The dropdown change to "Software" re-rendered 287 items.
  - "Copy SVG Text" ran through the handler, and the extension fetched and copied 9,453 chars (captured, not written).
  - Push to 2 views and pop back to 1 both worked.
  - Unimplemented requests seen: 0.
  - `--snapshot` adds shots 20–22 for svgl.

**Missing from this slice** (several of these are now done: see "M3a: broader compatibility" below):
- **No OS sandbox yet** (done: "Extension sandbox" below). There's no `sandbox-exec`/SBPL profile and no Node `--permission`. What there is: one Node process per running command (ended when you leave it, or 8 s after the palette hides) and a scrubbed environment (`HOME`, `PATH=/usr/bin:/bin`, `LANG`, `TMPDIR`). An extension can still read your files and reach the network as you.
- **Unsupported command types and APIs:**
  - Menu-bar commands are skipped.
  - Forms show a placeholder row (done).
  - OAuth: `getTokens` returns nothing, and `authorize` isn't implemented.
  - AI and `getSelectedText` are unsupported.
  - BrowserExtension, WindowManagement, FileSearch, `Application/list`, `launchCommand` and `runInTerminal` are stubs (`Application/list`, `launchCommand` and `getActiveWindow` are done).
- **Rendering gaps:**
  - **Grid layout:** grids render as list rows, and `columns`, `aspectRatio` and `fit` are ignored (done).
  - Detail metadata, tag colours and accessory icons aren't drawn (metadata and tag colours done).
  - ⌘K has no section headers; duplicate titles get their section appended instead.
  - Action submenus are flattened, and their `onOpen` isn't fired (done).
  - AppKit's SVG renderer can't draw a few icons, e.g. svgl's GitHub icon, which uses a 4-digit `#rgba` fill.
- **No preferences UI** (done). Defaults come from the manifest. Overrides go in `extensions/<name>/preferences.json`. A command with required preferences and no value shows what's missing.
- **Update flow:** no source, lockfile or capability diff yet. Re-running the installer just rebuilds.
- **Architecture:** the host lives in Swift, not the Rust core. There's no snapshot diffing either, so each render re-parses the whole tree off the main thread; svgl's is 5 MB.

### Extension sandbox (2026-09-30)
Each extension command's Node process runs under `sandbox-exec` with a profile built from its install-time capability scan (`macos/Sources/Extensions/ExtensionSandbox.swift`, toggle in Settings → Features).

`--sandbox-probe` checked it against svgl's real profile:
- **Allowed:** its own `package.json` and `/etc/hosts`.
- **Denied with `EPERM`:**
  - `~/.zshrc`, `~/.ssh` and `~/Documents`;
  - BetterPalette's `secrets.json` and `clipboard.sqlite`;
  - running `/bin/ls`;
  - writing into `$HOME`.

Extensions whose scan found `child_process` or AppleScript may run programs. Those with `homedir` may read the home folder, but never BetterPalette's private files or any extension's `preferences.json`, `storage.json` or `state.json`; `--sandbox-probe` checks that too, under a `with_homedir` key.

### M3a: broader compatibility (2026-09-30)
Thirteen more extensions from `raycast/extensions@29c078c4`, picked for popularity, no OAuth, and view or no-view commands; all but Timezone Converter also declare Windows. Each was installed with `scripts/install-extension.sh` after reading its capability summary. None needs `child_process`. Emoji Kitchen's `homedir` hit is its "Save to Downloads" action, which the sandbox denies. Color Picker's native Swift module isn't built.

**Compatibility** (`--ext-test` on each main command; unimplemented requests from `extensions.log`; superseded by the M3b table below):

| Extension | Command (view) | Status | Notes |
|---|---|---|---|
| svgl | index (Grid) | Works | 1,007 logos in 41 sections as a 6-column grid, like Raycast's. Filtering takes 1.3 ms, the dropdown re-renders, Copy SVG Text copies 9,453 chars, and push/pop works. |
| Hacker News | frontpage (List) | Works | 30 stories; Open in Browser. hnrss.org sometimes answers `rss-parser` with 429/502, which is server-side. The optional Readwise token is set in the preferences form. |
| Lorem Ipsum | paragraphs, words (no-view) | Works | Copies the text and shows a toast. ai-generate needs Raycast AI. |
| Color Picker | convert-color, color-names (List) | Partial | Converting and naming a typed colour work. `UI/getSelectedText` is unimplemented, but the extension falls back. pick-color and extract-color need its Swift module ("Failed picking color"). The menu bar is skipped, and generate-colors needs AI. |
| Unicode Symbols | index (Grid) | Works | Glyph tiles in 5 columns; copy and paste into the frontmost app. It used to loop on errors because `getFrontmostApplication` got null. |
| Emoji Kitchen | index (Grid) | Works | 619 emoji in 8 columns; Explore pushes a 5-column mashup grid. Save to Downloads is blocked by the sandbox. |
| tldr | search (List → Detail) | Works | 7,342 pages cached in its support folder; searching works. View Page pushes a Detail with markdown, code and 3 metadata rows. |
| Cheatsheets | show-cheatsheets (List → Detail) | Works | 349 sheets; Open Cheatsheet shows a 3 KB markdown Detail with code blocks. |
| World Clock | query-world-time (List + detail) | Works | 597 zones with avatar icons. The side detail shows its clock SVG and metadata. The menu-bar command is skipped. |
| HTTP Status Codes | index (List) | Works | 63 codes in 5 sections; copy and open. |
| Timezone Converter | index (Detail, Form) | Works | A Detail with the world map, and its metadata in a right-hand column. The "Add Timezones ›" submenu opens as a list. The Set Custom Time Form (typed date plus a dropdown) submits, and the Detail updates. |
| Kaomoji Search | index (List) | Works | 1,823 kaomoji; paste and copy. |
| Wikipedia | search-page, open-page, random-page | Works | Search, then a Detail with the article image. open-page asks for its required `title` argument. random-page calls `launchCommand(open-page, {title})`. |
| Currency Exchange | index | Needs a key | Its required provider and API key open the preferences form on launch; not run further without a key. |

Unimplemented requests seen across all of them: `UI/getSelectedText` (Color Picker's convert-color), once.

**Host gaps fixed** (`macos/Sources/Extensions/`):
- **Preferences** (`ExtensionForms.swift`, `ExtensionRegistry.swift`):
  - When required preferences are missing, a native form opens instead of an error. It also opens from ⌘K → Configure Extension (⌘⇧,) in every command, from ⌘↵ on a command in root search, and from `openExtensionPreferences()` / `openCommandPreferences()`.
  - It covers textfield, password, checkbox and dropdown; appPicker, file and directory are edited as text. Saving writes `extensions/<name>/preferences.json`, created 0600 before any value is written, passwords included and no Keychain. The command then starts, or restarts through `ExtensionHost.relaunch()`.
  - Required command `arguments` use the same form.
- **Grid** (`ExtensionGrid.swift`): custom-drawn tiles with Raycast's columns, aspectRatio, fit and inset, per section. Tile content is an image or a `{color}`, with title and subtitle underneath. Arrow keys move in 2D, and only visible tiles are drawn and fetched.
- **Detail** (`ExtensionMarkdown.swift`):
  - Markdown blocks: headings, lists, quotes, code, rules and tables. Inline styles and links come from Foundation's parser.
  - Images from assets, files, `data:` and http(s). Raycast's `raycast-width/height` and `<img width height>` size hints are honoured.
  - Metadata: labels, links, coloured tag lists and separators. In a full Detail they go in a right-hand column (NSTextTable); in List.Item.Detail, under the markdown.
  - All of it goes into the existing DetailView.
- **Forms**:
  - Text, password, text area, checkbox, dropdown, date (typed, parsed by JS `Date`), tag picker and description fields.
  - onChange with event counts, controlled values, `storeValue`, and Action.SubmitForm with every field's value.
- **APIs** (`ExtensionHost.swift`):
  - `Application/list` via NSWorkspace, and `WindowManagement/getActiveWindow` for `getFrontmostApplication`.
  - `Command/launchCommand` into another command of any installed extension, with arguments and launchContext.
  - `openExtensionPreferences` and `openCommandPreferences`.
  - Action submenus open as a filterable list and fire `onOpen`.
- **Icons and SVG:** `fill="transparent"` (which AppKit draws black) and themed `data:` URIs. Emoji and other text used as an image is drawn as a glyph. Date accessories show as relative time.
- **Installer** (`scripts/install-extension.sh`):
  - A sparse checkout is missing files such as `package-lock.json`, assets and data. They're read from the pinned commit in one batched fetch.
  - `swift:*`/`rust:*` imports stay external.
  - Dynamic `import("swift:…")` is flagged as native.
- **Sandbox:** even with `homedir`, an extension can't read any extension's `preferences.json`, `storage.json` or `state.json`. `--sandbox-probe` now checks a homedir profile as well.
- **Tests:** `--ext-test` is generic now (see README), and svgl keeps its deep check. `--snapshot-ext` renders any extension state.

**Palette hooks** (`Palette.swift`, kept small):
- The grid view: added next to the results, mirrors `results.selected`, and gets arrow keys.
- Detail text comes from `ExtensionView.detailAttributed`.
- The preferred selection is restored after a form edit.
- `openExtension(_:configure:launch:)`: no-view commands with missing preferences or arguments open the form, and launchCommand is routed back into it.
- Root search's ⌘K has Configure Extension.
- ⌘A/C/X/V act on the focused text, so pasting into a password field works.
- Views.swift is unchanged.

**Remaining gaps:**
- Not implemented: menu-bar commands, OAuth, AI, `getSelectedText`, and native `swift:`/`rust:` modules.
- Toast actions: Vicinae's runtime doesn't send them.
- There's no real date picker (dates are typed) and no file picker.
- Grid `selectedItemId` is ignored, and so are list accessory icons.
- In a form edit, ⌫ on an empty field cancels the edit rather than saving an empty value.
- An extension's Cache and supportPath live in the real `support/<name>` folder even in test runs; only storage, state and preferences are isolated.
- The action-running step of `--ext-test` can hit a stale handler while an extension is still refreshing in the background (tldr's first run after its page cache expires). `--ext-delay` covers it.

### M3b: selection, AI, menu bar, OAuth (2026-09-30)

**How it hooks in.** Vicinae's runtime stubs `AI`, `MenuBarExtra` and `getSelectedFinderItems`, drops toast actions, and points OAuth at raycast.com. Rather than patch the vendored file, `macos/Sources/Extensions/bp-overlay.js` (ours, bundled next to it) is preloaded with `node -r`. Node runs preloads in worker threads too, so in each extension worker it wraps the `Module.prototype.require` that `patch-require.ts` installs, and `@raycast/api` resolves to the compat module with those exports replaced. They talk to the host over the extension's own RPC transport with `BP/*` methods (`ExtensionHost.swift`).

**Implemented** (`macos/Sources/Extensions/`):
- **Selected text** (`UI/getSelectedText`): `Selection.text` (AX, then ⌘C with the clipboard put back) on the app that was frontmost when the command opened (`ExtensionHost.sourceApp`). Failures reject with a real `Error`. **Finder selection** (`getSelectedFinderItems` → `BP/getSelectedFinderItems`): asks Finder over Apple Events when Finder was that app, else "Finder isn't the frontmost application", as Raycast does. Tests stub both (`BP_TEST_SELECTION`, `BP_TEST_FINDER_SELECTION`) and never touch the real selection or clipboard.
- **AI** (`ExtensionAI.swift`): `AI.ask` → `BP/aiAsk`, answered by `AIChat` with the provider in Settings → AI. It streams as `BP/aiChunk` deltas (`.on("data")`), and the reply is the whole answer, so `useAI` works with or without `stream`. `AI.Model` and `creativity` are ignored. `environment.canAccess(AI)` is true, so extensions call it and show our "No AI provider is set up…" error when AI is off. A neutral system prompt replaces the chat persona (`AIChat.system` became settable, a one-word change in `AI.swift`). An answer that is one ```json fence, when the prompt didn't ask for Markdown, is unwrapped: Apple's model fences "output only JSON" answers. It gives up after 120 s.
- **Menu-bar commands** (`ExtensionMenuBar.swift`):
  - `MenuBarExtra` and its Item, Section, Submenu and Separator become host elements. The command loads like a view command, and its tree becomes an NSMenu: section headers, separators, submenus, subtitles, icons (template for Raycast icons and text tints), shortcuts, tooltips, ⌥ alternates, and disabled items without `onAction`. One NSStatusItem per command, with its title, icon and tooltip.
  - Activation: ↵ in root search, or ⌘K → Activate / Deactivate Menu Bar Command. It's stored as `menubar.<command>` in `extensions/<name>/state.json` and restored at launch, from `ExtensionMenuBar.shared.sync`, which is called on each index rebuild.
  - Refresh: the first run is a background launch, then every manifest `interval`; opening the menu runs it again (user-initiated) if it isn't running. A refresh reloads the command inside the running Node process (`ExtensionHost.reload`: Manager/unload + Manager/load, about 0.9 s), with messages from the old session dropped.
  - The process stays up when the interval is under 5 minutes, at about 100–115 MB RSS. Otherwise it ends 20 s after the command stops loading. A click on an item whose command has stopped runs the command again, finds the item by position and title, and fires its `onAction`.
- **OAuth PKCE** (`ExtensionOAuth.swift`):
  - The runtime's `PKCEClient` makes the verifier, the S256 challenge and the state; the overlay sets its redirect URI to `betterpalette://oauth?package_name=Extension`.
  - `OAuth/authorize` opens the URL, rewriting a raycast.com redirect_uri to ours, and waits up to 10 minutes. The redirect comes through `DeepLinks.handlers` (the lead's `DeepLinks.swift` owns the `betterpalette://` registration and the URL type), and its state picks the request.
  - While it waits, `ExtensionHost.stop()` defers itself (the palette hides when the browser takes focus). After `setTokens`, the host stops and the command reopens in the palette.
  - Tokens: `extensions/<name>/oauth.json`, written 0600 through a temp file and rename, one entry per providerId, `updatedAt` in seconds. Never the Keychain; the homedir sandbox rule denies `oauth.json` like `preferences.json`.
  - `*.raycast.com` authorization URLs (the `*.oauth.raycast.com` proxies) are refused with "needs a personal access token". If the extension declares a password preference (the PAT path of `OAuthService`), the preferences form opens. The installer warns when a bundle contains those proxies.
- **Toast actions**: the overlay's `Toast` and `showToast` send `primaryAction` / `secondaryAction` (`BP/toastActions`), including ones set later (`toast.primaryAction = …`). They show in ⌘K with their shortcuts, and the shortcuts work, for the current toast; a new toast or `hideToast` clears them. Running one sends `BP/toastAction`.
- **launchCommand**: other extensions' commands, `UserInitiated` (opens in the palette) and `Background` (`ExtensionBackground`): no-view commands run headless, active menu-bar commands refresh, and view commands are refused as in Raycast.
- **Smaller fixes**:
  - Raycast `Icon` names missing from Vicinae's enum (`Icon.Globe`, …) were `undefined`; the overlay returns their kebab-case names.
  - Raw `{light, dark}` image sources are handled.
  - `LocalStorage.getItem` of a missing key is `undefined`, not `null` (a nil reply now has no `result`). Google Search crashed on `null`.
  - An uncaught error shows its message ("Lorem Ipsum: No AI provider…") instead of "exited prematurely".
  - Node processes are ended when the app quits, so tests no longer orphan them.
  - `vicinae_path` comes from the extension's folder, which lets the self-test extension live in a temp dir.

**Hooks outside `Extensions/`:**
- `Palette.swift`, 3 lines: `ExtensionMenuBar.shared.sync {…}` in `reloadIndexes`; a menu-bar branch at the top of `openExtension`; `+ ExtensionMenuBar.paletteActions(for:)` in root ⌘K.
- `AI.swift`: `private let system` → `var system`.
- `scripts/build-macos.sh`: one `cp` of `bp-overlay.js`.
- `main.swift` is untouched.

**Compatibility** (all installed extensions, `raycast/extensions@29c078c4`; 35 `--ext-test` runs plus `@selftest`; 0 unimplemented requests in any of them). The six new ones were picked from the top 100 by downloads for needing selection or the menu bar, with no OAuth or `child_process`:

| Extension | Command | Status | Notes |
|---|---|---|---|
| svgl | index (Grid) | Works | 1,008 logos in 41 sections; filter 3.6 ms; dropdown, Copy SVG Text (9 KB) and push/pop as before. |
| Hacker News | frontpage | Works | 30 stories; Open in Browser. |
| Lorem Ipsum | paragraphs, words | Works | Copy and toast. |
| Lorem Ipsum | ai-generate (AI) | **Works now** | Apple on-device wrote about 2,000 chars in 10–20 s and copied them. With AI off: "Lorem Ipsum: No AI provider is set up…". |
| Color Picker | convert-color (selection) | **Works now** | With `#ff8800` selected it lists 12 formats (`#F80`, `rgb(255, 136, 0)`, …); copy works. |
| Color Picker | generate-colors (AI, Grid) | **Works now** | "sunset over the ocean" → 10 colour tiles in 3.5–29 s. Apple's model often stalls on this prompt: 5 of 9 runs hadn't finished after 30–120 s, and one streamed 789 chars in 2 min before our timeout. A failure shows the extension's "Report Error" toast action in ⌘K. |
| Color Picker | menu-bar | **Works now** | "Pick Color", a Recent Colors section with tinted swatches and their shortcuts, and Configure Command. Clicking Pick Color background-launches pick-color. |
| Color Picker | pick-color, color-names | Partial | pick-color needs the Swift module ("Failed picking color"); color-names works. |
| Unicode Symbols | index (Grid) | Works | Paste is captured. |
| Emoji Kitchen | index (Grid) | Works | 619 emoji; Explore pushes. |
| tldr | search → Detail | Works | 7,342 pages; View Page. |
| Cheatsheets | show-cheatsheets | Works | 349 sheets → Detail. |
| World Clock | query-world-time | Works | 598 zones; Copy Time once timeapi.io answers (`--ext-delay 3`). |
| World Clock | query-world-time-menu-bar | **Works now** | Interval 10 s, so the process stays up. With a starred zone, the button reads "Tokyo Tue 09-01 11:28" with its day icon, and the zone opens a 5-item submenu. Reload is in-process (0.9 s, same pid); clicking "Timezone" after a stop runs the command again and copies `Asia/Tokyo`. |
| HTTP Status Codes | index | Works | 63 codes. |
| Timezone Converter | index | Works | Detail and submenu. |
| Kaomoji Search | index | Works | 1,823 items. |
| Wikipedia | search-page, random-page | Works | random-page → launchCommand(open-page). |
| Currency Exchange | index | Needs a key | Preferences form. |
| Google Search (new) | index, searchSelectText (selection) | Works | Search suggestions; the selected text opens a Google search. Stored history works after the `undefined` fix. |
| JSON Format (new) | formatSelection, formatSelectionAndShow (selection), index (Form) | Works | Formats the selected JSON, copies it, or shows it as a Detail. |
| Change Case (new) | change-case (selection), convert-camel-case | Works | 21 cases of the selected text; paste/copy. |
| My IP (new) | index, menubar | Works | Menu bar: the public IP as its title, address and adapter sections, a submenu; a click copies the address. |
| Weather (new) | index, menubar | Works | wttr.in. Menu bar: "14 °C" with a template cloud icon, and 7 sections (conditions, temperature, air, sun, moon, forecast, location). |
| Word Count (new) | count (selection, Form) | Works | Counts the selected text. |

**Tests:**
- `--ext-test @selftest` runs a built-in extension through the real runtime, overlay and sandbox, and passes:
  - the authorization URL carries our redirect, `code_challenge_method=S256`, the challenge and the state; sha256(verifier) equals the challenge (43-char verifier);
  - the redirect is matched by state, and the code reaches the extension;
  - `setTokens`/`getTokens` round-trip (`updatedAt`, `isExpired`), `removeTokens` leaves `{}` in a 0600, isolated `oauth.json`;
  - Raycast's proxy is refused;
  - the toast action (⌘R) runs its handler;
  - `AI.ask` streams, and the chunks join to the answer;
  - `canAccess(AI)`, the selection and Finder stubs, and `launchCommand` into lorem-ipsum (background), wikipedia (user) and a refused background view command.
- Each menu-bar command's report includes Activate/Deactivate and the `state.json` value.
- `--sandbox-probe` stays green and now also checks another extension's `oauth.json` (EPERM, with and without homedir).

**Remaining gaps:**
- The ⌘C fallback of `Selection` posts ⌘C while the palette panel is key. Apps without AX selected text (Electron) may get the palette's own selection; the AX path covers native apps. That's in Selection.swift.
- AI: no per-request temperature or model, and no `AI.Model` routing. The chunks of a fenced answer still contain the fence (only the final answer is unwrapped). Apple's model is slow cold (about 7 s for 11 chars) and occasionally stalls.
- Menu bar:
  - A kept-alive command costs about 100 MB, in its own process.
  - Raycast's "refresh when the menu opens" is approximated: the cached menu shows at once and updates in place when the new render arrives.
  - Alternates need the ⌥ key and the same key equivalent.
  - No `MenuBarExtra.Item` right-click `onAction` type, and no per-command enable/disable in Settings (by design, it's ⌘K only).
- OAuth: only PKCE with our custom scheme, so providers that require an https redirect (Google needs a reverse-DNS scheme; Slack needs https) need an OAuth app that accepts `betterpalette://`. After sign-in the command reopens in the palette, but launch arguments aren't re-asked. No refresh-token helper beyond what the extension does itself.
- Toast actions show only in a view command's ⌘K. A no-view command's toast actions aren't reachable once the palette has closed.
- launchCommand(Background) of a view command is refused, as in Raycast. A menu-bar target that isn't active is a no-op.
- Not implemented: BrowserExtension, WindowManagement beyond the active window, native `swift:`/`rust:` modules, `runInTerminal`, FileSearch (the first four: see the next section).

### M3b, round 2 (2026-10-01): WindowManagement, BrowserExtension, native modules, file APIs

**How it hooks in.** As before: `bp-overlay.js` replaces the exports, and the host answers new `BP/*` RPCs. The sandbox is unchanged: the extension's Node process never touches windows, browsers or other apps itself. Each new host API is also gated on the install-time scan: only an extension whose `extensions.lock.json` lists `windows`, `browser` or `native` may call WindowManagement, BrowserExtension or a native module. Otherwise the call is refused with "reinstall it". The installer gained the `browser` and `windows` keys, and it lists which native functions are answered and which are missing.

**Implemented** (`macos/Sources/Extensions/`):
- **WindowManagement** (`ExtensionWindows.swift`, Accessibility; the AX helpers are duplicated from `WindowCommands.swift`):
  - `getActiveWindow`, `getWindowsOnActiveDesktop` (front to back), `getDesktops`, `setWindowBounds` (position and/or size, `desktopId`, `"fullscreen"`), plus `DesktopType` and `canAccess`.
  - macOS has no public Spaces API, so each display is one desktop (its current Space). `id` and `screenId` are the CGDirectDisplayID, `size` is the visible area (no menu bar or Dock), and the active desktop is the one holding the focused window, else the one under the mouse.
  - Positions are relative to the top-left of the desktop's visible area. So `{0, 0, size}` fills it, a position read from a window round-trips (save and restore layouts), and `desktopId` moves the window to that display. Raycast doesn't document its coordinate space; this is the model window-layouts assumes.
  - Only standard windows on the current Spaces, never our own. Window ids are CGWindowIDs, via the private `_AXUIElementGetWindow` (which Rectangle and AltTab use). AX calls run off the main thread with a 0.5 s timeout per app. Without Accessibility permission, calls reject with where to grant it.
- **BrowserExtension** (`ExtensionBrowser.swift`, Apple Events, no browser extension):
  - Supports Safari (and Technology Preview), Chrome, Arc, Edge, Brave, Vivaldi and Chromium. Only a browser that's already running is asked: the app you came from if it's a browser, else the one with the frontmost window.
  - `getTabs`: title, URL and the active flag per window, in 3 Apple Events per window. Chrome-family incognito windows are skipped. Tab ids are small numbers kept in memory, so `getContent({tabId})` finds the tab again.
  - `getContent`: `text`, `html`, or `markdown` (the default) of the main content, via a small in-page script run by `execute javascript` / `do JavaScript`; `cssSelector` works with text and html. Checked in a headless WKWebView: headings, links, emphasis, code, lists, quotes, tables and images.
  - That needs the browser's "Allow JavaScript from Apple Events", which is off by default. The error says where to turn it on: Chrome-family View → Developer, or Safari's Develop menu once web-developer features are shown. Automation denials point to Privacy & Security → Automation.
  - Privacy: nothing is cached or logged beyond the method name, and only scanned extensions may call it.
- **Native `swift:` modules** (`ExtensionNative.swift`):
  - Static imports were bundled as `require("swift:…")` and crashed the whole command at load. Now the overlay's require hook answers them, and `import("swift:…")` too. Each module is a stub whose implemented functions go to `BP/native`; any other function rejects with "needs Raycast's native module X (fn), which BetterPalette doesn't build", so only that command breaks.
  - Native today:
    - `color-picker.pickColor`;
    - `SafariTabs.getLocalTabs` (Safari; never launches it);
    - `fullscreen.fullScreen` (large type on the screen under the mouse; a click or Esc closes it);
    - `movecursor.moveCursor`;
    - `Location.getLocationFromAddress` (CLGeocoder);
    - `QuitAllButFocused.quitButFront`;
    - `contacts.fetchAllContacts`, which asks once per extension ("Share your contacts with …?", remembered in its `state.json`, which the sandbox denies to the extension).
- **Files, apps, Terminal** (`ExtensionHost.swift`, overlay):
  - **`trash()` used to delete.** Vicinae's runtime does `rm -r`. Now it moves the items to the Trash (`FileManager.trashItem`). Inside the extension's own data, support or temp folders, or with the sandbox off, it just happens. Anywhere else an alert lists the items first, because the extension couldn't write there itself. `Action.Trash` uses it too.
  - `open(target, application)`: Raycast's Application objects (`bundleId`/`path`) were ignored, because Vicinae reads `.id`. App names are looked up in the usual folders, and URLs with spaces are percent-encoded. `Action.Open` honours `application` (Vicinae read `app`) and closes the window.
  - `showInFinder`, `Action.ShowInFinder` ("Show in Finder"), `file://` paths, and an error for a missing file.
  - `runInTerminal` and `Action.RunInTerminal` (Vicinae's API; Raycast has none). The command runs outside the sandbox, so you always see it, quoted, and are asked. It then runs from a private, self-deleting `.command` file in the app that opens those (Terminal), with no Apple Events needed. Raycast extensions that roll their own (`osascript … do script`) still need `child_process`.
  - `Tool` and `captureMemorySnapshot`, which the compat module lacked. All 88 of Raycast's runtime exports now resolve (checked with `in`, since Vicinae answers unknown names with a throwing stub).

**Compatibility** (`raycast/extensions@29c078c4`, `--ext-test` against the fixtures; 0 unimplemented requests in all of them):

| Extension | Command | Status | Notes |
|---|---|---|---|
| Window Layouts (new) | horizontal-50-50, grid-3x3, centered-focus, pip (no-view) | Works | The two resizable fixture windows on the active desktop are tiled. The fixed-size one and the one on display 2 are left alone. |
| Window Layouts | pick-layout (List) | Works | Lists the active desktop's windows and layouts; "Horizontal 70" → Apply Layout tiles them. With `BP_TEST_REAL_WINDOWS=1` it listed the real Chrome and Cursor windows (read only). |
| Window Layouts | save-layout (Form) → restore-layout | Works | Saves 2 windows and restores them to the same positions (round trip). |
| Create Link (new) | copy-markdown, copy-plain-text (no-view), show-tabs (List) | Works | `[title](url)` of the active tab, copied; the list shows both tabs with "Active". |
| Reader Mode (new) | open-current-tab | Works | Reads the active tab and fetches its URL (the fixture's example.com page is a 404, shown as its error). |
| Fullscreen Text (new) | fullscreen-text, fullscreen-selection | Works | Large type of the argument or the selection. |
| Move Cursor to Next Display (new) | move-cursor-next-display | Works | "Cursor moved to next display." (no warp in tests). |
| Single Focus (new) | index | Works | Its confirm alert, then quits 9 apps (captured, nothing quit in tests). |
| Safari (new) | cloud-tabs | Works | Local tabs through `getLocalTabs`. The iCloud tabs need its own SQLite read of `~/Library/Containers/com.apple.Safari`, which needs Full Disk Access. |
| FaceTime (new) | call (Form) | Works | Contacts through the consent prompt (a fixture contact in tests). |
| Menubar Weather (new) | menubar-weather (menu bar) | Works | City → `getLocationFromAddress` → "18℃" with sections and the forecast submenu. |
| Color Picker, svgl, Hacker News, tldr, @selftest | as before | Works | Regression runs after the overlay change. |

**Tests:**
- `--ext-test @compat`, a built-in extension through the real runtime, overlay and sandbox, checks all of the above against fixtures. Nothing on screen moves, and nothing is opened, trashed, quit or run:
  - two displays and four windows (`ExtensionWindows.FakeWorld`);
  - two tabs and a canned page;
  - stub contacts and geocoding.
- It also checks that an extension without the scanned capabilities is refused, that the page scripts parse, and the JS-off and Automation messages.
- `scripts/test.sh` runs it, plus window-layouts when that's installed.
- `BP_TEST_REAL_WINDOWS=1` and `BP_TEST_REAL_BROWSER=1` use the real windows or browser instead of the fixtures.

**Remaining gaps:**
- Not tried against a real browser yet: macOS asks for Automation once per browser, and a test run shouldn't put that prompt on screen. The scripts compile with `osacompile`, and the Markdown script was run in WebKit. Safari private windows can't be told apart over AppleScript, so they're listed. Firefox and Zen have no AppleScript tabs.
- WindowManagement:
  - no Spaces: a Space other than the current one isn't a desktop;
  - fullscreen windows on their own Space are only visible while that Space is current;
  - moving a window out of full screen waits 0.8 s for the animation;
  - real `setWindowBounds` is only exercised by hand, because tests never move your windows.
- Native modules not done: Apple Reminders and Menubar Calendar (EventKit; about 1,000 lines of Swift, and the app needs `NSRemindersFullAccessUsageDescription`), Messages, PDF Tools and PDF Search (PDFKit), Pivot, Sidecar, Display Reinitializer, Where Is My Cursor, Screen OCR, and all `rust:` modules (Windows-only builds).
- The trash, contacts and Terminal prompts are NSAlerts. They're verified for the decision (which paths ask), not clicked in tests.
- FileSearch and Wallpaper are Vicinae-only (Raycast has no such API), so they stay stubs. Form.FilePicker is still a typed path.

### Wox parity pass (2026-09-30)

Done after a side-by-side audit of the Wox fork's launcher (`wox.core/ui/launcher/`):
- The panel stays legible on white and busy backgrounds: a tint over the blur, a mask image instead of a layer corner radius (the radius leaked the blur at the corners), and a two-tone hairline.
- Keycap footer hints (↵ primary, ⌘M, ⌘K). Holding ⌘ shows ⌘1–9 on the visible rows, counted from the first visible row.
- ⌘M and right-click open a native context menu: Open With, Show in Finder, Copy Path or Name, Share, Move to Trash, then the ⌘K actions with their shortcuts.
- The ⌘K panel filters as you type, ⌃N/⌃P move, and each action's own shortcut runs it from the panel.
- CPU and memory pills on running apps:
  - Uses `proc_pid_rusage` on the app and its direct children.
  - Samples only while the palette is visible, on a utility queue.
  - Checked against a busy `yes` process, which reads 99%.
- ↑ on an empty search recalls past searches. The last 50 are kept in `query-history.json` and not backed up.
- Files mode has a Quick Look preview with details.
- Script commands in Raycast's format.

- ⇧Tab fills the query with the selected title. ⌥↑/⌥↓ jumps between sections.
- "Remove from Recents".
- A "close when clicking outside" option.

- Pinning a result to a query, "Set Alias…" (inline prompt) and "Set Hotkey…" from ⌘K.
- Dragging rows out as files, and dropping files onto the list.
- A "Search Selection" command (selected text becomes the query; Finder selections become results), which can be bound to a hotkey.
- A "Keyboard Shortcuts" sheet.

- "Reset Ranking" from ⌘K, and an option to open on the active window's screen.

Scope items closed in this pass:
- **The M1 hotkey inhibit list:** while a VM or remote-desktop app is in front, every hotkey is unregistered and snippet expansion pauses. The default list has 15 bundle IDs and can be edited in Settings → General.
- **The M4 MCP client:**
  - Stdio JSON-RPC, with "Import from Claude Desktop".
  - A non-streamed tool loop for Anthropic, OpenAI-compatible providers and Ollama, up to 8 rounds.
  - An inline approval for each call (↵ / ⌘↵ always / Esc).
  - Env values are kept in `secrets.json`.
  - Not covered: Apple Foundation Models (its `Tool` API needs types fixed at compile time), remote (HTTP) MCP servers, and server-to-client requests such as sampling, which are answered "not supported".
  - Tested end to end with mock servers in `scripts/fixtures/`.

Not planned: Wox's "Doctor", because Settings → Privacy already shows each permission's state; and its themes, store and cloud sync.

Decisions from this pass:
- **Apple silicon only for now.** A universal build would also need a second pinned, sha256-verified Node archive (darwin-x64) for extensions, and both target Macs are arm64.
- **Script commands aren't in the settings backup.** People often keep tokens in scripts, and the backup repo is pushed.

### M2 progress (2026-09-30): the Windows shell, compiled but not yet run

**Written in `windows/`, built only on the Mac.** It is WPF on .NET 8 rather than WinUI 3, following §10.4. It uses no NuGet packages: Win32 and shell COM are reached through raw P/Invoke, and the core is `bp_core.dll` behind the same C ABI.
- **Compile checks that pass on this Mac:**
  - `~/.dotnet/dotnet build windows/BetterPalette.Windows -c Release`: 0 warnings, with warnings treated as errors.
  - `cargo check --release --target x86_64-pc-windows-msvc`.
  - `cargo test --release`: 42 tests.
- **Shell:**
  - A pre-created window, cloaked until the hotkey, using PowerToys' hide trick.
  - Acrylic through `DWMWA_SYSTEMBACKDROP_TYPE` on 22H2+, with rounded corners and a dark, monochrome look like the Mac's.
  - Ctrl+Space, configurable, and pressing it twice opens the clipboard.
  - A virtualized results list with footer hints, ↑↓ ↵ Esc, Ctrl+↵ / Shift+↵, Ctrl+1–9, Ctrl+K, and keyword jumps (`cb`, `e`).
  - A tray icon, a settings window (General, Clipboard, Quicklinks, Keywords and aliases, About), launch at login, a single instance, and `--selftest`.
- **Root search:**
  - Apps: Start Menu `.lnk`, App Paths, and Store apps from `shell:AppsFolder`.
  - About 290 Settings and Control Panel pages from PowerToys' `WindowsSettings.json`.
  - Bangs, the calculator, units and currency (ECB, daily); quicklinks, URLs and the web fallback.
  - System commands (lock, sleep, empty recycle bin, sign out, restart, shut down) and the empty-query glance.
  - Frecency and learned abbreviations, saved to disk.
- **Modes:**
  - Emoji: 1,923 from Unicode's `emoji-test.txt`.
  - Clipboard history: text, links, colours, images and files. Excluded and password-manager copies are skipped. It is stored as an AES-GCM log whose key is wrapped with DPAPI. Paste goes into the previous window with `SendInput`.
- **Build:** `windows/build.ps1` builds the DLL with `cargo rustc --crate-type cdylib`, then publishes. `core/Cargo.toml` is unchanged, because a cdylib there would make the Mac build link `libbp_core.dylib`.

**Not verified, since nothing has run on Windows yet:**
- Every Win32/COM call at runtime: hotkeys, the clipboard listener, paste, DPAPI, the tray, the cloak trick and focus.
- The look: acrylic, fonts, icon glyphs and DPI.
- The budgets: hidden memory, hotkey to frame, and keystroke latency.
- `build.ps1` itself.

The checklist is in `windows/README.md`.

**Not ported yet:**
- Logos, file search, snippets, AI, window commands, extensions, menu items, running apps, per-command hotkeys, favicons and onboarding.
- Colour emoji in the list: WPF draws them monochrome.

#### M2 update (2026-10-01): the Windows shell at the Mac's current UX, still compiled only

Ported where it means something on Windows, with the Mac's settings keys and defaults. The checks still pass on this Mac: `dotnet build -c Release` with 0 warnings, and `cargo check --target x86_64-pc-windows-msvc`. The core is unchanged.
- **Look (ROADMAP Phase 1):** no divider under the field; "Results" and "Use “q” with…" headers; 38-pt rows with the subtitle at title size; floating footer pills with a fade at the bottom of the list; answer cards; Ctrl+K with the item's title, per-key caps, "Search for actions…" at the bottom, type-to-filter, Ctrl+N/P, and every action's shortcut live from the list too.
- **Behaviour:** `paletteScale` (a ScaleTransform over Compact metrics), `hideOnBlur`, `escapeCloses`, `keepQuery` and `keepQueryFor`; right-click opens the actions; Ctrl+1–9 count from the first visible row, with hints while Ctrl is held.
- **Clipboard:** a clickable type-filter bar (Tab, Ctrl+T), a framed preview with an Information table, "Paste to <app>" (the previous window's exe description), Open Link, Delete (Ctrl+D) and Pin (Ctrl+P).
- **Answers:** colour formats, time zones, date maths and discounts in `windows/BetterPalette.Windows/Answers/`, pure C# and unit-checked on this Mac in a scratch console. Dates use a small parser instead of NSDataDetector. Time zones are IANA ids through .NET's ICU support, with city names mapped from every Windows zone × region, built off the UI thread after launch. Labels show `UTC+9` because Windows has no zone abbreviations.
- **Quicklinks:** files, folders and deep links, with `openWith` (an `.exe`) and `tags`. Every quicklink is indexed.
- **Self-test:** `--selftest` now reports every answer type, section headers, action keycaps, the new defaults and quicklinks. The PC checklist (items 2 and 20–30) says what to expect.
- **Not ported:** favicons, Pick Color, "Ask AI ⇥" (no AI on Windows yet), calculator history, favourites and query pins.

#### M2 update, round 3 (2026-10-01): history, fonts, Caffeinate, Quit All, Auto Quit, images, OCR, Ask AI

Still compiled only, on this Mac: `dotnet build -c Release` with 0 warnings, and `cargo check --target x86_64-pc-windows-msvc`. The core is unchanged. The pure parts (tap detector, Auto Quit's rule, AI wire formats and line parser, history files, settings keys) were run in a scratch console here; everything that touches Windows is in the PC checklist (`windows/README.md`, items 2 and 31–40).
- **Ported, with the Mac's settings keys:** Calculator History (`calc-history.json`, last 100) and query history (↑ on an empty search, `query-history.json`, last 50); query pins (`queryPins`, Ctrl+K → Pin to “q”); favourites on the empty search (`favorites`, Ctrl+Shift+F); Reset Ranking and Remove from Recents; Search Fonts (each family in its own font, a styles preview, scanned once off the UI thread); Caffeinate (`SetThreadExecutionState`, with a tray checkmark); Quit All Applications / Except Frontmost (`WM_CLOSE` to each app's main windows, never a kill); Auto Quit (`autoQuit`); image conversion (PNG/JPEG/TIFF/BMP, Resize 50%, through WIC, never overwriting); double-tap Ctrl/Alt/Shift (`doubleTap`); OCR ("Copy Text from Clipboard Image", "Copy Text (OCR)"); Ask AI basics (`aiProvider`, `aiBaseURL`, `aiModel`; Ollama, OpenAI-compatible, Anthropic; streamed, the Mac's `request()` and `parse(line:)` formats; Tab and "Ask AI ⇥"; ↵ / Ctrl+↵ / Shift+↵ / Ctrl+N).
- **Decisions:**
  - The target framework is now `net8.0-windows10.0.19041.0`: the WinRT projections (`Windows.Media.Ocr`) without a NuGet package. Minimum OS: Windows 10 2004. `Microsoft.Windows.SDK.NET.dll` (~25 MB on disk) loads only when OCR first runs, and is left out of ReadyToRun.
  - `autoQuit` is keyed by the exe's full path on Windows, not a bundle id; Mac keys are kept but ignored. Store apps share `ApplicationFrameHost`, so they can't have a rule.
  - The AI key is in `secrets.dat`, a DPAPI-sealed JSON object with its own entropy, never in `settings.json` (the Mac's `secrets.json`).
  - Double-tap uses a `WH_KEYBOARD_LL` hook, installed only while the setting is on, on its own thread with its own message loop; it reads only the key code and up/down, never swallows a key and ignores injected input.
  - Quit All and Auto Quit leave cloaked windows alone, which includes other virtual desktops.
- **Skipped:** QR decoding (no in-box Windows decoder), HEIC output (no in-box encoder), and in Ask AI: MCP, skills, agents, AI commands on the selection, memory and screenshots.

## 7. Risks

| Risk | Mitigation |
|---|---|
| **Scope creep versus a working Wox** | M1 is judged only by "can I uninstall Wox on the Mac?". |
| **Two UIs drift apart** | The core owns the state machine; add golden view-model tests in Rust. |
| **WinUI 3 memory and cold start** | Measure in M0. The fallback is Win32 with DirectWrite for the results list only. |
| **Raycast API churn and terms** | Build extensions from the MIT source repo at pinned commits. Never use Raycast's backend or AI APIs. |
| **macOS permission friction** | The hotkey uses Carbon and needs no permission. Accessibility (window tiling, paste) and Input Monitoring (snippets) are requested only when the feature is first used. |
| **Lyft-managed Mac (Santa)** | Self-signed "KobeTools Dev" builds run today, as Wox does. Keep work data out of the launcher's history, or honour the private-domain list there too. |

## 8. Decisions (2026-09-30)

| # | Question | Decision | Effect on scope |
|---|---|---|---|
| 1 | Name | **BetterPalette** | Repo `~/Coding/BetterPalette` |
| 2 | Licence and visibility | **Private repo, no licence**, for your own use at work | GPL code can be reused privately (§3) |
| 3 | Clipboard | **Built in, with a Raycast-quality UI** | M1 (details below); keep Maccy until then |
| 4 | Window tiling | **BetterModifiers stays; BetterPalette offers it as an option** | M1 ships window commands, off by default |
| 5 | Raycast compatibility | **Yes** | M3 is confirmed; start from Vicinae's runtime (§10) |

**Clipboard history, M1** (modelled on Raycast's):
- **Layout:** a list on the left and a preview on the right. The preview shows text, images, files, colours and links, with metadata: the source app, when copied, and character count or dimensions.
- **Search and filters:** type-to-search, plus a type filter (All, Text, Images, Links, Files, Colours).
- **Pinning:** pinned items stay at the top.
- **Actions:**
  - Enter pastes into the previous app.
  - ⌘Enter copies.
  - ⇧Enter pastes as plain text.
  - ⌘K opens more actions: pin, delete, open, and "save as snippet".
- **Direct paste:** ⌘1–9 pastes that item.
- **Privacy:**
  - It skips concealed and transient pasteboard types and password-manager apps (1Password, the Keychain).
  - You can add apps and regexes to ignore; the private-domain list is honoured.
  - It is stored in encrypted SQLite, keyed from the Keychain.
  - Retention is configurable.
- **Hotkey:** its own global hotkey, plus a root-search entry.

## 9. Suggested next steps

1. **On the Windows PC:** run `windows/build.ps1`, then the 19-step checklist in `windows/README.md`. Nothing on Windows has run yet, so that's the main open item.
2. **On the Mac:**
   - Try the interactive pieces the offscreen tests can't press: hold ⌘, ⌘M / right-click, drag a row out, drop a file on the list.
   - Turn on "Search Selection" with a hotkey.
3. **When ready:** switch the palette to ⌘Space (turn off Spotlight's shortcut first), then run `bash scripts/backup-settings.sh`.

---

## 10. Architecture Q&A (after the first hands-on try)

### 10.1 "Every keystroke felt sluggish". Was that native code's fault?

No, it was my spike's result list.
- Each keystroke rebuilt a view-based `NSTableView`, and each row had its own stack views and Auto Layout. The typed character only reached the screen after all of that committed.
- Measured from the event timestamp to the frame on your 120 Hz display, keystroke latency was p50 20 ms and p95 39 ms, with spikes to 53 ms.
- Replacing the table with one view that draws the visible rows brought it to **p50 17.5 ms and p95 18.6 ms**. The floor, with the results not updated at all, is 15.4 ms and 17 ms.
- The blur and App Nap were not the cause.

Details and methods are in `spike/README.md`. Real keypresses are now logged to `~/Library/Logs/LauncherSpike.log`, so your next try gives real numbers.

The lesson matches what Raycast wrote about v1: *they "almost never reached for standard UI components" of AppKit for keyboard-first lists.* BetterPalette's shells should custom-draw the hot surfaces (the results list, grid and action panel) and use standard controls for forms and settings.

### 10.2 Should we start from a fork after all?

Your two decisions change the maths. Private use removes the GPL objection, and "Raycast compat: yes" makes Vicinae's head start worth months: M3 alone is 32–45 person-weeks from scratch.

| Start from | You get | You give up | Verdict |
|---|---|---|---|
| **Fork the Vicinae app** | Raycast runtime, clipboard UI, launcher, settings, file search; Mac and Windows builds | Qt Quick UI, not AppKit/WinUI, and the UI layer is what makes it feel native or not. C++23 with Qt 6.9+ on both OSes. Its Mac and Windows ports are weeks old. About 31 upstream commits a week to audit. No window halves, bangs or AI, and telemetry to strip. | Worth a **one-day bake-off** before deciding |
| **Fork Wox** (what you run now) | Most of your features | Its own 147k-line Go UI toolkit; one maintainer at about 73 commits a week; no Raycast runtime | No: it's the thing we're moving away from |
| **look** (Rust core + SwiftUI) | The same shape as our design | Tauri on Windows; young, solo, small | Read it, don't fork it |
| **Our core + native shells, lifting parts** | Native feel on both OSes, a 39 MB footprint, and our own ranking and privacy | You write the shells: about 7 view types per OS | **Recommended, if the bake-off confirms Qt doesn't feel native enough** |

**"Lifting parts" means:**
- **Vicinae's** TypeScript extension runtime (API shim, reconciler, extension manager, protocol). This is the biggest single saving in M3.
- **PowerToys'** `ms-settings` list and cloaked-window code.
- **Quicksilver's** abbreviation learning.
- **Wox's** macOS settings-pane alias table.
- **Kagi's** bangs, **simple-icons**, and **fend**.
- All of these are in `.examples/`, pinned at the commits in `.examples/INDEX.md`.

**Bake-off result (2026-09-30, `research/vicinae-bakeoff.md`): lift the runtime, don't fork the app.**
- Vicinae v0.29 built from source is about 2.7× slower to show than the spike: p50 98 ms against 36 ms.
- Its idle memory is 2.4× higher (98 MB against 41 MB), and reaches 315 MB after running one extension.
- It crashed once, and it has unprompted first-run side effects (browser manifests, clipboard recording).
- Its Raycast runtime, though, **runs svgl built from source unmodified**. Driven by a 150-line standalone host (`spike/ext-host/harness.mjs`) with no Vicinae app involved, it rendered a 1,000-item grid with no crashes.
- **M3a therefore shrinks**, to host services, native renderers, sandboxing and the installer: roughly **9–12 person-weeks**, down from 17–22.

**What the bake-off covered:**
1. Build Vicinae v0.29 from source on this Mac. This needs Homebrew Qt, about 1–2 GB.
2. Use it next to the spike, with Vicinae's Raycast `svgl` and clipboard running.
3. Compare hotkey-to-frame, keystroke lag, text-field behaviour (IME, ⌥←, ⌘Z), VoiceOver, and memory.
4. If Vicinae feels native enough to you, fork it and spend M1 on your features instead of shells. If not, the plan above stands and we still lift its runtime.

### 10.3 One Rust core with two native shells, or two separate native apps?

| | Rust core + native shells (plan) | Two separate native apps (Swift app + C# app) |
|---|---|---|
| Ranking, bangs, calc/currency, emoji/logo data, clipboard store, config and keymaps, frecency, AI client, extension supervisor/installer/sandbox policy | **Written once** and tested headless in Rust | Written twice, in Swift and C#. The two drift, so the same query ranks differently on each machine, which breaks your "identical on both" goal |
| Window, hotkey, input, rendering, clipboard monitor, window tiling | Native per OS (about 25–35% of the code) | Native per OS |
| Build and debugging | Three languages plus an FFI layer (uniffi): more setup and cross-boundary debugging | One language per app: simpler per platform |
| Using platform libraries | Through the shell or `objc2`/`windows-rs` | Direct |
| Performance | The spike: 0.2 ms ranking over 13k items, 39 MB | Similar if done well |
| When it wins | Most of the logic is shared, as here | The apps are mostly UI with little shared logic, or two teams own one platform each |

For BetterPalette, about two-thirds of the work is shared logic. That includes the Raycast runtime, which is TypeScript and shared either way. So the shared core wins. Separate apps would double every feature and every audit.

### 10.4 Didn't Raycast build a separate native Windows app?

The other way round. Raycast v1 was a Mac-only native app ("Swift on top of AppKit"). For Windows, they rebuilt the whole product as Raycast 2.0 and moved the Mac app onto it too:
- **Thin native shells:** "Swift with AppKit on macOS and C# with .NET 8 and WPF on Windows".
- **A shared React/TypeScript UI** in the system WebView.
- **A shared long-lived Node backend** for logic, data and extensions.
- **A Rust core** for the file indexer and data layer.

**Why:**
- To build each feature once.
- Hiring deep macOS talent was hard.
- AppKit "was getting in our way".
- On Windows, "the state of native UI frameworks … is far from great", and WinUI 3 "felt like a much bigger risk".

**The cost they admit:**
- 350–450 MB of memory, against 200–300 MB for v1.
- Four runtimes.
- Cold-window delays.

So Raycast confirms the **shared core + thin native shells** split. They chose web UI for the shared layer and paid in memory. We keep the shared layer below the UI (in Rust), draw natively, and stay around 40 MB.

**Takeaway for M0-Windows:** also prototype a **WPF** shell next to WinUI 3. It's what Raycast and Flow use, and it's mature on .NET. Pick whichever meets the budget.

Source: [A technical deep dive into the new Raycast](https://www.raycast.com/blog/a-technical-deep-dive-into-the-new-raycast), 2026-05-14.

## 11. Raycast parity check (2026-09-30)

**Status of Raycast's core features in BetterPalette:**

| Raycast feature | BetterPalette | Next |
|---|---|---|
| App launcher, System Settings, calculator, units and currency | ✅ | — |
| Clipboard history (search, pin, types, preview, paste) | ✅ encrypted, source-app icons, on-device OCR search of images, Maccy import | — |
| Snippets with expansion | ✅ | {cursor}, rich text |
| Quicklinks | ✅ list and editor, favicons | Import browser bookmarks |
| Window management | ✅ optional (BetterModifiers first) | Layouts, next display |
| File search | ✅ Spotlight | Preview pane, Quick Look |
| System commands | ✅ | Quit All Apps, Toggle Do Not Disturb |
| Emoji | ✅ with recents | Skin tones |
| AI chat + AI commands on selected text | ✅ Apple on-device, Ollama, OpenAI-compatible, Anthropic; editable commands, ⇧↵ replaces the selection | Custom model routing |
| Extensions | ✅ M3a + M3b: sandboxed, built from source; selection, AI, menu-bar commands, OAuth (own redirect), toast actions, WindowManagement, BrowserExtension (Apple Events), 7 native Swift modules | EventKit modules (Reminders), real-browser check |
| Aliases and per-command hotkeys | ✅ Settings → Commands | — |
| Onboarding | ✅ tour, with Raycast quicklink and snippet import | — |
| Search Menu Items of the front app | ✅ `m` | — |
| Running apps (switch, quit, hide) | ✅ `ra` / `quit` | — |
| Calendar "My Schedule" / join meeting | ✅ `cal`, Zoom/Meet/Teams/Chime links, next meeting on the empty search | — |
| Favorites pinned on the empty search | ✅ ⌘⇧F on any command | — |
| Deep links (`betterpalette://…`) | ✅ open, search, mode, run, settings, oauth | — |
| Script commands (Raycast format) | ❌ | Medium |
| Floating notes, themes, cloud sync | ❌ | Low: git backups cover sync |

**Local AI options, surveyed:**
- **Apple Intelligence (Foundation Models, macOS 26):** measured on this Mac, it answered in 2 s cold with no download. Now a provider, and offered in onboarding.
- **Ollama or LM Studio:** local models you download (3–8 GB), through the existing Ollama or OpenAI-compatible providers.
- **Search-engine answers with an API:** Kagi FastGPT (paid, API) and Brave Search Summarizer (API key). They'd make good "quick answer" fallbacks.
- **Perplexity:** has an API, but it's cloud.
- **DuckDuckGo AI Chat:** has no public API.

