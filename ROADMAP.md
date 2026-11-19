# BetterPalette roadmap

This is the working plan. Pick up from here on any machine.

- The *why* and the architecture are in `SCOPE.md`; decisions are logged in §8 and in the dated sections.
- Research behind this file: `research/raycast2-video.md`, a frame-by-frame study of Raycast 2.0's "102 things" video. It includes the full feature catalogue, UI measurements and frame filenames.
- The video frames themselves are in `.local/raycast/frames/`, which is gitignored and synced by `scripts/local-sync.sh`.

**How to work**
- `bash scripts/test.sh` must pass before every commit. It covers:
  - core tests and the build, with no warnings allowed;
  - self-test assertions, keystroke p95, MCP end to end, the sandbox, snapshots and memory.
- Use `BUILD_DIR=$PWD/build-lead bash scripts/build-macos.sh` for scratch builds, and `INSTALL=1 bash scripts/build-macos.sh` to install into `~/Applications`.
- Check UI changes with `--snapshot <dir>` (palette) and `--snapshot-settings <dir>`. Both render offscreen and need no permissions.
- Commits are one short lowercase line, signed as `Taha ELGHABI <tahaelghabi@gmail.com>`.
- Tick items here and add a dated line to the log at the bottom.

**Priorities, as set on 2026-10-01**
1. Finish open work and fix bugs.
2. Do the UI and feel pass from the video.
3. Build the missing features the user asked for, in rank order.
4. Build the rest.

Not wanted are features that replace other apps: dictation, typing practice, focus sessions, screen recording, screenshot annotation, the camera, notes.

---

## Status (2026-10-07)

| Area | State |
|---|---|
| **macOS app** | Daily-driver ready. v0.9.x, installed from source, `scripts/test.sh` green. |
| **Windows shell (WPF)** | Runs on the PC (.NET 10). `windows/test.ps1` green: 196 checks plus perf gates (hotkey to first frame p95 ≤ 30 ms, ~3 ms measured; keystroke p95 ≤ 16 ms, ~7; mode open ≤ 40 ms; hidden private working set ≤ 48 MB at start, ~43, and ≤ 55 after every mode, ~49). Parity items 1–29 done, Raycast extensions included (every host API but native modules and FileSearch). Windows led Phase 5 from 2026-10-05; the Mac caught up on 2026-10-07, all but 5.21's script arguments. Windows leads again with the Phase 6 tracks (`windows/PARITY.md` → "the Mac to port"). `--verify-live` checks the shell against the real PC. What's left for a person on the PC is the checklist in `windows/README.md`. |
| **Raycast extensions** | 20+ built from source and sandboxed; installable from Settings (Browse Store) since 2026-10-02; WindowManagement, BrowserExtension, `runInTerminal` and 7 native Swift modules added 2026-10-01 (SCOPE "M3b, round 2"). Gaps: EventKit modules (Apple Reminders), BrowserExtension untried against a real browser, Form.FilePicker. |
| **Settings window** | Redesigned Raycast-style on 2026-10-01: custom sidebar with search, icon tiles, page headers, back/forward, and a grouped commands table. |

---

## Phase 1: UI and feel pass (from `research/raycast2-video.md` §b)

Raycast 2.0 on the Mac, measured from 1080p frames, against BetterPalette:

| # | Item | Raycast 2.0 | Ours before | Plan | Status |
|---|---|---|---|---|---|
| 1.1 | Window size | Fixed about 750×475 and never resizes | 760×480 fixed | Keep | ✅ |
| 1.2 | Typing | The list swaps instantly; no fade or slide | Instant | Keep; never animate the list | ✅ |
| 1.3 | Corners and border | About 20 pt radius, hairline border | 14 pt | 18 pt |✅ |
| 1.4 | Search bar | About 59 pt tall, 18 pt text, **no divider** under it; "Quick AI ⇥" hint on the right | 58 pt, 20 pt text, divider | No divider; 19 pt text; a right-side "Ask AI ⇥" hint (⇥ sends the query to AI when no mode keyword matches) |✅ |
| 1.5 | Sections | "Results", then "Files", then "Use “q” with…" for the fallbacks | Sections only on the empty search | Add "Results" and "Use “q” with…" to root results |✅ |
| 1.6 | Rows | About 38 pt, 22 pt icons, subtitle the **same size** as the title in grey, a grey type word on the right | 40 pt, 24 pt icons, 12 pt subtitle | Subtitle 14 pt grey; icon 22 |✅ |
| 1.7 | Footer | **No bar**: floating pills. Bottom right: primary action ↵, Actions ⌘ K. Bottom left: a round `≡`, or the command name. The list runs under the pills and its last row fades. | Full-width bar with a separator | Transparent footer, hint pill on the right, mode or status pill on the left, bottom fade on the list |✅ |
| 1.8 | Action panel | Crossfade of about 40–80 ms. Title = the selected item. Each row has an icon and **one keycap per key**. "Search for actions…" at the **bottom** with a separator. About 46% of the width. The list behind isn't dimmed. | Header "Actions", filter text at the top, shortcut as text | Match: title, per-key caps, bottom search line, short fade-in |✅ |
| 1.9 | Answer cards | Calculator, conversions, dates and time zones show as a two-half card (input → answer) with small pill labels | Plain row | Custom-drawn card row for calc and convert, later dates and time zones |✅ |
| 1.10 | Status and toasts | In the palette: the bottom-left pill shows progress and results ("Converted 1 image"). After the window closes: a dark pill at the bottom centre of the screen | HUD | Bottom-left status pill in the palette; HUD at the bottom centre | ✅ 2026-10-01: footer pill with a spinner, then ✓ or ! (cleared after 3 s); extension toasts and image conversion use it; HUD when the palette is closed |
| 1.11 | Material | Heavy blur under an 85–90% dark tint; monochrome except icons | Tint 78% over `.popover` | Tint about 85% |✅ |
| 1.12 | Pushing into a view | A hard cut (one frame) | Hard cut | Keep | ✅ |

Settings window, from §c of the research:

