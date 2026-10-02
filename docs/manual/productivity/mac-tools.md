---
title: Window Commands & Mac Tools
order: 2
summary: Small Mac jobs you'd otherwise open an app for, such as switching windows, tiling a window, media keys and volume, uninstalling an app, changing resolution, keeping the Mac awake or quitting everything.
---

# Window Commands & Mac Tools

## Switch Windows

Type `win` and a space, or run **Switch Windows**. Every window of every running app is listed with its app's icon. Search by window title or app name: every word you type must match one of them.

- Windows on the current Space come first, front to back. Then minimised windows and those of hidden apps, then other Spaces. Each group has its own header when there's more than one.
- The right-hand side says **Minimised**, **Hidden**, **Other Space** or **Full Screen**.

| Keys | Action |
|---|---|
| [[↵]] | Switch to the window: it's unminimised and its app unhidden if needed |
| [[⌘↵]] | Minimise, or unminimise |
| [[⇧↵]] | Toggle Fullscreen |
| [[⌘⇧W]] | Close Window |
| [[⌘Q]] | Quit the app |
| [[⌘H]] | Hide the app |
| [[⌘⇧C]] | Copy Title |

Closing, minimising, quitting and hiding keep the palette open on the updated list, so you can tidy up several windows in a row.

It uses the Accessibility permission. Without it, the list offers to open the right settings pane. The windows are read in the background, one app at a time in parallel. An app that doesn't answer within 0.3 s is skipped, and the footer names it. The last list shows straight away the next time while a fresh one loads.

> **Tip:** Give **Switch Windows** a hotkey in **Settings → Commands & Hotkeys**, or change its keyword in **Settings → Keywords**.

macOS only lists windows on other Spaces for some apps. A window you can't find may be on a Space whose app doesn't report it: switch to its app instead (**Running Applications**).

![Switch Windows, searching for "o"](../images/mac-tools/switch-windows.png)

## Window commands

Window commands move and resize the front window. They're **off by default**, because BetterModifiers handles tiling and the hyper key on this setup. Turn them on in **Settings → General → Search → Window commands**. They need Accessibility permission.

Left Half, Right Half, Top Half, Bottom Half, Maximize, Almost Maximize, Center, First / Center / Last Third, First / Last Two Thirds, the four quarters, Center Half, Reasonable Size, Next Display, Previous Display, Toggle Fullscreen and Restore.

- **Run a half again to cycle it.** Left Half on a window that's already the left half makes it the left third, then the left two thirds, then the half again. The same goes for the right, top and bottom.
- **Restore** puts the window back where it was before the first window command. If you move it yourself in between, that new spot is the one remembered.
- **Gaps:** **Settings → General → Window layouts → Gap between windows** leaves that many points between tiled windows and around the screen's edge (0 to 40).

Give the ones you use hotkeys in **Settings → Commands & Hotkeys**.

## System commands

| Group | Commands |
|---|---|
| Session | Lock Screen, Sleep, Sleep Displays, Start Screen Saver, Log Out, Restart, Shut Down |
| Media | Play / Pause, Next Track, Previous Track |
| Sound | Volume Up, Volume Down, Toggle Mute, Set Volume to 0%, 25%, 50%, 75% or 100%, Toggle Microphone Mute |
| Apps | Quit All Applications, Quit All Except Frontmost, Hide All Apps Except Frontmost, Unhide All Apps |
| Desktop and Finder | Show Desktop, Open Trash, Toggle Dark Mode, Toggle Hidden Files in Finder, Eject All Disks |

Each one is a search result with its own icon, and can get an alias or a hotkey in **Settings → Commands & Hotkeys**. Switch the whole group off in **Settings → General → Search → System commands**.

- **Any volume:** type `volume 40`, `vol 40%` or `set volume to 40` for a **Set Volume to 40%** result.
- **Volume Up and Down** move in the same sixteenths as the volume keys, and unmute first, as the keys do. Sound and the microphone go through Core Audio, on the current output and input devices. There's no permission prompt. A device without a volume control, such as some HDMI displays, says so.
- **Toggle Microphone Mute** uses the input device's mute switch. On a device without one, it sets the input volume to 0 and back.
- **Play / Pause, Next and Previous Track** press the keyboard's media keys, so they control whatever app is playing. They use the Accessibility permission that pasting already needs.
- **Show Desktop** is Mission Control's own Show Desktop. Run it again to bring the windows back.
- **Quit All Applications** and **Quit All Except Frontmost** leave Finder, BetterPalette and the apps listed under **Settings → General → Quit All Applications leaves these running** alone. Apps still ask about unsaved documents.
- Toggle Dark Mode and Eject All Disks act through System Events or Finder. They ask for **Automation** permission the first time.

