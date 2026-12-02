# Raycast manual vs BetterPalette: feature gap list

_2026-10-11 (Windows column updated again after the second round of Phase 6 tracks), refreshed from the 2026-10-07 list (itself from the 2026-10-02 one). Source: every page in the sidebar of https://manual.raycast.com/ (index, Basics, Core Features, Power Features, AI, iOS, Account / Teams / Enterprise, Support), fetched on 2026-10-02. Each row was checked again against the code of both shells as they are on main at `1e64ff2` (after the Mac's Phase 5 port and Windows' first Phase 6 tracks): `macos/Sources` (Swift), `windows/BetterPalette.Windows` (C#) and `core/`, then against `ROADMAP.md`, `windows/PARITY.md`, `windows/README.md` and `docs/manual`. Where the docs and the code disagree, the code wins (see "Docs drift noticed"). Raycast's wording is paraphrased throughout._

**Legend:** ✅ have it · 🟡 partial (what's missing is in Notes) · ❌ missing · ⛔ decided won't-do or not applicable (the decision is cited). "Mac" is the Swift shell, "Windows" the WPF shell. Notes name the file that implements a feature, or what's missing; "Mac:" and "Win:" split a note when the shells differ.

**Won't-do sources:**
- ROADMAP "Not wanted": features that replace other apps (dictation, typing practice, focus sessions, screen recording, screenshot annotation, the camera, notes).
- SCOPE §5 "Out of scope": cloud sync, Raycast AI and cloud APIs. (Its "store UI beyond a local list" was overtaken by ROADMAP 5.13, which built a Store on both shells; see the drift list.)
- SCOPE TL;DR 5: no telemetry and no updater.
- ROADMAP 2.17: the hyper key stays in BetterModifiers.
- ROADMAP 2.18: no single-key hotkeys.
- ROADMAP 5.20: no Empty Trash (nothing is deleted outright); macOS has no public API to toggle Do Not Disturb.
- ROADMAP 5.11: accepting or declining invitations isn't possible on the Mac (EventKit's participant status is read-only, and Calendar has no AppleScript reply).
- SCOPE §8 #4: window tiling is BetterModifiers' job; BetterPalette's window commands are optional. Missing window features are therefore marked ❌ and given a low priority, not ⛔.
- **Windows only** (`windows/PARITY.md` "Mac-only"): Calendar and Contacts need package identity (WinRT `AppointmentManager`/`ContactManager`), which the unpackaged app lacks; QR decoding and HEIC output have no in-box codec; Apple Intelligence, the Translation framework, Eject, Quick Look's real panel, Spaces, `swift:` extension shims and the Hyper key are Mac-only. Raycast's Mac-only features (Stage Manager, Apple Shortcuts, overriding macOS text replacements) are ⛔ on Windows.
- **Mac only:** Raycast's Windows-only pages and commands (Run, Games, Hibernate, the per-app volume mixer) are ⛔ on the Mac.

**Docs drift noticed (2026-10-11):**
- SCOPE §5 rules out "an extension store UI beyond a local list", and SCOPE's line on Raycast's services lists "the store API". ROADMAP 5.13 built a Store on both shells from Raycast's public listing (code still comes from GitHub at the listed commit), so store browsing is ✅ here. Left for the user to decide; not changed.
- Found and fixed on 2026-10-11 (each was a plain doc fix):
  - `windows/README.md`: the results described as a `ListBox`, Settings as "standard light WPF controls", extensions as "not ported yet", the top status dated 2026-10-03; managed settings checked only "for when Windows runs extensions and MCP servers" (both are enforced now); the keys "the Mac doesn't know yet" (`aiModels`, `aiProviders`, `translatorLanguages`… it has them since 2026-10-07); hotkey sides and remote MCP OAuth called Windows-only (the Mac has `modifierHotkeys` and `MCPOAuth.swift`); the Mac said to drop `windowsHtml`/`windowsRtf` and to reset a file it can't decode (`SettingsPassthrough.swift` keeps unknown fields and sets an unreadable file aside).
  - `windows/PARITY.md`: a `Scripts.cs` that doesn't exist (`ScriptCommands.cs`, `PaletteWindow.Scripts.cs`); item 15's "no managed-settings policy yet" and item 25's extension and MCP checks "ready" (both done); item 18's "the Mac has no name:/text:/date: filters", the hotkey entry's "no form for these" on the Mac, the rich-snippet note that the Mac would drop the keys, and `Translator.swift` "which has no view yet": all out of date since the Mac's port.
  - `docs/manual/core-features/snippets.md` said the Mac drops a snippet's formatting. It keeps it, but doesn't paste it, and doesn't remove it when the text is changed on the Mac.
  - `docs/manual/productivity/screen-tools.md` said Windows QR codes aren't supported "yet": a decided skip (PARITY "Mac-only").
  - `docs/manual/reference/windows.md`: "On Windows first" said none of it was on the Mac (most of it is), Settings' page list missed Raycast Extensions, Import and Privacy, and the providers missed Claude Code and the Codex CLI.
  - `docs/manual/reference/managed-settings.md`: no word of Windows' `claude-code` and `codex` provider names, or of a forced `AIBaseURL` refusing them.
  - `ROADMAP.md`: 5.7 still ended "the Mac to port", 5.1 said `{calculator}` and `{browser-tab}` were missing everywhere, the Windows status row said Windows leads Phase 5 (the Mac caught up), and Phase 6 had 6.11 and 6.12 ☐ on the Mac and 6.22 waiting on 5.15 (done on both).

---

