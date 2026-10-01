# Raycast 2.0 video study: features, UI feel, settings, gaps

_2026-10-01. Source: "102 Things You Can Do With Raycast 2.0" (YouTube `G7_7F_FBqQE`, 413 s, 1080p, 24 fps), in `.examples/raycast/` with `transcript.txt`. Compared against `README.md`, `SCOPE.md` (§5, §11, "Wox parity pass") and `macos/Sources/`._

**Frames** (all in `.examples/raycast/frames/`, gitignored):
- `fNNN.jpg`: 1 fps, 960 px wide. `fNNN` is at about second NNN−1.
- `full/FNNN.jpg`: the same moments at full 1920×1080.
- `sheets/sNN.jpg`: 4×3 contact sheets, 12 s each. Sheet `sNN` tile `p` is `f((NN−1)·12+p)`.
- `dense/<name>/dNNN.jpg` (10 fps, 640 px) and `sheets/dense_*.jpg`: typing and transition windows.
- `sheets/native24_*.jpg`: every native frame (24 fps) for the action-panel open, the root→Files push and Quick AI.

**Caveats:**
- The video is edited: hard cuts, zooms and pans. Window open/close animations are never shown uncut, so they can't be measured here.
- The shots mix the **Mac** build (⌘ keycaps, floating footer pills) and the **Windows** build (Ctrl keycaps, "Windows Settings"/"Control Panel" results, a classic full-width footer). The rows below say which one when it matters.
- Sizes in pt assume the launcher is 750 pt wide (Raycast's long-standing default). Proportions are measured; the pt values follow from that assumption. The aspect ratio (1.58) is the same in a zoomed shot (`full/F006`, 1314×832 px) and a full-screen one (`full/F276`, 808×511 px), so the proportions hold.

Status column: **Have** / **Partial** / **Missing**, against BetterPalette (BP) as of today. **ORA** means other-app replacement; you said you don't want those.

---

## a. Feature catalogue by chapter

Timestamps are the first frame where the on-screen caption for that item appears.

### Launch apps & search files (0:00)

| # | t | Feature | What the UI shows | BP | Evidence / note |
|---|---|---|---|---|---|
| 1 | 0:04 | Launch apps | Root list. Sections "Results", "Files", "Use 'figma' with… ⚙". Rows: icon, title, grey subtitle (extension name), right-aligned type ("Application", "AI Command"). Floating footer pill: "Open Application ↵ · Actions ⌘K" | Have | README "An app name" |
| 2 | 0:07 | Files by name in root search | Root "Files" section under results (`hotkeys` → 8 files with `~/…` paths). Footer "Open ↵" | Have | Spotlight fallback; `f` + space (README) |
| 3 | 0:11 | Files by **content** | Pushed "Search Files" view: back chevron, "All Types ⌄" filter at the top right, list at 38% width, preview card (file text in mono), "Metadata" rows (Name, Where, Type, Size, Created). Shows a "No Results" empty state while the content query runs (`dense/c_push_files/d013`) | Missing | `FileSearch.swift` matches `kMDItemFSName` only |
| 4 | 0:15 | Keyboard-first file browsing | Typing a path (`/Users/…/Glaze (Internal)/`) lists that folder's children; Tab completes; big folder or app icon preview plus metadata | Missing | No path navigation in `FileSearch.swift` |

### Clipboard History (0:20)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 5 | 0:21 | Clipboard history | (Windows build) list on the left with date groups (Pinned / Today / This Year); right preview plus "Information" (Source app with icon, Type, Characters); "All Types ⌄" | Have | SCOPE §11 |
| 6 | 0:25 | Pin entries | ⌘K: Paste, Copy to Clipboard, Paste and Keep Window Open, Paste as…, Paste as Plain Text, Edit; typing "pin" filters to "Pin Entry". Toast "Pinned entry" tints the footer green | Have | README ⌘P |
| 7 | 0:28 | Rename entries | ⌘K → Rename Entry → inline popover "Rename Entry…" with a text field, "Clear Esc / Save ↵"; the item then shows its custom name ("PIP Comp") | Missing | No rename in `ClipboardHistory.swift` |
| 8 | 0:33 | Edit entries | ⌘K → Edit pushes a form with a "Content" text area; "Save ⌃↵"; toast "Entry saved" | Missing | |

### GIFs & emojis (0:37)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 9 | 0:38 | Search GIFs | Grid, 5 columns, "Trending"/"GIF results for…"; "GIPHY GIFs" dropdown; "Copy GIF". Badge: "Requires free extension" | Missing | Possible via a source-built extension |
| 10 | 0:41 | Search emoji | Grid, 8 columns, "All Categories ⌄"; footer "Paste to CleanShot X ↵" (names the target app) | Have | README "Search Emoji" |
| 11 | 0:44 | Emoji search with AI | "loss of words" → "AI Results" section, a spinner tile, then ~8 matches | Missing | |
| 12 | 0:47 | Slack custom emoji | Grid of workspace emoji; "Paste in Active App" | Missing | Slack's extension uses Raycast's OAuth proxy, which BP refuses (README) |

### Dictation (0:52), ORA

| # | t | Feature | UI | BP |
|---|---|---|---|---|
| 13 | 0:53 | Dictate anywhere | Small floating waveform pill at the bottom centre of the screen | Missing, ORA |
| 14 | 0:57 | Multiple languages | Same pill; Portuguese transcribed into Slack | Missing, ORA |
| 15 | 1:02 | Dictation styles | Commands "Dictate in LinkedIn Slop", "Create Style" | Missing, ORA |
| 16 | 1:08 | Dictation history | List/detail: transcripts by date; details Source, Application, Status, Created | Missing, ORA |

### Window management (1:11)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 17 | 1:12 | 58 predefined layouts | `window managem` lists Left Half, Almost Maximize, Balanced Center, Big Center, Bottom Center Sixth, … Thirds, Fourths. Alias pill "bc" next to a title. Footer primary "Apply ↵" | Partial | `WindowCommands.swift` has 7: halves, maximize, almost maximize, center (off by default) |
| 18 | 1:18 | Custom WM commands | "Create Command" window (Windows): preview of the display, Size W/H (% or px), Offset X/Y, "Use preferred gap settings", a 3×3 Position grid, the display name | Missing | |

### Hyper Key & aliases (1:22)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 19 | 1:23 | Hyper Key | Settings → Keyboard: a "Hyper Key" popup (None / Caps Lock / Left ⌃ / Left ⇧ / Left ⌥ / Left ⌘ / …, with a search field), "Include Shift" toggle, "Replace occurrences of ⌃⌥⇧⌘ with ✦" | Missing | `Hotkeys.swift` is Carbon hotkeys only |
| 20 | 1:26 | Keep Caps Lock | "Quick Press: Trigger Caps Lock (⇪)" (a press on its own still toggles caps), "Secure Input Compatibility" toggle | Missing | |
| 21 | 1:29 | Aliases for apps | ⌘K → Configure Command → Set Hotkey… / Set Alias… The alias popover has an "Enter Alias…" field and "Clear Esc / Save ↵". The alias shows as a pill next to the title ("Dia `arc`") | Have | README "Set Alias…" |
| 22 | 1:34 | Aliases for commands | Same flow for "Clipboard History" → pill `ch` | Have | |

### Snippets (1:38)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 23 | 1:38 | Snippets | Form inside the launcher: a large "Snippet" text area with a rich-text toolbar (B I U S, link, clear) on the left; Name & Icon, Organization, Keyword, Tags on the right; "Snippets Guide" link; footer "Create Snippet" / "Save Snippet ⌘↵". The keyword `!24h` expands in another app | Have | SCOPE §11 (no rich text) |
| 24 | 1:43 | Dynamic placeholders | Typing `{` in the snippet opens an autocomplete (Date, Date & Time); expands to "Meeting Notes – Sep 2, 2026" | Partial | `Snippets.swift`: {date} {time} {datetime} {clipboard} {uuid}; no picker; {cursor} still open (SCOPE §11) |
| 25 | 1:48 | Emoji as keywords | Emoji grid ⌘K → "Save as Snippet", then a keyword | Partial | Snippets exist; no "Save as Snippet" from other views |

### Ask AI & take notes (1:52)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 26 | 1:52 | Quick AI | The query falls through to "Use '…' with…" fallbacks; Tab ("Quick AI ⇥" hint top right) pushes an in-launcher chat. Header: back, generated title ("Octopus Heart Count"), model ("GPT-5.6 Luna Medium"), expand-to-window icon. Answer in markdown; footer "Paste Response ↵" | Partial | "Ask AI '…'" fallback in `Palette.swift:773`; no Tab shortcut and no inline header/title |
| 27 | 1:56 | Follow-up | Bottom input "+ Ask anything, @ tools, or / for commands…"; "Thinking: Clarifying earthworm anatomy" line, then the answer streams in sentence chunks | Partial | AI chat exists; no @/slash composer |
| 28 | 1:59 | Notes anywhere | Floating note window, list numbering, character count | Missing (ORA-ish) | SCOPE §11 "Floating notes ❌" |
| 29 | 2:04 | Notes on iOS | Phone app | Out of scope | |

### Calculator (2:05)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 30 | 2:08 | Simple math | "Calculator" section: a 2-column card, the expression on the left (`25.9×12`, `*` drawn as `×`), "→", the result on the right, pill labels "Expression"/"Result". Footer "Copy Answer ↵" | Have | README calculator |
| 31 | 2:10 | Complex math | `sqrt(2)*pi / log(1000) * sin(45 deg)` → 0,700197505. The card shows only once the expression parses; before that, only fallbacks | Have | `core/src/calc.rs` |
| 32 | 2:12 | Units | `5km in mi` → 3,1068559612 mi | Have | README |
| 33 | 2:15 | Date math | `days until 25 dec` → "114 days", sub-pills "Wednesday, 2 September" / "Friday, 25 December" | Missing | No dates in `calc.rs` |
| 34 | 2:17 | Percent / discount | `25% off 399` → 299,25 | Partial | `calc.rs` does "15% of 80" and "200 − 10%"; "off" isn't parsed |
| 35 | 2:20 | Calculator history | Pushed list "Do math, convert units, or search your past calculations…": past expressions with results; "Copy Answer" | Missing | |

### Hotkeys (2:23)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 36 | 2:24 | App hotkeys | ⌘K → Configure Command → Set Hotkey… The recorder popover says "Press Backspace to delete", shows keycaps, "or click keys to edit further ⓘ", "Back / Close"; then the hotkey shows as a pill next to the title ("Excel `Alt X`") | Have | README "Set Hotkey…" (opens Settings, not inline) |
| 37 | 2:29 | Single-key hotkey | The recorder accepts F5 alone ("Single Key") | Partial | `ShortcutRecorder.swift:86` allows bare F-keys only |
| 38 | 2:35 | Double-tap hotkey | The recorder shows "Single Step" then `⇧ ⇧`: double-tap Shift opens the "Downloads" quicklink | Missing | |

### Screenshots, schedule & meetings (2:41)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 39 | 2:41 | Search screenshots by content | "Screenshots & Recordings" grid, 3 columns of thumbnails with dates; "Filter screenshots by name, text, or date…"; `commu` matches text inside the images | Partial | OCR exists for clipboard images (`ClipboardHistory.swift:169`); no screenshot-folder view |
| 40 | 2:44 | My Schedule | "Good Afternoon! You have one event planned for today", a "Next Up" block, day groups, rows with time range, colour dot, title, attendee count and a video icon; "All Calendars ⌄"; "Open in Calendar" | Have | `cal` (SCOPE §11) |
| 41 | 2:47 | Join from root | Empty root gets a top "Calendar Events" section: "Team Meeting · Starts now", attendees pill, Zoom icon; footer "Join Meeting ↵" | Have | "next meeting on the empty search" |
| 42 | 2:52 | Auto-join | Calendar settings: Auto Join Meetings toggle plus a "Confirm before joining" checkbox | Missing | |
| 43 | 2:56 | Camera preview before joining | Camera view inside the launcher; "Join Zoom Event ↵" | Missing, ORA | |
| 44 | 3:01 | Open camera / selfie | "Open Camera" view; "Take Photo ↵" | Missing, ORA | |

### Quicklinks (3:04)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 45 | 3:04 | Website quicklinks | "YouTube · Quicklink"; "Open Quicklink ↵" | Have | README |
| 46 | 3:06 | File quicklinks | `q3` → "Q3 Report.docx ~/Documents" | Partial | `Quicklink{name,url,keyword}` (`Settings.swift:30`); no file picker, no "Open With" |
| 47 | 3:10 | Folder quicklinks | "Screen Recordings · Quicklink" | Partial | Same |
| 48 | 3:12 | App deep links | `102 thi` → a Notion page icon, opens in Notion | Partial | URL schemes may work as `url`; no app chooser |

### Screen recording & screenshots (3:17), ORA

| # | t | Feature | UI | BP |
|---|---|---|---|---|
| 49 | 3:17 | Screen recording | CleanShot X / QuickTime commands | Missing, ORA |
| 50 | 3:20 | Screenshot | "Capture Area / Fullscreen / Previous Area / Capture Text (OCR)" (CleanShot X); an inline "Action ⌄" chip in the search bar | Missing, ORA |
| 51 | 3:24 | Annotate | CleanShot annotate window | Missing, ORA |

### AI models & quitting apps (3:28)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 52 | 3:28 | Many models | `/`-menu in the chat input: "Built-in Agents: Deep Research", Models list (Auto, Claude Haiku/Sonnet/Opus 4.x/5, Gemini 2.5–3.7, GLM, GPT-5.x) with the provider on the right | Partial | One provider/model at a time in Settings → AI |
| 53 | 3:32 | AI agents doing things | Separate chat window (Windows): "@File Explorer organize my downloads…" → steps "Load Extensions", "Confirm Run Command", an inline "Run Command" card showing the PowerShell, "Always allow" toggle, "Decline / Accept" | Partial | MCP tool loop with ↵ / ⌘↵ / Esc approval (README); no built-in shell or file tools |
| 54 | 3:37 | Quit app | ⌘K on an app row: "Quit Application", "Force Quit Application", "Enable Auto Quit" | Have | `ra` / `quit` |
| 55 | 3:39 | Force quit | ⌘K → "Force Quit Application ⌃⌥⇧Q" | Have | `Palette.swift:1274` |
| 56 | 3:41 | Auto quit | Settings → Auto Quit page (see c) | Missing | |
| 57 | 3:47 | Quit all apps | "Quit All Apps", "Quit All Apps Except Frontmost" (System Actions) | Missing | SCOPE §11 "Next: Quit All Apps" |

### Grammar fixes & uninstalling (3:51)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 58 | 3:51 | Fix Spelling & Grammar | AI Command view: the selection as a chip, the corrected text with changes highlighted; "Paste Response ↵" | Have | AI commands on selected text (SCOPE §11) |
| 59 | 3:55 | In-line Quick Fix | System "Edit with AI ⌥⇧E" submenu (Improve writing, Proofread, Explain); HUD "Quick fixing…" then "Quick fixed"; the selection is replaced in place | Partial | ⇧↵ replaces the selection, but from the palette, not in place with a HUD |
| 60 | 3:59 | Uninstall apps | ⌘K → Uninstall Application pushes a checklist of the app plus related files (Application Scripts, Containers, …) with sizes and "7 of 7 files selected · 1.5 GB"; confirm alert; HUD "Uninstalled GarageBand" | Missing | |

### Focus sessions (4:03), ORA

| # | t | Feature | BP |
|---|---|---|---|
| 61 | 4:03 | Block apps and sites (form: Goal, Duration, Mode, Block) and a floating "Focus session" pill | Missing, ORA |
| 62 | 4:08 | Pause / snooze toolbar (1, 2, 5, 10 min, Indefinitely) | Missing, ORA |

### Extensions (4:13)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 63 | 4:13 | Store | "Search Store for Extensions…": rows with icon, title, description, platform icons, install count, author avatar; "Show Details ↵" | Partial | Source-pinned installer script, no store UI by design (SCOPE §5) |
| 64 | 4:18 | Vibe-code extensions | AI input with "@Terminal" mention: "make a raycast extension…" | Missing | |
| 65 | 4:23 | Hand-code | "Create Extension · Developer" | Missing | Script commands only |

### Time zones & display (4:26)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 66 | 4:26 | World clock | `time in tokyo` → card "22:06" with pills "Japan", "GMT+9" | Have | `WorldClock.swift` (a row, not a card) |
| 67 | 4:30 | Time-zone difference | `diff new york paris` → "6 hours" with pills for both local datetimes; parses as you type (`diff new york pa` → "0 hours") | Missing | `WorldClock.swift` gives only "+Nh from here" |
| 68 | 4:34 | Display resolution | "Switch Display Preset" list (BIG #1, small #2), "New Display Preset using current display settings"; HUD "Display Preset Loaded" | Missing | |

### Converting images (4:37)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 69 | 4:37 | Convert images | Finder selection → "Convert Images" → format list (JPEG, JP2…); bottom-left status "Conversion in progress…" with a spinner, then "Converted 1 image" ✓ | Missing | |
| 70 | 4:43 | Convert with AI | Chat with a "Finder" selection chip and "convert to jpg" → "Execute Shell Command" step | Missing | |

### Translation & copy path (4:47)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 71 | 4:47 | Translator | Two-pane view: language popups at the top (French ⇄ English), live translation, word and character counts, speaker icons; "Copy Translation" | Partial | AI commands "Translate to English/French" (`Palette.swift:92`) |
| 72 | 4:51 | Custom translate commands | Sheet over Settings: Translate From/To, Output Behavior ("Open in Raycast" or replace the selection), Command Name; then listed under "Custom Commands" | Partial | Editable AI commands |
| 73 | 4:56 | Inline quick translate | `barbell in french` → card "barbell → haltère" with pills "English"/"French"; "Copy Translation ↵" | Missing | |
| 74 | 4:58 | Copy Path or URL | Copies the frontmost Finder folder or browser URL; HUD with the path | Partial | Copy Path on file rows (⌘M); not of the frontmost window |

### Agents, fonts & colors (5:02)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 75 | 5:02 | Hermes agent | Store detail: hero, screenshots carousel, description, README link, commands, contributors; "Install Extension ↵" | Missing | Extension |
| 76 | 5:04 | OpenClaw | Same layout, local or remote gateway | Missing | Extension |
| 77 | 5:07 | Font search | Google Fonts grid: large tiles of the name in its own font, "All Categories (1428)"; "Font Variants ↵" | Missing | |
| 78 | 5:10 | Pick colour | "Pick Color" shows a magnifier loupe on screen; HUD "Copied #966A5E to clipboard" | Partial | Color Picker extension: pick-color needs its Swift module (SCOPE M3b) |
| 79 | 5:13 | Convert colour | `#966A5E` → card "HEX → swatch / Detected Color"; "Copy Color as…" submenu (Hex, Hex with Alpha, RGBA, RGBA %, RGB CSS, HSL…) | Partial | Through the extension's convert-color, not inline in root |

### Cloud Sync & tags (5:17)

| # | t | Feature | BP | Note |
|---|---|---|---|---|
| 80–82 | 5:17 | Sync Mac↔Mac, Mac↔PC, iPhone | Out of scope | SCOPE §5 (git backups) |
| 83 | 5:25 | Snippet tags | Tag field: coloured-circle chips, a list of existing tags, "Create: document" | Missing |
| 84 | 5:27 | Quicklink tags | Same in the quicklink form; the form also has a Link text area with a placeholder hint, Name & Icon, and "Open With" (Google Chrome) | Missing |

### Menu bar, Notion, settings & typing (5:30)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 85 | 5:30 | Menu-bar quick access | Caffeinate menu-bar item: Indefinitely, 10/30 min, 1–12 h, Until… | Partial | Extension menu-bar commands work (README); no built-in ones |
| 86 | 5:34 | Browse Notion | "Search Notion" list: Recent / Search sections, page icons, editor avatar and date; "Open in App ↵" | Missing | |
| 87 | 5:37 | System settings | `displa` → Windows Settings pages | Have | 51 System Settings panes |
| 88 | 5:41 | Typing practice | Mono text, WPM counter, "Restart Practice" | Missing, ORA | |
| 89 | 5:45 | Search menu items of any app | Over Affinity: "Filter by menu item title…", rows "Blur · Pixel → New Live Filter Layer" | Have | `m` |
| 90 | 5:49 | Pin menu items | ⌘K → "Pin Item"; a "Pinned" section at the top; toast "Pinned item" | Missing | |

### Custom AI agents & personalization (5:55)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 91 | 5:55 | Custom agents | Settings sheet "New Agent": Name & Icon, Model "Inherit", Instructions text area, Organization; "Save Agent ⌘↵" | Partial | Editable AI commands are prompt-only: no model, tools or skills per command |
| 92 | 5:58 | Agent hotkeys | Agents page rows: "Add Alias", "Record Hotkey"; the recorder popover | Partial | Per-command hotkeys exist (Settings → Commands); not checked for AI commands |
| 93 | 6:00 | Personal profile | "Profile" sheet: "Context you want available in all conversations…", a large text area, "Last updated", "Save Profile" | Missing | |
| 94 | 6:03 | Memory | "remember I like sushi" → "Update Memory" tool step, chat titled "Sushi Preference Remembered" | Missing | |

### Image text, QR codes & AI skills (6:07)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 95 | 6:07 | OCR in clipboard | ⌘K on a screenshot entry: Copy Text from Image ⌥⌘C, Copy Text from QR Code; the OCR'd text replaces the preview | Partial | Clipboard image OCR is used for search (SCOPE §11); no "Copy Text from Image" action |
| 96 | 6:11 | QR decoding | "Copy Text from QR Code" → toast "Copied QR code to clipboard" | Missing | |
| 97 | 6:15 | AI skills | Settings → AI → Skills (see c): "Skill Folders" (`~/.config/raycast/skills`, `~/.claude/skills`, `~/.config/agents/skills`, `~/.agents/skills`, …) and "Available Skills" | Missing | |
| 98 | 6:19 | AI extensions | `@ter` in the chat input → "AI Extensions: Terminal" plus a Files section | Partial | MCP tools exist; no @-mention picker |
| 99 | 6:21 | Auto-load skills and tools | "generate an image of a cat under today's weather in paris" → "Load Extensions 2", "Get Weather 3", then image generation | Partial | MCP tool loop, up to 8 rounds (SCOPE Wox pass) |

### Screen awareness (6:28)

| # | t | Feature | UI | BP | Note |
|---|---|---|---|---|---|
| 100 | 6:28 | Share the screen with AI | "Send Focused Window to AI" (its own hotkey pills next to the title), "Send Screen to AI", "Send Selected Text to AI"; the chat input shows a thumbnail chip of the window | Missing | |
| 101 | 6:34 | Share a screen area | "Send Screen Area to AI": crosshair selection, 3-sweater crop as a chip, answer streams | Missing | |
| 102 | 6:41 | Confetti | Full-screen confetti | Have | `Celebration.swift` |

**Tally (100 rows; #80–82 counted as one):** Have 22, Partial 26, Missing 37 (this includes extension-only items such as GIFs, Hermes and OpenClaw), ORA 13 (counting Notes), out of scope 2.

---

## b. Launcher UI and feel anatomy (Mac build)

### Geometry (1080p measurements; pt assumes a 750 pt wide window)

| Element | Measured | ≈ pt | BP today (`Palette.swift`, `Views.swift`) |
|---|---|---|---|
| Window | 1314×832 px; aspect 1.58 | 750×475 | 760×480 |
| Corner radius | ~35 px | ~20 | 14 (`PanelChrome.mask(radius: 14)`) |
| Border | 1 px light hairline all round; soft drop shadow | — | Two-tone hairline (Wox pass) |
| Search bar | Top to the first section header: ~104 px. **No divider** under it | ~59 tall | `fieldHeight` 58 |
| Search text | Cap height ~22 px; placeholder "Search for apps and commands…" in grey | ~18 regular | 20 |
| Search-bar right side | "Quick AI ⇥": grey label plus an outlined keycap. Pushed views show an accessory dropdown there instead ("☰ All Types ⌄", borderless) | — | Mode chip |
| Leading glyph | Raycast logo in root; `‹` back chevron in pushed views | — | — |
| Section header | "Results", "Files", "Suggestions", "Commands", "Use '…' with… ⚙"; grey, medium weight, cap ~14 px | ~12 | 11 semibold |
| Row height | 66.7 px pitch, no gaps | ~38 | 40 |
| Icon | ~39 px, full-colour app icons, rounded-square extension icons | ~22 | glyph 20 |
| Text inset | Icon at 27 px from the window edge; 21 px icon→title gap | 15 / 12 | 14 |
| Title | White, regular/medium, cap ~18 px | ~14–15 | 14 |
| Subtitle | **Same size as the title**, grey, about 12 px after the title on the same line | ~14–15 | 12 |
| Accessory | Right-aligned grey type word ("Application", "Command", "AI Command", "Quicklink"), same size; optional glyph before it (e.g. a Finder-selection icon) | — | Pills (CPU/mem, keycaps) |
| Inline pills | Alias (`bc`, `op`, `arc`) and hotkey (`Alt X`, `⇧ ⇧`, `F5`) chips straight after the title, small rounded outlines | — | — |
| Selection | Rounded fill #232323 on a #111–#151515 background, ~12 px (~7 pt) radius, inset ~13 px (~7 pt) from both edges; no accent colour, no left bar | — | — |
| Footer, right | **Floating pill**, not a bar: "Open Application ↵ · Actions ⌘ K", ~62 px (~35 pt) tall, #2a2a2a with a hairline, inset ~7 pt from the bottom-right, concentric with the corner. Primary label white; "Actions" grey; each key its own outlined keycap | ~35 tall | Full-width 34 pt footer with keycap hints |
| Footer, left | Root: a ~35 pt circular button with a `≡` glyph. Pushed views: a pill with the command's icon and name ("Search Files", "Clipboard History", "Switch Display Preset"). Also where toasts appear | — | — |
| List under the footer | The list runs to the bottom of the window **under** the pills, and the last row fades out (gradient mask, ~1 row) | — | List stops at the footer |
| Detail split | Files: list 38% / preview 62%, with a 1 px vertical divider. The preview is a rounded card (content) over a "Metadata" table: grey label left, white value right, hairline separators | — | Preview pane exists |
| Inline answer card | Calculator, date, time zone, translation, colour: a lighter rounded card at the top in a "Calculator"/"Translate"/"Color" section. Two halves (input left, answer right) with a "→" between and a small pill under each ("Expression"/"Result", "English"/"French", dates, "HEX"/a swatch) | — | Answer rows |
| Empty root | "Suggestions" (5 frecent items), then "Commands" (8+). A "Calendar Events" section goes on top when a meeting is near | — | Date/time glance, recents, commands, next meeting |

### Colour, material and typography

- **Background:** #111111–#151515 over a dark backdrop. Over a bright wallpaper the same spot reads #2b2b2b (`full/F006` at x 1590), and Photos' red bleeds through as a blur in `full/F276`. So it's a heavy blur under a dark tint of roughly 85–90%: translucent, but legible.
- **Monochrome UI:** colour comes only from icons. The settings toggles are blue.
- **Separators:** hairlines only in detail metadata, the ⌘K group breaks and the list/preview divider. None between rows, and none under the search bar.
- **Typography:** system sans (SF Pro), regular titles, medium section headers; mono for text previews. No bold in rows.
- **Windows build** (`full/F026`): a different, v1-like chrome: smaller (~8 px) corner radius, a hairline under the search bar, a full-width footer bar with the command icon and name at the left and "Paste ↵ · Actions Ctrl K" at the right, an outlined dropdown box. Use it as a reference for BP's Windows shell, not the Mac one.

### Action panel (⌘K)

- Anchored at the bottom right, ~46% of the window's width, in place of the footer pill. Lighter fill, ~12 pt radius.
- Header: the item's name in grey ("Slack", or a truncated clipboard preview).
- Rows: an outline SF-style icon, the title, and its shortcut as separate outlined keycaps on the right.
- Groups are split by a hairline. "Search for actions…" is at the **bottom**, and the caret moves there.
- Submenus such as "Configure Command" open as their own small panel with a header.
- Frames: `full/F220`, `dense/g_actionpanel/d017`.

### Motion (what the frames show)

| Moment | Observation | Evidence |
|---|---|---|
| Typing in root | The list is replaced **between two consecutive frames** at 10 fps (`f` → `fi` → `fig` → `figma`): no fade, no row slide, no stagger. Now and then the query text updates one frame before the list | `sheets/dense_a_open_type_1.jpg` |
| Answer card appearing | The calculator card pops in or out with the parse state (`25.9×` keeps showing 25,9; `diff new york pari` drops the card for one keystroke, then `paris` brings it back). The rows below jump; nothing animates | `sheets/dense_e_calc_1.jpg`, `sheets/dense_h_over_photos_1.jpg` (the tz rows, despite the name) |
| Window height | **Fixed.** It never resizes to fit: a single Notion result (`f337`), fallbacks only (`f134`, `5km in`), "No Results" (`dense/c_push_files/d013`) and the AI chat all fill the same 750×475 frame | as listed |
| Push (root → Search Files) | A hard cut inside one 24 fps frame. The preview pane fills one frame after the list | `sheets/native24_root_to_files.jpg` |
| Async results | Content search shows a centred "No Results" (magnifier icon, label; footer "Index Files ↵") for ~0.5–0.8 s, then results: a visible flash, and no progress bar under the search field in any frame | `sheets/native24_push_files.jpg` |
| ⌘K open | The footer pill fades out as the panel fades in, about **2 frames (~40–80 ms)** at 24 fps; maybe a 1–2 px rise. The list behind isn't dimmed | `sheets/native24_actionpanel.jpg` |
| Popovers (alias, hotkey, rename) | Small rounded popovers inside the window, above the footer, with their own mini footer ("Clear Esc / Save ↵") | `f090`, `f147`, `f031` |
| AI streaming | A "Thinking: …" line with a bulb icon becomes "Thought: …"; text arrives in sentence-sized chunks; "Paste Response" appears once it's done | `sheets/dense_d_quickai_2.jpg` |
| Toasts / status | In the bottom-left pill: "Conversion in progress…" (spinner) → "Converted 1 image" (✓), "Copied QR code to clipboard". Windows build: the whole footer tints green ("Pinned entry", "Entry saved") | `f282`, `f283`, `f375`, `f028` |
| HUDs after close | A dark pill at the bottom centre of the screen with an icon ("Display Preset Loaded", "Uninstalled GarageBand", "Quick fixed") | `f277`, `f244`, `f239` |
| Window open/close | **Not observable**: every appearance is an edit cut | — |

---

## c. Settings window anatomy

Mac frames: `full/F227` (Auto Quit), `full/F377` (Skills), `full/F086` (Keyboard → Hyper Key), `full/F322` (Cloud Sync dialog), `f174`–`f177` (Calendar). Windows frames: `full/F360` (Agents), `full/F296` (Translator), `f293` (New Translate Command sheet), `f356` (New Agent), `f362` (Profile).

**Window:**
- Dark, ~20 pt corner radius, with the same hairline as the launcher.
- The Mac build has traffic lights inside the sidebar panel. The Windows build has a "Settings" title and min/close buttons.

**Sidebar**, a darker inset rounded panel on the left at ~25% of the width:
1. A "🔍 Search settings…" pill field at the top.
2. An account row: round avatar, name, grey "Account".
3. Core groups, each with a small greyscale glyph tile: General, Launcher, Shortcuts, Keyboard, Cloud Sync, Advanced, Organizations, About.
4. A gap of about one row.
5. One entry per extension, with its full-colour app-style icon: AI, Apple Shortcuts, Applications, Browser, Calculator, Calendar, Clipboard History, Contacts, Developer, … (scrolls). Internal builds add blue-tinted entries ("Internal", "Raycast Note") in `F086`.

The selected row is a rounded fill like the launcher's.

**Right pane:**
- **Toolbar:** a segmented `‹ ›` back/forward pill at the top left. A circular "+" at the top right on pages that add items (Auto Quit, Agents).
- **Hero:** a ~64 pt centred icon, then a large bold title (~26 pt, "Auto Quit", "Skills", "Agents", "Cloud Sync"), then a 1–2 line centred grey description ("Automatically quit apps shortly after you stop using them.").
- **Cards:** rounded grouped containers (slightly lighter than the pane, no visible border). A section title outside the card ("Commands", "Custom Commands", "Available Skills") or inside it as a header ("Skill Folders" plus a grey subtitle and a "+" at the card's top right).
- **Rows:**
  - Title, optionally a grey subtitle (1–2 lines), with the control on the right.
  - Popups show a plain value plus a small chevron ("Emacs (^B, ^F, ^P, ^N) ⌄", "3 minutes ⌄" with a clock icon). They open as a menu with a "Search…" field at the top and a grey "Default" tag on the default option.
  - Blue switch toggles; checkboxes for sub-options ("Confirm before joining", "Only show events with meetings").
  - Hairline separators between rows inside a card.
  - Long subtitles are cut off with a bold white "Show more" link inline.
- **Per-extension command list** (Translator, Agents):
  - Each row: icon, name (with `›` if it opens), an "Add Alias" placeholder field, a "Record Hotkey" field, then an enable checkbox or a `…` menu.
  - "Create Command ›" is a row of its own.
  - Recording opens a popover: large keycaps in the middle, then a footer row with the command's icon and name and "Close Esc".
- **List pages** (Auto Quit):
  - A default row ("Default Auto Quit Duration · 🕒 3 minutes ⌄").
  - Item rows: app icon, name, a per-item popup, and "−" to remove.
- **Skills page:**
  - "Skill Folders" card with folder-icon rows for the paths in #97.
  - "Available Skills": a name, a 2-line grey description with "Show more", and `…` per row.
- **Sheets and dialogs:**
  - Forms (New Agent, Profile, New Translate Command) open as a centred rounded sheet over the dimmed page. Labelled rows, a text area, and a footer "Cancel" plus a primary button with a keycap ("Save Agent ⌘↵", "Create Command ⌃↵").
  - Confirmation dialogs: a small icon, a bold title, grey body text, and two equal-width buttons (Enable / Cancel).
- **Cloud Sync page:** a beta notice card with an underlined link, then two columns of checklists, "Content" and "General Settings", each item with an icon and a checkbox.

**BP today:** a SwiftUI sidebar with General, Commands & Hotkeys, Raycast Extensions, Clipboard History, Snippets, Quicklinks, Keywords, AI, Import, Privacy & Permissions, About (`SettingsWindow.swift:15-30`). The gap to Raycast's is mostly presentation: the hero header, cards, inline alias/hotkey fields per command, search at the top of the sidebar, and per-extension entries.

---

## d. Top missing features, ranked

Excludes the ORA items (dictation, focus, typing practice, screen recording, screenshots/annotation, camera, notes). Effort: S ≤ 2 days, M ≈ 1 week, L > 2 weeks.

| Rank | Feature | Why | Effort |
|---|---|---|---|
| 1 | **Hyper key** (Caps Lock → ⌃⌥⇧⌘, quick press still toggles Caps Lock) | You asked for it; unlocks one-key-chord hotkeys for everything. Needs an event tap or `hidutil` remap plus Input Monitoring | M |
| 2 | **Double-tap modifiers and single-key hotkeys** (⇧⇧, ⌥⌥, bare keys while in a mode) | You asked for it; Carbon can't do it, so it needs a `flagsChanged` event tap. Bare F-keys already work (`ShortcutRecorder.swift:86`) | M |
| 3 | **OCR "Copy Text from Image"** for selected images, Finder files and clipboard images | Vision OCR already runs in `ClipboardHistory.swift`; this is an action, not a new engine | S |
| 4 | **QR decoding** (same action set; `VNDetectBarcodesRequest`; also a screen-area variant) | You asked for it; trivial next to #3 | S |
| 5 | **Screen awareness**: send the focused window, a screen area or the whole screen to AI as an image chip | You asked for it; ScreenCaptureKit plus image input for providers that support it (Anthropic, OpenAI-compatible, Ollama vision). Apple's on-device model can't take images | M |
| 6 | **AI skills folders** (`SKILL.md` in `~/.claude/skills` etc.; list, enable, load on demand) | You asked for it; mostly file scanning, plus injecting the skill when the model asks or a heuristic matches | M |
| 7 | **Custom AI agents** (name, icon, instructions, model, allowed MCP tools/skills) with an alias and hotkey each | You asked for it; extends the existing editable AI commands | M |
| 8 | **Quicklinks to files, folders and app deep links**, with "Open With" and a file picker | You asked for it; `Quicklink` is only `{name,url,keyword}` today | S |
| 9 | **Tags for snippets and quicklinks**, plus a tag filter dropdown | You asked for it; a schema field and a dropdown | S |
| 10 | **Calculator history and date math** (`days until 25 dec`, `monday + 3 weeks`, `25% off 399`) | You asked for it; date parsing in `core/src/calc.rs` (`jiff` is already planned), plus a history list | M |
| 11 | **Time-zone difference** (`diff new york paris`, `3pm paris in tokyo`), shown as an answer card | You asked for it; `WorldClock.swift` already resolves cities | S |
| 12 | **Translation**: an inline `x in french` card and a two-pane translator view | You asked for it; Apple's Translation framework (on-device) or the AI provider; reuses the answer card | M |
| 13 | **Colour picker and conversion**: `NSColorSampler` pick, plus typed `#hex`/`rgb()` → card with "Copy as" formats | You asked for it; the extension's picker fails without its Swift module | S |
| 14 | **Quit All Apps / Except Frontmost** | You asked for it; already on SCOPE §11's list | S |
| 15 | **Uninstall apps** (app plus related `~/Library` files, checklist, sizes, move to Trash) | You asked for it; matching by bundle ID, never permanently deleted | M |
| 16 | **Screenshot search by content** (watch the screenshot folder, OCR it, grid view with dates) | You asked for it; reuses #3, plus a small index | M |
| 17 | **Notion pages** (search recent and all pages, open in the app) | You asked for it; try the Notion extension with an integration token first, or a native API call with a token | S–M |
| 18 | **Display resolution presets** (save the current modes, switch, HUD) | You asked for it; `CGConfigureDisplayWithDisplayMode` | M |
| 19 | **Font search** (local fonts in a grid of their own glyphs; copy name, open in Font Book) | You asked for it; `NSFontManager`. Google Fonts could come from an extension | S |
| 20 | **Image conversion** (Finder selection → PNG/JPEG/HEIC/WebP, resize) | You asked for it; ImageIO/`sips`, status in the bottom-left pill | S |
| 21 | **Pin menu items** and front-app commands on top ("commands for specific apps") | You asked for it; `m` exists, so this adds pinning per bundle ID and a "Pinned" section when that app is in front | S |
| 22 | **Menu-bar quick access** for built-ins (Caffeinate, clipboard, next meeting) | You asked for it; the NSStatusItem plumbing exists for extensions (`ExtensionMenuBar.swift`) | S |
| 23 | **Pinned favourites in app command search** | You asked for it. Favourites on the empty search exist (⌘⇧F); missing is a pinned section inside a mode or extension search (Raycast's #90 pattern) | S |
| 24 | File search by **content** and **path browsing** (`/Users/…/` lists children; ⇥ completes) | Small, high daily value; `kMDItemTextContent` query plus a directory lister | S |
| 25 | Clipboard: rename and edit entries | Small polish | S |
| 26 | Auto Quit idle apps (per app, with a duration) | Nice to have; an NSWorkspace activation timer | S |
| 27 | AI profile and memory (a profile text plus a "remember" tool storing local facts) | Personalisation for AI; private, local file | S |
| 28 | More window layouts (thirds, quarters, sixths, center variants) and custom positions | Parity with "58 layouts"; BetterModifiers covers the core ones | S |
| 29 | Emoji search with AI (semantic query → emoji) | Nice to have | S |

---

## e. Frames to open

**Launcher anatomy (b):**
- `full/F006.jpg`: "figma" typed: sections, rows, selection, footer pills, the bottom fade.
- `full/F008.jpg`: empty root: Suggestions/Commands, the `≡` button, placeholder.
- `full/F013.jpg`: pushed Search Files: list/preview split, metadata table, navigation-title pill.
- `full/F220.jpg`: ⌘K panel up close (keycaps, separator, bottom search).
- `dense/g_actionpanel/d016.jpg` → `d017.jpg`: before and after ⌘K at window scale.
- `full/F276.jpg`: the launcher over Photos at full-screen scale (translucency, proportions).
- `f130.jpg`, `f136.jpg`, `f271.jpg`, `f300.jpg`, `f315.jpg`: answer cards (math, date, tz, translate, colour).
- `full/F026.jpg`: Windows-build chrome for contrast (full-width footer, Ctrl keycaps).
- `dense/c_push_files/d013.jpg`: "No Results" empty state in the fixed-height window.

**Transitions:**
- `sheets/dense_a_open_type_1.jpg` (typing), `sheets/dense_e_calc_1.jpg` (card pop-in), `sheets/native24_root_to_files.jpg` (push), `sheets/native24_actionpanel.jpg` (⌘K crossfade), `sheets/native24_push_files.jpg` (async flash), `sheets/dense_d_quickai_2.jpg` (AI streaming).

**Settings (c):**
- `full/F227.jpg` (Auto Quit: sidebar, hero, cards, popup with search), `full/F377.jpg` (Skills: card + add, `…`, Show more), `full/F086.jpg` (Keyboard rows, toggles, Hyper Key), `full/F360.jpg` (Agents: alias/hotkey fields, recorder popover), `full/F296.jpg` (Commands / Custom Commands cards), `full/F322.jpg` (confirmation dialog, checklist columns), `f356.jpg` (New Agent sheet), `f362.jpg` (Profile sheet), `f175.jpg` (Calendar settings rows).
