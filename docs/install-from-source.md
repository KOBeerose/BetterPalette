# Build and install from source

For anyone who would rather build BetterPalette than download a prebuilt zip. The steps are numbered, each command is exact, and each says what it prints when it worked, so a person or an agent can follow them.

Everything here is read from the repo's scripts (`scripts/build-macos.sh`, `windows/build.ps1`). Where a script does not do something you would expect (a Start Menu shortcut, an uninstaller), the step says what to do by hand. Those gaps are collected at the end of each platform.

Nothing in this guide needs an account or a network service beyond cloning, the toolchains below, and (optionally) the brand logos in [Optional data](#optional-data-brand-icons).

## Contents

- [Mac](#mac)
- [Windows](#windows)
- [Optional data: brand icons](#optional-data-brand-icons)

## Mac

Needs an Apple silicon Mac on macOS 14 or later. `scripts/build-macos.sh` compiles for `arm64-apple-macos14.0` only.

### Prerequisites

Required macOS: 14.0 or later (`MIN_MACOS="14.0"` in `scripts/build-macos.sh`). Required hardware: **Apple silicon**. The script compiles for `arm64-apple-macos14.0` only; an Intel Mac cannot use this build.

The build script calls: `cargo`, `swiftc`, `codesign`, `dsymutil`, `strip`, `ditto`, `python3`, `git`, `security`, `tccutil`, `pkill` and `open`. `swift` is used once to render the app icon if `macos/AppIcon.icns` is missing (it is in the repo). Everything except `cargo` ships with macOS or the Command Line Tools. So there are three things to install.

1. **Xcode Command Line Tools** (give you `swiftc`, `git`, `python3`, `codesign`, `dsymutil`, `strip`). Check: this prints a path such as `/Library/Developer/CommandLineTools` when installed.

```bash
xcode-select -p
```

If it printed an error, install them: this opens a system dialog; click Install and wait for it to finish (a few minutes), then run the check again.

```bash
xcode-select --install
```

Full Xcode is not required. If `swiftc --version` fails after this, run `sudo xcode-select --switch /Library/Developer/CommandLineTools`.

2. **Rust (cargo).** Check: prints `rustc 1.xx.x (...)`. The repo is built with 1.94; no version is pinned and the core has no third-party crates.

```bash
rustc --version
```

If the command is not found, install rustup non-interactively. It prints `Rust is installed now. Great!`.

```bash
curl --proto '=https' --tlsv1.2 -sSf https://sh.rustup.rs | sh -s -- -y
```

Then put cargo on this shell's PATH (new terminals do it by themselves); `cargo --version` should now print a version.

```bash
source "$HOME/.cargo/env"
```

3. **git and python3** come with the Command Line Tools. Check: each prints a version.

```bash
git --version
python3 --version
```

The build uses `python3` (standard library only) to pack the brand logos. If either is missing after step 1, the Command Line Tools install did not finish.

### Get the source

```bash
git clone https://github.com/KOBeerose/BetterPalette.git
cd BetterPalette
```

It prints `Cloning into 'BetterPalette'...` and ends without an error.

### Optional: brand icons

Skip this and Brand Icons is simply empty. To include them, run the `git clone` from [Optional data](#optional-data-brand-icons) now, from the repo folder.

### Build and install

This builds the core and the app, signs it, installs it and launches it (details and output below).

```bash
INSTALL=1 bash scripts/build-macos.sh
```

What it does, in order, and what it prints:

1. `==> core`: builds the Rust core as a static library (`core/target/release/libbp_core.a`).
2. `==> app`: compiles `macos/Sources/*.swift` and `macos/Sources/Extensions/*.swift` with `swiftc`, writes `Info.plist` (the version comes from the `VERSION` file) into `build/BetterPalette.app`.
3. `==> data`: copies the extension runtime and emoji list. The bang list is Kagi's bangs (MIT), `shared/bangs.json`, which is in the repo. If the simple-icons checkout is missing it prints `(no simple-icons at ...; run scripts/fetch-examples.sh) — logos disabled`; that is fine, Brand Icons is just empty (see [Optional data](#optional-data-brand-icons)).
4. Signs the app. If your login keychain has a code-signing identity called `KobeTools Dev`, it is used. Otherwise it signs ad hoc. Either works for a build you made yourself.
5. Because `INSTALL=1` is set: quits a running BetterPalette, replaces `~/Applications/BetterPalette.app` with the new build, and launches it.

The last two lines when it worked:

```
Built /…/build/BetterPalette.app (… MB, signed: -)
Installed to /Users/<you>/Applications/BetterPalette.app
```

(`signed: -` means ad hoc.) The app is a menu-bar app, so no Dock icon appears. Look for its icon in the menu bar.

Installing into `/Applications` instead: `INSTALL=1 INSTALL_DIR=/Applications bash scripts/build-macos.sh` (the script reads `INSTALL_DIR`, default `~/Applications`). Writing to `/Applications` needs your user to be an administrator. `scripts/release.sh` is not an installer: it runs the full tests, bumps `VERSION`, commits, tags and pushes, and only then installs. Do not use it to install.

To build without installing, leave `INSTALL=1` off. The app is then at `build/BetterPalette.app`.

### First launch and permissions

The default hotkey is Control-Option-Space. The first run shows a welcome tour with the hotkey, the features, permissions and an AI step.

macOS asks for each permission only when you first use the feature that needs it. Everything else works without them. Grant them in System Settings → Privacy & Security (or from BetterPalette's own Settings → Privacy & Permissions, whose Grant button opens the right pane):

| Permission | Needed for |
|---|---|
| Accessibility | pasting into the app you were in, menu-item search, window commands, reading selected text, double-tap to open |
| Input Monitoring | snippet expansion as you type |
| Screen Recording | Copy Text and Scan QR Code on a screen area, Ask AI about the screen |
| Calendars, Contacts | My Schedule, Search Contacts |
| Automation | system commands that go through Finder or System Events |

If you rebuild with a different signing identity, macOS no longer recognises the app and the build script resets its privacy grants (`tccutil reset All dev.kobetools.betterpalette`). Grant them again once. Building with the same identity each time avoids that.

### Launch at login

Open Settings (⌘, with the palette open, or the menu-bar icon → Settings) → General → Startup → **Launch at login**. The first-run tour has the same switch. Under the hood it calls `SMAppService.mainApp.register()` (`macos/Sources/Settings.swift`), so the app then appears in System Settings → General → Login Items & Extensions. If the switch does not stay on, check that list and allow BetterPalette there.

There is no command-line flag or script for this; it is a Settings switch only.

### Check that it works

- Press Control-Option-Space. The palette opens.
- Type `2*(3+4)`. The first row is a card with 14.
- Optional: `~/Applications/BetterPalette.app/Contents/MacOS/BetterPalette --selftest /tmp/out.json` runs the headless self-test and writes a JSON report; it shows nothing and touches none of your data.

### Expected end state (Mac)

- [ ] `~/Applications/BetterPalette.app` exists (`ls -d ~/Applications/BetterPalette.app` prints it) and its icon is in the menu bar.
- [ ] Control-Option-Space opens the palette; `2*(3+4)` shows 14.
- [ ] The permissions you want are granted (System Settings → Privacy & Security).
- [ ] With Launch at login on, BetterPalette is listed in System Settings → General → Login Items & Extensions and starts after you log in.

### Update

This pulls new source and rebuilds over the installed copy; the app restarts and your settings are kept.

```bash
cd BetterPalette
git pull
INSTALL=1 bash scripts/build-macos.sh
```

Your settings stay in `~/Library/Application Support/BetterPalette/`.

### Uninstall

There is no uninstall script. By hand:

```bash
osascript -e 'tell application id "dev.kobetools.betterpalette" to quit'
rm -rf ~/Applications/BetterPalette.app        # or /Applications/BetterPalette.app
```

Turn off Launch at login first (Settings) so no Login Items entry is left behind. To remove your data as well: `rm -rf ~/Library/Application Support/BetterPalette ~/Library/Logs/BetterPalette ~/Library/Caches/BetterPalette`. Extensions you installed live under `~/Library/Application Support/BetterPalette/extensions/`.

### Mac: what the scripts do not do

| Where | Missing | Do this by hand |
|---|---|---|
| `scripts/build-macos.sh` | No uninstall. | The commands above. |
| `scripts/build-macos.sh` | No way to enable Launch at login from the command line. | Settings → General → Startup. |
| `scripts/build-macos.sh` | Default install folder is `~/Applications`, and the header comment does not mention `INSTALL_DIR`. | Pass `INSTALL_DIR=/Applications`. |

## Windows

Needs 64-bit Windows 10 version 2004 (build 19041) or later. The build is x64 (`win-x64`, `PlatformTarget` x64); on an ARM PC it runs under emulation.

### Prerequisites

Run these in an ordinary (not elevated) PowerShell window unless a step says otherwise. They use `winget`, which is part of Windows 10 (recent) and 11; check with `winget --version`. If winget is missing, install "App Installer" from the Microsoft Store. After installing tools, **open a new PowerShell window** so the new PATH is picked up.

`windows\build.ps1` itself checks for `cargo` and the .NET 10 SDK and stops with a hint if either is missing. It does not check for the C++ build tools, Git or Python.

1. **Git** (also gives Git Bash, used for the optional logos and for building the offline manual). Check: prints `git version 2.x`.

```powershell
git --version
```

Install if missing:

```powershell
winget install --id Git.Git -e
```

2. **Visual Studio Build Tools with the C++ workload** (the Rust MSVC toolchain needs `link.exe`). Check: this prints an install path when the C++ tools are present; no output means they are not installed.

```powershell
& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
```

Install if missing (accept the UAC prompt; it takes several minutes and several GB):

```powershell
winget install --id Microsoft.VisualStudio.2022.BuildTools -e --override "--quiet --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"
```

3. **Rust, MSVC toolchain.** Check: prints `rustc 1.xx.x`, and `rustc -vV` should show `host: x86_64-pc-windows-msvc`.

```powershell
rustc --version
```

Install if missing, then open a new PowerShell window and select the MSVC toolchain (`build.ps1` warns if the host triple is different; the repo is built with 1.94.1):

```powershell
winget install --id Rustlang.Rustup -e
rustup default stable-x86_64-pc-windows-msvc
```

(`rustup default stable-msvc` also works on current rustup; the full triple above is the one `build.ps1` names.)

4. **.NET 10 SDK.** The project targets `net10.0-windows10.0.19041.0`, so Windows 10 version 2004 (build 19041) or later is required. Check: one of the lines printed starts with `10.`.

```powershell
dotnet --list-sdks
```

Install if missing (this is the exact command `build.ps1` prints):

```powershell
winget install Microsoft.DotNet.SDK.10
```

The SDK includes the .NET 10 Desktop Runtime that the built app needs, so nothing else is needed on the machine that builds. A different PC that only runs a prebuilt copy needs `winget install --id Microsoft.DotNet.DesktopRuntime.10 --exact` (what `install.ps1` runs).

5. **Python 3 (optional).** With Git Bash it lets `build.ps1` build the offline manual (F1 in the palette); without it the build prints `No Git Bash or Python: the manual (F1) is left out of this build.` Use a real Python, not the Microsoft Store stub (`build.ps1` ignores `WindowsApps`). Check, then install if missing:

```powershell
python --version
winget install --id Python.Python.3.12 -e
```

(Package IDs above are the ones winget publishes; the Python version ID is not referenced by any script in the repo, so verify it on the target machine with `winget search Python.Python`.)

6. **Execution policy.** If PowerShell refuses to run `.\windows\build.ps1` ("running scripts is disabled on this system"), run the script with a one-off bypass instead of changing the machine's policy:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\windows\build.ps1 -Install
```

Node.js is not needed to build or run BetterPalette. The extension installer downloads its own pinned Node (checksum-verified) the first time you install a Raycast extension.

Not confirmed on a clean machine from this repo (verify on the target machine): the exact `winget` IDs for Git, Rustup, Build Tools and Python, and the `vswhere` check. The .NET SDK and Desktop Runtime IDs are the ones the repo's own scripts use.

### Get the source

```powershell
git clone https://github.com/KOBeerose/BetterPalette.git
cd BetterPalette
```

### Optional: brand icons

Skip this and Brand Icons is simply empty. To include them, run the `git clone` from [Optional data](#optional-data-brand-icons) now, from the repo folder.

### Build and install

This builds `bp_core.dll` and the app, installs it to `%LOCALAPPDATA%\Programs\BetterPalette`, creates the Start menu shortcut and starts it (details and output below).

```powershell
.\windows\build.ps1 -Install
```

Add `-NoReadyToRun` for a faster build and a slower first launch. If the PowerShell execution policy blocks the script, run it as `powershell -NoProfile -ExecutionPolicy Bypass -File .\windows\build.ps1 -Install`.

What it does, in order:

1. Builds `core\target\release\bp_core.dll` (`cargo rustc --release --locked --lib --crate-type cdylib`). Prints `Building the core (bp_core.dll)...`.
2. `dotnet publish -c Release -r win-x64 --self-contained false` into `windows\dist`. Prints `Publishing the shell...`. The app needs the .NET 10 Desktop Runtime, which the SDK includes.
3. Copies in `bp_core.dll`, the bang list (Kagi's bangs, `shared/bangs.json`), and the brand-logo pack if `.examples\simple-icons` exists (`Logos: <n> from …`; otherwise a warning that Brand Icons will be empty).
4. Builds the manual into `dist\manual` if Git Bash and Python are present (`Manual: …`).
5. Renders the colour emoji pack with the new exe (`Emoji: … MB pack`).
6. Prints `Built …\windows\dist\BetterPalette.exe` and a table of the exe and DLLs with SHA-256 prefixes.
7. Because of `-Install`: stops a running BetterPalette, replaces `%LOCALAPPDATA%\Programs\BetterPalette` with `windows\dist`, creates the Start menu shortcut `BetterPalette.lnk`, and starts it. Prints `Installed to …\Programs\BetterPalette (unsigned: SmartScreen may ask on first run).`

If SmartScreen shows "Windows protected your PC", choose More info, then Run anyway. The build is not signed.

### Start menu shortcut

`windows\build.ps1 -Install` creates `BetterPalette.lnk` in your Start menu Programs folder, pointing at `%LOCALAPPDATA%\Programs\BetterPalette\BetterPalette.exe`, so BetterPalette shows up in Start menu search. (If your copy of the script predates that, create it by hand:

```powershell
$exe = Join-Path $env:LOCALAPPDATA 'Programs\BetterPalette\BetterPalette.exe'
$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'BetterPalette.lnk'))
$link.TargetPath = $exe; $link.WorkingDirectory = Split-Path $exe; $link.Description = 'BetterPalette'; $link.Save()
```

This is what `site\landing\install.ps1` does for the prebuilt download.)

### First launch

The default hotkey is Ctrl+Space (Ctrl+Alt+V opens clipboard history). A tray icon appears; the welcome tour opens on first run and has a Launch at login switch.

### Launch at login

Settings → General → **Launch at login** (also in the welcome tour). Open Settings from the tray icon, or Ctrl+, in the palette. It writes the value `BetterPalette` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, pointing at the running exe (`App.LaunchAtLogin` in `windows/BetterPalette.Windows/App.xaml.cs`). To check: `Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run -Name BetterPalette`. Turn the switch on after installing to the final location, because it stores the path of the exe that is running.

### Check that it works

- Press Ctrl+Space. The palette opens.
- Type `2*(3+4)`. The first row is a card with 14.
- Optional: `& "$env:LOCALAPPDATA\Programs\BetterPalette\BetterPalette.exe" --selftest "$env:TEMP\selftest.json"` writes a JSON report and shows nothing.

### Expected end state (Windows)

- [ ] `%LOCALAPPDATA%\Programs\BetterPalette\BetterPalette.exe` exists and its tray icon is showing.
- [ ] A Start menu entry "BetterPalette" exists (`Test-Path (Join-Path ([Environment]::GetFolderPath('Programs')) 'BetterPalette.lnk')` prints `True`) and Start search finds it.
- [ ] Ctrl+Space opens the palette; `2*(3+4)` shows 14.
- [ ] With Launch at login on, `Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run -Name BetterPalette` prints the exe path, and the app starts when you sign in.

### Update

This pulls new source and rebuilds over the installed copy; the app restarts and your settings are kept.

```powershell
cd BetterPalette
git pull
.\windows\build.ps1 -Install
```

Settings stay in `%APPDATA%\BetterPalette` and `%LOCALAPPDATA%\BetterPalette`. If Launch at login was on, the Run entry still points at the same path and keeps working.

### Uninstall

There is no Add/Remove Programs entry and no uninstaller in the build. The repo's installer script can do the removal from a local copy:

```powershell
$env:BP_UNINSTALL = 1; powershell -NoProfile -ExecutionPolicy Bypass -File .\site\landing\install.ps1
```

It stops BetterPalette, deletes `%LOCALAPPDATA%\Programs\BetterPalette`, deletes the Start Menu shortcut `BetterPalette.lnk` and removes the `Run` value. It prints `Removed BetterPalette. Your settings and data are still in …\BetterPalette; delete that folder to remove them too.` Delete `%LOCALAPPDATA%\BetterPalette` and `%APPDATA%\BetterPalette` to remove data.

### Windows: what the scripts do not do

| Where | Missing | Do this by hand |
|---|---|---|
| `windows/build.ps1` | No uninstall entry in Settings → Apps, no uninstaller of its own. | Run `site/landing/install.ps1` with `BP_UNINSTALL=1`, as above. |
| `windows/build.ps1` | No flag to enable start at login. | Settings → General → Launch at login. |
| `windows/build.ps1` | Does not install Visual Studio Build Tools, Rust or the .NET SDK; it only checks for `cargo` and the .NET 10 SDK and stops with a hint. | The prerequisites above. |
| `windows/build.ps1` | The build is unsigned, so SmartScreen warns. | More info, then Run anyway. |
| `site/landing/install.ps1` | Cannot install a local build; it always downloads from the site. | Use `build.ps1 -Install`. |

## Optional data: brand icons

Brand Icons (`logo` mode and the brand tiles) come from the simple-icons repository, read at build time and never committed. The app works without them: Brand Icons is empty. To include them, clone simple-icons where the build looks for it, before building. This prints nothing on success and creates `.examples/simple-icons`:

```bash
git clone --depth 1 https://github.com/simple-icons/simple-icons.git .examples/simple-icons
```

On Windows run it from Git Bash, or from PowerShell the same command works (create the folder first with `New-Item -ItemType Directory -Force .examples`). The next build prints `Logos: <n> from …` (Windows) or `<n> logos` (Mac).

`bash scripts/fetch-examples.sh` also fetches simple-icons, but it takes no project name: it clones every reference project listed in `scripts/examples.txt` into `.examples/` (about 20 repositories, some large) and writes `.examples/INDEX.md`. Use it only if you want those references too. To use a checkout elsewhere, set `SIMPLE_ICONS_DIR=<path>` on the Mac or pass `-SimpleIcons <path>` to `windows\build.ps1`.

The bang list (`!yt lofi`) is Kagi's bangs (MIT), `shared/bangs.json`, and is part of the repo, so there is nothing to fetch for it.

More on the repo: [README](../README.md), [`.agent/README.md`](../.agent/README.md), [`windows/README.md`](../windows/README.md), [`scripts/README.md`](../scripts/README.md).
