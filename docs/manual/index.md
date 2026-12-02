---
title: Welcome
order: 0
summary: BetterPalette is an open-source, native keyboard launcher for the Mac. One hotkey, and apps, answers, your clipboard, snippets, AI and Raycast extensions are a few keystrokes away.
---

# BetterPalette Manual

![The palette on an empty search: commands, the date and time, and the footer hints](images/launcher/empty-search.png)

Press [[⌃⌥Space|Ctrl+Space]], type a few letters, press [[↵]]. That's most of it. This manual covers the rest, one short page per feature: what it is, how to open it, its keys, its settings, and a few tips.

## Getting started

<div class="cards">
<a class="card" href="getting-started.html"><b>Getting Started</b><span>Build and install from source, the welcome tour, and picking a hotkey.</span></a>
<a class="card" href="launcher.html"><b>Launcher Basics</b><span>Searching, sections, answer cards, the action panel, the context menu and number keys.</span></a>
<a class="card" href="search.html"><b>Search, Keywords &amp; Favorites</b><span>What root search finds, mode keywords, aliases, hotkeys and pins.</span></a>
<a class="card" href="keyboard-shortcuts.html"><b>Keyboard Shortcuts</b><span>Every key in one table, straight from the app.</span></a>
</div>

## Core features

<div class="cards">
<a class="card" href="calculator.html"><b>Calculator &amp; Answers</b><span>Math, currency, units, dates, time zones, colours, translation.</span></a>
<a class="card" href="clipboard-history.html"><b>Clipboard History</b><span>Encrypted history with OCR, filters and paste-to-app.</span></a>
<a class="card" href="snippets.html"><b>Snippets</b><span>Reusable text with placeholders, pasted or expanded as you type.</span></a>
<a class="card" href="quicklinks.html"><b>Quicklinks</b><span>Keyword searches, deep links, files and folders.</span></a>
<a class="card" href="files.html"><b>Files &amp; Path Browsing</b><span>Spotlight by name or content, and typed paths.</span></a>
<a class="card" href="emoji-and-icons.html"><b>Emoji, Brand Icons &amp; svgl</b><span>Emoji grid, simple-icons logos and the svgl extension.</span></a>
</div>

## Productivity

<div class="cards">
<a class="card" href="screen-tools.html"><b>Screenshots, OCR &amp; QR</b><span>Text from the screen, QR codes, screenshot search, Pick Color.</span></a>
<a class="card" href="mac-tools.html"><b>Window Commands &amp; Mac Tools</b><span>Uninstall, resolution, Caffeinate, Quit All, menus and more.</span></a>
</div>

## AI and extensions

<div class="cards">
<a class="card" href="ai.html"><b>AI</b><span>Providers, AI commands, agents, skills, MCP, screen awareness, memory.</span></a>
<a class="card" href="extensions.html"><b>Raycast Extensions</b><span>Built from source, sandboxed, with preferences and menu-bar commands.</span></a>
<a class="card" href="script-commands.html"><b>Script Commands</b><span>Your own scripts, in Raycast's format.</span></a>
</div>

## What makes it different

- **Native and fast.** An AppKit window over a Rust search core. Results swap on every keystroke with no animation.
- **Private by default.** No telemetry and no updater. The clipboard is encrypted on disk. The few requests it makes on its own (exchange rates, site icons, a few icon downloads) are listed in [Privacy & Security](reference/privacy.md).
- **Built from source.** You build the app yourself, and Raycast extensions are built from a pinned source checkout, never from a store.

> **Note:** BetterPalette is open source (GPL-3.0-or-later). This manual describes the macOS app; the version it was built for is under the title in the sidebar. The Windows shell is compiled but has never run; see [Windows](reference/windows.md).

::: windows
> **Warning:** You're reading the manual with Windows keys: ⌘ and ⌃ are shown as Ctrl, ⌥ as Alt and ⇧ as Shift. The Windows shell is untested and covers less than the Mac app; [Windows](reference/windows.md) lists what it has. Switch back with **macOS** at the bottom of the sidebar.
:::
