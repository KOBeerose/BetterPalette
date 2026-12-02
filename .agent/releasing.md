# Releasing

How a version gets from the repo to the site's download links. All of it is in `scripts/` and `windows/`; read them before running anything, because some of these publish.

## One version for both apps

The `VERSION` file at the repo root holds one `major.minor.patch` number. `scripts/build-macos.sh` writes it into `Info.plist`, `windows/BetterPalette.Windows.csproj` reads it, and both release scripts name their zips with it. Bump it once per release.

**A published version is never replaced.** A cached copy, or a download checked against the old sha256, would no longer match. `windows/release.ps1` and `scripts/release-macos.sh` refuse a version the site already serves (they request `/download/<version>` and stop on a 200). If you need to change a release, bump `VERSION` and publish the next number.

## Steps

1. Run the gate on the platform (`bash scripts/test.sh` on the Mac, `.\windows\test.ps1` on the PC).
2. Bump `VERSION`, commit it.
   - `bash scripts/release.sh [patch|minor|major]` does the Mac's version of this: it refuses a dirty tree, runs `scripts/test.sh`, bumps `VERSION`, commits `release <version>`, tags `v<version>`, **pushes the branch and tags**, and installs the tested build. Do not run it unless you mean to push.
3. Build the zip and manifest:
   - Mac: `bash scripts/release-macos.sh` (add `--skip-build` to package `build/BetterPalette.app` as it is). Writes `release/BetterPalette-<version>-mac.zip` (made with `ditto`, which keeps symlinks, attributes and the signature) and `release/latest-mac.json`.
   - Windows, on the PC: `powershell -File windows\release.ps1` (add `-SkipBuild` to package `windows\dist`). Writes `release\BetterPalette-<version>-win-x64.zip` and `release\latest.json`. The build is framework-dependent: `install.ps1` installs the .NET 10 Desktop Runtime if a PC lacks it.
   - The manifest is `{ version, file, size, sha256, published }`.
4. Publish: `bash scripts/publish-release.sh mac` or `bash scripts/publish-release.sh windows`. It uploads the zip to the R2 bucket `betterpalette-downloads` first and the manifest last, so `/download` never names a file that is not there. The bucket is created the first time. **No site deploy is needed** for a release: the Worker reads the manifest.
5. Check: `curl -fsSL https://betterpalette.kobeerose.workers.dev/download/mac/latest.json` (or `/download/latest.json` for Windows) shows the new version, and the install command (below) installs it.

`release/` is gitignored.

## Signing

The Mac build is signed with the keychain's "KobeTools Dev" identity when it exists, else ad hoc. Installed with `curl | bash`, the app has no quarantine flag, so Gatekeeper does not stop it; a self-signed or ad-hoc signature does mean macOS asks for Accessibility again after an update on another Mac. There is no Developer ID or notarisation yet (research/distribution.md lists what that would take). The Windows build is unsigned, so SmartScreen may warn.

## The site and the Worker

- `site/landing/` is the static landing page (with a live, typeable palette), `site/landing/install.sh` and `install.ps1` are served as text at `/install.sh` and `/install.ps1`, and the user manual is built into `/manual/`.
- `site/src/index.js` is a Cloudflare Worker. It serves `/download`, `/download/mac`, `/download/latest.json`, `/download/mac/latest.json` and `/download/<version>` by streaming the zips out of R2 (a static asset is limited to 25 MiB). `site/wrangler.jsonc` binds the bucket as `DOWNLOADS` and lists the paths the Worker handles first.
- `bash scripts/build-site.sh` builds the landing page and the manual (`scripts/build-docs.sh`) into `site/dist/`. `bash scripts/deploy-site.sh` builds and deploys to Cloudflare; `--dry-run` builds and checks without uploading.
- **Cloudflare login:** once per machine, `bash scripts/deploy-site.sh login` (it runs `wrangler login`). `scripts/lib-wrangler.sh` runs the wrangler pinned in `site/package-lock.json`, installed with `--ignore-scripts`; it needs Node 22 or later and falls back to the Node the extension installer pins.
- The site sets no cookies, has no analytics and a CSP that keeps every request on its own origin (`site/landing/_headers`).
- The public address is `https://betterpalette.kobeerose.workers.dev`.

## What users run

- Mac: `curl -fsSL https://betterpalette.kobeerose.workers.dev/install.sh | bash` (Apple silicon, macOS 14+; installs to `~/Applications`, checks the sha256, quits a running copy first).
- Windows: `irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex` (installs the .NET 10 Desktop Runtime with winget if needed, installs to `%LOCALAPPDATA%\Programs\BetterPalette` with a Start menu shortcut). To remove it: `$env:BP_UNINSTALL = 1; irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex`.
- Building from source instead: [docs/install-from-source.md](../docs/install-from-source.md).
- Environment overrides for testing the installers: `BP_DOWNLOAD_BASE`, `BP_INSTALL_DIR`, `BP_NO_LAUNCH`, `BP_NO_SHORTCUT` (Windows), and for `release-macos.sh`/`release.ps1` the site address `BP_SITE` / `-Site`.
