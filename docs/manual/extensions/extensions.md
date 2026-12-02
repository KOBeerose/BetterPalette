---
title: Raycast Extensions
order: 1
summary: Many of Raycast's open-source extensions run in BetterPalette. Each one is built from source at a pinned commit and runs in its own sandbox.
---

# Raycast Extensions

BetterPalette runs extensions from the open-source [raycast/extensions](https://github.com/raycast/extensions) repository. Each extension is built on your Mac from its source at a known commit, and runs in its own Node process under a macOS sandbox. The Store uses Raycast's public listing to find extensions, but their code never comes from Raycast's servers.

::: windows
> **Note:** On Windows, the **Extension Store** command lists and searches Raycast's store in the palette: ↵ on an extension downloads and scans its source and shows what it can do in the Store window, and Install builds it with `windows\install-extension.ps1` (which you can also run yourself: `install-extension.ps1 <name>`). Ctrl+R there, or Settings → Raycast Extensions → Check for Updates, compares what's installed with the store. The listing isn't limited to Windows extensions; a macOS-only one is marked. Lists, grids (as tiles), details and forms work in the palette, and each command runs in its own AppContainer. Menu-bar commands are submenus of BetterPalette's tray menu: press ↵ on one in search to turn it on, right-click the tray icon to use it, and Ctrl+K → Deactivate Menu Bar Command to turn it off; they refresh at most once a minute. `AI.ask` uses the provider from Settings → AI, sign-ins (OAuth) come back through `betterpalette://oauth?package_name=Extension`, and `getSelectedFinderItems` reads File Explorer's selection; each works only for extensions whose install-time scan found it. Settings → Raycast Extensions has a switch per extension, Sign Out, and Uninstall…, which removes the extension with its preferences, stored data, passwords and tokens after asking. `WindowManagement` lists and moves windows on the current virtual desktop (one desktop per monitor, in pixels; full screen is maximize), for extensions whose scan found it. `runInTerminal` always shows you the command and asks first; it then runs in Windows Terminal (or a console window) outside the sandbox, with your permissions. `Form.FilePicker` opens Windows' file or folder dialog. The BrowserExtension API reads a running Edge, Chrome, Brave, Vivaldi, Arc or Firefox (the one you opened the palette over, else the frontmost) through Windows' accessibility interface, for extensions whose scan found it. It never starts a browser, switches a tab or reads an InPrivate, Incognito or Private window. Tabs have their titles, but only the tab showing in each window has its address. Page content is the page's text, or markdown or HTML rebuilt from what the page shows (not its source), and only for the tab on screen. `cssSelector` isn't supported. Not on Windows yet: native (`swift:`/`rust:`) modules, which fail with a clear message.
:::

## Installing from the Store

**Settings → Raycast Extensions → Browse Store**, the **Extension Store** command, or `betterpalette://store?q=svgl` opens a searchable list of Raycast's store: icon, author, install count, description and commands.

![The Store](../images/settings/store.jpg)

1. **Install** downloads the extension's folder from GitHub at the commit the store lists. Every file is checked against its hash in that commit, so nothing changed in transit; screenshots and symlinks are skipped.
2. Before anything is built, the Store shows **what it can do**, from a scan of its source: network, files, your home folder, running programs, AppleScript, native code, the clipboard, your selection, and so on, plus its dependencies.
3. **Install** again (or **Cancel**) after reading it. It's then built exactly like the command line below, with a status line while it runs. If something fails, the installer's last lines are shown.

Its commands are in root search as soon as it's done. **Update** appears when the store has a newer version; updates mark any capability that's new. **Uninstall…** moves the extension's folder, with its storage and preferences, to the Trash and removes its aliases and hotkeys.

> **Privacy:** the Store talks to `backend.raycast.com` (listing and search), `api.github.com` and `raw.githubusercontent.com` (source), and `files.raycast.com` (icons), only while you use it. Only what you search for is sent; no account, no identifier. Raycast's prebuilt bundles are never downloaded.

If your organization limits extensions (see [Managed Settings](../reference/managed-settings.md)), extensions that aren't allowed can't be installed, and the Store says why.

## Installing from the command line

```bash
bash scripts/fetch-examples.sh            # once: a sparse raycast/extensions checkout in .examples/
bash scripts/install-extension.sh svgl    # or any extension's folder name
```

To build from your own fork, add `--from <your fork>/extensions`.

The installer:

1. fetches its own pinned toolchain the first time (Node v22.23.1, checksum-verified, and esbuild 0.25.9) into `~/Library/Application Support/BetterPalette/`. Your own `node` and `npm` are never used;
2. copies the extension's source to a temporary folder and runs `npm ci --ignore-scripts`, so no install scripts run;
3. builds each command, and installs the result to `~/Library/Application Support/BetterPalette/extensions/<name>/`;
4. records the source commit and the bundles' checksums in `extensions.lock.json`;
5. **prints a capability summary**: whether the code starts processes, reads files or your home folder, uses the network, AppleScript or native code, and so on.

> **Warning:** Read the capability summary before you run a new extension. It's built from a scan of the source, and it decides what the sandbox allows.

The extension's commands then appear in root search, with the extension's name as their subtitle. If the palette is open, run **Reload BetterPalette** or reopen it.

## Using an extension

| Keys | What it does |
|---|---|
| Typing | Filters the list, or goes to the extension if it runs its own search |
| [[↵]] and [[⌘↵]] | The first two actions |
| [[⌘K]] | Every action, with its shortcut; a submenu (›) opens as a list you can filter |
| [[⇥]] and [[⇧⇥]] | Change the search bar's dropdown |
| Arrow keys | Move through a grid in both directions |
| [[Esc]], or [[⌫]] on an empty field | Back one view, then out of the extension |

- **Grids** are drawn as tiles.
- **Details** show Markdown with metadata: under the list in a side pane, or in a right-hand column in a full Detail view.
- **Forms** show one field per row. [[↵]] edits the selected field in the search bar (password fields are hidden as you type), toggles a checkbox or opens a dropdown. Typing on a text row starts editing it, [[Space]] toggles a checkbox, [[⇥]] goes to the next field, and [[⌘↵]] submits.

![⌘K on an svgl logo](../images/extensions/actions.png)

## Preferences

When a command needs a preference you haven't set, such as an API key, it opens a preferences form instead of starting. Set each field, then [[⌘↵]] saves and starts the command.

You can open the same form at any time:

- inside a running command: [[⌘K]] → **Configure Extension** ([[⌘⇧,]]); saving restarts it;
- from root search: [[⌘↵]] on the command, or [[⌘K]] → **Configure Extension**;
- in Settings, on the extension's own page (under **Extensions** in the sidebar).

Commands with required arguments (like Wikipedia's Open Page) ask for them in the same way.

![svgl's preferences form](../images/extensions/preferences.png)

> **Privacy:** Preferences, passwords and API keys included, are saved in `extensions/<name>/preferences.json`, readable only by you. They're never put in the Keychain, never backed up, and the sandbox stops other extensions from reading them.

## AI, selection and the menu bar

- **Selected text:** extensions that read your selection get it from the app you opened the palette from. BetterPalette asks through Accessibility first; otherwise it copies with ⌘C, puts your clipboard back, and keeps that copy out of Clipboard History.
- **Finder selection:** asked from Finder when Finder was the app in front. macOS asks once whether BetterPalette may control Finder.
- **AI:** answered by your provider in Settings → AI, streamed. The extension's own model choice is ignored. With AI off, the extension says that no AI provider is set up.
- **Menu-bar commands:** [[↵]] on one in root search (or [[⌘K]] → **Activate Menu Bar Command**) puts it in the menu bar, and it comes back at every launch. **Deactivate** in ⌘K or in its own menu removes it. It refreshes on the extension's interval and when you open its menu. Commands that refresh more often than every 5 minutes keep their process (about 100 MB) running.
- **Toast actions** (such as "Retry" or "Report Error") appear in ⌘K with their shortcuts while the toast is showing.
- **Sign-in (OAuth):** register `betterpalette://oauth?package_name=Extension` as the redirect with the provider. Sign-in opens your browser, and the tokens are saved in `extensions/<name>/oauth.json` (owner-only). Extensions that sign in through Raycast's own OAuth proxy (GitHub, Linear, Slack…) are refused; give them a personal access token in Configure Extension instead. The installer warns about these.

### Extensions as AI tools (Windows)

Some extensions come with **AI tools** (svgl's "Get SVG Logo", GitHub's issue and pull-request searches…), which Raycast calls AI Extensions. Once an extension is installed, **Settings → AI → Extensions as AI tools** lists it with its tools; switch it on, then mention it in a question with @ and its name: "@svgl get the Raycast logo". Its tools are offered only to the chat you mention it in, and only for extensions you've switched on (all are off at first). Each call asks first, like an MCP tool, while **Ask before each tool call** is on, and runs in the extension's own sandbox with its own preferences; what it returns goes to your AI provider. An extension installed before this needs installing again (Store → Update, or `install-extension.ps1`) for its tools to be built.

## The sandbox

Each command runs in its own Node process with a cleaned-up environment, under a macOS sandbox profile built from its capability scan:

- It can't read your shell config, `~/.ssh` or your documents, run programs or write to your home folder, unless the scan found that it needs to.
- Even an extension that may read your home folder can never read BetterPalette's private files (`secrets.json`, the clipboard database) or any extension's preferences, storage, state or tokens.
- **The network is not restricted.** The sandbox allows outgoing connections for every extension, and the "network" entry in the capability summary is a label from the scan, not a limit.
- The process ends when you leave the command, or shortly after the palette hides.

The switch is **Settings → Privacy & Permissions → Sandbox Raycast extensions**. Turn it off only to debug an extension.

On a company network, extensions use the system's proxy settings and the root certificates IT has installed, on the Mac and on Windows. An organization can also limit which extensions run. See [Managed Settings](../reference/managed-settings.md#corporate-proxy-and-certificates-for-extensions).

## Settings → Raycast Extensions

Like Raycast v2, every installed extension has its own entry under **Extensions** at the bottom of the Settings sidebar, and its own page. `betterpalette://settings/extensions/<name>` (for example `…/extensions/svgl`) opens it directly.

**Raycast Extensions** in the sidebar is the overview: a search field that also finds commands, **⋯** (Check All for Updates, Show Extensions Folder), **Browse Store**, and one row per extension with its description, how many of its commands are on, and a switch for all of them. Click a row to open its page. Updates found by **Check All for Updates** are listed on top.

![Settings → Raycast Extensions](../images/settings/extensions.jpg)

An extension's page has its icon, name and description on top and, at the top right, a switch that turns all its commands on or off. Below:

- **Preferences:** the extension's settings, the label on the left and the control on the right. A change is saved straight away (a text field when you press [[↵]] or click away).
- **Commands:** each command with an **Add Alias** box, a **Record Hotkey** box and a checkbox:
  - **Alias:** click it and type; it's saved when you press [[↵]] or [[⇥]] or click away ([[Esc]] keeps the old one).
  - **Hotkey:** click it, then press the shortcut. [[Esc]] cancels and [[⌫]] removes it.
  - **Checkbox:** unticking hides the command from search.
  - A command with its own preferences shows **›** after its name; click it to open them under the command.
- **What It Can Do:** what the scan of its source found when it was installed, and whether the sandbox is on.
- **About:** the author, when it was installed, the commit it was built from (a link to the source on GitHub), **Check for Updates**, **Show in Finder** and **Uninstall…**.

Right-click an extension in the sidebar for Show in Finder and Uninstall. Aliases and hotkeys for every command, extensions' included, are also on **Commands & Hotkeys**.

> **Note:** On Windows the overview is the **Raycast Extensions** page: the Store group (**Browse Store**, **Check for Updates**), then one row per extension (its icon, description, how many commands are on, a switch for all of them; click the row or press [[↵]] on it to open its page), then the sandbox switch, the pinned Node and the folder. An extension's page starts with **Enable** *name* (the Mac's top-right switch), then **Preferences**, **Commands** (**Alias**, **Hotkey**, a checkbox, and a chevron for a command's own preferences), **What it can do** and **About** (**Open** for its folder, **Sign out**, **Uninstall…**). Click **Raycast Extensions** before its name in the page title to go back. **Find a setting** finds an extension by its commands and preferences too.

![An extension's page](../images/settings/extension-page.jpg)

## What works

Installed and checked, from `raycast/extensions@29c078c4`: svgl, Hacker News, Lorem Ipsum, Color Picker, Unicode Symbols, Emoji Kitchen, tldr, Cheatsheets, World Clock, HTTP Status Codes, Timezone Converter, Kaomoji Search, Wikipedia, Currency Exchange (needs an API key), Google Search, JSON Format, Change Case, My IP, Weather, Word Count and Notion (paste an internal integration secret on first run).

To install the whole set:

```bash
for e in hacker-news lorem-ipsum color-picker unicode-symbols emoji-kitchen tldr cheatsheets world-clock \
         http-status-codes timezone-converter kaomoji-search wikipedia currency-exchange \
         google-search json-format change-case myip weather word-count; do
  bash scripts/install-extension.sh $e
done
```

**Supported since 2026-10-01:** the BrowserExtension API (tabs and page content in Safari, Chrome, Arc, Edge, Brave and Vivaldi; macOS asks for Automation access per browser the first time), WindowManagement (windows, desktops, move and resize), and `runInTerminal` (always shows the command and asks first).

**Not supported yet:** most of Raycast's native `swift:` and `rust:` modules (commands that need one we don't provide fail with a clear message; Color Picker uses macOS's loupe, and a few others have BetterPalette versions), the FileSearch API, date pickers beyond typed dates, and file pickers.

## Where things are

| What | Where (under `~/Library/Application Support/BetterPalette/`) |
|---|---|
| Installed extensions | `extensions/<name>/` |
| Preferences | `extensions/<name>/preferences.json` |
| Storage | `extensions/<name>/storage.json` |
| Sign-in tokens | `extensions/<name>/oauth.json` |
| Active menu-bar commands, stored dropdowns | `extensions/<name>/state.json` |
| Source commits, checksums and capability scans | `extensions/extensions.lock.json` |

Logs go to `~/Library/Logs/BetterPalette/extensions.log`. For headless checks, see [Troubleshooting](../reference/troubleshooting.md#checking-an-extension).
