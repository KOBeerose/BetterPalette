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
- Runs `npm ci --ignore-scripts` in a temp copy of the source, then esbuilds each command.
- Installs the result to `~/Library/Application Support/BetterPalette/extensions/<name>/`.
- Records the source commit and bundle sha256s in `extensions.lock.json`.
- **Prints a capability summary** from a static scan of the source: child processes, files, home folder, network, AppleScript, native code and so on. Read it before you run the extension.

Its commands then show up in root search, subtitled with the extension's name. Reload, or relaunch, if the palette is already open.

**Inside an extension:**
- Typing filters the list, or goes to the extension if it does its own search.
- ↵ and ⌘↵ run the first two actions.
- ⌘K lists all of them, and each action's own shortcut works.
- ⇥ / ⇧⇥ change the search-bar dropdown.
- Esc or ⌫ on an empty field goes back one view, then leaves the extension.

**Where things are:**
- Storage: `extensions/<name>/storage.json`.
- Preference overrides: `extensions/<name>/preferences.json`.
- Logs: `~/Library/Logs/BetterPalette/extensions.log`.

**Headless check:** `BetterPalette --ext-test svgl/index out.json` loads the command, waits for the full render, and exercises filtering, the dropdown, an action and push/pop. It never touches your real clipboard or extension data.

**Not there yet:** menu-bar commands, forms, OAuth, AI, a real grid layout (grids show as lists), and a preferences UI. **No OS sandbox yet**: extensions run in their own Node process with a scrubbed environment (`HOME`, `PATH=/usr/bin:/bin`, `LANG`, `TMPDIR`), with your user's file and network access.
