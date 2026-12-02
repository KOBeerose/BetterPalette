---
title: Privacy & Security
order: 2
summary: What BetterPalette stores, what it sends, and which macOS permissions it asks for and why.
---

# Privacy & Security

## The short version

- **No telemetry.** There's no analytics or crash-reporting code.
- **No updater.** You build every version from source.
- **A few automatic network requests,** all listed below: exchange rates, site icons, and a handful of small icon downloads. None carries an identifier, an account or your data. Everything else happens only when you ask for it: opening a link, a web search, an AI question, an extension.
- **Your data stays in one folder**, `~/Library/Application Support/BetterPalette/`, readable only by you.

![Settings → Privacy & Permissions](../images/settings/privacy.jpg)

## What goes over the network, and when

**On its own, without you asking:**

| What | When |
|---|---|
| ECB exchange rates (`ecb.europa.eu`) | At launch, and again when the cached rates are more than 6 hours old. A plain GET with nothing sent; cached for offline use |
| Site icons (favicons) | When a URL, quicklink, bang, web-search or copied-link row is shown: fetched from that site itself (`/favicon.ico`, then `apple-touch-icon`; on Windows also the site's home page, to find its icon link). No cookies, never for private domains. The site sees your IP address, as with any page you open |
| The Raycast icon (`raycast.com`) | In the welcome tour and in the Import list, when Raycast isn't installed on the Mac |
| Script command icons | When a script's `@raycast.icon` header names a URL: fetched once per row |
| Images an extension shows | From the URLs the extension uses, when its view is drawn |
| Stock quotes (Windows only) | On by default. A search such as `$NVDA` or `nvidia stock` asks Yahoo Finance (`query1.finance.yahoo.com`) for what you typed. Turn it off in Settings → General → Stock quotes |
| Crypto prices (Windows only) | Off by default. With Settings → General → Crypto prices in the calculator on: the euro prices of ten fixed coins from `api.coingecko.com`, at most once an hour, cached |

**Only when you use the feature:**

| What | When |
|---|---|
| The rebang search | A search through the ReBang engine, if you chose it, goes to `bang.kobeerose.workers.dev` with what you typed |
| Your AI provider | Only when you use AI, and only to the provider you picked. Apple Intelligence and Ollama stay on the Mac |
| MCP servers | Remote ones, to the address you gave them |
| Extensions | Whatever an extension does. The sandbox does not restrict network access, and the "network" entry in the capability summary is a label from a scan of the source, not a limit. Read the summary before you run an extension |
| Extension Store | Only while you use it: the listing and search from `backend.raycast.com`, icons from `files.raycast.com`, an extension's source from `api.github.com` and `raw.githubusercontent.com` when you install or update it. Only what you search for is sent; no account, no identifier |
| The pinned Node runtime | Downloaded once from `nodejs.org`, checksum-verified, the first time an extension runs or is installed |

## Favicons and private domains

Icons are fetched from the site's own address, never from a third-party icon service. Domains on the private list are never fetched at all. Edit the list in **Settings → Privacy & Permissions → Favicons**:

| Entry | Matches |
|---|---|
| `acme` | Any host with a `acme` label: `acme.example.net`, `x.acme.example.org`… |
| `corp.com` | That domain and its subdomains |
| `!acme.example.com` | An exception: `acme.example.com` and `www.acme.example.com` may be fetched |

## Clipboard History

- Copies marked concealed or transient (what password managers do) are never recorded, and nor are copies from 1Password, Keychain Access, Bitwarden or any app you add.
- Text and images are encrypted at rest with AES-GCM. The database alone reveals only each item's type, source app and time.
- Items older than your retention setting (30 days by default) are removed, except pinned ones.

See [Clipboard History](../core-features/clipboard-history.md).

## Secrets

The clipboard key, your AI API key and MCP servers' environment values are kept in `secrets.json`, owner-only and never backed up. Extension preferences and sign-in tokens are in each extension's own owner-only files.

> **Note:** These live in files rather than the Keychain on purpose. The app is self-signed, and macOS ties Keychain access to the exact binary, so every rebuild would ask again. The trade-off: other processes running as you can read the files, just as they could read your other dotfiles.

## Extensions

Each Raycast extension command runs in its own process, with a cleaned-up environment, under a macOS sandbox profile built from a scan of its source. The profile limits files and the home folder; it does not limit the network. No extension can read BetterPalette's secrets, the clipboard database, or another extension's preferences, storage or tokens. See [Raycast Extensions](../extensions/extensions.md#the-sandbox).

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
