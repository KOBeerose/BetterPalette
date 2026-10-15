---
title: Quicklinks
order: 4
summary: A keyword for a site search, an app deep link, a file or a folder. Type the keyword and your text, press Return, and you're there.
---

# Quicklinks

## Using one

Type a quicklink's keyword, a space and what you're looking for: `google cats` searches Google for cats. A quicklink with no `{argument}` in its link just opens.

Two come with the app:

| Name | Keyword | Link |
|---|---|---|
| Search DuckDuckGo | `ddg` | `https://duckduckgo.com/?q={argument}` |
| Search Google | `google` | `https://google.com/search?q={argument}` |

Typing the keyword on its own shows the quicklink at the top with a hint to type a space, then your search (for links that take one).

![Typing "google": the quicklink first, then other matches](../images/quicklinks/keyword.png)

Quicklinks also show in root search by name or `#tag`. [[↵]] opens one in its browser or app and [[⌘↵]] copies its URL.

On Windows, **Search Quicklinks** lists all of them by name, filtered by name, keyword, link or `#tag` as you type, and every quicklink has **Copy Name** ([[Ctrl+Shift+C]]) in [[Ctrl+K]].

### Prefer an open tab (Windows)

With **Settings → Quicklinks → Prefer an open tab** on, opening a web quicklink first looks for a browser window that already shows that page (Edge, Chrome, Brave, Vivaldi, Arc or Firefox) and brings that window to the front instead of opening another tab. The address is compared without `www.`, a trailing slash or the `#part`, and `http` and `https` count as the same.

BetterPalette reads the browsers the way a screen reader does, and only reads: it never clicks a tab. So only the tab each window is showing counts; a page open in a background tab opens again. Private windows (InPrivate, Incognito, Private Browsing) are never read. If no window matches within about a second and a half, the link opens as usual. It's off by default.

## Making a quicklink

Open **Settings → Quicklinks** and add one:

| Field | What it's for |
|---|---|
| Name | What you search for |
| Keyword | What you type before your text, such as `gh` |
| Link | A web URL, an app deep link (`notion://…`, `slack://…`, `vscode://…`), or a file or folder (`~/Projects`). **Choose File or Folder…** picks one |
| Open with | Any app, or the default app for that link |
| Tags | Comma-separated, searchable as `#tag` |
| Icon | Empty for the automatic one (the site's icon, the file's or the app's); an emoji such as 🚀; or an image file (png, jpg, gif, ico, icns, heic). **Choose Image…** picks one. A web address is never an icon |

`{argument}` in the link is replaced by what you type after the keyword. In web links it's URL-encoded for you. Use **Try it** at the bottom of the editor to test it before you save.

### Placeholders in links

Links take the same [placeholders as snippets](snippets.md#placeholders), filled in when the link opens:

| Link | Opens |
|---|---|
| `https://github.com/search?q={selection}` | A search for the text selected in the app you were in |
| `https://translate.google.com/?text={clipboard}` | The clipboard, translated |
| `https://calendar.google.com/r/day/{date format="yyyy/M/d" offset="+1d"}` | Tomorrow in Google Calendar |
| `https://example.com/?q={argument default="news"}` | `news` when you type nothing after the keyword |

Every value is URL-encoded the way a query is (spaces and accents, but not `/`, `&` or `=`) unless you add `| raw`. For text that may hold `&` or `=`, add `| percent-encode`, which encodes everything but letters, digits and `-_.!~*'()`. What you type after the keyword fills the `{argument}`.

### Several arguments

A link can ask for more than one thing, each with a default or a list of options:

```
https://github.com/{argument name="repo" default="kobetools/betterpalette"}/issues?q=is:{argument name="state" options="open, closed, all"}
```

Pick it and each one is asked in turn, in the search field: the default is filled in (type over it, or [[↵]] to keep it), and options are rows to choose from. Text typed after the keyword (`ghi core`) answers the first; the rest are asked. A link with one plain `{argument}` and no keyword asks for it the same way. The editor lists what a link **Asks for**.

![Settings → Quicklinks](../images/settings/quicklinks.jpg)

## Saving pages as quicklinks

- **Create Quicklink from Browser Tab**, from root search over Safari, Chrome, Arc, Edge, Brave, Vivaldi or Firefox: it reads the address and title of the tab in front, then asks for a name (the page's title, prefilled) and an optional keyword. Safari and the Chrome family are asked with one Apple Event; macOS asks once whether BetterPalette may control that browser. Firefox's address bar is read with the Accessibility permission. Nothing is read until you run the command.
- A typed web address: [[⌘S]] (**Save as Quicklink**) on its **Open** row.
- A link in [Clipboard History](clipboard-history.md): **Save as Quicklink** in [[⌘K]].

A page that's already a quicklink isn't added twice, and a keyword another quicklink has is left off.

## Bangs or quicklinks?

[Bangs](../getting-started/search.md#what-root-search-finds) already cover about 13,000 sites (`!gh wox`, `!yt lofi`) and need no setup. Make a quicklink when you want your own keyword, a site that has no bang, an internal tool, a deep link into an app, or a folder.

## Privacy

Quicklink, bang and URL rows show the site's icon. It's fetched only from the site itself, never from a third-party icon service, and never for domains in your private list (**Settings → Privacy & Permissions → Favicons**). See [Privacy & Security](../reference/privacy.md).

## Importing

**Settings → Import & Export** brings quicklinks over from Raycast (its export file, with the aliases and hotkeys you gave them), Wox web searches and Alfred custom searches. **Export → Quicklinks…** saves yours as a JSON file that BetterPalette on another Mac or on Windows imports, icons included.
