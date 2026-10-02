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

Typing the keyword on its own shows the quicklink at the top with a hint to type a space, then your search.

![Typing "google": the quicklink first, then other matches](../images/quicklinks/keyword.png)

Quicklinks also show in root search by name or `#tag`. [[↵]] opens one in its browser or app and [[⌘↵]] copies its URL.

## Making a quicklink

Open **Settings → Quicklinks** and add one:

| Field | What it's for |
|---|---|
| Name | What you search for |
| Keyword | What you type before your text, such as `gh` |
| Link | A web URL, an app deep link (`notion://…`, `slack://…`, `vscode://…`), or a file or folder (`~/Projects`). **Choose File or Folder…** picks one |
| Open with | Any app, or the default app for that link |
| Tags | Comma-separated, searchable as `#tag` |

`{argument}` in the link is replaced by what you type after the keyword. In web links it's URL-encoded for you. Use **Try it** at the bottom of the editor to test it before you save.

### Placeholders in links

Links take the same [placeholders as snippets](snippets.md#placeholders), filled in when the link opens:

| Link | Opens |
|---|---|
| `https://github.com/search?q={selection}` | A search for the text selected in the app you were in |
| `https://translate.google.com/?text={clipboard}` | The clipboard, translated |
| `https://calendar.google.com/r/day/{date format="yyyy/M/d" offset="+1d"}` | Tomorrow in Google Calendar |
| `https://example.com/?q={argument default="news"}` | `news` when you type nothing after the keyword |

Every value is URL-encoded the way a query is (spaces and accents, but not `/`, `&` or `=`) unless you add `| raw`. For text that may hold `&` or `=`, add `| percent-encode`, which encodes everything but letters, digits and `-_.!~*'()`. What you type after the keyword fills every `{argument}`; asking for several different arguments isn't supported in links yet.

![Settings → Quicklinks](../images/settings/quicklinks.jpg)

## Bangs or quicklinks?

[Bangs](../getting-started/search.md#what-root-search-finds) already cover about 13,000 sites (`!gh wox`, `!yt lofi`) and need no setup. Make a quicklink when you want your own keyword, a site that has no bang, an internal tool, a deep link into an app, or a folder.

## Privacy

Quicklink, bang and URL rows show the site's icon. It's fetched only from the site itself, never from a third-party icon service, and never for domains in your private list (**Settings → Privacy & Permissions → Favicons**). See [Privacy & Security](../reference/privacy.md).

## Importing

**Settings → Import** brings quicklinks over from Raycast (its export file), Wox web searches and Alfred custom searches.
