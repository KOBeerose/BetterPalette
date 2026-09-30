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
| Planned (M3): extension runtime | vicinaehq/vicinae `src/typescript` (`v0.29.0`) | `c3415a3` | GPL-3.0 (private use) | Not yet vendored |
