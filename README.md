# BetterPalette

A private, native, fast keyboard launcher for macOS (Windows later). It's a Rust core (`core/`) with an AppKit shell (`macos/`). The plan, decisions and research are in [SCOPE.md](SCOPE.md), and the measured prototype is in `spike/`.

```bash
INSTALL=1 bash scripts/build-macos.sh   # build, sign (KobeTools Dev), install to ~/Applications, launch
```

## Using it

**Opening it:** ⌃⌥Space opens the palette. ⌃⌥V opens clipboard history. You can change both hotkeys in Settings (⌘, or the menu-bar icon).

**What you can type:**

| Type | You get |
|---|---|
| An app name | The app |
| A System Settings pane (`wifi`, `displays`) | That pane |
| `!yt lofi` or `lofi yt!` | A bang search (13k bangs, offline) |
| `2*(3+4)` | Calculator |
| `100 usd`, `$20`, `100 usd to eur` | Currency conversion (default CAD, ECB rates) |
| `5 km to mi`, `72 f to c`, `1 gb to mib` | Unit conversion |
| `google.com` | Opens it directly |
| `ddg <text>`, `google <text>` | Quicklinks |

**Keys in the palette:**

| Key | Action |
|---|---|
| ↵ | Main action |
| ⌘↵ | Second action |
| ⇧↵ | Third action |
| ⌘K | All actions |
| ⌘1–9 | Pick the nth result |
| ⌘A / ⌘C / ⌘X / ⌘V / ⌘Z | Edit the search text |
| Esc | Clear, then go back, then close |

**Modes** (from root search or the hotkey):
- **Clipboard History:** ⇥ cycles the type filter, ⌘P pins, ⌃X deletes.
- **Search Emoji**
- **Search SVG Logos**

**Empty search:** shows the date and time, your recent items and the built-in commands.

**Window commands** (Left Half, Maximize, and so on) are off by default. Turn them on in Settings → Features.

**Self-test:** `~/Applications/BetterPalette.app/Contents/MacOS/BetterPalette --selftest out.json` prints the top results for sample queries.

## Raycast extensions (early, M3a)

Extensions are built from source, from a pinned checkout of [raycast/extensions](https://github.com/raycast/extensions). They are never taken from Raycast's store. They run on Vicinae's unmodified runtime (`vendor/vicinae-runtime/`) under a pinned Node.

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

**Installed and checked** (from `raycast/extensions@29c078c4`; the compatibility table is in [SCOPE.md](SCOPE.md), "M3a: broader compatibility"):
svgl, Hacker News, Lorem Ipsum, Color Picker, Unicode Symbols, Emoji Kitchen, tldr, Cheatsheets, World Clock, HTTP Status Codes, Timezone Converter, Kaomoji Search, Wikipedia and Currency Exchange.

```bash
for e in hacker-news lorem-ipsum color-picker unicode-symbols emoji-kitchen tldr cheatsheets world-clock \
         http-status-codes timezone-converter kaomoji-search wikipedia currency-exchange; do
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

**Where things are:**
- Storage: `extensions/<name>/storage.json`.
- Preferences: `extensions/<name>/preferences.json`.
- Logs: `~/Library/Logs/BetterPalette/extensions.log`.

**Headless check:** `BetterPalette --ext-test <extension>/<command> out.json` loads the command and waits for the full render. It reports the view (list, grid, detail or form, with items, detail text and fields), then runs the first item's first action and reports what it did. Clipboard writes, opens, HUDs and alerts are captured, never performed, and your real clipboard, preferences and extension data are never touched.
- svgl/index gets a deeper check: filtering, the dropdown, an action that copies, and push/pop.
- Options: `--ext-query <text>`, `--ext-action <n>`, `--ext-delay <s>`, `--ext-args <json>`, `--ext-prefs <json>`, `--ext-form <json>` (fill a Form and submit it), `--ext-prefs-form` (fill and save the preferences form, then check the file).
- `--snapshot <dir> --snapshot-ext "tldr/search:tar>0 …"` also renders extension views to PNGs (`ext/cmd[:query][@row][>action]`).

**Not there yet:** menu-bar commands, OAuth, AI, `getSelectedText`, native `swift:`/`rust:` modules, date pickers beyond typed dates, file pickers, and toast actions. Extensions run in their own Node process with a scrubbed environment, under the OS sandbox described in SCOPE.md.
