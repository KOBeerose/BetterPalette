# Raycast extensions on the Mac (early, M3a/M3b)

How extensions are installed and used. The runtime's design is in [`.agent/architecture.md`](../.agent/architecture.md#extensions-runtime); the headless `--ext-test` checks are in [`.agent/testing.md`](../.agent/testing.md#extension-checks).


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

**Installed and checked** (from `raycast/extensions@29c078c4`; the compatibility table is in [SCOPE.md](../SCOPE.md), "M3b"):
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


