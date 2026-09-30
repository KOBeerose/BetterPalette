# Raycast extension compatibility: feasibility, prior art, cost

Research date: 2026-09-30. Everything here comes from static analysis only. Nothing from the clones was built, installed or run.

- Clone root (called `$C` below): `/private/tmp/claude-502/-Users-tahaelghabi-Coding/8df67ae1-9217-4051-af7f-c40e70696311/scratchpad/clones`
- Analysis scripts and data: `research/raycast-analysis/` (`scan.py`, `agg.py`, `tiers2.py`, `scan.json.gz`). They expect a sparse checkout of raycast/extensions at `29c078c4`.
- `raycast/extensions` was taken at commit `29c078c4` (2026-09-30). It is a sparse checkout of `extensions/*/package.json`, `extensions/*/src/**`, and the `package-lock.json` of the top 100 extensions. The full file tree came from `git ls-tree`.
- `@raycast/api@2.5.3` tarball: unpacked at `.../scratchpad/rcapi/package`.
- Raycast store listings: 3,332 listings from `backend.raycast.com/api/v1/store_listings` (7 pages × 500), saved to `.../scratchpad/sl_p*.json`. They were used only for download counts and platform metadata.

---

## TL;DR

1. **Technically doable, and already done by others.** A Raycast extension is a CommonJS bundle built by esbuild. It keeps `@raycast/api` and `react` **external**, and the host injects them at runtime. A compat host needs three things:
   - its own `@raycast/api` implementation (89 runtime exports)
   - a React reconciler that serializes a JSON UI tree
   - a native renderer for about 6 view types
   Vicinae, SuperCmd, Flare and OpenRay all take this route.
2. **Legally, the code is fine but the services are not.** All 3,341 extensions declare `"license": "MIT"`, and the repo LICENSE is MIT. `@raycast/api` on npm is `"license": "MIT"`, but it contains only TypeScript typings and the `ray` CLI. The runtime is proprietary and inside Raycast.app, so you have to reimplement it. The real exposure is using **Raycast services**:
   - the store API
   - prebuilt S3 zips
   - `*.oauth.raycast.com` PKCE proxies with Raycast's client IDs
   - the `raycast.com/redirect` page

   The Raycast ToS (updated 2026-06-19, §VI) bans scraping and data mining of the Service and derivative works of Service Content. Building from MIT source at a pinned commit avoids nearly all of this.
3. **Coverage on macOS (static import analysis, 3,341 extensions):**
   - MVP (List/Grid/Detail/Form/ActionPanel plus core non-UI APIs): **71% of extensions**, but only **35% of downloads** and **35 of the top 100**.
   - Adding MenuBarExtra, OAuth, selected-text, Finder selection and background intervals: **92% / 74% of downloads / 76 of top 100**.
   - Adding AI (bring your own key) and BrowserExtension: **97% / 94% / 91 of top 100**.
4. **Windows is capped by the ecosystem.** Only **939 extensions (28%) declare `"Windows"`**, though they account for 62% of downloads. Another 1,273 store listings have no `platforms` field at all, which in practice means macOS. The heuristic ceiling on Windows is about **61% of extensions / 69% of downloads / 69 of the top 100**. Even the full-featured tier reaches only 65 of the top 100.
5. **Security.** Raycast runs extensions as unsandboxed Node worker threads with the user's full privileges. 28% of extensions spawn processes, 30% touch `fs` directly, and 18% read `$HOME`. A secure host is possible:
   - one OS process per extension
   - Node `--permission` flags
   - a scrubbed environment
   - an OS sandbox profile
   - install from source at a pinned SHA with `npm ci --ignore-scripts`

   However, any extension granted `child_process` escapes every in-Node restriction.
6. **Recommendation:** **Yes, but as Phase 2–3, opt-in, macOS-first, from source only.** In Phase 1, design the launcher's own extension protocol to be the same shape as the Raycast render tree, so compat is a thin shim rather than a second UI stack. Estimates: MVP ≈ **17–22 person-weeks** (one shared cross-platform UI toolkit; ×~1.3 overall if macOS and Windows UIs are written separately); "most of the top 100 work on macOS" ≈ **32–45 person-weeks** cumulative; the Windows top 100 adds **6–10 person-weeks** on top.
7. **Strategic fact.** Vicinae (GPL-3.0, 10k★) shipped **macOS (.dmg) and Windows (setup.exe, "out of alpha") in v0.29.0 on 2026-09-18**, with Raycast compat included. "A native cross-platform launcher that runs Raycast extensions" is no longer an empty niche. The open differentiator is **auditable, sandboxed, source-pinned** compat.

---

## 1. How Raycast extensions work

### 1.1 Package and manifest

An extension is an npm package whose `package.json` is a superset of npm's format ([manifest docs](https://developers.raycast.com/information/manifest)). Fields that matter to a host:

| Field | Meaning | Ecosystem data (3,341 exts) |
|---|---|---|
| `commands[]` | `name` = `src/<name>.ts(x)` entry; `mode` ∈ `view` / `no-view` / `menu-bar`; optional `interval` (background, ≥1m), `arguments[]`, per-command `preferences[]` | 10,505 commands: 7,062 view, 3,099 no-view, 344 menu-bar. 2,972 extensions have a view command, 1,005 a no-view command, 315 a menu-bar command. 294 use `interval`. 573 use `arguments`. |
| `preferences[]` | `textfield`, `password`, `dropdown`, `checkbox`, `directory`, `file`, `appPicker`; `required` prompts before first run | textfield 1,104, password 903, dropdown 822, checkbox 720, directory 159, appPicker 76, file 43 (extensions using each type) |
| `platforms` | `["macOS"]`, `["Windows"]` or both. Raycast only ships Windows builds of extensions that declare it ([changelog](https://developers.raycast.com/misc/changelog)) | none: 1,261; macOS only: 1,141; macOS+Windows: 903; Windows only: 36 |
| `tools[]`, `ai` | AI tools for Raycast AI `@mentions`, plus instructions and evals. Commands do not need them. | 282 extensions declare tools |
| `license` | Must be MIT for the store | 3,341 / 3,341 `"MIT"` |
| `access` | `public` / `private` (org-only) | all 3,332 listings public |

Every extension folder contains a `package-lock.json` (3,341 / 3,341). In the top 100, 90 use lockfile v3 and 10 use v2.

### 1.2 Build: externals are the whole trick

In `@raycast/api/dist/commands/build/index.js` (minified), `ray build` calls esbuild with:
- `platform:"node"`, `target:"node22.22.2"`, `bundle:true`
- `jsxFactory:"_jsx"`, `jsxFragment:"_jsxFragment"`
- `external: ["@raycast/api","react","react-devtools-raycast","@parcel/source-map"]`

Extra plugins handle special imports:
- **`swift:` imports** are compiled with `xcodebuild … -destination generic/platform=macOS` into `assets/compiled_raycast_swift/<pkg>`. The JS stub `spawn`s that binary with JSON arguments and rejects on `win32`. See `dist/utils/esbuild-plugins/swift-files.js`: `runSwiftFunction` checks `process.platform === "win32"` and uses `join(environment.assetsPath, …)`.
- **`rust:` imports** follow the same pattern with cargo (`rust-files.js`).

Consequences:
- The npm `@raycast/api` has **no runtime**. `dist/index.js` is 531 bytes and only re-exports oclif `run`. `types/index.d.ts` is 9,681 lines. The runtime API ships inside Raycast.app.
- `@raycast/utils` (MIT, [raycast/utils](https://github.com/raycast/utils), v2.3.2) is **bundled into each extension**. It sits on top of about 20 `@raycast/api` symbols, so implementing `@raycast/api` gives you utils for free:
  - `runAppleScript` spawns `osascript` (`$C/raycast_utils/src/run-applescript.ts:86,102`).
  - `runPowerShellScript` spawns `powershell.exe`.
  - `useSQL`/`executeSQL` use `node:sqlite` with a fallback to the `sqlite3` CLI (`src/sql-utils.ts:31-38`).
- The host has to define the `_jsx`, `_jsxs` and `_jsxFragment` globals. Vicinae does this in `$C/vicinae/src/typescript/extension-manager/src/patch-require.ts:4-26`.

### 1.3 Runtime (from Raycast's own descriptions)

From [Raycast blog, 2023-05-31](https://www.raycast.com/blog/how-raycast-api-extensions-work):
- One Node child process, with each command in a **worker thread** (a V8 isolate with its own memory limits).
- A **custom React reconciler** produces a JSON "render tree" after each commit, diffs it against the previous one with **JSON Patch**, and sends patches over **JSON-RPC on stdio file descriptors**.
- The native side turns the patches into Swift view models and then AppKit views.
- Security stance: "rejected traditional sandboxing, instead requiring all extensions to be reviewed and open source."

Raycast 2.0 ([deep dive, 2026-05-14](https://www.raycast.com/blog/a-technical-deep-dive-into-the-new-raycast); GA around 2026-08-19):
- Node is now **bundled**.
- The shell is Swift/AppKit plus WKWebView on macOS, and C#/.NET 8/WPF plus WebView2 on Windows.
- The UI is React in a webview on both platforms.
- The extension runtime model is unchanged for developers.

### 1.4 API surface (`@raycast/api@2.5.3`)

There are **89 runtime (value) exports** plus about 40 type-only exports (extracted list: `raycast-analysis/rc_values.txt`). `Icon` is an enum of **478** names. Raycast's icon artwork is not in the npm package, so a host must supply its own set: Vicinae ships 854 SVGs in `src/server/icons/`; SuperCmd maps to Phosphor.

Main groups:
- **UI:** `List` (Item, Section, Dropdown, EmptyView, `Item.Detail` + Metadata), `Grid`, `Detail` (markdown + Metadata), `Form` (TextField, TextArea, PasswordField, Checkbox, Dropdown, DatePicker, TagPicker, FilePicker, Description, Separator, LinkAccessory), `ActionPanel` (Section, Submenu), about 15 `Action.*` built-ins, `MenuBarExtra`.
- **Non-UI:**
  - `showToast`/`Toast` (mutable, with actions), `showHUD`, `confirmAlert`
  - `LocalStorage`, `Cache`, `Clipboard` (copy/paste/read/clear, html/file, transient), `getPreferenceValues`
  - `environment` (supportPath, assetsPath, launchType, `canAccess`, theme…), `launchCommand` (cross-extension), `updateCommandMetadata`
  - `open`, `closeMainWindow`, `popToRoot`, `clearSearchBar`, `useNavigation`
  - `getApplications`, `getDefaultApplication`, `getFrontmostApplication`, `getSelectedText`, `getSelectedFinderItems`, `showInFinder`, `trash`
  - `OAuth.PKCEClient` (RedirectMethod Web/App/AppURI), `AI.ask` (streaming, Raycast Pro), `BrowserExtension.getTabs/getContent` (needs Raycast's browser extension), `WindowManagement`, `Tool` (AI tools), plus 30-odd deprecated pre-1.0 aliases that are still in use.

**Churn:** 65 stable `@raycast/api` releases between 2025-09-30 and 2026-09-30 (about 1.25 per week). The 2.x line started around 2026-08 (2.1.0 on 2026-08-27, 2.5.3 now). Pinned versions across extensions: 1,501 on `^1.10x`, then a long tail back to 1.28. Raycast provides the latest runtime to all of them, so a compat layer must implement the **union** including deprecated names. Deprecated names still in use: `ToastStyle` 44, `OpenInBrowserAction` 29, `CopyToClipboardAction` 22, `getLocalStorageItem` 10…

### 1.5 Legal / terms

| Item | Finding |
|---|---|
| raycast/extensions repo | Root `LICENSE`: MIT, "Copyright (c) 2021 Raycast". All 3,341 `package.json` say MIT. 395 extensions have their own LICENSE file: 385 MIT, **3 Apache-2.0** (a mismatch with package.json), 1 with a trademark note on a logo asset. Brand logos and icons in `assets/` are trademarks the MIT license does not cover. |
| `@raycast/api` npm | `"license": "MIT"`, author "Raycast Technologies Ltd.", **no LICENSE file in the tarball**. The contents are typings + CLI only. Implementing against the MIT typings is fine. The proprietary runtime is not distributed and must not be copied or reverse-engineered. |
| Raycast ToS ([terms](https://www.raycast.com/terms-of-service), updated 2026-06-19, §VI) | (a) "not … reverse engineer … the Software". (b) "you will not engage in or use any data mining, robots, scraping or similar data gathering or extraction methods". (c) "not … frame, scrape … distribute or create derivative works based on the Service or the Service Content". I found no clause specific to extensions or other launchers, and no public Raycast statement about Vicinae. |
| Risky pieces (Raycast-operated services) | (1) `backend.raycast.com/api/v1/store_listings` and `/extensions/*` (used by Vicinae, Flare). (2) Raycast-built S3 zips via `download_url`: opaque artifacts that include Raycast-compiled Swift binaries. (3) `*.oauth.raycast.com` PKCE proxies with Raycast-registered client IDs: `$C/raycast_utils/src/oauth/OAuthService.ts:73-124` (asana, github, linear, slack); 46 extensions depend on them. (4) The `raycast.com/redirect?packageName=Extension` page that bounces to `raycast://oauth`: 128 extensions use `OAuth.RedirectMethod.*`. (5) Store search, icons and READMEs. |
| Clean path | Fetch source from GitHub (MIT) at a pinned commit, build locally, never call raycast.com, require user-supplied OAuth client IDs or PATs, and do not use the "Raycast" name for your store. Say "runs extensions written for the Raycast API". This is not legal advice. Before shipping, get a lawyer's view on ToS §VI with respect to trademarks and the OAuth proxies. |

---

## 2. Existing compatibility layers

| Project | Stack / license | Platforms (2026-09) | Install source | Isolation | Maturity |
|---|---|---|---|---|---|
| **vicinaehq/vicinae** | C++/Qt6 + QML; TS extension manager; GPL-3.0 | Linux, **macOS .dmg, Windows setup.exe** (v0.29.0, 2026-09-18; release notes: "Windows release is finally out of alpha", macOS "liquid glass redesign") | Raycast store API + Raycast S3 zip; own Vicinae store; planned "raycast-patches" | One Node process, **worker thread per command**, `env: {...process.env}`, heap cap only | 10k★, 2,589 commits, 135 contributors, 94 releases in 12 months |
| **SuperCmdLabs/SuperCmd** | Electron 40 + React; MIT | macOS only | Own backend `api.supercmd.sh` serving prebuilt bundles ("curated from Raycast store"); fallback: git sparse-checkout of raycast/extensions + npm + esbuild on the user's machine | Extensions run **in the launcher renderer with `nodeIntegration:true, contextIsolation:false, sandbox:false`** | 3.2k★, 763 commits, last push 2026-07-11 |
| **ByteAtATime/flare** | Tauri (Rust) + Svelte; Node SEA sidecar; MIT | Linux; **archived** 2026-01 | Raycast store API + zip | Separate sidecar process, `new Function` with a custom require | 1.5k★; author: "never used Flare as my daily driver… go use Vicinae" |
| **tuanpham-dev/openray** | Tauri + TS `api-shim` + `extension-host` (Node sidecar); MIT | macOS, Windows, Linux | "registry is just a static directory of files", packed archives, local folders | Separate host process | Created 2026-08-28, 83 commits, 0★. Too new to rely on, but a readable MIT reference. |
| Xoshbin/asyar | Tauri/Rust + Svelte 5; GPL/MIT | macOS/Win/Linux | Own store | Iframe + Rust permission gate with declared permissions | **Not Raycast-compatible.** Imports only `.rayconfig` settings and Raycast *script commands*. |
| kunkunsh/kunkun | Tauri + iframe + Deno; GPL-3.0 | macOS/Win/Linux | Own store | Deno `--allow-*` flags built from the manifest (`$C/kunkunsh_kunkun/packages/api/src/api/server/deno.ts:341-383`) | **Not Raycast-compatible.** Useful as a permission-model reference. Last push 2026-02. |

### 2.1 Vicinae (the reference implementation)

It has three TS packages (`$C/vicinae/src/typescript/README.md`): `extension-manager` (Node process), `api` (`@vicinae/api`, published on npm, whose signatures mostly mirror Raycast) and `raycast-api-compat` (a private wrapper of 359 LOC).

**Module injection.** `extension-manager/src/patch-require.ts:28-69`:
- Monkey-patches `Module.prototype.require` (line 66) so that `react`, `react/jsx-runtime`, `react-reconciler`, `@vicinae/api` and `@raycast/api` resolve to host copies (`requireOverrides`, line 54).
- `@raycast/api` is wrapped in a `Proxy` (line 45). Unknown symbols return a throwing stub, `unsupported(prop)` (`raycast-api-compat/src/unsupported.ts:11-28`), so missing APIs "fail loudly" instead of returning `undefined`.

**What is mapped and what is stubbed** (`raycast-api-compat/src/index.ts:8-65`):
- Re-exports Action, AI, Alert, Cache, Color, Detail, environment, Form, Grid, getSelectedText, Icon, Image, Keyboard, List, LocalStorage, OAuth, open, showToast, launchCommand, and the rest.
- `MenuBarExtra` = `unsupported` (`unsupported.ts:31`, comment: "we don't support menu bar commands for now").
- `BrowserExtension.getContent` = unsupported (`browser.ts:10-11`).
- `getSelectedFinderItems` throws "not implemented" (`system.ts:49-51`).
- `environment.canAccess(AI)` returns `false` ("not supported yet", `extension-manager/src/worker.tsx:100`).
- `raycastVersion: "1.0.0"` is faked (`worker.tsx:109`).
- Legacy aliases are covered in `legacy.ts`.

**Reconciler and protocol.** `extension-manager/src/reconciler.ts` implements `react-reconciler` host config (createInstance at line 98, commitUpdate at 248). It **debounces to 60 fps** (line 349) and **sends full JSON snapshots of dirty views** (`serializeViews`, lines 356-357), not JSON Patch.

The typed RPC is generated from a small IDL, `$C/vicinae/figura/tsapi.fig` (357 lines, the entire host API). Services:
- `UI.render(json)`, toasts, HUD, `confirmAlert`, push/pop view, `getSelectedText` (lines 111-134)
- `Application`, `Clipboard`, `Storage`, `WindowManagement`, `FileSearch`
- `Command.launchCommand` (lines 269-274)
- `OAuth.authorize/getTokens/setTokens` (lines 316-321)
- `BrowserExtension.getTabs/focusTab` (lines 348-351)
- `EventCore.handlerActivated(id,args)` for all callbacks (lines 355-357)

Transport is length-prefixed messages over stdio (`extension-manager/src/index.ts:292,323-326`). The C++ side deserializes the tree into models (`src/server/src/extension/model/model-deser.cpp`, 1,244 LOC). Host-side extension, store and model C++ totals about 7.6k LOC. The TS side is about 1.35k LOC for the manager and 7.8k for the api (with docs).

**Isolation.** `new Worker(__filename, { resourceLimits:{maxOldGenerationSizeMb}, env:{...process.env} })` (`index.ts:239-253`). There is no process boundary, no fs/network/child-process restriction, and the full parent environment is inherited.

**Node runtime.** Pinned `v22.23.1`, downloaded from nodejs.org on first use and verified with sha256 (`CMakeLists.txt:230,258-263`; `src/server/src/extension/node-runtime/node-runtime.cpp:90-121`).

**Install flow.** Store listing (`src/server/src/services/raycast/raycast-store.cpp:18`, `backend.raycast.com/api/v1`), then `InstallExtensionAction` downloads `m_ext.download_url`, which is **Raycast's prebuilt zip** (`src/server/src/builtins/raycast/raycast-store-detail-host.cpp:214-218`, `raycast-store.cpp:66-72`).

**Platform filter.** On macOS and Windows, Vicinae honours the manifest `platforms`. On Linux it shows everything and fetches a "compat sheet" from the Vicinae API (`raycast-store.cpp:6-15`, `raycast-store.hpp:145-159`).

**OAuth.** Vicinae uses Raycast's redirect page and a `raycast://` callback. On macOS that broke when Vicinae stopped claiming `raycast://` to avoid clashing with an installed Raycast ([issue #2030](https://github.com/vicinaehq/vicinae/issues/2030), closed). In other words, **OAuth compat depends on raycast.com infrastructure**.

**Patching.** Planned "raycast-patches" flow ([discussion #650](https://github.com/vicinaehq/vicinae/discussions/650), 2025-11): per-extension patch scripts applied to the Raycast source at the store `commit_sha`, built in CI and served from api.vicinae. This is evidence that **non-trivial extensions need per-extension patches**.

### 2.2 SuperCmd

- **Different architecture: no reconciler.** The shim is real React DOM components (`src/renderer/src/raycast-api/*`, 39 files, about 12.4k LOC, plus `ExtensionView.tsx` at 4.8k LOC). It **also shims `@raycast/utils`** by marking it external (`src/main/extension-runner.ts:941-950,1237`), which makes it responsible for the utils API as well.
- Security is the weak point. The comment at `src/main/main.ts:8003-8019` explains that extensions run in the launcher window with Node fully enabled and context isolation off, "so they can import real `node:*` built-ins". Any extension can therefore script the launcher's own UI and the Electron main-process IPC.
- AI is implemented against the user's configured providers (`index.tsx:1882-1948`). MenuBarExtra is implemented (`menubar-runtime*.tsx`). Icons map to Phosphor.
- Install: `src/main/extension-registry.ts:1-14` (primary: supercmd backend + S3 prebuilt bundles; fallback: `git sparse-checkout` of raycast/extensions, lines 327-333, 731-753, plus npm and local esbuild).
- Platform filter: `src/main/extension-platform.ts`. An empty `platforms` is treated as compatible.

### 2.3 Flare (archived) and OpenRay

- **Flare's** sidecar is 3.2k LOC TS, compiled to a Node SEA with `pkg`. It evaluates the bundle with `new Function('require','module','exports','React','console', src)` (`$C/ByteAtATime_flare/sidecar/src/plugin.ts:96-117`). Its reconciler emits a **mutation-op stream**: `CREATE_INSTANCE`, `APPEND_CHILD`, `INSERT_BEFORE`, `REMOVE_CHILD`, `UPDATE_PROPS`, `BATCH_UPDATE`, plus props templates (`sidecar/src/hostConfig.ts:35-349`), encoded with msgpack, zlib-compressed and length-prefixed on stdout (`sidecar/src/io.ts:1-38`). It installs from Raycast store zips (`src-tauri/src/extensions.rs:66,413-418`). Its README lists what breaks on Linux: AppleScript, `/Applications/` paths, bundled macOS binaries and Swift, and macOS-permissioned data.
- **OpenRay** decides compatibility by comparing the symbols an extension uses (collected at pack time) with the shim's actual export list, not by semver (`$C/tuanpham-dev_openray/packages/extension-host/src/capabilities.ts:5-20`). This is the right idea and matches the analysis in §3. Shim is 4.3k LOC; host is 2.5k LOC.

### 2.4 Lessons from prior art

1. Every project converged on: host-provided `@raycast/api` and `react` through require interception, plus a JSON tree over stdio.
2. **Full snapshots at ≤60 fps are good enough** (Vicinae). JSON Patch (Raycast) or op streams (Flare) are optimizations you can add later.
3. Nobody sandboxes Raycast extensions. Vicinae and Raycast use worker threads; SuperCmd runs them in the UI renderer.
4. Everyone except OpenRay leans on Raycast's store API and prebuilt zips, and all of them lean on Raycast's OAuth redirect or proxy.
5. The long tail needs per-extension patches (Vicinae #650) and a compat sheet.

---

## 3. Quantified ecosystem API usage

Method: `raycast-analysis/scan.py` regex-parses `import {…} from "@raycast/api"` and `"@raycast/utils"` in `extensions/*/src/**/*.{ts,tsx,js}`. It also counts member usage (e.g. `List.Item`), flags patterns, and joins store download counts (3,328 of 3,341 matched). N = **3,341 extensions, 14.3M total downloads; the top 100 account for 66.9% of downloads.** These are extension-level import counts. A single command using an API marks the whole extension, so real partial usability is higher than shown.

### 3.1 `@raycast/api` exports (number of extensions importing each)

```
ActionPanel 2908  Action 2870  List 2501  Icon 2483  showToast 2383  Toast 2325  getPreferenceValues 2038
Color 1364  Form 1295  Detail 1251  Clipboard 996  useNavigation 989  LocalStorage 902  open 881  showHUD 879
confirmAlert 801  Keyboard 697  environment 684  Alert 676  LaunchProps(type) 618  closeMainWindow 572
popToRoot 537  openExtensionPreferences 491  Image 454  LaunchType 407  launchCommand 354  MenuBarExtra 322
Cache 312  Grid 302  getSelectedText 231  getApplications 200  openCommandPreferences 180
getSelectedFinderItems 154  showInFinder 140  OAuth 129  PopToRootType 117  AI 111  Tool 109
updateCommandMetadata 98  getFrontmostApplication 95  BrowserExtension 56  trash 44  captureException 40
clearSearchBar 40  getDefaultApplication 18  WindowManagement 2   (+ legacy aliases, 1–44 each)
```

Most-used members:

```
List.Item 2467, Action.CopyToClipboard 1699, Action.OpenInBrowser 1485, List.EmptyView 1450, List.Section 1413,
Action.SubmitForm 1204, Action.Push 1171, ActionPanel.Section 1151, Form.TextField 1054, List.Item.Detail 941,
List.Dropdown 878, Form.Dropdown 759, Detail.Metadata 729, Form.TextArea 647, Keyboard.Shortcut.Common 588,
List.Item.Accessory 370, Grid.Item 297, ActionPanel.Submenu 262, Form.FilePicker 240, Action.Paste 209,
Form.DatePicker 174, Form.TagPicker 164, OAuth.PKCEClient 128, Form.PasswordField 127, Action.CreateQuicklink 89
```

### 3.2 `@raycast/utils` (bundled, so free if the api is implemented)

59.5% of extensions use it. Counts:

```
useCachedPromise 634, showFailureToast 622, useFetch 550, useForm 458, usePromise 418, FormValidation 329,
useCachedState 328, runAppleScript 236, getFavicon 172, useLocalStorage 116, OAuthService 72, withAccessToken 72,
useFrecencySorting 58, useExec 46, getAccessToken 42, useSQL 39, runPowerShellScript 24, useAI 23
```

### 3.3 Capability and platform flags

| Feature | All (n=3,341) | Top 100 |
|---|---|---|
| List / Detail / Form / Grid | 2,501 (75%) / 1,251 (37%) / 1,295 (39%) / 302 (9%) | 80 / 44 / 50 / 15 |
| MenuBarExtra (or `menu-bar` mode) | 322 (9.6%) | 25 |
| background `interval` | 294 (8.8%) | 27 |
| OAuth (`OAuth.*`, `OAuthService`, `withAccessToken`) | 170 (5.1%). 46 use Raycast OAuth proxies; 128 use `RedirectMethod` | 17 |
| AI (`AI` import, `AI.ask`, `useAI`) | 113 (3.4%). 64 gate with `environment.canAccess(AI)` | 15 |
| AI tools declared in manifest (ignorable for commands) | 282 (8.4%) | 41 |
| BrowserExtension | 56 (1.7%) | 5 |
| getSelectedText / getSelectedFinderItems | 370 (11.1%) | 27 |
| AppleScript (`runAppleScript`, `osascript`, `tell application`) | 465 (13.9%) | 40 |
| `swift:` imports / any `.swift` files / `rust:` imports | 26 (0.8%) / 55 (1.6%) / 8 (0.2%) | 4 / 8 / 1 |
| bundled binary assets (heuristic) | 32 (1.0%) | 4 |
| child_process / execa / useExec (incl. AppleScript/PowerShell) | 940 (28%); raw child_process/execa: 714 (21%) | 44 |
| runPowerShellScript / powershell | 100 (3.0%) | 15 |
| hard-coded macOS paths (`/Applications/`, `~/Library`, `.app`) | 426 (12.8%) | 29 |
| direct `fs` use / reads `$HOME` / network (fetch, axios, useFetch…) | 996 (30%) / 595 (18%) / ≥1,756 (53%) | — |
| `process.platform` branching | 224 (6.7%) | 33 |
| SQLite (useSQL / executeSQL / sqlite libs) | 99 (3.0%) | 14 |
| `raycast://` deeplinks / checks `raycastVersion` | 36 / 29 | — |

**Platforms (manifest):**
- Windows declared: **939 (28.1%)**, macOS only: 1,141, no field: 1,261.
- Store metadata agrees: 936 listings with Windows, 1,273 with an empty list.
- Download-weighted, Windows-declared extensions are **61.7%** of all downloads. The Raycast Windows app went GA with 2.0 around 2026-08-19 ([AlternativeTo](https://alternativeto.net/news/2026/8/raycast-2-0-is-officially-out-of-beta-with-a-new-interface-and-cross-platform-support/)).
- In the top 100: 67 declare Windows, 28 are macOS only, 5 have no field.

### 3.4 Tiered coverage estimate

Rule (`raycast-analysis/tiers2.py`): an extension counts as covered if **every** runtime `@raycast/api` value it imports is in the tier, it has no excluded capability flag, and it passes the platform check.
- On Windows, an extension counts if it declares Windows, **or** it has no `platforms` field and no macOS markers (AppleScript, Swift, macOS paths). This is optimistic, because those extensions are untested on Windows.
- `Tool` imports count as free, because the host simply does not load AI tool files.

| Tier | Adds | macOS: exts / downloads / top-100 | Windows: exts / downloads / top-100 |
|---|---|---|---|
| **MVP** | List, Grid, Detail (markdown + metadata), Form (all fields), ActionPanel/Action (all built-ins), Icon/Color/Image/Keyboard, Toast/HUD/Alert, preferences + arguments, LocalStorage/Cache/Clipboard, navigation, environment, open/closeMainWindow/popToRoot, launchCommand, getApplications/getFrontmost/getDefault, trash/showInFinder, legacy aliases. Real Node (so AppleScript, child_process and `node:sqlite` just work on macOS). Excludes: menu-bar, intervals, OAuth, AI, BrowserExtension, selection, swift/rust/binaries. | **2,367 (71%) / 35% / 35** | 1,540 (46%) / 23% / 24 |
| **T2** | + MenuBarExtra (tray), background intervals, OAuth PKCE, getSelectedText, getSelectedFinderItems | **3,087 (92%) / 74% / 76** | 1,932 (58%) / 50% / 53 |
| **T3** | + `AI.ask`/`useAI` with the user's own key, BrowserExtension (needs your own browser extension), WindowManagement | **3,243 (97%) / 94% / 91** | 2,031 (61%) / 66% / 65 |
| T4 | + Swift/Rust natives, bundled binaries (macOS only; requires Xcode/cargo when building from source) | 3,305 (99%) / ~100% / 100 | 2,050 (61%) / 69% / 69 (platform ceiling) |

What blocks the MVP in the top 100 (macOS): selection 27, menu-bar 25, OAuth 17, AI 15, BrowserExtension 5, swift 4, binaries 4, rust 1.

**"Covered" means "uses only implemented symbols", not "works."** In practice, fidelity bugs (layout, filtering semantics, `isLoading`/pagination timing, keyboard shortcuts, markdown quirks) are the dominant cost. Vicinae's public "List of working extensions" ([discussion #409](https://github.com/vicinaehq/vicinae/discussions/409)) and its patch store show this. As a planning rule, budget about **70–85% of statically covered extensions actually working** without per-extension fixes.

Top 25 by downloads (lowest tier that covers each; "-" = not available on that OS):

| # | extension | dl | platforms | mac | win | notable flags |
|---|---|---|---|---|---|---|
| 1 | google-translate | 491k | mac+Win | T2 | T2 | selection |
| 2 | spotify-player | 484k | mac+Win | T3 | T3 | ai, applescript, menubar, oauth |
| 3 | vscode-recent-projects | 407k | mac+Win | T2 | T2 | applescript, selection |
| 4 | linear | 398k | mac+Win | T3 | T3 | ai, menubar, oauth (Raycast proxy) |
| 5 | slack | 331k | mac+Win | T3 | T3 | ai, oauth (Raycast proxy) |
| 6 | brew | 290k | mac | T2 | - | menubar |
| 7 | notion | 277k | mac+Win | T3 | T3 | ai, oauth, selection |
| 8 | chatgpt | 258k | mac+Win | T3 | T3 | browser_ext |
| 9 | arc | 249k | mac | T2 | - | applescript, menubar |
| 10 | 1password | 248k | mac+Win | T2 | T2 | child_process (op CLI) |
| 11 | github | 207k | mac+Win | T2 | T2 | menubar, oauth (Raycast proxy) |
| 12 | speedtest | 183k | mac+Win | MVP | MVP | child_process |
| 13 | obsidian | 172k | mac+Win | T2 | T2 | menubar, selection |
| 14 | apple-notes | 153k | mac | T3 | - | ai, applescript |
| 15 | google-search | 149k | mac+Win | T2 | T2 | selection |
| 16 | coffee | 149k | mac+Win | T4 | T4 | rust: |
| 17 | video-downloader | 133k | mac+Win | T3 | T3 | browser_ext |
| 18 | timers | 121k | (none) | T2 | - | menubar |
| 19 | apple-reminders | 120k | mac | T4 | - | swift: |
| 20 | system-monitor | 119k | mac | T4 | - | binaries |
| 21 | cleanshotx | 119k | mac | T3 | - | ai |
| 22 | zoom | 115k | mac+Win | T2 | T2 | menubar, oauth |
| 23 | warp | 114k | mac+Win | T2 | T2 | selection |
| 24 | pomodoro | 111k | mac | T2 | - | menubar |
| 25 | lorem-ipsum | 110k | mac+Win | T3 | T3 | ai |

Takeaway: **the popular extensions sit in T2/T3.** An MVP makes the long tail work (71% of extensions) but not what people actually install. For "top 100 works", the must-haves are **selection, menu bar, OAuth and AI with your own key**.

---

## 4. Security model

### 4.1 Status quo

- **Raycast:** a Node process with worker threads. It inherits the app's privileges; macOS Raycast is not app-sandboxed. There are no per-extension permissions. The defence is open source plus PR review of raycast/extensions.
- **Vicinae:** same model, plus the full `process.env` passed to workers.
- **SuperCmd:** worse. Extension code shares the launcher UI's renderer with Node enabled.
- **Measured need:** of 3,341 extensions, about **58% use no direct fs, exec or `$HOME` access**. They only need network plus their `supportPath` and host APIs. 28% spawn processes, 30% use `fs`, and 18% read `$HOME`.

### 4.2 Proposed secure compat host

1. **One OS process per extension** (not a worker thread), started on demand and killed when idle. This is required because the Node permission model is **process-wide**. It also lets the OS sandbox each extension separately.
2. **Node permission model** (stable since 22.13/23.5):
   - `node --permission`
   - `--allow-fs-read=<ext bundle dir>,<ext node_modules>,<supportPath>` and `--allow-fs-write=<supportPath>`
   - `--allow-child-process` only if granted; `--allow-addons` / `--allow-wasi` only if granted
   - `--allow-net` exists only on Node ≥25 (experimental, effectively on/off, no per-host allow-list)

   The [Node docs](https://nodejs.org/api/permissions.html) call it a "seat belt", not a sandbox: it "does not guarantee protection against malicious code". **`--allow-child-process` defeats all fs restrictions**, since the child is unrestricted.
3. **OS sandbox as the real boundary:**
   - macOS: `sandbox-exec` SBPL profile per extension (deprecated but functional; used by Chromium and Bazel), or a signed helper with App Sandbox entitlements plus security-scoped bookmarks for granted folders.
   - Windows: AppContainer / LPAC token + Job object (UI, child-process and memory limits), with brokered file access.
   - Network filtering per host is realistically done by a **host-side proxy**: set `HTTP(S)_PROXY`, patch `undici`/`fetch` in the preload, and block raw sockets through the sandbox.
4. **Scrubbed environment.** Pass only `HOME`, `PATH`, `LANG`, `TMPDIR` and a per-extension `TMPDIR`. Never pass `GITHUB_TOKEN`, `AWS_*`, `SSH_AUTH_SOCK`, etc. `password` preferences stay in Keychain or Credential Manager and are delivered only to that extension's process.
5. **Brokered host APIs with prompts.** Some calls go through the RPC and are gated per extension: `Clipboard.read*`, `getSelectedText`, `getSelectedFinderItems`, `getFrontmostApplication`, `BrowserExtension.getContent`, `AI.ask` (cost), `launchCommand` into another extension, and `open` for non-http schemes.
6. **Permissions derived from static analysis**, since Raycast manifests declare none. At install time, run the same scan as `raycast-analysis/scan.py` (imports of `child_process`/`execa`/`run-applescript`, `fs`, `os.homedir`, network, `swift:`/`rust:`, binaries). Show the result as a capability sheet, pre-grant only what was detected, and **re-prompt when an update adds a capability**. Deno (as kunkun does) gives per-host `--allow-net` and better granularity, but Raycast bundles are Node CJS with heavy `node:` built-in use. That makes Deno a compatibility risk; treat it as an experiment, not the default.

### 4.3 Supply chain: source-pinned installs (fits the fork-and-audit workflow)

- **Source of truth:** the user's fork of `raycast/extensions`. The launcher lockfile records `{extension, repo, commit SHA, path, sha256(built bundle)}`. Nothing comes from `backend.raycast.com` or S3.
- **Fetch:** `git fetch --filter=blob:none` plus sparse checkout of `extensions/<name>/` at that SHA. This is cheap: 97k files in the tree, and the source subset used here was 329 MB for all 3,341 extensions.
- **Dependencies:** `npm ci --ignore-scripts` from the extension's committed `package-lock.json` (all 3,341 have one). The top-100 lockfiles have a **median of 234 packages** (max 642) and a median of 117 non-dev packages. That count is inflated: `@raycast/api` is a runtime dependency and pulls in oclif, esbuild and react, which the host replaces. The host should prune `@raycast/api`, `react` and `esbuild` from the install.
- **Install scripts:** 99 of the top 100 have at least one non-dev package with `hasInstallScript`. It is almost always `esbuild` (91), pulled in through `@raycast/api`. No real native addons (node-gyp) turned up in the top 100. `--ignore-scripts` is therefore safe for nearly all of them.
- **Build:** use the host's pinned esbuild with the same externals as Raycast. Emit a reproducible bundle and record its hash.
- **Update:** show `git diff <old>..<new> -- extensions/<name>` plus a lockfile diff (new or changed packages, new `resolved` hosts, new install scripts) plus the capability-sheet diff. The user approves or rejects; there is no auto-update. The pinned SHA can lag upstream indefinitely.
- **Swift/Rust extensions:** building from source requires Xcode or cargo. Offer "build locally" or "unsupported". Never ship Raycast-compiled binaries.

---

## 5. Recommendation

### 5.1 Scope decision

**Yes, keep Raycast compatibility in scope, but not in v1, and only as a source-pinned, sandboxed, opt-in subsystem.**

Reasons to do it:
- 3,341 MIT extensions and 14.3M installs is the largest ready-made catalogue for this UI paradigm.
- Every serious competitor has it: Vicinae, SuperCmd, Raycast itself.
- The host API is small. Vicinae's entire host IDL is 357 lines.

Reasons not to do it first:
- The long-tail fidelity work never ends (65 API releases a year, per-extension patches).
- Windows reaches at most about 61% of extensions / 69% of downloads.
- The most popular extensions need OAuth (tied to Raycast infrastructure), AI, menu bar and selection.

### 5.2 Phasing

- **Phase 1 (core launcher):** do not build compat, but **design for it**.
  - The native UI layer should render a declarative tree with node types that match Raycast's: List/Grid/Detail/Form/ActionPanel/MenuBar, accessories, metadata, and toasts.
  - The launcher's own extension SDK should use the same JSON-tree-over-stdio protocol and Raycast-shaped signatures, as `@vicinae/api` does.
  - This roughly halves the later compat cost.
- **Phase 2 (compat MVP, macOS first):**
  - Node sidecar: pinned Node 22 LTS, sha256-verified; one process per extension; launched on demand.
  - Require interception for `@raycast/api`, `react` and `react/jsx-runtime`, plus the `_jsx` globals.
  - A `react-reconciler` host that emits debounced full JSON snapshots over framed stdio (Vicinae design), with callbacks as handler IDs.
  - Unknown symbols throw clearly (Proxy stub), and a per-extension compat report comes from static symbol diffing (OpenRay design).
  - Tier MVP APIs, the from-source installer, and the sandbox from §4.
  - Target: **about 70% of extensions statically; about 20–35 of the top 100 working.**
- **Phase 3 (top-100 push):**
  - MenuBarExtra (macOS NSStatusItem, Windows notification-area icon + menu)
  - background `interval` scheduler
  - `getSelectedText` (macOS AX API / Cmd-C fallback; Windows UIA / Ctrl-C fallback) and `getSelectedFinderItems` (Finder AppleScript; Explorer Shell COM)
  - OAuth PKCE with **your own** redirect (loopback or a custom URL scheme) plus a user-supplied client ID. No use of `*.oauth.raycast.com`. This means the extensions that default to Raycast's proxy, like GitHub, Linear and Slack, need a small patch or a PAT preference.
  - `AI.ask`/`useAI` through the user's own provider, with a `AI.Model` mapping
  - a per-extension patch overlay repo (like Vicinae #650) and a compatibility sheet
- **Phase 4 (optional):** BrowserExtension (needs your own Chrome/Firefox extension and native-messaging host); Windows polish for `platforms: ["macOS","Windows"]` extensions; Swift/Rust local builds on macOS.

### 5.3 Architecture sketch

```
Launcher (native UI, Rust/Swift/C#)                       Extension process (per extension, sandboxed)
┌───────────────────────────────┐   framed JSON-RPC      ┌──────────────────────────────────────────┐
│ Renderer: List/Grid/Detail/   │◀── render(tree) ──────│ node --permission --allow-fs-read=… \     │
│ Form/ActionPanel/MenuBar/Toast│── event(handlerId,…)─▶│   host-runtime.js                         │
│ Host services (broker+prompts)│◀── rpc: clipboard,    │   ├ require hook: @raycast/api → shim     │
│  prefs/Keychain, storage,     │    storage, oauth,    │   │                react → pinned 19.x    │
│  oauth, apps, selection, AI   │    launchCommand, AI  │   ├ react-reconciler → JSON snapshot 60fps│
│ Installer: git SHA → npm ci   │                        │   └ extension bundle (esbuild, externals) │
│  --ignore-scripts → esbuild   │   stdio only; env      └──────────────────────────────────────────┘
│ Capability scanner + diff UI  │   scrubbed; OS sandbox (sandbox-exec / AppContainer+Job)
└───────────────────────────────┘
```

Reuse options:
- **Vicinae** code is GPL-3.0. Reuse it only if the launcher is GPL; otherwise treat it as a protocol reference only.
- **OpenRay** (`packages/api-shim`, `extension-host`) and **SuperCmd** (DOM shim) are MIT. OpenRay's reconciler-based shim is the closest to a reusable base. It is one month old, so audit it before forking.
- **`@raycast/utils`** is MIT and bundled by extensions. Nothing to write there.

### 5.4 Effort (one experienced engineer; person-weeks)

| Work item | MVP | Top-100 (cumulative extra) |
|---|---|---|
| Node runtime mgmt (pinned download/verify), process supervisor, framed stdio RPC, require hook, JSX globals | 1.5–2 | — |
| React reconciler host, snapshot serializer, callback registry, navigation stack (push/pop), `isLoading`, pagination | 2 | 0.5 |
| Non-UI API shim (≈60 functions: toast/HUD/alert, prefs, LocalStorage/Cache, Clipboard, environment, launchCommand, apps, open, trash…) | 2.5–3 | 1 |
| Native renderers: List (+detail pane, accessories, dropdown filter, sections), Grid, Detail (markdown incl. images/tables), Form (11 field types, validation, drafts), ActionPanel (⌘K, submenus, shortcuts). **×1.6 if macOS and Windows UIs are written separately.** | 5–7 | 1–2 |
| Icon mapping (478 `Icon` names to a licensed set), Color/Image masks, theme | 0.5–1 | — |
| Manifest parsing, preferences UI (7 types, required-pref onboarding), arguments | 1 | — |
| Source-pinned installer (sparse git, `npm ci --ignore-scripts`, esbuild, hash lock, update diff UI) | 1.5–2 | 0.5 |
| Sandbox profiles (macOS SBPL, Windows AppContainer/Job), env scrubbing, capability scanner + prompts | 2–3 | 1 |
| MenuBarExtra (mac + Windows tray), interval scheduler | — | 2–3 |
| getSelectedText / getSelectedFinderItems (both OSes) | — | 1.5–2 |
| OAuth PKCE broker (own redirect, token store, provider patches) | — | 1.5–2 |
| AI.ask / useAI with the user's own key (streaming, model mapping) | — | 1–1.5 |
| BrowserExtension (own browser extension + native messaging) | — | 2–3 (optional) |
| Compat test harness (headless render of top-N, snapshot tests) + per-extension patches/triage for top 100 | 1 | 4–6 |
| **Total** | **≈17–22** | **+15–23 → ≈32–45 cumulative for macOS top 100; Windows top-100 polish +6–10** |

Cross-check against prior art:
- SuperCmd: about 20k LOC of compat code in about 5 months (Feb–Jul 2026, 32 contributors).
- Flare: 3.2k LOC sidecar; it reached a "proof of concept" level and was abandoned.
- Vicinae: about 17k LOC of TS+C++ compat and host, 14+ months, 135 contributors, and still stubs MenuBarExtra and AI.

### 5.5 Biggest risks

1. **Raycast terms and infrastructure dependence (high).** Using the store API, S3 zips, OAuth proxies/client IDs and the `raycast://` redirect conflicts with the spirit of ToS §VI, and Raycast can break any of it at will. Vicinae's OAuth broke on macOS for a related reason (#2030). *Mitigation:* source-only installs, own OAuth, no Raycast branding.
2. **API churn and fidelity (high).** About 65 releases a year. 2.x (React 19) arrived in August 2026. Behavioural semantics (filtering, throttling, `useNavigation`, form drafts, markdown) are undocumented edge cases, and extensions encode Raycast quirks. *Mitigation:* symbol-diff compat reports, Proxy stubs that fail loudly, a patch overlay, and testing only the top N.
3. **macOS-only APIs on Windows (high for the Windows story).** 28% of extensions declare Windows; 14% use AppleScript, 13% hard-code macOS paths, and Swift/Rust natives exist. The Windows ceiling is about 61% of extensions / 69% of downloads.
4. **Security versus compatibility (medium–high).** A real sandbox breaks the 28% that spawn processes, while "unsandboxed like Raycast" contradicts the product's audit-first stance. *Mitigation:* per-extension grants plus a visible capability sheet; accept that exec-granted extensions are effectively trusted.
5. **Competitive overlap (strategic).** Vicinae already ships Raycast compat on macOS and Windows (GPL, 10k★). Compat alone is not a differentiator. Pinned, audited, sandboxed compat is.
6. **Maintenance drag.** Keeping compat working competes with the launcher's own roadmap. Cap it at a named, tested top-N list plus best effort for the rest.

---

## Sources

- Raycast: [manifest](https://developers.raycast.com/information/manifest), [API changelog](https://developers.raycast.com/misc/changelog), [How the Raycast API and extensions work (2023)](https://www.raycast.com/blog/how-raycast-api-extensions-work), [Technical deep dive into the new Raycast (2026-05-14)](https://www.raycast.com/blog/a-technical-deep-dive-into-the-new-raycast), [Raycast for Windows](https://www.raycast.com/blog/raycast-for-windows), [Windows changelog 2.0](https://www.raycast.com/changelog/windows/2-0), [Terms of Service (2026-06-19)](https://www.raycast.com/terms-of-service), [Extensions guidelines](https://manual.raycast.com/extensions-guidelines), npm [`@raycast/api`](https://registry.npmjs.org/@raycast/api/latest), [raycast/extensions](https://github.com/raycast/extensions), [raycast/utils](https://github.com/raycast/utils)
- Vicinae: [repo](https://github.com/vicinaehq/vicinae), [v0.29.0 release](https://github.com/vicinaehq/vicinae/releases/tag/v0.29.0), [#2030 OAuth](https://github.com/vicinaehq/vicinae/issues/2030), [discussion #650 patches](https://github.com/vicinaehq/vicinae/discussions/650), [#409 working list](https://github.com/vicinaehq/vicinae/discussions/409), [docs: Raycast](https://docs.vicinae.com/extensions/raycast)
- [SuperCmd](https://github.com/SuperCmdLabs/SuperCmd), [Flare](https://github.com/ByteAtATime/flare) (fork: hydroid7/raycast-linux), [OpenRay](https://github.com/tuanpham-dev/openray), [Asyar](https://github.com/Xoshbin/asyar), [kunkun](https://github.com/kunkunsh/kunkun)
- Node: [Permissions docs](https://nodejs.org/api/permissions.html), [Node 25.0.0 release (`--allow-net`)](https://nodejs.org/en/blog/release/v25.0.0)
- Third-party: [AlternativeTo on Raycast 2.0 GA](https://alternativeto.net/news/2026/8/raycast-2-0-is-officially-out-of-beta-with-a-new-interface-and-cross-platform-support/), [XDA on Vicinae](https://www.xda-developers.com/vicinae-is-basically-raycast-for-linux-and-its-almost-everything-i-wanted/)
