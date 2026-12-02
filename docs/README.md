# docs/: the user manual

| Path | What |
|---|---|
| `manual/` | The manual's Markdown source. `index.md` is the welcome page; one folder per sidebar section (`getting-started`, `core-features`, `productivity`, `ai`, `extensions`, `reference`); screenshots in `images/<page>/` |
| `theme/` | The site's `style.css` and `search.js`, copied as they are |
| `managed/` | Templates for managed settings: `BetterPalette.admx` and `en-US/` (Windows Group Policy), `BetterPalette.mobileconfig` (macOS profile) |
| `install-from-source.md` | Build and install steps for the Mac and Windows |
| `site/` | The built manual (generated, gitignored) |

Build and view it (Python 3 standard library only):

```bash
bash scripts/build-docs.sh        # docs/manual -> docs/site/, then checks every internal link, anchor and image
open docs/site/index.html         # works from disk, no server needed
```

Source versus built site: edit only `docs/manual/` and `docs/theme/`. `docs/site/` is regenerated and not committed. `scripts/build-site.sh` builds the manual into the public site (`site/dist/manual/`), and `windows/build.ps1` copies it into the Windows app for F1.

Page extras: `[[⌘K]]` keycaps (`[[⌃⌥Space|Ctrl+Space]]` gives Windows its own keys), `::: mac` and `::: windows` blocks for one platform, `> **Tip:**` callouts, `{{shortcut-sheet}}`. An image alone in its paragraph becomes a framed screenshot. Page file names must be unique. Screenshots come from `BetterPalette --snapshot <dir>` so they never show personal folders. The Keyboard Shortcuts page is filled in from `macos/Sources/Palette.swift`.

Depth: [.agent/README.md](../.agent/README.md#definition-of-done).
