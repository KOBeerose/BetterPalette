---
title: Files & Path Browsing
order: 5
summary: Find files by name or by what's inside them, or type a path and walk the folders from the keyboard.
---

# Files & Path Browsing

## Searching for files

- Type `f` or `find` and a space, then the file name. Or run **Search Files**.
- Any root search of two letters or more also offers **Search Files for "your text"** at the bottom of the list.

Search runs through Spotlight and covers your home folder, or the folders you pick in **Settings → General → Files**. The bar above the list switches between **Name** and **Contents**; press [[⇥]] to toggle it. Contents search finds files by the text inside them.

The right side shows a Quick Look preview of the selected file, with its kind, size, modified date and location under it.

## Files in root search

Type three letters or more in root search and up to five files whose names have every word show under **Files**, after apps and commands and before the fallbacks. Spotlight is asked a moment after you stop typing, off the main thread, so typing never waits for it; while you type on, the files already shown stay only if their names still match. Sums, conversions, bangs and links never look for files.

The empty search lists the last five files you opened under **Recent Files** (from Spotlight's last-opened dates), after your favorites and next meeting.

**Settings → General → Files**:

| Setting | What it does |
|---|---|
| Files in root search | The **Files** rows (on by default) |
| Recent files on the empty search | The **Recent Files** rows (on by default) |
| Hidden files, dot folders and ~/Library | Also finds and browses them. Build output, `node_modules` and `.git` always stay out |
| Folders to search | Where root search and Search Files look. None: your home folder |

## Quick Look

[[⌘Y]] opens the selected file in macOS's own Quick Look, over the palette: in root search, Recent Files, Search Files, Search Screenshots and on clipboard items. [[↑]] [[↓]] move the selection and the preview follows; [[⌘Y]] or [[Esc]] close it, and any other key closes it and does what it does. Copied text, images and colours are previewed from a private temporary copy that's removed when the preview closes; links are shown as text, so a preview never loads a page.

## Browsing a path

Type a path starting with `~/` or `/` and the list shows what's in that folder:

- `~/Projects/` lists the folder.
- `~/Projects/be` lists the entries that start with "be".
- [[⇥]] on a folder steps into it.

![Browsing /System/Applications/ with a preview of the selected item](../images/files/browse.png)

![A file result with its Quick Look preview and details](../images/files/preview.png)

## Keys

| Keys | Action |
|---|---|
| [[↵]] | Open |
| [[⌘↵]] | Show in Finder |
| [[⇧↵]] | Copy Path |
| [[⌘⇧C]] | Copy Name |
| [[⌘I]] | Show Info in Finder |
| [[⌘Y]] | Quick Look |
| [[⌘M]] | The context menu: Open With, Share, Move to Trash… |
| [[⌘K]] | Every action |

Drag a row out of the palette to drop the file somewhere else, like dragging it from Finder.

On Windows, [[Ctrl+K]] on a file or folder also has:

- **Open in Terminal** ([[Ctrl+Alt+T]]): Windows Terminal in that folder (a file's own folder), or a command prompt in your default terminal when Windows Terminal isn't installed.
- **Save as Quicklink**: a name and an optional keyword, and the file or folder is a [quicklink](quicklinks.md).
- **Exclude from Index**: root search, Search Files, Recent Files and `@files` stop showing it, and everything under a folder. The list is in **Settings → General → Left out of file search**, where you can take entries off. Windows Search's own index isn't changed.
- While browsing a folder, **Sort by Date Modified** (newest first) or **Sort by Name**. Each folder remembers its own; folders stay above files either way.

## Images

On an image file, [[⌘K]] adds:

- **Copy OCR Text** and **Scan QR Code**: see [Screenshots, OCR & QR](../productivity/screen-tools.md).
- **Convert to PNG**, **JPEG**, **HEIC** or **TIFF**, and **Resize to 50%**. The new file is saved next to the original, which is never overwritten.

## Dropped and selected files

- Drop files from Finder onto the list and they become results, with the same actions.
- **Search Selection** does the same for the files selected in Finder. Give it a hotkey in **Settings → Commands & Hotkeys**.

> **Tip:** To jump to a folder you use all the time, make a [quicklink](quicklinks.md) whose link is the folder, such as `~/Projects`.
