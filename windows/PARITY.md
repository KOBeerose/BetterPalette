# Windows ↔ macOS parity

The working list for bringing the WPF shell to the Mac's feature set. Ranked by daily use (ROADMAP order). Started 2026-10-03 from a full inventory of `macos/Sources` against `windows/BetterPalette.Windows`.

Rules for every item:
- It lands with a check in `SelfTestChecks.cs`, and `windows/test.ps1` passes.
- Mac keys, ids and JSON shapes are reused wherever they mean the same thing. Windows-only keys start with `windows`.
- No NuGet packages: Win32 by P/Invoke, COM by hand-declared `[ComImport]`, WinRT via the SDK target framework.
- The Mac app is never changed to suit Windows.

Status: ✅ done · 🟡 partial · ☐ to do · ⛔ Mac-only (no Windows equivalent, or not wanted).

## Done

| Item | Notes |
|---|---|
| ✅ Launcher, ranking, frecency, aliases, pins, favourites, recents, query history | Shared Rust core |
| ✅ Clipboard history (filter bar, Information, Paste to <app>, pin, delete, encrypted) | |
| ✅ Emoji, calculator, units, currency, colours, time zones, date maths, discounts | Emoji is a monochrome list (WPF can't draw colour fonts) |
| ✅ Quicklinks: web, deep links, files, folders, Open With, tags | Every placeholder since 2026-10-03 (item 2) |
| ✅ Calculator History, Search Fonts, Caffeinate, Quit All, Auto Quit, image conversion, OCR of clipboard images, double-tap, Ask AI basics | |
| ✅ Settings window | 2026-10-03: native Windows 11 look (Fluent theme, Mica, navigation pane, setting cards, "Find a setting"). The Mac keeps its own design |
| ✅ settings.json shared with the Mac | 2026-10-03: `windowsHotkey`/`windowsClipboardHotkey`, upper-case quicklink ids, `showMenuBarIcon`, Mac bundle ids ignored, built-in password managers always on, `sys:logout` and `sys:opentrash` ids |
| ✅ Performance | 2026-10-03: custom-drawn results list, software rendering by default, `--perf` and `windows/test.ps1` budgets |
| ✅ Switch Windows, Running Apps (was #8) | 2026-10-03: `EnumWindows` with Alt+Tab's filter (Window Walker's), `IVirtualDesktopManager` for other desktops, Store apps' real process, background enumeration with the last list shown at once; close, minimize, maximize, quit, Force Quit (asks); `quitExcludedApps` (process names) for Quit All. No desktop names (undocumented API) |
| ✅ Window commands, custom layouts, gap (was #9) | 2026-10-03: the Mac's `window:` ids and geometry on the work area, on the visible frame (`DWMWA_EXTENDED_FRAME_BOUNDS`), restores minimized/maximized windows first; Toggle Fullscreen is Windows' maximize. Settings → Window Management |

## To do (ranked)

| # | Item | Mac source | Windows approach | Status |
|---|---|---|---|---|
| 1 | Copy Text from Screen (area OCR) | ImageText.swift | `ms-screenclip:` (Snipping Tool) → the clipboard listener → Ocr.cs; the screenshot stays out of the history | ✅ 2026-10-03 |
| 2 | Quicklink and snippet placeholders | Placeholders.swift | C# port, same syntax | ✅ 2026-10-03: `Placeholders.cs`, the Mac's placeholderReport cases as checks; `format=` takes the Mac's Unicode patterns; `{selection}` by a Ctrl+C round trip (terminals skipped); `{datetime}` says "at" only in English |
| 3 | Pick Color from the screen | ColorFormats.swift | Full-screen overlay per monitor on a `BitBlt` capture with a loupe; copies HEX, opens the colour rows | ✅ 2026-10-03 |
| 4 | Snippets: `snippets.json`, Search Snippets, create/edit/pin/delete, `#tag`, root entries, Settings page | Snippets.swift | Same JSON schema as the Mac | ✅ 2026-10-03: inline prompt for arguments and Create Snippet, Save as Snippet in clipboard history; ⌘D → Ctrl+Shift+D and ⌃X → Ctrl+D (README) |
| 5 | Snippet expansion as you type, `snippetOptions` | Snippets.swift | `WH_KEYBOARD_LL` keyword buffer, SendInput backspaces + paste | ✅ 2026-10-03: `Native/TypingHook.cs`; the paste is hidden from every clipboard history and the clipboard put back. Not detected: browser/XAML password fields (only classic `ES_PASSWORD` boxes) |
| 6 | Clipboard: Edit, Rename, paste stack, searchable image text (background OCR), Copy Text | ClipboardHistory.swift | New log records (`title`, `edit`, `ocr`; old builds skip them); Ocr.cs on a lowest-priority thread. Ctrl+E/R, Ctrl+Shift+C, Ctrl+Shift+↵, Alt+↵ | ✅ 2026-10-03 |
| 7 | Per-command hotkeys, Set Alias…/Set Hotkey… in Ctrl+K, `inhibitApps` | Hotkeys.swift | More `RegisterHotKey` ids; `windowsCommandHotkeys` | ✅ 2026-10-03: hotkeys per command (Settings → Keywords & Aliases), Set Alias… in the field, Set Hotkey…, `inhibitApps` (remote desktops and VMs built in) |
| 8 | Switch Windows, Running Apps | SwitchWindows.swift, MenuItems.swift | `EnumWindows` + `IVirtualDesktopManager` | ✅ |
| 9 | Window commands (halves, thirds, quarters, centre, displays, restore, fullscreen), layouts, gap | WindowCommands.swift | `SetWindowPos` on the work area, minus `DWMWA_EXTENDED_FRAME_BOUNDS` | ✅ |
| 10 | System commands: media keys, volume, mic mute, Show Desktop, hide others, display sleep, screen saver, dark mode, hidden files | SystemCommands.swift | SendInput media keys, `IAudioEndpointVolume`, registry + `WM_SETTINGCHANGE`; the Mac's ids, `volume 40`, `quitExcludedApps`. Hide = minimize; no Eject | ✅ 2026-10-03 |
| 11 | File search and path browsing | FileSearch.swift | Windows Search over in-box ADO (Search.CollatorDSO), name or contents (Tab), `~\` / `C:\` browsing, thumbnail preview | ✅ 2026-10-03 |
| 12 | AI commands on the selection, Search Selection | Selection.swift | UI Automation `TextPattern`, else a Ctrl+C round trip | ✅ 2026-10-03: `Selection.cs` (also behind `{selection}`); never Ctrl+C in terminals or password fields; Explorer's selected files become file rows; `aiCommands`/`aicmd:` with the Mac's defaults, Replace Selection on Shift+↵ |
| 13 | AI screen awareness (window, area, screen) | ImageText.swift, AI.swift | `PrintWindow`/`BitBlt`; image parts | ✅ 2026-10-03: `ScreenCapture.cs`; the area through the Snipping Tool; "screen" is the monitor of the window you were in (the Mac: the main display) |
| 14 | Translation card via AI | Translator.swift | AI provider only | ✅ 2026-10-03: no card while AI is off (the Mac shows a hint there) |
| 15 | MCP tools, skills, agents, AI profile and memory | MCP.swift, Skills.swift, Memory+AI.swift | stdio JSON-RPC | ✅ 2026-10-03: `Mcp.cs`, `Skills.cs`; Claude Desktop import from `%APPDATA%\Claude`; env in `secrets.dat`; `ai-memory.json` in the local data folder with a protected ACL; Settings → AI sections. No managed-settings policy yet (item 25) |
| 16 | Hide from Search, CPU/memory pills, Alt+↑/↓ section jumps, Shift+Tab, drag and drop, shortcut sheet, `showOnActiveScreen` | Palette.swift | `K32EnumProcesses` + `GetProcessTimes`/`K32GetProcessMemoryInfo` off the UI thread; `DragDrop.DoDragDrop` with a FileDrop; `IContextMenu` | ✅ 2026-10-03: Hide from Search (+ Settings list), Alt+↑/↓, Shift+Tab, Keyboard Shortcuts sheet, `showOnActiveScreen`; CPU/memory pills (`appStats`, private working set, per exe, only while open), drag rows out, drop files in (shown as file results), Explorer's context menu on Ctrl+M (+ the Ctrl+K actions) |
| 17 | Menu-item search and pins | MenuItems.swift | Win32 menus + UI Automation | ✅ 2026-10-03: `m`/`menu`; classic menu bars read from the handle (no message, nothing opens) and run with `WM_COMMAND`; others through UI Automation (each menu opens for a moment while read; two submenu levels); `menuPins` keyed by process name (Mac bundle ids kept), "Pinned" section and the empty search |
| 18 | Screenshot search | Screens.swift | Screenshots folder + Ocr.cs | ✅ 2026-10-03: `FOLDERID_Screenshots`, 400 newest; name/text/date words as the Mac (it has no name:/text:/date: filters); OCR on a lowest-priority thread, text in memory only; lazy thumbnails, file preview with a Text line |
| 19 | Uninstall | Uninstaller.swift | `UninstallString`; leftovers to the Recycle Bin | ✅ 2026-10-03: entry matched as Wox does (install folder, icon, uninstaller dir, name), MSI → `msiexec /X`; leftovers (AppData, LocalAppData, ProgramData by name and publisher) with sizes, checklist, `IFileOperation` + `FOFX_RECYCLEONDELETE`; Store apps → `ms-settings:appsfeatures`; leftovers offered on the empty search after the uninstaller starts |
| 20 | Display resolution and presets | Screens.swift | `ChangeDisplaySettingsEx` | ✅ 2026-10-03: one row per resolution per monitor (DisplayConfig names), current marked; `CDS_TEST` then `CDS_UPDATEREGISTRY`, 15 s keep-or-revert (Windows' rule; the Mac has none); presets in `windowsDisplayPresets` (monitor device path → mode) |
| 21 | Brand Icons (simple-icons) | Providers.swift, Icons.swift | build.ps1 packs logos.json + logos.svgpack (as the Mac build); WPF parses the paths; Copy SVG / PNG / Paste SVG / colour | ✅ 2026-10-03 (list with thumbnails; the Mac's grid view is still to do) |
| 22 | Tray: Recent Copies | main.swift | | ✅ 2026-10-03 |
| 23 | Script commands | ScriptCommands.swift | `@raycast.*` headers in .ps1/.py/.cmd | ✅ 2026-10-03: `ScriptCommands.cs`, `PaletteWindow.Scripts.cs`; .ps1/.py/.cmd/.bat/.js, .sh with Git Bash; the four modes, argument1–3 (text, password masked, dropdown, percentEncoded), needsConfirmation, refreshTime, emoji or image-file icons; `ArgumentList`, batch arguments quoted and `"`/`%` refused; `scriptsDirectory` in Settings → Keywords & Aliases |
| 24 | Deep links (`betterpalette://`) | DeepLinks.swift | HKCU protocol handler → WM_COPYDATA to the running copy | ✅ 2026-10-03 |
| 25 | Managed settings | Managed.swift | `HKLM\SOFTWARE\Policies\…` with the Mac's 13 keys | ✅ 2026-10-03: `Managed.cs`; HKLM then HKCU `SOFTWARE\Policies\KobeTools\BetterPalette`, the computer winning; laid over settings, never written to settings.json; locked controls say "Managed by your organization"; checked at AI requests, clipboard capture and cleanup (extension/MCP checks ready for items 15 and 28); `docs/managed/BetterPalette.admx` + `en-US/BetterPalette.adml`; tests use `BP_MANAGED_JSON` or a fake source |
| 26 | Onboarding | Onboarding.swift | | ✅ 2026-10-03: `Onboarding.cs`, a Windows 11 setup-style window (welcome cards, hotkey keycaps and presets, launch at login, AI provider, import, a glowing hotkey that ends the tour); `onboardingDone`; Welcome Tour in the tray, root search and About; `--snapshot-onboarding`. No confetti (`Celebration.swift`) |
| 27 | Import (Raycast, PowerToys Run, Flow) | ImportSources.swift | | ✅ 2026-10-03: `Import.cs`, Settings → Import and the tour: Raycast JSON export (`.rayconfig` is encrypted: refused with why), CSV, Flow Launcher web searches, PowerToys Command Palette bookmarks (PowerToys Run has none), AutoHotkey hotstrings → snippets. Win+V history needs package identity, and Windows has no text replacements: said on the page |
| 29 | Favicons on links (clipboard, quicklinks) with `privateDomains` | Favicons.swift | The site's own origin only (`/favicon.ico`, `<link rel=icon>`), never for private domains; cached on disk | ✅ 2026-10-03: `Favicons.cs`; clipboard links, quicklinks, URL, bang and web rows; same-site redirects only, no cookies, no IPs or localhost; `%LOCALAPPDATA%\BetterPalette\favicons`; Settings → Privacy edits `privateDomains` (the Mac's rules and test cases) |
| 28 | Raycast extensions and store | Extensions/* | Node host + AppContainer sandbox | 🟡 2026-10-03, first milestone (README → Raycast extensions): the Mac's host and protocol over the vendored runtime, one Node per command in an AppContainer + Job object (low integrity for extensions that run programs), List / Detail / Form in the palette (Grid as a list), root entries with icons, aliases and hotkeys, preferences with passwords in DPAPI, Settings → Raycast Extensions, `install-extension.ps1` (`-Plan` checked; the real run needs the pinned Node download). 18 self-test checks against a fixture extension. 2026-10-03: svgl installed with `install-extension.ps1` (pinned Node downloaded, sha256 checked) and run with `--ext-test`: all three commands render in the AppContainer, 1,007 icons, no missing host API. Still to do: more real extensions, the grid surface, OAuth, AI, menu-bar commands (tray), WindowManagement, BrowserExtension, getSelectedFinderItems, the Store and uninstall |

## Mac-only (⛔)
- Apple Intelligence and the Translation framework.
- AppleScript/loginwindow commands (Windows equivalents are in item 10), and Eject All Disks (`sys:eject`).
- Show Package Contents, Font Book, FaceTime, Quick Look.
- HEIC output and QR decoding: no in-box encoder or decoder on Windows.
- Spaces (approximated by virtual desktops).
- The Permissions page, `swift:` extension shims, the Hyper key (BetterModifiers owns it).
- Calendar and Contacts: WinRT `AppointmentManager`/`ContactManager` need package identity, which an unpackaged app lacks.

## Windows first: the Mac to port (macos/Sources)
- Workdays in date maths (ROADMAP 5.25): "workdays until 25 dec", "business days between 1 mar and 30 jun", "today + 10 workdays", "in 5 working days" (Monday to Friday). `Answers/DateMath.cs` (`Workdays`, `AddWorkdays`) → `DateMath.swift`.
- Copy Question and Answer (Ctrl+Shift+C) on calculator, conversion and answer rows: "2*(3+4) = 14". `PaletteWindow.xaml.cs` → the Mac's calc actions (⇧⌘C).
- Script commands' password and dropdown arguments and `needsConfirmation` (ROADMAP 5.21): `Scripts.cs`.
- Files in root search and recent files on the empty search (ROADMAP 5.5): up to five rows under "Files" before the fallbacks, debounced 150 ms and searched off the main thread, the last answer filtered by the words typed meanwhile; "Recent Files" from the shell's Recent folder; folders to search and hidden files. `PaletteWindow.RootFiles.cs`, `FileSearch.cs` → `Palette.swift`, `FileSearch.swift` (NSMetadataQuery scopes, `kMDItemLastUsedDate` for recents). Keys: `windowsRootFileSearch`, `windowsRecentFiles`, `windowsFileSearchScopes`, `windowsFileSearchHidden`.
- Configurable fallback commands (ROADMAP 5.17): an ordered list of `files`, `ai`, `web`, `quicklink:UUID`; unset = files, ai, web. `PaletteWindow.Fallbacks.cs` → `Palette.swift` (`isFallback`). Key: `windowsFallbackCommands` (the Mac can adopt the same list under its own name).
- Hotkey clash detection (ROADMAP 5.10): the recorder refuses keys another BetterPalette command has, naming it; Settings lists duplicates and hotkeys the OS refused. `HotkeyClashes.cs` → `Hotkeys.swift` (`RegisterEventHotKey` returning `eventHotKeyExistsErr`).
- Root ergonomics (ROADMAP 5.22): Disable Command on Ctrl+Shift+D for any root command (the Mac's `disabledCommands`, which its index already hides; it lacks the action and a list to re-enable non-extension commands), Copy Deeplink, favourites order (Ctrl+Alt+↑/↓), back to root from any mode (Shift+Esc; ⌘Esc on the Mac), Reset Search History (`cmd:reset-history`), Alt+J / Alt+K (⌃J ⌃K on the Mac). `PaletteWindow.Ergonomics.cs`.
- Emoji extras (ROADMAP 5.19): default and per-emoji skin tones (applied at draw and paste time; families excluded, couples and handshakes toned per person), pinned emoji, custom keywords, Paste and Keep Open, Copy Code Point. `EmojiExtras.cs`, `PaletteWindow.Emoji.cs`. Keys: `windowsEmojiSkinTone`, `windowsEmojiSkinTones`, `windowsEmojiPins`, `windowsEmojiKeywords`.
- Screenshots (ROADMAP 5.24): `name:` `text:` `date:` filters (today, yesterday, 2026-10, a month or weekday name, quotes), Paste Latest Screenshot (`cmd:paste-screenshot`), extra folders (`windowsScreenshotFolders`). `Screenshots.cs`, `PaletteWindow.Screenshots.cs` → `Screens.swift`. No grid view on either side yet.
- Rich clipboard (ROADMAP 5.8): HTML and RTF kept per item (sealed, at most 1 MB, loaded on paste), Paste as Plain / Rich Text, `clipboardPrimaryAction`, the Emails filter, `clipboardKeepForever` (under the managed cap), `clipboardOcr` (idle / off). `ClipboardHistory.Rich.cs`, `Settings.Extras.cs` → `ClipboardHistory.swift` (NSPasteboard `.html` / `.rtf`), `Settings.swift`. The Mac must add the keys before it saves a shared file, or it drops them.
- Quicklinks 2.0 (ROADMAP 5.9): several asked arguments with defaults and options, `icon` per quicklink (emoji or image file), Create Quicklink from Browser Tab, Save as Quicklink on URL rows and clipboard links. `PaletteWindow.Quicklinks.cs`, `BrowserTab.cs` → `Palette.swift`, `Settings.swift` (the Mac reads the tab with AppleScript or the Accessibility API).
- Export and import (ROADMAP 5.15): snippets, quicklinks and settings as JSON with no secrets, merge-skip-duplicates import, Raycast aliases and hotkeys. `Exchange.cs` → `ImportSources.swift` (hotkeys there are Carbon key codes: no translation needed).
- Script commands (ROADMAP 5.21, the rest): several folders (`scriptsDirectories`) and live reload. `ScriptCommands.cs`, `ScriptWatcher.cs` → `ScriptCommands.swift` (FSEvents).
