---
title: Emoji, Brand Icons & svgl
order: 6
summary: Paste an emoji, or copy a company's logo as SVG or PNG, without leaving the keyboard.
---

# Emoji, Brand Icons & svgl

## Emoji

Type `e` or `emoji` and a space, or run **Search Emoji**.

The grid shows 8 emoji per row: **Pinned** first, then **Recently Used**, then Unicode's groups (Smileys & Emotion, People & Body, Animals & Nature and so on). The selected emoji's name is in the bottom-left pill.

![The emoji grid](../images/emoji-and-icons/emoji-grid.png)

| Keys | Action |
|---|---|
| Arrow keys | Move around the grid |
| [[↵]] | Paste the emoji into the app you were in |
| [[⌘↵]] | Copy it |
| [[⇧↵]] | **Paste and Keep Open**: paste it, and the palette comes back on the same search and emoji, to paste another |
| [[⌘T]] | **Skin Tone…** for this emoji |
| [[⌘⇧P]] | **Pin Emoji** (or Unpin): pinned emoji come first in the grid |
| [[⌘⇧C]] | **Copy Code Point** (`U+1F44B U+1F3FD`) |
| [[⌘K]] | Also: **Add Keywords…** |

Search matches macOS's own emoji names and Unicode's keywords, so `party` and `celebrate` both work.

### Skin tones, pins and your own keywords

- **Default skin tone:** pick one in Settings → General → Emoji. Emoji are shown, pasted and copied in that tone wherever one applies: hands, people, and couples and handshakes (each person gets the tone). Families keep the default yellow.
- **One emoji's own tone:** [[⌘T]] lists the tones, each drawn on the emoji. **Default** follows Settings again; **None** keeps that emoji yellow even with a default set.
- **Your own keywords:** [[⌘K]] → **Add Keywords…** and type words (`ship launch`). Searching any of them, or the start of one, puts that emoji first. An empty answer removes them.
- Settings → General → Emoji lists the emoji you pinned, gave keywords or a tone of their own; the minus button forgets them.

The settings file keeps them as `emojiSkinTone`, `emojiSkinTones`, `emojiPins` and `emojiKeywords`.

On Windows, Settings → General → Emoji also has **Primary action** (what [[↵]] does: **Paste**, the default, or **Copy**; [[Ctrl+↵]] does the other) and **Emoji a line** (6 to 10; 8 by default: fewer are bigger).

**Ask AI for emoji:** when no name matches what you typed (say, `feeling lucky`), the grid offers to ask your AI provider, which suggests a few emoji and shows them first. It needs a provider; see [AI](../ai/ai.md).

## Brand Icons (built in)

Type `logo`, `brand` or `icons` and a space, or run **Search Brand Icons**. It searches about 3,400 logos from [simple-icons](https://simpleicons.org) (CC0), bundled in the app at build time, so it works offline.

Logos are a grid of tiles, six to a line, with the name under each, like the svgl grid. The arrow keys move around it ([[PgUp]] and [[PgDn]] jump three lines), and the bottom-left pill shows the selected logo's brand colour and slug. Near-black logos are drawn in the text colour, so they show in light and dark mode.

![Brand Icons](../images/emoji-and-icons/brand-icons.png)

| Keys | Action |
|---|---|
| [[↵]] | Copy SVG |
| [[⌘↵]] | Copy PNG (512 px) |
| [[⇧↵]] | Paste SVG into the app you were in |
| [[⌘K]] | Also: Copy Brand Colour |

::: windows
> **Note:** On Windows the keys are the same, with [[Ctrl]] for [[⌘]].
:::

> **Note:** Logos are trademarks of their owners. simple-icons draws each one in a single colour.

## svgl

[svgl](https://svgl.app) has full-colour logos, often with wordmarks and light and dark variants. BetterPalette runs Raycast's svgl extension, built from source (see [Raycast Extensions](../extensions/extensions.md)):

```bash
bash scripts/install-extension.sh svgl
```

Then type `svg` or `svgl` and a space, or run **Search SVG Logos**.

- Logos are drawn as a grid of tiles, with Recently Used first.
- [[⇥]] and [[⇧⇥]] change the category in the bottom-left pill (All, Software and the other svgl categories).
- [[↵]] copies the SVG text. [[⌘K]] lists the other copy actions.
- [[⌘⇧,]] opens its preferences: the default action, wordmark actions and your package manager.

![svgl's grid of logos](../images/emoji-and-icons/svgl.png)

## Other glyph tools

Other Raycast extensions that work well here: Unicode Symbols, Kaomoji Search and Emoji Kitchen (Emoji Mashups). They're installed the same way as svgl; see [Raycast Extensions](../extensions/extensions.md#what-works).
