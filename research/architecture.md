# Launcher architecture research (2026-09-30)

What we are building: an open-source, native, very fast keyboard launcher in the Raycast/Alfred/Spotlight class. macOS and Windows are both first-class; Linux would be nice to have.

**Method.** This is static reading of shallow (`--depth 1`) clones only; nothing was built or run. Paths like `vicinae/src/...:123` are relative to `clones/`, which is `/private/tmp/claude-502/-Users-tahaelghabi-Coding/8df67ae1-9217-4051-af7f-c40e70696311/scratchpad/clones`. That directory is temporary, so re-clone to follow a reference. PowerToys is a sparse checkout of `src/modules/{cmdpal,launcher}`.

**Snapshots.**

| Repo | Commit / date |
|---|---|
| Wox | `a0b1eae` (2026-09-30) |
| vicinae | `e40f8ae` (2026-09-28) |
| albert | `c9ec162` |
| PowerToys | `58d63e4` |
| Flow.Launcher | `af725b7` |

Repo metadata (stars, licences, activity) is in `github-stats-2026-09-30.tsv` next to this file.

---

## 0. TL;DR

- **Recommendation: option B.**
  - A shared **Rust core** does indexing, matching, ranking, frecency, built-in providers, the plugin host and IPC.
  - Each platform gets a **thin, fully native UI shell**:
    - macOS: Swift/AppKit, with an `NSPanel` plus `NSTableView`/`NSCollectionView`, and SwiftUI only for settings and forms.
    - Windows: C#/WinUI 3 (NativeAOT), using the PowerToys Command Palette window tricks.
  - Raycast-compatible extensions run in **one Node sidecar**. A custom React reconciler emits a List/Grid/Detail/Form view tree, which the native shells render. vicinae has already proven this design.
- **Why not the alternatives:**
  - **Forking Wox (A)** means inheriting about 367k lines of non-test Go/C/ObjC (147k of it a home-grown UI toolkit), GPL-3.0, and a fast-moving upstream.
  - **A GPU UI crate (C)** gives up native text fields, IME and accessibility, the things users notice first in a launcher.
  - **Qt (D)** is already done well by vicinae, which now runs on macOS and Windows. Contributing upstream beats competing.
  - **Tauri (E)** measures about 400 MB idle.
  - **PowerToys-extension-only on Windows (F)** is a good *add-on* but not a first-class Windows launcher.

---

## 1. Codebase survey

### 1.1 Wox (Go core + its own Go-native UI toolkit), GPL-3.0

**Stack and history.**
- Version 2.4.0 (2026-08-23) "Replace[d] the Flutter UI with an embedded native UI … removing the separate Flutter process, cutting typical memory use roughly in half to about 150 MB" (`Wox/CHANGELOG.md:219-226`).
- Core and UI are now **one process**, talking through typed Go `Services`/`View` contracts (`Wox/wox.core/ui/README.md:1-5`).

**Toolkit design** (`Wox/wox.core/ui/README.md:9-15`).
- The portable Go layer owns layout, focus, text-editing state, scrolling and widgets, as a retained "Stateful" element host similar to Flutter (`ui/widget/host.go`, `element.go`, `focus_node.go`, `text_editing_controller.go`).
- Platform files stay thin and only handle the native window, event loop, renderer submission, font measurement, clipboard and IME.

**How it draws.** No Skia and no Metal.
- **macOS:** AppKit + CoreGraphics/CoreText into a bounded **IOSurface** pool.
  - It explicitly replaced a `CAMetalLayer` renderer because of about 300 MB of memory (`ui/README.md:40-55`; `ui/runtime/native_darwin.m:1491`: "create_renderer owns a bounded IOSurface pool without creating a Metal command queue").
- **Windows:** Win32 + Direct2D/DirectWrite over a DXGI swap chain (`ui/runtime/renderer_windows.cpp:42-72, 634-643`).
- **Linux:** GTK3 + GtkGLArea/OpenGL/Pango, plus layer-shell (`ui/runtime/native_linux.c`, 6,051 LOC).
- WebView previews use WKWebView, WebView2 or WebKitGTK behind a facade (`ui/runtime/webview_host_*.go`).

**Toolkit size** (non-test LOC, measured).

| Part | LOC |
|---|---:|
| `ui/runtime` | 31.3k |
| `ui/widget` | 7.6k |
| `ui/launcher` (views, components, settings) | 86.5k |
| **All of `ui/`** | **146.9k** |
| All of `wox.core` | 367k |
| Tests on top of that | 117k |

- Native files: `native_darwin.m` 5,561, `native_windows.cpp` 2,100, `renderer_windows.cpp` 1,609.

**Window.**
- **macOS:** `WoxNativeWindow : NSWindow` (not NSPanel) with a `woxNonactivating` flag that toggles `canBecomeKeyWindow` (`native_darwin.m:396-408`).
  - Collection behaviour is `CanJoinAllSpaces|FullScreenAuxiliary` (`:3147`).
  - Show calls `orderFrontRegardless` → `activateIgnoringOtherApps` → `makeKeyAndOrderFront` (`:3271-3274`).
  - Blur via `NSVisualEffectView` Popover/BehindWindow (`:298-301`).
- **Windows:** `WS_EX_TOOLWINDOW|WS_EX_NOREDIRECTIONBITMAP`, plus `WS_EX_TOPMOST`/`NOACTIVATE` when needed (`ui/runtime/window_windows.go:854-863`).
  - Foreground steal uses `AttachThreadInput` + `SetForegroundWindow`, with an `AllowSetForegroundWindow(ASFW_ANY)` fallback (`:2564-2592`).
  - Mica/Acrylic via DWM (`window_windows_backdrop_test.go`, `floating_material_windows.go`).
- On hide it releases the renderer surfaces. On macOS the IOSurface pool is freed at once. On Windows it runs `FreeOSMemory` at 10 s and `IDXGIDevice3::Trim` at 30 s (`ui/README.md:70-73`).

**Memory, documented** (`ui/README.md:40-107`).

| Platform | State | Footprint |
|---|---|---|
| macOS, M3 Max | hidden | 80-84 MB |
| macOS, M3 Max | visible, settled | 90.9 MB |
| Windows | hidden, private working set | 55.4 MB |

- Other tuning: `GOGC=50` by default. The README warns against `EmptyWorkingSet` tricks because they only move pages to standby.

**Hotkeys** (`wox.core/util/keyboard/`).
- macOS: Carbon `RegisterEventHotKey` (`listener_darwin.m:297`), plus a `CGEventTapCreate` raw tap for double-press, hold and modifier-only hotkeys (`:396`).
- Windows: `RegisterHotKey` (`listener_windows.c:228`) plus `WH_KEYBOARD_LL` (`:254`).

**App indexing.**
- macOS: `system_profiler SPApplicationsDataType -json` (`plugin/system/app/app_darwin.go:476`) and `mdls` for display names (`:249`). Localized names come from `InfoPlist.loctable`/`.strings` without creating `NSBundle`s (`ui/README.md:52`).
- Windows: Start Menu `.lnk` directories (`app_windows.go:118,138`) plus in-process COM enumeration of `shell:AppsFolder` (`app_appsfolder_windows.go:38-85`).
- Settings panes:
  - macOS: a hard-coded 76-line table of `x-apple.systempreferences` IDs (`app_darwin_system_settings.go:13`).
  - Windows: 27 `ms-settings:` entries (`app_windows_settings_windows.go`).

**File search.** Wox builds its own index (`util/filesearch/`, about 90 files):
- FSEvents on macOS (`change_feed_fsevents_darwin.go`).
- The **USN journal / MFT** on Windows, read through a separate privileged service (`util/filesearchservice/mft_windows.go`, `ipc_windows.go`).
- Stored in SQLite with FTS5, plus content indexing (PDF/Office).

**Matching and storage.**
- Fuzzy matching is fzf-style scoring (match 16, gap −3/−1, boundary 8) with pinyin (`util/fuzzymatch/fuzzy_match.go:31-35`).
- MRU lives in `plugin/mru.go`.
- Storage is SQLite via gorm (`database/database.go:182`).

**Plugins.**
- Node.js and Python hosts are separate processes talking JSON-RPC over **WebSocket** (`plugin/host/host_websocket.go`, `host_python.go:26-51`), plus script plugins.
- The API is Wox-specific (`wox.plugin.nodejs/types/index.d.ts`: Query/Result/Preview/Grid layouts). There is no Raycast compatibility.

