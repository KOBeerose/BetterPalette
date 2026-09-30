# Keyboard launchers: features and maturity, open source vs Raycast/Alfred

_Research date: 2026-09-30. Purpose: decide the scope of a new native launcher for macOS and Windows. GitHub activity numbers come from [`github-stats-2026-09-30.tsv`](./github-stats-2026-09-30.tsv), which was not re-collected. Everything else comes from shallow clones read on the same day (READMEs, docs, and grepping the source), the `gh` read-only API, and a few store and API endpoints. No cloned code was run._

**Legend:** ✅ built in · ⚠️ partial, or only through an official or first-party plugin/extension · 🔌 third-party plugin only · ❌ absent · **?** unverified (I couldn't confirm it from docs or code).
"Default" means what a fresh install does before you change any setting.

---

## 0. TL;DR

- **Wox v2** comes closest on features across mac, Windows and Linux. It has window-manager halves, macOS Settings panes, emoji, currency and units (it picks CAD from your locale and gets rates from the ECB), clipboard history, a date/time "glance", AI with MCP, and ⌘K. Two problems. First, **telemetry and auto-update are both on by default**, and favicons are fetched from **Google s2 first**. Second, **one person made 96% of the commits in the last 90 days** (894 of 935, about 10 a day). That churn makes security audits before each upstream sync very expensive.
- **Vicinae** has the best architecture to learn from: native Qt/C++, Raycast-extension compatible, and a single JSONC config. It now ships on mac and Windows too, but those builds only arrived this year. It has **no window halves and no AI**, and its telemetry (system info, daily) is on by default.
- **Raycast** is still the feature reference. On the user's list it misses the self-hosting items: it is closed source, has anonymous usage analytics with no documented opt-out, updates itself, and its Windows version is behind the Mac one.
- **Nothing covers everything out of the box.** No launcher has DuckDuckGo+Kagi bangs, brand-logo SVG search, favicons that avoid Google, and no telemetry all at once. Only SuperCmd has built-in bangs, and it is Mac-only and stalled.
- **Licence traps:** Albert's licence forbids redistributing binaries for Apple or Microsoft platforms. Script Kit's app (`kitapp`) is proprietary; only its SDK is MIT.
- **Dead or stalled:** rustcast (its README now says "no longer maintained"), Cerebro (last release 2023), Script Kit v3 (no commits in 90 days; a Rust/GPUI rewrite is under way), SuperCmd (1 commit in 90 days).

---

## 1. Feature matrix

### 1a. Core features

| Project | Mac/Win/Linux | App search | File search | System settings search | Calculator | Units / currency | Clipboard history | Snippets (auto-expand) | Emoji | Window management |
|---|---|---|---|---|---|---|---|---|---|---|
| [Wox v2](https://github.com/Wox-launcher/Wox) | ✅/✅/✅ | ✅ | ✅ own index | ✅ macOS panes (`app_darwin_system_settings.go`) and Windows settings | ✅ | ✅/✅ (ECB and HKAB rates; default currency from locale, CA→CAD) | ✅ | ❌ (not built in; Custom Commands plugin) | ✅ | ✅ 20 layouts: halves, quarters, thirds, max, almost-max, center, next display; workspace layouts |
| [Flow Launcher](https://github.com/Flow-Launcher/Flow.Launcher) | ❌/✅/❌ | ✅ | ✅ Everything / Windows Index | ✅ Windows and Control Panel | ✅ (Mages) | 🔌/🔌 | 🔌 Clipboard+ | 🔌 Snippets | 🔌 several | 🔌 Window Manager, Window Walker |
| [PowerToys Command Palette](https://github.com/microsoft/PowerToys/tree/main/src/modules/cmdpal) | ❌/✅/❌ | ✅ | ✅ Indexer | ✅ Windows settings | ✅ | ⚠️ gallery Unit Converter / Currency Converter | ✅ wraps Windows clipboard history | ⚠️ gallery Text Snippets | ⚠️ gallery "Symbols and Emojis" (or Win+.) | ⚠️ Window Walker switcher only; snapping lives in FancyZones |
| PowerToys Run (legacy) | ❌/✅/❌ | ✅ | ✅ | ✅ | ✅ | ✅ units / ❌ currency | ❌ | ❌ | ❌ | ⚠️ Window Walker |
| [Vicinae](https://github.com/vicinaehq/vicinae) | ✅/✅/✅ (mac and Windows builds since 2026; Linux is the primary target) | ✅ | ✅ own indexer | ✅ macOS, Windows, KDE providers | ✅ libqalculate; SoulverCore on mac | ✅/✅ (qalculate rates, auto-refreshed) | ✅ | ✅ (input server) | ✅ | ⚠️ window/workspace switcher plus fullscreen/floating toggles; **no halves** |
| [Albert](https://github.com/albertlauncher/albert) | ✅/❌/✅ | ✅ | ✅ | ? (`system` plugin covers power actions) | ✅ qalculate | ✅/✅ qalculate | ✅ | ⚠️ copies snippets, doesn't expand them | ⚠️ Python plugin | ❌ (Python X11 switcher) |
| [Ulauncher](https://github.com/Ulauncher/Ulauncher) | ❌/❌/✅ | ✅ | ⚠️ file browser mode | 🔌 | ✅ | 🔌 | 🔌 | 🔌 | 🔌 | 🔌 |
| [ueli](https://github.com/oliverschwendener/ueli) | ✅/✅/✅ (Electron) | ✅ | ✅ | ✅ mac and Windows | ✅ mathjs | ✅ mathjs units / ✅ Currency Conversion extension | ❌ | ❌ | ❌ | ❌ |
| [Cerebro](https://github.com/cerebroapp/cerebro) | ✅/✅/✅ (Electron) | ✅ | ✅ | ? | ✅ | ✅ "smart converter" | 🔌 | 🔌 | 🔌 | 🔌 |
| [Quicksilver](https://github.com/quicksilver/Quicksilver) | ✅/❌/❌ | ✅ | ✅ | ⚠️ pref panes via catalog | ⚠️ plugin | ? | ⚠️ Clipboard plugin | ❌ | ? | ❌ |
| [Sol](https://github.com/ospfranco/sol) | ✅/❌/❌ | ✅ | ✅ | ✅ (`systemPreferences.tsx`) | ✅ math only | ❌/❌ | ✅ | ❌ | ✅ | ✅ halves, fullscreen |
| [SuperCmd](https://github.com/SuperCmdLabs/SuperCmd) | ✅/❌/❌ (Electron) | ✅ | ✅ | ? | ✅ Soulver-style | ✅/✅ | ✅ | ✅ | ? (Raycast extensions) | ✅ 24 commands |
| [Asyar](https://github.com/Xoshbin/asyar) | ✅/✅/✅ (Tauri) | ✅ | ✅ Rust index | ❌ (not found) | ✅ | ✅/✅ | ✅ (honours concealed-pasteboard flags) | ✅ | ❌ (not built in) | ✅ 17 presets plus undo |
| [look](https://github.com/kunkka19xx/look) | ✅/✅/✅ (SwiftUI on mac, Tauri elsewhere) | ✅ | ✅ | ✅ curated panes (mac and Windows catalogs) | ✅ | ⚠️ currency from the DuckDuckGo instant-answer card (network) | ✅ text and images (default 10 items) | ❌ | ❌ | ❌ |
| [rustcast](https://github.com/MystikoLab/rustcast) | ✅/❌/❌ | ✅ | ✅ mdfind | ? | ✅ | ✅ units / ? | ✅ | ❌ | ✅ | ❌ |
| [Walker](https://github.com/abenz1267/walker) + [Elephant](https://github.com/abenz1267/elephant) | ❌/❌/✅ (GTK4/Wayland) | ✅ | ✅ | ❌ | ✅ (qalc) | ⚠️ through qalc | ✅ | ✅ (picker, doesn't expand) | ✅ symbols/unicode | ⚠️ switcher; niri actions |
| [Script Kit](https://github.com/johnlindquist/kit) | ✅/✅/✅ (Electron) | ✅ | ✅ | ? | ✅ | ? | ✅ | ✅ (snippets and scriptlets) | ✅ | ⚠️ script (up/down/left/right/center) |
| [Tuff](https://github.com/talex-touch/tuff) | ✅/✅/✅ (Electron; beta) | ✅ | ✅ | ? | ✅ | ✅/✅ | ✅ | ✅ first-party plugin | ✅ first-party plugin | ⚠️ window-manager/presets plugins (halves ?) |
| **Raycast** (closed) | ✅/✅/❌ | ✅ | ✅ | ✅ | ✅ | ✅/✅ (currency built in) | ✅ | ✅ | ✅ | ✅ |
| **Alfred 5.8** (closed) | ✅/❌/❌ | ✅ | ✅ plus File Navigation | ✅ (reworked in 5.7) | ✅ | ⚠️ units / 🔌 currency | ✅ Powerpack | ✅ Powerpack | ⚠️ snippet collection or workflow | 🔌 workflow |
| **macOS 26 Spotlight** | ✅/❌/❌ | ✅ | ✅ | ✅ | ✅ | ✅/✅ | ✅ (26.0; retention settings in 26.1) | ❌ | ❌ (OS picker) | ❌ (OS tiling is separate) |
| **Listary / Fluent Search** (Windows) | ❌/✅/❌ | ✅ | ✅ (Fluent: own index or Everything) | ✅ | ✅ | 🔌 | ⚠️ | ? | ? | ❌ (Fluent's standout is keyboard "Screen Search" with OCR) |

### 1b. Extensibility, privacy and licence

| Project | Quicklinks / web search | !bangs | SVG brand logos | AI chat/commands | Extension store (count) | Extension languages | Raycast-extension compat | Script commands | Theming | Settings sync/export | Telemetry default | Auto-update default | License |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Wox | ✅ keyword web searches; Quick Links plugin | ❌ | 🔌 Iconify | ✅ chat, AI commands, MCP, Claude Code/Codex CLI providers, Ollama | ✅ 59 plugins, plus theme and AI-command stores | Node.js, Python, script | ❌ | ✅ script plugins | ✅ theme store | ✅ cloud sync and backup/restore | **ON**: daily presence ping (install hash, OS, version); can turn off | **ON** (`EnableAutoUpdate=true`) | GPL-3.0 |
| Flow | ✅ action keywords | 🔌 "DuckDuckGo !bang", "Custom Bangs" | 🔌 "SVGl Plugin", Iconify | 🔌 ChatGPT, Ask AI, Gemini | ✅ **360** manifest entries | C# (184), Python (128), JS/TS (39), F#, exe (JSON-RPC) | ❌ | ⚠️ Shell plugin | ✅ | ⚠️ portable UserData folder | none found | app **OFF**; plugin auto-update ON | MIT |
| CmdPal | ✅ Bookmarks with `{placeholders}`, WebSearch | ❌ | ❌ | 🔌 gallery LLM extensions | ✅ gallery with **89** entries (WinGet-tagged total ?) | any WinRT/COM language (C#, C++, Rust); runs out of process | ❌ | ⚠️ Shell | ⚠️ light/dark, backdrop | ⚠️ PowerToys backup/restore | optional diagnostics OFF (registry value defaults to false) | **ON** (`AutoDownloadUpdates=true`) | MIT |
| Vicinae | ✅ "shortcuts" (Raycast-style quicklinks), fallbacks | ❌ | ⚠️ Raycast `svgl` through compat (?) | ❌ (AI API stubbed: "we don't support AI yet") | ✅ **96** own, plus in-app Raycast store | TS/React (Raycast API), scripts, dmenu | ✅ partial (no AI; some native APIs missing) | ✅ Raycast-compatible | ✅ TOML, matugen, pywal | ✅ one JSONC file with `imports` | **ON** `telemetry.system_info` (daily); can turn off | checks every 6 h on mac/Windows release builds | GPL-3.0 |
| Albert | ✅ websearch | ❌ | ❌ | ? | ✅ in-app list: about 30 native and 27 Python | C++/Qt, Python | ❌ | ⚠️ commandline | ✅ QSS | ⚠️ ini file | **ASKS** at first run (default button is Yes) | no updater found | **Custom "Albert license"**: personal use; binaries may not target Apple or Microsoft platforms |
| Ulauncher | ✅ shortcuts | 🔌 "DuckDuckGo Bangs" | ❌ | 🔌 | ✅ **452** | Python | ❌ | ⚠️ shortcuts | ✅ | ⚠️ files | none found | distro packages | GPL-3.0 |
| ueli | ✅ custom web search | ❌ | ❌ | ❌ | ❌ (23 built-in extensions only) | TS, in-tree only | ❌ | ⚠️ terminal launcher | ⚠️ light/dark | ⚠️ settings file | none | none | MIT |
| Cerebro | ✅ | 🔌 | 🔌 | 🔌 | ✅ **159** npm packages tagged `cerebro-plugin` | JS | ❌ | 🔌 | ✅ light/dark | ⚠️ config.json | ? | ? | MIT |
| Quicksilver | ✅ web search plugin | ❌ | ❌ | ❌ | ✅ **123** plugins in update feed | Obj-C bundles, AppleScript | ❌ | ✅ AppleScript actions | ✅ interfaces | ⚠️ | ? | ON (Sparkle) | Apache-2.0 |
| Sol | ✅ custom links, bookmark import | ❌ | ❌ | ❌ | ❌ | AppleScript, shell | ❌ | ✅ script runner | ⚠️ | ? | **ON**: Sentry in release builds | **ON** (Sparkle feed) | MIT |
| SuperCmd | ✅ | ✅ **built in**, with frecency and aliases | ⚠️ Raycast `svgl` | ✅ chat, cursor prompt, OpenAI/Anthropic/Ollama/Gemini | ✅ installs from Raycast store | TS/React (Raycast shim), scripts | ✅ full `@raycast/api` + `utils` shim; imports `.rayconfig` | ✅ | ✅ | ✅ Raycast backup import | none found | checks; `autoDownload=false` | MIT |
| Asyar | ✅ "Portals" with `{query}` | ❌ | ❌ | ✅ agents, MCP, silent in-place commands, BYOK | ✅ **18** (asyar.org) | TS/Svelte in sandboxed iframes | ⚠️ imports `.rayconfig` snippets, quicklinks and hotkeys; no extension runtime | ✅ header metadata | ✅ | ✅ backup/restore; optional E2EE sync | **OFF** (crash and usage both `off`) | manual app check; extension auto-update ON | GPL-3.0 |
| look | ⚠️ web search (Cmd+Enter), user "sources" | ❌ | ❌ | ⚠️ Apple Intelligence (mac); DuckDuckGo/Wikipedia answer cards | ❌ (TOML sources, "lookbook") | TOML + shell | ❌ | ✅ sources/commands | ✅ 8 presets | ✅ `~/.look/config` text file | none found | notify only, every 12 h (never downloads) | GPL-3.0 |
| rustcast | ⚠️ `?` suffix Googles the query | ❌ | ❌ | ❌ | ❌ (shell-script library) | shell | ❌ | ✅ | ✅ | ✅ TOML | ? | ? | MIT |
| Walker | ✅ websearch providers | ? (prefixes) | ❌ | ❌ | ⚠️ 25 Elephant providers, Lua menus | Go (Elephant), Lua | ❌ | ✅ runner/menus | ✅ GTK CSS | ✅ TOML | none found | distro packages | GPL-3.0 |
| Script Kit | ✅ | ⚠️ scriptable | ⚠️ scriptable | ✅ | ✅ community scripts | TS/JS | ❌ | ✅ (everything is a script) | ✅ | ⚠️ `~/.kenv` git | **ON** (opt out with `KIT_DISABLE_TELEMETRY`) | checks on start | SDK MIT; **app proprietary** |
| Tuff | ? | ❌ | ❌ | ✅ BYO LLM, MCP host | ? (store site; 28 first-party plugins in repo) | TS SDK, permission-gated | ❌ | ⚠️ workspace scripts | ✅ | ✅ sync module | Sentry OFF; analytics module ? | `autoCheck: true` | MPL-2.0 |
| **Raycast** | ✅ quicklinks | ⚠️ quicklinks; Kagi Search extension; no DuckDuckGo bang DB | ✅ `svgl` extension | ✅ Pro (BYOK, Ollama) | ✅ **3,341** extension dirs in [raycast/extensions](https://github.com/raycast/extensions); Windows store about 300+ (unofficial figure) | TS/React (Node) | n/a | ✅ | ✅ Pro | ✅ Cloud Sync (Pro), export | **ON**: anonymous usage stats and error reports; no documented opt-out ([FAQ](https://www.raycast.com/faq)) | ON | proprietary |
| **Alfred** | ✅ custom web searches | ⚠️ keywords; bang workflows | ❌ | 🔌 workflows | ✅ [Gallery](https://alfred.app/workflows/) about 370 curated (31 pages of 12) plus off-gallery | any (bash, Python, JXA, Swift…) | ❌ | ✅ workflows | ✅ | ✅ sync folder | none claimed (?) | ON (checks) | proprietary |
| **Spotlight 26** | ⚠️ Tab site search, Quick Keys | ❌ | ❌ | ⚠️ App Intents / Shortcuts actions | ❌ (App Intents) | Swift (App Intents) | ❌ | ⚠️ Shortcuts | ❌ | iCloud | Apple analytics setting | OS | proprietary |

---

## 2. Maturity and health

Activity columns come from the TSV. "Top author 90 d" is my count from `gh api repos/…/commits?since=2026-07-02`. Issue columns: total open issues (search API), plus the latest ≤30 issues (PRs excluded): how many are closed, median days to close, and median age of those still open.

| Project | ★ | Commits 90 d | Authors 90 d | **Top author share 90 d** | Releases 12 mo | Latest release | Open issues | Latest issues: closed / median days to close / median open age | Ecosystem | Docs | Verdict |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Wox | 27.5k | 935 | 11 | **qianlifeng 894/935 = 96%** | 24 | v2.4.5 (09-23) | 4 | 26/30 · 0 d · 0.5 d (maintainer closes almost everything the same day) | 59 plugins | Good ([woxlauncher.com](https://www.woxlauncher.com/)) | Very active; bus factor 1; heavy churn |
| Flow Launcher | 15.7k | 102 | 10 | Jack251970 39/102 = 38% | 7 | v2.1.4 (09-20) | 260 | 19/30 · 0 d · 18 d | **360** plugins | Good ([flowlauncher.com/docs](https://www.flowlauncher.com/docs)) | Healthiest community; Windows only |
| PowerToys (all) | 139k | 389 | 76 | — | 21 | v0.101 (09-30) | 7,530 | 4/30 · 0 d · 0 d (1-day window) | CmdPal gallery 89 | Excellent ([MS Learn](https://learn.microsoft.com/windows/powertoys/command-palette/overview)) | Backed by Microsoft |
| ↳ CmdPal path only | — | 150 | 17 | jiripolasek 90/150 = 60% | (ships with PT) | — | 611 (CmdPal label); 694 (Run label) | — | 89 gallery + WinGet tag | Excellent | Active; Run is being replaced by CmdPal |
| Vicinae | 10.1k | 406 | 44 | aurelleb 322/406 = 79% | **94** | v0.29.0 (09-18) | 176 | 8/16 · 0 d · 4.5 d | 96 + Raycast store | Good ([docs.vicinae.com](https://docs.vicinae.com)) | Fastest growing (repo is 14 months old); pre-1.0 |
| Albert | 8.0k | 91 | 1 | ManuelSchneid3r 90/91 = 99% | 15 | v35.1.0 (07-25) | 5 | 28/30 · 31.5 d · 107 d | about 57 | OK ([site](https://albertlauncher.github.io/)) | Solo; licence blocks Windows/mac redistribution |
| Ulauncher | 4.5k | 275 | 2 | friday 274/275 ≈ 100% | 13 | v6.0.0-beta35 | 82 | 4/12 · 3 d · 48 d | **452** | OK | v6 has been in beta for years; Linux only |
| ueli | 4.6k | 39 | 1 | oliverschwendener 36/39 = 92% | 6 | v9.29.0 (06-22) | 73 | 8/14 · 5 d · 177 d | 23 built-in | Thin ("Settings: under construction") | Solo, slowing |
| Cerebro | 8.6k | 13 | 0 | — | 0 | v0.11.0 (2023-02) | 71 | 0/5 · — · 453 d | 159 npm | Minimal | **Stale** |
| Quicksilver | 2.9k | 0 | 0 | — | 7 | v2.6.0 (04-19) | 77 | 15/30 · 12 d · 107 d | 123 plugins | Old wiki | Maintenance mode |
| Sol | 3.2k | 66 | 7 | ospfranco 54/66 = 82% | **79** | 2.1.362 (09-20) | 14 | 20/30 · 1 d · 79.5 d | none | README only | Solo; frequent small releases |
| SuperCmd | 3.2k | **1** | 1 | — | 27 (all before Jul) | 1.0.26 (06-20) | 62 | 4/28 · 0 d · 35.5 d | Raycast store | Good README | **Stalled since July**; repo is 7 months old |
| Asyar | 0.8k | 329 | 19 | Xoshbin 252/329 = 77% | 54 | v0.1.1-48 (09-21) | 3 | 12/13 · 1.5 d · 5 d | 18 | Extensive `docs/` | Young, privacy-focused, pre-1.0 |
| look | 1.1k | 161 | 7 | kunkka19xx 132/161 = 82% | 64 | v0.7.1 (09-23) | 29 | 6/23 · 3.5 d · 1 d | none | Extensive | Repo is 6 months old; pre-1.0 |
| rustcast | 1.1k | 64 | 4 | unsecretised 56/64 = 88% | 92 | v0.8.5 (07-31) | 0 | 23/23 closed | none | Wiki | **README: "no longer being maintained"** |
| Walker | 3.1k | 7 | 4 | (activity moved to Elephant) | 59 | v2.17.1 (09-24) | 20 (+18 Elephant) | 19/30 · 0 d · 112 d | 25 providers | GitBook | Solo; Linux niche |
| Script Kit (kit) | 4.2k | 0 | 0 | — | 10 | 2025-12-05 | 146 | 4/30 · 0.5 d · 556 d | scripts | Docs repo | **Stale**; [script-kit-next](https://github.com/johnlindquist/script-kit-next) (Rust/GPUI, 28★, 99 commits in 90 d) |
| Tuff | 0.3k | **3,096** | 3 | TalexDreamSoul 3,045/3,096 = **98%** | 100 | v2.4.14-beta.54 (09-30) | 41 | n=2 | 28 first-party | Large (mostly zh) | Around 34 commits a day from one author; impractical to audit |
| raycast/extensions | 7.8k | 2,071 | **673** | — | — | — | — | — | 3,341 dirs | Excellent | The network effect to plug into |

**What the maturity data says about audit cost.** The user reviews security before every upstream sync, so the real price of forking is roughly *commits per week ÷ reviewers*. Wox (about 73 a week) and Tuff (about 240 a week) are each driven by a single author. Vicinae (about 31 a week, 44 authors) and Flow (about 8 a week) are easier to track. Fewer, larger releases also help: Albert, ueli and Flow ship that way.

---

## 3. The user's needs, scored out of the box

Scoring: ✅ = 1, ⚠️ = 0.5, ❌ or ? = 0. "Out of the box" means built in or an official first-party module; a third-party plugin scores ⚠️ at most. The need to **security-audit before each upstream sync** is a process requirement and isn't scored. It is covered by the churn column in §2.

Column key: **1** fast app launch · **2** macOS System Settings pane search · **3** window halves/maximize with hotkeys · **4** emoji · **5** calculator + currency (default CAD) + units · **6** clipboard history (replacing the Maccy fork) · **7** quicklinks · **8** DuckDuckGo/Kagi !bangs (ReBang, about 13k) · **9** SVG brand logos (SVGL) · **10** date/time glance · **11** a typed URL is opened directly and ranked first · **12** favicon privacy (no Google s2 for private domains) · **13** settings search and ⌘K actions · **14** AI · **15** no telemetry by default · **16** no auto-update by default, and buildable from source · **17** identical shortcuts on Mac and Windows

| Candidate | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 | 16 | 17 | **Score /17** |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **Wox** | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ❌ | ⚠️ Iconify | ✅ glance | ⚠️ url plugin (ranking ?) | ❌ Google s2, then besticon | ✅ ⌘K / Ctrl+K | ✅ | ⚠️ on, toggle | ⚠️ on, toggle | ✅ | **13** |
| **Raycast** | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ⚠️ | ✅ svgl | ❌ | ✅ | ⚠️ ? | ✅ | ✅ Pro | ❌ | ❌ closed | ⚠️ Windows behind Mac | **12.5** |
| Flow (Windows only) | ✅ | ❌ n/a | ⚠️ | ⚠️ | ⚠️ | ⚠️ | ✅ | ⚠️ plugin | ⚠️ SVGl plugin | ✅ | ✅ | ⚠️ | ⚠️ | ⚠️ | ✅ | ✅ | ❌ | **10.5** |
| SuperCmd (Mac, stalled) | ✅ | ? | ✅ | ⚠️ | ⚠️ CAD ? | ✅ | ✅ | ✅ | ⚠️ | ⚠️ calendar | ? | ❌ Google s2 | ✅ | ✅ | ✅ | ⚠️ | ❌ | **10.5** |
| CmdPal (Windows only) | ✅ | ❌ n/a | ⚠️ FancyZones | ⚠️ | ⚠️ | ✅ | ✅ | ❌ | ❌ | ✅ TimeDate/Dock | ⚠️ | ✅ fetches from the site itself | ✅ | ⚠️ | ✅ | ⚠️ | ❌ | **10** |
| **Vicinae** | ✅ | ✅ | ❌ | ✅ | ⚠️ CAD ? | ✅ | ✅ | ❌ | ⚠️ via Raycast compat | ⚠️ clock (off on mac) | ? | ⚠️ twenty-icons.com or `none` | ✅ | ❌ | ⚠️ on, toggle | ⚠️ 6 h checks | ✅ ctrl→⌘ mapping built in | **10** |
| **Asyar** | ✅ | ❌ | ✅ | ❌ | ⚠️ CAD ? | ✅ | ✅ | ❌ | ❌ | ? | ⚠️ URL mode | ? | ✅ | ✅ | ✅ | ⚠️ | ✅ | **9.5** |
| **look** | ✅ | ✅ | ❌ | ❌ | ⚠️ | ✅ | ⚠️ | ❌ | ❌ | ❌ | ✅ URL row | ? | ✅ | ⚠️ | ✅ | ⚠️ notify only | ✅ | **9** |
| Alfred | ✅ | ✅ | ❌ | ⚠️ | ⚠️ | ✅ PP | ✅ | ⚠️ | ❌ | ❌ | ✅ | ⚠️ ? | ⚠️ universal actions | ⚠️ | ✅ ? | ❌ | ❌ | **9** |
| ueli | ✅ | ✅ | ❌ | ❌ | ⚠️ | ❌ | ✅ | ❌ | ❌ | ❌ | ? | ⚠️ Google by default (configurable) | ✅ | ❌ | ✅ | ✅ | ✅ | **8** |
| Albert (no Windows) | ✅ | ? | ❌ | ✅ | ⚠️ | ✅ | ✅ | ❌ | ❌ | ✅ | ✅ | ? | ⚠️ | ❌ | ⚠️ asks | ⚠️ | ❌ | **8** |
| Spotlight 26 | ✅ | ✅ | ⚠️ OS tiling | ❌ | ✅ | ✅ | ⚠️ | ❌ | ❌ | ❌ | ⚠️ | ✅ | ⚠️ | ⚠️ | ⚠️ | ❌ | ❌ | **8** |
| Tuff | ✅ | ? | ⚠️ | ✅ | ⚠️ | ✅ | ? | ❌ | ❌ | ⚠️ | ? | ? | ? | ✅ | ⚠️ | ⚠️ | ✅ | **7.5** |
| Sol (Mac) | ✅ | ✅ | ✅ | ✅ | ⚠️ math only | ✅ | ✅ | ❌ | ❌ | ⚠️ | ? | ? | ⚠️ | ❌ | ❌ Sentry | ❌ Sparkle | ❌ | **7.5** |

**What the scores mean for the new launcher**
- No candidate combines **8** bangs (a local ~13k-entry DuckDuckGo+Kagi database, i.e. ReBang), **9** SVGL, **12** private favicons, **15** and **16** (no telemetry *and* no auto-update) and **17** (Mac and Windows parity). Each one exists somewhere; nobody ships all of them together, least of all on a mature codebase. These are the differentiators, and they are also cheap to build.
- The "table-stakes" needs (1, 4, 6, 7, 13) are solved problems. Copy their UX from Raycast.
- The hard native work is needs **2, 3 and 11** (Settings panes, window management, URL ranking), plus a clipboard monitor good enough to retire the Maccy fork. **Wox's `app_darwin_system_settings.go` (SF Symbols with `x-apple.systempreferences` URIs) and its `window_manager.go` command table are the best references** (GPL-3.0, so re-implement rather than copy). For Windows Settings, see [Flow's WindowsSettings plugin](https://github.com/Flow-Launcher/Flow.Launcher/tree/dev/Plugins/Flow.Launcher.Plugin.WindowsSettings) (MIT) and the CmdPal equivalent (MIT).
- **Favicon pattern to copy:** CmdPal's `FaviconLoader.cs` fetches `/favicon.ico` from the site's own origin, and follows redirects to the final host. Vicinae shows the switch pattern (`favicon_service: twenty | google | none`). The new launcher should add a private-domain denylist (a suffix list) that forces `none` or origin-only fetching for private company domains.

---

## 4. What the best ones do that others don't

| # | Feature | Who | Why steal it |
|---|---|---|---|
| 1 | **Aliases and hotkeys for any root command** (e.g. `wl` → Window Left, ⌥← directly) | Raycast; CmdPal (`AliasManager`, `HotkeyManager`); Wox "query hotkeys" and "query shortcuts"; Flow custom query hotkeys | Gives identical window-half hotkeys on Mac and Windows without a separate tiling app |
| 2 | **Fallback commands**: the list shown when nothing matches (web search, a bang, file search) | Raycast; Vicinae (`fallbacks` in config); Albert (`fallbacksmodel`); CmdPal fallback items | The natural home for ReBang: "no match → `!bang` redirect" |
| 3 | **Frecency ranking** with decay (SuperCmd bangs use a 14-day half-life) | SuperCmd, Wox (usage-based ranking with a reset action), Quicksilver ("learns your habits") | Also puts a typed URL first when the input parses as a URL (look pins a "structural URL" row) |
| 4 | **Universal Actions and File Buffer**: act on selected text or files from any app, and collect several files before acting | Alfred | Selection → ⌘K actions, used for "convert", "search in bang", "AI rewrite" |
| 5 | **Noun → verb → object** grammar (pick a thing, then an action, then a target) | Quicksilver | A clean model for composing actions; Alfred's actions and Raycast's ⌘K are simplified versions of it |
| 6 | **Action keywords per plugin** (`g foo`, `pm install`), with priorities and a global `*` keyword | Flow | A cheap, predictable routing model; it maps naturally onto bang prefixes |
| 7 | **Out-of-process extensions** over COM/WinRT, installed and updated through WinGet or Store, plus a curated gallery JSON feed | CmdPal | A crashing extension can't take the launcher down; distribution is reviewed; the feed can be self-hosted (`file://` works) |
| 8 | **Dock / glance strip** (time, date, CPU, battery, next meeting shown in the bar) | CmdPal Dock, Wox Glance, Vicinae clock, look "super actions" strip | Covers need 10 with no extra window |
| 9 | **Raycast API compatibility layer** | Vicinae (runtime with in-app Raycast store), SuperCmd (full `@raycast/api` + `@raycast/utils` shim, `.rayconfig` import) | Gets `svgl` and thousands of other extensions without building an ecosystem. Caveat: Node runtime, and each extension needs its own audit |
| 10 | **Raycast backup (`.rayconfig`) import** | SuperCmd, Asyar | One-click migration of quicklinks, snippets and hotkeys |
| 11 | **Calendar and meeting join** ("join" opens the next Zoom/Meet link read from the invite, with no API calls) | Sol (menu-bar next event, start Meet), look (`join standup`), SuperCmd (EventKit) | Small feature, used every day |
| 12 | **Clipboard privacy layers**: ignore concealed/transient pasteboard types and password-manager apps, redact secrets with regex, encrypt at rest with an OS-keychain key | Asyar | Should be the baseline for replacing the Maccy fork |
| 13 | **Sandboxed extensions** (iframe IPC with a Rust gate) and **permission-gated capabilities** | Asyar, Tuff | Limits how much an extension can do, which also narrows each security audit |
| 14 | **Config as one text file** (JSONC with `imports`, or TOML), editable in the GUI and diff-able in dotfiles | Vicinae, look, rustcast, Walker | Makes it easy to keep Mac and Windows settings identical and version-controlled |
| 15 | **Cross-platform keybind abstraction**: `control` in the config means ⌘ on macOS | Vicinae (`keybinds`), look (Cmd↔Ctrl table) | Directly addresses need 17 |
| 16 | **Deep links** (`asyar://extensions/{id}/{cmd}?…`, `vicinae://`, `raycast://`) | Asyar, Vicinae, Raycast, Wox (deep-link doc) | Lets scripts, Shortcuts, AutoHotkey and the browser trigger commands |
| 17 | **Silent AI commands** (the result replaces the selected text in place) and a cursor prompt | Asyar, SuperCmd, Wox (silent query-hotkey AI commands) | AI with the least possible UI |
| 18 | **Screen Search**: keyboard labels on every clickable element, with OCR | Fluent Search | Unique; consider it later |
| 19 | **Spotlight-style inline answer cards** (currency and units update live in the subtitle) | Asyar "reactive live subtitles", look answer card, Tuff preview cards | The calculator result appears as you type |
| 20 | **Game mode / app inhibit list** (release global hotkeys while certain apps are focused) | Flow (Game Mode), Vicinae (`inhibit_apps`) | Stops VMs and remote-desktop sessions breaking ⌥Space |

---

## 5. Notes, caveats, sources

- **Not verified:** CAD defaults except Wox (Wox is locale-based: region CA → CAD, rates from the ECB); how URL ranking works in most launchers; Raycast's and Alfred's favicon sources; the total count of WinGet `windows-commandpalette-extension` packages (code search of `winget-pkgs` returned 0 results, likely because that repo isn't indexed); Tuff's analytics default; Alfred's no-telemetry claim.
- **Wox favicon path:** `wox.core/util/websiteicon/website_icon.go` calls `https://www.google.com/s2/favicons?sz=96&domain_url=<domain>` first, then crawls the site with besticon. The Google call leaks every domain you look up. The same path is used by web search and URL results through `plugin/system/util.go`.
- **Vicinae telemetry:** `extra/config.jsonc` has `"telemetry": {"system_info": true}` (sent once every 24 h). Favicons come from `https://twenty-icons.com/<domain>` by default.
- **Sol:** `src/config.ts` initialises Sentry when `!__DEV__`. `Info.plist` has `SUFeedURL`, which points at a GitHub appcast.
- **Albert licence** (`LICENSE.md`, "Albert license v1.1"): *"Redistributions in binary form must not target Microsoft or Apple platforms."* It cannot be used as a base for a macOS or Windows product.
- **Script Kit:** the `kitapp` LICENSE says *"Kit.app is Proprietary software."*
- **Spotlight 26** facts are from [9to5Mac](https://9to5mac.com/2025/06/10/macos-26-spotlight-gets-actions-clipboard-manager-custom-shortcuts/) and [9to5Mac 26.1](https://9to5mac.com/2025/11/04/macos-tahoe-26-1-adds-new-tools-for-spotlights-clipboard-feature/). macOS 27 shipped in September 2026 and was not evaluated.
- **Raycast:** [Windows changelog](https://www.raycast.com/changelog/windows) (the beta ended; Pro is now paid on Windows), [FAQ](https://www.raycast.com/faq) (anonymous usage and error tracking), [AI privacy](https://manual.raycast.com/ai/raycast-ai-privacy-security).
- **Alfred:** [5.8 release post](https://www.alfredapp.com/blog/releases/alfred-5-8-ready-for-macos-27-golden-gate/) (Alfred 6 is in beta), [TidBITS on 5.7](https://tidbits.com/watchlist/alfred-5-7/) (native System Settings search), [Gallery](https://alfred.app/workflows/).
- **Fluent Search:** [Screen Search docs](https://fluentsearch.net/docs/Screen%20search/General).
- **Extension counts** and where they come from:
  - Flow: `plugins.json` in [Flow.Launcher.PluginsManifest](https://github.com/Flow-Launcher/Flow.Launcher.PluginsManifest)
  - Ulauncher: `ext-api.ulauncher.io/extensions?limit=1000` (452)
  - Vicinae: `vicinaehq/extensions/extensions` (96 dirs)
  - Raycast: the git tree of `raycast/extensions/extensions` (3,341)
  - CmdPal: `microsoft/CmdPal-Extensions/extensions.json` (89)
  - Asyar: `asyar.org/api/extensions` (`total: 18`)
  - Quicksilver: the `qs0.qsapp.com/plugins/info.php` feed (123 bundle IDs)
  - Cerebro: the npm search for `keywords:cerebro-plugin` (159)
  - Wox: `store-plugin.json` (59)
