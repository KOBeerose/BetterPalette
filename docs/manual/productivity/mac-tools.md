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

On Windows there are also the four **fourths** (First, Second, Third and Last Fourth: columns a quarter of the screen wide), the six **sixths** (Top Left, Top Center, Top Right, Bottom Left, Bottom Center and Bottom Right Sixth), **Maximize Height** and **Maximize Width** (the other side stays as it is), and **Move Left**, **Move Right**, **Move Up** and **Move Down**, which push the window against that edge of the screen without changing its size.

- **Run a half again to cycle it.** Left Half on a window that's already the left half makes it the left third, then the left two thirds, then the half again. The same goes for the right, top and bottom.
- **Restore** puts the window back where it was before the first window command. If you move it yourself in between, that new spot is the one remembered.
- **Gaps:** **Settings → General → Window layouts → Gap between windows** leaves that many points between tiled windows and around the screen's edge (0 to 40).

**App layouts** (Windows only so far) put several apps in their places with one command: an editor on the left two thirds, a browser on the right third, a chat app on the second screen.

1. Arrange the windows the way you want them.
2. Run **Save Current Layout…** and type a name ("Deep Work"). It records the windows on this desktop that aren't minimized, front to back, each as a share of its screen.
3. Later, type the layout's name and press [[↵]]. Each app's window goes back to its place, and an app that isn't running is started and placed when its window appears. The windows come to the front, the first one you saved on top.

- An app with several windows: the one with the same title as when you saved comes first, then the front one.
- A screen that's gone puts its windows on the first screen.
- **Settings → Window Management → App layouts** lists them, with their apps. You can rename or remove one there, or save the current windows as a new one. Saving again under a name you already used replaces that layout.

Like the other window commands, layouts are listed only while window commands are on.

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

On Windows:

- **Auto Quit after, for new apps** sets the time [[Ctrl+K]] and **Add App…** start with (30 minutes unless you change it); the [[Ctrl+K]] action says it ("Auto Quit After 1 Hour Unused").
- **Not while playing sound or on a call** (on by default): an app that's playing sound (music, a video, a call) isn't closed, and while any app uses the microphone, no app is. BetterPalette asks Windows which apps have sound playing and which are using the microphone (what lights the microphone icon in the taskbar), only when an app is about to be closed, and keeps nothing.
- File Explorer, the rest of Windows' shell and BetterPalette are never closed: they have no Auto Quit action, and can't be added.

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

Type `cal` or `schedule` and a space, or run **My Schedule**. You see today's and tomorrow's events from the accounts in the Calendar app, from the calendars switched on in **Settings → Calendar**.

- [[↵]] joins the meeting when the event has a link (the row says which: **Join Zoom**); otherwise it opens the event in Calendar.
- [[⌘↵]] copies the meeting link. [[⌘K]] also has **Open in Calendar** and **Copy Details**.

Once Calendar access is granted, the next meeting is also on the empty search (**Up Next**) and in the menu-bar icon's menu.

**Meeting links.** Join finds links in the event's URL, location and notes: Zoom (and ZoomGov, and `zoommtg://`), Google Meet, Microsoft Teams, Webex, Amazon Chime, Slack huddles, Around, Whereby, Jitsi Meet, GoTo Meeting, BlueJeans, RingCentral, FaceTime, Skype, Zoho Meeting, Dialpad, Livestorm, Gather, Pop, Tuple, Cal Video, Lifesize and Discord. Links Outlook wrapped in Safe Links are unwrapped first.

### Create an event

Type the event in My Schedule, in plain words: `cal lunch with Sam tomorrow 1pm`. The first row becomes **Create “Lunch with Sam”** with the day and time it read; [[↵]] lists your calendars (the default first, then the others that take new events) and **Cancel**. Nothing is added until you pick a calendar. **Create Event** in root search opens the same thing.

| You type | You get |
|---|---|
| `lunch with Sam tomorrow 1pm` | Tomorrow 1:00–2:00 PM (the length set in Settings → Calendar) |
| `standup friday 9:30am for 15 min` | Friday 9:30–9:45 AM |
| `design review tomorrow 4pm for 1.5 hours` | Tomorrow 4:00–5:30 PM |
| `review tomorrow from 2pm to 4pm` | Tomorrow 2:00–4:00 PM |
| `dentist friday`, `offsite 12 nov` | An all-day event |
| `call mom 6pm` | Today at 6 PM, or tomorrow if 6 PM has passed |

The first time you create an event, macOS asks for Calendar access if My Schedule hasn't already.

### Invitations

Events you're invited to and haven't answered show **Invited** (and **Maybe** or **Declined** once you have). macOS doesn't let apps accept or decline invitations: EventKit, the API every Mac app uses for calendars, can read your answer but not change it. So [[⌘K]] → **Respond to Invitation in Calendar** ([[⌘R]]) opens the event in Calendar, where you answer. Declined meetings don't show as Up Next.

### Copy Availability

**Copy Availability for Today**, **for Tomorrow** and **for This Week** (Monday to Friday; on a weekend, next week) put your free slots on the clipboard as text to paste into a message:

```
Thu, Oct 8: 9:00 – 11:30 AM, 1:00 – 5:00 PM
Fri, Oct 9: 10:00 AM – 12:00 PM
(times in EDT)
```

They're in root search, and on My Schedule's empty search (type `free` there too). The working day, and the shortest slot worth listing, are in Settings → Calendar (9:00 to 17:00 and 30 minutes unless you change them). Today starts at the next quarter hour. Events marked free, cancelled ones and invitations you declined don't count as busy; all-day events count only when they're marked busy (an out-of-office day, not a birthday).