**Accessibility.**
- Windows: a hand-written UIA `IRawElementProviderSimple` (`ui/runtime/accessibility_windows.cpp:140-593`, 596 LOC).
- macOS: `NSAccessibilityElement` subclasses (`native_darwin.m:1427, 4636`).
- Because it is a custom toolkit, all of this has to be rebuilt by hand.

**Dependencies.**
- 50 direct Go modules (`wox.core/go.mod`), including onnxruntime_go, gopaddleocr, langchaingo, openai-go, MCP go-sdk, gotk3 and lxn/win.

**Bus factor.**
- 935 commits and 11 authors in 90 days.
- UI README sections are dated 2026-07/09, so the toolkit is weeks old at "stable".

### 1.2 vicinae (C++23/Qt 6.9 **Qt Quick/QML**), GPL-3.0; now **Linux + macOS (Apple Silicon) + Windows (MSVC)**

**Surprise.** It is no longer Linux-only QtWidgets.
- There are 157 `.qml` files and per-platform roots `LauncherWindowMacOS/Windows/LayerShell.qml` (`vicinae/src/server/CMakeLists.txt:6,1362`).
- `CMakeLists.txt:232-233` says "we only support apple silicon macs", and `:7-9` requires MSVC on Windows.
- About 104k LOC in `src/server/src` plus 11 vendored libraries (`vendor/`: sqlcipher, everything-sdk3, cmark-gfm, fuzzy-trigram FTS5 tokenizer, spellfix, …).
- About 7 FetchContent dependencies: glaze, KF6 SyntaxHighlighting, qtkeychain, layer-shell-qt, numen, a pinned Node v22.

**Showing the window fast.**
- A resident daemon, `vicinae server`, pre-creates the QML LauncherWindow (`src/server/src/server.cpp:464,653`).
- Show sequence is show → raise → `grantForeground` → requestActivate (`ui/windows/launcher-window.cpp:380-400`).
- `vicinae toggle` sends the deeplink `vicinae://toggle` over a local socket or named pipe using length-prefixed glaze JSON-RPC (`src/cli/src/cli.cpp:292-301`; `ipc/ipc-command-server.cpp:33-41`).
- macOS window: non-activating NSPanel style, NSVisualEffect, and **Liquid Glass (`NSGlassEffectView`)** (`ui/quick/macos-chrome-attached.mm:293-309,540-551`). Activation policy is Accessory (`app-platform-macos.mm:25-27`).

**Hotkeys.**

| Platform | Mechanism | Reference |
|---|---|---|
| macOS | Carbon `RegisterEventHotKey` | `services/global-shortcuts/macos-global-shortcut-backend.cpp:171` |
| Windows | `RegisterHotKey` + `WH_KEYBOARD_LL` thread | `windows-global-shortcut-backend.cpp:194,315` |
| X11 | XGrabKey | — |
| Wayland | `xx_hotkey_v1` protocol, or the user binds `vicinae toggle` | — |

**App indexing.**
- Linux: XDG entries via its own `xdgpp` library.
- macOS: scans `/Applications`, `/System/Applications`, CoreServices (`services/app-service/macos/mac-app-database.mm:133-135`).
- Windows: `win-app-database.cpp`.

**File search.**
- Linux: a separate `vicinae-file-indexer` process using SQLite FTS5 with a custom trigram tokenizer, "skeleton" skip-grams and spellfix1 (`src/file-indexer/src/file-indexer/migrations.hpp:51-80`).
- macOS: **Spotlight** queries (`services/files-service/macos/spotlight-file-indexer.mm:44-53`).
- Windows: **Everything SDK3** or Windows Search (`services/files-service/windows/`).

**Matching and frecency.**
- Matcher is an fzf v2 port (`src/lib/fuzzy/include/fuzzy/fzf.hpp`).
- Fields are weighted: title 1.0, keywords 0.6, subtitle 0.5 (`root-item-manager.cpp:148-160`).
- Frecency = `5·ln(1+0.1·visits)+10·e^(−days/30)`, capped and worth ≤6 of 100 points (`fuzzy-searchable.hpp:33-50`).

**Raycast-compatible extensions (the reference design for us).**
- **One Node sidecar**, started with QProcess, runs each command in a `worker_threads` Worker from a pre-warmed pool (`src/typescript/extension-manager/src/index.ts:36,239-278`).
- **Wire format:** stdio with 4-byte big-endian length framing, carrying JSON-RPC generated by vicinae's own IDL compiler **figura**. The `.fig` files are `manager.fig` and `tsapi.fig` (357 lines).
- **Reconciler:** a custom `react-reconciler` 0.32 host config (React 19) marks dirty subtrees and sends at most 60 view-tree snapshots per second (`extension-manager/src/reconciler.ts:349-390`).
- **Rendering:** C++ deserializes the tree into a `{list,grid,detail,form}` variant (`extension/model/model-deser.cpp:1176-1200`), then into `QAbstractItemModel`s rendered by native QML delegates.
- **Compat shim:** `@raycast/api` is redirected by patching `Module.prototype.require` to `@vicinae/raycast-api-compat` (`patch-require.ts:47-66`). Unsupported symbols map to throwing stubs.
- **Store:** the in-app store pulls prebuilt bundles from `backend.raycast.com` and uses a compatibility sheet (`services/raycast/raycast-store.cpp:18,79`).
- **Size and licence:** about 11.8k LOC of TypeScript. The package.json files say **ISC** but the repo root is GPL-3.0; verify with the maintainers before reusing code.

**Settings.**
- `config.jsonc` via glaze.
- `vicinae.db`/`clipboard.db` in **SQLCipher**, with keys held in qtkeychain.
- Clipboard entries are additionally AES-GCM encrypted (`services/clipboard/clipboard-encrypter.cpp:14-17`).

**Themes, i18n, accessibility.**
- 32 TOML themes.
- i18n: 8 Qt `.ts` locales, about 1.2k messages each.
- Accessibility is light: 59 `Accessible.*` uses.

**Built-ins.**
- Calculator: numen (own library, with currency), then SoulverCore (proprietary, bundled "with permission"), then libqalculate (`calculator-service.cpp:354-370`).
- Also: clipboard, snippets (uinput on Linux), emoji, window-manager backends (hyprland, niri, kde, gnome, x11, macOS, Windows), browser tabs, menu-bar search.
- No AI (`src/typescript/api/src/api/ai.ts:4`).

### 1.3 albert (C++23/QtWidgets), "Albert license v1.1" (not OSI)

**Licence** (`albert/LICENSE.md`).
- Redistributing modifications is banned.
- Binary redistributions "must not target Microsoft or Apple platforms".
- **This rules it out as a base.**

**Architecture.**
- Core is `libalbert` (a shared library, or a framework on macOS) plus the app (`albert/CMakeLists.txt:268,373-393`). About 14.3k LOC.
- The frontend is itself a plugin, created once and toggled with `setVisible` (`src/app/application.cpp:261-266`).
- IPC: QLocalServer at `<cache>/ipc_socket`, carrying a JSON array of strings (`application.cpp:153, 270-340`).

**macOS window** (`src/platform/mac/platform.mm:66-82`).
- `NSWindowStyleMaskNonactivatingPanel`, MoveToActiveSpace|Transient, `hidesOnDeactivate=NO`, `[NSApp hide:]` at start.

**Hotkeys.** QHotkey (`src/app/hotkey.cpp`), which is Carbon on macOS and has no Wayland support (`settingswindow.cpp:123-148`).

**Plugin ABI.**
- `QPluginLoader` with IID `org.albert.PluginInterface/<MAJOR>.<MINOR>`.
- The major version must match exactly and the plugin's minor must be ≤ the app's. Plugins are never unloaded (`src/app/qtpluginloader.cpp:46-142`).
- Python plugins use embedded pybind11 with interface major 3 (`albertlauncher_plugins/python/src/pypluginloader.h:29`).

**Ranking.**
- Word-prefix match with 25% edit-distance tolerance (`albert/src/util/matcher.cpp`), using a bigram candidate index (`itemindex.cpp:23`).
- Usage decay is stored in SQLite (`src/query/usagedatabase.cpp:108-137`).

**Clipboard** is polled every 500 ms (`albertlauncher_plugins/clipboard/src/plugin.cpp:70`). There is no vibrancy (a software `qt_blurImage` shadow) and no accessibility.

