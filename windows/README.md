# BetterPalette for Windows (M2)

The Windows shell: **WPF on .NET 8 LTS**, x64, over the same Rust core as the Mac app (`core/`, C ABI in `core/include/bp_core.h`, loaded as `bp_core.dll`). WPF rather than WinUI 3 follows SCOPE.md §10.4: it's what Raycast's Windows app and Flow Launcher use, and it's mature on .NET.

**Status (2026-09-30): written and compiled on macOS only.** It has never run. Everything that needs Windows (the window, hotkeys, clipboard, paste, icons, the look) is unverified until it's tried on the PC: see [the checklist](#pc-test-checklist).

## Build on the PC

You need:
- Rust, MSVC toolchain (the same as wintools' kanata: `rustup default 1.94.1-x86_64-pc-windows-msvc`). This also needs the Visual Studio Build Tools' C++ workload, for `link.exe`.
- The .NET 8 SDK: `winget install Microsoft.DotNet.SDK.8`.
- ReBang checked out at `%USERPROFILE%\Coding\bang`, or pass `-Bangs`.

From PowerShell, in the repo:

```powershell
.\windows\build.ps1 -Bangs $HOME\Coding\bang\public            # -> windows\dist\
.\windows\build.ps1 -Bangs $HOME\Coding\bang\public -Install   # also copies to %LOCALAPPDATA%\Programs\BetterPalette and starts it
```

From wintools' MSYS2 MINGW64 shell, or Git Bash:

```bash
powershell.exe -NoProfile -ExecutionPolicy Bypass -File windows/build.ps1 -Bangs "$(cygpath -w ~/Coding/bang/public)" -Install
```

`~` in MSYS2 is the MSYS home, not `%USERPROFILE%`, so pass a path that exists.

**What the script does:**
1. Builds `core\target\release\bp_core.dll` with `cargo rustc --release --locked --lib --crate-type cdylib`.
2. Runs `dotnet publish -c Release -r win-x64 --self-contained false` with ReadyToRun into `windows\dist` (`-NoReadyToRun` skips it).
3. Copies in `bp_core.dll` and the newest `bangs*.json` as `data\bangs.json`.

**Options:** `-SkipCore` reuses an existing DLL. `-Install` stops any running copy first.

**Self-test:** `dist\BetterPalette.exe --selftest out.json` builds every index, runs sample queries and writes the top results and the counts. It uses its own temp data folder, never touches your settings or clipboard, and exits.

### Why `Cargo.toml` still says `["staticlib", "rlib"]`

The task said to add `cdylib` there. I didn't, because it breaks the Mac build. With a cdylib, `cargo build` also writes `libbp_core.dylib` next to `libbp_core.a`, and `swiftc -L … -lbp_core` in `scripts/build-macos.sh` then links the dylib by its absolute build path. I checked this on this Mac with a scratch target dir (`otool -L` showed the dylib).

`build.ps1` chooses the crate type on the command line instead. That gives the same DLL with no change to `core/`.

## Compile check on macOS

```bash
bash dotnet-install.sh --channel 8.0 --install-dir ~/.dotnet --no-path      # once (Microsoft's script)
DOTNET_CLI_TELEMETRY_OPTOUT=1 ~/.dotnet/dotnet build windows/BetterPalette.Windows -c Release
(cd core && cargo check --release --target x86_64-pc-windows-msvc && cargo test --release)
```

The project sets `EnableWindowsTargeting`, so the Windows Desktop reference pack restores on macOS. `TreatWarningsAsErrors` is on, and the build has 0 warnings.

## Dependencies

**No NuGet packages.** Win32 is reached through raw P/Invoke (`Native/`), and the shell COM interfaces (`IShellItem`, `IEnumShellItems`, `IShellItemImageFactory`, `IShellLinkW`) are declared by hand with `[ComImport]`.

The SDK still downloads its own Microsoft packs from nuget.org. These are part of the toolchain, not dependencies:
- `Microsoft.WindowsDesktop.App.Ref`: the WPF reference assemblies.
- `Microsoft.NETCore.App.Host.win-x64`: the `.exe` launcher.
- `Microsoft.NETCore.App.Crossgen2.win-x64`: for ReadyToRun only.

**What's used instead of packages:**

| Need | Package avoided | Instead |
|---|---|---|
| Clipboard store | Microsoft.Data.Sqlite | An encrypted append-only log (below) |
| DPAPI | System.Security.Cryptography.ProtectedData | P/Invoke `CryptProtectData` |
| Tray icon | WinForms `NotifyIcon` | `Shell_NotifyIcon` with a Win32 popup menu |
| JSON, AES-GCM, HMAC, XML | — | The base library |

## Layout

| Path | What |
|---|---|
| `BetterPalette.Windows/App.xaml.cs` | Entry point: single instance, settings, hotkeys, tray, clipboard monitor, ECB rates, Start Menu watcher, `--selftest`. Mirrors `macos/Sources/main.swift`. |
| `PaletteWindow.xaml(.cs)` | The palette: the pre-created cloaked window, modes (root, clipboard, emoji), keyword jumps, glance, actions, keys. Mirrors `Palette.swift`. |
| `Core/CoreIndex.cs` | P/Invoke into `bp_core.dll` with the exact C ABI. Mirrors `Core.swift`. |
| `Providers.cs` | The providers: apps, Windows Settings pages, bangs, emoji and commands. Mirrors `Providers.swift`. |
| `ClipboardHistory.cs` | `AddClipboardFormatListener` monitor, privacy checks, encrypted store, copy back. |
| `Currency.cs` | The daily ECB XML, cached at `%LOCALAPPDATA%\BetterPalette\ecb-rates.xml`. |
| `Settings.cs`, `SettingsWindow.xaml(.cs)` | `settings.json` and the settings window (General, Clipboard, Quicklinks, Keywords, About). |
| `SystemCommands.cs` | Lock, sleep, empty the recycle bin, sign out, restart, shut down. |
| `Native/` | Win32, DWM, shell COM, DPAPI, the message window (hotkeys, clipboard, tray), and paste. |
| `../data/` | `WindowsSettings.json` (PowerToys, MIT, unmodified), `WindowsSettings.strings.json` (its English names), `emoji.tsv` (Unicode). Regenerate with `scripts/gen-data.py`; provenance is in `THIRD_PARTY.md`. |

## Using it

**Opening it:** Ctrl+Space opens the palette, and Ctrl+Alt+V opens clipboard history. You can change both in Settings, which opens from the tray icon or Ctrl+, in the palette. Pressing Ctrl+Space again on an empty search opens the clipboard, and a third press closes it. Shortcuts follow SCOPE's "primary" rule: ⌘ on the Mac is Ctrl here.

| Key | Action |
|---|---|
| ↵ / Ctrl+↵ / Shift+↵ | First, second and third action |
| Ctrl+K | All actions (↑↓ ↵ Esc inside) |
| Ctrl+1–9 | Run the nth result |
| ↑ ↓, PgUp PgDn | Move |
| Tab | Root: enter the mode under the cursor or keyword, or complete a bang or quicklink. Clipboard: cycle the type filter |
| Esc | Clear, then go back to root, then close |
| Backspace on an empty field | Back to root |
| Clipboard: Ctrl+P / Ctrl+D / Ctrl+Shift+D | Pin / delete / delete all unpinned. The Mac's ⌃X stays Cut here |
| Ctrl+, / Ctrl+W | Settings / close |

**What you can type:** the same as on the Mac (README.md): app names, Settings pages (`bluetooth`, `display`, `control panel`), `!yt lofi`, `2*(3+4)`, `100 usd`, `5 km to mi`, `google.com`, `ddg cats`, `cb …`, `e …`. An empty search shows the date and time, recents and commands.

**Where things are:**
- `%APPDATA%\BetterPalette\settings.json`: settings.
- `%LOCALAPPDATA%\BetterPalette\`: `clipboard.db` and `clipboard.key`, `clipboard-images\`, `frecency.tsv`, `recents.json`, `recent-emoji.json` and `ecb-rates.xml`.
- `BP_HOME` overrides both folders.

**Settings keys** are the Mac's, wherever they mean something here:
- The same: `clipboardHotkey`, `defaultCurrency`, `searchEngine`, `bangs`, `systemSettings`, `systemCommands`, `clipboardHistory`, `clipboardRetentionDays`, `clipboardIgnoredApps`, `quicklinks`, `keywords`, `aliases` and `palettePosition`.
- `hotkey` is the same key, but its value is a string such as `"Ctrl+Space"`, because the Mac's Carbon key codes don't apply here.
- Windows only: `showTrayIcon` and `translucency`.
- `clipboardIgnoredApps` lists process names such as `KeePassXC`.
- Keys this build doesn't know are kept when the file is saved.

## Clipboard history at rest

`clipboard.db` is an append-only log of records (add, pin, touch, delete).
- **Encryption:** each record is sealed with AES-256-GCM. Images are sealed separately in `clipboard-images\<id>.bin`.
- **The key:** it is 32 random bytes in `clipboard.key`, wrapped with DPAPI (`CryptProtectData`, current user, app entropy). Only your Windows account on this PC can unwrap it.
- **Dedupe:** an HMAC under the same key, stored inside the sealed records, so the file shows nothing but record sizes.
- **Compaction:** deletes, pruning (retention days, and 1,000 items at most), and a log more than twice the live size all rewrite the file, so deleted text doesn't linger in it.

**Never recorded:**
- Copies carrying `ExcludeClipboardContentFromMonitorProcessing`, `Clipboard Viewer Ignore`, or `CanIncludeInClipboardHistory` = 0. Password managers set these.
- Copies whose clipboard owner is a process in `clipboardIgnoredApps`.
- Paste-backs from the history itself.

## What's implemented, and what isn't

**Implemented:**
- **Window:** pre-created, cloaked window (PowerToys' trick); dark; acrylic via `DWMWA_SYSTEMBACKDROP_TYPE` on 22H2+ and solid dark elsewhere; rounded corners; per-monitor-v2 DPI; follows the mouse's monitor; drag to move, remembered.
- **Hotkeys:** `RegisterHotKey` with `MOD_NOREPEAT`, configurable with a recorder; "hotkey twice → clipboard".
- **Results:** a virtualized `ListBox` with a plain row template, section headers, footer hints, the Ctrl+K panel, keyword jumps and previews, and the empty-query glance.
- **Apps:**
  - Start Menu `.lnk`/`.url`/`.appref-ms` files from both Start Menus, deduped by target with the exe name as a keyword.
  - Registry App Paths.
  - Store apps from `shell:AppsFolder` (AUMIDs).
  - Shell icons, loaded lazily on an STA thread.
  - Rescans 5 s after the Start Menu changes.
- **Settings pages:** Windows Settings and Control Panel pages from PowerToys' list, filtered by OS build.
- **Search:**
  - Bangs, calculator, units and currency (core); daily ECB rates, cached offline.
  - URLs, quicklinks, and web fallback through the chosen engine.
  - Frecency, learned abbreviations and aliases, saved across launches.
- **Emoji:** 1,923 entries with Unicode names and group keywords, and recents.
- **System commands:** lock, sleep, empty the recycle bin, sign out, restart, shut down.
- **Clipboard history:** text, links, colours, images and files; preview pane, type filter, pin, delete, paste; paste as plain text into the previous window via `SendInput`.
- **App:** tray icon (Open / Clipboard / Reload / Settings / Quit, and it survives an Explorer restart); launch at login (HKCU `Run`); single instance (a second launch shows the palette); `--selftest`.

**Not ported yet:** brand logos, file search, snippets, AI, window commands, Raycast extensions, menu-item search, running apps, per-command hotkeys, favicons, world clock and onboarding. The core, and therefore ranking, is the same on both machines.

**Known limitations:**
- **Emoji in the list are monochrome.** WPF can't draw colour fonts. They paste in colour.
- **Ctrl+Space** is the input-method switch on Chinese and Japanese keyboards. Pick another hotkey if you use one.
- **Ctrl+Alt+V** is AltGr+V on some layouts.
- **Pasting into elevated windows is blocked by Windows (UIPI).** The item is still copied.
- **The settings window uses the standard light WPF controls.**
- **Replaced indexes are leaked**, as on the Mac. The C ABI has no `lc_free`, and reloads are rare.

## Not verified on macOS

All of the following compiles; none of it has run:
- **Runtime:** the P/Invoke signatures against the real DLLs, shell COM interop, `RegisterHotKey`, `AddClipboardFormatListener` and the clipboard formats, `SendInput` paste, DPAPI, `Shell_NotifyIcon`, and the cloak/`SW_SHOWNA` trick under WPF.
- **Look:** acrylic/Mica with `WindowChrome`, the Segoe Fluent Icons code points, fonts, spacing and colours, and corner rounding.
- **Behaviour:** focus stealing (`SetForegroundWindow` plus the `AttachThreadInput` fallback), positioning across mixed-DPI monitors, Store-app launch through `explorer.exe shell:AppsFolder\…`, and Settings page commands.
- **Performance:** hidden memory, hotkey to first frame, and keystroke latency. These are the SCOPE budgets: ≤ 30 ms show and ≤ 1 frame keystroke. research/architecture.md allows ≤ 70 MB hidden for a .NET shell.
- **build.ps1:** it was never executed, because there is no PowerShell here.

## PC test checklist

1. `.\windows\build.ps1 -Bangs …` finishes, and `dist\` holds `BetterPalette.exe`, `bp_core.dll` and `data\` (WindowsSettings.json, WindowsSettings.strings.json, emoji.tsv, bangs.json).
2. `dist\BetterPalette.exe --selftest out.json`:
   - The counts show apps > 50, settings ≈ 290, bangs ≈ 13k and emoji 1,923.
   - The `notepad`, `bluetooth`, `!yt lofi`, `2*(3+4)` (14) and `5 km to mi` queries look right.
3. **Startup:** launch it. Nothing flashes, and the tray icon appears. In Task Manager, note the memory while hidden.
4. **Opening:**
   - Ctrl+Space opens instantly, centred near the top of the monitor under the mouse, with the field focused.
   - On 22H2+ it has an acrylic background and rounded corners.
   - Esc clears, then closes. Clicking elsewhere closes it, and the previous app gets focus back.
5. **Apps:**
   - Type an app name and press ↵: it launches.
   - A Store app (Calculator, Terminal) launches.
   - Ctrl+↵ shows it in Explorer, and Ctrl+K → Run as Administrator raises a UAC prompt.
   - Icons appear.
6. **Settings pages:** `bluetooth`, `display`, `default apps` and `control panel` open the right page.
7. **Bangs:** `!yt lofi` and `lofi yt!` search YouTube, and `!g` lists completions.
8. **Calculator:** `2*(3+4)` then ↵ copies 14 (HUD). Ctrl+↵ pastes it into Notepad.
9. **Conversion:** `100 usd` gives CAD once `%LOCALAPPDATA%\BetterPalette\ecb-rates.xml` exists. `5 km to mi` works offline.
10. **URLs and quicklinks:** `google.com` opens, and `ddg cats` searches DuckDuckGo.
11. **Emoji:** `e` + space enters emoji mode. `heart` ↵ pastes ❤️ into Notepad.
12. **Clipboard history:**
    - Copy some text, an image (Win+Shift+S) and files in Explorer.
    - Ctrl+Alt+V lists them with previews. ↵ pastes into the previous window, and Shift+↵ pastes plain text.
    - Ctrl+P pins, Ctrl+D deletes, and Tab filters.
    - Ctrl+Space Ctrl+Space also opens it. `cb` previews it, and `cb foo` searches it.
13. **Clipboard privacy:**
    - A password copied from 1Password, Bitwarden or KeePassXC is *not* recorded.
    - `Select-String -Path $env:LOCALAPPDATA\BetterPalette\clipboard.db -Pattern <a word you copied>` finds nothing.
14. **Keys:** Ctrl+1–9 runs that row. Ctrl+K opens the panel, and ↑↓ ↵ Esc work in it.
15. **System commands:**
    - `lock` locks the screen.
    - `empty recycle bin` shows Explorer's confirmation.
    - `restart` and `shut down` ask first. Cancel them.
16. **Settings:**
    - Record a new hotkey; it works at once.
    - Add a quicklink and an alias, and toggle bangs, settings and commands.
    - "Launch at login" writes `HKCU\…\Run\BetterPalette`.
    - `%APPDATA%\BetterPalette\settings.json` updates.
17. **Two monitors, mixed DPI:** the palette opens on the mouse's monitor at the right size. Dragging it is remembered.
18. **Robustness:**
    - `taskkill /f /im explorer.exe & start explorer`: the tray icon comes back.
    - Launching the exe again shows the palette instead of starting a second copy.
    - Alt+F4 on the palette only hides it.
19. **Latency:** it should feel instant. If typing lags, the next step is a custom-drawn results list (`OnRender`), as on the Mac.
