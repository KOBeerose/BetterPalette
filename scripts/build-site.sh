#!/usr/bin/env bash
# Build the public site: the landing page at /, the manual at /manual/.
#   bash scripts/build-site.sh        -> site/dist/ (open site/dist/index.html through a server, it uses absolute paths)
#   bash scripts/deploy-site.sh       builds, then puts it on Cloudflare
#
# The landing page lives in site/landing/ and is copied as it is. The manual is
# built by scripts/build-docs.sh into docs/site/ and copied under manual/, with
# its logo pointing back at the landing page. Nothing on either loads from
# another origin.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/site/dist"

# build-docs.sh runs python3; on Windows that is often only `python`.
if ! python3 -c "" >/dev/null 2>&1; then
  shim="$(mktemp -d)"
  printf '#!/bin/sh\nexec python "$@"\n' >"$shim/python3"
  chmod +x "$shim/python3"
  PATH="$shim:$PATH"
fi
bash "$ROOT/scripts/build-docs.sh"

rm -rf "$OUT"
mkdir -p "$OUT/manual"
cp -R "$ROOT/site/landing/." "$OUT/"
cp -R "$ROOT/docs/site/." "$OUT/manual/"
perl -pi -e 's|<a class="brand" href="index.html">|<a class="brand" href="/">|g' "$OUT"/manual/*.html

pages=$(find "$OUT" -name '*.html' | wc -l | tr -d ' ')
size=$(du -sk "$OUT" | cut -f1)
echo "build-site: $pages pages, ${size} KB -> site/dist/"
