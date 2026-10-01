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
| ⌘K | All actions (type to filter; each action's shortcut also works from there) |
| ⌘M or right-click | Context menu: Open With, Show in Finder, Copy Path, Share, Move to Trash, plus the actions |
| Hold ⌘ | Shows ⌘1–9 on the visible rows; ⌘1–9 runs that row |
| ↑ on an empty search | Steps back through past searches |
| ⇧⇥ | Puts the selected result's title in the search |
| ⌥↑ / ⌥↓ | Jumps to the previous or next section |
| Drag a row | Drags the app or file out (Finder, Dock, Mail…) |
| Drop files on the list | Shows them as results, with their actions and context menu |

Type `keyboard shortcuts` for this list inside the palette.

**From ⌘K on a result:** "Pin to “query”" makes that exact search open it first. "Set Alias…" asks for an alias inline. "Set Hotkey…" opens Settings → Commands. "Reset Ranking" forgets what it learned about that result.

**Search Selection** (bind it a hotkey in Settings → Commands) searches the selected text, so you can select `100 usd` anywhere and see the conversion. Files selected in Finder become results with their actions.
| ⌘A / ⌘C / ⌘X / ⌘V / ⌘Z | Edit the search text |
| Esc | Clear, then go back, then close |

**Modes** (from root search or the hotkey):
- **Clipboard History:** ⇥ cycles the type filter, ⌘P pins, ⌃X deletes.
- **Search Emoji**
- **Search SVG Logos**

**Empty search:** shows the date and time, your recent items and the built-in commands.

**MCP tools in Ask AI:** add stdio MCP servers in Settings → AI, or import them from Claude Desktop. Ask AI can then call their tools with Anthropic, OpenAI-compatible providers or Ollama; Apple's on-device model can't. Each call asks first: ↵ allow · ⌘↵ always allow that tool · Esc deny. Environment values (tokens) are kept in `secrets.json`.

**VMs and remote desktops:** while Parallels, VMware, UTM, Microsoft Remote Desktop, Citrix, Screen Sharing and similar apps are in front, BetterPalette's hotkeys and snippet expansion pause so the keys reach them. Edit the list in Settings → General.

**Running apps** show CPU and memory pills (app plus its helper processes), sampled about once a second only while the palette is open. Turn off in Settings → General.

**Files** (`f` + space) shows a Quick Look preview with kind, size, modified date and location.

**Script commands:** executable scripts with Raycast's `@raycast.*` headers in `~/Library/Application Support/BetterPalette/scripts` (or the folder set in Settings → Commands) become commands. Modes `silent`/`compact`/`inline` show the last output line as a HUD; `fullOutput` shows everything in the palette. `argument1` asks for an argument first. They run as you, unsandboxed, since they're your own scripts. A `hello.sh` example is written the first time.

**Window commands** (Left Half, Maximize, and so on) are off by default. Turn them on in Settings → Features.

**Self-test:** `~/Applications/BetterPalette.app/Contents/MacOS/BetterPalette --selftest out.json` prints the top results for sample queries.

## Raycast extensions (early, M3a/M3b)

Extensions are built from source, from a pinned checkout of [raycast/extensions](https://github.com/raycast/extensions). They are never taken from Raycast's store. They run on Vicinae's unmodified runtime (`vendor/vicinae-runtime/`) under a pinned Node, with our own additions preloaded next to it (`macos/Sources/Extensions/bp-overlay.js`: AI, menu-bar commands, toast actions, Finder selection, our OAuth redirect).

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
svgl, Hacker News, Lorem Ipsum, Color Picker, Unicode Symbols, Emoji Kitchen, tldr, Cheatsheets, World Clock, HTTP Status Codes, Timezone Converter, Kaomoji Search, Wikipedia, Currency Exchange, Google Search, JSON Format, Change Case, My IP, Weather and Word Count.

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
