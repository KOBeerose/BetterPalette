# scripts/: build, test, release and site scripts

Run from the repo root. Bash scripts need macOS, Linux or Git Bash.

| Script | What it does |
|---|---|
| `build-macos.sh` | Builds `BetterPalette.app` (Rust core, Swift shell, bundled data) into `build/`; `INSTALL=1` also installs to `~/Applications` and launches |
| `test.sh` | The Mac release suite: core tests, build, self-test, AI mocks, extensions, sandbox, speed, snapshots, memory. Its live-speed step sends real input on screen: do not run it while someone uses the Mac |
| `release.sh` | Runs `test.sh`, bumps `VERSION`, commits, tags, **pushes**, installs the build |
| `release-macos.sh` | Packages the Mac zip and `release/latest-mac.json` from `VERSION` (the Mac twin of `windows/release.ps1`); refuses a published version |
| `publish-release.sh` | Uploads a built release (`windows` or `mac`) to the site's R2 bucket: zip first, manifest last |
| `build-docs.sh` | Builds `docs/manual/` into `docs/site/` and checks links, anchors and images |
| `build-site.sh` | Builds the landing page and the manual into `site/dist/` |
| `deploy-site.sh` | Builds and deploys the site to Cloudflare; `login` once per machine, `--dry-run` to check |
| `lib-wrangler.sh` | Sourced by the deploy and publish scripts: runs the pinned wrangler from `site/` |
| `install-extension.sh` | Builds a Raycast extension from pinned source and installs it (pinned Node and esbuild, `npm ci --ignore-scripts`, capability scan) |
| `extension-scan.py` | The static capability scan used by the installer |
| `esbuild-pin/` | The pinned esbuild's `package.json` and lockfile for the installer |
| `fetch-examples.sh` | Shallow-clones the reference projects in `examples.txt` into `.examples/` (gitignored) and the simple-icons logos the build packs |
| `examples.txt` | The list of reference projects, with a note on why each is there |
| `make-icon.swift` | Renders `macos/AppIcon.icns` |
| `cleanup-vicinae-bakeoff.sh` | Undoes the Vicinae bake-off (`research/vicinae-bakeoff.md`): quits it and trashes what it created |
| `fixtures/` | Mock servers (AI, MCP, store, proxy, crypto) and a Windows-written settings file, used by the tests |

The Windows scripts are in `windows/`: `build.ps1`, `test.ps1`, `release.ps1`, `install-extension.ps1`.

Depth: [.agent/testing.md](../.agent/testing.md), [.agent/releasing.md](../.agent/releasing.md), [docs/install-from-source.md](../docs/install-from-source.md).
