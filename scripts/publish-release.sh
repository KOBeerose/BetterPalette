#!/usr/bin/env bash
# Upload a release made by windows/release.ps1 or scripts/release-macos.sh to the site's R2 bucket.
#   bash scripts/publish-release.sh windows   release/BetterPalette-<v>-win-x64.zip, then release/latest.json
#   bash scripts/publish-release.sh mac       release/BetterPalette-<v>-mac.zip, then release/latest-mac.json
#
# The zip goes up first and the manifest last, so /download never names a file that isn't there yet.
# The site needs no deploy for a release (its Worker reads the manifest). The bucket is made the first time.
# Signed in as for deploy-site.sh (`bash scripts/deploy-site.sh login` once per machine).
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
source "$ROOT/scripts/lib-wrangler.sh"
BUCKET=betterpalette-downloads
OUT="$ROOT/release"

case "${1:-}" in
  windows) manifest=latest.json ;;
  mac) manifest=latest-mac.json ;;
  *) echo "usage: bash scripts/publish-release.sh windows|mac" >&2; exit 2 ;;
esac
[[ -f "$OUT/$manifest" ]] || { echo "no $OUT/$manifest: build the release first" >&2; exit 1; }
file="$(sed -n 's/.*"file": *"\([^"]*\)".*/\1/p' "$OUT/$manifest")"
[[ -f "$OUT/$file" ]] || { echo "no $OUT/$file" >&2; exit 1; }

if ! wrangler r2 bucket list 2>/dev/null | grep -q "name: *$BUCKET\$"; then
  wrangler r2 bucket create "$BUCKET"
fi
# wrangler runs in site/, so hand it absolute paths (Windows ones under Git Bash).
abs() { if command -v cygpath >/dev/null; then cygpath -w "$1"; else echo "$1"; fi; }
wrangler r2 object put "$BUCKET/$file" --file "$(abs "$OUT/$file")" --content-type application/zip --remote
wrangler r2 object put "$BUCKET/$manifest" --file "$(abs "$OUT/$manifest")" --content-type application/json --remote
echo "Published $file."