| # | Item | Status |
|---|---|---|
| 1.20 | Sidebar with "Search settings…", groups, colourful icon tiles | ✅ 2026-10-01 |
| 1.21 | Page header: big icon, bold title, grey description; back/forward capsule | ✅ 2026-10-01 |
| 1.22 | Commands as a Name / Type / Alias / Hotkey outline table with grouped, collapsible rows, "Add Alias" and "Record Hotkey" | ✅ 2026-10-01 |
| 1.23 | Per-row "…" menus and "+" on cards (Raycast's skill folders and lists) | ✅ right-click Duplicate and Delete on Snippets and Quicklinks; "…" menus on skill folders and skills |

---

## Phase 2: missing features the user asked for (ranked)

Effort: S is 2 days or less, M about a week. Each one ships with a self-test check in `scripts/test.sh`.

| Rank | Feature | Effort | Notes | Status |
|---|---|---|---|---|
| 2.1 | **Copy Text from Image (OCR)**: a screen area, the clipboard image, the selected image file | S | Vision, already used for clipboard OCR; `screencapture -i` for the area | ✅ 2026-10-01 |
| 2.2 | **QR code decoding**: screen area, clipboard, file; links open | S | `VNDetectBarcodesRequest` | ✅ 2026-10-01 |
| 2.3 | **Quicklinks to files, folders and app deep links**, with "Open With" | S | `Quicklink.url` accepts `file://` and app schemes; add an app picker | ✅ 2026-10-01 |
| 2.4 | **Tags for snippets and quicklinks**, plus a tag filter | S | Schema field and ⇥ filter | ✅ 2026-10-01 |
| 2.5 | **Colour picker and conversion**: pick from screen; typed `#hex`, `rgb()`, `hsl()` show a card with "Copy as…" | S | `NSColorSampler` | ✅ 2026-10-01 |
| 2.6 | **Quit All Apps** and **Quit All Except Frontmost** | S | | ✅ 2026-10-01 |
| 2.7 | **Time-zone difference**: `diff new york paris`, `3pm paris in tokyo` | S | Extends `WorldClock.swift` | ✅ 2026-10-01 |
| 2.8 | **Calculator history and date math**: `days until 25 dec`, `monday + 3 weeks`, `25% off 399` | M | Date math in the core or Swift; history list | ✅ 2026-10-01 |
| 2.9 | **Commands for the frontmost app**: pin menu items per app; a "Pinned" section when that app is in front | S | Builds on menu-item search | ✅ 2026-10-01 |
| 2.10 | **Pinned favourites inside a mode or extension search** | S | | ✅ partly: clipboard pins, menu pins per app, favourites on the empty search, query pins. Pins inside extension lists added 2026-10-01: ⌘⇧P or ⌘K → Pin to Top, shown first under "Pinned" in that command's list or grid |
| 2.11 | **AI skills**: scan `SKILL.md` folders (`~/.claude/skills`, `~/.config/agents/skills`, `~/.agents/skills`, custom); list them in Settings → AI; load on demand as a tool | M | Same shape as Raycast's Skills page | ✅ 2026-10-01 |
| 2.12 | **Custom AI agents**: name, icon, instructions, model, allowed MCP tools and skills; each a command with an alias and hotkey | M | Extends AI commands | ✅ 2026-10-01 |
| 2.13 | **Screen awareness**: send the frontmost window, a screen area or the whole screen to AI as an image | M | `screencapture`; image input for Anthropic, OpenAI-compatible and Ollama vision | ✅ 2026-10-01 |
| 2.14 | **Translation**: an inline `… in french` card and a translator view | M | Apple's Translation framework (on-device) or the AI provider | ✅ 2026-10-01 |
| 2.15 | **Screenshot search by content**: OCR the screenshot folder, grid view with dates | M | Reuses 2.1 | ✅ Search Screenshots: the screenshot folder, OCR in the background, kept in memory only (never on disk), lazy thumbnails, Quick Look preview |
| 2.16 | **Notion pages**: search and open | S–M | Raycast's Notion extension with a token first; native fallback | ✅ installed Raycast's Notion extension (built from source, sandboxed). It asks for your Internal Integration Secret on first run (Notion → Settings → Connections → Develop integrations). Raycast's OAuth proxy is refused by design |
| 2.17 | **Hyper key**: Caps Lock becomes ⌃⌥⇧⌘, and a quick press still toggles Caps Lock | M | Event tap plus Input Monitoring; conflicts with BetterModifiers need checking | ➡️ BetterModifiers already does it (Caps Lock → Hyper, HID remap). BetterPalette hotkeys accept ⌃⌥⇧⌘ chords. Decision: keep it there, like window tiling |
| 2.18 | **Double-tap modifiers and single-key hotkeys** (⇧⇧, ⌥⌥) | M | `flagsChanged` event tap | ✅ double-tap ⌘/⌥/⇧/⌃ to open (Settings → General). Single-key hotkeys: won't do, because a bare key as a global hotkey breaks typing; use double-tap, a Hyper chord (BetterModifiers) or an F-key |
| 2.19 | **Uninstall apps**: the app plus related `~/Library` files, a checklist with sizes, moved to Trash | M | Never a permanent delete | ✅ ⌘K → Uninstall: the app plus its ~/Library leftovers, with sizes and a checklist, moved to the Trash |
| 2.20 | **Display resolution presets** | M | `CGConfigureDisplayWithDisplayMode` | ✅ Change Display Resolution: one entry per resolution and display, current marked, ↵ switches. Named presets (⌘S saves the current resolutions of all displays; ↵ loads) |
| 2.21 | **Font search** in a grid of each font's own glyphs | S | `NSFontManager` | ✅ 2026-10-01 |
| 2.22 | **Image conversion** of the Finder selection (PNG, JPEG, HEIC, resize) | S | ImageIO; progress in the status pill | ✅ ⌘K on image files: PNG, JPEG, HEIC, TIFF, 50%; never overwrites |
| 2.23 | **Menu-bar quick access** for built-ins (Caffeinate, next meeting, clipboard) | S | | ✅ menu bar: next meeting (Join), Recent Copies, Caffeinate (☕ in the bar) |

## Phase 2b: feedback from daily use (2026-10-01)

| # | Item | Status |
|---|---|---|
| 2b.1 | Right-click opens the ⌘K panel. Apps get Open Containing Folder, Copy Name, Show Info (⌘I), Show Package Contents, Quit (⌘Q), Hide (⌘H), Force Quit, Hide from Search, Reindex. ⌘M stays the native menu | ✅ |
| 2b.2 | Option to keep the palette open when clicking outside (Settings → General → Palette) | ✅ |
| 2b.3 | Reopening restores the last search and mode, selected so typing replaces it; optional "start fresh after" | ✅ |
| 2b.4 | Esc clears text and mode in one press, then closes; or a toggle makes Esc close at once and keep everything | ✅ |
| 2b.5 | Palette size: Compact (Raycast metrics), Comfortable (default, ×1.15), Large (×1.3). Window, text, rows, icons, footer and ⌘K all scale | ✅ |
| 2b.6 | Taller search row (66 pt × scale), so there's more room to drag the window | ✅ |
| 2b.7 | Clipboard: clickable type filter bar (⇥ / ⌘T), framed preview, "Information" table, favicons on links | ✅ |
| 2b.8 | Clipboard actions: "Paste to <app>", Open Link (⌘O), Open or Show in Finder for files, Copy Recognized Text, Delete (⌘D), Filter by Type (⌘T) | ✅ |
| 2b.9 | Every action's shortcut works straight from the list, not only inside ⌘K | ✅ |
| 2b.10 | Clipboard: rename and edit entries, plus a "merge" or "paste stack" | ✅ Edit… (⌘E) for text, link and colour items in a small editor window, saved encrypted. Rename… (⌘R, sealed, searchable) and a paste stack (⌘⇧↵ adds, ⌥↵ pastes all, one per line) added 2026-10-01 |
| 2b.12 | Perf: "svg + ⇥" was slow because opening logos read and parsed all 3.3k SVGs up front; rows now load icons lazily, only the visible ones (13 ms to open). App actions cached bundle ids (keystroke p95 7.7 → 1.4 ms). Mode-open timings are now in `test.sh` | ✅ |
| 2b.11 | Fuzzy noise: "saf" matches "Ask AI About Front Window" (scattered letters). Penalise gaps more in `core/src/matcher.rs` | ✅ the first query letter must start a word unless the query is contiguous (`core/src/matcher.rs`) |

## Phase 2c: feedback round 3 (2026-10-01)

| # | Item | Status |
|---|---|---|
| 2c.1 | **Crash:** the shortcut recorder used `kVK_F1...kVK_F20`, which is invalid because F1 is 122 and F20 is 90; any modifier-less key trapped. Fixed with an explicit set | ✅ |
| 2c.2 | **Crash:** Apple Intelligence was asked again while a cancelled answer was still streaming (FoundationModels traps). A fresh session is now used when one is responding | ✅ |
| 2c.3 | **Brand Icons:** SVGs re-rendered on every draw. Now rasterised once, off the main thread, and the list redraws per burst. Worst scroll frame 1.9 ms (checked in `test.sh`) | ✅ |
| 2c.4 | **Keywords:** "svg" → the svgl extension; "logo", "brand", "icons" → built-in Brand Icons. Keywords can now target extension commands (`ext:<name>/<cmd>`); old settings are migrated | ✅ |
| 2c.5 | **Clipboard images:** plain paste pastes the OCR text. OCR is no longer in the Information table; "Copy Text ⌘⇧C" shows in the footer | ✅ |
| 2c.6 | **Color Picker:** "failed picking color" came from Raycast's Swift module, which isn't built. The installer now rewrites `import("swift:…")` to a BetterPalette shim; color-picker uses macOS's loupe, and other native modules fail with a clear message | ✅ |
| 2c.7 | **Extensions settings:** lagged because manifests, preferences and the capability scan were re-read on every redraw and keystroke. Now a Raycast-style outline table (Name, Type, Alias, Hotkey, Enabled) with a details and preferences pane, loaded once per selection. Commands can be switched off | ✅ |
| 2c.8 | **Onboarding:** bigger type and spacing, highlight cards, dark icon tiles, the hotkey drawn as real keys, balanced text, narrower permission rows, an AI icon and provider picker, "Import a File…" (detects Raycast JSON, text replacements .plist, Maccy .sqlite, CSV). Confetti replaced by a glowing keyboard asking you to press your hotkey, which closes the tour and opens the palette | ✅ |
| 2c.9 | **svgl first launch:** the last settled render of a view command is cached and shown at once while the extension starts. Actions stay off until the live render lands. Never for OAuth or password extensions | ✅ |

### Emoji (2026-10-01)

| # | Item | Status |
|---|---|---|
| 2c.10 | **Emoji grid, Raycast style:** 8 tiles per row, Recently Used, then Unicode groups in Unicode order (`windows/data/emoji.tsv`, shared with Windows), the selected tile outlined, the name in the footer, 2D arrows. Glyphs are rasterised once off the main thread into a bounded cache (cleared on hide), with up to 16 drawn on the spot per frame. Scroll worst frame 11 → 2 ms, typing 26 → 7 ms; both limits are in `test.sh` (the old guard only timed opening a mode, never scrolling it) | ✅ |
| 2c.12 | **Extensions settings, really fixed.** `--perf-settings` measured 7.3 s to open and 500 ms per change. Cause: about 30 preference controls (native checkboxes at roughly 100 ms each) in a grouped Form inside an HSplitView, which re-measured on every pass. Now a fixed-width pane, a lazy stack and drawn checkboxes: 0.29 s and 49 ms. `test.sh` now fails if any Settings page opens in more than 1 s or redraws in more than 250 ms | ✅ |
| 2c.11 | Emoji ranking: "point" puts ▼ triangles ("down-pointing") before hands ("backhand index pointing"). Weigh Unicode keywords or prefer the pictographic set | ✅ whole word, then word prefix, then inside a word or keyword; Unicode order breaks ties |

## Phase 2d: feedback round 4 (2026-10-02)

| # | Item | Status |
|---|---|---|
| 2d.1 | **svgl flashed:** the cached grid showed, then svgl's first live render (an empty "loading" view) blanked it for seconds, then the logos came back. The cached view now stays until the live view has items, and the switch keeps the selection and scroll | ✅ |
| 2d.2 | **svgl slow to open and scroll:** the render cache was 5.5 MB (95% action panels, useless while cached) and was parsed on the main thread; remote SVG icons were decoded and rasterised inside `draw`; every tile hit the disk for its assets folder; PNGs were re-inflated and colour-converted every frame. Now: action panels stripped (244 KB) and kept parsed in memory; icons decoded on a background queue into display-ready BGRA bitmaps kept on disk as PNG; live renders are turned into view models off the main thread | ✅ |
| 2d.3 | **Brand Icons slow when typing and scrolling:** thumbnails render newest-first on 2 workers (stale requests dropped), are cached as PNG, and the large preview renders off the main thread too; the 3,464 SVGs ship as one memory-mapped pack | ✅ |
| 2d.4 | **Scrolling "too much":** the list jumped a whole row per trackpad event (dozens of rows per swipe). Now pixel-precise, like any Mac list | ✅ |
| 2d.5 | **Hidden main-thread stalls found by the new live harness:** the Calendar permission check (a ~50 ms synchronous XPC call on every open), CPU/memory pills listing running apps on the main thread every second, an environment lookup per keystroke, emoji ranking splitting names inside the sort | ✅ all moved off the main thread or cached |
| 2d.6 | **Guardrail that sees real use:** `--perf-live` drives the on-screen palette with real key and trackpad events (typing, ⌫, held arrows, scrolling; Brand Icons, emoji, clipboard, svgl) and times the main thread per frame, including late async work. `test.sh` fails if any frame's work passes 25 ms, p95 10 ms, or opening a mode 40 ms | ✅ |
| 2d.7 | Onboarding: the hotkey keys glow white, not red | ✅ |
| 2d.8 | Manual: centred layout, light/dark, ⌘K search, bold section titles, Mac/Windows switch, TOC scroll-spy, page transitions, ‹ › page buttons, screenshots on a soft "desktop" backdrop, folders per section | ✅ (view transitions only checked from file://, see the log) |
| 2d.9 | Extensions settings: still laggy in real use; no way to install extensions from the app | ✅ 2026-10-02: AppKit outline with drawn cells, nothing on the page observes Settings, detail pane in its own hosting view; median 26-34 ms per selection (was 77-103), expand 19 (319), typing a search character 33 (73), Enabled 6 (132). `--perf-settings` times 8 real interactions; `test.sh` fails a median over 50 ms or any over 100 ms. Store: 5.13 |
| 2d.11 | **Extensions settings rethought, Raycast v2 style** (from Raycast's "Settings in Raycast" video and the v2 manual): every installed extension is a sidebar entry with its own page (icon, name, description, an on/off switch in the toolbar, preferences as label-left/control-right rows saved as you go, commands with alias box, hotkey keycaps and checkbox, "›" for a command's own preferences, what it can do, about, uninstall). The old list-plus-side-pane is now an overview with search, the Store and a switch per extension. The Store sheet restyled to match. `betterpalette://settings/extensions/<name>` | ✅ 2026-10-03 |
| 2d.10 | Bundle 25 MB → 11 MB: logos packed into one file (15 MB of 4 KB blocks → 5 MB), binary dead-stripped and stripped (8.2 → 4.2 MB, symbols kept in a dSYM next to the build) | ✅ |

## Phase 5: Raycast manual gaps (from `research/raycast-manual-gap.md`, 2026-10-02)

The full comparison has 470 rows (on 2026-10-02: ✅ 137 · 🟡 106 · ❌ 192 · ⛔ 35; refreshed per platform on 2026-10-07 and 2026-10-11, see Phase 6). These are the top missing items, ranked for daily use and a company rollout. S ≤ 2 days, M ≈ a week, L more.

| # | Item | Effort | Status |
|---|---|---|---|
| 5.1 | Snippet placeholders: `{cursor}`, `{argument name= default= options=}` with a fill-in form, `{date format= offset=}`, `{clipboard offset=}`, nested `{snippet}`, `{selection}`, pipe modifiers; also in quicklinks and AI commands | M | ✅ 2026-10-02: `Placeholders.swift`, Raycast syntax, also `{day}`, `locale=`, `raw`; quicklinks and AI prompts too (no asked arguments there yet: 5.9, 5.12); no `{calculator}`/`{browser-tab}` (Windows has both since 2026-10-07, 6.7) |
| 5.2 | Switch Windows: every window of every app, searched by title; minimise, close, fullscreen | S | ✅ 2026-10-02: `win` or **Switch Windows**; current Space first, then minimised/hidden, then other Spaces; ↵ raises (unminimises, unhides); ⌘K close, minimise, fullscreen, quit, hide, copy title. AX off the main thread, 0.3 s per app, cached list. `SwitchWindows.swift` |
| 5.3 | Persistent AI chat: saved history, chat list, search, rename, pin, delete, copyable code blocks, regenerate | L | ✅ Mac 2026-10-07 (`ChatStore.swift`, Windows' file shapes, owner-only `ai-chats/`; AI Chats with a preview, ⌘H/⌘R/⌘P/⌃X, regenerate, numbered code blocks) · Windows ✅ 2026-10-05 (saved chats, list, rename/pin/delete, regenerate, code blocks) |
| 5.4 | Managed settings (configuration profile): force or lock AI provider, AI off, clipboard retention cap, ignored apps, extension allow-list | M | ✅ 13 keys for `dev.kobetools.betterpalette` (`Managed.swift`), laid over settings without touching settings.json and checked where each feature runs; locked controls say "Managed by your organization"; sample `docs/managed/BetterPalette.mobileconfig`, manual page Reference → Managed Settings. Read at launch only |
| 5.5 | Files in root search, recent files on the empty search, more scopes, hidden files | M | ✅ 2026-10-07 Mac: up to five Spotlight files under Files (150 ms debounce, its own queue, narrowed as you type), Recent Files from last-used dates, folders to search, hidden files (`rootFileSearch`, `recentFiles`, `fileSearchScopes`, `fileSearchHidden`); a `root_files` --perf-live scenario. Windows ✅ 2026-10-05 |
| 5.6 | Several AI providers and models at once, a model picker per chat, command and agent; key check | M | ✅ Mac 2026-10-07 (`AI+Models.swift`: the same keys, ⌘M per chat with Apple Intelligence as `apple`, Check) · Windows ✅ 2026-10-05 (`aiModels`, `aiProviders`, Ctrl+M per chat, Check) |
| 5.7 | Remote MCP servers (streamable HTTP / SSE, headers, OAuth PKCE), server status and tool list | M | ✅ Mac 2026-10-07 (`MCPHTTP.swift`, `MCPOAuth.swift`: streamable HTTP + SSE fallback, headers in the secret store, status and tools, OAuth with the same flow as Windows, checked against the same 127.0.0.1 mocks; the default browser and the `betterpalette://oauth/mcp` deep link) · Windows ✅ 2026-10-05 (streamable HTTP + SSE fallback, headers in the secret store, status and tools); OAuth ✅ 2026-10-06 (MCP auth spec: resource + AS metadata discovery, dynamic client registration, PKCE S256 with `resource`, deep-link or 127.0.0.1 redirect, refresh, Sign in / Sign out; self-tested against a 127.0.0.1 mock, not yet against a real server) |
| 5.8 | Rich clipboard: keep RTF/HTML, "Paste as", primary-action setting, Emails filter, unlimited retention, OCR speed setting | M | ✅ 2026-10-07 Mac (Windows ✅ 2026-10-05): HTML and RTF sealed in the store (≤ 1 MB, read on paste), Paste as Plain ⇧↵ / Rich Text ⌘⇧V, `clipboardPrimaryAction`, Email filter, `clipboardKeepForever` under `ClipboardMaxDays`, `clipboardOcr` idle/off |
| 5.9 | Quicklinks 2.0: several arguments with defaults and options, custom icon, Create Quicklink from the front browser tab, Save as Quicklink | M | ✅ 2026-10-07 Mac (Windows ✅ 2026-10-05): arguments asked in the field, `icon` (emoji or image file), the front tab by one Apple Event (Safari, Chrome family, Arc) or Accessibility (Firefox), ⌘S on URL rows and on clipboard links. `BrowserTab.swift` |
| 5.10 | Hotkey clash detection between BetterPalette's own commands; per-command double-tap, left/right modifiers | S | ✅ 2026-10-07 Mac (Windows ✅ 2026-10-06): every hotkey box (General, Commands & Hotkeys, extension pages) records double-taps, lone right-hand taps and left/right chords (`⌘ ⌘`, `Right⌘`, `Right⌥+Space`) and refuses another command's keys, naming it; Settings → General → Shortcut conflicts lists duplicates, overlaps and hotkeys macOS refused (`eventHotKeyExistsErr`). One CGEventTap on its own thread, only while one is set, also serving `doubleTap`; it swallows a sided chord's key only with Accessibility (with Input Monitoring alone the key also reaches the app) and never asks for either. New key `modifierHotkeys` (`ModifierHotkeys.swift` documents the grammar); `commandHotkeys` unchanged |
| 5.11 | Calendar actions: create event, accept/decline, copy availability, choose calendars, more meeting providers | M | ✅ 2026-10-07 (Mac; Windows ⛔, no calendar API for unpackaged apps): Create Event from My Schedule or root search in plain words (`lunch with sam tomorrow 1pm`, `for 15 min`, ranges, all day) with a pick-the-calendar confirm step, write access asked only then; Copy Availability for today, tomorrow, this week (working hours and shortest slot in Settings); Settings → Calendar chooses the calendars (`hiddenCalendars`) and the default calendar and length; Join knows 23 providers (Slack huddles, Around, Whereby, GoTo, Jitsi…) and unwraps Outlook Safe Links. Accept/decline ⛔: EventKit can't change your participation status, so unanswered invitations are marked Invited and ⌘R opens them in Calendar to answer |
| 5.12 | AI commands: model per command, `{selection}`/`{argument}`/`{clipboard}` in prompts, Quick Fix in place, Create AI Command | S | ✅ Mac 2026-10-07 (model per command, `{argument}` before the selection, `{clipboard}`-only prompts, Create AI Command, Save Question as AI Command) · Windows ✅ 2026-10-05; Quick Fix on neither |
| 5.13 | In-app extension store: browse, install, update, uninstall | M | ✅ 2026-10-02: Settings → Raycast Extensions → Browse Store. Listing from Raycast's store API, source from GitHub at the listed commit (blob hashes checked), capability scan shown before building, then `install-extension.sh` (bundled). Update check, uninstall to the Trash, `betterpalette://store?q=`, and the **Extension Store** command in the palette (`cmd:store`, 2026-10-02). Windows ✅ 2026-10-05 (palette mode, Store window, update checks) |
| 5.14 | Snippet expansion options: after a delimiter or at once, inside words, per-app off list, delay; create/pin/edit/delete from the palette | S | ✅ 2026-10-02: Settings → Snippets → Expansion Options…; ⌘N ⌘P ⌘E ⌘D ⌃X in Search Snippets |
| 5.15 | Export/import: snippets and quicklinks JSON, full settings file (no secrets), Raycast aliases and hotkeys | S | ✅ 2026-10-07 Mac (Windows ✅ 2026-10-05, `Exchange.cs`): `Exchange.swift`, the same file format both ways, merge-skip-duplicates, Windows-only keys written through; Raycast aliases and hotkeys as Carbon key codes; Settings → Import & Export |
| 5.16 | Window management without BetterModifiers: restore, fullscreen, previous display, cycle halves, gaps | M | ✅ 2026-10-02: Restore, Toggle Fullscreen, Previous Display; halves cycle ½ → ⅓ → ⅔; gap setting. Still off by default |
| 5.17 | Configurable fallback commands | S | ✅ 2026-10-07 Mac: `fallbackCommands` (Windows' shape), Settings → General → Fallback Commands. Windows ✅ 2026-10-05 (`windowsFallbackCommands`) |
| 5.18 | Translator view (2.14 promised one; only the inline card exists) | S | ✅ Mac 2026-10-07 (Translate, Translate Selection, `translatorLanguages`; on-device Translation first, else the AI provider) · Windows ✅ 2026-10-05 |
| 5.19 | Emoji extras: skin tones, pin, custom keywords, paste and keep open, copy code point | S | ✅ 2026-10-07 (Windows 2026-10-05): default and per-emoji skin tones at draw and paste time (couples and handshakes per person, families none), Pinned section, your own keywords, ⇧↵ Paste and Keep Open, ⌘⇧C Copy Code Point; Mac keys `emojiSkinTone`, `emojiSkinTones`, `emojiPins`, `emojiKeywords` (Windows to adopt them) |
| 5.20 | System commands: media keys, volume, mic mute, Show Desktop, Hide Others, Unhide All, Do Not Disturb, Open Trash, Quit All exclusions | S | ✅ 2026-10-02 except Do Not Disturb (no public API). Empty Trash removed (never delete outright) |
| 5.21 | Script commands: password and dropdown arguments, `needsConfirmation`, `currentDirectoryPath`, image icons, live reload, several folders | S | 🟡 Mac · Windows ✅ 2026-10-05. Mac 2026-10-07: several folders (`scriptsDirectories`, Commands & Hotkeys → Script Commands → Add Folder…) and live reload (FSEvents, index rebuilt only when search would change). The Mac still lacks password and dropdown arguments, `needsConfirmation`, `currentDirectoryPath` and image icons |
| 5.22 | Root-search ergonomics: ⇧⌘D disable, Copy Deeplink, reorder favorites, Quick Look panel on ⌘Y, ⌘Esc to root, Reset Search History, ⌃J/⌃K | S | ✅ 2026-10-07 Mac: ⇧⌘D Disable Command (+ Disabled Commands in Settings), Copy Deeplink, ⌥⌘↑/↓ favourites, ⌘Esc to root, Reset Search History, ⌃J/⌃K, ⌘Y Quick Look in the real QLPreviewPanel following the selection. Windows ✅ 2026-10-06 |
| 5.23 | Corporate network for extensions: system proxy and keychain CAs passed to Node | S | ✅ static proxies and PAC → `HTTPS_PROXY`/`HTTP_PROXY`/`NO_PROXY` + `NODE_USE_ENV_PROXY=1` (the pinned Node 22.23.1's fetch and https honour it); admin/user trusted roots → `extra-ca-certs.pem` → `NODE_EXTRA_CA_CERTS`, readable in the sandbox (`CorporateNetwork.swift`). No proxy credentials, SOCKS or WPAD |
| 5.24 | Screenshots: `name:` `text:` `date:` filters, Paste Latest Screenshot, grid view, extra folders | S | ✅ 2026-10-07 (Windows 2026-10-05): filters, Paste Latest Screenshot, extra folders (`screenshotFolders`), a thumbnail grid (4 a line, made off the main thread, 24 MB, emptied on hide) on a shared tile grid that Brand Icons (6 a line) and extension grids use too |
| 5.25 | Calculator: hex/binary, timestamps, hyperbolic trig, px at a DPI, workdays, copy question and answer | M | ✅ 2026-10-07: the core's hex/binary, timestamps, hyperbolic trig, px at a DPI (2026-10-03, both shells); workdays and Copy Question and Answer (⇧⌘C) on the Mac too (Windows had them first) |

Docs drift found by the comparison: `docs/manual/extensions.md` still called BrowserExtension, `runInTerminal` and window management unsupported, and `script-commands.md` said inline mode wasn't supported (both fixed 2026-10-02). ROADMAP 2.12 overstated agents (no per-tool MCP choice yet).

Docs drift found on 2026-10-07 (the full list is at the top of `research/raycast-manual-gap.md`): 5.13 said the Mac had no palette Store command (it has `cmd:store` since 2026-10-02; fixed above); 5.21 understated what the Mac's scripts lack (fixed above), and `windows/PARITY.md` points at a `Scripts.cs` that doesn't exist; Phase 3 said clipboard rename wasn't done (fixed below); SCOPE §5 still rules out a store UI that 5.13 built; `windows/README.md` still describes a `ListBox` results list, "standard light WPF controls" in Settings and extensions as "not ported yet"; `docs/manual/productivity/screen-tools.md` says Windows QR codes aren't supported "yet", though it's a decided skip. On 2026-10-11 all of these were fixed but SCOPE's, which is the user's call, along with newer drift (the gap list's "Docs drift noticed").

## Phase 6: the rest of the manual gap (from `research/raycast-manual-gap.md`, 2026-10-07)

The gap list has a Mac and a Windows column, 470 rows each. Rechecked on 2026-10-11 at `1e64ff2`, after the Mac's Phase 5 port and Windows' three tracks: **Mac ✅ 227 · 🟡 103 · ❌ 99 · ⛔ 41**, **Windows ✅ 249 · 🟡 102 · ❌ 63 · ⛔ 56**; after the second round of Windows tracks the same day, **Windows ✅ 291 · 🟡 87 · ❌ 36 · ⛔ 56** (on 2026-10-07: Mac ✅ 176 · 🟡 107 · ❌ 147 · ⛔ 40, Windows ✅ 219 · 🟡 99 · ❌ 96 · ⛔ 56). These items group what's still ❌ or 🟡, ranked for daily use and a company rollout. Windows is ahead because the Phase 6 tracks landed there first; the Mac's catch-up on Phase 5 is 6.11. S ≤ 2 days, M ≈ a week, L more. ⛔ marks a platform where the item doesn't apply.

On 2026-10-07 work started on Windows in three parallel tracks while the Mac is worked on by hand: **A** Run command and root search (6.1, 6.2); **B** AI chat depth, AI context and MCP extras (6.3, 6.4, 6.6); **C** the CLI provider, placeholders and snippets, and small extras (6.5, 6.7, 6.8, 6.9). On 2026-10-11 a second round: **AI** (the rest of 6.3, 6.6, 6.9; 6.10, 6.13, 6.16), **productivity** (the rest of 6.4 and 6.8; 6.17–6.20, 6.23, 6.24) and **operations** (the Mac's shared keys, 6.21, 6.22, 6.25, 6.26, 6.29, 6.31, 6.32).

**Tier 1: daily use and the rollout**

| # | Item | Effort | Status |
|---|---|---|---|
| 6.1 | **Run command** (Windows): `.exe`, `.cpl`, `.msc`, `%VAR%` and `shell:` targets typed in root search, Run as administrator (Ctrl+Shift+↵), Win+R's history (RunMRU), custom run commands with an alias and a shell | M | ⛔ Mac · ✅ Windows 2026-10-07 (root Run rows, Run mode with its own and Win+R's history, read only; custom run commands; admin through UAC) |
| 6.2 | **Root search**: a sensitivity setting (Low/Medium/High in `core/src/matcher.rs`), compact window mode, destructive actions in red, extra app search folders, an app's hotkey hiding the app when it's already in front | M | ☐ Mac · ✅ Windows 2026-10-07 (sensitivity as a filter in the shell; the core is unchanged) |
| 6.3 | **AI chat depth**: edit a message and re-run, find in chat, branch, archive and Recently Deleted, temperature and reasoning effort, a default model per feature (Quick AI, translator, AI commands), regenerate with another model, previous/next chat, a separate chat window that stays open, headings and lists in answers | L | ☐ Mac (after 5.3) · ✅ Windows 2026-10-11 (edit and re-run, branch and duplicate, find, archive and Recently Deleted, creativity and reasoning per chat, default model per feature, the AI Chat window (Ctrl+J); regenerate with another model (Ctrl+Shift+R), previous / next chat (Ctrl+[ / Ctrl+]), headings and bullets drawn by line) |
| 6.4 | **AI context**: send a clipboard item, a file or a screenshot to a chat; screen awareness with the window's text (Accessibility / UI Automation), the browser tab's URL and content and the Finder/Explorer selection; built-in tools `@clipboard`, `@files`, `@snippets`, `@quicklinks`, `@calendar` (Mac), with @-mentions in the composer | L | ☐ Mac · ✅ Windows 2026-10-14 (Send to AI Chat on clipboard items and files; window text, browser tab and the Explorer selection as removable chips; `@clipboard`, `@files`, `@snippets` and `@quicklinks`; `@calendar` ⛔, no calendar API) |
| 6.5 | **Bring your own subscription**: Claude Code (`claude -p`, streamed JSON) and Codex CLI as AI providers, so a Claude or ChatGPT seat works without an API key | M | ☐ Mac · ✅ Windows 2026-10-07 (tools off by flags, and the run killed if a tool call appears; Codex's flags depend on its version) |
| 6.6 | **MCP extras**: a catalog of popular servers with prefilled forms, per-server instructions, "Ask <server>" root commands, Stop and Restart on the card | M | ☐ Mac (after 5.7) · ✅ Windows 2026-10-11 (catalog, per-server instructions, Ask <server>; Stop and Restart on the card, stdio and remote) |
| 6.7 | **Placeholders and snippets**: `{calculator}`, `{browser-tab}` (Mac `ExtensionBrowser.swift`, Windows `BrowserTab.cs`/`BrowserAutomation.cs`), rich-text snippets (HTML/RTF kept with the snippet), a primary action for Search Snippets (paste or copy) | M | ☐ Mac · ✅ Windows 2026-10-07 |
| 6.8 | **Calculator**: decimals and thousands from the system locale (`3,5 + 1`), copy the unformatted answer | S | ☐ Mac · ✅ Windows 2026-10-11 (decimal comma from the region, a core opt-in off on the Mac; thousands separators in input and answers and Copy Unformatted Answer in the shell, `windowsCalculatorGrouping`) |
| 6.9 | **Translator extras**: word and character counts, swap languages, a source-language picker, continue in AI | S | ☐ Mac (after 5.18) · ✅ Windows 2026-10-11 (counts, swap (Ctrl+S), source language (Ctrl+P), Continue in AI Chat (Ctrl+Shift+A) with the original and the translation as context) |
| 6.10 | **AI commands**: Quick Fix in place (replace the selection without opening the palette), creativity and reasoning per command, highlight what changed | S | ☐ Mac · ✅ Windows 2026-10-11 (Quick Fix in place per command, its creativity and reasoning, a word diff against the selection in the answer, Ctrl+Shift+H) |
| 6.11 | **The Mac's port list**: everything in `windows/PARITY.md` "Windows first" (5.3, 5.5–5.10, 5.12, 5.15, 5.17–5.19, 5.21, 5.22, 5.24, workdays, Copy Question and Answer), in that file's order, with the shared keys | L | 🟡 Mac 2026-10-07: everything but the rest of 5.21 (script commands' password and dropdown arguments, `needsConfirmation`, `currentDirectoryPath`, image icons) · ✅ Windows |
| 6.12 | **Calendar actions** (5.11): create event, accept or decline, copy availability, email attendees, choose calendars, more meeting providers (Slack Huddles, FaceTime, Whereby, Jitsi), the Meet browser, auto-join with a confirmation, a countdown in the menu bar | M | 🟡 Mac 2026-10-07 (5.11): create event in plain words, copy availability, choose calendars, 23 meeting providers; accept or decline ⛔ (EventKit can't). Not attendees, location or reminders on a new event, email attendees, the Meet browser, auto-join or a countdown · ⛔ Windows (package identity) |

**Tier 2: depth**

| # | Item | Effort | Status |
|---|---|---|---|
| 6.13 | **Projects**: chats grouped with instructions, memory and a working directory whose `AGENTS.md` / `CLAUDE.md` is read | M | ☐ Mac · ✅ Windows 2026-10-11 (projects in Settings → AI, a root command each, Project… in a chat, the project's memory for "remember", AGENTS.md and CLAUDE.md capped at 20,000 characters each) |
| 6.14 | **Scheduled AI prompts** (once, hourly, daily) posted into a chat, run locally while the app runs | M | ☐ Mac · ✅ Windows 2026-10-14 (Settings → AI → Scheduled prompts, `windowsScheduledPrompts`; one timer only while one is on; a missed run within the day once on start; answers added to the prompt's own saved chat with a HUD note; plain answers, no tools; managed policy, provider blocks and Keep chat history respected) |
| 6.15 | **Extensions as AI tools** (Raycast's AI Extensions, the manifest's `tools`), @-mentioned in chat | L | ☐ Mac · ✅ Windows 2026-10-14 (tools built at install with their input schemas from the TypeScript `Input` type; per-extension switch, off by default, `windowsExtensionAiTools`; offered when @-mentioned; each call approved like an MCP tool and run in the extension's sandboxed host; checked with the fixture's tool, not yet with a real extension's) |
| 6.16 | **Agents**: a per-tool MCP scope (2.12 promised it), switch agent mid-chat, reasoning effort, built-in agents | M | ☐ Mac · ✅ Windows 2026-10-14 (per-tool MCP scope, reasoning effort per agent, switch agent mid-chat (Ctrl+G, the chat window's agent box); built-in Writer, Coder and Researcher with their own tool scope, listed with yours, Edit a Copy, `windowsBuiltInAgents`) |
| 6.17 | **Clipboard**: group simultaneous copies, Paste as PNG, delete the last hour or day, send to AI, share an item | S | ☐ Mac · ✅ Windows 2026-10-11 (bursts within 500 ms from one app as one entry, Paste as PNG, delete the last hour or 24 hours, Send to AI Chat (6.4), Share… through `DataTransferManager`; the share sheet unverified by a person yet) |
| 6.18 | **File search**: sort a folder by date or name (remembered per folder), Exclude from Index (our own ignore list), Open in Terminal, Save as Quicklink on files | S | ☐ Mac · ✅ Windows 2026-10-11 (sort per folder in `windowsFolderSort`, `windowsFileSearchExcluded`, Windows Terminal or the default console, Save as Quicklink on files and folders) |
| 6.19 | **Emoji**: `:` autocomplete in any text field (the snippet keyboard hook), a column count, a primary action | M | ☐ Mac · 🟡 Windows 2026-10-11: emoji a line (6–10) and ↵ paste or copy; not the `:` autocomplete (it needs the hook to swallow keys and find the caret in any app: README → Productivity extras) |
| 6.20 | **Auto Quit**: a default duration, a pause while media plays or a call records, never Finder, Explorer or BetterPalette | S | ☐ Mac · ✅ Windows 2026-10-11 (`windowsAutoQuitDefaultMinutes`, `windowsAutoQuitPauseForMedia`: Core Audio sessions for sound, the microphone's consent store, read only) |
| 6.21 | **Diagnostics and a local Send Feedback bundle**: version, settings without secrets, recent logs and self-test results in a file you choose; Secure Input and keyboard-hook checks. Nothing is sent anywhere (no telemetry) | S | ☐ Mac · ✅ Windows 2026-10-11 (the Diagnostics command and Settings → About: a .zip with the version, OS, redacted settings and logs, the last self-test, the keyboard hooks and refused hotkeys; Secure Input ⛔ on Windows, elevation said instead) |
| 6.22 | **Scheduled exports** (daily or weekly, old ones deleted), on top of 5.15 | S | ☐ Mac · ✅ Windows 2026-10-11 (settings and snippets in one file, a folder you choose, the newest N kept and older ones recycled; a timer only while on) |
| 6.23 | **Script commands**: `description` and `author`, URL and dark icons, scripts as fallback commands, a "Create Script Command" template | S | ☐ Mac (after 5.21) · ✅ Windows 2026-10-11 (https icons cached in `script-icons`, ≤ 100 files and 8 MB; `script:<path>` fallbacks; PowerShell/Python/Batch/Node/Bash templates) |
| 6.24 | **Quicklinks and keys**: Search Quicklinks, Prefer Existing Tab, Copy Name, sections in ⌘K, an inline hotkey recorder, Remove Alias / Remove Hotkey actions, ⇧⌘/ opens the manual | S | ☐ Mac · ✅ Windows 2026-10-14 (Search Quicklinks, Copy Name, sections in Ctrl+K, Remove Alias / Remove Hotkey, F1 and Ctrl+Shift+/ open the manual (built into `dist\manual`); Prefer Existing Tab for the tab each browser window shows (read only, private windows never; `windowsQuicklinkPreferExistingTab`, off), Record Hotkey… in Ctrl+K with clash checks) |
| 6.25 | **Managed settings**: a key for AI memory, an org-supplied provider list and key | S | ☐ Mac · ✅ Windows 2026-10-11 (`AIMemory`, `AIProviders`, `AIAPIKey` in the ADMX: memory forced off or on, the organization's providers read-only and never saved, its key never logged, shown or saved) |
| 6.26 | **Extensions**: proxy and CA for Node on Windows (the Mac's `CorporateNetwork.swift`), Form.FilePicker and date pickers on the Mac | S | ☐ Mac · ✅ Windows 2026-10-11 (the user's or WinHTTP proxy, PAC and WPAD resolved, → `HTTP(S)_PROXY`/`NO_PROXY`; Group Policy, Enterprise and added roots → `NODE_EXTRA_CA_CERTS`; also for the Store's npm builds; checked with a mock proxy) |

**Tier 3: low priority**

| # | Item | Effort | Status |
|---|---|---|---|
| 6.27 | **Window-management extras**: fourths and sixths, maximize height or width, move keeping the size, multi-app layouts. BetterModifiers' job; only for colleagues without it | M | ☐ Mac · ✅ Windows 2026-10-15 (2026-10-14: fourths, sixths, Maximize Height / Width, Move Left / Right / Up / Down keeping the size; 2026-10-15: multi-app layouts, `windowsWindowLayouts`: Save Current Layout… records this desktop's windows as fractions of their display, a layout places running windows and launches the rest; with the other window commands, off by default) |
| 6.28 | **Themes**: palette colours, a light palette | M | ☐ Mac · ✅ Windows 2026-10-15 (`windowsPaletteTheme`: follows Windows' app mode by default, or Light / Dark; `windowsPaletteAccent`: Windows' accent, seven presets or neutral Graphite, for the selection, the tile ring, the field's selection and links; a designed light palette, text ≥ 4.5:1 for any accent; one theme of frozen brushes swapped while hidden, nothing per keystroke) |
| 6.29 | **Game launcher** (Steam, Epic libraries) | S | ⛔ Mac · ✅ Windows 2026-10-11 (Steam libraries and Epic manifests as root results, launched through their URL schemes, read per session and dropped on hide) |
| 6.30 | **Crypto rates** in the calculator: a new network source, opt-in | S | ☐ Mac · ✅ Windows 2026-10-14 (off by default, `windowsCryptoRates`; CoinGecko's free public API for ten coins, at most hourly, cached like the ECB rates; the core unchanged; coin amounts with four significant digits) |
| 6.31 | **System toggles**: Bluetooth, airplane mode, Night Light and HDR, dismiss notifications; Hibernate, Do Not Disturb and a per-app volume mixer on Windows | M | ☐ Mac · 🟡 Windows 2026-10-11: done Hibernate (when it's on), Bluetooth and Wi-Fi (`Windows.Devices.Radios`), the Volume Mixer mode (Core Audio sessions); not airplane mode, Night Light, Do Not Disturb or dismissing notifications (no supported API), nor HDR |
| 6.33 | **System Settings options**, not only panes: what System Settings' own search knows (each pane's `.searchTerms`: sections, their words and deep-link anchors) plus the option labels in its strings tables ("Show inline predictive text", "Natural scrolling"), linked to the section sharing their rarest word. Read off the main thread once per launch (about 200 ms, 1.4k entries), then appended to the root index in 3 ms (a rebuild there cost root typing 5 ms p95 in `--perf-live`). Options rank a tier below panes, apps and commands, and their keywords match by whole words. Pane names fixed where the bundle has an identifier (PowerPreferences → Battery) | S | ✅ Mac 2026-10-22 · ☐ Windows |
| 6.32 | **Ollama's model library** in the app (pull, delete) | S | ☐ Mac · ✅ Windows 2026-10-11 (Settings → AI → Ollama models: the installed ones, Pull with progress and Cancel, Delete; checked against a mock) |
| 6.33 | **Mouse and hover everywhere in the palette**: the row or tile under the pointer lit, ⌘K as a menu (hover, click, press-drag-release, right-click release, a click outside closes), every footer hint a button, the mode chip goes back, chips' ×, copyable detail values | S | 🟡 Mac 2026-10-13: ⌘K with the mouse, clickable footer hints, click / double-click / right-click on rows; not the hover on rows and tiles, the mode chip, the chips' ×, the detail values · ✅ Windows 2026-10-15 (one hover index drawn as a layer over the custom-drawn list, never a refresh: 200 moves at p95 ≈ 0.001 ms; ⌘K as on the Mac; the footer's ↵ and Ctrl+K, Ask AI Tab, the left pill where Tab cycles a filter, the clipboard filter's segments and Tab cap, the mode chip (back, as Esc), the AI chips' ×, Information values copy or open, Copy on code blocks) |
| 6.34 | **Settings window: the Mac's structure, Windows 11's look** (`research/settings-design.md`): one shared description of the pages (`shared/settings-pages.json`), sidebar groups with icon tiles, a page header with a subtitle, grouped rows with footnotes, master-detail Snippets and Quicklinks | M | ☐ Mac (read `shared/settings-pages.json` instead of `SettingsPage`'s tables) · ✅ Windows 2026-10-15 (2026-10-14: the sidebar groups and tiles, the page header, back and forward, grouped rows with long descriptions moved to footnotes, Commands & Hotkeys as its own page, master-detail Snippets and Quicklinks saved as you type, light and dark, the open-time and memory gates; 2026-10-15: the segmented Size control, a page per installed extension built when first shown, opening measured with 30 extensions installed, a polish pass over every page) |
| 6.35 | **Stock quotes**: X's cashtags in the palette, `$nvda` or a company's name, its price and chart over 1D … Max | M | ☐ Mac · ✅ Windows 2026-11-12 (`windowsStockQuotes`, on: nothing is asked until `$` and a letter, the `stock` keyword or "… stock" is typed; Yahoo Finance's public search and chart endpoints, no key; answers in memory only; the chart custom-drawn, `StockChart.cs`) |

## Phase 4: documentation (for another agent)

- **4.1 User manual site, in the style and spirit of manual.raycast.com.** ✅ 2026-10-01: 20 pages in `docs/manual/`, built by `scripts/build-docs.sh` into `docs/site/` (gitignored)
  - Per-feature pages: Launcher, Clipboard History, Snippets, Quicklinks, Calculator & answers, AI (agents, skills, MCP), Raycast extensions, Script Commands, Window commands, Settings, Keyboard shortcuts, Privacy.
  - Each page: what it does, how to open it, keys, settings, tips, and screenshots from `--snapshot`.
  - A static site generated from Markdown under `docs/`. No tracking.
  - Sources: README.md, the "Keyboard Shortcuts" sheet in `Palette.swift`, SCOPE.md and this file.

## Phase 3: the rest of the catalogue

- ✅ File search by content and path browsing (`/Users/…/` lists children, ⇥ steps in).
- ✅ Clipboard: edit entries (rename followed in 2b.10).
- ✅ Auto Quit for idle apps (Settings → General, or ⌘K on an app).
- ✅ AI profile and memory (a local file, owner-only, opt-in).
- ✅ More window layouts: thirds, two-thirds, quarters, center half, reasonable size, next display, plus custom layouts as screen percentages (Settings → General).
- ✅ Emoji search with AI ("Ask AI for emoji" when names don't match; picks shown first).
- GIF search: Raycast's `gif-search` builds and installs, but sends every query to a third-party API (`api.thefinergifs.club`) as well as Giphy, and runs `/usr/bin/swift` (no sandbox). Not installed. Your call: `bash scripts/install-extension.sh gif-search`.
- ✅ Caffeinate.
- ✅ Contacts: search; copy, email, call, FaceTime, open in Contacts.

---

## Log

- **2026-11-10 (Windows, from daily use):** screen zoom. Hold Alt (or Ctrl+Alt, or Win) and turn the mouse wheel to zoom the whole screen around the pointer, in any app, with no steps: macOS's Accessibility → Zoom scroll gesture, which Windows' own Magnifier only does in fixed steps and while its app runs. A low-level mouse hook (in only while the setting is on) and the Magnification API's full-screen transform, eased once per composed frame. Off by default; `windowsScreenZoom`; Settings → Window Management → Displays. Windows only: the Mac has it built in. `--selftest` checks the setting, the arithmetic and the card; `--verify-live` drives the real hook and magnifier; a real Alt + scroll is checklist item 97 in `windows/README.md`.

- **2026-10-26 (Phase 6, Windows, fourth round):** palette themes (follow Windows, Light or Dark, with Windows' accent or one of eight; one theme object of frozen brushes swapped while hidden, text contrast ≥ 4.5:1 in both), multi-app window layouts (Save Current Layout…, one command per layout), and Settings' last pieces: the Size segmented control and a page per installed extension (built when first shown; Settings opens in ~276 ms warm with 30 extensions). The Mac's mouse port (hover on rows and tiles, the mode chip, copyable values, Copy on code blocks) is on the branch `mac/mouse-hover`, written without a Mac to build it: build and test it there before merging. `windows\test.ps1` with perf: 338 checks, hidden 44.8 / 50.7 MB, keystroke p95 7.1 ms.

- **2026-10-15 (Phase 6, Windows, third round):** three tracks, merged and tested together.
  - **Mouse (6.33):** the row or tile under the pointer lit (one overlay rectangle, no row redraws or refreshes), Ctrl+K as a menu (hover, click, press-drag-release, right-click release, the wheel), footer hints and the mode chip as buttons, chips' ×, copyable detail values, a Copy link on code blocks. The Mac's click model kept (click selects, double-click runs, right-click opens Ctrl+K).
  - **Settings window (6.34):** the Mac's structure with Windows 11's look: the pages' groups, order, subtitles and icons from `shared/settings-pages.json` (the Mac can read it later), coloured icon tiles, page headers, one card per group with footnotes for long explanations, back and forward, Snippets and Quicklinks as list and editor. Opening warm went from ~540 ms to ~230 ms and memory after closing from 83 MB to 25 MB (`research/settings-design.md`).
  - **Features:** `@snippets` and `@quicklinks`, Prefer an open tab, Record Hotkey… in Ctrl+K, built-in Writer, Coder and Researcher agents, scheduled AI prompts, extensions' `tools` as AI tools, opt-in crypto prices, fourths, sixths, maximize height or width and move keeping the size.

- **2026-10-11 (Phase 6, Windows, second round):** three tracks, merged and tested together: `windows\test.ps1` with perf, 306 checks, hidden 43.6 MB at start and 50.1 MB after every mode, keystroke p95 9.6 ms.
  - **AI:** regenerate with another model, previous / next chat, headings and lists in answers, MCP Stop and Restart, the translator's Continue in AI Chat, Quick Fix in place with creativity, reasoning and a word diff per command, per-tool MCP scope and reasoning per agent and switching agent mid-chat, and Projects (instructions, memory, a working directory's `AGENTS.md` / `CLAUDE.md`).
  - **Productivity:** the Explorer selection as an AI chip, thousands separators and Copy Unformatted Answer (in the shell; the core is unchanged), clipboard bursts, Paste as PNG, delete by hour or day and Share, file sort per folder, Exclude from Index, Open in Terminal and Save as Quicklink, emoji a line and the primary action, Auto Quit's default and its pause for sound and the microphone, script `description` / `author` / URL icons, scripts as fallbacks and a template, Search Quicklinks, Ctrl+K sections, Remove Alias / Hotkey, and the bundled manual on F1. Skipped: the `:` emoji autocomplete (it would add work to every keystroke of the typing hook).
  - **Operations:** Windows reads the Mac's shared keys (`rootFileSearch`, `recentFiles`, `fileSearchScopes`, `fileSearchHidden`, `fallbackCommands`, `emoji*`, `screenshotFolders`), a diagnostics zip with secrets taken out, scheduled exports, the `AIMemory` / `AIProviders` / `AIAPIKey` policies, the system proxy and enterprise roots for extensions' Node, Steam and Epic games, Hibernate, Bluetooth and Wi-Fi toggles, a Volume Mixer, and Ollama's model library. Skipped: Night Light, airplane mode and Do Not Disturb (no supported API).
  - **Cleanup:** the two tracks' Core Audio interop merged into `Native/AudioSessions.cs`; a broken manual anchor that kept F1's manual out of the build; a backspace character in `windows/README.md`.

- **2026-10-11 (docs):** `research/raycast-manual-gap.md` rechecked against the code at `1e64ff2`, after the Mac's Phase 5 port and Windows' Phase 6 tracks (Mac ✅ 227 · 🟡 103 · ❌ 99 · ⛔ 41; Windows ✅ 249 · 🟡 102 · ❌ 63 · ⛔ 56). 6.11 and 6.12 are 🟡 on the Mac. Docs drift fixed in `windows/README.md`, `windows/PARITY.md`, the manual and 5.1 / 5.7; SCOPE §5's store wording is left for the user.

- **2026-10-07 (Phase 6):** `research/raycast-manual-gap.md` refreshed against the code of both shells, with a Mac and a Windows column (Mac ✅ 176 · 🟡 107 · ❌ 147 · ⛔ 40; Windows ✅ 219 · 🟡 99 · ❌ 96 · ⛔ 56), its docs drift listed; Phase 6 written from what's left. Windows work started in three tracks (A: Run command and root search; B: AI chat depth, context and MCP extras; C: CLI provider, placeholders, snippets and small extras). 5.13, 5.21 and Phase 3 corrected.

- **2026-10-07 (the Mac catches up with Windows, plus 5.11):** five branches, merged and tested together.
  - **AI (5.3, 5.6, 5.7, 5.12, 5.18):** saved chats in owner-only `ai-chats/` in Windows' JSON shapes (a chat folder opens on either OS), AI Chats on ⌘H with search, pin, rename, delete (to the Trash) and a preview; ⌘R regenerates, numbered code blocks with ⌘⇧C. `aiModels`/`aiProviders` with keys `ai-api-key-<ID>`, `model@Name`, ⌘M picker with Apple Intelligence as `apple`, Settings → AI → Check. AI commands get a model each, `{argument}`s asked first, `{clipboard}`-only prompts, Create AI Command. Translator view (on-device Translation first). Remote MCP over streamable HTTP with the SSE fallback and OAuth (RFC 9728/8414/7591, PKCE S256 with `resource`), checked against the 127.0.0.1 mocks (`--ai-test`).
  - **Clipboard, quicklinks, export (5.8, 5.9, 5.15):** HTML/RTF sealed per item, Paste as Plain/Rich Text, `clipboardPrimaryAction`, an Email filter, `clipboardKeepForever` under the managed cap, `clipboardOcr`. Quicklinks with several arguments, an emoji or image `icon`, Create Quicklink from Browser Tab, Save as Quicklink. `Exchange.swift` exports and imports in Windows' format, Raycast aliases and hotkeys included.
  - **Root search (5.5, 5.17, 5.22, 5.25):** up to five Spotlight files under Files (150 ms debounce, own queue, narrowed as you type), Recent Files, folders and hidden files; `fallbackCommands`; ⇧⌘D Disable Command with a Disabled Commands list, Copy Deeplink, ⌥⌘↑/↓ favourites order, ⌘Esc, Reset Search History, ⌃J/⌃K, the real Quick Look on ⌘Y; workdays and ⇧⌘C Copy Question and Answer.
  - **Grids and emoji (5.19, 5.24):** skin tones (default and per emoji), pins, own keywords, Paste and Keep Open, Copy Code Point; screenshots' `name:` `text:` `date:` filters, extra folders, Paste Latest Screenshot, and a thumbnail grid; Brand Icons as a grid. The extension grid became the shared `TileGridView`; the logo cache is capped at 24 MB.
  - **Hotkeys, scripts, calendar (5.10, 5.21, 5.11):** double-taps, lone right-hand taps and left/right chords in every hotkey box through one CGEventTap (only while one is set; never prompts), clashes listed in Settings → General; `modifierHotkeys` in Windows' grammar with Mac names. Several script folders with FSEvents live reload. Calendar: Create Event in plain words with a pick-the-calendar step (write access asked only then), Copy Availability, Settings → Calendar (which calendars, working day), Join for 23 meeting providers. Accepting or declining invitations isn't possible (EventKit's participant status is read-only, Calendar has no AppleScript reply): invitations are badged and ⌘R opens them in Calendar.
  - **Footer hints are buttons** in every mode (a click presses the hint's keys); on clipboard images, Copy OCR Text with the text as a hover preview and a Text (OCR) row in Information.

- **2026-10-07 (settings shared with Windows):** a Mac save dropped 26 of the 77 keys a Windows build writes (every `windows…` key, so the Windows hotkey too, plus AI models and providers, translator languages, clipboard options, script folders) and fields inside items (quicklink icons, AI commands' models, remote MCP URLs), found by compiling Windows' `Settings*.cs` on the Mac, writing a used file and loading it into the Mac app. Now settings.json and snippets.json saves re-read the file and keep what this build doesn't know (`SettingsPassthrough.swift`); a file that doesn't decode is kept beside it instead of being overwritten by defaults. `test.sh`: "a Mac save keeps the Windows build's keys and fields".

- **2026-10-06 (Windows, the last Phase 5 gaps):**
  - Remote MCP OAuth (5.7): discovery (RFC 9728, RFC 8414), dynamic registration, PKCE S256 with `resource`, `betterpalette://oauth/mcp` or a loopback redirect, tokens only in the secret store, refresh, sign-out with revocation; servers that don't list S256 are refused (2025-11-25 spec).
  - Extensions: BrowserExtension through UI Automation (read-only; background tabs have no URL; private windows never read), so every Raycast API the Mac answers now has a Windows answer except native `swift:`/`rust:` modules.
  - Hotkeys (5.10): double-tap, lone taps and left/right-specific modifiers for any command, one low-level hook only while one is set, clash detection across the forms. Root (5.22): Ctrl+Y preview for files and clipboard items. Core: emoji ranked by name, so `heart` finds ❤️ first (both shells).
  - `windows/test.ps1` with perf: keystroke p95 7.2 ms, hidden 43 MB at start, 49 MB after every mode.

- **2026-10-05 (Windows, Phase 5 first):**
  - Five parallel worktrees merged: files in root search, fallback commands, hotkey clashes, root ergonomics, emoji extras, screenshot filters (5.5, 5.10, 5.17, 5.19, 5.22, 5.24); rich clipboard, quicklinks 2.0, export/import, script folders with live reload (5.8, 5.9, 5.15, 5.21); saved AI chats, models and providers, AI command arguments, remote MCP, the translator view (5.3, 5.6, 5.7, 5.12, 5.18); extensions second milestone; `--verify-live`, which ran real checks on the PC and found eight bugs (menus, scripts, the OCR thread, uninstall matching, app dedupe, emoji, settings), all fixed.
  - Core: per-query work moved out of the ranking loop; `!` alone lists the popular bangs instead of spending 18 ms scoring all 13,000.
  - `windows/test.ps1` green after every merge: keystroke work p95 7.5–10.7 ms, hidden 50–56 MB (gate 60). Each checkout writes its own test reports.
  - Everything listed under "the Mac to port" in `windows/PARITY.md` uses the Mac's keys and JSON shapes, so the Mac can adopt it without migrations.
  - Later the same day: Brand Icons and Screenshots as tile grids (the extension tile drawing, caches emptied on hide); extensions third milestone (WindowManagement, `runInTerminal` asked first and run outside the sandbox, the Extension Store in the palette and a Store window with hash-checked downloads and update checks, Form.FilePicker; BrowserExtension still missing).
  - Windows memory: tiered PGO off, a trim after startup, ADO objects released after each file query, no `dynamic` in file search, the segment heap. Hidden at start 42.5 MB, after every mode 59.9 → 48.6 MB; keystroke p95 9.7 → 7.6 ms; Recent Files re-read on hide instead of during the first keystrokes. New gates: ≤ 48 MB at start, ≤ 50 after searching, ≤ 55 after every mode.

- **2026-10-03 (Windows, the shell runs; calculator extras in the core):**
  - The WPF shell runs on .NET 10 with a PowerToys-style Settings window (Fluent theme, Mica, its own title bar) that leaves the Mac's look alone. Settings.json is shared with the Mac (Windows-only keys start with `windows`).
  - Ported in parallel worktrees and merged: AI beyond the chat (selection, AI commands, agents, screenshots, translation, MCP, skills, memory), script commands, managed settings (ADMX template), the welcome tour, import, favicons, menu items, screenshots, uninstall, display modes, CPU/memory pills, drag and drop, Ctrl+M, and the Raycast extension host (AppContainer + Job object). Ask AI for emoji, workdays and Copy Question and Answer on top.
  - Core (both shells): `0xff`, `0b1010`, `0o17` in sums and `255 in hex/binary/octal/decimal` (`radix.rs`), Unix timestamps both ways in UTC (`timestamp.rs`), sinh…atanh, px/points/picas/rem at CSS's 96 dpi. Units now look up targets within the source's dimension, so `pt` stays the pint while `points` is typographic.
  - Memory: two seconds after the palette hides, one aggressive GC hands the session's garbage back to Windows (hidden 80 → 50 MB; the gate in `test.ps1` is now 60). CPU/memory pills sample only while app rows are on screen (the emoji grid's first open had gone 13 → 124 ms). Screenshot OCR uses one worker thread and one engine per batch instead of one each per picture.
  - Perf report: the slowest keystroke's phases (the first letter after opening is ~40 ms, mostly the first render of a full list: next to look at).

- **2026-10-03 (2d.11, extensions settings rethought):**
  - Raycast v2 doesn't use a list with a side pane: each extension is its own sidebar entry and page (frames from the "Settings in Raycast" video, and manual.raycast.com/settings → Extensions). Built that way.
  - Speed, from `--perf-settings` (median/worst ms): opening an extension's page 34/63, going back and forward to the biggest page (27 commands) 41/75, an alias 23/36, a hotkey 19/32, a command off and on 18/23, a search keystroke on the overview 37/45, scrolling 8/55. What it took: rows draw their controls (alias and hotkey are small AppKit views, switches and checkboxes are drawn shapes, a text field exists only while you type); each command and preference row is its own lazy child drawing its slice of the card, so only rows on screen are made; rows are `Equatable`, so a toggle or a navigation redraws only the rows that changed; icons publish from their own store, batched, so a landing icon redraws icons, not pages.
  - Every Settings page got 2-5× faster to draw (General 259 → 75 ms, Commands 274 → 92): the sidebar icon tiles' and switch knobs' blurred drop shadows were most of the drawing time. They're flat now (the tiles keep their hairline border).
  - The perf harness's Extensions interactions changed with the page: opening pages, back/forward, scrolling, toggle, alias, hotkey, search (`back_and_forward` replaces the outline's arrow-key and expand checks).

- **2026-10-02 (2d.9, 5.13, extensions settings and store):**
  - Why the Extensions page was slow in real use, measured with the extended `--perf-settings` (which now runs from a run-loop timer: from inside a GCD main-queue block the page's own main-queue work never ran, so the old harness couldn't see it): the SwiftUI Table re-diffed every row on each selection, arrow key and expand (100-360 ms); every settings change re-rendered the whole window (`SettingsView` observed Settings without using it) and an Enabled click rebuilt the whole search index on the main thread (~100 ms); creating an NSButton checkbox, NSTextField and NSButton per row made expanding and scrolling cost 50-130 ms; the preference controls (AppKit text fields and pop-ups) were all rebuilt on each selection.
  - Now: an NSOutlineView with self-drawn cells (name and icon, type, alias with a text field only while editing, hotkey recorder, a checkbox from a cached bitmap), the row tree built once, the AppKit search field filtering without SwiftUI, alias/hotkey/Enabled changes redrawing only the visible cells; the detail pane and toolbar in their own `NSHostingView`, the detail's buttons, menus and preference fields drawn by SwiftUI (a real field only while you edit it); icons decoded off the main thread, extension icons prewarmed. Switched-off commands stay in the index but hidden (`lc_set_hidden` in the core), so Enabled no longer rebuilds it.
  - Medians before → after (worst in brackets): next row with ↓ 103 → 27 ms (286 → 37), click a row 77 → 26 (157 → 47), expand/collapse 319 → 19 (363 → 21), scroll a page 64 → 17, Enabled 132 → 6, alias 43 → 15, hotkey 48 → 8, a search keystroke 73 → 33 (193 → 36); first open 260 → 70-100 ms. `test.sh` fails a median over 50 ms or any repetition over 100 ms; `BP_PERF_EACH=1` lists the cost of selecting each extension.
  - Raycast-style layout: search field and Browse Store on top, the outline with extension icons, and a detail pane with the icon, author, description, commands, preferences, capabilities, source commit, Check for Updates and a ⋯ menu (Show in Finder, View Source, Open in Store, Uninstall).
  - Store (Browse Store, or `betterpalette://store?q=`): Raycast's public listing (`backend.raycast.com/api/v1/store_listings`, `/store_listings/search?q=`, `/extensions/<author>/<name>`, as Vicinae uses them) for search, icons, authors, install counts and commands. Code never comes from Raycast: the extension's folder is read from GitHub at the commit the listing names (one tree call, then raw files, each checked against its git blob hash; no symlinks, no screenshots, size limits), then `extension-scan.py` (now shared with `install-extension.sh`) shows what it can do (new capabilities marked on updates) and you confirm. The bundled `install-extension.sh` builds it as before (pinned Node and esbuild, `npm ci --ignore-scripts`, swift: import rewrite, lock file with the commit, git tree id and store URL). Off the main thread with a status line; errors show the installer's last lines. A managed allow-list refuses before anything is downloaded. Update check: same commit or same source tree means up to date. Uninstall moves the folder to the Trash and drops its lock entry, aliases and hotkeys. Network only when the Store is used; none in test runs except a loopback mock.
  - `test.sh`: `scripts/fixtures/store_mock.py` serves the listing, tree and raw files for a fixture extension plus a tampered one; `--store-test` checks listing and search, the hash refusal, download and scan, install through the real script into a throwaway `BP_HOME`, the lock entry, up to date then an update, uninstall to a test Trash, and a managed allow-list block.
  - Not done: a palette **Store** command (Palette.swift is someone else's; `betterpalette://store` is ready for it), screenshots and README in the Store detail, per-command update notes.
- **2026-10-02 (5.1, 5.14, snippets):** placeholders now follow Raycast's syntax, in one pure engine (`Placeholders.swift`) shared by snippets, quicklink links and AI command prompts. `{cursor}` (caret moved back with ← after the paste), `{clipboard}` and `{clipboard offset=N}` (Clipboard History), `{selection}`, `{date}` `{time}` `{datetime}` `{day}` with `format=`, `locale=` and `offset="+3d -2w +1M +2h -30m"`, `{uuid}`, `{argument name= default= options=}` (asked one at a time in the palette's inline prompt; options are rows, defaults are prefilled; one name = one answer), nested `{snippet name=}` with a loop guard (by name, 8 levels), and pipe modifiers `uppercase`, `lowercase`, `trim`, `percent-encode`, `json-stringify`, `raw`. Unknown `{…}` stay as typed. Curly quotes from TextEditor are accepted. Previews read nothing (‹clipboard›). Quicklinks URL-encode each value unless `raw`; `{selection}` in an AI command prompt puts the text there instead of after it. Expansion options (Settings → Snippets → Expansion Options…): immediately or after a space/punctuation (kept or removed), inside words or not, a delay before pasting, and a per-app "don't expand in" list (password managers by default). A typed keyword whose snippet has arguments opens the palette to ask, then pastes and restores the clipboard; {clipboard} in typed expansions now reads the clipboard before it's replaced (it came out empty before). Clicks reset the keyword buffer; keywords are matched from a precomputed table with a last-character set, so a keystroke costs one set lookup. Search Snippets: Pin (⌘P, a Pinned section), Edit (⌘E opens Settings on that snippet), Duplicate (⌘D), Create (⌘N or ↵ on "Create Snippet “…”", from the query or the clipboard, then name and keyword), Delete (⌃X, confirmed); a root **Create Snippet** command. Self-test covers every placeholder, offsets, modifiers, nesting and recursion, keyword matching in each mode, and the argument prompt, on a fixed clock and a fake clipboard. Not done: `{calculator}`, `{browser-tab}`, several separately asked arguments in quicklinks (5.9) and asked arguments in AI commands (5.12).
- **2026-10-02 (5.4, 5.23, company rollout):**
  - Managed settings: a configuration profile for `dev.kobetools.betterpalette` sets `AIEnabled`, `AIAllowedProviders`, `AIProvider`, `AIBaseURL`, `AIModel`, `ClipboardHistoryEnabled`, `ClipboardMaxDays`, `ClipboardIgnoredApps`, `ExtensionsEnabled`, `ExtensionAllowList`, `ExtensionSandboxRequired`, `MCPEnabled` and `AllowedMCPServers`. Only keys macOS reports as forced count.
  - The values are laid over the user's settings in memory: settings.json keeps the user's own, and a locked value set from code snaps back.
  - They're enforced where things run: AI requests (chat, quick, extensions' `AI.ask`), clipboard capture and an hourly cleanup, `ExtensionHost.start` (every launch path), search and menu-bar sync, `install-extension.sh` (exit 3), and MCP start.
  - Settings greys out locked controls with a note, and About lists the policy.
  - Corporate network: extensions' Node gets the system proxy (static or PAC), `NODE_USE_ENV_PROXY=1` and the admin/user trusted roots as a PEM. The roots are collected off the main thread, cached for five minutes, and the PEM is only rewritten when it changes. Verified against the pinned Node: `fetch` and `https` go through the proxy, and the warning is silenced.
  - Tests: `--managed-test` with `BP_MANAGED_JSON` (honoured only in test runs or with BP_HOME), a fake system proxy and a throwaway root CA. 24 checks in `test.sh`, including a sandboxed node fetch that must CONNECT through the fake proxy. Plain test runs ignore any real profile.
- **2026-10-02 (5.2, 5.16, 5.20: windows and system commands):**
  - Switch Windows (`win`, `SwitchWindows.swift`): every AX window of every regular app, with app icons, grouped current Space → minimised and hidden → other Spaces, searched by title and app name. ↵ unminimises, unhides, raises and activates (AX frontmost, then `activate()`); ⌘↵ minimise, ⇧↵ fullscreen, ⌘⇧W close, ⌘Q quit, ⌘H hide, ⌘⇧C copy title. Enumeration runs on a serial queue with one concurrent AX conversation per app (0.3 s timeout, one batched attribute read per window): ~100 ms cold, ~5 ms warm on 12 apps; the last list shows at once; apps that don't answer are named in the footer. A row in Settings → Commands and Keywords. Test runs use a 40-window `FakeWorld`; `--perf-live` gains `windows_open` and `windows` (worst 14 ms and 5 ms of main-thread work).
  - System commands: Play / Pause, Next and Previous Track (NX media keys; Accessibility), Volume Up/Down in sixteenths, Toggle Mute, Set Volume to 0–100% plus `volume 40` in root search, Toggle Microphone Mute (input mute, or input volume 0 and back), Show Desktop (Mission Control), Hide All Apps Except Frontmost, Unhide All Apps, Open Trash. Sound goes through Core Audio, so nothing prompts. Quit All and Quit All Except Frontmost skip a list of apps (Settings → General). Empty Trash is gone, and Do Not Disturb isn't there because macOS has no public way to toggle Focus.
  - Window commands: Restore (the frame before the first command), Toggle Fullscreen, Previous Display, halves cycle ½ → ⅓ → ⅔ on repeat, and a gap setting. The geometry is pure functions with self-test coverage.

- **2026-10-02 (4.1, manual redesign):** the manual now looks and moves like manual.raycast.com. Sidebar, a centred 760 px article and the "On this page" list sit together; light and dark follow the system, with a System / Light / Dark switch saved in localStorage and set before the first paint. A macOS / Windows switch at the bottom of the sidebar turns ⌘ ⌥ ⇧ ⌃ keycaps into Ctrl, Alt and Shift (`[[⌃⌥Space|Ctrl+Space]]` overrides) and shows `::: mac` / `::: windows` blocks. ⌘K (Ctrl+K, or /) opens a palette-style search over every page and section, with ↑ ↓ and ↵; the index is a script so it works from file://. The table of contents highlights the current section with a sliding bar (IntersectionObserver). Pages change with a cross-document view transition of the article only, a fade-in where that's unsupported, nothing with reduced motion. Previous / Next cards with arrows, framed screenshots on a muted two-hue "desktop" (CSS only), Raycast-style keycaps, callout icons, copy buttons, a mobile drawer. Sources are now one folder per section (`docs/manual/<section>/`), images one folder per page (`docs/manual/images/<page>/`), and the CSS and JS live in `docs/theme/`. Page URLs are unchanged.
- **2026-10-01 (round 4):**
  - Emoji ranking, the footer status pill, clipboard rename and paste stack, row menus, custom window layouts.
  - `inline` script commands show their output as the subtitle and honour `refreshTime`.
  - User manual (`docs/`, `scripts/build-docs.sh`).
  - Raycast API round 2:
    - WindowManagement and BrowserExtension;
    - `trash()` now moves files to the Trash (it was deleting them);
    - static `swift:` imports, `open(…, application)`, `runInTerminal`;
    - six native-module shims.
  - Snapshots for the manual no longer show personal folders.

- **2026-10-01 (extensions, compat round 2):**
  - WindowManagement through Accessibility: desktops per display, front-to-back windows, setWindowBounds with desktopId and fullscreen.
  - BrowserExtension through Apple Events: Safari, Chrome, Arc, Edge, Brave, Vivaldi; `getContent` as text, HTML or reader Markdown; an explained error when "Allow JavaScript from Apple Events" is off.
  - Native `swift:` modules: static imports no longer crash the command. Answered natively: SafariTabs, fullscreen, movecursor, Location, QuitAllButFocused, contacts (asks first).
  - `trash()` moves to the Trash instead of Vicinae's `rm -r`, and asks first outside the extension's own folders.
  - `open()` honours Raycast Application objects.
  - `runInTerminal` always shows the command and asks.
  - Installer: `browser`/`windows` capabilities, and the native functions per module. The new host APIs are gated on them.
  - `--ext-test @compat` added to `scripts/test.sh`.
  - Tested: window-layouts, create-link, reader-mode, fullscreentext, move-cursor-next-display, single-focus, safari, facetime, menubar-weather.

- **2026-10-01 (4.1, manual):** user manual in `docs/manual/*.md` (20 pages: basics, core and power features, settings, privacy, troubleshooting, Windows). `scripts/build-docs.sh` (python3 stdlib) renders `docs/site/`: one template, sidebar sections, title search in vanilla JS, graphite dark theme, keycaps, no external requests. The Keyboard Shortcuts table is read from `shortcutSheet` in `Palette.swift` at build time. The build fails on any broken internal link, anchor or image. Screenshots come from `--snapshot`, `--snapshot-settings` and `--snapshot-onboarding` (41 images, about 2.4 MB).
- **2026-10-01 (Windows, round 3):** the WPF shell gains Calculator History, query history, query pins, favourites, Reset Ranking, Search Fonts, Caffeinate (tray checkmark), Quit All / Except Frontmost, Auto Quit (keyed by exe path), image conversion, double-tap to open, OCR (Windows.Media.Ocr, via the `net8.0-windows10.0.19041.0` TFM) and Ask AI basics (Ollama, OpenAI-compatible, Anthropic; key under DPAPI). QR codes skipped (no in-box decoder). Compiled on the Mac only; see `windows/README.md` checklist items 31–40.
- **2026-10-01 (Windows):** the WPF shell brought up to the Mac's UX where it ports: the Phase 1 look (cards, pills, Ctrl+K), palette size, Esc and reopen behaviour, number hints, the clipboard filter bar and Information table, "Paste to <app>", and colour, time-zone, date and quicklink answers. Compiled on the Mac only; see `windows/README.md` checklist items 20–30.
- **2026-10-01 (Phase 3):**
  - Path browsing and content search.
  - Clipboard edit.
  - AI profile and memory.
  - Auto Quit.
  - Window layouts.
  - Contacts.
  - README rewritten for everything that shipped.
- **2026-10-01 (2.15, 2.19, 2.20, 2b.11):**
  - Screenshot search.
  - Display resolution.
  - Uninstall to Trash.
  - Stricter fuzzy matching ("saf" no longer matches "Ask AI About Front Window").
  - Windows parity round 2: Raycast 2 look, scaling, Esc and reopen, clipboard filter bar, answers in C#.
  - Sturdier perf test (best of two passes).
- **2026-10-01 (2.9, 2.18, 2.21–2.23):**
  - Menu-item pins per app.
  - Double-tap modifier to open.
  - Font search, with each family drawn in its own font and a style preview.
  - Image conversion.
  - Caffeinate, plus menu-bar quick access.
  - Decision: the hyper key stays in BetterModifiers.
- **2026-10-01 (2.13, 2.14, 2b):**
  - Screen awareness: screen area, front window or whole screen to AI, with image formats for Anthropic, OpenAI and Ollama.
  - Translation cards: on-device Translation on macOS 26, otherwise the AI provider; weak-linked so macOS 14 still runs.
  - Feedback round 2b: see the table above.
- **2026-10-01 (2.8, 2.11, 2.12):**
  - Date math and discount cards (`days until 25 dec`, `friday + 10 days`, `25% off 399`), using NSDataDetector.
  - Calculator History: answers you used, last 100.
  - AI skills: SKILL.md folders, a built-in `load_skill` tool, and a Raycast-style Skills settings section.
  - Custom AI agents: instructions, model, skills and MCP switches; each is a command with an alias or hotkey.
  - All of it tested end to end with the mock endpoint.
- **2026-10-01 (features 2.1–2.7):**
  - OCR and QR codes from a screen area, the clipboard or an image (one Vision pass).
  - Quicklinks to files, folders and deep links, with Open With and tags. Also fixed: picking an indexed quicklink did nothing.
  - Snippet tags with a ⇥ filter.
  - Colour formats and Pick Color.
  - Quit All Applications and Quit All Except Frontmost.
  - Time-zone conversion cards (`3pm paris in tokyo`, `paris vs tokyo`, `diff new york paris`).
- **2026-10-01 (UI pass, 1.3–1.11):**
  - 18 pt corners, an 86% tint, no divider under the search field.
  - An "Ask AI ⇥" hint; ⇥ now sends the query to AI.
  - "Results" and "Use “q” with…" sections; 38 pt rows with the subtitle at title size.
  - Calculator and conversion answer cards.
  - Floating footer pills.
  - ⌘K: the item title on top, per-key caps, "Search for actions…" at the bottom, and a 70 ms fade-in.
- **2026-10-01:**
  - Settings window redesigned. The sidebar had been rendering blank inside `NavigationSplitView`, so the window now uses a custom sidebar with search, icon tiles and page headers.
  - Commands is now a grouped outline table.
  - Video study written (`research/raycast2-video.md`), and this roadmap started.
- **2026-09-30 (late):**
  - MCP tools for Ask AI.
  - Hotkey inhibit list for VMs and remote desktops.
  - Wox parity pass:
    - ⌘ number hints, the ⌘M context menu, CPU and memory pills;
    - filterable ⌘K, query history, Quick Look preview;
    - query pins, aliases set from ⌘K, drag and drop, Search Selection, the shortcuts sheet.
  - Script commands.
  - Windows shell compiled.
