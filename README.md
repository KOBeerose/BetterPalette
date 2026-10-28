# BetterPalette

A private, native, fast keyboard launcher for macOS (Windows later). It's a Rust core (`core/`) with an AppKit shell (`macos/`). The plan, decisions and research are in [SCOPE.md](SCOPE.md), and the measured prototype is in `spike/`.

```bash
INSTALL=1 bash scripts/build-macos.sh   # build, sign (KobeTools Dev), install to ~/Applications, launch
```

**Manual:** the user manual's source is in [docs/manual/](docs/manual/index.md), one folder per sidebar section, with screenshots in `docs/manual/images/<page>/` and the site's CSS and JS in `docs/theme/`. Build it with `bash scripts/build-docs.sh`, then open `docs/site/index.html` (no server needed).

**Install a build:** `curl -fsSL https://betterpalette.kobeerose.workers.dev/install.sh | bash` on a Mac, `irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex` in PowerShell on Windows. **Releasing one:** bump `VERSION` (both apps read it), then `powershell -File windowselease.ps1` on the PC or `bash scripts/release-macos.sh` on the Mac, then `bash scripts/publish-release.sh windows|mac`, which uploads the zip and its manifest to the site's R2 bucket (no site deploy needed). A published version is never replaced.

**Website:** a landing page in `site/landing/` (with a live, typeable palette) plus the manual under `/manual/`. `bash scripts/build-site.sh` builds both into `site/dist/`; `bash scripts/deploy-site.sh` deploys them to Cloudflare (`bash scripts/deploy-site.sh login` once per machine), with a small Worker (`site/src/index.js`) that streams the builds from R2 and serves the install scripts (`site/landing/install.ps1`, `install.sh`). No cookies or analytics, and a CSP that keeps every request on the site's own origin.

