#!/usr/bin/env bash
# Restore BetterPalette's settings from the private app-settings repo. Quit BetterPalette first.
#   bash scripts/restore-settings.sh [computer]   default: this Mac's backup
# Extensions are not copied: reinstall each one listed in extensions.lock.json with
# scripts/install-extension.sh (it rebuilds from the pinned source).
set -euo pipefail

DEST="$HOME/Library/Application Support/BetterPalette"
SETTINGS_REPO="${SETTINGS_REPO:-$HOME/Coding/app-settings}"
HOST="${1:-$(scutil --get LocalHostName 2>/dev/null || hostname -s)}"
HOST="$(echo "$HOST" | tr '[:upper:]' '[:lower:]')"
SRC="$SETTINGS_REPO/mac/$HOST/files/BetterPalette"

git -C "$SETTINGS_REPO" pull -q --ff-only 2>/dev/null || true
[[ -d "$SRC" ]] || { echo "No BetterPalette backup for $HOST" >&2; exit 1; }
if pgrep -x BetterPalette >/dev/null; then echo "Quit BetterPalette first (it rewrites its settings on quit)." >&2; exit 1; fi
mkdir -p "$DEST"
for f in settings.json snippets.json frecency.tsv recents.json; do
  if [[ -f "$SRC/$f" ]]; then cp "$SRC/$f" "$DEST/$f" && echo "  restored $f"; fi
done
if [[ -f "$SRC/extensions.lock.json" ]]; then
  echo "Extensions to reinstall:"
  python3 -c "import json,sys; [print('  bash scripts/install-extension.sh', n) for n in json.load(open(sys.argv[1]))['extensions']]" "$SRC/extensions.lock.json"
fi
