# launcher-scope

Scoping a native, fast, private, cross-platform (macOS + Windows) keyboard launcher, and deciding whether to fork one or build one.

- **[SCOPE.md](SCOPE.md)**: the answer. Landscape, decision, architecture, Raycast compatibility, features, phases, risks.
- `research/`
  - `github-stats-2026-09-30.tsv`: activity numbers for 27 projects.
  - `features.md`: feature matrix, maturity, your 17 needs scored per launcher, and features worth borrowing.
  - `architecture.md`: codebase survey with file:line references, options A–F scored, the recommended layout, and OS APIs per feature.
  - `raycast-compat.md`: how Raycast extensions work, existing compatibility layers, measured API usage, legal and security.
- `spike/`: the M0 macOS prototype, a Rust core with an AppKit shell, plus measured results.

Everything here is local; nothing has been published.