### 1.4 Sol (React Native macOS 0.81 + Swift/ObjC++ JSI), MIT, macOS only

**Window** (`sol/macos/sol-macOS/views/Panel.swift:5-50`).
- `final class Panel: NSPanel` with `[.titled, .fullSizeContentView, .nonactivatingPanel]`, `defer:false`.
- Level `.floating`, behaviour `.fullScreenAuxiliary|.canJoinAllSpaces`.
- Content view is `NSVisualEffectView(.headerView, .behindWindow)`.
- `windowDidResignKey` hides the panel.
- It is pre-created once (`managers/PanelManager.swift:9`), and shown with `setIsVisible(true)` + `makeKeyAndOrderFront` (`:33-37`).
- It is placed on the screen of the frontmost AX window (`:114-125`).

**Hotkeys.**
- The soffes `HotKey` pod, which wraps Carbon (`managers/HotKeyManager.swift:18-19`).
- Hyper key: `hidutil` maps Caps Lock to F18, then a CGEventTap handles it (`:240-311`).

**App indexing.**
- A recursive walk of the application directories to depth 4 (`lib/ApplicationSearcher.swift:228-400`).
- An FSEventStream with 10 s latency and a 1 s debounce (`:166-226`).
- Localized names from `MDItemCreateWithURL`/`kMDItemDisplayName` (`:307-313`).

**File search.**
- Its own SQLite table, kept fresh by FSEvents.
- **Bug:** `SELECT … LIMIT 1000` with no WHERE clause, so only 1,000 rows are ever scored (`lib/FileSearchIndex.swift:195-222`).

**Ranking.**
- MiniSearch (prefix + fuzzy, boost name ×2), then match tier (exact > prefix > word-prefix > substring > fuzzy), then "ever selected", then score, then recency, then count (`src/stores/ui.store.tsx:94-210,529-535`).
- Frecency only reorders within a tier, which is a good pattern.

**System Settings.**
- Enumerates `.prefPane` bundles in the three PreferencePanes directories, plus hard-coded `x-apple.systempreferences:` entries (`src/stores/systemPreferences.tsx:8-272`).
- It does **not** scan `.appex` bundles.

**Clipboard.**
- A 1 s `changeCount` timer (`lib/ClipboardHelper.swift:19-24`).
- Pastes with a synthesized `CGEvent` (`:38-58`).

**Window manager.** AX position/size, the `AXEnhancedUserInterface` toggle and the private `_AXUIElementGetWindow` (`lib/AccessibilityElement.swift:181-247`).

**Bridge.**
- The old bridge `RCT_EXTERN_METHOD`, plus a raw JSI host object taken from `RCTCxxBridge.runtime` (`lib/JSIBindings.mm:35,880`).
- `bridgelessEnabled()` is false even though Fabric is on (`AppDelegate.swift:38-40`).

**Gaps.** No i18n, zero accessibility labels, no extension API (scripts only).

### 1.5 Quicksilver (Obj-C/AppKit), Apache-2.0: the matching and learning reference

**Window.**
- `QSWindow : NSPanel`; the borderless variant uses `NSNonactivatingPanelMask`, `defer:YES` (`Quicksilver/Code-QuickStepEffects/QSWindow.m:399-402`).
- The bezel NIB sets `nonactivatingPanel="YES"` and `visibleAtLaunch="NO"`.

**Catalog.**
- `QSLibrarian` holds a tree of `QSCatalogEntry` objects over pluggable `QSObjectSource`s (`Code-QuickStepCore/QSLibrarian.m:34-785`).
- Each entry is persisted to `~/Library/Caches/Quicksilver/Indexes/<id>.qsindex` and revalidated with `indexIsValidFromDate:` (`QSCatalogEntry.m:548-701`).
- Apps come from the private `_LSCopyAllApplicationURLs` (`Code-QuickStepFoundation/NSWorkspace_BLTRExtensions.m:86-99`). File watching uses kqueue through VDKQueue.

**Abbreviation scorer.** The live one is `Code-QuickStepFoundation/QSSense.m:19-125`; the `Code-QuickStepCore/QSense.m` copy is dead, so don't port that one.
1. Find the longest prefix of the abbreviation present in the remaining text, then recurse on the rest.
2. Skipped characters before a word-boundary or camelCase match cost 1 per separator or uppercase letter and 0.2 otherwise. Any other skip costs `skipped/1.4`.
3. Score = `(matched + remaining·remainingLen)/len`.
4. If that scores 0, retry after `CFStringTransform(ToLatin)` transliteration.

**Mnemonics** (`Code-QuickStepCore/QSMnemonics.m`; `QSObjectRanker.m:224-259`). This is the best "learned abbreviation" design surveyed.
- Two maps, updated on execution:
  - `implied{objectID:{abbrev:count}}`
  - `abbreviation{abbrev:[objectIDs ordered]}`
- Boost:
  - `1−1/(n+1)` for this exact abbreviation.
  - `(1−1/n)/4` for stored abbreviations that the typed prefix begins.
- Writes are debounced by 10 s.

**Plugins.** `.qsplugin` NSBundles are loaded in-process. Each declares `QSRegistration` tables that map sources and actions to classes (`QSRegistry.m:248-312`). There are 28 lproj folders.

### 1.6 PowerToys Command Palette (WinUI 3 / Windows App SDK 2.2 / .NET 10), MIT: the Windows reference

**Packaging.**
- MSIX with `runFullTrust`, StartupTask, and an `x-cmdpal` protocol (`Microsoft.CmdPal.UI/Package.appxmanifest:60-94`).
- Windows App SDK is self-contained. Projects are `IsAotCompatible`; full `PublishAot` sits behind `EnableCmdPalAOT` (`Microsoft.CmdPal.UI.csproj:47-58`).

**Instant show (copy this).**
1. `new MainWindow()` at launch, whose constructor ends with `HideWindow()`: "Force window to be created, and then cloaked" (`MainWindow.xaml.cs:245-246`).
2. `HideWindow()` = `DwmSetWindowAttribute(DWMWA_CLOAK)`, then `SW_HIDE` so the OS returns focus to the previous app, then **`SW_SHOWNA` while still cloaked** so XAML keeps a painted surface and the first reveal doesn't flicker (`:1109-1141`).
3. `ShowHwnd()` = position → `SW_SHOW` → uncloak → `SetForegroundWindow`/`SetActiveWindow` (`:850-900`).
4. The fallback is `AttachThreadInput` (`:2062-2085`).

**Taskbar and Alt-Tab hiding.** A hidden owner via `GWLP_HWNDPARENT`, plus `WS_EX_TOOLWINDOW` and `DWMWCP_ROUND` corners (`HiddenOwnerWindowBehavior.cs:36-75`).

**Backdrop.** `MicaController`/`DesktopAcrylicController` with tint (`Controls/TintedBackdrops.cs:219-513`).

**Hotkey.**
- `RegisterHotKey` by default, Win+Alt+Space (`MainWindow.xaml.cs:1679`; `SettingsModel.cs:27`).
- An optional `WH_KEYBOARD_LL` service handles Win-key combos. It sends a dummy `VK 0xFF` key-up via `SendInput` so the Start menu doesn't open (`CmdPalKeyboardService/KeyboardListener.cpp:31,137-145`).

**Extension SDK** (`extensionsdk/Microsoft.CommandPalette.Extensions/Microsoft.CommandPalette.Extensions.idl`, 504 lines, `ExtensionsContract` v1).
- Interfaces: `ICommandProvider` (:390), `IListPage` (:317, host-filtered), `IDynamicListPage` (:333, receives `SearchText`), `IContentPage` (:362), `IFormContent{TemplateJson,DataJson}` (:343, **Adaptive Cards**), `IMarkdownContent`, `ITreeContent`, `IDetails*`, `IFallbackHandler`, `IParametersPage`, grid layouts.
- Discovery: `AppExtensionCatalog.Open("com.microsoft.commandpalette")`, live-watched with `PackageCatalog` (`Services/WinRTExtensionService.cs:27,161-177,392-520`).
- Activation: **out-of-process COM**, `CoCreateInstance(CLSCTX_LOCAL_SERVER)` (`Models/ExtensionWrapper.cs:119`), with the extension registering itself via `CoRegisterClassObject` (`Toolkit/ExtensionServer.cs:33-37`).
- **Third-party extensions need package identity** (MSIX or a sparse package). Unpackaged registration is only a TODO in the spec (`doc/initial-sdk-spec/initial-sdk-spec.md:204-225`). The README still says the API is preview.
- Built-in extensions run in-process through dependency injection (`App.xaml.cs:164-256`). Top-level commands are cached in `commandProviderCache.json`.

