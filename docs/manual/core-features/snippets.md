---
title: Snippets
order: 3
summary: Text you type often, such as a signature, an address or a shrug, saved once and pasted from the palette or expanded as you type, with dates, the clipboard and fill-in fields.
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
| [[⌘P]] | Pin or unpin: pinned snippets come first, under **Pinned** |
| [[⌘E]] | Edit Snippet: opens Settings → Snippets with it selected |
| [[⌘D]] | Duplicate Snippet |
| [[⌘N]] | Create Snippet |
| [[⌃X]] | Delete Snippet (asks first) |
| [[⇥]] | Filter by tag |
| [[⌘K]] | All of the above |

The preview shows the text with its placeholders filled in. Nothing is read for it: the clipboard shows as ‹clipboard›, the selection as ‹selection›, and an argument as its default or its name. The Information table lists the arguments the snippet will ask for.

## Making a snippet

**From the palette:** type the text in Search Snippets and press [[↵]] on **Create Snippet “…”**, or press [[⌘N]]. With nothing typed, it uses the text on the clipboard. The root command **Create Snippet** does the same from the clipboard. You're then asked for a name (the first line is filled in) and an optional keyword, right in the search field.

**In Settings → Snippets**, the list on the left has a search field and **+**; pinned snippets come first, and each row shows the first line of the text and the keyword. Right-click a row to pin, duplicate or delete it. The selected snippet has:

- a **name** at the top, which is what you search for, with Pin, Duplicate and Delete beside it;
- an optional **keyword** such as `;sig`, for expansion;
- optional **tags** (comma-separated, such as `email, work`), searchable as `#email`;
- the **text**, in an editor that colours `{placeholders}`. **Insert Placeholder** puts one where the cursor is;
- a **preview** of what it pastes now (arguments with their defaults).

You can also save any clipboard item as a snippet with [[⌘S]] in [Clipboard History](clipboard-history.md).

### Formatted snippets (Windows)

A snippet can keep the formatting it was copied with: bold, colours, links, lists. Save a formatted clipboard item as a snippet ([[⌘S]], Ctrl+S on Windows), or press **Use formatted text from clipboard** in the snippet editor. The plain text stays what you search and edit; the list in Settings marks the snippet "formatted".

