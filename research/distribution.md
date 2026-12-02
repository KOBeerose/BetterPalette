# Can BetterPalette go to ~4,000 people? (2026-10-02)

BetterPalette started as a build-from-source tool for one person. This note covers what it would take to hand it to a company (about 4,000 Macs): where it stands on size and speed, what's missing, and the decisions that are yours to make.

## Where it stands

### Size

| | Before (2026-10-01) | Now |
|---|---|---|
| App bundle | 25 MB | **11 MB** |
| Binary | 8.2 MB (symbols in) | 4.2 MB (dead-stripped and stripped; the dSYM stays next to the build for crash reports) |
| Brand logos | 15 MB (3,464 files, each using a 4 KB block) | 4.8 MB (one memory-mapped pack) |
| Bang database | 1.2 MB | 1.2 MB |
| Node runtime for Raycast extensions | 123 MB, downloaded from nodejs.org on first use | the same |

For comparison, Wox (installed here) is 51 MB. Zipped, the app is 4.8 MB.

### Speed (this Mac, `scripts/test.sh`)

- **Idle memory:** 39 MB, within the ≤ 40 MB budget (42 MB before Brand Icons loaded lazily).
- **Hotkey to first frame:** main-thread work for opening the palette is 2–5 ms, and the frame lands in 7–23 ms.
- **Interaction:** with real key and trackpad events through the on-screen palette (`--perf-live`), every frame's main-thread work is under 25 ms and p95 under 10 ms. That holds for typing, held arrows and scrolling in Brand Icons, emoji, clipboard and svgl. `test.sh` fails otherwise.
- **Keystroke work:** p95 1.2 ms in search.

## What a rollout needs

| # | Need | Today | Work |
|---|---|---|---|
| 1 | **Signing and notarization.** Gatekeeper blocks anything else on other people's Macs | Signed with a local, self-made identity ("KobeTools Dev") | A Developer ID certificate (a company Apple team), hardened runtime, notarization with `notarytool`, a stapled DMG or PKG. About a day. The Node runtime it downloads must be allowed under hardened runtime: `com.apple.security.cs.allow-jit` for node, or ship node inside the app, signed |
| 2 | **Distribution** | `git clone` and build | A PKG for the MDM (Jamf, Kandji or whatever IT uses) and Self Service. No code change |
| 3 | **Updates** | None. CLAUDE.md and SCOPE: "no updater" | **Your decision.** Option A: the MDM pushes new versions and the app has no updater; this keeps the rule and is how IT usually works. Option B: Sparkle, a third-party framework that would need asking per CLAUDE.md; it checks a signed appcast on an internal URL. **Recommendation: A**, plus an About page showing the version and where releases come from |
| 4 | **Managed settings** | ✅ Done 2026-10-02 (ROADMAP 5.4). A configuration profile for `dev.kobetools.betterpalette` sets 13 keys: AI on/off, allowed and forced provider, endpoint and model, clipboard on/off, retention cap and ignored apps, extensions on/off, the extension allow-list, a required sandbox, and MCP on/off with allowed servers. Sample in `docs/managed/BetterPalette.mobileconfig`; manual: Reference → Managed Settings | IT fills in the sample and uploads it to the MDM. The profile is read at launch, so changing it means relaunching the app |
| 5 | **Extension policy** | Any extension can be built from source by the user, sandboxed per capability | A curated allow-list (ROADMAP 5.4 and 5.13); Security will want to review which extensions may run third-party Node code |
| 6 | **Corporate network** | ✅ Done 2026-10-02 (ROADMAP 5.23). Extensions' Node gets the system proxy (static or PAC) as `HTTPS_PROXY`/`HTTP_PROXY`/`NO_PROXY` with `NODE_USE_ENV_PROXY=1`, and the admin/user trusted roots (MDM-installed included) through `NODE_EXTRA_CA_CERTS` | Not covered: proxy credentials, SOCKS, WPAD and CIDR bypass entries. Check with IT that the proxy authenticates by device or Kerberos |
| 7 | **Intel Macs** | arm64 only | A universal binary, plus a second pinned Node archive (darwin-x64). Only if IT still has Intel machines |
| 8 | **Crash reports and feedback** | Nothing, by design (no telemetry) | No telemetry is still the right default. Add a "Send Feedback…" command that opens a pre-filled email or ticket with an optional, user-reviewed diagnostics bundle: version, macOS, the last crash log from `~/Library/Logs/DiagnosticReports`, and `extensions.log` |
| 9 | **Privacy review** | Clipboard encrypted at rest, secrets in a 0600 file, favicons only from the site's own origin, no telemetry | A one-page data-flow document for Security: what is stored where, what goes over the network (AI providers you configure, the ECB currency feed, extension traffic, nodejs.org once) |
| 10 | **First-run permissions** | Onboarding asks for Accessibility; others only when used | Fine as is. The MDM can pre-approve Accessibility with a PPPC profile for the signed bundle id, which removes the biggest support question |
| 11 | **Support load** | One user | The manual (`docs/site`) can be hosted on an internal page; the Troubleshooting page covers permissions, hotkey clashes and extensions |
| 12 | **Licence** | GPL-3.0-or-later, GPL code reused (Vicinae runtime, others in `THIRD_PARTY.md`); written when the repo was still private, and now settled by opening the source | **Was a blocker for distribution.** Handing the app to 4,000 people is distribution, and GPL-3.0 then requires offering the source of the whole work under the GPL. Either replace the GPL pieces (the Vicinae extension runtime is the big one) or accept GPL for the app. Talk to Legal before anything else |
| 13 | **Windows** | Compiles, never run | Run it on a PC first (`windows/README.md`) |

## Suggested order

1. Legal answer on the GPL pieces (#12). Everything else is wasted if this blocks.
2. Developer ID signing, notarization and a PKG (#1, #2), with updates through the MDM (#3, option A).
3. Managed settings, extension allow-list and corporate network (#4–#6), which IT and Security will ask for.
4. Send Feedback and the data-flow document (#8, #9).
5. A pilot with 20–50 people, then widen.
