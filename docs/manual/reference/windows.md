---
title: Windows
order: 4
summary: The Windows version runs on the same Rust core as the Mac's, with the Mac's keys (Ctrl for ⌘), a Windows 11 look and its own Settings window.
---

# Windows

The Windows version is a WPF app on .NET 10 over the same Rust core as the Mac app, so ranking, frecency, aliases, bangs and the calculator behave the same on both. It uses no NuGet packages: Windows is reached directly, and the look comes from Windows itself (acrylic behind the palette, Mica and the Fluent theme in Settings).

> **Note:** It runs on the PC since 2026-10-03, and `windows/test.ps1` checks it on every change. A few things still need a person at the PC to try; the list is in `.agent/testing.md` in the repo.

## What it covers

- **Search:** apps (Start Menu, App Paths, Store apps), Windows Settings and Control Panel pages, bangs, quicklinks, files (Windows Search, by name or contents; type `~\` or `C:\` to browse folders), Brand Icons, emoji (a colour grid, as on the Mac), fonts and the keyboard shortcuts sheet.
- **Answers:** calculator, units, currency, colours, time zones, date maths and discounts, as two-half cards.
- **Clipboard History:** encrypted on the PC, with previews, filters, pins, Edit, Rename, the paste stack and searchable text in images.
- **Snippets and quicklinks:** the Mac's placeholders, and expansion as you type.
- **Windows and apps:** Switch Windows, Running Applications, window commands and layouts, Quit All, Auto Quit, Caffeinate.
- **System:** lock, sleep, sign out, restart, shut down, volume and media keys, microphone mute, Show Desktop, dark mode, hidden files, Copy Text from Screen and Pick Color.
- **Commands:** aliases and a hotkey per command, Hide from Search, favourites, pins, `betterpalette://` links.
- **Ask AI** with Ollama, an OpenAI-compatible server, Anthropic, or your own Claude or ChatGPT plan through Claude Code or the Codex CLI ([AI](../ai/ai.md#your-own-subscription-windows)): saved chats, a model picker, several providers, remote MCP servers and a translator ([AI](../ai/ai.md#saved-chats); the Mac has these too).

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

These came to Windows first. Most are on the Mac too now, as each says; the root search options aren't yet.

**Shortcut conflicts** (on the Mac too since 2026-10-07). Settings won't give the main or clipboard hotkey keys that another BetterPalette command already has, and says which. If two commands end up on the same keys, or Windows refuses a hotkey because another app holds it, Settings → General lists it under **Shortcut conflicts**.

**Double-taps and left/right hotkeys** (on the Mac too since 2026-10-07, with its own names: `Cmd Cmd`, `RightCmd`, `RightOption+Space`; see [Keyboard Shortcuts](../getting-started/keyboard-shortcuts.md#double-taps-and-leftright-hotkeys)). Any hotkey box (Open BetterPalette, Clipboard History, and every command's in Settings → Commands & Hotkeys) also takes:

| Press in the box | Recorded as | Goes off when |
|---|---|---|
| A modifier twice, alone | `Ctrl Ctrl` | you tap either Ctrl twice quickly |
| A right-hand modifier twice | `RightAlt RightAlt` | you tap right Alt twice; the left one does nothing |
| A right-hand modifier once, then wait | `RightCtrl` | you tap right Ctrl alone |
| Keys with a right-hand modifier | `RightAlt+Space` | right Alt and Space; left Alt+Space stays the app's |

A left-hand modifier records as either side, because that's what hands do without thinking; type `LeftCtrl+K` or `LeftAlt LeftAlt` in `settings.json` for the left side only. AltGr counts as right Alt. These need a low-level keyboard hook, which is on only while one of them is set; it looks only at which key went down or up, and keeps nothing. Conflicts understand them: `RightAlt+Space` clashes with `Alt+Space`, and `RightCtrl` with `Ctrl Ctrl`.

**Root search keys** (on the Mac too, with its own keys: [[⌘⇧D]], [[⌘Esc]], [[⌃J]] [[⌃K]], [[⌥⌘↑]] [[⌥⌘↓]], [[⌘Y]] with the real Quick Look):

| Keys | What it does |
|---|---|
| [[Ctrl+Shift+D]] | Disable the selected command (hide the selected app). Settings → Commands & Hotkeys → Disabled commands enables it again |
| [[Shift+Esc]] | Back to root search from any mode. Raycast's ⌘Esc; [[Ctrl+Esc]] is the Start menu on Windows |
| [[Alt+J]] [[Alt+K]] | Next / previous row, like [[Ctrl+N]] [[Ctrl+P]]. Raycast's ⌃J ⌃K; [[Ctrl+K]] is the action panel here |
| [[Ctrl+Alt+↑]] [[Ctrl+Alt+↓]] | Move a favorite up or down, on the empty search |
| [[Ctrl+Y]] | **Quick Look**: the selected file or clipboard item, large, over the list. Raycast's ⌘Y |

Quick Look works on files anywhere they're listed (root search, Search Files, Recent Files, Search Screenshots) and on clipboard items: pictures at the size they fit, text files' first 256 KB, a folder's contents, Explorer's thumbnail for everything else (a PDF's first page), and copied text, images and colours. [[↑]] [[↓]] move the selection and it follows; [[PgUp]] [[PgDn]] scroll a text; [[Ctrl+Y]] or [[Esc]] close it. [[Ctrl+Y]] is also Redo in a text field: right after [[Ctrl+Z]] in the search it still redoes ([[Ctrl+Shift+Z]] always does).

[[Ctrl+K]] on a result also has **Copy Deeplink** (a `betterpalette://run?action=…` link that runs it). **Reset Search History** forgets the past searches [[↑]] recalls.

**Emoji.** Pick a default skin tone in Settings → General → Emoji. On any emoji, [[Ctrl+K]] has **Skin Tone…** ([[Ctrl+T]]) for that one emoji, **Pin Emoji** ([[Ctrl+Shift+P]], pinned emoji come first in the grid), **Add Keywords…** (your own words to find it by), **Paste and Keep Open** ([[Shift+↵]]) and **Copy Code Point** ([[Ctrl+Shift+C]]). The Mac has the same (with [[⌘]]), and since 2026-10-11 both keep them under the same keys, so pins, keywords and tones follow a shared `settings.json`.

**Screenshots** (on the Mac too since 2026-10-07). In Search Screenshots, `name:`, `text:` and `date:` look in one place only: `name:invoice`, `text:"total due"`, `date:today`, `date:yesterday`, `date:2026-10`, `date:friday`. **Paste Latest Screenshot** pastes the newest one into the app you were in. Settings → General → More screenshot folders adds folders (ShareX, a OneDrive folder) to both. Search Screenshots is a grid of thumbnails, four to a line with the name and date under each; the bottom-left pill says whether the selected one has text ([[Ctrl+K]] copies it). The arrow keys move around the grid.

**Brand Icons as a grid** (on the Mac too since 2026-10-07). Brand Icons shows logo tiles, six to a line with the name under each, like the svgl grid. The arrow keys move around it; the bottom-left pill shows the selected logo's colour and slug. [[↵]], [[Ctrl+↵]], [[Shift+↵]] and [[Ctrl+K]] do what they do on the Mac.

**Root search options** (Windows only so far).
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

**Run commands.** Settings → General → Run → Run commands → **Add…**: a name, a command line, a shell (none, Command Prompt, Windows PowerShell or PowerShell 7), "Keep the window open" and an alias. Each is a root entry, so it also takes a hotkey in Commands & Hotkeys.

`%VARIABLES%` come from your own environment. A `.ps1` runs in Windows PowerShell under your execution policy, instead of opening in Notepad.

## Settings

Settings looks like a Windows 11 app, in the style of Windows Settings and PowerToys. It has Mica, a back button in the title bar, and a navigation pane with **Find a setting** ([[Ctrl+F]]). Each page's rows are grouped in cards that follow your light or dark mode and accent colour. Its structure is the Mac's. The pages sit in the same groups with the same tiles: General, Palette, Commands & Hotkeys, Keywords, Import & Export, Privacy and About, then under **Features** AI, Clipboard History, Snippets, Quicklinks, Window Management and Raycast Extensions. Each page has a one-line subtitle. Snippets and Quicklinks are a list with an editor beside it. See the [Settings Tour](settings.md#on-windows).

The settings file can be shared with a Mac: Windows keeps its own hotkeys (`windowsHotkey`, `windowsClipboardHotkey`, `windowsCommandHotkeys`) and leaves the Mac's alone, and each keeps the keys only the other knows when it saves. An export from Settings → Import & Export (snippets, quicklinks or all settings, no secrets) imports on either.

## Newer on Windows

These arrived on Windows on 2026-10-07 and aren't on the Mac yet:

- **AI chats:** edit and ask again, branch, find in a chat, creativity and reasoning, Archived and Recently Deleted, a model per feature, the AI Chat window, and context chips from Send to AI Chat ([Saved chats](../ai/ai.md#saved-chats)).
- **Your own subscription:** Claude Code and the Codex CLI as providers ([AI](../ai/ai.md#your-own-subscription-windows)).
- **Built-in AI tools** `@clipboard`, `@files`, `@snippets` and `@quicklinks` ([AI](../ai/ai.md#built-in-tools-clipboard-files-snippets-and-quicklinks-windows)), and the MCP catalog, per-server instructions and Ask commands ([MCP](../ai/ai.md#the-catalog-instructions-and-ask-commands-windows)).
- **Snippets:** formatted snippets, a primary action and a sound ([Snippets](../core-features/snippets.md#formatted-snippets-windows)), and the `{calculator}` and `{browser-tab}` placeholders ([Placeholders](../core-features/snippets.md#placeholders)).
- **Translator:** word and character counts, a source language and Swap Languages ([Translator](../ai/ai.md#translator)).
- **Calculator:** a decimal comma when your region format uses one ([Calculator](../core-features/calculator.md#maths)).

**Script commands** came here first too, and are on the Mac since 2026-10-07 (the Mac's are in Commands & Hotkeys → Script Commands):
- More folders: Settings → Commands & Hotkeys → More script folders.
- New, changed and deleted scripts show up on their own, within a second.

## Light, dark and the accent colour

The palette follows Windows' app mode (Settings → Personalization → Colours → "Choose your app mode"): light when your apps are light, dark when they're dark. To keep it one way, pick **Light** or **Dark** in BetterPalette's Settings → Palette → **Theme**. It changes while the palette is closed, so the next time it opens it's already in the new colours, and typing is as fast as before.

**Accent colour** (Settings → Palette) colours the selected row's mark (a short bar at its left edge) and its tint, the selected tile's ring in grids, the text selection in the search field and links. It's **Windows' accent** by default, and changes when you change it in Windows. You can also pick Blue, Purple, Pink, Red, Orange, Green or Teal, or **Graphite** for the grey look without a mark.

The light theme is drawn for a light background, not inverted. Text, secondary text, links and red or orange words stay readable on the background and on the selected row, whatever the accent. The pointer's highlight is a step lighter than the selection, and Ctrl+K is a white panel. Toasts ("Copied") follow the same theme. The Mac's palette follows the system's appearance too, but has no Theme or Accent colour setting yet.

## Zoom the screen

Hold [[Alt]] and turn the mouse wheel to zoom the whole screen in and out around the pointer, in any app. It's the zoom macOS has under Accessibility: there are no steps, it glides, and the view follows the pointer as you move it. Turn the wheel back down to return to normal size.

It's off until you pick the keys in Settings → Window Management → **Zoom the screen**: [[Alt]], [[Ctrl+Alt]] or [[Win]] with the wheel. While it's on, BetterPalette watches the mouse wheel (and only the wheel) so it can tell when those keys are held; with it off, nothing is watched.

- The zoom enlarges what's already on screen, so text gets bigger but not sharper.
- While you hold the keys, the app under the pointer doesn't scroll. If an app uses the same keys with the wheel itself, pick another choice.
- It doesn't work while an app running as administrator is in front (Task Manager, some installers), or on Windows' own sign-in and permission screens.
- With a remote desktop or virtual machine in front, the wheel goes to it instead. If you were already zoomed in, you can still zoom back out.
- Don't use it together with Windows' Magnifier: they'd both set the same zoom.
- The Mac doesn't need this: it's in System Settings → Accessibility → Zoom there.

## Diagnostics

When something doesn't work on your PC, the **Diagnostics** command (or Settings → About → **Save diagnostics…**) saves a `.zip` where you choose, to look at or to hand to whoever helps you. Nothing is sent anywhere. In it:

| File | What's in it |
|---|---|
| `about.txt` | The version, Windows edition and build, .NET, memory, whether BetterPalette runs as administrator, the folders |
| `hotkeys.txt` | Each hotkey and how it's registered, whether the keyboard hooks (double-taps and left/right hotkeys, snippet expansion) and the screen zoom's wheel hook are in, hotkeys Windows refused and ones two commands share |
| `settings.json` | Your settings without secrets: no keys or tokens from the secret store, nothing named like a key or password, nothing shaped like a key or token (`sk-…`, `ghp_…`, long runs of letters and digits), no user name or password inside a link |
| `logs/` | The last 256 KB of each log (`extensions.log`), with the same things taken out |
| `selftest.json` | The outcome of the last `--selftest` on this PC, when there is one: how many checks passed and the failing ones |

Your user folder shows as `%USERPROFILE%` throughout.

## Games

Installed Steam and Epic Games Store games show up in root search: type a few letters of the name (`portal`, `rocket`) and [[↵]] starts the game through its launcher, so updates, cloud saves and the overlay work as they do from the launcher's library. [[Ctrl+K]] also has **Show Install Folder** and **Copy Launch Link**. Steam's libraries on every drive count; games still downloading, Steam's own runtimes and Epic add-ons don't. The libraries are read when you start typing and forgotten when the palette closes. Switch it off in Settings → General → **Steam and Epic games in search**. Only on Windows.

## System toggles and the volume mixer

On top of the Mac's system commands, Windows has:

| Command | What it does |
|---|---|
| **Hibernate** | Saves the session to disk and powers off. Listed only when hibernation is turned on for the PC (`powercfg /hibernate on`) |
| **Toggle Bluetooth** | Turns the Bluetooth radio on or off, as the quick settings tile does |
| **Toggle Wi-Fi** | The same for Wi-Fi |
| **Volume Mixer** | Every app using the speakers, with its volume. Type to filter; [[↵]] mutes or unmutes; [[Ctrl+U]] and [[Ctrl+D]] turn it up or down by 10%; type a number (`40`) and [[↵]] sets the selected app to it. [[Ctrl+K]] has 0, 25, 50, 75 and 100% |

Night Light, airplane mode and Do Not Disturb aren't there: Windows has no supported way for an app to switch them.

## Scheduled export

Settings → Import & Export → **Scheduled export** saves your settings and snippets every day or every week to a folder, keeping the newest few; see [Settings Tour](settings.md#import-export).

## Building and testing it

On the PC, from the repo:

```powershell
.\windows\build.ps1 -Install
.\windows\test.ps1
```

Prerequisites (Rust, the .NET 10 SDK), what's implemented and where data lives are in [`windows/README.md`](../../../windows/README.md) and [`windows/FEATURES.md`](../../../windows/FEATURES.md) in the repo. The step-by-step **PC test checklist** is in `.agent/testing.md`.
