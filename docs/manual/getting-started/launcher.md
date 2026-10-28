---
title: Launcher Basics
order: 2
summary: The palette is one window with a search bar, a results list and two floating pills at the bottom. Here's how to drive it from the keyboard and the mouse.
---

# Launcher Basics

## Opening and closing

- Press your hotkey, [[⌃⌥Space|Ctrl+Space]] by default, from any app. Press it twice for [Clipboard History](../core-features/clipboard-history.md).
- [[Esc]] clears what you typed and leaves any mode in one press. On an empty search, [[Esc]] closes the palette.
- By default, clicking outside the palette closes it too.

The palette opens where you last dragged it, on the screen under the mouse. Drag the search row to move it.

## The empty search

Before you type anything, the list shows, in order:

- **Recent:** the last few things you opened.
- **Favorites:** anything you added with [[⌘⇧F]].
- **Up Next:** your next meeting, once Calendar access is granted ([[↵]] joins it when it has a meeting link).
- Menu items you pinned for the app in front. See [Mac Tools](../productivity/mac-tools.md#menu-items-and-pins).
- **Recent Files:** the last five files you opened. See [Files](../core-features/files.md#files-in-root-search).
- **Commands:** Clipboard History, Search Emoji, Search Brand Icons and Settings.

The date and time sit in the top-right corner of the search bar.

![The empty search](../images/launcher/empty-search.png)

## Searching

Type and the list swaps on every keystroke; nothing animates. Results come in sections:

- **Results:** apps, System Settings panes and the options inside them, commands, extension commands, snippets and quicklinks, ranked by how well they match and how often you pick them.
- **Files:** up to five files whose names match, once you've typed three letters. They arrive a moment later; typing never waits for them.
- **Use "your text" with…:** fallbacks at the bottom: Search Files (Spotlight), Ask AI when a provider is set up, and a web search, or the ones you chose in Settings → General → Fallback Commands.

Matching is fuzzy, but the first letter you type has to start a word unless the letters are next to each other in the title. So `saf` finds Safari but not "Ask AI About Front Window".

The grey word on the right of a row says what it is: Application, Command, Quicklink and so on. Running apps show live CPU and memory pills.

![Typing "saf": Safari first, then commands that match](../images/launcher/results.png)

## Answer cards

Some searches are answered right in the list, as a card with the input on the left and the answer on the right: calculations, currency and unit conversions, date maths, time zones and translations. [[↵]] copies the answer. See [Calculator & Answers](../core-features/calculator.md).

## Actions

Every result has a main action and usually a few more. The footer pill on the right shows the main one.

| Keys | Action |
|---|---|
| [[↵]] | The main action (Open, Paste, Copy…) |
| [[⌘↵]] | The second action |
| [[⇧↵]] | The third action |
| [[⌘K]] or right-click | The action panel, with every action |
| [[⌘M]] | The native context menu |

### The action panel

[[⌘K]] opens a panel over the right side of the list, titled with the selected item. Each action shows its own shortcut as keycaps. It works with the mouse too: the action under the pointer is highlighted, a click runs it, the wheel or trackpad scrolls a long list, and a click anywhere else closes the panel. The buttons in the footer (the main action, Actions, and the others) are clickable as well.

- Type to filter the actions; the search line is at the bottom of the panel.
- [[↑]] [[↓]], [[⌃N]] [[⌃P]] or [[⌃J]] [[⌃K]] move, [[↵]] runs, [[Esc]] closes it.
- Each action's shortcut also works straight from the list, without opening the panel.
- On Windows, a long panel is in sections: the main actions first, then **Actions**, **Copy**, **Organize** (pins, favourites, aliases, hotkeys, names) and **Remove** (in red) last.

![⌘K on Safari](../images/launcher/action-panel.png)

![Typing in the panel filters the actions](../images/launcher/action-panel-filter.png)

Actions that most results share:

- **Add to Favorites** ([[⌘⇧F]]): pins it to the empty search.
- **Pin to "your text"**: typing exactly that again puts this result first.
- **Set Alias…** and **Set Hotkey…**: see [Search, Keywords & Favorites](search.md#aliases-and-hotkeys). On Windows, **Record Hotkey…** records the hotkey right in the search field, and **Remove Alias** and **Remove Hotkey** take them off again.
- **Reset Ranking**: forgets how often you picked it.
- **Copy Deeplink**: a `betterpalette://run?action=…` link that runs it.
- **Disable Command** ([[⌘⇧D]]): takes it out of search. See [Search, Keywords & Favorites](search.md#hiding-and-resetting).

On apps you also get Show in Finder, Copy Path, Copy Name, Show Info in Finder ([[⌘I]]), Show Package Contents ([[⌥⌘I]]), and for running apps Quit ([[⌘Q]]), Hide ([[⌘H]]) and Force Quit ([[⌥⌘Q]]). Then Auto Quit, Uninstall… and Hide from Search. See [Mac Tools](../productivity/mac-tools.md).

### The context menu

[[⌘M]] opens a native macOS menu for the selected item: Open With, Show in Finder, Copy Path or Name, Share and Move to Trash, followed by the item's ⌘K actions.

## Moving around

| Keys | What it does |
|---|---|
| [[↑]] [[↓]], [[⌃P]] [[⌃N]] or [[⌃K]] [[⌃J]] | Move the selection |
| [[⌥↑]] [[⌥↓]] | Jump to the previous or next section |
| Hold [[⌘]] | Shows [[⌘1]] to [[⌘9]] on the visible rows |
| [[⌘1–9]] | Runs that row's main action |
| [[↑]] on an empty search | Steps back through your past searches |
| [[⇥]] | Opens the mode a keyword names (`ai` [[⇥]] is Ask AI), completes a bang, or opens the selected result as [[↵]] does |
| [[⇧⇥]] | Puts the selected title in the search |
| [[⌫]] on an empty search | Leaves a mode and goes back to root search |
| [[⌘Esc]] | Back to root search from any mode, with the search cleared |
| [[⌥⌘↑]] [[⌥⌘↓]] | Moves a favorite up or down, on the empty search |
| [[⌘Y]] | Quick Look the selected file or clipboard item |

The numbers count from the first row you can see, not the first row in the list.

![Holding ⌘ shows a number on each visible row](../images/launcher/number-hints.png)

## With the mouse

Everything in the palette works with the mouse as well as the keys, in every mode.

| Mouse | What it does |
|---|---|
| Click a row or tile | Selects it |
| Double-click | Runs its main action, as [[↵]] does |
| Right-click | Selects it and opens the action panel |
| Wheel or trackpad | Scrolls the list, or the action panel under the pointer |
| Click a footer button | Does what its keys do: the main action ([[↵]]) or Actions ([[⌘K]]) |
| Click the mode's name in the search bar | Goes back, as [[Esc]] does |

In the action panel, the action under the pointer is selected, as in a menu. A click runs it, and so does pressing on one action, moving to another and letting go there. After a right-click opens the panel, letting go of the button on an action runs it, like a context menu. A click anywhere outside the panel closes it and does nothing else.

Clicking the mode's name never closes the palette: with **Esc closes it at once** on, it goes back to root search.

- The row or tile under the pointer is lit, a step lighter than the selection. The highlight goes away when you type, press a key or scroll, and comes back when you move the mouse.
- Where [[⇥]] switches a filter (the clipboard's type, snippet tags, the translator's language, an extension's dropdown, and on Windows AI chat history), the left footer pill is a button that does the same. So is the [[⇥]] key next to the clipboard's filter bar, whose segments light up under the pointer.
- **Ask AI** [[⇥]] in the search bar is clickable.
- A click on a value in a preview's **Information** list copies it, and the value reads "Copied" for a moment. On Windows it opens it instead if it's a link.
- Each code block in an AI answer has a **Copy** link.
- On Windows, each context chip in an AI chat has a **×** that removes it.

The pointer turns into a hand only over what a click acts on: buttons, the mode's name, the filter's segments and the Information values. Over rows it stays an arrow, as in any list.

## Drag and drop

- Drag a row out of the palette to drop the app or file somewhere else.
- Drop files onto the list to see them as results, with their actions and context menu.

## Palette settings

All in **Settings → General → Palette**:

| Setting | What it does |
|---|---|
| Size | Compact (Raycast's measurements), Comfortable (the default, 15% larger) or Large (30% larger). Text, rows, icons, the footer and ⌘K all scale |
| Theme (Windows) | Light or dark as Windows' apps are (the default), or always Light or always Dark. See [Light, dark and the accent colour](../reference/windows.md#light-dark-and-the-accent-colour) |
| Accent colour (Windows) | Windows' accent (the default), a preset, or Graphite: the selected row's mark, the selected tile's ring and links |
| Show the date and time on the empty search | The clock in the search bar's corner |
| Close when clicking outside it | Off keeps the palette open until you press Esc |
| Esc closes it at once | Esc closes straight away and keeps your text and mode for next time |
| Reopen with what you last typed | When you close the palette without running anything ([[Esc]], a click elsewhere), your search comes back selected next time, so typing replaces it. Once you've run something (an app, a command, an action), the next open starts fresh |
| Start fresh after | Forget the last search after 1, 5 or 15 minutes, or never |

In **Settings → General → Startup** you can open the palette on the screen of the active window instead of the mouse's, and reset its position to the centre.

> **Tip:** Type `keyboard shortcuts` in the palette for a searchable list of every key. The same list is on the [Keyboard Shortcuts](keyboard-shortcuts.md) page.
