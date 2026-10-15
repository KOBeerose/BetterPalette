---
title: Keyboard Shortcuts
order: 4
summary: Every key in one place. The first table is generated from the app's own Keyboard Shortcuts sheet, so it always matches the version you built.
---

# Keyboard Shortcuts

In the palette, type `keyboard shortcuts` (or run **Keyboard Shortcuts**) to search this list.

On Windows, [[F1]] or [[Ctrl+Shift+/]] (or **Open Manual** in root search) opens this manual in your browser, from the app's own folder: nothing is downloaded.

Every key here has a mouse counterpart in the palette (click, double-click, right-click, the footer's buttons): see [With the mouse](launcher.md#with-the-mouse).

![The Keyboard Shortcuts sheet in the palette](../images/keyboard-shortcuts/shortcut-sheet.png)

## The sheet

{{shortcut-sheet}}

## Global hotkeys

| Keys | What it does |
|---|---|
| [[⌃⌥Space|Ctrl+Space]] | Open the palette (change it in Settings → General) |
| [[⌃⌥V]] | Open Clipboard History |
| Double-tap [[⌘]], [[⌥]], [[⇧]] or [[⌃]] | Open the palette, if you turned it on |
| Your own | Any command, from **Settings → Commands & Hotkeys** |

### Double-taps and left/right hotkeys

Every hotkey box (Open BetterPalette, Clipboard History, each command's in **Commands & Hotkeys**, and each extension command's on its page) also takes keys Raycast's recorder doesn't:

| Press in the box | Recorded as | Goes off when |
|---|---|---|
| A modifier twice, alone | [[⌘ ⌘]] | you tap either ⌘ twice quickly |
| A right-hand modifier twice | [[Right⌥ Right⌥]] | you tap the right ⌥ twice; the left one does nothing |
| A right-hand modifier once, then wait | [[Right⌘]] | you tap the right ⌘ alone |
| Keys with a right-hand modifier | [[Right⌥+Space]] | the right ⌥ and Space; the left ⌥Space stays the app's |

A tap is the modifier alone, down and up within 0.3 s; two taps within 0.4 s are a double-tap. A left-hand modifier records as either side, because that's what hands do without thinking. A lone tap of a left-hand modifier records nothing: it would go off every time you let go of ⌘.

These need BetterPalette to see the keys, so they work once it has **Accessibility** (the same permission pasting uses). With only Input Monitoring, double-taps and lone taps work, but a left/right chord also reaches the app in front. The watcher is on only while one of these is set; it looks only at which key went down or up and keeps nothing. Settings → General says when a permission is missing, and never asks by itself.

### Conflicts

A hotkey box won't take keys another BetterPalette command already has: it says which one ("Used by Clipboard History") and keeps recording, so press other keys or [[Esc]]. If two commands end up on keys one press sets off (set in `settings.json`, or overlapping forms such as [[Right⌥+Space]] and [[⌥Space]], or [[Right⌘]] and [[⌘ ⌘]]), or macOS refuses a hotkey because another app holds it, **Settings → General → Shortcut conflicts** lists it, and Commands & Hotkeys points there.

### In settings.json

Plain hotkeys stay in `hotkey`, `clipboardHotkey` and `commandHotkeys` as `{keyCode, modifiers}`. The others are text in `modifierHotkeys`, by command (`hotkey:main` is the palette, `hotkey:clipboard` Clipboard History); an entry there replaces the plain hotkey of the same command:

```json
"modifierHotkeys": { "hotkey:main": "RightCmd", "cmd:clipboard": "Option Option", "ext:svgl/index": "RightOption+Space" }
```

The words are `Ctrl`, `Option`, `Shift` and `Cmd` (also `control`, `opt`/`alt`, `command` or ⌃ ⌥ ⇧ ⌘), each with `Left` or `Right` in front for one side only, then the key by its US-keyboard name: `A`–`Z`, `0`–`9`, `Space`, `Return`, `Tab`, `Escape`, `Delete`, `Left`, `Up`, `F1`–`F20`, punctuation, or `#49` for a key code. Two words with a space are a double-tap (`Cmd Cmd`, `LeftCtrl LeftCtrl`), one sided word is a lone tap (`RightShift`), and `+` makes a chord, which needs at least one side (`LeftCmd+Shift+K`). It's the Windows build's grammar with the Mac's names (`windowsCommandHotkeys` there).

## In Clipboard History

| Keys | What it does |
|---|---|
| [[↵]] / [[⌘↵]] / [[⇧↵]] | Paste / copy / paste as plain text |
| [[⇥]] or [[⌘T]] | Next type filter |
| [[⌘E]] | Edit… |
| [[⌘O]] / [[⌘⇧O]] | Open link or file / show in Finder |
| [[⌘⇧C]] | Copy the text in an image |
| [[⌃⇧X]] | Delete all unpinned items |

## In Ask AI

| Keys | What it does |
|---|---|
| [[↵]] | Send |
| [[⌘↵]] / [[⇧↵]] | Copy / paste the answer (on selected text, [[⇧↵]] replaces it) |
| [[⌘N]] | New chat |
| [[↵]] / [[⌘↵]] / [[Esc]] | When a tool asks to run: allow / always allow / deny |

## In grids and extensions

| Keys | What it does |
|---|---|
| Arrow keys | Move in both directions in a grid |
| [[⇥]] / [[⇧⇥]] | Change the extension's dropdown |
| [[⌘⇧,]] | Configure Extension |
| [[⌘↵]] | Submit a form, or save preferences |

## On results

| Keys | What it does |
|---|---|
| [[⌘I]] | Show Info in Finder |
| [[⌥⌘I]] | Show Package Contents |
| [[⌘Q]] / [[⌘H]] / [[⌥⌘Q]] | Quit / hide / force quit a running app |
| [[⌘⇧C]] | Copy Name; on an answer, Copy Question and Answer |
| [[⌘⇧D]] | Disable the command (hide an app) |
| [[⌘Y]] | Quick Look a file or clipboard item |
| [[⌘⇧P]] | Pin a menu item for the front app |
| [[⌘S]] | Save the current display resolutions as a preset |

Every action's shortcut, as shown in [[⌘K]], also works straight from the list.
