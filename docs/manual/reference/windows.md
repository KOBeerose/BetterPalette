---
title: Windows
order: 4
summary: The Windows version runs on the same Rust core as the Mac's, with the Mac's keys (Ctrl for ⌘), a Windows 11 look and its own Settings window.
---

# Windows

The Windows version is a WPF app on .NET 10 over the same Rust core as the Mac app, so ranking, frecency, aliases, bangs and the calculator behave the same on both. It uses no NuGet packages: Windows is reached directly, and the look comes from Windows itself (acrylic behind the palette, Mica and the Fluent theme in Settings).

> **Note:** It runs on the PC since 2026-10-03, and `windows/test.ps1` checks it on every change. A few things still need a person at the PC to try; the list is in `windows/README.md`.

## What it covers

- **Search:** apps (Start Menu, App Paths, Store apps), Windows Settings and Control Panel pages, bangs, quicklinks, files (Windows Search, by name or contents; type `~\` or `C:\` to browse folders), Brand Icons, emoji (a colour grid, as on the Mac), fonts and the keyboard shortcuts sheet.
- **Answers:** calculator, units, currency, colours, time zones, date maths and discounts, as two-half cards.
- **Clipboard History:** encrypted on the PC, with previews, filters, pins, Edit, Rename, the paste stack and searchable text in images.
- **Snippets and quicklinks:** the Mac's placeholders, and expansion as you type.
- **Windows and apps:** Switch Windows, Running Applications, window commands and layouts, Quit All, Auto Quit, Caffeinate.
- **System:** lock, sleep, sign out, restart, shut down, volume and media keys, microphone mute, Show Desktop, dark mode, hidden files, Copy Text from Screen and Pick Color.
- **Commands:** aliases and a hotkey per command, Hide from Search, favourites, pins, `betterpalette://` links.
- **Ask AI** with Ollama, an OpenAI-compatible server or Anthropic.

What's still Mac-only or not ported is tracked in `windows/PARITY.md`. Some things have no Windows equivalent: QR codes and HEIC output (no decoder or encoder built into Windows), Apple Intelligence, and Calendar and Contacts (Windows only shares them with packaged apps).

Raycast extensions are a first milestone: installed with `windows\install-extension.ps1`, run sandboxed in an AppContainer, without the Store, sign-in, AI or menu-bar commands yet (see [Raycast Extensions](../extensions/extensions.md)).

## Keys

The Mac's keys, with Ctrl in place of ⌘:

| Keys | What it does |
|---|---|
| [[Ctrl+Space]] | The palette. Press it again on an empty search for the clipboard |
| [[Ctrl+Alt+V]] | Clipboard History |
| [[Ctrl+K]] | All actions |
| [[Ctrl+1–9]] | Run a visible row |
| [[Alt+↑]] [[Alt+↓]] | Previous / next section |
| [[Shift+Tab]] | Put the selected title in the search |
| [[Ctrl+,]] | Settings |

Two differences: in Clipboard History and Snippets, delete is [[Ctrl+D]], because [[Ctrl+X]] stays Cut. Duplicate Snippet is [[Ctrl+Shift+D]].

## Settings

Settings looks like a Windows 11 app, in the style of PowerToys: a navigation pane with **Find a setting** ([[Ctrl+F]]), and pages of setting cards that follow your light or dark mode and accent colour. It covers General, Palette, Clipboard History, Quicklinks, Snippets, Window Management, Keywords & Aliases, AI and About.

The settings file can be shared with a Mac: Windows keeps its own hotkeys (`windowsHotkey`, `windowsClipboardHotkey`, `windowsCommandHotkeys`) and leaves the Mac's alone. One limit: the Mac drops keys it doesn't know when it saves, so Windows-only settings don't survive a save on the Mac.

## Newer on Windows

These arrived on Windows first; the Mac will follow.

**Clipboard History**
- Text copied with formatting is pasted back with it. Shift+↵ pastes plain text; Ctrl+Shift+V is "Paste as Rich Text".
- Settings → Clipboard History → Primary action: ↵ can copy instead of paste (Ctrl+↵ then pastes).
- The filter bar has Email: the addresses you copied.
- Keep items for → Unlimited never deletes by age (up to 1,000 items; your organization's limit still applies).
- Text in images: read when the PC is idle, or Off. Copy Text (OCR) in Ctrl+K reads one image whenever you ask.
- Copies from password managers, and anything an app marks as private, are never recorded: not the text, not its formatting.

**Quicklinks**
- A link can ask for several things: `https://github.com/{argument name="repo" default="core"}/issues?q=is:{argument name="state" options="open, closed"}`. Each is asked in turn; options are a list, defaults are filled in. Text typed after the keyword answers the first.
- Each quicklink can have its own icon: an emoji or an image file (Settings → Quicklinks → edit → Icon).
- "Create Quicklink from Browser Tab" saves the page in front in Edge, Chrome or Firefox: it asks for a name and a keyword.
- Ctrl+S on a typed web address saves it as a quicklink; a link in Clipboard History has "Save as Quicklink" in Ctrl+K.

**Export and import** (Settings → Import)
- Export saves your snippets, your quicklinks, or all settings as a JSON file. Secrets are never in it: no AI key, no MCP environments, no extension preferences, no clipboard.
- "Import a File…" takes those files back and keeps what you already have: duplicates are skipped. A Raycast export (JSON) also brings its aliases and hotkeys for the apps and commands that exist here.

**Script commands**
- More folders: Settings → Keywords & Aliases → More script folders.
- New, changed and deleted scripts show up on their own, within a second.

## Building and testing it

On the PC, from the repo:

```powershell
.\windows\build.ps1 -Bangs $HOME\Coding\bang\public -Install
.\windows\test.ps1
```

Prerequisites (Rust, the .NET 10 SDK, ReBang's bang file), what's implemented, where data lives and the step-by-step **PC test checklist** are in [`windows/README.md`](../../../windows/README.md#pc-test-checklist) in the repo.