**Apps indexing** (`ext/Microsoft.CmdPal.Ext.Apps`).
- Win32: Start Menu, Common Start Menu, Desktop, registry `App Paths` and PATH, scanned in parallel (`Programs/Win32Program.cs:650-987`).
- UWP: `PackageManager.FindPackagesForUser` (`Programs/PackageManagerWrapper.cs:26`), with manifest logos by scale and theme (`Helpers/AppxIconLoader.cs`). Launch goes through `shell:AppsFolder\AUMID`.
- Watchers on the Start Menu and Desktop (`Storage/Win32ProgramFileSystemWatchers.cs:28-40`).

**File search.**
- `ISearchManager` → `GetCatalog("SystemIndex")` → `ISearchQueryHelper.GenerateSQLFromUserQuery` (`ext/Microsoft.CmdPal.Ext.Indexer/Indexer/Utils/QueryStringBuilder.cs:73-90`).
- OLE DB interop is declared by hand (`Indexer/OleDB/IRowset.cs`).

**Ranking.**
- `PrecomputedFuzzyMatcher` uses a Bloom prefilter and a two-row DP scorer (`Microsoft.CmdPal.Common/Text/PrecomputedFuzzyMatcher.cs:55,280-456`).
- Tiers are packed as `tier·10⁷+score`, from AliasExact down to Fuzzy (`MainListRanker.cs:19-120`).
- Frecency: 3-day half-life, `10+10·log2(uses+1)`, capped at 70, 500 entries (`RecentCommandsManager.cs:16-35`).

**Data.**
- The Windows Settings data file is **MIT and reusable**: 198 `ms-settings:` entries plus control.exe/.cpl, 57.9 KB (`ext/Microsoft.CmdPal.Ext.WindowsSettings/WindowsSettings.json`).
- Calculator is ExprTk (C++). Clipboard uses WinRT `Clipboard.GetHistoryItemsAsync` (`ClipboardHistoryListPage.cs:44`). Window walker is `EnumWindows` with a DWM-cloaked filter.
- Accessibility: UIA `RaiseNotificationEvent` (`Helpers/UIHelper.cs:34`).
- i18n: `.resw`/`.resx` sources plus a 24-language selector (`Services/LanguageService.cs:25-43`).

**PowerToys Run** (WPF, the 2015 Wox fork, MIT).
- `IPlugin{Query,Init}` loaded in-process with an AssemblyLoadContext (`launcher/Wox.Plugin/PluginLoadContext.cs:15`).
- CmdPal's Apps extension is a near line-for-line port of Run's Program plugin. `cmdpal/README.md:3` calls CmdPal "the next iteration of PowerToys Run".

### 1.7 Flow.Launcher (C#/WPF, .NET 9), MIT

**In-process plugins.** `IAsyncPlugin.QueryAsync(Query, CancellationToken)` (`Flow.Launcher.Plugin/Interfaces/IAsyncPlugin.cs:10-29`).

**External plugins.**
- `JsonRPCPlugin` v1 spawns a process per request (`Flow.Launcher.Core/Plugin/JsonRPCPlugin.cs:124-183`).
- **v2 uses StreamJsonRpc over a long-lived pipe with bidirectional API calls** (`JsonRPCPluginV2.cs:10-101`, `ProcessStreamPluginV2.cs:14`).
- Python and Node runtimes are downloaded automatically (Droplex, `PythonEnvironment.cs:48`).

**Everything SDK.**
- `Everything.dll`/`Everything3.dll` loaded with `LoadLibrary` (`Plugins/Flow.Launcher.Plugin.Explorer/Search/Everything/EverythingApiDllImport.cs:22-32`).
- Queries via `Everything_SetSearchW/SetMax/SetSort` (`EverythingAPI.cs:89-95`). It needs the Everything service running.
- Windows Search fallback: `WindowsIndex.cs:23,95`.

**Hotkeys.** NHotkey (a `RegisterHotKey` wrapper); a bare Win key goes through the ChefKeys low-level hook (`Flow.Launcher/Helper/HotKeyMapper.cs:51-81`).

**Matcher.** Acronym match plus fuzzy match plus pinyin (`Flow.Launcher.Infrastructure/StringMatcher.cs:35-68`).

**Plugin store.** A `plugins.json` in a GitHub repo, mirrored on jsDelivr (`Flow.Launcher.Core/ExternalPlugins/PluginsManifest.cs:15-17`).

### 1.8 Rust launchers

**look (kunkka19xx), GPL-3.0: closest to option B.**
- Structure: a 14-crate Rust core (`look/core/Cargo.toml:2-17`, about 35k LOC) plus a **native SwiftUI/AppKit macOS app** (about 241 Swift files). Windows and Linux share one **Tauri** app (`apps/linows/src-tauri`, vanilla JS).
- FFI: 83 hand-written `extern "C"` functions that pass JSON C strings (`bridge/ffi/src/lib.rs`). Swift binds them with about 80 `@_silgen_name` stubs (`apps/macos/.../EngineBridge.swift:3`) rather than uniffi or cbindgen. `@_silgen_name` is an undocumented Swift attribute; **avoid**.
- Window: an NSWindow subclass, not an NSPanel (`Window/LauncherPanelWindow.swift:6`). Hotkey is Carbon (`GlobalHotKeyManager.swift:68`).
- Indexing: `notify`-driven.
- Matching: own matcher (`core/matching/src/lib.rs`). Ranking is exact +500, prefix +200, `log2(uses)·5` (`core/ranking/src/lib.rs:5-27`).
- Query latency: 0.5 ms p50 at 278 items and about 51 ms at 3k items in a dev build (`docs/bench-notes`).
- Lockfile sizes: Cargo.lock has 111 (core), 131 (ffi) and **615 (Tauri app)** crates.

**RustCast (MystikoLab), MIT: iced 0.14 + objc2, macOS only. Abandoned** ("no longer being maintained", `rustcast/README.md:32`).
- It closes and re-opens the iced window on every toggle (`src/app/tile/update.rs:641,1285`); there is no keep-alive.
- Hotkeys use a raw CGEventTap, which needs Accessibility permission (`src/platform/macos/launching.rs:144-181`).
- It computes nucleo scores and discards them (`src/app/tile.rs:84-87`).
- Clipboard is polled every 100 ms including `get_image()`.
- 647 crates in the lockfile.

**Loungy (MatthiasGrandl), MIT: GPUI (unpinned zed git dependency, pre-2025 API), archived.**
- Why archived: "As a new dad, my development resources have dwindled"; it points to Vicinae and Gauntlet (`Loungy/README.md:1-3`). The cause was personal, not technical.
- It did hit GPUI limits: "Accessibility is still a nightmare", no native text input so it hand-rolled one (`src/components/form.rs`), and no raw keycodes for hotkey rebinding (`README.md:63-65`).
- Swift interop via swift-rs `@_cdecl` (`swift-lib/Sources/Library.swift:52-80`).
- **The only surveyed app that enumerates modern System Settings `.appex` bundles**: `EXExtensionPointIdentifier == "com.apple.Settings.extension.ui"` in `/System/Library/ExtensionKit/Extensions` (`swift-lib/Sources/Controllers/Apps.swift:44-56`; `src/platform/mac.rs:69-105`).
- Calculator is numbat with exchange rates. 943 crates in the lockfile.

**asyar (Xoshbin), GPL-3.0: Tauri 2 + Svelte 5.**
- Window: tauri-nspanel non-activating panel (`src-tauri/src/platform/macos/window.rs:20-38`). Vibrancy: `window-vibrancy` HudWindow on macOS, Acrylic/Mica on Windows.
- Extensions: each runs in iframes on an `asyar-extension://` origin, talking `postMessage` IPC through a fail-closed permission gate covering 309 API calls (`src-tauri/src/permissions.rs:144+`).
- File index: SIMD `memmem` plus nucleo fallback.
- Ranking: Skim for apps; frecency = `uses·e^(−0.1·days)`.
- Calculator: fend-core.
- Dependencies: **834 crates plus about 1,042 npm packages**.
- **Measured** (their `benchmarks/`, `phys_footprint` summed over the process group including WebKit):

