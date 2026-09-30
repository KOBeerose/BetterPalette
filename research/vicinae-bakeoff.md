# Vicinae bake-off (2026-09-30)

**Question:** should BetterPalette fork the Vicinae app, or keep its own core and native shells and lift only Vicinae's Raycast extension runtime? Everything below was measured on this Mac (M1 Max, macOS 26.7), against Vicinae **v0.29.0** built from source.

## Building from source

- The pinned tag is `v0.29.0` (`c3415a3`). It needs about 50 Homebrew packages, because `libqalculate` pulls in brew Qt 6.11.2, gnuplot, cairo and more, plus `qttools` and `qtimageformats`. CMake's FetchContent also downloads KDE framework sources.
- **Xcode 26.2's toolchain can't build it.** Its libc++ lacks `std::views::join_with`, which is C++23. The Command Line Tools' clang 21 with the **MacOSX26.5 SDK** works:

  ```
  DEVELOPER_DIR=/Library/Developer/CommandLineTools cmake -S . -B build -G Ninja \
    -DCMAKE_BUILD_TYPE=Release -DQT_DIR=/opt/homebrew \
    -DCMAKE_C_COMPILER=$CLT/usr/bin/clang -DCMAKE_CXX_COMPILER=$CLT/usr/bin/clang++ \
    -DCMAKE_Swift_COMPILER=$CLT/usr/bin/swiftc -DCMAKE_OSX_SYSROOT=$CLT/SDKs/MacOSX26.5.sdk
  ```

- The npm steps ran with `npm_config_ignore_scripts=true` and still built.
- `scripts/macdeploy.sh` assembles `Vicinae.app` (128 MB), but its final audit fails: `vicinae-browser-link` still links brew Qt by absolute path. That's fine locally and would matter for distribution. I re-signed the app with "KobeTools Dev" myself.
- **First-run side effects, with no prompt:**
  - It writes native-messaging manifests into the Chrome and Edge profile folders (`…/NativeMessagingHosts/com.vicinae.vicinae.json`).
  - It starts clipboard recording into `~/.local/share/vicinae/clipboard.db`.
  - It downloads Node 22.23.1 from nodejs.org, sha256-verified. That part is good practice.
- **Network defaults** were neutralised before the first launch:
  - `telemetry.system_info: false` and `favicon_service: "none"` in `~/.config/vicinae/settings.json`.
  - `VICINAE_UPDATE_FORCE_VERSION=dev` disables update checks.
  - `VICINAE_API_URL=http://127.0.0.1:9` blackholes the Vicinae API, which also serves currency rates.

## Measurements

| | Spike (`spike/`) | Vicinae v0.29.0 |
|---|---|---|
| Show command → window on screen (`spike/bench/showbench`, 30 runs, polling CGWindowList) | **p50 36 ms**, p95 52 ms. The trigger is a distributed notification, whose delivery delay is included | **p50 98 ms**, p95 119 ms. The trigger is `vicinae-cli open`, which takes about 7 ms to spawn |
| Memory, idle, hidden (`footprint`) | **41 MB** | **98 MB** (77 app + 21 Node runtime) |
| Memory after running svgl once, then closing | — | **315 MB** (145 + 170), not released |
| App size | 1.6 MB | 128 MB + 108 MB Node runtime |
| Stability | — | **1 crash**: SIGABRT, a double free in `QObject::~QObject` inside `startServer` during a `--replace` restart. This build uses Qt 6.11.2, not the tested 6.11.1 |
| Raycast svgl, built from the MIT source at `raycast/extensions@29c078c4`, installed as a local extension | — | **Works unmodified.** `npm ci --ignore-scripts` then esbuild with `@raycast/api` and `react` external. It loaded, ran and fetched logos. Menu-bar commands are not supported by Vicinae at all |

Not measured: keystroke-to-frame in Vicinae. Posting input events needs the Post Event permission, and Screen Recording, which screenshots would need, is not granted either. **Judge text-field feel and looks by hand.** Its hotkey is `control+alt+shift+space` in its config.

## Can the runtime be lifted without the app? Yes, proven

`spike/ext-host/harness.mjs` (about 150 lines) plays the host, the role BetterPalette's Rust core would take. It drives the **unmodified** `extension-manager.js` over stdio: a 4-byte big-endian length, then JSON-RPC, using `Manager/load`, `Manager/ready` and `Manager/messageExtension`.

With only an in-memory `Storage/*` implementation on the host side, svgl ran as follows:
- The first `UI/render` arrived after **147 ms**, and the complete render after **825 ms**, once its network fetch finished.
- The tree was `{"$t":"grid","columns":6,…}`, with a category dropdown and **about 1,000 grid items**, in a 5.1 MB JSON snapshot.
- No crash.

```bash
node spike/ext-host/harness.mjs ~/.local/share/vicinae/node/v22.23.1/vicinae-ext-runtime \
  spike/build/extension-manager.js ~/.local/share/vicinae/extensions/local.svgl index 10
```

**What lifting involves:**
- About 9.5k lines of TypeScript: the extension manager, the `raycast-api-compat` shim, and `@vicinae/api` with its components. It is kept unchanged, as a vendored subtree at a pinned commit.
- The host side of `figura/tsapi.fig` (357 lines) and `manager.fig` (67 lines), implemented in Rust: UI render, Storage, Clipboard, Toast, navigation, apps, and the rest.
- Our own native renderers for the `$t` node types: list, grid, detail, form, action panel and dropdown.

**Design note:** renders are full snapshots, 5 MB for this list. The core should diff them and send the shells patches rather than whole trees. Raycast-style lists filter on the host side, so typing doesn't cause a re-render.

## Verdict

**Lift the runtime, don't fork the app.** The runtime is the part worth having. It is portable, works from source, and is separable at a clean protocol boundary. The app is where Vicinae is weaker for BetterPalette's goals:
- it is about 2.7× slower to show;
- it uses 2.4× the memory at idle, and 315 MB after a single extension;
- it crashed once;
- it has unprompted side effects;
- its build needs non-default toolchains;
- it isn't AppKit or WinUI.

This replaces the M3a starting point in `SCOPE.md`. The shim, reconciler and extension manager are no longer written from scratch, which leaves the host services, our renderers, sandboxing and the source-pinned installer. That roughly halves M3a.

## Cleanup (not yet run; Vicinae is left running for you to try)

`bash scripts/cleanup-vicinae-bakeoff.sh` quits Vicinae and moves its data, config, cache and the two browser manifests to the Trash. The Homebrew packages stay installed; the script prints the list if you want them removed.
