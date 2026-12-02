# BetterPalette on the Mac: using it

The Mac app's features, keys and modes, as the README used to list them. The user manual in [`docs/manual/`](../docs/manual/index.md) is the friendlier version; this is the terse reference.


**Opening it:** ⌃⌥Space opens the palette (or double-tap a modifier: Settings → General; any hotkey can also be a double-tap like ⌘ ⌘, a lone right-hand tap like Right⌘, or a left/right chord like Right⌥ Space, and Settings flags hotkeys that clash). ⌃⌥V opens clipboard history; pressing the palette hotkey twice does too. Settings: ⌘, or the menu-bar icon. The menu bar also has the next meeting, recent copies and Caffeinate.

**The palette:** Raycast 2 style. Results swap instantly as you type, with answer cards for calculations and conversions. Palette size (Compact / Comfortable / Large), close-on-click-outside, Esc behaviour and "reopen with what you last typed" are in Settings → General → Palette.

### What you can type

| Type | You get |
|---|---|
| An app name, a System Settings pane (`wifi`) or an option inside one (`inline predictive text`) | The app or pane, with CPU and memory pills for running apps |
| `!yt lofi`, `lofi yt!` | A bang search (13k bangs, offline) |
| `2*(3+4)`, `15% of 80`, `25% off 399`, `399 + 13%` | Calculator and discount cards |
| `100 usd`, `$20 to eur`, `5 km to mi`, `72 f to c` | Currency (ECB rates, default CAD) and units |
| `days until 25 dec`, `days since 1 jan`, `friday + 10 days`, `in 45 days`, `3 weeks ago` | Date maths |
| `workdays until 25 dec`, `business days between 1 mar and 30 jun`, `today + 10 workdays` | Workdays (Monday to Friday) |
| `time in tokyo`, `3pm paris in tokyo`, `paris vs tokyo`, `diff new york paris` | Time-zone cards |
| `#ff8800`, `rgb(255 136 0)`, `hsl(32, 100%, 50%)` | Colour formats to copy (HEX, RGB, HSL, SwiftUI, AppKit, CSS) |
| `hello in french`, `translate merci to english` | Translation (on-device on macOS 26, else your AI provider) |
| `google.com`, `ddg <text>`, a quicklink keyword | URLs and quicklinks (web, app deep links, files, folders) |
| `~/Projects/`, `/Applications` | Browses that folder; ⇥ steps in |
| A file name, three letters or more | Up to five files under "Files" (Spotlight, a moment later; typing never waits). The empty search lists Recent Files |
| A mode keyword plus a space: `cb `, `e `, `logo `, `f `, `sn `, `ai ` | Jumps into that mode |
| Anything, then ⇥ | Opens the selected result, as ↵ does (`ai` ⇥ is Ask AI). The fallbacks at the bottom (Search Files, Ask AI, web, quicklinks) are yours to pick and order in Settings → General |

### Keys

| Key | Action |
|---|---|
| ↵ / ⌘↵ / ⇧↵ | Main, second and third action |
| ⌘K or right-click | All actions. Type to filter, ⌃N/⌃P or ⌃J/⌃K to move; each action's own shortcut works from the list too |
| ⌘Y | Quick Look the selected file or clipboard item (the real one; it follows the selection) |
| ⌘Esc | Back to root search from any mode |
| ⌘M | Native context menu: Open With, Show in Finder, Share, Move to Trash… |
| Hold ⌘ | Shows ⌘1–9 on the visible rows; ⌘1–9 runs one |
| ↑ on an empty search | Past searches |
| ⇥ / ⇧⇥ | Enter a mode or open the selected result / put the selected title in the search |
| ⌥↑ / ⌥↓ | Previous or next section |
| Esc | Clears the text and leaves the mode in one press; on an empty search, closes (or "Esc closes at once" in Settings) |
| Drag a row out / drop files in | Drags the app or file out / acts on dropped files |

Type `keyboard shortcuts` in the palette for the full list.

**On a result (⌘K):**
- "Pin to “query”", "Set Alias…", "Set Hotkey…", "Reset Ranking", "Add to Favorites" (⌘⇧F; ⌥⌘↑/↓ reorders them), "Copy Deeplink", "Disable Command" (⇧⌘D; Settings → Commands & Hotkeys enables it again).
- On answers: "Copy Question and Answer" (⇧⌘C): `2*(3+4) = 14`.
- On apps: Show Info (⌘I), Show Package Contents, Quit (⌘Q), Hide (⌘H), Force Quit, Uninstall… (the app and its `~/Library` leftovers go to the Trash), Hide from Search.
- On images: Copy Text (OCR), Scan QR Code, Convert to PNG/JPEG/HEIC/TIFF, Resize to 50%.

### Modes and commands