There's no **Empty Trash** on purpose: BetterPalette never deletes anything outright. **Open Trash** shows it in Finder, where you can empty it yourself. There's no **Do Not Disturb** or **Focus** toggle either, because macOS has no public way to change Focus. Use Control Centre or a Focus shortcut.

## Running apps

Type `ra`, `running` or `quit` and a space, or run **Running Applications**. Each app shows its CPU and memory use, sampled only while the palette is open.

| Keys | Action |
|---|---|
| [[↵]] | Switch to it |
| [[⌘↵]] | Quit |
| [[⇧↵]] | Hide or unhide |
| [[⌘K]] | Also Force Quit |

**Quit All Applications** and **Quit All Except Frontmost** are system commands. Apps still ask about unsaved documents.

![Running apps with CPU and memory pills](../images/mac-tools/running-apps.png)

## Auto Quit

Apps you choose quit by themselves after a while of not being the app in front.

- In the palette: [[⌘K]] on an app → **Auto Quit After 30 Minutes Unused** (or **Stop Auto Quit**).
- In **Settings → General → Auto Quit apps you're not using**: **Add App…** and choose 5, 15, 30 minutes or 1, 2, 4 hours for each one.

Unsaved documents still ask first, as with [[⌘Q]].

## Uninstall

[[⌘K]] on an app → **Uninstall "App"…** lists the app and the files it left in `~/Library` (caches, preferences, containers…), found by its bundle id and name, each with its size.

- [[↵]] on a row includes or excludes it.
- **Move N items to Trash** at the top does it. A running app is quit first.

Everything goes to the **Trash**, so you can put it back. Nothing is ever deleted outright. Apps in `/System`, and BetterPalette itself, are refused.

## Display resolution

Run **Change Display Resolution**. Every mode of each display is listed, with HiDPI and the refresh rate, and the current one is marked.

| Keys | Action |
|---|---|
| [[↵]] | Switch to that resolution |
| [[⌘S]] | Save the current resolution of every display as a named preset |
| [[↵]] on a preset | Load it |
| [[⌘D]] on a preset | Delete it |

![Change Display Resolution](../images/mac-tools/displays.png)

## Caffeinate

**Caffeinate** keeps the Mac awake until you run it again. While it's on, ☕ shows in the menu bar, and the menu-bar icon's menu has a **Caffeinate** item with a checkmark.

## Menu items and pins

Type `m` or `menu` and a space, or run **Search Menu Items**. It lists every enabled menu command of the app you were in, with its shortcut, and [[↵]] chooses it. It needs Accessibility permission; without it, the list offers to open the right settings pane.

- [[⌘⇧P]] pins a menu item to the top for that app.
- Pinned items are listed first in menu search, and also appear on the empty search while that app is in front.

## Fonts

Run **Search Fonts**. Each family is drawn in its own typeface, with a preview of its styles.

| Keys | Action |
|---|---|
| [[↵]] | Copy the family name |
| [[⌘↵]] | Paste it |
| [[⌘⇧C]] | Copy a CSS `font-family` line |
| [[⌘K]] | Also Open Font Book |

![Search Fonts](../images/mac-tools/fonts.png)

## Contacts

Run **Search Contacts** and search by name, company, email or phone. The first time, macOS asks for Contacts access; BetterPalette only reads.

[[↵]] copies the email (or the phone number), [[⌘↵]] sends an email, [[⌘⇧C]] copies the name and [[⌘O]] opens the card in Contacts. [[⌘K]] adds Call and FaceTime.

## My Schedule

Type `cal` or `schedule` and a space, or run **My Schedule**. You see today's and tomorrow's events from the accounts in the Calendar app.

- [[↵]] joins the meeting when the event has a Zoom, Meet, Teams, Webex or Chime link; otherwise it opens the event in Calendar.
- [[⌘↵]] copies the meeting link. [[⌘K]] also has Copy Details.

Once Calendar access is granted, the next meeting is also on the empty search (**Up Next**) and in the menu-bar icon's menu.
