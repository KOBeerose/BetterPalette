---
title: Script Commands
order: 2
summary: Turn any shell, Python or other script into a palette command by adding a few comment lines, in the same format Raycast uses.
---

# Script Commands

## How it works

Any executable file in a scripts folder with `@raycast.*` comment lines near the top becomes a command in root search. Existing Raycast script commands work without changes.

The main folder is `~/Library/Application Support/BetterPalette/scripts`. Point it somewhere else in **Settings → Commands & Hotkeys → Script Commands → Change Folder…**; **Show in Finder** in the same menu opens it.

**Add Folder…** in the same menu adds more folders, such as a clone of your team's scripts or Raycast's `script-commands` repo; each one is listed there with **Show in Finder** and **Remove from BetterPalette** (the folder itself is left alone). Only the files directly in each folder count, not subfolders. A script in two folders shows once. In `settings.json` they're `scriptsDirectories`, a list of paths (`~` works), the same key the Windows build uses.

Every folder is watched: a script you add, save, rename, make executable or delete shows up (or goes) in search on its own, about half a second later. Nothing else is rebuilt when a save doesn't change what search shows.

The first time the folder is created, BetterPalette puts an example in it, `hello.sh` ("Say Hello"). Edit it or delete it.

## Writing one

```bash
#!/bin/bash
# @raycast.schemaVersion 1
# @raycast.title Deploy Staging
# @raycast.mode compact
# @raycast.packageName Dev
# @raycast.icon 🚀
# @raycast.argument1 { "type": "text", "placeholder": "branch", "optional": true }

git -C ~/Projects/site push staging "${1:-main}" && echo "Deployed ${1:-main}"
```

Make it executable with `chmod +x`, and it's in search.

| Header | Meaning |
|---|---|
| `@raycast.title` | The command's name. Required |
| `@raycast.mode` | How output is shown; see below. `silent` if missing |
| `@raycast.packageName` | The subtitle in search. Optional |
| `@raycast.icon` | An emoji. Optional |
| `@raycast.argument1` | Ask for an argument before running. `placeholder` is the hint; `"optional": true` lets you run it empty |

Headers are read from the first 40 lines.

## Output modes

| Mode | What you see |
|---|---|
| `silent` | The palette closes; a HUD shows the last line of output, if there is one |
| `compact` | The palette closes; a HUD shows the last line, or "done" |
| `fullOutput` | All the output, in the palette. [[↵]] copies it |
| `inline` | The last line of output shows as the command's subtitle in search, refreshed every `refreshTime` (at least 10 s; every 10 min if unset) |

If the script exits with an error, the HUD says it failed and shows the last line.

## Running one

- Type its title and press [[↵]].
- With an argument, the palette first asks for it: type the text, then [[↵]] runs the script with it as `$1`.
- Give it an alias or a hotkey in **Settings → Commands & Hotkeys**, where scripts have their own group.

Scripts run in their own folder, with `/opt/homebrew/bin` and `/usr/local/bin` added to the `PATH`.

> **Warning:** Script commands are your own code, so they run as you, outside the extension sandbox, just as in Raycast. Only put scripts you trust in the folder.

> **Note:** The scripts folder isn't part of settings backups, because scripts often contain tokens.

![Settings → Commands & Hotkeys, with the Script Commands menu at the top right](../images/settings/commands.jpg)
