# BetterPalette

An open-source, native keyboard launcher for macOS and Windows. One hotkey opens a palette where apps, calculations, your clipboard, snippets, AI and Raycast extensions are a few keystrokes away. A Rust core does the searching; each platform has its own native window (AppKit on the Mac, WPF on Windows).

## A quick tour

<table>
  <tr>
    <td width="50%" valign="top">
      <b>Search everything</b><br>
      Type a few letters: apps, settings, files and commands come up together, ranked by what you pick most.<br><br>
      <img src="docs/manual/images/launcher/results.png" alt="Typing saf finds Safari">
    </td>
    <td width="50%" valign="top">
      <b>Actions on any result</b><br>
      ⌘K opens every action for the selected row: show in Finder, copy the path, quit after a while unused, uninstall.<br><br>
      <img src="docs/manual/images/launcher/action-panel.png" alt="The action panel for Safari">
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <b>Answers as you type</b><br>
      Sums, units, dates, time zones and currencies are worked out in the box. ↵ copies the answer.<br><br>
      <img src="docs/manual/images/calculator/currency.png" alt="100 USD converted to Canadian dollars">
    </td>
    <td width="50%" valign="top">
      <b>Bangs</b><br>
      Start with a bang to search a site directly: <code>!yt lofi</code> opens YouTube's results. Thousands are built in.<br><br>
      <img src="docs/manual/images/search/bang.png" alt="The !yt bang searching YouTube">
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <b>Clipboard history</b><br>
      Everything you copy, searchable and filterable by text, links, images, files and colours, with a preview. Encrypted on disk.<br><br>
      <img src="docs/manual/images/clipboard-history/history.png" alt="Clipboard history with an image preview">
    </td>
    <td width="50%" valign="top">
      <b>Raycast extensions</b><br>
      Install extensions from Raycast's store and use them in the palette, with their own actions. They run in a sandbox.<br><br>
      <img src="docs/manual/images/extensions/actions.png" alt="An SVG logos extension and its actions">
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <b>Switch windows</b><br>
      Every open window across your Spaces, including minimised and hidden ones. Type to narrow, ↵ to jump to it.<br><br>
      <img src="docs/manual/images/mac-tools/switch-windows.png" alt="The window switcher">
    </td>
    <td width="50%" valign="top">
      <b>Emoji and icons</b><br>
      Search emoji by name and paste them where you were typing. Brand logos work the same way.<br><br>
      <img src="docs/manual/images/emoji-and-icons/emoji-grid.png" alt="The emoji grid">
    </td>
  </tr>
</table>

The [user manual](docs/manual/index.md) covers every feature.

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
