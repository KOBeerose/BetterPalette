# .agent: the contributor and agent handbook

For anyone changing BetterPalette, human or agent. It is plain and factual: how the code is laid out, the conventions, how to test and release, and the problems already met. [CLAUDE.md](../CLAUDE.md) is the short entry point that points here; the root [README.md](../README.md) is for users.

## What is where

| File | What it holds | Update it when |
|---|---|---|
| [architecture.md](architecture.md) | Folder layout, how a query flows from keystroke to results on each platform, indexes and providers, the extensions runtime, settings shared between platforms, the self-test system, and per-file maps for `macos/Sources/` and `windows/BetterPalette.Windows/` | You add, move or remove a file, a provider, a mode, a settings key or a C ABI function |
| [conventions.md](conventions.md) | Licence and borrowed-code rules, performance budgets, privacy defaults, supply-chain rules, Mac/Windows parity, code style, naming, commit style | A rule changes or a new one is agreed |
| [testing.md](testing.md) | The test suites and what each covers, the self-test flags, what needs the screen or a person, fixtures and mocks, the Windows performance notes, the PC hand-check list | A check, flag, budget or fixture is added or changed |
| [known-issues.md](known-issues.md) | Problems met, with symptom, cause, fix or workaround, and status | Something surprising costs time. Add entries; change a status when it is fixed; do not delete |
| [releasing.md](releasing.md) | Versioning, the release and publish scripts, the R2 bucket, the site Worker, Cloudflare login, the never-replace rule | The release flow changes |
| [../docs/install-from-source.md](../docs/install-from-source.md) | Numbered, copy-paste steps to build and install on a Mac or a Windows PC | A build or install script changes |

Per-folder READMEs: [core](../core/README.md), [macos](../macos/README.md), [windows](../windows/README.md), [shared](../shared/README.md), [site](../site/README.md), [scripts](../scripts/README.md), [docs](../docs/README.md). Larger feature references that moved out of the root README: [macos/FEATURES.md](../macos/FEATURES.md), [macos/EXTENSIONS.md](../macos/EXTENSIONS.md), [windows/FEATURES.md](../windows/FEATURES.md).

Background (read when history or reasons matter, not to get started):
- [SCOPE.md](../SCOPE.md): the landscape, the decisions and why, the architecture, the milestones.
- [ROADMAP.md](../ROADMAP.md): the working plan, phases, and a dated log at the bottom.
- [windows/PARITY.md](../windows/PARITY.md): what is ported from the Mac to Windows.
- [THIRD_PARTY.md](../THIRD_PARTY.md): where borrowed code and data came from, with licences.
- `research/`: the studies behind the decisions (`architecture.md`, `features.md`, `distribution.md`, `raycast-compat.md`, `raycast-manual-gap.md`, `settings-design.md`, `vicinae-bakeoff.md`, and others).
- `spike/`: the measured M0 prototype.

## Starting a session

1. Read this file, then `architecture.md` and `conventions.md`. Skim `known-issues.md` before debugging anything platform-shaped; the answer may be there.
2. Check the tree: `git status` and `git log --oneline -10`. Parallel work often happens in other worktrees; use a worktree or `BUILD_DIR=$PWD/build-lead` for scratch builds.
3. Pick the item in [ROADMAP.md](../ROADMAP.md) (or the user's request) and find the twin on the other platform in `windows/PARITY.md`.
4. Fetch optional data if you need it: `bash scripts/fetch-examples.sh` (reference clones and the simple-icons logos).
5. Build and run:
   - Mac: `INSTALL=1 bash scripts/build-macos.sh` (installs to `~/Applications` and launches). See [docs/install-from-source.md](../docs/install-from-source.md).
   - Windows: `.\windows\build.ps1 -Install`.
   - Scratch build without installing: `BUILD_DIR=$PWD/build-lead bash scripts/build-macos.sh`.
6. Check UI changes offscreen with `BetterPalette --snapshot <dir>` and `--snapshot-settings <dir>`; they need no permissions.

## Definition of done

A change is done when all of these hold, as the repo practises it today:

1. **Tests pass.**
   - Mac: `bash scripts/test.sh` ends with `All checks passed.` Run it only when nobody is using the Mac: its live-speed step sends real key and scroll events on screen ([testing.md](testing.md)).
   - Windows (anything under `windows/` or `core/`): `.\windows\test.ps1`. It needs the PC and runs an on-screen perf step.
   - Changes to the core: `cd core && cargo test --release`.
   - Docs changes: `bash scripts/build-docs.sh` reports that all internal links, anchors and images resolve.
2. **A check exists for the new behaviour:** a named check in `SelfTest*.swift` (Mac) or `SelfTestChecks*.cs` (Windows), or a case in `scripts/test.sh`. Add it where the existing ones for that area live.
3. **The twin is handled:** ported to the other platform, or listed in `windows/PARITY.md` (or noted in ROADMAP) as not yet done.
4. **Notes are updated:**
   - the ROADMAP item is ticked and a dated line is added to its log;
   - `.agent/architecture.md` if files, providers, modes, settings keys or the ABI changed;
   - the user manual in `docs/manual/` for anything a user can see, and `docs/manual/reference/privacy.md` for any network request or stored data;
   - `.agent/known-issues.md` if something surprising broke;
   - `THIRD_PARTY.md` if code or data was borrowed;
   - `VERSION` only for a release ([releasing.md](releasing.md)).
5. **Committed** in small commits with short lowercase messages ([conventions.md](conventions.md#commits-and-branches)). Do not push, merge or touch `main` unless asked.
6. **Installed or the command given:** if you did not install the build yourself, say the exact command (`INSTALL=1 bash scripts/build-macos.sh` or `.\windows\build.ps1 -Install`).
7. **Anything not done is said plainly:** what was not run, what is untested, what is left.
