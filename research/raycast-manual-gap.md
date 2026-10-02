# Raycast manual vs BetterPalette: feature gap list

_2026-10-02. Source: every page in the sidebar of https://manual.raycast.com/ (index, Basics, Core Features, Power Features, AI, iOS, Account / Teams / Enterprise, Support), fetched the same day. BetterPalette was checked against `macos/Sources`, `ROADMAP.md`, `SCOPE.md` and `docs/manual/*.md`. Raycast's wording is paraphrased throughout._

**Legend:** ✅ have it · 🟡 partial (what's missing is in Notes) · ❌ missing · ⛔ decided won't-do or not applicable (the decision is cited)

**Won't-do sources:**
- ROADMAP "Not wanted": features that replace other apps (dictation, typing practice, focus sessions, screen recording, screenshot annotation, the camera, notes).
- SCOPE §5 "Out of scope": cloud sync, a store UI beyond a local list, Raycast AI and cloud APIs.
- SCOPE TL;DR 5: no telemetry and no updater.
- ROADMAP 2.17: the hyper key stays in BetterModifiers.
- ROADMAP 2.18: no single-key hotkeys.
- SCOPE §8 #4: window tiling is BetterModifiers' job; BetterPalette's window commands are optional. Missing window features are therefore marked ❌ and given a low priority, not ⛔.

**Docs drift noticed:** `docs/manual/extensions.md` ("Not supported yet") still lists BrowserExtension, `runInTerminal` and window management, but ROADMAP and SCOPE "M3b, round 2" say all three shipped on 2026-10-01. `docs/manual/script-commands.md` says `inline` is treated as `compact`, but `ScriptCommands.swift` supports `refreshTime` and inline subtitles.

---

## 1. Basics: Quickstart, Search Bar and Root Search

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Global launcher hotkey | Open or close the launcher from anywhere; customizable | ✅ | ⌃⌥Space by default; Settings → General → Hotkeys |
| Root search across apps, commands, settings | One list covering apps, commands, quicklinks, snippets, scripts, AI commands and System Settings panes | ✅ | `Providers.swift` |
| Apps by alternate names and Spotlight keywords | Also finds symlinked apps and localized names | 🟡 | The file name is indexed as a keyword; there are no Spotlight `kMDItemKeywords` or localized alternate names |
| Files inline in root search | File matches appear as a "Files" section in root results | 🟡 | Only a "Search Files for …" fallback row; the results themselves are in the `f` mode (`FileSearch.swift`) |
| Recently used files on the empty search | Shown when nothing is typed | ❌ | The empty search shows Recent items you opened in the palette, not system-wide recent files |
| Calendar events in root search | Today's upcoming events show in root | ✅ | "Up Next" on the empty search (`CalendarAgenda.swift`) |
| Contacts in root search | Optional root-search source | 🟡 | Only the "Search Contacts" command (`ContactsSearch.swift`); contacts aren't mixed into root results |
| Raycast and extension settings searchable from root | Settings entries appear as results | 🟡 | Settings has its own search field, and `betterpalette://settings/<page>` exists, but individual pages aren't root results |
| URL detection | A typed domain opens with https:// added | ✅ | Ranked first (SCOPE §5) |
| Calculator inline | Maths answers as you type | ✅ | Answer cards (`core/src/calc.rs`) |
| Colour conversion inline | Pasting hex, rgb, hsl, oklch… shows a preview and copy options | 🟡 | hex, rgb, hsl (`ColorFormats.swift`); no oklch, lab or named CSS colours |
| Command arguments in the search bar | Up to 3 typed or dropdown fields beside the query; ←/→ move between them | 🟡 | Quicklinks take one `{argument}`; scripts ask in sequence through a prompt mode (`Mode.scriptArgument`); no inline multi-field bar and no dropdown or password arguments |
| Alias then space focuses the first argument | Typing an alias and a space jumps to the argument | 🟡 | Quicklink keywords work this way; a command alias doesn't open an argument field |
| Ranking: exact alias, alias prefix, fuzzy, then frecency | A fixed priority order | ✅ | Alias ranked first, then `core/src/matcher.rs` plus pick-learning |
| Root search sensitivity (Low/Medium/High) | A setting for how strict fuzzy matching is | ❌ | The matcher has one fixed strictness (ROADMAP 2b.11) |
| Compact window mode | The window shrinks to the search bar until you type | ❌ | The window is always full size (ROADMAP 1.1) |
| Pop to root after inactivity | Reset after a set number of seconds | ✅ | "Start fresh after" 1, 5 or 15 min, or never (ROADMAP 2b.3) |
| Favorites section on the empty search | Pinned items above everything else | ✅ | ⌘⇧F (`favorites` setting) |
| Reorder favorites | Move a favorite up or down from the Action Panel | ❌ | No move action |
| Parent directory with ⇧Tab | Goes up a folder while browsing a path | 🟡 | Path browsing works (`~/x/`), but ⇧⇥ puts the selected title in the search instead of going up |
| Search history ↑/↓ | Cycles past queries at the list's ends | ✅ | ↑ on an empty search, last 50 (`query-history.json`) |
| Reset search history | A settings button | ❌ | Only one entry at a time, through Remove from Recents |
| Fuzzy matching | Matches without an exact string | ✅ | First letter must start a word (`matcher.rs`) |
| Bangs and web fallback | (Raycast: a web search fallback) | ✅ | 13k offline bangs, plus a DuckDuckGo, Google or ReBang fallback; goes beyond Raycast |
| "@manual" help through AI | Ask the AI about the manual | ❌ | The manual is a static site (`scripts/build-docs.sh`); no AI tool for it |

## 2. Action Panel

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| ⌘K Action Panel | All actions for the selected item, with fuzzy filtering | ✅ | ROADMAP 1.8; title, keycaps, a search line at the bottom |
| Primary, secondary and tertiary actions | ↵, ⌘↵ and ⌥↵ (Raycast) | ✅ | ↵, ⌘↵ and ⇧↵ (the third key differs) |
| Sections in the panel | Favorites, Configure, Deeplink, Manage | 🟡 | A flat list, no section headers |
| Submenus | Nested action lists; Esc goes back | ✅ | Extension submenus (›) (`docs/manual/extensions.md`) |
| Inline Set Hotkey recorder | Record a hotkey right inside the panel | 🟡 | "Set Hotkey…" exists (`Palette.swift`); it opens a recorder rather than drawing it inline |
| Set Alias from the panel | Text field inline | ✅ | ⌘K → Set Alias… |
| Delete Hotkey or Alias from the panel | Shown when one is set | 🟡 | Clearing is done in Settings → Commands & Hotkeys |
| Configure Command / Extension (⇧⌘,) | Opens settings for the command or extension | ✅ | ⌘⇧, Configure Extension (extensions only) |
| Disable Command (⇧⌘D) | Hide a command from the panel | 🟡 | Hide from Search for apps; extension commands only from Settings (`disabledCommands`); not available for built-ins |
| Copy Deeplink | Copy a link that runs the command | ❌ | Deep links exist (`DeepLinks.swift`), but there's no copy action |
| Reset Ranking | Clears frecency for the item | ✅ | ⌘K → Reset Ranking |
| Destructive actions shown in red | Visual warning | ❌ | Not found in `Views.swift` / `Palette.swift` |
| Right-click opens the panel | — | ✅ | ROADMAP 2b.1; ⌘M opens the native menu |
| Per-type actions: apps | Open, Show in Finder, Uninstall, Hide | ✅ | Plus Quit, Force Quit, Show Package Contents, Auto Quit (ROADMAP 2b.1) |
| Per-type actions: files | Open, Open With, Show in Finder, Copy Path, Move to Trash | ✅ | Via ⌘K and the ⌘M context menu |
| Per-type actions: calendar events | Open, Join, Copy Details | ✅ | `Palette.swift` "Join Meeting", "Copy Details" |
| Action shortcuts work from the list | — | ✅ | ROADMAP 2b.9 |

## 3. Command Aliases & Hotkeys

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Aliases for any command | Shown as a badge; an exact match comes first | ✅ | `aliases` setting; Settings → Commands & Hotkeys |
| Alias prefix match boosts the command | Strict prefix, below an exact match | 🟡 | Exact alias is honoured; no evidence of prefix boosting |
| Alias character rules and lowercasing | a–z, 0–9 and spaces; ␣ shown for a space | ❌ | Free text; no normalisation found |
| Global hotkey per command | Runs from anywhere | ✅ | `commandHotkeys` (Carbon, no permission needed) |
| Hotkey recorder with keycaps and auto-save | Saves after about 1.5 s; Backspace clears | 🟡 | `ShortcutRecorder.swift` records and clears; no countdown auto-save |
| Conflict warning between commands | Red highlight naming the other command; overwrite option | ❌ | `Hotkeys.swift` only reports combinations taken by another app; duplicates inside BetterPalette aren't detected |
| Clash indicator on saved hotkeys | Red dot with a tooltip | ❌ | — |
| Modifier-only and double-tap hotkeys per command | ⌘⌘, Right ⌘, L⌘+R⌘ | 🟡 | Double-tap ⌘/⌥/⇧/⌃ opens the palette only (ROADMAP 2.18); not assignable per command; no left/right distinction |
| Single-key hotkeys (fn, F13–F18 alone) | Allowed with conditions | ⛔ | ROADMAP 2.18: single-key hotkeys won't do (F-keys with modifiers still work) |
| Physical key vs key equivalent (layouts) | Per-hotkey layout mode | ❌ | Carbon key codes, so the physical key only |
| Shortcuts settings page with filters | All commands, filtered by category or status (Hotkey Set, Alias Set, Enabled, Disabled) | 🟡 | A grouped table with "Only with alias or hotkey" (ROADMAP 1.22); no Enabled/Disabled filter for built-ins |
| Inline editing in the table | Click to edit an alias or hotkey | ✅ | "Add Alias", "Record Hotkey" |

## 4. Keyboard Shortcuts (global and list)

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Esc: back, then close | Back a view, or close at root | ✅ | Clears, goes back, closes; optional close-at-once (ROADMAP 2b.4) |
| ⌘Esc jump to root | From any depth | 🟡 | Esc and ⌫ go back step by step; no single jump key |
| ⌘W close window | — | ✅ | `Palette.swift` handleKey |
| ⌘, Settings | — | ✅ | — |
| ⇧⌘/ open the user guide | Opens the manual | ❌ | A Keyboard Shortcuts sheet exists; no manual command |
| ⌥↑/⌥↓ previous or next page | Page through a long list | 🟡 | BetterPalette uses ⌥↑/⌥↓ to jump sections; no paging |
| ⌘↑/⌘↓ jump between sections | — | 🟡 | Available as ⌥↑/⌥↓ (a different binding) |
| Emacs ⌃N/⌃P (⌃F/⌃B) | Default navigation | 🟡 | ⌃N/⌃P only |
| Vim ⌃J/⌃K/⌃H/⌃L (optional) | A settings toggle | ❌ | — |
| ⌘F add to favorites | — | 🟡 | ⌘⇧F |
| ⌘O / ⇧⌘O / ⌥⌘O open, reveal, open with | Common item keys | 🟡 | ⌘O and ⌘⇧O in clipboard; Open With through ⌘M; not uniform across types |
| ⌘Y Quick Look toggle | Full Quick Look panel | 🟡 | A Quick Look thumbnail in the preview pane; no QLPreviewPanel |
| ⌘E edit / ⌘I info / ⌘D duplicate | Common item keys | 🟡 | ⌘E edit in clipboard; ⌘I Show Info; no ⌘D duplicate in the palette |
| ⌘. pin / unpin | Common pin key | 🟡 | ⌘P in clipboard and ⌘⇧P for menu or extension pins; not ⌘. |
| ⌃X delete / ⌃⇧X delete all | — | ✅ | Clipboard (`Palette.swift` handleKey) |
| ⇧⌘C / ⇧⌘V secondary copy or paste | — | 🟡 | ⌘⇧C Copy Name or Copy Text in some modes |
| ⌘1–9 run a row | (Raycast: AI chat numbers) | ✅ | Hold ⌘ for hints (goes beyond Raycast in the list) |
| Form keys: ⌘↵ submit, Tab next field | — | ✅ | Extension forms |
| Text editing ⌘A/C/X/V/Z, ⇧⌘Z | — | ✅ | handleKey |
| ⇧⌘B report bug / ⌥⌘F request feature for an extension | Opens a report flow | ❌ | — |

## 5. Import & Export

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Export all settings and data | Encrypted `.rayconfig` covering 11 categories, with a passphrase | 🟡 | `scripts/backup-settings.sh` (git, CLI only, by design leaves out secrets and clipboard); no in-app export file |
| Export Snippets / Export Quicklinks (JSON) | Commands | ❌ | — |
| Scheduled automatic exports with auto-delete | Daily, weekly or monthly | ❌ | — |
| Import settings with a category checklist | Choose what to import | 🟡 | One card per source shows what it would bring (Settings → Import); categories can't be picked within a source |
| Import Snippets / Quicklinks (JSON) | Commands | ✅ | Raycast export JSON, CSV `name,url,keyword` ("Import a File…") |
| Import Raycast aliases and hotkeys | Part of the `.rayconfig` | ❌ | SCOPE §5 planned "quicklinks, hotkeys, snippets"; only quicklinks and snippets are imported (`ImportSources.swift`) |
| Import the Raycast v2 encrypted `.rayconfig` | — | ❌ | Reads the JSON export only |
| Import from other snippet tools | TextExpander, aText, Espanso, PhraseExpress | 🟡 | Alfred, macOS Text Replacements, Raycast; not TextExpander or Espanso |
| Duplicates skipped on import | Matching items skipped | ✅ | `ImportSources.swift` (`hasQuicklink`, matching snippet text) |
| Migrate from v1 | — | ⛔ | Not applicable |
| Import from other launchers | — | ✅ | Wox, Alfred, Maccy (goes beyond Raycast) |

## 6. Settings

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Open at login | — | ✅ | `SMAppService` (Settings → General → Startup) |
| Show in menu bar | — | ✅ | `showMenuBarIcon` |
| Replace Spotlight (⌘Space) | One-click assignment | 🟡 | ⌘Space can be picked, but you turn off Spotlight's shortcut by hand (`docs/manual/getting-started.md`) |
| Follow system appearance / light and dark themes | Toggle | 🟡 | The palette follows the system appearance (`Views.swift`); the Settings window is always dark; no override |
| Interface size | Default, Large, Larger | ✅ | Compact, Comfortable, Large (ROADMAP 2b.5) |
| Show on: mouse screen, active window or primary screen | — | 🟡 | Mouse or active window (`showOnActiveScreen`); no primary-screen option |
| Customize root search sources | Files and Contacts toggles | 🟡 | Toggles for bangs, settings panes, system and window commands, CPU pills; files and contacts aren't root sources |
| Fallback commands: add, reorder, remove | Any command can be a fallback | 🟡 | Fixed set (Search Files, Ask AI, web); only the web engine can be chosen |
| Window activation (move to the active Space or switch) | Advanced setting | ❌ | — |
| Favicon provider choice | DuckDuckGo, Google, Raycast or none | ✅ | The site's own origin only, plus a private-domain list (goes beyond Raycast on privacy) |
| Open folders in Finder tabs | Toggle | ❌ | — |
| System proxy and custom CA | Connection settings | 🟡 | Swift's URLSession follows the system proxy and keychain CAs; the Node extension runtime doesn't honour corporate proxy or TLS-inspection CAs (no setting) |
| Settings search | Search all settings | ✅ | Sidebar "Search settings…" (ROADMAP 1.20) |
| Applications: extra search scopes | Add folders to scan for apps | ❌ | Fixed roots in `Providers.swift` |
| Per-app alias, hotkey and enable | — | ✅ | Commands & Hotkeys; Hide from Search |
| Hotkey action on an app: toggle visibility | Pressing an app's hotkey hides it if it's in front | ❌ | Not found in `Hotkeys.swift` / `main.swift` |
| Extensions: enable or disable individual commands | — | ✅ | ROADMAP 2c.7 |
| Extensions: uninstall from Settings | — | ❌ | Script-based install; no uninstall button in `SettingsWindow.swift` |
| About: check for updates | — | ⛔ | SCOPE TL;DR 5: no updater, built from source |
| About: send feedback | — | ❌ | — |
| Account and organizations pages | — | ⛔ | No accounts (SCOPE §5, Raycast cloud APIs out of scope) |

## 7. New in Raycast v2 (items not covered elsewhere)

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Glass redesign and floating footer | The v2 look | ✅ | ROADMAP Phase 1 |
| Grid layouts for emoji and screenshots | — | 🟡 | The emoji grid has 8 columns (ROADMAP 2c.10); screenshots are a list, not a grid |
| Hotkeys set straight from the Action Panel | — | ✅ | ⌘K → Set Hotkey… |
| File search merged into root search | — | 🟡 | See §1 "Files inline" |
| Quick AI as the default fallback | — | ✅ | "Ask AI ⇥" hint, ⇥ sends to AI (ROADMAP 1.4) |
| Chat branching, context summarization | — | ❌ | See §20 |

## 8. Snippets

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Search Snippets (paste or copy) | List with a preview | ✅ | `sn` / `snip`; ↵ paste, ⌘↵ copy |
| Create Snippet command from the palette | A form in the launcher | ❌ | Settings → Snippets only, or ⌘S from clipboard |
| Name, keyword, tags | — | ✅ | ROADMAP 2.4 |
| Hotkey per snippet | — | ✅ | Snippets are listed in Commands & Hotkeys |
| Keyword auto-expansion everywhere | — | ✅ | Settings → Snippets → Expand keywords as I type (Input Monitoring) |
| Expansion modes | Immediately, or after a delimiter (kept or discarded) | ❌ | Immediate only |
| Expand within words | Toggle | ❌ | — |
| Override system snippets | Experimental | ❌ | — |
| Injection delay / response time | Five levels each | ❌ | — |
| Completion sound | — | ❌ | — |
| Disabled applications for expansion | List (1Password and Keychain by default) | 🟡 | The VM / remote-desktop inhibit list and password fields only; no per-app list for expansion |
| Pin snippets | — | ❌ | Favorites can hold a snippet; no pin inside the Snippets mode |
| Edit, duplicate, delete | — | 🟡 | In Settings (right-click Duplicate / Delete, ROADMAP 1.23); no in-palette edit or delete action |
| Filter by tag | — | ✅ | ⇥ tag filter, `#tag` search |
| Placeholders | See §24 | 🟡 | `{date} {time} {datetime} {clipboard} {uuid}` only (`Snippets.swift`) |
| Rich text snippets | (SCOPE parity note) | ❌ | Plain text |
| Import / export JSON | — | 🟡 | Import yes, export no (§5) |
| Shared team snippets | Organization library | ⛔ | Raycast cloud and teams are out of scope (SCOPE §5) |
| Configurable primary action for Search Snippets | Paste or copy | ❌ | Fixed: ↵ pastes |

## 9. Quicklinks

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Web, file, folder and deep-link quicklinks | — | ✅ | ROADMAP 2.3 |
| Open With app | — | ✅ | `openWith` |
| Tags and tag filter | — | ✅ | `#tag` |
| Favicon icon automatically | — | ✅ | Own origin only |
| Custom icon picker | Pick any icon | ❌ | — |
| Multiple named arguments | `{argument name="org"}` and more | ❌ | One `{argument}` (`Settings.swift` `takesArgument`) |
| Argument default and options | Default values and dropdowns | ❌ | — |
| Other placeholders in links | Date, clipboard, selection, calculator | ❌ | Only `{argument}` |
| Create Quicklink command in the launcher | Form, with ⌘↵ to save | ❌ | Settings → Quicklinks only |
| Autofill from the browser tab or clipboard | Fills the link from the front tab | ❌ | BrowserExtension Apple Events code exists (`ExtensionBrowser.swift`) and could feed this |
| Library of ready-made quicklinks | Browse and add | 🟡 | Bangs cover about 13k sites without setup (`docs/manual/quicklinks.md`) |
| Search Quicklinks command | A dedicated list | 🟡 | Quicklinks appear in root search; no dedicated mode |
| Pin / Hide in Root Search | — | 🟡 | Favorites and query pins work; no hide for a quicklink |
| Copy Name / Copy Link | — | 🟡 | ⌘↵ copies the URL; no Copy Name |
| Duplicate, Delete (with a warning) | — | 🟡 | In Settings (ROADMAP 1.23) |
| Prefer existing tabs | Switch to an open tab instead of a new one | ❌ | — |
| Pass selected text as the argument | When run by hotkey | 🟡 | Search Selection turns the selection into a query; not wired to quicklink hotkeys |
| Save as Quicklink (from file search) | Action | ❌ | — |
| Import JSON | — | ✅ | Raycast export, Wox, Alfred, CSV |
| Export JSON | — | ❌ | — |
| Shared org quicklinks | — | ⛔ | SCOPE §5 (no cloud or teams) |
| "Try it" test before saving | (BetterPalette extra) | ✅ | Settings → Quicklinks |

## 10. Clipboard History

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Text, images, files, links, colours | — | ✅ | `ClipboardHistory.swift` `Kind` |
| Emails type and filter | Emails as their own type | ❌ | Kinds: text, link, image, file, colour |
| Keeps original formats; "Paste as" rich, RTF, HTML | — | ❌ | Stores plain strings only; rich text is lost |
| Paste as plain text | — | ✅ | ⇧↵ |
| Prefer pasting as plain text (setting) | Always strip formatting | ✅ | Always the case today, because rich text isn't stored |
| Groups simultaneous copies into one entry | Multi-item copies become one entry | ❌ | — |
| Rename entries | ⌘E | ✅ | ⌘R Rename (ROADMAP 2b.10) |
| Edit before pasting | — | ✅ | ⌘E Edit… |
| Pin | ⌘. | ✅ | ⌘P |
| Delete one / delete in bulk | ⌃X; ⇧⌘X by time window | 🟡 | ⌃X / ⌘D, ⌃⇧X deletes all unpinned; no "last hour or day" choice |
| Filter by type | ⌘P menu | ✅ | Filter bar, ⇥ / ⌘T |
| OCR text extraction (searchable) | Fast or Accurate mode | 🟡 | Always on, `.accurate` (`ClipboardHistory.swift:195`); no mode or off switch |
| QR code extraction from images | — | ✅ | "Scan QR Code in Clipboard Image" |
| Paste as PNG | For images | ❌ | — |
| Share via the system sheet | — | 🟡 | ⌘M Share for files; not for clipboard items |
| Send to AI Chat | — | ❌ | — |
| Save as Snippet | — | ✅ | ⌘S |
| Retention 1 day … unlimited | Presets up to "Unlimited" | 🟡 | 1–365 days and at most 1,000 unpinned items (`maxItems`); no unlimited |
| Disabled applications | — | ✅ | `clipboardIgnoredApps` plus concealed and transient types |
| Primary action: paste or copy | Setting | ❌ | Fixed: ↵ pastes |
| Link previews (favicon or social card) | — | 🟡 | Favicons yes, social cards no (privacy) |
| Move the used item to the top | Setting | ✅ | Recopying bumps `created` (upsert on the hash); not switchable |
| Paste sequentially (paste stack) with timeout and line breaks | — | 🟡 | ⌘⇧↵ adds, ⌥↵ pastes all with line breaks (ROADMAP 2b.10); no one-at-a-time sequential paste or timeout |
| Ask Clipboard (AI tool over the history) | `@clipboard` | ❌ | — |
| Paste to the front app by name | — | ✅ | "Paste to <app>" (ROADMAP 2b.8) |
| Encrypted at rest | — | ✅ | AES-GCM (goes beyond Raycast's documented behaviour) |
| Org-enforced retention and ignored apps | Enterprise admin control | ❌ | Could come from an MDM-managed profile (see §27) |

## 11. Raycast Notes / Floating Notes

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Notes window, Create Note, Search Notes | Floating Markdown notes | ⛔ | ROADMAP "Not wanted: notes" |
| Markdown shortcuts, slash menu, format bar | — | ⛔ | Same |
| Pin notes, ⌘0–9, browse ⌘P, zoom | — | ⛔ | Same |
| Recently Deleted | — | ⛔ | Same |

## 12. Focus

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Focus sessions (block or allow apps and sites, goal, timer) | — | ⛔ | ROADMAP "Not wanted: focus sessions" |
| Focus categories, Focus Bar, snooze, macOS Focus filters, deeplinks | — | ⛔ | Same |

## 13. File Search

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Search Files command with details | — | ✅ | `f` mode; Quick Look thumbnail with kind, size, date and location |
| Files in root search | — | 🟡 | Fallback row only (§1) |
| Content search | Text inside files, needs the OS index | ✅ | Name / Contents toggle with ⇥ (Spotlight) |
| Path navigation | — | ✅ | `~/…/` browsing, ⇥ steps in |
| Sort a folder by date modified, created or name, remembered per folder | ⇧⌘P | ❌ | — |
| Custom index (gitignore, .rayignore, node_modules skipped) | Raycast's own engine | 🟡 | Spotlight only, so Spotlight's rules apply; no ignore files |
| Search scopes: add folders | — | ❌ | `NSMetadataQueryUserHomeScope` only (`FileSearch.swift:48`) |
| Include hidden files | Toggle | ❌ | — |
| Exclude from Index action | — | ❌ | — |
| Quick Look | — | 🟡 | Thumbnail only (§4) |
| Open in Terminal (folders) | — | ❌ | — |
| Save as Quicklink | — | ❌ | — |
| Share… | — | ✅ | ⌘M context menu |
| Send to Quick AI or AI Chat | Attach a file to AI | ❌ | — |
| Copy Path / Copy Name / Show Info | — | ✅ | ⇧↵, ⌘⇧C, ⌘I |
| `@file-search` / `@finder` AI tools | AI can search files | ❌ | — |
| Drag a file out; drop files in | — | ✅ | ROADMAP Wox parity pass (goes beyond Raycast) |
| Image conversion and OCR on files | — | ✅ | ROADMAP 2.22, 2.1 |

## 14. Extensions

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Store browsing and one-key install | — | ⛔ | SCOPE §5: no store UI beyond a local list; builds come from source |
| Install from a local list or catalog in-app | — | ❌ | `scripts/install-extension.sh` only; a local list is allowed by SCOPE |
| Installed list with configure and view source | — | 🟡 | Settings → Raycast Extensions (configure, preferences); no view-source or uninstall button |
| Automatic background updates | — | ⛔ | Pinned commits by design (SCOPE §4) |
| Check for Extension Updates / version history | Manual check | ❌ | Could compare `extensions.lock.json` against a newer pinned commit |
| Private org extensions | — | ⛔ | Raycast teams store (SCOPE §5) |
| AI Extensions (extensions as AI tools) | Extensions expose tools to AI | ❌ | The AI tools are MCP, skills and memory only |
| Sandboxed extension runtime | (Raycast: not sandboxed) | ✅ | goes beyond Raycast (`ExtensionSandbox.swift`) |
| OAuth sign-in | — | 🟡 | Your own redirect works; Raycast's OAuth proxy is refused (SCOPE M3b) |
| Menu-bar commands | — | ✅ | `ExtensionMenuBar.swift` |
| Form.FilePicker, date pickers | API surface | ❌ | ROADMAP status table |
| Native `swift:` modules | — | 🟡 | Seven answered natively; the rest fail with a message (ROADMAP 2c.6) |
| `npm run dev` hot reload for developers | — | ❌ | Rebuilt with the install script |

## 15. Translate

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Inline translation ("… in french") | — | ✅ | `Translator.swift`; on-device Translation on macOS 26, otherwise AI |
| Translator view (source over target, live) | — | ❌ | Card only (ROADMAP 2.14 mentions a view, but none is in the code) |
| Detect the source language | — | ✅ | Implicit in Translation and AI |
| Word and character counts | — | ❌ | — |
| Swap languages ⌘S; source and target pickers ⌘P / ⇧⌘P | — | ❌ | — |
| Copy translation / copy source / paste | — | 🟡 | ↵ copy, ⌘↵ paste on the card |
| Continue in AI Chat | — | ❌ | — |
| Default languages; use the selected text as source | Settings | ❌ | — |
| Custom fixed language-pair commands | With an alias or hotkey | 🟡 | The default AI commands include Translate to English and to French, and you can add more |

## 16. Emoji & Symbols

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Search by name, keyword, category | — | ✅ | Unicode keywords, groups (ROADMAP 2c.10, 2c.11) |
| Grid view | — | ✅ | 8 columns |
| Column count setting (6–10), ⌘+/⌘−/⌘0 | — | ❌ | Fixed at 8 |
| Default skin tone; paste or copy with a skin tone | — | ❌ | No skin-tone support found |
| AI results when nothing matches; ⇥ for AI alternatives | — | 🟡 | "Ask AI for emoji" when nothing matches; no ⇥ alternatives on direct hits |
| Custom keywords per emoji; save AI keywords | — | ❌ | — |
| `:` inline autocomplete in text fields | — | ❌ | — |
| Paste and keep open | ⇧⌘↵ | ❌ | — |
| Copy Unicode code point | — | ❌ | — |
| Pin emoji | ⌘. | ❌ | Recently Used only |
| Configurable primary action | — | ❌ | ↵ pastes |
| Symbols and kaomoji | — | 🟡 | Through the Unicode Symbols and Kaomoji extensions (`docs/manual/emoji-and-icons.md`) |
| Brand icons and SVG logos | (Not in Raycast core) | ✅ | goes beyond Raycast: simple-icons and svgl |

## 17. Calendar

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| My Schedule list | — | ✅ | `cal`; today and tomorrow (`CalendarAgenda.swift`) |
| Sections by time, filter by title | — | 🟡 | Search filters; the window is limited to today and tomorrow |
| Choose visible calendars | — | ❌ | All accounts in Calendar.app |
| Create Event (title, times, attendees, location, reminders) | — | ❌ | — |
| Accept / decline invites ⌃A / ⌃D | — | ❌ | — |
| Block time ⇧⌘B, email attendees ⇧⌘E, copy availability ⌃⌥A | — | ❌ | — |
| Copy details / title / attendees | — | 🟡 | Copy Details, Copy Meeting Link |
| Delete event | — | ❌ | — |
| Join meeting from root and from the list | — | ✅ | Up Next row, ↵ Join |
| Conference providers (about 15) | Zoom, Meet, Teams, Slack Huddles, Webex, FaceTime, Whereby, Jitsi… | 🟡 | Zoom, Meet, Teams, Webex, Chime |
| Google Meet browser preference | — | ❌ | — |
| Auto-join meetings (with confirmation, camera first) | — | ❌ | — |
| Menu-bar agenda (timing, meetings only, auto-hide) | — | 🟡 | The menu shows the next meeting with Join (ROADMAP 2.23); no title or countdown in the bar and no options |
| `@calendar` AI tool | — | ❌ | — |

## 18. Calculator

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Arithmetic and functions | — | ✅ | `core/src/calc.rs` |
| Natural-language input ("2 power 10") | — | 🟡 | Symbols and common functions; limited word operators |
| Units | — | ✅ | `core/src/convert/units.rs` |
| Currency | — | ✅ | ECB daily rates, offline |
| Crypto | — | ❌ | No crypto rates (would mean a new network source) |
| Percentages, discounts, tips | — | ✅ | `15% of`, `+10%`, `25% off` |
| Time zones ("5pm ldn in sf") | — | ✅ | `WorldClock.swift` (ROADMAP 2.7) |
| Dates ("monday in 3 weeks", days left in the quarter) | — | 🟡 | `DateMath.swift` covers until, since, between and ± offsets; no quarter or week-number queries |
| Durations in human form, workdays | — | ❌ | — |
| Design units (in to px at a given DPI) | — | ❌ | — |
| Hyperbolic and reciprocal trig (sinh, cot, csc…) | — | ❌ | Only sin, cos, tan and their inverses |
| ISO 8601 / timestamps | — | ❌ | No unix or ISO timestamp parsing |
| City and airport codes in time-zone queries | — | 🟡 | City names; airport codes not verified |
| ↵ copy / ⌘↵ paste | — | ✅ | — |
| Copy unformatted answer; copy question and answer | ⌥⌘C, ⌥⇧⌘C | ❌ | — |
| Calculator history | — | ✅ | ROADMAP 2.8 |
| Decimal separator from the system locale | — | ❌ | Fixed `.` decimals and `,` thousands (`docs/manual/calculator.md`) |
| `{calculator}` placeholder | — | ❌ | §24 |

## 19. Screenshots

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Search Screenshots by OCR text | — | ✅ | ROADMAP 2.15; the OCR stays in memory |
| Paste Latest Screenshot | — | ❌ | — |
| `name:` / `text:` / `date:` filters | — | ❌ | Free-text search over name, date and OCR |
| Grid with column count | — | ❌ | A list with a preview |
| Search scopes (CleanShot, Desktop, custom) | — | 🟡 | The system screenshot folder only |
| Include all media | — | ❌ | — |
| OCR Fast / Accurate; OCR of cloud files | — | ❌ | Fixed accurate |
| Storage duration; keep pinned | — | ⛔ | Moot: nothing is stored, the OCR is kept in memory only (privacy decision, ROADMAP 2.15) |
| Copy Text from Image | — | ✅ | ROADMAP 2.1 |
| Screen recording, annotation | (v2 video) | ⛔ | ROADMAP "Not wanted" |

## 20. Window Management

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Halves, maximize, center | — | ✅ | `WindowCommands.swift` (off by default, SCOPE §8 #4) |
| Thirds and two-thirds, quarters | — | ✅ | — |
| Reasonable size, almost maximize, center half | — | ✅ | — |
| Next display | — | ✅ | — |
| Previous display | — | ❌ | Low priority (BetterModifiers) |
| Fourths and sixths | — | ❌ | Low |
| Maximize height or width | — | ❌ | Low |
| Move up, down, left or right (keep size) | — | ❌ | Low |
| Exact move or resize commands | — | 🟡 | Custom layouts as screen percentages (`customLayouts`) |
| Restore previous size | — | ❌ | Low |
| Toggle fullscreen; minimize | — | ❌ | Low |
| Next or previous Space; desktops 1–9 | — | ❌ | Low |
| Focus the next or previous window of the app | — | ❌ | Low |
| Gaps and edge spacing | — | ❌ | Low |
| Cycling halves on repeat | — | ❌ | Low |
| Respect Stage Manager | — | ❌ | Low |
| Multi-app layouts (up to 8 apps, other windows minimized or closed, save the current layout) | — | ❌ | Low |
| Window-management deeplinks | — | 🟡 | `betterpalette://run?action=window:left` works through generic run links |

## 21. Navigation (menu items and windows)

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Search menu bar items of the front app | — | ✅ | `m`; respects disabled items; pins per app (ROADMAP 2.9) |
| Switch Windows (every window of every app, by title) | — | ❌ | Running Applications switches apps only; the AX window enumeration in `ExtensionWindows.swift` could be reused |
| Window actions: minimize, close, fullscreen, hide app | — | 🟡 | App-level Hide, Quit and Force Quit only |

## 22. Hyper Key

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Remap a key to ⌃⌥⇧⌘ (Caps Lock, F-key, a modifier) | — | ⛔ | ROADMAP 2.17: left to BetterModifiers; hotkeys accept Hyper chords |
| Include Shift, quick-press action, ✦ glyph, Secure Input compatibility | — | ⛔ | Same |

## 23. Cloud Sync

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Sync settings, snippets, quicklinks, AI chats, MCP, layouts | — | ⛔ | SCOPE §5: out of scope; `backup-settings.sh` to git instead |
| Device management | — | ⛔ | Same |

## 24. Dynamic Placeholders

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| `{clipboard}` | — | ✅ | Snippets only |
| `{clipboard offset=N}` | The Nth previous copy | ❌ | — |
| `{snippet name="…"}` | Embed another snippet | ❌ | — |
| `{cursor}` | Where the caret lands after paste | ❌ | SCOPE §11 lists it as "next" |
| `{date}` `{time}` `{datetime}` | — | ✅ | Fixed formats |
| `format=`, `locale=`, `offset=` on dates | Custom format and relative dates | ❌ | — |
| `{day}` weekday | — | ❌ | — |
| `{uuid}` | — | ✅ | — |
| `{selection}` | Selected text (AI commands, quicklinks) | 🟡 | AI commands always get the selection appended; it can't be placed in a prompt or link |
| `{argument}` with `name`, `default` and `options` (up to 3) | Prompted input | 🟡 | Quicklinks: one plain `{argument}`; snippets: none |
| `{calculator}` | Evaluate an expression | ❌ | — |
| `{browser-tab}` (format, selector) | Content of the front tab | ❌ | BrowserExtension `getContent` exists for extensions (`ExtensionBrowser.swift`) |
| Modifiers: uppercase, lowercase, trim, percent-encode, json-stringify, raw | Chainable with pipes | ❌ | URL-encoding of the argument is automatic in links |
| Placeholders in quicklinks and AI commands | — | ❌ | Snippets only |

## 25. System Commands

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Lock, sleep, sleep displays, restart, shut down, log out, screen saver | — | ✅ | `SystemCommands.swift` |
| Hibernate | Windows | ⛔ | Windows-only in Raycast; not applicable on the Mac |
| Media: play/pause, next, previous | — | ❌ | — |
| Volume: mute, up, down, set, 0–100% presets | — | ❌ | — |
| Per-app volume and volume mixer | Windows | ❌ | Windows shell only |
| Toggle microphone mute | — | ❌ | — |
| Show Desktop | — | ❌ | — |
| Toggle system appearance | — | ✅ | Toggle Dark Mode |
| Toggle Stage Manager / HDR / Night Light | — | ❌ | — |
| Open Trash; Empty Trash (with a warning setting) | — | 🟡 | Empty Trash only; no Open Trash; warning not verified |
| Eject all disks; toggle hidden files | — | ✅ | — |
| Hide all apps except frontmost; unhide all | — | ❌ | — |
| Quit all apps / all except frontmost (warning, exclusions) | — | 🟡 | ROADMAP 2.6; no excluded-apps list or confirmation setting |
| Dismiss notifications | — | ❌ | — |
| Toggle Bluetooth / airplane mode | — | ❌ | — |
| Toggle Do Not Disturb | (SCOPE §11 "next") | ❌ | — |
| Caffeinate, display resolution, uninstall | (Raycast: extensions) | ✅ | goes beyond Raycast core (ROADMAP 2.19, 2.20) |

## 26. Script Commands

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Raycast `@raycast.*` header format | — | ✅ | `ScriptCommands.swift` |
| Modes: silent, compact, fullOutput | — | ✅ | — |
| Inline mode with refreshTime | — | ✅ | `refreshSeconds` (the docs page is stale) |
| Up to 3 arguments | — | ✅ | `argument1…3` parsed |
| Argument types: text, password, dropdown (with data) | — | 🟡 | Only `placeholder` and `optional` are read; password and dropdown are ignored |
| `packageName`, `icon` (emoji) | — | ✅ | — |
| Icon as an image file or URL; `iconDark` | — | ❌ | Emoji only |
| `currentDirectoryPath` | — | ❌ | Always the script's folder |
| `needsConfirmation` | — | ❌ | — |
| `description`, `author`, `authorURL` | — | ❌ | — |
| Hotkeys and aliases | — | ✅ | Script group in Commands & Hotkeys |
| Scripts as fallback commands | — | ❌ | Fallbacks are fixed (§6) |
| Create Script Command from a template | — | 🟡 | `hello.sh` is created on first run; no "create" command |
| Multiple script folders | — | ❌ | One folder (`scriptsDirectory`) |
| Metadata changes picked up without a restart | — | 🟡 | Needs Reload or reopening the palette |
| Error output on failure | — | ✅ | A HUD shows the last line |

## 27. Themes

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Theme Studio, Switch Theme, separate light and dark themes, share by URL | — | ❌ | SCOPE §11: "themes ❌ Low"; not a won't-do |

## 28. Auto Quit

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Enable or disable per app from ⌘K | — | ✅ | `AutoQuit.swift` |
| Default duration plus per-app override | 1 to 15 minutes | 🟡 | Per-app 5 min to 4 h; no global default that apps follow |
| Pauses while audio or video is recording or media is playing | — | ❌ | Not found in `AutoQuit.swift` |
| Never quits Finder, itself, or background-only apps | — | 🟡 | Apps are added by hand; no explicit exclusion list found in `AutoQuit.swift` |

## 29. Windows-only pages: Run, Games

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Open Run / execute a Run command from root | `.exe`, `.cpl`, `.msc`, `%VAR%`, `shell:` URIs | ❌ | The WPF shell has Windows Settings and `ms-settings:` quicklinks only |
| Custom Run Commands with an alias and shell | — | ❌ | — |
| Run as administrator; history shared with Win+R | — | ❌ | — |
| Game launcher (Steam, Epic…) | — | ❌ | Low value at work |
| Game Mode pauses hotkeys | — | 🟡 | The inhibit list pauses hotkeys for chosen apps, a similar mechanism |

## 30. AI: Quick AI

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| ⇥ from root sends the query to AI | — | ✅ | ROADMAP 1.4 |
| As a fallback command | — | ✅ | "Ask AI 'q'" row |
| Paste or copy the answer; configurable primary action | — | 🟡 | ⌘↵ copy, ⇧↵ paste; not configurable |
| Code blocks with a copy button and line wrap | — | ❌ | Answers stream as text (`AI.swift`); no code-block UI |
| Regenerate (⌘R), regenerate with another model (⇧⌘R) | — | ❌ | — |
| New chat ⌘N; previous or next chats ⌘[ / ⌘] | — | 🟡 | ⌘N yes; no chat history |
| Dictation in the composer | — | ⛔ | ROADMAP "Not wanted: dictation" |
| Add context with @: window, selection, area, screen | — | 🟡 | Separate "Ask AI About Screen Area / Front Window / Screen" commands; no @ menu in the composer |
| Change model mid-conversation; Auto model mode | — | ❌ | One provider and model; agents can override the model |
| Reasoning effort selection | — | ❌ | — |
| Move to AI Chat (⌘J) | — | ❌ | No separate chat window |
| Clarifying multiple-choice questions | — | ❌ | — |

## 31. AI: AI Chat

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| A separate chat window that stays open | — | ❌ | AI lives in the palette's `ai` mode |
| Persistent chat history, sidebar, search | — | ❌ | `messages` are in memory only (`AI.swift:74`) |
| Edit a previous message and re-run | — | ❌ | — |
| Steer or queue follow-ups | — | ❌ | — |
| Find in chat (⌘F) | — | ❌ | — |
| Creativity and temperature; web-search toggle | — | ❌ | — |
| Default model per feature; sort and group models | — | ❌ | — |
| Attachments: files, clipboard, browser tab, calendar | — | 🟡 | Screen images only |
| Tool use: web search, image generation, terminal | — | 🟡 | MCP tools and skills only; terminal through an MCP server you add |
| Pin, archive, rename, branch, copy, delete (Recently Deleted) | — | ❌ | — |
| Always on top; background notifications; prevent sleep | — | ❌ | — |
| Long-context summarization | — | ❌ | — |
| Markdown rendering of answers | — | 🟡 | Inline Markdown only (`AttributedString(markdown:, .inlineOnlyPreservingWhitespace)` in `Palette.swift` renderChat); no headings, lists or code blocks |

## 32. AI: Dictation

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Dictation with cleanup, styles, vocabulary, history, stats | — | ⛔ | ROADMAP "Not wanted: dictation" (DualWhisper covers it) |

## 33. AI: Screen Awareness

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Send the focused window, screen area or whole screen to AI | — | ✅ | ROADMAP 2.13 |
| Send Selected Text to AI | — | 🟡 | AI commands on the selection; no plain "ask about the selection" command |
| Accessibility text of the window, browser tab URL and content, Finder selection | Captured alongside the screenshot | ❌ | Image only |
| Primary action: AI Chat or Quick AI; custom instructions | — | ❌ | — |
| Default double-tap Right ⌘ | — | 🟡 | Double-tap is for opening the palette only |
| On-demand only, nothing stored | — | ✅ | — |

## 34. AI: AI Commands

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Prompt-based commands on the selection | — | ✅ | `AICommand` (`Palette.swift:97`), editable in Settings |
| Built-ins: improve writing, fix spelling, explain, tone | — | ✅ | 8 defaults |
| Built-ins: Find Bugs in Code, Summarize or Ask About Webpage | — | 🟡 | Add them yourself; no webpage commands (BrowserExtension could feed them) |
| Per-command model, creativity, reasoning | — | ❌ | `AICommand` has name, symbol and prompt only |
| Output: open in the launcher or replace the selection | — | ✅ | ⇧↵ replaces the selection |
| Highlight what changed | — | ❌ | — |
| Placeholders in prompts | `{selection}`, `{argument}`, `{clipboard}`, date… | ❌ | The selection is appended |
| @-mention AI extensions in prompts | — | ❌ | — |
| Quick Fix in place with a hotkey (double Right ⇧) | — | 🟡 | Possible with a hotkey on "Fix Spelling", but it opens the palette instead of fixing in place |
| Tags, share, import AI commands | — | ❌ | — |
| Create AI Command from root | — | ❌ | Settings only |

## 35. AI: AI Extensions (built-in tools)

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| `@`-mention tools in chat | — | ❌ | Tools are always offered when MCP is on |
| Built-in tools: calendar, clipboard, file search, Finder, snippets, quicklinks, reminders, weather, location, selected text, browser, terminal, manual | ~20 tools | 🟡 | `load_skill` and `remember` only (`Skills.swift`, `Memory+AI.swift`) |
| Approval: Ask, Auto, Always Allow; per-chat override; auto-review rules | — | 🟡 | Ask with Always Allow per tool, plus a global "ask before each call" switch (`mcpConfirm`); no "Auto" read-only class |
| Allow, Always Allow, Deny, Allow All, Show Command | — | 🟡 | ↵ / ⌘↵ / Esc; no Allow All |

## 36. AI: Automations

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Scheduled AI prompts (once, hourly, daily, cron) into a chat | — | ❌ | No chat history to post into yet |

## 37. AI: Agents

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Name, icon, model, instructions | — | ✅ | `AIAgent` (`Skills.swift:86`) |
| Tool scope (extensions and MCP) | Pick specific tools | 🟡 | All-or-nothing switches for skills and MCP (ROADMAP 2.12 says "allowed MCP tools", but the struct has booleans only) |
| Reasoning effort | — | ❌ | — |
| Switch agent mid-chat (⌘K or /) | — | ❌ | — |
| In root search with an alias or hotkey | — | ✅ | — |
| Enable or disable; built-in agents (Deep Research) | — | 🟡 | No built-in agents |
| Shared org agents | — | ⛔ | Teams cloud (SCOPE §5) |

## 38. AI: MCP

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Stdio servers: command, arguments, environment | — | ✅ | `MCP.swift`; env values in `secrets.json` |
| HTTP servers with headers and OAuth (PKCE or static) | — | ❌ | `docs/manual/ai.md`: remote servers aren't supported |
| Import from Claude Desktop | — | ✅ | — |
| Popular-servers catalog with pre-filled forms | — | ❌ | — |
| Status (running, stopped, error), tool list, start/stop/restart, logout | — | 🟡 | Started on demand; no status or tool-list UI found |
| Per-server custom instructions | — | ❌ | — |
| Per-server Ask commands in root search | — | ❌ | — |
| Extensions bundling MCP servers | — | ❌ | — |
| Sampling and other client features | — | ❌ | `docs/manual/ai.md` |

## 39. AI: Skills

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| SKILL.md discovery in default folders | `~/.claude/skills`, `~/.config/agents/skills`, `~/.config/raycast/skills`, `~/.agents/skills` | ✅ | The same, minus the Raycast folder (`Skills.defaultFolders`) |
| Custom folders; per-skill off switch | — | ✅ | Settings → AI → Skills |
| Loaded on demand | — | ✅ | `load_skill` |
| Manual `@skill` mention; per-chat auto-discovery toggle | — | ❌ | — |
| Frontmatter validation (name rules) | — | 🟡 | Lenient: falls back to the folder name and first paragraph (`Skills.swift`); no name-rule checks |

## 40. AI: Projects

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Projects grouping chats with instructions, memory, working directory (reads AGENTS.md) | — | ❌ | Needs persistent chats first |

## 41. AI: Personalization

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Profile text | — | ✅ | `aiProfile` |
| Memory you ask for ("remember this") | — | ✅ | `remember` tool, `ai-memory.json` |
| Automatic memory distilled from chats | — | ❌ | Opt-in, explicit facts only (a privacy choice) |
| View, edit, delete, reset memory | — | 🟡 | List and delete in Settings; no edit or regenerate |
| Add to Memory ⇧⌘L | — | ❌ | — |

## 42. AI: models and providers

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Raycast-hosted models and AI credits | — | ⛔ | SCOPE §5: Raycast AI and cloud APIs out of scope |
| Local models (Ollama), remote Ollama host | — | ✅ | Base URL is settable |
| Ollama model library, install, sync, delete from the app | — | ❌ | `ollama pull` in Terminal |
| Apple on-device model | (Not in Raycast) | ✅ | goes beyond Raycast |
| Custom providers (`providers.yaml`: several providers and models, abilities, extra parameters) | — | 🟡 | One OpenAI-compatible base URL and model at a time |
| Bring your own key: Anthropic, OpenAI, Google, OpenRouter | — | 🟡 | Anthropic and OpenAI-compatible (OpenRouter and Google through compatible endpoints); one key at a time |
| Several keys or providers enabled at once; model picker | — | ❌ | — |
| Bring your own subscription (Claude Code / Codex CLI) | Use a Claude or ChatGPT plan through the local CLI | ❌ | Would help a company already on Claude seats |
| Key verification on save | — | ❌ | — |

## 43. AI: Privacy & Security

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| AI only runs when you trigger it | — | ✅ | Plus emoji AI only on request |
| AI fully switchable off | — | ✅ | Provider "None" (the default) |
| Local-only option | — | ✅ | Apple Intelligence, Ollama |
| Prompts not logged | — | ✅ | No telemetry (SCOPE TL;DR 5) |
| Encrypted local memory | — | 🟡 | `ai-memory.json` is owner-only but not encrypted |

## 44. iOS (Keyboard, Widgets & Controls, Apple Shortcuts, Share Extension)

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| iOS keyboard, widgets, controls, Share sheet | — | ⛔ | No iOS app (SCOPE §5 covers Mac and Windows only) |
| Apple Shortcuts actions | iOS (the page says not macOS) | 🟡 | On the Mac, `betterpalette://` deep links can be called from Shortcuts; no App Intents |

## 45. Account, Billing, Teams & Enterprise

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Accounts, profiles, auth providers, billing and plans | — | ⛔ | No accounts or backend (SCOPE §5) |
| Teams: shared snippets, quicklinks, AI commands, agents, private extensions | — | ⛔ | Cloud (SCOPE §5). A local alternative is read-only "team packs" (see the top list) |
| Roles and permissions | — | ⛔ | Same |
| SAML SSO, SCIM, domain capture, 2FA enforcement, invitations, IP allow-list | — | ⛔ | No backend |
| MDM sign-in enforcement | A config profile requires a work-domain sign-in | ⛔ | No sign-in |
| Org-wide AI on/off | — | ❌ | Could come from a managed preference (configuration profile) |
| AI provider allow-list; org BYOK; org `providers.yaml` | — | ❌ | Same: managed defaults that users can't change |
| AI memory and feedback controls | — | ❌ | Memory could be a managed key; there's no feedback feature |
| Clipboard history retention and ignored apps (org) | — | ❌ | Managed keys |
| Dictation and cloud sync controls | — | ⛔ | The features don't exist |
| Extensions allow-list | — | ❌ | A managed allow-list checked by the installer and loader |
| SOC 2, pentest reports | — | ⛔ | Not applicable to a private tool |

## 46. Support & Guidelines

| Feature | Raycast behaviour | BetterPalette status | Notes/where |
|---|---|---|---|
| Send Feedback command (with version and logs) | — | ❌ | Logs are in `~/Library/Logs/BetterPalette/` |
| Troubleshooting guide | — | ✅ | `docs/manual/troubleshooting.md`, `--selftest` (goes beyond Raycast) |
| Diagnostics (Secure Input warning, keyboard diagnostic) | — | ❌ | — |
| Extension review guidelines and community | — | ⛔ | No store (SCOPE §5) |

---

## Counts

Counted from the status column of the tables above, 470 rows in all: **✅ 137 · 🟡 106 · ❌ 192 · ⛔ 35**. Rows marked “goes beyond Raycast” count as ✅.

---

## Top missing features (ranked)

Ranked for a power user and for a rollout to about 4,000 people. Won't-dos are excluded. Effort: S is 2 days or less, M about a week, L more than a week.

| # | Feature | Why | Effort |
|---|---|---|---|
| 1 | **Snippet placeholders:** `{cursor}`, `{argument name= default= options=}` (with a fill-in form), `{date format= offset=}`, `{clipboard offset=}`, `{snippet}`, `{selection}`, and the pipe modifiers. Make them work in quicklinks and AI commands too | The most-used Raycast power feature after search; today only 5 fixed tokens (§8, §24) | M |
| 2 | **Switch Windows**: every window of every app, searched by title, with minimize, close and fullscreen | Daily use. The AX enumeration already exists in `ExtensionWindows.swift` (§21) | S |
| 3 | **Persistent AI chat**: saved history, a list of chats, search, rename, pin and delete, code blocks with copy, regenerate, and "continue in a window" | The biggest AI gap. Answers vanish today (`AI.swift` keeps them in memory) (§30, §31) | L |
| 4 | **Managed settings for a company rollout**: read `com.betterpalette` managed preferences (a configuration profile) to force or lock the AI provider and allow-list, turn AI off, cap clipboard retention, add ignored apps, and allow-list extensions | Raycast Enterprise's admin controls, done locally with no backend. Needed before IT will deploy it (§45) | M |
| 5 | **Files in root search**, plus recently used files on the empty search, more search scopes, and hidden files | Raycast v2 merged file search into root (§1, §13) | M |
| 6 | **Several providers and models at once**: a `providers.yaml`-style list, a model picker per chat and per AI command or agent, regenerate with another model, and key verification | Lets work and personal keys, local and cloud, sit side by side (§42) | M |
| 7 | **Remote MCP (streamable HTTP and SSE) with headers and OAuth (PKCE)**, plus a server status and tool list | Most company MCPs (Atlassian, Linear, Glean, internal gateways) are remote (§38) | M |
| 8 | **Rich clipboard**: keep RTF, HTML and multiple types; "Paste as" plain, RTF or PNG; a primary action setting; an Emails filter; an unlimited-retention option; a fast or accurate OCR setting | Pasting formatted text from history is lossy today (§10) | M |
| 9 | **Quicklinks 2.0**: several named arguments with defaults and dropdowns, a custom icon, "Create Quicklink" from the palette with autofill from the front browser tab (reuse `ExtensionBrowser.swift`), Save as Quicklink on files, Prefer existing tab | (§9) | M |
| 10 | **Hotkey recorder conflicts**: detect clashes with other BetterPalette commands, a red-dot clash marker, overwrite with a warning; per-command double-tap and left/right modifier hotkeys | Silent clashes get worse as users add hotkeys (§3) | S |
| 11 | **Calendar actions**: Create Event in natural language, accept or decline, copy availability, email attendees, choose calendars, more providers (Slack Huddle, FaceTime, Whereby, Jitsi), an optional countdown to the next meeting in the menu bar | Core workday flow at a company (§17) | M |
| 12 | **AI commands upgrade**: model per command, placeholders in prompts (`{selection}`, `{argument}`, `{clipboard}`), Quick Fix in place with a hotkey (replace the selection without opening the palette), and Create AI Command from root | (§34) | S |
| 13 | **In-app extension management**: install from a curated local catalog (the pinned `.examples` checkout), Check for Updates against a newer pinned commit, uninstall, view source. Ties into the item 4 allow-list | `install-extension.sh` won't scale to 4,000 non-developers (§14). Allowed by SCOPE §5's "local list" | M |
| 14 | **Snippet expansion options**: expand immediately or after a delimiter, expand inside words or not, a per-app disable list, an injection delay; plus Create Snippet and pin, edit and delete from the palette | Reliability across apps such as Electron and terminals (§8) | S |
| 15 | **In-app export and import**: export snippets and quicklinks as JSON, a full settings export file (no secrets), and import Raycast aliases and hotkeys | Onboarding colleagues from Raycast; SCOPE §5 promised hotkey import (§5) | S |
| 16 | **Window management gaps for users without BetterModifiers**: restore, toggle fullscreen, previous display, move to a Space, repeat to cycle halves, gaps | Colleagues won't have BetterModifiers (§20) | M |
| 17 | **Configurable fallback commands**: add, reorder and remove, so any quicklink, script, extension command or AI agent can be a fallback | (§6) | S |
| 18 | **Translator view**: source over target, language pickers, swap with ⌘S, paste, use the selection as the source, continue in AI | ROADMAP 2.14 promised a view (§15) | S |
| 19 | **Emoji extras**: skin tones, pin, custom keywords, paste and keep open, copy the code point, column count | (§16) | S |
| 20 | **System commands**: play/pause, next and previous track, volume and mute, mute the microphone, Show Desktop, Hide Others and Unhide All, Toggle Do Not Disturb, Open Trash, Quit All exclusions | Cheap and used daily (§25) | S |
| 21 | **Script commands completeness**: password and dropdown arguments, `needsConfirmation`, `currentDirectoryPath`, image icons, `description` and `author`, live reload, more than one folder | Existing Raycast scripts often use these (§26) | S |
| 22 | **Root-search ergonomics**: ⇧⌘D disable any command, Copy Deeplink, reorder favorites, a full Quick Look panel on ⌘Y, ⌘Esc to root, the ⇧⇥ parent folder, a Reset Search History button, Vim ⌃J/⌃K | Small things a Raycast convert notices at once (§2, §4) | S |
| 23 | **Corporate network support for extensions**: pass the system proxy and the keychain's corporate CAs to Node (`NODE_EXTRA_CA_CERTS`, `HTTPS_PROXY`) | Extensions break behind TLS inspection on managed Macs (§6) | S |
| 24 | **Screenshots**: `name:`, `text:` and `date:` filters, Paste Latest Screenshot, a grid view, extra folders such as CleanShot (§19) | (§19) | S |
| 25 | **Calculator extras**: hex, binary and unix or ISO timestamps, hyperbolic and reciprocal trig, px at a given DPI, workdays and durations, copy the question with the answer | (§18) | M |

**Just outside the top 25:**
- AI Automations (scheduled prompts; needs item 3).
- Projects with AGENTS.md working directories (needs item 3).
- Built-in AI tools (`@calendar`, `@clipboard`, `@file-search`, `@snippets`).
- Bring your own subscription through the Claude Code CLI.
- Send Feedback with a diagnostics bundle.
- Root search sensitivity setting.
- Compact window mode.
- Themes.
- Auto Quit pausing while media plays.
- Read-only "team packs": a shared snippets and quicklinks file distributed by MDM or git, as a local stand-in for Raycast Teams' shared items. Teams itself is ⛔.

**Rollout caveat (a won't-do, so not ranked):** SCOPE TL;DR 5 rules out an updater and keeps every build from source. Deploying to about 4,000 people would need a signed, notarized build pushed by MDM, which would mean revisiting that decision.
