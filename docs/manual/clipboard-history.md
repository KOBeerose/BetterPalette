---
title: Clipboard History
section: Core features
order: 11
summary: Everything you copy, searchable and ready to paste again. Encrypted on disk, with text recognition for images, and password managers left out.
---

# Clipboard History

## Opening it

- Press [[⌃⌥V]], or your palette hotkey twice.
- Type `cb` or `clip` and a space in root search; anything after the space searches the history right away.
- Run **Clipboard History** from root search, or pick from **Recent Copies** in the menu-bar icon's menu.

![Clipboard History: the list on the left, a preview and its Information table on the right](images/clipboard.png)

## Finding things

- Type to search. Images are searchable by the text in them, recognised on the Mac.
- The filter bar above the list narrows it to **All**, **Text**, **Link**, **Image**, **File** or **Color**. Click a filter, or press [[⇥]] or [[⌘T]] to step through them.
- Pinned items stay at the top, under **Pinned**. The rest are grouped into **Today**, **Yesterday** and **Earlier**, newest first.

The preview shows the item in full: text, images, files, colours, and links with the site's icon. The **Information** table under it lists the app it came from, the type, when you copied it, and its size (characters and words, or image dimensions).

## Keys

| Keys | Action |
|---|---|
| [[↵]] | **Paste to** the app you were in |
| [[⌘↵]] | Copy to the clipboard |
| [[⇧↵]] | Paste as plain text. On an image, pastes the text in the image |
| [[⌘1–9]] | Paste one of the visible items |
| [[⌘P]] | Pin or unpin |
| [[⌘D]] or [[⌃X]] | Delete |
| [[⌃⇧X]] | Delete all unpinned items |
| [[⌘E]] | Edit… a text, link or colour item |
| [[⌘S]] | Save as Snippet |
| [[⌘O]] | Open Link, or open a copied file |
| [[⌘⇧O]] | Show a copied file in Finder |
| [[⌘⇧C]] | Copy Text: the text recognised in an image |
| [[⌘T]] | Filter by Type |
| [[⌘K]] | Every action |

**Edit…** opens the full text in a small editor window; saving writes it back, still encrypted.

Pasting needs Accessibility permission. Without it, BetterPalette copies the item instead and you paste it yourself.

## What is never recorded

- Copies that apps mark as concealed or transient, which is what password managers do.
- Anything copied in 1Password, Keychain Access or Bitwarden, plus any app you add to the list.
- Copies made by Raycast extensions that mark them concealed.

## Settings

**Settings → Clipboard History**:

| Setting | What it does |
|---|---|
| Record clipboard history | The main switch |
| Keep items for | 1 to 365 days; 30 by default. Pinned items are kept whatever their age, and at most the latest 1,000 unpinned items are kept |
| Open with | The Clipboard History hotkey |
| Never record copies from | Apps whose copies are skipped. **Add App…** adds one |
| Delete All Unpinned Items | Clears the history, keeping pins |

## Where it's stored

The history lives in `~/Library/Application Support/BetterPalette/clipboard.sqlite`, readable only by you. Text and images are encrypted with AES-GCM. The key is kept in `secrets.json` in the same folder, also owner-only, and never goes into settings backups. The database on its own reveals only the type, source app and time of each item.

> **Tip:** Moving from Maccy? **Settings → Import** reads Maccy's history (read-only) and adds it here.
