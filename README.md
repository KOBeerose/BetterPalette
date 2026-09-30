# BetterPalette

A private, native, fast keyboard launcher for macOS (Windows later). It's a Rust core (`core/`) with an AppKit shell (`macos/`). The plan, decisions and research are in [SCOPE.md](SCOPE.md), and the measured prototype is in `spike/`.

```bash
INSTALL=1 bash scripts/build-macos.sh   # build, sign (KobeTools Dev), install to ~/Applications, launch
```

## Using it

**Opening it:** ⌃⌥Space opens the palette. ⌃⌥V opens clipboard history. You can change both hotkeys in Settings (⌘, or the menu-bar icon).

**What you can type:**

| Type | You get |
|---|---|
| An app name | The app |
| A System Settings pane (`wifi`, `displays`) | That pane |
| `!yt lofi` or `lofi yt!` | A bang search (13k bangs, offline) |
| `2*(3+4)` | Calculator |
| `100 usd`, `$20`, `100 usd to eur` | Currency conversion (default CAD, ECB rates) |
| `5 km to mi`, `72 f to c`, `1 gb to mib` | Unit conversion |
| `google.com` | Opens it directly |
| `ddg <text>`, `google <text>` | Quicklinks |

**Keys in the palette:**

| Key | Action |
|---|---|
| ↵ | Main action |
| ⌘↵ | Second action |
| ⇧↵ | Third action |
| ⌘K | All actions |
| ⌘1–9 | Pick the nth result |
| ⌘A / ⌘C / ⌘X / ⌘V / ⌘Z | Edit the search text |
| Esc | Clear, then go back, then close |

**Modes** (from root search or the hotkey):
- **Clipboard History:** ⇥ cycles the type filter, ⌘P pins, ⌃X deletes.
- **Search Emoji**
- **Search SVG Logos**

**Empty search:** shows the date and time, your recent items and the built-in commands.

**Window commands** (Left Half, Maximize, and so on) are off by default. Turn them on in Settings → Features.

**Self-test:** `~/Applications/BetterPalette.app/Contents/MacOS/BetterPalette --selftest out.json` prints the top results for sample queries.