## Using it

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
- **Plan and status:** [ROADMAP.md](ROADMAP.md) (what's next) and [SCOPE.md](SCOPE.md) (why and how).

## Raycast extensions (early, M3a/M3b)

Extensions are built from source: from a pinned checkout of [raycast/extensions](https://github.com/raycast/extensions), or from its source at the commit Raycast's store lists when you install from **Settings → Raycast Extensions → Browse Store** (files hash-checked, capabilities shown before you confirm). Raycast's prebuilt bundles are never used. They run on Vicinae's unmodified runtime (`vendor/vicinae-runtime/`) under a pinned Node, with our own additions preloaded next to it (`macos/Sources/Extensions/bp-overlay.js`: AI, menu-bar commands, toast actions, Finder selection, our OAuth redirect).

**Installing one:**

```bash
bash scripts/fetch-examples.sh            # once: the sparse raycast/extensions checkout in .examples/
bash scripts/install-extension.sh svgl    # or: … <name> --from <your raycast/extensions fork>/extensions
```

The installer does the following:
- Fetches its own pinned toolchain the first time, into `~/Library/Application Support/BetterPalette/`: Node v22.23.1 (sha256-checked) and esbuild 0.25.9. Your own `node` and `npm` are never used.
- Copies the source to a temp folder. Files a sparse checkout leaves out (`package-lock.json`, `assets/`, data files) are read from the pinned commit.
- Runs `npm ci --ignore-scripts`, then esbuilds each command. Raycast's native `swift:`/`rust:` modules aren't built, so only the commands that need them fail.
- Installs the result to `~/Library/Application Support/BetterPalette/extensions/<name>/`.
- Records the source commit and bundle sha256s in `extensions.lock.json`.
- **Prints a capability summary** from a static scan of the source: child processes, files, home folder, network, AppleScript, native code and so on. Read it before you run the extension.

Its commands then show up in root search, subtitled with the extension's name. Reload, or relaunch, if the palette is already open.

**Installed and checked** (from `raycast/extensions@29c078c4`; the compatibility table is in [SCOPE.md](SCOPE.md), "M3b"):
svgl, Hacker News, Lorem Ipsum, Color Picker, Unicode Symbols, Emoji Kitchen, tldr, Cheatsheets, World Clock, HTTP Status Codes, Timezone Converter, Kaomoji Search, Wikipedia, Currency Exchange, Google Search, JSON Format, Change Case, My IP, Weather, Word Count and Notion (paste an internal integration secret on first run).

```bash
for e in hacker-news lorem-ipsum color-picker unicode-symbols emoji-kitchen tldr cheatsheets world-clock \
         http-status-codes timezone-converter kaomoji-search wikipedia currency-exchange \
         google-search json-format change-case myip weather word-count; do
  bash scripts/install-extension.sh $e
done
```

**Inside an extension:**
- Typing filters the list, or goes to the extension if it does its own search.
- ↵ and ⌘↵ run the first two actions.
- ⌘K lists all of them, and each action's own shortcut works. A submenu (›) opens its actions as a list you can filter.
- ⇥ / ⇧⇥ change the search-bar dropdown.
- **Grids** are drawn as tiles; the arrow keys move in both directions.
- **Details** show the markdown with its metadata: under it in a list's side pane, in a column on the right in a full Detail view.
- **Forms**: each field is a row. ↵ edits the selected field in the search bar (a password field gets a secure field), toggles a checkbox or opens a dropdown's options. Typing on a text row starts editing it, space toggles a checkbox, ⇥ moves to the next field. ⌘↵ submits.
- Esc or ⌫ on an empty field goes back one view, then leaves the extension.

**Preferences:**
- A command whose required preferences have no value opens a preferences form instead: set each field, then ⌘↵ saves and starts the command.
- **⌘K → Configure Extension** (⌘⇧,) opens the same form in any running command, and saving restarts it with the new values. From root search, it's ⌘↵ on the command (or ⌘K → Configure Extension). Extensions that call `openExtensionPreferences()` land there too.
- Values are saved to `extensions/<name>/preferences.json`, readable only by you (0600). Passwords and API keys are stored there too, **never in the Keychain**. They're never backed up, and the sandbox stops other extensions from reading them.
- Commands with required arguments (Wikipedia's Open Page) ask for them the same way.

**Selected text, AI, menu bar, sign-in:**
- **Selected text** (`getSelectedText`): the selection in the app you opened the palette from, through Accessibility first, then a ⌘C round trip that puts your clipboard back and stays out of clipboard history. **Finder selection** (`getSelectedFinderItems`) asks Finder when it was that app; macOS asks once whether BetterPalette may control Finder.
- **AI** (`AI.ask`, `useAI`): answered by the provider in Settings → AI (Apple Intelligence on-device, Ollama, OpenAI-compatible or Anthropic), streamed. The extension's model choice is ignored. With AI off, the extension shows "No AI provider is set up…".
- **Menu-bar commands**: ↵ on one in root search (or ⌘K → **Activate Menu Bar Command**) puts it in the menu bar, and it comes back at every launch; ⌘K → Deactivate, or Deactivate in its own menu, removes it. It refreshes on its manifest `interval` and when you open its menu. Commands that refresh more often than every 5 minutes keep their Node process (about 100 MB) between refreshes.
- **Toast actions** (a toast's primary and secondary action, e.g. "Report Error", "Retry") appear in ⌘K with their shortcuts while the toast is current.
- **OAuth**: the redirect is `betterpalette://oauth?package_name=Extension`; register that with the provider. Sign-in opens your browser, the code comes back through that link, and the tokens are saved in `extensions/<name>/oauth.json` (0600, never the Keychain). Extensions that sign in through Raycast's own OAuth proxy (`*.oauth.raycast.com`: GitHub, Linear, Slack…) are refused: give them a personal access token in Configure Extension instead. The installer warns about those.

**Where things are:**
- Storage: `extensions/<name>/storage.json`.
- Preferences: `extensions/<name>/preferences.json`.
- OAuth tokens: `extensions/<name>/oauth.json`; active menu-bar commands and stored dropdowns: `extensions/<name>/state.json`.
- Logs: `~/Library/Logs/BetterPalette/extensions.log`.

**Headless check:** `BetterPalette --ext-test <extension>/<command> out.json` loads the command and waits for the full render. It reports the view (list, grid, detail or form, with items, detail text and fields), then runs the first item's first action and reports what it did. Clipboard writes, opens, HUDs and alerts are captured, never performed, and your real clipboard, preferences and extension data are never touched.
- svgl/index gets a deeper check: filtering, the dropdown, an action that copies, and push/pop.
- Menu-bar commands report the NSMenu their tree becomes, reload in the same process, then stop and click an item (the command runs again and the item's action fires), and check Activate/Deactivate.
- `--ext-test @selftest` runs a built-in test extension through the real runtime: OAuth PKCE (state, verifier, our redirect URI, the redirect, token storage, Raycast's proxy refused), toast actions, AI streaming, selection, Finder selection and cross-extension `launchCommand`.
- Options: `--ext-query <text>`, `--ext-action <n>`, `--ext-delay <s>`, `--ext-timeout <s>`, `--ext-args <json>`, `--ext-prefs <json>`, `--ext-storage <json>` (LocalStorage to start with), `--ext-form <json>` (fill a Form and submit it), `--ext-prefs-form` (fill and save the preferences form, then check the file), `--ext-toast-action`, `--ext-menu-click <title>`.
- Stubs instead of your real selection and AI: `BP_TEST_SELECTION=<text>`, `BP_TEST_FINDER_SELECTION=<paths, one per line>`, `BP_AI_PROVIDER=apple` (real on-device calls) or `BP_AI_MOCK=<OpenAI-compatible URL>`. Without them, selection and AI fail the way they do when unavailable.
- `--snapshot <dir> --snapshot-ext "tldr/search:tar>0 …"` also renders extension views to PNGs (`ext/cmd[:query][@row][>action]`).

**Not there yet:** native `swift:`/`rust:` modules, BrowserExtension, date pickers beyond typed dates, and file pickers. Extensions run in their own Node process with a scrubbed environment, under the OS sandbox described in SCOPE.md.

## Windows (M2, early)

The Windows shell is in `windows/`: WPF on .NET 8 over the same Rust core, with no NuGet packages. It covers apps (Start Menu, App Paths and Store apps), Windows Settings pages, bangs, the calculator, units and currency, quicklinks, emoji, system commands and encrypted clipboard history. The keys are the Mac's with Ctrl for ⌘: Ctrl+Space, then Ctrl+Space again for the clipboard, Ctrl+K and Ctrl+1–9.

**It has only been compiled, on this Mac; it has never run on Windows.** Build it on the PC with:

```powershell
.\windows\build.ps1 -Bangs $HOME\Coding\bang\public -Install   # or from MSYS2: powershell.exe -File windows/build.ps1 …
```

Prerequisites, what's implemented and the test checklist are in [windows/README.md](windows/README.md).
