# Third-party code and data

BetterPalette is private and unlicensed. Record anything lifted or bundled here: what, where from, pinned at, licence.

| What | From | Pinned | Licence | How it's used |
|---|---|---|---|---|
| Bang database (DuckDuckGo + Kagi merged) | `~/Coding/bang` (ReBang, own project) `public/bangs.*.json` | build-time copy | Kagi bangs MIT; DDG list terms unclear (private use) | Bundled as `Resources/bangs.json` |
| Brand SVG logos + metadata | [simple-icons/simple-icons](https://github.com/simple-icons/simple-icons) | see `.examples/INDEX.md` | CC0 (logos are trademarks of their owners) | Bundled as `Resources/logos/*.svg` + `logos.json` |
| Emoji names | macOS `CoreEmoji.framework` `AppleName.strings` | read at runtime | Apple system resource | Not copied; read in place |
| Currency rates | ECB euro reference rates (daily XML) | fetched at runtime | ECB public data | Cached in Application Support |
| Ideas (not code): settings `.appex` scan | Loungy `Apps.swift:44-56` | — | MIT | Re-implemented |
| Ideas (not code): cloaked/pre-created window, frecency | PowerToys Command Palette | — | MIT | Re-implemented |
| Extension runtime (`extension-manager.js`: manager, worker, reconciler, `@vicinae/api`, `raycast-api-compat`; bundles React 19.1.1 + react-reconciler 0.32.0, MIT) | vicinaehq/vicinae `src/typescript/extension-manager` (`v0.29.0`) | `c3415a3`, sha256 `abdf91e4…1497abd` | GPL-3.0 (private use) | Vendored unmodified in `vendor/vicinae-runtime/` (see its README), copied to `Resources/vicinae-runtime/`, run by `ExtensionHost.swift` |
| Protocol reference (not code): host side of `figura/manager.fig` + `figura/tsapi.fig`, dropdown/search event order from `src/server/src/extension/views/extension-view-host.cpp:250-430` | vicinaehq/vicinae | `c3415a3` | GPL-3.0 | Re-implemented in `macos/Sources/Extensions/` |
| Node.js runtime | nodejs.org `node-v22.23.1-darwin-arm64.tar.gz`, sha256 `ef28d8fa…a953` (same pin as vicinae `CMakeLists.txt:231-235`) | v22.23.1 | MIT (+ bundled deps' licences) | Downloaded on first extension run to `Application Support/BetterPalette/runtime/` (only `bin/node`); the installer also keeps its `npm` |
| esbuild (installer only) | npm `esbuild@0.25.9` via `scripts/esbuild-pin/package-lock.json` | 0.25.9 | MIT | Builds extensions in `scripts/install-extension.sh`; installed with `npm ci --ignore-scripts` |
| Raycast extensions (e.g. svgl) | [raycast/extensions](https://github.com/raycast/extensions) `extensions/<name>` | `29c078c4` (see `extensions.lock.json`) | MIT | Built from source by `scripts/install-extension.sh` into Application Support; never from Raycast's store |
| Ideas (not code): hooking `@raycast/api` resolution through `Module.prototype.require` in the extension worker; Raycast `Icon` names as kebab-case values; `Toast` action fields and `PKCEClient.getRedirectURI` (both stubbed or Raycast-bound in Vicinae) | vicinaehq/vicinae `src/typescript/extension-manager/src/patch-require.ts:30-70`, `src/typescript/api/src/api/{toast,oauth,icon}.ts` | `c3415a3` | GPL-3.0 (private use) | Re-implemented in our own `macos/Sources/Extensions/bp-overlay.js` (preloaded with `node -r`; the vendored runtime stays unmodified), bundled next to `extension-manager.js` |
