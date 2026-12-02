#!/usr/bin/env bash
# Back up BetterPalette's settings into the private app-settings repo (same layout as mactools:
# mac/<computer>/files/BetterPalette/), then commit and push.
#
# Backed up: settings.json, snippets.json, frecency.tsv, recents.json, extensions.lock.json.
# Never: secrets.json, the clipboard database, extension preferences (may hold tokens).
#   SETTINGS_REPO=<path>  clone of KOBeerose/app-settings (default: ~/Coding/app-settings)
#   NO_PUSH=1             commit only
set -euo pipefail

SRC="$HOME/Library/Application Support/BetterPalette"
SETTINGS_REPO="${SETTINGS_REPO:-$HOME/Coding/app-settings}"
HOST="$(scutil --get LocalHostName 2>/dev/null || hostname -s)"
HOST="$(echo "$HOST" | tr '[:upper:]' '[:lower:]')"
DEST="$SETTINGS_REPO/mac/$HOST/files/BetterPalette"

[[ -d "$SETTINGS_REPO/.git" ]] || { echo "No app-settings clone at $SETTINGS_REPO" >&2; exit 1; }
rm -rf "$DEST"
mkdir -p "$DEST"
for f in settings.json snippets.json frecency.tsv recents.json; do
  if [[ -f "$SRC/$f" ]]; then cp "$SRC/$f" "$DEST/$f" && echo "  saved $f"; fi
done
if [[ -f "$SRC/extensions/extensions.lock.json" ]]; then
  cp "$SRC/extensions/extensions.lock.json" "$DEST/extensions.lock.json" && echo "  saved extensions.lock.json"
fi

cd "$SETTINGS_REPO"
git add -A "mac/$HOST/files/BetterPalette"
if git diff --cached --quiet; then echo "No changes since the last backup."; exit 0; fi
git commit -q -m "backup betterpalette mac/$HOST"
[[ "${NO_PUSH:-0}" == 1 ]] || git push -q
echo "Backed up to app-settings/mac/$HOST/files/BetterPalette$([[ "${NO_PUSH:-0}" == 1 ]] && echo " (not pushed)")."
