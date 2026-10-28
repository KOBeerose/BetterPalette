#!/usr/bin/env bash
# Build the Mac download: a zip of BetterPalette.app, and the manifest the site and install.sh read.
# The Mac twin of windows/release.ps1.
#
#   bash scripts/release-macos.sh             build, then write release/BetterPalette-<version>-mac.zip and release/latest-mac.json
#   bash scripts/release-macos.sh --skip-build  package build/BetterPalette.app as it is
#
# The version is the repo's VERSION file. latest-mac.json is { version, file, size, sha256, published }.
# Nothing is uploaded here: `bash scripts/publish-release.sh mac` does that. A version once published is
# never replaced (a cached copy, or a download checked against the old sha256, wouldn't match), so this
# refuses a version the site already has; bump VERSION first.
#
# Signing is build-macos.sh's: "KobeTools Dev" when the keychain has it, else ad hoc. Installed with
# `curl | bash`, the app carries no quarantine flag, so Gatekeeper doesn't stop it; a self-signed or ad-hoc
# signature does mean macOS asks for Accessibility again after an update on another Mac.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SITE="${BP_SITE:-https://betterpalette.kobeerose.workers.dev}"
OUT="$ROOT/release"
VERSION="$(tr -d '[:space:]' <"$ROOT/VERSION")"
FILE="BetterPalette-$VERSION-mac.zip"

[ "$(uname -s)" = Darwin ] || { echo "release-macos: the Mac download is built on a Mac" >&2; exit 1; }

status="$(curl -s -o /dev/null -w '%{http_code}' -I "$SITE/download/mac/$VERSION" || true)"
[ "$status" != 200 ] || { echo "release-macos: $VERSION is already published at $SITE. Bump VERSION first." >&2; exit 1; }

if [ "${1:-}" != "--skip-build" ]; then
  bash "$ROOT/scripts/build-macos.sh"
fi
APP="${BUILD_DIR:-$ROOT/build}/BetterPalette.app"
[ -d "$APP" ] || { echo "release-macos: no $APP (run without --skip-build)" >&2; exit 1; }
codesign --verify --deep --strict "$APP"

mkdir -p "$OUT"
rm -f "$OUT/$FILE"
# ditto keeps the bundle's symlinks, extended attributes and signature intact (plain zip doesn't).
ditto -c -k --keepParent "$APP" "$OUT/$FILE"
SIZE="$(stat -f %z "$OUT/$FILE")"
SHA="$(shasum -a 256 "$OUT/$FILE" | cut -d' ' -f1)"
PUBLISHED="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
printf '{\n  "version": "%s",\n  "file": "%s",\n  "size": %s,\n  "sha256": "%s",\n  "published": "%s"\n}\n' \
  "$VERSION" "$FILE" "$SIZE" "$SHA" "$PUBLISHED" >"$OUT/latest-mac.json"

echo "$FILE  $((SIZE / 1048576)) MB  sha256 $SHA"
echo "Publish it:  bash scripts/publish-release.sh mac"
