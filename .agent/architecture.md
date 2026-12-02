# Architecture

How the code is laid out and how a keystroke becomes a result. Plain facts; the reasons behind them are in [SCOPE.md](../SCOPE.md) and `research/`.

BetterPalette is a keyboard launcher. A Rust core does the shareable work: ranking, indexes, the calculator, unit and currency conversion, URL detection, bangs. A thin native shell per OS draws the window, owns the hotkeys and feeds the core its data. There are no third-party Rust crates (see [conventions](conventions.md)).

## Folder layout

| Folder | What is in it | Readme |
|---|---|---|
| `core/` | Rust static library `bp_core` (`staticlib` + `rlib`), with a C ABI in `core/include/bp_core.h`. Sources: `src/lib.rs` (index, ranking, bangs, queries, the C ABI), `calc.rs`, `convert/` (units, currency), `matcher.rs` (fuzzy scorer), `radix.rs`, `timestamp.rs`. `examples/stress.rs` is a load test. | [core/README.md](../core/README.md) |
| `macos/` | Swift/AppKit shell, one flat folder of files in `macos/Sources/` plus `Extensions/` for the Raycast runtime host. Built by `scripts/build-macos.sh` with `swiftc` (no Xcode project, no Swift packages). | [macos/README.md](../macos/README.md) |
| `windows/` | C#/WPF shell on .NET 10, in `windows/BetterPalette.Windows/`. `build.ps1`, `test.ps1`, `release.ps1`, `install-extension.ps1`, `PARITY.md`, `data/` (Windows Settings list, emoji, MCP catalog), `fixtures/`, `scripts/` (data generators). `bp_core.dll` is built from `core/`. | [windows/README.md](../windows/README.md) |
| `shared/` | `settings-pages.json`: the Settings sidebar (pages, titles, subtitles, tiles, order) shared by both shells. | [shared/README.md](../shared/README.md) |
| `site/` | The public website: `landing/` (static page, install scripts), `src/index.js` (a Cloudflare Worker that streams builds from R2), `wrangler.jsonc`. | [site/README.md](../site/README.md) |
| `docs/` | `manual/` (Markdown source of the user manual, with `images/`), `theme/` (CSS and JS), `managed/` (ADMX/ADML and the macOS configuration profile for managed settings), `site/` (built output, gitignored). | [docs/README.md](../docs/README.md) |
| `scripts/` | Build, test, release, site and install scripts. `fixtures/` holds mock servers and a settings file for the tests. | [scripts/README.md](../scripts/README.md) |
| `vendor/vicinae-runtime/` | The Vicinae extension runtime (`extension-manager.js`), vendored unmodified. GPL-3.0. | its own README |
| `spike/` | The measured M0 prototype (Rust core + one-file AppKit shell + benchmarks). History; not part of the app. | `spike/README.md` |
| `research/` | Studies behind the decisions. Background only. | |
| `SCOPE.md`, `ROADMAP.md` | The plan, the decisions and the dated log. Background. | |
| `.examples/`, `.local/` | Local only, gitignored. See [conventions](conventions.md#local-only-folders). | |

## Platform parity

The Mac app is the reference. The Windows shell is a port: same core, same settings file, same keys with Ctrl for the Mac's command key, and Windows files named after their Mac twins (`Providers.swift` / `Providers.cs`). [`windows/PARITY.md`](../windows/PARITY.md) is the list of what is ported. Rules are in [conventions](conventions.md#platform-parity).

## From keystroke to results

1. **Hotkey.** The palette window is created at launch and kept hidden. On the Mac, Carbon `RegisterEventHotKey` (no permission needed) or, for chords Carbon cannot express, an event monitor (`ModifierHotkeys.swift`, `DoubleTap.swift`). On Windows, `RegisterHotKey` on a message window (`Native/`), and a low-level keyboard hook for double-tap. The window is shown without activating the app: on the Mac a non-activating `NSPanel`, on Windows a pre-created window that is cloaked and uncloaked.
2. **Typing.** The search field feeds `Palette.swift` (Mac) or `PaletteWindow*.cs` (Windows). The shell decides the mode (root search, clipboard, emoji, files, an extension, ...). In a mode, the shell filters its own list. In root search it asks the core.
3. **The core query.** `lc_query(core, text, limit)` returns the top hits as text rows: an item kind, title, subtitle and an `action` string that the shell later understands (`cmd:settings`, a path, a URL). Inside the core a query goes through, in order: calculator and conversion cards (`calc.rs`, `convert/`), bang triggers on either side of the text (`!yt lofi`, `lofi yt!`), direct URL detection, then ranking of the indexed items by tier (exact, prefix, initials, word start, fuzzy; `matcher.rs`), with frecency, aliases, pins and hidden items applied. A web-search fallback is last.
4. **Shell-side answers.** Cards that need locale, clock or system data are computed in the shell and merged before the core's hits: colour formats, time zones, date maths and discounts (`ColorFormats`, `WorldClock`, `DateMath`, `Translator`; on Windows the same names under `Answers/`). Files from Spotlight (Mac) or Windows Search (Windows) arrive a moment later, so typing never waits for them.
5. **Drawing.** The results list is custom-drawn in one pass (`Views.swift`, `TileGrid.swift`; `ResultsList` on Windows): no view per row. This is a performance rule, not a style choice.
6. **Running a result.** The shell reads the `action` string and acts: launch an app, open a pane, copy an answer, paste into the previous app, enter a mode. The choice is recorded with `lc_record_launch` / `lc_record_choice` so frecency learns it.

### Indexes and providers

The core holds items; it never reads the disk. **Providers** in the shell read the system and push items in with `lc_add_item` (kind, title, subtitle, action, keywords) and `lc_add_bang`, then call `lc_finish_loading`. Item kinds are in `core/src/lib.rs` (`KIND_APP`, `KIND_SETTING`, `KIND_BANG`, `KIND_URL`, `KIND_CALC`, `KIND_WEB`, `KIND_CONVERT`, `KIND_SETTING_OPTION`; commands, quicklinks and emoji are items with their own action prefixes).

| Provider | Mac (`Providers.swift` and friends) | Windows (`Providers.cs` and friends) |
|---|---|---|
| Apps | `.app` bundles in `/Applications`, `/System/Applications`, `~/Applications` and the system cryptex folders, deduplicated by bundle id | Start Menu `.lnk`/`.url`/`.appref-ms`, registry App Paths, Store apps from `shell:AppsFolder` |
| Settings | System Settings panes found by scanning ExtensionKit `.appex` bundles, plus options inside them | `WindowsSettings.json` from PowerToys, filtered by OS build |
| Bangs | `shared/bangs.json` (Kagi's bangs, MIT; `scripts/update-bangs.sh`) bundled at build time; `BANGS_JSON` picks another file | the same file, copied by `build.ps1` (`-Bangs` picks another) |
| Commands | system commands, modes, extension commands, script commands, quicklinks, snippets | the same, with the Mac's `sys:` ids |
| Brand icons | simple-icons SVGs packed into one mapped file at build time | the same logo pack |
| Emoji | read from `CoreEmoji.framework` at runtime | `windows/data/emoji.tsv` |

`reloadIndexes()` (Mac) builds a fresh `CoreIndex` from the providers and swaps it in. It runs at launch, on the Reload command and on some settings changes. The core has no `lc_free` for a replaced index, so old indexes are leaked on reload (reloads are rare). What does and does not trigger a reload is the source of several entries in [known-issues](known-issues.md).

Frecency (`frecency.tsv`) and aliases survive launches. Rates for the currency answers are pushed in with `lc_set_rates` by `Currency.swift` / `Currency.cs` (ECB reference rates, cached on disk).

## Modes and data

Clipboard history is a pasteboard monitor plus an encrypted store (Mac: SQLite through the system `libsqlite3`; Windows: an encrypted append-only log, no SQLite). Text and images are AES-GCM encrypted; the key lives in `secrets.json`, not the Keychain (a self-signed build would be asked again after every rebuild). Concealed or password-manager copies are never recorded.

AI is a set of providers (Apple Intelligence on the Mac, Ollama, OpenAI-compatible, Anthropic) behind one chat layer (`AI.swift`, `AI+Models.swift`, `ChatStore.swift`; `AI.cs` and friends on Windows), plus MCP servers (`MCP*.swift`), skills (`Skills.swift`), memory, and scheduled prompts on Windows. Saved chats are owner-only files in `ai-chats/`, shared with Windows and never in settings backups.

## Extensions runtime

Raycast extensions are **built from source** at a pinned commit by `scripts/install-extension.sh` (Mac) or `windows/install-extension.ps1` (Windows): a pinned Node and a pinned esbuild are downloaded and checksum-verified, `npm ci --ignore-scripts` runs, esbuild bundles each command, and the result lands in the data folder under `extensions/<name>/`, with the source commit and bundle hashes in `extensions.lock.json`. Raycast's prebuilt bundles are never used. A static scan (`scripts/extension-scan.py` on the Mac) produces a capability summary.

At run time one command is one Node process. Node runs Vicinae's unmodified extension runtime (`vendor/vicinae-runtime/extension-manager.js`), with BetterPalette's own additions preloaded (`macos/Sources/Extensions/bp-overlay.js`, and `bp-overlay-win.js` on Windows): AI, menu-bar commands, toast actions, Finder/Explorer selection, native-module stubs and the OAuth redirect `betterpalette://oauth`. The host talks to the process over the runtime's protocol and turns its render tree into palette rows, tiles, details and forms (`ExtensionView.swift`, `ExtensionGrid.swift`, `ExtensionForms.swift`, `ExtensionMarkdown.swift`).

- **Sandbox.** Mac: `sandbox-exec` with a profile built from the capability scan (`ExtensionSandbox.swift`). It restricts files and the home folder; it does not restrict the network (`(allow network-outbound)`), so the "network" capability is a label. Windows: an AppContainer. Neither can read BetterPalette's secrets, the clipboard store, or another extension's data.
- **Preferences, storage, tokens.** `extensions/<name>/preferences.json`, `storage.json`, `oauth.json`, `state.json`, owner-only, never in the Keychain, never in settings backups.
- **Native modules.** Raycast's `swift:` and `rust:` modules are not built; the installer leaves them external and the overlay turns each into a stub. A handful are answered natively by the host (`ExtensionNative.swift`). Sign-in through Raycast's own OAuth proxy is refused (give the extension a personal access token).
- **Store.** `ExtensionStore.swift` / `StoreWindow.cs` read Raycast's public listing, show what an extension can do, then install from its source at the listed commit with hashes checked.
- **Corporate networks.** Node ignores the OS proxy and certificate store, so `CorporateNetwork.swift` (and its Windows twin) pass them in as `HTTPS_PROXY`/`HTTP_PROXY` and extra CA certificates.
- User-facing description: [macos/EXTENSIONS.md](../macos/EXTENSIONS.md), [windows/FEATURES.md](../windows/FEATURES.md#raycast-extensions), and the manual's Extensions page. Compatibility table: SCOPE.md "M3b".

## Settings and sharing between platforms

Settings are one JSON file, `settings.json`, in `~/Library/Application Support/BetterPalette/` (Mac) or `%APPDATA%\BetterPalette\` (Windows), with `snippets.json` beside it. The same file shape is read on both OSes, and exports and imports move between them without duplicates. The rules that keep it safe:

- Hotkeys are Carbon `{keyCode, modifiers}` objects on the Mac and strings on Windows, so Windows keeps its own in `windowsHotkey` and `windowsClipboardHotkey` and leaves `hotkey` and `clipboardHotkey` alone. Every Windows-only key starts with `windows`.
- Quicklink ids are upper-case UUIDs as Swift writes them. System command ids are the Mac's (`sys:logout`).
- Both builds keep keys they do not know. Windows uses `[JsonExtensionData]`; the Mac re-reads the file on every save and keeps every unknown key (`SettingsPassthrough.swift`). `scripts/test.sh` pushes a file written by the Windows `SettingsData` (`scripts/fixtures/settings-windows.json`) through a Mac save and fails if anything is lost.
- If the Mac cannot decode the file it starts from defaults and keeps the old file beside it as `settings.unreadable-<date>.json`.
- Secrets (`secrets.json`), the clipboard store, `ai-chats/` and extension preferences are never exported or backed up.
- The Settings window's pages come from `shared/settings-pages.json` on both OSes.
- Managed settings: 13 keys, forced or locked by a macOS configuration profile (`dev.kobetools.betterpalette`, `Managed.swift`) or Windows policy registry keys (`HKLM\SOFTWARE\Policies\KobeTools\BetterPalette`, `Managed.cs`). Templates are in `docs/managed/`. The user's own `settings.json` is never rewritten by the policy; it is an overlay.

More detail on the Windows side: [windows/README.md](../windows/README.md).

## Self-test system

Both apps can test themselves headless. `BetterPalette --selftest out.json` builds every index in an isolated temp data folder, runs real queries and writes the top hits, counts and named `checks`; nothing is shown, no real settings, clipboard or network are touched. The test scripts then assert on that JSON. The same binary has `--snapshot <dir>` (render palette states to PNG offscreen), `--snapshot-settings <dir>`, `--perf-live`, `--ext-test`, `--ai-test` (Mac) and `--perf`, `--verify-live` (Windows). Full list and how to use them: [testing.md](testing.md).

New features add a named check to `SelfTest*.swift` (Mac) or `SelfTestChecks*.cs` (Windows). Environment stubs keep tests off the real world: `BP_MANAGED_JSON`, `BP_TEST_SELECTION`, `BP_TEST_FINDER_SELECTION`, `BP_AI_MOCK`, `BP_AI_PROVIDER`, `BP_PERF_*`.

## Per-file maps

### macOS: `macos/Sources/`

The first comment line of each file, generated from the sources. Files named `SelfTest*` are test code.

| File | What it is |
|---|---|
| `AI+Models.swift` | Ask AI beyond one provider and one answer (ROADMAP 5.3, 5.6; ported from the Windows build's AI.Models.cs): |
| `AI.swift` | Ask AI: bring your own provider. Off until configured in Settings → AI. |
| `AppStats.swift` | CPU and memory of running apps, shown as pills on app rows (like Wox's tails). Only sampled while the |
| `AutoQuit.swift` | Auto Quit: apps you pick quit by themselves after N minutes of not being used (not in front). |
| `BrowserTab.swift` | The front tab of the browser in front, for "Create Quicklink from Browser Tab" (ROADMAP 5.9; Windows: |
| `CalendarActions.swift` | Calendar actions (ROADMAP 5.11), the parts that don't touch the Calendar store, so the self-test can feed them |
| `CalendarAgenda.swift` | My Schedule: today's and tomorrow's events from the Calendar app's accounts (EventKit), with one-key Join for |
| `Celebration.swift` | Confetti: a click-through, full-screen overlay with a CAEmitterLayer burst (end of onboarding, |
| `ChatStore.swift` | Saved Ask AI conversations (ROADMAP 5.3; ported from the Windows build's ChatStore.cs): ai-chats/ in the data |
| `ClipboardHistory.swift` | Clipboard history: a pasteboard monitor plus a small SQLite store (the system libsqlite3). |
| `ColorFormats.swift` | Colours typed into the search ("#ff8800", "#f80", "rgb(255 136 0)", "hsl(32, 100%, 50%)") show a |
| `ContactsSearch.swift` | Contacts: search people by name, company, email or phone; copy, email, call or FaceTime them. |
| `Core.swift` | Swift side of the Rust core's C ABI (core/include/bp_core.h). |
| `Currency.swift` | Daily ECB reference rates (base EUR), cached on disk so conversions work offline. |
| `DateMath.swift` | Date maths and discounts in the search, shown as answer cards: |
| `DeepLinks.swift` | betterpalette:// deep links, so scripts, Shortcuts, AutoHotkey/BetterModifiers and browsers can |
| `DoubleTap.swift` | Double-tap a modifier (⌘⌘, ⌥⌥, ⇧⇧, ⌃⌃) to open the palette, like Raycast's double-tap hotkeys: the |
| `EditMenu.swift` | The app has no menu bar (it's an accessory app), so ⌘X ⌘C ⌘V ⌘A ⌘Z had nothing to go through in |
| `EmojiExtras.swift` | Emoji extras (ROADMAP 5.19), the pure part: skin tones, code points and your own keywords. The |
| `Ergonomics.swift` | Root-search ergonomics (ROADMAP 5.22; Windows' PaletteWindow.Ergonomics.cs): |
| `Exchange.swift` | Export and import (ROADMAP 5.15), in Windows' format (windows/BetterPalette.Windows/Exchange.cs): a file |
| `Extensions/CorporateNetwork.swift` | Corporate network for extensions: Node has its own CA store and ignores macOS's proxy settings, so |
| `Extensions/ExtensionAI.swift` | Raycast's AI.ask (and @raycast/utils' useAI, which calls it) for extensions, answered by |
| `Extensions/ExtensionBrowser.swift` | Raycast's BrowserExtension API (https://developers.raycast.com/api-reference/browser-extension), |
| `Extensions/ExtensionForms.swift` | Forms in the palette: an extension's Form view and our own preferences form share one model. |
| `Extensions/ExtensionGrid.swift` | Extension Grid views draw in the palette's TileGridView (TileGrid.swift): tiles with the item's |
| `Extensions/ExtensionHost.swift` | Runs one Raycast extension command: spawns the pinned Node with Vicinae's unmodified |
| `Extensions/ExtensionMarkdown.swift` | Detail content for extensions: Raycast's markdown (Detail, List.Item.Detail) and the metadata |
| `Extensions/ExtensionMenuBar.swift` | Menu-bar commands (Raycast's `mode: "menu-bar"`, MenuBarExtra) and background launches. |
| `Extensions/ExtensionNative.swift` | Raycast's native Swift modules (`import … from "swift:../swift/<Module>"`), which BetterPalette |
| `Extensions/ExtensionOAuth.swift` | OAuth for extensions (Raycast's OAuth.PKCEClient: authorize, getTokens, setTokens, removeTokens), |
| `Extensions/ExtensionRegistry.swift` | Installed Raycast extensions (built from source by scripts/install-extension.sh) and their commands. |
| `Extensions/ExtensionSandbox.swift` | OS sandbox for extension processes: each command's Node process runs under sandbox-exec with a |
| `Extensions/ExtensionStore.swift` | The extension Store (Settings → Extensions → Browse Store): Raycast's public store listing to find |
| `Extensions/ExtensionView.swift` | Turns a running extension's render tree into palette rows, grid tiles, detail text and actions. |
| `Extensions/ExtensionWindows.swift` | Raycast's WindowManagement API, answered by the host with the Accessibility API |
| `Extensions/NodeRuntime.swift` | The pinned Node runtime extensions run on. Downloaded lazily the first time an extension runs, |
| `Extensions/bp-overlay.js` | BetterPalette's additions to Vicinae's Raycast shim (vendor/vicinae-runtime, kept unmodified). |
| `ExtensionsSettings.swift` | Settings → Extensions, Raycast v2 style: every installed extension is a sidebar entry of its own |
| `Fallbacks.swift` | Configurable fallback commands (ROADMAP 5.17; Windows' PaletteWindow.Fallbacks.cs): the rows at the bottom |
| `Favicons.swift` | Site icons for URL, bang, quicklink and web-search rows. |
| `FileSearch.swift` | File search through Spotlight (NSMetadataQuery): name or content matches in the folders from |
| `GlyphGrid.swift` | The emoji grid, Raycast style: big tiles in rows of 8 with section headers, the selected tile |
| `HotkeyClashes.swift` | Hotkey clashes (ROADMAP 5.10; port of windows/BetterPalette.Windows/HotkeyClashes.cs): two of BetterPalette's |
| `Hotkeys.swift` | Global hotkeys through Carbon RegisterEventHotKey: no Accessibility or Input Monitoring needed. Hotkeys macOS |
| `Icons.swift` | Icons, cached at display size (app icons carry reps up to 1024 px). |
| `ImageConvert.swift` | Image conversion (⌘K on image files): PNG, JPEG, HEIC, TIFF, or half size, written next to the |
| `ImageText.swift` | Text and QR codes in images (Vision, on-device): a screen area you drag out, the image on the |
| `ImportSources.swift` | Import from whatever is installed: Raycast (export file), Wox (web searches), Alfred (custom |
| `Latency.swift` | Optional input-latency log: event timestamp → next display frame, per keypress and click. |
| `MCP.swift` | MCP client: tools from Model Context Protocol servers for Ask AI (Anthropic, OpenAI-compatible, Ollama). |
| `MCPHTTP.swift` | Remote MCP servers (ROADMAP 5.7; ported from the Windows build's McpHttp.cs): the transport under MCPClient |
| `MCPOAuth.swift` | OAuth sign-in for remote MCP servers (ROADMAP 5.7; ported from the Windows build's McpOAuth.cs), as the MCP |
| `Managed.swift` | Managed settings for a company rollout: IT installs a configuration profile (Jamf, Kandji, Intune…) |
| `Memory+AI.swift` | AI personalization: an "About you" profile and, if you turn it on, a memory the assistant can add to |
| `Memory.swift` | Hands freed-but-dirty malloc pages back to the OS. Startup parsing (the 1.2 MB bang database, |
| `MenuItems.swift` | Search Menu Items: every enabled menu command of the app you were in (the palette never activates, |
| `ModifierHotkeys.swift` | Hotkeys Carbon's RegisterEventHotKey can't express (ROADMAP 5.10), for any hotkey setting (the palette's, |
| `Onboarding.swift` | First-run welcome tour: hotkey, features, permissions, AI, Raycast import, cheat sheet. |
| `Palette.swift` | The palette window and its controller: modes, keys, actions. |
| `PaletteAI.swift` | Ask AI in the palette (ROADMAP 5.3, 5.6, 5.12, 5.18; ported from the Windows build's PaletteWindow.Chats.cs, |
| `PerfLive.swift` | `BetterPalette --perf-live out.json`: drives the real, on-screen palette the way a person does — |
| `Permissions.swift` | Permission helpers. macOS only lists an app under Input Monitoring / Accessibility after the app has |
| `Placeholders.swift` | Dynamic placeholders, in Raycast's syntax (manual.raycast.com/dynamic-placeholders): |
| `Providers.swift` | Platform-side data sources that feed the core's indexes. |
| `QuickLook.swift` | Quick Look on ⌘Y (ROADMAP 5.22, Raycast's ⌘Y; Windows draws its own in PaletteWindow.QuickLook.cs): the real |
| `RootFiles.swift` | Files in root search and recent files on the empty search (ROADMAP 5.5; Windows' PaletteWindow.RootFiles.cs). |
| `Screens.swift` | Two screen helpers: |
| `ScriptCommands.swift` | Script Commands in Raycast's format: any executable script in the scripts folder (default |
| `Selection.swift` | The text selected in the app you were in (the palette never activates, so that app is still frontmost). |
| `SelfTest.swift` | `BetterPalette --selftest`: runs real queries through every index and prints the top hits, |
| `SelfTestAI.swift` | `BetterPalette --ai-test <out.json>` (part of the self-test; scripts/test.sh runs it): the AI features ported from |
| `SelfTestGrids.swift` | Self-test checks for the emoji extras (5.19) and screenshots (5.24) ported from the Windows build: |
| `SelfTestPhase5.swift` | Self-test cases for ROADMAP 5.10 (modifier hotkeys, clashes), 5.21 (script folders, live reload) and 5.11 |
| `Settings.swift` | User settings: one JSON file in Application Support, loaded at launch and saved on change. |
| `SettingsPassthrough.swift` | settings.json and snippets.json are shared with the Windows build (and with newer or older Mac |
| `SettingsPerf.swift` | `--perf-settings <out.json>`: how long each Settings page takes to lay out and draw, and to redraw |
| `SettingsWindow.swift` | Settings window (SwiftUI): sidebar navigation, one page per area, list + editor pages for |
| `ShortcutRecorder.swift` | Click-to-record hotkey field for Settings. Every global hotkey (Carbon's and the monitor's) is suspended while |
| `Skills.swift` | AI skills: folders of SKILL.md files (the Claude / agents convention, also used by Raycast): |
| `Snippets.swift` | Snippets: named text with an optional trigger keyword (e.g. ";sig"), searchable in the palette, |
| `SnippetsSettings.swift` | Settings → Snippets, in the look of the extension pages: a searchable list of snippets on the left |
| `StoreView.swift` | The Store sheet (Settings → Extensions → Browse Store): search Raycast's store, read what an |
| `SwitchWindows.swift` | Switch Windows (ROADMAP 5.2): every window of every running app, through the Accessibility API. |
| `SystemCommands.swift` | System commands (Raycast's "System" set). Destructive ones go through loginwindow, which shows |
| `TileGrid.swift` | Tile grids, drawn in one pass like ResultsView (no view per tile): extension Grid views |
| `Translator.swift` | "hello in french", "translate merci to english", "tr bonjour": a translation card in the search. |
| `Uninstaller.swift` | Uninstall an app: the .app plus the files it left in ~/Library, found by bundle id and name. |
| `Views.swift` | Palette views. Hot surfaces (results, actions) are drawn in one pass: no per-row view |
| `WindowCommands.swift` | Optional window tiling (off by default; BetterModifiers + macOS App Shortcuts handle it today). |
| `WorldClock.swift` | "time in tokyo", "tokyo time", "time in pst": the current time in another zone. |
| `main.swift` | BetterPalette: menu-bar app entry point. Wires settings, hotkeys, providers and the palette. |

### Windows: per-file map

(From `windows/README.md`. The Mac's twin of each file is named in its row.)

| Path | What |
|---|---|
| `BetterPalette.Windows/App.xaml.cs` | Entry point: single instance, settings, hotkeys, tray, clipboard monitor, ECB rates, Start Menu watcher, `--selftest`. Mirrors `macos/Sources/main.swift`. |
| `PaletteWindow.xaml(.cs)` | The palette: the pre-created cloaked window, modes (root, clipboard, emoji), keyword jumps, glance, actions, keys. Mirrors `Palette.swift`. |
| `Extensions/`, `PaletteWindow.Extensions.cs`, `SettingsWindow.Extensions.cs`, `PaletteWindow.Store.cs`, `StoreWindow.cs`, `SettingsWindow.Store.cs`, `Native/FileOpenDialog.cs`, `install-extension.ps1` | Raycast extensions: the Node host and its AppContainer sandbox, the view model, icons and markdown, the palette's Extension mode, the Store (palette mode, window, update checks), Settings → Raycast Extensions, the file picker, and the installer. See [Raycast extensions](../windows/FEATURES.md#raycast-extensions). Mirrors `macos/Sources/Extensions/`. |
| `PaletteWindow.Modes.cs` | The same class: Calculator History, query history, pins, favourites, Reset Ranking, Search Fonts, the Ask AI chat, Auto Quit from Ctrl+K, image and OCR actions, clipboard Edit/Rename/paste stack/Copy Text, Pick Color, and their self-test hooks. |
| `History.cs` | `calc-history.json` (last 100) and `query-history.json` (last 50), written off the UI thread. |
| `FontCatalog.cs` | The installed families (scanned once, in the background) and their styles. |
| `AI.cs` | Providers, the DPAPI `SecretStore`, and the chat: the Mac's `request()`/`parse(line:)` (streamed with `HttpClient`), image parts (`ChatMessage.Wire`), and the non-streamed tool loop (`toolRequest()`/`parseToolTurn()`, approvals). |
| `Mcp.cs`, `Skills.cs`, `Settings.Ai.cs` | MCP over stdio (JSON-RPC, PATH/PATHEXT lookup, `.cmd` through `cmd.exe`, Claude Desktop import); SKILL.md folders and the `load_skill` tool; `ai-memory.json` and the `remember` tool; the AI settings (AI commands, agents, MCP servers…) in the Mac's shapes. |
| `Selection.cs`, `ScreenCapture.cs`, `Translator.cs` | The selection (UI Automation `TextPattern`, else a Ctrl+C round trip); window/screen capture for Ask AI (`PrintWindow`, `BitBlt`); the "… in french" card. |
| `PaletteWindow.Ai.cs`, `SettingsWindow.Ai.cs` | Search Selection, AI commands, agents, Ask AI About Window/Area/Screen, approvals in the chat; Settings → AI's AI Commands, Agents, Personalization, Skills and MCP sections. |
| `AppControl.cs` | Caffeinate (`SetThreadExecutionState`), Quit All (`EnumWindows` + `WM_CLOSE`, minus `quitExcludedApps`), Minimize Others / Restore, Auto Quit (a foreground WinEvent hook and a one-minute check). |
| `SwitchWindows.cs`, `PaletteWindow.Windows.cs` | Switch Windows and Running Applications: the Alt+Tab window filter, virtual desktops (`Native/VirtualDesktops.cs`, `IVirtualDesktopManager`), background enumeration, the Mac's search, and the two palette modes. Mirrors `SwitchWindows.swift`. |
| `WindowCommands.cs` | The `window:` commands: pure geometry (halves cycling, thirds, quarters, gap, displays) and `SetWindowPos` on the visible frame. Mirrors `WindowCommands.swift`. |
| `ImageConvert.cs`, `Ocr.cs` | WIC conversion next to the original; `Windows.Media.Ocr`. |
| `Native/DoubleTap.cs` | The low-level keyboard hook and the tap detector. |
| `Placeholders.cs` | `{cursor}`, `{clipboard}`, `{date format=…}`, `{argument …}`, `{snippet name=…}`, modifiers: a port of `Placeholders.swift`, used by snippets and quicklinks. |
| `Snippets.cs`, `PaletteWindow.Snippets.cs`, `SnippetDialog.cs` | `snippets.json`, keyword matching, pasting with the clipboard put back, the `{selection}` round trip, the expander; Search Snippets, the inline prompt and Create Snippet; the Settings editor. |
| `ScriptCommands.cs`, `PaletteWindow.Scripts.cs` | Script commands: the `@raycast.*` parser, interpreters, running without a shell; the rows, argument prompts (a masked one for passwords), confirmation and the full-output view. Mirrors `ScriptCommands.swift`. |
| `Managed.cs` | Managed settings: the policy from the registry (or `BP_MANAGED_JSON` in tests), the overlay that keeps `settings.json` the user's, and the checks where features run. Mirrors `Managed.swift`; the template is `docs/managed/BetterPalette.admx`. |
| `Import.cs` | Import: the Raycast, CSV, Flow Launcher, PowerToys and AutoHotkey parsers, detection, merging, and the cards. Mirrors `ImportSources.swift`. |
| `Favicons.cs` | Site icons from the site's own origin only, the private-domain rules, the disk cache. Mirrors `Favicons.swift`. |
| `Onboarding.cs` | The welcome tour window. Mirrors `Onboarding.swift` (a Windows design). |
| `SettingsWindow.Parity.cs` | The Import and Privacy pages, the Script commands and Welcome Tour cards, and the managed locks, built in code. |
| `SelfTestChecks.Parity.cs` | The self-test's checks for scripts, managed settings, import, favicons and the tour. |
| `Native/TypingHook.cs` | The keyword hook for expansion as you type (`WH_KEYBOARD_LL` + `ToUnicodeEx`, and `WH_MOUSE_LL` for clicks). |
| `Native/ScreenZoom.cs` | Alt + scroll zooms the whole screen: the wheel hook (`WH_MOUSE_LL`), the Magnification API's full-screen transform, the glide. See [Screen zoom](#screen-zoom-2026-11-10). |
| `PaletteWindow.Desktop.cs` | Search Menu Items, Search Screenshots, Change Display Resolution, Uninstall, the CPU/memory pills, drag and drop and Ctrl+M as palette modes, rows and actions, and their self-test hooks. |
| `MenuItems.cs` | Menu-item search: the classic menu bar read from its handle, or UI Automation; the walk, search and run. Mirrors `MenuItems.swift`. |
| `Screenshots.cs`, `DisplayModes.cs` | The Screenshots folder, its in-memory OCR and tile pictures; display modes, presets and the keep-or-revert prompt. Mirror `Screens.swift`. |
| `PaletteWindow.Grids.cs`, `SelfTestChecks.Grids.cs`, `Snapshots.Grids.cs` | Brand Icons and Search Screenshots as tile grids: the tiles, their pictures in a bounded cache emptied on hide, the keys and footers; their checks and snapshot states. |
| `Uninstaller.cs`, `AppStats.cs` | Uninstall entries, the app's uninstaller, leftovers to the Recycle Bin (`IFileOperation`); per-exe CPU and memory. Mirror `Uninstaller.swift`, `AppStats.swift`. |
| `Native/DesktopNative.cs`, `Native/ShellContextMenu.cs` | Menus, display modes (`EnumDisplaySettingsEx`, DisplayConfig), process stats, known folders; Explorer's context menu (`IContextMenu` via `BHID_SFUIObject`). |
| `SettingsWindow.Desktop.cs`, `SelfTestChecks.Desktop.cs` | Their Settings cards (built in code) and self-test checks. |
| `Core/CoreIndex.cs` | P/Invoke into `bp_core.dll` with the exact C ABI. Mirrors `Core.swift`. |
| `Providers.cs` | The providers: apps, Windows Settings pages, bangs, emoji and commands. Mirrors `Providers.swift`. |
| `ClipboardHistory.cs` | `AddClipboardFormatListener` monitor, privacy checks, encrypted store, copy back. |
| `Currency.cs` | The daily ECB XML, cached at `%LOCALAPPDATA%\BetterPalette\ecb-rates.xml`. |
| `CryptoRates.cs` | Crypto prices (ROADMAP 6.30, 2026-10-14): off by default (`windowsCryptoRates`; Settings → General → Crypto prices in the calculator); on, CoinGecko's public `/api/v3/simple/price?ids=…&vs_currencies=eur` for ten fixed coins (BTC ETH SOL XRP BNB ADA LTC DOT TRX XLM: three-letter tickers, so the core reads them as currency codes unchanged), at most hourly (a 20-minute timer only while on), cached in `crypto-rates.json`, laid over the ECB rates as units per euro (an ECB code wins); the shell rewrites conversions into a coin with four significant digits ("0.001852 BTC", the core writes money with two) and names CoinGecko. Off: no timer, no request, no cached price used. Checked against `scripts/fixtures/crypto_mock.py`. |
| `Stocks.cs`, `StockChart.cs`, `PaletteWindow.Stocks.cs` | Stock quotes (ROADMAP 6.35, 2026-11-12): `$nvda`, the `stock` keyword and "nvidia stock" (a root card). Yahoo Finance's public search and chart endpoints (no key), only what you typed, answers in memory; a custom-drawn chart with 1D … Max. Settings → General → Stock quotes (`windowsStockQuotes`, on). |
| `Answers/` | Pure logic, no WPF: `ColorFormats.cs`, `WorldClock.cs` (time zones), `DateMath.cs` (dates and discounts) and `AnswerCards.cs` (the two-half card data). Ports of the Swift files of the same names. |
| `Settings.cs`, `SettingsWindow.xaml(.cs)` | `settings.json` and the settings window (General, Palette, Clipboard, Quicklinks, Snippets, Keywords, AI, About). |
| `SystemCommands.cs` | The Mac's system commands with its `sys:` ids: session, media keys, volume and microphone, Show Desktop, dark mode, hidden files, Quit All; the `volume 40` answer. |
| `Native/Audio.cs` | Core Audio's `IAudioEndpointVolume`, hand-declared `[ComImport]`: default speakers and microphone. |
| `ScreenTools.cs` | Pick Color (per-monitor overlay over a `BitBlt` capture, with a loupe) and Copy Text from Screen (`ms-screenclip:` → the clipboard → OCR). |
| `ClipDialogs.cs` | Edit… and Rename… for clipboard items (small Fluent windows). |
| `Native/` | Win32, DWM, shell COM, DPAPI, the message window (hotkeys, clipboard, tray), and paste. |
| `../data/` | `WindowsSettings.json` (PowerToys, MIT, unmodified), `WindowsSettings.strings.json` (its English names), `emoji.tsv` (Unicode). Regenerate with `scripts/gen-data.py`; provenance is in `THIRD_PARTY.md`. |
