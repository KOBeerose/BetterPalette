# Vicinae extension runtime (vendored, unmodified)

`extension-manager.js` is Vicinae's TypeScript extension runtime, bundled into one file. It is the extension manager, its worker, the React reconciler, `@vicinae/api` and the `raycast-api-compat` shim. BetterPalette runs it unchanged with the pinned Node (`macos/Sources/Extensions/NodeRuntime.swift`) and drives it over stdio from `macos/Sources/Extensions/ExtensionHost.swift`.

| | |
|---|---|
| Source | [vicinaehq/vicinae](https://github.com/vicinaehq/vicinae), `src/typescript/extension-manager` (with `../api` and `../raycast-api-compat` aliased in) |
| Tag / commit | `v0.29.0` / `c3415a3` ("chore: bump to v0.29.0") |
| Licence | GPL-3.0 (`LICENSE`, copied from the repo root). BetterPalette is private, so this is private use |
| sha256 | `abdf91e451c73664ece449e3fba585fad32cf3e09408ebd70befd50db1497abd` |
| Size | 438,133 bytes, minified CommonJS |
| Bundled inside | React 19.1.1 and react-reconciler 0.32.0 (MIT) |

## How it was built

It came from the Vicinae bake-off (`research/vicinae-bakeoff.md`), which built the whole v0.29.0 app from source. The file is that build's `src/typescript/extension-manager/dist/runtime.js`, copied here under a new name:

1. `npm ci`, with `npm_config_ignore_scripts=true`, in `src/typescript/api`, `raycast-api-compat` and `extension-manager`. That is Vicinae's CMake target `extension-manager` (`src/typescript/CMakeLists.txt`).
2. Codegen of `src/proto/*.ts` from `figura/*.fig`, using Vicinae's `figura` compiler.
3. `npm run build`, i.e. `node scripts/build.mjs`: esbuild 0.25.9, `bundle: true`, `format: "cjs"`, `platform: "node"`, `minify: true`, with `@vicinae/api` → `../api/src/`, `@vicinae/raycast-api-compat` → `../raycast-api-compat/src` and `react` → `../api/node_modules/react` aliased in.

The same file is `spike/build/extension-manager.js`, with the same sha256. To check it:

```bash
shasum -a 256 vendor/vicinae-runtime/extension-manager.js
```

## Protocol

The protocol is Vicinae's `figura/manager.fig` (host ↔ manager) and `figura/tsapi.fig` (extension → host). Each message is a 4-byte big-endian length followed by JSON-RPC 2.0. The notes on it are at the top of `ExtensionHost.swift`.

## Updating

Rebuild from a newer tag the same way. Then replace the file, update the tag, commit and sha256 above and in `THIRD_PARTY.md`, and re-run `BetterPalette --ext-test svgl/index`.
