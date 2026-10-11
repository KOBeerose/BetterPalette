---
title: Clipboard History
order: 2
summary: Everything you copy, searchable and ready to paste again. Encrypted on disk, with text recognition for images, and password managers left out.
---

# Clipboard History

## Opening it

- Press [[⌃⌥V]], or your palette hotkey twice.
- Type `cb` or `clip` and a space in root search; anything after the space searches the history right away.
- Run **Clipboard History** from root search, or pick from **Recent Copies** in the menu-bar icon's menu.

![Clipboard History: the list on the left, a preview and its Information table on the right](../images/clipboard-history/history.png)

## Finding things

- Type to search. Images are searchable by the text in them, recognised on the Mac.
- The filter bar above the list narrows it to **All**, **Text**, **Link**, **Email**, **Image**, **File** or **Color**. **Email** shows the text items that are one e-mail address and nothing else. Click a filter, or press [[⇥]] or [[⌘T]] to step through them.
- Pinned items stay at the top, under **Pinned**. The rest are grouped into **Today**, **Yesterday** and **Earlier**, newest first.

The preview shows the item in full: text, images, files, colours, and links with the site's icon. The **Information** table under it lists the app it came from, the type, when you copied it, and its size (characters and words, or image dimensions). Text copied with formatting also shows its **Formats** (Text, HTML, RTF).

## Keys

| Keys | Action |
|---|---|
| [[↵]] | **Paste to** the app you were in, with its formatting. With **Primary action** set to Copy, ↵ copies and [[⌘↵]] pastes |
| [[⌘↵]] | Copy to the clipboard, with its formatting |
| [[⇧↵]] | Paste as plain text. On an image, pastes the text in the image |
| [[⌘⇧V]] | Paste as Rich Text (items copied with formatting) |
| [[⌘1–9]] | Paste one of the visible items |
| [[⌘P]] | Pin or unpin |
| [[⌘D]] or [[⌃X]] | Delete |
| [[⌃⇧X]] | Delete all unpinned items |
| [[⌘E]] | Edit… a text, link or colour item |
| [[⌘S]] | Save as Snippet |
| [[⌘O]] | Open Link, or open a copied file |
| [[⌘⇧O]] | Show a copied file in Finder |
| [[⌘⇧C]] | Copy OCR Text: the text recognised in an image. Rest the pointer on it in the footer to preview the text; **Text (OCR)** under Information says whether any was found |
| [[⌘T]] | Filter by Type |
| [[⌘K]] | Every action |

**Edit…** opens the full text in a small editor window; saving writes it back, still encrypted. An edited item pastes as plain text: its formatting was the old text's.

Links have **Save as Quicklink** in [[⌘K]]: a name and an optional keyword, and it's a [quicklink](quicklinks.md).

On Windows, [[Ctrl+K]] also has:

- **Paste as PNG** on images: the picture goes in as a `.png` file (with the picture beside it), for chat apps, upload fields and File Explorer, which take files rather than pictures. The file is deleted 10 minutes later.
- **Share…**: Windows' share sheet (Nearby Sharing, Mail, Teams and other apps) with the text, the link, the picture as a PNG file, or the copied files.
- **Delete Items from the Last Hour** and **Delete Items from the Last 24 Hours**: everything copied in that time, except pinned items.
- **Send to AI Chat** ([[Ctrl+Shift+A]]): see [AI](../ai/ai.md).

Also on Windows, when an app copies several times within half a second, only its last copy is kept as one item (several files copied in steps add up into one item). Switch it off in **Settings → Clipboard History → Copies at the same moment are one item**.

## Formatting

Text copied from Pages, Safari, Mail or Word keeps its formatting: the HTML and RTF that came with it are stored next to the text (encrypted the same way, up to 1 MB an item) and go back on the clipboard when you paste or copy the item. [[⇧↵]] pastes the text alone. Copying the same text again with formatting updates the item; a plain copy of it leaves the formatting as it was.

Pasting needs Accessibility permission. Without it, BetterPalette copies the item instead and you paste it yourself.

## What is never recorded

- Copies that apps mark as concealed or transient, which is what password managers do.
- Anything copied in 1Password, Keychain Access or Bitwarden, plus any app you add to the list.
- Copies made by Raycast extensions that mark them concealed.

The same goes for formatting: it's only read from copies that pass these checks.

## Settings

**Settings → Clipboard History**:

| Setting | What it does |
|---|---|
| Record clipboard history | The main switch |
| Keep items forever | Nothing is deleted for its age. A limit your organization sets still applies (the toggle is then off and locked) |
| Keep items for | 1 to 365 days; 30 by default. Pinned items are kept whatever their age, and at most the latest 1,000 unpinned items are kept |
| Open with | The Clipboard History hotkey |
| Primary action | What [[↵]] does: **Paste** (the default) or **Copy**; [[⌘↵]] does the other |
| Text in images | **Read when idle** (the default): the text in new images is recognised on the Mac once you stop copying for a moment. **Off**: only when you ask, with **Copy OCR Text** in [[⌘K]] |
| Never record copies from | Apps whose copies are skipped. **Add App…** adds one |
| Delete All Unpinned Items | Clears the history, keeping pins |

## Where it's stored

The history lives in `~/Library/Application Support/BetterPalette/clipboard.sqlite`, readable only by you. Text, images and formatting are encrypted with AES-GCM. The key is kept in `secrets.json` in the same folder, also owner-only, and never goes into settings backups. The database on its own reveals only the type, source app and time of each item.

> **Tip:** Moving from Maccy? **Settings → Import & Export** reads Maccy's history (read-only) and adds it here.
