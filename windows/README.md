# BetterPalette for Windows (M2)

The Windows shell: **WPF on .NET 8 LTS**, x64, over the same Rust core as the Mac app (`core/`, C ABI in `core/include/bp_core.h`, loaded as `bp_core.dll`). WPF rather than WinUI 3 follows SCOPE.md §10.4: it's what Raycast's Windows app and Flow Launcher use, and it's mature on .NET.

**Status (2026-10-01): written and compiled on macOS only.** It has never run. The 2026-10-01 pass brought it up to the Mac's current UX where it ports: the Raycast 2 look, palette size, Esc and "reopen with the last search" behaviour, the clipboard filter bar and Information table, and colour, time-zone, date-maths and quicklink answers. A third pass the same day ported Calculator History, query history, query pins, favourites, Reset Ranking, Search Fonts, Caffeinate, Quit All, Auto Quit, image conversion, double-tap to open, OCR and Ask AI (basics). Everything that needs Windows (the window, hotkeys, clipboard, paste, icons, the look) is unverified until it's tried on the PC: see [the checklist](#pc-test-checklist).

## Build on the PC

You need:
- Windows 10 version 2004 (build 19041) or later: the project targets `net8.0-windows10.0.19041.0` for the WinRT OCR API.
- Rust, MSVC toolchain (the same as wintools' kanata: `rustup default 1.94.1-x86_64-pc-windows-msvc`). This also needs the Visual Studio Build Tools' C++ workload, for `link.exe`.
- The .NET 8 SDK: `winget install Microsoft.DotNet.SDK.8`.
- ReBang checked out at `%USERPROFILE%\Coding\bang`, or pass `-Bangs`.

From PowerShell, in the repo:

```powershell
.\windows\build.ps1 -Bangs $HOME\Coding\bang\public            # -> windows\dist\
.\windows\build.ps1 -Bangs $HOME\Coding\bang\public -Install   # also copies to %LOCALAPPDATA%\Programs\BetterPalette and starts it
```

From wintools' MSYS2 MINGW64 shell, or Git Bash:

```bash
powershell.exe -NoProfile -ExecutionPolicy Bypass -File windows/build.ps1 -Bangs "$(cygpath -w ~/Coding/bang/public)" -Install
```

`~` in MSYS2 is the MSYS home, not `%USERPROFILE%`, so pass a path that exists.

**What the script does:**
1. Builds `core\target\release\bp_core.dll` with `cargo rustc --release --locked --lib --crate-type cdylib`.
2. Runs `dotnet publish -c Release -r win-x64 --self-contained false` with ReadyToRun into `windows\dist` (`-NoReadyToRun` skips it).
3. Copies in `bp_core.dll` and the newest `bangs*.json` as `data\bangs.json`.

**Options:** `-SkipCore` reuses an existing DLL. `-Install` stops any running copy first.

**Self-test:** `dist\BetterPalette.exe --selftest out.json` builds every index, runs sample queries and writes the top results and the counts. It uses its own temp data folder, never touches your settings or clipboard, shows nothing on screen (no HUD), closes no windows (Quit All is only listed) and makes no network request (Ask AI is checked on its wire format), then exits. It toggles Caffeinate on and off once.

### Why `Cargo.toml` still says `["staticlib", "rlib"]`

The task said to add `cdylib` there. I didn't, because it breaks the Mac build. With a cdylib, `cargo build` also writes `libbp_core.dylib` next to `libbp_core.a`, and `swiftc -L … -lbp_core` in `scripts/build-macos.sh` then links the dylib by its absolute build path. I checked this on this Mac with a scratch target dir (`otool -L` showed the dylib).

`build.ps1` chooses the crate type on the command line instead. That gives the same DLL with no change to `core/`.

## Compile check on macOS

```bash
bash dotnet-install.sh --channel 8.0 --install-dir ~/.dotnet --no-path      # once (Microsoft's script)
DOTNET_CLI_TELEMETRY_OPTOUT=1 ~/.dotnet/dotnet build windows/BetterPalette.Windows -c Release
(cd core && cargo check --release --target x86_64-pc-windows-msvc && cargo test --release)
```

The project sets `EnableWindowsTargeting`, so the Windows Desktop reference pack restores on macOS. `TreatWarningsAsErrors` is on, and the build has 0 warnings.

The target framework is `net8.0-windows10.0.19041.0`, a Windows SDK TFM: it brings the WinRT projections (`Windows.Media.Ocr`, `Windows.Graphics.Imaging`) with no NuGet package, and puts `Microsoft.Windows.SDK.NET.dll` (about 25 MB) and `WinRT.Runtime.dll` next to the exe. Only `Ocr.cs` names a WinRT type, so that assembly loads the first time OCR runs, never at startup; it's left out of ReadyToRun (`PublishReadyToRunExclude`).

## Dependencies

**No NuGet packages.** Win32 is reached through raw P/Invoke (`Native/`), and the shell COM interfaces (`IShellItem`, `IEnumShellItems`, `IShellItemImageFactory`, `IShellLinkW`) are declared by hand with `[ComImport]`.

The SDK still downloads its own Microsoft packs from nuget.org. These are part of the toolchain, not dependencies:
- `Microsoft.WindowsDesktop.App.Ref`: the WPF reference assemblies.
- `Microsoft.NETCore.App.Host.win-x64`: the `.exe` launcher.
- `Microsoft.NETCore.App.Crossgen2.win-x64`: for ReadyToRun only.
- `Microsoft.Windows.SDK.NET.Ref`: the WinRT projections that come with the Windows SDK target framework.

**What's used instead of packages:**

| Need | Package avoided | Instead |
|---|---|---|
| Clipboard store | Microsoft.Data.Sqlite | An encrypted append-only log (below) |
| DPAPI | System.Security.Cryptography.ProtectedData | P/Invoke `CryptProtectData` |
| Tray icon | WinForms `NotifyIcon` | `Shell_NotifyIcon` with a Win32 popup menu |
| JSON, AES-GCM, HMAC, XML, HTTP | — | The base library (`HttpClient` streams Ask AI) |
| OCR | Tesseract wrappers | `Windows.Media.Ocr` through the SDK target framework's projections |
| Image conversion | ImageSharp, Magick.NET | WIC through `System.Windows.Media.Imaging` |
| Global key watching (double-tap) | Hook libraries | `SetWindowsHookEx(WH_KEYBOARD_LL)` on its own thread |

## Layout

| Path | What |
|---|---|
| `BetterPalette.Windows/App.xaml.cs` | Entry point: single instance, settings, hotkeys, tray, clipboard monitor, ECB rates, Start Menu watcher, `--selftest`. Mirrors `macos/Sources/main.swift`. |
| `PaletteWindow.xaml(.cs)` | The palette: the pre-created cloaked window, modes (root, clipboard, emoji), keyword jumps, glance, actions, keys. Mirrors `Palette.swift`. |
| `PaletteWindow.Modes.cs` | The same class: Calculator History, query history, pins, favourites, Reset Ranking, Search Fonts, the Ask AI chat, Auto Quit from Ctrl+K, image and OCR actions, and their self-test hooks. |
| `History.cs` | `calc-history.json` (last 100) and `query-history.json` (last 50), written off the UI thread. |
| `FontCatalog.cs` | The installed families (scanned once, in the background) and their styles. |
| `AI.cs` | Providers, the DPAPI `SecretStore`, and the chat: the Mac's `request()` and `parse(line:)` wire formats, streamed with `HttpClient`. |
| `AppControl.cs` | Caffeinate (`SetThreadExecutionState`), Quit All (`EnumWindows` + `WM_CLOSE`), Auto Quit (a foreground WinEvent hook and a one-minute check). |
| `ImageConvert.cs`, `Ocr.cs` | WIC conversion next to the original; `Windows.Media.Ocr`. |
| `Native/DoubleTap.cs` | The low-level keyboard hook and the tap detector. |
| `Placeholders.cs` | `{cursor}`, `{clipboard}`, `{date format=…}`, `{argument …}`, `{snippet name=…}`, modifiers: a port of `Placeholders.swift`, used by snippets and quicklinks. |
| `Snippets.cs`, `PaletteWindow.Snippets.cs`, `SnippetDialog.cs` | `snippets.json`, keyword matching, pasting with the clipboard put back, the `{selection}` round trip, the expander; Search Snippets, the inline prompt and Create Snippet; the Settings editor. |
| `Native/TypingHook.cs` | The keyword hook for expansion as you type (`WH_KEYBOARD_LL` + `ToUnicodeEx`, and `WH_MOUSE_LL` for clicks). |
| `Core/CoreIndex.cs` | P/Invoke into `bp_core.dll` with the exact C ABI. Mirrors `Core.swift`. |
| `Providers.cs` | The providers: apps, Windows Settings pages, bangs, emoji and commands. Mirrors `Providers.swift`. |
| `ClipboardHistory.cs` | `AddClipboardFormatListener` monitor, privacy checks, encrypted store, copy back. |
| `Currency.cs` | The daily ECB XML, cached at `%LOCALAPPDATA%\BetterPalette\ecb-rates.xml`. |
| `Answers/` | Pure logic, no WPF: `ColorFormats.cs`, `WorldClock.cs` (time zones), `DateMath.cs` (dates and discounts) and `AnswerCards.cs` (the two-half card data). Ports of the Swift files of the same names. |
| `Settings.cs`, `SettingsWindow.xaml(.cs)` | `settings.json` and the settings window (General, Palette, Clipboard, Quicklinks, Snippets, Keywords, AI, About). |
| `SystemCommands.cs` | Lock, sleep, empty the recycle bin, sign out, restart, shut down. |
| `Native/` | Win32, DWM, shell COM, DPAPI, the message window (hotkeys, clipboard, tray), and paste. |
| `../data/` | `WindowsSettings.json` (PowerToys, MIT, unmodified), `WindowsSettings.strings.json` (its English names), `emoji.tsv` (Unicode). Regenerate with `scripts/gen-data.py`; provenance is in `THIRD_PARTY.md`. |

## Using it

**Opening it:** Ctrl+Space opens the palette, and Ctrl+Alt+V opens clipboard history. You can change both in Settings, which opens from the tray icon or Ctrl+, in the palette. Pressing Ctrl+Space again on an empty search opens the clipboard, and a third press closes it. Shortcuts follow SCOPE's "primary" rule: ⌘ on the Mac is Ctrl here.

| Key | Action |
|---|---|
| ↵ / Ctrl+↵ / Shift+↵ | First, second and third action |
| Ctrl+K, or right-click a row | All actions. Type to filter them; ↑↓ or Ctrl+N/P, ↵, Esc (clears the filter, then closes) |
| Any action's shortcut | Runs it straight from the list, e.g. Ctrl+D, Ctrl+O, Ctrl+T, Ctrl+Shift+C |
| Ctrl+1–9 | Run the nth *visible* row. Hold Ctrl alone for a moment to see the numbers |
| ↑ ↓, Ctrl+N / Ctrl+P, PgUp PgDn | Move. Ctrl+P is Pin in clipboard history, as ⌘P is on the Mac |
| Tab | Root: enter the mode under the cursor or keyword, or complete a bang or quicklink. Clipboard: cycle the type filter (Shift+Tab back) |
| Esc | Clears the text *and* leaves the mode in one press; on an empty search it closes. With "Esc closes it at once" it closes straight away and keeps everything |
| Backspace on an empty field | Back to root |
| Clipboard: Ctrl+P / Ctrl+D / Ctrl+T / Ctrl+O / Ctrl+Shift+D | Pin / delete / filter by type / open link or file / delete all unpinned. The Mac's ⌃X stays Cut here |
| Ctrl+, / Ctrl+W | Settings / close |
| ↑ on an empty search | Past searches (the last 50), newest first; ↑ again goes further back |
| Ctrl+Shift+F | Add to (or remove from) Favorites: pinned to the empty search |
| Tab with text in root | When nothing else claims it: asks AI ("Ask AI ⇥" shows on the right of the field) |
| Ask AI: ↵ / Ctrl+↵ / Shift+↵ / Ctrl+N | Send / copy the answer / paste it / new chat. ↑↓ and PgUp PgDn scroll the conversation |
| Double-tap Ctrl, Alt or Shift | Opens the palette, like the hotkey (Settings → General; off by default) |
| Snippets: ↵ / Ctrl+↵ / Ctrl+P / Ctrl+E / Ctrl+Shift+D / Ctrl+N / Ctrl+D / Tab | Paste / copy / pin / edit / duplicate / create / delete (asks first) / filter by tag. See "Snippets" below for how these map from the Mac |
| Clipboard: Ctrl+S | Save as Snippet (the Mac's ⌘S) |

**What you can type:** the same as on the Mac (README.md): app names, Settings pages (`bluetooth`, `display`, `control panel`), `!yt lofi`, `2*(3+4)`, `100 usd`, `5 km to mi`, `google.com`, `ddg cats`, `cb …`, `e …`, `ai …`/`ask …`. An empty search shows the date and time, favourites, recents and commands.

**Commands and modes added in round 3:**
- **Calculator History:** answers you copied or pasted (calculator, conversions, date and time-zone cards), last 100, searchable; ↵ copies one.
- **Search Fonts:** every installed family, each name drawn in its own font, with a preview of its styles on the right. ↵ copies the name; Ctrl+Shift+C copies `font-family: "…";`; "Open Fonts Settings".
- **Caffeinate:** keeps the PC and its display awake until you run it again. The row says "On" while it's on, and the tray menu has it with a checkmark.
- **Quit All Applications / Quit All Except Frontmost:** sends every app's main windows `WM_CLOSE`, the X button's message, so unsaved work still asks; nothing is killed. Explorer and the shell are left alone. "Frontmost" is the app you opened the palette over.
- **Copy Text from Clipboard Image:** OCR on the image on the clipboard; the text is copied.
- **Ask AI:** a chat with your provider (Settings → AI). Also `ai `/`ask `, Tab on any search, or the "Ask AI “q”" row above the web search.
- **Ctrl+K on a result:** "Pin to “q”" (typing exactly that search puts it first), "Add to Favorites", "Reset Ranking" (forgets how often and for which searches you picked it), "Remove from Recents" on the empty search, and on apps "Auto Quit After 30 Minutes Unused".
- **Ctrl+K on images** (a copied image, copied image files, a quicklink to an image file): "Copy Text (OCR)"; on files also "Convert to PNG / JPEG / TIFF / BMP" and "Resize to 50%", written next to the original as `pic.jpg`, then `pic 2.jpg` (never overwritten), and shown in Explorer.

**Snippets** (as on the Mac, `docs/manual/core-features/snippets.md`):
- **Finding them:** `sn` or `snip` and a space, or **Search Snippets**; every snippet is also in root search by name, keyword, `#tag` or the start of its text. Pinned ones come first, under "Pinned". Tab cycles the tag filter (All → each tag), and typing `#email` finds that tag. The right-hand pane previews the text with its placeholders filled in (nothing is read: ‹clipboard›, ‹selection›, an argument's default or name) and lists Name, Keyword, Asks for and Tags.
- **Keys**, the Mac's with ⌘ → Ctrl (SCOPE), changed only where a key would mean two things here:

  | Mac | Windows | Action |
  |---|---|---|
  | ↵ | ↵ | Paste Snippet into the app you were in |
  | ⌘↵ | Ctrl+↵ | Copy Snippet |
  | ⌘P | Ctrl+P | Pin / Unpin (Search Snippets only: in root search Ctrl+P still moves up) |
  | ⌘E | Ctrl+E | Edit Snippet… (Settings → Snippets, with its editor open) |
  | ⌘D | **Ctrl+Shift+D** | Duplicate Snippet (Ctrl+D is Delete here, as in clipboard history) |
  | ⌘N | Ctrl+N | Create Snippet… (Search Snippets only: elsewhere Ctrl+N still moves down) |
  | ⌃X | **Ctrl+D** | Delete Snippet… (asks first; Ctrl+X stays Cut in the field) |
  | ⇥ | Tab / Shift+Tab | Filter by tag |
  | ⌘S (clipboard) | Ctrl+S | Save a clipboard item as a snippet |

  Ctrl+A/C/V/X/Z/Y are never claimed (`IsEditingChord`).
- **Making one:** type the text in Search Snippets and ↵ on "Create Snippet “…”", or Ctrl+N (with nothing typed it takes the clipboard); the root command **Create Snippet** does the same from the clipboard. The name (first line prefilled) and an optional keyword are asked in the search field. Or Settings → Snippets → Add snippet, with an "Insert placeholder…" menu and a live preview.
- **Placeholders:** `{cursor}` (the caret lands there: ← presses after the paste), `{clipboard}`, `{clipboard offset=1}` (Clipboard History), `{selection}`, `{date}` `{time}` `{datetime}` `{day}` with `format=` (the Mac's Unicode patterns: `yyyy-MM-dd`, `EEEE`, `h:mm 'on' EEEE`), `offset="+3d -2h"` and `locale="fr-FR"`, `{uuid}`, `{argument name= default= options=}`, `{snippet name=}`, and `| trim | uppercase | lowercase | percent-encode | json-stringify | raw`. Quicklinks take them too, with values percent-encoded in links unless `| raw` (as the Mac's `.urlQueryAllowed`).
- **Arguments** are asked one at a time in the search field: options as rows, a default prefilled and selected; Esc cancels.
- **`{selection}`** is read with a Ctrl+C round trip into the app the palette was opened over: the clipboard is put back after and nothing is recorded. Terminals are skipped (Ctrl+C there interrupts), so `{selection}` is empty in them. While expanding a typed keyword nothing is read (the Mac uses Accessibility there; UI Automation is PARITY item 12).
- **Expand keywords as I type** (Settings → Snippets, off by default): type `;date` in any app and it's replaced. A low-level keyboard hook on its own thread while it's on (like double-tap), turning keys into characters with `ToUnicodeEx` (without disturbing dead keys); it keeps only the longest keyword plus two characters, in memory. Return, Tab, Esc, arrows, Home/End/PgUp/PgDn, clicks and switching windows end the word. The keyword is deleted with Backspaces, the text pasted through the clipboard marked so neither BetterPalette's history, Win+V, the cloud clipboard nor other clipboard managers record it, and the previous clipboard (text, rich text, HTML, files or an image) is put back. Options: Expand (immediately / after a space or punctuation, kept or removed), Expand inside words, Delay before pasting, Don't expand in (process names; the Mac's bundle ids are kept and ignored; password managers always apply). Never in BetterPalette itself or a classic password box (`ES_PASSWORD`).

Answers drawn as two-half cards (input → answer), as on the Mac:
- **Calculator and conversions:** `2*(3+4)`, `100 usd`, `5 km to mi`.
- **Colours:** `#ff8800`, `#f80`, `rgb(255 136 0)`, `hsl(32, 100%, 50%)` list HEX, RGB, HSL and a CSS variable, each with a swatch; ↵ copies one.
- **Time zones:** `3pm paris in tokyo`, `9:30 in london`, `paris vs tokyo`, `diff new york paris`, `time in tokyo`, `pst time`. Labels show the UTC offset (`UTC+9`), because Windows has no zone abbreviations.
- **Dates:** `days until 25 dec`, `days since 1 jan`, `days between 1 mar and 30 jun`, `weeks until dec 25`, `today + 3 weeks`, `friday + 10 days`, `in 45 days`, `3 weeks ago`. Dates can be `today`/`tomorrow`/`yesterday`, weekdays (`friday`, `next fri`, `last monday`), `25 dec`, `25th of december 2027`, `dec 25`, `2026-12-25` or your own numeric format with a four-digit year (`25/12/2026`).
- **Discounts:** `25% off 399`, `399 + 13%`, `399 - 25%`.
- **Quicklinks** can point at files and folders (`C:\Projects`, `~\Documents`, `%USERPROFILE%\Downloads`) and app deep links (`notion://…`, `ms-settings:…`), open with a chosen program, and carry tags you can search as `#work`.

**Where things are:**
- `%APPDATA%\BetterPalette\settings.json`: settings; `snippets.json` next to it, in the Mac's shape (`[{id, keyword, name, pinned, tags, text}]`, upper-case ids), so the same file works on both.
- `%LOCALAPPDATA%\BetterPalette\`: `clipboard.db` and `clipboard.key`, `clipboard-images\`, `frecency.tsv`, `recents.json`, `recent-emoji.json`, `calc-history.json`, `query-history.json`, `secrets.dat` (the AI key, DPAPI) and `ecb-rates.xml`.
- `BP_HOME` overrides both folders.

**Settings keys** are the Mac's, wherever they mean something here:
- The same: `clipboardHotkey`, `defaultCurrency`, `searchEngine`, `bangs`, `systemSettings`, `systemCommands`, `clipboardHistory`, `clipboardRetentionDays`, `clipboardIgnoredApps`, `quicklinks` (with `openWith` and `tags`), `keywords`, `aliases` and `palettePosition`.
- Palette behaviour, with the Mac's defaults: `paletteScale` (1.0 Compact, 1.15 Comfortable, 1.3 Large), `hideOnBlur` (true), `escapeCloses` (false), `keepQuery` (true) and `keepQueryFor` (seconds, 0 = never reset). They're in Settings → General → Palette.
- `quicklinks[].openWith` is an `.exe` path here (an `.app` path from the Mac is ignored and the default app is used).
- `hotkey` is the same key, but its value is a string such as `"Ctrl+Space"`, because the Mac's Carbon key codes don't apply here.
- Round 3, the Mac's keys: `queryPins` (search → action), `favorites` (`kind`/`title`/`subtitle`/`action`, as the Mac's RecentItem), `doubleTap` (`"control"`, `"option"` = Alt, `"shift"`; the Mac's `"command"` counts as off), `aiProvider` (`none`/`ollama`/`openai`/`anthropic`; the Mac's `apple` counts as off), `aiBaseURL`, `aiModel`, and `keywords.ai` (`ai`, `ask`).
- `autoQuit` is app → minutes, as on the Mac, but **the app is the exe's full path** (`C:\Program Files\…\app.exe`, compared case-insensitively) instead of a bundle id. Bundle ids from a Mac file are kept but ignored. Store apps can't have a rule: they all run in one `ApplicationFrameHost` process.
- Snippets, the Mac's keys: `snippetExpansion` (false) and `snippetOptions` `{mode: "immediately" | "delimiterKeep" | "delimiterDiscard", withinWords: true, disabledApps: […], delay: 0…0.6}`, and `keywords.snippets` (`sn`, `snip`). `disabledApps` holds process names here (`notepad`); entries with a dot (bundle ids) are the Mac's. An unknown `mode` reads as `immediately`, so Windows never writes a value the Mac can't decode.
- The AI key is **not** a settings key: it's in `secrets.dat`, sealed with DPAPI (the Mac keeps it in `secrets.json`).
- Windows only: `showTrayIcon` and `translucency`.
- `clipboardIgnoredApps` lists process names such as `KeePassXC`.
- Keys this build doesn't know are kept when the file is saved.

## Clipboard history at rest

`clipboard.db` is an append-only log of records (add, pin, touch, delete).
- **Encryption:** each record is sealed with AES-256-GCM. Images are sealed separately in `clipboard-images\<id>.bin`.
- **The key:** it is 32 random bytes in `clipboard.key`, wrapped with DPAPI (`CryptProtectData`, current user, app entropy). Only your Windows account on this PC can unwrap it.
- **Dedupe:** an HMAC under the same key, stored inside the sealed records, so the file shows nothing but record sizes.
- **Compaction:** deletes, pruning (retention days, and 1,000 items at most), and a log more than twice the live size all rewrite the file, so deleted text doesn't linger in it.

**Never recorded:**
- Copies carrying `ExcludeClipboardContentFromMonitorProcessing`, `Clipboard Viewer Ignore`, or `CanIncludeInClipboardHistory` = 0. Password managers set these.
- Copies whose clipboard owner is a process in `clipboardIgnoredApps`.
- Paste-backs from the history itself.
- Snippet expansions, the Ctrl+C that reads `{selection}`, and the clipboard put back after either.

## What's implemented, and what isn't

**Implemented:**
- **Window:** pre-created, cloaked window (PowerToys' trick); dark; acrylic via `DWMWA_SYSTEMBACKDROP_TYPE` on 22H2+ and solid dark elsewhere; rounded corners; per-monitor-v2 DPI; follows the mouse's monitor; drag to move, remembered.
- **Hotkeys:** `RegisterHotKey` with `MOD_NOREPEAT`, configurable with a recorder; "hotkey twice → clipboard".
- **Results:** a virtualized `ListBox` with a plain row template; icons load only for rows that are realized on screen.
- **The Raycast 2 look (ROADMAP Phase 1):** no divider under the search field; "Results" and "Use “q” with…" section headers; 38-pt rows with the subtitle at title size; floating footer pills (primary action ↵ | Actions Ctrl K) and a fade at the bottom of the list; answer cards; the Ctrl+K panel with the item's title on top, one keycap per key, "Search for actions…" at the bottom, type-to-filter and a 70 ms fade-in.
- **Behaviour:** palette size (`paletteScale`; window, text, rows, icons, footer and Ctrl+K scale together), close on blur, Esc clears text and mode in one press, reopening restores the last search selected, right-click opens the actions, Ctrl+1–9 count from the first visible row with number hints while Ctrl is held, and every action's shortcut works from the list.
- **Apps:**
  - Start Menu `.lnk`/`.url`/`.appref-ms` files from both Start Menus, deduped by target with the exe name as a keyword.
  - Registry App Paths.
  - Store apps from `shell:AppsFolder` (AUMIDs).
  - Shell icons, loaded lazily on an STA thread.
  - Rescans 5 s after the Start Menu changes.
- **Settings pages:** Windows Settings and Control Panel pages from PowerToys' list, filtered by OS build.
- **Search:**
  - Bangs, calculator, units and currency (core); daily ECB rates, cached offline.
  - URLs, quicklinks, and web fallback through the chosen engine.
  - Frecency, learned abbreviations and aliases, saved across launches.
- **Emoji:** 1,923 entries with Unicode names and group keywords, and recents.
- **System commands:** lock, sleep, empty the recycle bin, sign out, restart, shut down.
- **Clipboard history:** text, links, colours, images and files; a clickable type-filter bar (All, Text, Link, Image, File, Color; Tab or Ctrl+T); a framed preview with an "Information" table; "Paste to <app>" naming the window you came from; Open Link, Open and Show in Explorer for files, pin, delete, paste; paste as plain text into the previous window via `SendInput`.
- **Answers:** colour formats, time-zone conversions, date maths and discounts, as cards (see "What you can type").
- **Quicklinks:** web links, deep links, files and folders; Open With; tags; every quicklink is in root search, not only those with a keyword.
- **App:** tray icon (Open / Clipboard / Caffeinate ✓ / Reload / Settings / Quit, and it survives an Explorer restart); launch at login (HKCU `Run`); single instance (a second launch shows the palette); `--selftest`.
- **Round 3:** Calculator History, query history (↑), query pins, favourites, Reset Ranking, Remove from Recents, Search Fonts, Caffeinate, Quit All Applications / Except Frontmost, Auto Quit, image conversion, double-tap to open, OCR (`Windows.Media.Ocr`) and Ask AI basics (Ollama, OpenAI-compatible, Anthropic; streamed; the key under DPAPI).

**Not ported yet:** brand logos, file search, window commands, Raycast extensions, menu-item search, running apps, per-command hotkeys, favicons (on links and quicklinks), Pick Color from the screen, onboarding, "Copy Text from Screen" (area capture), and in Ask AI: MCP tools, skills, agents, AI commands on selected text, memory and screenshots. The core, and therefore ranking, is the same on both machines.

**Skipped on purpose:**
- **QR codes** ("Scan QR Code…"): Windows has no in-box QR decoder (`Windows.Devices.PointOfService` needs a barcode-scanner device), and the rule is no packages.
- **HEIC output:** Windows has no in-box HEIC encoder. HEIC and WebP files can still be *read* when the Store codecs are installed.

**Known limitations:**
- **Emoji in the list are monochrome.** WPF can't draw colour fonts. They paste in colour.
- **Ctrl+Space** is the input-method switch on Chinese and Japanese keyboards. Pick another hotkey if you use one.
- **Ctrl+Alt+V** is AltGr+V on some layouts.
- **Pasting into elevated windows is blocked by Windows (UIPI).** The item is still copied.
- **The settings window uses the standard light WPF controls.**
- **Replaced indexes are leaked**, as on the Mac. The C ABI has no `lc_free`, and reloads are rare (Reset Ranking also reloads).
- **Double-tap needs a low-level keyboard hook.** It sees which key went down or up system-wide (nothing else, nothing kept), runs on its own thread so it can't slow typing, and is only installed while a double-tap key is chosen. Alt Alt also toggles the focused app's menu bar.
- **OCR needs an OCR language** (Settings → Time & language → Language & region → a language with "Optical character recognition"); otherwise the HUD says so.
- **Image conversion** flattens JPEG and BMP onto white, writes 8 bits per channel, drops EXIF and doesn't apply EXIF rotation.
- **Auto Quit** closes windows; an app that lives only in the tray has none, so it keeps running.
- **Quit All and Auto Quit skip cloaked windows**, which includes windows on other virtual desktops (the Mac quits apps on every Space).
- **Snippet expansion can't see every password field.** Classic Win32 password boxes are skipped; browser and XAML password fields aren't detectable without UI Automation, so a keyword typed there would expand (password managers are never watched at all). Injected input (remote tools, on-screen keyboards) isn't watched. Caps Lock is read from the hook thread's view of the keyboard, which can lag; it only changes the case of letters in a keyword.
- **`{datetime}`** is "Mar 15, 2026 at 2:05 PM" in English as on the Mac, and "date, time" in other languages (the Mac's ICU phrasing isn't available). Without `format=`, dates follow the culture's long date without the weekday and with short month names.
- **Snippet paste through the palette** (↵) leaves the text on the clipboard and in history, as on the Mac; only expansions put the clipboard back.

## Not verified on macOS

All of the following compiles; none of it has run:
- **Runtime:** the P/Invoke signatures against the real DLLs, shell COM interop, `RegisterHotKey`, `AddClipboardFormatListener` and the clipboard formats, `SendInput` paste, DPAPI, `Shell_NotifyIcon`, and the cloak/`SW_SHOWNA` trick under WPF.
- **Round 3 runtime:** `SetThreadExecutionState`, `EnumWindows`/`WM_CLOSE` and the window filter (cloaked, tool and shell windows), `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)`, `SetWindowsHookEx(WH_KEYBOARD_LL)` and its message loop, WinRT activation of `OcrEngine` and `BitmapDecoder`, WIC encoders, `Fonts.SystemFontFamilies` from a background thread, and `HttpClient` streaming. The pure parts (the tap detector, Auto Quit's rule, the AI wire formats and line parser, the history files, the settings keys) were checked on this Mac in a scratch console.
- **Look:** acrylic/Mica with `WindowChrome`, the Segoe Fluent Icons code points, fonts, spacing and colours, and corner rounding.
- **Behaviour:** focus stealing (`SetForegroundWindow` plus the `AttachThreadInput` fallback), positioning across mixed-DPI monitors, Store-app launch through `explorer.exe shell:AppsFolder\…`, and Settings page commands.
- **Performance:** hidden memory, hotkey to first frame, and keystroke latency. These are the SCOPE budgets: ≤ 30 ms show and ≤ 1 frame keystroke. research/architecture.md allows ≤ 70 MB hidden for a .NET shell.
- **build.ps1:** it was never executed, because there is no PowerShell here.

## PC test checklist

1. `.\windows\build.ps1 -Bangs …` finishes, and `dist\` holds `BetterPalette.exe`, `bp_core.dll` and `data\` (WindowsSettings.json, WindowsSettings.strings.json, emoji.tsv, bangs.json).
2. `dist\BetterPalette.exe --selftest out.json`:
   - The counts show apps > 50, settings ≈ 290, bangs ≈ 13k and emoji 1,923.
   - The `notepad`, `bluetooth`, `!yt lofi`, `2*(3+4)` (14) and `5 km to mi` queries look right.
   - `timeZones`: `cities` is in the hundreds, and `Asia/Tokyo` and `Europe/Paris` aren't null. Null means .NET can't use ICU on this PC, and time-zone answers won't work.
   - `answers` (the Mac's `answer:` strings from `scripts/test.sh`):
     - `#ff8800`, `#f80`, `rgb(255 136 0)` and `hsl(32, 100%, 50%)` all start with `#FF8800 [HEX]`, and `colours` lists HEX, RGB, HSL and CSS variable.
     - `3pm paris in tokyo` starts with `10:00 PM [3:00 PM Paris = 10:00 PM Tokyo` and ends in a card; `paris vs tokyo` mentions Tokyo; `diff new york paris` contains `New York = `; `time in tokyo` has `Tokyo · UTC+9`.
     - `days until 25 dec`, `days since 1 jan`, `today + 3 weeks`, `in 45 days`, `3 weeks ago`, `friday + 10 days`, `dec 25 - 2 weeks` and `days until 2026-12-25` are all cards with the right dates.
     - `25% off 399` starts with `299.25`, `399 + 13%` with `450.87`; `2*(3+4)` (`<2*(3+4) | Expression → 14 | Result>`) and `5 km to mi` (`Kilometres → … Miles`) are cards. `100 usd` has no rates in the self-test's empty data folder; check its card by hand (item 20).
     - `notepad` has `§Results` (the section header).
   - `sections:notepad` starts with `Results` and ends with `Use “notepad” with…`. `sections:2*(3+4)` has no `Results` before the card (the card is the first row and has no header).
   - `actions:notepad` lists `Open [↵]`, `Show in Explorer [Ctrl ↵]`, `Copy Path [Shift ↵]`, `Copy Name [Ctrl Shift C]` and `Run as Administrator [Ctrl Shift ↵]`, then `Add to Favorites [Ctrl Shift F]`, `Pin to “notepad”`, `Reset Ranking` and `Auto Quit After 30 Minutes Unused`. If the top hit is the Store Notepad, it's `Open [↵]`, `Copy App ID [Ctrl ↵]` and `Copy Name [Ctrl Shift C]`, then the same three without Auto Quit.
   - `actions:2*(3+4)` is `Copy 14 [↵]` and `Paste 14 [Ctrl ↵]`.
   - `defaults`: `paletteScale` 1.15, `hideOnBlur` true, `keepQuery` true, `keepQueryFor` 0, `escapeCloses` false, `doubleTap` "", `aiProvider` "none", `aiBaseURL` "", `aiModel` "", `favorites`/`queryPins`/`autoQuit` 0, `keywords:ai` "ai,ask". `settingsKeys` is `queryPins,favorites,doubleTap,autoQuit,aiProvider,aiBaseURL,aiModel`.
   - `quicklinks`: `folder` is `indexed C:\Users\<you> [Quicklink · ~]`, `tag` is `found`, `typed` is `BP Test Search: hello world → https://example.com/?q=hello%20world`, `isFile` is `True True False`.
   - Round 3:
     - `calcHistory` starts with `2 ` and lists the `5 km to mi` answer, then `14 [2*(3+4)]`; `calcHistory:3+4` is `14`.
     - `queryHistory` is `5 km to mi → 2*(3+4)`; `pin` is `cmd:settings`; `favorites` is `Favorites`; `resetRanking` is `True → False`.
     - `fonts:arial` is about `3 Arial [Regular/…]` (Arial, Arial Black, Arial Nova…), and `fonts:count` is in the hundreds.
     - `caffeinate` is `True False`.
     - `quitAll` lists the apps you have open (it closes nothing); BetterPalette, Explorer and the taskbar are not in it.
     - `autoQuit` is `due [C:\A\a.exe] active [] windowsRules 1`.
     - `doubleTap` is `fire fire - - - - fire | parse Control Alt Shift None None`.
     - `convert` is `pic.jpg,pic (50%).png,pic 2.jpg,pic.tiff,pic.bmp | half 32px #FF8800 | jpg corner 64px white` (the transparent half became white, not black).
     - `imageActions` is `Copy Text (OCR), Convert to JPEG, Convert to TIFF, Convert to BMP, Resize to 50%`; `imageActions:jpg` has `Convert to PNG` instead of JPEG.
     - `ocr` is `en-US: BetterPalette 2026` (your language tag first), or `unavailable (no OCR language installed)`.
     - `ai:ollama` is `http://localhost:11434/api/chat [] {"model":"llama3.2","stream":true,"messages":[{"role":"system","content":"SYS"},{"role":"user","content":"hi"}]}`; `ai:openai` posts to `…/v1/chat/completions` with `[Authorization]`; `ai:anthropic` to `…/v1/messages` with `[x-api-key,anthropic-version]` and `"max_tokens":2048,"system":"SYS"`.
     - `ai:parse` is `Hel|lo|null| world|null|null`.
     - `askAi:notepad` is `Ask AI at N, web at N+1, section Use “notepad” with…, hint Visible`.
     - `actions:ai` is `<b>You</b>hello<b>AI</b>Hi <b>there</b>, run <code>ls</code>. | Send [↵], Copy Answer [Ctrl+↵], Paste Answer [Shift+↵], New Chat [Ctrl+N]`.
     - `secrets` is `roundtrip True, sealed True, removed True`.
3. **Startup:** launch it. Nothing flashes, and the tray icon appears. In Task Manager, note the memory while hidden.
4. **Opening:**
   - Ctrl+Space opens instantly, centred near the top of the monitor under the mouse, with the field focused.
   - On 22H2+ it has an acrylic background and rounded corners.
   - Esc clears (text and mode at once), then closes. Clicking elsewhere closes it, and the previous app gets focus back.
5. **Apps:**
   - Type an app name and press ↵: it launches.
   - A Store app (Calculator, Terminal) launches.
   - Ctrl+↵ shows it in Explorer, and Ctrl+K → Run as Administrator raises a UAC prompt.
   - Icons appear.
6. **Settings pages:** `bluetooth`, `display`, `default apps` and `control panel` open the right page.
7. **Bangs:** `!yt lofi` and `lofi yt!` search YouTube, and `!g` lists completions.
8. **Calculator:** `2*(3+4)` then ↵ copies 14 (HUD). Ctrl+↵ pastes it into Notepad.
9. **Conversion:** `100 usd` gives CAD once `%LOCALAPPDATA%\BetterPalette\ecb-rates.xml` exists. `5 km to mi` works offline.
10. **URLs and quicklinks:** `google.com` opens, and `ddg cats` searches DuckDuckGo.
11. **Emoji:** `e` + space enters emoji mode. `heart` ↵ pastes ❤️ into Notepad.
12. **Clipboard history:**
    - Copy some text, an image (Win+Shift+S) and files in Explorer.
    - Ctrl+Alt+V lists them with previews. ↵ pastes into the previous window, and Shift+↵ pastes plain text.
    - Ctrl+P pins, Ctrl+D deletes, and Tab filters.
    - Ctrl+Space Ctrl+Space also opens it. `cb` previews it, and `cb foo` searches it.
13. **Clipboard privacy:**
    - A password copied from 1Password, Bitwarden or KeePassXC is *not* recorded.
    - `Select-String -Path $env:LOCALAPPDATA\BetterPalette\clipboard.db -Pattern <a word you copied>` finds nothing.
14. **Keys:** Ctrl+1–9 runs that row. Ctrl+K opens the panel, and ↑↓ ↵ Esc work in it.
15. **System commands:**
    - `lock` locks the screen.
    - `empty recycle bin` shows Explorer's confirmation.
    - `restart` and `shut down` ask first. Cancel them.
16. **Settings:**
    - Record a new hotkey; it works at once.
    - Add a quicklink and an alias, and toggle bangs, settings and commands.
    - "Launch at login" writes `HKCU\…\Run\BetterPalette`.
    - `%APPDATA%\BetterPalette\settings.json` updates.
17. **Two monitors, mixed DPI:** the palette opens on the mouse's monitor at the right size. Dragging it is remembered.
18. **Robustness:**
    - `taskkill /f /im explorer.exe & start explorer`: the tray icon comes back.
    - Launching the exe again shows the palette instead of starting a second copy.
    - Alt+F4 on the palette only hides it.
19. **Latency:** it should feel instant. If typing lags, the next step is a custom-drawn results list (`OnRender`), as on the Mac.
20. **The Raycast 2 look:**
    - No line under the search field. Typing `notepad` shows a "Results" header over the first row and "Use “notepad” with…" over the web search.
    - Rows: the subtitle is the same size as the title, in grey, on the same line. The accessory ("Application") is grey on the right.
    - Footer: no bar or line. On the right, one pill with "Open ↵ | Actions Ctrl K"; in clipboard or emoji mode a pill on the left ("12 items"). The list's last row fades out above it.
    - `2*(3+4)`, `100 usd`, `5 km to mi`: the first row is a tall card, "2*(3+4)" → "14", with an arrow disc in the middle and grey label pills ("Expression", "Result"; "US Dollar", "Canadian Dollar · ECB …"). ↵ copies the answer.
21. **Action panel (Ctrl+K):**
    - It fades in at the bottom right, the selected item's title on top, one keycap per key (Ctrl, Shift, ↵…), and "Search for actions…" at the bottom under a line.
    - Typing filters it ("copy" leaves the Copy actions; "zzz" says "no matching actions"). Backspace edits the filter, Esc clears it, a second Esc closes the panel. The search field behind doesn't change.
    - ↑↓ and Ctrl+N / Ctrl+P move; ↵ runs; an action's own shortcut runs it from inside the panel.
    - Right-clicking a row selects it and opens the panel.
22. **Shortcuts from the list:** on an app, Ctrl+Shift+C copies its name and Ctrl+Shift+↵ asks to run it as administrator, without opening Ctrl+K. Ctrl+A/C/V/X/Z still edit the search text.
23. **Number hints:** hold Ctrl alone for a moment: Ctrl + 1…9 keycaps replace the accessories on the visible rows. Scroll down a few rows: Ctrl+1 runs the top *visible* row. Releasing Ctrl hides them. Ctrl+Space Ctrl+Space (the hotkey) shows no hints.
24. **Palette size:** Settings → General → Palette → Size. Compact is 760×480, Comfortable (default) 874×552, Large 988×624 at 100% display scaling. Everything scales: text, rows, icons (still sharp), the footer and Ctrl+K. The change applies without a restart.
25. **Esc and reopening:**
    - Type `cb git`, press Esc once: back to an empty root search. Esc again closes.
    - Type `notepad`, click elsewhere, reopen: `notepad` is back, selected, so typing replaces it. Enter `cb`, close, reopen: still in clipboard history.
    - With "Start fresh after: 1 minute", reopening after a minute is empty.
    - With "Esc closes it at once", Esc closes straight away, and reopening shows what you'd typed.
    - With "Close when clicking outside it" off, clicking another window leaves the palette up; the hotkey brings it back to the front.
26. **Clipboard history, the new parts:**
    - A segmented bar (All, Text, Link, Image, File, Color, then a Tab keycap) sits above the list. Clicking a segment filters; Tab, Shift+Tab and Ctrl+T cycle.
    - The preview is in a rounded frame; under it, "Information" lists Application, Type, Characters or Dimensions, Copied, with label left, value right and lines between.
    - Opened over Notepad, the first action reads "Paste to Notepad" (Store apps: their window title; Explorer: "File Explorer"). ↵ pastes there.
    - On a link, Ctrl+O opens it in the browser. On files, Ctrl+O opens them and Ctrl+Shift+O shows the first in Explorer. Ctrl+D deletes, Ctrl+P pins.
    - Image thumbnails appear as you scroll, not all at once.
27. **Colours:** `#ff8800` shows four rows (HEX, RGB, HSL, CSS variable) with an orange swatch; ↵ on RGB copies `rgb(255, 136, 0)`. `hsl(32, 100%, 50%)` gives the same HEX.
28. **Time zones:** `3pm paris in tokyo` is a card: "3:00 PM" (Paris · UTC+2) → "10:00 PM" (Tokyo · UTC+9 · +7h) in summer. `9:30 in london` converts from your zone. `paris vs tokyo` and `diff new york paris` compare now. `time in tokyo` shows the time there. A city you'd expect, such as `rome`, `madrid` or `vancouver`, works a few seconds after launch.
29. **Dates and discounts:** `days until 25 dec`, `today + 3 weeks`, `friday + 10 days`, `in 45 days`, `3 weeks ago`, `days until 25/12/2026` (with your date format) and `25% off 399` (299.25) are cards with the right answers. ↵ copies the answer.
30. **Quicklinks:**
    - Settings → Quicklinks → Choose Folder… makes a folder link (written with `~`). It's in root search by name, with the folder's own icon, and ↵ opens it in Explorer.
    - Choose File… on a document; Open With… picks e.g. `notepad.exe`; ↵ opens the document in Notepad.
    - A deep link such as `ms-settings:display` (no keyword) opens Settings → Display.
    - Tags `work, docs`: `#work` finds the link.
    - `ddg cats` still searches; a keyword link with `{argument}` but nothing typed puts `ddg ` in the field.
31. **Calculator and query history:**
    - `2*(3+4)` ↵, `100 usd` Ctrl+↵ (pastes), `days until 25 dec` ↵. Then `Calculator History`: the three answers, newest first, with the expression in grey and "now" on the right. Typing `usd` filters. ↵ copies one.
    - With the search empty, ↑ puts `days until 25 dec` back, ↑ again `100 usd`. Typing anything, then ↑, moves the selection as usual.
    - `%LOCALAPPDATA%\BetterPalette\calc-history.json` and `query-history.json` exist.
32. **Pins, favourites, Reset Ranking:**
    - Type `no`, select Notepad, Ctrl+K → "Pin to “no”". Typing `no` again puts Notepad first, even above a calculator answer. Ctrl+K → "Unpin from “no”" undoes it.
    - On any app, Ctrl+Shift+F: the empty search shows it under "Favorites", above "Recent", and it's gone from Recent. Ctrl+Shift+F again removes it.
    - Pick an app three times by typing `zz…`; Ctrl+K → Reset Ranking: the HUD says so, and it no longer comes first for that text; it's gone from Recent.
33. **Search Fonts:** `Search Fonts` lists every family, each drawn in its own font, with "N styles" on the right. The preview shows the name large, then Regular, Bold, Italic… sample lines. Typing `cons` leaves Consolas. ↵ copies "Consolas"; Ctrl+Shift+C copies `font-family: "Consolas";`. Opening it the first time shows "Loading fonts…" for a moment at most; typing stays instant.
34. **Caffeinate:** run it: the HUD says "Caffeinated", the row's accessory says "On", the tray menu has Caffeinate checked and the tray tooltip ends in "· Caffeinated". `powercfg /requests` lists BetterPalette under DISPLAY and SYSTEM. Run it again (or click it in the tray): all of that is gone.
35. **Quit All:** open Notepad (with unsaved text), Paint and Calculator. From Notepad, open the palette and run "Quit All Except Frontmost": Paint and Calculator close, Notepad stays. Run "Quit All Applications": Notepad asks to save (nothing is killed); Explorer windows, the taskbar and BetterPalette stay. An elevated window stays and the HUD mentions "refused".
36. **Auto Quit:** Ctrl+K on Paint → "Auto Quit After 30 Minutes Unused": Settings → General → Auto Quit lists Paint with "30 min"; set it to "5 min". Leave Paint open but in the background for 6 minutes: it closes (with unsaved changes, it asks instead, and asks again only 5 minutes later). Using it in between resets the wait. Remove clears the rule.
37. **Image conversion:** copy `photo.png` in Explorer, open clipboard history, Ctrl+K on it: Convert to JPEG writes `photo.jpg` next to it and selects it in Explorer; again gives `photo 2.jpg`; Resize to 50% gives `photo (50%).png` at half the size. A PNG with transparency becomes JPEG with a white background. The original is untouched.
38. **Double-tap:** Settings → General → Or double-tap → Ctrl Ctrl. Tapping Ctrl twice quickly opens the palette (and, on an empty search, a second double-tap opens the clipboard, like the hotkey). Ctrl+C, Ctrl+V, holding Ctrl, or AltGr chords never open it. Typing stays as fast as before (no lag in a game or a fast typist's burst). Back to Off: no hook (the palette no longer reacts).
39. **OCR:** take a screenshot of some text (Win+Shift+S). "Copy Text from Clipboard Image" copies its text (HUD "Copied N lines of text"); in clipboard history, Ctrl+K → "Copy Text (OCR)" on the image does the same; on a copied image *file* too. With no OCR language installed, the HUD explains how to add one. Task Manager: memory grows only after the first OCR (the WinRT assembly loads then).
40. **Ask AI:**
    - Settings → AI → Ollama (with `ollama serve` running and `llama3.2` pulled). Type `what is 2+2` and press Tab: the chat opens with "You" and "AI", and the answer streams in. ↵ with new text asks a follow-up in the same chat. Ctrl+↵ copies the answer, Shift+↵ pastes it into the app you came from, Ctrl+N clears the chat.
    - "Ask AI ⇥" shows at the right of the field while typing in root, only when a provider is set. `ai ` jumps into the chat; Esc goes back, and the chat is still there when you return.
    - "Ask AI “q”" sits just above the web search under "Use “q” with…".
    - OpenAI-compatible and Anthropic: paste a key in Settings → AI → Save. `settings.json` has no key; `secrets.dat` doesn't contain it in plain text. A wrong key shows `⚠ HTTP 401: …` in the chat.
    - With the provider Off, Tab does nothing extra, and `ai ` shows "AI is off. Pick a provider…".
41. **Snippets (not run by the agent that wrote them: no keystrokes were sent to the desktop):**
    - `sn ` lists "Today's date" and "Shrug" with a preview on the right. ↵ on Shrug pastes `¯\_(ツ)_/¯` into Notepad; Ctrl+↵ copies it.
    - Ctrl+P pins (it moves under "Pinned"), Ctrl+Shift+D duplicates, Ctrl+D asks "Delete …?" with Delete Snippet / Cancel, Ctrl+E opens Settings → Snippets with its editor. Tab cycles tags.
    - A snippet `Hi {argument name="who" default="Bob"}, {cursor}!` asks "Who" (Bob selected), pastes `Hi Bob, !` and leaves the caret before `!`.
    - `{selection}`: select a word in Notepad, open the palette, paste a snippet `[{selection}]`: `[word]` replaces it; clipboard history gets `[word]` (the pasted snippet, as on the Mac) but never `word` alone. In Windows Terminal, `{selection}` is empty and nothing is interrupted.
    - Settings → Snippets → Expand keywords as I type. In Notepad, `;date` becomes today's date; the clipboard (Win+V too) is unchanged afterwards. With "After a space or punctuation (kept)", `;date ` expands and keeps the space. In a classic Win32 password box or in KeePassXC, nothing expands. Typing stays as fast as before.
    - The same `snippets.json` on the Mac (copy it over, or restore a backup) lists the same snippets.