- **Clipboard History.** Encrypted, with OCR for images (when idle, or off) and the formatting (HTML, RTF) text was copied with.
  - Filter bar (⇥ / ⌘T) with an Email filter, "Information" table, favicons on links.
  - Paste to <app> ↵, Copy ⌘↵ (or the other way round: Primary action), Plain text ⇧↵, Rich Text ⌘⇧V, Open Link ⌘O, Edit… ⌘E, Pin ⌘P, Delete ⌘D, Save as Quicklink on links.
  - Keep items for 1–365 days, or forever (a managed limit still wins).
- **Quicklinks** with several arguments (defaults, options), their own emoji or image icon, **Create Quicklink from Browser Tab** (Safari, Chrome, Arc, Edge, Brave, Firefox) and Save as Quicklink (⌘S) on a typed address.
- **Import & Export.** Raycast (quicklinks, snippets, aliases, hotkeys), Wox, Alfred, Maccy, Text Replacements; snippets, quicklinks or every setting exported as JSON with no secrets, imported on another Mac or on Windows without duplicates.
- **Emoji** (pinned, your own keywords, default and per-emoji skin tones, Paste and Keep Open, Copy Code Point), **Brand Icons** (simple-icons, a grid of logo tiles), **Snippets** (with tags, ⇥ filters).
- **Files.** Name or Contents (⇥ switches), with a Quick Look preview.
- **Fonts.** Each family drawn in its own font.
- **Screenshots.** A grid of thumbnails, searchable by the text in them (OCR runs in the background and stays in memory), with `name:` `text:` `date:` filters and extra folders; Paste Latest Screenshot.
- **Menu Items of the front app.** Pin items with ⌘⇧P; pinned items also appear on the empty search while that app is in front.
- **Running Apps, My Schedule** (join meetings from 20+ providers, create events typed in plain words, invitations marked, Copy Availability; calendars chosen in Settings → Calendar), **Calculator History, Display Resolution**.
- **Copy Text from Screen** (OCR), **Scan QR Code on Screen**, plus the same two for the clipboard image.
- **Pick Color, Caffeinate, Quit All Applications, Quit All Except Frontmost**, and system commands such as Lock, Sleep, volume, media keys and Show Desktop. **Switch Windows** (`win`) searches every window of every app.
- **Search Selection.** Give it a hotkey. Selected text becomes the search; Finder files become results.

### AI

Settings → AI. Pick Apple Intelligence (on-device), Ollama (local), OpenAI-compatible or Anthropic.
- **Ask AI:** type `ai ` (or `ai` ⇥), or pick Ask AI at the bottom of any search. ⌘↵ copies the answer, ⇧↵ pastes it, ⌘N starts a new chat, ⌘R asks again, ⌘⇧C copies a code block.
- **Saved chats:** "AI Chats" or ⌘H in a chat: search, open, rename (⌘R), pin (⌘P), delete (⌃X). Owner-only files in `ai-chats/`, never in settings backups; the same files as Windows.
- **Models and providers:** ⌘M in a chat picks the model: more models of your provider, Apple Intelligence, and other providers with their own address, models and key (`model@Name` in agents and AI commands). Settings → AI → Check sends one tiny request.
- **AI commands** on selected text, such as fixing spelling or translating: `{argument}`s asked first, a model per command, `{clipboard}`-only prompts need no selection, "Create AI Command" and "Save Question as AI Command…".
- **Translator:** "Translate" and "Translate Selection": on-device first, else your AI provider; ⇥ next language, ⌘L every language.
- **Agents:** each has its own instructions and model, and is a command with an alias or hotkey.
- **Skills:** SKILL.md folders such as `~/.claude/skills`, loaded on demand.
- **MCP servers:** stdio, imported from Claude Desktop, or remote (streamable HTTP with the HTTP+SSE fallback, headers, OAuth sign-in). Each tool call asks first: ↵ allow · ⌘↵ always · Esc deny. Env values, headers and tokens are kept in `secrets.json`.
- **Screen awareness:** "Ask AI About Screen Area / Front Window / Screen".
- **Personalization:** "About you", plus an opt-in memory ("remember that…").

Tools, skills, memory and images need Anthropic, OpenAI-compatible or Ollama, not Apple's on-device model.

### More

- **Script commands:** executable scripts with Raycast's `@raycast.*` headers in `~/Library/Application Support/BetterPalette/scripts` (or the folder set in Settings → Commands), plus any more folders added there; new and changed scripts show up on their own.
  - Modes: `silent` and `compact` show the last line in a HUD; `fullOutput` shows everything in the palette.
  - `argument1` asks for an argument first.
  - They run as you.
- **VMs and remote desktops:** hotkeys and snippet expansion pause while Parallels, VMware, UTM, Remote Desktop, Citrix, Screen Sharing and similar apps are in front. The list is in Settings → General.
- **Window commands** (Left Half, Maximize…) are off by default; BetterModifiers does tiling and the hyper key.
- **Self-test:** `~/Applications/BetterPalette.app/Contents/MacOS/BetterPalette --selftest out.json`. The full release checks are `bash scripts/test.sh`.
