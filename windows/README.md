# BetterPalette for Windows (M2)

The Windows shell: **WPF on .NET 10 LTS**, x64, over the same Rust core as the Mac app (`core/`, C ABI in `core/include/bp_core.h`, loaded as `bp_core.dll`). WPF rather than WinUI 3 follows SCOPE.md §10.4: it's what Raycast's Windows app and Flow Launcher use, and it's mature on .NET.

**Status (2026-10-11): runs on the PC, and `windows/test.ps1` is green after every merge.** Every Mac feature that has a Windows equivalent is ported ([PARITY.md](PARITY.md)), Raycast extensions included. History: written and compiled on macOS only on 2026-10-01; first run, fixes and measurements on the PC on 2026-10-03.

Where things are:

| Need | Go to |
|---|---|
| Features, keys, Raycast extensions, settings window, known limits | [FEATURES.md](FEATURES.md) |
| What is ported and what is not | [PARITY.md](PARITY.md) |
| Per-file map of `BetterPalette.Windows/` | [`.agent/architecture.md`](../.agent/architecture.md#windows-per-file-map) |
| `test.ps1`, `--selftest`, `--perf`, `--verify-live`, the PC checklist | [`.agent/testing.md`](../.agent/testing.md#testing-on-the-pc) |
| Releasing a build | [`.agent/releasing.md`](../.agent/releasing.md) |
| Conventions (no NuGet packages, Mac twins) | [`.agent/conventions.md`](../.agent/conventions.md) |

## Build on the PC

You need:
- Windows 10 version 2004 (build 19041) or later: the project targets `net10.0-windows10.0.19041.0` for the WinRT OCR API.
- Rust, MSVC toolchain (`rustup default stable-x86_64-pc-windows-msvc`; 1.94.1 is the version it is built with). This also needs the Visual Studio Build Tools' C++ workload, for `link.exe`.
- The .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10` (.NET 8 LTS ends in November 2026).
- Nothing else is needed for bangs: Kagi's bang list is `shared/bangs.json`. For Brand Icons, run `bash scripts/fetch-examples.sh` once (Git Bash) to fetch simple-icons.

From PowerShell, in the repo:

```powershell
.\windows\build.ps1                                # -> windows\dist\
.\windows\build.ps1 -Install                       # also copies to %LOCALAPPDATA%\Programs\BetterPalette and starts it
```

From an MSYS2 MINGW64 shell, or Git Bash:

```bash
powershell.exe -NoProfile -ExecutionPolicy Bypass -File windows/build.ps1 -Install
```


**What the script does:**
1. Builds `core\target\release\bp_core.dll` with `cargo rustc --release --locked --lib --crate-type cdylib`.
2. Runs `dotnet publish -c Release -r win-x64 --self-contained false` with ReadyToRun into `windows\dist` (`-NoReadyToRun` skips it).
3. Copies in `bp_core.dll` and the bang list as `data\bangs.json`.
4. Builds the user manual (`scripts/build-docs.sh`) into `dist\manual` for F1, when Git for Windows' bash and Python are installed; otherwise warns and leaves it out.

**Options:** `-SkipCore` reuses an existing DLL. `-Install` stops any running copy first.

**Self-test:** `dist\BetterPalette.exe --selftest out.json` builds every index, runs sample queries and writes the top results and the counts. It uses its own temp data folder, never touches your settings or clipboard, shows nothing on screen (no HUD), closes, moves or focuses no windows (Quit All and Switch Windows are only listed; window commands are checked on made-up frames) and makes no network request (Ask AI is checked on its wire format), then exits. It toggles Caffeinate on and off once.

### Why `Cargo.toml` still says `["staticlib", "rlib"]`

The task said to add `cdylib` there. I didn't, because it breaks the Mac build. With a cdylib, `cargo build` also writes `libbp_core.dylib` next to `libbp_core.a`, and `swiftc -L … -lbp_core` in `scripts/build-macos.sh` then links the dylib by its absolute build path. I checked this on this Mac with a scratch target dir (`otool -L` showed the dylib).

`build.ps1` chooses the crate type on the command line instead. That gives the same DLL with no change to `core/`.


## Testing

```powershell
.\windows\test.ps1              # core tests, build (warnings are errors), self-test assertions, perf budgets
.\windows\test.ps1 -SkipPerf    # without the on-screen perf run
```

The flags (`--selftest`, `--perf`, `--snapshot`, `--verify-live`, ...), the budgets and the PC checklist are in [`.agent/testing.md`](../.agent/testing.md#testing-on-the-pc).

## One settings.json for both OSes

The Mac starts from defaults when it can't decode the settings file (it keeps the file beside it, `settings.unreadable-<date>.json`), so Windows never writes a key in a shape the Mac doesn't expect:
- Hotkeys are Carbon `{keyCode, modifiers}` objects on the Mac and strings here, so Windows keeps its own in `windowsHotkey` and `windowsClipboardHotkey` and leaves `hotkey`/`clipboardHotkey` alone.
- Windows-only keys start with `windows` (`windowsTranslucency`, `windowsGpuRendering`). The tray icon uses the Mac's `showMenuBarIcon`.
- Quicklink ids are upper-case UUIDs, as Swift writes them, so aliases and favourites match across OSes.
- `clipboardIgnoredApps` may hold Mac bundle ids: they're ignored here, and the built-in password managers always apply.
- System command ids are the Mac's (`sys:logout`, `sys:opentrash`). Files from older Windows builds are migrated on load.
- Both builds keep keys they don't know. Windows through `[JsonExtensionData]`; the Mac (2026-10-07, `macos/Sources/SettingsPassthrough.swift`) re-reads the file on every save and keeps every key, and every field inside quicklinks, AI commands, agents, MCP servers, layouts and snippets (matched by id), that it didn't write. `scripts/test.sh` runs a file written by this build's own `SettingsData` (`scripts/fixtures/settings-windows.json`) through a Mac save and fails if anything is lost.

## Compile check on macOS

```bash
bash dotnet-install.sh --channel 8.0 --install-dir ~/.dotnet --no-path      # once (Microsoft's script)
DOTNET_CLI_TELEMETRY_OPTOUT=1 ~/.dotnet/dotnet build windows/BetterPalette.Windows -c Release
(cd core && cargo check --release --target x86_64-pc-windows-msvc && cargo test --release)
```

The project sets `EnableWindowsTargeting`, so the Windows Desktop reference pack restores on macOS. `TreatWarningsAsErrors` is on, and the build has 0 warnings.

The target framework is `net10.0-windows10.0.19041.0`, a Windows SDK TFM: it brings the WinRT projections (`Windows.Media.Ocr`, `Windows.Graphics.Imaging`) with no NuGet package, and puts `Microsoft.Windows.SDK.NET.dll` (about 25 MB) and `WinRT.Runtime.dll` next to the exe. Only `Ocr.cs` names a WinRT type, so that assembly loads the first time OCR runs, never at startup; it's left out of ReadyToRun (`PublishReadyToRunExclude`).

## Dependencies

**No NuGet packages.** Win32 is reached through raw P/Invoke (`Native/`), and the shell COM interfaces (`IShellItem`, `IEnumShellItems`, `IShellItemImageFactory`, `IShellLinkW`) are declared by hand with `[ComImport]`.

The SDK still downloads its own Microsoft packs from nuget.org. These are part of the toolchain, not dependencies:
- `Microsoft.WindowsDesktop.App.Ref`: the WPF reference assemblies.
- `Microsoft.NETCore.App.Host.win-x64`: the `.exe` launcher.
- `Microsoft.NETCore.App.Crossgen2.win-x64`: for ReadyToRun only.
- `Microsoft.Windows.SDK.NET.Ref`: the WinRT projections that come with the Windows SDK target framework.

**What's used instead of packages:**

| Need | Package avoided | Instead |
|---|---|---|
| Clipboard store | Microsoft.Data.Sqlite | An encrypted append-only log ([FEATURES.md](FEATURES.md#clipboard-history-at-rest)) |
| DPAPI | System.Security.Cryptography.ProtectedData | P/Invoke `CryptProtectData` |
| Tray icon | WinForms `NotifyIcon` | `Shell_NotifyIcon` with a Win32 popup menu |
| JSON, AES-GCM, HMAC, XML, HTTP | — | The base library (`HttpClient` streams Ask AI) |
| OCR | Tesseract wrappers | `Windows.Media.Ocr` through the SDK target framework's projections |
| Image conversion | ImageSharp, Magick.NET | WIC through `System.Windows.Media.Imaging` |
| Global key watching (double-tap) | Hook libraries | `SetWindowsHookEx(WH_KEYBOARD_LL)` on its own thread |