## 1. Basics: Quickstart, Search Bar and Root Search

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Global launcher hotkey | Open or close the launcher from anywhere; customizable | ✅ | ✅ | Mac ⌃⌥Space (Settings → General → Hotkeys); Win Ctrl+Space (`windowsHotkey`) |
| Root search across apps, commands, settings | One list covering apps, commands, quicklinks, snippets, scripts, AI commands and System Settings panes | ✅ | ✅ | `Providers.swift`, `Providers.cs` (Windows Settings and Control Panel pages from PowerToys' list) |
| Apps by alternate names and Spotlight keywords | Also finds symlinked apps and localized names | 🟡 | 🟡 | Mac: the localized name, with the file name as a keyword; no `kMDItemKeywords`. Win: the exe name is a keyword (`Providers.cs`); no alternate names |
| Files inline in root search | File matches appear as a "Files" section in root results | ✅ | ✅ | Up to five rows under "Files": Mac `RootFiles.swift` (Spotlight, 150 ms debounce), Win `PaletteWindow.RootFiles.cs` |
| Recently used files on the empty search | Shown when nothing is typed | ✅ | ✅ | "Recent Files": Mac from Spotlight's last-used dates (`RootFiles.swift`), Win from the shell's Recent folder (`PaletteWindow.RootFiles.cs`) |
| Calendar events in root search | Today's upcoming events show in root | ✅ | ⛔ | Mac: "Up Next" on the empty search (`CalendarAgenda.swift`). Win: package identity (PARITY "Mac-only") |
| Contacts in root search | Optional root-search source | 🟡 | ⛔ | Mac: only the "Search Contacts" command (`ContactsSearch.swift`). Win: package identity |
| Raycast and extension settings searchable from root | Settings entries appear as results | 🟡 | 🟡 | "BetterPalette Settings" and `betterpalette://settings/<page>` on both; individual pages aren't root results |
| URL detection | A typed domain opens with https:// added | ✅ | ✅ | Ranked first (core) |
| Calculator inline | Maths answers as you type | ✅ | ✅ | Answer cards (`core/src/calc.rs`) |
| Colour conversion inline | Pasting hex, rgb, hsl, oklch… shows a preview and copy options | 🟡 | 🟡 | hex, rgb, hsl (`ColorFormats.swift`, `Answers/ColorFormats.cs`); no oklch, lab or named CSS colours |
| Command arguments in the search bar | Up to 3 typed or dropdown fields beside the query; ←/→ move between them | 🟡 | 🟡 | Arguments asked one at a time in the field: Mac for quicklinks, snippets, AI commands and scripts (text only); Win for the same, scripts with password and dropdown. Neither has an inline multi-field bar |
| Alias then space focuses the first argument | Typing an alias and a space jumps to the argument | 🟡 | 🟡 | Quicklink keywords work this way on both; a command alias doesn't open an argument field |
| Ranking: exact alias, alias prefix, fuzzy, then frecency | A fixed priority order | ✅ | ✅ | Exact alias first (`core/src/lib.rs`), then `core/src/matcher.rs` plus pick-learning |
| Root search sensitivity (Low/Medium/High) | A setting for how strict fuzzy matching is | ❌ | ✅ | Mac: the matcher's one fixed strictness. Win: Low/Medium/High as a filter over the core's answer (`RootSensitivity.cs`, `windowsSearchSensitivity`) |
| Compact window mode | The window shrinks to the search bar until you type | ❌ | ✅ | Mac: always full size. Win: `windowsCompactMode` (`PaletteWindow.RootOptions.cs`) |
| Pop to root after inactivity | Reset after a set number of seconds | ✅ | ✅ | "Start fresh after" (`keepQueryFor`, ROADMAP 2b.3) |
| Favorites section on the empty search | Pinned items above everything else | ✅ | ✅ | ⌘⇧F / Ctrl+Shift+F (`favorites`) |
| Reorder favorites | Move a favorite up or down from the Action Panel | ✅ | ✅ | Mac ⌥⌘↑/↓ (`Ergonomics.swift`); Win Ctrl+Alt+↑/↓ (`PaletteWindow.Ergonomics.cs`) |
| Parent directory with ⇧Tab | Goes up a folder while browsing a path | 🟡 | 🟡 | Path browsing works (`~/x/`, `C:\`), but ⇧⇥ puts the selected title in the search |
| Search history ↑/↓ | Cycles past queries at the list's ends | ✅ | ✅ | ↑ on an empty search, last 50 (`query-history.json`) |
| Reset search history | A settings button | ✅ | ✅ | A "Reset Search History" command on both (`cmd:reset-history`), not a settings button |
| Fuzzy matching | Matches without an exact string | ✅ | ✅ | First letter must start a word (`matcher.rs`) |
| Bangs and web fallback | (Raycast: a web search fallback) | ✅ | ✅ | 13k offline bangs plus a web fallback; goes beyond Raycast |
| "@manual" help through AI | Ask the AI about the manual | ❌ | ❌ | The manual is a static site (`scripts/build-docs.sh`) |
| The row or tile under the pointer lit; footer hints and chips as buttons | (Raycast is clickable throughout) | 🟡 | ✅ | Mac: clickable footer hints and ⌘K. Win 2026-10-15: hover on rows and tiles, footer and mode chip as buttons, chips' ×, copyable detail values (`ResultsList.Hover.cs`, `PaletteWindow.Mouse.cs`) |

## 2. Action Panel

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| ⌘K Action Panel | All actions for the selected item, with fuzzy filtering | ✅ | ✅ | ROADMAP 1.8; Ctrl+K on Windows |
| Primary, secondary and tertiary actions | ↵, ⌘↵ and ⌥↵ (Raycast) | ✅ | ✅ | ↵, ⌘↵ / Ctrl+↵ and ⇧↵ / Shift+↵ (the third key differs) |
| Sections in the panel | Favorites, Configure, Deeplink, Manage | 🟡 | ✅ | A flat list: `PaletteAction` (`Views.swift`, `Views.cs`) has no section. Win 2026-10-11: Ctrl+K sections (`ActionSections.cs`). |
| Submenus | Nested action lists; Esc goes back | ✅ | ✅ | Extension submenus (›) |
| Inline Set Hotkey recorder | Record a hotkey right inside the panel | 🟡 | ✅ | "Set Hotkey…" opens Settings on the command (`Palette.swift`, `PaletteWindow.Commands.cs`). Win 2026-10-15: Ctrl+K → Record Hotkey… records in the search field, clashes refused (`PaletteWindow.HotkeyRecord.cs`). |
| Action panel with the mouse | Hover selects, click or release runs, the wheel scrolls | ✅ | ✅ | Mac: `ActionPanelView` (Views.swift). Win 2026-10-15: `PaletteWindow.Mouse.cs` |
| Set Alias from the panel | Text field inline | ✅ | ✅ | ⌘K → Set Alias…; Win asks in the search field |
| Delete Hotkey or Alias from the panel | Shown when one is set | 🟡 | 🟡 | Mac: Settings → Commands & Hotkeys. Win: "Change Alias…" with an empty answer removes it; hotkeys in Settings |
| Configure Command / Extension (⇧⌘,) | Opens settings for the command or extension | ✅ | ✅ | ⌘⇧, / Ctrl+Shift+, (extensions only) |
| Disable Command (⇧⌘D) | Hide a command from the panel | ✅ | ✅ | ⇧⌘D / Ctrl+Shift+D on any command (on an app it's Hide from Search), re-enabled in Settings (`Ergonomics.swift`, `PaletteWindow.Ergonomics.cs`) |
| Copy Deeplink | Copy a link that runs the command | ✅ | ✅ | `Ergonomics.swift`, `PaletteWindow.Ergonomics.cs`; `DeepLinks.swift` and the Windows protocol handler run them |
| Reset Ranking | Clears frecency for the item | ✅ | ✅ | ⌘K → Reset Ranking |
| Destructive actions shown in red | Visual warning | ❌ | ✅ | Mac: action rows have no style (`PaletteAction`). Win: by title, or an extension's `Action.Style.Destructive` (`DestructiveActions.cs`) |
| Right-click opens the panel | — | ✅ | ✅ | ROADMAP 2b.1; ⌘M / Ctrl+M opens the native menu |
| Per-type actions: apps | Open, Show in Finder, Uninstall, Hide | ✅ | ✅ | Mac: plus Quit, Force Quit, Package Contents, Auto Quit. Win: Show in Explorer, Copy Path, Run as Administrator, Uninstall, Auto Quit, Hide from Search (`PaletteWindow.xaml.cs`) |
| Per-type actions: files | Open, Open With, Show in Finder, Copy Path, Move to Trash | ✅ | ✅ | Mac: ⌘K and the ⌘M menu. Win: Ctrl+K (Open With…, Copy File) and Explorer's menu on Ctrl+M (Delete to the Recycle Bin) |
| Per-type actions: calendar events | Open, Join, Copy Details | ✅ | ⛔ | Mac: `Palette.swift` "Join Meeting", "Copy Details". Win: no calendar |
| Action shortcuts work from the list | — | ✅ | ✅ | ROADMAP 2b.9 |

## 3. Command Aliases & Hotkeys

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Aliases for any command | Shown as a badge; an exact match comes first | ✅ | ✅ | `aliases`; Settings → Commands & Hotkeys / Keywords & Aliases |
| Alias prefix match boosts the command | Strict prefix, below an exact match | 🟡 | 🟡 | Exact alias only (`core/src/lib.rs`) |
| Alias character rules and lowercasing | a–z, 0–9 and spaces; ␣ shown for a space | 🟡 | 🟡 | The core lowercases aliases; no character rules and no ␣ badge |
| Global hotkey per command | Runs from anywhere | ✅ | ✅ | Mac `commandHotkeys` (Carbon); Win `windowsCommandHotkeys` (`RegisterHotKey`) |
| Hotkey recorder with keycaps and auto-save | Saves after about 1.5 s; Backspace clears | 🟡 | 🟡 | Records and clears; no countdown auto-save (`ShortcutRecorder.swift`, `HotkeyRecorder.cs`) |
| Conflict warning between commands | Red highlight naming the other command; overwrite option | ✅ | ✅ | The recorder refuses keys another command has and names it (`HotkeyClashes.swift`, `HotkeyClashes.cs`); no overwrite |
| Clash indicator on saved hotkeys | Red dot with a tooltip | 🟡 | 🟡 | "Shortcut conflicts" in Settings → General lists duplicates, overlaps and refused hotkeys; no dot on the row |
| Modifier-only and double-tap hotkeys per command | ⌘⌘, Right ⌘, L⌘+R⌘ | ✅ | ✅ | Mac: `Cmd Cmd`, `RightCmd`, `RightOption+Space` (`ModifierHotkeys.swift`). Win: `Ctrl Ctrl`, `RightCtrl`, `RightAlt+Space` (`Native/KeyHook.cs`). ROADMAP 5.10 |
| Single-key hotkeys (fn, F13–F18 alone) | Allowed with conditions | ⛔ | ⛔ | ROADMAP 2.18 (F-keys with modifiers still work) |
| Physical key vs key equivalent (layouts) | Per-hotkey layout mode | ❌ | ❌ | Mac: Carbon key codes (physical). Win: virtual keys. No per-hotkey choice |
| Shortcuts settings page with filters | All commands, filtered by category or status (Hotkey Set, Alias Set, Enabled, Disabled) | 🟡 | 🟡 | Mac: a grouped table with "Only with alias or hotkey" (ROADMAP 1.22) and a Disabled Commands list. Win: a searchable list and a "Disabled commands" card (`SettingsWindow.Phase5.cs`). No status filters |
| Inline editing in the table | Click to edit an alias or hotkey | ✅ | ✅ | Alias box and recorder per row |

## 4. Keyboard Shortcuts (global and list)

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Esc: back, then close | Back a view, or close at root | ✅ | ✅ | Optional close-at-once (ROADMAP 2b.4) |
| ⌘Esc jump to root | From any depth | ✅ | ✅ | Mac ⌘Esc (`Ergonomics.swift`). Win: Shift+Esc (Ctrl+Esc is the Start menu) |
| ⌘W close window | — | ✅ | ✅ | Ctrl+W |
| ⌘, Settings | — | ✅ | ✅ | Ctrl+, |
| ⇧⌘/ open the user guide | Opens the manual | ❌ | ✅ | A Keyboard Shortcuts sheet exists; no manual command. Win 2026-10-11: F1 or Ctrl+Shift+/ opens the bundled manual. |
| ⌥↑/⌥↓ previous or next page | Page through a long list | 🟡 | 🟡 | Mac: ⌥↑/⌥↓ jump sections, no paging. Win: PgUp/PgDn page; Alt+↑/↓ jump sections |
| ⌘↑/⌘↓ jump between sections | — | 🟡 | 🟡 | ⌥↑/⌥↓ / Alt+↑/↓ (a different binding) |
| Emacs ⌃N/⌃P (⌃F/⌃B) | Default navigation | 🟡 | 🟡 | ⌃N/⌃P and Ctrl+N/Ctrl+P only |
| Vim ⌃J/⌃K/⌃H/⌃L (optional) | A settings toggle | 🟡 | 🟡 | Always on, no setting: Mac ⌃J/⌃K, Win Alt+J/Alt+K (Ctrl+K is the action panel); no ⌃H/⌃L |
| ⌘F add to favorites | — | 🟡 | 🟡 | ⌘⇧F / Ctrl+Shift+F |
| ⌘O / ⇧⌘O / ⌥⌘O open, reveal, open with | Common item keys | 🟡 | 🟡 | Mac: ⌘O and ⌘⇧O in clipboard, Open With through ⌘M. Win: Ctrl+O / Ctrl+Shift+O in clipboard, Open With… on Ctrl+Shift+O for files. Not uniform across types |
| ⌘Y Quick Look toggle | Full Quick Look panel | ✅ | ✅ | Mac: the real `QLPreviewPanel` (`QuickLook.swift`). Win: Ctrl+Y panel over the list (`PaletteWindow.QuickLook.cs`) |
| ⌘E edit / ⌘I info / ⌘D duplicate | Common item keys | 🟡 | 🟡 | Mac: ⌘E edit, ⌘I Show Info, ⌘D duplicate snippet. Win: Ctrl+E edit, Ctrl+Shift+D duplicate snippet; no Show Info (Ctrl+M → Properties) |
| ⌘. pin / unpin | Common pin key | 🟡 | 🟡 | ⌘P / Ctrl+P in clipboard and snippets; ⌘⇧P / Ctrl+Shift+P for menus, extensions and emoji |
| ⌃X delete / ⌃⇧X delete all | — | ✅ | ✅ | Win: Ctrl+D / Ctrl+Shift+D (Ctrl+X stays Cut) |
| ⇧⌘C / ⇧⌘V secondary copy or paste | — | 🟡 | 🟡 | Copy Name or Copy Text in some modes; Paste as Rich Text on ⌘⇧V / Ctrl+Shift+V in clipboard history |
| ⌘1–9 run a row | (Raycast: AI chat numbers) | ✅ | ✅ | Hold ⌘ / Ctrl for hints |
| Form keys: ⌘↵ submit, Tab next field | — | ✅ | ✅ | Extension forms |
| Text editing ⌘A/C/X/V/Z, ⇧⌘Z | — | ✅ | ✅ | Win never claims Ctrl+A/C/V/X/Z/Y (`IsEditingChord`) |
| ⇧⌘B report bug / ⌥⌘F request feature for an extension | Opens a report flow | ❌ | ❌ | — |

## 5. Import & Export

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Export all settings and data | Encrypted `.rayconfig` covering 11 categories, with a passphrase | ✅ | ✅ | All settings as JSON with no secrets, one format for both (`Exchange.swift`, `Exchange.cs`); no passphrase. Mac also `scripts/backup-settings.sh` (git) |
| Export Snippets / Export Quicklinks (JSON) | Commands | ✅ | ✅ | `Exchange.swift` (Settings → Import & Export), `Exchange.cs` (Settings → Import) |
| Scheduled automatic exports with auto-delete | Daily, weekly or monthly | ❌ | ✅ | Win 2026-10-11: daily or weekly, the newest N kept (`ScheduledExport.cs`, `windowsScheduledExport`). |
| Import settings with a category checklist | Choose what to import | 🟡 | 🟡 | One card per source; categories can't be picked within a source |
| Import Snippets / Quicklinks (JSON) | Commands | ✅ | ✅ | Raycast export JSON, CSV `name,url,keyword` |
| Import Raycast aliases and hotkeys | Part of the `.rayconfig` | ✅ | ✅ | From the JSON export (`Exchange.swift`, `Exchange.cs`); hotkeys as Carbon key codes. Neither tried on a real export |
| Import the Raycast v2 encrypted `.rayconfig` | — | ❌ | ❌ | JSON export only; Windows says why it refuses |
| Import from other snippet tools | TextExpander, aText, Espanso, PhraseExpress | 🟡 | 🟡 | Mac: Alfred, macOS Text Replacements, Raycast. Win: AutoHotkey hotstrings, Raycast (`Import.cs`). Neither TextExpander nor Espanso |
| Duplicates skipped on import | Matching items skipped | ✅ | ✅ | Same link or same snippet text |
| Migrate from v1 | — | ⛔ | ⛔ | Not applicable |
| Import from other launchers | — | ✅ | ✅ | Mac: Wox, Alfred, Maccy. Win: Flow Launcher, PowerToys Command Palette. Goes beyond Raycast |

## 6. Settings

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Open at login | — | ✅ | ✅ | Mac `SMAppService`; Win HKCU `Run` |
| Show in menu bar | — | ✅ | ✅ | `showMenuBarIcon` (Win: the tray icon) |
| Replace Spotlight (⌘Space) | One-click assignment | 🟡 | 🟡 | Mac: ⌘Space can be picked; Spotlight's shortcut is turned off by hand. Win: hotkey presets in the tour; Windows Search's keys can't be taken |
| Follow system appearance / light and dark themes | Toggle | 🟡 | ✅ | Mac: the palette follows the system, Settings is always dark. Win: Settings follows Windows (Fluent), the palette is always dark. No override. Win 2026-10-26: the palette follows Windows' light or dark mode, or is set to Light or Dark (`PaletteTheme.cs`, `windowsPaletteTheme`). |
| Interface size | Default, Large, Larger | ✅ | ✅ | Compact, Comfortable, Large (`paletteScale`, ROADMAP 2b.5) |
| Show on: mouse screen, active window or primary screen | — | 🟡 | 🟡 | Mouse or active window (`showOnActiveScreen`); no primary-screen option |
| Customize root search sources | Files and Contacts toggles | 🟡 | ✅ | Toggles for bangs, settings panes, system and window commands, CPU pills, root files and recent files on both. Mac: contacts aren't a root source. Win: contacts ⛔ |
| Fallback commands: add, reorder, remove | Any command can be a fallback | 🟡 | 🟡 | Pick and order Search Files, Ask AI, web and quicklinks (Mac `fallbackCommands`, `Fallbacks.swift`; Win `windowsFallbackCommands`, `PaletteWindow.Fallbacks.cs`); not scripts, extensions or agents |
| Window activation (move to the active Space or switch) | Advanced setting | ❌ | ❌ | — |
| Favicon provider choice | DuckDuckGo, Google, Raycast or none | ✅ | ✅ | The site's own origin only, plus a private-domain list (`Favicons.swift`, `Favicons.cs`); goes beyond Raycast on privacy |
| Open folders in Finder tabs | Toggle | ❌ | ❌ | Explorer tabs on Windows |
| System proxy and custom CA | Connection settings | ✅ | ✅ | Mac: `CorporateNetwork.swift` gives extensions' Node the system proxy (static or PAC) and trusted roots (ROADMAP 5.23); no proxy credentials or SOCKS. Win: .NET follows the system proxy; extensions' Node gets neither. Win 2026-10-11: the system or WinHTTP proxy and enterprise roots for Node (`Extensions/CorporateNetwork.cs`). |
| Settings search | Search all settings | ✅ | ✅ | "Search settings…" / "Find a setting" |
| Settings window layout | Grouped sidebar, page headers, list and editor for snippets and quicklinks | ✅ | ✅ | Mac: `SettingsWindow.swift`, `SnippetsSettings.swift`. Win 2026-10-15: the Mac's groups, order and subtitles from `shared/settings-pages.json`, Windows 11 cards with footnotes, Snippets and Quicklinks as list and editor (`SettingsPages.cs`, `SettingsWindow.SnippetEditor.cs`, `SettingsWindow.QuicklinkEditor.cs`) |
| Applications: extra search scopes | Add folders to scan for apps | ❌ | ✅ | Mac: fixed roots (`Providers.swift`). Win: `windowsAppFolders`, two levels deep (`AppFolders.cs`) |
| Per-app alias, hotkey and enable | — | ✅ | ✅ | Commands / Keywords & Aliases; Hide from Search |
| Hotkey action on an app: toggle visibility | Pressing an app's hotkey hides it if it's in front | ❌ | ✅ | Mac: a command hotkey only launches (`Hotkeys.swift`). Win: `windowsAppHotkeyToggles` minimizes the app when it's in front (`PaletteWindow.RootOptions.cs`) |
| Extensions: enable or disable individual commands | — | ✅ | ✅ | `disabledCommands` (ROADMAP 2c.7) |
| Extensions: uninstall from Settings | — | ✅ | ✅ | Mac `ExtensionsSettings.swift` (to the Trash); Win `SettingsWindow.Extensions.cs` |
| About: check for updates | — | ⛔ | ⛔ | SCOPE TL;DR 5: no updater |
| About: send feedback | — | ❌ | 🟡 | Win 2026-10-11: Save diagnostics… writes a local zip; nothing is sent (`Diagnostics.cs`). |
| Account and organizations pages | — | ⛔ | ⛔ | No accounts (SCOPE §5) |

## 7. New in Raycast v2 (items not covered elsewhere)

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Glass redesign and floating footer | The v2 look | ✅ | ✅ | ROADMAP Phase 1; Win acrylic on 22H2+ |
| Grid layouts for emoji and screenshots | — | ✅ | ✅ | Emoji, screenshots and Brand Icons are grids on both (`TileGrid.swift`, `PaletteWindow.Grids.cs`) |
| Hotkeys set straight from the Action Panel | — | ✅ | ✅ | ⌘K → Set Hotkey… |
| File search merged into root search | — | ✅ | ✅ | See §1 "Files inline" |
| Quick AI as the default fallback | — | ✅ | ✅ | "Ask AI ⇥" hint (ROADMAP 1.4) |
| Chat branching, context summarization | — | ❌ | 🟡 | Win: Branch Chat from Here (`PaletteWindow.ChatDepth.cs`); no summarization. See §31 |

## 8. Snippets

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Search Snippets (paste or copy) | List with a preview | ✅ | ✅ | `sn` / `snip`; ↵ paste, ⌘↵ copy |
| Create Snippet command from the palette | A form in the launcher | ✅ | ✅ | Root "Create Snippet", ⌘N / Ctrl+N in Search Snippets (ROADMAP 5.14) |
| Name, keyword, tags | — | ✅ | ✅ | ROADMAP 2.4 |
| Hotkey per snippet | — | ✅ | ✅ | Listed with commands |
| Keyword auto-expansion everywhere | — | ✅ | ✅ | Mac: event tap (Input Monitoring). Win: `Native/TypingHook.cs` |
| Expansion modes | Immediately, or after a delimiter (kept or discarded) | ✅ | ✅ | `snippetOptions.mode` |
| Expand within words | Toggle | ✅ | ✅ | `snippetOptions.withinWords` |
| Override system snippets | Experimental | ❌ | ⛔ | Win: Windows has no system text replacements |
| Injection delay / response time | Five levels each | 🟡 | 🟡 | One delay before pasting (0–0.6 s); no response-time setting |
| Completion sound | — | ❌ | ✅ | Win: `windowsSnippetSound` (Windows' own sounds, off by default) |
| Disabled applications for expansion | List (1Password and Keychain by default) | ✅ | ✅ | `snippetOptions.disabledApps` (password managers by default); VMs and remote desktops pause it |
| Pin snippets | — | ✅ | ✅ | ⌘P / Ctrl+P, a Pinned section |
| Edit, duplicate, delete | — | ✅ | ✅ | In the palette: edit opens Settings on it; ⌘D / Ctrl+Shift+D duplicate; ⌃X / Ctrl+D delete (asks) |
| Filter by tag | — | ✅ | ✅ | ⇥ tag filter, `#tag` search |
| Placeholders | See §24 | ✅ | ✅ | Raycast syntax (`Placeholders.swift`, `Placeholders.cs`); `{calculator}` and `{browser-tab}` on Windows only (§24) |
| Rich text snippets | (SCOPE parity note) | ❌ | ✅ | Mac: plain text (a save keeps Windows' `windowsHtml`/`windowsRtf`, `SettingsPassthrough.swift`). Win: HTML and RTF kept with the snippet (`Snippets.Rich.cs`) |
| Import / export JSON | — | ✅ | ✅ | `Exchange.swift`, `Exchange.cs` |
| Shared team snippets | Organization library | ⛔ | ⛔ | Raycast cloud and teams (SCOPE §5) |
| Configurable primary action for Search Snippets | Paste or copy | ❌ | ✅ | Mac: ↵ pastes. Win: `windowsSnippetPrimaryAction` |

## 9. Quicklinks

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Web, file, folder and deep-link quicklinks | — | ✅ | ✅ | ROADMAP 2.3 |
| Open With app | — | ✅ | ✅ | `openWith` (an `.exe` path on Windows) |
| Tags and tag filter | — | ✅ | ✅ | `#tag` |
| Favicon icon automatically | — | ✅ | ✅ | Own origin only |
| Custom icon picker | Pick any icon | ✅ | ✅ | `icon`, an emoji or an image file (Mac Settings → Quicklinks, Win `QuicklinkDialog.cs`) |
| Multiple named arguments | `{argument name="org"}` and more | ✅ | ✅ | Each asked in turn in the field (`Palette.swift`, `PaletteWindow.Quicklinks.cs`) |
| Argument default and options | Default values and dropdowns | ✅ | ✅ | Defaults prefilled, options as rows |
| Other placeholders in links | Date, clipboard, selection, calculator | 🟡 | ✅ | Mac: every placeholder but `{calculator}` and `{browser-tab}`. Win: all of them (§24) |
| Create Quicklink command in the launcher | Form, with ⌘↵ to save | 🟡 | 🟡 | "Create Quicklink from Browser Tab", or ⌘S / Ctrl+S on a typed URL; a blank one only in Settings |
| Autofill from the browser tab or clipboard | Fills the link from the front tab | ✅ | ✅ | The front tab: Mac by Apple Events or Accessibility (`BrowserTab.swift`), Win by UI Automation (`BrowserTab.cs`) |
| Library of ready-made quicklinks | Browse and add | 🟡 | 🟡 | Bangs cover about 13k sites without setup |
| Search Quicklinks command | A dedicated list | 🟡 | ✅ | Quicklinks appear in root search; no dedicated mode. Win 2026-10-11: Search Quicklinks (`cmd:quicklinks`). |
| Pin / Hide in Root Search | — | ✅ | ✅ | Favorites, query pins, and Disable Command (⇧⌘D / Ctrl+Shift+D) |
| Copy Name / Copy Link | — | 🟡 | ✅ | ⌘↵ / Ctrl+↵ copies the link; no Copy Name. Win 2026-10-11: Copy Name on quicklinks. |
| Duplicate, Delete (with a warning) | — | 🟡 | 🟡 | In Settings. Mac: right-click Duplicate and Delete (ROADMAP 1.23). Win: edit and delete, no duplicate |
| Prefer existing tabs | Switch to an open tab instead of a new one | ❌ | 🟡 | Win 2026-10-15: a window already showing the address comes forward (`ExistingTab.cs`, `windowsQuicklinkPreferExistingTab`); background tabs have no address. |
| Pass selected text as the argument | When run by hotkey | 🟡 | 🟡 | `{selection}` in the link works; not automatic for a hotkey |
| Save as Quicklink (from file search) | Action | 🟡 | ✅ | On typed URLs and clipboard links, not on files. Win 2026-10-11: on files and folders (`FileExtras.cs`). |
| Import JSON | — | ✅ | ✅ | Raycast export, CSV; Mac also Wox and Alfred, Win Flow Launcher and PowerToys |
| Export JSON | — | ✅ | ✅ | `Exchange.swift`, `Exchange.cs` |
| Shared org quicklinks | — | ⛔ | ⛔ | SCOPE §5 |
| "Try it" test before saving | (BetterPalette extra) | ✅ | ❌ | Mac: Settings → Quicklinks. Win: the dialog has none |

## 10. Clipboard History

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Text, images, files, links, colours | — | ✅ | ✅ | `ClipboardHistory.swift`, `ClipboardHistory.cs` |
| Emails type and filter | Emails as their own type | ✅ | ✅ | Email in the filter bar |
| Keeps original formats; "Paste as" rich, RTF, HTML | — | ✅ | ✅ | HTML and RTF sealed per item, Paste as Plain / Rich Text (`ClipboardHistory.swift`, `ClipboardHistory.Rich.cs`) |
| Paste as plain text | — | ✅ | ✅ | ⇧↵ / Shift+↵ |
| Prefer pasting as plain text (setting) | Always strip formatting | ❌ | ❌ | ↵ keeps the formatting on both and ⇧↵ / Shift+↵ pastes plain; no setting makes plain the default |
| Groups simultaneous copies into one entry | Multi-item copies become one entry | ❌ | ✅ | Win 2026-10-11: copies from one app within 500 ms are one item (`windowsClipboardGroupCopies`). |
| Rename entries | ⌘E | ✅ | ✅ | ⌘R / Ctrl+R Rename… |
| Edit before pasting | — | ✅ | ✅ | ⌘E / Ctrl+E Edit… |
| Pin | ⌘. | ✅ | ✅ | ⌘P / Ctrl+P |
| Delete one / delete in bulk | ⌃X; ⇧⌘X by time window | 🟡 | ✅ | Delete one, or all unpinned; no "last hour or day" choice. Win 2026-10-11: Delete Items from the Last Hour / 24 Hours. |
| Filter by type | ⌘P menu | ✅ | ✅ | Filter bar, ⇥ / ⌘T / Ctrl+T |
| OCR text extraction (searchable) | Fast or Accurate mode | 🟡 | 🟡 | Idle or off (`clipboardOcr`) on both. Mac: accurate only. Win: Windows OCR has one speed |
| QR code extraction from images | — | ✅ | ⛔ | Win: no in-box QR decoder (PARITY "Mac-only") |
| Paste as PNG | For images | ❌ | ✅ | Win 2026-10-11: a .png file plus the PNG format (`PaletteWindow.ClipExtras.cs`). |
| Share via the system sheet | — | 🟡 | ✅ | File items through ⌘M / Ctrl+M only. Win 2026-10-11: Share… through `DataTransferManagerInterop` (`ClipShare.cs`). |
| Send to AI Chat | — | ❌ | ✅ | Win: Send to AI Chat (Ctrl+Shift+A), a chip in the chat (`PaletteWindow.AiContext.cs`) |
| Save as Snippet | — | ✅ | ✅ | ⌘S / Ctrl+S |
| Retention 1 day … unlimited | Presets up to "Unlimited" | 🟡 | 🟡 | 1–365 days or Unlimited (`clipboardKeepForever`) on both; both cap at 1,000 unpinned items |
| Disabled applications | — | ✅ | ✅ | `clipboardIgnoredApps` plus concealed and transient types |
| Primary action: paste or copy | Setting | ✅ | ✅ | `clipboardPrimaryAction` |
| Link previews (favicon or social card) | — | 🟡 | 🟡 | Favicons yes, social cards no (privacy) |
| Move the used item to the top | Setting | ✅ | ✅ | Recopying bumps it; not switchable |
| Paste sequentially (paste stack) with timeout and line breaks | — | 🟡 | 🟡 | Add with ⌘⇧↵ / Ctrl+Shift+↵, paste all with ⌥↵ / Alt+↵, one per line; no one-at-a-time paste or timeout |
| Ask Clipboard (AI tool over the history) | `@clipboard` | ❌ | ✅ | Win: `@clipboard` (`AiLocalTools.cs`); password managers and ignored apps left out |
| Paste to the front app by name | — | ✅ | ✅ | "Paste to <app>" (ROADMAP 2b.8) |
| Encrypted at rest | — | ✅ | ✅ | AES-GCM (Win: key wrapped with DPAPI); goes beyond Raycast's documented behaviour |
| Org-enforced retention and ignored apps | Enterprise admin control | ✅ | ✅ | Managed `ClipboardMaxDays`, `ClipboardIgnoredApps`, `ClipboardHistoryEnabled` (`Managed.swift`, `Managed.cs`) |

## 11. Raycast Notes / Floating Notes

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Notes window, Create Note, Search Notes | Floating Markdown notes | ⛔ | ⛔ | ROADMAP "Not wanted: notes" |
| Markdown shortcuts, slash menu, format bar | — | ⛔ | ⛔ | Same |
| Pin notes, ⌘0–9, browse ⌘P, zoom | — | ⛔ | ⛔ | Same |
| Recently Deleted | — | ⛔ | ⛔ | Same |

## 12. Focus

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Focus sessions (block or allow apps and sites, goal, timer) | — | ⛔ | ⛔ | ROADMAP "Not wanted: focus sessions" |
| Focus categories, Focus Bar, snooze, macOS Focus filters, deeplinks | — | ⛔ | ⛔ | Same |

## 13. File Search

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Search Files command with details | — | ✅ | ✅ | `f` mode. Mac: Spotlight (`FileSearch.swift`). Win: Windows Search over ADO (`FileSearch.cs`) |
| Files in root search | — | ✅ | ✅ | §1 |
| Content search | Text inside files, needs the OS index | ✅ | ✅ | Name / Contents with ⇥ |
| Path navigation | — | ✅ | ✅ | `~/…/`, `~\`, `C:\`; ⇥ steps in |
| Sort a folder by date modified, created or name, remembered per folder | ⇧⌘P | ❌ | 🟡 | Win 2026-10-11: date or name, per folder (`windowsFolderSort`); not created. |
| Custom index (gitignore, .rayignore, node_modules skipped) | Raycast's own engine | 🟡 | 🟡 | The OS index's rules. Mac skips caches and hidden folders; Win skips AppData, node_modules, dot folders and build output. No ignore files |
| Search scopes: add folders | — | ✅ | ✅ | Mac `fileSearchScopes`, Win `windowsFileSearchScopes` |
| Include hidden files | Toggle | ✅ | ✅ | Mac `fileSearchHidden`, Win `windowsFileSearchHidden` |
| Exclude from Index action | — | ❌ | ✅ | Win 2026-10-11: our own list (`windowsFileSearchExcluded`). |
| Quick Look | — | ✅ | ✅ | §4 ⌘Y |
| Open in Terminal (folders) | — | ❌ | ✅ | Win 2026-10-11: Ctrl+Alt+T, Windows Terminal or cmd. |
| Save as Quicklink | — | ❌ | ✅ | Win 2026-10-11: on files and folders. |
| Share… | — | ✅ | ✅ | ⌘M / Ctrl+M (Explorer's menu) |
| Send to Quick AI or AI Chat | Attach a file to AI | ❌ | ✅ | Win: Send to AI Chat on file rows (text and pictures; folders and binaries refused) |
| Copy Path / Copy Name / Show Info | — | ✅ | ✅ | Win: Properties through Ctrl+M |
| `@file-search` / `@finder` AI tools | AI can search files | ❌ | 🟡 | Win: `@files` (Windows Search: names, paths, sizes, never contents); no Explorer-selection tool |
| Drag a file out; drop files in | — | ✅ | ✅ | Goes beyond Raycast |
| Image conversion and OCR on files | — | ✅ | ✅ | ROADMAP 2.22, 2.1 (Win: no HEIC output) |

## 14. Extensions

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Store browsing and one-key install | — | ✅ | ✅ | ROADMAP 5.13: Raycast's listing, source from GitHub at the listed commit, a capability scan and a confirmation before the build (`ExtensionStore.swift`, `StoreView.swift`; `ExtensionStore.cs`, `StoreWindow.cs`) |
| Install from a local list or catalog in-app | — | ✅ | ✅ | The Store, plus `install-extension.sh` / `install-extension.ps1` |
| Installed list with configure and view source | — | ✅ | 🟡 | Mac: a page per extension with preferences, source commit, Show in Finder, Uninstall (`ExtensionsSettings.swift`). Win: a card per extension with preferences and Uninstall; no source link |
| Automatic background updates | — | ⛔ | ⛔ | Pinned commits by design (SCOPE §4) |
| Check for Extension Updates / version history | Manual check | ✅ | ✅ | Commit or source tree against `extensions.lock.json`; no version history |
| Private org extensions | — | ⛔ | ⛔ | Raycast teams store (SCOPE §5) |
| AI Extensions (extensions as AI tools) | Extensions expose tools to AI | ❌ | ✅ | AI tools are MCP, skills and memory only. Win 2026-10-15: an extension's `tools`, per-extension switch, @-mentioned, approved like MCP (`Extensions/ExtensionTools.cs`). |
| Sandboxed extension runtime | (Raycast: not sandboxed) | ✅ | ✅ | Mac `ExtensionSandbox.swift`; Win AppContainer + Job object. Goes beyond Raycast |
| OAuth sign-in | — | 🟡 | 🟡 | Your own redirect works; Raycast's OAuth proxy is refused |
| Menu-bar commands | — | ✅ | ✅ | Mac `ExtensionMenuBar.swift`; Win submenus of the tray menu |
| Form.FilePicker, date pickers | API surface | ❌ | 🟡 | Win: Form.FilePicker (`Native/FileOpenDialog.cs`). Dates are typed on both |
| Native `swift:` modules | — | 🟡 | ⛔ | Mac: seven answered natively (ROADMAP 2c.6). Win: PARITY "Mac-only" |
| `npm run dev` hot reload for developers | — | ❌ | ❌ | Rebuilt with the install script |

## 15. Translate

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Inline translation ("… in french") | — | ✅ | ✅ | Mac: on-device Translation on macOS 26, else AI (`Translator.swift`). Win: AI only (`Translator.cs`) |
| Translator view (source over target, live) | — | ✅ | ✅ | "Translate" and "Translate Selection": Mac `PaletteAI.swift` (on-device Translation first), Win `PaletteWindow.Translate.cs` (ROADMAP 5.18) |
| Detect the source language | — | ✅ | ✅ | Implicit in Translation and AI |
| Word and character counts | — | ❌ | ✅ | Win: under both texts (`Translator.cs` `Counts`) |
| Swap languages ⌘S; source and target pickers ⌘P / ⇧⌘P | — | 🟡 | ✅ | Mac: ⇥ cycles your targets, ⌘L lists all; no source picker or swap. Win: Ctrl+S swap, Ctrl+P source, Ctrl+L target |
| Copy translation / copy source / paste | — | ✅ | ✅ | ↵ copy, ⌘↵ / Ctrl+↵ paste, Copy Original and Translation |
| Continue in AI Chat | — | ❌ | ✅ | Win 2026-10-11: Continue in AI Chat (Ctrl+Shift+A) from the translator, the original and the translation as chips. |
| Default languages; use the selected text as source | Settings | ✅ | ✅ | `translatorLanguages` (shared), "Translate Selection" |
| Custom fixed language-pair commands | With an alias or hotkey | 🟡 | 🟡 | The default AI commands include Translate to English and to French |

## 16. Emoji & Symbols

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Search by name, keyword, category | — | ✅ | ✅ | Unicode keywords, groups (ROADMAP 2c.10, 2c.11) |
| Grid view | — | ✅ | ✅ | 8 columns |
| Column count setting (6–10), ⌘+/⌘−/⌘0 | — | ❌ | 🟡 | Fixed at 8. Win 2026-10-11: emoji a line, 6–10 (`windowsEmojiColumns`); no zoom keys. |
| Default skin tone; paste or copy with a skin tone | — | ✅ | ✅ | `EmojiExtras.swift`, `EmojiExtras.cs` (ROADMAP 5.19); separate keys for now (`emojiSkinTone`, `windowsEmojiSkinTone`) |
| AI results when nothing matches; ⇥ for AI alternatives | — | 🟡 | 🟡 | "Ask AI for emoji" when nothing matches; no ⇥ alternatives |
| Custom keywords per emoji; save AI keywords | — | 🟡 | 🟡 | Add Keywords… (`emojiKeywords`, `windowsEmojiKeywords`); AI keywords aren't saved |
| `:` inline autocomplete in text fields | — | ❌ | ❌ | — |
| Paste and keep open | ⇧⌘↵ | ✅ | ✅ | ⇧↵ / Shift+↵ |
| Copy Unicode code point | — | ✅ | ✅ | ⌘⇧C / Ctrl+Shift+C |
| Pin emoji | ⌘. | ✅ | ✅ | ⌘⇧P / Ctrl+Shift+P |
| Configurable primary action | — | ❌ | ✅ | ↵ pastes. Win 2026-10-11: paste or copy (`windowsEmojiPrimaryAction`). |
| Symbols and kaomoji | — | 🟡 | 🟡 | Through the Unicode Symbols and Kaomoji extensions |
| Brand icons and SVG logos | (Not in Raycast core) | ✅ | ✅ | simple-icons (a grid on both) and svgl. Goes beyond Raycast |

## 17. Calendar

Windows has no calendar access: WinRT's `AppointmentManager` needs package identity (PARITY "Mac-only"), so every row is ⛔ there.

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| My Schedule list | — | ✅ | ⛔ | `cal`; today and tomorrow (`CalendarAgenda.swift`) |
| Sections by time, filter by title | — | 🟡 | ⛔ | Search filters; today and tomorrow only |
| Choose visible calendars | — | ✅ | ⛔ | Settings → Calendar (`hiddenCalendars`) |
| Create Event (title, times, attendees, location, reminders) | — | 🟡 | ⛔ | In plain words from My Schedule or root search, then a calendar to pick (`CalendarActions.swift`, ROADMAP 5.11); no attendees, location or reminders |
| Accept / decline invites ⌃A / ⌃D | — | ⛔ | ⛔ | Mac: EventKit can't set your answer (ROADMAP 5.11); invitations are marked and ⌘R opens them in Calendar |
| Block time ⇧⌘B, email attendees ⇧⌘E, copy availability ⌃⌥A | — | 🟡 | ⛔ | Copy Availability (today, tomorrow, this week; working hours in Settings); no block time or email attendees |
| Copy details / title / attendees | — | 🟡 | ⛔ | Copy Details, Copy Meeting Link |
| Delete event | — | ❌ | ⛔ | — |
| Join meeting from root and from the list | — | ✅ | ⛔ | Up Next row, ↵ Join |
| Conference providers (about 15) | Zoom, Meet, Teams, Slack Huddles, Webex, FaceTime, Whereby, Jitsi… | ✅ | ⛔ | 23, Slack Huddles, FaceTime, Whereby and Jitsi among them; Outlook Safe Links unwrapped (`CalendarActions.swift`) |
| Google Meet browser preference | — | ❌ | ⛔ | — |
| Auto-join meetings (with confirmation, camera first) | — | ❌ | ⛔ | — |
| Menu-bar agenda (timing, meetings only, auto-hide) | — | 🟡 | ⛔ | The menu shows the next meeting with Join (ROADMAP 2.23); no countdown or options |
| `@calendar` AI tool | — | ❌ | ⛔ | — |

## 18. Calculator

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Arithmetic and functions | — | ✅ | ✅ | `core/src/calc.rs` |
| Natural-language input ("2 power 10") | — | 🟡 | 🟡 | Symbols and common functions; few word operators |
| Units | — | ✅ | ✅ | `core/src/convert/units.rs` |
| Currency | — | ✅ | ✅ | ECB daily rates, offline |
| Crypto | — | ❌ | ✅ | Would mean a new network source. Win 2026-10-15: opt-in CoinGecko prices, cached hourly (`CryptoRates.cs`, `windowsCryptoRates`). |
| Percentages, discounts, tips | — | ✅ | ✅ | `15% of`, `+10%`, `25% off` |
| Time zones ("5pm ldn in sf") | — | ✅ | ✅ | `WorldClock.swift`, `Answers/WorldClock.cs` |
| Dates ("monday in 3 weeks", days left in the quarter) | — | 🟡 | 🟡 | until, since, between, ± offsets; no quarter or week-number queries |
| Durations in human form, workdays | — | 🟡 | 🟡 | Workdays on both (`DateMath.swift`, `Answers/DateMath.cs`); no human-form durations |
| Design units (in to px at a given DPI) | — | 🟡 | 🟡 | px, pt, pc and rem at CSS's 96 dpi (`units.rs`); no other DPI |
| Hyperbolic and reciprocal trig (sinh, cot, csc…) | — | 🟡 | 🟡 | sinh…atanh (`calc.rs`); no sec, csc or cot |
| ISO 8601 / timestamps | — | 🟡 | 🟡 | Unix timestamps both ways in UTC (`core/src/timestamp.rs`); no ISO 8601 with zones |
| City and airport codes in time-zone queries | — | 🟡 | 🟡 | City names; airport codes not verified |
| ↵ copy / ⌘↵ paste | — | ✅ | ✅ | — |
| Copy unformatted answer; copy question and answer | ⌥⌘C, ⌥⇧⌘C | 🟡 | ✅ | Copy Question and Answer (⇧⌘C / Ctrl+Shift+C); no unformatted copy. Win 2026-10-11: Copy Unformatted Answer (Ctrl+Shift+↵). |
| Calculator history | — | ✅ | ✅ | ROADMAP 2.8 |
| Decimal separator from the system locale | — | ❌ | ✅ | Mac: `.` decimals and `,` thousands. Win: a comma when the region format uses one (`lc_set_decimal_comma`, a core opt-in the Mac doesn't call) |
| `{calculator}` placeholder | — | ❌ | ✅ | §24 |

## 19. Screenshots

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Search Screenshots by OCR text | — | ✅ | ✅ | ROADMAP 2.15; the OCR stays in memory |
| Paste Latest Screenshot | — | ✅ | ✅ | `cmd:paste-screenshot` |
| `name:` / `text:` / `date:` filters | — | ✅ | ✅ | `Screens.swift`, `Screenshots.cs` |
| Grid with column count | — | 🟡 | 🟡 | A grid, 4 a line (`TileGrid.swift`, `PaletteWindow.Grids.cs`); no column setting |
| Search scopes (CleanShot, Desktop, custom) | — | ✅ | ✅ | Mac `screenshotFolders`, Win `windowsScreenshotFolders` |
| Include all media | — | ❌ | ❌ | — |
| OCR Fast / Accurate; OCR of cloud files | — | ❌ | ❌ | One fixed mode |
| Storage duration; keep pinned | — | ⛔ | ⛔ | Nothing is stored: OCR is kept in memory only (ROADMAP 2.15) |
| Copy Text from Image | — | ✅ | ✅ | ROADMAP 2.1 |
| Screen recording, annotation | (v2 video) | ⛔ | ⛔ | ROADMAP "Not wanted" |

## 20. Window Management

The command lists are identical on both shells (`Providers.swift` `windowCommands`, `WindowCommands.cs`), off by default (SCOPE §8 #4).

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Halves, maximize, center | — | ✅ | ✅ | `WindowCommands.swift`, `WindowCommands.cs` |
| Thirds and two-thirds, quarters | — | ✅ | ✅ | — |
| Reasonable size, almost maximize, center half | — | ✅ | ✅ | — |
| Next display | — | ✅ | ✅ | — |
| Previous display | — | ✅ | ✅ | ROADMAP 5.16 |
| Fourths and sixths | — | ❌ | ✅ | Low (BetterModifiers). Win 2026-10-15: with the window commands. |
| Maximize height or width | — | ❌ | ✅ | Low. Win 2026-10-15: with the window commands. |
| Move up, down, left or right (keep size) | — | ❌ | ✅ | Low. Win 2026-10-15: with the window commands. |
| Exact move or resize commands | — | 🟡 | 🟡 | Custom layouts as screen fractions (`customLayouts`) |
| Restore previous size | — | ✅ | ✅ | ROADMAP 5.16 |
| Toggle fullscreen; minimize | — | 🟡 | 🟡 | Toggle Fullscreen (Win: maximize); minimize only from Switch Windows |
| Next or previous Space; desktops 1–9 | — | ❌ | ❌ | Low. Win: no public API to switch virtual desktops |
| Focus the next or previous window of the app | — | ❌ | ❌ | Low |
| Gaps and edge spacing | — | ✅ | ✅ | `windowGap` |
| Cycling halves on repeat | — | ✅ | ✅ | ½ → ⅓ → ⅔ |
| Respect Stage Manager | — | ❌ | ⛔ | Low. Win: no Stage Manager |
| Multi-app layouts (up to 8 apps, other windows minimized or closed, save the current layout) | — | ❌ | 🟡 | Low. Win 2026-10-26: Save Current Layout… and a command per layout: launches what isn't running and places each window (`WindowLayouts.cs`, `windowsWindowLayouts`); other windows aren't minimized. |
| Window-management deeplinks | — | 🟡 | 🟡 | `betterpalette://run?action=window:left` through generic run links |

## 21. Navigation (menu items and windows)

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Search menu bar items of the front app | — | ✅ | ✅ | `m`; pins per app (`MenuItems.swift`, `MenuItems.cs`) |
| Switch Windows (every window of every app, by title) | — | ✅ | ✅ | `win` (`SwitchWindows.swift`, `SwitchWindows.cs`; ROADMAP 5.2) |
| Window actions: minimize, close, fullscreen, hide app | — | ✅ | ✅ | From Switch Windows (Win: no Hide; Windows has none) |

## 22. Hyper Key

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Remap a key to ⌃⌥⇧⌘ (Caps Lock, F-key, a modifier) | — | ⛔ | ⛔ | ROADMAP 2.17: left to BetterModifiers; hotkeys accept Hyper chords |
| Include Shift, quick-press action, ✦ glyph, Secure Input compatibility | — | ⛔ | ⛔ | Same |

## 23. Cloud Sync

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Sync settings, snippets, quicklinks, AI chats, MCP, layouts | — | ⛔ | ⛔ | SCOPE §5; keep `settings.json` in your own git repo instead |
| Device management | — | ⛔ | ⛔ | Same |

## 24. Dynamic Placeholders

One engine per shell, the same syntax: `Placeholders.swift` and `Placeholders.cs` (ROADMAP 5.1), used by snippets, quicklinks and AI command prompts.

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| `{clipboard}` | — | ✅ | ✅ | — |
| `{clipboard offset=N}` | The Nth previous copy | ✅ | ✅ | From Clipboard History |
| `{snippet name="…"}` | Embed another snippet | ✅ | ✅ | Loop guard, 8 levels |
| `{cursor}` | Where the caret lands after paste | ✅ | ✅ | ← presses after the paste |
| `{date}` `{time}` `{datetime}` | — | ✅ | ✅ | — |
| `format=`, `locale=`, `offset=` on dates | Custom format and relative dates | ✅ | ✅ | Unicode patterns on both |
| `{day}` weekday | — | ✅ | ✅ | — |
| `{uuid}` | — | ✅ | ✅ | — |
| `{selection}` | Selected text (AI commands, quicklinks) | ✅ | ✅ | Placed anywhere in a prompt or link |
| `{argument}` with `name`, `default` and `options` (up to 3) | Prompted input | ✅ | ✅ | Asked in snippets, quicklinks and AI commands |
| `{calculator}` | Evaluate an expression | ❌ | ✅ | Win: `{calculator "2*(3+4)"}` through the core (`Placeholders.cs`, `Calculator.cs`) |
| `{browser-tab}` (format, selector) | Content of the front tab | ❌ | 🟡 | Mac: the reader exists (`ExtensionBrowser.swift`). Win: `format=` markdown, text, html or url (`BrowserTabPlaceholder.cs`); no `selector=` |
| Modifiers: uppercase, lowercase, trim, percent-encode, json-stringify, raw | Chainable with pipes | ✅ | ✅ | — |
| Placeholders in quicklinks and AI commands | — | ✅ | ✅ | — |

## 25. System Commands

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Lock, sleep, sleep displays, restart, shut down, log out, screen saver | — | ✅ | ✅ | `SystemCommands.swift`, `SystemCommands.cs` (the Mac's `sys:` ids) |
| Hibernate | Windows | ⛔ | ✅ | Mac: Raycast's Windows-only command. Win: not in `SystemCommands.cs`. Win 2026-10-11: listed when hibernation is on (`SystemToggles.cs`). |
| Media: play/pause, next, previous | — | ✅ | ✅ | ROADMAP 5.20 |
| Volume: mute, up, down, set, 0–100% presets | — | ✅ | ✅ | Plus `volume 40` in root search |
| Per-app volume and volume mixer | Windows | ⛔ | ✅ | Mac: Windows-only in Raycast. Win: `Native/Audio.cs` drives the default device only. Win 2026-10-11: the Volume Mixer mode (`PaletteWindow.Mixer.cs`, `Native/AudioSessions.cs`). |
| Toggle microphone mute | — | ✅ | ✅ | — |
| Show Desktop | — | ✅ | ✅ | — |
| Toggle system appearance | — | ✅ | ✅ | Toggle Dark Mode |
| Toggle Stage Manager / HDR / Night Light | — | ❌ | ❌ | — |
| Open Trash; Empty Trash (with a warning setting) | — | ✅ | ✅ | Open Trash / Open Recycle Bin. Empty Trash left out on purpose (ROADMAP 5.20) |
| Eject all disks; toggle hidden files | — | ✅ | 🟡 | Win: hidden files only; Eject is Mac-only (PARITY) |
| Hide all apps except frontmost; unhide all | — | ✅ | ✅ | Win: minimize and restore, as Windows has no hidden state |
| Quit all apps / all except frontmost (warning, exclusions) | — | ✅ | ✅ | `quitExcludedApps` |
| Dismiss notifications | — | ❌ | ❌ | — |
| Toggle Bluetooth / airplane mode | — | ❌ | 🟡 | Win 2026-10-11: Bluetooth and Wi-Fi through `Windows.Devices.Radios`; no airplane mode API. |
| Toggle Do Not Disturb | (SCOPE §11 "next") | ⛔ | ❌ | Mac: no public API to toggle Focus (ROADMAP 5.20). Win: not done |
| Caffeinate, display resolution, uninstall | (Raycast: extensions) | ✅ | ✅ | Goes beyond Raycast core (ROADMAP 2.19, 2.20) |

## 26. Script Commands

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Raycast `@raycast.*` header format | — | ✅ | ✅ | `ScriptCommands.swift`, `ScriptCommands.cs` |
| Modes: silent, compact, fullOutput | — | ✅ | ✅ | — |
| Inline mode with refreshTime | — | ✅ | ✅ | — |
| Up to 3 arguments | — | ✅ | ✅ | `argument1…3` |
| Argument types: text, password, dropdown (with data) | — | 🟡 | ✅ | Mac: only `placeholder` and `optional` are read. Win: text, password (masked), dropdown, `percentEncoded` |
| `packageName`, `icon` (emoji) | — | ✅ | ✅ | — |
| Icon as an image file or URL; `iconDark` | — | ❌ | ✅ | Win: an image file next to the script; no URL or `iconDark`. Win 2026-10-11: https icons in a bounded cache, `iconDark` preferred (`ScriptIcons.cs`). |
| `currentDirectoryPath` | — | ❌ | ✅ | Mac: always the script's folder |
| `needsConfirmation` | — | ❌ | ✅ | — |
| `description`, `author`, `authorURL` | — | ❌ | ✅ | Win 2026-10-11: all three (Ctrl+K opens the author's page). |
| Hotkeys and aliases | — | ✅ | ✅ | — |
| Scripts as fallback commands | — | ❌ | ✅ | The fallbacks take files, AI, web and quicklinks only. Win 2026-10-11: `script:<path>` in the fallback list. |
| Create Script Command from a template | — | 🟡 | ✅ | `hello.sh` / `hello.ps1` on first run; no "create" command. Win 2026-10-11: Create Script Command (`ScriptTemplate.cs`). |
| Multiple script folders | — | ✅ | ✅ | `scriptsDirectories` |
| Metadata changes picked up without a restart | — | ✅ | ✅ | Live reload: Mac FSEvents (`ScriptWatcher` in `ScriptCommands.swift`), Win `ScriptWatcher.cs` |
| Error output on failure | — | ✅ | ✅ | A HUD with the last line |

## 27. Themes

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Theme Studio, Switch Theme, separate light and dark themes, share by URL | — | ❌ | 🟡 | SCOPE §11: "themes ❌ Low"; not a won't-do. Win 2026-10-26: light, dark or follow Windows, and an accent (Windows' or one of eight); no theme editor or sharing. |

## 28. Auto Quit

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Enable or disable per app from ⌘K | — | ✅ | ✅ | `AutoQuit.swift`; Win `AppControl.cs` (keyed by exe path) |
| Default duration plus per-app override | 1 to 15 minutes | 🟡 | ✅ | Per-app only (Mac 5 min to 4 h; Win 30 min from Ctrl+K); no global default. Win 2026-10-11: a default for new rules (`windowsAutoQuitDefaultMinutes`). |
| Pauses while audio or video is recording or media is playing | — | ❌ | ✅ | Win 2026-10-11: not while the app plays sound or any app uses the microphone (`AppControl.AutoQuit.cs`). |
| Never quits Finder, itself, or background-only apps | — | 🟡 | ✅ | Apps are added by hand; no exclusion list. Win 2026-10-11: Explorer, the shell and BetterPalette can't be added. |

## 29. Windows-only pages: Run, Games

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Open Run / execute a Run command from root | `.exe`, `.cpl`, `.msc`, `%VAR%`, `shell:` URIs | ⛔ | ✅ | Win: a Run row in root search and Files, and the Run mode (`run`, `>`; `RunTargets.cs`, `PaletteWindow.Run.cs`) |
| Custom Run Commands with an alias and shell | — | ⛔ | ✅ | Win: `windowsRunCommands`, with a shell, an alias and a hotkey |
| Run as administrator; history shared with Win+R | — | ⛔ | ✅ | Win: Ctrl+Shift+↵ (UAC); Win+R's RunMRU is read, never written, beside BetterPalette's own history |
| Game launcher (Steam, Epic…) | — | ⛔ | ✅ | Low value at work. Win 2026-10-11: Steam and Epic libraries in root search (`Games.cs`). |
| Game Mode pauses hotkeys | — | 🟡 | 🟡 | `inhibitApps` pauses hotkeys for chosen apps, a similar mechanism |

## 30. AI: Quick AI

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| ⇥ from root sends the query to AI | — | ✅ | ✅ | ROADMAP 1.4 |
| As a fallback command | — | ✅ | ✅ | "Ask AI 'q'" row |
| Paste or copy the answer; configurable primary action | — | 🟡 | 🟡 | ⌘↵ / Ctrl+↵ copy, ⇧↵ / Shift+↵ paste; not configurable |
| Code blocks with a copy button and line wrap | — | ✅ | ✅ | Numbered fenced blocks with Copy Code Block (⌘⇧C / Ctrl+Shift+C; `PaletteAI.swift`, `PaletteWindow.Chats.cs`) |
| Regenerate (⌘R), regenerate with another model (⇧⌘R) | — | 🟡 | ✅ | ⌘R / Ctrl+R; another model only by ⌘M / Ctrl+M first. Win 2026-10-11: Ctrl+Shift+R, Regenerate with Model… (`PaletteWindow.Chats.cs`). |
| New chat ⌘N; previous or next chats ⌘[ / ⌘] | — | 🟡 | ✅ | ⌘N / Ctrl+N and the AI Chats list (⌘H / Ctrl+H; Win also the chat window's sidebar); no ⌘[ / ⌘] stepping. Win 2026-10-11: Ctrl+[ / Ctrl+] in the palette's chat and the chat window. |
| Dictation in the composer | — | ⛔ | ⛔ | ROADMAP "Not wanted: dictation" |
| Add context with @: window, selection, area, screen | — | 🟡 | 🟡 | Separate "Ask AI About Screen Area / Front Window / Screen" commands; no @ menu. Win adds the window's text and the browser tab as chips (§33) |
| Change model mid-conversation; Auto model mode | — | 🟡 | 🟡 | ⌘M / Ctrl+M per chat (`AI+Models.swift`, `AI.Models.cs`); no Auto |
| Reasoning effort selection | — | ❌ | ✅ | Win: per chat, sent where the model takes it (`AI.Tuning.cs`) |
| Move to AI Chat (⌘J) | — | ❌ | ✅ | Win: Ctrl+J, mid-answer too (`ChatWindow.cs`) |
| Clarifying multiple-choice questions | — | ❌ | ❌ | — |

## 31. AI: AI Chat

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| A separate chat window that stays open | — | ❌ | ✅ | Mac: AI lives in the palette. Win: the AI Chat window with a sidebar (`ChatWindow.cs`) |
| Persistent chat history, sidebar, search | — | ✅ | ✅ | `ChatStore.swift`, `ChatStore.cs` (the same files); the AI Chats list with search (Mac with a preview; Win also the chat window's sidebar) |
| Edit a previous message and re-run | — | ❌ | ✅ | Win: Ctrl+E, or Edit or Branch a Question… (`PaletteWindow.ChatDepth.cs`) |
| Steer or queue follow-ups | — | ❌ | ❌ | — |
| Find in chat (⌘F) | — | ❌ | ✅ | Win: Ctrl+F |
| Creativity and temperature; web-search toggle | — | ❌ | 🟡 | Win: creativity per chat (`AI.Tuning.cs`); no web-search toggle |
| Default model per feature; sort and group models | — | 🟡 | 🟡 | A model per agent and AI command (`model@Name`); Win also a default per feature (`windowsAiFeatureModels`). Neither sorts or groups models |
| Attachments: files, clipboard, browser tab, calendar | — | 🟡 | ✅ | Mac: screen images only. Win: files, clipboard items, the window's text and the browser tab (`AiContext.cs`); calendar ⛔ |
| Tool use: web search, image generation, terminal | — | 🟡 | 🟡 | MCP tools and skills (Win also `@clipboard`, `@files`); no web search, image generation or terminal |
| Pin, archive, rename, branch, copy, delete (Recently Deleted) | — | 🟡 | ✅ | Mac: pin, rename, delete (to the Trash). Win: also archive, branch, duplicate and Recently Deleted (30 days) |
| Always on top; background notifications; prevent sleep | — | ❌ | 🟡 | Win: Always on Top (`windowsAiChatAlwaysOnTop`); no notifications or sleep prevention |
| Long-context summarization | — | ❌ | ❌ | — |
| Markdown rendering of answers | — | 🟡 | ✅ | Bold, inline code and numbered code blocks; no headings or lists. Win's extension Detail renderer could be reused. Win 2026-10-11: headings, bullets and rules too; tables and links stay as written. |

## 32. AI: Dictation

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Dictation with cleanup, styles, vocabulary, history, stats | — | ⛔ | ⛔ | ROADMAP "Not wanted: dictation" (a separate tool covers it) |

## 33. AI: Screen Awareness

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Send the focused window, screen area or whole screen to AI | — | ✅ | ✅ | ROADMAP 2.13; Win `ScreenCapture.cs` |
| Send Selected Text to AI | — | 🟡 | 🟡 | AI commands on the selection; no plain "ask about the selection" command |
| Accessibility text of the window, browser tab URL and content, Finder selection | Captured alongside the screenshot | ❌ | ✅ | Mac: image only (the readers exist: `Selection.swift`, `ExtensionBrowser.swift`). Win: the window's text and the browser tab's address and page as chips (`AiContext.cs`); not the Explorer selection. Win 2026-10-11: the Explorer selection is a chip too. |
| Primary action: AI Chat or Quick AI; custom instructions | — | ❌ | ❌ | — |
| Default double-tap Right ⌘ | — | ✅ | ✅ | Any command takes a double-tap: Mac `RightCmd RightCmd` (`ModifierHotkeys.swift`), Win `RightCtrl RightCtrl` (`Native/KeyHook.cs`) |
| On-demand only, nothing stored | — | ✅ | ✅ | — |

## 34. AI: AI Commands

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Prompt-based commands on the selection | — | ✅ | ✅ | `aiCommands`, editable in Settings |
| Built-ins: improve writing, fix spelling, explain, tone | — | ✅ | ✅ | 8 defaults |
| Built-ins: Find Bugs in Code, Summarize or Ask About Webpage | — | 🟡 | 🟡 | Add them yourself; no webpage commands |
| Per-command model, creativity, reasoning | — | 🟡 | ✅ | `aiCommands[].model`; no creativity or reasoning. Win 2026-10-11: creativity and reasoning per command (`windowsAiCommandOptions`). |
| Output: open in the launcher or replace the selection | — | ✅ | ✅ | ⇧↵ / Shift+↵ replaces the selection |
| Highlight what changed | — | ❌ | ✅ | Win 2026-10-11: a word diff against the selection, Ctrl+Shift+H (`AiCommandExtras.cs`). |
| Placeholders in prompts | `{selection}`, `{argument}`, `{clipboard}`, date… | ✅ | ✅ | `{argument}`s asked before the selection is read |
| @-mention AI extensions in prompts | — | ❌ | ❌ | — |
| Quick Fix in place with a hotkey (double Right ⇧) | — | 🟡 | ✅ | A hotkey on "Fix Spelling" opens the palette instead of fixing in place (ROADMAP 5.12: done on neither). Win 2026-10-11: Quick Fix in place per command: the selection replaced without the palette. |
| Tags, share, import AI commands | — | 🟡 | 🟡 | In a full settings export and import; no tags |
| Create AI Command from root | — | ✅ | ✅ | "Create AI Command", "Save Question as AI Command…" |

## 35. AI: AI Extensions (built-in tools)

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| `@`-mention tools in chat | — | ❌ | ✅ | Mac: tools are always offered when MCP is on. Win: `@clipboard` and `@files` when mentioned; MCP tools always. Win 2026-10-15: built-in and extension tools by @-mention. |
| Built-in tools: calendar, clipboard, file search, Finder, snippets, quicklinks, reminders, weather, location, selected text, browser, terminal, manual | ~20 tools | 🟡 | 🟡 | `load_skill` and `remember` (`Skills.*`, `Memory+AI.swift`); Win also `@clipboard` and `@files` (`AiLocalTools.cs`). Win 2026-10-15: `@snippets` and `@quicklinks` too. |
| Approval: Ask, Auto, Always Allow; per-chat override; auto-review rules | — | 🟡 | 🟡 | Ask with Always Allow per tool, plus `mcpConfirm`; no "Auto" read-only class |
| Allow, Always Allow, Deny, Allow All, Show Command | — | 🟡 | 🟡 | ↵ / ⌘↵ / Esc; no Allow All |

## 36. AI: Automations

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Scheduled AI prompts (once, hourly, daily, cron) into a chat | — | ❌ | 🟡 | Both have saved chats to post into. Win 2026-10-15: once, hourly or daily into the prompt's chat (`ScheduledPrompts.cs`); no cron. |

## 37. AI: Agents

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Name, icon, model, instructions | — | ✅ | ✅ | `agents` |
| Tool scope (extensions and MCP) | Pick specific tools | 🟡 | ✅ | On/off switches for skills and MCP only. Win 2026-10-11: per-tool MCP scope per agent (`windowsAgentOptions`); extensions aren't tools. |
| Reasoning effort | — | ❌ | ✅ | Win 2026-10-11: per agent, used when the chat has none. |
| Switch agent mid-chat (⌘K or /) | — | ❌ | ✅ | Win 2026-10-11: Ctrl+G, or the chat window's agent box. |
| In root search with an alias or hotkey | — | ✅ | ✅ | — |
| Enable or disable; built-in agents (Deep Research) | — | 🟡 | ✅ | No built-in agents. Win 2026-10-15: Writer, Coder and Researcher built in, Edit a Copy (`BuiltInAgents.cs`). |
| Shared org agents | — | ⛔ | ⛔ | Teams cloud (SCOPE §5) |

## 38. AI: MCP

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Stdio servers: command, arguments, environment | — | ✅ | ✅ | `MCP.swift`, `Mcp.cs`; env values in the secret store |
| HTTP servers with headers and OAuth (PKCE or static) | — | ✅ | ✅ | `MCPHTTP.swift`, `MCPOAuth.swift`; `McpHttp.cs`, `McpOAuth.cs` (ROADMAP 5.7; tried against mocks only) |
| Import from Claude Desktop | — | ✅ | ✅ | — |
| Popular-servers catalog with pre-filled forms | — | ❌ | ✅ | Win: 16 servers from `windows/data/mcp-catalog.json`, added switched off (`McpExtras.cs`) |
| Status (running, stopped, error), tool list, start/stop/restart, logout | — | 🟡 | ✅ | Status, tools, Connect and Sign out on both; no Stop or Restart. Win 2026-10-11: Stop and Restart on the card, stdio and remote (`McpHub.StopByHand`). |
| Per-server custom instructions | — | ❌ | ✅ | Win: `windowsMcpInstructions` |
| Per-server Ask commands in root search | — | ❌ | ✅ | Win: "Ask <server>" (`PaletteWindow.McpAsk.cs`) |
| Extensions bundling MCP servers | — | ❌ | ❌ | — |
| Sampling and other client features | — | ❌ | ❌ | `docs/manual/ai/ai.md` |

## 39. AI: Skills

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| SKILL.md discovery in default folders | `~/.claude/skills`, `~/.config/agents/skills`, `~/.config/raycast/skills`, `~/.agents/skills` | ✅ | ✅ | Mac: all but the Raycast folder. Win: all four under `%USERPROFILE%` |
| Custom folders; per-skill off switch | — | ✅ | ✅ | Settings → AI → Skills |
| Loaded on demand | — | ✅ | ✅ | `load_skill` |
| Manual `@skill` mention; per-chat auto-discovery toggle | — | ❌ | ❌ | — |
| Frontmatter validation (name rules) | — | 🟡 | 🟡 | Lenient: falls back to the folder name |

## 40. AI: Projects

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Projects grouping chats with instructions, memory, working directory (reads AGENTS.md) | — | ❌ | ✅ | Saved chats on both are the base. Win 2026-10-11: projects with instructions, memory and a working directory's AGENTS.md / CLAUDE.md (`AiProjects.cs`). |

## 41. AI: Personalization

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Profile text | — | ✅ | ✅ | `aiProfile` |
| Memory you ask for ("remember this") | — | ✅ | ✅ | `remember` tool, `ai-memory.json` |
| Automatic memory distilled from chats | — | ❌ | ❌ | Opt-in, explicit facts only (a privacy choice) |
| View, edit, delete, reset memory | — | 🟡 | 🟡 | List and delete in Settings; no edit |
| Add to Memory ⇧⌘L | — | ❌ | ❌ | — |

## 42. AI: models and providers

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Raycast-hosted models and AI credits | — | ⛔ | ⛔ | SCOPE §5 |
| Local models (Ollama), remote Ollama host | — | ✅ | ✅ | Base URL is settable |
| Ollama model library, install, sync, delete from the app | — | ❌ | ✅ | `ollama pull` in a terminal. Win 2026-10-11: Settings → AI → Ollama models: list, pull, delete (`OllamaLibrary.cs`). |
| Apple on-device model | (Not in Raycast) | ✅ | ⛔ | Mac goes beyond Raycast. Win: Mac-only (PARITY) |
| Custom providers (`providers.yaml`: several providers and models, abilities, extra parameters) | — | 🟡 | 🟡 | `aiProviders` (endpoints, models, keys) on both; no abilities or extra parameters |
| Bring your own key: Anthropic, OpenAI, Google, OpenRouter | — | ✅ | ✅ | A key per provider (`ai-api-key-<ID>`) |
| Several keys or providers enabled at once; model picker | — | ✅ | ✅ | ⌘M / Ctrl+M (`AI+Models.swift`, `AI.Models.cs`, ROADMAP 5.6) |
| Bring your own subscription (Claude Code / Codex CLI) | Use a Claude or ChatGPT plan through the local CLI | ❌ | ✅ | Win: Claude Code and the Codex CLI with tools off (`AI.Cli.cs`). Mac: its `AIProvider` enum needs the two cases first |
| Key verification on save | — | ✅ | ✅ | Settings → AI → Check |

## 43. AI: Privacy & Security

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| AI only runs when you trigger it | — | ✅ | ✅ | Plus emoji AI only on request |
| AI fully switchable off | — | ✅ | ✅ | Provider "None" (the default) |
| Local-only option | — | ✅ | ✅ | Mac: Apple Intelligence, Ollama. Win: Ollama |
| Prompts not logged | — | ✅ | ✅ | No telemetry (SCOPE TL;DR 5) |
| Encrypted local memory | — | 🟡 | 🟡 | `ai-memory.json` is owner-only but not encrypted |

## 44. iOS (Keyboard, Widgets & Controls, Apple Shortcuts, Share Extension)

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| iOS keyboard, widgets, controls, Share sheet | — | ⛔ | ⛔ | No iOS app (SCOPE §5) |
| Apple Shortcuts actions | iOS (the page says not macOS) | 🟡 | ⛔ | Mac: `betterpalette://` deep links can be called from Shortcuts; no App Intents. Win: not applicable |

## 45. Account, Billing, Teams & Enterprise

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Accounts, profiles, auth providers, billing and plans | — | ⛔ | ⛔ | No accounts or backend (SCOPE §5) |
| Teams: shared snippets, quicklinks, AI commands, agents, private extensions | — | ⛔ | ⛔ | Cloud (SCOPE §5). A local stand-in is read-only "team packs" |
| Roles and permissions | — | ⛔ | ⛔ | Same |
| SAML SSO, SCIM, domain capture, 2FA enforcement, invitations, IP allow-list | — | ⛔ | ⛔ | No backend |
| MDM sign-in enforcement | A config profile requires a work-domain sign-in | ⛔ | ⛔ | No sign-in |
| Org-wide AI on/off | — | ✅ | ✅ | Managed `AIEnabled` (`Managed.swift`, `Managed.cs`; ROADMAP 5.4, PARITY 25) |
| AI provider allow-list; org BYOK; org `providers.yaml` | — | 🟡 | ✅ | `AIAllowedProviders` (Win also `claude-code`, `codex`), forced `AIProvider`, `AIBaseURL`, `AIModel`; no managed key or provider list. Win 2026-10-11: `AIProviders` and `AIAPIKey` policies (`Managed.cs`). |
| AI memory and feedback controls | — | ❌ | 🟡 | No managed key for `aiMemory`; no feedback feature. Win 2026-10-11: the `AIMemory` policy; there's no feedback feature. |
| Clipboard history retention and ignored apps (org) | — | ✅ | ✅ | `ClipboardMaxDays`, `ClipboardIgnoredApps` |
| Dictation and cloud sync controls | — | ⛔ | ⛔ | The features don't exist |
| Extensions allow-list | — | ✅ | ✅ | `ExtensionsEnabled`, `ExtensionAllowList`, `ExtensionSandboxRequired`, checked by the installer and loader |
| SOC 2, pentest reports | — | ⛔ | ⛔ | Not applicable to a private tool |

## 46. Support & Guidelines

| Feature | Raycast behaviour | Mac | Windows | Notes |
|---|---|---|---|---|
| Send Feedback command (with version and logs) | — | ❌ | 🟡 | Logs are in `~/Library/Logs/BetterPalette/` and `%LOCALAPPDATA%\BetterPalette\Logs\`. Win 2026-10-11: the Diagnostics command saves a local zip. |
| Troubleshooting guide | — | ✅ | 🟡 | Mac: `docs/manual/reference/troubleshooting.md`, `--selftest`. Win: `--selftest`, `--verify-live` and the README checklist; the manual's Troubleshooting page has no Windows notes |
| Diagnostics (Secure Input warning, keyboard diagnostic) | — | ❌ | ✅ | Win 2026-10-11: the diagnostics zip has the keyboard hook's state and refused hotkeys; Secure Input doesn't exist on Windows. |
| Extension review guidelines and community | — | ⛔ | ⛔ | No store of our own |

---

## Counts

Counted from the Mac and Windows columns above, 473 rows each (three added on 2026-10-15: the mouse and the Settings window). Rows marked "goes beyond Raycast" count as ✅.

| | ✅ | 🟡 | ❌ | ⛔ |
|---|---|---|---|---|
| **Mac** | 229 | 104 | 99 | 41 |
| **Windows** | 303 | 87 | 27 | 56 |
| 2026-10-11 evening Windows | 291 | 87 | 36 | 56 |
| 2026-10-11 morning Windows | 249 | 102 | 63 | 56 |
| 2026-10-07 Mac | 176 | 107 | 147 | 40 |
| 2026-10-07 Windows | 219 | 99 | 96 | 56 |
| 2026-10-02 (one column, mostly the Mac) | 137 | 106 | 192 | 35 |

Since 2026-10-07, 73 Mac cells changed, 53 of them to ✅, with the Phase 5 port. Two went down: "Prefer pasting as plain text" was ✅ only because the Mac kept no formatting, and "Other placeholders in links" is 🟡 because the Mac still lacks `{calculator}` and `{browser-tab}`, which Windows has now. Windows' Phase 6 tracks changed 37 Windows cells, 30 of them to ✅. Later on 2026-10-11 the second round of Windows tracks (AI, productivity, operations) changed 48 more Windows cells, 42 of them to ✅. Windows is still ahead, because what it added in Phase 6 isn't on the Mac yet. Its extra ⛔ are mostly Calendar and Contacts (package identity); the Mac's new ⛔ is accepting or declining invitations (ROADMAP 5.11).

---

## Top missing features (ranked)

Ranked for daily use and for a rollout to about 4,000 people. Won't-dos are excluded. Effort: S is 2 days or less, M about a week, L more than a week. "Both" means neither shell has it. ROADMAP Phase 6 groups these.

**The Mac's first gap is still the Windows-first work.** The Phase 5 port landed on 2026-10-07, all but script commands' password and dropdown arguments, `needsConfirmation`, `currentDirectoryPath` and image icons (ROADMAP 5.21). What Windows added since in Phase 6 (`windows/PARITY.md` "Windows first", from "Root search options" on) is ✅ or 🟡 on Windows and ❌ on the Mac. It's in rows 1–9 below, as "Mac".

| # | Feature | Missing on | Why | Effort |
|---|---|---|---|---|
| 1 | **AI chat depth**: edit a message and re-run, find in chat, branch, archive and Recently Deleted, creativity and reasoning effort, a default model per feature, a separate chat window that stays open, regenerate with another model, previous and next chat, headings and lists in answers (Mac); a web-search toggle, long-context summarization (both) | Mac; Both | Daily AI use; Windows has most of it since 2026-10-07 and 2026-10-11 (§30, §31) | L |
| 2 | **AI context**: send a clipboard item or a file to a chat, the window's text and the browser tab with screen awareness, `@clipboard` and `@files`, the Finder selection (Mac); `@snippets`, `@quicklinks` (both); `@calendar` (Mac) | Mac; Both | The readers exist on the Mac (`Selection.swift`, `ExtensionBrowser.swift`); answers are only as good as the context (§10, §13, §33, §35) | L |
| 3 | **Bring your own subscription**: Claude Code and Codex CLI as providers | Mac | A company already paying for Claude or ChatGPT seats needs no API keys. The Mac's `AIProvider` enum needs the two cases (§42) | M |
| 4 | **MCP extras**: a catalog of popular servers, per-server instructions, "Ask <server>" root commands, Stop and Restart (Mac) | Mac | Makes MCP usable without editing JSON (§38) | M |
| 5 | **Placeholders and snippets**: `{calculator}`, `{browser-tab}`, rich-text snippets, a primary action for Search Snippets, a sound after expanding (Mac); `{browser-tab selector=}` (Windows) | Mac; Windows | Closes Raycast's placeholder list; rich text matters for email signatures (§8, §24) | M |
| 6 | **Root-search ergonomics**: a sensitivity setting, compact window mode, destructive actions in red, more app folders, an app's hotkey hiding the app when it's in front | Mac | Small things a Raycast convert notices at once (§1, §2, §6) | M |
| 7 | **Script commands**: password and dropdown arguments, `needsConfirmation`, `currentDirectoryPath`, image icons (the rest of 5.21), and Windows' 2026-10-11 extras: `description`, `author`, URL and dark icons, scripts as fallbacks, a "Create Script Command" template | Mac | (§26) | S |
| 8 | **Calculator locale decimals and thousands, copy unformatted** | Mac | Wrong answers for anyone typing `3,5` in a comma-decimal locale. Windows has it as a core opt-in the Mac can call (§18) | S |
| 9 | **Translator extras**: word and character counts, swap, a source picker, continue in AI Chat | Mac | (§15) | S |
| 10 | **Calendar extras** (after 5.11): attendees, location and reminders in Create Event, block time, email attendees, the Meet browser, auto-join with a confirmation, a menu-bar countdown | Mac (⛔ on Windows) | Core workday flow (§17) | M |
| 11 | **Quick Fix in place** and AI command extras: replace the selection without opening the palette, creativity and reasoning per command, highlight changes | Mac | Windows since 2026-10-11 (§34) | S |
| 12 | **Projects**: chats grouped with instructions, memory and a working directory that reads `AGENTS.md` | Mac | Windows since 2026-10-11 (§40) | M |
| 13 | **Scheduled AI prompts** into a chat (once, hourly, daily), run locally while the app runs | Mac | Windows since 2026-10-15 (§36) | M |
| 14 | **Extensions as AI tools** (Raycast's AI Extensions) | Mac | Many extensions ship `tools`; they'd reach the AI without MCP. Windows since 2026-10-15 (§14, §35) | L |
| 15 | **Clipboard extras**: group simultaneous copies, Paste as PNG, delete by time window, Share (Mac); a setting to paste plain by default (both) | Mac; Both | Windows has the rest since 2026-10-11 (§10) | S |
| 16 | **File search extras**: sort a folder per folder, exclude from index, Open in Terminal, Save as Quicklink on files | Mac | Windows since 2026-10-11 (§13) | S |
| 17 | **Emoji `:` autocomplete** in any text field, through the snippet keyboard hook | Both | (§16) | M |
| 18 | **Auto Quit extras**: a default duration, pause while media plays or a call records, never quit Finder, Explorer or itself | Mac | Windows since 2026-10-11 (§28) | S |
| 19 | **Diagnostics and a local Send Feedback bundle**: version, settings without secrets, recent logs and self-test results in a file you choose; nothing sent | Mac | Support for a rollout without telemetry; Windows since 2026-10-11 (§46) | S |
| 20 | **Scheduled exports** with auto-delete | Mac | Windows since 2026-10-11 (§5) | S |
| 21 | **Managed settings extras**: an AI memory key, an org-supplied provider list and key | Mac | Admins asked for by Raycast Enterprise's page; Windows since 2026-10-11 (§45) | S |
| 22 | **Agents extras**: a per-tool MCP scope, switch agent mid-chat, reasoning effort, built-in agents | Mac | ROADMAP 2.12 promised per-tool scope (§37) | M |
| 23 | **Window-management extras**: fourths, sixths, maximize height or width, move keeping size, multi-app layouts (Mac; Windows since 2026-10-15 and 2026-10-26) | Mac | Only for colleagues without BetterModifiers (§20) | M |
| 24 | **Airplane mode, Night Light (both); themes, crypto rates, Bluetooth and Wi-Fi toggles (Mac)**; Windows has themes, crypto rates, a game launcher, Hibernate and a volume mixer since 2026-10-11 to 2026-10-26 | Both / Mac | Low value at work, or a new network source (§18, §25, §27, §29) | M |

Gone from the 2026-10-07 list: the Run command (✅ on Windows, ⛔ on the Mac).

**Just outside the list:**
- Read-only "team packs": a shared snippets and quicklinks file distributed by MDM or git, as a local stand-in for Raycast Teams' shared items. Teams itself is ⛔.
- Ollama's model library in the app (Windows since 2026-10-11; the Mac).
- Extension developer tools (`npm run dev` hot reload) and the FileSearch API.

**Rollout caveat (a won't-do, so not ranked):** SCOPE TL;DR 5 rules out an updater and keeps every build from source. Deploying to about 4,000 people would need a signed build pushed by MDM or Intune, which would mean revisiting that decision.
