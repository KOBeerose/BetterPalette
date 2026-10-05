---
title: Emoji, Brand Icons & svgl
order: 6
summary: Paste an emoji, or copy a company's logo as SVG or PNG, without leaving the keyboard.
---

# Emoji, Brand Icons & svgl

## Emoji

Type `e` or `emoji` and a space, or run **Search Emoji**.

The grid shows 8 emoji per row: **Recently Used** first, then Unicode's groups (Smileys & Emotion, People & Body, Animals & Nature and so on). The selected emoji's name is in the bottom-left pill.

![The emoji grid](../images/emoji-and-icons/emoji-grid.png)

| Keys | Action |
|---|---|
| Arrow keys | Move around the grid |
| [[↵]] | Paste the emoji into the app you were in |
| [[⌘↵]] | Copy it |

Search matches macOS's own emoji names and Unicode's keywords, so `party` and `celebrate` both work.

**Ask AI for emoji:** when no name matches what you typed (say, `feeling lucky`), the grid offers to ask your AI provider, which suggests a few emoji and shows them first. It needs a provider; see [AI](../ai/ai.md).

## Brand Icons (built in)

Type `logo`, `brand` or `icons` and a space, or run **Search Brand Icons**. It searches about 3,300 logos from [simple-icons](https://simpleicons.org) (CC0), bundled in the app at build time, so it works offline.

![Brand Icons: Git, with its colour and source](../images/emoji-and-icons/brand-icons.png)

| Keys | Action |
|---|---|
| [[↵]] | Copy SVG |
| [[⌘↵]] | Copy PNG (512 px) |
| [[⇧↵]] | Paste SVG into the app you were in |
| [[⌘K]] | Also: Copy Brand Colour |

The preview shows the logo in its brand colour, with its name, slug, hex colour and source.

::: windows
> **Note:** On Windows, Brand Icons is a grid of logo tiles, six to a line, with the name under each logo. The arrow keys move around the grid, and the bottom-left pill shows the selected logo's colour and slug. The keys are the same, with [[Ctrl]] for [[⌘]].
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
