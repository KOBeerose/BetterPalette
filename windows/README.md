# BetterPalette for Windows (M2)

The Windows shell: **WPF on .NET 10 LTS**, x64, over the same Rust core as the Mac app (`core/`, C ABI in `core/include/bp_core.h`, loaded as `bp_core.dll`). WPF rather than WinUI 3 follows SCOPE.md §10.4: it's what Raycast's Windows app and Flow Launcher use, and it's mature on .NET.

**Status (2026-10-03): runs on the PC.** First run, fixes and measurements on 2026-10-03: see [Testing on the PC](#testing-on-the-pc) and `PARITY.md` for what's left to port. Earlier notes: written and compiled on macOS only on 2026-10-01. The 2026-10-01 pass brought it up to the Mac's current UX where it ports: the Raycast 2 look, palette size, Esc and "reopen with the last search" behaviour, the clipboard filter bar and Information table, and colour, time-zone, date-maths and quicklink answers. A third pass the same day ported Calculator History, query history, query pins, favourites, Reset Ranking, Search Fonts, Caffeinate, Quit All, Auto Quit, image conversion, double-tap to open, OCR and Ask AI (basics). Everything that needs Windows (the window, hotkeys, clipboard, paste, icons, the look) is unverified until it's tried on the PC: see [the checklist](#pc-test-checklist).

## Build on the PC

You need:
- Windows 10 version 2004 (build 19041) or later: the project targets `net10.0-windows10.0.19041.0` for the WinRT OCR API.
- Rust, MSVC toolchain (the same as wintools' kanata: `rustup default 1.94.1-x86_64-pc-windows-msvc`). This also needs the Visual Studio Build Tools' C++ workload, for `link.exe`.
- The .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10` (.NET 8 LTS ends in November 2026).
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

**Self-test:** `dist\BetterPalette.exe --selftest out.json` builds every index, runs sample queries and writes the top results and the counts. It uses its own temp data folder, never touches your settings or clipboard, shows nothing on screen (no HUD), closes, moves or focuses no windows (Quit All and Switch Windows are only listed; window commands are checked on made-up frames) and makes no network request (Ask AI is checked on its wire format), then exits. It toggles Caffeinate on and off once.

### Why `Cargo.toml` still says `["staticlib", "rlib"]`

The task said to add `cdylib` there. I didn't, because it breaks the Mac build. With a cdylib, `cargo build` also writes `libbp_core.dylib` next to `libbp_core.a`, and `swiftc -L … -lbp_core` in `scripts/build-macos.sh` then links the dylib by its absolute build path. I checked this on this Mac with a scratch target dir (`otool -L` showed the dylib).

`build.ps1` chooses the crate type on the command line instead. That gives the same DLL with no change to `core/`.

## Testing on the PC

```powershell
.\windows	est.ps1              # core tests, build (warnings are errors), self-test assertions, perf budgets
.\windows	est.ps1 -SkipPerf    # without the on-screen perf run
```

- `--selftest out.json` checks everything headless; new features add named checks in `SelfTestChecks.cs`, reported under `checks`.
- `--perf out.json` opens the real palette (its own temp data folder), types queries through the search field and measures the UI thread: show, keystroke work (p50/p95/max, per phase), mode opening, and the private working set while hidden. Budgets in `test.ps1`: show p50 ≤ 30 ms, keystroke p95 ≤ 16 ms, mode open ≤ 40 ms, file rows arriving after a pause in typing p95 ≤ 25 ms, hidden ≤ 48 MB at start, ≤ 50 MB after searching and ≤ 55 MB after every mode (two seconds after hiding, and once after startup, one aggressive GC returns the session's garbage to Windows: ~65 → ~45 MB). `BP_PERF_MEMORY=1` turns `--perf` into the memory breakdown (see Memory pass below).
- `--snapshot-settings <dir>` renders every Settings page to a PNG off-screen.
- `--snapshot-onboarding <dir>` renders every page of the welcome tour to a PNG off-screen (`onboarding-0.png` … `onboarding-4.png`).
- With `BP_MANAGED_JSON=<file.json>` (the 13 policy keys as JSON), a test run (`--selftest`, the snapshots) uses that as its managed policy; test runs never read the real policy registry keys.
- `--snapshot <dir> [names]` renders the palette in a set of states (root, answers, Ctrl+K, Files, clipboard, emoji…) to PNGs from the cloaked window: nothing shows, nothing takes the focus.
- `--settings` opens Settings at startup.
- `--verify-live <out.json> [names,…]` runs the features `--selftest` only checks on fakes against this PC for real, as far as that's safe without a person (see [Live verification](#live-verification)). `--snapshot-onboarding <dir> light|dark` picks the theme, as `--snapshot-settings` does.

### Live verification

```powershell
.\windows\dist\BetterPalette.exe --verify-live out.json            # everything, about a minute
.\windows\dist\BetterPalette.exe --verify-live out.json menu,scripts   # only the checks whose names start so
```

`LiveChecks.cs` and `LiveChecks.Windows.cs`. The report is `{passed, failed, skipped, checks: [{name, ok, status, detail, ms}], needsHuman: […]}`; `detail` says what each check saw. It uses the per-run test data folder (never your settings or clipboard history) and the palette stays cloaked, but **windows do open for a few seconds each**: two helper windows of its own (`--live-helper`, `LiveHelper.cs`), 7-Zip's File Manager if installed, and Notepad.

What it does, and never does:
- **Never:** keys or clicks (`SendInput`), a display mode change, an uninstaller, a registry write, anything recycled outside a temp folder it made. It only ends processes it started, by process id. Text read from your screenshots is never written, only its length.
- **Menus:** a classic menu bar and a WPF menu in its own helper windows, read through `MenuItems.Load` and run (the helper's Edit › Ping writes a marker file); 7-Zip's real menu bar, read-only; Windows 11 Notepad's menus through UI Automation, then View › Status bar run twice (so it ends as it was). Each reports timing, whether the foreground window changed and whether a menu was left open.
- **Notepad** is started on a temp file of ours and only when no Notepad is running (its window may restore your earlier tabs: they're left alone, ours is closed by its tab's close button). The selection is made with `TextPattern.Select` and read through `SelectionReader`'s UI Automation path; the window is captured with `PrintWindow` (`<out>.notepad.png`).
- **Screenshots:** the real folder, thumbnails, OCR of the newest three, date words, and 8 s of the background reader with the UI thread's worst wait.
- **Apps and Uninstall:** every Start Menu app against the real Uninstall keys (which entry, what would run, leftovers with sizes; nothing run), shortcuts that share an exe, and the Recycle Bin on a throwaway folder in `%TEMP%` (two small items named "BetterPalette live check … (safe to delete)" stay in the bin each run).
- **Displays** (`CDS_TEST` only), **app stats** against `Process`, **one favicon** from `https://github.com/favicon.ico` (the only request besides svgl's own), **script commands** (.ps1, .cmd, .py, .sh for real: arguments, exit codes, a 3 s time limit, a script that leaves a program running), **import** into the test settings, the real **policy keys** and the ADMX/ADML pair, the **betterpalette://** registration, the welcome tour in light and dark, `--sandbox-probe` and `--ext-test svgl/index`.

**First run (2026-10-05): 35 pass, 1 skipped (Explorer's selection needs a person).** What it found, all fixed:
- **Windows 11 Notepad's menus couldn't be read** ("Notepad.exe isn't answering"): WinUI 3 hosts an open menu in a "Pop-upHost" child of the app's window, not in a desktop popup. `MenuItems` now finds those (36 commands in about 1 s), and tells a submenu's popup from its parent's.
- **WPF apps' menus weren't found**: WPF's `Menu` says it's a Menu, not a MenuBar. Reading them activates the app (WPF's menu mode), so the palette no longer hides on that blur and takes the focus back when the read ends. WPF gives UI Automation no shortcuts for its items.
- **"Notepad.exe"** as an app's name ("Reading Notepad.exe's menus…"): the Store Notepad's file description is its file name.
- **Search Screenshots could freeze the palette for 6-11 s on a busy PC** and read nothing: the OCR thread ran at the lowest priority, got no CPU, and stalled the UI thread with it (0 pictures in 8 s; now 100-155, the UI thread never waiting more than 50 ms). The same for clipboard images.
- **"saturday" found no screenshots** where the region's long date has no weekday (en-CA, en-GB).
- **A script that starts a program and leaves it running** (`start "" app.exe`) reported only when that program quit: the wait was for the output pipes, which the program inherits.
- **Uninstall picked the launcher's entry for its products** (League of Legends → Riot Client's uninstaller): the same exe and uninstaller; the name now decides between entries with a path match.
- **22 apps were missing from search**: Start Menu shortcuts were deduplicated by target alone, so shortcuts to one program with different arguments (browser web apps, a launcher's games, `cmd.exe` consoles) hid each other. 249 → 271 apps here.
- **Looks:** an empty tile in the emoji grid (emoji newer than this PC's Segoe UI Emoji: the build now notes them and they're left out, 10 here), the About page's icon stretched from its 16 px picture, and AI command glyphs that went white on white after a theme switch.

**First PC measurements (2026-10-03, Intel iGPU, 150% scaling):** the original ListBox rebuilt a ~25-element template per row on every keystroke: 34 ms p50 / 100 ms p95. The custom-drawn `ResultsList` (as on the Mac) brought that to 6 ms / 11 ms, and showing the palette from 69 to 20 ms. Software rendering (`windowsGpuRendering` off, the default) cut the hidden private working set from about 106 MB to 63–76 MB: the GPU driver's private allocations go away, and the palette is drawn as fast.

**Memory pass (2026-10-05), medians of the perf runs on the first PC.** Before → after: hidden at start ~56 → 42.5 MB, after searching 52.2 → 43.2 MB, after every mode 59.9 → 48.6 MB; keystroke work p50 5.6 → 3.5 ms, p95 9.7 → 7.6 ms; opening `e` 21–84 → 12 ms. Step by step:
- *Where it goes:* `BP_PERF_MEMORY=1 BetterPalette.exe --perf out.json` hides, trims and measures after start, after typing and after each mode, with a map of the private resident memory by owner (GC heap, process heap, each module, each large allocation) and the assemblies each step loaded. After a session the GC heap is only 6–9 MB; most of the rest is native (process heap, WPF's buffers) and JIT'd code.
- *Tiered PGO off* (`TieredPGO` false in the project): its instrumented tier re-JITs the hot ReadyToRun methods and keeps profiles. Hidden after typing 53 → 48.5 MB, after every mode 59.3 → 51.8 MB; keystroke p95 7.8 → 6.0 ms (A/B on the same build with `DOTNET_TieredPGO`). Tiered compilation off saved ~4 MB more but slowed keystrokes (p95 11–15 ms) and opening Clipboard History (21–24 ms).
- *Trim after startup:* the trim-on-hide also runs once the typing warm-up ends, so the app is trimmed before its first show: hidden right after start 56 → 45 MB (`hiddenAtStartMB`, new in the report).
- *No `dynamic` in `FileSearch`:* ADO is called through `Type.InvokeMember` (IDispatch). The C# binder loaded Microsoft.CSharp and System.Linq.Expressions and compiled call sites on the first root file search: a burst of allocations (GCs suspend the UI thread too) and code that stayed.
- *ADO's objects released at once:* the perf run never paused while typing, so root file search never answered in it. It now waits after each query (`keystroke:late`: the longest UI-thread operation while file rows arrive, p95 7–8 ms), and that showed the hidden app 6–10 MB larger after the modes (58.5–62.4 MB). The `Fields`/`Field` wrappers of each query kept the provider's rowset alive until the GC finalised them; `FileSearch` now releases them (and the recordset) when the query ends: after every mode 52.6 MB, after typing 45.5, the same as with root file search off.
- *Segment heap* (`heapType` in `app.manifest`, Windows 10 2004+): the native heaps (WPF, DirectWrite, the JIT's working memory, the Rust core) give freed memory back instead of keeping it committed. Hidden at start 44.8 → 42.5 MB, after typing ~46 → 43.2, after every mode 52.4 → 48.6 MB (three runs each); keystrokes unchanged.
- *New in the report:* `keystroke:late` (above), `keystroke:gc` (collections and time paused while typing: 4 gen0, no gen2, 9–14 ms), and for a slow keystroke or mode open the longest stretch between two things the UI thread picked up, with the window message before it: the remaining 20–40 ms outliers ("no", the first keystrokes; `cb` once in a few runs) sit inside WPF's `MilChannelNotify` handling (the render thread's frame notifications), not in our code.
- *The typing hitch:* the slowest keystrokes were the first ones after opening ("b", "!": 15–42 ms, always with a GC), while the empty search's Recent Files were re-read on a background thread: a FileInfo for each of the folder's links (1,038 here), a sort, 60 shell links, and the GC that followed suspended the UI thread mid-layout. The re-read now waits until the empty search has stayed on screen for 0.7 s, hiding re-reads instead (the list shown on opening is the one from the end of the last session), and the read keeps only the newest 60 links as it enumerates (no FileInfo, no sort). "b" left `keystroke:slowest`; keystroke max 21.8–42 → 15.5–32.8 ms (the rest: the first keystroke after opening, `n`, and WPF's frame notifications). No gen2 GC while typing any more (the `dynamic` binder and PGO were the allocation bursts behind the original 88 ms with a gen-2 GC).
- *Opening `cb` and `e`:* `cb` is bimodal, 3–8 ms or 25–31 ms; the work (change and layout) is 4–6 ms either way, and the slow ones are a 15–21 ms stretch inside WPF's `MilChannelNotify` handling, i.e. the render pass waiting for the render thread's previous frame (frame pacing), not our code. `e` went from 21–84 ms (with PGO's re-JIT and GCs) to 11–15 ms, with frame-pacing outliers at 32–36 ms; its work is building ~1,900 rows (4–6 ms) and laying out the tile grid (7–9 ms), left to the grid-view work in `ResultsList.Tiles.cs`. Removing the list's fade (`OpacityMask`, which makes software rendering draw the list into a layer) was measured: no clear gain, kept.
- Measured and not kept: closing the ADO connection on hide (no difference once its objects are released), `HeapCompact` on the native heaps after the GC and a second GC after the finalizers (the working set didn't move), a smaller gen0 budget (more memory, not less), a higher tiering call-count threshold (`DOTNET_TC_CallCountThreshold` 256: nothing; 1024: −2.5 MB but keystroke p50 +1 ms). The census in `BP_PERF_MEMORY` (each cache emptied in turn) found no managed cache worth trimming: the FormattedText cache, icons, the emoji pack index and the emoji list are each under 0.2 MB of GC heap.

## Settings window

A native Windows 11 window, in the style of PowerToys Settings: Mica under a custom title bar with the system's caption buttons, a navigation pane with "Find a setting" (Ctrl+F), and pages of setting cards with toggle switches. It uses WPF's own Fluent theme (`ThemeMode="System"`, .NET 9+; no packages), so light and dark mode and the accent colour follow Windows. The palette keeps its own dark look. Files: `SettingsWindow.xaml(.cs)`, `SettingsTheme.xaml` (cards, toggle switch, navigation items), `SettingsControls.cs`, `QuicklinkDialog.cs`.

## One settings.json for both OSes

The Mac resets a settings file it can't decode, so Windows never writes a key in a shape the Mac doesn't expect:
- Hotkeys are Carbon `{keyCode, modifiers}` objects on the Mac and strings here, so Windows keeps its own in `windowsHotkey` and `windowsClipboardHotkey` and leaves `hotkey`/`clipboardHotkey` alone.
- Windows-only keys start with `windows` (`windowsTranslucency`, `windowsGpuRendering`). The tray icon uses the Mac's `showMenuBarIcon`.
- Quicklink ids are upper-case UUIDs, as Swift writes them, so aliases and favourites match across OSes.
- `clipboardIgnoredApps` may hold Mac bundle ids: they're ignored here, and the built-in password managers always apply.
- System command ids are the Mac's (`sys:logout`, `sys:opentrash`). Files from older Windows builds are migrated on load.
- Both builds keep keys they don't know. Windows through `[JsonExtensionData]`; the Mac (2026-10-07, `macos/Sources/SettingsPassthrough.swift`) re-reads the file on every save and keeps every key, and every field inside quicklinks, AI commands, agents, MCP servers, layouts and snippets (matched by id), that it didn't write. `scripts/test.sh` runs a file written by this build's own `SettingsData` (`scripts/fixtures/settings-windows.json`) through a Mac save and fails if anything is lost.

## Compile check on macOS

```bash
bash dotnet-install.sh --channel 8.0 --install-dir ~/.dotnet --no-path      # once (Microsoft's script)
DOTNET_CLI_TELEMETRY_OPTOUT=1 ~/.dotnet/dotnet build windows/BetterPalette.Windows -c Release
(cd core && cargo check --release --target x86_64-pc-windows-msvc && cargo test --release)
```

The project sets `EnableWindowsTargeting`, so the Windows Desktop reference pack restores on macOS. `TreatWarningsAsErrors` is on, and the build has 0 warnings.

The target framework is `net10.0-windows10.0.19041.0`, a Windows SDK TFM: it brings the WinRT projections (`Windows.Media.Ocr`, `Windows.Graphics.Imaging`) with no NuGet package, and puts `Microsoft.Windows.SDK.NET.dll` (about 25 MB) and `WinRT.Runtime.dll` next to the exe. Only `Ocr.cs` names a WinRT type, so that assembly loads the first time OCR runs, never at startup; it's left out of ReadyToRun (`PublishReadyToRunExclude`).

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
| `Extensions/`, `PaletteWindow.Extensions.cs`, `SettingsWindow.Extensions.cs`, `PaletteWindow.Store.cs`, `StoreWindow.cs`, `SettingsWindow.Store.cs`, `Native/FileOpenDialog.cs`, `install-extension.ps1` | Raycast extensions: the Node host and its AppContainer sandbox, the view model, icons and markdown, the palette's Extension mode, the Store (palette mode, window, update checks), Settings → Raycast Extensions, the file picker, and the installer. See [Raycast extensions](#raycast-extensions). Mirrors `macos/Sources/Extensions/`. |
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
| `Answers/` | Pure logic, no WPF: `ColorFormats.cs`, `WorldClock.cs` (time zones), `DateMath.cs` (dates and discounts) and `AnswerCards.cs` (the two-half card data). Ports of the Swift files of the same names. |
| `Settings.cs`, `SettingsWindow.xaml(.cs)` | `settings.json` and the settings window (General, Palette, Clipboard, Quicklinks, Snippets, Keywords, AI, About). |
| `SystemCommands.cs` | The Mac's system commands with its `sys:` ids: session, media keys, volume and microphone, Show Desktop, dark mode, hidden files, Quit All; the `volume 40` answer. |
| `Native/Audio.cs` | Core Audio's `IAudioEndpointVolume`, hand-declared `[ComImport]`: default speakers and microphone. |
| `ScreenTools.cs` | Pick Color (per-monitor overlay over a `BitBlt` capture, with a loupe) and Copy Text from Screen (`ms-screenclip:` → the clipboard → OCR). |
| `ClipDialogs.cs` | Edit… and Rename… for clipboard items (small Fluent windows). |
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
| Clipboard: Ctrl+E / Ctrl+R / Ctrl+Shift+C | Edit… (text, links, colours) / Rename… / Copy Text (the text in an image). The Mac's ⌘E, ⌘R, ⌘⇧C |
| Clipboard: Ctrl+Shift+↵ / Alt+↵ | Add to (or remove from) the paste stack / paste the stack, one item per line. The Mac's ⌘⇧↵ and ⌥↵ |
| Ctrl+, / Ctrl+W | Settings / close |
| Ctrl+M | Explorer's context menu for the app or file selected (Open with, Send to, Properties…), then its Ctrl+K actions (the Mac's ⌘M) |
| ↑ on an empty search | Past searches (the last 50), newest first; ↑ again goes further back |
| Ctrl+Shift+F | Add to (or remove from) Favorites: pinned to the empty search |
| Tab with text in root | When nothing else claims it: asks AI ("Ask AI ⇥" shows on the right of the field) |
| Ask AI: ↵ / Ctrl+↵ / Shift+↵ / Ctrl+N | Send / copy the answer / paste it (after an AI command: Replace Selection) / new chat. ↑↓ and PgUp PgDn scroll the conversation |
| Ask AI, a tool call waiting: ↵ / Ctrl+↵ / Esc | Allow / always allow that tool / deny (the Mac's ↵, ⌘↵, Esc) |
| Double-tap Ctrl, Alt or Shift | Opens the palette, like the hotkey (Settings → General; off by default) |
| Snippets: ↵ / Ctrl+↵ / Ctrl+P / Ctrl+E / Ctrl+Shift+D / Ctrl+N / Ctrl+D / Tab | Paste / copy / pin / edit / duplicate / create / delete (asks first) / filter by tag. See "Snippets" below for how these map from the Mac |
| Clipboard: Ctrl+S | Save as Snippet (the Mac's ⌘S) |

**What you can type:** the same as on the Mac (README.md): app names, Settings pages (`bluetooth`, `display`, `control panel`), `!yt lofi`, `2*(3+4)`, `100 usd`, `5 km to mi`, `google.com`, `ddg cats`, `cb …`, `e …`, `ai …`/`ask …`. An empty search shows the date and time, favourites, recents and commands.

**Files** (`f report`, `find …`, "Search Files", or the "Search Files for “q”" row under "Use “q” with…"): Windows Search, the index Explorer uses, queried through the in-box ADO provider (no package). Names match by word start, then anywhere in the name when that finds few; Tab switches to searching inside files. Typing `~\`, `C:\` or `\server\share\` (also in root search) browses that folder, folders first; Tab steps into the selected one. The preview shows Explorer's thumbnail, Kind, Size, Modified and Where. ↵ opens, Ctrl+↵ shows in Explorer, Shift+↵ copies the path; Ctrl+K also has Copy Name, Copy File (paste it in Explorer) and Open With…. AppData, node_modules, dot folders and build output are left out.

**Brand Icons** (`logo github`, `brand …`, `icons …`, "Search Brand Icons"): the 3,464 simple-icons logos (CC0; logos are their owners' trademarks), packed by `build.ps1` from `.examples\simple-icons` into `data\logos.json` + `logos.svgpack` and memory-mapped on first use. A grid of logo tiles, 6 a line, with the name under each, in the look of the Mac's svgl grid; the footer has the count and the selected logo's colour and slug. ← → ↑ ↓ move in two dimensions, PgUp / PgDn three lines; typing filters the grid. ↵ copies the SVG, Ctrl+↵ a 512 px PNG, Shift+↵ pastes the SVG; Ctrl+K also copies the brand colour. Very dark logos are drawn light so they show on the dark palette. (The Mac still shows a list with a preview pane.)

**Emoji grid** (`e` and a space, "Search Emoji"), as on the Mac: 8 tiles per row, Recently Used first, then every emoji under its Unicode group (Smileys & Emotion … Flags); searching shows the matches under "Results". Arrows move in two dimensions, the selected tile is ringed, and its name is in the footer. Emoji are in colour: `build.ps1` draws each one from Segoe UI Emoji's colour layers into `data\emoji.pngpack` (80 px PNGs, about 3.7 MB), so at run time a tile is one small PNG decode and the colour font is never loaded.

**Commands, aliases and hotkeys:** Ctrl+K on a result → **Set Alias…** asks in the search field (↵ saves, empty removes); **Set Hotkey…** opens Settings → Keywords & Aliases on that command, where every command has an alias box and a hotkey recorder (Backspace clears). A command's hotkey runs it from anywhere (modes open the palette in that mode). They're saved as `windowsCommandHotkeys` (the Mac's `commandHotkeys` are Carbon key codes). **Hide from Search** on an app leaves it out (`hiddenApps`, the Mac's key; Settings → General → Hidden apps brings it back). **Keyboard Shortcuts** lists the palette's keys. Alt+↑/↓ jump between sections; Shift+Tab puts the selected title in the search. "Open on the screen you're working on" (`showOnActiveScreen`) uses the monitor of the window in front.

**Deep links:** `betterpalette://open`, `search?q=…`, `mode/<clipboard|emoji|logos|files|ai|fonts|shortcuts…>`, `run?action=<id>` (any command's action, e.g. `sys:lock`) and `settings[/general|palette|clipboard|quicklinks|keywords|ai|about]`, as on the Mac. The scheme is registered for your account (HKCU\Software\Classesetterpalette) each launch, pointing at the running exe; a link starts a second copy that hands it over and quits.

**Remote desktops and VMs:** while Remote Desktop, Windows App, Hyper-V, VMware, VirtualBox, Parsec, TeamViewer, AnyDesk, RustDesk, VNC or Citrix is the app in front, the hotkeys and double-tap step aside so the keys reach it (`inhibitApps`, the Mac's key: add more process names). The tray tooltip says so.

**Tray:** Recent Copies lists the last six text items; choosing one copies it again.

**Commands and modes added in round 3:**
- **Calculator History:** answers you copied or pasted (calculator, conversions, date and time-zone cards), last 100, searchable; ↵ copies one.
- **Search Fonts:** every installed family, each name drawn in its own font, with a preview of its styles on the right. ↵ copies the name; Ctrl+Shift+C copies `font-family: "…";`; "Open Fonts Settings".
- **Caffeinate:** keeps the PC and its display awake until you run it again. The row says "On" while it's on, and the tray menu has it with a checkmark.
- **Quit All Applications / Quit All Except Frontmost:** sends every app's main windows `WM_CLOSE`, the X button's message, so unsaved work still asks; nothing is killed. Explorer and the shell are left alone. "Frontmost" is the app you opened the palette over.
- **Copy Text from Clipboard Image:** OCR on the image on the clipboard; the text is copied.
- **Ask AI:** a chat with your provider (Settings → AI). Also `ai `/`ask `, Tab on any search, or the "Ask AI “q”" row above the web search.
- **Ctrl+K on a result:** "Pin to “q”" (typing exactly that search puts it first), "Add to Favorites", "Reset Ranking" (forgets how often and for which searches you picked it), "Remove from Recents" on the empty search, and on apps "Auto Quit After 30 Minutes Unused".
- **Ctrl+K on images** (a copied image, copied image files, a quicklink to an image file): "Copy Text (OCR)"; on files also "Convert to PNG / JPEG / TIFF / BMP" and "Resize to 50%", written next to the original as `pic.jpg`, then `pic 2.jpg` (never overwritten), and shown in Explorer.

**Window management** (Settings → Window Management):
- **Switch Windows** (`win` and a space): every app window, as Alt+Tab lists them, with its app's icon. The current virtual desktop's windows come first (front to back), then minimized ones, then those on other desktops, each group under its own header. Search by title or app name: every word must match one of them. The list loads in the background; the last one shows at once on the next open.
- **Running Applications** (`ra`, `running` or `quit` and a space): every app with a window, by name. "Active" marks the one you opened the palette over, "Kept by Quit All" the ones Quit All leaves running.
- **Window commands** (off by default, as on the Mac): Left/Right/Top/Bottom Half (run again: ½ → ⅓ → ⅔), Maximize, Almost Maximize, Center, the thirds, two-thirds and quarters, Center Half, Reasonable Size, Next/Previous Display, Restore and Toggle Fullscreen, plus your custom layouts. They act on the window you opened the palette over, inside the monitor's work area (the taskbar stays clear), on the frame you see (the invisible resize borders don't count), with the gap you chose. A minimized or maximized window is restored first. Toggle Fullscreen is Windows' maximize.

| Keys | Switch Windows | Running Applications |
|---|---|---|
| ↵ | Switch to the window (restored if minimized; Windows moves to its desktop) | Switch to the app's front window |
| Ctrl+↵ | Minimize, or restore | Quit (`WM_CLOSE` to its windows: unsaved work still asks) |
| Shift+↵ | Maximize, or restore down (the Mac's Toggle Fullscreen) | Minimize its windows, or restore them (the Mac's Hide) |
| Ctrl+Shift+W | Close the window (Ctrl+W still closes the palette, as ⌘W does on the Mac) | |
| Ctrl+Q | Quit the app | |
| Ctrl+Shift+C | Copy the title | |
| Ctrl+K only | Force Quit the app… (asks first, then ends its processes) | Force Quit…, Keep Running on Quit All |

Closing, minimizing and quitting keep the palette open on the updated list. Windows has no Hide (⌘H), so it isn't offered.

**System commands** (2026-10-03), with the Mac's `sys:` ids, so aliases and favourites carry across (only Eject All Disks is Mac-only):
- **Media:** Play / Pause, Next Track, Previous Track press the keyboard's media keys (`SendInput` `VK_MEDIA_*`), so they drive whatever is playing.
- **Sound:** Volume Up / Down (in sixteenths, as on the Mac, unmuting first), Toggle Mute, Set Volume to 0/25/50/75/100%, Toggle Microphone Mute (the default microphone, and the default communications one with it). `volume 40`, `vol 40%` and `set volume to 40` give a "Set Volume to 40%" row. Core Audio's `IAudioEndpointVolume`, no prompt.
- **Desktop:** Show Desktop (the taskbar's own toggle, `Shell.Application.ToggleDesktop`; run it again to bring the windows back), Minimize All Apps Except Frontmost and Restore Minimized Apps (the Mac's Hide Others / Unhide All; Restore brings back only what it minimized), Turn Off Displays (`SC_MONITORPOWER`), Start Screen Saver (the one chosen in Settings).
- **Toggles:** Toggle Dark Mode writes `AppsUseLightTheme` and `SystemUsesLightTheme` and broadcasts `ImmersiveColorSet`, as Settings does. Toggle Hidden Files in Explorer flips `Advanced\Hidden` and refreshes open Explorer windows and the desktop.
- **Quit All** leaves the apps in Settings → General → "Quit All Applications leaves these running" (`quitExcludedApps`) alone.

**Screen tools** (2026-10-03):
- **Copy Text from Screen** (`cmd:ocr-screen`) opens the Snipping Tool's area capture (`ms-screenclip:`). The area it copies is read by OCR and its text copied (HUD "Copied N lines of text"); the screenshot itself is kept out of clipboard history, as on the Mac (whose capture never reaches the pasteboard). Esc in the Snipping Tool sends no signal, so the wait just ends after 60 s, silently.
- **Pick Color** (`cmd:pick-color`): every monitor shows a frozen capture of itself with a loupe (15 × 15 pixels, the HEX under it) that follows the pointer. Click (or ↵) picks, Esc or a right-click cancels, arrow keys nudge the pointer one pixel. The HEX is copied and the palette opens on it, so RGB, HSL and the CSS variable are one ↵ away.

**AI beyond the chat** (2026-10-03, the Mac's; Settings → AI):
- **Search Selection** (`cmd:selection`): the text selected in the app you were in becomes the search; files selected in Explorer become file rows. The palette steps aside, the app gets the focus back, and UI Automation reads its selection (`TextPattern`, no side effects); apps without one get a Ctrl+C round trip with the clipboard put back and nothing recorded. Never Ctrl+C in terminals (UI Automation still works there, e.g. Windows Terminal) or password fields. `{selection}` in snippets and quicklinks uses the same reader.
- **AI commands** (`aiCommands`, `aicmd:<ID>` root commands, the Mac's eight defaults): select text, type the command's name; the prompt gets the selection after `---` (or where `{selection}` is) and the answer streams into the chat. Shift+↵ is **Replace Selection**, Ctrl+↵ copies. Edit, add or restore them in Settings → AI.
- **Agents** (`agents`, `agent:<ID>`): a chat with its own instructions and model, and switches for skills and MCP tools. Plain Ask AI (`cmd:ai`, `ai `, Tab) leaves the agent.
- **Ask AI About Front Window / Screen Area / Screen** (`cmd:ai-window`, `cmd:ai-area`, `cmd:ai-screen`): the window you were in (`PrintWindow`, its visible frame), an area (the Snipping Tool, as Copy Text from Screen) or that window's monitor, as a PNG at most 1568 px on its long side; it goes with your next question as an image part (Anthropic, OpenAI-compatible, Ollama vision models). Nothing is saved or recorded.
- **Translation card:** `good morning in french`, `translate merci to english`, `tr hola into german` (any language name in English, yours or its own). Your AI provider translates (Windows has no in-box API); with AI off there's no card. ↵ copies.
- **MCP tools** (`mcpServers`, `mcpConfirm`, `mcpAlwaysAllow`): stdio servers you configure (or import from `%APPDATA%\Claude\claude_desktop_config.json`, read only), started the first time Ask AI needs them, without a window, and stopped on quit. `npx`/`uvx` are found on PATH (`.cmd` files run through `cmd.exe`). Environment values are in `secrets.dat`, never `settings.json`. Each tool call asks first (see the keys above) unless always allowed. Settings shows each server's state and tools (Connect starts it).
- **Skills** (`skillFolders`, `disabledSkills`): folders of `SKILL.md`; the Mac's defaults (`~/.claude/skills`, `~/.config/agents/skills`, `~/.agents/skills`, `~/.config/raycast/skills`) are read under `%USERPROFILE%`. The model sees names and descriptions and loads one with `load_skill` when it needs it.
- **About you and memory** (`aiProfile`, `aiMemory`): the profile goes with each chat; with memory on, "remember that …" saves a fact (the `remember` tool) to `ai-memory.json`, readable by your account only (protected ACL), listed and deletable in Settings.
- With MCP servers, skills or memory, answers come in one piece (the tool loop isn't streamed), as on the Mac.

**Desktop** (2026-10-03, PARITY items 16–20), the Mac's features with its ids and keys:
- **Search Menu Items** (`m` or `menu` and a space, `cmd:menu`): every enabled command in the menu bar of the window you opened the palette over, with its shortcut on the right and its menu as the subtitle. Search by title or menu ("export pdf"). ↵ runs it; Ctrl+Shift+P pins it (the Mac's ⌘⇧P) to the top, under "Pinned", and to the empty search while that app is in front (under the app's name, at most six); Ctrl+K also copies its path. Classic menu bars (Notepad++, Paint, 7-Zip, older apps) are read straight from the menu handle (`GetMenu`/`GetMenuItemInfo`: no message is sent to the app, nothing opens) and run by posting the item's `WM_COMMAND`. Apps that draw their own menu bar (WinUI, WPF, Electron, Qt) are read through UI Automation (`System.Windows.Automation`, part of the WPF framework): their submenus only exist while open, so each menu opens for a moment while it's read, and ↵ opens the path again and invokes the item. Both run off the UI thread with a 4 s timeout ("X isn't answering").
- **Search Screenshots** (`cmd:screenshots`): the pictures in Windows' Screenshots folder (`FOLDERID_Screenshots`, where Win+PrtScn and the Snipping Tool save; 400 newest), searchable by name, by the text in them and by date written out ("october", "saturday"), as on the Mac. The text is read with OCR on one lowest-priority thread, newest first, and kept in memory for this run only (never written to disk). A grid of thumbnails, 4 a line at 16:10, with the name and when under each (see [Grids](#grids-brand-icons-and-screenshots-2026-10-05)); the footer says how many and whether the selected one has text. Ctrl+K → Copy Text in Screenshot.
- **Change Display Resolution** (`cmd:displays`): one row per resolution of each monitor (by its own name, from DisplayConfig), at its highest refresh rate, the current one marked and the largest one "native". ↵ tests the mode, sets it (`ChangeDisplaySettingsEx` with `CDS_UPDATEREGISTRY`), then asks "Keep these display settings?" and puts the old ones back after 15 seconds without an answer (Windows' own rule; the Mac has no prompt). Ctrl+S saves every monitor's resolution as a named preset (asked in the field), ↵ on a preset sets them all at once, Ctrl+D deletes it.
- **Uninstall** (Ctrl+K → "Uninstall <app>…" on an app): finds the app's entry under the registry's Uninstall keys (HKLM, WOW6432Node, HKCU: by install folder, icon, uninstaller next to the exe, then name) and lists "Run <app>'s Uninstaller…" (asks first, then starts the app's own `UninstallString`; MSI entries run `msiexec /X{product}`), then its leftovers (folders named after the app or `publisher\app` in AppData, LocalAppData and ProgramData) with sizes, checked, as the Mac's ~/Library list. ↵ on one includes or leaves it out; "Move N Leftovers to the Recycle Bin…" asks first and recycles them through `IFileOperation` (`FOFX_RECYCLEONDELETE`, and Windows warns if something can't be recycled). BetterPalette never deletes anything outright. A folder holding the uninstaller starts unchecked (run the uninstaller first). Once the uninstaller has started, the empty search offers "Move <app>'s Leftovers to the Recycle Bin…" (under "Uninstall") until they're recycled, since the app itself leaves search. Store apps open Settings → Apps → Installed apps. Windows' own programs and BetterPalette aren't offered.
- **CPU and memory pills** (`appStats`, on by default as on the Mac; Settings → Palette): "CPU 1.2%" "Mem 312 MB" on app rows and in Running Applications, sampled once a second only while the palette is open (on the thread pool: `K32EnumProcesses`, then `GetProcessTimes` and `K32GetProcessMemoryInfo` per process). Every process with the app's exe counts together (browsers' and Electron's helpers); memory is the private working set, Task Manager's "Memory"; CPU is the share of one core, so it can pass 100%. They update in place.
- **Drag and drop:** drag an app or file row out of the palette into Explorer, a mail or a chat (a file drop; clipboard rows aren't draggable, as on the Mac). Drop files on the palette: they're listed as file results with their actions and Ctrl+M ("Dropped File" / "N Files").

**Clipboard extras** (2026-10-03), the Mac's: **Edit…** (Ctrl+E) on text, links and colours opens the full text in a small editor (Ctrl+↵ saves); **Rename…** (Ctrl+R) gives an item a name, shown instead of the content and searchable; the **paste stack** (Ctrl+Shift+↵ adds, Alt+↵ pastes them all, one per line; rows say "Stack 1", "Stack 2"); and **text in images**: each copied image is read by OCR on a lowest-priority background thread (5 s after launch for older ones), so searching finds screenshots by their text, Ctrl+Shift+C copies it, and Shift+↵ pastes it ("Paste Text in Image"). OCR runs on this PC only.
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
- **`{selection}`** is read from the app the palette was opened over with UI Automation, else a Ctrl+C round trip (see "AI beyond the chat"). While expanding a typed keyword nothing is read.
- **Expand keywords as I type** (Settings → Snippets, off by default): type `;date` in any app and it's replaced. A low-level keyboard hook on its own thread while it's on (like double-tap), turning keys into characters with `ToUnicodeEx` (without disturbing dead keys); it keeps only the longest keyword plus two characters, in memory. Return, Tab, Esc, arrows, Home/End/PgUp/PgDn, clicks and switching windows end the word. The keyword is deleted with Backspaces, the text pasted through the clipboard marked so neither BetterPalette's history, Win+V, the cloud clipboard nor other clipboard managers record it, and the previous clipboard (text, rich text, HTML, files or an image) is put back. Options: Expand (immediately / after a space or punctuation, kept or removed), Expand inside words, Delay before pasting, Don't expand in (process names; the Mac's bundle ids are kept and ignored; password managers always apply). Never in BetterPalette itself or a classic password box (`ES_PASSWORD`).

**Script commands** (as on the Mac, `docs/manual/extensions/script-commands.md`): any script in `%APPDATA%\BetterPalette\scripts` (Settings → Keywords & Aliases → Script commands: Open folder, Change…, Default; the Mac's `scriptsDirectory`) with Raycast's `@raycast.*` header comments in its first 40 lines is a root command. The first time the folder is empty, `hello.ps1` ("Say Hello") is put there. Reload BetterPalette after adding one.
- **Interpreters** (Windows has no executable bit, so the extension decides): `.ps1` Windows PowerShell (`-NoProfile -ExecutionPolicy Bypass -File`; pwsh when the first lines name it), `.py` the `py` launcher or `python`, `.cmd`/`.bat` cmd, `.js` node, `.sh` Git for Windows' bash (never WSL's `bash.exe`). A missing interpreter is said when you run it. Any comment style works (`#`, `//`, `REM`, `::`).
- **Headers:** `title` (required), `mode` (`silent`, `compact`, `fullOutput`, `inline`), `packageName`, `icon` (an emoji, or an image file next to the script; never a URL), `argument1`…`3` (`text`, `password`, `dropdown` with `data: [{title, value}]`, `placeholder`, `optional`, `percentEncoded`), `needsConfirmation`, `refreshTime` (inline: `10s`, `5m`, `1h`, `1d`; 10 min by default, 10 s at least), `currentDirectoryPath`.
- **Running:** arguments are asked in the field one at a time (a dropdown's choices as rows, a password shown as bullets), then "Run “X”?" if it needs confirmation. Output as on the Mac: silent → a HUD only if it printed something; compact → a HUD with the last line; inline → the last line as the row's subtitle (re-run when shown and stale; never with a required argument); fullOutput → the whole output in the palette (↵ copies it, ↑↓ scroll). A non-zero exit says "failed" with the last line. Ctrl+K: Run Script, Edit Script (Ctrl+E, the shell's *edit* verb or Notepad, never *open*, which would run a `.py`), Show in Explorer, Copy Path. Aliases and hotkeys work as for any command.
- **No shell in between:** each argument goes through `ProcessStartInfo.ArgumentList`. Batch files are the exception Windows imposes (`CreateProcess` runs them through cmd.exe, which re-parses the line): the line is built with every argument quoted, `/d /v:off /s`, and an argument with `"`, `%` or a line break is refused. Every script also gets `BP_ARGUMENT1`…`3`. In a batch file, quote what you use (`"%~1"`).
- The output is read as UTF-8 for Python, Node and bash, and in the console code page for PowerShell and cmd. Scripts run as you, unsandboxed, as on the Mac.

**Import** (Settings → Import, and page 4 of the welcome tour; the Mac's Import page): each source found on this PC says what it would bring, then **Import** adds what's new (the same link or a snippet with the same text is skipped; a keyword another quicklink or snippet already has isn't reused). Other apps' files are only read.
- **Raycast:** a JSON export (`raycast*.json` on the Desktop or in Downloads) → quicklinks (`{Query}` → `{argument}`) and snippets, as the Mac imports it. A `.rayconfig` is encrypted with a password, so it's refused with that explanation.
- **Flow Launcher:** its web searches (`%APPDATA%\FlowLauncher\Settings\Plugins\Flow.Launcher.Plugin.WebSearch\Settings.json`, or a portable install's `UserData`) → quicklinks (`{q}` → `{argument}`, the action keyword as the keyword; `*` means none; disabled ones skipped).
- **PowerToys:** PowerToys Run has no user-defined searches; Command Palette's bookmarks (`bookmarks.json` in its package's `LocalState`, or `%LOCALAPPDATA%\Microsoft.CmdPal`) → quicklinks, its `{placeholders}` as `{argument}` (or named arguments when there are several).
- **AutoHotkey hotstrings** (`Documents\AutoHotkey.ahk`, `Documents\AutoHotkey\*.ahk`, `*.ahk` in the Startup folder; v1 and v2) → snippets, the abbreviation as the keyword, so they expand as you type once that's on (quit AutoHotkey's copy, or they expand twice). `` `n ``, `` `t ``, `{Enter}`, `{Tab}`, `{!}`… become text; `( … )` continuation sections are read; hotstrings that run code (`X`, a body with commands) are skipped.
- **Import a File…:** a Raycast export, a CSV of `name,url[,keyword]`, an `.ahk`, Flow's or PowerToys' file: it works out which.
- **Not importable:** Windows' own clipboard history (Win+V) can only be read by packaged apps (`Windows.ApplicationModel.DataTransfer.Clipboard.GetHistoryItemsAsync` needs package identity), and Windows has no system-wide text replacements. The page says so.

**Favicons** (the Mac's `Favicons.swift`): quicklinks, clipboard links, URL rows, bangs and the web-search row show the site's icon. Privacy, as CLAUDE.md requires: only from the site's own origin (`https://host/favicon.ico`, then the home page's `<link rel="icon">` or `apple-touch-icon` if it points at the same site; redirects followed only within the site), never from an icon service, never for hosts on the private list, never for IP addresses or `localhost`, no cookies. Fetched off the UI thread, only for rows on screen, 32 px PNGs cached in `%LOCALAPPDATA%\BetterPalette\favicons` (a site with none isn't asked again for a day). Settings → Privacy → **Private domains** edits `privateDomains`, the Mac's rules: `lyft` (any host with that label), `corp.com` (it and its subdomains), `!lyft.com` (an exception for it and `www.`). Test runs never fetch.

**Managed settings (IT):** the Mac's 13 keys as Windows policies, `HKLM\SOFTWARE\Policies\KobeTools\BetterPalette` (computer) and the same under HKCU (user); the computer's value wins key by key. `docs/managed/BetterPalette.admx` and `en-US/BetterPalette.adml` are the Group Policy / Intune template (lists are a subkey of numbered values; REG_MULTI_SZ or a comma-separated string work too). Read once at launch and laid over the settings in memory, never written to `settings.json` (remove the policy and your own choices come back). Locked controls in Settings are disabled with "Managed by your organization: …" under them; Privacy and About list what the policy sets. Also enforced where features run: an AI request to a blocked provider isn't sent (forced endpoint and model always used), clipboard copies from `ClipboardIgnoredApps` (process names) aren't recorded, cleanup uses `ClipboardMaxDays`. `ExtensionsEnabled`, `ExtensionAllowList`, `ExtensionSandboxRequired`, `MCPEnabled` and `AllowedMCPServers` are read and checked by `ManagedPolicy` (`ExtensionBlockReason`, `McpBlockReason`) for when Windows runs extensions and MCP servers.

**Welcome tour** (the Mac's onboarding, drawn as a Windows 11 setup page rather than copied): Welcome (three highlight cards), Your shortcut (the hotkey as keycaps, presets or your own, launch at login), AI (Off, Ollama, OpenAI-compatible, Anthropic, as a policy allows), Bring your stuff (the import cards), and You're all set (the hotkey glowing in the accent colour: press it and the tour ends and the palette opens). Shown once (`onboardingDone`), never in a test run or with `BP_HOME`; "Welcome Tour" in the tray, root search and Settings → About opens it again.

Answers drawn as two-half cards (input → answer), as on the Mac:
- **Calculator and conversions:** `2*(3+4)`, `100 usd`, `5 km to mi`.
- **Colours:** `#ff8800`, `#f80`, `rgb(255 136 0)`, `hsl(32, 100%, 50%)` list HEX, RGB, HSL and a CSS variable, each with a swatch; ↵ copies one.
- **Time zones:** `3pm paris in tokyo`, `9:30 in london`, `paris vs tokyo`, `diff new york paris`, `time in tokyo`, `pst time`. Labels show the UTC offset (`UTC+9`), because Windows has no zone abbreviations.
- **Dates:** `days until 25 dec`, `days since 1 jan`, `days between 1 mar and 30 jun`, `weeks until dec 25`, `today + 3 weeks`, `friday + 10 days`, `in 45 days`, `3 weeks ago`. Dates can be `today`/`tomorrow`/`yesterday`, weekdays (`friday`, `next fri`, `last monday`), `25 dec`, `25th of december 2027`, `dec 25`, `2026-12-25` or your own numeric format with a four-digit year (`25/12/2026`).
- **Discounts:** `25% off 399`, `399 + 13%`, `399 - 25%`.
- **Quicklinks** can point at files and folders (`C:\Projects`, `~\Documents`, `%USERPROFILE%\Downloads`) and app deep links (`notion://…`, `ms-settings:…`), open with a chosen program, and carry tags you can search as `#work`.

**Where things are:**
- `%APPDATA%\BetterPalette\settings.json`: settings; `snippets.json` next to it, in the Mac's shape (`[{id, keyword, name, pinned, tags, text}]`, upper-case ids), so the same file works on both; `scripts\` (script commands, unless `scriptsDirectory` points elsewhere).
- `%LOCALAPPDATA%\BetterPaletteavicons\`: site icons (`<host>.png`, and `<host>.none` for a day after a miss).
- `%LOCALAPPDATA%\BetterPalette\`: `clipboard.db` and `clipboard.key`, `clipboard-images\`, `frecency.tsv`, `recents.json`, `recent-emoji.json`, `calc-history.json`, `query-history.json`, `secrets.dat` (the AI key, MCP environments, headers and OAuth tokens, DPAPI), `ai-memory.json` (your account only) and `ecb-rates.xml`.
- `BP_HOME` overrides both folders.

**Settings keys** are the Mac's, wherever they mean something here:
- The same: `showMenuBarIcon` (the tray icon), `defaultCurrency`, `searchEngine`, `bangs`, `systemSettings`, `systemCommands`, `clipboardHistory`, `clipboardRetentionDays`, `clipboardIgnoredApps`, `quicklinks` (with `openWith` and `tags`), `keywords`, `aliases` and `palettePosition`.
- Palette behaviour, with the Mac's defaults: `paletteScale` (1.0 Compact, 1.15 Comfortable, 1.3 Large), `hideOnBlur` (true), `escapeCloses` (false), `keepQuery` (true) and `keepQueryFor` (seconds, 0 = never reset). They're in Settings → General → Palette.
- `quicklinks[].openWith` is an `.exe` path here (an `.app` path from the Mac is ignored and the default app is used).
- The hotkeys are `windowsHotkey` and `windowsClipboardHotkey`, strings such as `"Ctrl+Space"`: the Mac's `hotkey`/`clipboardHotkey` are Carbon key codes (see "One settings.json for both OSes").
- Round 3, the Mac's keys: `queryPins` (search → action), `favorites` (`kind`/`title`/`subtitle`/`action`, as the Mac's RecentItem), `doubleTap` (`"control"`, `"option"` = Alt, `"shift"`; the Mac's `"command"` counts as off), `aiProvider` (`none`/`ollama`/`openai`/`anthropic`; the Mac's `apple` counts as off), `aiBaseURL`, `aiModel`, and `keywords.ai` (`ai`, `ask`).
- `autoQuit` is app → minutes, as on the Mac, but **the app is the exe's full path** (`C:\Program Files\…\app.exe`, compared case-insensitively) instead of a bundle id. Bundle ids from a Mac file are kept but ignored. Store apps can't have a rule: they all run in one `ApplicationFrameHost` process.
- Snippets, the Mac's keys: `snippetExpansion` (false) and `snippetOptions` `{mode: "immediately" | "delimiterKeep" | "delimiterDiscard", withinWords: true, disabledApps: […], delay: 0…0.6}`, and `keywords.snippets` (`sn`, `snip`). `disabledApps` holds process names here (`notepad`); entries with a dot (bundle ids) are the Mac's. An unknown `mode` reads as `immediately`, so Windows never writes a value the Mac can't decode.
- AI, the Mac's keys and shapes: `aiCommands` (`id`, `name`, `symbol`, `prompt`), `agents` (`id`, `name`, `symbol`, `instructions`, `model`, `useSkills`, `useMCP`), `mcpServers` (`id`, `name`, `command`, `args`, `enabled`), `mcpConfirm`, `mcpAlwaysAllow` (`server__tool`), `skillFolders`, `disabledSkills`, `aiProfile`, `aiMemory`. Every field is always written (Swift's decoders need them all) and ids are upper-case. `symbol` is an SF Symbol name; the defaults get Segoe glyphs here.
- The AI key is **not** a settings key: it's in `secrets.dat`, sealed with DPAPI (the Mac keeps it in `secrets.json`).
- Windows only: `windowsTranslucency` and `windowsGpuRendering`.
- `clipboardIgnoredApps` lists process names such as `KeePassXC`.
- Window management, the Mac's keys: `windowCommands` (false), `windowGap` (DIPs here, points on the Mac: the same at 100%), `customLayouts` (`id`, `name`, `x`, `y`, `width`, `height`: fractions of the work area, y from the top; ids are upper-case UUIDs and the commands are `window:custom:<id>`), `quitExcludedApps` (process names such as `Spotify`; the Mac's bundle ids are kept but don't apply), and `keywords.windows` (`win`) and `keywords.running` (`ra`, `running`, `quit`).

- `quitExcludedApps` (the Mac's key) lists process names here (`notepad`, `Code.exe`); a Mac file's bundle ids are kept but don't apply.
- Desktop, the Mac's keys: `appStats` (true), `menuPins` (app → menu paths joined with " › ", as the Mac's; the app is the process name here, `notepad`, where the Mac uses a bundle id with dots, so both live in one file), `keywords.menu` (`m`, `menu`). Windows only: `windowsDisplayPresets` (name → monitor device path → `{width, height, frequency, bitsPerPixel}`); the Mac's `displayPresets` (CoreGraphics display UUIDs → mode ids) is kept untouched.
- Keys this build doesn't know are kept when the file is saved.
- 2026-10-03 parity, the Mac's keys: `onboardingDone` (false), `scriptsDirectory` ("" = `%APPDATA%\BetterPalette\scripts`; a Mac `~/…` path reads as `%USERPROFILE%\…`) and `privateDomains` (`["lyft", "!lyft.com"]`). A managed policy is never written here.

## Phase 5 on Windows (2026-10-05)

Six ROADMAP Phase 5 items, Windows first (the Mac's side is listed in `PARITY.md`). New settings keys started with `windows`, except `disabledCommands`, which is the Mac's. Since 2026-10-11 the files, fallback, emoji and screenshot keys are the Mac's unprefixed ones (it ported them with the same shapes): Windows reads `rootFileSearch` and the rest first and falls back to the old `windows…` key when a file doesn't have the shared one yet; it writes only the shared keys and leaves the old ones in the file as they were, so an older Windows build still reads its own (`SharedKeys` in `Settings.Phase5.cs`).

- **Files in root search (5.5):** `PaletteWindow.RootFiles.cs`. Three letters or more: up to five rows under "Files", after apps and commands and before the fallbacks. A keystroke only filters the last answer (60 paths at most) by the words typed and restarts a 150 ms timer; the query itself runs on `FileSearch`'s worker thread, and the list is redrawn with the same result selected when it answers. Nothing is created before the first such search. No file rows under a calculation, a conversion, a bang or a `keyword text` quicklink (`notes.md` reads as a URL and still gets them). The empty search lists five "Recent Files" from the shell's Recent folder, read on a background STA thread (about 1.5 s cold on the first PC, so the rows appear a moment after the first opening; later openings show the cached list at once). Keys: `rootFileSearch`, `recentFiles`, `fileSearchScopes` (also used by Search Files; `~` allowed, so the Mac's `~/Docs` works, its `/Volumes/…` is skipped), `fileSearchHidden` (dot folders, AppData and hidden files, also when browsing); once `windows…`-prefixed.
- **Fallback commands (5.17):** `PaletteWindow.Fallbacks.cs`. `fallbackCommands` (once `windowsFallbackCommands`): an ordered list of `files`, `ai`, `web` and `quicklink:UUID`; unset (left out of the file, as the Mac does) means files, ai, web.
- **Hotkey clashes (5.10):** `HotkeyClashes.cs`. Hotkeys are compared as key codes. The two boxes on General refuse keys another command has and say whose they are (the per-command boxes already did). `MessageWindow.RegisterHotkey` reports each refusal by Windows; Settings → General → "Shortcut conflicts" lists duplicates and refused hotkeys while there are any. **Double-taps and left/right (2026-10-06):** every hotkey setting (`windowsHotkey`, `windowsClipboardHotkey`, `windowsCommandHotkeys`) also takes `Ctrl Ctrl` (a double-tap, either side), `RightAlt RightAlt` (that side), `RightCtrl` (a lone tap of one side's modifier; never an either-side one) and `RightAlt+Space` / `LeftCtrl+Shift+K` (a chord with a side). `Native/KeyHook.cs` is one `WH_KEYBOARD_LL` hook for all of them and the Mac's `doubleTap` (it replaces the double-tap's own hook), installed only while one is set, on its own thread: per key a struct read and a few bit operations, no allocation; it swallows only a sided chord's own key (down and up) and sends `vkE8` after one with Alt or Win held so the menu bar or Start doesn't open; injected input and AltGr's fake left Ctrl (scan code 0x21D) are ignored; paused while a remote desktop or VM is in front and while a hotkey is being recorded. Plain hotkeys stay with `RegisterHotKey`, and `Hotkey.Parse` now refuses sided modifiers (it read `Ctrl+RightAlt+K` as Ctrl+K). The recorders (`HotkeyRecorder.cs`, `SettingsWindow.Hotkeys.cs`) record a double-tap, a right-hand modifier as sided (a left-hand one as either side), a lone right-hand tap after 0.45 s, and AltGr as Ctrl+Alt. Clashes are overlaps now (`HookHotkey.Overlaps`): `RightAlt+Space` against `Alt+Space`, `RightCtrl` against `Ctrl Ctrl`, any of them against the Mac's `doubleTap`. The Mac's `commandHotkeys` are Carbon key codes and have no form for these, so they stay Windows-only.
- **Root ergonomics (5.22):** `PaletteWindow.Ergonomics.cs`. Ctrl+Shift+D disables a command (`disabledCommands`; on an app it's Hide from Search), with a list in Settings → Keywords & Aliases to enable it again. Copy Deeplink in Ctrl+K. Ctrl+Alt+↑/↓ reorder favourites. **Shift+Esc** goes back to root search from any mode: Raycast's ⌘Esc would be Ctrl+Esc, which is the Start menu. **Alt+J / Alt+K** move down / up, next to Ctrl+N / Ctrl+P: Raycast's ⌃J ⌃K can't be Ctrl+J / Ctrl+K, because Ctrl+K is the action panel. Reset Search History is a root command. **Quick Look (2026-10-06):** `PaletteWindow.QuickLook.cs`, **Ctrl+Y** (Raycast's ⌘Y) on a file row (root files, Search Files, Recent Files, Screenshots) or a clipboard item, and "Quick Look" in Ctrl+K: a panel over the list with the picture (decoded at the size shown), a text file's first 256 KB (a NUL in the first 8 KB means binary), a folder's entries, else Explorer's thumbnail; clipboard text, images and colours from what's in memory. Files are read on a background STA thread, the newest selection winning; ↑ ↓ follow, PgUp/PgDn scroll text, Ctrl+Y or Esc close, any other key closes it and acts. The panel is built on the first Ctrl+Y and its picture dropped when it closes, on a mode change and on hide. Ctrl+Y is the text field's Redo: while the search has something to redo it still redoes (Ctrl+Shift+Z always does), so it was taken off the self-test's list of chords no action may use.
- **Emoji extras (5.19):** `EmojiExtras.cs`, `PaletteWindow.Emoji.cs`. Tones are applied when an emoji is drawn, pasted or copied; recents, pins and keywords keep the emoji without a tone. `build.ps1`'s emoji pack now also holds the five tones of each emoji that takes one (8.2 MB, memory-mapped), so a toned emoji is still one PNG decode. Paste and Keep Open pastes, then shows the palette again on the same search. Keys: `emojiSkinTone`, `emojiSkinTones`, `emojiPins`, `emojiKeywords` (once `windowsEmoji…`), shared with the Mac.
- **Screenshots (5.24):** `Screenshots.cs`, `PaletteWindow.Screenshots.cs`. `name:` `text:` `date:` filters, Paste Latest Screenshot (`cmd:paste-screenshot`, always a PNG on the clipboard), `screenshotFolders` (once `windowsScreenshotFolders`; shared with the Mac, `~` allowed). The grid view came later (next section).

Checks: `SelfTestChecks.Phase5.cs` (13 checks, including a timing check: the file rows' share of a keystroke, p95 under 1 ms; 0.03 ms measured). Snapshots: `--snapshot <dir> rootfiles,recentfiles,fallbacks,emoji-pins,emoji-actions,favorites-actions`, and `--snapshot-settings` writes `settings-phase5-*.png`. Not measured by the agent that wrote this: `--perf` (keystroke p95 and the hidden working set with root file search on; the first search loads ADO and the C# dynamic binder).

## Grids: Brand Icons and Screenshots (2026-10-05)

Brand Icons (PARITY 21) and Search Screenshots (ROADMAP 5.24's grid view, PARITY 18) are tile grids, drawn by the results list's tile mode (`ResultsList.Tiles.cs`), the one extension Grid views use: rounded tiles with the picture inside and the name (and, for screenshots, when) under it, the selected tile ringed, as the Mac's svgl grid (`ExtensionGrid.swift`). `PaletteWindow.Grids.cs` holds the glue; the hooks elsewhere are one line each.

- **No per-tile visuals.** Rows carry text only; only tiles on screen are drawn, and only they ask for a picture. 3,464 logos cost their layout arrays.
- **Pictures off the UI thread:** made on the tile workers (`ExtensionTileCache`, newest request first, stale ones dropped) at the pixels the tile covers. A logo is its outline filled in its display colour (`LogoCatalog.Bitmap`); a screenshot is Explorer's thumbnail (`IShellItemImageFactory`, usually already in its cache), else the file decoded at the tile's width (`Screenshots.Tile`).
- **Bounded and gone on hide:** the pictures are an LRU capped at 24 MB, emptied when the palette hides or the mode is left; the parsed logo outlines go on hide too; the workers end after 4 idle seconds. Nothing of a grid stays in the hidden app, and nothing loads at startup. The old per-row screenshot thumbnail cache (300 pictures, kept while hidden) is gone.
- **Keys:** ← → step through the tiles (the field's caret stays put), ↑ ↓ go to the nearest tile in the line above or below, PgUp / PgDn three lines; the wheel scrolls, a click selects, a double click runs ↵. The actions are unchanged. Searching keeps the grid; "nothing found" is a row.
- **The preview pane is gone in both modes** (the grid takes the width, as the Mac's svgl grid does): Brand Icons' colour and slug are in the footer, and Screenshots' footer says whether the selected one has text.
- **Emoji** was already the Mac's grid (8 a line, sections, the ring, the name in the footer, tones applied when drawn). Unchanged; one more check runs the real mode.

Checks: `SelfTestChecks.Grids.cs` (3): Brand Icons (layout, arrows, filtering, the logo drawn light at the tile's size, 180 logos at a large size kept under 24 MB, outlines and pictures dropped on hide, workers ending), Screenshots over ten 1600×1000 pictures the check draws in its own temp folder (layout, arrows over a short last line, the four filters keeping the grid, the thumbnail the right way up, bounded at full size, emptied on hide), and the emoji mode. Snapshots: `--snapshot <dir> logogrid,logogrid-scrolled,logogrid-actions,screenshotgrid,screenshotgrid-text` (the screenshots are drawn in a temp folder, so they look the same on any PC); `logos` and `screenshots` show the grids too. The palette is dark only, so there are no light snapshots.

## Clipboard history at rest

`clipboard.db` is an append-only log of records (add, pin, touch, delete, and since 2026-10-03 title, edit and ocr: a name, edited text, the text in an image).
- **Compatibility:** older builds skip record kinds they don't know and ignore new fields, so they still open a newer file (they drop names, edits and image text when they next compact it). This build reads older files as they are.
- **Encryption:** each record is sealed with AES-256-GCM. Images are sealed separately in `clipboard-images\<id>.bin`.
- **The key:** it is 32 random bytes in `clipboard.key`, wrapped with DPAPI (`CryptProtectData`, current user, app entropy). Only your Windows account on this PC can unwrap it.
- **Dedupe:** an HMAC under the same key, stored inside the sealed records, so the file shows nothing but record sizes.
- **Compaction:** deletes, edits, pruning (retention days, and 1,000 items at most), and a log more than twice the live size all rewrite the file, so deleted or replaced text doesn't linger in it.

**Never recorded:**
- Copies carrying `ExcludeClipboardContentFromMonitorProcessing`, `Clipboard Viewer Ignore`, or `CanIncludeInClipboardHistory` = 0. Password managers set these.
- Copies whose clipboard owner is a process in `clipboardIgnoredApps`.
- Paste-backs from the history itself, the paste stack and an image's pasted text.
- The Snipping Tool's area for Copy Text from Screen (its recognised text is recorded, as on the Mac).
- Snippet expansions, the Ctrl+C that reads `{selection}`, and the clipboard put back after either.

## AI: chats, models, remote MCP, translator (Windows first)

**Status (2026-10-05): ROADMAP 5.3, 5.6, 5.12, 5.7 and 5.18, on Windows before the Mac.** Self-tested against mocks on 127.0.0.1 (`scripts/fixtures/ai_tools_mock.py`, `mcp_http_mock.py`, `mcp_oauth_mock.py` for the OAuth sign-in added 2026-10-06); not yet tried against a real provider or a real remote MCP server.

- **Saved chats (5.3).** When an answer ends, the conversation is written to `%LOCALAPPDATA%\BetterPalette\ai-chats\`: one JSON file per chat and `index.json` for the list, readable by your account only (like `ai-memory.json`), never in settings backups. Nothing is read at startup: the index loads the first time the list opens or a chat is saved, a chat's messages when it's opened. Bounded: 200 chats (the oldest unpinned go first), 400 messages a chat, 200,000 characters a message. Screenshots aren't kept. AI commands' one-off answers aren't saved. `aiChatHistory` (Settings → AI → Keep chat history) turns it off.
  - **AI Chats** (root command, or Ctrl+H in a chat): search by title, answer or agent; ↵ opens, Ctrl+R renames, Ctrl+P pins, Ctrl+D deletes, Ctrl+N starts a new chat, Ctrl+Shift+D deletes all unpinned. Esc goes back to the chat it was opened from.
  - **In a chat:** Ctrl+R regenerates the last answer; fenced code is drawn in the code font under "code 1 · python", and Ctrl+Shift+C copies the block (with several, it opens Ctrl+K on "Copy Code Block 1…n").
- **Models and providers (5.6).** Ctrl+M in a chat picks its model: the default, `aiModels` (more models of the main provider), each of `aiProviders` (other endpoints with their own models and key, `ai-api-key-<ID>` in `secrets.dat`), or any name typed. A model of another provider is written `model@Name`; the same goes in an agent's or an AI command's Model box. Settings → AI → **Check** sends one tiny request and reports "Works: … answered in N ms" or the provider's error. A managed policy still wins: a pinned endpoint or model leaves one row in the picker and ignores other providers, and a provider off the allow-list is refused before any request.
- **AI commands (5.12).** A model per command; `{argument name=tone options="formal, casual"}` is asked in the field before the selection is read; `{clipboard}`, `{date}` and the rest of `Placeholders.cs` work; a prompt that reads `{clipboard}` and not `{selection}` runs without a selection. **Create AI Command** (root command) asks for a name and an instruction; Ctrl+K in a chat has **Save Question as AI Command…**. Not done: Quick Fix in place.
- **Remote MCP servers (5.7).** A server with a `url` instead of a command: streamable HTTP (JSON or SSE replies, `Mcp-Session-Id`, `MCP-Protocol-Version`), falling back to the older HTTP+SSE transport when the initialize POST gets 400, 404 or 405. Headers are per server in `secrets.dat` (`mcp-headers-<ID>`), sent only to that server: redirects aren't followed and an SSE `endpoint` on another origin is refused. Settings shows "Connected · streamable HTTP · 2 tools" and a line per tool. `McpBlockReason` is now checked before any server starts or connects (stdio by command line, remote by URL).
  - **OAuth sign-in (2026-10-06, `McpOAuth.cs`)**, following the MCP authorization spec (2025-06-18, plus 2025-11-25's well-known fallbacks): a 401's `WWW-Authenticate: Bearer resource_metadata=…, scope=…` is kept, and the card says "Needs sign-in". **Sign in** reads the protected resource metadata (RFC 9728; its `resource` must cover the server's URL), the authorization server's metadata (RFC 8414 or OpenID discovery, issuers with a path too; `issuer` must match, S256 must be offered when methods are listed), registers BetterPalette (RFC 7591, public native client) unless you set a client ID on the card, and opens the browser for authorization code + PKCE S256 with `resource` (RFC 8707) and the challenge's scope. The redirect is `betterpalette://oauth/mcp` (through `App.OpenLink`, before the extensions' `betterpalette://oauth`), or `http://127.0.0.1:<port>/callback` (a one-shot listener) when the server refuses the custom scheme. The `state` must match exactly and `iss` must be the issuer's (RFC 9207); anything else is refused and the sign-in keeps waiting (10 minutes). Tokens, refresh tokens and the registered client are in `secrets.dat` as `mcp-oauth-<ID>` (your own client as `mcp-oauth-client-<ID>`), never in `settings.json`, exports or logs; error messages carry only the server's `error`/`error_description`. The token goes as `Authorization: Bearer` only to the URL signed in to (a changed URL means signing in again), replacing an Authorization header of yours; it's renewed a minute before it expires and once on a 401 (a 403 `insufficient_scope` asks for a sign-in with more scope); a refused refresh drops the tokens: "needs sign-in". **Sign out** forgets the tokens and a registered client, revokes them (RFC 7009, best effort) and disconnects; deleting the server forgets everything. A managed `AllowedMCPServers` without the URL (or `MCPEnabled` off) refuses the sign-in before anything is sent. No redirects are followed for metadata, registration or tokens either, and OAuth endpoints must be https (http only on 127.0.0.1/localhost). Not done: client ID metadata documents (2025-11-25), and the Mac.
  - Self-tested against `scripts/fixtures/mcp_oauth_mock.py` (MCP server and authorization server on one 127.0.0.1 port; its authorize endpoint approves at once, so no browser opens): the challenge, discovery, registration, the PKCE verifier checked by the token endpoint, `resource` on authorize, code and refresh grants, a forged state and a forged `iss` refused, refresh on a 401 and before expiry, a refused refresh, re-sign-in reusing the client, sign-out with revocation, the loopback fallback with a wrong state refused, your own client ID, the allow-list, and no token in `settings.json`, an export or any file but `secrets.dat`.
- **Translator (5.18).** **Translate** (root command): type or paste, the translation appears when you pause (450 ms); ↵ copies, Ctrl+↵ pastes into the app you were in, Tab goes through your languages (`translatorLanguages`), Ctrl+L lists all of them, ↵ on an empty field or Ctrl+Shift+V translates the clipboard. **Translate Selection** opens it on the selected text. It's your AI provider's translation, as for the card.
- **Chat depth (2026-10-07, Raycast's AI Chat; `PaletteWindow.ChatDepth.cs`, `AI.Tuning.cs`, `ChatStore.cs`).** Ctrl+E edits the last question and ↵ runs the chat again from it (it and what follows are dropped, Raycast's behaviour); Ctrl+K → Edit or Branch a Question… lists the questions (↵ edit, Ctrl+B branch a new chat from one, the original untouched); Duplicate Chat. Ctrl+F finds in the chat: highlights, ↵/F3 next, Shift+↵ previous, Esc back. Creativity and reasoning effort per chat (Ctrl+K, saved with the chat, shown in the footer), sent only where they're taken: OpenAI-compatible `temperature` (0-2) and `reasoning_effort`; Anthropic `thinking: adaptive` + `output_config.effort` on Claude 4.6 and later, `budget_tokens` under a raised `max_tokens` on older models, `temperature` (0-1) only on models that accept it and never with thinking (Claude 4.7+ refuse sampling parameters); Ollama `options.temperature`. AI Chats has three lists, Tab between them: the chats, Archived (Ctrl+E), Recently Deleted (deleting moves a chat there; purged after 30 days when the index is next read or a chat saved; ↵ restores, Ctrl+D deletes for good, Ctrl+Shift+D empties it; Settings' "Delete all…" still deletes for good). Settings → AI → Default models: the model of Quick AI, the AI Chat window, AI commands and the Translator (`windowsAiFeatureModels`).
- **The AI Chat window (2026-10-07, `ChatWindow.cs`).** Ctrl+J in a chat (Move to Chat Window) hands the conversation over, mid-answer too (the window polls the handed-over chat while it streams and saves it when it ends); the **AI Chat** root command opens it. Sidebar of the same ChatStore chats (search, Chats / Archived / Recently Deleted, right-click: pin, archive, duplicate, delete, restore), header with the model, creativity, reasoning and Always on Top (`windowsAiChatAlwaysOnTop`), Edit / Branch / Copy / Regenerate on the messages, tool approvals as buttons, Ctrl+F, Ctrl+N, Ctrl+W, ↑ in an empty box edits the last question, Attach… for files. Settings' Fluent look (`SettingsTheme.xaml`, Mica). Created on first use only and released on close: the self-test closes it and checks the window object is collected (the sidebar is plain rows, not a ListBox: removed ListBoxItems kept the closed window alive in this process, through UI Automation peers as far as the test could tell).
- **Context into AI (2026-10-07, `AiContext.cs`, `PaletteWindow.AiContext.cs`).** Send to AI Chat (Ctrl+Shift+A) on clipboard items (text, pictures, copied files) and file rows (root Files, Search Files, Search Screenshots): text files up to 256 KB read and 60,000 characters kept (said in the chip), pictures as image parts with their own media type (PNG, JPEG, GIF, WebP; others re-encoded to PNG, long side ≤ 1568), folders, binaries and files over 20 MB refused with why. Ask AI About Front Window / Screen add the front window's text (UI Automation: the focused element's TextPattern or value, else its first document or edit; ≤ 20,000 characters; never a password field, a password manager or our own window) or, for a browser, the active tab's address and page text through `ExtensionBrowser` (read-only, private windows refused). Each piece is a chip under the conversation (⌫ on an empty field or Ctrl+K → Remove takes it off; × in the chat window); on the wire, `<context source="…" name="…">` blocks before the question. Saved chats keep only the chips' names (`messages[].context`), never their text or pictures.
- **Built-in AI tools (2026-10-07, Raycast's AI Extensions; `AiLocalTools.cs`).** `@clipboard` (search the clipboard history: kind, when, from which app, the text or a picture's read text; ≤ 20 items, 2,000 characters each) and `@files` (Windows Search over ADO, names or contents: paths, sizes, dates, never contents) are offered as tools `clipboard__search` and `files__search` through the same tool loop and approval prompt as MCP tools, only in a chat whose questions @-mention them or when switched on in Settings → AI → Built-in tools (`windowsAiTools`); never to an extension's `AI.ask`. The clipboard tool isn't offered while clipboard history is off (yours or the managed `ClipboardHistoryEnabled`), and it filters out items from the built-in password managers and `clipboardIgnoredApps` again (clipboard history already doesn't record them: concealed formats, `CanIncludeInClipboardHistory` = 0, those apps). A blocked provider (`AiBlockReason`) stops the request before any tool runs.
- **MCP extras (2026-10-07, `McpExtras.cs`, `PaletteWindow.McpAsk.cs`).** Settings → AI → MCP servers → **Add from catalog…**: 16 popular servers from `windows/data/mcp-catalog.json` (shipped with the app, never fetched: names, https addresses or commands, header and environment variable names, OAuth or not; no secrets), added pre-filled and switched off, with what each needs said once (environment names set empty in `secrets.dat`). Each server card has **Instructions** (`windowsMcpInstructions`, by server id), added to the system prompt only when that server's tools are offered. Each enabled server gets an **Ask <name>** root command: Ask AI with only that server's tools (`AiChat.OnlyServer`); root search is rebuilt when `mcpServers` changes.
- **Shape in the code:** the chat list, the model picker and the translator are views inside `Mode.Ai` (`PaletteWindow.Chats.cs`, `PaletteWindow.Translate.cs`), drawn by the results list; the core palette file has two hooks (Enter resets the view, Refresh asks `RefreshAi`).
- **Settings keys the Mac doesn't know yet** (named for both OSes, since the Mac is to port them; it ignores them meanwhile, and would drop `model`/`url` from a record it rewrites): `aiModels`, `aiProviders`, `aiChatHistory`, `translatorLanguages`, `aiCommands[].model`, `mcpServers[].url`. Windows-only (2026-10-07): `windowsAiFeatureModels`, `windowsAiChatAlwaysOnTop`, `windowsAiTools`, `windowsMcpInstructions`. In the chat files (not settings): `archived`, `deleted`, `creativity`, `reasoning` on a chat, `context` (names only) on a message.

## AI through your own subscription: Claude Code and Codex CLI (2026-10-07)

`AI.Cli.cs`, `SettingsWindow.AiCli.cs` (raycast-manual-gap §42, Windows first). Settings → AI → Provider has **Claude Code (your subscription)** and **Codex CLI (your subscription)**: Ask AI, AI commands, agents, the translator, `AI.ask` from extensions and Check go through the CLI the person is signed in to, so a company on Claude or ChatGPT seats needs no API key. Self-tested only against a fake CLI (`windows/fixtures/ai-cli/fake_cli.py`, through a test-only launcher override; `--selftest` never runs the real `claude` or `codex`).

- **Finding it:** `claude.exe` / `codex.exe` on PATH (then `~\.local\bin`, Claude Code's native installer, and `%APPDATA%\npm`). An npm `.cmd` shim is not run (it needs cmd.exe): the package's script is run with `node.exe` directly (`@anthropic-ai/claude-code/cli.js`, `@openai/codex/bin/codex.js`). Relative PATH entries are skipped.
- **Running it:** no shell; arguments as an argv list (`ProcessStartInfo.ArgumentList`); the prompt on stdin; the working directory is `%LOCALAPPDATA%\BetterPalette\ai-cli`; the process in a Job object with kill-on-close, so Esc / a new chat / a newer question / quitting kills the whole tree. The CLI keeps no session (`--no-session-persistence`, `--ephemeral`): earlier turns go along as a transcript in the prompt.
  - Claude Code: `-p --output-format stream-json --verbose --include-partial-messages --input-format text --tools "" --disallowedTools mcp__* --strict-mcp-config --no-session-persistence --disable-slash-commands --system-prompt … [--model …]`. `--tools ""` removes every built-in tool from the model's context (Bash, Edit, Read, WebFetch…); MCP tools are denied and no MCP server is loaded.
  - Codex: `exec --json --skip-git-repo-check --ephemeral --color never --sandbox read-only -c features.shell_tool=false -c features.unified_exec=false -c web_search="disabled" -c mcp_servers={} -c approval_policy="never" --cd <folder> [-m …] -` (the instructions lead the prompt: Codex has no system-prompt flag).
  - **Fail closed:** a `tool_use` block (Claude) or a `command_execution` / `file_change` / `mcp_tool_call` / `web_search` item (Codex) in the stream kills the process tree at once and the chat says "… tried to use a tool (…), so BetterPalette stopped it". For Codex this is the real safety net: whether `features.shell_tool=false` and the read-only sandbox hold on Windows depends on the installed version (its Windows sandbox is newer than the others'), and a Codex `item.started` is reported as the command starts. Claude Code's `--tools ""` is documented to remove the tools before the model sees them.
  - Streams: Claude's `stream_event` text deltas (else the `assistant` message, else `result`), `result.is_error` as the error; Codex's `item.*` agent messages (cumulative text), `turn.failed` / `error`, and the older `{"msg": …}` events. A non-zero exit with no message shows the last of stderr.
- **Not with these providers:** MCP tools, skills, the memory tool and screenshots (the chat says the screenshots weren't sent).
- **Managed policy:** `AIAllowedProviders` / `AIProvider` accept `claude-code` and `codex` (ADMX/ADML updated); `AIEnabled` off refuses them; `AIModel` is passed as `--model` / `-m`; a forced `AIBaseURL` refuses them (they can't be pointed at the organization's endpoint).
- **settings.json:** the Mac's `AIProvider` enum would fail on an unknown value, so a CLI choice is written as `windowsAiProvider` (`claude-code` | `codex`) and `aiProvider` keeps the last provider the Mac knows. The Mac reads the file unchanged.
- **Settings → AI:** the provider list has both; with one picked, the Base URL card gives way to a card saying where the CLI was found (or how to install and sign in) and what it may do; **Check the connection** asks it "Reply with OK." and says how long it took. Other providers (`aiProviders`) can be of these kinds too, for the model picker (`sonnet@Claude`).

## Placeholders, rich snippets and small extras (2026-10-07)

Windows first (raycast-manual-gap §8, §15, §18, §24).

- **`{calculator}`** (`Placeholders.cs`, `Calculator.cs`): `{calculator "2*(3+4)"}`, `{calculator 2*(3+4)}` or `{calculator expression="…"}` → the answer the calculator row would show, from the Rust core (a core instance of its own with no items: `calc.rs` and the unit converter, no currency rates); a bare `{calculator}` evaluates the clipboard; anything that isn't a sum stays as typed. Previews evaluate it (nothing is read).
- **`{browser-tab}`** (`BrowserTabPlaceholder.cs`): `format=` `markdown` (default, as Raycast), `text`, `html` or `url`, read with the extensions' BrowserExtension code (`ExtensionBrowser.Content`, `Pick`, `Scan`): UI Automation only, the front browser window (or the one under the palette), private windows refused. No browser, a private window, an unknown format or no answer within 8 s: empty, and a HUD note says why. `selector=` isn't supported (no DOM). The read runs on a worker thread but the expansion waits for it (at most 8 s). In snippets, quicklinks and AI command prompts (an AI command whose prompt has `{browser-tab}` or `{calculator}` needs no selection). The snippet editor's Insert placeholder menu lists both.
- **Rich-text snippets** (`Snippets.Rich.cs`): a snippet can keep the CF_HTML and RTF it was copied with (Clipboard History's `RichClip`), in `snippets.json` as `windowsHtml` / `windowsRtf` (absent on plain snippets; the Mac ignores them and would drop them if it rewrote the file). They come from **Save as Snippet** (Ctrl+S) on a formatted clipboard item, or the editor's **Use formatted text from clipboard**; **Remove formatting** drops them, and editing the text drops them on save (they'd no longer match). The text is still what's searched, previewed and edited. A paste puts the text, HTML and RTF on the clipboard together (the target app picks; Notepad gets the text); **Paste as Plain Text** (Shift+↵) leaves the formats out. Placeholders are filled in the HTML fragment with the same values as the text (one UUID, one browser read), HTML-escaped, and the CF_HTML header's byte offsets rebuilt; RTF isn't filled in (braces are its syntax), so a snippet with placeholders pastes HTML + text. A kept delimiter after a typed keyword is added to the HTML too.
- **Search Snippets' ↵** (`windowsSnippetPrimaryAction`: `paste` | `copy`, Settings → Snippets → Primary action): Ctrl+↵ does the other, as in clipboard history.
- **Calculator decimal comma** (core change, opt-in): `core/src/calc.rs` `eval_with` / `format_with` and `lc_set_decimal_comma(core, on)` (also in `core/include/bp_core.h`); `Core.decimal_comma` is false by default and the Mac never sets it, so its calculator is unchanged (`cargo test`: `decimal_comma_is_opt_in` in calc.rs and lib.rs). On, a comma between digits is the decimal point ("1,5 + 2" → "3,5"), a no-break or narrow no-break space before three digits separates thousands ("1 000,5"), a point still works, and answers are written with a comma. Windows turns it on in every `CoreIndex` when the region format's decimal separator is a comma (`CoreIndex.DecimalComma`; test runs keep the point unless a check asks). Unit and currency conversions are unchanged (still points).
- **Translator** (`PaletteWindow.Translate.cs`, `Translator.cs`): word and character counts under the translation and the original (`Translator.Counts`: words are whitespace-separated runs with a letter or digit, characters are text elements); a source language, **Source Language…** (Ctrl+P: "Detect language" first, the default; the prompt then says "Translate from X into Y"); **Swap Languages** (Ctrl+S, Raycast's ⌘S): the translation becomes the text and the languages trade places (from Detect, the new target is the first of your languages that isn't the current one). Ctrl+L stays the target picker (Raycast's ⇧⌘P), its chip "Translate into", the source's "Translate from". Ctrl+S doesn't clash with Save as Quicklink: that one is on URL rows in root search and clipboard links, and the Translator is its own view inside Ask AI with no URL rows. The card ("hello in french") is unchanged.
- **Sound after expanding** (`windowsSnippetSound`: off by default, or `asterisk` / `beep` / `exclamation` / `question`, Windows' own sounds): after a typed keyword's paste, including one whose arguments were asked in the palette.

## Raycast extensions

**Status (2026-10-07, PARITY item 28):** the Mac's extension host, ported. Raycast extensions built from source at a pinned commit run in the palette, each command in its own Node process inside an AppContainer and a Job object. Every host API the Mac answers has a Windows answer except native `swift:`/`rust:` modules and FileSearch (see [Gaps](#gaps-against-the-mac)): lists, details, forms (with Form.FilePicker), grids as tiles, `AI.ask`, OAuth, menu-bar commands in the tray, `getSelectedFinderItems` from Explorer, WindowManagement, `runInTerminal`, BrowserExtension (read-only UI Automation), the Store (palette command, Store window, update checks) and uninstall. svgl is installed and runs; the rest is verified against the fixture extension (`windows/fixtures/extensions/bp-fixture`) and local mocks. Still for a person on the PC: a real Store install, and real extensions for the browser, OAuth and window APIs (checklist steps 56, 58 and 60).

### How it works

- **Runtime:** Vicinae's `extension-manager.js` (`vendor/vicinae-runtime`, unmodified) and the Mac's own `bp-overlay.js` (read from `macos/Sources/Extensions/`, unmodified) are copied next to the exe into `vicinae-runtime\` by the build, plus one Windows-only preload, `Extensions/bp-overlay-win.js`.
- **Node:** the pinned v22.23.1 at `%LOCALAPPDATA%\BetterPalette\runtime\node-v22.23.1\node.exe`. It's the same version as the Mac, checked against the same source of truth (Vicinae's CMakeLists pins the win-x64 zip's sha256). The app never downloads it and never uses your own node; `install-extension.ps1` fetches it. Until it exists, test runs (`--selftest`, `--ext-test`) use an installed Node in Program Files (or `BP_TEST_NODE`) instead, and the report says so.
- **Protocol:** the Mac's, byte for byte (`Extensions/RpcFraming.cs`, `ExtensionHost.cs`): a 4-byte big-endian length and JSON-RPC 2.0 over the process's stdin and stdout. `Manager/load|ready|unload|messageExtension` go out; `Manager/extensionMessage|extensionCrash` come in; the events are `EventCore/handlerActivated` and `UI/viewPoped`.
- **Lifecycle:** one process per running command, started on demand. It ends when you leave the command, 8 s after the palette hides, or (no-view commands) when the command finishes. The Job object kills it if BetterPalette exits or crashes.
- **Host services:**
  - LocalStorage in `extensions\<name>\storage.json`, written by the host.
  - Preferences: plain values in `preferences.json`; **password preferences in the DPAPI SecretStore** as `ext:<name>:<pref>`, never in the file.
  - Clipboard copy, paste, read and clear. Concealed copies are marked the way password managers mark theirs, so neither our history nor Win+V keeps them.
  - Toasts (in the footer pill while the palette is open, a HUD after it closes), toast actions in Ctrl+K, HUD, `confirmAlert` (a message box).
  - `open`: URLs and documents. Program files and `javascript:`-style links are refused, because open() runs outside the sandbox.
  - `showInFinder` (Explorer with the file selected); `trash` (to the Recycle Bin, only inside the extension's own folders).
  - `getApplications` and `getFrontmostApplication`; `getSelectedText` (a Ctrl+C round trip on the app you came from; the palette steps aside for it).
  - `launchCommand` (user-initiated, and background for no-view commands), `popToRoot`, `closeMainWindow`, push and pop, `setSearchText`, `openExtensionPreferences`.
  - `environment.supportPath` is `%LOCALAPPDATA%\BetterPalette\support\<name>` and `assetsPath` is `…\extensions\<name>\assets`: the Mac's layout.
  - Anything not implemented answers with a clear error or `undefined`, never a hang.

### In the palette

- **Root search:** every installed command is a root entry with the Mac's id (`ext:<name>/<command>`), its own icon from the extension's assets, the extension's title as subtitle and "Extension" on the right. Its manifest keywords are searchable.
  - Aliases, per-command hotkeys (Settings → Keywords & Aliases), favourites, recents and `betterpalette://run` work as for any command.
  - A settings.json `keywords` entry for an `ext:` id ("svg" → `ext:svgl/index`, as on the Mac) jumps into the command when you type the word and a space.
  - Ctrl+K on a command has **Configure Extension** (Ctrl+Shift+,).
- **List and Grid:** custom-drawn ResultsList rows, no per-row elements.
  - Sections with subtitles; accessories (text, tags, relative dates).
  - Icons: asset files (with Raycast's `@dark` variant), `data:` URIs, http(s) icons (fetched only for rows on screen, cached, never for `privateDomains`), emoji, Raycast `Icon` names as Segoe Fluent glyphs, and SVG through `SvgLite.cs`.
  - Raycast-style local filtering, or `onSearchTextChange` when the extension filters itself (with `throttle`).
  - The search bar's dropdown on Tab / Shift+Tab (`storeValue` kept in `state.json`), `onSelectionChange`, pagination, `isLoading` in the footer, empty views.
  - Pin to Top (Ctrl+Shift+P, the Mac's `extensionPins`), and item details in the side pane (`isShowingDetail`).
- **Grid:** real tiles, custom-drawn in the same single pass as rows (`ResultsList.Tiles.cs`): no per-tile elements, and only the tiles on screen are drawn.
  - Each tile holds the item's image, colour, emoji or `Icon` glyph, with its title and grey subtitle under it. Sections get a header and start a new line.
  - Raycast's `columns` (up to 8), `aspectRatio`, `fit` (contain / fill) and `inset` apply per grid and per section.
  - ← → ↑ ↓ move in two dimensions (the caret stays put, as in the emoji grid), PgUp / PgDn three lines; the wheel scrolls; a click selects.
  - Images load only for tiles that are drawn, on up to four short-lived worker threads: files and `data:` URIs are read there, http(s) images fetched there (the row icons' rules: cached on disk, never for `privateDomains`), bitmaps decoded at the size drawn, SVG drawn by `SvgLite.cs` and rasterized once. The newest request goes first and the backlog is capped at 96, so flying through 1,000 tiles loads what is on screen, not everything passed.
  - The decoded images are an LRU capped at 24 MB, emptied when the palette hides and when the command ends; the workers end after 4 idle seconds. Nothing of a grid stays in the hidden app.
  - svgl (1,007 tiles, 6 columns): a scrolled frame costs about 2 ms of UI-thread work at p50 and 3.5 ms at p95, a keystroke that filters the grid 4-5 ms (`--ext-test svgl/index`, 2026-10-05).
- **Actions:** ↵ and Ctrl+↵ run the first two, Ctrl+K lists them all, and each action's own shortcut works from the list. Submenus open as filterable lists.
  - Raycast's ⌘ is Ctrl. `Keyboard.Shortcut.Common` uses Windows keys: Copy Ctrl+Shift+C, Open Ctrl+O, Refresh Ctrl+R. Remove is Ctrl+D and Duplicate Ctrl+Shift+D, as elsewhere in BetterPalette.
  - A shortcut written for both platforms (`{macOS, Windows}`) uses its Windows half.
- **Detail:** the markdown as a WPF FlowDocument over the whole content area, and the metadata as a table after it. ↑↓ and PgUp PgDn scroll it.
  - Headings, lists, quotes, code, tables, rules; bold, italic, code and strike; links (opened through `open`).
  - Images from assets, files, `data:` and http(s), with Raycast's size hints.
- **Form:** one row per field, as on the Mac: text, password, text area, checkbox, dropdown, date (typed, e.g. 2026-10-01 14:00), tag picker and description.
  - ↵ edits the field in the search field. A password is typed in a PasswordBox laid over it, so it never reaches the field or its undo history.
  - Space toggles a checkbox, ↵ on a dropdown lists its options, Tab / Shift+Tab move between fields, and Ctrl+↵ submits (Action.SubmitForm gets every value).
  - The same form asks for required preferences and command arguments before a command starts.
- **No-view commands** run headless: the palette closes, and their HUD or toast shows.
- **Menu-bar commands** (`MenuBarExtra`) are submenus of BetterPalette's tray menu (`Extensions/ExtensionMenuBar.cs`), since Windows has no menu bar.
  - ↵ on one in root search activates it (again: refreshes it); Ctrl+K has Activate / Deactivate Menu Bar Command. The state is the Mac's (`state.json`, `menubar.<command>`), restored a few seconds after launch.
  - The submenu is named after the command and the title it renders ("Fixture Menu · Fixture 3"). Items, sections, submenus and separators map to menu lines; an item without `onAction` is greyed; a subtitle sits right-aligned. Then Refresh, Configure and Deactivate.
  - **Every run is one shot:** Node starts, the command renders, and the process ends 1.5 s after it stops loading (30 s at most). No Node process stays up for a menu. Clicking an item whose process has ended runs the command again and fires the same item (found by position and title).
  - The manifest's `interval` is honoured, but never more often than once a minute, with one timer per activated command and none otherwise. Commands without an interval refresh when the tray menu opens (for the next opening).
- **AI** (`AI.ask`, `useAI`): answered by the provider set in Settings → AI through `AiChat`, streamed (`Extensions/ExtensionAI.cs`).
  - A plain chat: no MCP tools, skills, memory or profile go with an extension's prompt, and the API key never leaves the host process.
  - The managed policy applies as it does to Ask AI: AI off, a provider that isn't allowed, a forced endpoint and model.
  - `environment.canAccess(AI)` is true only when the extension's scan found AI use, a provider is set up and the policy allows it.
- **OAuth** (`OAuth.PKCEClient`): `authorize` opens your browser and waits up to 10 minutes for `betterpalette://oauth?package_name=Extension` (register that redirect with the provider), which comes back through the deep-link handler (`Extensions/ExtensionOAuth.cs`).
  - The PKCE verifier stays in the extension's process; the extension exchanges the code itself.
  - Tokens are kept in the DPAPI SecretStore (`secrets.dat`, `ext-oauth:<name>`), never in a file the sandbox can read. Settings has Sign Out.
  - Raycast's own OAuth proxies (`*.oauth.raycast.com`) are refused with "needs a personal access token", and the preferences form opens if the extension has a password preference.
  - While the browser has the focus the command isn't stopped; once its tokens are saved it reopens in the palette.
- **`getSelectedFinderItems`** returns the files selected in the File Explorer window the palette was opened over, read from Explorer itself (Shell.Application; no key is sent, the clipboard isn't touched). **`getFrontmostApplication`** is that window's app.
- **WindowManagement** (`Extensions/ExtensionWindows.cs`, the port of `ExtensionWindows.swift`): `getDesktops`, `getWindowsOnActiveDesktop`, `getActiveWindow` and `setWindowBounds`, answered by the host over the Mac's `BP/*` requests, only for extensions whose scan found `WindowManagement` (`windows`).
  - One desktop per monitor (the primary first, then left to right; ids "1", "2"…), its size the work area. Windows are Switch Windows' list on the current virtual desktop, not minimized, never BetterPalette's; `id` is the HWND, and `setWindowBounds` refuses any other id.
  - Physical pixels, relative to the desktop's work area, in the frame you see (no invisible borders), so bounds round-trip. `desktopId` moves a window to that monitor. `"fullscreen"` is maximize (as Toggle Fullscreen); `resizable` is `WS_THICKFRAME`. Moves run on a worker thread through `WindowCommands`.
- **`runInTerminal`** (`Extensions/ExtensionTerminal.cs`): as on the Mac, no capability is needed but you're always shown the exact command and the folder, and asked. It then opens Windows Terminal (`wt.exe -w new`), else a console window, running Windows PowerShell with one `-EncodedCommand`: `Set-Location -LiteralPath`, then `& 'program' 'arg' …` as single-quoted literals (so `$`, `;`, `&` stay text), `hold` waits for a key, `title` names the window. It runs with your own token, outside the extension's AppContainer, low integrity and Job. No script file is written, so nothing can swap it after you said yes. An argument with a double quote or a line break, an empty one, or a missing folder is refused with a clear error.
- **`Form.FilePicker`**: ↵ opens Windows' common item dialog (`Native/FileOpenDialog.cs`, `IFileOpenDialog` by hand) over the palette with the field's `allowMultipleSelection`, `canChooseDirectories` / `canChooseFiles` (folders when only folders are allowed; Windows' dialog can't offer both) and `showHiddenFiles`. Ctrl+K → Type Paths… types them instead ("C:\a | ~\b").
- **BrowserExtension** (`Extensions/ExtensionBrowser.cs`, `BrowserAutomation.cs`; the Mac's `BP/browserTabs` and `BP/browserContent`): answered by the host, only for extensions whose scan found `BrowserExtension` (`browser`). Windows has no Apple Events, so the host reads the browser through UI Automation, as a screen reader does. There is no debugging port, no browser extension, no injected script and no profile file. Nothing is clicked, typed, focused or switched; the only pattern used is TextPattern's GetText.
  - **Which browser:** Edge, Chrome, Brave, Vivaldi, Arc, Chromium or Firefox (and LibreWolf, Waterfox, Zen), only with a window already open; none is ever started. It reads the browser the palette was opened over, else the one with the frontmost window. Its windows are read front to back.
  - **`getTabs`:** each window's own UI (never inside the page): the tab strip's tabs, with `active` from the selected one, and the address bar. Titles are the tabs' accessible names without Chromium's status words (" - Audio playing", " - Pinned", " - Part of group …", English UI). **Only each window's active tab has a `url`** (the page's own address, else the address bar with `https://` put back). Background tabs' addresses aren't exposed to UI Automation (Chromium and Firefox show them only in a hover card), so their `url` is `""` rather than a guess. Ids are small numbers kept in memory for the session.
  - **`getContent`:** the page shown in the window. `text` is the browser's own text of the page (TextPattern), else the text of its elements. `markdown` is rebuilt from the page's accessibility tree, reader-style as on the Mac: the main landmark or article, without navigation, footer, aside, forms and controls; it keeps headings with levels, links with addresses, lists, tables, bold, italic and code. `html` is a plain document rebuilt from the same tree, **not the page's source**. `cssSelector` is refused with an error (there's no DOM to select in). `{tabId}` works for a window's active tab; a background tab gets an error, because reading it would mean switching tabs. A docked DevTools or side panel is passed over for the biggest page.
  - **Privacy:** private windows (InPrivate, Incognito, Private Browsing, Guest) are never read, recognised by their title or the badge in their toolbar; `getContent` refuses when the window it would read is private. Nothing is cached or logged beyond the method name. The reading runs on a worker thread with a time limit (5 s for tabs, 8 s for content; a late answer is dropped), at most two at a time.
- **Gated on the install-time scan:** AI (`ai`), starting a sign-in (`oauth`) and Explorer's selection (`selection`) are answered only for extensions whose `extensions.lock.json` entry lists that capability; others get an error naming the reinstall command. The managed policy's `ExtensionsEnabled` and `ExtensionAllowList` stop a blocked extension from running or showing in search.

### The sandbox

Every command's Node process (`Extensions/ExtensionSandbox.cs`, P/Invoke only) runs with:

- **An AppContainer**, one profile per extension (`BetterPalette.Ext.<name>`, `CreateAppContainerProfile` and `PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES`). It can read only what grants its SID:
  - the Node runtime and `vicinae-runtime\` (granted to ALL APPLICATION PACKAGES, read-only);
  - its own extension folder (read and execute);
  - its `support\<name>` and `assets\` folders (modify; the ACLs are added once).
  - Its temp folder is the container's own. Windows and Program Files stay readable, as for any Store app.
- **Network** only through the `internetClient` and `privateNetworkClientServer` capabilities, granted when the install-time scan found network use. Loopback stays blocked.
- **A Job object:** killed with BetterPalette (`KILL_ON_JOB_CLOSE`), 2 GB of committed memory per process, `DIE_ON_UNHANDLED_EXCEPTION`, and no child processes (one process in the job, plus the child-process creation policy) unless the scan found `child_process`. UI limits: no clipboard (the host brokers it), no global atoms, no desktop switching, no system parameters, no ExitWindows.
- **A scrubbed environment:** no tokens, no user PATH, none of your NODE_OPTIONS. Windows' own variables, and `PATH` = System32.

**Checked:** `--sandbox-probe` (and the `extensions: sandbox` self-test) starts Node in the container, and confirms from outside that its token is an AppContainer token. Inside, it gets `EPERM` for `Documents`, the profile folder, BetterPalette's data folder, writing its own folder and writing the profile. Its own `package.json`, its support folder and its temp folder work, and starting a program fails at once.

Three Windows specifics, found by running it:
- **No console.** Node starts with `DETACHED_PROCESS`. With `CREATE_NO_WINDOW`, Windows still starts a hidden `conhost.exe`; the no-child-processes policy refuses it, and Node hangs in loader initialisation.
- **No realpath walk.** Node's JavaScript `realpath` `lstat`s every path component from the drive root, and an AppContainer may not read `C:\` itself. The host passes `--preserve-symlinks(-main)` on the command line **and** in `NODE_OPTIONS`: the manager starts its workers with `env: {...process.env}`, and such a worker takes its options from that env's `NODE_OPTIONS`, not the parent's flags. `bp-overlay-win.js` also falls back to the native realpath for extension code.
- **No programs from an AppContainer.** libuv's `spawn` creates its pipes as `\\.\pipe\uv\…`, which an AppContainer is denied, and retries forever (a 100 % CPU spin). So `bp-overlay-win.js` makes `child_process` throw `EPERM` at once for extensions whose scan didn't find it. **Extensions that do run programs start at low integrity in their Job instead of an AppContainer**: they can't write outside their own folders (low-integrity labels on the support and assets folders), but they can read what you can. Settings says such an extension is fully trusted, as SCOPE §4 does for the Mac. One more surprise there: Windows denies a low-integrity process any file whose DACL names a *specific* AppContainer (the same file reads fine without that ACE, or with ALL APPLICATION PACKAGES), so the host takes the extension's container ACEs off its folders before starting it at low integrity.

If an AppContainer can't be created (blocked by policy), the process falls back to low integrity and the log says why. Settings → Raycast Extensions → **Run extensions in an AppContainer** (`sandboxExtensions`, the Mac's key) turns the AppContainer off for debugging; the Job always applies.

### Installing an extension

```powershell
.\windows\install-extension.ps1 svgl -Plan     # what it would do: source, commit, commands, capability scan; no network
.\windows\install-extension.ps1 svgl           # first run: downloads Node v22.23.1 (sha256-checked) and esbuild 0.25.9
.\windows\install-extension.ps1 my-ext -From C:\src\extensions-fork\extensions
```

It's the PowerShell port of `scripts/install-extension.sh`:
- the same pins; `npm ci --ignore-scripts --no-audit --no-fund` in a scrubbed environment;
- esbuild with the same externals and the swift:/rust: rewrite;
- files a sparse checkout lacks are read from the pinned commit; storage and preferences are kept;
- `extensions.lock.json` records the commit, bundle sha256s, lockfile sha256 and capability scan (`scripts/extension-scan.py`, so Python 3 is needed);
- Windows warnings: AppleScript or Swift modules, macOS-only manifests, Raycast's OAuth proxy.

The commands then show in search after **Reload BetterPalette**. **Needs a human:** the first real run downloads Node from nodejs.org and esbuild from npm. `-Plan` was run against svgl; the full run hasn't been.

**The Store** (`Extensions/ExtensionStore.cs`, the port of `ExtensionStore.swift`; `StoreWindow.cs`; `PaletteWindow.Store.cs`):
- **Extension Store** in root search (`cmd:store`) lists Raycast's store in the palette (the front page, or a search 300 ms after you stop typing), custom-drawn rows with icon, description, installs and Installed / Update tags. ↵ on one opens the **Store window** on it and starts the install flow; Ctrl+↵ opens its store page; Ctrl+R checks the installed extensions for updates (they come first, under Updates); Ctrl+O opens the Store window.
- **Settings → Raycast Extensions → Store**: Browse Store (the same window) and Check for Updates (each installed extension's listing, then its commit or source tree against the lock entry; Update… opens the window on it).
- **Install flow**, as on the Mac: the listing comes from `backend.raycast.com`; the extension's folder from GitHub at the listed commit (one tree call, then each file from `raw.githubusercontent.com`, checked against its git blob hash; symlinks, unsafe paths, `metadata/` and `media/` never written). `scripts\extension-scan.py` runs on it and the window shows what it found (with "New" on capabilities an update adds), its dependencies and how it will be sandboxed. Only after **Install** does `install-extension.ps1 <name> -From <temp> -Commit <sha> -Tree <tree> -Store <page>` build it (the build copies the script, the scan and the esbuild pins next to the exe into `installer\`), with `BP_HOME` set to the app's data folder. The temp source is deleted either way.
- Listings aren't filtered to Windows (most are listed for macOS only); a macOS-only one is marked and the script warns. The managed policy is checked before download and before install. Network only while the Store is open; never in test runs unless `BP_STORE_MOCK` points at a loopback mock.

**Settings → Raycast Extensions** (PowerToys card style):
- one card per extension, with a switch for all its commands, a checkbox per command (the Mac's `disabledCommands`), its preferences (saved at once; passwords to DPAPI), and what its scan found and how it's sandboxed;
- the sandbox switch, the Node runtime's state, and the extensions folder.

Logs go to `%LOCALAPPDATA%\BetterPalette\Logs\extensions.log`.

### Testing

- **`--selftest`** runs 25 named extension checks (`Extensions/ExtensionChecks.cs`, `SelfTestChecks.Extensions.cs`):
  - the framing round trip;
  - the view model of list, detail, form and grid render trees captured from the runtime (`windows/fixtures/renders`);
  - the sandbox probe, in an AppContainer and at low integrity (for extensions that run programs), and a fixture command run at low integrity;
  - the fixture end to end: list rows and sections, filtering, the dropdown, ↵ / Ctrl+↵ / an action's own shortcut, a no-view command's HUD + clipboard + LocalStorage, Detail markdown and metadata, a Form edited and submitted, the Grid, and the preferences form;
  - preferences with secrets in DPAPI; root search entries and Configure Extension; disabled commands leaving search; the Settings page.
  - Grid tiles: per-section style, arrows in two dimensions, images decoded lazily into the bounded cache (123 decoded, 24 kept at the 24 MB cap), emptied on hide, the workers ending.
  - AI.ask without a provider, without the capability and under a managed policy; then streamed from the local mock (`scripts/fixtures/ai_tools_mock.py`), with no tools or profile sent.
  - A PKCE sign-in against the same mock: the redirect through `ExtensionOAuth.Handle`, the code exchanged with the verifier, tokens in the SecretStore and in no file. This one run uses the low-integrity sandbox, because an AppContainer can't reach 127.0.0.1.
  - A menu-bar command: its tray submenu, the process ending by itself, clicks re-running it, the 10-minute timer, Deactivate.
  - `getSelectedFinderItems` (stubbed selection) and `getFrontmostApplication`; uninstall from Settings.
  - The mock checks are skipped (and say so in `checkNotes.extensionsMock`) when there is no python.exe.
  - Third milestone (`SelfTestChecks.Extensions3.cs`): WindowManagement against the host's fake world (the Mac's two displays and four windows: desktops, windows, the active one, a move across monitors, full screen, a fixed-size window and an unknown id refused, then refused without the capability); `runInTerminal` recorded instead of opened (the command shown, the PowerShell it would run, which PowerShell's own parser reads back as plain strings, a double quote and a missing folder refused); `Form.FilePicker` (the dialog's options, the chosen path submitted, typed paths); the Store against `scripts/fixtures/store_mock.py` (the Mac's mock): listing, search, tampered source refused, the fixture downloaded with every hash checked and scanned, `install-extension.ps1 -Plan` with the store's commit, tree and page, the palette's Store mode and ↵, the Store window's question and a recorded install, and the update check before and after the mock publishes v2. Nothing is installed.
  - BrowserExtension (`SelfTestChecks.Browser.cs`, three checks): the host's fake browsers (`Extensions/ExtensionBrowser.Fake.cs`: three Edge windows, two of them private, and two Chrome windows, one Incognito, with tab strips, address bars, a side panel, a docked DevTools and pages as UI Automation trees). The checks cover tab titles without status words, private titles and badges, addresses from the page or the bar, and a Firefox tree. The page comes out as markdown, text and HTML (escaped). The fixture's `browser` command runs end to end: tabs with only the active ones addressed, the same ids twice, content by default and by id, a background tab, `cssSelector` and a bad format refused, no private text anywhere. Then the browser you came from, a private window in front, the time limit (answered at 0.4 s while the read takes 1.5 s), and refusal without the capability. They also check that UIA's AriaRole and AriaProperties register with WPF's client.
  - `--verify-live` has **"browser extension: tabs and page text from a running Edge or Chrome (read-only)"**: skipped unless one has a window open (none is started). It reads every window's UI, then getTabs and getContent (text, markdown), and fails if a background tab got an address, the foreground window changed or any window's active tab changed. The report holds counts, lengths and times only.
  - `--ext-snapshot` also renders `palette-store.png` and `store-window-confirm.png` against the same mock.
  - The fixture list renders first in 0.35–1.2 s with Node 19 as the stand-in.
- **`BetterPalette.exe --ext-test <name/cmd|@fixture> [out.json]`** runs one command through the real host and sandbox, and reports rows, actions, requests, unimplemented calls and the isolation. An installed extension is copied into the test run's own folder first. For a grid it adds `grid`: the style, and the UI-thread cost of every wheel notch from top to bottom and of a few keystrokes.
- **`BetterPalette.exe --ext-snapshot <dir> [name/cmd]`** renders the fixture's list, Ctrl+K, detail, form, grid, tiles (top and scrolled) and preferences form, plus Settings → Raycast Extensions, as PNGs from the cloaked window. With an installed command (`svgl/index`) it also renders that grid, top and scrolled, with its real images: the one test tool that fetches images (only the tiles on screen, from the extension's own image hosts).
- **`BetterPalette.exe --sandbox-probe [out.json]`** reports what an extension process can and can't reach, in an AppContainer and at low integrity.

### Gaps against the Mac

- **No real extension tried yet**, because the pinned Node download needs approval. Node 19 ran the vendored runtime fine as a test stand-in; the pinned 22 is expected to behave the same.
- **Grid:** no render cache (the Mac shows last session's rows at once). A small bitmap is scaled up to its tile. SVG goes through `SvgLite.cs`, which doesn't draw everything: 4 of the first 42 svgl logos stay empty tiles (ossium, animate, docus-dark, kubernetes).
- **Menu-bar commands** have no icon or title of their own in the notification area: they are submenus of BetterPalette's tray menu, shown as they were at their last run. `interval`s under a minute run once a minute. With the tray icon hidden they have nowhere to show.
- **AI:** `model` and `creativity` are ignored (as on the Mac); there is no Apple Intelligence provider.
- **OAuth:** an extension that exchanges its code with a provider on 127.0.0.1 can't from an AppContainer (loopback is blocked); real providers are reached normally with the `network` capability. Not tried against a real provider yet.
- **Capability gates are stricter than the Mac's**, which gates only WindowManagement, BrowserExtension and native modules: here AI, sign-in and Explorer's selection need the scan to have found them too.
- **BrowserExtension:**
  - Background tabs have no `url` (`""`), and `getContent({tabId})` reads only a window's active tab: UI Automation shows only what's on screen, and switching tabs is off limits.
  - `html` is rebuilt from the accessibility tree, not the page's source, and `cssSelector` isn't supported. Markdown has no images: UIA gives an image's alt text but not its address.
  - Tab titles lose Chromium's status words only in an English UI. Private windows are recognised by English titles and badges ("InPrivate", "Incognito", "Private Browsing").
  - Chrome may build a page's tree only when a reader first asks, so the first `getContent` can be slow; an empty first answer gets one more look.
  - Only the fake browsers have been read by the agent that wrote it; Edge, Chrome and Firefox for real need `--verify-live` with one of them open (checklist step 60). Arc and Vivaldi are untried; Vivaldi draws its tab strip as a web page, so its tabs may not be found.
- **Not implemented on Windows** (the extension gets a clear error):
  - native `swift:` / `rust:` modules (Color Picker, movecursor, …) and `BP/pickColor`; FileSearch; `Application/getDefault` answers nothing.
- **WindowManagement:** monitors stand for the Mac's displays/Spaces; other virtual desktops aren't desktops here (no public API to list them); pixels, not points; "full screen" is maximize. Tried against the fake world and read-only on real windows; a real extension (window-layouts) hasn't been run.
- **`runInTerminal`:** arguments go through Windows PowerShell 5.1, which can't pass a double quote or an empty argument intact, so those are refused; `appId` (a terminal choice) is ignored; no real extension has called it yet.
- **Form.FilePicker:** Windows' dialog picks files or folders, not both (a field allowing both picks files). The dialog itself hasn't been driven by the self-test (no key is sent); its options and the result path are.
- **Store:** checked end to end against the local mock only; a real install from the Store needs the pinned Node and esbuild download on first use (as the script does), and each install or update check makes one or two `api.github.com` tree calls, whose unauthenticated limit is 60 an hour (the error says so; the files themselves come from `raw.githubusercontent.com`, which isn't counted). No icons in the palette's Store rows during test runs (remote images are off there). **Uninstall** is in Settings → Raycast Extensions: after a confirmation that lists what goes, it removes the extension's folder (bundles, preferences, storage), its support folder, its `extensions.lock.json` entry, its passwords and sign-in tokens in the SecretStore, its switches and pins in settings.json, its menu-bar commands and its AppContainer profile. The switch on each card turns all its commands off without removing anything.
- **Sandbox:**
  - extensions that run programs get low integrity (they can read your files), not an AppContainer;
  - no corporate proxy or CA handling (the Mac's CorporateNetwork); loopback is blocked;
  - `trash()` works only inside the extension's own folders (the Mac asks for anything else).
- `getSelectedText` hides and re-shows the palette for its Ctrl+C round trip (no UI Automation path yet). `confirmAlert` is a plain message box. Date fields are typed; there's no date or file picker.
- Toast actions show in Ctrl+K while the toast is current. A no-view command's toast actions aren't reachable once the palette has closed (as on the Mac).
- An action's own shortcut runs from the list and from Ctrl+K for letters, digits, ↵ and ","; other keys (arrows, punctuation) work from the list only.

## Rich clipboard, quicklinks 2.0, export and import, script folders (2026-10-05)

ROADMAP 5.8, 5.9, 5.15 and the rest of 5.21, on Windows first (the Mac is to port them: `PARITY.md`).

**Rich clipboard** (`ClipboardHistory.Rich.cs`)
- A text copied with formatting keeps its HTML Format and RTF. They're sealed in `clipboard-rich\<id>.bin` (AES-256-GCM, the clipboard key), one file per item, at most 1 MB of rich data per item (more than that: the text alone is kept). Nothing rich stays in memory: an item only remembers which formats it has, and the file is read when you paste or copy it back.
- ↵ pastes with the formatting; **Paste as Plain Text** is Shift+↵; **Paste as Rich Text** (Ctrl+Shift+V) shows on items that have formats. The preview's Information table has a Formats row.
- Privacy: rich formats are read only after the checks the text already passes, and `RichClip.Read` checks the data object again: `ExcludeClipboardContentFromMonitorProcessing`, `Clipboard Viewer Ignore` and `CanIncludeInClipboardHistory = 0` (what password managers set) give nothing. Editing an item (Ctrl+E) drops its old formatting.
- Settings → Clipboard History: **Primary action** (↵ pastes or copies; Ctrl+↵ does the other), **Text in images** (when idle / off: OCR now starts two seconds after the last image copy, at idle priority, and never when off; Copy Text (OCR) still reads one image on demand), and **Unlimited** in Keep items for. A managed `ClipboardMaxDays` wins over Unlimited; the 1,000-item cap stays.
- The filter bar has **Email**: text items that are one e-mail address.
- Keys in settings.json (shared names, for the Mac to adopt): `clipboardKeepForever`, `clipboardPrimaryAction` (`paste` | `copy`), `clipboardOcr` (`idle` | `off`). Unlimited is its own key because the Mac reads `clipboardRetentionDays: 0` as "delete everything".

**Quicklinks 2.0** (`PaletteWindow.Quicklinks.cs`, `BrowserTab.cs`)
- Several arguments: `https://github.com/{argument name="repo" default="core"}/issues?q=is:{argument name="state" options="open, closed"}`. Each is asked in the field, the snippets' prompt: options as rows, the default prefilled. Text typed after the keyword fills the first one. A link with a single plain `{argument}` works as before.
- A custom icon per quicklink (`icon`): an emoji or an image file (png, ico, jpg, bmp, gif; decoded off the UI thread). Empty: the site's own favicon (never fetched for private domains), or the file's icon.
- **Create Quicklink from Browser Tab**: over Edge, Chrome, Brave, Vivaldi or Firefox, it reads the address bar with UI Automation (read-only, on a worker thread, 1.5 s at most, never inside the page), then asks for a name and a keyword. Browsers hide `https://`, so a bare host gets it back; an `http://` page whose scheme the browser hides is saved as https.
- **Save as Quicklink**: Ctrl+S on a typed URL, and in Ctrl+K on a link in clipboard history. A link you already have isn't added twice.

**Export and import** (`Exchange.cs`; Settings → Import)
- Export writes snippets, quicklinks or every setting as JSON (`{"betterPalette": "settings", …}`). No secrets: the AI key, MCP environments and extension preferences are in `secrets.dat` and the clipboard in its own store, none of which is read; anything in the settings named like a secret (`env`, `token`, `apiKey`, `password`…) and credentials in the AI endpoint's URL are removed as well.
- "Import a File…" reads those files and merges: a quicklink to the same link or a snippet with the same text is skipped; a keyword, alias or hotkey that's taken stays with its owner. A settings file also brings its preferences; lists and tables only gain what's missing; the palette's position doesn't come over. `settings.json` is copied to `settings.json.before-import` first, and a managed policy still wins.
- A Raycast JSON export also brings command **aliases and hotkeys**, in the two shapes the reference importers read (`builtin_package_rootSearch.rootSearch` with `"Command-Shift-9"` hotkeys, and `settings.commands` with structured hotkeys). Commands are matched to apps by name, quicklinks by name, and Clipboard History, Search Emoji and Lock Screen. ⌘ and ⌃ become Ctrl, ⌥ Alt; a hotkey that would be Ctrl or Ctrl+Shift with a plain key is skipped (it would take Ctrl+C away from every app). Not checked against a real export yet.

**Script commands** (`ScriptCommands.cs`, `ScriptWatcher.cs`)
- `currentDirectoryPath` and image icons were already there. New: more folders (Settings → Keywords & Aliases → More script folders, `scriptsDirectories`), and live reload: a FileSystemWatcher per folder, one reload half a second after the last change, script and icon files only, disposed on quit.

## Run (2026-10-07)

Raycast's Windows "Run" page (research/raycast-manual-gap.md §29): Win+R in the palette. Windows only; the Mac has no equivalent to port. `RunTargets.cs` (rules, PATH list, launcher, histories), `PaletteWindow.Run.cs` (rows, mode, keys), `SettingsWindow.Run.cs`, `Settings.Run.cs`.

- **Root search:** a "Run" row for what reads as a command. First: a runnable extension (`.exe .cmd .bat .ps1 .msc .cpl`, `.com` only when it's on PATH, so `google.com` stays a site), `%VAR%` paths, `shell:` folders, a quoted path, or a program on PATH with argument-looking text (`/`, `-`, `\`, `:`, `.`, `%`, `=`, a digit…: `ping 1.1.1.1`, `cmd /k dir`, `code .`). After the results, before the fallbacks: a program on PATH alone (`cmd`, `regedit`, `notepad`, `control`) or followed by plain words (`calc history`, `control panel`, which are more likely searches). The row shows the program's path (and its icon) or the expanded folder.
- **Per keystroke:** `RunTargets.Classify` is span checks plus a hash lookup in the PATH list: no allocation (a self-test check counts the bytes), no disk. The PATH list (every PATHEXT file plus `.msc`/`.cpl` in the PATH folders, and App Paths: ~1–2k names) is read on a thread-pool thread the first time root search is used, never at startup, and again after ten minutes; until it lands only the obvious forms get a row, and the list refreshes when it does.
- **Files:** `\\server`, `\\server\share` and `C:\…\app.exe [arguments]` jump into Files as paths do; a Run row is first there ("Open on the network" for a share).
- **Keys:** ↵ runs (ShellExecute, from your home folder, as Win+R); Ctrl+↵ copies the command; Shift+↵ runs in a console that stays open (`cmd /s /k "…"`); Ctrl+Shift+↵ runs as administrator with the `runas` verb (Windows' own UAC prompt; cancelling it is not an error). The first word is the program unless the line is quoted or a longer prefix is an existing path (`C:\Program Files\App\app.exe --flag`). `%VARIABLES%` are expanded from the process's environment, the signed-in user's. A `.ps1` runs in Windows PowerShell (`-NoExit -File`, under the execution policy, never `Bypass`) instead of opening in Notepad.
- **The Run mode** (`cmd:run`, keyword `run`, or `>` typed first in root search): the typed line first, then BetterPalette's run history (`run-history.json` in the local data folder, 50 lines, newest first), Win+R's history (`HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU`, read only, in MRUList order; Settings can turn it off: `windowsRunReadMru`), and the custom run commands. Tab puts the selected line in the field; Ctrl+D removes a line from BetterPalette's history (not from Win+R's).
- **Decision: RunMRU is never written.** The Mac has no Run, so there's no shared decision to follow; Explorer's MRU format (value letters plus `MRUList`) is undocumented, and Win+R keeps its own list. BetterPalette keeps its own history instead.
- **Custom run commands** (`windowsRunCommands`: `{id, name, command, shell: "" | "cmd" | "powershell" | "pwsh", keepOpen}`; Settings → General → Run): root entries `run:custom:<UUID>` with an alias (the shared `aliases`) and a hotkey (Keywords & Aliases) like any command. A shell runs the line as `cmd /s /c|/k "…"` or `-EncodedCommand` (no quoting problems), `-NoExit` to keep it open.
- **Tests never run anything:** in any test run (`--selftest`, `--snapshot`, `--perf`) `RunLauncher` records the plan instead of starting it (the self-test reads the records), the PATH list is a made-up one and RunMRU is never read (`RunMru.Fake`).

## Root search options (2026-10-07)

Raycast settings from research/raycast-manual-gap.md §1 and §6, on Windows first (keys start with `windows`; PARITY.md lists them for the Mac). `Settings.RootOptions.cs`, `PaletteWindow.RootOptions.cs`, `SettingsWindow.RootOptions.cs`.

- **Search sensitivity** (`windowsSearchSensitivity`: `low` | `medium` | `high`; Settings → General → Search). The core is shared with the Mac and keeps its one strictness, so `RootSensitivity.cs` filters its answer in the shell, per query word, against the title or the item's indexed keywords (`CoreIndex.KeywordsOf`): **Low** (default) is everything the core finds, as before; **Medium** drops scattered letters (a run anywhere, `fari` → Safari, or runs that each start a word, `clhi` → CLipboard HIstory; `chrm` no longer finds Chrome); **High** keeps word starts and initials of neighbouring words (`hist`, `vsc`, `vscode`, `wm`). An alias typed exactly always keeps its command; answers, URLs, bangs and fallbacks are never filtered. Spans and a stack buffer: nothing allocated (a check counts), nothing done at Low. Semantics as openray's (Low = today's behaviour, `.examples/openray/src-tauri/src/application/search.rs:62-80`), with word starts instead of score cut-offs.
- **Compact mode** (`windowsCompactMode`; Settings → Palette → Appearance): on the empty root search the window is only the search bar (66 × paletteScale); typing, another mode, ↓/PgDn or Ctrl+K bring the full window back, at once (no animation). Showing the palette does the same work as before on a smaller window, so hotkey → first frame doesn't grow; the first keystroke pays one window resize.
- **Destructive actions in red** in Ctrl+K: `PaletteAction.Destructive`, from the title's first words (Delete, Remove, Uninstall, Quit, Force Quit, Clear, Reset, Forget, Kill, End Task, Empty, Discard, Move to Recycle Bin, Shut Down, Restart, Sign Out… as a whole word), or an extension's `Action.Style.Destructive` (`Danger`). A DataTrigger in the panel's template (`#FF6B63`).
- **More folders for apps** (`windowsAppFolders`; Settings → General → Apps): each folder and two levels below, on the index thread: shortcuts as the Start Menu's, `.exe` files named by their file description; installers, uninstallers, updaters and crash reporters left out; at most 500 a folder; a name already found isn't added twice. `AppFolders.cs`. Changing the list rescans.
- **An app's hotkey hides it when it's in front** (`windowsAppHotkeyToggles`, on by default; Settings → General → Apps): an app's own command hotkey, pressed while that app is the foreground app, minimizes its window (the root owner) instead of starting it again, so Windows brings back the window before. Matched by exe path (a shortcut through its target), and Store apps by AppUserModelID (`GetApplicationUserModelId`, looking through ApplicationFrameHost). The self-test checks it with stand-ins for the foreground window and for minimizing.

## Operations: diagnostics and more (2026-10-11)

ROADMAP Phase 6 items for running BetterPalette on many PCs, Windows first. Checks: `SelfTestChecks.Ops.cs`. Root commands: `PaletteWindow.Ops.cs`; Settings cards: `SettingsWindow.Ops.cs`.

- **Shared keys (the other half of 6.11):** the files, fallback, emoji and screenshot keys are the Mac's unprefixed ones now (Phase 5 section above).
- **Diagnostics (6.21, `Diagnostics.cs`).** The **Diagnostics** command (`cmd:diagnostics`) and Settings → About → **Save diagnostics…** ask where to save (a save dialog), then write a .zip off the UI thread and select it in Explorer: `about.txt` (version, Windows edition and build from the registry, .NET, memory, elevation, folders, the managed policy's summary), `hotkeys.txt` (`App.HotkeyStatus`: each hotkey and whether it went to RegisterHotKey or the keyboard hook, the hook's and the snippet hook's state, the remote-desktop pause, then `HotkeyClashes.Problems`: refused and shared hotkeys), `settings.json` (as the settings export: the user's own values, `Exchange.Scrub`), `logs/*.log` (the last 256 KB of each in `%LOCALAPPDATA%\BetterPalette\Logs`), `selftest.json` (the newest `%TEMP%\BetterPalette-tests*\selftest.json`: when, the OS, checks passed, the failing ones, the notes; not the queries). Everything goes through `Diagnostics.Redact`: every value in `secrets.dat` of 8 characters or more and the string leaves of the JSON ones (MCP environments, headers, OAuth state), known token shapes (`sk-`, `ghp_`, `github_pat_`, `xox?-`, `AKIA`, `AIza`, `glpat-`, JWTs), `Bearer`/`Basic`/`token` values, secret-named query parameters and JSON fields, user:password in links, and any run of 32+ letters, digits, `_` or `-` with both letters and digits that isn't a UUID; the profile folder becomes `%USERPROFILE%`. Nothing is sent; no network code. Windows has no Secure Input; the closest thing, elevation (hooks don't see keys typed into elevated windows), is in `about.txt`.
- **Scheduled export (6.22, `ScheduledExport.cs`).** `windowsScheduledExport` = `{every: "off" | "daily" | "weekly", folder: "" (= Documents\BetterPalette Backups; ~ and %VARIABLES% work), keep: 10}`; Settings → Import & Export → Scheduled export (with Change…, Open, Export now and the last/next time). The file is `Exchange.ExportBackup`: the settings export (no secrets) plus the snippets, `BetterPalette backup yyyy-MM-dd HHmm.json` (` 2`, ` 3` within the same minute); Import a File… takes both parts on either OS. After each, scheduled files past the newest `keep` go to the Recycle Bin (`Microsoft.VisualBasic.FileIO`, no confirmation); files not named that way are never touched. No state of its own: the last time is the newest file's name, so it catches up after the PC was off and works with a folder synced between PCs. Off costs nothing (no timer, no thread); on, one one-shot `System.Threading.Timer` set to when it's due, an hour at most (sleep, clock changes), and a minute at least after start or switching on. The settings and snippets are read on the UI thread, the folder and file on the pool. A folder you chose that's gone (an unplugged drive) is reported on the card, never recreated.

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
- **System commands:** the Mac's set but Eject (see "System commands" above), and the `volume 40` answer.
- **Clipboard history:** text, links, colours, images and files; a clickable type-filter bar (All, Text, Link, Image, File, Color; Tab or Ctrl+T); a framed preview with an "Information" table; "Paste to <app>" naming the window you came from; Open Link, Open and Show in Explorer for files, pin, delete, paste; paste as plain text into the previous window via `SendInput`; Edit…, Rename…, the paste stack, and searchable text in images.
- **Screen tools:** Copy Text from Screen and Pick Color.
- **Answers:** colour formats, time-zone conversions, date maths and discounts, as cards (see "What you can type").
- **Quicklinks:** web links, deep links, files and folders; Open With; tags; every quicklink is in root search, not only those with a keyword.
- **App:** tray icon (Open / Clipboard / Caffeinate ✓ / Reload / Settings / Quit, and it survives an Explorer restart); launch at login (HKCU `Run`); single instance (a second launch shows the palette); `--selftest`.
- **Round 3:** Calculator History, query history (↑), query pins, favourites, Reset Ranking, Remove from Recents, Search Fonts, Caffeinate, Quit All Applications / Except Frontmost, Auto Quit, image conversion, double-tap to open, OCR (`Windows.Media.Ocr`) and Ask AI basics (Ollama, OpenAI-compatible, Anthropic; streamed; the key under DPAPI).

- **AI:** Search Selection, AI commands, agents, screen awareness, the translation card, MCP tools, skills, About you and memory (see "AI beyond the chat").
- **Script commands, managed settings, the welcome tour, import and favicons.**
- **Desktop:** menu items, screenshots, displays, uninstall, CPU/memory pills, drag and drop, Ctrl+M (see "Desktop").
- **Raycast extensions, first and second milestones** (see [Raycast extensions](#raycast-extensions)).

**Not ported yet** (tracked in `PARITY.md`): the rest of Raycast extensions and the end-of-tour confetti (`Celebration.swift`). The core, and therefore ranking, is the same on both machines.

**Skipped on purpose:**
- **QR codes** ("Scan QR Code…"): Windows has no in-box QR decoder (`Windows.Devices.PointOfService` needs a barcode-scanner device), and the rule is no packages.
- **HEIC output:** Windows has no in-box HEIC encoder. HEIC and WebP files can still be *read* when the Store codecs are installed.

**Known limitations:**
- **Emoji are drawn in colour by hand** (`EmojiArt.cs`): WPF can't draw colour fonts, so the palette reads Segoe UI Emoji's COLR/CPAL layers (the flat, version-0 ones) and fills each layer's outline in its colour. Emoji the font has no colour layers for (flags) stay monochrome.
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
- **Switch Windows can't name virtual desktops** (only "Other Desktops"): the documented `IVirtualDesktopManager` only says whether a window is on the current one; names and switching are in an undocumented interface that changes between Windows builds.
- **A minimized Store app's window** (Calculator, Settings…) is named by its title and shows the frame host's icon: Windows parks its content elsewhere while it's minimized, so its own process can't be found. Quitting it closes just that window, and it can't be force quit.
- **Window commands can't move elevated windows** unless BetterPalette runs elevated too (UIPI); the HUD says so. Apps that keep their own size steps (terminals) end up a few pixels off, as on the Mac.
- **Force Quit** ends every process of that app that owns a listed window, after a confirmation. Explorer, the shell and Store frames are refused.

- **Minimize Others / Restore Minimized Apps** stand in for the Mac's Hide / Unhide: Windows has no hidden-app state. Restore only knows what it minimized since BetterPalette started.
- **Copy Text from Screen** leaves the screenshot on the clipboard when no text is found (the Snipping Tool put it there). Esc in the Snipping Tool can't be detected; a copy of another image within 60 s would be read instead.
- **Background OCR** loads the WinRT projection (about 25 MB on disk) a few seconds after launch when the history holds images not read yet; once all are read, it only loads for new images.
- **Toggle Dark Mode** sets apps and Windows to the same mode (a "Custom" split is lost).
- **Snippet expansion can't see every password field.** Classic Win32 password boxes are skipped; browser and XAML password fields aren't detectable without UI Automation, so a keyword typed there would expand (password managers are never watched at all). Injected input (remote tools, on-screen keyboards) isn't watched. Caps Lock is read from the hook thread's view of the keyboard, which can lag; it only changes the case of letters in a keyword.
- **`{datetime}`** is "Mar 15, 2026 at 2:05 PM" in English as on the Mac, and "date, time" in other languages (the Mac's ICU phrasing isn't available). Without `format=`, dates follow the culture's long date without the weekday and with short month names.
- **Snippet paste through the palette** (↵) leaves the text on the clipboard and in history, as on the Mac; only expansions put the clipboard back.
- **Menu items, classic menus:** an item's enabled state is what the app last set; apps that enable items only as a menu opens show them as they were then (disabled ones are left out, as on the Mac). Owner-drawn items without text aren't listed. Posting `WM_COMMAND` to an elevated window is blocked (UIPI).
- **Menu items, UI Automation:** a WPF app comes to the front while its menus are read (the palette stays up and takes the focus back) and its items have no shortcuts. Reading opens each menu of the app for a moment (visible behind the palette); menus nested more than two levels down aren't read. Reaching a Chromium or Electron window through UI Automation turns on its accessibility tree, which costs it some memory. The menu bar is looked for in the window's first eight levels only.
- **Dropping files on the palette** needs it to stay open while you drag from Explorer: turn off "Close when clicking outside it", or it hides when Explorer takes the focus.
- **Display presets** remember monitors by their device path: the same monitor on another port or dock may count as another one.
- **Uninstall leftovers** are found by name (the app, its exe, `publisher\app`): an app that keeps data under another name leaves it behind; generic names (Update, Launcher, App…) are never listed.
- **CPU and memory pills** count every process with the app's exe; a helper with another exe (some updaters, crash handlers) isn't included. Store apps from `shell:AppsFolder` get no pills in root search (their process isn't known from the row).

## Not verified on macOS

All of the following compiles; none of it has run:
- **Runtime:** the P/Invoke signatures against the real DLLs, shell COM interop, `RegisterHotKey`, `AddClipboardFormatListener` and the clipboard formats, `SendInput` paste, DPAPI, `Shell_NotifyIcon`, and the cloak/`SW_SHOWNA` trick under WPF.
- **Round 3 runtime:** `SetThreadExecutionState`, `EnumWindows`/`WM_CLOSE` and the window filter (cloaked, tool and shell windows), `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)`, `SetWindowsHookEx(WH_KEYBOARD_LL)` and its message loop, WinRT activation of `OcrEngine` and `BitmapDecoder`, WIC encoders, `Fonts.SystemFontFamilies` from a background thread, and `HttpClient` streaming. The pure parts (the tap detector, Auto Quit's rule, the AI wire formats and line parser, the history files, the settings keys) were checked on this Mac in a scratch console.
- **Look:** acrylic/Mica with `WindowChrome`, the Segoe Fluent Icons code points, fonts, spacing and colours, and corner rounding.
- **Behaviour:** focus stealing (`SetForegroundWindow` plus the `AttachThreadInput` fallback), positioning across mixed-DPI monitors, Store-app launch through `explorer.exe shell:AppsFolder\…`, and Settings page commands.
- **Performance:** hidden memory, hotkey to first frame, and keystroke latency. These are the SCOPE budgets: ≤ 30 ms show and ≤ 1 frame keystroke. research/architecture.md allows ≤ 70 MB hidden for a .NET shell.
- **build.ps1:** it was never executed, because there is no PowerShell here.

## PC test checklist

**Since 2026-10-05, `--verify-live` covers part of items 49–52 on the real PC** (see [Live verification](#live-verification)); each of those items says below what's covered and what still needs a person. Items 41–48 (windows, sound, desktop commands, the screen tools, pasting) still need a person throughout: they send keys, change the PC's state or need eyes on the screen.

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
   - `checks` are all `ok` (`windows/test.ps1` asserts them). `checkNotes` says what the read-only ones saw: `audio` (the current volume, unchanged), `clipboardOcr` (`read "BetterPalette 2026"`, or `skipped` without an OCR language) and `pickColor` (each monitor's capture size, in pixels).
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
    - `recycle bin` opens it in Explorer.
    - `restart` and `shut down` ask first. Cancel them.
    - The rest are items 41 and 42.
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
41. **Switch Windows** (`win` and a space):
    - The self-test's `switchWindows` line counts the windows by group and lists their apps; its `checks` cover the filter, order, search and both palette modes on made-up windows.
    - Your windows are listed with their apps' icons, the current desktop's first in Alt+Tab order. Minimize one (it moves under "Minimized"); make a second virtual desktop (Win+Ctrl+D) with a window on it: it's under "Other Desktops". Tool windows, the taskbar, the desktop and BetterPalette never appear.
    - `win note` finds Notepad by app name; a word from a browser tab's title finds that window.
    - ↵ switches (a minimized window comes back; one on another desktop switches desktop). Ctrl+↵ minimizes without the palette losing focus, again restores. Shift+↵ maximizes and leaves. Ctrl+Shift+W closes (Notepad with unsaved text asks). Ctrl+Q quits every window of that app. Ctrl+K → Force Quit asks first. Ctrl+Shift+C copies the title.
    - Close the palette and reopen it with `win `: the list is there at once and updates in place.
42. **Running Applications** (`ra` and a space): one row per app, "Active" on the one you came from. Ctrl+↵ quits it, Shift+↵ minimizes all its windows, Ctrl+K → Keep Running on Quit All adds it to Settings → Window Management → "Quit All leaves these running", and then Quit All Applications leaves it open.
43. **Window commands:** Settings → Window Management → Window commands on. From Notepad: `left half` puts it on the left half of the monitor's work area, flush with the edges and the taskbar (no 7 px gap from the invisible borders); again → a third, again → two thirds. `restore` puts it back. Gap 16 px: halves leave 16 px between them and at the edges. A maximized window is restored first. `next display` on two monitors with different scaling keeps it in the same relative spot at the right size. `toggle fullscreen` maximizes and restores. Add a custom layout "Left 60%": searching it applies it.

44. **Sound and media** (`--selftest` only reads the volume; these change it):
    - Play music in a browser. `play / pause` pauses and resumes it; `next track` / `previous track` skip.
    - `volume up` / `volume down`: the HUD says "Volume 56%"-style values in sixteenths, and the taskbar slider moves. `toggle mute` says "Muted" / "Sound on". `volume 40` ↵ sets 40% (and unmutes).
    - `toggle microphone mute` says "Microphone muted"; Settings → System → Sound → the microphone shows muted (in Teams/Zoom too). Run it again: "Microphone on".
45. **Desktop:**
    - `show desktop` minimizes everything like Win+D; again brings it all back.
    - With Notepad, Paint and Calculator open, from Notepad: `minimize all apps except frontmost` leaves Notepad. `restore minimized apps` brings back Paint and Calculator (not a window you had minimized before).
    - `turn off displays`: the screens go dark half a second later; moving the mouse wakes them.
    - `start screen saver` starts the one set in Settings → Personalization → Lock screen → Screen saver, or the HUD says none is set.
    - `toggle dark mode` flips apps and the taskbar between light and dark; again flips back. `toggle hidden files in explorer`: an open Explorer window shows hidden files (HUD "Hidden files shown"); again hides them.
    - Settings → General → "Quit All Applications leaves these running": add `mspaint`; Quit All keeps Paint open.
46. **Copy Text from Screen:** run it: the Snipping Tool's crosshair appears. Drag over some text: the HUD says "Copied N lines of text", the text pastes, and clipboard history has the text but not the screenshot. Run it and press Esc: nothing happens, nothing is recorded. With clipboard history off it still works.
47. **Pick Color:** run it on two monitors with different scaling: each screen freezes with a crosshair, a loupe follows the pointer on whichever screen it's on, its middle cell and HEX match the pixel under the pointer (check against Paint's eyedropper), arrows nudge one pixel. A click copies the HEX (HUD "Copied #…") and opens the palette on the colour's rows. Esc or a right-click closes it with nothing copied. Alt+Tab away also cancels.
48. **Clipboard extras:**
    - On a copied text, Ctrl+E opens the editor; change it, Ctrl+↵: the history shows the new text, and searching the old text finds nothing.
    - Ctrl+R names it "Invoice": the row shows "Invoice", the Information table has "Name", and `cb invoice` finds it.
    - Ctrl+Shift+↵ on three items: they say "Stack 1…3" and the footer "stack 3". Alt+↵ pastes the three, one per line, into Notepad; the stack is then empty, and the joined text isn't a new history item.
    - Copy a screenshot of text (Win+Shift+S). A few seconds later, `cb <a word in it>` finds the image; Ctrl+Shift+C copies its text; Shift+↵ ("Paste Text in Image") pastes it. Restart the app: the image text is still searchable (stored sealed in `clipboard.db`).
    - Ctrl+A/C/V/X/Z still edit the search text in clipboard history.
49. **Snippets (not run by the agent that wrote them: no keystrokes were sent to the desktop). Still all for a person:** `--verify-live` only covers reading a selection through UI Automation (item 50).
    - `sn ` lists "Today's date" and "Shrug" with a preview on the right. ↵ on Shrug pastes `¯\_(ツ)_/¯` into Notepad; Ctrl+↵ copies it.
    - Ctrl+P pins (it moves under "Pinned"), Ctrl+Shift+D duplicates, Ctrl+D asks "Delete …?" with Delete Snippet / Cancel, Ctrl+E opens Settings → Snippets with its editor. Tab cycles tags.
    - A snippet `Hi {argument name="who" default="Bob"}, {cursor}!` asks "Who" (Bob selected), pastes `Hi Bob, !` and leaves the caret before `!`.
    - `{selection}`: select a word in Notepad, open the palette, paste a snippet `[{selection}]`: `[word]` replaces it; clipboard history gets `[word]` (the pasted snippet, as on the Mac) but never `word` alone. In Windows Terminal, `{selection}` is empty and nothing is interrupted.
    - Settings → Snippets → Expand keywords as I type. In Notepad, `;date` becomes today's date; the clipboard (Win+V too) is unchanged afterwards. With "After a space or punctuation (kept)", `;date ` expands and keeps the space. In a classic Win32 password box or in KeePassXC, nothing expands. Typing stays as fast as before.
    - The same `snippets.json` on the Mac (copy it over, or restore a backup) lists the same snippets.
50. **AI beyond the chat (not run by the agent that wrote it: no real window was read or captured, no provider called; the self-test drives the tool loop against `scripts/fixtures` on 127.0.0.1). Covered by `--verify-live`: the selection read from a real Notepad through UI Automation (whole document, a phrase, nothing selected), and a `PrintWindow` capture of that window. Still for a person: everything below that pastes, sends Ctrl+C, calls a provider or uses the Snipping Tool:**
    - Select a sentence in Notepad, open the palette, `fix spelling` ↵: the palette steps aside for a moment, comes back in the chat titled "Fix Spelling and Grammar", and the answer streams. Shift+↵ (Replace Selection) replaces the sentence; Ctrl+↵ copies. The same in Edge (a page's text and a text box), Word and VS Code; with nothing selected the HUD says "Select some text in Notepad first". Clipboard history records nothing from the round trip.
    - `search selection` with `100 usd` selected shows the conversion; with two files selected in Explorer it lists them ("2 Files").
    - Windows Terminal: select text, `search selection` finds it (UI Automation) and the running program is not interrupted.
    - `ask ai about front window` over a Settings window: "📎 Screenshot attached"; ask "what page is this?" with a vision model (Anthropic, `gpt-4o-mini`, or Ollama `llama3.2-vision`). `…screen area` opens the Snipping Tool; `…screen` takes the monitor you were on.
    - `good morning in french` shows "Translating…", then the card "good morning → Bonjour"; ↵ copies.
    - Settings → AI → MCP servers → Import from Claude Desktop (if `%APPDATA%\Claude\claude_desktop_config.json` exists), or Add server `npx -y @modelcontextprotocol/server-everything`, switch it on, Connect: "Running · N tools: …". Ask "add 2 and 3 with your tools": the chat asks "Allow everything · add?"; ↵ runs it, Ctrl+↵ always allows (listed under "Always allowed"), Esc declines. No console window appears; quitting BetterPalette ends `node.exe`.
    - Add an agent with instructions "Answer in French"; type its name ↵: the chat shows its name and instructions, answers in French. `ai ` afterwards is a plain chat again.
    - Put `%USERPROFILE%\.claude\skills\demo\SKILL.md` (front matter `name: demo`, `description: …`): Settings → AI → Skills lists it; asking for that task shows "📘 Using skill demo".
    - About you "I'm in Toronto; metric units" and memory on; "remember that I like tea" shows "🧠 Remembered: …", Settings lists the fact; `icacls %LOCALAPPDATA%\BetterPalette\ai-memory.json` shows your account only.
51. **Script commands, managed settings, import, favicons, welcome tour (2026-10-03; the agent that wrote them didn't launch the app or send input, so none of this was seen on screen). Covered by `--verify-live`: scripts run for real in every interpreter (arguments, exit codes, time limit), the importers against this PC's files, one real favicon fetch with the private and local hosts refused, the real policy keys read and the ADMX/ADML pair checked, every tour page rendered in light and dark. Still for a person: the tour opening by itself and its hotkey, the script prompts and HUDs in the palette, icons appearing on rows, and Group Policy on a test PC:**
    - First run with an empty `%APPDATA%\BetterPalette` (or `onboardingDone` removed from settings.json): the welcome tour opens by itself, in Mica, following light/dark. Pick Alt+Space on page 2: Alt+Space opens the palette afterwards. On the last page press the hotkey: the tour closes and the palette opens. It doesn't come back on the next launch; tray → Welcome Tour… reopens it.
    - `say hello` ↵ asks "Name (optional)"; type `Taha` ↵: the HUD says "Hello, Taha!". A `fullOutput` script (say `Get-ChildItem`) in the scripts folder, after Reload, shows its listing in the palette; ↵ copies it. An `inline` script's last line shows as its subtitle. A `.py` without Python says so in the HUD; a `.sh` runs with Git Bash.
    - A script with `{"type": "password"}` shows bullets as you type; one with `needsConfirmation` asks "Run …?".
    - Settings → Import lists what's on this PC (Flow Launcher, PowerToys Command Palette, AutoHotkey, a `raycast*.json` on the Desktop); Import adds them once ("Up to date" the second time). Import a File… with a CSV adds quicklinks.
    - Copy `https://github.com/` and open `cb `: the row shows GitHub's icon after a moment; a quicklink to a site shows its icon. Add `github` to Settings → Privacy → Private domains, delete `%LOCALAPPDATA%\BetterPalette\favicons\github.com.png`, restart: no icon. Nothing is requested for `localhost` or an IP.
    - **Managed settings (admin, on a test PC):** copy `docs\managed\BetterPalette.admx` to `C:\Windows\PolicyDefinitions` and `en-US\BetterPalette.adml` to its `en-US`. In `gpedit.msc` → Computer Configuration → Administrative Templates → BetterPalette → AI: "Require an AI provider" = Ollama, "AI model" = `llama3.2`; Clipboard history → "Keep clipboard history at most" = 7. Restart BetterPalette: Settings → AI shows the provider and model greyed with "Managed by your organization", Clipboard History offers at most 7 days, About and Privacy show "Managed settings", and settings.json still has your own values. Set them back to Not Configured and restart: your choices come back.
52. **Desktop features (PARITY 16–20; not run by the agent that wrote them: no menu was opened or run, no display changed, nothing uninstalled, dragged or recycled). Covered by `--verify-live`: menus read and run in a classic helper, a WPF helper and Windows 11 Notepad, 7-Zip's read; the real Screenshots folder with thumbnails, OCR and date words; display modes with `CDS_TEST`; real apps matched to Uninstall entries and the Recycle Bin on a throwaway folder; the pills' numbers against `Process`. Still for a person: the palette's side of each (rows, pins, the flicker of menus being read, the focus coming back), other apps' menus (Electron, Qt, Office), a real resolution change, a real uninstaller, drag and drop, Ctrl+M:**
    - `--selftest`'s `checkNotes` say what the read-only parts saw: `menuItems` (a classic menu bar found among your windows), `displays` (each monitor's modes), `uninstall` (entries read), `screenshots` (the folder and its count), `appStats` (this process's pills), `contextMenu` (items for a .txt file). `--snapshot <dir> menu,menu-actions,displays,screenshots,running` renders the modes (the menu one is a made-up Notepad's).
    - **Menus, classic:** open Notepad++ (or Paint, 7-Zip, Regedit). `m ` lists File › New… with shortcuts; `m save as` finds it; ↵ runs it in the app. Ctrl+Shift+P pins "File › Save": it's first under "Pinned"; close and reopen the palette over the app with an empty search: "Save" under the app's name; ↵ saves. Settings → Window Management → Pinned menu items lists it; remove works.
    - **Menus, UI Automation:** over Windows 11 Notepad, VS Code, a WPF app: `m ` shows "Reading Notepad's menus…", the app's menus flicker open and closed, then its items list. The palette stays open and focused while that happens. ↵ on one runs it. An app with no menu bar (Edge) says it has none.
    - **Screenshots:** take a screenshot of some text (Win+PrtScn). `Search Screenshots` lists it first with a thumbnail and the preview; the footer counts down "Reading text in N screenshots…"; a word from it finds it; `october` finds this month's. Restart: nothing about the text is on disk (`%LOCALAPPDATA%\BetterPalette` has no new file).
    - **Displays:** `Change Display Resolution` lists each monitor under its name, the current mode marked. ↵ on another: the screen switches, "Keep these display settings?" counts down from 15; wait: it goes back. Again and press Keep: it stays. Ctrl+S saves "Work"; change resolution in Windows Settings; ↵ on "Work" restores every monitor. Two monitors: both change at once.
    - **Uninstall:** Ctrl+K on an app you don't need (7-Zip, a small utility) → Uninstall…: "Run 7-Zip's Uninstaller…" and its AppData leftovers with sizes. ↵ asks, then the app's own uninstaller opens (UAC if it needs it). Afterwards the empty search has "Move 7-Zip's Leftovers to the Recycle Bin…"; ↵ lands on that row; ↵ asks, then they're in the Recycle Bin (restorable) and the row is gone. A Store app opens Settings → Installed apps.
    - **Pills:** `ra ` shows "CPU x%" and "Mem x MB" on each app, updating every second; root search for an open app shows them too. Settings → Palette → CPU and memory off: they disappear. Task Manager: BetterPalette's CPU stays near 0 while the palette is hidden.
    - **Drag and drop:** drag Notepad's row or a file from `f report` onto the desktop: a shortcut / copy appears. With "Close when clicking outside it" off, drag two files from Explorer onto the palette: "2 Files", with Open, Show in Explorer, Ctrl+M.
    - **Ctrl+M** on a file: Explorer's menu at the row (Open with ▸ fills in, Send to ▸, Properties opens), then the palette's actions; Esc closes it and the palette stays.
53. **Phase 5 items (2026-10-05; nothing here was typed, pasted or run on screen by the agent that wrote them):**
    - **Perf first:** `.\windows\test.ps1` with the perf run. Keystroke p95 must stay ≤ 16 ms and hidden memory ≤ 60 MB with "Files in root search" on (the default). If hidden memory is over, compare with the switch off.
    - **Files in root search:** type the name of a document: after a short pause up to five rows appear under "Files", with icons, after apps and commands; typing on never stutters, and the selection doesn't jump when they arrive. ↵ opens one, Ctrl+↵ shows it in Explorer. `2+2`, `!yt cats` and `ddg cats` show no file rows. Settings → General → Files and fallbacks: switch it off (rows gone); add a folder outside your home folder that Windows indexes (its files are found, also in `f `); Hidden files on: `~\` lists dot folders.
    - **Recent files:** open a text file from Explorer, then the palette: it's first under "Recent Files" on the empty search (a moment after the first opening). Switch it off in Settings: the section is gone.
    - **Fallback commands:** Settings → General → Fallback commands: switch "Search DuckDuckGo" on and move it to the top, switch "Search Files" off. Type `zzzz qqqq`: "Search DuckDuckGo: zzzz qqqq" is first under "Use … with…" and ↵ opens the browser on it; no Search Files row.
    - **Shortcut conflicts:** Settings → General → click the Clipboard hotkey box and press the main hotkey: it's refused, with "… is already the hotkey for Open BetterPalette" under the card, and the box keeps recording; Esc leaves it as it was. Set the main hotkey to something another running app holds (PowerToys Run's Alt+Space): a "Shortcut conflicts" card appears saying another app has it; set it back and the card goes.
    - **Ergonomics:** on "Calculator History" press Ctrl+Shift+D: it's gone from search; Settings → Keywords & Aliases → Disabled commands → Enable brings it back. Ctrl+Shift+D on an app hides it (Settings → General → Hidden apps). Ctrl+K → Copy Deeplink on Caffeinate, then Win+R and paste: it runs. Add three favourites, then Ctrl+Alt+↓ on the first: it moves down and stays selected. In `cb `, `e ` and Ask AI, Shift+Esc goes back to root search. Alt+J / Alt+K move the selection (no beep). "Reset Search History", then ↑ on the empty search recalls nothing.
    - **Emoji:** Settings → General → Default skin tone → Medium: `e ` shows hands and people in that tone, and ↵ pastes it so. On 👋, Ctrl+T → Dark: only that one changes. Ctrl+Shift+P pins it under "Pinned". Ctrl+K → Add Keywords… `hello`: `e hello` finds it first. Shift+↵ over Notepad pastes and the palette comes back on the same search; again pastes another. Ctrl+Shift+C copies `U+1F44B U+1F3FF`.
    - **Screenshots:** in Search Screenshots, `date:today`, `name:screenshot`, `text:` plus a word on a screenshot. "Paste Latest Screenshot" over Paint or a chat box pastes the newest one. Add a folder with pictures under Settings → General → More screenshot folders: its pictures are listed too.
54. **Rich clipboard, quicklinks 2.0, export/import, script folders (2026-10-05; the agent that wrote them sent no input, touched no real clipboard and read no real browser):**
    - **Rich paste:** in Word or a web page, copy a bold line; `cb `: the item's Information shows Formats "Text, HTML, RTF". ↵ into Word: bold. Shift+↵: plain. Ctrl+K has Paste as Rich Text (Ctrl+Shift+V). Copy the same words from Notepad, then from the page again: one item, still formatted. Ctrl+E, change it, paste: plain (the old formatting is gone).
    - **Never recorded:** copy a password in 1Password, Bitwarden or KeePassXC: no item, and nothing new in `%LOCALAPPDATA%\BetterPalette\clipboard-rich`.
    - **Primary action:** Settings → Clipboard History → Primary action → Copy: ↵ on an item copies it ("Copied to clipboard"), Ctrl+↵ pastes. Back to Paste.
    - **Emails:** copy an e-mail address; Tab to Email in `cb `: only addresses.
    - **Unlimited:** Keep items for → Unlimited; settings.json has `"clipboardKeepForever": true` and the days unchanged. With a `ClipboardMaxDays` policy the choice is greyed out.
    - **Text in images:** Off, copy a screenshot with text: searching its words finds nothing, Ctrl+K → Copy Text (OCR) still works. When idle: a few seconds later the search finds it.
    - **Arguments:** add a quicklink `https://github.com/{argument name="repo" default="core"}/issues?q=is:{argument name="state" options="open, closed"}`, keyword `ghi`. ↵ on it: "Repo" prefilled with core, then "State" with two rows; the browser opens the filled link. `ghi linux` ↵ asks only for State.
    - **Icon:** edit it, Icon 🐙: the row shows the octopus. Then Image… and a .png: the row shows the picture. Empty: the favicon again.
    - **Browser tab:** with Edge on a page, open the palette, `Create Quicklink from Browser Tab`: the name is the page's title, then a keyword; it appears in Settings → Quicklinks with the page's address. The same in Chrome and Firefox. Over Notepad: "the window in front isn't a browser". On a new tab: "Couldn't find a web address".
    - **Save as Quicklink:** type `https://example.com/docs`, Ctrl+S: name, keyword, saved. A link in `cb `: Ctrl+K → Save as Quicklink.
    - **Export:** Settings → Import → Export → Settings…: open the file; no AI key, no MCP environment values. Snippets… and Quicklinks… write theirs.
    - **Import:** change a quicklink's name, delete a snippet, then Import a File… with the exports: "1 snippet added", the quicklink not duplicated. Import the settings file on a second profile (`BP_HOME`): preferences, aliases and hotkeys arrive; `settings.json.before-import` is next to settings.json.
    - **Raycast:** Import a File… with a real Raycast JSON export that has aliases and hotkeys: the card says how many were added and skipped; they show under Keywords & Aliases.
    - **Script folders:** Keywords & Aliases → More script folders → Add folder… with a folder holding a script: its command appears without a reload. Save a new `.ps1` with `@raycast.title` in either folder: it's in the palette within a second. Rename its title, delete it: the palette follows. Remove the folder: its commands go.
55. **AI, Windows first (2026-10-05)**, with a real provider set in Settings → AI:
    - **Check:** Settings → AI → Check says "Works: <model> answered in N ms". Save a wrong key and check again: the provider's 401 text. Put the right key back.
    - **Saved chats:** ask two questions in Ask AI, press Ctrl+N, ask another. Ctrl+H lists both chats under Today; type a word of the first: one row. ↵ opens it with its messages; ask a follow-up, quit BetterPalette, start it, `AI Chats`: the chat is there with the follow-up. Ctrl+R renames, Ctrl+P pins (a Pinned section), Ctrl+D deletes. `%LOCALAPPDATA%\BetterPalette\ai-chats` holds one file per chat; its Security tab lists only you.
    - **Regenerate and code:** ask "a PowerShell one-liner and a cmd one that list files by size". The blocks show in a monospace font under "code 1 · powershell" and "code 2"; Ctrl+Shift+C opens the actions on the two blocks, ↵ copies one. Ctrl+R: the answer is replaced by a new one.
    - **Models:** add a model under More models and (if you have one) another provider with its key. Ctrl+M in a chat lists them with the current one selected; pick one, the footer reads "AI · <model>", and what you had typed is still in the field. Type a model name that isn't listed and press ↵: it's used.
    - **AI commands:** `Create AI Command` → "Tone" → `Rewrite in a {argument name=tone options="formal, casual"} tone`. Select text in Notepad, run Tone: the palette asks formal/casual, then streams the rewrite; Shift+↵ replaces the selection. Give a command a Model in Settings: its answer comes from that model.
    - **Remote MCP:** Settings → AI → Add remote server, a real streamable-HTTP server's URL, its Authorization header, Connect: "Connected · streamable HTTP · N tools" and the tools listed. Ask something that needs a tool: the approval prompt, then the result. A wrong header: "HTTP 401". A server that only speaks SSE connects as "HTTP+SSE".
    - **Translator:** `Translate` → type a sentence: its translation appears after a pause. ↵ copies; Ctrl+↵ pastes into the app behind; Tab changes the language; Ctrl+L, type "japanese", ↵: translated into Japanese, and Japanese is first next time. Copy a paragraph, open Translate, ↵ on the empty field: the paragraph is translated. Select text in a browser, `Translate Selection`.
56. **Raycast extensions, second milestone** (svgl installed):
    - **Grid:** `svg ` (or Search SVG Logos): tiles in 6 columns with logos and titles, "1007 items" in the footer. Logos appear within a second or two, top rows first. Hold ↓, spin the wheel to the bottom and back: no stutter, tiles fill in as they arrive. ← → ↑ ↓ move the ring; type `micro`: the grid narrows at once. Tab changes the category.
    - **Memory:** scroll the whole svgl grid, press Esc twice, wait 10 s: Task Manager shows BetterPalette back near its usual hidden size (≤ 60 MB), and no node.exe.
    - **Uninstall:** Settings → Raycast Extensions → an extension's card → Uninstall…: the dialog lists its folders; Cancel changes nothing; OK removes the card, the folder under `%LOCALAPPDATA%\BetterPalette\extensions` and its entry in `extensions.lock.json`. The switch on a card takes its commands out of search and back.
    - **Menu-bar command** (needs an extension that has one): ↵ on it in search: the HUD says it's in the tray menu; right-click the tray icon: a submenu with its items; click one: it acts. Task Manager: node.exe appears for a second or two per refresh and goes. Ctrl+K → Deactivate Menu Bar Command: the submenu is gone.
    - **AI** (needs an extension that uses `AI.ask`, and a provider in Settings → AI): its answer streams in; with AI off it says to pick a provider.
    - **OAuth** (needs an extension with a sign-in, and `betterpalette://oauth?package_name=Extension` registered with the provider): the browser opens, and after approving, Windows asks to open BetterPalette; the command reopens signed in. Settings → its card has Sign Out.
    - **Explorer selection** (needs an extension that uses `getSelectedFinderItems`): select two files in Explorer, open the palette over it, run the command: it gets both paths. With tabs, try the second tab too. Over another app it says File Explorer isn't the frontmost application.
57. **Grids: Brand Icons and Screenshots (2026-10-05; the agent that wrote them didn't launch the app or send input: seen only in `--snapshot` PNGs and `--selftest`):**
    - **Brand Icons:** `logo ` (or Search Brand Icons): logo tiles 6 a line with names under them, "3,464 logos · #… · slug" in the footer; logos fill in within a moment, top rows first. ← → ↑ ↓ move the ring and the caret stays put; PgDn jumps three lines; hold ↓ and spin the wheel to the bottom and back: no stutter. Type `git`: the grid narrows at once, Git first. ↵ on GitHub, paste into Notepad: the SVG text. Ctrl+↵, paste into Paint: a 512 px logo. Shift+↵ over Notepad pastes the SVG. Ctrl+K → Copy Brand Colour. Click a tile: it's selected; double-click: copied. Type `zzqq`: one "No logo named like" row.
    - **Screenshots:** `Search Screenshots`: thumbnails 4 a line with the name and date under each, newest first, right way up; scroll through 400: thumbnails fill in as they come, no stutter. `text:` plus a word on one screenshot, `name:screenshot`, `date:today`: the grid narrows and stays a grid. Select one with text: the footer says "N lines of text (Ctrl+K copies it)". ↵ opens it; Ctrl+M shows Explorer's menu; drag a tile into an Explorer window: the file is copied there.
    - **Memory:** scroll the whole Brand Icons grid and a long Screenshots grid, press Esc twice, wait 10 s: Task Manager shows BetterPalette back near its usual hidden size (≤ 60 MB).
58. **Raycast extensions, third milestone** (2026-10-05):
    - **Store in the palette:** `Extension Store` ↵: popular extensions with icons and install counts within a second or two; type `svgl`: it's first, tagged Installed if you have it. Ctrl+↵ opens its raycast.com page. Ctrl+R: the footer says "Checking…", then "All N installed extensions are up to date" (or the ones with updates first, under Updates).
    - **Store window and install:** ↵ on an extension you don't have (a small one, e.g. "Lorem Ipsum"): the palette closes, the Store window opens on it, "Downloading source… n/n files", then the "Install …?" card with what its scan found and its dependencies. Cancel: nothing is built and `%TEMP%\bp-store-*` is gone. Install: the status runs through the toolchain, npm ci and esbuild steps (the first time it downloads Node and esbuild), then "Installed"; its commands are in root search, and `extensions.lock.json` has its `source.commit`, `source.tree` and `source.store`. Run one of its commands.
    - **Updates in Settings:** Settings → Raycast Extensions → Check for Updates: "Everything is up to date." (or Update… rows that open the window on them). Browse Store opens the same window.
    - **WindowManagement** (needs an extension whose scan found it, e.g. `install-extension.ps1 window-layouts`): open the palette over Notepad and run a layout: Notepad moves and resizes to it on its monitor; a maximized window is restored first; with two monitors a "move to other display" command moves it. Over an elevated window it says Windows doesn't let BetterPalette move it.
    - **runInTerminal** (needs an extension that uses it, or `Action.RunInTerminal`): a question shows the exact command and folder; Cancel: nothing opens and the extension gets "Cancelled". OK: Windows Terminal opens a new window in that folder running it (a console window without Windows Terminal); with `hold` it waits for a key. Task Manager → Details: the terminal's powershell.exe runs at Medium integrity, not AppContainer.
    - **File picker** (needs an extension with `Form.FilePicker`): ↵ on the field opens Windows' file dialog over the palette (the folder dialog when it asks for folders), the palette stays open; pick two files: the row shows both; Esc in the dialog keeps the old value; submit: the extension gets the paths.
59. **Remote MCP OAuth sign-in (2026-10-06; the agent that wrote it opened no browser and signed in to no real server: only `--selftest` against the 127.0.0.1 mock and a `--snapshot-settings` PNG).** Needs a remote MCP server that uses OAuth (for instance a hosted one that answers 401 without a token):
    - Settings → AI → Add remote server, its URL, switch it on, Connect: "⚠ … HTTP 401 (needs sign-in: …)" and the OAuth line says "Needs sign-in".
    - **Sign in:** the browser opens on the server's sign-in page; approve. Windows asks to open BetterPalette (allow it); the card says "Signed in (OAuth, <host>); renews by itself" and the status "Connected · streamable HTTP · signed in · N tools". Ask Ask AI something that needs one of its tools: it works.
    - Open `%LOCALAPPDATA%\BetterPalette\` and `%APPDATA%\BetterPalette\settings.json`: no token in plain text; Settings → Import → Export → Settings…: no token in the file.
    - Leave it for longer than the token's lifetime (often an hour), ask again: it still works (renewed by itself).
    - A server that refuses `betterpalette://` redirects: the browser comes back to `http://127.0.0.1:<port>/callback` with "Signed in. You can close this tab…"; Windows Firewall shouldn't ask (it listens on 127.0.0.1 only).
    - **Sign out:** the OAuth line says "Not signed in", Connect gives the 401 again; signing in again asks you in the browser again.
    - With a policy `AllowedMCPServers` that doesn't list the URL: Sign in says your organization doesn't allow it, and no browser opens.
60. **Raycast extensions, BrowserExtension** (2026-10-06; the agent that wrote it read no real browser, since none had a window open, and sent no input):
    - **Live check:** with Edge (or Chrome) open on a few tabs, run `BetterPalette.exe --verify-live live.json "browser extension"`. It should pass and say how many windows, tabs and addresses it read; the tab you're on stays selected and nothing flickers. With no browser window open it's skipped.
    - **An extension** (one whose scan found `BrowserExtension`, e.g. `install-extension.ps1 search-browser-tabs` or a summarise-page command): open the palette over Edge and run it. It gets the tabs, with titles but an address only on each window's active tab, and the page's text or markdown. Over Notepad it reads the frontmost browser. With an InPrivate window in front, `getContent` says it doesn't read private windows, and InPrivate tabs are never listed. Repeat in Chrome (Incognito) and Firefox (Private Browsing).
    - **Edge cases:** DevTools docked or the sidebar open: the page itself is read. A page still loading or very long (a big Wikipedia article): text arrives within 8 s or a clear time-limit error.
61. **Hotkeys and root keys, Windows first (2026-10-06; the agent that wrote them didn't launch the app or send input: seen only in `--selftest` and `--snapshot` PNGs):**
    - **Double-tap per command:** Settings → Keywords & Aliases → Search Emoji's hotkey box → tap Ctrl twice quickly: it reads `Ctrl Ctrl`. Close Settings, tap Ctrl twice in Notepad: the emoji grid opens. Ctrl+C, Ctrl+V and holding Ctrl never open it. Typing in a game or a fast burst has no lag.
    - **Right side only:** give Caffeinate `RightAlt+K` (hold right Alt, press K in the box). Right Alt+K toggles Caffeinate and Notepad gets no K and no menu-bar highlight; left Alt+K in Notepad does what it always did. On an AZERTY/AltGr keyboard, AltGr+K does the same as right Alt+K.
    - **Lone tap:** give Search Files `RightCtrl` (tap right Ctrl once in the box, wait half a second). A tap of right Ctrl opens it; left Ctrl does nothing; right Ctrl+C still copies.
    - **Clashes:** set the main hotkey to `Alt+Space`, then try `RightAlt+Space` on a command: the box says "Used by Open BetterPalette". Set two commands to `RightCtrl` and `Ctrl Ctrl` by hand in settings.json: Settings → General → Shortcut conflicts says they overlap.
    - **Hook off:** remove every double-tap and left/right hotkey and set Double-tap to open to Off: no `BetterPalette key hook` thread (Process Explorer), and the hotkeys above do nothing.
    - **Quick Look:** `f ` and type a photo's name, Ctrl+Y: the photo fills the palette, sharp, with its size under it; ↓ moves to the next file and the preview follows; a `.txt` or `.ps1` shows its text (PgDn scrolls), a PDF its first page, a folder its contents. Esc closes it and the palette stays. In `cb `, Ctrl+Y on a copied image and on a long text. Type "abc" in the search, Ctrl+Z, then Ctrl+Y: the text comes back (Redo) and no preview opens. Esc twice and wait 10 s: memory back near its hidden size.
    - **Root keys:** the Keyboard Shortcuts sheet lists Ctrl+Y; Shift+Esc with Quick Look open in Search Files closes it and goes back to root search.
62. **Run (2026-10-07; the agent that wrote it ran nothing and sent no input: seen only in `--selftest`, which records launches instead of starting them, and `--snapshot` PNGs):**
    - **Root rows:** type `services.msc`: a Run row first, with the console's icon and `C:\Windows\System32\services.msc`; ↵ opens Services. `regedit`: Registry Editor first, a Run row after the results; ↵ on it asks UAC as regedit always does. `%temp%` and `shell:startup`: the folders open in Explorer. `google.com` and `calc history`: no Run row first.
    - **Arguments and keys:** `ping 1.1.1.1` ↵: a console flashes and closes (as Win+R); Shift+↵: it stays open with the replies. `cmd` Ctrl+Shift+↵: UAC prompt; Yes gives an elevated prompt ("Administrator:" in its title), No closes quietly with no error. Ctrl+↵ copies the command.
    - **Paths:** `C:\Program Files\` + an app's exe + ` --version`, or `\<a share on your network>`: Files opens with a Run row first; ↵ runs it with the argument / opens the share.
    - **Run mode:** `>` (or `run ` or the Run command): your BetterPalette history, then Win+R's list (run something from Win+R first). Tab fills the field; Ctrl+D removes a BetterPalette line; Win+R's list is unchanged afterwards (Win+R's dropdown shows the same entries).
    - **Run commands:** Settings → General → Run → Add…: "Flush DNS", `ipconfig /flushdns`, Command Prompt, Keep the window open, alias `dns`. Type `dns`: it's first; ↵: a console with ipconfig's output stays open. Give it a hotkey in Keywords & Aliases; the hotkey runs it. A `.ps1` run from root runs in PowerShell (not Notepad) and stays open; with a restricted execution policy PowerShell says so.
    - **Speed:** type fast in root search right after starting BetterPalette: no stutter while the PATH list is read the first time; a `--perf` run keeps keystroke p95 ≤ 16 ms and hidden-at-start ≤ 48 MB.
63. **Root search options (2026-10-07; the agent that wrote them ran nothing and sent no input: seen only in `--selftest` and `--snapshot` / `--snapshot-settings` PNGs):**
    - **Sensitivity:** Settings → General → Search sensitivity → Medium: `chrm` no longer lists Chrome, `fari` still finds Safari, `clhi` Clipboard History. High: `fari` finds nothing but the fallbacks; `vsc` finds Visual Studio Code, `wm` window commands (if on). An alias you set still finds its command at High. Back to Low: as before.
    - **Compact mode:** Settings → Palette → Compact mode on. The hotkey shows only the search bar (no flash of the full window); typing a letter grows it in place, downward, with no flicker; deleting the text shrinks it; ↓ on the empty bar shows the recents; `cb ` opens Clipboard History full size. Measure with `--perf` (it runs with the setting off) and by eye: no slower to appear.
    - **Red actions:** Ctrl+K on a clipboard item: Delete and Delete All Unpinned are red; on a running app (`ra`): Quit and Force Quit; on a run history line (`>`): Remove from History.
    - **App folders:** Settings → General → More folders for apps: a folder with portable programs (e.g. `D:\PortableApps` or `~\Tools`), click elsewhere: within a few seconds the programs are found by name in root search, without their setup.exe/uninstallers. Remove the line: they're gone.
    - **App hotkey toggle:** give Notepad a hotkey (Keywords & Aliases), press it: Notepad opens; press it again while Notepad is in front: Notepad minimizes and the previous window comes back; press it once more: Notepad (a new window, as before). Same with a Store app (Calculator). Turn the setting off: the hotkey always opens it.
64. **AI through your own subscription (2026-10-07; the agent that wrote it never ran the real `claude` or `codex`: only `--selftest` against a fake CLI and a `--snapshot-settings` PNG).** Needs Claude Code and/or the Codex CLI installed and signed in (`claude` once in a terminal; `codex login`):
    - Settings → AI → Provider → **Claude Code (your subscription)**: the card says "Found: C:\…\claude.exe" (or the npm shim). **Check the connection**: "Works: Claude Code answered in N ms". Not signed in: Check shows the CLI's own message (for example "Please run /login").
    - Ask AI "what's 2+2, and what folder are you in?": the answer streams in; it doesn't know of any repo (it runs in `%LOCALAPPDATA%\BetterPalette\ai-cli`). Ask a follow-up ("and times 3?"): it remembers the first turn.
    - Ask "list the files in my Documents folder" and "run `whoami`": it answers that it can't (no tools), or the chat says it tried to use a tool and was stopped. Nothing runs (Task Manager: no `cmd.exe`/`powershell.exe` under it).
    - Ask for a long essay and press Esc halfway: Task Manager → Details shows no `claude.exe` / `node.exe` left within a second or two. Same with Ctrl+N.
    - Run an AI command on selected text and the Translator: both answer through the CLI.
    - Repeat with **Codex CLI (your subscription)**. Note the Codex version (`codex --version`); if a question makes it start a command, the chat must say it was stopped and no process stays behind.
    - With `AIAllowedProviders` = `anthropic` set by policy (registry or `BP_MANAGED_JSON`), the two CLI providers are refused with the organization's message; with `AIBaseURL` set they're refused too.
    - Open `%APPDATA%\BetterPalette\settings.json`: `aiProvider` still holds a Mac provider (or "none") and `windowsAiProvider` holds `claude-code`; copy the file to the Mac: it loads.
65. **`{calculator}` and `{browser-tab}` placeholders (2026-10-07; checked only by `--selftest` against the fake browsers):**
    - Settings → Snippets → Add: Insert placeholder → Calculation: the preview shows 14. Save as `;calc`, type `;calc` in Notepad (expansion on): 14.
    - With Edge open on a normal page, a snippet `{browser-tab format="url"}` pasted into Notepad gives the page's address; `{browser-tab}` its text as Markdown (headings, links, lists); `format="text"` plain text. The tab you're on stays selected, nothing flickers.
    - With an InPrivate window in front: the paste is empty and a note says private windows aren't read. With no browser open: empty, "No supported browser has a window open".
    - A quicklink `https://web.archive.org/save/{browser-tab format="url" | raw}` over Edge opens the archive page for the current tab.
    - An AI command "Summarize this page: {browser-tab}" runs over Edge with nothing selected and answers about the page.
66. **Rich-text snippets, Search Snippets' ↵, expansion sound (2026-10-07; seen only in `--selftest` and a `--snapshot-settings` PNG; the snippet editor's new row wasn't looked at):**
    - Copy a few bold and coloured words from Word (or a web page), `cb `, Ctrl+S on the item: "Saved as snippet, with its formatting". Settings → Snippets lists it with "formatted".
    - `sn `, ↵ on it over WordPad / Word / Outlook: the formatting comes along. Over Notepad: the plain text. Shift+↵ over Word: plain text.
    - Edit it in Settings: the Formatting row says it pastes with its formatting (HTML, RTF). Change a word and save: the formatting is gone (the row warned). Copy formatted text again and press **Use formatted text from clipboard**: the text box takes the clipboard's text and the formatting is back.
    - A formatted snippet containing `{date}` and `{argument name="who"}`: pasted into Word, the date and the name appear in the formatted text, and a name like `<Tom & co>` shows as typed.
    - Settings → Snippets → Primary action → Copy: in `sn `, ↵ copies (the HUD says so), Ctrl+↵ pastes.
    - Sound after expanding → Asterisk (you hear it when picking it), turn on Expand keywords as I type, type `;shrug` in Notepad: the sound plays once after the replacement. Off: silence.
67. **Calculator decimal comma and the Translator's extras (2026-10-07; `--selftest`, `cargo test` and a `--snapshot` PNG of the Translator only):**
    - Windows Settings → Time & language → Language & region → Regional format → French (France). Restart BetterPalette; type `1,5 + 2`: 3,5 (↵ copies "3,5"); `1.5 + 2` also gives 3,5; `2 x 1,25`: 2,5. A snippet `{calculator "1,5*3"}` pastes 4,5. Back to English (United States): `1,5 + 2` isn't a sum, `1,000*2` is 2000 as before.
    - On the Mac (nothing to do there yet): the calculator answers exactly as before (the core's flag is off unless Windows sets it).
    - `Translate`, type a sentence, wait: "N words · N characters" under the translation and under the original.
    - Ctrl+S: the translation moves into the field and is translated back (footer "Translate · French → English"); Ctrl+S again swaps back.
    - Ctrl+P: "Translate from" with Detect language first; pick English: the placeholder reads "English text to translate into …", the footer "English → …". Ctrl+P → Detect language puts it back. Ctrl+L still lists target languages ("Translate into").
    - In root search, type `https://example.com` and press Ctrl+S: still Save as Quicklink.
68. **AI chat depth, the AI Chat window and context (2026-10-07; the agent that wrote them sent no input and launched nothing: `--selftest` against `scripts/fixtures/ai_chat_mock.py`, and `--snapshot` PNGs).** With a real provider in Settings → AI:
    - **Edit and branch:** ask two questions; Ctrl+E: the second is in the field, change a word, ↵: its answer is replaced and the chat has two questions. Ctrl+K → Edit or Branch a Question… → the first, Ctrl+B: a new chat "… (branch)" with one question; AI Chats has both, the original unchanged.
    - **Find:** Ctrl+F, type a word of an answer: every match highlighted, the footer says "1 of N"; ↵ and Shift+↵ move and scroll; Esc goes back to the chat with your draft.
    - **Creativity and reasoning:** Ctrl+K → Reasoning Effort… → High with an OpenAI reasoning model (o3, gpt-5…) and with Claude (claude-sonnet-5-5): both answer (no HTTP 400); the footer says "reasoning high". Creativity → High with gpt-4o: an answer; with a reasoning model the provider may refuse a temperature (its error shows in the chat). Reopen the chat from AI Chats: the settings came back.
    - **Archive and Recently Deleted:** in AI Chats, Ctrl+E on a chat: it leaves the list; Tab: it's under Archived. Ctrl+D: Tab → Recently Deleted shows it with "30 days left"; ↵ restores it.
    - **Default models:** Settings → AI → Default models → Translator: a second model. Translate a sentence: the provider's dashboard shows that model.
    - **Chat window:** in a chat, Ctrl+J while an answer is still arriving: the palette closes, the AI Chat window opens with the conversation and the answer keeps arriving there. Resize it; the pin keeps it above other windows (and after a restart). Send, Edit (pencil), Branch, Copy, Regenerate, Ctrl+F, Ctrl+N; the sidebar's right-click menu. Close it and watch Task Manager: memory goes back down within ~10 s (the self-test checks the window object is collected).
    - **Context:** Ctrl+Shift+A on a copied text in `cb `, on a `.txt` and a `.png` in Search Files, and on a screenshot in Search Screenshots: each shows as a chip; ⌫ takes one off; ask: the answer uses them. Saved chat files in `%LOCALAPPDATA%\BetterPalette\ai-chats` hold the chip names only.
    - **Screen awareness:** with Notepad in front holding some text, Ask AI About Front Window: a screenshot chip and a "🪟 … - Notepad · N characters" chip. With Edge on a page: a 🔗 address chip and a 🌐 page chip. With an InPrivate window in front: only the screenshot. With a password field focused (a sign-in page in a desktop app): no window-text chip.
69. **Built-in AI tools (2026-10-07; `--selftest` against the mock only, Windows Search stubbed):** with a provider that does tool calls (Anthropic, OpenAI, a tool-capable Ollama model):
    - Copy a flight number in Notepad, then in Ask AI: "@clipboard what flight number did I copy?": the approval prompt names "clipboard · search", ↵: "🔧 clipboard · search ✓" and the answer has the number. Without "@clipboard" the AI has no such tool.
    - Copy a password from 1Password/Bitwarden/KeePassXC first: "@clipboard list everything I copied": that item is never in the answer.
    - "@files where is my budget spreadsheet?": the approval names "files · search"; the answer lists real paths from Windows Search.
    - Settings → AI → Built-in tools → switch the clipboard tool on: a plain question can now use it. Turn Clipboard History off: the clipboard card says so and the tool is never offered.
70. **MCP extras (2026-10-07; `--selftest` with stdio mock servers only):** Settings → AI → MCP servers → Add from catalog… → GitHub: a "GitHub" card appears, off, with the URL filled and a message about the Authorization header; set it (Bearer + a token), switch it on, Connect: its tools list. The same with Linear (Sign in) and Filesystem (needs Node). Write Instructions on a server ("Always cite the issue number"): ask something that uses its tools; the answer follows them. Type `ask github` in root search: Ask GitHub opens a chat whose tool calls only go to GitHub. Switch the server off: the command disappears.
71. **Diagnostics (2026-10-11; `--selftest` only, the save dialog never shown):** type `diagnostics` in root search, ↵: a save dialog offers `BetterPalette diagnostics <date time>.zip`; save it to the Desktop: Explorer opens with it selected. Open the zip: `about.txt` names your Windows edition and build; `hotkeys.txt` lists your hotkeys (set a double-tap such as `Ctrl Ctrl` first: "Keyboard hook … installed, 1 hotkey"); `settings.json` has your quicklinks but not your AI key (search it for the key's first characters), and `C:\Users\<you>` reads `%USERPROFILE%`. Settings → About → Save diagnostics… does the same and says "✓ Saved …" on its card.
72. **Scheduled export (2026-10-11; `--selftest` only, with a stand-in for the Recycle Bin and no timer let run):** Settings → Import & Export → Scheduled export → Every day: the card shows `Documents\BetterPalette Backups` and "None yet…"; a minute later a `BetterPalette backup <date> <time>.json` is in that folder (Open) and the card says "Last: today …". Export now a few times with Keep the newest at 3: only three stay, the others are in the Recycle Bin; a file of your own in the folder is left alone. Import a File… on one: it says what it brought (or "Up to date"). Change… to a USB stick, unplug it, Export now: the card says the folder isn't there. Set it Off: no file is made any more.
