# macos/: the Mac app

Swift and AppKit (with SwiftUI for the Settings window) over the Rust core. A menu-bar app with no Dock icon. One flat folder of source files, built with plain `swiftc` by `scripts/build-macos.sh`: no Xcode project, no Swift packages. Apple silicon, macOS 14 or later.

| Path | What |
|---|---|
| `Sources/` | The app, one concern per file; `main.swift` is the entry point, `Palette.swift` the window and its modes, `Providers.swift` the data sources, `Core.swift` the C ABI wrapper, `Settings.swift` and `SettingsWindow.swift` the settings |
| `Sources/Extensions/` | The Raycast extension host: Node process management, sandbox, views, forms, OAuth, the Store, and `bp-overlay.js` |
| `Sources/SelfTest*.swift` | The self-test and its checks |
| `AppIcon.icns` | The app icon (made by `scripts/make-icon.swift`) |
| [FEATURES.md](FEATURES.md) | What you can type, the keys, modes, AI, scripts: the terse feature reference |
| [EXTENSIONS.md](EXTENSIONS.md) | Installing and using Raycast extensions |

Build and install:

```bash
INSTALL=1 bash scripts/build-macos.sh    # build into build/, sign, install to ~/Applications, launch
bash scripts/test.sh                     # the full suite (not while someone is using the Mac)
~/Applications/BetterPalette.app/Contents/MacOS/BetterPalette --selftest out.json
```

Step-by-step with expected output: [docs/install-from-source.md](../docs/install-from-source.md).

Depth: [.agent/architecture.md](../.agent/architecture.md) (per-file map at the end), [.agent/testing.md](../.agent/testing.md), [.agent/conventions.md](../.agent/conventions.md).