| Metric | Asyar | Raycast v1 | Raycast Beta |
|---|---:|---:|---:|
| Hotkey → window | 12-17 ms | 21.7 ms | 17-39 ms |
| Idle memory | 408-436 MB | 272.6 MB | 464 MB |
| Idle CPU | 0.8-3.2% | 0.04% | — |

  In the newer run, cold start was 1,577 ms for Asyar vs 1,199 ms for Raycast Beta (`asyar/README.md:24-30`; `benchmarks/results/table.md`).

### 1.9 Cross-cutting patterns worth stealing

| Concern | Best reference |
|---|---|
| macOS instant show | Pre-created `NSPanel` with `.nonactivatingPanel`, `canJoinAllSpaces\|fullScreenAuxiliary`, level `.floating` or above, Accessory activation policy, hide on `windowDidResignKey` (Sol `Panel.swift`, vicinae `macos-chrome-attached.mm`) |
| Windows instant show | CmdPal cloak / SW_HIDE / SW_SHOWNA + hidden owner + `WS_EX_TOOLWINDOW` (`MainWindow.xaml.cs:1109-1141`, `HiddenOwnerWindowBehavior.cs`) |
| Hotkeys | Carbon `RegisterEventHotKey` (no permission needed) and Win32 `RegisterHotKey`. Add a CGEventTap / `WH_KEYBOARD_LL` **only** for modifier-only, double-tap or Win-key combos (Wox `util/keyboard`, CmdPal `KeyboardListener.cpp`) |
| Matching | fzf-v2-style scorer (Wox, vicinae) + Quicksilver mnemonics + tiered ranking where frecency only breaks ties within a tier (Sol, CmdPal `MainListRanker`) |
| Frecency | CmdPal: half-life decay, capped, O(1) index. vicinae: frecency capped at 6% of the score |
| Raycast-compatible extensions | vicinae: Node sidecar + worker_threads + custom reconciler + length-prefixed JSON-RPC from an IDL |
| Memory discipline | Wox `ui/README.md` hidden-state rules: release renderer surfaces on hide, one shared fs watcher, decode icons at display size |
| Settings data | PowerToys `WindowsSettings.json` (MIT); Loungy's `.appex` scan on macOS |

---

## 2. Options evaluated

Scale is 1 (poor) to 5 (best). "Effort" means reaching Raycast-core parity for a solo developer assisted by AI agents; 5 means least effort.

