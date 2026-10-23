---
title: Search, Keywords & Favorites
order: 3
summary: What root search finds, how keywords jump into modes, and how to make the things you use most come first.
---

# Search, Keywords & Favorites

## What root search finds

| Type | Example | You get |
|---|---|---|
| An app | `saf` | The app. Running apps show CPU and memory |
| A System Settings pane | `wifi`, `displays` | That pane |
| A setting inside a pane | `inline predictive text`, `natural scrolling`, `filevault` | Its pane, scrolled to the section when System Settings has a link for it |
| A command | `caffeinate`, `lock` | Built-in, system, AI and extension commands |
| A bang | `!yt lofi` or `lofi yt!` | A site search from about 13,000 offline bangs |
| A web address | `google.com` | Opens it, ranked first |
| A quicklink keyword | `ddg cats` | That quicklink with your text filled in. See [Quicklinks](../core-features/quicklinks.md) |
| A path | `~/Projects/` | Browses that folder. See [Files](../core-features/files.md) |
| Maths and conversions | `15% of 80`, `5 km to mi` | An answer card. See [Calculator & Answers](../core-features/calculator.md) |
| A volume | `volume 40`, `vol 40%` | **Set Volume to 40%**. See [System commands](../productivity/mac-tools.md#system-commands) |
| A mode keyword and a space | `cb invoice` | Searches inside that mode |
| A file name | `quarterly report` | Up to five files under **Files**, after apps and commands. See [Files](../core-features/files.md#files-in-root-search) |
| Anything else | `best ramen` | Search Files, Ask AI and a web search at the bottom (your choice and order) |

The rows at the bottom, under **Use "your text" with…**, are yours to choose and order in **Settings → General → Fallback Commands**: Search Files, Ask AI (once a provider is set), the web search, and any quicklink that takes an `{argument}`. Untick one to drop it; untick them all for none.

The web search fallback uses DuckDuckGo by default; you can switch it to Google or ReBang in **Settings → General → Search**. The same section turns bangs, System Settings panes, CPU and memory pills, system commands and window commands on or off.

![A bang: "!yt lofi" searches YouTube](../images/search/bang.png)

## Mode keywords

A keyword followed by a space (or [[⇥]]) jumps into a mode, and the rest of what you type searches inside it. `cb invoice` searches the clipboard for "invoice".

| Mode | Keywords |
|---|---|
| Clipboard History | `cb`, `clip` |
| Emoji | `e`, `emoji` |
| Brand Icons (built in) | `logo`, `brand`, `icons` |
| SVG Logos (the svgl extension) | `svg`, `svgl` |
| Files | `f`, `find` |
| Snippets | `sn`, `snip` |
| AI | `ai`, `ask` |
| Menu Items | `m`, `menu` |
| Running Apps | `ra`, `running`, `quit` |
| My Schedule | `cal`, `schedule` |
| Switch Windows | `win` |
| Run (Windows only) | `run`, or `>` typed first ([Run](../reference/windows.md#run)) |
| Fonts, Screenshots, Contacts | none by default |

Change them in **Settings → Keywords** (comma-separated). A keyword on its own, before the space, previews the mode's first few items in the list.

![Typing "clip" previews Clipboard History above the other results](../images/search/keyword-preview.png)

## Making things come first

BetterPalette learns what you pick for what you type, and ranks those results higher next time. You can also steer it.

### Favorites

[[⌘⇧F]] on any result adds it to **Favorites** on the empty search, and pressing it again removes it. On the empty search, [[⌥⌘↑]] and [[⌥⌘↓]] (or **⌘K → Move Up / Down in Favorites**) change their order.

### Pins

**⌘K → Pin to "your text"** ties a result to exactly what you typed. Next time you type the same text, that result is first. Use the same action to unpin.

### Aliases and hotkeys

Any command, app, quicklink or snippet can have an **alias** and a global **hotkey**:

- An **alias**, typed exactly, puts the command first, so `sf` can mean Safari.
- A **hotkey** runs the command from anywhere. Apps open, system and window commands run, and modes and extensions open the palette.

Set them from **⌘K → Set Alias…** in the palette, or in **Settings → Commands & Hotkeys**, which lists every command grouped by type with Alias and Hotkey columns. Hotkeys can use any modifiers, including [[⌃⌥⇧⌘]] chords from a hyper key.

On Windows, **Ctrl+K → Record Hotkey…** on a command, app, quicklink or snippet records its hotkey right in the search field: press the keys (a chord, a modifier tapped twice, or a right-hand modifier on its own, as in Settings). Keys another command already uses are refused, naming it, and you can try others; [[Esc]] cancels and [[⌫]] removes the hotkey. While it records, BetterPalette's own hotkeys are paused, so pressing one is refused rather than run.

### Hiding and resetting

- **⌘K → Hide from Search** ([[⌘⇧D]]) on an app hides it. **Settings → General → Palette** lists hidden apps with an **Unhide** menu.
- **⌘K → Disable Command** ([[⌘⇧D]]) on any other command (built-in, system, window, quicklink, snippet, extension) takes it out of search and the empty search. **Settings → Commands & Hotkeys → Disabled Commands** enables it again; extension commands come back on their page in Raycast Extensions.
- **⌘K → Reset Ranking** forgets your picks for that result.
- **⌘K → Remove from Recents** removes an item from the empty search.

## Past searches

On an empty search, [[↑]] steps back through your last 50 searches, like a shell. They're kept in `query-history.json` and never backed up. **Reset Search History** forgets them.

## Search Selection

**Search Selection** turns whatever you have selected into a search. Selected text becomes the query (to convert, calculate, run a bang or search the web); files selected in Finder become results, with their actions and context menu. It's most useful with a hotkey: set one in **Settings → Commands & Hotkeys**.

## Deep links

Other tools (Shortcuts, scripts, a browser, BetterModifiers) can drive the palette with `betterpalette://` links:

| Link | What it does |
|---|---|
| `betterpalette://open` | Shows the palette |
| `betterpalette://search?q=100%20usd` | Shows it with a search |
| `betterpalette://mode/clipboard` | Opens a mode: `clipboard`, `emoji`, `logos`, `files`, `snippets`, `ai`, `menu` or `running` |
| `betterpalette://run?action=sys:lock` | Runs a command by its action id. **⌘K → Copy Deeplink** on any result copies its link |
| `betterpalette://settings/general` | Opens Settings, optionally on a page |
| `betterpalette://settings/extensions/svgl` | Opens an installed extension's page in Settings |

## In VMs and remote desktops

While a VM or remote-desktop app is in front (Parallels, VMware, UTM, VirtualBox, Microsoft Remote Desktop, Citrix, Screen Sharing, TeamViewer, AnyDesk and others), BetterPalette releases its hotkeys and pauses snippet expansion, so the keys reach the other machine. Edit the list in **Settings → General → Pause hotkeys and snippets while these apps are in front**.
