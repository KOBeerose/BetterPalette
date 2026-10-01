---
title: Files & Path Browsing
section: Core features
order: 14
summary: Find files by name or by what's inside them, or type a path and walk the folders from the keyboard.
---

# Files & Path Browsing

## Searching for files

- Type `f` or `find` and a space, then the file name. Or run **Search Files**.
- Any root search of two letters or more also offers **Search Files for "your text"** at the bottom of the list.

Search runs through Spotlight and covers your home folder. The bar above the list switches between **Name** and **Contents**; press [[⇥]] to toggle it. Contents search finds files by the text inside them.

The right side shows a Quick Look preview of the selected file, with its kind, size, modified date and location under it.

## Browsing a path

Type a path starting with `~/` or `/` and the list shows what's in that folder:

- `~/Projects/` lists the folder.
- `~/Projects/be` lists the entries that start with "be".
- [[⇥]] on a folder steps into it.

![Browsing /System/Applications/ with a preview of the selected item](images/files-browse.png)

![A file result with its Quick Look preview and details](images/files-preview.png)

## Keys

| Keys | Action |
|---|---|
| [[↵]] | Open |
| [[⌘↵]] | Show in Finder |
| [[⇧↵]] | Copy Path |
| [[⌘⇧C]] | Copy Name |
| [[⌘I]] | Show Info in Finder |
| [[⌘M]] | The context menu: Open With, Share, Move to Trash… |
| [[⌘K]] | Every action |

Drag a row out of the palette to drop the file somewhere else, like dragging it from Finder.

## Images

On an image file, [[⌘K]] adds:

- **Copy Text (OCR)** and **Scan QR Code**: see [Screenshots, OCR & QR](screen-tools.md).
- **Convert to PNG**, **JPEG**, **HEIC** or **TIFF**, and **Resize to 50%**. The new file is saved next to the original, which is never overwritten.

## Dropped and selected files

- Drop files from Finder onto the list and they become results, with the same actions.
- **Search Selection** does the same for the files selected in Finder. Give it a hotkey in **Settings → Commands & Hotkeys**.

> **Tip:** To jump to a folder you use all the time, make a [quicklink](quicklinks.md) whose link is the folder, such as `~/Projects`.
