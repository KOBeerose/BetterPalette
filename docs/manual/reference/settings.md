---
title: Settings Tour
order: 1
summary: A quick walk through every page of the Settings window, and where to find each switch.
---

# Settings Tour

## Opening Settings

- [[⌘,]] while the palette is open, or run **BetterPalette Settings**.
- **Settings…** in the menu-bar icon's menu.
- `betterpalette://settings/<page>` from a script or a link, or `betterpalette://settings/extensions/<name>` for an extension's page.

The sidebar has a **Search settings…** field that filters the pages by what's on them, so `retention` finds Clipboard History and `ollama` finds AI. The capsule at the top left goes back and forward between the pages you've visited.

![Settings → General](../images/settings/general.jpg)

## General

| Section | What's there |
|---|---|
| Hotkeys | The palette hotkey, the Clipboard History hotkey, and double-tap a modifier to open. Any hotkey box also takes double-taps, lone right-hand taps and left/right chords ([Keyboard Shortcuts](../getting-started/keyboard-shortcuts.md#double-taps-and-leftright-hotkeys)) |
| Shortcut conflicts | Only when there are some: two commands on keys one press sets off, and hotkeys macOS refused because another app has them |
| Palette | Size, the clock, close on click outside, Esc behaviour, reopening with your last search, and hidden apps |
| Auto Quit apps you're not using | Apps that quit after a set time unused. See [Mac Tools](../productivity/mac-tools.md#auto-quit) |
| Pause hotkeys and snippets while these apps are in front | VMs and remote desktops. See [Search](../getting-started/search.md#in-vms-and-remote-desktops) |
| Startup | Launch at login, the menu-bar icon, which screen the palette opens on, and resetting its position |
| Search | Default currency, web search fallback, and switches for bangs, System Settings panes, CPU and memory pills, system commands and window commands |
| Files | Files in root search, recent files on the empty search, hidden files, and the folders to search. See [Files](../core-features/files.md#files-in-root-search) |
| Fallback Commands | Which rows end root search and in what order: Search Files, Ask AI, the web search, quicklinks with an `{argument}`. See [Search](../getting-started/search.md#what-root-search-finds) |
| Quit All Applications leaves these running | Apps that Quit All and Quit All Except Frontmost skip (shown while system commands are on). See [Mac Tools](../productivity/mac-tools.md#system-commands) |
| Window layouts | The gap between tiled windows, and custom layouts (shown while window commands are on). See [Mac Tools](../productivity/mac-tools.md#window-commands) |

## Commands & Hotkeys

Every command in one table, grouped (BetterPalette, AI Commands, System, Script Commands, each extension, Quicklinks, Snippets, Applications…), with **Name**, **Type**, **Alias** and **Hotkey** columns. Click **Add Alias** or **Record Hotkey** on a row. A hotkey box refuses keys another command already has and says whose they are. **Only with alias or hotkey** shows just the ones you've set. **Disabled Commands**, above the table while there are any, lists what you switched off with [[⌘⇧D]], each with **Enable**. The **Script Commands** menu at the top right shows or changes the main scripts folder, and adds or removes more folders.

![Settings → Commands & Hotkeys](../images/settings/commands.jpg)

## Keywords

The words that jump into a mode when followed by a space: `cb`, `e`, `f`, `ai` and the rest. Comma-separated, one line per mode. See [Search, Keywords & Favorites](../getting-started/search.md#mode-keywords).

![Settings → Keywords](../images/settings/keywords.jpg)

## Import & Export

One card for each source found on this Mac, saying what it would bring before you import anything:

| Source | What comes over |
|---|---|
| Raycast | Quicklinks and snippets from its export file (`~/Desktop/raycast_export.json` by default), and the aliases and hotkeys you gave its commands, for the apps, quicklinks and built-ins that exist here |
| Wox | Web searches, as quicklinks |
| Alfred | Custom searches (as quicklinks) and snippets |
| Maccy | Clipboard history, text and images, encrypted on import |
| macOS Text Replacements | Searchable snippets (macOS keeps expanding them itself) |

**Import a File…** takes a BetterPalette export (from a Mac or from Windows), a Raycast export (`.json`), a text-replacements `.plist`, a Maccy database (`.sqlite`) or a CSV of `name,url,keyword`. Importing only reads the other app's data.

Importing merges and never replaces. A quicklink to a link you have, or a snippet with text you have, is skipped; a keyword, alias or hotkey that's already taken stays with its owner. A settings file also brings its preferences (switches and choices), while lists and tables only gain what's missing; where this window sits and the tour don't come over. Your organization's managed settings still win. `settings.json` is copied to `settings.json.before-import` first. Importing the same file twice changes nothing the second time.

Raycast hotkeys come over when they can be global without taking an app's shortcut: [[⌘]] or [[⌘⇧]] with a plain key (⌘C, ⌘⇧T), or [[⌃]] alone with one (the text fields' ⌃A, ⌃E), are skipped and counted. One already used by another command, or by the palette, stays with it.

**Export** saves **Snippets…**, **Quicklinks…** or **Settings…** as a JSON file (`BetterPalette settings 2026-10-07.json`), in the format BetterPalette on Windows reads too. Secrets are never in it: no AI key, no MCP servers' environments, no extension preferences, no clipboard, and anything named like a key, token or password is dropped, as are a user name and password inside the AI address.

**Scheduled export** (Windows): **Every day** or **Every week**, your settings and snippets go into one file (`BetterPalette backup 2026-10-11 0930.json`, the same no-secrets export) in a folder you choose, `Documents\BetterPalette Backups` unless you change it. Past the newest few (**Keep the newest**, 10 by default), older ones go to the Recycle Bin; nothing else in the folder is touched. It runs while BetterPalette is running: the first a minute after you switch it on, then when one is due, and a PC that was off or asleep catches up when it wakes. **Export now** makes one at once. **Import a File…** brings one back, settings and snippets together.

![Settings → Import & Export](../images/settings/importing.jpg)

## Privacy & Permissions

The private-domain list for favicons, the extension sandbox switch, the status of Accessibility and Input Monitoring with a **Grant** button for each, what's stored where, and the input-latency log. See [Privacy & Security](privacy.md).

## About

The version, what's indexed (apps, settings panes, bangs and so on), **Show in Finder** for your data and logs folders, and **Show Welcome Tour…**.

![Settings → About](../images/settings/about.jpg)

## AI

The provider, AI commands, agents, personalization and memory, skills, and MCP servers. See [AI](../ai/ai.md).

## Clipboard History

Recording on or off, how long to keep items, the hotkey, apps to never record, and **Delete All Unpinned Items**. See [Clipboard History](../core-features/clipboard-history.md#settings).

![Settings → Clipboard History](../images/settings/clipboard.jpg)

## Snippets

The snippet list and editor (name, keyword, tags, text with an **Insert Placeholder** menu, and a live preview), **Expand keywords as I type**, and **Expansion Options…**: expand immediately or after a space or punctuation, inside words or not, a delay before pasting, and apps to never expand in. See [Snippets](../core-features/snippets.md#expansion-options).

## Quicklinks

The quicklink list and editor (name, keyword, link, open with, tags), with a **Try it** box. See [Quicklinks](../core-features/quicklinks.md).

## Calendar

| Section | What's there |
|---|---|
| Shown in My Schedule | A switch per calendar, by account. Switched-off calendars are left out of My Schedule, Up Next, the menu bar and Copy Availability |
| New events | Which calendar Create Event puts events in first (Calendar's default unless you pick one) and how long they are |
| Copy Availability | When your working day starts and ends, and the shortest free slot worth listing |
| Meeting links | The providers **Join** recognises |

Before Calendar access is allowed, the page has an **Allow Calendar Access…** button. See [My Schedule](../productivity/mac-tools.md#my-schedule).

## Raycast Extensions

The overview of installed extensions, with search, the Store and a switch per extension. Each extension also has its own page under **Extensions** at the bottom of the sidebar: its preferences, its commands with alias, hotkey and an on/off checkbox, what it can do, and where it came from. See [Raycast Extensions](../extensions/extensions.md#settings-raycast-extensions).

## On Windows

The Windows Settings window has the same sidebar, in the same groups and words, with the same tiles: the page titles and subtitles come from one file both share. It looks like Windows 11's own Settings:

- **Title bar**: Mica behind it, a back button in the title bar ([[Alt+←]] and [[Alt+→]], or the mouse's back and forward buttons, also move between pages), and light and dark following Windows.
- **Search**: **Find a setting** ([[Ctrl+F]]) finds single settings rather than pages.
- **Rows**: the rows of a section sit in one card. A row's longer explanation is under the section, starting with the row's name in bold.
- **Snippets and Quicklinks**: each has its list and editor side by side, saved as you type. For Snippets, the expansion options are ordinary sections further down the page.
- **Extra pages**: Windows has two pages the Mac doesn't. **Palette** holds what the Mac keeps in General's Palette section. **Window Management** covers Switch Windows, Running Applications, window commands, menus and displays.
- **Size**: a segmented control (Compact, Comfortable, Large) as on the Mac, on the Palette page; [[←]] and [[→]] move it.
- **Extensions**: each installed extension has its own page under **Extensions** at the bottom of the sidebar, as on the Mac; see [Raycast Extensions](../extensions/extensions.md#settings-raycast-extensions).
- **Not on Windows**: the Calendar page.

## Where settings live

Settings are one JSON file, `~/Library/Application Support/BetterPalette/settings.json`, saved as soon as you change something. Snippets are next to it in `snippets.json`.

> **Note:** After changing BetterPalette's settings format or defaults, run `bash scripts/backup-settings.sh` yourself. It commits and pushes to the private app-settings repo. `scripts/restore-settings.sh` restores them. Secrets, the clipboard, script commands and extension preferences are never backed up.
