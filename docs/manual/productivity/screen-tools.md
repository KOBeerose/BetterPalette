---
title: Screenshots, OCR & QR
order: 1
summary: Copy the text out of anything on screen, read QR codes, find a screenshot by what's in it, and pick a colour.
---

# Screenshots, OCR & QR

All of this runs on your Mac with Apple's Vision framework. Nothing is uploaded.

::: windows
> **Note:** On Windows, OCR uses the system's own text recognition. There are no QR code commands: Windows has no QR decoder built in, and BetterPalette adds no packages to get one. See [Windows](../reference/windows.md).
:::

## Text and QR codes

| Command | What it does |
|---|---|
| **Copy Text from Screen** | Drag out an area of the screen; its text is copied |
| **Scan QR Code on Screen** | Drag out an area with a QR code; its content is copied |
| **Copy Text from Clipboard Image** | The text in the image on the clipboard |
| **Scan QR Code in Clipboard Image** | The QR code in the image on the clipboard |

For a screen area you get macOS's own crosshair: drag to select, or [[Esc]] to cancel. BetterPalette only sees the area you drag out, never the rest of the screen. The first time, macOS asks for **Screen Recording** permission.

When a QR code holds a web link, the palette opens with that link as the search, so [[↵]] opens it. Any other content is just copied. A HUD tells you what was found; if an area has text but no QR code (or the reverse), it says which command to try instead.

![Typing "clip" also lists the clipboard-image commands](../images/search/keyword-preview.png)

### On image files and clipboard items

- Image files in [Files](../core-features/files.md): [[⌘K]] → **Copy OCR Text** or **Scan QR Code**.
- Images in [Clipboard History](../core-features/clipboard-history.md) are recognised in the background. Their text is searchable, [[⌘⇧C]] copies it, and [[⇧↵]] pastes it.

## Search Screenshots

**Search Screenshots** shows your screenshots as a grid of thumbnails, four to a line with the name and date under each, newest first. You can search them by name, by date and by the text in them.

- The folder is the one macOS saves screenshots to (the Desktop unless you changed it); there, only files named like screenshots count. Settings → General → Screenshots → **Add Folder…** adds the folders other capture apps save to (CleanShot, Shottr, a shared folder), where every picture counts.
- Text recognition runs in the background the first time you open it. The recognised text is kept in memory only and never written to disk, since screenshots can contain anything. The bottom-left pill says whether the selected screenshot has text.
- The arrow keys move around the grid. [[↵]] opens a screenshot and the usual file actions apply; you can also drag a tile into another app.
- [[⌘K]] adds **Paste Image**, **Copy Image** and **Copy Text in Screenshot**.

Every word you type must be in the name, the text or the date. In front of a word, `name:`, `text:` and `date:` look in one place only, and quotes keep words together:

| Search | Finds |
|---|---|
| `name:invoice` | "invoice" in the file name |
| `text:"total due"` | Those words, together, in the screenshot |
| `date:today`, `date:yesterday` | Taken today, yesterday |
| `date:2026-10`, `date:2026-10-05` | That month, that day |
| `date:october`, `date:friday` | Any October, any Friday |

Thumbnails are made in the background as tiles come into view, kept in memory up to 24 MB, and dropped when the palette closes.

**Paste Latest Screenshot** pastes the newest screenshot (from the same folders) as an image into the app you were in, without opening the palette. Give it a hotkey in Settings → Commands & Hotkeys.

::: windows
> **Note:** On Windows the screenshots are those in Windows' Screenshots folder (Win+PrtScn, the Snipping Tool), and [[Ctrl]] stands for [[⌘]].
:::

## Pick Color

**Pick Color** samples a colour from anywhere on screen with macOS's magnifying loupe and copies its hex code. It needs no Screen Recording permission. To convert a colour you already have, type it into the search; see [Calculator & Answers](../core-features/calculator.md#colours).

## Ask AI about the screen

To ask a question about what's on screen rather than just copy its text, use **Ask AI About Screen Area**, **Front Window** or **Screen**. See [AI](../ai/ai.md#screen-awareness).
