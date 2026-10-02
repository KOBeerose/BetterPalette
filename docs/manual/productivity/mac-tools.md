---
title: Window Commands & Mac Tools
order: 2
summary: Small Mac jobs you'd otherwise open an app for, such as tiling a window, uninstalling an app, changing resolution, keeping the Mac awake or quitting everything.
---

# Window Commands & Mac Tools

## Window commands

Window commands move and resize the front window. They're **off by default**, because BetterModifiers handles tiling and the hyper key on this setup. Turn them on in **Settings → General → Search → Window commands**. They need Accessibility permission.

Left Half, Right Half, Top Half, Bottom Half, Maximize, Almost Maximize, Center, First / Center / Last Third, First / Last Two Thirds, the four quarters, Center Half, Reasonable Size and Next Display.

Give the ones you use hotkeys in **Settings → Commands & Hotkeys**.

## System commands

Lock Screen, Sleep, Sleep Displays, Start Screen Saver, Toggle Dark Mode, Toggle Hidden Files in Finder, Empty Trash, Eject All Disks, Quit All Applications, Quit All Except Frontmost, Log Out, Restart and Shut Down.

Commands that act through Finder or System Events ask for **Automation** permission the first time. Switch the whole group off in **Settings → General → Search → System commands**.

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
