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
- **Ask AI** with Ollama, an OpenAI-compatible server or Anthropic: saved chats, a model picker, several providers, remote MCP servers and a translator ([AI](../ai/ai.md#saved-chats-models-and-the-translator-windows)).

What's still Mac-only or not ported is tracked in `windows/PARITY.md`. Some things have no Windows equivalent: QR codes and HEIC output (no decoder or encoder built into Windows), Apple Intelligence, and Calendar and Contacts (Windows only shares them with packaged apps).

Raycast extensions run sandboxed in an AppContainer, one Node process per command. Install them from the **Extension Store** command or Settings → Raycast Extensions → Browse Store; grids, AI, sign-in (OAuth), menu-bar commands (in the tray menu), window management, the browser's tabs and `runInTerminal` work as on the Mac. Native Swift modules don't exist on Windows (see [Raycast Extensions](../extensions/extensions.md)).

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

## On Windows first

These work on Windows today and aren't on the Mac yet.

**Files in root search.** Type three letters or more and up to five files show under **Files**, after apps and commands. The search runs in Windows Search a moment after you stop typing, so typing never waits for it. The empty search lists your five most recent files under **Recent Files**. Settings → General → Files and fallbacks switches either off, chooses the folders to search (your home folder if none) and includes hidden files.

**Fallback commands.** The rows under "Use … with…" at the bottom of root search are yours to choose and order in Settings → General → Fallback commands: Search Files, Ask AI, the web search, and any quicklink that takes an `{argument}`.

**Shortcut conflicts.** Settings won't give the main or clipboard hotkey keys that another BetterPalette command already has, and says which. If two commands end up on the same keys, or Windows refuses a hotkey because another app holds it, Settings → General lists it under **Shortcut conflicts**.

**Double-taps and left/right hotkeys.** Any hotkey box (Open BetterPalette, Clipboard History, and every command's in Settings → Keywords & Aliases) also takes:

| Press in the box | Recorded as | Goes off when |
|---|---|---|
| A modifier twice, alone | `Ctrl Ctrl` | you tap either Ctrl twice quickly |
| A right-hand modifier twice | `RightAlt RightAlt` | you tap right Alt twice; the left one does nothing |
| A right-hand modifier once, then wait | `RightCtrl` | you tap right Ctrl alone |
| Keys with a right-hand modifier | `RightAlt+Space` | right Alt and Space; left Alt+Space stays the app's |

A left-hand modifier records as either side, because that's what hands do without thinking; type `LeftCtrl+K` or `LeftAlt LeftAlt` in `settings.json` for the left side only. AltGr counts as right Alt. These need a low-level keyboard hook, which is on only while one of them is set; it looks only at which key went down or up, and keeps nothing. Conflicts understand them: `RightAlt+Space` clashes with `Alt+Space`, and `RightCtrl` with `Ctrl Ctrl`.

**Root search keys:**

| Keys | What it does |
|---|---|
| [[Ctrl+Shift+D]] | Disable the selected command (hide the selected app). Settings → Keywords & Aliases → Disabled commands enables it again |
| [[Shift+Esc]] | Back to root search from any mode. Raycast's ⌘Esc; [[Ctrl+Esc]] is the Start menu on Windows |
| [[Alt+J]] [[Alt+K]] | Next / previous row, like [[Ctrl+N]] [[Ctrl+P]]. Raycast's ⌃J ⌃K; [[Ctrl+K]] is the action panel here |
| [[Ctrl+Alt+↑]] [[Ctrl+Alt+↓]] | Move a favorite up or down, on the empty search |
| [[Ctrl+Y]] | **Quick Look**: the selected file or clipboard item, large, over the list. Raycast's ⌘Y |

Quick Look works on files anywhere they're listed (root search, Search Files, Recent Files, Search Screenshots) and on clipboard items: pictures at the size they fit, text files' first 256 KB, a folder's contents, Explorer's thumbnail for everything else (a PDF's first page), and copied text, images and colours. [[↑]] [[↓]] move the selection and it follows; [[PgUp]] [[PgDn]] scroll a text; [[Ctrl+Y]] or [[Esc]] close it. [[Ctrl+Y]] is also Redo in a text field: right after [[Ctrl+Z]] in the search it still redoes ([[Ctrl+Shift+Z]] always does).

[[Ctrl+K]] on a result also has **Copy Deeplink** (a `betterpalette://run?action=…` link that runs it). **Reset Search History** forgets the past searches [[↑]] recalls.

**Emoji.** Pick a default skin tone in Settings → General → Emoji. On any emoji, [[Ctrl+K]] has **Skin Tone…** ([[Ctrl+T]]) for that one emoji, **Pin Emoji** ([[Ctrl+Shift+P]], pinned emoji come first in the grid), **Add Keywords…** (your own words to find it by), **Paste and Keep Open** ([[Shift+↵]]) and **Copy Code Point** ([[Ctrl+Shift+C]]).

**Screenshots.** In Search Screenshots, `name:`, `text:` and `date:` look in one place only: `name:invoice`, `text:"total due"`, `date:today`, `date:yesterday`, `date:2026-10`, `date:friday`. **Paste Latest Screenshot** pastes the newest one into the app you were in. Settings → General → More screenshot folders adds folders (ShareX, a OneDrive folder) to both. Search Screenshots is a grid of thumbnails, four to a line with the name and date under each; the bottom-left pill says whether the selected one has text ([[Ctrl+K]] copies it). The arrow keys move around the grid.

**Brand Icons as a grid.** Brand Icons shows logo tiles, six to a line with the name under each, like the svgl grid. The arrow keys move around it; the bottom-left pill shows the selected logo's colour and slug. [[↵]], [[Ctrl+↵]], [[Shift+↵]] and [[Ctrl+K]] do what they do on the Mac.

**Root search options.**
- **Search sensitivity** (Settings → General → Search): **Low** shows every match, letters in order anywhere (`chrm` finds Chrome); **Medium** wants runs of letters or word starts (`clhi` finds Clipboard History, `fari` Safari); **High** only word starts and initials (`vsc`, `wm`). An alias you type always finds its command.
- **Compact mode** (Settings → Palette): only the search bar until you type. [[↓]] shows the list without typing.
- **More folders for apps** (Settings → General → Apps): shortcuts and programs in these folders, and two levels below, are found as apps. Installers and updaters are left out.
- **An app's shortcut hides it when it's in front** (Settings → General → Apps, on): the hotkey you gave an app minimizes it when it's already the app in front, so you're back where you were.
- In [[Ctrl+K]], actions that delete, remove, quit or reset something are red.

## Run

Win+R in the palette, as on Raycast's Windows Run page. Only on Windows.

**From root search.** Type something that reads as a command and a **Run** row appears:

| You type | The Run row |
|---|---|
| `services.msc`, `ncpa.cpl`, `regedit.exe`, `build.ps1`, `deploy.cmd --prod` | First |
| `%temp%`, `%APPDATA%\Microsoft`, `shell:startup`, `shell:appsfolder` | First, with the folder it expands to |
| A program on PATH with arguments: `ping 1.1.1.1`, `cmd /k dir`, `code .` | First |
| A program on PATH alone: `cmd`, `regedit`, `notepad`, `control` | After the results, before "Use … with…" |
| `\\server\share`, `C:\Tools\x.exe --help` | First in Files, where paths go |

Plain words after a program (`calc history`, `control panel`) are more likely a search, so their Run row comes after the results. The list of programs on PATH is read in the background the first time you search, never at startup.

| Keys on a Run row | What it does |
|---|---|
| [[↵]] | Run it, as Win+R does |
| [[Ctrl+↵]] | Copy the command |
| [[Shift+↵]] | Run it in a console that stays open (`cmd /k`), to read the output |
| [[Ctrl+Shift+↵]] | Run as administrator: Windows shows its own UAC prompt |

**The Run mode.** The **Run** command, the `run` keyword (`run regedit`), or `>` typed first opens it: what you type is the first row, then what you ran before from BetterPalette (**History**), what you ran from Win+R (**Win+R**, read only), and your run commands. [[Tab]] puts the selected line in the field; [[Ctrl+D]] removes a line from BetterPalette's history. BetterPalette never writes Win+R's own list.

**Run commands.** Settings → General → Run → Run commands → **Add…**: a name, a command line, a shell (none, Command Prompt, Windows PowerShell or PowerShell 7), "Keep the window open" and an alias. Each is a root entry, so it also takes a hotkey in Keywords & Aliases.

`%VARIABLES%` come from your own environment. A `.ps1` runs in Windows PowerShell under your execution policy, instead of opening in Notepad.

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
