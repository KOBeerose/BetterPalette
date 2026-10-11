---
title: Managed Settings (IT)
order: 2.5
summary: Lock AI, clipboard, extension and MCP settings for a company rollout with a configuration profile, and how extensions get through a corporate proxy.
---

# Managed Settings (IT)

For IT teams rolling BetterPalette out with an MDM such as Jamf, Kandji or Intune. A configuration profile can turn features off, lock a choice, or narrow what people may pick. The people using the Mac don't need to do anything.

## How it works

- The profile sets keys in the preference domain **`dev.kobetools.betterpalette`**, the app's bundle id. macOS puts them in `/Library/Managed Preferences/`.
- BetterPalette reads the managed keys **at launch**. After installing or changing a profile, quit and reopen BetterPalette, or log out and back in.
- Managed values are applied on top of the person's own settings. They're never written to `settings.json`, so removing the profile brings back what the person had chosen.
- Locked controls in Settings are greyed out with a "Managed by your organization" note. **Settings → About** lists what the profile sets.
- Each rule is also checked where the feature runs: when an AI request is sent, a copy is recorded, history is cleaned up, an extension starts or is installed, and an MCP server starts. A value changed some other way still can't get round it.
- Only keys macOS reports as managed count. Running `defaults write dev.kobetools.betterpalette …` yourself changes nothing.

## Keys

| Key | Type | Effect |
|---|---|---|
| `AIEnabled` | Boolean | `false` turns AI off everywhere: Ask AI, AI commands, agents, translation fallback, AI emoji, and `AI.ask` in extensions. The provider shows as Off and is locked. |
| `AIAllowedProviders` | Array of strings | The providers people may choose: `apple`, `ollama`, `openai`, `anthropic`. Others are hidden from the picker and refused at request time. If someone's current provider isn't allowed, the first one in this list is used. |
| `AIProvider` | String | Forces one provider, using the same names. It's locked, and it's ignored if `AIAllowedProviders` doesn't include it. |
| `AIBaseURL` | String | Forces the endpoint, for example an internal AI gateway. It's locked and used for every request. |
| `AIModel` | String | Forces the model, including for agents that name their own. It's locked. |
| `ClipboardHistoryEnabled` | Boolean | `false` stops recording and locks it off. `true` locks it on. |
| `ClipboardMaxDays` | Integer ≥ 1 | Unpinned clipboard items are deleted after this many days at most, checked every hour. People can choose fewer days but not more. |
| `ClipboardIgnoredApps` | Array of bundle ids | Never recorded, on top of the person's own list. People can't remove these. |
| `ExtensionsEnabled` | Boolean | `false` stops every Raycast extension from running or being installed. |
| `ExtensionAllowList` | Array of strings | Extension names, the folder name under `extensions/`, such as `svgl` or `github`. Only these run and install. The others drop out of search, refuse to start with an explanation, and say why in Settings → Raycast Extensions. |
| `ExtensionSandboxRequired` | Boolean | `true` keeps the per-extension macOS sandbox on and locks the switch. |
| `MCPEnabled` | Boolean | `false` stops every MCP server. Ask AI still works, without tools. |
| `AllowedMCPServers` | Array of strings | Command lines MCP servers may run: the command and its arguments joined by spaces, such as `npx -y @modelcontextprotocol/server-github`. A trailing `*` matches anything after it, so `npx -y @yourcompany/*` allows one package scope. A remote server is matched by its URL (`https://mcp.yourcompany.com/*`). Servers that aren't listed never start or connect, and can't be signed in to. |

Unknown keys are ignored and logged to Console.

## Deploying

A sample profile with placeholder values is in the repository at **`docs/managed/BetterPalette.mobileconfig`**.

1. Copy it and edit the values. Delete any key you don't want to manage: a missing key leaves that setting to the person.
2. Replace the two `PayloadUUID` placeholders with fresh UUIDs (`uuidgen`), and set `PayloadOrganization`.
3. Upload it to your MDM as a custom configuration profile, scoped to the computers or users that should get it.

**Jamf Pro and Kandji** can also take just the preference keys. In Jamf, go to *Configuration Profiles → Application & Custom Settings → Upload*, with preference domain `dev.kobetools.betterpalette`. In Kandji, use a *Custom Profile*. Paste the `<dict>` inside the sample's `mcx_preference_settings`, the part with the keys.

To check on a Mac:

```sh
# What macOS has for the domain (managed keys included)
defaults read /Library/Managed\ Preferences/dev.kobetools.betterpalette
# What BetterPalette applied, at launch
log show --last 5m --predicate 'process == "BetterPalette"' | grep "managed settings"
```

The installer, `scripts/install-extension.sh`, reads the same managed keys and refuses blocked extensions before it builds anything.

## Windows

The same 13 keys are Windows policies under `HKLM\SOFTWARE\Policies\KobeTools\BetterPalette` (computer) and `HKCU\SOFTWARE\Policies\KobeTools\BetterPalette` (user); where both set a key, the computer's value wins. The Administrative Template for Group Policy and Intune is in the repository at **`docs/managed/BetterPalette.admx`**, with **`docs/managed/en-US/BetterPalette.adml`**:

1. Copy the `.admx` to `C:\Windows\PolicyDefinitions` (or your domain's Central Store) and the `.adml` to its `en-US` folder. In Intune, import both under *Devices → Configuration → Import ADMX*.
2. The policies are under *Administrative Templates → BetterPalette* (AI, Clipboard history, Raycast extensions, MCP servers), for computers and for users.

Booleans are `REG_DWORD` 1 or 0, `ClipboardMaxDays` a `REG_DWORD`, strings `REG_SZ`. Lists are a subkey of the same name with one value per entry, which is what the template writes; a `REG_MULTI_SZ` or a comma-separated string works too. `ClipboardIgnoredApps` holds process names on Windows (`VpnClient`), and bundle ids in the same list are ignored there. `AIAllowedProviders` and `AIProvider` also take `claude-code` and `codex` on Windows (your own subscription, through the CLI); a forced `AIBaseURL` rules both out, since they can't be sent to your endpoint, and `AIModel` is passed to them as their model. As on the Mac, values are read at launch, never written to `settings.json`, and locked controls say "Managed by your organization".

### Windows-only keys

Three more policies are in the same template, under AI. The Mac doesn't read them yet.

- **`AIMemory`** (`REG_DWORD`): `0` turns AI memory off and locks the switch, so nothing is remembered or sent from `ai-memory.json`; `1` keeps it on and locked.
- **`AIProviders`** (a list, one JSON object per entry, or a `REG_SZ` with a JSON array): AI providers your organization supplies, each `{"name": "Work", "provider": "openai", "baseURL": "https://llm.example.com/v1", "models": ["model-a"]}`, where `provider` is `ollama`, `openai` (any OpenAI-compatible endpoint) or `anthropic`. They show in Settings → AI → Other providers, read-only, and their models join the model picker (`model-a@Work`) even while `AIProvider` or `AIBaseURL` locks the main provider. A person's own provider with the same name is set aside while the policy is in force. They're never written to `settings.json`.
- **`AIAPIKey`** (`REG_SZ`): the key for those providers, and for the main provider when `AIProvider` or `AIBaseURL` is set. It's only used to send requests: never shown, logged, written to `settings.json` or put in a diagnostics bundle. Without it, people save a key for each provider themselves, sealed in `secrets.dat`. Anyone who can read the policy's registry key can read this value, so prefer a key made for BetterPalette, or leave it unset.

## Corporate proxy and certificates for extensions

Extensions run on their own copy of Node, which normally ignores macOS's proxy settings and keychain. BetterPalette passes these to it, so extensions work behind a company proxy or a TLS-inspecting gateway:

- **Proxy:** the HTTP and HTTPS proxies from *System Settings → Network → Details → Proxies* become `HTTPS_PROXY` and `HTTP_PROXY`. With a PAC file (*Automatic proxy configuration*), the proxy it chooses for a public HTTPS address is used. Bypass entries become `NO_PROXY`, together with `localhost`, so local servers and Ollama stay direct. `NODE_USE_ENV_PROXY=1` makes Node's `fetch` and `http`/`https` use the proxy.
- **Certificates:** root certificates trusted in the admin and user trust settings, which is where MDM-installed and IT-added roots live, are written to `~/Library/Application Support/BetterPalette/extra-ca-certs.pem` and passed as `NODE_EXTRA_CA_CERTS`. Apple's built-in roots aren't copied; Node already has the public ones. Certificates trusted only for code signing or mail are left out. The sandbox lets extensions read this file.

These are collected off the main thread when BetterPalette starts and refreshed every five minutes when an extension starts. The file is only rewritten when it changes. `~/Library/Logs/BetterPalette/extensions.log` records what was passed.

**Limits:** proxy usernames and passwords aren't passed; use a proxy that authenticates by device or by Kerberos. SOCKS proxies aren't supported by Node. Address ranges such as `10.0.0.0/8` in the bypass list and "Exclude simple hostnames" have no `NO_PROXY` equivalent. With a PAC file, one proxy is used for every host not on the bypass list, rather than a choice per address. Automatic proxy discovery (WPAD) isn't read. Changes to the managed profile need a relaunch.

### On Windows

The same, from Windows' own settings:

- **Proxy:** the proxy in *Settings → Network & internet → Proxy* (the per-user settings Group Policy and Intune set), or else the machine's WinHTTP proxy (`netsh winhttp set proxy`). A manual proxy is used as it is, `http=…;https=…` lists included; with a setup script or *Automatically detect settings* (WPAD), Windows is asked which proxy it picks for a public HTTPS address, and that one is used. The bypass list's host names and `*.domain` entries become `NO_PROXY`, with `localhost`. The same variables go to the extension builds the Store runs (npm).
- **Certificates:** root certificates from the Group Policy and Enterprise root stores of the computer and the user, and those added to the computer's or user's own Trusted Root store (Intune's trusted-certificate profiles, `certutil -addstore Root`), CAs valid now and usable for TLS, are written to `%LOCALAPPDATA%\BetterPalette\network\extra-ca-certs.pem` and passed as `NODE_EXTRA_CA_CERTS`. Windows' automatically updated public roots aren't copied. The extension sandbox may read that folder.

They're read when an extension starts, never at launch, refreshed in the background every five minutes, and recorded in `%LOCALAPPDATA%\BetterPalette\Logs\extensions.log`. Proxy credentials and SOCKS aren't passed; `<local>` and address wildcards (`10.*`) in the bypass list have no `NO_PROXY` equivalent.
