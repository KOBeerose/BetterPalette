#!/bin/bash
# Installs BetterPalette on a Mac, or updates it. In Terminal:
#
#   curl -fsSL https://betterpalette.kobeerose.workers.dev/install.sh | bash
#
# Downloads the current build, checks it against the sha256 the site publishes, puts BetterPalette.app in
# ~/Applications and opens it. Apple silicon, macOS 14 or later. Run it again to update: the running copy
# quits first, your settings stay. Modelled on DualWhisper's install-mac.sh.
#
# Everything is inside `main`, called on the last line: a download cut short runs nothing.
set -euo pipefail

main() {
  local base="${BP_DOWNLOAD_BASE:-https://betterpalette.kobeerose.workers.dev/download/mac}"
  local dest="${BP_INSTALL_DIR:-$HOME/Applications}"
  local app_id="dev.kobetools.betterpalette"

  say() { printf '%s\n' "$*"; }
  fail() {
    printf 'BetterPalette was not installed: %s\n' "$*" >&2
    exit 1
  }

  [ "$(uname -s)" = Darwin ] ||
    fail "this is the Mac installer. On Windows, in PowerShell: irm https://betterpalette.kobeerose.workers.dev/install.ps1 | iex"
  # hw.optional.arm64, not `uname -m`: a Terminal running under Rosetta says x86_64.
  [ "$(sysctl -n hw.optional.arm64 2>/dev/null || echo 0)" = 1 ] ||
    fail "it needs a Mac with Apple silicon (M1 or later)."
  local major
  major="$(sw_vers -productVersion | cut -d. -f1)"
  [ "$major" -ge 14 ] || fail "it needs macOS 14 or later; this Mac has $(sw_vers -productVersion)."

  local tmp
  tmp="$(mktemp -d)"
  trap 'rm -rf "'"$tmp"'"' EXIT

  curl -fsSL "$base/latest.json" -o "$tmp/latest.json" || fail "could not reach $base (is there a Mac release yet?)."
  local version sha
  version="$(plutil -extract version raw -o - "$tmp/latest.json")"
  sha="$(plutil -extract sha256 raw -o - "$tmp/latest.json")"

  say "Downloading BetterPalette $version..."
  curl -fL --progress-bar "$base/$version" -o "$tmp/BetterPalette.zip" || fail "the download failed."
  [ "$(shasum -a 256 "$tmp/BetterPalette.zip" | cut -d' ' -f1)" = "$sha" ] ||
    fail "the download does not match its published checksum. Try again."

  mkdir "$tmp/app"
  ditto -x -k "$tmp/BetterPalette.zip" "$tmp/app" || fail "the download would not unzip."
  [ -d "$tmp/app/BetterPalette.app" ] || fail "the download has no BetterPalette.app."

  mkdir -p "$dest"
  local app="$dest/BetterPalette.app"

  # An update: quit the copy being replaced, the way its own Quit does.
  if pgrep -f "$app/Contents/MacOS/BetterPalette" >/dev/null; then
    say "Quitting the running BetterPalette..."
    osascript -e "tell application id \"$app_id\" to quit" >/dev/null 2>&1 || pkill -f "$app/Contents/MacOS/BetterPalette" || true
    for _ in $(seq 1 20); do
      pgrep -f "$app/Contents/MacOS/BetterPalette" >/dev/null || break
      sleep 0.5
    done
  fi

  rm -rf "$app"
  ditto "$tmp/app/BetterPalette.app" "$app"
  say "Installed BetterPalette $version in $dest."

  if [ -z "${BP_NO_LAUNCH:-}" ]; then
    open "$app"
    say "It is starting. Press Control-Option-Space to open it; the welcome tour shows the rest."
    say "macOS asks for Accessibility (to paste and expand snippets) the first time you use those."
  fi
}

main "$@"
