---
title: Troubleshooting
order: 3
summary: When something doesn't work: permissions, the self-test, logs and the usual suspects.
---

# Troubleshooting

## First steps

1. **Reload.** Run **Reload BetterPalette**, or choose **Reload** ([[⌘R]]) in the menu-bar icon's menu. It rebuilds the app, command and extension indexes.
2. **Check permissions** in **Settings → Privacy & Permissions**; see the [table](privacy.md#permissions).
3. **Look at the logs** in `~/Library/Logs/BetterPalette/` (**Settings → About → Logs → Show in Finder**).
4. **Run the self-test** (below).
5. **On Windows**, the **Diagnostics** command saves a `.zip` with the version, your settings without secrets, recent logs, the last self-test and the hotkeys' state, where you choose; nothing is sent ([Windows](windows.md#diagnostics)).

## Common problems

### The hotkey does nothing

- Another app may already use the shortcut. Pick another in **Settings → General → Hotkeys**.
- For [[⌘Space]], turn off Spotlight's shortcut first (**System Settings → Keyboard → Keyboard Shortcuts → Spotlight**).
- Is a VM or remote-desktop app in front? Hotkeys pause for those on purpose; see [the list](../getting-started/search.md#in-vms-and-remote-desktops).
- Is BetterPalette running? Launch it again from `~/Applications`, which is safe: a second launch only shows the running copy.

### Pasting copies instead

Pasting into the app you were in needs **Accessibility**. Without it, the item is copied and you paste it yourself.

### Permissions were working, and now they aren't

When a new build is signed differently from the installed one, `INSTALL=1 bash scripts/build-macos.sh` resets BetterPalette's privacy grants so macOS asks again cleanly. Grant them once more. Building with the same "KobeTools Dev" identity each time avoids it.

### Snippets don't expand

- Turn on **Settings → Snippets → Expand keywords as I type**, and grant **Input Monitoring**.
- Expansion never happens in password fields, or while a VM or remote-desktop app is in front.

### Search Menu Items is empty

It needs **Accessibility**. The list then shows the menus of the app that was in front when you opened the palette.

### No bangs, or no brand icons

Both are bundled at build time. The build prints "no bang DB found" or "no simple-icons" when it can't find them; see [Getting Started](../getting-started/getting-started.md#what-you-need-to-build-it).

### Currency shows an old date

Rates are refreshed at launch and whenever the cached copy is more than 6 hours old, and cached, so they work offline. An old date on the card means the last download didn't happen, usually because the Mac was offline.

### AI says no provider is set up

Pick one in **Settings → AI**. For Apple Intelligence, the page shows whether it's ready: it needs Apple Intelligence switched on in System Settings, on macOS 26. Tools, skills, memory and screenshots need one of the other providers.

### My Schedule or Contacts is empty

They need **Calendars** or **Contacts** access. The mode shows a row that opens the right settings pane when access is missing.

## Extensions

- **"The extension runtime exited…":** see `~/Library/Logs/BetterPalette/extensions.log`.
- **A command opens a form instead of running:** it needs a preference such as an API key. Fill it in and press [[⌘↵]].
- **"needs a personal access token":** the extension signs in through Raycast's OAuth proxy, which BetterPalette refuses. Give it a token in **Configure Extension** ([[⌘⇧,]]).
- **"Failed picking color" or another native-module error:** the command needs Raycast's native Swift or Rust code, which isn't built.
- **Something is blocked:** the sandbox may be denying it. To check, turn off **Settings → Privacy & Permissions → Sandbox Raycast extensions**, try again, then turn it back on.

### Checking an extension

`--ext-test` loads a command headlessly, waits for it to render, runs the first action, and reports what happened. Clipboard writes, opens and alerts are captured, never performed, and your real data isn't touched.

```bash
~/Applications/BetterPalette.app/Contents/MacOS/BetterPalette --ext-test svgl/index out.json
```

Options include `--ext-query <text>`, `--ext-action <n>`, `--ext-delay <s>` and `--ext-prefs <json>`. The full list is in the repo's `.agent/testing.md`.

## The self-test

The app can check itself without showing a window or touching your data. It uses its own temporary data folder.

```bash
~/Applications/BetterPalette.app/Contents/MacOS/BetterPalette --selftest out.json
```

It runs real searches through every index and writes the top results to `out.json`, then quits.

Other headless modes, useful for checking the UI:

| Flag | Writes |
|---|---|
| `--snapshot <dir>` | PNGs of the palette in about 40 states (the screenshots in this manual) |
| `--snapshot-settings <dir>` | PNGs of every Settings page |
| `--snapshot-onboarding <dir>` | PNGs of each step of the welcome tour |

None of them need any permission. For the whole release check, run `bash scripts/test.sh` from the repo.

## Logs

| File | What's in it |
|---|---|
| `~/Library/Logs/BetterPalette/extensions.log` | Extension runtime output and unsupported requests |
| `~/Library/Logs/BetterPalette/latency.log` | Keystroke-to-frame timings, only when **Settings → Privacy & Permissions → Log input latency** is on |

## Starting over

- **The welcome tour:** **Settings → About → Show Welcome Tour…**.
- **The palette's position:** **Settings → General → Startup → Palette position → Reset**.
- **A result's ranking:** [[⌘K]] → **Reset Ranking**.
