#!/usr/bin/env bash
# Undo the Vicinae bake-off: quit it and move everything it created to the Trash.
# Homebrew packages installed for the build are left alone (listed at the end).
set -euo pipefail

pkill -f "Vicinae.app/Contents/MacOS/Vicinae$" 2>/dev/null || true
pkill -f "vicinae-ext-runtime" 2>/dev/null || true

trash() {
  for p in "$@"; do
    [[ -e "$p" ]] || continue
    osascript -e "tell application \"Finder\" to delete POSIX file \"$p\"" >/dev/null && echo "trashed $p"
  done
}

trash \
  "$HOME/.config/vicinae" \
  "$HOME/.local/share/vicinae" \
  "$HOME/.local/state/vicinae" \
  "$HOME/.cache/vicinae" \
  "$HOME/Library/Application Support/Google/Chrome/NativeMessagingHosts/com.vicinae.vicinae.json" \
  "$HOME/Library/Application Support/Microsoft Edge/NativeMessagingHosts/com.vicinae.vicinae.json"

tccutil reset All com.vicinaehq.Vicinae >/dev/null 2>&1 || true

echo
echo "Homebrew packages installed for the build (remove only if nothing else needs them):"
echo "  ninja pkgconf libqalculate dylibbundler ccache extra-cmake-modules catch2 qtimageformats qttools"
echo "  (libqalculate also pulled brew Qt 6.11.2, gnuplot, cairo, pango, …; use HOMEBREW_NO_AUTOREMOVE=1)"
