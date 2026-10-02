---
title: Snippets
order: 3
summary: Text you type often, such as a signature, an address or a shrug, saved once and pasted from the palette or expanded as you type.
---

# Snippets

## Opening them

- Type `sn` or `snip` and a space, or run **Search Snippets**.
- Snippets also show up in root search by name, keyword, tag or text, so typing `shrug` finds the Shrug snippet.

![Search Snippets with a preview of the expanded text](../images/snippets/snippets.png)

## Keys

| Keys | Action |
|---|---|
| [[↵]] | Paste Snippet into the app you were in |
| [[⌘↵]] | Copy Snippet |
| [[⇥]] | Filter by tag |
| [[⌘K]] | More, including **Edit Snippets…** |

The preview shows the text with its placeholders already filled in, and the Information table shows the name, keyword and the placeholders you can use.

## Making a snippet

Open **Settings → Snippets** and add one. Each snippet has:

- a **name**, which is what you search for;
- an optional **keyword** such as `;sig`, for expansion;
- optional **tags** (comma-separated, such as `email, work`), searchable as `#email`;
- the **text**, with a live preview under it.

You can also save any clipboard item as a snippet with [[⌘S]] in [Clipboard History](clipboard-history.md).

### Placeholders

| Placeholder | Becomes |
|---|---|
| `{date}` | Today's date, such as Oct 1, 2026 |
| `{time}` | The time, such as 2:37 PM |
| `{datetime}` | Both |
| `{clipboard}` | The text on the clipboard |
| `{uuid}` | A new lowercase UUID |

## Expanding as you type

Turn on **Settings → Snippets → Expand keywords as I type**. Then typing a snippet's keyword in any app replaces it with the snippet's text.

- It needs **Input Monitoring** permission; BetterPalette only watches for your keywords.
- It never expands in password fields.
- It pauses while a VM or remote-desktop app is in front. See [Search, Keywords & Favorites](../getting-started/search.md#in-vms-and-remote-desktops).

> **Tip:** Start keywords with a character you never type otherwise, such as `;`, so `;date` expands but "date" doesn't.

## Importing

**Settings → Import** can bring snippets over from Raycast (its export file), Alfred and macOS Text Replacements.

![Settings → Snippets](../images/settings/snippets.jpg)