- Pasting it gives apps that take formatting (Word, Outlook, OneNote, a browser's editor) the formatted version and the rest the plain text. **Paste as Plain Text** (Shift+↵ in Search Snippets) leaves the formatting out.
- Placeholders work in the formatted version too, with the same values as in the text.
- Changing the text in the editor removes the formatting when you save, since it would no longer match; **Remove formatting** does it on purpose.
- The Mac pastes only the text. Its saves keep the formatting, but changing a formatted snippet's text on the Mac leaves the old formatting with it: use **Remove formatting** on Windows afterwards.

### Search Snippets and sounds (Windows)

- **Settings → Snippets → Primary action** makes [[↵]] copy the snippet instead of pasting it; Ctrl+↵ then pastes.
- **Sound after expanding** plays one of Windows' sounds when a typed keyword has been replaced. It's off unless you pick one.

## Placeholders

Placeholders use Raycast's syntax, so snippets imported from Raycast keep working. Anything in braces that isn't one of these (`{foo}`, JSON, code) is left as typed.

| Placeholder | Becomes |
|---|---|
| `{cursor}` | Nothing; the caret lands here after the paste. Only the first one counts |
| `{clipboard}` | The text on the clipboard |
| `{clipboard offset=1}` | The copy before it in [Clipboard History](clipboard-history.md) (`offset=2` the one before that, and so on). Needs Clipboard History on |
| `{selection}` | The text selected in the app you were in |
| `{date}` | Today's date, such as Oct 1, 2026 |
| `{time}` | The time, such as 2:37 PM |
| `{datetime}` | Both |
| `{day}` | The weekday, such as Thursday |
| `{uuid}` | A new lowercase UUID |
| `{argument name="tone"}` | A value you're asked for when the snippet is inserted (see below) |
| `{snippet name="Signature"}` | Another snippet's text, with its own placeholders filled in |
| `{calculator "2*(3+4)"}` | The answer, as the [calculator](calculator.md) gives it: `14`. Units work too (`{calculator "5 km to mi"}`). On its own, `{calculator}` works out the sum on the clipboard. Windows for now |
| `{browser-tab}` | The page in the front browser tab, as Markdown. `format="text"` for plain text, `format="html"`, or `format="url"` for its address. Windows for now: see below |

### The browser tab (Windows)

`{browser-tab}` reads the browser window that's in front (Edge, Chrome, Brave, Vivaldi, Arc or Firefox) the way [Raycast extensions](../extensions/extensions.md) read it: through Windows' accessibility interface, without switching tabs or clicking anything. Private windows (InPrivate, Incognito, Private Browsing) are never read. With no browser open, a private window in front or a page that takes longer than 8 seconds, the placeholder is left empty and a note says why. `selector=` (part of a page) isn't available on Windows. It works in snippets, quicklinks (`https://web.archive.org/save/{browser-tab format="url" | raw}`) and AI commands (`Summarize this page: {browser-tab}`, which then needs no selection).

### Dates

`{date}`, `{time}`, `{datetime}` and `{day}` take three options:

| Option | Example | Result |
|---|---|---|
| `format` | `{date format="yyyy-MM-dd"}` | 2026-10-01. Unicode date patterns, as in Raycast: `EEEE` weekday, `MMM` short month, `HH:mm` 24-hour time. Put literal words in single quotes: `{date format="h:mm 'on' EEEE"}` |
| `offset` | `{date offset="+3d"}` | Three days from now. Units: `m` minutes, `h` hours, `d` days, `w` weeks, `M` months, `y` years. Combine them: `offset="+1M -2d"`. No space after the sign |
| `locale` | `{day locale="fr-FR"}` | jeudi |

### Arguments

A snippet with `{argument}`s asks for them before it's inserted: one question at a time in the search field, then the text is pasted.

| Option | What it does |
|---|---|
| `name="tone"` | The question's label. Every `{argument name="tone"}` in the snippet gets the same answer, so it's asked once |
| `default="happy"` | Filled in and selected, so [[↵]] keeps it and typing replaces it |
| `options="happy, sad, formal"` | The choices are listed as rows; pick one with ↑ ↓ and [[↵]] |

An `{argument}` without a name is its own question each time it appears. [[Esc]] cancels without inserting anything.

```
Hi {argument name="who"},

Thanks for {argument name="what" default="your message"}. I'll get back to you by {date format="EEEE" offset="+2d"}.
{cursor}
{snippet name="Signature"}
```

### Nested snippets

`{snippet name="…"}` finds the other snippet by name (or by keyword), ignoring case. Its arguments are asked along with the outer snippet's. A snippet that includes itself, directly or through others, stops there instead of looping; nesting stops after 8 levels.

### Modifiers

Add them after a pipe; they run left to right: `{clipboard | trim | uppercase}`.

| Modifier | Does |
|---|---|
| `uppercase` | ALL CAPS |
| `lowercase` | all lower case |
| `trim` | Removes spaces and line breaks at both ends |
| `percent-encode` | URL-encodes it, like `encodeURIComponent` (`a&b` → `a%26b`) |
| `json-stringify` | A JSON string, quotes included (`say "hi"` → `"say \"hi\""`) |
| `raw` | In quicklinks, skips the automatic URL-encoding |

### Elsewhere

The same placeholders work in [quicklink](quicklinks.md#placeholders-in-links) links and in the instructions of [AI commands](../ai/ai.md#ai-commands-on-selected-text) (there, `{argument}` takes its default; it isn't asked yet).

## Expanding as you type

Turn on **Settings → Snippets → Expand keywords as I type**. Then typing a snippet's keyword in any app replaces it with the snippet's text.

- It needs **Input Monitoring** permission; BetterPalette only watches for your keywords.
- It never expands in password fields.
- It pauses while a VM or remote-desktop app is in front. See [Search, Keywords & Favorites](../getting-started/search.md#in-vms-and-remote-desktops).
- A snippet with arguments opens the palette to ask for them, then pastes into the app you were typing in.
- The clipboard is put back as it was afterwards, and the expansion stays out of Clipboard History.

> **Tip:** Start keywords with a character you never type otherwise, such as `;`, so `;date` expands but "date" doesn't.

### Expansion options

**Expansion Options…** next to the toggle:

| Option | Choices |
|---|---|
| Expand | **Immediately** when the last character of the keyword is typed; or **after a space or punctuation**, which is then **kept** or **removed**. Waiting for a delimiter lets `;addr` and `;addr2` both work |
| Expand inside words | On: `;sig` expands anywhere, even in `abc;sig`. Off: only at the start of a word (after a space, punctuation, or a click) |
| Delay before pasting | None, Short, Medium, Long or Extra Long, for apps that miss the paste |
| Don't expand in | Apps where keywords never expand. 1Password, Bitwarden and Keychain Access are listed to begin with |

Return, Tab, the arrow keys and clicks end the word being typed, so they never complete a keyword.

## Importing

**Settings → Import & Export** can bring snippets over from Raycast (its export file), Alfred and macOS Text Replacements. **Export → Snippets…** saves yours as a JSON file that BetterPalette on another Mac or on Windows imports.

![Settings → Snippets](../images/settings/snippets.jpg)
