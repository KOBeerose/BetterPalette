# Known issues

Problems that have been hit, why they happen, and what to do. Each entry: symptom, cause, fix or workaround, status. Add to it when something surprising costs time; do not delete resolved entries, change their status.

Status words: **open** (still happens), **fixed** (with where), **by design** (a limit that will not change without a decision), **workaround** (no fix; do this instead).

Where this was gathered from: the old README, [ROADMAP.md](../ROADMAP.md), [SCOPE.md](../SCOPE.md), `git log`, code comments, and [windows/FEATURES.md](../windows/FEATURES.md#whats-implemented-and-what-isnt) (which keeps the full list of Windows limitations).

## Index freshness (Mac and Windows)

### macOS: newly installed apps missing from search until restart
- **Symptom:** an app installed after BetterPalette started does not appear in the palette until the app is restarted.
- **Cause:** the app list was read only when an index was rebuilt (launch, the Reload command, some settings changes), not when the app folders changed.
- **Fix:** an FSEvents watcher (`AppWatcher`) over the app folders, plus a re-check each time the palette opens.
- **Status:** fixed in 0.9.2 (landing on `main`; not in 0.9.1).
- **Workaround before the fix:** run the **Reload BetterPalette** command.

### macOS: contacts read once per session
- **Symptom:** a contact added or changed while BetterPalette is running does not show in Search Contacts.
- **Cause:** contacts were read once per session and cached.
- **Fix:** the cache is dropped on `CNContactStoreDidChange`.
- **Status:** fixed in 0.9.2.

### macOS: fonts read once
- **Symptom:** a font installed while BetterPalette is running does not appear in the Fonts mode.
- **Cause:** the installed font families were read once and kept.
- **Fix:** the list is re-read each time Fonts mode is entered.
- **Status:** fixed in 0.9.2.

### Windows: Store apps do not appear through the Start Menu watcher
- **Symptom:** a Microsoft Store app installed while BetterPalette is running is not found in search.
- **Cause:** the watcher in `App.xaml.cs` rescanned only when the Start Menu folders changed. Store (MSIX) apps come from `shell:AppsFolder` and a Store install touches no Start Menu folder: confirmed on 2026-12-02 by installing QuickLook from the Store with a folder probe running (no event, app missing from search; 39 of the PC's 40 Store apps have no Start Menu shortcut). Win32 installs were fine: a new shortcut showed up within the 5 seconds.
- **Fix:** `WatchApps` also follows `PackageCatalog.OpenForCurrentUser()` (installing, uninstalling, updating, once complete) into the same 5-second rescan, and a watcher buffer overflow rescans too. Checked live: QuickLook appeared 8 seconds after a Store install and left after the uninstall, with no Start Menu change either time.
- **Status:** fixed.

### Extensions copied into the extensions folder by hand do not appear until an index rebuild
- **Symptom:** an extension folder placed in `extensions/` by hand (not through the installer or the Store) is not offered in root search.
- **Cause (probable):** the installed-extensions registry is read when an index is built. The installer and the Store trigger a rebuild; a hand copy does not.
- **Workaround:** run **Reload BetterPalette**, or install through `scripts/install-extension.sh` / `windows/install-extension.ps1`, which also record `extensions.lock.json`.
- **Status:** open.

### App icons changed by an app update are cached until restart
- **Symptom:** after an app is updated with a new icon, the palette still shows the old one.
- **Cause (probable):** icons are cached at display size (`Icons.swift` on the Mac) and the cache is not invalidated when the app changes.
- **Workaround:** restart BetterPalette.
- **Status:** open, cosmetic.

### Replaced indexes are leaked
- **Symptom:** memory grows slightly with each Reload.
- **Cause:** the C ABI has no `lc_free` for a core index; a reload builds a new one and abandons the old one.
- **Status:** by design for now. Reloads are rare. Fixing it means adding `lc_free` to `core/include/bp_core.h` and calling it from both shells.

## Test infrastructure

### The paris-tokyo self-test check depended on daylight saving
- **Symptom:** the time-zone answer check (`3pm paris in tokyo`) failed for part of the year with a wrong expected clock time.
- **Cause:** the check's expected clock time depended on daylight saving: Paris moves one hour against Tokyo when summer time starts and ends.
- **Fix:** the expected time follows daylight saving (`scripts/test.sh`; the Windows check was fixed earlier, commit `5a1442c`).
- **Status:** fixed in 0.9.1.

### The self-test's AI mock port race
- **Symptom:** every AI check failed at once, against an empty URL, on a busy machine.
- **Cause:** `scripts/test.sh` started the mock server and waited a fixed second for it to report its port.
- **Fix:** it now waits until the mock has written its port (commit `e18d43f`).
- **Status:** fixed in 0.9.1.

### Live palette speed in `scripts/test.sh` needs the screen
- **Symptom:** that step fails or behaves oddly when someone is typing, scrolling or switching windows, and it disturbs them.
- **Cause:** `--perf-live` sends real key and scroll events to an on-screen palette.
- **Workaround:** run the suite when nobody is using the Mac. It takes the best of two runs (three when they disagree) to absorb a busy machine.
- **Status:** by design.

## macOS

### Privacy grants reset after a build signed differently
- **Symptom:** after a rebuild, Accessibility and Input Monitoring stop working.
- **Cause:** macOS ties a grant to the app's code signature. A build signed with another identity (or ad hoc, after being signed with "KobeTools Dev") counts as a different app.
- **Fix:** `INSTALL=1 bash scripts/build-macos.sh` notices the changed designated requirement and runs `tccutil reset All dev.kobetools.betterpalette`, so macOS asks again cleanly. Grant the permissions once more.
- **Workaround:** build with the same signing identity every time.
- **Status:** by design.

### Secrets are in files, not the Keychain
- **Symptom:** none visible; other processes running as the user can read `secrets.json`.
- **Cause:** a self-signed app has no Team ID, and the Keychain ties access to the exact binary, so every rebuild would prompt again.
- **Status:** by design (`ClipboardHistory.swift`, privacy page of the manual).

### Blur leaks at the palette's corners
- **Symptom:** a visible blur outside the rounded corners.
- **Cause:** a layer corner radius on `NSVisualEffectView` leaks the blur.
- **Fix:** a stretchable mask image instead (`PanelChrome.mask`, `Views.swift`).
- **Status:** fixed.

### The Settings window used to open slowly
- **Symptom:** Settings → Extensions took about 7 seconds to appear (commit `c0142e3`); later the whole window was slow to open.
- **Cause:** per-row SwiftUI controls and building every page up front.
- **Fix:** drawn checkboxes and a lazy fixed-width pane (7.3 s to 0.3 s); long pages laid out progressively, AI sections built when needed (`8411a44`). `scripts/test.sh` gates it (`--perf-settings`).
- **Status:** fixed.

### Tools, skills, memory and images need a non-Apple AI provider
- **Symptom:** MCP tools, skills, AI memory and screen images do nothing with Apple Intelligence selected.
- **Cause:** Apple's on-device model has no tool-calling or image input here.
- **Workaround:** pick Anthropic, an OpenAI-compatible provider, or Ollama.
- **Status:** by design.

## Extensions (both platforms)

- **Native modules do not exist.** Raycast `swift:` and `rust:` modules are not built; a command that needs one fails with a clear message ("Failed picking color" is the usual sight). A few are answered natively by the host. **Status:** by design. BrowserExtension is untried against a real browser. Reminders (EventKit modules) and `Form.FilePicker` are gaps (ROADMAP status table).
- **Sign-in through Raycast's OAuth proxy (`*.oauth.raycast.com`: GitHub, Linear, Slack, ...) is refused** with "needs a personal access token". **Workaround:** give the extension a token in Configure Extension. **Status:** by design.
- **The sandbox does not restrict the network** (`(allow network-outbound)` in `ExtensionSandbox.swift`), so the "network" capability in the scan is a label, not a limit. **Status:** open, documented in the manual's Privacy page.
- **Menu-bar commands that refresh more often than every 5 minutes keep their Node process (about 100 MB) between refreshes.** **Status:** by design.
- **Reading the installer's capability summary is the only guard** before running an extension. The summary is a static scan of the source.

## Windows

The full list of limits is in [windows/FEATURES.md](../windows/FEATURES.md#whats-implemented-and-what-isnt) under "Known limitations". The ones that cost debugging time, with the cause:

- **WPF's .NET 10 clipboard reader could crash the app** when reading other apps' clipboards (commit `7759ca6`). Fixed: other apps' clipboards are read through `user32`.
- **Search Screenshots froze the palette for 6-11 seconds on a busy PC and read nothing.** The OCR thread ran at the lowest priority, got no CPU and stalled the UI thread with it. Fixed by `--verify-live` findings (`e8993d2`): now 100-155 pictures in 8 s with the UI thread never waiting more than 50 ms.
- **22 apps were missing from search:** Start Menu shortcuts were de-duplicated by target alone, so shortcuts to one program with different arguments hid each other. Fixed (249 to 271 apps on the first PC).
- **Windows 11 Notepad's menus could not be read:** WinUI 3 hosts an open menu in a "Pop-upHost" child of the app window. Fixed in `MenuItems`.
- **WPF apps' menus were not found, and reading them activates the app,** so the palette no longer hides on that blur. WPF gives UI Automation no shortcuts for its items. Status: by design.
- **A `dynamic` call in `FileSearch` loaded Microsoft.CSharp and compiled call sites on the first file search,** a burst of allocations and a GC that suspended the UI thread. Fixed: ADO is called through `Type.InvokeMember`, and its objects are released at once.
- **Tiered PGO's instrumented tier kept 5 MB or more of profiles and re-JITed hot code.** Fixed: `TieredPGO` off. Measured and not kept: tiered compilation off (slower keystrokes), a smaller gen0 budget, `HeapCompact`. See [testing.md](testing.md#testing-on-the-pc), "Memory pass".
- **Some keystroke outliers (20-40 ms, the first keystrokes, `cb` once in a few runs) sit inside WPF's `MilChannelNotify` handling,** the render thread's frame pacing, not in our code. Status: open, accepted.
- **Ctrl+Space is the input-method switch on Chinese and Japanese keyboards; Ctrl+Alt+V is AltGr+V on some layouts.** Workaround: pick another hotkey.
- **Pasting into elevated windows and moving elevated windows is blocked by Windows (UIPI).** The item is still copied. Run BetterPalette elevated to change it.
- **Emoji are drawn in colour by hand** (`EmojiArt.cs`) because WPF cannot draw colour fonts; emoji without colour layers (flags) stay monochrome, and emoji newer than the PC's Segoe UI Emoji are left out of the grid.
- **No QR scan and no HEIC output on Windows:** no in-box decoder or encoder, and the rule is no packages. Status: skipped on purpose.
- **The first Windows build was written on a Mac and never run;** everything under "Not verified on macOS" in [testing.md](testing.md#not-verified-on-macos) was checked on the PC from 2026-10-03.
- **Uninstall once picked the launcher's entry (League of Legends resolved to Riot Client's uninstaller). Fixed: the name decides between entries with a path match.

## Docs and repo hygiene

- **Corrupted escapes in old Markdown.** Backslash sequences such as `\t`, `\r`, `\f` and `\a` in Windows paths were once turned into tab, carriage return, form feed and bell characters in `windows/README.md` and the old `README.md` (for example `windows<TAB>est.ps1`). They were repaired when the docs were reorganised. In new text, put Windows paths in code spans or fences and check with `grep -nP '[\x00-\x08\x0b-\x1f]' <file>`.
- **`docs/site/` is a build output and is gitignored** (`docs/.gitignore`). Do not commit it; rebuild with `bash scripts/build-docs.sh`.
- **A published version is never replaced.** See [releasing.md](releasing.md).
- **`scripts/release.sh` pushes.** It runs the tests, bumps `VERSION`, commits, tags and pushes before installing. Do not run it unattended or to "just install".
