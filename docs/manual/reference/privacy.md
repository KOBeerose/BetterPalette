---
title: Privacy & Security
order: 2
summary: What BetterPalette stores, what it sends, and which macOS permissions it asks for and why.
---

# Privacy & Security

## The short version

- **No telemetry.** There's no analytics or crash-reporting code.
- **No updater.** You build every version from source.
- **One automatic network request:** the European Central Bank's daily exchange rates, a plain download with nothing sent. Everything else happens only when you ask for it: opening a link, a web search, an AI question, an extension.
- **Your data stays in one folder**, `~/Library/Application Support/BetterPalette/`, readable only by you.

![Settings → Privacy & Permissions](../images/settings/privacy.jpg)

## What goes over the network, and when

| What | When |
|---|---|
| ECB exchange rates | Once a day, cached for offline use |
| Crypto prices (Windows) | Only with Settings → General → Crypto prices in the calculator on (off by default): the euro prices of ten fixed coins from `api.coingecko.com`, at most once an hour, cached |
| Site icons (favicons) | When a URL, bang, quicklink or web-search row is drawn: only from that site itself, and never for private domains |
| Your AI provider | Only when you use AI, and only to the provider you picked. Apple Intelligence and Ollama stay on the Mac |
| Extensions | Whatever an extension does, within its sandbox. The installer's capability summary says whether it uses the network |
| Extension Store | Only while you use it: the listing and search from `backend.raycast.com`, icons from `files.raycast.com`, an extension's source from `api.github.com` and `raw.githubusercontent.com` when you install or update it. Only what you search for is sent; no account, no identifier |
| The pinned Node runtime | Downloaded once, checksum-verified, the first time an extension runs |

## Favicons and private domains

Icons are fetched from the site's own address, never from a third-party icon service. Domains on the private list are never fetched at all. Edit the list in **Settings → Privacy & Permissions → Favicons**:

| Entry | Matches |
|---|---|
| `lyft` | Any host with a `lyft` label: `lyft.net`, `x.lyft.io`… |
| `corp.com` | That domain and its subdomains |
| `!lyft.com` | An exception: `lyft.com` and `www.lyft.com` may be fetched |

## Clipboard History

- Copies marked concealed or transient (what password managers do) are never recorded, and nor are copies from 1Password, Keychain Access, Bitwarden or any app you add.
- Text and images are encrypted at rest with AES-GCM. The database alone reveals only each item's type, source app and time.
- Items older than your retention setting (30 days by default) are removed, except pinned ones.

See [Clipboard History](../core-features/clipboard-history.md).

## Secrets

The clipboard key, your AI API key and MCP servers' environment values are kept in `secrets.json`, owner-only and never backed up. Extension preferences and sign-in tokens are in each extension's own owner-only files.

> **Note:** These live in files rather than the Keychain on purpose. The app is self-signed, and macOS ties Keychain access to the exact binary, so every rebuild would ask again. The trade-off: other processes running as you can read the files, just as they could read your other dotfiles.

## Extensions

Each Raycast extension command runs in its own process, with a cleaned-up environment, under a macOS sandbox profile built from a scan of its source. No extension can read BetterPalette's secrets, the clipboard database, or another extension's preferences, storage or tokens. See [Raycast Extensions](../extensions/extensions.md#the-sandbox).

Script commands and MCP servers are your own code and run as you, unsandboxed.

## Things kept only in memory

- The text recognised in your screenshots (Search Screenshots).
- The decrypted clipboard cache used for searching.

## Permissions

BetterPalette asks for a permission only when you first use the feature that needs it. Everything else works without them; pasting falls back to copying.

| Permission | Used for |
|---|---|
| None | Hotkeys, search, the calculator, Pick Color |
| Accessibility | Pasting into the app you were in, menu-item search, window commands, reading selected text, double-tap to open |
| Input Monitoring | Snippet expansion as you type (never in password fields) |
| Screen Recording | Copy Text and Scan QR Code on a screen area, and Ask AI about the screen |
| Calendars | My Schedule and the next-meeting row |
| Contacts | Search Contacts (read-only) |
| Automation | System commands that go through Finder or System Events, and extensions reading the Finder selection |

**Settings → Privacy & Permissions** shows Accessibility and Input Monitoring with a live status. **Grant** asks macOS, then opens the right pane with a small BetterPalette tile you drag into the list.

## Where everything is

| What | Where |
|---|---|
| Settings | `~/Library/Application Support/BetterPalette/settings.json` |
| Snippets | `snippets.json`, same folder |
| Clipboard history | `clipboard.sqlite`, encrypted |
| Secrets | `secrets.json`, owner-only |
| AI memory | `ai-memory.json`, owner-only, only if you turn memory on |
| Past searches, calculator history | `query-history.json`, `calc-history.json` |
| Script commands | `scripts/` |
| Extensions | `extensions/<name>/` |
| Logs | `~/Library/Logs/BetterPalette/` |

**Settings → Privacy & Permissions → Reveal Data Folder** opens the folder.

Headless test runs (`--selftest`, `--snapshot` and the rest) use their own temporary data folder, so they never read or change your settings, clipboard or secrets.