| Criterion | A Wox fork | **B Rust core + native UIs** | C Rust + GPU crate | D Qt / vicinae | E Tauri | F macOS app + CmdPal ext |
|---|---|---|---|---|---|---|
| Show latency | 5 (in-process, pre-created) | **5** (NSPanel / cloaked HWND) | 4 (gpui is fast; iced needs keep-alive work) | 4 (QML scene warm-up) | 4 (12-17 ms measured) | mac 5 / Win: CmdPal's |
| Idle memory | 4 (55-90 MB measured) | **4-5** (est. AppKit ~30-60 MB; WinUI 3 est. 60-120 MB; core <20 MB) | 4-5 (est. 40-80 MB) | 3 (Qt Quick + Node) | 1 (~400 MB measured) | 5 / n.a. |
| Native feel: vibrancy, text, IME, a11y, keys | 3 (custom widgets; hand-written UIA/NSAccessibility; own IME) | **5** (real NSTextField/NSTableView, TSF/UIA via XAML, Mica, Liquid Glass) | 2-3 (gpui now has AccessKit, but text editing and IME are custom; iced has no a11y) | 3 (QML controls not native; light a11y) | 3 (web a11y fine; not native text field) | 5 / 4 |
| Effort to parity (5 = least) | 3 (large head start, but 367k LOC you don't own; upstream moves ~10 commits/day) | 3 (two thin UIs; big shared core) | 3 (one UI, but build widgets, a11y, IME) | 3 (fork is feature-rich; Qt/C++ tax; macOS Intel unsupported) | 4 | **4** (Windows is "just" an extension) |
| Code sharing | 5 | 4 (~65-75% core; UIs ~5-10k LOC each) | 5 | 5 | 5 | 2 |
| Extensibility (Node sidecar, native List/Grid/Detail/Form) | 3 (own API; would add Raycast compat) | **5** (core owns protocol; each shell renders the 4 primitives natively) | 4 | 5 (already done) | 4 (webviews easy; "native" is not) | 3 (CmdPal = Adaptive Cards forms, needs MSIX) |
| Supply chain (5 = smallest) | 3 (50 direct Go modules + onnx, paddle) | 4 (core ~100-200 crates if disciplined; Swift: 0-2 packages; C#: WinAppSDK + CsWinRT) | 2-3 (gpui ≈ 900+ crates, e.g. Loungy 943) | 3 (Qt + 11 vendored + 7 fetched) | 1 (834 crates + 1k npm) | 4 |
| Licence freedom | 2 (GPL-3.0 forced) | **5** (choose MIT/Apache; can reuse MIT PowerToys/Flow, Apache Quicksilver) | 4 (gpui Apache-2.0; slint GPL/royalty-free/commercial) | 2 (GPL-3.0; Qt LGPL obligations) | 5 | 5 |
| Maintenance risk (5 = lowest) | 2 (brand-new toolkit, single-maintainer style, divergence) | 4 (OS toolkits are stable; two UIs to keep in sync) | 3 (gpui API churn, as Loungy's pre-2025 API shows; pre-1.0) | 3 (fork divergence; Qt 6.9+ required) | 3 | 3 (CmdPal SDK pre-1.0; PowerToys dependency) |
| **Weighted verdict** | viable, not ideal | **recommended** | runner-up | contribute upstream instead | no ("very fast/native" goal fails on memory) | good *complement* to B |

The memory estimates for B and C are informed guesses and were **not measured here**. Treat them as budgets to verify with an M0 spike (section 5).

### Notes per option

**A. Fork Wox.**
- For: the fastest route to feature breadth (dictation, OCR, file-content index, AI chat, MCP, cloud sync), all already cross-platform and in one process.
- Against: you would own a bespoke retained UI toolkit that became "stable" in 2026-08. Every native behaviour, such as text-field key bindings, spell check, services menu, VoiceOver rotor or Narrator, is re-implemented by hand. The code is GPL-3.0 and Wox-specific. Upstream moves at about 935 commits per 90 days, so a fork diverges within weeks.
- If you want Wox's feature set, **contribute to Wox** rather than fork it.

**B. Rust core + native shells (recommended).**
- The native UI surface of a launcher is small:
  - a search field
  - a virtualized list and grid
  - a detail pane (markdown + metadata)
  - a form
  - an action panel
  - a toast/HUD
  - settings
- That is roughly 5-10k LOC per platform, and AI agents are good at producing idiomatic AppKit/WinUI code for well-specified views.
- Everything hard and shareable lives in Rust and is testable headless: matching, indexing, frecency, plugins, calculator, bangs and so on.

**C. Single GPU-rendered Rust UI.**
- **gpui** is the only serious candidate.
  - It is Apache-2.0, published as `gpui` 0.2.2, and split into `gpui_macos`/`gpui_windows`/`gpui_linux`. The platform crates now depend on **accesskit** (GitHub code search, 2026-09).
  - longbridge's `gpui-kit` component library has about 15k stars.
- **iced 0.14** has no AccessKit (search: 0 hits), and RustCast shows the keep-alive pain.
- **slint** is licensed GPL-3 / royalty-free / commercial.
- **egui** is immediate-mode, and its text and IME polish is not launcher-grade.
- Pick C only if a single codebase outranks native feel. If you do, keep the same core/UI split so a native shell can replace gpui later.

**D. Qt / vicinae.**
- vicinae has *already* solved the hard parts: macOS NSPanel + Liquid Glass, Windows, the Raycast compatibility layer, Spotlight/Everything search.
- Forking it means competing with an active project (94 releases in 12 months, 44 authors in 90 days) under GPL-3.0 with Qt 6.9+, and macOS Intel is unsupported.
- If the goal is "a great open Raycast alternative ASAP", **contributing to vicinae** is the rational choice. A new project is only justified by different goals: native AppKit/WinUI feel, a permissive licence, a smaller footprint.

**E. Tauri/webview.** Show latency is fine, but asyar's own benchmarks show about 400 MB idle and higher idle CPU and wakeups. It fails the "native, very fast" brief.

**F. macOS native + CmdPal extensions on Windows.**
- Cheapest Windows presence, and CmdPal's Adaptive Cards forms and List/Content pages cover much of Raycast's UI model.
- But:
  - Extensions need MSIX or sparse-package identity plus out-of-process COM.
  - The SDK is pre-1.0.
  - Users must install PowerToys.
  - You don't control the hotkey, window or ranking.
  - Extensions can't be first-class on Windows.
- **Use F as a Windows beta channel on top of B.** Ship `launcher-cmdpal-ext`, a C# CmdPal extension that links the same Rust core, before the WinUI 3 shell reaches parity.

---

## 3. Recommended architecture (option B)

### 3.1 Process model

```
┌──────────────── launcher.app / launcher.exe (single resident process) ────────────────┐
│  Native shell (Swift/AppKit  |  C#/WinUI 3 NativeAOT)                                 │
│   • NSPanel / cloaked HWND, hotkey, IME, a11y, vibrancy/Mica, clipboard monitor       │
│   • renders ViewModel snapshots: SearchBar, List, Grid, Detail, Form, ActionPanel, HUD│
│        ▲  events: query, select, invoke, form-submit     │ view patches (typed)      │
│        │  (uniffi calls, in-proc, <50 µs)                ▼                            │
│  Rust core (cdylib/staticlib "launcher_ffi")                                          │
│   • query router, matcher, ranker/frecency, index store (SQLite), providers           │
│   • platform services via traits: implemented in Rust (objc2 / windows-rs) or         │
│     as foreign callbacks implemented by the shell                                     │
│   • plugin host: spawns/supervises sidecars, protocol codec, permissions              │
└───────────────┬──────────────────────────────────────────────┬────────────────────────┘
                │ stdio, 4-byte LE length + JSON-RPC 2.0 (or    │ spawn per run
                │ MessagePack), schema = view-tree v1           │
      ┌─────────▼───────────────┐                     ┌────────▼────────┐
      │ node-host (1 process)   │                     │ script commands │
      │  worker_threads/command │                     │ (Raycast fmt)   │
      │  react-reconciler →     │                     └─────────────────┘
      │  view tree; @raycast/api│
      │  compat shim            │     optional later: WASM plugins (extism/wasmtime) in-proc
      └─────────────────────────┘
```

**Design rules.**
- **The core owns the UI state machine.** The navigation stack, selection, filtering and debouncing live in Rust. Shells are *renderers*: they receive immutable view models plus keyed diffs and send user intents back.
  - This makes the two shells behave identically, and lets the CmdPal extension, a Linux shell, or a CLI/TUI reuse the same logic.
  - vicinae's C++ server and Wox's `ui/launcher` controllers do the same thing.
- **One protocol, two transports.** The same view-tree schema (List/Grid/Detail/Form/ActionPanel/Toast) is used both inside the process (shell ↔ core) and over stdio (core ↔ node-host). Built-in providers and extensions render identically.
- **Hot paths never cross a process boundary.** App search, calculator, bangs, emoji and clipboard are all in-process Rust.
- **Nothing blocks the UI thread.** The core runs a `tokio` runtime (or `smol` if you want fewer dependencies). Every provider gets a query generation id so stale results are dropped. Deadline: 16 ms for the first paint of local results, streaming after that.
- **Pre-warm.** Create the window at login (hidden or cloaked), load the index into memory-mapped SQLite, and keep one idle Node worker only once the user has extensions installed.

### 3.2 Crate and target layout

```
launcher/
├─ crates/
│  ├─ lc-proto        # view-tree + command schema (serde); JSON Schema → TS types for node-host
│  ├─ lc-core         # query router, nav stack/state machine, result merge, deadlines
│  ├─ lc-match        # fzf-v2 scorer + Quicksilver-style mnemonics + tiered ranker (no deps)
│  ├─ lc-frecency     # half-life decay store (CmdPal model), per-(query-prefix,item) learning
│  ├─ lc-store        # rusqlite (bundled, FTS5), migrations, settings (TOML/JSON) + secrets trait
│  ├─ lc-index        # app/settings/file catalog abstraction + incremental watch (notify)
│  ├─ lc-providers/   # built-ins, each a crate or module behind a feature flag:
│  │   apps, sys-settings, calc (fend-core or numbat), units, currency(ECB cache),
│  │   clipboard, emoji (emojibase/CLDR data), snippets, windows(tiling), quicklinks,
│  │   bangs (kagi bangs, MIT), brand-icons (simple-icons CC0 / svgl MIT), datetime (jiff),
│  │   files, ai-chat (OpenAI-compatible/Anthropic/Ollama SSE; MCP client)
│  ├─ lc-plugin-host  # sidecar supervisor, framing codec, permission gate, extension store client
│  ├─ lc-platform     # traits: AppCatalog, Launcher, Clipboard, Accessibility, KeyInjector,
│  │                  #   FileSearch, SecretStore, Notifications, DefaultBrowser …
│  ├─ lc-platform-macos   # objc2 / objc2-app-kit / core-foundation impls (headless parts)
│  ├─ lc-platform-windows # windows-rs impls (PackageManager, IShellItem, ISearchQueryHelper…)
│  ├─ lc-platform-linux   # later
│  └─ lc-ffi          # uniffi facade: Core::new(platform_callbacks), dispatch(intent), subscribe(viewsink)
├─ shells/
│  ├─ macos/          # Xcode/SwiftPM app: AppDelegate, LauncherPanel(NSPanel), ResultsTable
│  │                  #   (NSTableView, view-based, NSDiffableDataSource-style), Grid (NSCollectionView),
│  │                  #   Detail (NSTextView/AttributedString markdown), Forms+Settings (SwiftUI),
│  │                  #   HotKey (Carbon), ClipboardMonitor, AX helpers; links liblc_ffi.a (XCFramework)
│  └─ windows/        # C# WinUI 3, NativeAOT, unpackaged + optional MSIX; MainWindow (cloak trick),
│                     #   ListView/ItemsRepeater virtualization, Mica/Acrylic, RegisterHotKey/LL hook;
│                     #   P/Invoke into lc_ffi.dll (uniffi-bindgen-cs or csbindgen)
├─ integrations/
│  └─ cmdpal-ext/     # optional: CmdPal extension (C#) wrapping lc_ffi → Windows beta channel
├─ node-host/         # TS: extension-manager, reconciler, @raycast/api compat, @launcher/api
└─ data/              # ms-settings list (from PowerToys WindowsSettings.json, MIT), macOS settings map,
                      #   bangs.json, emoji db — built into the binary, updatable
```

**FFI choice.**
- **uniffi** (MPL-2.0 tooling only; the generated code carries no runtime licence burden in your app) has first-class Swift support. For C#, use `uniffi-bindgen-cs` (NordSecurity, MPL-2.0; it lags uniffi releases, so pin versions).
- Keep the FFI surface **narrow**, on the order of 10 functions:

| Direction | Calls |
|---|---|
| Shell → core | `dispatch(Intent)` |
| Core → shell | `ViewSink.apply(Patch)` |
| Core → shell (platform callbacks) | `PlatformCallbacks.*` |

- If uniffi-bindgen-cs becomes a problem, drop to `csbindgen`/cbindgen over the same narrow C ABI. Don't copy look's 83 JSON-string exports bound with `@_silgen_name`.

**Where platform code lives.**
- In the shell, anything that must run on the UI thread or run loop:
  - window
  - Carbon hotkey
  - IME
  - AX tree
  - NSPasteboard `changeCount` timer
  - WinUI/XAML
- In Rust (`objc2`, `windows` crate), headless OS queries, so they can be unit-tested and reused by the CmdPal extension:
  - app enumeration
  - Spotlight `MDQuery`
  - `PackageManager`
  - `ISearchQueryHelper`
  - Credential Manager / Keychain

**Plugin tiers.**
1. **Built-in Rust providers**, in-process, highest trust.
2. **node-host**, one process running Raycast-compatible and native `@launcher/api` extensions:
   - `worker_threads` per command.
   - A permission gate in the core, following asyar's fail-closed model (`asyar/src-tauri/src/permissions.rs`).
   - Bundle a pinned Node LTS, as vicinae does, or reuse a system Node.
   - Render only List/Grid/Detail/Form/ActionPanel/MenuBarExtra natively; unsupported APIs map to stubs that report "unsupported".
3. **Script commands** in the Raycast script-command format, spawned per run.
4. *(later)* **WASM components** for sandboxed native-speed providers.

**Licence.** Choose **Apache-2.0 or MIT**. That lets you borrow MIT PowerToys code (Apps indexing, `WindowsSettings.json`, the cloak logic), MIT Flow code, and Apache Quicksilver code (QSSense, QSMnemonics). You **cannot** copy code from Wox, vicinae (root GPL-3.0), look or asyar (GPL-3.0); study their designs only.

**Raycast store note.** vicinae pulls Raycast store bundles from `backend.raycast.com`. Check the Raycast ToS before shipping the same thing. Building from source out of the `raycast/extensions` repo (MIT, 7.7k stars) is the safer route.

---

## 4. OS APIs per must-have feature

| Feature | macOS | Windows |
|---|---|---|
| **Launcher window** | `NSPanel` with `.nonactivatingPanel`; `canBecomeKey=YES`; `hidesOnDeactivate=NO`; hide on `windowDidResignKey`; `collectionBehavior=[.canJoinAllSpaces,.fullScreenAuxiliary]`; level `.floating`/`.statusBar`; `NSApp.setActivationPolicy(.accessory)`; `NSVisualEffectView(.popover/.hudWindow, .behindWindow)`; macOS 26 `NSGlassEffectView` | WinUI 3 `Window` created at startup, then `DwmSetWindowAttribute(DWMWA_CLOAK)` + `SW_HIDE` + `SW_SHOWNA`; `SetForegroundWindow` (+ `AttachThreadInput` fallback); hidden owner via `SetWindowLongPtr(GWLP_HWNDPARENT)` + `WS_EX_TOOLWINDOW`; `DWMWA_WINDOW_CORNER_PREFERENCE`; `MicaController`/`DesktopAcrylicController` (or `DWMWA_SYSTEMBACKDROP_TYPE`); per-monitor-v2 DPI |
| **Global hotkey** | Carbon `RegisterEventHotKey` + `InstallEventHandler(kEventHotKeyPressed/Released)`, no permission needed; modifier-only or double-tap via `CGEventTapCreate(kCGSessionEventTap, listenOnly)` (needs Input Monitoring) | `RegisterHotKey` (+`MOD_NOREPEAT`); Win-key combos via `SetWindowsHookExW(WH_KEYBOARD_LL)` on its own thread + `SendInput(VK 0xFF)` to suppress Start |
| **App launch** | Enumerate: `NSMetadataQuery` (`kMDItemContentTypeTree == 'com.apple.application-bundle'`, live updates) and/or a scan of `/Applications`, `~/Applications`, `/System/Applications`, `/System/Library/CoreServices/Applications`, `/System/Cryptexes/App/System/Applications`; watch with `FSEventStreamCreate`; names via `NSFileManager.displayName(atPath:)` / `InfoPlist.loctable`; icons via `NSWorkspace.icon(forFile:)`, cached at display size; launch via `NSWorkspace.openApplication(at:configuration:)`; running apps via `NSWorkspace.runningApplications` + `NSRunningApplication.activate` | Enumerate `FOLDERID_AppsFolder` (`SHGetKnownFolderItem` → `IShellItem::BindToHandler(BHID_EnumItems)`), which covers Win32 and UWP; or Start Menu (`FOLDERID_Programs`, `FOLDERID_CommonPrograms`) `.lnk` via `IShellLinkW` + registry `App Paths`, plus `Windows.Management.Deployment.PackageManager.FindPackagesForUser("")`; icons via `IShellItemImageFactory::GetImage`; launch via `ShellExecuteExW` / `IApplicationActivationManager::ActivateApplication(AUMID)`; watch with `ReadDirectoryChangesW` + `PackageCatalog.OpenForCurrentUser()` events |
| **System-settings search** | Scan `/System/Library/ExtensionKit/Extensions/*.appex`, filter `EXAppExtensionAttributes.EXExtensionPointIdentifier == com.apple.Settings.extension.ui` (Loungy `Apps.swift:44-56`), plus legacy `.prefPane` in `/System/Library`, `/Library`, `~/Library/PreferencePanes`; open with `x-apple.systempreferences:<bundle-id>[?anchor]` through `NSWorkspace.open`. Ship a curated alias table (like Wox `app_darwin_system_settings.go`) | Reuse PowerToys `WindowsSettings.json` (MIT; 198 `ms-settings:` URIs + control.exe/.cpl, localized names/aliases); launch with `ShellExecuteExW("ms-settings:…")` / `Launcher.LaunchUriAsync`; optionally enumerate Control Panel items (`shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}`) |
| **Calculator / units / currency** | Pure Rust: `fend-core` (MIT; units, dates, custom currency hook) or `numbat` (Apache/MIT; strong units); currency from the daily ECB XML, cached offline; decimal and grouping separators from `NSLocale`. Avoid SoulverCore (proprietary) | Same Rust core; separators from `GetLocaleInfoEx(LOCALE_SDECIMAL/SMONDECIMALSEP)` |
| **Clipboard history** | Poll `NSPasteboard.general.changeCount` (no change notification; 250-500 ms, and pause while the machine is idle or locked); skip `org.nspasteboard.ConcealedType`/`TransientType`/`AutoGeneratedType` (nspasteboard.org); record source app via `NSWorkspace.frontmostApplication`; paste with `CGEventPost` ⌘V (needs Accessibility, `AXIsProcessTrustedWithOptions`); **verify macOS 26 pasteboard-privacy prompts for background reads** | Event-driven `AddClipboardFormatListener` → `WM_CLIPBOARDUPDATE`; honour `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory`=0 and `Clipboard Viewer Ignore` formats; optional OS history via WinRT `Clipboard.GetHistoryItemsAsync` (CmdPal); paste = restore the previous HWND, then `SendInput` Ctrl+V (UIPI blocks elevated targets) |
| **Emoji picker** | Data from emojibase (MIT) or CLDR annotations (Unicode licence) for multilingual keywords + `emoji-test.txt` for ordering and skin tones; render via CoreText (Apple Color Emoji); insert by paste | Same data; DirectWrite colour fonts (Segoe UI Emoji) via XAML `TextBlock`; insert by paste or `SendInput(KEYEVENTF_UNICODE)` |
| **Window tiling** | `AXUIElementCreateApplication(pid)` → `kAXFocusedWindowAttribute` → `AXUIElementSetAttributeValue(kAXPositionAttribute/kAXSizeAttribute)`; turn `AXEnhancedUserInterface` off during the move (Sol); geometry from `NSScreen.visibleFrame`; `CGWindowListCopyWindowInfo` to enumerate; needs Accessibility permission | Capture `GetForegroundWindow()` *before* showing the launcher; `ShowWindow(SW_RESTORE)` if maximized; `SetWindowPos` corrected by `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)`; `MonitorFromWindow` + `GetMonitorInfoW(rcWork)`; `GetDpiForWindow`; enumerate with `EnumWindows` + `DWMWA_CLOAKED` filter |
| **Quicklinks + !bangs** | Offline DB from `kagisearch/bangs` (MIT; do not bundle DDG's `bang.js`, whose ToS is unclear); in-core trigger parsing; default browser via `NSWorkspace.urlForApplication(toOpen:)`; open with `NSWorkspace.open(_:configuration:)` | Same DB; default browser via `AssocQueryStringW(ASSOCSTR_EXECUTABLE, "https")`; open with `ShellExecuteExW` |
| **SVG brand-logo search** | `simple-icons` (CC0, about 3.3k icons; slugs, hex colours, aliases) bundled or synced, plus the svgl.app API (repo MIT; logos are trademarks); rasterize previews in Rust with `resvg` (Apache-2.0); copy as `public.svg-image` + `public.utf8-plain-text` (+ PNG) | Same; copy as a registered `"image/svg+xml"` format (`RegisterClipboardFormatW`) + `CF_UNICODETEXT` + PNG |
| **Date/time glance** | Rust `jiff` (tz via the system zoneinfo) for "time in Tokyo" and conversions; localized formatting with `DateFormatter` in the shell or ICU4X; calendar via EventKit `EKEventStore.requestFullAccessToEvents` (macOS 14+) | `jiff` + Windows tzdb mapping; `Windows.Globalization.DateTimeFormatting`; calendar via `AppointmentManager.RequestStoreAsync` (needs package identity and a capability) or Microsoft Graph/ICS |
| **File search** | Spotlight: `MDQueryCreate` / `NSMetadataQuery` with `kMDItemFSName LIKE[cd]` / `kMDItemDisplayName`, `MDQuerySetMaxCount`, scopes; own FSEvents + SQLite FTS5 index only for chosen folders and unindexed volumes; open or reveal with `NSWorkspace.activateFileViewerSelecting` | Windows Search: `ISearchManager` → `GetCatalog("SystemIndex")` → `ISearchQueryHelper` → OLE DB (CmdPal `QueryStringBuilder.cs`); **Everything SDK3 IPC** when Everything is running (check its SDK licence before bundling DLLs); MFT/USN indexing (Wox) needs admin, so defer it |
| **AI chat** | Rust `reqwest`/`rustls` SSE streaming to OpenAI-compatible, Anthropic and Ollama endpoints; MCP client (`rmcp`); keys in Keychain (`SecItemAdd`, or the `keyring` crate); markdown in `NSTextView`/`AttributedString`; optional on-device Foundation Models (macOS 26) | Same core; keys in Credential Manager (`CredWriteW`) or DPAPI; markdown via CommunityToolkit `MarkdownTextBlock`; optional Windows AI APIs (Copilot+ hardware, package identity) |
| **Snippets / text expansion** | `CGEventTapCreate(kCGSessionEventTap, kCGEventTapOptionListenOnly, keyDown)` (Input Monitoring permission); skip when `IsSecureEventInputEnabled()`; map keys to characters with `TISCopyCurrentKeyboardLayoutInputSource` + `UCKeyTranslate`; replace with backspaces (`CGEventCreateKeyboardEvent`) then paste or `CGEventKeyboardSetUnicodeString` (needs Accessibility) | `WH_KEYBOARD_LL` on a dedicated message-loop thread; map with `ToUnicodeEx` + `GetKeyboardLayout(foreground thread)`; replace with `SendInput` backspaces + `KEYEVENTF_UNICODE`; elevated targets need `uiAccess` or are skipped |
| **Settings storage** | TOML/JSON user config in `~/Library/Application Support/<app>/` (watched for live reload) + SQLite for history, frecency and clipboard; secrets in Keychain; optional SQLCipher for clipboard (like vicinae) | `%APPDATA%\<app>\` (packaged builds get redirected; see CmdPal `Utilities.cs:32-50`) + SQLite; secrets in Credential Manager |
| **i18n** | Core strings via Fluent (`fluent-rs`), shared with node-host; shell chrome via String Catalogs (`.xcstrings`); localized app names from the bundle | Fluent in core; `.resw` via MRT Core for shell chrome |
| **Accessibility** | Native controls give VoiceOver for free; post `NSAccessibility.post(.announcementRequested)` when results change; honour Reduce Motion and Transparency | XAML UIA peers for free; `AutomationPeer.RaiseNotificationEvent` when results arrive (CmdPal `UIHelper.cs:34`); honour high contrast |
| **Autostart / updates** | `SMAppService.mainApp.register()`; Sparkle 2 (MIT) | Registry `Run` key or MSIX `StartupTask`; winget/Scoop manifests + Velopack (MIT) or MSIX App Installer |

---

## 5. Milestones and performance budgets

| Milestone | Scope | Exit criteria |
|---|---|---|
| **M0 spike (1-2 weeks)** | `lc-ffi` + minimal Swift NSPanel + minimal WinUI 3 cloaked window, showing 5k fake items with the fzf scorer | hotkey → first frame ≤ 30 ms (asyar's `benchtool.swift` method: synthetic hotkey + `CGWindowListCopyWindowInfo` polling; on Windows, ETW or `EVENT_OBJECT_SHOW` hook); hidden footprint ≤ 40 MB (macOS) / ≤ 70 MB (WinUI 3); keystroke → results ≤ 16 ms p95 for 5k items. If WinUI 3 misses its budget, fall back to C++/Win32 + DirectComposition/DirectWrite for the list surface only |
| **M1 (macOS alpha)** | apps, system settings, calculator, quicklinks, bangs, emoji, clipboard, frecency, settings UI | Raycast-core daily-driver on macOS |
| **M2** | node-host + reconciler + `@raycast/api` compat for List/Detail/Form/ActionPanel/Grid; script commands | run the top 50 raycast/extensions commands that need no private APIs |
| **M3 (Windows)** | WinUI 3 shell reaches M1 feature parity; `cmdpal-ext` beta can ship earlier | same budgets on a mid-range Intel iGPU laptop |
| **M4** | snippets, window tiling, file search (Spotlight / Windows Search / Everything), AI chat + MCP, brand icons, time glance | — |

**Measured on Windows (2026-10-11, `windows\test.ps1` at `1e64ff2`).** The shell became WPF on .NET 10, not WinUI 3, and its gates are tighter than M0's 70 MB. They're on the private working set while hidden, which is what Task Manager shows as "Memory", whereas the Mac's 40 MB is `phys_footprint`, so the two aren't the same measure.

| Gate | Budget | Measured |
|---|---|---|
| Hotkey → first frame, p95 | ≤ 30 ms | ~4 ms on screen (25 ms when it has to take the focus) |
| Keystroke work, p95 | ≤ 16 ms | 7.5 ms |
| Opening a mode | ≤ 40 ms | all below |
| Hidden at start | ≤ 48 MB | 43.4 MB |
| Hidden after searching | ≤ 50 MB | 42.7 MB |
| Hidden after opening every mode | ≤ 55 MB | 49.7 MB |

The memory stays down because of three things:
- A compacting GC on hide, with the large object heap compacted too.
- Tiered PGO is off, and the segment heap is on in `app.manifest`.
- Caches are bounded and emptied on hide.

On the same PC, PowerToys Run measured 54 MB working set and 110 MB private bytes, against BetterPalette's 70 MB private bytes. Published figures put Wox at ~55 MB, Vicinae at ~98 MB and Raycast at 270–460 MB.

---

## 6. Risks and mitigations

- **Two UIs drift apart.**
  - The core owns the state machine, and the shells are renderers of `lc-proto`.
  - Add golden "view-model snapshot" tests in Rust, plus per-shell UI tests (XCUITest; WinAppDriver/Appium).
- **WinUI 3 memory and cold start.**
  - The shell is pre-created and cloaked, and its UI is small.
  - Measure in M0 and keep a Win32/DirectWrite fallback for the results surface.
- **Raycast API breadth.**
  - Target the documented `@raycast/api` + `@raycast/utils` surface. Use vicinae's compat-sheet approach, marking extensions compatible or best-effort in the store UI.
  - Never execute Raycast's proprietary AI or cloud APIs.
- **macOS permissions** (Accessibility, Input Monitoring, Automation).
  - Request them lazily, per feature, with explainer panes.
  - Hotkeys use Carbon so the core launcher works with zero permissions.
- **Supply chain.**
  - `cargo deny` (licences and advisories), `cargo vet`, a lockfile budget (≤ 250 crates for the core), and no default features on large crates.
  - The Swift shell has zero third-party packages except Sparkle.
  - Node-host dependencies are vendored and pinned. Extensions install with `--ignore-scripts`.

---

## Sources (beyond clones)
- gpui licence and version: `zed-industries/zed/crates/gpui/Cargo.toml` (Apache-2.0, 0.2.2). The accesskit dependency in `crates/gpui_{macos,windows,linux}/Cargo.toml` comes from a GitHub code search on 2026-09-30.
- iced latest release is 0.14.0 (2025-12-07), with no accesskit in its Cargo.toml files. slint latest is v1.18.1.
- Licences checked via the GitHub API:

| Repo | Licence |
|---|---|
| kagisearch/bangs | MIT |
| simple-icons | CC0-1.0 |
| pheralb/svgl | MIT |
| printfn/fend | MIT |
| sharkdp/numbat | Apache-2.0 (dual MIT) |
| linebender/resvg | Apache-2.0 |
| NordSecurity/uniffi-bindgen-cs | MPL-2.0 |
| emojibase | MIT |
| tauri-nspanel | Apache-2.0 |
| AccessKit | BSD-3 |
| Cysharp/csbindgen | MIT |
| microsoft/CsWinRT | MIT |
