# BetterPalette

An open-source, native keyboard launcher for macOS and Windows. One hotkey opens a palette where apps, calculations, your clipboard, snippets, AI and Raycast extensions are a few keystrokes away. A Rust core does the searching; each platform has its own native window (AppKit on the Mac, WPF on Windows).

<p>
  <img src="docs/manual/images/launcher/results.png" alt="The palette searching for Safari" width="49%">
  <img src="docs/manual/images/calculator/currency.png" alt="A currency answer card" width="49%">
</p>
<p>
  <img src="docs/manual/images/clipboard-history/history.png" alt="Clipboard history with a preview" width="49%">
  <img src="docs/manual/images/emoji-and-icons/emoji-grid.png" alt="The emoji grid" width="49%">
</p>

## What it does

- **Search everything from one box.** Apps, System Settings panes and options, files, bangs (`!yt lofi`), URLs, quicklinks and commands. Ranking learns what you pick.
- **Answers as you type.** Calculator, units, currency, dates and workdays, time zones, colours, translation.
- **Clipboard history,** encrypted on disk, with image text, filters and rich paste. Password managers are skipped.
- **Snippets and quicklinks,** with placeholders, arguments and import from Raycast, Alfred and others.
- **AI,** with the provider you choose (Apple Intelligence, Ollama, OpenAI-compatible or Anthropic), saved chats, agents, skills and MCP servers.
- **Raycast extensions,** built from source at a pinned commit and run in a sandbox.
- **Script commands, window commands, system commands,** emoji and brand icons, screenshots searchable by their text.
- **Private by default.** No telemetry and no updater. The few automatic network requests are listed in the [privacy page](docs/manual/reference/privacy.md).

## Install

On a Mac (Apple silicon, macOS 14 or later):

```bash
curl -fsSL https://betterpalette.kobeerose.workers.dev/install.sh | bash
```

On Windows 10 or 11, in PowerShell:

```powershell
irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex
```

Both download the current build, check its sha256, install it and start it. The Mac hotkey is Control-Option-Space; on Windows it is Ctrl+Space. Downloads and the live demo are on the site: https://betterpalette.kobeerose.workers.dev

If you would rather not run a downloaded build, build it yourself: [docs/install-from-source.md](docs/install-from-source.md) has numbered steps for both platforms.

## Build from source

Mac (Xcode Command Line Tools and Rust):

```bash
INSTALL=1 bash scripts/build-macos.sh    # build, sign, install to ~/Applications, launch
```

Windows (Rust MSVC toolchain, Visual Studio Build Tools C++ workload, .NET 10 SDK):

```powershell
.\windows\build.ps1 -Install             # build, install to %LOCALAPPDATA%\Programs\BetterPalette, start
```

Tests: `bash scripts/test.sh` on the Mac (do not use the Mac while it runs: it sends real key events on screen) and `.\windows\test.ps1` on Windows. See [.agent/testing.md](.agent/testing.md).

## Documentation

- **User manual:** [docs/manual/](docs/manual/index.md), also on the site under `/manual/`. Build it locally with `bash scripts/build-docs.sh`, then open `docs/site/index.html`.
- **Features and keys:** [macos/FEATURES.md](macos/FEATURES.md) and [windows/FEATURES.md](windows/FEATURES.md).
- **Plan and decisions:** [SCOPE.md](SCOPE.md) and [ROADMAP.md](ROADMAP.md).

## Contributing

Start with [.agent/README.md](.agent/README.md). It covers the architecture, conventions, testing, known issues and releasing, for people and for coding agents. [CLAUDE.md](CLAUDE.md) is the short entry point for agents.

## Licence

GPL-3.0-or-later. See [LICENSE](LICENSE) and [NOTICE](NOTICE). Code and data borrowed from other projects, with their licences, are listed in [THIRD_PARTY.md](THIRD_PARTY.md).
