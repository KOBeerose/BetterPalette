---
title: Getting Started
order: 1
summary: Build the app from source, walk through the welcome tour, and pick the hotkey you'll press all day.
---

# Getting Started

## Install it

One command downloads the current build, checks it against the checksum the site publishes, installs it and opens it. Run it again later to update; your settings stay.

::: mac
In Terminal (Apple silicon, macOS 14 or later):

```bash
curl -fsSL https://betterpalette.kobeerose.workers.dev/install.sh | bash
```

It puts BetterPalette.app in `~/Applications`.
:::

::: windows
In PowerShell (Windows 10 or 11, 64-bit):

```powershell
irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex
```

It installs the .NET 10 Desktop Runtime with winget if the PC doesn't have it, puts BetterPalette in `%LOCALAPPDATA%\Programs\BetterPalette` with a Start menu shortcut, and starts it. To remove it: `$env:BP_UNINSTALL = 1; irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex` (your settings in `%LOCALAPPDATA%\BetterPalette` stay).
:::

The zips are also on the [site](https://betterpalette.kobeerose.workers.dev/#download), at `/download` (Windows) and `/download/mac`. The rest of this page is about building it yourself.

## What you need to build it

- A Mac with Apple silicon, on macOS 14 or later. Builds are arm64 only for now.
- The Xcode Command Line Tools (for `swiftc`) and Rust (`cargo`).
- Optional data that is read at build time and never committed:
  - **Bangs:** the ReBang database, by default `~/Coding/bang/public/bangs.*.json`. Point `BANGS_JSON` at another file if yours lives elsewhere. Without it, bangs are switched off.
  - **Brand icons:** a simple-icons checkout in `.examples/simple-icons`, which `bash scripts/fetch-examples.sh` creates. Set `SIMPLE_ICONS_DIR` to use another one. Without it, Brand Icons is empty.

## Build and install

From the repo:

::: mac
```bash
INSTALL=1 bash scripts/build-macos.sh
```
:::

::: windows
```powershell
.\windows\build.ps1 -Bangs $HOME\Coding\bang\public -Install
```

See [Windows](../reference/windows.md) for what the Windows version covers and its test checklist.
:::

This builds the Rust core and the app, signs it, copies it to `~/Applications/BetterPalette.app` and launches it. The build signs with your "KobeTools Dev" identity when the Keychain has one, and ad hoc otherwise.

Other ways to run the build script:

| Command | What it does |
|---|---|
| `bash scripts/build-macos.sh` | Builds into `build/` without installing |
| `BUILD_DIR=$PWD/build-mine bash scripts/build-macos.sh` | Builds into a scratch folder, so parallel builds don't collide |
| `bash scripts/test.sh` | Runs the full release checks (core tests, build, self-test, sandbox, snapshots, memory) |

There is no updater. To update, run the install command again (or pull the repo and rebuild).

> **Note:** Only one copy runs at a time. Launching the app again (from Finder, `open` or the login item) just shows the running one.

## The welcome tour

The first launch opens a short tour. You can open it again later from the menu-bar icon (**Welcome Tour…**) or from **Settings → About → Show Welcome Tour…**.

![The first page of the welcome tour](../images/getting-started/tour-welcome.png)

1. **Welcome.** What BetterPalette is.
2. **Pick your hotkey.** Choose [[⌘Space]], [[⌃⌥Space]] or [[⌥Space]], or record your own, and choose whether it launches at login.
3. **Choose your features.** Click the tiles to switch Clipboard History, !bangs, System Commands, Window Commands, Snippet Expansion and System Settings search on or off.
4. **Permissions.** Only for the features you picked. **Grant** opens the right System Settings pane, with a small tile you drag into the list.
5. **AI.** Pick a provider, or leave AI off. See [AI](../ai/ai.md).
6. **Import.** Bring quicklinks, snippets, aliases, hotkeys and clipboard history over from Raycast, Wox, Alfred, Maccy or macOS Text Replacements, or a BetterPalette export from another computer. Importing only reads from those apps.
7. **You're all set.** Press your hotkey to close the tour and open the palette.

![Choosing features in the tour. The ones that need a permission say so](../images/getting-started/tour-features.png)

![The permissions step lists only what your features need](../images/getting-started/tour-permissions.png)

## Your hotkey

The default is [[⌃⌥Space|Ctrl+Space]]. You can change it any time in **Settings → General → Hotkeys**.

- **Clipboard History** has its own hotkey, [[⌃⌥V]] by default. Pressing the palette hotkey twice also opens it.
- **Double-tap to open:** in Settings → General you can also open the palette by double-tapping [[⌘]], [[⌥]], [[⇧]] or [[⌃]]. It's off by default.
- **Using [[⌘Space]]:** first turn off Spotlight's shortcut in **System Settings → Keyboard → Keyboard Shortcuts → Spotlight**.

Hotkeys use the system's hotkey API, so they need no permission.

![The last step of the tour shows your hotkey on a keyboard](../images/getting-started/tour-done.png)

## The menu-bar icon

The icon in the menu bar opens a menu with:

- Open BetterPalette and Clipboard History, with their hotkeys.
- Your next meeting (with **Join** when it has a meeting link), once Calendar access is granted.
- **Recent Copies**, a submenu of your latest clipboard items.
- **Caffeinate**, which keeps the Mac awake (☕ shows in the menu bar while it's on).
- A count of indexed apps, settings panes and bangs, then **Reload**, **Settings…** ([[⌘,]]), **Welcome Tour…** and **Quit BetterPalette**.

You can hide the icon in **Settings → General → Startup**.

## Next steps

- [Launcher Basics](launcher.md): the keys you'll use every day.
- [Search, Keywords & Favorites](search.md): what you can type.
- [Settings Tour](../reference/settings.md): every page of Settings.
